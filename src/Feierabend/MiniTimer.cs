using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// The small timer that opens from the tray icon: what is running, for how long, and one click to switch.
/// It closes when you click elsewhere, unless it is pinned. A pinned timer stays on top and can be dragged.
/// </summary>
internal sealed class MiniTimer : Window
{
    private readonly Tracker _tracker;
    private readonly Action _openApp;
    private TextBlock? _elapsed, _seconds;
    private int _minute = -1;
    private bool _pinned, _moved, _searching;
    private string _query = "";
    private int _at;
    private long _hiddenAt = -1000;

    public MiniTimer(Tracker tracker, Action openApp)
    {
        (_tracker, _openApp) = (tracker, openApp);
        Title = T("Feierabend timer", "Feierabend-Timer");
        Width = 400;
        SizeToContent = SizeToContent.Height;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        tracker.Changed += _ => { if (IsVisible) Build(); };
        Deactivated += (_, _) => { if (!_pinned) HideTimer(); };
        SizeChanged += (_, _) => Place();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) HideTimer(); };
        // Typing searches right away.
        TextInput += (_, e) =>
        {
            if (!_searching && _tracker.Status != Status.OnBreak && !string.IsNullOrWhiteSpace(e.Text))
                Search(e.Text);
        };
        Closing += (_, e) =>
        {
            if (e.CloseReason != WindowCloseReason.WindowClosing)
                return;
            e.Cancel = true;
            HideTimer();
        };
    }

    /// <summary>Clicking the tray icon takes the focus away first, which already closes the timer. That click must not open it again.</summary>
    public void Toggle()
    {
        if (IsVisible)
            HideTimer();
        else if (Environment.TickCount64 - _hiddenAt > 300)
            ShowTimer();
    }

    public void ShowTimer()
    {
        Build();
        Show();
        Place();
        Activate();
    }

    /// <summary>Makes room for something else in the same corner.</summary>
    public void GiveWay()
    {
        if (IsVisible && !_pinned)
            HideTimer();
    }

    private void HideTimer()
    {
        _hiddenAt = Environment.TickCount64;
        (_searching, _query) = (false, "");
        Hide();
    }

    /// <summary>In the corner next to the tray, wherever the taskbar is.</summary>
    private void Place()
    {
        if (_moved || Screens.Primary is not { } screen)
            return;
        var (area, all, size) = (screen.WorkingArea, screen.Bounds, PixelSize.FromSize(Bounds.Size, screen.Scaling));
        var top = area.Y > all.Y;
        var left = area.X > all.X;
        Position = new(left ? area.X : area.Right - size.Width, top ? area.Y : area.Bottom - size.Height);
    }

    public void Tick()
    {
        if (_minute != _tracker.Now && !_searching) // nothing moves while somebody types
            Build();
        else
            ShowElapsed();
    }

    private void ShowElapsed()
    {
        var e = _tracker.Elapsed;
        if (_elapsed is null || _seconds is null)
            return;
        _elapsed.Text = $"{(int)e.TotalHours}:{e.Minutes:00}";
        _seconds.Text = $":{e.Seconds:00}";
    }

    internal void Build()
    {
        _minute = _tracker.Now;
        var focused = (FocusManager?.GetFocusedElement() as Control)?.Name;
        var body = Look.Stack(0, Running());
        if (Notice() is { } notice)
            body.Children.Add(new Border { Padding = new(18, 10), Child = Look.Label(notice, 14, FontWeight.Medium) }.Paint(Border.BackgroundProperty, "Soft"));
        if (_tracker.Status != Status.OnBreak && (_searching || _tracker.MiniLayout > MiniLayout.Small))
            body.Children.Add(Projects());
        if (_tracker.MiniLayout == MiniLayout.Large)
        {
            var (balance, vacation) = (Vital("MiniBalance", T("Balance now", "Saldo jetzt"), Signed(_tracker.Balance), Look.Sign(_tracker.Balance)), Vital("MiniVacation", T("Vacation available", "Urlaub verfügbar"), Words.Days(_tracker.Vacation.Available)));
            Grid.SetColumn(vacation, 1);
            body.Children.Add(new Border { BorderThickness = new(0, 1, 0, 0), Padding = new(18, 9), Child = new Grid { ColumnDefinitions = new("*,*"), Children = { balance, vacation } } }.Paint(Border.BorderBrushProperty, "Line"));
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (_tracker.Status == Status.Working)
            actions.Children.Add(Look.Button("MiniBreak", T("Break", "Pause"), _tracker.StartBreak));
        actions.Children.Add(Look.Button("MiniOpen", T("Open", "Öffnen"), () => { if (!_pinned) HideTimer(); _openApp(); }));
        var pin = new Avalonia.Controls.Primitives.ToggleButton { Name = "MiniPin", IsChecked = _pinned, MinHeight = 38, Content = Look.Icon("M6,0 H14 V2 H13 V8 L16,11 V13 H11 V20 H9 V13 H4 V11 L7,8 V2 H6 Z", 15, Look.Sun) }.Say(T("Keep the timer open", "Timer offen lassen"));
        pin.IsCheckedChanged += (_, _) => { _pinned = pin.IsChecked == true; if (!_pinned) _moved = false; };
        actions.Children.Add(pin);
        body.Children.Add(new Border { BorderThickness = new(0, 1, 0, 0), Padding = new(18, 10, 12, 10), Child = Look.Line(Look.Label(Words.Headline(_tracker), 14, FontWeight.Medium), actions) }.Paint(Border.BorderBrushProperty, "Line"));

        Content = new Border { Margin = new(12), CornerRadius = new(14), ClipToBounds = true, BorderThickness = new(1), Child = body, BoxShadow = BoxShadows.Parse("0 4 10 0 #50000000") }
            .Paint(Border.BackgroundProperty, "Bg").Paint(Border.BorderBrushProperty, "Line");
        ShowElapsed();
        if (focused is not null && (focused != "MiniSearch" || _searching)) // the focus in the search opens the list
            this.Restore(focused);
    }

    /// <summary>Opens the whole list, with this text to begin with.</summary>
    private void Search(string text)
    {
        (_searching, _query, _at) = (true, text, 0);
        Build();
        this.Restore("MiniSearch");
    }

    private void CloseList()
    {
        (_searching, _query) = (false, "");
        Build();
    }

    /// <summary>A search, and below it the projects used last. While searching, all of them in their groups.</summary>
    private StackPanel Projects()
    {
        var rows = new List<Button>();
        var list = Look.Stack(0);
        var scroll = new ScrollViewer { MaxHeight = _searching ? 400 : 46 * 5 + 30, Padding = new(6, 0, 6, 4), Content = list };
        var search = new TextBox { Name = "MiniSearch", Text = _query, CaretIndex = _query.Length, MaxLength = 80, PlaceholderText = T("Search projects", "Projekte suchen"), InnerLeftContent = new Border { Padding = new(10, 0, 0, 0), Child = IconArt.Draw(KitIcons.Find("search")!, 16, Look.Used) } }.Say(T("Search projects", "Projekte suchen"));
        search.GotFocus += (_, _) =>
        {
            if (!_searching)
                Search("");
            else
                Dispatcher.UIThread.Post(() => search.CaretIndex = search.Text?.Length ?? 0);
        };
        search.TextChanged += (_, _) =>
        {
            if ((search.Text ?? "") == _query)
                return;
            (_query, _at) = (search.Text ?? "", 0);
            Fill();
        };
        search.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Down or Key.Up && rows.Count > 0)
            {
                _at = (_at + (e.Key == Key.Down ? 1 : -1) + rows.Count) % rows.Count;
                Point();
            }
            else if (e.Key == Key.Enter && rows.Count > 0)
                rows[_at].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else if (e.Key == Key.Escape && _searching)
                CloseList();
            else
                return;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        Fill();
        return Look.Stack(2, new Border { Padding = new(14, 12, 14, 4), Child = search }, scroll);

        void Fill()
        {
            rows.Clear();
            list.Children.Clear();
            var minutes = _tracker[_tracker.Today].PerProject(_tracker.Now);
            if (!_searching)
            {
                var others = _tracker.ActiveProjects.Where(p => p.Id != _tracker.Running).ToList();
                if (others.Count > 5)
                {
                    list.Children.Add(ProjectLook.GroupLabel(T("Last used", "Zuletzt verwendet")));
                    others = [.. _tracker.LastUsed(3)];
                }
                others.ForEach(p => Add(Row(p, minutes.GetValueOrDefault(p.Id))));
                return;
            }
            var words = _query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var found = _tracker.ActiveProjects.Where(p => words.All(w => $"{p.Name} {_tracker.Groups.FirstOrDefault(g => g.Id == p.Group)?.Name}".Contains(w, StringComparison.CurrentCultureIgnoreCase)));
            foreach (var (group, projects) in _tracker.Grouped(found))
            {
                if (group is not null)
                    list.Children.Add(ProjectLook.GroupLabel(group.Name));
                foreach (var p in projects)
                    Add(Row(p, minutes.GetValueOrDefault(p.Id)));
            }
            var name = _query.Trim();
            if (name.Length > 0 && !_tracker.Projects.Any(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)))
                Add(Look.Row("MiniAdd", Look.Line(IconArt.Draw(KitIcons.Find("plus")!, 24, Look.Used), Look.Label(T($"Add “{name}” and start it", $"„{name}“ anlegen und starten"))), () =>
                {
                    (_searching, _query) = (false, "");
                    _tracker.Start(_tracker.AddProject(name, Look.Palette.MinBy(c => _tracker.ActiveProjects.Count(p => p.Color == c))!, null));
                }));
            Point();
        }

        void Add(Button row)
        {
            row.MinHeight = _searching ? 40 : 46;
            row.Focusable = !_searching; // the focus stays in the search, where the arrow keys work
            rows.Add(row);
            list.Children.Add(row);
        }

        void Point()
        {
            _at = Math.Clamp(_at, 0, Math.Max(0, rows.Count - 1));
            foreach (var row in rows)
                if (row == rows[_at])
                    row.Paint(BackgroundProperty, "Side");
                else
                    row.Background = Brushes.Transparent;
            if (rows.Count > 0 && _at == 0)
                scroll.Offset = default;
            else if (rows.Count > 0)
                rows[_at].BringIntoView();
        }
    }

    private Button Row(Project p, int minutes)
    {
        var play = Look.Icon(Look.PlayIcon, 12, Look.Go);
        play.Paint(Avalonia.Controls.Shapes.Shape.FillProperty, "Hot");
        play.Opacity = p.Id == _tracker.Running ? 0 : 1;
        var name = Look.Label(p.Name);
        (name.TextWrapping, name.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        return Look.Row("Mini_" + p.Id, Look.Line(ProjectLook.Mark(_tracker, p), name, Look.Label(minutes > 0 || !_searching ? Duration(minutes) : "", color: "Dim"), play), () =>
        {
            (_searching, _query) = (false, "");
            if (p.Id == _tracker.Running)
                Build();
            else
                _tracker.Start(p.Id);
        });
    }

    private static StackPanel Vital(string name, string caption, string value, string color = "Ink")
    {
        var text = Look.Label(value, 17, FontWeight.Medium, color);
        text.Name = name;
        return Look.Stack(0, Look.Label(caption, 13, color: "Dim"), text);
    }

    private string? Notice()
    {
        if (_tracker.Forgotten is { } day)
            return T($"You didn't clock out on {day.In("dddd")}. Open Feierabend to add the time.", $"Am {day.In("dddd")} hast du nicht ausgestempelt. Öffne Feierabend, um die Zeit einzutragen.");
        return _tracker.Status == Status.Working && _tracker.LacksBreak(_tracker.Today) ? Words.BreakNeeded(_tracker) : null;
    }

    private Border Running()
    {
        var status = _tracker.Status;
        var project = _tracker.Running is { } id ? _tracker.Find(id) : null;
        var (caption, title, icon, label, click) = status switch
        {
            Status.Working => (T("Working on", "Du arbeitest an"), project!.Name, Look.StopIcon, T("Clock out", "Ausstempeln"), (Action)_tracker.ClockOut),
            Status.OnBreak => (T("On a break", "In der Pause"), T($"Since {Clock(_tracker.RunningSince!.Value)}", $"Seit {Clock(_tracker.RunningSince!.Value)}"), Look.PlayIcon, T("End break", "Pause beenden"), _tracker.EndBreak),
            Status.Done => (T("Finished for today", "Fertig für heute"), T($"{Long(_tracker.Worked(_tracker.Today))} worked", $"{Long(_tracker.Worked(_tracker.Today))} gearbeitet"), Look.PlayIcon, T("Clock in again", "Wieder einstempeln"), _tracker.ClockIn),
            _ => (T("Not clocked in", "Nicht eingestempelt"), T("Good morning", "Guten Morgen"), Look.PlayIcon, T("Clock in", "Einstempeln"), _tracker.ClockIn),
        };
        if (status == Status.NotIn && _tracker.Now >= 12 * 60)
            title = T("Ready when you are", "Bereit, wenn du es bist");

        var colored = project is not null && ProjectLook.Colored(project);
        var ink = !colored ? "Ink" : ProjectLook.On(project!.Color) == Look.White ? "White" : "NavOn"; // NavOn is dark in both modes
        var name = Look.Label(title, 17, FontWeight.Medium, ink);
        (name.TextWrapping, name.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        if (project?.Group is { } group)
            caption = _tracker.Groups.First(g => g.Id == group).Name;
        var texts = Look.Stack(1, Look.Label(caption, 13, color: ink), name);
        texts.VerticalAlignment = VerticalAlignment.Center;

        // The project opens the list. On a break there is nothing to switch.
        Control who = texts;
        if (status != Status.OnBreak)
        {
            var content = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Children = { texts } };
            if (project is { Icon.Length: > 0 })
                content.Children.Add(ProjectLook.Mark(_tracker, project, 34));
            Grid.SetColumn(texts, 1);
            var open = Look.Button("MiniProject", content, () => { if (_searching) CloseList(); else Search(""); }).Say(T("Choose a project", "Projekt wählen"));
            (open.Padding, open.Margin, open.CornerRadius, open.HorizontalContentAlignment) = (new(8, 4), new(-8, -4, 0, -4), new(10), HorizontalAlignment.Left);
            Look.Fill(open, Brushes.Transparent, null);
            open.Resources["ButtonBackgroundPointerOver"] = open.Resources["ButtonBackgroundPressed"] = Look.Paint("#24808080");
            who = open;
        }

        var button = Look.Button("MiniMain", Look.Icon(icon, 13, status == Status.Working ? Look.Go : Look.White), click).Say(label);
        (button.Width, button.Height, button.CornerRadius, button.Padding) = (44, 44, new(22), new(0));
        Look.Fill(button, status == Status.Working ? Look.White : Look.Go, Look.White);

        var row = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 12, Children = { who, button } };
        Grid.SetColumn(button, 2);
        (_elapsed, _seconds) = (null, null);
        if (status is Status.Working or Status.OnBreak)
        {
            _elapsed = Look.Heading("", 25, ink);
            _seconds = Look.Heading("", 14, ink);
            _seconds.VerticalAlignment = VerticalAlignment.Bottom;
            _seconds.Margin = new(0, 0, 0, 4);
            _seconds.Width = 26; // so nothing moves while it counts
            var time = new StackPanel { Name = "MiniTime", Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { _elapsed, _seconds } };
            Grid.SetColumn(time, 1);
            row.Children.Add(time);
        }
        var bar = new Border { Padding = new(18, 14, 14, 14), Child = row };
        if (colored)
            bar.Background = Look.Paint(project!.Color);
        else
            bar.Paint(Border.BackgroundProperty, "Side");
        bar.PointerPressed += (_, e) =>
        {
            if (!_pinned || !e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed)
                return;
            _moved = true;
            BeginMoveDrag(e);
        };
        return bar;
    }
}
