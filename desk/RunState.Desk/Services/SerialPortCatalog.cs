using System.IO.Ports;
using System.Management;
using System.Text.RegularExpressions;

namespace RunState.Desk.Services;

/// <summary>
/// Lists COM ports with USB/PnP descriptions. Marks ports that look like ESP32 USB-UART
/// (CP210x, CH340, FTDI, Espressif) without opening the port.
/// </summary>
public static class SerialPortCatalog
{
    static readonly Regex ComInName = new(@"\((COM\d+)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // VID or description fragments commonly used by ESP32 DevKit / USB-UART bridges.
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

    public static object[] List()
    {
        var names = SerialPort.GetPortNames()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var descriptions = QueryDescriptions();
        return names.Select(port =>
        {
            descriptions.TryGetValue(port, out var description);
            description ??= "";
            var likelyEsp = IsLikelyEsp(description);
            return new
            {
                port,
                description,
                likelyEsp,
            };
        }).ToArray();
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
                var description = string.IsNullOrWhiteSpace(pnp) ? name : $"{name} [{pnp}]";
                map[port] = description;
            }
        }
        catch
        {
            // WMI can be unavailable — ports still list by name without ESP hints.
        }

        return map;
    }
}
