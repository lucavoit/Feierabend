namespace Feierabend.Core;

/// <summary>
/// Two goals: the contract hours are the same every weekday and are what the balance is measured against.
/// The own goal can differ per weekday and decides when it is time for Feierabend.
/// </summary>
public sealed record Goals(int Contract, IReadOnlyList<int> Own)
{
    public const int BreakNeededAfter = 6 * 60;
    public const int BreakNeeded = 30;

    /// <summary>7.7 hours a day, a 38.5-hour week.</summary>
    public static Goals Default { get; } = new(462, [462, 462, 462, 462, 462]);

    public int ContractOn(DateOnly date) => IsWorkday(date) ? Contract : 0;
    public int OwnOn(DateOnly date) => IsWorkday(date) ? Own[(int)date.DayOfWeek - 1] : 0;

    public static bool IsWorkday(DateOnly date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && Holidays.Name(date) is null;

    /// <summary>Break minutes still to be taken on a day with this much work.</summary>
    public static int MissingBreak(int worked, int breaks) => worked > BreakNeededAfter ? Math.Max(0, BreakNeeded - breaks) : 0;

    /// <summary>When <paramref name="goal"/> is reached, with the break that is still missing. <paramref name="now"/> if it already is.</summary>
    public static int ReachedAt(int goal, int worked, int breaks, int now) =>
        goal > worked ? now + goal - worked + MissingBreak(goal, breaks) : now;
}
