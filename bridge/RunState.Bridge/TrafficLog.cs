using Microsoft.Data.Sqlite;

namespace RunState.Bridge;

/// <summary>Append-only SQLite log of serial tx/rx lines.</summary>
public sealed class TrafficLog : IDisposable
{
    readonly SqliteConnection _db;

    public TrafficLog()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RunState");
        Directory.CreateDirectory(dir);

        _db = new SqliteConnection($"Data Source={Path.Combine(dir, "traffic.db")}");
        _db.Open();
        using var cmd = _db.CreateCommand();
        cmd.CommandText =
            "CREATE TABLE IF NOT EXISTS traffic (ts TEXT, dir TEXT, line TEXT, source TEXT);";
        cmd.ExecuteNonQuery();
    }

    public void Write(string dir, string line, string? source = null)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "INSERT INTO traffic (ts, dir, line, source) VALUES ($ts, $dir, $line, $src);";
        cmd.Parameters.AddWithValue("$ts", DateTime.UtcNow.ToString("o"));
        cmd.Parameters.AddWithValue("$dir", dir);
        cmd.Parameters.AddWithValue("$line", line);
        cmd.Parameters.AddWithValue("$src", (object?)source ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void Dispose() => _db.Dispose();
}
