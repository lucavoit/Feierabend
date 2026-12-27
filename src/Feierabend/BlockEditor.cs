using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.TimeText;

namespace Feierabend;

/// <summary>The small popup on a block: its times, its project, and delete. Also adds an entry by typing.</summary>
internal static class BlockEditor
{
    /// <summary>The popup that is open, for tests.</summary>
    internal static Flyout? Current { get; private set; }

    public static void Open(Tracker tracker, Control at, DateOnly date, Segment s, Action<int> picked, Action closed)
    {
        var flyout = NewFlyout(closed);
        var (from, to, error) = (Time("EditFrom", s.From, "From"), Time("EditTo", s.To, "To"), Problem());
        to.IsVisible = !s.Running;

        // Saves typed times. False when they can't be used.
        bool Save(int? project)
        {
            if (Parse(from.Text) is not { } a || (s.Running ? s.To : Parse(to.Text)) is not { } b)
                return Fail(error, "Type times like 8:30.");
            string? problem = null;
            if (project is { } drawn && s.Project == Project.General && !s.Running)
                problem = tracker.Draw(date, drawn, a, b);
            else
            {
                if (a != s.From || b != s.To)
                    problem = tracker.Resize(date, s, a, b);
                s = problem is null ? s with { From = a, To = b } : s;
                if (problem is null && project is { } p && p != s.Project)
                    problem = tracker.Assign(date, s, p);
            }
            return problem is null || Fail(error, problem);
        }

        var times = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { from, Look.Label(s.Running ? "until now" : "to"), to } };
        var list = Projects(tracker, s.Project, p => { if (Save(p)) { picked(p); flyout.Hide(); } });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (tracker.CanDelete(date, s))
            buttons.Children.Add(Look.Button("EditDelete", "Delete", () => { flyout.Hide(); tracker.Delete(date, s); }));
        buttons.Children.Add(Look.Button("EditDone", "Done", () => { if (Save(null)) flyout.Hide(); }, true));
        Show(flyout, at, Look.Stack(10, times, error, list, buttons), () => { if (Save(null)) flyout.Hide(); });
    }

    public static void OpenNew(Tracker tracker, Control at, IReadOnlyList<DateOnly> dates)
    {
        var flyout = NewFlyout(() => at.Focus());
        var days = dates.Where(d => d <= tracker.Today).ToList();
        var day = new ComboBox { Name = "NewDay", ItemsSource = days.Select(d => d.ToString("dddd, d MMMM", System.Globalization.CultureInfo.InvariantCulture)).ToList(), SelectedIndex = days.Count - 1, HorizontalAlignment = HorizontalAlignment.Stretch }.Say("Day");
        var (from, to, error) = (Time("NewFrom", null, "From"), Time("NewTo", null, "To"), Problem());
        var times = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { from, Look.Label("to"), to } };
        var list = Projects(tracker, null, p =>
        {
            if (Parse(from.Text) is not { } a || Parse(to.Text) is not { } b)
                Fail(error, "Type times like 8:30.");
            else if (tracker.Draw(days[day.SelectedIndex], p, a, b) is { } problem)
                Fail(error, problem);
            else
                flyout.Hide();
        });
        Show(flyout, at, Look.Stack(10, day, times, error, Look.Label("Choose what it was to add it.", 14, color: "Dim"), list), null);
    }

    private static Flyout NewFlyout(Action closed)
    {
        var flyout = new Flyout { Placement = PlacementMode.RightEdgeAlignedTop };
        flyout.Closed += (_, _) => { Current = null; closed(); };
        return flyout;
    }

    private static void Show(Flyout flyout, Control at, StackPanel body, Action? enter)
    {
        body.Width = 250;
        body.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.Source is Button || enter is null)
                return;
            e.Handled = true;
            enter();
        };
        flyout.Content = body;
        Current = flyout;
        flyout.ShowAt(at);
    }

    private static TextBox Time(string name, int? value, string label) =>
        new TextBox { Name = name, Text = value is { } v ? Clock(v) : "", PlaceholderText = label, Width = 84, MaxLength = 5 }.Say(label);

    private static TextBlock Problem()
    {
        var text = Look.Label("", 14, FontWeight.SemiBold, "Hot");
        text.Name = "EditProblem";
        text.IsVisible = false;
        return text;
    }

    private static bool Fail(TextBlock error, string text)
    {
        (error.Text, error.IsVisible) = (text, true);
        return false;
    }

    private static ScrollViewer Projects(Tracker tracker, int? current, Action<int> pick)
    {
        var rows = tracker.Projects.Where(p => !p.Archived || p.Id == current)
            .Select(p => Look.Row("Pick_" + p.Id, Look.Line(Look.Dot(p.Color), Look.Label(p.Name, weight: p.Id == current ? FontWeight.Bold : FontWeight.Medium)), () => pick(p.Id), p.Id == current)).ToList();
        var pause = new Border { Width = 13, Height = 13, CornerRadius = new(4), BorderThickness = new(2), VerticalAlignment = VerticalAlignment.Center }.Paint(Border.BorderBrushProperty, "Dim");
        rows.Add(Look.Row("Pick_break", Look.Line(pause, Look.Label("Break", weight: FontWeight.Medium)), () => pick(Project.Break), current == Project.Break));
        foreach (var r in rows)
            r.MinHeight = 38;
        return new() { MaxHeight = 280, Content = Look.Stack(0, rows) };
    }
}
