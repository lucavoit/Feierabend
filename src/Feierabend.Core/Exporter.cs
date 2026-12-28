using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using static Feierabend.Core.Texts;

namespace Feierabend.Core;

public enum SentStatus { New, Sent, Changed }

public sealed record ExportEntry(Project Project, string? CostCentre, int Minutes);

/// <summary>The hours of a finished day per project, rounded. The revision changes when its hours or cost centres do.</summary>
public sealed record ExportDay(DateOnly Date, IReadOnlyList<ExportEntry> Entries, string Revision, SentStatus Status, Day Times)
{
    public int Minutes => Entries.Sum(e => e.Minutes);
}

/// <summary>Where a day stands with a connector. Only <see cref="Ready"/> and <see cref="Changed"/> can be handed over.</summary>
public enum LineState
{
    Ready, Changed, Sent,
    /// <summary>A project of the day has no cost centre.</summary>
    Waits,
    /// <summary>A past day without a clock-out.</summary>
    Open,
    /// <summary>A workday without times or a day off.</summary>
    Missing,
    /// <summary>Today, still at work.</summary>
    Running,
    /// <summary>Today, which goes with the next export.</summary>
    Next,
}

public sealed record ExportLine(DateOnly Date, LineState State, ExportDay? Day, bool LacksBreak, IReadOnlyList<Project> NoCostCentre)
{
    public bool CanSend => State is LineState.Ready or LineState.Changed;
}

/// <summary>Hands finished days to other programs, as data or as a file, and remembers which days were sent.</summary>
public sealed class Exporter(Tracker tracker, Store store)
{
    /// <summary>For an export without a connector, and what a new connector starts with.</summary>
    public int Rounding => int.TryParse(store.Setting("rounding"), CultureInfo.InvariantCulture, out var r) ? r : 0;

    public void SetRounding(int minutes)
    {
        store.SaveSetting("rounding", minutes.ToString(CultureInfo.InvariantCulture));
        tracker.Announce();
    }

    // Connectors

    private List<Connector>? _connectors;

    /// <summary>In the order they were added.</summary>
    public IReadOnlyList<Connector> Connectors => _connectors ??= Load();

    /// <summary>Null when it was removed.</summary>
    public Connector? this[int id] => Connectors.FirstOrDefault(c => c.Id == id);

    private List<Connector> Load()
    {
        var found = store.LoadConnectors().Select(c => Connector.Load(c.Settings) is { } read ? read with { Id = c.Id } : null).OfType<Connector>().ToList();
        // Before there were connectors, one key was enough for every program. A program that uses it goes on working.
        if (store.Setting("api") == "1" && store.Setting("api-key") is { Length: > 0 } key)
        {
            store.SaveSetting("api", "");
            var old = Draft(ExportFormat.Api, found) with { Key = key };
            found.Add(old with { Id = store.SaveConnector(0, old.Save()) });
        }
        return found;
    }

    /// <summary>How a connector starts out: with this month, or after the last day that was sent before there were connectors.</summary>
    public Connector Draft(ExportFormat format) => Draft(format, Connectors);

    private Connector Draft(ExportFormat format, IReadOnlyList<Connector> others)
    {
        var sent = store.LoadSent(0).Keys.Order().LastOrDefault();
        var month = new DateOnly(tracker.Today.Year, tracker.Today.Month, 1);
        var from = sent >= month ? sent : store.FirstDay() is { } first && first > month ? first : month;
        var usual = format switch { ExportFormat.Api => T("My program", "Mein Programm"), ExportFormat.Excel => T("Excel file", "Excel-Datei"), _ => T("JSON file", "JSON-Datei") };
        var name = usual;
        for (var i = 2; others.Any(c => c.Name == name); i++)
            name = $"{usual} {i}";
        return new(0, format)
        {
            Name = name, Key = format == ExportFormat.Api ? NewKey() : "", From = from, Created = tracker.Today, Rounding = Rounding,
            CheckCostCentres = tracker.Projects.Any(p => p.CostCentres.Count > 0),
        };
    }

