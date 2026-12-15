using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RunState.Desk;

public partial class SplashWindow : Window
{
    const double ChromeCornerRadius = 14;

    readonly bool christmas = SplashSeason.IsChristmasActive();
    bool closeConfirmed;
    TaskCompletionSource? escapeTcs;
    bool _hasAnchor;
    double _anchorLeft;
    double _anchorTop;
    double _anchorWidth;
    double _anchorHeight;

    public SplashWindow()
    {
        InitializeComponent();
        VersionFooter.Text = BuildVersionFooter();
        if (christmas)
            SplashChristmas.Apply(SplashHero, BrandLogo, BrandTitle, FeaturesPanel, FooterScrim, AccentFrame);

        SourceInitialized += (_, _) => PlaceOnStartupScreen();
        Loaded += (_, _) => PlaceOnStartupScreen();
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public void PlaceNearSavedWindow(double left, double top, double width, double height)
    {
        _anchorLeft = left;
        _anchorTop = top;
        _anchorWidth = width;
        _anchorHeight = height;
        _hasAnchor = true;
        PlaceOnStartupScreen();
    }

    void PlaceOnStartupScreen()
    {
        if (_hasAnchor)
        {
            WindowScreenPlacement.PlaceSplashNearSavedWindow(
                this, _anchorLeft, _anchorTop, _anchorWidth, _anchorHeight);
            return;
        }

        // First run: center on primary (not cursor — avoids wrong-monitor startup).
        WindowScreenPlacement.PlaceSplashNearSavedWindow(this, 0, 0, 1280, 860);
    }

    public void SetProgress(string status, int percent)
    {
        StatusText.Text = status;
        var clamped = Math.Clamp(percent, 0, 100);
        PercentText.Text = $"{clamped}%";
        ProgressFillColumn.Width = new GridLength(clamped, GridUnitType.Star);
        ProgressRestColumn.Width = new GridLength(100 - clamped, GridUnitType.Star);
    }

    public void AllowClose() => closeConfirmed = true;

    public async Task CloseAnimatedAsync()
    {
        if (SplashSeason.HoldUntilEscape)
            await WaitForEscapeAsync();

        AllowClose();
        var closed = new TaskCompletionSource();
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) =>
        {
            Close();
            closed.TrySetResult();
        };
        BeginAnimation(OpacityProperty, fade);
        await closed.Task;
    }

    Task WaitForEscapeAsync()
    {
        escapeTcs = new TaskCompletionSource();
        SetProgress("Press ESC to close the splash…", 100);
        Activate();
        Focus();
        return escapeTcs.Task;
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || escapeTcs is null)
            return;

        e.Handled = true;
        escapeTcs.TrySetResult();
    }

    // Under the opaque gold frame the content edge must sit inside the stroke,
    // otherwise its anti-aliased edge shows as a dark rim outside the gold.
    void OnChromeClipSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var inset = christmas ? SplashChristmas.FrameStrokeThickness - 0.5 : 0;
        ChromeClip.Clip = new RectangleGeometry(
            new Rect(inset, inset,
                Math.Max(0, ChromeClip.ActualWidth - 2 * inset),
                Math.Max(0, ChromeClip.ActualHeight - 2 * inset)),
            ChromeCornerRadius - inset,
            ChromeCornerRadius - inset);
    }

    // Blocks Alt+F4: the splash only closes through CloseAnimatedAsync.
    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!closeConfirmed)
            e.Cancel = true;
    }

    static string BuildVersionFooter()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        var text = version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        return $"Version {text}  •  © {DateTime.Now.Year} RunState";
    }
}
