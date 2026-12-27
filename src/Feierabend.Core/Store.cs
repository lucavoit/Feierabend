using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Feierabend.Core;

/// <summary>Everything is in one SQLite file. Each change is saved right away, a whole day at a time.</summary>
public sealed class Store : IDisposable
{
    private const int BackupsKept = 14;
    private readonly SqliteConnection _db;

    public Store(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        _db.Open();
        Run("PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON;");
        var version = Convert.ToInt32(Scalar("PRAGMA user_version"), CultureInfo.InvariantCulture);
        if (version > 2)
            throw new InvalidOperationException("This data was written by a newer version of Feierabend. Please update the app.");
        if (version < 1)
            Run("""
                BEGIN;
                CREATE TABLE project (id INTEGER PRIMARY KEY, name TEXT NOT NULL, color TEXT NOT NULL, archived INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE cost_centre (project INTEGER NOT NULL REFERENCES project(id), valid_from TEXT NOT NULL, code TEXT NOT NULL, PRIMARY KEY (project, valid_from));
                CREATE TABLE day (date TEXT PRIMARY KEY, came INTEGER NOT NULL, gone INTEGER);
                -- project -1 is a break
                CREATE TABLE block (date TEXT NOT NULL REFERENCES day(date) ON DELETE CASCADE, project INTEGER NOT NULL, start INTEGER NOT NULL, stop INTEGER, PRIMARY KEY (date, start));
                CREATE TABLE setting (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                INSERT INTO project (id, name, color) VALUES (0, 'General', '#8A7A8C');
                PRAGMA user_version = 1;
                COMMIT;
                """);
        if (version < 2)
            Run("""
                BEGIN;
                CREATE TABLE sent (date TEXT PRIMARY KEY, revision TEXT NOT NULL);
                PRAGMA user_version = 2;
                COMMIT;
                """);
    }

    public Day LoadDay(DateOnly date)
    {
        var day = new Day(date);
        using (var r = Read("SELECT came, gone FROM day WHERE date = $d", ("$d", Text(date))))
        {
            if (!r.Read())
                return day;
            (day.Came, day.Left) = (r.GetInt32(0), Number(r, 1));
        }
        using var blocks = Read("SELECT project, start, stop FROM block WHERE date = $d ORDER BY start", ("$d", Text(date)));
        while (blocks.Read())
            day.Blocks.Add(new(blocks.GetInt32(0), blocks.GetInt32(1), Number(blocks, 2)));
        return day;
    }

    public void SaveDays(params IEnumerable<Day> days)
    {
        using var change = _db.BeginTransaction();
        foreach (var day in days)
        {
            var date = ("$d", (object)Text(day.Date));
            Run("DELETE FROM day WHERE date = $d", date);
            if (day.Came is not { } came)
                continue;
            Run("INSERT INTO day (date, came, gone) VALUES ($d, $c, $g)", date, ("$c", came), ("$g", (object?)day.Left ?? DBNull.Value));
            foreach (var b in day.Blocks)
                Run("INSERT INTO block (date, project, start, stop) VALUES ($d, $p, $a, $b)", date, ("$p", b.Project), ("$a", b.From), ("$b", (object?)b.To ?? DBNull.Value));
        }
        change.Commit();
    }

    /// <summary>The last day before <paramref name="today"/> without a clock-out.</summary>
    public DateOnly? OpenDayBefore(DateOnly today) =>
        Scalar("SELECT max(date) FROM day WHERE gone IS NULL AND date < $d", ("$d", Text(today))) is string s ? Date(s) : null;

    public IReadOnlyList<Project> LoadProjects()
    {
        var centres = new List<(int Project, CostCentre Centre)>();
        using (var r = Read("SELECT project, valid_from, code FROM cost_centre ORDER BY valid_from"))
            while (r.Read())
                centres.Add((r.GetInt32(0), new(Date(r.GetString(1)), r.GetString(2))));
        var result = new List<Project>();
        using var p = Read("SELECT id, name, color, archived FROM project ORDER BY id <> 0, name COLLATE NOCASE");
        while (p.Read())
        {
            var id = p.GetInt32(0);
            result.Add(new(id, p.GetString(1), p.GetString(2), p.GetBoolean(3), [.. centres.Where(c => c.Project == id).Select(c => c.Centre)]));
        }
        return result;
    }

    public int AddProject(string name, string color) =>
        Convert.ToInt32(Scalar("INSERT INTO project (name, color) VALUES ($n, $c) RETURNING id", ("$n", name), ("$c", color)), CultureInfo.InvariantCulture);

    public void SaveProject(Project p)
    {
        using var change = _db.BeginTransaction();
        Run("UPDATE project SET name = $n, color = $c, archived = $a WHERE id = $i", ("$n", p.Name), ("$c", p.Color), ("$a", p.Archived), ("$i", p.Id));
        Run("DELETE FROM cost_centre WHERE project = $i", ("$i", p.Id));
        foreach (var c in p.CostCentres)
            Run("INSERT INTO cost_centre (project, valid_from, code) VALUES ($i, $f, $c)", ("$i", p.Id), ("$f", Text(c.From)), ("$c", c.Code));
        change.Commit();
    }

    /// <summary>What was handed to the company system last, per day.</summary>
    public string? SentRevision(DateOnly date) => Scalar("SELECT revision FROM sent WHERE date = $d", ("$d", Text(date))) as string;

    public void SaveSent(IEnumerable<(DateOnly Date, string Revision)> days)
    {
        using var change = _db.BeginTransaction();
        foreach (var (date, revision) in days)
            Run("INSERT INTO sent (date, revision) VALUES ($d, $r) ON CONFLICT (date) DO UPDATE SET revision = $r", ("$d", Text(date)), ("$r", revision));
        change.Commit();
    }

    public string? Setting(string key) => Scalar("SELECT value FROM setting WHERE key = $k", ("$k", key)) as string;

    public void SaveSetting(string key, string value) =>
        Run("INSERT INTO setting (key, value) VALUES ($k, $v) ON CONFLICT (key) DO UPDATE SET value = $v", ("$k", key), ("$v", value));

    /// <summary>One copy per day. The oldest copies are deleted, never the data itself.</summary>
    public void Backup(string folder, DateOnly today)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"feierabend-{Text(today)}.db");
        if (File.Exists(file))
            return;
        Run("VACUUM INTO $f", ("$f", file));
        foreach (var old in Directory.GetFiles(folder, "feierabend-????-??-??.db").OrderDescending(StringComparer.Ordinal).Skip(BackupsKept))
            File.Delete(old);
    }

    public void Dispose() => _db.Dispose();

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DateOnly Date(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static int? Number(SqliteDataReader r, int column) => r.IsDBNull(column) ? null : r.GetInt32(column);

    private SqliteCommand Command(string sql, (string Name, object Value)[] values)
    {
        var command = _db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    private void Run(string sql, params (string, object)[] values)
    {
        using var command = Command(sql, values);
        command.ExecuteNonQuery();
    }

    private object? Scalar(string sql, params (string, object)[] values)
    {
        using var command = Command(sql, values);
        return command.ExecuteScalar();
    }

    private SqliteDataReader Read(string sql, params (string, object)[] values) => Command(sql, values).ExecuteReader();
}
