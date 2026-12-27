using Feierabend.Core;
using Feierabend.Core.Dockhand;

namespace Feierabend.Tests;

public sealed class RewardTests : IDisposable
{
    private readonly TestTracker _t = new();
    private readonly List<Reward> _earned = [];
    private Rewards _rewards;

    public RewardTests()
    {
        _t.Tracker.SetGoals(Goals.Default with { Contract = Goals.Week(480) });
        _t.Tracker.SetStart(new(TestTracker.Thursday, 60, 25));
        _rewards = Watch();
    }

    public void Dispose()
    {
        _rewards.Dispose();
        _t.Dispose();
    }

    private Rewards Watch()
    {
        var rewards = new Rewards(_t.Tracker);
        rewards.Earned += _earned.Add;
        return rewards;
    }

    /// <summary>What was earned since the last call.</summary>
    private string Earned()
    {
        var kinds = string.Join(' ', _earned.Select(r => r.Kind));
        _earned.Clear();
        return kinds;
    }

    private void Minute(string time)
    {
        _t.At(time);
        _rewards.Tick();
    }

    [Fact]
    public void A_day_earns_its_rewards_once()
    {
        _t.At("08:00"); _t.Tracker.ClockIn();
        Assert.Equal((16 * 60 + 30, "Morning"), (_earned[0].Feierabend, Earned()));
        _t.Tracker.Undo();
        _t.Tracker.ClockIn();
        Assert.Equal("", Earned());

        _t.At("12:00"); _t.Tracker.StartBreak();
        _t.At("12:10"); _t.Tracker.EndBreak();
        Assert.Equal("", Earned()); // not enough yet
        _t.At("13:00"); _t.Tracker.StartBreak();
        _t.At("13:20"); _t.Tracker.EndBreak();
        Assert.Equal("BreakDone", Earned());

        Minute("16:29");
        Assert.Equal("", Earned());
        Minute("16:30"); Minute("16:31");
        Assert.Equal("Goal", Earned());

        _t.At("16:45"); _t.Tracker.ClockOut();
        var end = _earned.Single();
        Assert.Equal((RewardKind.Reached, 495, 480, 60, 75), (end.Kind, end.Worked, end.Goal, end.BalanceBefore, end.Balance));
        Assert.Equal((5, 1), (end.Week.Count, end.Week.Count(d => d.Reached)));
    }

    [Theory]
    [InlineData("15:00", RewardKind.Short)]
    [InlineData("16:00", RewardKind.Reached)]
    [InlineData("16:30", RewardKind.Reached)]
    [InlineData("16:31", RewardKind.Overtime)]
    public void The_end_of_the_day_depends_on_the_goal(string time, RewardKind kind)
    {
        _t.At("08:00"); _t.Tracker.ClockIn();
        _t.At(time); _t.Tracker.ClockOut();
        Assert.Equal(kind, _earned[^1].Kind);
    }

    [Fact]
    public void The_last_workday_ends_the_week_when_every_day_reached_its_goal()
    {
        for (var day = -3; day < 0; day++)
            Assert.Null(_t.Tracker.Draw(TestTracker.Thursday.AddDays(day), 0, 480, 960));
        _t.Tracker.SetAbsence(TestTracker.Thursday, TestTracker.Thursday, new(AbsenceKind.Vacation, false));
        _t.At("08:00", 1); _t.Tracker.ClockIn();
        _t.At("17:00", 1); _t.Tracker.ClockOut();
        var end = _earned[^1];
        Assert.Equal((RewardKind.WeekDone, 4, 3 * 480 + 540), (end.Kind, end.Week.Count, end.WorkedThisWeek));
    }

    [Fact]
    public void Back_in_the_plus_means_the_balance_of_the_days_before()
    {
        _t.At("08:00"); _t.Tracker.ClockIn(); // the live balance is −7:00 now, but yesterday it was +1:00
        Minute("15:10");
        Assert.Equal("Morning", Earned());
        _t.Tracker.Undo();

        _t.Tracker.SetStart(new(TestTracker.Thursday, -10, 25));
        _rewards.Dispose();
        _rewards = Watch();
        _t.At("08:00"); _t.Tracker.ClockIn();
        Minute("16:00"); Minute("16:10"); Minute("16:11"); Minute("16:12");
        Assert.Equal("Morning Goal BackInPlus", Earned());
    }

    [Fact]
    public void A_deck_earns_the_same_and_its_key_celebrates_for_a_moment()
    {
        string? Title() => DeckKeys.State(_t.Tracker, "clock", null)["title"]?.GetValue<string>();
        _t.At("08:00"); DeckKeys.Press(_t.Tracker, "clock", null, () => { });
        _t.At("16:00"); DeckKeys.Press(_t.Tracker, "clock", null, () => { });
        Assert.Equal("Morning Reached", Earned());
        Assert.Equal("Feierabend!", Title());
        _t.At("16:00:09");
        Assert.Equal("Clock in", Title());
    }

    [Fact]
    public void Nothing_is_earned_when_switched_off_taken_back_or_after_a_restart()
    {
        _t.At("08:00"); _t.Tracker.ClockIn();
        _t.At("16:00"); _t.Tracker.ClockOut();
        Earned();
        _t.Tracker.Undo();
        Minute("16:01");
        Assert.Equal("", Earned());
        _rewards.Dispose();
        _t.Restart();
        _rewards = Watch();
        Minute("16:02");
        Assert.Equal("", Earned());

        _t.Tracker.SetPreferences(_t.Tracker.Preferences with { Liveliness = Liveliness.Off });
        _t.Tracker.ClockOut();
        Assert.Equal("", Earned());
        _t.Restart();
        Assert.Equal(Liveliness.Off, _t.Tracker.Preferences.Liveliness);
    }
}
