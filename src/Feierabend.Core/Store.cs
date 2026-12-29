using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Feierabend.Core;

/// <summary>Everything is in one SQLite file. Each change is saved right away, a whole day at a time.</summary>
public sealed class Store : IDisposable
{
    public const int BackupsKept = 14;
    private readonly SqliteConnection _db;

    public Store(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        try
        {
            Open();
        }
        catch
        {
            _db.Dispose(); // or the file can't be put aside on Windows
            throw;
        }
    }

    private void Open()
    {
        _db.Open();
        Run("PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON;");
        var version = Convert.ToInt32(Scalar("PRAGMA user_version"), CultureInfo.InvariantCulture);
        if (version > 5)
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
                INSERT INTO project (id, name, color) VALUES (0, 'General', '#62747C');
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
        if (version < 3)
            Run("""
                BEGIN;
                CREATE TABLE absence (date TEXT PRIMARY KEY, kind TEXT NOT NULL, half INTEGER NOT NULL);
                CREATE TABLE correction (id INTEGER PRIMARY KEY, date TEXT NOT NULL, minutes INTEGER NOT NULL, note TEXT NOT NULL);
                UPDATE project SET color = '#62747C' WHERE id = 0;
                PRAGMA user_version = 3;
                COMMIT;
                """);
        if (version < 4)
            Run("""
                BEGIN;
                CREATE TABLE connector (id INTEGER PRIMARY KEY AUTOINCREMENT, settings TEXT NOT NULL);
                CREATE TABLE sent_to (connector INTEGER NOT NULL, date TEXT NOT NULL, revision TEXT NOT NULL, PRIMARY KEY (connector, date));
                -- What was sent before there were connectors belongs to 0, until the first one is set up.
                INSERT INTO sent_to SELECT 0, date, revision FROM sent;
                DROP TABLE sent;
                -- days that are right without a break
                CREATE TABLE no_break (date TEXT PRIMARY KEY);
                PRAGMA user_version = 4;
                COMMIT;
                """);
        if (version < 5)
            Run("""
                BEGIN;
                CREATE TABLE project_group (id INTEGER PRIMARY KEY, name TEXT NOT NULL);
                ALTER TABLE project ADD COLUMN icon TEXT NOT NULL DEFAULT '';
                ALTER TABLE project ADD COLUMN project_group INTEGER REFERENCES project_group(id) ON DELETE SET NULL;
                -- pictures of your own, small PNGs; the key is what is after "picture:" in an icon
                CREATE TABLE picture (key TEXT PRIMARY KEY, png BLOB NOT NULL);
                PRAGMA user_version = 5;
                COMMIT;
                """);
    }

    /// <summary>Throws when the file is damaged somewhere. A few milliseconds, since the data is small.</summary>
    public void Check()
    {
        if (Scalar("PRAGMA quick_check(1)") is not "ok")
            throw new SqliteException("The data is damaged.", 11);
    }

    /// <summary>A copy in memory that is gone when it is disposed of.</summary>
    public Store Copy()
    {
        var copy = new Store(":memory:");
        _db.BackupDatabase(copy._db);
        return copy;
    }

    public Day LoadDay(DateOnly date)
    {
        var day = new Day(date);
        foreach (var (came, left) in Rows("SELECT came, gone FROM day WHERE date = $d", r => (r.GetInt32(0), Number(r, 1)), ("$d", Text(date))))
            (day.Came, day.Left) = (came, left);
        day.Blocks.AddRange(Rows("SELECT project, start, stop FROM block WHERE date = $d ORDER BY start", r => new Block(r.GetInt32(0), r.GetInt32(1), Number(r, 2)), ("$d", Text(date))));
        return day;
    }

