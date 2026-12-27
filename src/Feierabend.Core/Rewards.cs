namespace Feierabend.Core;

/// <summary>How much the small rewards move. Calm has no sparks and no counting.</summary>
public enum Liveliness { Off, Calm, Normal, Party }

public enum RewardKind { Reached, Overtime, Short, WeekDone, Goal, BackInPlus, Morning, BreakDone }

/// <summary>A day in the row of small suns: reached or not, and whether it is today.</summary>
public readonly record struct SunDay(DateOnly Date, bool Reached, bool Today);

/// <summary>A moment worth a small reward, with the numbers it shows.</summary>
public sealed record Reward(RewardKind Kind, int Now, int Worked, int Goal, int BalanceBefore, int Balance)
{
    /// <summary>The days of this week that have a goal.</summary>
    public IReadOnlyList<SunDay> Week { get; init; } = [];
    public int WorkedThisWeek { get; init; }
    /// <summary>When today's goal is reached.</summary>
    public int Feierabend { get; init; }
    /// <summary>The end of the day gets a large popup, everything else a small one.</summary>
    public bool EndsDay => Kind <= RewardKind.WeekDone;
}

/// <summary>
/// Notices the moments worth a reward. It compares the day before and after each change, so it doesn't matter whether
/// the change came from the window, the tray, the mini timer or a deck. Taking a change back is never a reward.
/// </summary>
public sealed class Rewards : IDisposable
{
    /// <summary>More than this over the goal is called overtime.</summary>
    private const int Extra = 30;
    private readonly Tracker _t;
    private DateOnly _day;
    private Status _status;
    private bool _goal, _plus, _morning;
    private int _opening;

    public Rewards(Tracker tracker)
    {
        _t = tracker;
        NewDay();
        tracker.Changed += OnChanged;
    }

    public event Action<Reward>? Earned;

    public void Dispose() => _t.Changed -= OnChanged;

    /// <summary>What was already reached when the day is first seen doesn't count, for example after a restart.</summary>
    private void NewDay()
    {
        (_day, _status, _opening) = (_t.Today, _t.Status, Opening);
        (_goal, _plus, _morning) = (GoalReached, _t.Balance > 0, _status != Status.NotIn);
    }

    /// <summary>The balance without today's work. While at work the live balance starts far lower, which means nothing.</summary>
    private int Opening => _t.UntilYesterday + _t.Corrections.Where(c => c.Date == _t.Today).Sum(c => c.Minutes);
    private bool GoalReached => _t.OwnOn(_t.Today) is > 0 and var goal && _t.Worked(_t.Today) >= goal;
    private bool AtWork => _t.Status is Status.Working or Status.OnBreak;

    private void OnChanged(string? label)
    {
        if (_day != _t.Today)
        {
            NewDay();
            return;
        }
        var before = _status;
        _status = _t.Status;
        if (label is null) // taken back, or a setting
        {
            (_goal, _plus) = (GoalReached, _plus && _t.Balance > 0);
            return;
        }
        if (before is Status.Working or Status.OnBreak && _status == Status.Done)
        {
            (_goal, _plus) = (GoalReached, _plus || _t.Balance > 0);
            Earn(EndOfDay());
        }
        else if (before == Status.NotIn && _status == Status.Working && !_morning)
        {
            _morning = true;
            Earn(RewardKind.Morning);
        }
        else if (before == Status.OnBreak && _status == Status.Working && CompletesBreak())
            Earn(RewardKind.BreakDone);
        else
            Check();
    }

    /// <summary>Once a minute.</summary>
    public void Tick()
    {
        if (_day != _t.Today)
            NewDay();
        else
            Check();
    }

    /// <summary>One at a time: when both happen in the same minute, the second comes a minute later.</summary>
    private void Check()
    {
        if (GoalReached && !_goal)
        {
            _goal = true;
            if (AtWork)
                Earn(RewardKind.Goal);
        }
        else if (_t.Balance > 0 && !_plus)
        {
            _plus = true;
            if (_opening < 0)
                Earn(RewardKind.BackInPlus);
        }
        else if (!GoalReached)
            _goal = false;
    }

    private RewardKind EndOfDay()
    {
        var (goal, worked) = (_t.OwnOn(_day), _t.Worked(_day));
        if (worked < goal)
            return RewardKind.Short;
        var week = Week();
        if (goal > 0 && week[^1].Today && week.All(d => d.Reached))
            return RewardKind.WeekDone;
        return goal > 0 && worked > goal + Extra ? RewardKind.Overtime : RewardKind.Reached;
    }

    /// <summary>The break that just ended was the one that made it enough.</summary>
    private bool CompletesBreak()
    {
        var needed = _t.Goals.Break;
        if (needed == 0 || Math.Max(_t.Worked(_day), _t.OwnOn(_day)) <= _t.Goals.BreakAfter)
            return false;
        var last = _t[_day].Blocks.LastOrDefault(b => b.IsBreak);
        var breaks = _t.Breaks(_day);
        return last.To == _t.Now && breaks >= needed && breaks - (last.To - last.From) < needed;
    }

    private IEnumerable<DateOnly> ThisWeek() => Enumerable.Range(0, 7).Select(_day.AddDays(-(((int)_day.DayOfWeek + 6) % 7)).AddDays);

    private List<SunDay> Week() => [.. ThisWeek().Where(d => _t.OwnOn(d) > 0).Select(d => new SunDay(d, _t.Worked(d) >= _t.OwnOn(d), d == _day))];

    private void Earn(RewardKind kind)
    {
        if (_t.Preferences.Liveliness == Liveliness.Off)
            return;
        Earned?.Invoke(new(kind, _t.Now, _t.Worked(_day), _t.OwnOn(_day), Opening, _t.Balance)
        {
            Week = Week(),
            Feierabend = _t.Feierabend,
            WorkedThisWeek = ThisWeek().Where(d => d <= _day).Sum(_t.Worked),
        });
    }
}
