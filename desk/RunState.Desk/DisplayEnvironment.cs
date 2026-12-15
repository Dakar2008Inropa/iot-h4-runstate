using System.Windows;
using System.Windows.Interop;

namespace RunState.Desk;

/// <summary>
/// Stable layout key from the window monitor's effective DPI (dpi-100, dpi-150, …).
/// Same idea as DevBuildRunner / ATRunner: 100% desk vs 150% laptop.
/// </summary>
internal static class DisplayEnvironment
{
    public const string DefaultEnvKey = "dpi-100";

    public static string GetEnvKey(Window? window) => ToEnvKey(GetEffectiveScale(window));

    public static string ToEnvKey(double scale)
    {
        if (scale < 0.5)
            scale = 1.0;

        var pct = (int)Math.Round(scale * 100.0 / 25.0) * 25;
        pct = Math.Clamp(pct, 100, 300);
        return $"dpi-{pct}";
    }

    public static double GetEffectiveScale(Window? window)
    {
        try
        {
            if (window is not null)
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero)
                    hwnd = new WindowInteropHelper(window).EnsureHandle();

                if (hwnd != IntPtr.Zero)
                {
                    var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MonitorDefaultToNearest);
                    if (monitor != IntPtr.Zero
                        && NativeMethods.GetDpiForMonitor(
                            monitor,
                            MonitorDpiType.EffectiveDpi,
                            out var dpiX,
                            out _) == 0
                        && dpiX > 0)
                    {
                        return dpiX / 96.0;
                    }

                    var windowDpi = NativeMethods.GetDpiForWindow(hwnd);
                    if (windowDpi > 0)
                        return windowDpi / 96.0;
                }
            }
        }
        catch
        {
            // Fall through.
        }

        return 1.0;
    }
}
