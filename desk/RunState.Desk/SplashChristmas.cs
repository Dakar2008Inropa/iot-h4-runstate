using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace RunState.Desk;

internal static class SplashChristmas
{
    internal const double FrameStrokeThickness = 3;

    // Fully opaque; a semi-transparent stroke lets the dark chrome show through as a black edge.
    static readonly Color GoldEdge = Color.FromRgb(0xC5, 0xA0, 0x59);

    public static void Apply(Image hero, Image logo, Image title, FrameworkElement featuresPanel, Border footerScrim, Shape frame)
    {
        hero.Source = LoadBitmap("SplashHero.Christmas.jpg");

        // Christmas logo is wider than tall; title keeps snow caps on top only.
        logo.Source = LoadBitmap("BrandLogo.Christmas.png");
        logo.Height = 128;
        logo.Margin = new Thickness(33, 48, 0, 0);
        title.Source = LoadBitmap("BrandTitle.Christmas.png");
        title.Width = 450;
        title.Margin = new Thickness(215, 61, 0, 0);

        footerScrim.Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x00, 0x00, 0x00));

        frame.Stroke = new SolidColorBrush(GoldEdge);
        frame.StrokeThickness = FrameStrokeThickness;

        ApplyGoldFeatureIcons(featuresPanel);
    }

    static void ApplyGoldFeatureIcons(FrameworkElement featuresPanel)
    {
        var iconStroke = new SolidColorBrush(Color.FromRgb(0x4A, 0x32, 0x14));
        var plateEdge = new SolidColorBrush(Color.FromRgb(0x8A, 0x6A, 0x2E));
        var separator = new SolidColorBrush(GoldEdge);
        var plate = new LinearGradientBrush { StartPoint = new Point(0.15, 0), EndPoint = new Point(0.85, 1) };
        plate.GradientStops.Add(new GradientStop(Color.FromRgb(0xE4, 0xC5, 0x7A), 0));
        plate.GradientStops.Add(new GradientStop(Color.FromRgb(0xC5, 0xA0, 0x59), 0.45));
        plate.GradientStops.Add(new GradientStop(Color.FromRgb(0x9A, 0x78, 0x35), 1));

        foreach (var path in EnumerateDescendants<Path>(featuresPanel))
        {
            path.Stroke = iconStroke;
            path.StrokeThickness = 2.0;
        }

        foreach (var border in EnumerateDescendants<Border>(featuresPanel))
        {
            if (border.Width <= 2)
            {
                border.Background = separator;
                continue;
            }

            if (border.Width < 40)
                continue;

            border.Background = plate;
            border.BorderBrush = plateEdge;
            border.BorderThickness = new Thickness(1.5);
            border.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 6, ShadowDepth = 1.5, Direction = 270, Opacity = 0.45 };
        }
    }

    static IEnumerable<T> EnumerateDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
            yield return match;

        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject node)
                continue;

            foreach (var nested in EnumerateDescendants<T>(node))
                yield return nested;
        }
    }

    static BitmapImage LoadBitmap(string assetName)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri($"pack://application:,,,/Assets/{assetName}");
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