    public static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    /// <summary>Adds it when it is new. Returns it with its number.</summary>
    public Connector Save(Connector connector)
    {
        var saved = connector with { Id = store.SaveConnector(connector.Id, connector.Save()) };
        var list = Connectors.ToList();
        if (list.FindIndex(c => c.Id == saved.Id) is >= 0 and var at)
            list[at] = saved;
        else
            list.Add(saved);
        _connectors = list;
        tracker.Announce();
        return saved;
    }

    /// <summary>Without telling anyone, because the name is still being typed.</summary>
    public void Rename(int id, string name)
    {
        if (this[id] is not { } c)
            return;
        var renamed = c with { Name = name };
        store.SaveConnector(id, renamed.Save());
        _connectors = [.. Connectors.Select(x => x.Id == id ? renamed : x)];
    }

    /// <summary>What it was given is forgotten with it.</summary>
    public void Remove(int id)
    {
        store.RemoveConnector(id);
        _connectors = [.. Connectors.Where(c => c.Id != id)];
        tracker.Announce();
    }

    /// <summary>Half a day off is still a day to export on.</summary>
    private bool IsWorkday(DateOnly date) => tracker.Goals.IsWorkday(date) && tracker.AbsenceOn(date) is not { Half: false };

    /// <summary>The next export days, today included.</summary>
    public IReadOnlyList<ExportDate> Coming(Connector c, int count)
    {
        // Most rules have plenty in two months. One for the end of the month needs longer.
        var near = ExportDates.Between(tracker.Today, tracker.Today.AddDays(60), c.Rules, c.WhenFree, IsWorkday);
        return [.. (near.Count >= count ? near : ExportDates.Between(tracker.Today, tracker.Today.AddDays(31 * (count + 1)), c.Rules, c.WhenFree, IsWorkday)).Take(count)];
    }

    public bool IsExportDay(Connector c, DateOnly date) => ExportDates.Between(date, date, c.Rules, c.WhenFree, IsWorkday).Count > 0;

    /// <summary>The export day that still has something to hand over: today or one that was missed. Null when there is nothing to do.</summary>
    public DateOnly? DueSince(Connector c)
    {
        var today = tracker.Today;
        var from = today.AddDays(-45);
        if (ExportDates.Between(from > c.Created ? from : c.Created, today, c.Rules, c.WhenFree, IsWorkday) is not [.., { Date: var last }])
            return null;
        // On the day itself everything counts. Afterwards only what should have been handed over by then.
        var open = Lines(c).Where(l => l.Date <= last && l.State is not (LineState.Sent or LineState.Next));
        return (last == today ? open : open.Where(l => l.State is LineState.Ready or LineState.Waits or LineState.Open && (l.Date < last || c.Today != TodaysHours.Next))).Any() ? last : null;
    }

    public bool AnyDue => Connectors.Any(c => DueSince(c) is not null);

    /// <summary>Everything since the first day the connector is given, also what stands in the way.</summary>
    public IReadOnlyList<ExportLine> Lines(Connector c)
    {
        var (today, result) = (tracker.Today, new List<ExportLine>());
        var days = Days(c.From, today, c).ToDictionary(d => d.Date);
        var noBreak = store.LoadNoBreak();
        for (var date = c.From; date <= today; date = date.AddDays(1))
        {
            if (days.GetValueOrDefault(date) is { } day)
            {
                var missing = c.CheckCostCentres && day.Status != SentStatus.Sent ? day.Entries.Where(e => e.CostCentre is null).Select(e => e.Project).ToList() : [];
                var state = day.Status == SentStatus.Sent ? LineState.Sent : date == today && c.Today == TodaysHours.Next ? LineState.Next : missing.Count > 0 ? LineState.Waits : day.Status == SentStatus.Changed ? LineState.Changed : LineState.Ready;
                var left = day.Times.Left!.Value;
                result.Add(new(date, state, day, c.CheckBreaks && state != LineState.Sent && !noBreak.Contains(date) && tracker.Goals.MissingBreak(day.Times.Worked(left), day.Times.Breaks(left)) > 0, missing));
            }
            else if (tracker[date].IsOpen)
                result.Add(new(date, date < today ? LineState.Open : c.Today == TodaysHours.Next ? LineState.Next : LineState.Running, null, false, []));
            else if (tracker.IsMissing(date))
                result.Add(new(date, LineState.Missing, null, false, []));
        }
        return result;
    }

