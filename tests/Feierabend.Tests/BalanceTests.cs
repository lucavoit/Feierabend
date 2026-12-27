using Feierabend.Core;

namespace Feierabend.Tests;

public sealed class BalanceTests : IDisposable
{
    private static readonly DateOnly Today = TestTracker.Thursday, Monday = Today.AddDays(-3);
    private readonly TestTracker _t = new();
    private Tracker T => _t.Tracker;

    public BalanceTests() => T.SetGoals(new(Goals.Week(480), [540, 540, 540, 480, 300]));

    public void Dispose() => _t.Dispose();

    private void Work(DateOnly date, int hours) => Assert.Null(T.Draw(date, 0, 8 * 60, (8 + hours) * 60));

    [Fact]
    public void Counts_from_the_first_tracked_day_and_moves_while_working()
    {
        Assert.Equal(0, T.Balance);
        Work(Monday, 9);
        Work(Monday.AddDays(1), 7);
        Assert.Equal(-480, T.Balance); // +1, -1, and Wednesday is missing
        Assert.True(T.IsMissing(Monday.AddDays(2)));
        Assert.False(T.IsMissing(Monday.AddDays(-3)));
        Work(Monday.AddDays(2), 10);
        Assert.Equal(120, T.Balance);
        T.ClockIn();
        Assert.Equal(120 - 480, T.Balance);
        _t.At("09:01");
        Assert.Equal(120 - 480 + 61, T.Balance);
        Assert.Equal(120, T.BalanceAtFeierabend);
        _t.At("17:00");
        Assert.Equal(180, T.Balance);
        Assert.Equal([60, 0, 120], T.BalancePerDay(Today.AddDays(-1)).Select(d => d.Balance));
        T.ClockOut();
        _t.At("07:00", 1);
        Assert.Equal(180, T.Balance);
    }

    [Fact]
    public void The_starting_point_and_corrections_are_kept()
    {
        T.SetStart(new(Monday.AddDays(2), 390, 12.5m));
        Work(Monday, 3); // before the start, so it doesn't count
        Work(Monday.AddDays(2), 9);
        T.AddCorrection(Today, -300, "Paid out");
        Assert.Equal(390 + 60 - 300, T.Balance);
        T.Undo();
        Assert.Equal(450, T.Balance);
        T.AddCorrection(Monday.AddDays(2), -60, "Paid out");
        _t.Restart();
        Assert.Equal(390, T.Balance);
        T.RemoveCorrection(T.Corrections[0]);
        Assert.Equal(450, T.Balance);
        T.Undo();
        Assert.Equal("Paid out", Assert.Single(T.Corrections).Note);
    }

    [Fact]
    public void Days_off()
    {
        T.SetStart(new(Monday, 0, 25));
        Assert.Equal(5, T.SetAbsence(Monday, Monday.AddDays(6), new(AbsenceKind.Vacation, false))); // no weekend
        Assert.Equal((0, 0, 0), (T.Balance, T.OwnOn(Monday), T.ContractOn(Monday)));
        T.SetAbsence(Monday, Monday, new(AbsenceKind.TimeOff, false)); // uses up overtime
        T.SetAbsence(Monday.AddDays(1), Monday.AddDays(1), new(AbsenceKind.Sick, true));
        Assert.Equal((-480 - 240, 0, 270), (T.Balance, T.OwnOn(Monday), T.OwnOn(Monday.AddDays(1))));
        Assert.Equal(new VacationDays(22, 1, 2), T.Vacation); // Wednesday and today, tomorrow planned
        _t.Restart();
        Assert.Equal(new VacationDays(22, 1, 2), T.Vacation);
        T.SetAbsence(Today, Today, null);
        Assert.Equal(23, T.Vacation.Available);
        T.Undo();
        Assert.Equal(22, T.Vacation.Available);
        Assert.Equal(0, T.SetAbsence(new(2027, 1, 16), new(2027, 1, 17), new(AbsenceKind.Vacation, false)));
    }

    [Fact]
    public void Vacation_left_over_moves_to_the_next_year()
    {
        T.SetStart(new(Monday, 0, 8.5m));
        T.SetVacationPerYear(30);
        T.SetAbsence(Today.AddDays(1), Today.AddDays(1), new(AbsenceKind.Vacation, true));
        T.SetAbsence(new(2028, 1, 3), new(2028, 1, 5), new(AbsenceKind.Vacation, false));
        Assert.Equal(new VacationDays(8, 0.5m, 0), T.Vacation); // next year's days come out of next year's
        Assert.Equal(new VacationDays(35, 3, 0), T.VacationIn(2028));
    }

