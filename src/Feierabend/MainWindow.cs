using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Feierabend.Core;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

internal sealed class MainWindow : Window
{
    private static readonly string[] Pages = ["Today", "Calendar", "WhatIf", "Projects", "Export", "Settings"];
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["Today"] = "M3,17h18M6,17a6,6 0 0 1 12,0M12,5v3M4.5,9l2,2M19.5,9l-2,2",
        ["Calendar"] = "M4,5h16v15H4ZM4,10h16M10,10v10M15,10v10",
        ["WhatIf"] = "M4,20l4,-1L19,8l-3,-3L5,16ZM14,7l3,3",
        ["Projects"] = "M4,4h7v7H4ZM13,4h7v7h-7ZM4,13h7v7H4ZM13,13h7v7h-7Z",
        ["Export"] = "M12,15V4M8,8l4,-4 4,4M4,14v6h16v-6",
        ["Settings"] = "M4,7h9M17,7h3M4,17h3M11,17h9M15,5v4M9,15v4",
    };
    private readonly Tracker _tracker;
    private readonly Exporter _exporter;
    private readonly ApiServer _api;
    private readonly DeckLink _deck;
    private readonly Presence _presence;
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
    private readonly HeliView _heli;
    private bool _heliShown;
    internal DeckLink Deck => _deck;
    private Calendar? _calendar;
    private readonly Dictionary<string, Zoom> _zooms = [];
    private Scenario? _scenario;
    private string _current = "Today";
    private bool _german = German;
    private string _section = "Hours";
    private int _week;
    private readonly ExportState _export = new();
    private bool _exportDue;
    private DateOnly _shown, _month;
    private readonly Updates? _updates;
    private readonly UpdateLine? _updateLine;
    private readonly WhatsNewView? _whatsNew;

    public MainWindow(Tracker tracker, Exporter exporter, ApiServer api, DeckLink deck, Presence presence, Updates? updates = null)
    {
        (_tracker, _exporter, _api, _deck, _presence, _updates) = (tracker, exporter, api, deck, presence, updates);
        _heli = new(tracker, deck);
        Title = "Feierabend";
        (Width, Height, MinWidth, MinHeight) = (1160, 860, 860, 520);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _toastBox = new() { Child = _toast, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 20), Padding = new(18, 6, 8, 6), CornerRadius = new(12), Background = Look.Night };
        _scroll = new() { Content = _page };
        var left = new DockPanel();
        var body = new Panel { Children = { _body } };
        if (updates is not null)
        {
            var look = NewVersions.In(tracker, here => _heli.Opacity = here ? 0 : 1);
            _updateLine = new(updates, look, PlacementMode.RightEdgeAlignedBottom, stretch: true) { Margin = new(10, 6, 10, 12) };
            DockPanel.SetDock(_updateLine, Dock.Bottom);
            left.Children.Add(_updateLine);
            body.Children.Add(_whatsNew = new(updates, look, () => _body.Content == _app));
        }
        left.Children.Add(new ScrollViewer { Content = Look.Stack(0, _vital, _nav) });
        var side = new Border { Width = 190, Child = left }.Paint(Border.BackgroundProperty, "Nav");
        var main = new Panel { Children = { _scroll, _toastBox } };
        Grid.SetColumn(main, 1);
        _app = new() { ColumnDefinitions = new("Auto,*"), Children = { side, main } };
        this.Paint(BackgroundProperty, "Bg");
        _body.Content = _app;
        var mark = new Image { Source = new Bitmap(AssetLoader.Open(new("avares://Feierabend/Assets/tray-on.png"))), Width = 20, Height = 20 };
        var name = Look.Heading("Feierabend", 14, "White");
        name.VerticalAlignment = VerticalAlignment.Center;
        var (bar, inside) = TitleBar.Add(this, body, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Margin = new(18, 0), Children = { mark, name } });
        bar.Paint(Border.BackgroundProperty, "Nav");
        inside.Paint(Panel.BackgroundProperty, "Bg");

        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toastBox.IsVisible = false; };
        tracker.Changed += OnChanged;
        deck.TogetherChanged += Tick; // the ride home
        Activated += (_, _) => TellFront();
        Deactivated += (_, _) => TellFront();
        Closed += (_, _) => { if (Shown == this) Shown = null; tracker.Changed -= OnChanged; deck.TogetherChanged -= Tick; deck.SetFront(false); _toastTimer.Stop(); _scenario?.Dispose(); _body.Content = null; };
        ActualThemeVariantChanged += (_, _) => Build();
        Opened += (_, _) => FitScreen();
        KeyDown += (_, e) =>
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && _body.Content == _app && _calendar is { IsEffectivelyVisible: true, View: var days } && TopLevel.GetTopLevel(_calendar) == this)
            {
                Action? zoom = e.Key switch
                {
                    Key.OemPlus or Key.Add => () => days.Closer(2),
                    Key.OemMinus or Key.Subtract => () => days.Closer(.5),
                    Key.D0 or Key.NumPad0 => () => days.Glide(0),
                    _ => null,
                };
                if (zoom is not null)
                {
                    zoom();
                    e.Handled = true;
                    return;
                }
            }
            if (e.Key != Key.Z || e.KeyModifiers != KeyModifiers.Control || e.Source is TextBox || _body.Content != _app)
                return;
            e.Handled = true;
            (_current == "WhatIf" && _scenario is { } s ? s.Tracker : _tracker).Undo();
        };
        Shown = this;
        Go("Today");
        if (tracker.NeedsSetup)
            SetUp();
    }

    /// <summary>The first start with the answers so far, for when its window is closed and opened again.</summary>
    private static (Tracker Tracker, SetupView View)? _unfinished;

    /// <summary>The first start. It can be repeated from the settings.</summary>
    internal void SetUp()
    {
        void Leave(string page)
        {
            _body.Content = _app;
            _toastBox.IsVisible = false;
            Go(page);
            _whatsNew?.Again();
        }
        void Done()
        {
            _unfinished = null;
            Leave("Today");
        }
        if (!_tracker.NeedsSetup)
            _body.Content = new SetupView(_tracker, _deck, Done, () => Leave("Settings"));
        else if (_unfinished is { } known && known.Tracker == _tracker)
        {
            _body.Content = known.View;
            known.View.Resume(Done);
        }
        else
        {
            _unfinished = (_tracker, new(_tracker, _deck, Done));
            _body.Content = _unfinished.Value.View;
        }
        _whatsNew?.Again();
        TellFront();
    }

    /// <summary>Heli stays here while his meadow, or a page he stands on, is in view. Dockmar only comes to the meadow.</summary>
    private void TellFront() => _deck.SetFront(IsActive && _heliShown && _body.Content == _app, _heli.On == HeliPlace.Meadow);

    /// <summary>Heli cheers with you, if he is in the window.</summary>
    public void Cheer(SmallWin win, bool jumps) => _heli.Cheer(win, jumps);

    /// <summary>The same Heli for every page, so he goes on with what he does.</summary>
    private HeliView Heli(HeliPlace on)
    {
        (_heli.Parent as Panel)?.Children.Remove(_heli);
        (_heli.On, _heliShown) = (on, true);
        (_heli.Width, _heli.Height) = on == HeliPlace.Meadow ? (double.NaN, double.NaN) : (150, 164);
        return _heli;
    }

    /// <summary>On a page without anything on it, he says what comes next. Null when he is switched off.</summary>
    private StackPanel? HeliSays(HeliPlace on, string text) => !_tracker.HeliOn ? null : new()
    {
        Name = "HeliOnPage", Orientation = Orientation.Horizontal, Children = { new Panel { Children = { Heli(on) } }, HeliHello.Bubble(text) },
    };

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
            _updateLine?.Again();
            _whatsNew?.Again();
        }
        Build();
    }

    public void Tell(string text) => Toast(text, null);

    /// <summary>Opens what the line about a new version opens.</summary>
    public void ShowUpdate() => _updateLine?.OpenPanel();

    /// <summary>The window that is open, for work that ends after its page was built anew.</summary>
    internal static MainWindow? Shown { get; private set; }

    /// <summary>Builds the page again when something outside of the tracker changed.</summary>
    internal void ShowAgain() => Build();
    internal ExportView? ExportPage => _page.Content as ExportView;

    internal bool IsOn(string page) => _current == page;

    /// <summary>Week, month and year are views of the page Calendar.</summary>
    private static string PageOf(string view) => view is "Week" or "Month" or "Year" ? "Calendar" : view;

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

    /// <summary>Opens a page, or a view of the calendar. "Calendar" is the view that was open last.</summary>
    internal void Go(string page)
    {
        if (page == "Calendar")
            page = _tracker.CalendarView;
        if (PageOf(page) == "Calendar")
            _tracker.ShowsCalendar(page);
        if (page != _current)
        {
            BalanceView.Reset();
            ProjectsView.Reset();
        }
        _export.Close(); // a click on Export leads back to its days
        _current = page;
        _week = 0;
        _month = new(_tracker.Today.Year, _tracker.Today.Month, 1);
        FillNav();
        _scroll.Offset = default;
        Build();
        TellFront();
    }

    private void FillNav()
    {
        _exportDue = _exporter.AnyDue;
        _nav.Children.Clear();
        foreach (var p in Pages)
            _nav.Children.Add(NavButton(p, p == PageOf(_current)));
    }

    /// <summary>Once a minute. Pages with fields to type in don't show the time, so they are left alone.</summary>
    public void Tick()
    {
        _vital.Content = Vital();
        if (BlockEditor.Current is not null || BalanceView.Current is not null || BalanceView.Busy || YearView.Dragging || _calendar?.View.Dragging == true || FocusManager?.GetFocusedElement() is TextBox)
            return; // not while something is being entered
        if (_current is "Today" or "WhatIf" || _current == "Month" || _shown != _tracker.Today)
            Build();
        else
            _calendar?.Refresh();
    }

    private void Build()
    {
        (_shown, _heliShown) = (_tracker.Today, false);
        _vital.Content = Vital();
        if (_exportDue != _exporter.AnyDue)
            FillNav();
        var focused = (FocusManager?.GetFocusedElement() as Control)?.Name;
        _page.Content = _current switch
        {
            "Today" => Today(),
            "Week" => Week(),
            "Month" => new BalanceView(_tracker, _month, m => { _month = m; Build(); }, ShowWeekOf, Views()),
            "Year" => new YearView(_tracker, _month.Year, y => { _month = MonthIn(y); Build(); }, m => ShowMonth("Month", m), Views()),
            "WhatIf" => WhatIf(),
            "Projects" => new ProjectsView(_tracker),
            "Export" => new ExportView(_tracker, _exporter, _api, _export, Build, ShowWeekOf, text => HeliSays(HeliPlace.Paper, text)),
            _ => new SettingsView(_tracker, _deck, _presence, SetUp, _section, s => { _section = s; _scroll.Offset = default; Build(); }, _updates),
        };
        TellFront();
        if (focused is not null)
            this.Restore(focused);
    }

    private static string PageName(string page) => page switch
    {
        "Today" => T("Today", "Heute"),
        "Calendar" => T("Calendar", "Kalender"),
        "WhatIf" => T("What if", "Was wäre wenn"),
        "Projects" => T("Projects", "Projekte"),
        "Export" => T("Export", "Export"),
        _ => T("Settings", "Einstellungen"),
    };

    private Button NavButton(string page, bool on)
    {
        IBrush ink = on ? Look.Paint("#1C1210") : Look.Paint("#E4F0F3");
        var label = Look.Label(PageName(page), 16, FontWeight.Normal, on ? "NavOn" : "NavInk");
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { Look.Line(Icons[page], ink), label } };
        var button = Look.Row("Nav" + page, content, () => Go(page));
        if (page == "Export" && _exportDue)
        {
            content.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Name = "ExportSun", Width = 11, Height = 11, Fill = Look.Paint(on ? "#FFE3A3" : "#F59E0B"), VerticalAlignment = VerticalAlignment.Center });
            button.Say(T("Export, something is due", "Export, etwas ist fällig"));
        }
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
        TextBlock Large(string name, string text, string color = "White")
        {
            var label = Look.Heading(text, 22, color);
            label.Name = name;
            return label;
        }
        var texts = Look.Stack(1, Small(T("Balance", "Saldo")), Large("VitalBalance", Signed(_tracker.Balance), Look.Sign(_tracker.Balance, true)));
        if (Words.Later(_tracker) is { } later)
        {
            var (line, end) = (Small(""), later.IndexOf(' '));
            line.Inlines = [new Avalonia.Controls.Documents.Run(later[..end]) { Foreground = Look.Brush(this, Look.Sign(_tracker.BalanceAtFeierabend, true)) }, new Avalonia.Controls.Documents.Run(later[end..])];
            texts.Children.Add(line);
        }
        var vacation = Small(T("Vacation left", "Offener Urlaub"));
        vacation.Margin = new(0, 14, 0, 0);
        texts.Children.AddRange([vacation, Large("VitalVacation", Words.Days(v.Available)), Small(T($"{Words.Number(v.Planned)} planned", $"{Words.Number(v.Planned)} geplant"))]);
        var button = Look.Button("Vital", texts, () => Go("Month"));
        (button.HorizontalAlignment, button.HorizontalContentAlignment, button.Padding, button.CornerRadius) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch, new(14, 12), new(14));
        Look.Fill(button, Brushes.Transparent, Look.White);
        button.Resources["ButtonBackgroundPointerOver"] = Look.Paint("#1CFFFFFF");
        return button;
    }

    private void ShowWeekOf(DateOnly date)
    {
        Go("Week");
        _week = Math.Min(0, (MondayOf(date).DayNumber - MondayOf(_tracker.Today).DayNumber) / 7);
        Build();
    }

    private void ShowMonth(string view, DateOnly month)
    {
        Go(view);
        _month = month;
        Build();
    }

    private DateOnly MonthIn(int year) => new(year, year == _tracker.Today.Year ? _tracker.Today.Month : 1, 1);

    /// <summary>The switch between week, month and year. It stays around the same time: from a week to its month, and from a month to its first week.</summary>
    private Border Views()
    {
        var (today, month) = (_tracker.Today, _month);
        var thisWeek = MondayOf(today).AddDays(_week * 7);
        if (_current == "Week")
            month = _week == 0 ? new(today.Year, today.Month, 1) : new(thisWeek.Year, thisWeek.Month, 1);
        var choice = Look.Choice(
            ("ShowWeek", T("Week", "Woche"), _current == "Week", () => { if (_current != "Week") ShowWeekOf(month.Year == today.Year && month.Month == today.Month ? today : month); }),
            ("ShowMonth", T("Month", "Monat"), _current == "Month", () => { if (_current != "Month") ShowMonth("Month", month); }),
            ("ShowYear", T("Year", "Jahr"), _current == "Year", () => { if (_current != "Year") ShowMonth("Year", month); }));
        choice.Name = "Views";
        return choice;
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
        // The day and the week are looked at apart
        if (!_zooms.TryGetValue(_current, out var zoom))
            _zooms[_current] = zoom = new();
        _calendar = new(tracker, dates, zoom);
        _calendar.View.Refused += Tell;
        return _calendar;
    }

    private Grid Today()
    {
        var headline = Look.Heading(Words.Headline(_tracker), 35, "White");
        headline.Name = "Headline";
        var today = _tracker.Today;
        var worked = _tracker.Worked(today);
        var texts = Look.Stack(4, Look.Label(today.In("dddd, d MMMM"), color: "White"), headline);
        var (own, contract) = (_tracker.OwnOn(today), _tracker.ContractOn(today));
        if (_tracker.Status != Status.NotIn && own + contract > 0)
            texts.Children.Add(new GoalBar(worked, contract, own) { Margin = new(0, 8, 0, 0) });
        else
            texts.Children.Add(Look.Label(Words.Progress(_tracker), 16, color: "White"));
        texts.Children.AddRange(Words.Notes(_tracker).Select(n => Look.Label(n, 14, color: "White")));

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
        texts.Children.Add(StatusLine());
        if (_deck.Ride is { } ride && ride.Leave >= _tracker.Clock.AddMinutes(-1))
        {
            var home = Look.Label(T($"Leave at {ride.Leave:HH:mm} for the {ride.Line} at {ride.Departs:HH:mm}", $"Um {ride.Leave:HH:mm} los zur {ride.Line} um {ride.Departs:HH:mm}"), 14, color: "White");
            (home.Name, home.Margin) = ("RideLine", new(0, 2, 0, 0));
            texts.Children.Add(home);
        }
        (texts.Width, texts.HorizontalAlignment, texts.Margin) = (380, HorizontalAlignment.Left, new(28, 24, 0, 28));
        var top = new Panel { MinHeight = 270, Children = { new Landscape(_tracker), texts } };
        if (_tracker.HeliOn)
            top.Children.Add(Heli(HeliPlace.Meadow));

        var notes = Look.Stack(8);
        if (_tracker.Forgotten is { } day)
            notes.Children.Add(ForgottenNote(day));
        var open = _presence.Open.Where(_presence.Applies).ToList();
        notes.Children.AddRange(open.Select(q => Note(
            Look.Label(T($"What was {Clock(q.From)} to {Clock(q.To)}? You were away.", $"Was war von {Clock(q.From)} bis {Clock(q.To)}? Du warst weg.")),
            Look.Button($"AnswerAway_{q.From}", T("Answer", "Beantworten"), () => _presence.Ask(q)))));
        if (_tracker.Status == Status.Done && _tracker.RemindOfBreak && _tracker.LacksBreak(today))
            notes.Children.Add(BreakNote(today));

        var perProject = _tracker[today].PerProject(_tracker.Now);
        var list = Look.Stack(4);
        foreach (var (group, projects) in _tracker.Grouped(_tracker.ActiveProjects))
        {
            if (group is not null)
                list.Children.Add(ProjectLook.GroupLabel(group.Name));
            list.Children.AddRange(projects.Select(p => ProjectRow(p, perProject.GetValueOrDefault(p.Id))));
        }
        if (_tracker.ActiveProjects.All(p => p.Id == Project.General))
            list.Children.Add(Look.Button("FirstProject", T("Add your first project", "Leg dein erstes Projekt an"), () => Go("Projects")));
        var calendar = CalendarFor([today]);
        calendar.View.Away = [.. open.Select(q => (q.From, q.To))];
        Grid.SetColumn(calendar, 1);
        var columns = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 28, Children = { list, calendar } };
        var page = Page(top, notes, columns);
        (page.Margin, notes.Margin, columns.Margin) = (default, notes.Children.Count > 0 ? new(28, 16, 28, 0) : default, new(28, 18));
        return page;
    }

    /// <summary>One line that says what is going on right now, so nobody has to read the buttons to find out.</summary>
    private TextBlock StatusLine()
    {
        var label = Look.Label(_tracker.Status switch
        {
            Status.Working => T($"Working on {(_tracker.Running == Project.General ? "General" : _tracker.Find(_tracker.Running!.Value).Name)} since {Clock(_tracker.RunningSince!.Value)}", $"{_tracker.Find(_tracker.Running!.Value).Name} läuft seit {Clock(_tracker.RunningSince!.Value)}"),
            Status.OnBreak => T($"On a break since {Clock(_tracker.RunningSince!.Value)}", $"Pause seit {Clock(_tracker.RunningSince!.Value)}"),
            Status.Done => T("Clocked out, enjoy your evening", "Ausgestempelt, schönen Abend"),
            _ => "",
        }, 14, color: "White");
        (label.Name, label.TextWrapping, label.TextTrimming, label.Margin) = ("StatusLine", TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, new(0, 12, 0, 0));
        label.IsVisible = label.Text != "";
        return label;
    }

    /// <summary>A project and its time today. A click starts it, and only the running one has colour.</summary>
    private Button ProjectRow(Project p, int minutes)
    {
        var on = _tracker.Running == p.Id;
        var name = Look.Label(p.Id == Project.General ? T("General, no project", "Allgemein, kein Projekt") : p.Name);
        (name.TextWrapping, name.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var icon = Look.Icon(on ? "M0,8H4V20H0ZM7,0H11V20H7ZM14,5H18V20H14Z" : Look.PlayIcon, on ? 15 : 11, null).Paint(Avalonia.Controls.Shapes.Shape.FillProperty, on ? "Ink" : "Dim");
        var parts = new Grid { ColumnDefinitions = new("Auto,*,Auto,18"), ColumnSpacing = 12, Children = { ProjectLook.Mark(_tracker, p), name, Look.Label(minutes > 0 ? Duration(minutes) : ""), icon } };
        for (var i = 0; i < 4; i++)
            Grid.SetColumn(parts.Children[i], i);
        var row = Look.Row("Start_" + p.Id, parts, () => _tracker.Start(p.Id));
        row.CornerRadius = new(12);
        if (on)
        {
            var tint = Look.Tint(p.Color, .13);
            foreach (var state in new[] { "", "PointerOver", "Pressed" })
                row.Resources["ButtonBackground" + state] = tint;
            row.Background = tint;
        }
        return row;
    }

    /// <summary>What the week was spent on, longest first, on the way to both goals.</summary>
    private StackPanel Mix(IReadOnlyList<DateOnly> dates, int own, int contract)
    {
        var projects = dates.SelectMany(d => _tracker[d].PerProject(_tracker.NowOn(d))).Where(p => p.Value > 0).GroupBy(p => p.Key).Select(g => (Project: _tracker.Find(g.Key), Minutes: g.Sum(p => p.Value))).OrderByDescending(p => p.Minutes).ToList();
        var names = new WrapPanel { ItemSpacing = 22, LineSpacing = 2 };
        void Add(Control mark, string name, int minutes) => names.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { mark, Look.Label(name, 14), Look.Label(Duration(minutes), 14, color: "Dim") } });
        foreach (var (project, minutes) in projects)
            Add(Look.Dot(project.Color), project.Name, minutes);
        if (own > 0)
            Add(Mark().Paint(Border.BackgroundProperty, WeekBar.Own), T("Your goal", "Dein Ziel"), own);
        if (contract > 0)
            Add(Mark().Paint(Border.BackgroundProperty, WeekBar.Contract), T("Standard", "Sollzeit"), contract);
        return new() { Name = "Mix", Spacing = 6, Children = { new WeekBar([.. projects.Select(p => (p.Project.Color, p.Minutes))], own, contract), names } };

        static Border Mark() => new() { Width = 4, Height = 14, CornerRadius = new(2), VerticalAlignment = VerticalAlignment.Center };
    }

    private Grid Week()
    {
        var monday = MondayOf(_tracker.Today).AddDays(_week * 7);
        var dates = Enumerable.Range(0, 7).Select(monday.AddDays).ToList();
        var next = Look.Arrow("NextWeek", "›", () => Turn(_week + 1)).Say(T("Next week", "Nächste Woche"));
        next.IsEnabled = _week < 0;
        var title = Look.Heading(Words.Span(monday, dates[6]), 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var bar = Look.Side(title, Look.Arrow("PreviousWeek", "‹", () => Turn(_week - 1)).Say(T("Previous week", "Vorige Woche")), next);
        if (_week != 0)
            bar.Children.Add(Look.Button("ThisWeek", T("This week", "Diese Woche"), () => Turn(0)));
        Button add = null!;
        add = Look.Button("AddTime", T("Add time", "Zeit eintragen"), () => BlockEditor.OpenNew(_tracker, add, dates));
        var worked = dates.Sum(_tracker.Worked);
        var top = Look.Stack(10, Look.Header(bar, add, Views()));
        var goal = dates.Sum(_tracker.OwnOn);
        var answer = Look.Label(worked == 0 ? T("No work here yet", "Hier gibt es noch keine Arbeit") : T($"{Long(worked)} worked, ", $"{Long(worked)} gearbeitet, ") + (worked < goal ? _week == 0 ? T($"{Long(goal - worked)} to go", $"noch {Long(goal - worked)}") : T($"{Long(goal - worked)} under your goal", $"{Long(goal - worked)} unter deinem Ziel") : worked == goal ? T("goal reached", "Ziel erreicht") : T($"{Long(worked - goal)} over your goal", $"{Long(worked - goal)} über deinem Ziel")));
        answer.Name = "WeekAnswer";
        top.Children.Add(answer);
        var contract = dates.Sum(_tracker.ContractOn);
        if (worked + goal + contract > 0)
            top.Children.Add(Mix(dates, goal, contract));
        Control days = CalendarFor(dates);
        (days.Parent as Panel)?.Children.Remove(days);
        // A week that is still empty. He stands in it, but doesn't get in the way of drawing.
        if (_week == 0 && worked == 0 && goal > 0 && _tracker is { Status: Status.NotIn, Off: null }
            && HeliSays(HeliPlace.Week, T("A fresh week! Clock in, or draw a time into a day.", "Eine neue Woche! Stemple ein oder zeichne eine Zeit in einen Tag.")) is { } says)
        {
            (says.IsHitTestVisible, says.HorizontalAlignment, says.VerticalAlignment) = (false, HorizontalAlignment.Center, VerticalAlignment.Bottom);
            days = new Panel { Children = { days, says } };
        }
        return Page(top, Look.Stack(0), days);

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
        return new() { RowDefinitions = new("Auto,Auto,*"), Margin = new(28, 20, 28, 18), Children = { top, notes, body } };
    }

    private static Border Note(params Control[] parts) => new Border { Padding = new(14, 8), CornerRadius = new(10), Child = Look.Side(parts) }.Paint(Border.BackgroundProperty, "Soft");

    private Border BreakNote(DateOnly date) => Note(
        Look.Label(T($"{(date == _tracker.Today ? "Today" : date.In("dddd"))} needs {Long(_tracker.Goals.MissingBreak(_tracker.Worked(date), _tracker.Breaks(date)))} more break, because you worked more than {Long(_tracker.Goals.BreakAfter)}.", $"{(date == _tracker.Today ? "Heute" : "Am " + date.In("dddd"))} fehlen noch {Long(_tracker.Goals.MissingBreak(_tracker.Worked(date), _tracker.Breaks(date)))} Pause, weil du mehr als {Long(_tracker.Goals.BreakAfter)} gearbeitet hast.")),
        Look.Button($"AddBreak_{date.Day}", T("Add break", "Pause eintragen"), () => _tracker.AddMissingBreak(date)));

    private Border ForgottenNote(DateOnly date)
    {
        var time = new TextBox { Name = "ForgottenTime", Text = _presence.LastSeen(date) is { } seen ? Clock(seen) : "", Width = 84, PlaceholderText = "17:00", MaxLength = 5 }.Say(T("Time you left", "Wann du gegangen bist"));
        var error = Look.Label("", 14, FontWeight.Medium, "Hot");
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
