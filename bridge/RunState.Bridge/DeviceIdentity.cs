namespace RunState.Bridge;

/// <summary>
/// Parses RunState READY/PONG banners. COM is never the device identity —
/// use ID= from the chip when present.
/// </summary>
public static class DeviceIdentity
{
    /// <summary>
    /// Strips READY/PONG prefix and optional STATE=… → e.g. "RunState/1.0 HW=MVP ID=AABB…"
    /// </summary>
    public static string ParseFirmwareBanner(string line)
    {
        if (line.StartsWith("READY ", StringComparison.Ordinal))
            return line["READY ".Length..].Trim();
        if (line.StartsWith("PONG ", StringComparison.Ordinal))
        {
            var rest = line["PONG ".Length..].Trim();
            var stateAt = rest.IndexOf(" STATE=", StringComparison.Ordinal);
            return stateAt > 0 ? rest[..stateAt].Trim() : rest;
        }
        return line;
    }

    public static bool IsRunStateBanner(string line) =>
        line.StartsWith("READY ", StringComparison.Ordinal)
        || line.StartsWith("PONG ", StringComparison.Ordinal);

    public static bool LooksLikeRunState(string firmwareOrBanner) =>
        firmwareOrBanner.Contains("RunState/", StringComparison.Ordinal);

    /// <summary>Extracts ID= value (stops at space). Null if missing.</summary>
    public static string? ParseDeviceId(string firmwareOrBanner)
    {
        const string marker = "ID=";
        var at = firmwareOrBanner.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0)
            return null;

        var start = at + marker.Length;
        var end = firmwareOrBanner.IndexOf(' ', start);
        var id = end < 0 ? firmwareOrBanner[start..] : firmwareOrBanner[start..end];
        id = id.Trim();
        return id.Length == 0 ? null : id;
    }

    /// <summary>
    /// Picks the first matching candidate. Prefer preferredId when set;
    /// otherwise first in list (caller should sort deterministically).
    /// </summary>
    public static string? SelectPort(
        IReadOnlyList<(string Port, string DeviceId)> verified,
        string? preferredId)
    {
        if (verified.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            foreach (var row in verified)
            {
                if (string.Equals(row.DeviceId, preferredId, StringComparison.OrdinalIgnoreCase))
                    return row.Port;
            }
        }

        return verified[0].Port;
    }
}
