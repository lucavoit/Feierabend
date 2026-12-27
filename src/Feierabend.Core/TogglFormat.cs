using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Feierabend.Core;

/// <summary>
/// Days, entries and projects in the shape of the Toggl Track API v9, so that a program written for Toggl can read them.
/// Fields Toggl doesn't have: cost_centre, and everything about days and breaks.
/// </summary>
public sealed class TogglFormat(Tracker tracker, Exporter exporter)
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true, WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>There is one user and one workspace. Ids start at 1, since many programs take 0 for "none".</summary>
    public const int User = 1, Workspace = 1;

    public static int ProjectId(int project) => project + 1;

    public sealed record Entry(long Id, int WorkspaceId, int ProjectId, string ProjectName, string ProjectColor, bool ProjectActive, string? CostCentre, string Description, string Start, string? Stop, long Duration,
        bool Billable, bool Duronly, IReadOnlyList<string> Tags, IReadOnlyList<int> TagIds, int? TaskId, int UserId);

    public sealed record Pause(long Id, string Start, string? Stop, long Duration);
    public sealed record Total(int ProjectId, string ProjectName, string? CostCentre, long Duration);

    public sealed record DayOut(string Date, string Start, string Stop, long Duration, IReadOnlyList<Entry> TimeEntries, IReadOnlyList<Pause> Breaks, IReadOnlyList<Total> Totals, string Revision, string Status);

    public object Me() => new { Id = User, DefaultWorkspaceId = Workspace, Fullname = "Feierabend", Timezone = Zone(), BeginningOfWeek = 1 };

    public object Workspaces() => new[] { new { Id = Workspace, Name = "Feierabend" } };

    public object Projects(bool archivedToo) => tracker.Projects.Where(p => archivedToo || !p.Archived)
        .Select(p => new { Id = ProjectId(p.Id), WorkspaceId = Workspace, p.Name, p.Color, Active = !p.Archived, CostCentre = p.CostCentreOn(tracker.Today) }).ToList();

    /// <summary>The entries that start in the period, newest first like in Toggl. General time is an entry too.</summary>
    public IReadOnlyList<Entry> Entries(DateTime from, DateTime before)
    {
        var result = new List<Entry>();
        for (var date = Max(DateOnly.FromDateTime(from), tracker.Today.AddYears(-10)); date <= tracker.Today && date.ToDateTime(TimeOnly.MinValue) < before; date = date.AddDays(1))
            result.AddRange(EntriesOn(date).Where(e => date.ToDateTime(TimeOnly.MinValue).AddMinutes(e.From) is var start && start >= from && start < before).Select(e => e.Entry));
        result.Reverse();
        return result;
    }

    public Entry? Current() => tracker.Status == Status.Working ? EntriesOn(tracker.Today).Select(e => e.Entry).LastOrDefault(e => e.Stop is null) : null;

    /// <summary>Everything but breaks. What was started in this very minute has no length yet, but it is running.</summary>
    private IEnumerable<Segment> Work(DateOnly date)
    {
        var work = tracker[date].Segments(tracker.NowOn(date)).Where(s => s.Project != Project.Break).ToList();
        if (date == tracker.Today && tracker.Running is { } running && tracker.RunningSince is { } since && !work.Any(s => s.Running))
            work.Add(new(running, since, since, true));
        return work;
    }

    private IEnumerable<(int From, Entry Entry)> EntriesOn(DateOnly date) => Work(date).Select(s =>
    {
        var p = tracker.Find(s.Project);
        var (stop, duration) = Ending(date, s);
        return (s.From, new Entry(Id(date, s), Workspace, ProjectId(p.Id), p.Name, p.Color, !p.Archived, p.CostCentreOn(date), "", Utc(date, s.From), stop, duration, false, true, [], [], null, User));
    });

    /// <summary>Finished days with their breaks as a list of their own, and totals per project with the chosen rounding.</summary>
    public IReadOnlyList<DayOut> Days(DateOnly from, DateOnly before) => [.. exporter.Days(from, before.AddDays(-1)).Select(d =>
    {
        var day = tracker[d.Date];
        var breaks = day.Segments(day.Left!.Value).Where(s => s.Project == Project.Break).Select(s => new Pause(Id(d.Date, s), Utc(d.Date, s.From), Ending(d.Date, s).Stop, s.Minutes * 60L));
        return new DayOut(Text(d.Date), Utc(d.Date, day.Came!.Value), Utc(d.Date, day.Left.Value), day.Worked(day.Left.Value) * 60L, [.. EntriesOn(d.Date).Select(e => e.Entry)], [.. breaks],
            [.. d.Entries.Select(e => new Total(ProjectId(e.Project.Id), e.Project.Name, e.CostCentre, e.Minutes * 60L))], d.Revision, d.Status.ToString().ToLowerInvariant());
    })];

    public string DaysAsJson(DateOnly from, DateOnly before) => JsonSerializer.Serialize(Days(from, before), Json);

    /// <summary>A running entry has no stop and a duration of -1, like in Toggl.</summary>
    private (string? Stop, long Duration) Ending(DateOnly date, Segment s) => s.Running ? (null, -1) : (Utc(date, s.To), s.Minutes * 60L);

    /// <summary>Stays the same as long as the entry starts at the same time.</summary>
    private static long Id(DateOnly date, Segment s) => date.DayNumber * 10_000L + s.From;

    private string Utc(DateOnly date, int minute)
    {
        var local = date.ToDateTime(TimeOnly.MinValue).AddMinutes(minute);
        if (tracker.Zone.IsInvalidTime(local)) // the hour that is skipped in spring
            local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, tracker.Zone).ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture);
    }

    private string Zone() => TimeZoneInfo.TryConvertWindowsIdToIanaId(tracker.Zone.Id, out var name) ? name : tracker.Zone.Id;
    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
}
