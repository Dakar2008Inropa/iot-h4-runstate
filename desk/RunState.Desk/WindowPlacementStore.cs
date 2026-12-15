using System.IO;
using System.Text.Json;

namespace RunState.Desk;

internal sealed class WindowPlacementState
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

internal static class WindowPlacementStore
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RunState",
        "Desk",
        "window-placement.json");

    public static WindowPlacementState Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new WindowPlacementState();

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<WindowPlacementState>(json) ?? new WindowPlacementState();
        }
        catch
        {
            return new WindowPlacementState();
        }
    }

    public static void Save(WindowPlacementState state)
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(FilePath, JsonSerializer.Serialize(state, JsonOptions));
        }
        catch
        {
            // Placement is best-effort — never block close/exit.
        }
    }
}
