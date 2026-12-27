namespace Feierabend.Core;

/// <summary>What a scenario comes to. Days that are left empty count with the own goal, but only for the balance.</summary>
public sealed record Outlook(int Worked, int Standard, DateOnly WeekEnd, int LeftInWeek, int BalanceAfterWeek, DateOnly MonthEnd, int LeftInMonth, int BalanceAfterMonth);

public sealed partial class Tracker
{
    /// <summary>A copy to try things out in. Days to come can be changed, too, and nothing reaches the real data.</summary>
    public bool IsScenario { get; private init; }

    /// <summary>A copy of everything, in memory. A running day is filled up until Feierabend. Dispose of the store when done.</summary>
    public (Tracker Tracker, Store Store) Scenario()
    {
        var store = _store.Copy();
        var copy = new Tracker(store, _time) { IsScenario = true, _start = StartingPoint };
        if (this[Today].IsOpen)
        {
            var (now, end) = (Now, Math.Min(Math.Max(Now, Feierabend), Day.Length));
            var project = Running ?? BeforeBreak(this[Today]);
            var pause = Worked(Today) < OwnOn(Today) ? Math.Min(Goals.MissingBreak(OwnOn(Today), Breaks(Today)), end - now) : 0;
            var day = this[Today].Clone();
            End(day, now);
            if (end > now)
                day.Put(project, now, end);
            if (pause > 0 && now + pause < end)
                day.Put(Project.Break, now, now + pause);
            day.Tidy();
            copy._days[Today] = day;
            store.SaveDays(day);
        }
        copy.Prefill();
        return (copy, store);
    }

    private void DrawGoal(DateOnly date)
    {
        var (goal, from) = (OwnOn(date), date == Today ? Math.Max(Preferences.UsualStart, Now) : Preferences.UsualStart);
        var pause = Goals.MissingBreak(goal, 0);
        var to = Math.Min(from + goal + pause, Day.Length);
        _days[date].Put(Project.General, from, to);
        if (pause > 0)
            _days[date].Put(Project.Break, Preferences.BreakStart(from, to, pause), Preferences.BreakStart(from, to, pause) + pause);
    }

    private void Replan(IEnumerable<DateOnly> dates)
    {
        foreach (var date in dates)
        {
            _days[date].Clear();
            if (OwnOn(date) > 0)
                DrawGoal(date);
            _store.SaveDays(_days[date]);
        }
    }

    /// <summary>A scenario begins with what happened, and the days to come filled up to the own goal. This is no change to undo.</summary>
    private void Prefill()
    {
        foreach (var date in Enumerable.Range(0, 150).Select(Today.AddDays).Where(d => OwnOn(d) > 0 && this[d].IsEmpty))
        {
            DrawGoal(date);
            _store.SaveDays(_days[date]);
        }
    }

    /// <summary>A scenario takes the break that is needed on a long day by itself.</summary>
    private void TakeBreak(Day day)
    {
        var missing = Goals.MissingBreak(day.Worked(day.LastKnown), day.Breaks(day.LastKnown));
        if (missing == 0 || day.Came is not { } came || day.Left is not { } left)
            return;
        var from = Preferences.BreakStart(came, left, missing);
        day.Put(Project.Break, from, from + missing);
    }

    /// <summary>For the week that starts on <paramref name="monday"/>, and the month most of it is in.</summary>
    public Outlook LookAhead(DateOnly monday)
    {
        var (sunday, start) = (monday.AddDays(6), StartingPoint.Date);
        var month = new DateOnly(monday.AddDays(3).Year, monday.AddDays(3).Month, 1);
        var monthEnd = month.AddMonths(1).AddDays(-1);
        static IEnumerable<DateOnly> Days(DateOnly from, DateOnly to) => Enumerable.Range(0, Math.Max(0, to.DayNumber - from.DayNumber + 1)).Select(from.AddDays);
        int Left(DateOnly from, DateOnly to) => Days(from < start ? start : from, to).Sum(d => ContractOn(d) - Worked(d));
        int BalanceOn(DateOnly to) => to < Today ? BalancePerDay(to).Select(d => d.Balance).LastOrDefault(StartingPoint.Balance)
            : UntilYesterday + Days(Today < start ? start : Today, to).Sum(d => (this[d].IsEmpty ? OwnOn(d) : Worked(d)) - ContractOn(d) + CorrectionsOn(d));
        return new(Days(monday, sunday).Sum(Worked), Days(monday, sunday).Sum(ContractOn), sunday, Left(monday, sunday), BalanceOn(sunday), monthEnd, Left(month, monthEnd), BalanceOn(monthEnd));
    }
}
