using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// Days next to each other, drawn like a calendar. Drag on a free spot or on General time to add an entry, drag a
/// block to move it, drag its edge to change its length, click it to edit it.
/// Keyboard: arrow keys choose a block, Enter edits it.
/// </summary>
internal sealed class Calendar : Panel
{
    private readonly Face _face;
    private readonly Border _anchor = new() { IsHitTestVisible = false };

    public Calendar(Tracker tracker, IReadOnlyList<DateOnly> dates)
    {
        _face = new(tracker, dates) { Name = "Calendar" };
        _face.Edit += OpenEditor;
        Children.Add(_face);
        Children.Add(new Canvas { Children = { _anchor }, IsHitTestVisible = false });
    }

    internal Face View => _face;

    public void Refresh() => _face.Refresh();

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
        private const double Header = 52, Gutter = 46, Edge = 6;
        private readonly IReadOnlyList<DateOnly> _dates;
        private int Snap => Tracker.Preferences.Step;
        private Drag? _drag;
        private (int Day, int From)? _chosen;
        private int _lastProject;

        public Tracker Tracker { get; }
        public IReadOnlyList<DateOnly> Dates => _dates;
        public bool Dragging => _drag is not null;
        public event Action<DateOnly, Segment, Rect>? Edit;

        private enum Part { Free, Body, Top, Bottom }
        private sealed record Drag(int Day, Part Part, Segment? Block, Point At, int Minute)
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

        public Face(Tracker tracker, IReadOnlyList<DateOnly> dates)
        {
            (Tracker, _dates) = (tracker, dates);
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
            var (from, to) = Hours();
            return Header + (minute - from) * (Bounds.Height - Header - 8) / (to - from);
        }

        private int MinuteAt(double y, bool snap = true)
        {
            var (from, to) = Hours();
            var minute = from + (y - Header) * (to - from) / (Bounds.Height - Header - 8);
            return Math.Clamp(snap ? (int)Math.Round(minute / Snap) * Snap : (int)minute, from, to);
        }

