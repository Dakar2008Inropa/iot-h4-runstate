using System.IO;
using Microsoft.Data.Sqlite;

namespace RunState.Desk.Services;

/// <summary>Reads recent Bridge traffic rows from %LocalAppData%\RunState\traffic.db.</summary>
public static class TrafficLogReader
{
    public static IReadOnlyList<object> ReadRecent(int limit = 50)
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RunState", "traffic.db");

        if (!File.Exists(path))
            return Array.Empty<object>();

        if (limit < 1) limit = 1;
        if (limit > 500) limit = 500;

        using var db = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
        db.Open();

        using var cmd = db.CreateCommand();
        cmd.CommandText =
            "SELECT ts, dir, line, source FROM traffic ORDER BY rowid DESC LIMIT $n;";
        cmd.Parameters.AddWithValue("$n", limit);

        var rows = new List<object>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            rows.Add(new
            {
                ts = r.GetString(0),
                dir = r.GetString(1),
                line = r.GetString(2),
                source = r.IsDBNull(3) ? null : r.GetString(3),
            });
        }

        rows.Reverse(); // oldest → newest for the UI
        return rows;
    }
}
