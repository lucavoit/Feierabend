namespace Feierabend.Core;

/// <summary>Free days in a row, and the workdays to take off for them.</summary>
/// <param name="Reason">The first holiday in it that falls on a weekday.</param>
/// <param name="Cost">Vacation days it takes. Half holidays cost half a day.</param>
public sealed record FreeTime(DateOnly From, DateOnly To, IReadOnlyList<DateOnly> Take, Holiday Reason, decimal Cost)
{
    public int Days => To.DayNumber - From.DayNumber + 1;
}

/// <summary>Finds the days to take off that a holiday makes longer than usual.</summary>
public static class Breaks
{
    private const int AtMost = 6;

    /// <summary>
    /// The best ones of a year that are still to come, in the order of the calendar. Long weekends take one or two workdays,
    /// whole weeks four or five. Days off that are already planned are left alone.
    /// </summary>
    public static IReadOnlyList<FreeTime> Find(Tracker t, int year, bool weeks)
    {
        var goals = t.Goals;
        var known = new Dictionary<DateOnly, bool>();
        bool Free(DateOnly d) => known.TryGetValue(d, out var free) ? free : known[d] = !goals.IsWorkday(d) || t.AbsenceOn(d) is { Half: false };

        var (first, last) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        if (first <= t.Today)
            first = t.Today.AddDays(1);
        var all = new List<FreeTime>();
        foreach (var count in weeks ? new[] { 4, 5 } : [1, 2])
        {
            // What the same number of days brings in a week without a holiday.
            var usual = Enumerable.Range(0, 7).Max(i => Around(new DateOnly(2001, 1, 1).AddDays(i), count, d => goals.ContractFor(d) == 0, false) is { } s ? s.To.DayNumber - s.From.DayNumber + 1 : 0);
            for (var date = first; date <= last; date = date.AddDays(1))
            {
                if (Around(date, count, Free, true) is not { } found || found.Take[^1] > last)
                    continue;
                var days = Enumerable.Range(0, found.To.DayNumber - found.From.DayNumber + 1).Select(found.From.AddDays).ToList();
                if (days.Count > usual && days.All(d => t.AbsenceOn(d) is null) && days.Where(d => goals.IsWeekday(d) && !goals.IsWorkday(d)).Select(goals.HolidayOn).FirstOrDefault() is { } reason)
                    all.Add(new(found.From, found.To, found.Take, reason, found.Take.Sum(d => t.DaysOf(d, new(AbsenceKind.Vacation, false)))));
            }
        }
        var best = new List<FreeTime>();
        foreach (var s in all.OrderByDescending(s => s.Days / s.Cost).ThenBy(s => s.From))
            if (best.Count < AtMost && !best.Any(b => s.From <= b.To && b.From <= s.To))
                best.Add(s);
        return [.. best.OrderBy(s => s.From)];
    }

    /// <summary>The free days around some workdays in a row. <paramref name="between"/> wants free days on both sides of them.</summary>
    private static (DateOnly From, DateOnly To, List<DateOnly> Take)? Around(DateOnly date, int count, Func<DateOnly, bool> free, bool between)
    {
        const int TooLong = 60; // nobody works on any day
        if (free(date) || (between && !free(date.AddDays(-1))))
            return null;
        var (from, to, take) = (date, date, new List<DateOnly>());
        while (free(from.AddDays(-1)) && date.DayNumber - from.DayNumber < TooLong)
            from = from.AddDays(-1);
        for (; take.Count < count || free(to); to = to.AddDays(1))
        {
            if (to.DayNumber - date.DayNumber > TooLong)
                return null;
            if (!free(to))
                take.Add(to);
        }
        to = to.AddDays(-1);
        return !between || free(to) ? (from, to, take) : null;
    }
}
