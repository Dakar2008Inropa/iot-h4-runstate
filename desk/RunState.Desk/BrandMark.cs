using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RunState.Desk;

internal static class BrandMark
{
    static readonly Uri NormalLogoUri = new("pack://application:,,,/Assets/BrandLogo.png");
    static readonly Uri ChristmasLogoUri = new("pack://application:,,,/Assets/BrandLogo.Christmas.png");
    static readonly Uri NormalTitleUri = new("pack://application:,,,/Assets/BrandTitle.png");
    static readonly Uri ChristmasTitleUri = new("pack://application:,,,/Assets/BrandTitle.Christmas.png");

    public static ImageSource LoadLogo(int decodePixelHeight = 0)
        => Load(SplashSeason.IsChristmasActive() ? ChristmasLogoUri : NormalLogoUri, decodePixelHeight);

    public static ImageSource LoadTitle(int decodePixelHeight = 0)
        => Load(SplashSeason.IsChristmasActive() ? ChristmasTitleUri : NormalTitleUri, decodePixelHeight);

    static ImageSource Load(Uri uri, int decodePixelHeight)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = uri;
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        if (decodePixelHeight > 0)
            bmp.DecodePixelHeight = decodePixelHeight;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
}
