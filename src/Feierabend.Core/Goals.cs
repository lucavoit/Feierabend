namespace Feierabend.Core;

/// <summary>Standard hours that no longer apply. <see cref="Until"/> is the first day with other hours.</summary>
public sealed record EarlierContract(DateOnly Until, IReadOnlyList<int> Week);

/// <summary>
/// Two goals for each weekday, in minutes and from Monday on. The standard hours of the contract are what the balance is
/// measured against; a day without any is no workday. The own goal decides when it is time for Feierabend; null is the
/// same as the standard hours.
/// </summary>
public sealed record Goals(IReadOnlyList<int> Contract, IReadOnlyList<int?> Own)
{
    /// <summary>Standard hours of earlier times, so a new contract doesn't change the balance of days gone by.</summary>
    public IReadOnlyList<EarlierContract> Before { get; init; } = [];

    /// <summary>Ids of the holidays that are free.</summary>
    public IReadOnlySet<string> Free { get; init; } = Holidays.ByLaw;
    /// <summary>Ids of free holidays that are only half a day, such as 24 and 31 December at many employers.</summary>
    public IReadOnlySet<string> Half { get; init; } = new HashSet<string>();
    /// <summary>Id of the federal state, to know which of its days to offer.</summary>
    public string? State { get; init; }

    /// <summary>Work above this many minutes needs a break of <see cref="Break"/> minutes. 0 for no break.</summary>
    public int BreakAfter { get; init; } = 6 * 60;
    public int Break { get; init; } = 30;

    /// <summary>7.7 hours a day, a 38.5-hour week.</summary>
    public static Goals Default { get; } = new(Week(462), []);

    /// <summary>The same hours from Monday to Friday.</summary>
    public static IReadOnlyList<int> Week(int minutes) => [minutes, minutes, minutes, minutes, minutes, 0, 0];

    /// <summary>New standard hours from a day on, or for all days when there is none.</summary>
    public Goals WithContract(IReadOnlyList<int> week, DateOnly? from)
    {
        var next = this with { Contract = week, Before = [] };
        return from is { } date ? next with { Before = [.. Before.Where(b => b.Until < date), On(date.AddDays(-1)) with { Until = date }] } : next;
    }

    /// <summary>Changes which of a state's days are offered. Days of another state are no longer free.</summary>
    public Goals WithState(State? state)
    {
        var others = Holidays.All.Where(h => h.Kind == HolidayKind.State && state?.Days.Contains(h.Id) != true).Select(h => h.Id);
        return this with { State = state?.Id, Free = Free.Except(others).ToHashSet(), Half = Half.Except(others).ToHashSet() };
    }

    /// <summary>A holiday that is free, free for half a day, or not free.</summary>
    public Goals WithHoliday(string id, bool free, bool half = false) => this with
    {
        Free = (free ? Free.Append(id) : Free.Where(f => f != id)).ToHashSet(),
        Half = (free && half ? Half.Append(id) : Half.Where(f => f != id)).ToHashSet(),
    };

    /// <summary>The own goal of a weekday, 0 being Monday. The standard hours need none of their own.</summary>
    public Goals WithOwn(int weekday, int? minutes) =>
        this with { Own = [.. Enumerable.Range(0, 7).Select(i => (i == weekday ? minutes : Own.ElementAtOrDefault(i)) is { } own && own != Contract[i] ? own : (int?)null)] };

    private EarlierContract On(DateOnly date) => Before.Where(b => date < b.Until).MinBy(b => b.Until) ?? new(DateOnly.MaxValue, Contract);

    public int ContractOn(DateOnly date) => IsWorkday(date) ? On(date).Week[Index(date)] / (IsHalfHoliday(date) ? 2 : 1) : 0;
    public int OwnOn(DateOnly date) => IsWorkday(date) ? (Own.ElementAtOrDefault(Index(date)) ?? On(date).Week[Index(date)]) / (IsHalfHoliday(date) ? 2 : 1) : 0;

    /// <summary>0 is Monday.</summary>
    public int OwnFor(int weekday) => Contract[weekday] == 0 ? 0 : Own.ElementAtOrDefault(weekday) ?? Contract[weekday];

    public int OwnPerWeek => Enumerable.Range(0, 7).Sum(OwnFor);
    public int ContractPerWeek => Contract.Sum();

    public Holiday? HolidayOn(DateOnly date) => Holidays.All.FirstOrDefault(h => Free.Contains(h.Id) && h.In(date.Year) == date);

    /// <summary>The standard hours of today's contract on that weekday, whatever the date.</summary>
    internal int ContractFor(DateOnly date) => Contract[Index(date)];

    /// <summary>Usually a workday, holidays not considered.</summary>
    public bool IsWeekday(DateOnly date) => On(date).Week[Index(date)] > 0;

    /// <summary>A holiday that is free for the morning or the afternoon only. The other half is work.</summary>
    public bool IsHalfHoliday(DateOnly date) => HolidayOn(date) is { } h && Half.Contains(h.Id);

    public bool IsWorkday(DateOnly date) => IsWeekday(date) && (HolidayOn(date) is null || IsHalfHoliday(date));

    private static int Index(DateOnly date) => ((int)date.DayOfWeek + 6) % 7;

    /// <summary>Break minutes still to be taken on a day with this much work.</summary>
    public int MissingBreak(int worked, int breaks) => worked > BreakAfter ? Math.Max(0, Break - breaks) : 0;

    /// <summary>When <paramref name="goal"/> is reached, with the break that is still missing. <paramref name="now"/> if it already is.</summary>
    public int ReachedAt(int goal, int worked, int breaks, int now) =>
        goal > worked ? now + goal - worked + MissingBreak(goal, breaks) : now;
}
