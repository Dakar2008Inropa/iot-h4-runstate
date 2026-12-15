using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Web.WebView2.Core;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace RunState.Desk;

public partial class MainWindow : Window
{
    private const int TitleBarHeight = 68;
    private const int WmGetMinMaxInfo = 0x0024;
    private const int WmDpiChanged = 0x02E0;
    private const int WmNcHitTest = 0x0084;
    private const int HtClient = 1;
    private const int HtLeft = 10;
    private const int HtRight = 11;
    private const int HtTop = 12;
    private const int HtTopLeft = 13;
    private const int HtTopRight = 14;
    private const int HtBottom = 15;
    private const int HtBottomLeft = 16;
    private const int HtBottomRight = 17;
    private const int FrameBorderThickness = 3;
    private const int CornerResizeThickness = 14;
    private const int EdgeResizeThickness = FrameBorderThickness;

    private static readonly System.Windows.Controls.ControlTemplate CaptionButtonTemplate = CreateCaptionButtonTemplate();

    private readonly WebMessageRouter router = new();
    private readonly System.Windows.Controls.Button _maximizeButton;

    private SplashWindow? _splash;
    private HwndSource? _hwndSource;
    private HwndSourceHook? _windowProcHook;
    private bool _isFullscreen;
    private WindowStyle _savedWindowStyle;
    private ResizeMode _savedResizeMode;
    private WindowState _savedWindowState;
    private bool _savedTopmost;
    private WindowChrome? _savedWindowChrome;
    private WindowPlacementState _placement = new();
    private bool _restoreMaximizedAfterSplash;
    private bool _placementReady;

    public MainWindow()
    {
        InitializeComponent();

        TitleBarLogo.Source = BrandMark.LoadLogo(decodePixelHeight: 120);
        TitleBarTitle.Source = BrandMark.LoadTitle(decodePixelHeight: 90);

        _maximizeButton = CreateCaptionButton("\uE922", false, OnMaximizeRestore);
        CaptionButtons.Children.Add(CreateCaptionButton("\uE921", false, OnMinimize));
        CaptionButtons.Children.Add(_maximizeButton);
        CaptionButtons.Children.Add(CreateCaptionButton("\uE8BB", true, OnCloseClick));

        // Bounds only — maximized waits until ShowActivated is true after splash.
        ApplySavedPosition(restoreMaximized: false);

        Loaded += async (_, _) => await StartWebView();
        Closing += OnWindowClosing;
        LocationChanged += (_, _) => PersistPlacementIfReady();
        SizeChanged += (_, _) => PersistPlacementIfReady();
        StateChanged += (_, _) => PersistPlacementIfReady();
    }

    public void AttachSplash(SplashWindow splash) => _splash = splash;

