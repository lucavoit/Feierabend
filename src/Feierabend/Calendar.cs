using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// Days next to each other, drawn like a calendar. Drag on a free spot or on General time to add an entry, drag a
/// block to move it, drag its edge to change its length, click it to edit it.
/// Ctrl and the wheel zoom in where the mouse is, until an entry of a few minutes can be read.
/// Keyboard: arrow keys choose a block, Enter edits it.
/// </summary>
internal sealed class Calendar : Panel
{
    private readonly Face _face;
    private readonly Border _anchor = new() { IsHitTestVisible = false };
    private readonly ZoomButtons _buttons;
    /// <summary>Shows which part of the day is in sight, in the margin of the page.</summary>
    private readonly Border _position = new Border { Name = "ZoomPosition", IsHitTestVisible = false, CornerRadius = new(2), Opacity = .5 }.Paint(Border.BackgroundProperty, "Dim");
    /// <summary>The days that lack a break, with the button that adds it.</summary>
    private readonly Dictionary<int, Button> _breaks = [];

    public Calendar(Tracker tracker, IReadOnlyList<DateOnly> dates, Zoom? zoom = null)
    {
        _face = new(tracker, dates, zoom ?? new()) { Name = "Calendar" };
        _face.Edit += OpenEditor;
        _face.Zoomed += InvalidateArrange;
        _buttons = new(() => _face.Glide(0), () => _face.Closer(2), () => _face.Closer(.5));
        Children.Add(_face);
        Children.Add(_position);
        Children.Add(_buttons);
        Children.Add(new Canvas { Children = { _anchor }, IsHitTestVisible = false });
        OfferBreaks();
    }

    internal Face View => _face;

    public void Refresh()
    {
        _face.Refresh();
        InvalidateArrange(); // the hours may have changed, and with them what is in sight
        OfferBreaks();
    }

    /// <summary>A missing break is shown at its day, in the line with the hours.</summary>
    private void OfferBreaks()
    {
        var tracker = _face.Tracker;
        for (var i = 0; i < _face.Dates.Count; i++)
        {
            var date = _face.Dates[i];
            var lacks = !tracker.IsScenario && tracker.RemindOfBreak && date < tracker.Today && tracker.LacksBreak(date);
            if (lacks == _breaks.ContainsKey(i))
                continue;
            if (_breaks.Remove(i, out var old))
            {
                Children.Remove(old);
                continue;
            }
            var add = Look.Quiet($"AddBreak_{date.Day}", T("Add break", "Pause dazu"), () => tracker.AddMissingBreak(date), "Hot");
            (add.MinHeight, add.Padding, add.FontSize) = (22, new(4, 0), 13);
            ((TextBlock)add.Content!).FontSize = 13;
            (add.HorizontalAlignment, add.HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Left);
            add.Paint(Button.BackgroundProperty, "Bg");
            ToolTip.SetTip(add, T($"{Long(tracker.Goals.MissingBreak(tracker.Worked(date), tracker.Breaks(date)))} more break needed, because you worked more than {Long(tracker.Goals.BreakAfter)}", $"Es fehlen {Long(tracker.Goals.MissingBreak(tracker.Worked(date), tracker.Breaks(date)))} Pause, weil du mehr als {Long(tracker.Goals.BreakAfter)} gearbeitet hast"));
            _breaks[i] = add;
            Children.Add(add);
        }
    }

    protected override Size ArrangeOverride(Size size)
    {
        base.ArrangeOverride(size);
        _buttons.Show(_face.Whole, _face.Closest);
        var (from, part) = _face.InSight;
        var body = Math.Max(0, size.Height - Face.Header - Face.Below);
        _position.IsVisible = !_face.Whole;
        _position.Arrange(new(size.Width + 5, Face.Header + from * body, 4, Math.Max(12, part * body)));
        foreach (var (day, button) in _breaks)
        {
            var (column, wide) = (_face.Column(day), button.DesiredSize.Width);
            // Next to the hours, or in their place when there is no room for both
            var beside = column.Width - wide >= 40 && DayStyle.Of(_face.Tracker, _face.Dates[day]) is null && _face.Tracker.Goals.HolidayOn(_face.Dates[day]) is null;
            button.Arrange(beside ? new(column.Right - wide - 4, 23, wide, button.DesiredSize.Height) : new(column.X, 23, column.Width, button.DesiredSize.Height));
        }
        return size;
    }

