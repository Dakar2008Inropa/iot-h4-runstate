namespace RunState.Desk;

internal static class SplashSeason
{
    // Set to true to preview the Christmas splash outside December.
    public static readonly bool ForcePreview = false;

    // Set to true to preview the normal splash during December.
    public static readonly bool ForceNormalPreview = false;

    public static readonly bool HoldSplashUntilEscape = false;

    public static bool HoldUntilEscape => HoldSplashUntilEscape || ForcePreview;

    public static bool IsChristmasActive(DateTime? now = null)
    {
        if (ForceNormalPreview)
            return false;

        if (ForcePreview)
            return true;

        var date = now ?? DateTime.Now;
        return date.Month == 12;
    }
}
