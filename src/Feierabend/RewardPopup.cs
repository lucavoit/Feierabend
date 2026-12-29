using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Feierabend.Core;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// A small reward in the corner by the tray. The end of the day gets a sunset, everything else a short note.
/// It never takes the focus, and closes by itself. The time stands still while the mouse is on it.
/// Everything that moves is worked out from the time since it opened, see <see cref="Frame"/>.
/// </summary>
internal sealed class RewardPopup : Window
{
    /// <summary>In seconds: the sun sinks, the sparks fly, the balance counts, and then nothing moves any more.</summary>
    private const double SunSets = 1.7, SparksFly = 1.3, Counts = .5, Counted = 1.2, Still = 4.6;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Landscape? _art;
    private readonly Sparks? _sparks;
    private readonly TextBlock? _balance;
    private readonly Ring _ring = new() { Width = 20, Height = 20 };
    private readonly TextBlock _left = Look.Label("", 13, color: "Dim");
    private readonly HeliParty? _party;
    private readonly HeliNote? _heli;
    private readonly double _seconds, _from, _to;
    private readonly bool _counts;
    private long _last;
    private bool _sunIsDown;
    private double _shown, _used;
    private readonly bool _still;

    public Reward Reward { get; }

    /// <summary>Opens it with Heli, if he isn't somewhere else to be seen. He is only ever in one place.</summary>
    public static RewardPopup For(Reward reward, Tracker tracker, DeckLink deck)
    {
        var heli = tracker.HeliOn && (reward.EndsDay || Win(reward.Kind) is not null && !deck.HeliIsHere && !deck.HeliIsOnDeck);
        var popup = new RewardPopup(reward, tracker.Preferences.Liveliness, heli, deck.DockmarMayVisit ? () => deck.DockmarComes : null);
        if (heli)
        {
            popup.Opened += (_, _) => deck.SetHeliInReward(true, atOnce: reward.Kind == RewardKind.Short, dayEnded: reward.EndsDay);
            popup.Closed += (_, _) => deck.SetHeliInReward(false);
        }
        return popup;
    }

    /// <summary>The small win he cheers about, or null for a note without him.</summary>
    public static SmallWin? Win(RewardKind kind) => kind switch { RewardKind.Goal => SmallWin.Goal, RewardKind.BackInPlus => SmallWin.BackInPlus, _ => null };

    /// <param name="dockmar">Whether Dockmar has left the deck by now; null if he can't come.</param>
    public RewardPopup(Reward reward, Liveliness lively, bool heli = false, Func<bool>? dockmar = null)
    {
        Reward = reward;
        Title = T("Feierabend reward", "Belohnung von Feierabend");
        Width = 396;
        SizeToContent = SizeToContent.Height;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;

        var (title, text, seconds) = Say(reward);
        _seconds = seconds;
        var heading = Look.Heading(title, reward.EndsDay ? title.Length > 20 ? 23 : 26 : 18);
        heading.Name = "RewardTitle";
        var line = Look.Label(text, color: "Dim");
        line.Name = "RewardText";
        var close = Look.Button("RewardClose", reward.Kind == RewardKind.Short ? "OK" : T("Nice", "Schön"), Close);
        Look.Fill(close, Look.Petrol, Look.White);
        close.Resources["ButtonBackgroundPointerOver"] = Look.PetrolOver;
        close.FontWeight = FontWeight.Normal;
        var foot = new Panel
        {
            Margin = new(0, 8, 0, 0),
            Children = { close, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { _ring, _left } } },
        };
        close.HorizontalAlignment = HorizontalAlignment.Left;