    private void OpenEditor(DateOnly date, Segment segment, Rect at)
    {
        Canvas.SetLeft(_anchor, at.X);
        Canvas.SetTop(_anchor, at.Y);
        (_anchor.Width, _anchor.Height) = (at.Width, at.Height);
        _anchor.Measure(Size.Infinity);
        _anchor.Arrange(at);
        BlockEditor.Open(_face.Tracker, _anchor, date, segment, _face.Remember, () => _face.Focus());
    }

    internal sealed class Face : Control
    {
        internal const double Header = 52, Below = 8;
        private const double Gutter = 46, Edge = 6;
        private readonly Zoom _zoom;
        private int _glide;
        private readonly IReadOnlyList<DateOnly> _dates;
        /// <summary>Close up, single minutes can be drawn.</summary>
        private int Snap => Scale >= Zoom.Fine ? 1 : Tracker.Preferences.Step;
        private Drag? _drag;
        private (int Day, int From)? _chosen;
        private int _lastProject;
        /// <summary>The entry under the mouse. It shows its times.</summary>
        private (int Day, int From)? _over;

        public Tracker Tracker { get; }
        /// <summary>Times of today that nobody has said anything about yet.</summary>
        public IReadOnlyList<(int From, int To)> Away { get; set; } = [];
        public IReadOnlyList<DateOnly> Dates => _dates;
        public bool Dragging => _drag is not null;
        public event Action<DateOnly, Segment, Rect>? Edit;

        private enum Part { Free, Body, Top, Bottom }
        private sealed record Drag(int Day, Part Part, Segment? Block, Point At, int Minute, int Grab)
        {
            public bool Moving { get; init; }
            public int Target { get; init; } = Day;
            public int From { get; init; }
            public int To { get; init; }
        }

        /// <summary>Lets screen readers and the desktop test find the calendar.</summary>
        protected override AutomationPeer OnCreateAutomationPeer() => new FacePeer(this);

        private sealed class FacePeer(Face face) : ControlAutomationPeer(face)
        {
            protected override string GetClassNameCore() => "Calendar";
            protected override string GetNameCore() => face._dates.Count == 1 ? T("Entries of the day", "Einträge des Tages") : T("Entries of the week", "Einträge der Woche");
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Calendar;
        }

        public Face(Tracker tracker, IReadOnlyList<DateOnly> dates, Zoom zoom)
        {
            (Tracker, _dates, _zoom) = (tracker, dates, zoom);
            Focusable = true;
            ClipToBounds = true;
            _lastProject = tracker.Running is { } running && running != Project.General ? running : tracker.ActiveProjects.FirstOrDefault(p => p.Id != Project.General)?.Id ?? Project.General;
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
            GotFocus += (_, _) => InvalidateVisual();
            LostFocus += (_, _) => InvalidateVisual();
        }

        public void Refresh() => InvalidateVisual();

        // Where things are

        /// <summary>The hours from the settings, and further when there is work outside of them.</summary>
        private (int From, int To) Hours()
        {
            var (from, to) = (Tracker.Preferences.ShowFrom, Tracker.Preferences.ShowTo);
            foreach (var d in _dates)
                if (Tracker[d] is { Came: { } came } day)
                    (from, to) = (Math.Min(from, came / 60 * 60), Math.Max(to, ((day.Left ?? Tracker.NowOn(d)) + 59) / 60 * 60));
            return (from, Math.Min(to, Day.Length));
        }

        internal double Y(int minute)
        {
            return Header + (minute - Top) * Scale;
        }

        // Zoom

        /// <summary>What there is to see of a day, below the names of the days.</summary>
        private double Body => Math.Max(1, Bounds.Height - Header - Below);
        private double Fit => Hours() is var (from, to) ? Body / (to - from) : 1;
        /// <summary>Pixels per minute.</summary>
        internal double Scale => Math.Max(Fit, _zoom.Scale);
        /// <summary>The minute at the top. A window that got bigger may show more than was scrolled to.</summary>
        private double Top => Hours() is var (from, to) ? Math.Clamp(_zoom.Top, from, Math.Max(from, to - Body / Scale)) : 0;
        public bool Whole => _zoom.Scale <= Fit;
        public bool Closest => Scale >= Zoom.Closest - .01;
        /// <summary>The part of the day that is in sight, both from 0 to 1.</summary>
        internal (double From, double Part) InSight => Hours() is var (from, to) ? ((Top - from) / (to - from), Fit / Scale) : (0, 1);
        public event Action? Zoomed;

