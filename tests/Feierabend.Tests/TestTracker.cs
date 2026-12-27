using Feierabend.Core;

namespace Feierabend.Tests;

/// <summary>A tracker on a file of its own, with a clock the test moves.</summary>
internal sealed class TestTracker : TimeProvider, IDisposable
{
    public static readonly DateOnly Thursday = new(2027, 1, 14);
    private readonly string _folder = Directory.CreateTempSubdirectory("feierabend-").FullName;
    private DateTime _now = Thursday.ToDateTime(new(8, 0));

    public TestTracker()
    {
        Store = new(File);
        Store.SaveSetting("language", "English"); // not that of the computer
        Tracker = new(Store, this);
    }

    public string Folder => _folder;
    public string File => Path.Combine(_folder, "feierabend.db");
    public Store Store { get; private set; }
    public Tracker Tracker { get; private set; }

    public void At(string time, int days = 0) => _now = Thursday.AddDays(days).ToDateTime(TimeOnly.Parse(time));

    public void Restart()
    {
        Store.Dispose();
        Store = new(File);
        Tracker = new(Store, this);
    }

    /// <summary>"08:00-12:00 A, 12:00-12:30 break"; G is General.</summary>
    public string Show(DateOnly? date = null) => string.Join(", ", Tracker[date ?? Thursday].Segments(Tracker.NowOn(date ?? Thursday))
        .Select(s => $"{TimeText.Clock(s.From)}-{(s.Running ? "" : TimeText.Clock(s.To))} {(s.Project == Project.Break ? "break" : s.Project == 0 ? "G" : Tracker.Find(s.Project).Name)}"));

    public Segment Seg(int index, DateOnly? date = null) => Tracker[date ?? Thursday].Segments(Tracker.NowOn(date ?? Thursday))[index];

    public override DateTimeOffset GetUtcNow() => new(_now, TimeSpan.Zero);
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public void Dispose()
    {
        Store.Dispose();
        Directory.Delete(_folder, true);
    }
}