    /// <summary>All saved days of a period at once. Days without times are left out.</summary>
    public IReadOnlyList<Day> LoadDays(DateOnly from, DateOnly to)
    {
        var period = new[] { ("$a", (object)Text(from)), ("$b", Text(to)) };
        var days = Rows("SELECT date, came, gone FROM day WHERE date BETWEEN $a AND $b", r => new Day(Date(r.GetString(0))) { Came = r.GetInt32(1), Left = Number(r, 2) }, period).ToDictionary(d => d.Date);
        foreach (var (date, block) in Rows("SELECT date, project, start, stop FROM block WHERE date BETWEEN $a AND $b ORDER BY date, start", r => (Date(r.GetString(0)), new Block(r.GetInt32(1), r.GetInt32(2), Number(r, 3))), period))
            days[date].Blocks.Add(block);
        return [.. days.Values];
    }

    public DateOnly? FirstDay() => Scalar("SELECT min(date) FROM day") is string s ? Date(s) : null;

    public Dictionary<DateOnly, Absence> LoadAbsences() =>
        Rows("SELECT date, kind, half FROM absence", r => (Date: Date(r.GetString(0)), Absence: new Absence(Enum.Parse<AbsenceKind>(r.GetString(1)), r.GetBoolean(2)))).ToDictionary(a => a.Date, a => a.Absence);

    public void SaveAbsences(IEnumerable<(DateOnly Date, Absence? Absence)> days)
    {
        using var change = _db.BeginTransaction();
        foreach (var (date, absence) in days)
        {
            Run("DELETE FROM absence WHERE date = $d", ("$d", Text(date)));
            if (absence is { } a)
                Run("INSERT INTO absence (date, kind, half) VALUES ($d, $k, $h)", ("$d", Text(date)), ("$k", a.Kind.ToString()), ("$h", a.Half));
        }
        change.Commit();
    }

    public IReadOnlyList<Correction> LoadCorrections() =>
        Rows("SELECT id, date, minutes, note FROM correction ORDER BY date, id", r => new Correction(r.GetInt32(0), Date(r.GetString(1)), r.GetInt32(2), r.GetString(3)));

    /// <summary>An id of 0 gets a new one.</summary>
    public int AddCorrection(Correction c) =>
        Convert.ToInt32(Scalar("INSERT INTO correction (id, date, minutes, note) VALUES ($i, $d, $m, $n) RETURNING id",
            ("$i", c.Id == 0 ? DBNull.Value : c.Id), ("$d", Text(c.Date)), ("$m", c.Minutes), ("$n", c.Note)), CultureInfo.InvariantCulture);