        /// <summary>The time at this height stays where it is.</summary>
        private void ZoomTo(double scale, double y)
        {
            var minute = Top + (y - Header) / Scale;
            scale = Math.Min(Zoom.Closest, scale);
            _zoom.Scale = scale <= Fit * 1.02 ? 0 : scale;
            ScrollTo(minute - (y - Header) / Scale);
        }

        private bool ScrollTo(double top)
        {
            var before = Top;
            _zoom.Top = top;
            _zoom.Top = Top; // within the day
            InvalidateVisual();
            Zoomed?.Invoke();
            return Top != before;
        }

        public void Closer(double factor) => Glide(Scale * factor);

        /// <summary>A button zooms around the middle, in a short move, so you see where you end up. 0 is the whole day.</summary>
        public void Glide(double scale)
        {
            var (mine, from, to) = (++_glide, Scale, Math.Clamp(scale, Fit, Math.Max(Fit, Zoom.Closest)));
            TimeSpan? start = null;
            if (TopLevel.GetTopLevel(this) is { } top)
                top.RequestAnimationFrame(Step);
            else
                ZoomTo(to, Header + Body / 2);

            void Step(TimeSpan now)
            {
                if (mine != _glide)
                    return;
                var part = Math.Min(1, (now - (start ??= now)) / TimeSpan.FromMilliseconds(200));
                ZoomTo(from * Math.Pow(to / from, part * (2 - part)), Header + Body / 2);
                if (part < 1)
                    TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Step);
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                _glide++;
                ZoomTo(Scale * Math.Exp(e.Delta.Y * .22), Math.Clamp(e.GetPosition(this).Y, Header, Header + Body));
                e.Handled = true;
            }
            else if (!Whole) // at the end of the day the page goes on
                e.Handled = ScrollTo(Top - e.Delta.Y * 60 / Scale);
            if (e.Handled && _drag is null)
                Over(Hit(e.GetPosition(this)) is { Block: { } b } on ? (on.Day, b.From) : null);
        }

        /// <summary>Brings an entry chosen with the keyboard into sight.</summary>
        private void Reveal(Segment s)
        {
            var room = Body / Scale;
            if (s.From < Top || s.From + Math.Min(s.Minutes, 20 / Scale) > Top + room)
                ScrollTo(s.From - room / 4);
        }

        /// <summary>The part of an entry that isn't scrolled away.</summary>
        private Rect Seen(Rect box)
        {
            var top = Math.Clamp(box.Y, Header, Header + Body);
            return new(box.X, top, box.Width, Math.Max(1, Math.Min(box.Bottom, Header + Body) - top));
        }

        private int MinuteAt(double y, bool snap = true)
        {
            var (from, to) = Hours();
            var minute = Top + (y - Header) / Scale;
            return Math.Clamp(snap ? (int)Math.Round(minute / Snap) * Snap : (int)minute, from, to);
        }

        /// <summary>Days without work take less room, unless a holiday needs it for its name.</summary>
        private bool Narrow(int day) => _dates.Count > 1 && !Tracker.Goals.IsWeekday(_dates[day]) && Tracker.Goals.HolidayOn(_dates[day]) is null;

        internal Rect Column(int day)
        {
            var units = Enumerable.Range(0, _dates.Count).Sum(i => Narrow(i) ? 0.6 : 1);
            var unit = Math.Max(0, Bounds.Width - Gutter) / units;
            var x = Gutter + Enumerable.Range(0, day).Sum(i => Narrow(i) ? 0.6 : 1) * unit;
            return new(x + 2, Header, Math.Max(0, unit * (Narrow(day) ? 0.6 : 1) - 5), Math.Max(0, Bounds.Height - Header - 8));
        }

        private Rect Box(int day, int from, int to)
        {
            var c = Column(day);
            return new(c.X, Y(from), c.Width, Math.Max(3, Y(to) - Y(from) - 1));
        }