    /// <summary>This day is right without a break.</summary>
    public void AcceptNoBreak(DateOnly date)
    {
        store.SaveNoBreak(date);
        tracker.Announce();
    }

    /// <summary>
    /// Days with a clock-out. A day that is still running isn't exported, unless the connector counts an export day up to Feierabend.
    /// Without a connector nothing counts as sent.
    /// </summary>
    public IReadOnlyList<ExportDay> Days(DateOnly from, DateOnly to, Connector? connector = null)
    {
        var result = new List<ExportDay>();
        var rounding = connector?.Rounding ?? Rounding;
        var sentBefore = connector is null ? [] : store.LoadSent(connector.Id);
        for (var date = from; date <= to && date <= tracker.Today; date = date.AddDays(1))
        {
            var day = tracker[date];
            if (date == tracker.Today && day.IsOpen && connector is { Today: TodaysHours.Expected } && IsExportDay(connector, date))
                day = tracker.ExpectedToday();
            if (day.Came is null || day.Left is not { } left)
                continue;
            var minutes = Round(day.PerProject(left), rounding);
            var entries = minutes.Where(m => m.Value > 0).Select(m => (Project: tracker.Find(m.Key), Minutes: m.Value)).OrderBy(e => e.Project.Id == Project.General).ThenBy(e => e.Project.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(e => new ExportEntry(e.Project, e.Project.CostCentreOn(date), e.Minutes)).ToList();
            var revision = Revision(entries);
            var sent = sentBefore.GetValueOrDefault(date);
            result.Add(new(date, entries, revision, sent is null ? SentStatus.New : sent == revision ? SentStatus.Sent : SentStatus.Changed, day));
        }
        return result;
    }

    /// <summary>Remembers what a connector was given. A day whose hours changed since that revision shows as changed.</summary>
    public void MarkSent(IEnumerable<(DateOnly Date, string Revision)> days, int connector)
    {
        store.SaveSent(connector, days.Select(d => (d.Date, (string?)d.Revision)));
        tracker.Announce();
    }

    public void MarkNotSent(DateOnly date, int connector)
    {
        store.SaveSent(connector, [(date, null)]);
        tracker.Announce();
    }

    /// <summary>
    /// Rounds the day, then shares it out so that the projects still add up to it:
    /// each gets its full steps, and the steps left over go to those that lost most.
    /// </summary>
    public static IReadOnlyDictionary<int, int> Round(IReadOnlyDictionary<int, int> minutes, int step)
    {
        if (step <= 1)
            return minutes;
        var steps = (int)Math.Round(minutes.Values.Sum() / (double)step, MidpointRounding.AwayFromZero);
        var result = minutes.ToDictionary(m => m.Key, m => m.Value / step);
        foreach (var (project, _) in minutes.OrderByDescending(m => m.Value % step).ThenBy(m => m.Key).Take(steps - result.Values.Sum()))
            result[project]++;
        return result.ToDictionary(r => r.Key, r => r.Value * step);
    }

    // What counts is what gets booked. Renaming a project is not a change.
    private static string Revision(IReadOnlyList<ExportEntry> entries)
    {
        var booked = entries.GroupBy(e => e.CostCentre ?? "?" + e.Project.Id).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={g.Sum(e => e.Minutes)}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', booked))))[..12];
    }

    /// <summary>Uses the separators of the given culture, so that Excel opens it as a table.</summary>
    public static string ToCsv(IReadOnlyList<ExportDay> days, CultureInfo culture)
    {
        var separator = culture.TextInfo.ListSeparator;
        var text = new StringBuilder(string.Join(separator, T("Date", "Datum"), T("Project", "Projekt"), T("Cost centre", "Kostenstelle"), T("Hours", "Stunden"), T("Minutes", "Minuten"))).Append("\r\n");
        foreach (var day in days)
            foreach (var e in day.Entries)
                text.Append(string.Join(separator, day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Quote(e.Project.Name), Quote(e.CostCentre ?? ""), Quote((e.Minutes / 60m).ToString("0.00", culture)), e.Minutes)).Append("\r\n");
        return text.ToString();

        string Quote(string value) => value.Contains(separator) || value.Contains('"') || value.Contains('\n') ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