    public void RemoveCorrection(int id) => Run("DELETE FROM correction WHERE id = $i", ("$i", id));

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
        var centres = Rows("SELECT project, valid_from, code FROM cost_centre ORDER BY valid_from", r => (Project: r.GetInt32(0), Centre: new CostCentre(Date(r.GetString(1)), r.GetString(2))));
        return Rows("SELECT id, name, color, archived, icon, project_group FROM project ORDER BY id <> 0, name COLLATE NOCASE",
            r => new Project(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), [.. centres.Where(c => c.Project == r.GetInt32(0)).Select(c => c.Centre)], r.GetString(4), Number(r, 5)));
    }

    public int AddProject(string name, string color) =>
        Convert.ToInt32(Scalar("INSERT INTO project (name, color) VALUES ($n, $c) RETURNING id", ("$n", name), ("$c", color)), CultureInfo.InvariantCulture);

    public void SaveProject(Project p)
    {
        using var change = _db.BeginTransaction();
        Run("UPDATE project SET name = $n, color = $c, archived = $a, icon = $s, project_group = $g WHERE id = $i",
            ("$n", p.Name), ("$c", p.Color), ("$a", p.Archived), ("$s", p.Icon), ("$g", (object?)p.Group ?? DBNull.Value), ("$i", p.Id));
        Run("DELETE FROM picture WHERE $x || key NOT IN (SELECT icon FROM project)", ("$x", Project.PicturePrefix));
        Run("DELETE FROM cost_centre WHERE project = $i", ("$i", p.Id));
        foreach (var c in p.CostCentres)
            Run("INSERT INTO cost_centre (project, valid_from, code) VALUES ($i, $f, $c)", ("$i", p.Id), ("$f", Text(c.From)), ("$c", c.Code));
        change.Commit();
    }

    public IReadOnlyList<ProjectGroup> LoadGroups() => Rows("SELECT id, name FROM project_group ORDER BY name COLLATE NOCASE", r => new ProjectGroup(r.GetInt32(0), r.GetString(1)));
    public int AddGroup(string name) => Convert.ToInt32(Scalar("INSERT INTO project_group (name) VALUES ($n) RETURNING id", ("$n", name)), CultureInfo.InvariantCulture);
    public void RenameGroup(int id, string name) => Run("UPDATE project_group SET name = $n WHERE id = $i", ("$n", name), ("$i", id));
    /// <summary>Its projects stay and are in no group then.</summary>
    public void RemoveGroup(int id) => Run("DELETE FROM project_group WHERE id = $i", ("$i", id));

    public byte[]? Picture(string key) => Scalar("SELECT png FROM picture WHERE key = $k", ("$k", key)) as byte[];
    /// <summary>It is kept as long as a project uses it.</summary>
    public void SavePicture(string key, byte[] png) => Run("INSERT OR IGNORE INTO picture (key, png) VALUES ($k, $p)", ("$k", key), ("$p", png));

    public List<(int Id, string Settings)> LoadConnectors() => Rows("SELECT id, settings FROM connector ORDER BY id", r => (r.GetInt32(0), r.GetString(1)));

    /// <summary>Its number, which is new for a connector with 0. The first one takes over what was sent before there were any.</summary>
    public int SaveConnector(int id, string settings)
    {
        using var change = _db.BeginTransaction();
        if (id != 0)
            Run("UPDATE connector SET settings = $s WHERE id = $i", ("$s", settings), ("$i", id));
        else
        {
            id = Convert.ToInt32(Scalar("INSERT INTO connector (settings) VALUES ($s) RETURNING id", ("$s", settings)), CultureInfo.InvariantCulture);
            Run("UPDATE sent_to SET connector = $i WHERE connector = 0", ("$i", id));
        }
        change.Commit();
        return id;
    }

    public void RemoveConnector(int id)
    {
        using var change = _db.BeginTransaction();
        Run("DELETE FROM connector WHERE id = $i", ("$i", id));
        Run("DELETE FROM sent_to WHERE connector = $i", ("$i", id));
        change.Commit();
    }

    /// <summary>What a connector was given last, per day.</summary>
    public Dictionary<DateOnly, string> LoadSent(int connector) =>
        Rows("SELECT date, revision FROM sent_to WHERE connector = $c", r => (Date: Date(r.GetString(0)), Revision: r.GetString(1)), ("$c", connector)).ToDictionary(s => s.Date, s => s.Revision);

    /// <summary>A day without a revision counts as not sent.</summary>
    public void SaveSent(int connector, IEnumerable<(DateOnly Date, string? Revision)> days)
    {
        using var change = _db.BeginTransaction();
        foreach (var (date, revision) in days)
        {
            Run("DELETE FROM sent_to WHERE connector = $c AND date = $d", ("$c", connector), ("$d", Text(date)));
            if (revision is not null)
                Run("INSERT INTO sent_to (connector, date, revision) VALUES ($c, $d, $r)", ("$c", connector), ("$d", Text(date)), ("$r", revision));
        }
        change.Commit();
    }

    public HashSet<DateOnly> LoadNoBreak() => [.. Rows("SELECT date FROM no_break", r => Date(r.GetString(0)))];
    public void SaveNoBreak(DateOnly date) => Run("INSERT OR IGNORE INTO no_break (date) VALUES ($d)", ("$d", Text(date)));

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
        // Under its final name only once it is whole, or half a copy on a full disk would count as the backup of the day.
        var half = file + ".new";
        File.Delete(half);
        Run("VACUUM INTO $f", ("$f", half));
        File.Move(half, file);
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

    private List<T> Rows<T>(string sql, Func<SqliteDataReader, T> row, params (string, object)[] values)
    {
        using var command = Command(sql, values);
        using var reader = command.ExecuteReader();
        var result = new List<T>();
        while (reader.Read())
            result.Add(row(reader));
        return result;
    }
}