    [Fact]
    public void A_scenario_plans_ahead_and_leaves_the_real_times_alone()
    {
        T.SetStart(new(Monday, 120, 25));
        foreach (var i in Enumerable.Range(0, 3))
            Work(Monday.AddDays(i), 8);
        _t.At("08:00"); T.ClockIn();
        _t.At("12:00");
        var (s, store) = T.Scenario();
        Assert.Equal("08:00-12:00 G, 12:00-12:30 break, 12:30-16:30 G", string.Join(", ", s[Today].Segments(0).Select(x => $"{TimeText.Clock(x.From)}-{TimeText.Clock(x.To)} {(x.Project == 0 ? "G" : "break")}")));
        // Friday is empty: 8 standard hours are left, and the balance expects the own goal of 5.
        Assert.Equal((32 * 60, 40 * 60, 480, 120 - 180), (s.LookAhead(Monday).Worked, s.LookAhead(Monday).Standard, s.LookAhead(Monday).LeftInWeek, s.LookAhead(Monday).BalanceAfterWeek));
        Assert.Null(s.Draw(Today, 0, 16 * 60 + 30, 18 * 60 + 30));
        Assert.Equal((360, 60), (s.LookAhead(Monday).LeftInWeek, s.LookAhead(Monday).BalanceAfterWeek));
        Assert.Null(s.Draw(Today.AddDays(1), 0, 8 * 60, 15 * 60)); // gets its break
        Assert.Equal((390, 30), (s.Worked(Today.AddDays(1)), s.Breaks(Today.AddDays(1))));
        s.Undo();
        s.SetAbsence(Today.AddDays(1), Today.AddDays(1), new(AbsenceKind.TimeOff, false));
        Assert.Equal(120 + 120 - 480, s.LookAhead(Monday).BalanceAfterWeek);
        Assert.Equal(5, s.FillWithGoals(Enumerable.Range(4, 6).Select(i => Today.AddDays(i)).Where(T.Goals.IsWorkday).Append(Today)));
        store.Dispose();
        _t.Restart();
        Assert.Equal((true, true, 0), (T[Today].IsOpen, T[Today.AddDays(1)].IsEmpty, T.Absences.Count));
        Assert.Equal(120 - 240, T.Balance);
    }

    [Fact]
    public void A_new_contract_leaves_earlier_days_alone()
    {
        Work(Monday, 8);
        Work(Monday.AddDays(1), 8);
        Work(Monday.AddDays(2), 8);
        T.SetGoals(T.Goals.WithContract(Goals.Week(360), Monday.AddDays(1)));
        Assert.Equal(240, T.Balance);
        T.SetGoals(T.Goals.WithContract(Goals.Week(420), Monday.AddDays(2)));
        _t.Restart();
        Assert.Equal([480, 360, 420], Enumerable.Range(0, 3).Select(i => T.ContractOn(Monday.AddDays(i))));
        T.SetGoals(T.Goals.WithContract(Goals.Week(300), Monday.AddDays(1))); // replaces the later change
        Assert.Equal([480, 300, 300], Enumerable.Range(0, 3).Select(i => T.ContractOn(Monday.AddDays(i))));
        T.SetGoals(T.Goals.WithContract(Goals.Week(450), null));
        Assert.Equal(90, T.Balance);
    }

    [Fact]
    public void New_workdays_leave_earlier_days_alone()
    {
        T.SetStart(new(Monday, 0, 25));
        T.SetGoals(T.Goals.WithContract([0, 0, 0, 480, 0, 300, 0], Today));
        _t.Restart();
        Assert.Equal([480, 480, 480, 480, 0, 300, 0], Enumerable.Range(0, 7).Select(i => T.ContractOn(Monday.AddDays(i))));
        Assert.Equal(300, T.OwnOn(Monday.AddDays(5))); // the same as the standard hours, as nothing else is set
        Assert.Equal((780, 2), (T.Goals.ContractPerWeek, T.SetAbsence(Today, Today.AddDays(6), new(AbsenceKind.Vacation, false))));
    }

