using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>The small popup on a block: its times, its project, and delete. Also adds an entry by typing.</summary>
internal static class BlockEditor
{
    /// <summary>The popup that is open, for tests.</summary>
    internal static Flyout? Current { get; private set; }

    public static void Open(Tracker tracker, Control at, DateOnly date, Segment s, Action<int> picked, Action closed)
    {
        var flyout = NewFlyout(closed);
        var (from, to, error) = (Time("EditFrom", s.From, T("From", "Von")), Time("EditTo", s.To, T("To", "Bis")), Problem());
        to.IsVisible = !s.Running;

        // Saves typed times. False when they can't be used.
        bool Save(int? project)
        {
            if (Parse(from.Text) is not { } a || (s.Running ? s.To : Parse(to.Text)) is not { } b)
                return Fail(error, T("Type times like 8:30.", "Gib Zeiten ein wie 8:30."));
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

        var times = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { from, Look.Label(s.Running ? T("until now", "bis jetzt") : T("to", "bis")), to } };
        var list = Projects(tracker, s.Project, p => { if (Save(p)) { picked(p); flyout.Hide(); } });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (tracker.CanDelete(date, s))
            buttons.Children.Add(DeleteButton(() => { flyout.Hide(); tracker.Delete(date, s); }));
        var done = Look.Button("EditDone", T("Done", "Fertig"), () => { if (Save(null)) flyout.Hide(); });
        Look.Fill(done, Look.Petrol, Look.White);
        done.Resources["ButtonBackgroundPointerOver"] = Look.PetrolOver;
        buttons.Children.Add(done);
        Show(flyout, at, Look.Stack(10, times, error, list, buttons), () => { if (Save(null)) flyout.Hide(); });
    }

    /// <summary>A red button with a bin. The first click asks again on the button itself, the second one deletes.</summary>
    private static Button DeleteButton(Action delete)
    {
        const string Bin = "M4,7h16M9,7V4h6v3M6,7l1,13h10l1,-13M10,11v5M14,11v5", Check = "M5,12.5l4.5,4.5L19,7.5";
        var armed = false;
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        Button? button = null;
        void Show()
        {
            var ink = armed ? Look.White : Look.Paint("#C93F20");
            var text = Look.Label(armed ? T("Sure? Click again", "Sicher? Noch einmal klicken") : T("Delete", "Löschen"), 14, FontWeight.Medium, armed ? "White" : "Hot");
            button!.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Look.Line(armed ? Check : Bin, ink), text } };
            Look.Fill(button, armed ? Look.Paint("#C93F20") : Brushes.Transparent, ink);
            button.Resources["ButtonBackgroundPointerOver"] = armed ? Look.Paint("#A8341A") : Look.Paint("#1AC93F20");
            button.BorderThickness = new(1);
            button.BorderBrush = Look.Paint("#C93F20");
            foreach (var state in new[] { "", "PointerOver", "Pressed" })
                button.Resources["ButtonBorderBrush" + state] = button.BorderBrush;
        }
        button = Look.Button("EditDelete", "", () =>
        {
            if (armed)
            {
                timer.Stop();
                delete();
                return;
            }
            (armed, button!.Tag) = (true, "armed");
            Show();
            timer.Start();
        });
        timer.Tick += (_, _) => { timer.Stop(); armed = false; button.Tag = null; Show(); };
        button.LostFocus += (_, _) => { if (armed) { timer.Stop(); armed = false; button.Tag = null; Show(); } };
        button.DetachedFromVisualTree += (_, _) => timer.Stop();
        (button.MinHeight, button.Padding, button.FontSize) = (32, new(10, 3), 14);
        button.Say(T("Delete this entry", "Diesen Eintrag löschen"));
        Show();
        return button;
    }

    public static void OpenNew(Tracker tracker, Control at, IReadOnlyList<DateOnly> dates)
    {
        var flyout = NewFlyout(() => at.Focus());
        var days = dates.Where(d => d <= tracker.Today).ToList();
        var day = new ComboBox { Name = "NewDay", ItemsSource = days.Select(d => d.In("dddd, d MMMM")).ToList(), SelectedIndex = days.Count - 1, HorizontalAlignment = HorizontalAlignment.Stretch }.Say(T("Day", "Tag"));
        var (from, to, error) = (Time("NewFrom", null, T("From", "Von")), Time("NewTo", null, T("To", "Bis")), Problem());
        var times = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { from, Look.Label(T("to", "bis")), to } };
        var list = Projects(tracker, null, p =>
        {
            if (Parse(from.Text) is not { } a || Parse(to.Text) is not { } b)
                Fail(error, T("Type times like 8:30.", "Gib Zeiten ein wie 8:30."));
            else if (tracker.Draw(days[day.SelectedIndex], p, a, b) is { } problem)
                Fail(error, problem);
            else
                flyout.Hide();
        });
        Show(flyout, at, Look.Stack(10, day, times, error, Look.Label(T("Choose what it was to add it.", "Wähl aus, was es war, um es einzutragen."), 14, color: "Dim"), list), null);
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
        var text = Look.Label("", 14, FontWeight.Medium, "Hot");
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
        var list = Look.Stack(0);
        foreach (var (group, projects) in tracker.Grouped(tracker.Projects.Where(p => !p.Archived || p.Id == current)))
        {
            if (group is not null)
                list.Children.Add(ProjectLook.GroupLabel(group.Name));
            foreach (var p in projects)
                Add(Look.Row("Pick_" + p.Id, Look.Line(ProjectLook.Mark(tracker, p), Look.Label(p.Name, weight: p.Id == current ? FontWeight.Medium : FontWeight.Normal)), () => pick(p.Id), p.Id == current));
        }
        var pause = new Border { Width = 13, Height = 13, Margin = new(5.5, 0), CornerRadius = new(4), BorderThickness = new(2), VerticalAlignment = VerticalAlignment.Center }.Paint(Border.BorderBrushProperty, "Dim");
        Add(Look.Row("Pick_break", Look.Line(pause, Look.Label(T("Break", "Pause"))), () => pick(Project.Break), current == Project.Break));
        return new() { MaxHeight = 280, Content = list };

        void Add(Button row)
        {
            row.MinHeight = 38;
            list.Children.Add(row);
        }
    }
}
