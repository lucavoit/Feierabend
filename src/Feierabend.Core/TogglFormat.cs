using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Feierabend.Core;

/// <summary>
/// Days, entries and projects with the field names of the Toggl Track API, so that a program written for Toggl needs few changes.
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

    public sealed record Booked(string? CostCentre, long Duration);
    public sealed record DayOut(string Date, string Start, string Stop, long Duration, IReadOnlyList<Entry> TimeEntries, IReadOnlyList<Pause> Breaks, IReadOnlyList<Total> Totals, IReadOnlyList<Booked> CostCentres, string Revision, string Status, bool Ready);

    public object Projects() => tracker.Projects
        .Select(p => new { Id = ProjectId(p.Id), WorkspaceId = Workspace, p.Name, p.Color, Active = !p.Archived, CostCentre = p.CostCentreOn(tracker.Today) }).ToList();

    /// <summary>The entries of a period, newest first like in Toggl. General time is an entry too.</summary>
    public IReadOnlyList<Entry> Entries(DateOnly from, DateOnly to)
    {
        var result = new List<Entry>();
        for (var date = from; date <= to && date <= tracker.Today; date = date.AddDays(1))
            result.AddRange(EntriesOn(date).Select(e => e.Entry));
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

    private IEnumerable<(int From, Entry Entry)> EntriesOn(DateOnly date) => EntriesOf(date, Work(date));

    private IEnumerable<(int From, Entry Entry)> EntriesOf(DateOnly date, IEnumerable<Segment> work) => work.Select(s =>
    {
        var p = tracker.Find(s.Project);
        var (stop, duration) = Ending(date, s);
        return (s.From, new Entry(Id(date, s), Workspace, ProjectId(p.Id), p.Name, p.Color, !p.Archived, p.CostCentreOn(date), "", Utc(date, s.From), stop, duration, false, true, [], [], null, User));
    });

    /// <summary>Finished days with their breaks as a list of their own, and totals per project with the chosen rounding.</summary>
    public IReadOnlyList<DayOut> Days(DateOnly from, DateOnly to, Connector connector)
    {
        var ready = exporter.Lines(connector).Where(l => l.CanSend).Select(l => l.Date).ToHashSet();
        return Days(exporter.Days(from, to, connector), d => ready.Contains(d.Date));
    }

    /// <summary>What a connector should enter now, oldest day first.</summary>
    public IReadOnlyList<DayOut> Ready(Connector connector) => Days(exporter.Lines(connector).Where(l => l.CanSend).Select(l => l.Day!), _ => true);

    private List<DayOut> Days(IEnumerable<ExportDay> days, Func<ExportDay, bool> ready) => [.. days.Select(d =>
    {
        var (came, left) = (d.Times.Came!.Value, d.Times.Left!.Value);
        var segments = d.Times.Segments(left);
        var breaks = segments.Where(s => s.Project == Project.Break).Select(s => new Pause(Id(d.Date, s), Utc(d.Date, s.From), Ending(d.Date, s).Stop, s.Minutes * 60L));
        return new DayOut(Text(d.Date), Utc(d.Date, came), Utc(d.Date, left), d.Times.Worked(left) * 60L, [.. EntriesOf(d.Date, segments.Where(s => s.Project != Project.Break)).Select(e => e.Entry)], [.. breaks],
            [.. d.Entries.Select(e => new Total(ProjectId(e.Project.Id), e.Project.Name, e.CostCentre, e.Minutes * 60L))],
            [.. d.Entries.GroupBy(e => e.CostCentre).Select(g => new Booked(g.Key, g.Sum(e => e.Minutes) * 60L))], d.Revision, d.Status.ToString().ToLowerInvariant(), ready(d));
    })];

    /// <summary>For a file. Whatever is in it was meant to be.</summary>
    public string DaysAsJson(IEnumerable<ExportDay> days) => JsonSerializer.Serialize(Days(days, _ => true), Json);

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

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
