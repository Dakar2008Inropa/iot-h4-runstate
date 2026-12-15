using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace RunState.Desk;

internal static class WindowScreenPlacement
{
    const double MinVisible = 80;
    const int MonitorDefaultToNull = 0;
    const int MonitorDefaultToPrimary = 1;
    const int MonitorDefaultToNearest = 2;

    public static Rect GetPrimaryWorkArea(Window? window = null)
    {
        var monitor = MonitorFromPoint(new PointNative { X = 0, Y = 0 }, MonitorDefaultToPrimary);
        return GetWorkAreaDip(window, monitor) ?? SystemParameters.WorkArea;
    }

    public static bool TryGetSavedWorkArea(
        Window? window,
        double left,
        double top,
        double width,
        double height,
        out Rect work)
    {
        width = Math.Max(width, MinVisible);
        height = Math.Max(height, MinVisible);
        var scale = GetWpfDipToDeviceScale(window);

        var center = new PointNative
        {
            X = (int)Math.Round((left + width / 2) * scale),
            Y = (int)Math.Round((top + height / 2) * scale)
        };

        var monitor = MonitorFromPoint(center, MonitorDefaultToNull);
        if (monitor == IntPtr.Zero)
        {
            var origin = new PointNative
            {
                X = (int)Math.Round((left + 40) * scale),
                Y = (int)Math.Round((top + 40) * scale)
            };
            monitor = MonitorFromPoint(origin, MonitorDefaultToNull);
        }

        if (monitor == IntPtr.Zero)
        {
            var bounds = new RectNative
            {
                Left = (int)Math.Round(left * scale),
                Top = (int)Math.Round(top * scale),
                Right = (int)Math.Round((left + width) * scale),
                Bottom = (int)Math.Round((top + height) * scale)
            };
            monitor = MonitorFromRect(ref bounds, MonitorDefaultToNull);
        }

        if (monitor != IntPtr.Zero)
        {
            var area = GetWorkAreaDip(window, monitor);
            if (area is { } hit)
            {
                work = hit;
                return true;
            }
        }

        work = GetPrimaryWorkArea(window);
        return false;
    }

    public static void CenterWindowInWorkArea(Window window, Rect work)
    {
        var width = ResolveSize(window.Width, window.ActualWidth, 1280);
        var height = ResolveSize(window.Height, window.ActualHeight, 860);
        CenterWindowInWorkArea(window, work, width, height);
    }

    public static void CenterWindowInWorkArea(Window window, Rect work, double width, double height)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        window.Width = width;
        window.Height = height;

        var left = work.Left + Math.Max(0, (work.Width - width) / 2);
        var top = work.Top + Math.Max(0, (work.Height - height) / 2);
        left = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - width));
        top = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height));
        window.Left = left;
        window.Top = top;

        ForceHwndBounds(window, left, top, width, height);
    }

    public static void ApplySavedBoundsOrCenterPrimary(
        Window window,
        double left,
        double top,
        double width,
        double height,
        bool applySize)
    {
        if (width <= 0) width = Math.Max(window.MinWidth, window.Width);
        if (height <= 0) height = Math.Max(window.MinHeight, window.Height);

        var found = TryGetSavedWorkArea(window, left, top, width, height, out var work);
        window.WindowStartupLocation = WindowStartupLocation.Manual;

        if (applySize)
        {
            window.Width = Math.Min(Math.Max(window.MinWidth, width), Math.Max(window.MinWidth, work.Width));
            window.Height = Math.Min(Math.Max(window.MinHeight, height), Math.Max(window.MinHeight, work.Height));
        }

        if (!found)
        {
            CenterWindowInWorkArea(window, work);
            return;
        }

        window.Left = Math.Min(Math.Max(left, work.Left), Math.Max(work.Left, work.Right - window.Width));
        window.Top = Math.Min(Math.Max(top, work.Top), Math.Max(work.Top, work.Bottom - window.Height));

        var visible = new Rect(window.Left, window.Top, window.Width, window.Height);
        visible.Intersect(work);
        if (visible.Width < MinVisible || visible.Height < MinVisible)
            CenterWindowInWorkArea(window, work);
        else
            ForceHwndBounds(window, window.Left, window.Top, window.Width, window.Height);
    }

    public static void PlaceSplashNearSavedWindow(
        Window splash,
        double savedLeft,
        double savedTop,
        double savedWidth,
        double savedHeight,
        double designWidth = 1280,
        double designHeight = 820)
    {
        var probeW = savedWidth > 0 ? Math.Min(savedWidth, 200) : 120;
        var probeH = savedHeight > 0 ? Math.Min(savedHeight, 120) : 80;
        _ = TryGetSavedWorkArea(splash, savedLeft, savedTop, probeW, probeH, out var work);

        var (targetW, targetH) = ChooseSplashDesignSize(work, designWidth, designHeight);

        const double margin = 48;
        var maxWidth = Math.Max(640, work.Width - margin);
        var maxHeight = Math.Max(420, work.Height - margin);
        var fit = Math.Min(1d, Math.Min(maxWidth / targetW, maxHeight / targetH));

        var width = Math.Round(targetW * fit);
        var height = Math.Round(targetH * fit);
        CenterWindowInWorkArea(splash, work, width, height);
    }

    static (double Width, double Height) ChooseSplashDesignSize(Rect work, double designWidth, double designHeight)
    {
        if (work.Width >= 1600 && work.Height >= 950)
            return (designWidth, designHeight);

        if (work.Width >= 1100 && work.Height >= 700)
            return (Math.Min(designWidth, 1000), Math.Min(designHeight, 640));

        return (Math.Min(designWidth, 800), Math.Min(designHeight, 512));
    }

    static Rect? GetWorkAreaDip(Window? window, IntPtr monitor)
    {
        var info = new MonitorInfoNative { Size = Marshal.SizeOf<MonitorInfoNative>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info))
            return null;

        var scale = GetWpfDipToDeviceScale(window);
        if (scale <= 0.01)
            scale = 1.0;

        var work = info.Work;
        return new Rect(
            work.Left / scale,
            work.Top / scale,
            (work.Right - work.Left) / scale,
            (work.Bottom - work.Top) / scale);
    }

    static void ForceHwndBounds(Window window, double left, double top, double width, double height)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            if (hwnd == IntPtr.Zero)
                return;

            var scale = GetWpfDipToDeviceScale(window);
            NativeMethods.SetWindowPos(
                hwnd,
                IntPtr.Zero,
                (int)Math.Round(left * scale),
                (int)Math.Round(top * scale),
                (int)Math.Round(width * scale),
                (int)Math.Round(height * scale),
                NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
        }
        catch
        {
            // HWND not ready — keep WPF Left/Top.
        }
    }

    static double GetWpfDipToDeviceScale(Window? window)
    {
        if (window != null)
        {
            try
            {
                _ = new WindowInteropHelper(window).EnsureHandle();
                var source = PresentationSource.FromVisual(window);
                var m11 = source?.CompositionTarget?.TransformToDevice.M11 ?? 0;
                if (m11 > 0.01)
                    return m11;

                var fromVisual = VisualTreeHelper.GetDpi(window).DpiScaleX;
                if (fromVisual > 0.01)
                    return fromVisual;
            }
            catch
            {
                // Fall through.
            }
        }

        return 1.0;
    }

    static double ResolveSize(double declared, double actual, double fallback)
    {
        if (!double.IsNaN(declared) && declared > 1)
            return declared;
        if (!double.IsNaN(actual) && actual > 1)
            return actual;
        return fallback;
    }

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromPoint(PointNative pt, int flags);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromRect(ref RectNative lprc, int flags);
}
