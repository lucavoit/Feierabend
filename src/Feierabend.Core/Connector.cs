using System.Text.Json;
using System.Text.Json.Serialization;

namespace Feierabend.Core;

/// <summary>How hours leave the app: a program reads them from the export interface, or they are saved to a file.</summary>
public enum ExportFormat { Api, Excel, Json }

public enum RuleKind { Weekly, Biweekly, First, Last, Monthly, Daily }

/// <summary>
/// When to export. <see cref="Value"/> is the weekday from 0 for Monday, or the day of the month.
/// <see cref="Odd"/> says which weeks a rule for every second week means.
/// </summary>
public sealed record ExportRule(RuleKind Kind, int Value = 0, bool Odd = false);

/// <summary>Where an export day goes that falls on a holiday, a weekend or a day off.</summary>
public enum WhenFree { Before, After, Skip }

/// <summary>The hours of the export day itself: after clocking out, counted up to Feierabend, or with the next export.</summary>
public enum TodaysHours { ClockOut, Expected, Next }

/// <summary>
/// Somewhere hours go. There can be several with the same format. Each has its own days and remembers on its own what it was given.
/// The number is 0 until it is saved for the first time.
/// </summary>
public sealed record Connector(int Id, ExportFormat Format)
{
    public string Name { get; init; } = "";
    /// <summary>What a program reads the hours with. It also tells who is reading. Empty for files.</summary>
    public string Key { get; init; } = "";
    /// <summary>None means whenever you like.</summary>
    public IReadOnlyList<ExportRule> Rules { get; init; } = [];
    public WhenFree WhenFree { get; init; }
    public TodaysHours Today { get; init; }
    public bool CheckBreaks { get; init; } = true;
    public bool CheckCostCentres { get; init; } = true;
    /// <summary>Hours are rounded to this many minutes. 0 keeps them exact.</summary>
    public int Rounding { get; init; }
    /// <summary>The program to start, or the folder to save to. Without a folder the app asks each time.</summary>
    public string? Target { get; init; }
    /// <summary>The first day it is given.</summary>
    public DateOnly From { get; init; }
    /// <summary>Export days before this one are nobody's fault.</summary>
    public DateOnly Created { get; init; }

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };
    internal string Save() => JsonSerializer.Serialize(this, Json);

    internal static Connector? Load(string? text)
    {
        try
        {
            return string.IsNullOrEmpty(text) ? null : JsonSerializer.Deserialize<Connector>(text, Json);
        }
        catch (JsonException)
        {
            return null; // it can be set up again
        }
    }
}

/// <summary>A rule that made a day an export day, and the free day it was moved from.</summary>
public readonly record struct ExportReason(RuleKind Rule, DateOnly? InsteadOf);

public sealed record ExportDate(DateOnly Date, IReadOnlyList<ExportReason> Reasons);

/// <summary>Turns rules into dates.</summary>
public static class ExportDates
{
    /// <summary>All export days of a period in order. Rules that meet on a day are one export.</summary>
    public static IReadOnlyList<ExportDate> Between(DateOnly from, DateOnly to, IReadOnlyList<ExportRule> rules, WhenFree whenFree, Func<DateOnly, bool> isWorkday)
    {
        const int Around = 45; // a day can move past a long vacation
        var found = new SortedDictionary<DateOnly, List<ExportReason>>();
        if (rules.Count == 0)
            return [];
        for (var date = from.AddDays(-Around); date <= to.AddDays(Around); date = date.AddDays(1))
        {
            var isLast = date.AddDays(1).Day == 1;
            foreach (var rule in rules)
                switch (rule.Kind)
                {
                    case RuleKind.Weekly when Weekday(date) == rule.Value:
                    case RuleKind.Biweekly when Weekday(date) == rule.Value && IsOdd(date) == rule.Odd:
                    case RuleKind.Monthly when date.Day == rule.Value || (isLast && date.Day < rule.Value):
                        if (isWorkday(date))
                            Add(date, new(rule.Kind, null));
                        else if (whenFree != WhenFree.Skip && Nearest(date, whenFree == WhenFree.After ? 1 : -1) is { } moved)
                            Add(moved, new(rule.Kind, date));
                        break;
                    case RuleKind.Daily when isWorkday(date):
                        Add(date, new(rule.Kind, null));
                        break;
                    case RuleKind.First when date.Day == 1 && Nearest(date, 1) is { } first:
                        Add(first, new(rule.Kind, null));
                        break;
                    case RuleKind.Last when isLast && Nearest(date, -1) is { } last:
                        Add(last, new(rule.Kind, null));
                        break;
                }
        }
        return [.. found.Select(f => new ExportDate(f.Key, f.Value))];

        void Add(DateOnly date, ExportReason reason)
        {
            if (date < from || date > to)
                return;
            if (!found.TryGetValue(date, out var reasons))
                found[date] = reasons = [];
            if (!reasons.Contains(reason))
                reasons.Add(reason);
        }

        DateOnly? Nearest(DateOnly date, int step)
        {
            for (var i = 0; i <= Around; i++, date = date.AddDays(step))
                if (isWorkday(date))
                    return date;
            return null;
        }
    }

    public static int Weekday(DateOnly date) => ((int)date.DayOfWeek + 6) % 7;

    /// <summary>Whether the week of this day, from Monday on, has an odd number when all weeks are counted.</summary>
    public static bool IsOdd(DateOnly date) => date.DayNumber / 7 % 2 == 1; // day 0 was a Monday
}
