using Feierabend.Core;
using static Feierabend.Core.TimeText;

namespace Feierabend.Tests;

public sealed class TrackerTests : IDisposable
{
    private static readonly DateOnly Today = TestTracker.Thursday, Yesterday = Today.AddDays(-1);
    private readonly TestTracker _t = new();
    private readonly int _a, _b;
    private Tracker T => _t.Tracker;

    public TrackerTests()
    {
        _a = T.AddProject("A", "#C2452A", "4711");
        _b = T.AddProject("B", "#2F6F9F", null);
    }

    public void Dispose() => _t.Dispose();

    [Fact]
    public void Other_apps_hear_whether_you_are_at_work()
    {
        var now = DateTimeOffset.Now;
        Assert.Equal(new(now, Today, In: false), T.Signal(now));
        T.ClockIn();
        Assert.Equal(new(now, Today, In: true), T.Signal(now));
        _t.At("12:00"); T.StartBreak();
        Assert.Equal(new(now, Today, In: true, OnBreak: true), T.Signal(now));
        _t.At("17:00"); T.EndBreak(); T.ClockOut();
        Assert.Equal(new(now, Today, In: false), T.Signal(now));
    }

    [Fact]
    public void A_whole_day_from_coming_to_going()
    {
        T.ClockIn();
        _t.At("08:15"); T.Start(_a);
        _t.At("12:00"); T.StartBreak();
        Assert.Equal(Status.OnBreak, T.Status);
        _t.At("12:30"); T.EndBreak();
        Assert.Equal(_a, T.Running); // the break remembers the project
        _t.At("15:00"); T.Start(_b);
        _t.At("16:30"); T.ClockOut();
        Assert.Equal("08:00-08:15 G, 08:15-12:00 A, 12:00-12:30 break, 12:30-15:00 A, 15:00-16:30 B", _t.Show());
        Assert.Equal(8 * 60, T.Worked(Today));
        Assert.Equal(T.Worked(Today), T[Today].PerProject(0).Values.Sum());
        _t.Restart();
        Assert.Equal(8 * 60, T.Worked(Today));
        Assert.Equal(Status.Done, T.Status);
    }

    [Fact]
    public void Starting_a_project_clocks_in_and_a_running_day_survives_a_restart()
    {
        T.Start(_a);
        _t.At("09:30");
        _t.Restart();
        Assert.Equal(_a, T.Running);
        Assert.Equal(TimeSpan.FromMinutes(90), T.Elapsed);
    }

    [Fact]
    public void The_timer_counts_seconds_from_the_real_start()
    {
        _t.At("08:00:40"); T.Start(_a);
        _t.At("08:01:10");
        Assert.Equal(TimeSpan.FromSeconds(30), T.Elapsed);
    }

    [Fact]
    public void A_break_right_after_switching_goes_back_to_the_new_project()
    {
        T.Start(_a);
        _t.At("09:00"); T.Start(_b); T.StartBreak();
        _t.At("09:20"); T.EndBreak();
        Assert.Equal(_b, T.Running);
    }

    [Fact]
    public void Clocking_out_on_a_break_ends_the_day_at_the_start_of_the_break()
    {
        T.ClockIn();
        _t.At("12:00"); T.StartBreak();
        _t.At("12:20"); T.ClockOut();
        Assert.Equal("08:00-12:00 G", _t.Show());
    }

    [Fact]
    public void Coming_back_turns_the_time_away_into_a_break()
    {
        T.ClockIn();
        _t.At("12:00"); T.ClockOut();
        _t.At("13:00"); T.ClockIn();
        _t.At("14:00");
        Assert.Equal("08:00-12:00 G, 12:00-13:00 break, 13:00- G", _t.Show());
    }

    [Fact]
    public void Feierabend_includes_the_break_that_is_still_missing()
    {
        T.ClockIn(); // the goal is 7:42
        Assert.Equal("16:12", Clock(T.Feierabend));
        _t.At("12:00"); T.StartBreak();
        _t.At("12:10");
        Assert.Equal("16:12", Clock(T.Feierabend)); // 10 of 30 minutes taken
        _t.At("12:45"); T.EndBreak();
        Assert.Equal("16:27", Clock(T.Feierabend)); // a longer break pushes it back
    }

