namespace Feierabend.Core;

[Flags]
public enum Weekdays
{
    None = 0, Monday = 1, Tuesday = 2, Wednesday = 4, Thursday = 8, Friday = 16, Saturday = 32, Sunday = 64,
    MondayToFriday = Monday | Tuesday | Wednesday | Thursday | Friday,
}

/// <summary>Standard hours that no longer apply. <see cref="Until"/> is the first day with other hours.</summary>
public sealed record EarlierContract(DateOnly Until, int Minutes, Weekdays Days = Weekdays.MondayToFriday);

/// <summary>
/// Two goals: the standard hours of the contract are the same every workday and are what the balance is measured against.
/// The own goal can differ per weekday, from Monday on, and decides when it is time for Feierabend.
/// </summary>
public sealed record Goals(int Contract, IReadOnlyList<int> Own)
{
    public Weekdays Days { get; init; } = Weekdays.MondayToFriday;

    /// <summary>Standard hours of earlier times, so a new contract doesn't change the balance of days gone by.</summary>
    public IReadOnlyList<EarlierContract> Before { get; init; } = [];

    /// <summary>Ids of the holidays that are free.</summary>
    public IReadOnlySet<string> Free { get; init; } = Holidays.ByLaw;
    /// <summary>Id of the federal state, to know which of its days to offer.</summary>
    public string? State { get; init; }

    /// <summary>Work above this many minutes needs a break of <see cref="Break"/> minutes. 0 for no break.</summary>
    public int BreakAfter { get; init; } = 6 * 60;
    public int Break { get; init; } = 30;

    /// <summary>7.7 hours a day, a 38.5-hour week.</summary>
    public static Goals Default { get; } = new(462, [462, 462, 462, 462, 462]);

    /// <summary>New standard hours and workdays from a day on, or for all days when there is none.</summary>
    public Goals WithContract(int minutes, DateOnly? from, Weekdays? days = null)
    {
        var next = this with { Contract = minutes, Days = days ?? Days, Before = [] };
        return from is { } date ? next with { Before = [.. Before.Where(b => b.Until < date), On(date.AddDays(-1)) with { Until = date }] } : next;
    }

    /// <summary>Changes which of a state's days are offered. Days of another state are no longer free.</summary>
    public Goals WithState(State? state)
    {
        var others = Holidays.All.Where(h => h.Kind == HolidayKind.State && state?.Days.Contains(h.Id) != true).Select(h => h.Id);
        return this with { State = state?.Id, Free = Free.Except(others).ToHashSet() };
    }

    public Goals WithHoliday(string id, bool free) => this with { Free = (free ? Free.Append(id) : Free.Where(f => f != id)).ToHashSet() };

    private EarlierContract On(DateOnly date) => Before.Where(b => date < b.Until).MinBy(b => b.Until) ?? new(DateOnly.MaxValue, Contract, Days);

    public int ContractOn(DateOnly date) => IsWorkday(date) ? On(date).Minutes : 0;
    public int OwnOn(DateOnly date) => IsWorkday(date) ? OwnFor(Index(date)) : 0;

    /// <summary>0 is Monday. Without a goal of its own, a day has the standard hours.</summary>
    public int OwnFor(int weekday) => weekday < Own.Count ? Own[weekday] : Contract;

    public int OwnPerWeek => Enumerable.Range(0, 7).Where(i => Has(Days, i)).Sum(OwnFor);
    public int ContractPerWeek => Enumerable.Range(0, 7).Count(i => Has(Days, i)) * Contract;

    public Holiday? HolidayOn(DateOnly date) => Holidays.All.FirstOrDefault(h => Free.Contains(h.Id) && h.In(date.Year) == date);

    /// <summary>Usually a workday, holidays not considered.</summary>
    public bool IsWeekday(DateOnly date) => Has(On(date).Days, Index(date));

    public bool IsWorkday(DateOnly date) => IsWeekday(date) && HolidayOn(date) is null;

    public static bool Has(Weekdays days, int weekday) => ((int)days >> weekday & 1) == 1;
    private static int Index(DateOnly date) => ((int)date.DayOfWeek + 6) % 7;

    /// <summary>Break minutes still to be taken on a day with this much work.</summary>
    public int MissingBreak(int worked, int breaks) => worked > BreakAfter ? Math.Max(0, Break - breaks) : 0;

    /// <summary>When <paramref name="goal"/> is reached, with the break that is still missing. <paramref name="now"/> if it already is.</summary>
    public int ReachedAt(int goal, int worked, int breaks, int now) =>
        goal > worked ? now + goal - worked + MissingBreak(goal, breaks) : now;
}
