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
    public static (Control Top, IReadOnlyList<DateOnly> Dates) Build(Scenario scenario, DateOnly monday, Action show, Action startOver, Action<string> tell)
    {
        var t = scenario.Tracker;
        var dates = Enumerable.Range(0, 7).Select(monday.AddDays).ToList();
        string Date(DateOnly d) => d.ToString("d MMM", CultureInfo.InvariantCulture);
        void Turn(int week)
        {
            scenario.Week = week;
            show();
        }

        var title = Look.Heading("What if", 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var range = Look.Label($"{Date(monday)} to {Date(dates[6])}", 16, FontWeight.Bold);
        range.VerticalAlignment = VerticalAlignment.Center;
        var previous = Look.Button("PlanPrevious", "‹", () => Turn(scenario.Week - 1)).Say("Previous week");
        previous.IsEnabled = scenario.Week > 0;
        var nav = Look.Side(title, previous, range, Look.Button("PlanNext", "›", () => Turn(scenario.Week + 1)).Say("Next week"));
        if (scenario.Week != 0)
            nav.Children.Add(Look.Button("PlanThisWeek", "This week", () => Turn(0)));
        Button off = null!;
        off = Look.Button("PlanDayOff", "Days off", () => BalanceView.AddAbsence(t, off, dates.FirstOrDefault(d => d >= t.Today, dates[0])));
        var over = Look.Button("StartOver", "Start over", startOver);
        over.IsEnabled = t.CanUndo;
        var draft = new Border { Padding = new(12, 3), CornerRadius = new(99), VerticalAlignment = VerticalAlignment.Center, Child = Look.Label("Draft, nothing real changes", 14, FontWeight.SemiBold) }.Paint(Border.BackgroundProperty, "Soft");
        var head = new Grid { ColumnDefinitions = new("*,Auto") };
        var actions = Look.Side(draft, off, over);
        Grid.SetColumn(actions, 1);
        head.Children.Add(nav);
        head.Children.Add(actions);

        var (now, plain) = (t.LookAhead(monday), scenario.Plain.LookAhead(monday));
        var (vacation, vacationPlain) = (t.Vacation.Available, scenario.Plain.Vacation.Available);
        var figures = Look.Side(
            Figure("PlanBalanceWeek", $"Balance on {Date(now.WeekEnd)}", Signed(now.BalanceAfterWeek), now.BalanceAfterWeek < 0 ? "Hot" : "Good", Delta(now.BalanceAfterWeek - plain.BalanceAfterWeek)),
            Figure("PlanBalanceMonth", $"Balance on {Date(now.MonthEnd)}", Signed(now.BalanceAfterMonth), now.BalanceAfterMonth < 0 ? "Hot" : "Good", Delta(now.BalanceAfterMonth - plain.BalanceAfterMonth)),
            Figure("PlanVacation", "Vacation left", Words.Days(vacation), "Ink", vacation == vacationPlain ? null : $"{(vacation > vacationPlain ? "+" : "−")}{Words.Days(Math.Abs(vacation - vacationPlain))}"));
        var hint = Look.Label("Drag the sun to move Feierabend. Solid is done, dashed is planned.", 15, color: "Dim");
        hint.Name = "PlanHint";
        return (Look.Stack(10, head, figures, hint), dates);

        static string? Delta(int change) => change == 0 ? null : $"{Signed(change)} vs. your goals";
    }

    private static StackPanel Figure(string name, string caption, string value, string color, string? note)
    {
        var number = Look.Heading(value, 30, color);
        number.Name = name;
        var figure = Look.Stack(1, Look.Label(caption, 14, color: "Dim"), number);
        figure.Margin = new(0, 0, 36, 0);
        if (note is not null)
            figure.Children.Add(Look.Label(note, 14, color: "Dim"));
        return figure;
    }
}
