using Feierabend.Core;
using Xunit;

namespace Feierabend.Tests;

public sealed class BreaksTests : IDisposable
{
    private readonly TestTracker _t = new();
    public void Dispose() => _t.Dispose();

    private string Found(int year, bool weeks = false) => string.Join(", ", Breaks.Find(_t.Tracker, year, weeks).Select(b => $"{b.From:d.M.}-{b.To:d.M.} {b.Days}/{b.Cost.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}"));

    [Fact]
    public void Long_weekends_are_found_around_the_holidays()
    {
        Assert.Equal("6.5.-9.5. 4/1, 27.5.-30.5. 4/1, 23.10.-26.10. 4/1, 4.12.-8.12. 5/2", Found(2027));
        _t.At("08:00", -20); // Christmas 2026
        Assert.StartsWith("1.1.-6.1. 6/2, 6.5.-9.5. 4/1", Found(2027));
        Assert.Equal("easter-monday", Breaks.Find(_t.Tracker, 2027, true).First(b => b.From.Month == 3).Reason.Id);
    }

    [Fact]
    public void Whole_weeks_cost_less_with_a_holiday_in_them()
    {
        var found = Breaks.Find(_t.Tracker, 2027, true);
        Assert.NotEmpty(found);
        Assert.All(found, b => Assert.True(b.Days >= 9 && b.Cost <= 5, $"{b}"));
        Assert.All(found.Zip(found.Skip(1)), p => Assert.True(p.First.To < p.Second.From));
        Assert.Empty(Breaks.Find(_t.Tracker, 2026, true)); // over
    }

    [Fact]
    public void A_planned_break_is_not_suggested_again()
    {
        var first = Breaks.Find(_t.Tracker, 2027, false)[0];
        _t.Tracker.SetAbsence(first.Take, new(AbsenceKind.Vacation, false));
        Assert.StartsWith("27.5.-30.5.", Found(2027));
        _t.Tracker.Undo();
        Assert.StartsWith("6.5.-9.5.", Found(2027));
    }

    [Fact]
    public void Someone_without_workdays_gets_no_suggestions()
    {
        _t.Tracker.SetGoals(_t.Tracker.Goals with { Contract = [0, 0, 0, 0, 0, 0, 0] });
        Assert.Equal("", Found(2028) + Found(2028, true));
    }
}