        private bool Narrow(int day) => _dates.Count > 1 && !Tracker.Goals.IsWeekday(_dates[day]);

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
            _drag = new(hit.Day, hit.Part, hit.Block, p.Position, MinuteAt(p.Position.Y));
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var p = e.GetPosition(this);
            if (_drag is not { } drag)
            {
                Cursor = new(Hit(p) switch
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
                    var from = b.From + (int)Math.Round((MinuteAt(p.Y, false) - MinuteAt(drag.At.Y, false)) / (double)Snap) * Snap;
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
                    Edit?.Invoke(date, clicked, Box(drag.Day, clicked.From, clicked.To));
                else
                {
                    var to = Math.Min(Math.Min(drag.Minute, Limit(drag.Day)) + 60, Limit(drag.Day));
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
                Edit?.Invoke(_dates[day], new(project, from, to, false), Box(day, from, to));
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
                    break;
                case Key.Left or Key.Right when all.Count > 0:
                    var step = e.Key == Key.Right ? 1 : -1;
                    var day = (_chosen?.Day ?? 0) + step;
                    while (day >= 0 && day < _dates.Count && Segments(day).Count == 0)
                        day += step;
                    if (day < 0 || day >= _dates.Count)
                        return;
                    _chosen = (day, Segments(day)[0].From);
                    break;
                case Key.Enter when index >= 0:
                    var (at, b) = all[index];
                    Edit?.Invoke(_dates[at], b, Box(at, b.From, b.To));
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

        public override void Render(DrawingContext g)
        {
            g.FillRectangle(Brushes.Transparent, new(Bounds.Size)); // so free spots get the mouse
            if (Bounds.Width < Gutter + 40 || Bounds.Height < Header + 60)
                return;
            IBrush C(string name) => Look.Brush(this, name);
            var (first, last) = Hours();
            var line = new Pen(C("Line"));
            var every = Y(first + 60) - Y(first) < 18 ? 2 : 1;

            for (var i = 0; i < _dates.Count; i++)
                DrawColumn(g, i, C);
            for (var m = first; m <= last; m += 60)
            {
                if ((m - first) / 60 % every == 0)
                {
                    var t = Write($"{m / 60}:00", 12, C("Dim"));
                    g.DrawText(t, new(Gutter - 8 - t.Width, Y(m) - t.Height / 2));
                }
            }

            void DrawColumn(DrawingContext g, int i, Func<string, IBrush> C)
            {
                var (date, box) = (_dates[i], Column(i));
                var (today, future) = (date == Tracker.Today, Locked(date));
                var goal = Tracker.OwnOn(date);
                var title = Write(date.In(box.Width < 150 ? "ddd d" : "dddd d"), 15, C(today ? "Hot" : "Ink"), FontWeight.Bold, box.Width - (goal > 0 && box.Width > 95 ? 34 : 0));
                g.DrawText(title, new(box.X + 2, 4));
                var worked = Tracker.Worked(date);
                var (style, half) = (DayStyle.Of(Tracker, date), Tracker.Goals.IsHalfHoliday(date));
                var mark = style ?? (Tracker.Goals.HolidayOn(date) is not null ? ("Holiday", DayStyle.HolidayIcon) : ((string, string)?)null);
                var below = Tracker.Goals.HolidayOn(date) is { } holiday ? (half ? "½ " : "") + holiday.Name + (Tracker.AbsenceOn(date) is { } h && half ? ", " + Words.DayOff(h) : "") : (Tracker.AbsenceOn(date) is { } off ? Words.DayOff(off) + (worked > 0 ? ", " + Duration(worked) : "") : worked > 0 || (goal > 0 && date <= Tracker.Today) ? $"{Duration(worked)}{(goal > 0 ? T(" of ", " von ") + Duration(goal) : "")}" : goal > 0 ? T($"goal {Duration(goal)}", $"Ziel {Duration(goal)}") : "");
                var indent = mark is null ? 0 : 19;
                if (mark is { } sign)
                    DrawIcon(g, sign.Item2, new(box.X + 2, 26), 14, new Pen(C(sign.Item1), 1.8));
                g.DrawText(Write(below, 13, C(mark?.Item1 ?? "Dim"), mark is null ? FontWeight.Normal : FontWeight.SemiBold, box.Width - indent), new(box.X + 2 + indent, 25));
                if (goal > 0 && box.Width > 95)
                    DrawSun(g, new(box.Right - 18, 22), Math.Min(1, worked / (double)goal), C);

                using (g.PushOpacity(future ? 0.45 : 1))
                {
                    g.DrawRectangle(C(style is { } st ? st.Color + "Bg" : "Side"), null, new RoundedRect(box, 8));
                    if (style is not null)
                        DrawStripes(g, box, new Pen(C(style.Value.Color), 1));
                    for (var m = first + 60; m < last; m += 60)
                        g.DrawLine(line, new(box.X, Math.Floor(Y(m)) + .5), new(box.Right, Math.Floor(Y(m)) + .5));
                }

                foreach (var s in Shown(i))
                {
                    var hidden = _drag is { Moving: true, Part: Part.Body, Block: { Project: not Project.General } m } && _drag.Day == i && m == s;
                    using (g.PushOpacity(hidden ? 0.35 : 1))
                        DrawBlock(g, Box(i, s.From, s.To), s, C, PlanFrom(date), Segments(i).Where(o => o.Project != Project.Break).Max(o => o.To) == s.To);
                    if (IsFocused && _chosen is { } c && c.Day == i && c.From == s.From)
                        g.DrawRectangle(null, new Pen(Look.Sun, 3), new RoundedRect(Box(i, s.From, s.To).Inflate(1), 7));
                }

                if (today)
                {
                    var y = Y(Math.Clamp(Tracker.Now, first, last));
                    if (Tracker.Status is Status.Working or Status.OnBreak && Tracker.Feierabend > Tracker.Now)
                        DrawFeierabend(g, box, y, Y(Math.Min(last, Tracker.Feierabend)), Clock(Tracker.Feierabend % Day.Length), C);
                    if (Tracker.Now >= first && Tracker.Now <= last)
                        g.FillRectangle(C("Ink"), new(box.X, y - 1, box.Width, 2));
                }

                if (_drag is { Moving: true } drag && drag.Target == i && drag.To > drag.From)
                {
                    var ghost = Box(i, drag.From, drag.To);
                    var project = drag.Block is { Project: not Project.General } b && drag.Part != Part.Free ? b.Project : drag.Part is Part.Top or Part.Bottom ? Project.General : _lastProject;
                    var color = project is Project.Break or Project.General ? C("Dim") : Look.Paint(Tracker.Find(project).Color);
                    using (g.PushOpacity(.92))
                        g.DrawRectangle(C("Bg"), new Pen(color, 2), new RoundedRect(ghost, 6));
                    var label = Write($"{Clock(drag.From)}–{Clock(drag.To)}", 13, C("Ink"), FontWeight.Bold);
                    g.DrawText(label, new(ghost.X + 6, ghost.Height > 22 ? ghost.Y + 3 : ghost.Y - label.Height - 2));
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
        private void DrawScenarioBlock(DrawingContext g, Rect box, Segment s, Func<string, IBrush> C, int planFrom, bool last)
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
                g.DrawRectangle(C(plan ? "Planned" : "Clocked"), plan ? new Pen(C("Clocked"), 2, new DashStyle([4, 3], 0)) : null, round);
                var text = Write($"{Clock(from)}–{Clock(to % Day.Length)}", 13, plan ? C("Ink") : Look.White, FontWeight.SemiBold, r.Width - 12);
                if (r.Height >= text.Height + 4)
                    g.DrawText(text, new(r.X + 6, r.Height < text.Height + 8 ? r.Y + (r.Height - text.Height) / 2 : r.Y + 4));
            }
        }

        private void DrawBlock(DrawingContext g, Rect box, Segment s, Func<string, IBrush> C, int planFrom = int.MaxValue, bool last = false)
        {
            if (Tracker.IsScenario && s.Project != Project.Break)
            {
                DrawScenarioBlock(g, box, s, C, planFrom, last);
                return;
            }
            var round = new RoundedRect(box, Math.Min(8, box.Height / 3));
            var ink = s.Project is Project.Break or Project.General ? C("Ink") : Look.White;
            if (s.Project == Project.Break)
            {
                g.DrawRectangle(C("Bg"), new Pen(C("Line")), round);
                using var clip = g.PushClip(round);
                var stripe = new Pen(C("Line"), 3);
                for (var x = box.X - box.Height; x < box.Right; x += 9)
                    g.DrawLine(stripe, new(x, box.Bottom), new(x + box.Height, box.Y));
            }
            else
                g.DrawRectangle(s.Project == Project.General ? C("Filled") : Look.Paint(Tracker.Find(s.Project).Color), null, round);

            var name = Write(s.Project == Project.Break ? T("Break", "Pause") : Tracker.Find(s.Project).Name, 13, ink, FontWeight.SemiBold, box.Width - 12);
            if (box.Height < name.Height)
                return;
            var top = box.Height < name.Height + 8 ? box.Y + (box.Height - name.Height) / 2 : box.Y + 4;
            if (s.Project == Project.Break)
                g.DrawRectangle(C("Bg"), null, new RoundedRect(new(box.X + 3, top, name.Width + 6, name.Height), 3));
            g.DrawText(name, new(box.X + 6, top));
            if (box.Height >= name.Height * 2 + 8 && box.Width > 90)
                g.DrawText(Write($"{Clock(s.From)}–{(s.Running ? T("now", "jetzt") : Clock(s.To))}", 13, ink, FontWeight.Normal, box.Width - 12), new(box.X + 6, top + name.Height));
        }

        /// <summary>Half a sun that fills up until the goal of the day is reached.</summary>
        private static void DrawSun(DrawingContext g, Point at, double part, Func<string, IBrush> C)
        {
            using (g.PushClip(new Rect(at.X - 13, at.Y - 13, 26, 13)))
                g.DrawEllipse(C("Line"), null, at, 13, 13);
            using (g.PushClip(new Rect(at.X - 13, at.Y - 13 * part, 26, 13 * part)))
                g.DrawEllipse(Look.Sun, null, at, 13, 13);
        }

        /// <summary>The rest of the day until Feierabend, with the sun going down on it.</summary>
        private static void DrawFeierabend(DrawingContext g, Rect column, double from, double to, string time, Func<string, IBrush> C)
        {
            if (to - from < 4)
                return;
            g.DrawRectangle(null, new Pen(Look.Sun, 2, new DashStyle([3, 2], 0)), new RoundedRect(new(column.X + 1, from, column.Width - 2, to - from), 6));
            if (to - from < 24)
                return;
            g.DrawText(Write(time, 14, C("Ink"), FontWeight.Bold), new(column.X + 8, to - 22));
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