    [Fact]
    public void A_goal_of_six_hours_needs_no_break()
    {
        T.SetGoals(new(Goals.Week(462), [540, 480, 480, 360, 330]));
        T.ClockIn();
        Assert.Equal("14:00", Clock(T.Feierabend));
        Assert.Equal("16:12", Clock(T.ContractReached));
        _t.Restart();
        Assert.Equal(360, T.Goals.OwnOn(Today));
        Assert.Equal(0, T.Goals.OwnOn(new(2027, 1, 6))); // Epiphany
        Assert.Equal(0, T.Goals.OwnOn(new(2027, 1, 16)));
    }

    private void DrawYesterday()
    {
        Assert.Null(T.Draw(Yesterday, _a, 8 * 60, 12 * 60));
        Assert.Null(T.Draw(Yesterday, _b, 12 * 60 + 30, 16 * 60));
        Assert.Equal("08:00-12:00 A, 12:00-12:30 break, 12:30-16:00 B", _t.Show(Yesterday));
    }

    [Fact]
    public void Drawing_extends_the_day_and_the_gap_becomes_a_break()
    {
        DrawYesterday();
        Assert.Null(T.Draw(Yesterday, _a, 6 * 60, 7 * 60));
        Assert.StartsWith("06:00-07:00 A, 07:00-08:00 break, 08:00-12:00 A", _t.Show(Yesterday));
        T.Undo();
        DrawAgainInside();

        void DrawAgainInside()
        {
            Assert.Null(T.Draw(Yesterday, _b, 9 * 60, 10 * 60));
            Assert.StartsWith("08:00-09:00 A, 09:00-10:00 B, 10:00-12:00 A", _t.Show(Yesterday));
        }
    }

    [Fact]
    public void Blocks_can_be_moved_to_another_day_resized_and_deleted()
    {
        DrawYesterday();
        var monday = Today.AddDays(-3);
        Assert.Null(T.Move(Yesterday, _t.Seg(2, Yesterday), monday, 9 * 60));
        Assert.Equal("08:00-12:00 A", _t.Show(Yesterday));
        Assert.Equal("09:00-12:30 B", _t.Show(monday));
        T.Undo();
        Assert.Equal("", _t.Show(monday));

        Assert.Null(T.Resize(Yesterday, _t.Seg(2, Yesterday), 13 * 60, 17 * 60));
        Assert.Equal("08:00-12:00 A, 12:00-12:30 break, 12:30-13:00 G, 13:00-17:00 B", _t.Show(Yesterday));
        T.Delete(Yesterday, _t.Seg(0, Yesterday));
        Assert.Equal("12:30-13:00 G, 13:00-17:00 B", _t.Show(Yesterday));
        T.Undo(); T.Undo();
        Assert.Equal("08:00-12:00 A, 12:00-12:30 break, 12:30-16:00 B", _t.Show(Yesterday));
        _t.Restart();
        Assert.Equal("08:00-12:00 A, 12:00-12:30 break, 12:30-16:00 B", _t.Show(Yesterday));
    }

    [Fact]
    public void Drawing_over_the_running_project_keeps_it_running()
    {
        T.Start(_a);
        _t.At("11:00");
        Assert.Null(T.Draw(Today, _b, 9 * 60, 10 * 60));
        Assert.Equal("08:00-09:00 A, 09:00-10:00 B, 10:00- A", _t.Show());
        Assert.Null(T.Resize(Today, _t.Seg(2), 9 * 60 + 30, 11 * 60));
        Assert.Equal("08:00-09:00 A, 09:00-09:30 B, 09:30- A", _t.Show());
        Assert.Null(T.Resize(Today, _t.Seg(2), 10 * 60, 11 * 60));
        Assert.Equal("08:00-09:00 A, 09:00-09:30 B, 09:30-10:00 G, 10:00- A", _t.Show());
        Assert.Null(T.Assign(Today, _t.Seg(3), _b));
        Assert.Equal(_b, T.Running);
    }

