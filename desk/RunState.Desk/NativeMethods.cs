using System.Runtime.InteropServices;

namespace RunState.Desk;

internal static class NativeMethods
{
    public const int MonitorDefaultToNearest = 2;
    public const int SwRestore = 9;
    public const uint SwpNoZOrder = 0x0004;
    public const uint SwpNoActivate = 0x0010;

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RectNative lpRect);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    public static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoNative info);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("Shcore.dll")]
    public static extern int GetDpiForMonitor(
        IntPtr hmonitor,
        MonitorDpiType dpiType,
        out uint dpiX,
        out uint dpiY);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);
}

internal enum MonitorDpiType
{
    EffectiveDpi = 0,
    AngularDpi = 1,
    RawDpi = 2
}

[StructLayout(LayoutKind.Sequential)]
internal struct PointNative
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RectNative
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MinMaxInfoNative
{
    public PointNative Reserved;
    public PointNative MaxSize;
    public PointNative MaxPosition;
    public PointNative MinTrackSize;
    public PointNative MaxTrackSize;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MonitorInfoNative
{
    public int Size;
    public RectNative Monitor;
    public RectNative Work;
    public int Flags;
}
