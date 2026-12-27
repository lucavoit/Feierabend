using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.TimeText;

namespace Feierabend;

/// <summary>A copy of the times to draw in, and what it would mean for the week, the month and the balance.</summary>
internal sealed class Scenario : IDisposable
{
    private readonly Store _store, _plainStore;

    public Tracker Tracker { get; }
    /// <summary>The same copy without any changes, to compare with.</summary>
    public Tracker Plain { get; }
    public DateTime Made { get; }
    public int Week { get; set; }

    public Scenario(Tracker real)
    {
        (Tracker, _store) = real.Scenario();
        (Plain, _plainStore) = real.Scenario();
        Made = real.Clock;
    }

    public void Dispose()
    {
        _store.Dispose();
        _plainStore.Dispose();
    }
}

internal static class WhatIfView
{
    public static (Control Top, Control Aside, IReadOnlyList<DateOnly> Dates) Build(Scenario scenario, DateOnly monday, Action show, Action startOver, Action<string> tell)
    {
        var t = scenario.Tracker;
        var dates = Enumerable.Range(0, 7).Select(monday.AddDays).ToList();
        string Date(DateOnly d) => d.ToString("d MMM", CultureInfo.InvariantCulture);
        void Turn(int week)
        {
            scenario.Week = week;
            show();
        }

        var title = Look.Heading($"What if, {Date(monday)} to {Date(dates[6])}", 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var previous = Look.Button("PlanPrevious", "‹", () => Turn(scenario.Week - 1)).Say("Previous week");
        previous.IsEnabled = scenario.Week > 0;
        var nav = Look.Side(title, previous, Look.Button("PlanNext", "›", () => Turn(scenario.Week + 1)).Say("Next week"));
        if (scenario.Week != 0)
            nav.Children.Add(Look.Button("PlanThisWeek", "This week", () => Turn(0)));
        Button off = null!;
        off = Look.Button("PlanDayOff", "Add days off", () => BalanceView.AddAbsence(t, off, dates.FirstOrDefault(d => d >= t.Today, dates[0])));
        var over = Look.Button("StartOver", "Start over", startOver);
        over.IsEnabled = t.CanUndo;
        var actions = Look.Side(Look.Button("FillGoals", "Fill with your goals", () =>
        {
            if (t.FillWithGoals(dates) == 0)
                tell("There are no empty workdays left in this week.");
        }), off, over);
        var (now, plain) = (t.LookAhead(monday), scenario.Plain.LookAhead(monday));
        var (balance, change) = (now.BalanceAfterWeek, now.BalanceAfterWeek - plain.BalanceAfterWeek);
        var answer = Look.Label($"You would end this week {Words.Ahead(balance)}{(change == 0 ? "" : $", {Long(change)} {(change > 0 ? "more" : "less")} than without your changes")}.", 18, FontWeight.Bold);
        answer.Name = "PlanAnswer";
        var top = Look.Stack(10, nav, answer, Look.Label("Draw, move or shorten anything here, also on days to come. Your real times stay as they are.", color: "Dim"), actions);

        var month = now.MonthEnd.ToString("MMMM", CultureInfo.InvariantCulture);
        var aside = Look.Stack(16,
            Figure("PlanWorked", "Work this week", Duration(now.Worked), "Ink", $"of {Duration(now.Standard)} standard hours"),
            Figure("PlanLeftWeek", "Still to work this week", now.LeftInWeek > 0 ? Duration(now.LeftInWeek) : "Done", "Ink", null),
            Figure("PlanLeftMonth", $"Still to work in {month}", now.LeftInMonth > 0 ? Duration(now.LeftInMonth) : "Done", "Ink", null),
            Balance("PlanBalanceWeek", now.WeekEnd, now.BalanceAfterWeek, plain.BalanceAfterWeek),
            Balance("PlanBalanceMonth", now.MonthEnd, now.BalanceAfterMonth, plain.BalanceAfterMonth),
            Look.Label("Workdays you leave empty count with your own goal here.", 14, color: "Dim"));
        return (top, aside, dates);

        StackPanel Balance(string name, DateOnly date, int balance, int before) =>
            Figure(name, $"Balance on {Date(date)}", Signed(balance), balance < 0 ? "Hot" : "Good", balance == before ? null : $"{Signed(balance - before)} through your changes");
    }

    private static StackPanel Figure(string name, string caption, string value, string color, string? note)
    {
        var number = Look.Heading(value, 24, color);
        number.Name = name;
        var figure = Look.Stack(1, Look.Label(caption, 14, color: "Dim"), number);
        if (note is not null)
            figure.Children.Add(Look.Label(note, 14, color: "Dim"));
        return figure;
    }
}
