using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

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
        string Date(DateOnly d) => d.In("d MMMM");
        void Turn(int week)
        {
            scenario.Week = week;
            show();
        }

        var title = Look.Heading(T("What if", "Was wäre wenn"), 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var range = Look.Label(Words.Span(monday, dates[6]));
        range.VerticalAlignment = VerticalAlignment.Center;
        var previous = Look.Arrow("PlanPrevious", "‹", () => Turn(scenario.Week - 1)).Say(T("Previous week", "Vorige Woche"));
        previous.IsEnabled = scenario.Week > 0;
        var nav = Look.Side(title, previous, range, Look.Arrow("PlanNext", "›", () => Turn(scenario.Week + 1)).Say(T("Next week", "Nächste Woche")));
        if (scenario.Week != 0)
            nav.Children.Add(Look.Button("PlanThisWeek", T("This week", "Diese Woche"), () => Turn(0)));
        Button off = null!;
        off = Look.Button("PlanDayOff", T("Days off", "Freie Tage"), () => BalanceView.AddAbsence(t, off, dates.FirstOrDefault(d => d >= t.Today, dates[0])));
        var over = Look.Button("StartOver", T("Start over", "Neu beginnen"), startOver);
        over.IsEnabled = t.CanUndo;
        var head = new Grid { ColumnDefinitions = new("*,Auto") };
        var actions = Look.Side(off, over);
        Grid.SetColumn(actions, 1);
        head.Children.Add(nav);
        head.Children.Add(actions);

        var (now, plain) = (t.LookAhead(monday), scenario.Plain.LookAhead(monday));
        var (vacation, vacationPlain) = (t.Vacation.Available, scenario.Plain.Vacation.Available);
        var figures = Look.Side(
            Figure("PlanBalanceWeek", T($"Balance on {Date(now.WeekEnd)}", $"Saldo am {Date(now.WeekEnd)}"), Signed(now.BalanceAfterWeek), now.BalanceAfterWeek < 0 ? "Hot" : "Good", Delta(now.BalanceAfterWeek - plain.BalanceAfterWeek)),
            Figure("PlanBalanceMonth", T($"Balance on {Date(now.MonthEnd)}", $"Saldo am {Date(now.MonthEnd)}"), Signed(now.BalanceAfterMonth), now.BalanceAfterMonth < 0 ? "Hot" : "Good", Delta(now.BalanceAfterMonth - plain.BalanceAfterMonth)));
        if (vacation != vacationPlain) // otherwise it is the number in the menu
            figures.Children.Add(Figure("PlanVacation", T("Vacation left", "Offener Urlaub"), Words.Days(vacation), "Ink", $"{(vacation > vacationPlain ? "+" : "−")}{Words.Days(Math.Abs(vacation - vacationPlain))}"));
        var hint = Look.Label(T("A draft. Drag the sun to move Feierabend.", "Ein Entwurf. Zieh die Sonne, um den Feierabend zu verschieben."), color: "Dim");
        hint.Name = "PlanHint";
        return (Look.Stack(10, head, hint, figures), dates);

        static string? Delta(int change) => change == 0 ? null : T($"{Signed(change)} vs. your goals", $"{Signed(change)} gegenüber deinen Zielen");
    }

    private static StackPanel Figure(string name, string caption, string value, string color, string? note)
    {
        var number = Look.Heading(value, 27, color);
        number.Name = name;
        var figure = Look.Stack(1, Look.Label(caption, 14, color: "Dim"), number);
        figure.Margin = new(0, 0, 36, 0);
        if (note is not null)
            figure.Children.Add(Look.Label(note, 14, color: "Dim"));
        return figure;
    }
}