    /// <summary>Second-instance activation: restore and focus this window.</summary>
    public void BringToFront()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(BringToFront);
            return;
        }

        ShowActivated = true;
        Opacity = 1;
        ShowInTaskbar = true;
        Show();

        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Topmost = true;
        Activate();
        Topmost = false;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            if (NativeMethods.IsIconic(hwnd))
                NativeMethods.ShowWindow(hwnd, NativeMethods.SwRestore);
            NativeMethods.SetForegroundWindow(hwnd);
        }
    }

    public void ParkOffscreenForSplash()
    {
        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal;

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;
        Top = -32000;
        Opacity = 0;
        ShowInTaskbar = false;
    }

    void RevealFromSplash()
    {
        // Shown with ShowActivated=false under splash — must activate like tray restore,
        // otherwise the window sits in the taskbar without foreground focus.
        ShowActivated = true;
        Opacity = 1;
        ShowInTaskbar = true;
        ApplySavedPosition(restoreMaximized: _restoreMaximizedAfterSplash);
        _placementReady = true;

        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        // Re-apply after Show — SW_RESTORE / first HWND show can revive park coords (-32000).
        ApplySavedPosition(restoreMaximized: _restoreMaximizedAfterSplash);

        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            NativeMethods.SetForegroundWindow(hwnd);
    }

    static bool IsParkedOrInvalid(double left, double top) =>
        double.IsNaN(left) || double.IsNaN(top) || left <= -10000 || top <= -10000;

    void ApplySavedPosition(bool restoreMaximized)
    {
        _placement = WindowPlacementStore.Load();
        var x = _placement.Left;
        var y = _placement.Top;
        var w = _placement.Width;
        var h = _placement.Height;
        _restoreMaximizedAfterSplash = _placement.Maximized;

        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal;

        if ((x == 0 && y == 0 && w <= 0 && h <= 0) || IsParkedOrInvalid(x, y))
        {
            WindowScreenPlacement.CenterWindowInWorkArea(
                this, WindowScreenPlacement.GetPrimaryWorkArea(this));
        }
        else
        {
            WindowScreenPlacement.ApplySavedBoundsOrCenterPrimary(
                this,
                x,
                y,
                w > 0 ? w : Width,
                h > 0 ? h : Height,
                applySize: w > 0 && h > 0);
        }

        if (restoreMaximized && _restoreMaximizedAfterSplash)
            WindowState = WindowState.Maximized;
    }

    void PersistPlacementIfReady()
    {
        if (!_placementReady || !IsVisible || Opacity < 1)
            return;
        SavePlacement();
    }

    void SavePlacement()
    {
        var maximized = !_isFullscreen && WindowState == WindowState.Maximized;
        var bounds = _isFullscreen || WindowState != WindowState.Normal
            ? RestoreBounds
            : new Rect(Left, Top, Width, Height);

        if (IsParkedOrInvalid(bounds.Left, bounds.Top))
            return;

        _placement.Left = bounds.Left;
        _placement.Top = bounds.Top;
        _placement.Width = bounds.Width;
        _placement.Height = bounds.Height;
        _placement.Maximized = maximized;
        WindowPlacementStore.Save(_placement);
    }

    void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _placementReady = true;
        SavePlacement();
    }

    async Task StartWebView()
    {
        try
        {
            _splash?.SetProgress("Loading UI…", 40);
            await WebView.EnsureCoreWebView2Async();
            var web = WebView.CoreWebView2;
            // No Chromium default menu — custom menus only where we add them ourselves.
            web.Settings.AreDefaultContextMenusEnabled = false;
            // Lock zoom: Ctrl+/-/0 and Ctrl+wheel / pinch must not change the UI scale.
            web.Settings.AreBrowserAcceleratorKeysEnabled = false;
            web.Settings.IsZoomControlEnabled = false;
            WebView.ZoomFactor = 1;
            await web.AddScriptToExecuteOnDocumentCreatedAsync(
                "(function(){if(window.__rsZoomLock)return;window.__rsZoomLock=1;" +
                "document.addEventListener('wheel',function(e){if(e.ctrlKey)e.preventDefault();}," +
                "{passive:false,capture:true});" +
                "document.addEventListener('keydown',function(e){" +
                "if(!e.ctrlKey)return;" +
                "var k=e.key;" +
                "if(k==='+'||k==='='||k==='-'||k==='_'||k==='0')e.preventDefault();" +
                "},{capture:true});})();");
            var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            web.SetVirtualHostNameToFolderMapping("runstate.desk", wwwroot, CoreWebView2HostResourceAccessKind.Allow);
            web.WebMessageReceived += async (_, e) => await OnWebMessage(e.WebMessageAsJson);
            _splash?.SetProgress("Loading UI…", 75);
            // Cache-bust so wwwroot CSS/JS edits show up after rebuild without fighting WebView2 cache.
            var bust = DateTime.UtcNow.Ticks;
            await NavigateAndWaitAsync(web, $"http://runstate.desk/index.html?v={bust}");
            PostDisplayEnv();
            _splash?.SetProgress("Ready", 100);
            await CloseSplashAsync();
        }
        catch (Exception ex)
        {
            _splash?.AllowClose();
            _splash?.Close();
            _splash = null;
            RevealFromSplash();
            MessageBox.Show(
                $"WebView failed to start:\n{ex.Message}",
                "RunState Desk",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    // Keeps the splash up until the first page has loaded; the timeout ensures the app never stays hidden.
    async Task NavigateAndWaitAsync(CoreWebView2 web, string url)
    {
        var loaded = new TaskCompletionSource();
        void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e) => loaded.TrySetResult();

        web.NavigationCompleted += OnCompleted;
        WebView.Source = new Uri(url);
        await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(15)));
        web.NavigationCompleted -= OnCompleted;
    }

    async Task OnWebMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type == "window.fullscreen.toggle")
            {
                Dispatcher.Invoke(ToggleFullscreen);
                return;
            }
        }
        catch
        {
            // Fall through to router for malformed/non-fullscreen messages.
        }

        var reply = await router.Handle(json);
        WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(reply));
    }

    async Task CloseSplashAsync()
    {
        if (_splash is null)
        {
            RevealFromSplash();
            return;
        }

        await _splash.CloseAnimatedAsync();
        _splash = null;
        RevealFromSplash();
    }

    void PostToPage(object payload)
    {
        if (WebView.CoreWebView2 is null)
            return;
        WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload));
    }

    void PostDisplayEnv()
    {
        var env = DisplayEnvironment.GetEnvKey(this);
        PostToPage(new { type = "display.env", env });
    }

    #region Window chrome

    void OnSourceInitialized(object sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        if (_hwndSource is null)
            return;

        _windowProcHook ??= WindowProc;
        _hwndSource.AddHook(_windowProcHook);
    }

    void OnStateChanged(object sender, EventArgs e)
    {
        _maximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        WindowFrame.BorderThickness = _isFullscreen || WindowState == WindowState.Maximized
            ? new Thickness(0)
            : new Thickness(FrameBorderThickness);
    }

    void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.F11)
            return;

        e.Handled = true;
        ToggleFullscreen();
    }

    void ToggleFullscreen()
    {
        if (!_isFullscreen)
            EnterFullscreenChrome();
        else
            ExitFullscreenChrome(restorePriorState: true);
    }

    void EnterFullscreenChrome()
    {
        if (_isFullscreen)
            return;

        _savedWindowStyle = WindowStyle;
        _savedResizeMode = ResizeMode;
        _savedWindowState = WindowState;
        _savedTopmost = Topmost;
        _savedWindowChrome = WindowChrome.GetWindowChrome(this);

        _isFullscreen = true;

        WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(this, null);
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        WindowState = WindowState.Maximized;
        TitleRow.Height = new GridLength(0);
        TitleBar.Visibility = Visibility.Collapsed;
        WindowFrame.BorderThickness = new Thickness(0);

        PostToPage(new { type = "window.fullscreen.state", active = true });
    }

    void ExitFullscreenChrome(bool restorePriorState)
    {
        if (!_isFullscreen)
            return;

        _isFullscreen = false;
        WindowState = WindowState.Normal;
        WindowChrome.SetWindowChrome(this, _savedWindowChrome);
        WindowStyle = _savedWindowStyle;
        ResizeMode = _savedResizeMode;
        Topmost = _savedTopmost;
        if (restorePriorState)
            WindowState = _savedWindowState;
        TitleRow.Height = new GridLength(TitleBarHeight);
        TitleBar.Visibility = Visibility.Visible;
        WindowFrame.BorderThickness = WindowState == WindowState.Maximized
            ? new Thickness(0)
            : new Thickness(FrameBorderThickness);

        PostToPage(new { type = "window.fullscreen.state", active = false });
    }

    void OnTitleBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindParent<System.Windows.Controls.Button>(source) is not null)
            return;

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnMaximizeRestore(object sender, RoutedEventArgs e) => ToggleMaximize();
    void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    void ToggleMaximize()
    {
        if (_isFullscreen)
            return;
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    static System.Windows.Controls.ControlTemplate CreateCaptionButtonTemplate()
    {
        var template = new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.Button));
        var border = new FrameworkElementFactory(typeof(System.Windows.Controls.Border));
        border.SetValue(System.Windows.Controls.Border.BackgroundProperty, new TemplateBindingExtension(System.Windows.Controls.Control.BackgroundProperty));
        var content = new FrameworkElementFactory(typeof(System.Windows.Controls.ContentPresenter));
        content.SetValue(System.Windows.Controls.ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(System.Windows.Controls.ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        content.SetValue(System.Windows.Controls.ContentPresenter.ContentProperty, new TemplateBindingExtension(System.Windows.Controls.ContentControl.ContentProperty));
        border.AppendChild(content);
        template.VisualTree = border;
        return template;
    }

    System.Windows.Controls.Button CreateCaptionButton(string glyph, bool isClose, RoutedEventHandler clickHandler)
    {
        var foreground = CreateFrozenBrush(isClose ? "#19C3E6" : "#EAF2FF");
        var hover = CreateFrozenBrush(isClose ? "#E619C3E6" : "#1FFFFFFF");
        var pressed = CreateFrozenBrush(isClose ? "#FF0E9BB8" : "#14FFFFFF");

        var button = new System.Windows.Controls.Button
        {
            Width = 46,
            Height = TitleBarHeight,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = foreground,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 11,
            Content = glyph,
            Focusable = true,
            FocusVisualStyle = null,
            Cursor = Cursors.Hand,
            Template = CaptionButtonTemplate,
            ToolTip = isClose ? "Close" : glyph == "\uE921" ? "Minimize" : "Maximize"
        };

        button.Click += clickHandler;
        button.MouseEnter += (_, _) =>
        {
            button.Background = hover;
            button.Foreground = Brushes.White;
        };
        button.PreviewMouseLeftButtonDown += (_, _) =>
        {
            button.Background = pressed;
            button.Foreground = Brushes.White;
        };
        button.MouseLeave += (_, _) =>
        {
            button.Background = Brushes.Transparent;
            button.Foreground = foreground;
        };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    static SolidColorBrush CreateFrozenBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        return brush;
    }

    static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var current = child;
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmDpiChanged)
        {
            Dispatcher.BeginInvoke(PostDisplayEnv);
            return IntPtr.Zero;
        }

        if (msg == WmGetMinMaxInfo)
        {
            var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero)
            {
                var info = new MonitorInfoNative { Size = Marshal.SizeOf<MonitorInfoNative>() };
                if (NativeMethods.GetMonitorInfo(monitor, ref info))
                {
                    // WM_GETMINMAXINFO uses device pixels; WPF MinWidth/MinHeight are DIPs.
                    var dpi = NativeMethods.GetDpiForWindow(hwnd);
                    var scale = dpi > 0 ? dpi / 96.0 : 1.0;
                    var minW = (int)Math.Ceiling(Math.Max(MinWidth, 520) * scale);
                    var minH = (int)Math.Ceiling(Math.Max(MinHeight, 400) * scale);

                    var area = _isFullscreen ? info.Monitor : info.Work;
                    var minMax = Marshal.PtrToStructure<MinMaxInfoNative>(lParam);
                    minMax.MinTrackSize = new PointNative { X = minW, Y = minH };
                    minMax.MaxPosition = new PointNative
                    {
                        X = area.Left - info.Monitor.Left,
                        Y = area.Top - info.Monitor.Top
                    };
                    minMax.MaxSize = new PointNative
                    {
                        X = area.Right - area.Left,
                        Y = area.Bottom - area.Top
                    };
                    Marshal.StructureToPtr(minMax, lParam, true);
                }
            }

            handled = true;
            return IntPtr.Zero;
        }

        if (msg != WmNcHitTest || _isFullscreen || WindowState == WindowState.Maximized)
            return IntPtr.Zero;

        var hit = HitTestResize(lParam, hwnd);
        if (hit == HtClient)
            return IntPtr.Zero;

        handled = true;
        return new IntPtr(hit);
    }

    static int HitTestResize(IntPtr lParam, IntPtr hwnd)
    {
        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
            return HtClient;

        var x = (short)(lParam.ToInt64() & 0xFFFF);
        var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        var onLeft = x >= rect.Left && x < rect.Left + EdgeResizeThickness;
        var onRight = x <= rect.Right && x > rect.Right - EdgeResizeThickness;
        var onTop = y >= rect.Top && y < rect.Top + EdgeResizeThickness;
        var onBottom = y <= rect.Bottom && y > rect.Bottom - EdgeResizeThickness;

        if (onLeft && y < rect.Top + CornerResizeThickness) return HtTopLeft;
        if (onRight && y < rect.Top + CornerResizeThickness) return HtTopRight;
        if (onLeft && y > rect.Bottom - CornerResizeThickness) return HtBottomLeft;
        if (onRight && y > rect.Bottom - CornerResizeThickness) return HtBottomRight;
        if (onLeft) return HtLeft;
        if (onRight) return HtRight;
        if (onTop) return HtTop;
        if (onBottom) return HtBottom;
        return HtClient;
    }

    #endregion
}