    [Fact]
    public void What_does_not_fit_is_refused_and_changes_nothing()
    {
        DrawYesterday();
        var before = _t.Show(Yesterday);
        Assert.NotNull(T.Draw(Yesterday, Project.Break, 15 * 60, 17 * 60));
        Assert.NotNull(T.Move(Yesterday, _t.Seg(1, Yesterday), Yesterday, 18 * 60));
        Assert.NotNull(T.Draw(Today.AddDays(1), _a, 8 * 60, 9 * 60));
        Assert.NotNull(T.Draw(Today, _a, 7 * 60, 9 * 60)); // it is 8:00
        Assert.Equal(before, _t.Show(Yesterday));
    }

    [Fact]
    public void A_missing_break_can_be_added()
    {
        Assert.Null(T.Draw(Yesterday, _a, 8 * 60, 16 * 60));
        Assert.True(T.LacksBreak(Yesterday));
        T.AddMissingBreak(Yesterday);
        Assert.Equal("08:00-12:00 A, 12:00-12:30 break, 12:30-16:00 A", _t.Show(Yesterday));
        Assert.False(T.LacksBreak(Yesterday));
    }

    [Fact]
    public void A_forgotten_clock_out_is_asked_for_on_the_next_day()
    {
        T.Start(_a);
        _t.At("08:00", 1);
        Assert.Equal(Today, T.Forgotten);
        Assert.Equal(Status.NotIn, T.Status);
        Assert.False(T.ClockOutLater(Today, 8 * 60));
        Assert.True(T.ClockOutLater(Today, 16 * 60));
        Assert.Null(T.Forgotten);
        Assert.Equal("08:00-16:00 A", _t.Show());
    }

    [Fact]
    public void Old_days_keep_their_cost_centre()
    {
        var p = T.Find(_a);
        T.SaveProject(p with { CostCentres = [.. p.CostCentres, new(Today, "4712")] });
        _t.Restart();
        Assert.Equal("4711", T.Find(_a).CostCentreOn(Yesterday));
        Assert.Equal("4712", T.Find(_a).CostCentreOn(Today));
        Assert.Null(T.Find(_b).CostCentreOn(Today));
    }

    [Fact]
    public void One_backup_a_day_and_two_weeks_are_kept()
    {
        var folder = Path.Combine(_t.Folder, "backups");
        for (var i = 0; i < 20; i++)
        {
            _t.Store.Backup(folder, Today.AddDays(i));
            _t.Store.Backup(folder, Today.AddDays(i));
        }
        Assert.Equal(14, Directory.GetFiles(folder).Length);
        using var copy = new Store(Path.Combine(folder, "feierabend-2027-02-02.db"));
        Assert.Contains(copy.LoadProjects(), p => p.Name == "A");
    }

    [Theory]
    [InlineData("8", 480), InlineData("815", 495), InlineData("08:15", 495), InlineData("8.15", 495), InlineData("1630", 990), InlineData("24:00", 1440)]
    [InlineData("8:75", null), InlineData("25", null), InlineData("", null), InlineData("abc", null), InlineData(":30", null), InlineData("-8", null)]
    public void Typed_times(string text, int? minutes) => Assert.Equal(minutes, Parse(text));

    [Theory]
    [InlineData("7.7", 462), InlineData("7,7", 462), InlineData("7:42", 462), InlineData("8", 480), InlineData("25", null), InlineData("-1", null), InlineData("x", null)]
    public void Typed_hours(string text, int? minutes) => Assert.Equal(minutes, ParseHours(text));

    [Fact]
    public void Austria_has_thirteen_holidays()
    {
        var days = Enumerable.Range(0, 365).Select(i => new DateOnly(2027, 1, 1).AddDays(i)).Where(d => Goals.Default.HolidayOn(d) is not null).ToList();
        Assert.Equal(13, days.Count);
        Assert.Contains(new(2027, 3, 29), days); // Easter Monday
        Assert.Contains(new(2027, 5, 27), days); // Corpus Christi
    }
}