    [Fact]
    public void A_day_that_becomes_a_holiday_gives_its_vacation_day_back()
    {
        var eve = new DateOnly(2027, 12, 24);
        T.SetStart(new(Monday, 0, 25));
        T.SetAbsence(eve, eve, new(AbsenceKind.Vacation, false));
        Assert.Equal(24, T.Vacation.Available);
        T.SetGoals(T.Goals.WithHoliday("christmas-eve", true));
        Assert.Equal((25, 0), (T.Vacation.Available, T.ContractOn(eve)));
        T.SetGoals(T.Goals.WithState(Holidays.States.First(s => s.Name == "Salzburg")).WithHoliday("st-rupert", true));
        _t.Restart();
        Assert.Equal(("salzburg", "St Rupert's Day", 15), (T.Goals.State, T.Goals.HolidayOn(new(2027, 9, 24))?.Name, T.Goals.Free.Count));
        T.SetGoals(T.Goals.WithState(null)); // the day goes with its state
        Assert.Equal((null, 14), (T.Goals.HolidayOn(new(2027, 9, 24)), T.Goals.Free.Count));
    }

    [Fact]
    public void A_half_holiday_halves_the_day_and_a_vacation_day_on_it_costs_half()
    {
        var (eve, friday) = (new DateOnly(2027, 12, 24), new DateOnly(2027, 12, 17));
        T.SetStart(new(Monday, 0, 25));
        T.SetGoals(T.Goals.WithHoliday("christmas-eve", true, true));
        Assert.Empty(T.HalfDays);
        T.SetHalfDays(AbsenceKind.TimeOff, true);
        T.SetHalfDays(AbsenceKind.Sick, true);
        T.SetHalfDays(AbsenceKind.TimeOff, false);
        _t.Restart();
        Assert.Equal([AbsenceKind.Sick], T.HalfDays);
        Assert.Equal((true, true, 240, 480), (T.Goals.IsWorkday(eve), T.Goals.IsHalfHoliday(eve), T.ContractOn(eve), T.ContractOn(friday)));
        Assert.Equal(1, T.SetAbsence(eve, eve, new(AbsenceKind.Vacation, false)));
        Assert.Equal((24.5m, 0), (T.Vacation.Available, T.ContractOn(eve)));
        T.SetGoals(T.Goals.WithHoliday("christmas-eve", true)); // a whole holiday again
        Assert.Equal((25m, 0), (T.Vacation.Available, T.ContractOn(eve)));
    }

    [Fact]
    public void Days_that_do_not_follow_each_other_can_be_set_and_are_previewed_first()
    {
        T.SetStart(new(Monday, 0, 25));
        DateOnly[] days = [Monday, Monday.AddDays(2), Today.AddDays(1), Today.AddDays(4)];
        var year = T.VacationYear(Today);
        var preview = T.Preview(days, new(AbsenceKind.Vacation, false), year);
        Assert.Equal(new AbsencePreview(4, -4, 2, 2, 480 + 480), preview); // the first two days were missing
        Assert.Equal(4, T.SetAbsence(days, new(AbsenceKind.Vacation, false)));
        Assert.Equal(new VacationDays(21, 2, 2), T.Vacation);
        Assert.Equal(0, T.Preview(days, new(AbsenceKind.Vacation, false), year).Days);
        T.Undo();
        Assert.Equal(25, T.Vacation.Available);
    }

    [Fact]
    public void The_vacation_year_can_begin_in_another_month()
    {
        T.SetStart(new(Monday, 0, 10));
        T.SetVacationMonth(4);
        Assert.Equal((2026, 10m), (T.VacationYear(Today), T.Vacation.Available));
        T.SetAbsence(new(2027, 4, 5), new(2027, 4, 6), new(AbsenceKind.Vacation, false));
        Assert.Equal(new VacationDays(10, 0, 0), T.Vacation);
        Assert.Equal(new VacationDays(33, 2, 0), T.VacationIn(2027));
    }

    [Fact]
    public void The_break_rule_and_the_usual_times_are_used()
    {
        T.SetGoals(T.Goals with { BreakAfter = 240, Break = 45 });
        T.SetPreferences(T.Preferences with { UsualStart = 7 * 60, UsualBreak = 11 * 60 });
        _t.Restart();
        Work(Monday, 5);
        T.AddMissingBreak(Monday);
        Assert.Equal("08:00-11:00 G, 11:00-11:45 break, 11:45-13:00 G", _t.Show(Monday));
        T.SetGoals(T.Goals with { Break = 0 });
        Work(Monday.AddDays(1), 9);
        Assert.False(T.LacksBreak(Monday.AddDays(1)));
    }
}
