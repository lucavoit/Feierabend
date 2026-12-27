using Feierabend.Core;

namespace Feierabend.Tests;

/// <summary>What the first start saves, and what it leaves alone when it is repeated.</summary>
public sealed class SetupTests : IDisposable
{
    private static readonly DateOnly Today = TestTracker.Thursday, Monday = Today.AddDays(-3);
    private static readonly string[] Colors = ["#111111", "#222222", "#333333"];
    private readonly TestTracker _t = new();
    private Tracker T => _t.Tracker;

    public void Dispose() => _t.Dispose();

    [Fact]
    public void Is_asked_for_once()
    {
        Assert.True(T.NeedsSetup);
        var setup = new Setup(T);
        T.BeginSetup();
        T.AddProject("From Toggl", Colors[0], null);
        _t.Restart();
        Assert.True(T.NeedsSetup); // closed half way
        new Setup(T).Apply(Colors);
        Assert.False(T.NeedsSetup);
        _t.Restart();
        Assert.False(T.NeedsSetup);
        T.BeginSetup();
        Assert.False(T.NeedsSetup);
    }

    [Fact]
    public void Is_not_asked_for_when_the_app_was_used_before()
    {
        T.ClockIn();
        Assert.False(T.NeedsSetup);
    }

    [Fact]
    public void Saves_nothing_before_the_end()
    {
        var setup = new Setup(T) { Balance = 60, VacationLeft = 3 };
        setup.Projects.Add(new(null, "Webshop", "4711"));
        Assert.Equal((0, 25m, 1), (T.Balance, T.Vacation.Available, T.Projects.Count));
        setup.Apply(Colors);
        Assert.Equal((60, 3m, 2), (T.Balance, T.Vacation.Available, T.Projects.Count));
    }

    [Fact]
    public void Times_from_Toggl_do_not_change_the_balance_of_today()
    {
        var setup = new Setup(T);
        T.BeginSetup();
        T.AddDays("Import", [new(Monday) { Came = 480, Left = 1080 }]);
        _t.Restart();
        setup = new(T);
        Assert.Equal(0, setup.Balance);
        setup.Apply(Colors);
        Assert.Equal((Today, 0), (T.StartingPoint.Date, T.Balance));
        _t.Restart();
        Assert.Equal(0, T.Balance);
    }

    [Fact]
    public void Projects_get_a_colour_of_their_own_and_a_cost_centre_for_all_days()
    {
        var setup = new Setup(T);
        setup.Projects.AddRange([new(null, " Webshop ", " 4711 "), new(null, " ", "9"), new(null, "Support", "")]);
        setup.General.CostCentre = "1000";
        setup.Apply(Colors);
        Assert.Equal(["General", "Support", "Webshop"], T.Projects.Select(p => p.Name));
        Assert.Equal(["1000", null, "4711"], T.Projects.Select(p => p.CostCentreOn(new(2020, 1, 1))));
        Assert.NotEqual(T.Projects[1].Color, T.Projects[2].Color);
    }

    [Fact]
    public void Projects_from_Toggl_join_those_that_were_typed()
    {
        var setup = new Setup(T);
        setup.Projects.AddRange([new(null, "webshop", "4711"), new(null, "Support", ""), new(null, "", "")]);
        var id = T.AddProject("Webshop", Colors[0], null);
        setup.ReadProjects();
        Assert.Equal([("Webshop", "4711", (int?)id), ("Support", "", null)], setup.Projects.Select(p => (p.Name, p.CostCentre, p.Id)));
        setup.Apply(Colors);
        Assert.Equal("4711", T.Find(id).CostCentreOn(Today));
        Assert.Equal(3, T.Projects.Count);
    }

    [Fact]
    public void Repeating_it_without_a_change_changes_nothing()
    {
        T.SetStart(new(Monday, 90, 12));
        T.SetAbsence(Today.AddDays(1), Today.AddDays(1), new(AbsenceKind.Vacation, false));
        var id = T.AddProject("Webshop", Colors[0], "4711");
        Assert.Null(T.Draw(Monday, id, 480, 1080));
        var before = (T.StartingPoint, T.Balance, T.Vacation, T.Goals, T.Find(id));
        new Setup(T).Apply(Colors);
        Assert.Equal(before, (T.StartingPoint, T.Balance, T.Vacation, T.Goals, T.Find(id)));
    }

    [Fact]
    public void Repeating_it_with_new_numbers_starts_counting_today()
    {
        T.SetStart(new(Monday, 90, 12));
        T.SetAbsence(Today.AddDays(1), Today.AddDays(1), new(AbsenceKind.Vacation, false));
        var id = T.AddProject("Webshop", Colors[0], "4711");
        var setup = new Setup(T);
        Assert.Equal(12, setup.VacationLeft); // with the planned day
        (setup.Balance, setup.VacationLeft) = (-30, 10);
        setup.Projects[0].CostCentre = "4712";
        setup.Apply(Colors);
        Assert.Equal((new StartingPoint(Today, -30, 10), -30, 9m), (T.StartingPoint, T.Balance, T.Vacation.Available));
        Assert.Equal(("4711", "4712"), (T.Find(id).CostCentreOn(Today.AddDays(-1)), T.Find(id).CostCentreOn(Today)));
    }

    [Fact]
    public void New_standard_hours_leave_earlier_days_alone()
    {
        T.SetStart(new(Monday, 0, 25));
        var setup = new Setup(T);
        setup.SetHours([240, 0, 0, 360, 0, 0, 0], [300, 0, 0, 360, 0, 0, 0]);
        setup.Apply(Colors);
        Assert.Equal([462, 462, 462, 360, 0], Enumerable.Range(0, 5).Select(i => T.Goals.ContractOn(Monday.AddDays(i))));
        Assert.Equal(660, T.Goals.OwnPerWeek);
    }
}
