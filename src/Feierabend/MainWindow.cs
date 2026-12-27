using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Feierabend.Core;
using static Feierabend.Core.TimeText;

namespace Feierabend;

internal sealed class MainWindow : Window
{
    private static readonly string[] Pages = ["Today", "Week", "Projects", "Export", "Settings"];
    private readonly Tracker _tracker;
    private readonly Exporter _exporter;
    private readonly ApiServer _api;
    private readonly StackPanel _nav = new() { Spacing = 4, Margin = new(12, 16) };
    private readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly StackPanel _toast = new() { Orientation = Orientation.Horizontal, Spacing = 14 };
    private readonly Border _toastBox;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private Calendar? _calendar;
    private string _current = "Today";
    private int _week;
    private ExportPeriod _period = new(false, 0);
    private DateOnly _shown;

    public MainWindow(Tracker tracker, Exporter exporter, ApiServer api)
    {
        (_tracker, _exporter, _api) = (tracker, exporter, api);
        Title = "Feierabend";
        (Width, Height, MinWidth, MinHeight) = (1120, 780, 760, 520);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this.Paint(BackgroundProperty, "Bg");

        _toastBox = new() { Child = _toast, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 20), Padding = new(18, 6, 8, 6), CornerRadius = new(12), Background = Look.Paint("#2A1530") };
        var side = new Border { Width = 170, Child = _nav }.Paint(Border.BackgroundProperty, "Side");
        var main = new Panel { Children = { _page, _toastBox } };
        Grid.SetColumn(main, 1);
        Content = new Grid { ColumnDefinitions = new("Auto,*"), Children = { side, main } };

        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toastBox.IsVisible = false; };
        tracker.Changed += OnChanged;
        Closed += (_, _) => { tracker.Changed -= OnChanged; _toastTimer.Stop(); };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Z || e.KeyModifiers != KeyModifiers.Control || e.Source is TextBox)
                return;
            e.Handled = true;
            _tracker.Undo();
        };
        Go("Today");
    }

    private void OnChanged(string? label)
    {
        if (label is not null)
            Toast(label, true);
        else
            _toastBox.IsVisible = false;
        Build();
    }

    public void Tell(string text) => Toast(text, false);

    private void Toast(string text, bool undo)
    {
        _toast.Children.Clear();
        _toast.Children.Add(new TextBlock { Text = text, Foreground = Look.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 10) });
        if (undo)
        {
            var button = Look.Button("Undo", "Undo", _tracker.Undo);
            Look.Fill(button, Brushes.Transparent, Look.Paint("#FFC65C"));
            _toast.Children.Add(button);
        }
        _toastBox.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    internal void Go(string page)
    {
        _current = page;
        _week = 0;
        _nav.Children.Clear();
        foreach (var p in Pages)
            _nav.Children.Add(Look.Row("Nav" + p, Look.Label(p, 16, p == page ? FontWeight.Bold : FontWeight.Medium, p == page ? "Hot" : "Ink"), () => Go(p), p == page));
        Build();
    }

    /// <summary>Once a minute. Pages with fields to type in don't show the time, so they are left alone.</summary>
    public void Tick()
    {
        if (BlockEditor.Current is not null || _calendar?.View.Dragging == true || FocusManager?.GetFocusedElement() is TextBox)
            return; // not while something is being entered
        if (_current == "Today" || _shown != _tracker.Today)
            Build();
        else
            _calendar?.Refresh();
    }

    private void Build()
    {
        _shown = _tracker.Today;
        var focused = (FocusManager?.GetFocusedElement() as Control)?.Name;
        _page.Content = _current switch
        {
            "Today" => Today(),
            "Week" => Week(),
            "Projects" => new ProjectsView(_tracker),
            "Export" => new ExportView(_tracker, _exporter, _period, p => { _period = p; Build(); }),
            _ => new SettingsView(_tracker, _api),
        };
        if (focused is not null)
            this.Restore(focused);
    }

    /// <summary>The same days keep their calendar, so the popup on a block and the chosen block stay.</summary>
    private Calendar CalendarFor(IReadOnlyList<DateOnly> dates)
    {
        if (_calendar is not null && _calendar.View.Dates.SequenceEqual(dates))
        {
            (_calendar.Parent as Panel)?.Children.Remove(_calendar);
            _calendar.Refresh();
            return _calendar;
        }
        _calendar = new(_tracker, dates);
        _calendar.View.Refused += text => Toast(text, false);
        return _calendar;
    }

    private Grid Today()
    {
        var headline = Look.Heading(Words.Headline(_tracker), 40);
        headline.Name = "Headline";
        var texts = Look.Stack(4, Look.Label(_tracker.Today.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture), color: "Dim"), headline, Look.Label(Words.Progress(_tracker), 16));
        texts.Children.AddRange(Words.Notes(_tracker).Select(n => Look.Label(n, 14, color: "Dim")));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };
        buttons.Children.AddRange(_tracker.Status switch
        {
            Status.Working => [Look.Button("Break", "Take a break", _tracker.StartBreak), Look.Button("ClockOut", "Clock out", _tracker.ClockOut, true)],
            Status.OnBreak => [Look.Button("ClockOut", "Clock out", _tracker.ClockOut), Look.Button("EndBreak", "End break", _tracker.EndBreak, true)],
            Status.Done => [Look.Button("ClockIn", "Clock in again", _tracker.ClockIn)],
            _ => new Control[] { Look.Button("ClockIn", "Clock in", _tracker.ClockIn, true) },
        });
        Grid.SetColumn(buttons, 1);
        var top = new Grid { ColumnDefinitions = new("*,Auto"), Children = { texts, buttons } };

        var notes = Look.Stack(8);
        if (_tracker.Forgotten is { } day)
            notes.Children.Add(ForgottenNote(day));
        if (_tracker.Status == Status.Done && _tracker.RemindOfBreak && _tracker.LacksBreak(_tracker.Today))
            notes.Children.Add(BreakNote(_tracker.Today));

        var perProject = _tracker[_tracker.Today].PerProject(_tracker.Now);
        var list = Look.Stack(2, _tracker.ActiveProjects.Select(p =>
        {
            var on = _tracker.Running == p.Id;
            return (Control)Look.Row("Start_" + p.Id, Look.Line(Look.Dot(p.Color), Look.Label(p.Id == Project.General ? "General, no project" : p.Name, weight: on ? FontWeight.Bold : FontWeight.Medium), Look.Label(Duration(perProject.GetValueOrDefault(p.Id)))), () => _tracker.Start(p.Id), on);
        }));
        if (_tracker.ActiveProjects.All(p => p.Id == Project.General))
            list.Children.Add(Look.Button("FirstProject", "Add your first project", () => Go("Projects")));
        var left = Look.Stack(8, Look.Label("What are you working on?", weight: FontWeight.Bold), list, Look.Label("Forgot something? Draw it into the day with your mouse.", 14, color: "Dim"));
        var calendar = CalendarFor([_tracker.Today]);
        Grid.SetColumn(calendar, 1);
        var columns = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 24, Children = { new ScrollViewer { Content = left }, calendar } };
        return Page(top, notes, columns);
    }

    private Grid Week()
    {
        var monday = _tracker.Today.AddDays(-(((int)_tracker.Today.DayOfWeek + 6) % 7) + _week * 7);
        var dates = Enumerable.Range(0, 7).Select(monday.AddDays).ToList();
        var next = Look.Button("NextWeek", "›", () => Turn(_week + 1)).Say("Next week");
        next.IsEnabled = _week < 0;
        var title = Look.Heading($"{monday.ToString("d MMM", CultureInfo.InvariantCulture)} to {dates[6].ToString("d MMM", CultureInfo.InvariantCulture)}", 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var bar = Look.Side(title, Look.Button("PreviousWeek", "‹", () => Turn(_week - 1)).Say("Previous week"), next);
        if (_week != 0)
            bar.Children.Add(Look.Button("ThisWeek", "This week", () => Turn(0)));
        Button add = null!;
        add = Look.Button("AddTime", "Add time", () => BlockEditor.OpenNew(_tracker, add, dates));
        Grid.SetColumn(add, 1);
        var worked = dates.Sum(_tracker.Worked);
        var top = Look.Stack(6, new Grid { ColumnDefinitions = new("*,Auto"), Children = { bar, add } },
            Look.Label($"{Duration(worked)} worked. Your goal is {Duration(dates.Sum(_tracker.Goals.OwnOn))}, your contract says {Duration(dates.Sum(_tracker.Goals.ContractOn))}.", color: "Dim"));
        var notes = Look.Stack(8, _tracker.RemindOfBreak ? dates.Where(d => d < _tracker.Today && _tracker.LacksBreak(d)).Select(BreakNote) : []);
        return Page(top, notes, CalendarFor(dates));

        void Turn(int week)
        {
            _week = week;
            Build();
        }
    }

    private static Grid Page(Control top, StackPanel notes, Control body)
    {
        notes.Margin = new(0, notes.Children.Count > 0 ? 14 : 0, 0, 0);
        Grid.SetRow(notes, 1);
        Grid.SetRow(body, 2);
        body.Margin = new(0, 18, 0, 0);
        return new() { RowDefinitions = new("Auto,Auto,*"), Margin = new(28, 22, 28, 18), Children = { top, notes, body } };
    }

    private static Border Note(params Control[] parts) => new Border { Padding = new(14, 8), CornerRadius = new(10), Child = Look.Side(parts) }.Paint(Border.BackgroundProperty, "Soft");

    private Control BreakNote(DateOnly date) => Note(
        Look.Label($"{(date == _tracker.Today ? "Today" : date.ToString("dddd", CultureInfo.InvariantCulture))} has more than 6 hours of work and less than 30 minutes of break."),
        Look.Button($"AddBreak_{date.Day}", "Add break", () => _tracker.AddMissingBreak(date)));

    private Border ForgottenNote(DateOnly date)
    {
        var time = new TextBox { Name = "ForgottenTime", Width = 84, PlaceholderText = "17:00", MaxLength = 5 }.Say("Time you left");
        var error = Look.Label("", 14, FontWeight.SemiBold, "Hot");
        void Save()
        {
            if (Parse(time.Text) is not { } left)
                error.Text = "Type a time like 17:00.";
            else if (!_tracker.ClockOutLater(date, left))
                error.Text = $"It has to be after {Clock(_tracker[date].LastKnown)}.";
        }
        time.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        return Note(Look.Label($"You didn't clock out on {date.ToString("dddd, d MMMM", CultureInfo.InvariantCulture)}. When did you leave?"), time, Look.Button("ForgottenSave", "Save", Save, true), error);
    }
}

internal static class Focusing
{
    /// <summary>Pages are built anew after a change. This puts the focus back where it was.</summary>
    public static void Restore(this Window window, string name) =>
        Dispatcher.UIThread.Post(() => window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name)?.Focus(), DispatcherPriority.Input);
}
