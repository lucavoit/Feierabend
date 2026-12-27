using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using static Feierabend.Core.TimeText;

namespace Feierabend.Core;

public enum SentStatus { New, Sent, Changed }

public sealed record ExportEntry(string Project, string? CostCentre, int Minutes);
public sealed record ExportBreak(string From, string To);

/// <summary>A finished day as other programs get it. The revision changes when its hours or cost centres do.</summary>
public sealed record ExportDay(DateOnly Date, string In, string Out, IReadOnlyList<ExportBreak> Breaks, IReadOnlyList<ExportEntry> Entries, string Revision, SentStatus Status)
{
    [JsonIgnore]
    public int Minutes => Entries.Sum(e => e.Minutes);
}

/// <summary>Hands finished days to other programs, as data or as a file, and remembers which days were sent.</summary>
public sealed class Exporter(Tracker tracker, Store store)
{
    public const int FormatVersion = 1;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Hours are rounded to this many minutes. 0 keeps them exact.</summary>
    public int Rounding => int.TryParse(store.Setting("rounding"), CultureInfo.InvariantCulture, out var r) ? r : 0;

    public void SetRounding(int minutes)
    {
        store.SaveSetting("rounding", minutes.ToString(CultureInfo.InvariantCulture));
        tracker.Announce();
    }

    /// <summary>Days with a clock-out. A day that is still running isn't exported.</summary>
    public IReadOnlyList<ExportDay> Days(DateOnly from, DateOnly to)
    {
        var result = new List<ExportDay>();
        var rounding = Rounding;
        for (var date = from; date <= to && date <= tracker.Today; date = date.AddDays(1))
        {
            var day = tracker[date];
            if (day.Came is not { } came || day.Left is not { } left)
                continue;
            var minutes = Round(day.PerProject(left), rounding);
            var entries = minutes.Where(m => m.Value > 0).Select(m => (Project: tracker.Find(m.Key), Minutes: m.Value)).OrderBy(e => e.Project.Id == Project.General).ThenBy(e => e.Project.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(e => new ExportEntry(e.Project.Name, e.Project.CostCentreOn(date), e.Minutes)).ToList();
            var revision = Revision(entries);
            var sent = store.SentRevision(date);
            result.Add(new(date, Clock(came), Clock(left), [.. day.Blocks.Where(b => b.IsBreak).Select(b => new ExportBreak(Clock(b.From), Clock(b.To ?? left)))], entries, revision,
                sent is null ? SentStatus.New : sent == revision ? SentStatus.Sent : SentStatus.Changed));
        }
        return result;
    }

    /// <summary>Remembers what was sent. A day whose hours changed since that revision shows as changed.</summary>
    public void MarkSent(IEnumerable<(DateOnly Date, string Revision)> days)
    {
        store.SaveSent(days);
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
        var booked = entries.GroupBy(e => e.CostCentre ?? "?" + e.Project).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={g.Sum(e => e.Minutes)}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', booked))))[..12];
    }

    public static string ToJson(IReadOnlyList<ExportDay> days) => JsonSerializer.Serialize(new { version = FormatVersion, days }, Json);

    /// <summary>Uses the separators of the given culture, so that Excel opens it as a table.</summary>
    public static string ToCsv(IReadOnlyList<ExportDay> days, CultureInfo culture)
    {
        var separator = culture.TextInfo.ListSeparator;
        var text = new StringBuilder(string.Join(separator, "Date", "Project", "Cost centre", "Hours", "Minutes")).Append("\r\n");
        foreach (var day in days)
            foreach (var e in day.Entries)
                text.Append(string.Join(separator, day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Quote(e.Project), Quote(e.CostCentre ?? ""), Quote((e.Minutes / 60m).ToString("0.00", culture)), e.Minutes)).Append("\r\n");
        return text.ToString();

        string Quote(string value) => value.Contains(separator) || value.Contains('"') || value.Contains('\n') ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