        private int? DayAt(double x)
        {
            for (var i = 0; i < _dates.Count; i++)
                if (Column(i) is var c && x >= c.X - 2 && x < c.Right + 3)
                    return i;
            return null;
        }

        private IReadOnlyList<Segment> Segments(int day) => Tracker[_dates[day]].Segments(Tracker.NowOn(_dates[day]));

        private (int Day, Part Part, Segment? Block)? Hit(Point p)
        {
            if (p.Y < Header || DayAt(p.X) is not { } day)
                return null;
            foreach (var s in Segments(day))
            {
                var box = Box(day, s.From, s.To);
                if (p.Y < box.Y || p.Y > box.Bottom + 1)
                    continue;
                var edge = Math.Min(Edge, box.Height / 4);
                if (p.Y - box.Y <= edge)
                    return (day, Part.Top, s);
                return (day, !s.Running && box.Bottom - p.Y <= edge ? Part.Bottom : Part.Body, s);
            }
            return (day, Part.Free, null);
        }

        // Mouse

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var p = e.GetCurrentPoint(this);
            if (!p.Properties.IsLeftButtonPressed || Hit(p.Position) is not { } hit || Locked(_dates[hit.Day]))
                return;
            Focus();
            _chosen = hit.Block is { } b ? (hit.Day, b.From) : null;
            _drag = new(hit.Day, hit.Part, hit.Block, p.Position, MinuteAt(p.Position.Y), MinuteAt(p.Position.Y, false));
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var p = e.GetPosition(this);
            if (_drag is not { } drag)
            {
                var hit = Hit(p);
                Over(hit is { Block: { } b0 } on ? (on.Day, b0.From) : null);
                Cursor = new(hit switch
                {
                    null => StandardCursorType.Arrow,
                    { Day: var d } when Locked(_dates[d]) => StandardCursorType.Arrow,
                    { Part: Part.Top or Part.Bottom } => StandardCursorType.SizeNorthSouth,
                    { Part: Part.Body, Block: { Project: not Project.General, Running: false } } => StandardCursorType.SizeAll,
                    _ => StandardCursorType.Cross,
                });
                return;
            }
            if (!drag.Moving && Math.Abs(p.X - drag.At.X) + Math.Abs(p.Y - drag.At.Y) < 5)
                return;
            var end = Limit(drag.Day);
            var at = Math.Min(MinuteAt(p.Y), end);
            switch (drag)
            {
                case { Part: Part.Top, Block: { } b }:
                    drag = drag with { From = Math.Min(at, b.To - 1), To = b.To };
                    break;
                case { Part: Part.Bottom, Block: { } b }:
                    drag = drag with { From = b.From, To = Math.Max(at, b.From + 1) };
                    break;
                case { Part: Part.Body, Block: { Project: not Project.General } b }:
                    if (b.Running)
                        return; // it ends now, so only its start can change
                    var target = DayAt(p.X) is { } d && !Locked(_dates[d]) ? d : drag.Target;
                    var (first, last) = Hours();
                    var from = b.From + (int)Math.Round((MinuteAt(p.Y, false) - drag.Grab) / (double)Snap) * Snap;
                    from = Math.Max(first, Math.Min(from, Math.Min(last, Limit(target)) - b.Minutes));
                    drag = drag with { Target = target, From = from, To = from + b.Minutes };
                    break;
                default: // free spots and General time: a new entry
                    var start = Math.Min(drag.Minute, end);
                    drag = drag with { From = Math.Min(start, at), To = Math.Max(start, at) };
                    break;
            }
            _drag = drag with { Moving = true };
            InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            Over(null);
        }

        private void Over((int Day, int From)? block)
        {
            if (_over == block)
                return;
            _over = block;
            InvalidateVisual();
        }

        /// <summary>Days to come can only be changed in a scenario.</summary>
        private bool Locked(DateOnly date) => date > Tracker.Today && !Tracker.IsScenario;

        /// <summary>Nothing can be entered after now.</summary>
        private int Limit(int day) => _dates[day] == Tracker.Today && !Tracker.IsScenario ? Tracker.Now : Day.Length;

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_drag is not { } drag)
                return;
            _drag = null;
            e.Pointer.Capture(null);
            InvalidateVisual();
            var date = _dates[drag.Day];
            if (!drag.Moving)
            {
                if (drag.Block is { } clicked)
                    Edit?.Invoke(date, clicked, Seen(Box(drag.Day, clicked.From, clicked.To)));
                else
                {
                    // Close up, an hour would reach far out of sight
                    var to = Math.Min(Math.Min(drag.Minute, Limit(drag.Day)) + (Scale >= Zoom.Fine ? 10 : 60), Limit(drag.Day));
                    Add(drag.Day, Math.Min(drag.Minute, to), to);
                }
                return;
            }
            if (drag is { Part: Part.Top or Part.Bottom, Block: { } b })
                Report(Tracker.Resize(date, b, drag.From, drag.To));
            else if (drag is { Part: Part.Body, Block: { Project: not Project.General } moved })
            {
                if (drag.From != moved.From || drag.Target != drag.Day)
                    Report(Tracker.Move(date, moved, _dates[drag.Target], drag.From));
            }
            else
                Add(drag.Day, drag.From, drag.To);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            _drag = null;
            InvalidateVisual();
        }

        private void Add(int day, int from, int to)
        {
            if (to - from < 1)
                return;
            var project = Tracker.Find(_lastProject).Archived ? Project.General : _lastProject;
            if (Report(Tracker.Draw(_dates[day], project, from, to)))
                Edit?.Invoke(_dates[day], new(project, from, to, false), Seen(Box(day, from, to)));
        }

        /// <summary>Raised with the reason when a change isn't possible.</summary>
        public event Action<string>? Refused;

        private bool Report(string? problem)
        {
            if (problem is not null)
                Refused?.Invoke(problem);
            return problem is null;
        }

        /// <summary>The next entry that is drawn starts with the project chosen last.</summary>
        public void Remember(int project)
        {
            if (project != Project.Break)
                _lastProject = project;
        }

        // Keyboard

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var all = Enumerable.Range(0, _dates.Count).SelectMany(d => Segments(d).Select(s => (Day: d, Block: s))).ToList();
            var index = all.FindIndex(x => _chosen is { } c && x.Day == c.Day && x.Block.From == c.From);
            switch (e.Key)
            {
                case Key.Escape when _drag is not null:
                    _drag = null;
                    break;
                case Key.Down or Key.Up when all.Count > 0:
                    index = index < 0 ? 0 : Math.Clamp(index + (e.Key == Key.Down ? 1 : -1), 0, all.Count - 1);
                    _chosen = (all[index].Day, all[index].Block.From);
                    Reveal(all[index].Block);
                    break;
                case Key.Left or Key.Right when all.Count > 0:
                    var step = e.Key == Key.Right ? 1 : -1;
                    var day = (_chosen?.Day ?? 0) + step;
                    while (day >= 0 && day < _dates.Count && Segments(day).Count == 0)
                        day += step;
                    if (day < 0 || day >= _dates.Count)
                        return;
                    _chosen = (day, Segments(day)[0].From);
                    Reveal(Segments(day)[0]);
                    break;
                case Key.Enter when index >= 0:
                    var (at, b) = all[index];
                    Edit?.Invoke(_dates[at], b, Seen(Box(at, b.From, b.To)));
                    break;
                case Key.Delete when index >= 0 && Tracker.CanDelete(_dates[all[index].Day], all[index].Block):
                    Tracker.Delete(_dates[all[index].Day], all[index].Block);
                    break;
                default:
                    return;
            }
            e.Handled = true;
            InvalidateVisual();
        }

        // Drawing

        private static readonly int[] Steps = [5, 10, 15, 30, 60, 120];

        public override void Render(DrawingContext g)
        {
            g.FillRectangle(Brushes.Transparent, new(Bounds.Size)); // so free spots get the mouse
            if (Bounds.Width < Gutter + 40 || Bounds.Height < Header + 60)
                return;
            IBrush C(string name) => Look.Brush(this, name);
            var (first, last) = Hours();
            var whole = Whole;
            // The closer, the finer the times at the left
            var every = whole ? 120 : Steps.First(s => s * Scale >= 44 || s == Steps[^1]);

            for (var i = 0; i < _dates.Count; i++)
                DrawColumn(g, i, C);
            for (var m = first; m <= last; m += every)
            {
                if (Y(m) < Header - 1 || Y(m) > Header + Body + 1)
                    continue;
                var t = Write($"{m / 60}:{m % 60:00}", 12, C("Dim"));
                g.DrawText(t, new(Gutter - 8 - t.Width, Y(m) - t.Height / 2));
            }

            void DrawColumn(DrawingContext g, int i, Func<string, IBrush> C)
            {
                var (date, box) = (_dates[i], Column(i));
                var (today, future) = (date == Tracker.Today, Locked(date));
                g.DrawText(Write(date.In(box.Width < 150 ? "ddd d" : "dddd d"), 15, C(today ? "Hot" : "Ink"), FontWeight.Normal, box.Width), new(box.X + 2, 4));
                var worked = Tracker.Worked(date);
                var (style, half) = (DayStyle.Of(Tracker, date), Tracker.Goals.IsHalfHoliday(date));
                var mark = style ?? (Tracker.Goals.HolidayOn(date) is not null ? ("Holiday", DayStyle.HolidayIcon) : ((string, string)?)null);
                var below = Tracker.Goals.HolidayOn(date) is { } holiday ? (half ? "½ " : "") + holiday.Name + (Tracker.AbsenceOn(date) is { } h && half ? ", " + Words.DayOff(h) : "") : (Tracker.AbsenceOn(date) is { } off ? Words.DayOff(off) + (worked > 0 ? ", " + Duration(worked) : "") : worked > 0 ? Duration(worked) : "");
                var indent = mark is null ? 0 : 19;
                if (mark is { } sign)
                    DrawIcon(g, sign.Item2, new(box.X + 2, 26), 14, new Pen(C(sign.Item1), 1.8));
                g.DrawText(Write(below, 13, C(mark?.Item1 ?? "Dim"), FontWeight.Normal, box.Width - indent), new(box.X + 2 + indent, 25));

                using (g.PushOpacity(future ? 0.45 : 1))
                {
                    g.DrawRectangle(C(style is { } st ? st.Color + "Bg" : "Side"), null, new RoundedRect(box, 8));
                    if (style is not null)
                        DrawStripes(g, box, new Pen(C(style.Value.Color), 1));
                    // Without the whole day in sight, lines tell where you are
                    for (var m = first + every; !whole && m < last; m += every)
                        if (Y(m) > Header + 1 && Y(m) < Header + Body - 1)
                            g.FillRectangle(C("Line"), new(box.X, Y(m), box.Width, 1));
                }
                using var _ = whole ? default : g.PushClip(new RoundedRect(box.Inflate(new Thickness(2, 0)), 8));

                foreach (var s in Shown(i))
                {
                    var hidden = _drag is { Moving: true, Part: Part.Body, Block: { Project: not Project.General } m } && _drag.Day == i && m == s;
                    using (g.PushOpacity(hidden ? 0.35 : 1))
                        DrawBlock(g, Box(i, s.From, s.To), s, C, _drag is null && Pointed(i, s), PlanFrom(date), Segments(i).Where(o => o.Project != Project.Break).Max(o => o.To) == s.To);
                    if (IsFocused && _chosen is { } c && c.Day == i && c.From == s.From)
                        g.DrawRectangle(null, new Pen(Look.Sun, 3), new RoundedRect(Box(i, s.From, s.To).Inflate(1), 7));
                }

                foreach (var (from, to) in today ? Away : [])
                {
                    var gap = Box(i, from, to);
                    g.DrawRectangle(C("Bg"), new Pen(C("Hot"), 1.5, new DashStyle([3, 3], 0)), new RoundedRect(gap.Deflate(1), 6));
                    var text = Write(T("Away", "Weg"), 13, C("Hot"), FontWeight.Normal, gap.Width - 12);
                    if (gap.Height >= text.Height)
                        g.DrawText(text, new(gap.X + 8, TextTop(gap, text.Height, 5)));
                }

                if (today)
                {
                    var y = Y(Math.Clamp(Tracker.Now, first, last));
                    if (Tracker.Status is Status.Working or Status.OnBreak && Tracker.Feierabend > Tracker.Now)
                        DrawFeierabend(g, box, y, Y(Math.Min(last, Tracker.Feierabend)));
                }

                if (_drag is { Moving: true } drag && drag.Target == i && drag.To > drag.From)
                {
                    var ghost = Box(i, drag.From, drag.To);
                    var project = drag.Block is { Project: not Project.General } b && drag.Part != Part.Free ? b.Project : drag.Part is Part.Top or Part.Bottom ? Project.General : _lastProject;
                    var color = project is Project.Break or Project.General ? C("Dim") : Look.Paint(Tracker.Find(project).Color);
                    using (g.PushOpacity(.92))
                        g.DrawRectangle(C("Bg"), new Pen(color, 2), new RoundedRect(ghost, 6));
                    var label = Write($"{Clock(drag.From)}–{Clock(drag.To)}", 13, C("Ink"), FontWeight.Medium);
                    g.DrawText(label, new(ghost.X + 6, ghost.Height > 22 ? TextTop(ghost, label.Height, 3) : ghost.Y - label.Height - 2));
                }
            }
        }

        /// <summary>An icon from a 24 × 24 grid.</summary>
        private static void DrawIcon(DrawingContext g, string data, Point at, double size, Pen pen)
        {
            using var _ = g.PushTransform(Matrix.CreateScale(size / 24, size / 24) * Matrix.CreateTranslation(at.X, at.Y));
            g.DrawGeometry(null, new Pen(pen.Brush, pen.Thickness * 24 / size, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse(data));
        }

        /// <summary>Faint diagonal stripes, so a day off reads as taken out of the week.</summary>
        private static void DrawStripes(DrawingContext g, Rect box, Pen pen)
        {
            using var _ = g.PushClip(new RoundedRect(box, 8));
            using var __ = g.PushOpacity(.14);
            for (var x = box.X - box.Height; x < box.Right; x += 14)
                g.DrawLine(pen, new(x, box.Bottom), new(x + box.Height, box.Y));
        }

        /// <summary>The entry under the mouse or chosen with the keyboard. In a what-if several entries are drawn as one.</summary>
        private bool Pointed(int day, Segment s) => (_over is { } o && o.Day == day && o.From >= s.From && o.From < s.To) || (IsFocused && _chosen is { } c && c.Day == day && c.From >= s.From && c.From < s.To);

        /// <summary>A what-if is one block of clocked-in time, whatever the project.</summary>
        private IEnumerable<Segment> Shown(int day)
        {
            var merged = new List<Segment>();
            foreach (var s in Segments(day))
            {
                if (Tracker.IsScenario && s.Project != Project.Break && merged.Count > 0 && merged[^1] is { Project: not Project.Break } last && last.To == s.From)
                    merged[^1] = last with { To = s.To };
                else
                    merged.Add(s);
            }
            return merged;
        }

        /// <summary>In a what-if, everything from this minute on is still to come.</summary>
        private int PlanFrom(DateOnly date) => !Tracker.IsScenario || date < Tracker.Today ? int.MaxValue : date == Tracker.Today ? Tracker.Now : 0;

        /// <summary>A what-if draws all clocked-in time as one block: solid for what happened, dashed for what is planned, with the sun where Feierabend is.</summary>
        private void DrawScenarioBlock(DrawingContext g, Rect box, Segment s, Func<string, IBrush> C, bool pointed, int planFrom, bool last)
        {
            var split = Math.Clamp(planFrom, s.From, s.To);
            if (split > s.From)
                DrawPart(box.WithHeight(Y(split) - box.Y), s.From, split, false);
            if (s.To > split)
            {
                var part = new Rect(box.X, Y(split), box.Width, Y(s.To) - Y(split));
                DrawPart(split > s.From ? new(box.X, part.Y, box.Width, part.Height) : box, split, s.To, true);
                if (last && part.Height >= 24 && box.Width > 90)
                    using (g.PushClip(new Rect(box.X, part.Bottom - 15, box.Width - 4, 15)))
                        g.DrawEllipse(Look.Sun, null, new Point(box.Right - 22, part.Bottom - 1), 14, 14);
            }

            void DrawPart(Rect r, int from, int to, bool plan)
            {
                var round = new RoundedRect(r, Math.Min(8, r.Height / 3));
                g.DrawRectangle(C(plan ? "Planned" : "Clocked"), plan ? new Pen(C("Clocked"), 1.5, new DashStyle([3, 3], 0)) : null, round);
                var text = Write($"{Clock(from)}–{Clock(to % Day.Length)}", 13, plan ? C("Ink") : Look.White, FontWeight.Normal, r.Width - 12);
                if (pointed && r.Height >= text.Height + 4)
                    g.DrawText(text, new(r.X + 6, TextTop(r, text.Height, 4)));
            }
        }

        /// <summary>Only the name, so a full week stays calm. The times appear when you point at the block.</summary>
        private void DrawBlock(DrawingContext g, Rect box, Segment s, Func<string, IBrush> C, bool pointed, int planFrom = int.MaxValue, bool last = false)
        {
            if (Tracker.IsScenario && s.Project != Project.Break)
            {
                DrawScenarioBlock(g, box, s, C, pointed, planFrom, last);
                return;
            }
            var round = new RoundedRect(box, Math.Min(8, box.Height / 3));
            var pause = s.Project == Project.Break;
            var project = pause ? null : Tracker.Find(s.Project);
            var plain = project is null || !ProjectLook.Colored(project);
            var ink = plain ? C("Ink") : ProjectLook.On(project!.Color);
            if (!pause)
                g.DrawRectangle(plain ? C("Filled") : Look.Paint(project!.Color), null, round);
            else if (pointed || s.Running)
                g.DrawRectangle(C("Bg"), new Pen(C("Line")), round);
            else
                return; // a break is a gap

            var times = $"{Clock(s.From)}–{(s.Running ? T("now", "jetzt") : Clock(s.To))}";
            var name = Write(project?.Name ?? T("Break", "Pause"), 13, ink, FontWeight.Normal, box.Width - 12);
            var two = box.Height >= name.Height * 2 + 8;
            if (pointed && !two)
                name = Write(times, 13, ink, FontWeight.Normal, box.Width - 12);
            if (box.Height < name.Height)
            {
                if (!pointed)
                    return;
                // Too low for a text, so it goes above
                name = Write(times, 13, C("Ink"));
                var above = box.Y - name.Height - 6;
                var tag = new Rect(box.X, above < Header && !Whole ? box.Bottom + 2 : above, name.Width + 12, name.Height + 4);
                g.DrawRectangle(C("Bg"), new Pen(C("Line")), new RoundedRect(tag, 5));
                g.DrawText(name, new(tag.X + 6, tag.Y + 2));
                return;
            }
            var top = TextTop(box, name.Height * (pointed && two ? 2 : 1), 4);
            var iconAt = new Rect(box.X + 7, top + (name.Height - 14) / 2, 14, 14);
            var shift = project is not null && box.Width >= 60 && (!pointed || two) && ProjectLook.Draw(g, Tracker, project, iconAt, ink) ? 19 : 0;
            name.MaxTextWidth = Math.Max(1, name.MaxTextWidth - shift);
            g.DrawText(name, new(box.X + 8 + shift, top));
            if (pointed && two)
                g.DrawText(Write(times, 13, ink, FontWeight.Normal, box.Width - 12), new(box.X + 8, top + name.Height));
        }

        /// <summary>At the top of a block, or in the middle of a low one. The text of a block that starts further up stays in sight.</summary>
        private static double TextTop(Rect box, double height, double space) =>
            box.Height < height + 2 * space ? box.Y + (box.Height - height) / 2 : Math.Min(Math.Max(box.Y, Header) + space, box.Bottom - height - space);

        /// <summary>The rest of the day until Feierabend, with the sun going down on it.</summary>
        private static void DrawFeierabend(DrawingContext g, Rect column, double from, double to)
        {
            if (to - from < 4)
                return;
            g.DrawRectangle(null, new Pen(Look.Sun, 1.5, new DashStyle([3, 3], 0)), new RoundedRect(new(column.X + 1, from, column.Width - 2, to - from), 6));
            if (to - from < 24)
                return;
            if (column.Width < 90)
                return;
            using (g.PushClip(new Rect(column.X, to - 16, column.Width - 4, 15)))
                g.DrawEllipse(Look.Sun, null, new Point(column.Right - 26, to - 1), 14, 14);
        }

        private static FormattedText Write(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal, double width = double.PositiveInfinity) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Look.Text, FontStyle.Normal, weight), size, brush)
            {
                MaxTextWidth = Math.Max(1, double.IsInfinity(width) ? 10_000 : width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
            };
    }
}
