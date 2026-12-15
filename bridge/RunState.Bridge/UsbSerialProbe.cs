using System.IO.Ports;
using System.Management;
using System.Text.RegularExpressions;

namespace RunState.Bridge;

/// <summary>
/// Lists COM ports; marks USB-UART adapters that often sit in front of ESP32.
/// VID/PID alone is not proof of RunState — protocol verify is required.
/// </summary>
public static class UsbSerialProbe
{
    static readonly Regex ComInName = new(@"\((COM\d+)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly string[] EspMarkers =
    [
        "VID_10C4", // Silicon Labs CP210x
        "VID_1A86", // WCH CH340
        "VID_0403", // FTDI
        "VID_303A", // Espressif
        "CP210",
        "CH340",
        "CH910",
        "FT232",
        "FTDI",
        "ESP32",
        "ESPRESSIF",
        "USB JTAG",
        "USB-SERIAL",
        "USB SERIAL",
    ];

    public readonly record struct Candidate(string Port, string Description, bool LikelyEsp);

    /// <summary>Likely ESP first, then port name. Deterministic.</summary>
    public static List<Candidate> ListCandidates()
    {
        var names = SerialPort.GetPortNames()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var descriptions = QueryDescriptions();
        var list = new List<Candidate>(names.Length);
        foreach (var port in names)
        {
            descriptions.TryGetValue(port, out var description);
            description ??= "";
            list.Add(new Candidate(port, description, IsLikelyEsp(description)));
        }

        return list
            .OrderByDescending(c => c.LikelyEsp)
            .ThenBy(c => c.Port, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static bool IsLikelyEsp(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return false;

        var upper = description.ToUpperInvariant();
        foreach (var marker in EspMarkers)
        {
            if (upper.Contains(marker, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    static Dictionary<string, string> QueryDescriptions()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'");
            foreach (ManagementObject obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString() ?? "";
                var pnp = obj["PNPDeviceID"]?.ToString() ?? "";
                var match = ComInName.Match(name);
                if (!match.Success)
                    continue;

                var port = match.Groups[1].Value.ToUpperInvariant();
                map[port] = string.IsNullOrWhiteSpace(pnp) ? name : $"{name} [{pnp}]";
            }
        }
        catch
        {
            // WMI optional — ports still listed by name.
        }

        return map;
    }
}