        Control body;
        if (reward.EndsDay)
        {
            // A short day ends while the sun is still up.
            (_from, _to) = reward.Kind == RewardKind.Short ? (.6, .85) : (.8, Landscape.Night);
            var week = reward.Kind == RewardKind.WeekDone;
            _art = new(null, _from, true) { Bare = heli && week };
            var picture = new Panel { Height = 168, ClipToBounds = true, Children = { _art } };
            if (lively >= Liveliness.Normal && reward.Kind != RewardKind.Short)
                picture.Children.Add(_sparks = new(lively == Liveliness.Party ? 150 : 50, heli && week));
            if (heli)
                picture.Children.Add(_party = new(reward.Kind, lively, dockmar));
            var worked = Fact(week ? Long(reward.WorkedThisWeek) : Long(reward.Worked), week ? T("this week", "diese Woche") : T("worked today", "heute gearbeitet"), "Ink", out _);
            var balance = Fact("", T("balance", "Saldo"), reward.Balance > reward.BalanceBefore ? "Good" : "Ink", out _balance);
            _balance.Name = "RewardBalance";
            var texts = Look.Stack(2, heading, line, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 10, 0, 0), Children = { worked, balance } });
            if (reward.Week.Count > 0)
                texts.Children.Add(Suns(reward.Week));
            texts.Children.Add(foot);
            texts.Margin = new(18, 14, 18, 16);
            body = Look.Stack(0, picture, texts);
        }
        else
        {
            Control icon = Sun(44, 24, true);
            icon.Margin = new(0, 14, 0, 0);
            icon.VerticalAlignment = VerticalAlignment.Top;
            if (heli && Win(reward.Kind) is { } win)
                icon = _heli = new(win, lively != Liveliness.Calm) { Name = "RewardHeli", Width = 72, Margin = new(-6, 0, -8, -14) };
            var texts = Look.Stack(2, heading, line, foot);
            Grid.SetColumn(texts, 1);
            body = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 14, Margin = new(16, 12, 16, 14), Children = { icon, texts } };
        }
        Content = new Border { Margin = new(12), CornerRadius = new(16), ClipToBounds = true, BorderThickness = new(1), Child = body, BoxShadow = BoxShadows.Parse("0 4 10 0 #50000000") }
            .Paint(Border.BackgroundProperty, "Bg").Paint(Border.BorderBrushProperty, "Line");

        _counts = lively >= Liveliness.Normal;
        _still = StillWindows();
        Frame(_shown = _still ? Still : 0);
        SizeChanged += (_, _) => Place(this);
        Opened += (_, _) =>
        {
            NeverFocus();
            Place(this);
            _last = Environment.TickCount64;
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) => Tick();
    }

    private void Tick()
    {
        var now = Environment.TickCount64;
        var passed = (now - _last) / 1000.0;
        _last = now;
        if (!IsPointerOver)
            _used += passed;
        if (_shown < Still || !_still && (_party is not null || _heli is not null))
            Frame(_shown += passed);
        else
            _timer.Interval = TimeSpan.FromMilliseconds(100); // only the ring still moves
        Countdown();
        if (_used >= _seconds)
            Close();
    }

    /// <summary>Stops the clock at one moment, for tests and pictures.</summary>
    internal void Hold(double at)
    {
        _timer.Stop();
        Frame(at);
    }

    /// <summary>The picture at that many seconds after opening.</summary>
    private void Frame(double at)
    {
        _party?.At(at);
        _heli?.At(at);
        if (_art is not null && (at <= SunSets || !_sunIsDown))
        {
            _sunIsDown = at > SunSets;
            _art.Moment = _from + (_to - _from) * (1 - Math.Pow(1 - Math.Clamp(at / SunSets, 0, 1), 2));
        }
        if (at < Still + 1)
            _sparks?.At(at - SparksFly);
        var part = _counts ? Math.Clamp((at - Counts) / Counted, 0, 1) : 1;
        if (_balance is not null)
            _balance.Text = Signed((int)Math.Round(Reward.BalanceBefore + (Reward.Balance - Reward.BalanceBefore) * part));
        Countdown();
    }

    private void Countdown()
    {
        _ring.Left = Math.Clamp(1 - _used / _seconds, 0, 1);
        _left.Text = T($"closes in {Math.Max(0, Math.Ceiling(_seconds - _used))} s", $"schließt in {Math.Max(0, Math.Ceiling(_seconds - _used))} s");
    }

    /// <summary>Title, text and how many seconds it stays.</summary>
    internal static (string Title, string Text, double Seconds) Say(Reward r)
    {
        var at = T($"Clocked out at {Clock(r.Now)}.", $"Ausgestempelt um {Clock(r.Now)}.");
        return r.Kind switch
        {
            RewardKind.Reached => ("Feierabend!", r.Goal == 0 ? T($"{at} No goal today, so well done.", $"{at} Heute kein Ziel, also gut gemacht.") : T($"{at} Goal reached.", $"{at} Ziel erreicht."), 10),
            RewardKind.Overtime => (T("Feierabend! And then some.", "Feierabend! Und noch etwas mehr."), T($"{at} {Long(r.Worked - r.Goal)} over your goal.", $"{at} {Long(r.Worked - r.Goal)} über deinem Ziel."), 10),
            RewardKind.Short => (T("Done for today", "Fertig für heute"), T($"{at} {Long(r.Goal - r.Worked)} short of your goal.", $"{at} {Long(r.Goal - r.Worked)} unter deinem Ziel."), 7),
            RewardKind.WeekDone => (T("Week done!", "Woche geschafft!"), T($"{at} You reached your goal {(r.Week.Count == 1 ? T("this week", "diese Woche") : $"on all {r.Week.Count} days")}.", $"{at} Du hast dein Ziel {(r.Week.Count == 1 ? "diese Woche" : $"an allen {r.Week.Count} Tagen")} erreicht."), 12),
            RewardKind.Goal => (T("Goal reached", "Ziel erreicht"), T("Time for Feierabend, whenever you like.", "Zeit für Feierabend, wann immer du willst."), 6),
            RewardKind.BackInPlus => (T("Back in the plus", "Wieder im Plus"), T($"Your balance just crossed zero: {Signed(r.Balance)}.", $"Dein Saldo ist gerade über null gestiegen: {Signed(r.Balance)}."), 6),
            RewardKind.Morning => (r.Now < 12 * 60 ? T("Good morning", "Guten Morgen") : T("Off you go", "Los geht’s"), r.Goal == 0 ? T("No goal today.", "Heute kein Ziel.") : T($"Feierabend is at {Words.Moment(r.Feierabend)} today.", $"Feierabend ist heute um {Words.Moment(r.Feierabend)}."), 5),
            _ => (T("Welcome back", "Willkommen zurück"), T("That was all the break you need today.", "Das war die ganze Pause, die du heute brauchst."), 4),
        };
    }

    /// <summary>Made-up numbers for a look at it from the settings.</summary>
    internal static Reward Example(Tracker t)
    {
        var monday = t.Today.AddDays(-(((int)t.Today.DayOfWeek + 6) % 7));
        return new(RewardKind.Reached, 16 * 60 + 20, 465, 465, 52, 64) { Week = [.. Enumerable.Range(0, 5).Select(i => new SunDay(monday.AddDays(i), i < 4, i == 3))] };
    }

    private static Border Fact(string value, string caption, string color, out TextBlock text)
    {
        text = Look.Label(value, 18, FontWeight.Medium, color);
        return new Border { CornerRadius = new(10), Padding = new(10, 6), MinWidth = 84, Child = Look.Stack(0, text, Look.Label(caption, 13)) }.Paint(Border.BackgroundProperty, "Side");
    }

    private static StackPanel Suns(IReadOnlyList<SunDay> week)
    {
        var row = new StackPanel { Name = "RewardWeek", Orientation = Orientation.Horizontal, Spacing = 12, Margin = new(0, 12, 0, 0) };
        foreach (var day in week)
        {
            var name = Look.Label(day.Date.In("ddd"), 12, day.Today ? FontWeight.Medium : FontWeight.Normal, day.Today ? "Ink" : "Dim");
            name.HorizontalAlignment = HorizontalAlignment.Center;
            row.Children.Add(Look.Stack(3, Sun(26, 14, day.Reached), name));
        }
        var reached = week.Count(d => d.Reached);
        row.Children.Add(Look.Label(reached == week.Count ? T($"All {reached} days", $"Alle {reached} Tage") : T($"{reached} of {week.Count} days", $"{reached} von {week.Count} Tagen"), 13, color: "Dim"));
        return row;
    }

    private static Avalonia.Controls.Shapes.Path Sun(double width, double height, bool lit)
    {
        var sun = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,12a12,12 0 0 1 24,0Z"), Width = width, Height = height, Stretch = Stretch.Uniform, Fill = Look.Sun };
        return lit ? sun : sun.Paint(Avalonia.Controls.Shapes.Shape.FillProperty, "Filled");
    }

    /// <summary>In the corner next to the tray, wherever the taskbar is.</summary>
    internal static void Place(Window popup)
    {
        if ((popup.Screens.Primary ?? popup.Screens.All.FirstOrDefault()) is not { } screen)
            return;
        var (area, all, size) = (screen.WorkingArea, screen.Bounds, PixelSize.FromSize(popup.Bounds.Size, screen.Scaling));
        popup.Position = new(area.X > all.X ? area.X : area.Right - size.Width, area.Y > all.Y ? area.Y : area.Bottom - size.Height);
    }

    /// <summary>Also a click on it leaves the focus where you type.</summary>
    private void NeverFocus()
    {
        if (!OperatingSystem.IsWindows() || TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var window })
            return;
        const int noActivate = 0x08000000, toolWindow = 0x80;
        SetWindowLongPtr(window, -20, GetWindowLongPtr(window, -20) | noActivate | toolWindow);
    }

    /// <summary>Animations are switched off in Windows.</summary>
    private static bool StillWindows() => OperatingSystem.IsWindows() && SystemParametersInfo(0x1042, 0, out var on, 0) && on == 0;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(uint action, uint size, out int value, uint flags);

    /// <summary>The time that is left.</summary>
    private sealed class Ring : Control
    {
        private double _left = 1;
        public double Left { set { _left = value; InvalidateVisual(); } }

        public override void Render(DrawingContext g)
        {
            var (c, r) = (new Point(10, 10), 8.0);
            g.DrawEllipse(null, new Pen(Look.Brush(this, "Line"), 2.5), c, r, r);
            if (_left <= 0)
                return;
            if (_left >= .999)
            {
                g.DrawEllipse(null, new Pen(Look.Sun, 2.5), c, r, r);
                return;
            }
            var angle = 2 * Math.PI * _left;
            var end = new Point(c.X - r * Math.Sin(angle), c.Y - r * Math.Cos(angle));
            var arc = new StreamGeometry();
            using (var a = arc.Open())
            {
                a.BeginFigure(new(c.X, c.Y - r), false);
                a.ArcTo(end, new(r, r), 0, _left > .5, SweepDirection.CounterClockwise);
                a.EndFigure(false);
            }
            g.DrawGeometry(null, new Pen(Look.Sun, 2.5, lineCap: PenLineCap.Round), arc);
        }
    }

    /// <summary>Rays and sparks where the sun went down, in the colours of the evening.</summary>
    private sealed class Sparks : Control
    {
        private static readonly Color[] Warm = [.. new[] { "#F59E0B", "#FFC65C", "#F0603F", "#FFE3A8", "#FFFFFF" }.Select(Color.Parse)];
        private readonly (double Vx, double Vy, double Size, double Turn, double Life, Color Color, bool Square)[] _all;
        private double _at = -1;

        private readonly bool _middle;

        /// <param name="count">How many fly.</param>
        /// <param name="middle">From the middle of the picture, not from the sun.</param>
        public Sparks(int count, bool middle)
        {
            _middle = middle;
            IsHitTestVisible = false;
            var speed = count > 100 ? 1.25 : 1;
            _all = [.. Enumerable.Range(0, count).Select(_ =>
            {
                var (angle, v) = (-Math.PI / 2 - .25 + (Random.Shared.NextDouble() - .5) * 2.2, speed * (90 + 170 * Random.Shared.NextDouble()));
                return (v * Math.Cos(angle), v * Math.Sin(angle), 2 + 2.6 * Random.Shared.NextDouble(), 6 * Random.Shared.NextDouble(), 1.6 + 1.5 * Random.Shared.NextDouble(), Warm[Random.Shared.Next(Warm.Length)], Random.Shared.NextDouble() < .6);
            })];
        }

        public void At(double seconds)
        {
            _at = seconds;
            InvalidateVisual();
        }

        public override void Render(DrawingContext g)
        {
            if (_at < 0)
                return;
            // Where the landscape has its sun at 1: 45 of 1000 from the right, 64 of 300 from the bottom.
            var scale = Math.Max(Bounds.Width / 1000, Bounds.Height / 300);
            var sun = new Point(Bounds.Width - 45 * scale, Bounds.Height - 64 * scale);
            if (_middle)
                sun = new(Bounds.Width / 2, Bounds.Height - 60);
            else if (_at < .9)
            {
                var pen = new Pen(new ImmutableSolidColorBrush(Warm[1], 1 - _at / .9), 2.5, lineCap: PenLineCap.Round);
                for (var i = 0; i < 13; i++)
                {
                    var (angle, near) = (Math.PI + i * Math.PI / 12, 30 + 32 * _at);
                    var way = new Vector(Math.Cos(angle), Math.Sin(angle));
                    g.DrawLine(pen, sun + way * near, sun + way * (near + 18));
                }
            }
            foreach (var s in _all.Where(s => _at < s.Life))
            {
                var p = sun + new Vector(s.Vx * _at, s.Vy * _at + 95 * _at * _at);
                var brush = new ImmutableSolidColorBrush(s.Color, 1 - _at / s.Life);
                if (!s.Square)
                {
                    g.DrawEllipse(brush, null, p, s.Size * .7, s.Size * .7);
                    continue;
                }
                using var turn = g.PushTransform(Matrix.CreateRotation(s.Turn + 5 * _at) * Matrix.CreateTranslation(p.X, p.Y));
                g.FillRectangle(brush, new(-s.Size, -s.Size / 2, 2 * s.Size, s.Size));
            }
        }
    }
}
