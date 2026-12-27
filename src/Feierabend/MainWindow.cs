using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Feierabend.Core;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

internal sealed class MainWindow : Window
{
    private static readonly string[] Pages = ["Today", "Week", "Balance", "WhatIf", "Projects", "Export", "Settings"];
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["Today"] = "M3,17h18M6,17a6,6 0 0 1 12,0M12,5v3M4.5,9l2,2M19.5,9l-2,2",
        ["Week"] = "M4,5h16v15H4ZM4,10h16M10,10v10M15,10v10",
        ["Balance"] = "M3,19L9,9l4,5 3,-4 5,9Z",
        ["WhatIf"] = "M4,20l4,-1L19,8l-3,-3L5,16ZM14,7l3,3",
        ["Projects"] = "M4,4h7v7H4ZM13,4h7v7h-7ZM4,13h7v7H4ZM13,13h7v7h-7Z",
        ["Export"] = "M12,15V4M8,8l4,-4 4,4M4,14v6h16v-6",
        ["Settings"] = "M4,7h9M17,7h3M4,17h3M11,17h9M15,5v4M9,15v4",
    };
    private readonly Tracker _tracker;
    private readonly Exporter _exporter;
    private readonly ApiServer _api;
    private readonly DeckLink _deck;
    private readonly StackPanel _nav = new() { Spacing = 4, Margin = new(10, 12) };
    private readonly ContentControl _vital = new() { Margin = new(10, 12, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ScrollViewer _scroll;
    private readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly StackPanel _toast = new() { Orientation = Orientation.Horizontal, Spacing = 14 };
    private readonly Border _toastBox;
    /// <summary>Everything but the first start, which takes its place.</summary>
    private readonly Grid _app;
    /// <summary>What is below the title bar: the app or the first start.</summary>
    private readonly ContentControl _body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private Calendar? _calendar;
    private Scenario? _scenario;
    private string _current = "Today";
    private bool _german = German;
    private string _section = "Hours";
    private int _week;
    private ExportPeriod _period = new(false, 0);
    private DateOnly _shown, _month;

    public MainWindow(Tracker tracker, Exporter exporter, ApiServer api, DeckLink deck)
    {
        (_tracker, _exporter, _api, _deck) = (tracker, exporter, api, deck);
        Title = "Feierabend";
        (Width, Height, MinWidth, MinHeight) = (1160, 860, 860, 520);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _toastBox = new() { Child = _toast, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 20), Padding = new(18, 6, 8, 6), CornerRadius = new(12), Background = Look.Night };
        _scroll = new() { Content = _page };
        var side = new Border { Width = 190, Child = new ScrollViewer { Content = Look.Stack(0, _vital, _nav) } }.Paint(Border.BackgroundProperty, "Nav");
        var main = new Panel { Children = { _scroll, _toastBox } };
        Grid.SetColumn(main, 1);
        _app = new() { ColumnDefinitions = new("Auto,*"), Children = { side, main } };
        this.Paint(BackgroundProperty, "Bg");
        _body.Content = _app;
        TitleBar.Add(this, _body);

        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toastBox.IsVisible = false; };
        tracker.Changed += OnChanged;
        Closed += (_, _) => { tracker.Changed -= OnChanged; _toastTimer.Stop(); _scenario?.Dispose(); };
        ActualThemeVariantChanged += (_, _) => Build();
        Opened += (_, _) => FitScreen();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Z || e.KeyModifiers != KeyModifiers.Control || e.Source is TextBox || _body.Content != _app)
                return;
            e.Handled = true;
            (_current == "WhatIf" && _scenario is { } s ? s.Tracker : _tracker).Undo();
        };
        Go("Today");
        if (tracker.NeedsSetup)
            SetUp();
    }

    /// <summary>The first start. It can be repeated from the settings.</summary>
    internal void SetUp() => _body.Content = new SetupView(_tracker, () =>
    {
        _body.Content = _app;
        _toastBox.IsVisible = false;
        Go("Today");
    });

    /// <summary>A small screen with large text has less room than the window wants.</summary>
    private void FitScreen()
    {
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen)
            return;
        var (area, bar) = (screen.WorkingArea, 40);
        var (width, height) = (area.Width / screen.Scaling, area.Height / screen.Scaling - bar);
        if (Height <= height && Width <= width)
            return;
        (Width, Height) = (Math.Min(Width, width), Math.Min(Height, height));
        Position = new(area.X + (int)(area.Width - Width * screen.Scaling) / 2, area.Y);
    }

    private void OnChanged(string? label)
    {
        if (label is not null)
            Toast(label, _tracker);
        else
            _toastBox.IsVisible = false;
        if (_german != German)
        {
            _german = German;
            FillNav();
        }
        Build();
    }

    public void Tell(string text) => Toast(text, null);

    private void Toast(string text, Tracker? undo)
    {
        _toast.Children.Clear();
        _toast.Children.Add(new TextBlock { Text = text, Foreground = Look.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 10) });
        if (undo is not null)
        {
            var button = Look.Button("Undo", T("Undo", "Rückgängig"), undo.Undo);
            Look.Fill(button, Brushes.Transparent, Look.Paint("#FFC65C"));
            _toast.Children.Add(button);
        }
        _toastBox.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    internal void Go(string page)
    {
        if (page != _current)
            BalanceView.Reset();
        _current = page;
        _week = 0;
        _month = new(_tracker.Today.Year, _tracker.Today.Month, 1);
        FillNav();
        _scroll.Offset = default;
        Build();
    }

    private void FillNav()
    {
        _nav.Children.Clear();
        foreach (var p in Pages)
            _nav.Children.Add(NavButton(p, p == _current));
    }

    /// <summary>Once a minute. Pages with fields to type in don't show the time, so they are left alone.</summary>
    public void Tick()
    {
        _vital.Content = Vital();
        if (BlockEditor.Current is not null || BalanceView.Current is not null || BalanceView.Busy || _calendar?.View.Dragging == true || FocusManager?.GetFocusedElement() is TextBox)
            return; // not while something is being entered
        if (_current is "Today" or "Balance" or "WhatIf" || _shown != _tracker.Today)
            Build();
        else
            _calendar?.Refresh();
    }

    private void Build()
    {
        _shown = _tracker.Today;
        _vital.Content = Vital();
        var focused = (FocusManager?.GetFocusedElement() as Control)?.Name;
        _page.Content = _current switch
        {
            "Today" => Today(),
            "Week" => Week(),
            "Balance" => new BalanceView(_tracker, _month, m => { _month = m; Build(); }, ShowWeekOf),
            "WhatIf" => WhatIf(),
            "Projects" => new ProjectsView(_tracker),
            "Export" => new ExportView(_tracker, _exporter, _period, p => { _period = p; Build(); }),
            _ => new SettingsView(_tracker, _api, _deck, SetUp, _section, s => { _section = s; _scroll.Offset = default; Build(); }),
        };
        if (focused is not null)
            this.Restore(focused);
    }

    private static string PageName(string page) => page switch
    {
        "Today" => T("Today", "Heute"),
        "Week" => T("Week", "Woche"),
        "Balance" => T("Balance", "Saldo"),
        "WhatIf" => T("What if", "Was wäre wenn"),
        "Projects" => T("Projects", "Projekte"),
        "Export" => T("Export", "Export"),
        _ => T("Settings", "Einstellungen"),
    };

    private Button NavButton(string page, bool on)
    {
        IBrush ink = on ? Look.Paint("#1C1210") : Look.Paint("#E4F0F3");
        var label = Look.Label(PageName(page), 16, on ? FontWeight.Bold : FontWeight.Medium, on ? "NavOn" : "NavInk");
        var button = Look.Row("Nav" + page, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { Look.Line(Icons[page], ink), label } }, () => Go(page));
        Look.Fill(button, on ? Look.Paint("#F0603F") : Brushes.Transparent, ink);
        if (!on)
            button.Resources["ButtonBackgroundPointerOver"] = Look.Paint("#1CFFFFFF");
        button.CornerRadius = new(12);
        return button;
    }

    /// <summary>The balance and the vacation days, on every page.</summary>
    private Button Vital()
    {
        var v = _tracker.Vacation;
        TextBlock Small(string text) => Look.Label(text, 13, color: "NavInk");
        TextBlock Large(string name, string text)
        {
            var label = Look.Heading(text, 22, "White");
            label.Name = name;
            return label;
        }
        var texts = Look.Stack(2, Small(T("Balance now", "Saldo jetzt")), Large("VitalBalance", Signed(_tracker.Balance)));
        if (Words.Later(_tracker) is { } later)
            texts.Children.Add(Small(later));
        var vacation = Small(T("Vacation available", "Urlaub verfügbar"));
        vacation.Margin = new(0, 10, 0, 0);
        var bar = VacationBar.Of(v);
        bar.Margin = new(0, 5, 0, 4);
        texts.Children.AddRange([vacation, Large("VitalVacation", Words.Days(v.Available)), bar, Small(T($"{Words.Number(v.Planned)} planned, {Words.Number(v.Used)} used", $"{Words.Number(v.Planned)} geplant, {Words.Number(v.Used)} weg"))]);
        var button = Look.Button("Vital", texts, () => Go("Balance"));
        (button.HorizontalAlignment, button.HorizontalContentAlignment, button.Padding, button.CornerRadius) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch, new(14, 12), new(14));
        Look.Fill(button, Look.Paint("#1CFFFFFF"), Look.White);
        button.Resources["ButtonBackgroundPointerOver"] = Look.Paint("#2CFFFFFF");
        return button;
    }

    private void ShowWeekOf(DateOnly date)
    {
        Go("Week");
        _week = (MondayOf(date).DayNumber - MondayOf(_tracker.Today).DayNumber) / 7;
        Build();
    }

    private static DateOnly MondayOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    /// <summary>The same days keep their calendar, so the popup on a block and the chosen block stay.</summary>
    private Calendar CalendarFor(IReadOnlyList<DateOnly> dates, Tracker? scenario = null)
    {
        var tracker = scenario ?? _tracker;
        if (_calendar is not null && _calendar.View.Tracker == tracker && _calendar.View.Dates.SequenceEqual(dates))
        {
            (_calendar.Parent as Panel)?.Children.Remove(_calendar);
            _calendar.Refresh();
            return _calendar;
        }
        _calendar = new(tracker, dates);
        _calendar.View.Refused += Tell;
        return _calendar;
    }

    private Grid Today()
    {
        var headline = Look.Heading(Words.Headline(_tracker), 35, "White");
        headline.Name = "Headline";
        var today = _tracker.Today;
        var worked = _tracker.Worked(today);
        var texts = Look.Stack(4, Look.Label(today.In("dddd, d MMMM yyyy"), color: "White"), headline, Look.Label(Words.Progress(_tracker), 16, color: "White"));
        texts.Children.AddRange(Words.Notes(_tracker).Select(n => Look.Label(n, 14, color: "White")));
        if (_tracker.OwnOn(today) + _tracker.ContractOn(today) > 0)
            texts.Children.Add(new GoalBar(worked, _tracker.ContractOn(today), _tracker.OwnOn(today), true, goal => _tracker.Status switch
            {
                Status.NotIn => "",
                _ when worked >= goal => worked == goal ? T("reached", "erreicht") : Signed(worked - goal),
                Status.Done => Signed(worked - goal),
                _ => T("at ", "um ") + Words.Moment(goal == _tracker.OwnOn(today) ? _tracker.Feierabend : _tracker.ContractReached),
            }) { Margin = new(0, 10, 0, 0) });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 14, 0, 0) };
        Button Action(string name, string text, Action click, bool main)
        {
            var button = Look.Button(name, text, click);
            Look.Fill(button, main ? Look.Night : Look.White, main ? Look.White : Look.Night);
            button.Resources["ButtonBackgroundPointerOver"] = Look.Paint(main ? "#1B4152" : "#E4ECEE");
            (button.MinHeight, button.CornerRadius, button.Padding) = (42, new(12), new(18, 6));
            return button;
        }
        buttons.Children.AddRange(_tracker.Status switch
        {
            Status.Working => [Action("Break", T("Take a break", "Pause machen"), _tracker.StartBreak, false), Action("ClockOut", T("Clock out", "Ausstempeln"), _tracker.ClockOut, true)],
            Status.OnBreak => [Action("ClockOut", T("Clock out", "Ausstempeln"), _tracker.ClockOut, false), Action("EndBreak", T("End break", "Pause beenden"), _tracker.EndBreak, true)],
            Status.Done => [Action("ClockIn", T("Clock in again", "Wieder einstempeln"), _tracker.ClockIn, false)],
            _ => new Control[] { Action("ClockIn", T("Clock in", "Einstempeln"), _tracker.ClockIn, true) },
        });
        texts.Children.Add(buttons);
        texts.Children.Add(StatusPill());
        (texts.Width, texts.HorizontalAlignment, texts.Margin) = (380, HorizontalAlignment.Left, new(28, 22, 0, 44));
        var top = new Panel { MinHeight = 300, Children = { new Landscape(_tracker), texts } };

        var notes = Look.Stack(8);
        if (_tracker.Forgotten is { } day)
            notes.Children.Add(ForgottenNote(day));
        if (_tracker.Status == Status.Done && _tracker.RemindOfBreak && _tracker.LacksBreak(today))
            notes.Children.Add(BreakNote(today));

        var perProject = _tracker[today].PerProject(_tracker.Now);
        var list = Look.Stack(10, new UniformGrid { Columns = 2, ColumnSpacing = 10, RowSpacing = 10 }.With(_tracker.ActiveProjects.Select(p => Tile(p, perProject.GetValueOrDefault(p.Id)))));
        if (_tracker.ActiveProjects.All(p => p.Id == Project.General))
            list.Children.Add(Look.Button("FirstProject", T("Add your first project", "Leg dein erstes Projekt an"), () => Go("Projects")));
        var left = Look.Stack(8, Look.Label(T("What are you working on?", "Woran arbeitest du?"), weight: FontWeight.Bold), list, Look.Label(T("Forgot something? Draw it into the day with your mouse.", "Etwas vergessen? Zeichne es mit der Maus in den Tag."), 14, color: "Dim"));
        var calendar = CalendarFor([today]);
        Grid.SetColumn(calendar, 1);
        var columns = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 28, Children = { left, calendar } };
        var page = Page(top, notes, columns);
        (page.Margin, notes.Margin, columns.Margin) = (default, notes.Children.Count > 0 ? new(28, 16, 28, 0) : default, new(28, 18));
        return page;
    }

    /// <summary>One line that says what is going on right now, so nobody has to read the buttons to find out.</summary>
    private Border StatusPill()
    {
        var (dot, text) = _tracker.Status switch
        {
            Status.Working => ("#6FD3A0", T($"Working on {(_tracker.Running == Project.General ? "General" : _tracker.Find(_tracker.Running!.Value).Name)} since {Clock(_tracker.RunningSince!.Value)}", $"{_tracker.Find(_tracker.Running!.Value).Name} läuft seit {Clock(_tracker.RunningSince!.Value)}")),
            Status.OnBreak => ("#FFC65C", T($"On a break since {Clock(_tracker.RunningSince!.Value)}", $"Pause seit {Clock(_tracker.RunningSince!.Value)}")),
            Status.Done => ("#FFC65C", T("Clocked out, enjoy your evening", "Ausgestempelt, schönen Abend")),
            _ => ("#A5BAC2", T("Not clocked in", "Nicht eingestempelt")),
        };
        var label = Look.Label(text, 14, FontWeight.SemiBold, "White");
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.TextWrapping = TextWrapping.NoWrap;
        return new Border
        {
            Name = "StatusPill", Background = Look.Paint("#33000000"), CornerRadius = new(99), Padding = new(10, 5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 10, 0, 0),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new Border { Width = 10, Height = 10, CornerRadius = new(5), Background = Look.Paint(dot), VerticalAlignment = VerticalAlignment.Center }, label } },
        };
    }

    private Button Tile(Project p, int minutes)
    {
        var on = _tracker.Running == p.Id;
        var color = Color.Parse(p.Color);
        var ink = on ? "White" : "Ink";
        var name = Look.Label(p.Id == Project.General ? T("General, no project", "Allgemein, kein Projekt") : p.Name, 15, on ? FontWeight.Bold : FontWeight.Medium, ink);
        (name.TextWrapping, name.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var texts = Look.Stack(1, Look.Heading(Duration(minutes), 24, ink), name);
        if (on)
            texts.Children.Insert(0, Look.Label(T("RUNNING NOW", "LÄUFT GERADE"), 11, FontWeight.Bold, "White"));
        texts.VerticalAlignment = VerticalAlignment.Bottom;
        var icon = Look.Icon(on ? "M0,8H4V20H0ZM7,0H11V20H7ZM14,5H18V20H14Z" : Look.PlayIcon, on ? 17 : 13, on ? Look.White : new Avalonia.Media.Immutable.ImmutableSolidColorBrush(ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark ? Color.FromRgb(Light(color.R), Light(color.G), Light(color.B)) : color));
        (icon.HorizontalAlignment, icon.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Top);
        var tile = Look.Button("Start_" + p.Id, new Panel { Children = { texts, icon } }, () => _tracker.Start(p.Id));
        (tile.HorizontalAlignment, tile.HorizontalContentAlignment, tile.VerticalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        (tile.Height, tile.CornerRadius, tile.Padding) = (96, new(16), new(16, 12));
        IBrush Tint(byte alpha) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(new Color(on ? (byte)255 : alpha, color.R, color.G, color.B));
        Look.Fill(tile, Tint(0x2C), Look.White);
        tile.Resources["ButtonBackgroundPointerOver"] = Tint(0x48);
        if (on)
        {
            (tile.BorderThickness, tile.BorderBrush) = (new(3), Look.Paint("#FFC65C"));
            foreach (var state in new[] { "", "PointerOver", "Pressed" })
                tile.Resources["ButtonBorderBrush" + state] = tile.BorderBrush;
        }
        return tile;

        static byte Light(byte c) => (byte)(c + (255 - c) * .5);
    }

    /// <summary>What the week was spent on, longest first.</summary>
    private Grid Mix(IReadOnlyList<DateOnly> dates)
    {
        var mix = new Grid { Name = "Mix", ColumnSpacing = 4 };
        foreach (var part in dates.SelectMany(d => _tracker[d].PerProject(_tracker.NowOn(d))).Where(p => p.Value > 0).GroupBy(p => p.Key).Select(g => (Project: _tracker.Find(g.Key), Minutes: g.Sum(p => p.Value))).OrderByDescending(p => p.Minutes))
        {
            var name = Look.Label(part.Project.Name, 14, color: "White");
            (name.TextWrapping, name.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
            var box = new Border { Background = Look.Paint(part.Project.Color), CornerRadius = new(12), Padding = new(10, 6), ClipToBounds = true, Child = Look.Stack(0, Look.Heading(Duration(part.Minutes), 17, "White"), name) }.Say($"{part.Project.Name} {Duration(part.Minutes)}");
            mix.ColumnDefinitions.Add(new(part.Minutes, GridUnitType.Star) { MinWidth = 62 });
            Grid.SetColumn(box, mix.ColumnDefinitions.Count - 1);
            mix.Children.Add(box);
        }
        return mix;
    }

    private Grid Week()
    {
        var monday = MondayOf(_tracker.Today).AddDays(_week * 7);
        var dates = Enumerable.Range(0, 7).Select(monday.AddDays).ToList();
        var next = Look.Button("NextWeek", "›", () => Turn(_week + 1)).Say(T("Next week", "Nächste Woche"));
        next.IsEnabled = _week < 0;
        var title = Look.Heading($"{monday.In("d MMM")} {T("to", "bis")} {dates[6].In("d MMM")}", 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var bar = Look.Side(title, Look.Button("PreviousWeek", "‹", () => Turn(_week - 1)).Say(T("Previous week", "Vorige Woche")), next);
        if (_week != 0)
            bar.Children.Add(Look.Button("ThisWeek", T("This week", "Diese Woche"), () => Turn(0)));
        Button add = null!;
        add = Look.Button("AddTime", T("Add time", "Zeit eintragen"), () => BlockEditor.OpenNew(_tracker, add, dates));
        Grid.SetColumn(add, 1);
        var worked = dates.Sum(_tracker.Worked);
        var top = Look.Stack(14, new Grid { ColumnDefinitions = new("*,Auto"), Children = { bar, add } });
        var goal = dates.Sum(_tracker.OwnOn);
        var answer = Look.Label(worked == 0 ? T("No work here yet", "Hier gibt es noch keine Arbeit") : T($"{Long(worked)} worked, ", $"{Long(worked)} gearbeitet, ") + (worked < goal ? _week == 0 ? T($"{Long(goal - worked)} to go", $"noch {Long(goal - worked)}") : T($"{Long(goal - worked)} under your goal", $"{Long(goal - worked)} unter deinem Ziel") : worked == goal ? T("goal reached", "Ziel erreicht") : T($"{Long(worked - goal)} over your goal", $"{Long(worked - goal)} über deinem Ziel")), 18, FontWeight.Bold);
        answer.Name = "WeekAnswer";
        top.Children.Add(answer);
        top.Children.Add(new GoalBar(worked, dates.Sum(_tracker.ContractOn), goal, false, g => worked < g ? T($"{Duration(g - worked)} to go", $"noch {Duration(g - worked)}") : worked == g ? T("reached", "erreicht") : Signed(worked - g)));
        if (worked > 0)
            top.Children.Add(Mix(dates));
        var notes = Look.Stack(8, _tracker.RemindOfBreak ? dates.Where(d => d < _tracker.Today && _tracker.LacksBreak(d)).Select(BreakNote) : []);
        return Page(top, notes, CalendarFor(dates));

        void Turn(int week)
        {
            _week = week;
            Build();
        }
    }

    /// <summary>A scenario stays while you work on it. Until something is changed there, it follows the real times.</summary>
    private Grid WhatIf()
    {
        if (_scenario is null || !_scenario.Tracker.CanUndo || DateOnly.FromDateTime(_scenario.Made) != _tracker.Today)
        {
            var week = _scenario?.Week ?? 0;
            _scenario?.Dispose();
            _scenario = new(_tracker) { Week = week };
            var mine = _scenario;
            mine.Tracker.Changed += label =>
            {
                if (_current != "WhatIf" || _scenario != mine)
                    return;
                if (label is not null)
                    Toast(label, mine.Tracker);
                else
                    _toastBox.IsVisible = false;
                Build();
            };
        }
        var monday = MondayOf(_tracker.Today).AddDays(_scenario.Week * 7);
        var (top, dates) = WhatIfView.Build(_scenario, monday, Build, () =>
        {
            _toastBox.IsVisible = false;
            var week = _scenario.Week;
            _scenario.Dispose();
            _scenario = null;
            Build();
            _scenario!.Week = week;
            Build();
        }, Tell);
        var calendar = CalendarFor(dates, _scenario.Tracker);
        return Page(top, Look.Stack(0), calendar);
    }

    private static Grid Page(Control top, StackPanel notes, Control body)
    {
        notes.Margin = new(0, notes.Children.Count > 0 ? 14 : 0, 0, 0);
        Grid.SetRow(notes, 1);
        Grid.SetRow(body, 2);
        body.Margin = new(0, 18, 0, 0);
        body.MinHeight = 440;
        return new() { RowDefinitions = new("Auto,Auto,*"), Margin = new(28, 22, 28, 18), Children = { top, notes, body } };
    }

    private static Border Note(params Control[] parts) => new Border { Padding = new(14, 8), CornerRadius = new(10), Child = Look.Side(parts) }.Paint(Border.BackgroundProperty, "Soft");

    private Control BreakNote(DateOnly date) => Note(
        Look.Label(T($"{(date == _tracker.Today ? "Today" : date.In("dddd"))} needs {Long(_tracker.Goals.MissingBreak(_tracker.Worked(date), _tracker.Breaks(date)))} more break, because you worked more than {Long(_tracker.Goals.BreakAfter)}.", $"{(date == _tracker.Today ? "Heute" : "Am " + date.In("dddd"))} fehlen noch {Long(_tracker.Goals.MissingBreak(_tracker.Worked(date), _tracker.Breaks(date)))} Pause, weil du mehr als {Long(_tracker.Goals.BreakAfter)} gearbeitet hast.")),
        Look.Button($"AddBreak_{date.Day}", T("Add break", "Pause eintragen"), () => _tracker.AddMissingBreak(date)));

    private Border ForgottenNote(DateOnly date)
    {
        var time = new TextBox { Name = "ForgottenTime", Width = 84, PlaceholderText = "17:00", MaxLength = 5 }.Say(T("Time you left", "Wann du gegangen bist"));
        var error = Look.Label("", 14, FontWeight.SemiBold, "Hot");
        void Save()
        {
            if (Parse(time.Text) is not { } left)
                error.Text = T("Type a time like 17:00.", "Gib eine Zeit ein wie 17:00.");
            else if (!_tracker.ClockOutLater(date, left))
                error.Text = T($"It has to be after {Clock(_tracker[date].LastKnown)}.", $"Es muss nach {Clock(_tracker[date].LastKnown)} sein.");
        }
        time.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        return Note(Look.Label(T($"You didn't clock out on {date.In("dddd, d MMMM")}. When did you leave?", $"Am {date.In("dddd, d MMMM")} hast du nicht ausgestempelt. Wann bist du gegangen?")), time, Look.Button("ForgottenSave", T("Save", "Speichern"), Save, true), error);
    }
}

internal static class Focusing
{
    /// <summary>Pages are built anew after a change. This puts the focus back where it was.</summary>
    public static void Restore(this Window window, string name) =>
        Dispatcher.UIThread.Post(() => window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name)?.Focus(), DispatcherPriority.Input);
}
