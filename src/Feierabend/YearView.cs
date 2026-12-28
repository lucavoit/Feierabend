using System.Globalization;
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

/// <summary>A whole year as small numbered days, to plan days off. The list next to it has the breaks that a holiday makes longer.</summary>
internal sealed class YearView : UserControl
{
    private const string Umbrella = "M4 11a8 8 0 0 1 16 0Z M12 11v7a2.5 2.5 0 0 0 5 0 M12 3v1";
    private static bool _weeks; // stays while a break is planned, which builds the page anew
    private readonly Tracker _tracker;
    private readonly UniformGrid _months = new() { Name = "Year", Columns = 4, ColumnSpacing = 30, RowSpacing = 20, Background = Brushes.Transparent };
    private DateOnly? _from;
    private DateOnly _to;

    /// <summary>The page isn't built anew under the mouse.</summary>
    internal static bool Dragging { get; private set; }

    public YearView(Tracker tracker, int year, Action<int> show, Action<DateOnly> openMonth, Control views)
    {
        _tracker = tracker;
        var today = tracker.Today;
        var title = Look.Heading($"{year}", 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var nav = Look.Side(title, Look.Arrow("PreviousYear", "‹", () => show(year - 1)).Say(T("Previous year", "Voriges Jahr")), Look.Arrow("NextYear", "›", () => show(year + 1)).Say(T("Next year", "Nächstes Jahr")));
        if (year != today.Year)
            nav.Children.Add(Look.Button("ThisYear", T("This year", "Dieses Jahr"), () => show(today.Year)));
        Grid.SetColumn(views, 1);
        var top = new Grid { ColumnDefinitions = new("*,Auto"), Children = { nav, views } };

        var away = Away(tracker, year);
        for (var month = new DateOnly(year, 1, 1); month.Year == year; month = month.AddMonths(1))
        {
            var first = month;
            var name = Look.Quiet($"OpenMonth_{month.Month}", month.In("MMMM"), () => openMonth(first), "Ink");
            (name.HorizontalAlignment, name.Margin, name.MinHeight) = (HorizontalAlignment.Left, new(-name.Padding.Left, 0, 0, 0), 30);
            var planned = Look.Label(Planned(month, away) ?? "", 13, color: "Vacation");
            planned.HorizontalAlignment = HorizontalAlignment.Right;
            _months.Children.Add(Look.Stack(2, new Panel { Children = { name, planned } }, new MonthDots(tracker, month, away)));
        }
        _months.PointerPressed += Press;
        _months.PointerMoved += Move;
        _months.PointerReleased += (_, e) => Release(e.Pointer);
        _months.PointerCaptureLost += (_, _) => Cancel();
        DetachedFromVisualTree += (_, _) => Cancel();

        var aside = Look.Stack(12, year < today.Year ? Looking(year) : Planning(year, show));
        Grid.SetColumn(aside, 1);
        var columns = new Grid { ColumnDefinitions = new("*,252"), ColumnSpacing = 26, Children = { _months, aside } };
        columns.SizeChanged += (_, e) => _months.Columns = e.NewSize.Width switch { < 746 => 2, < 912 => 3, _ => 4 }; // two digits need the room
        var page = Look.Stack(20, top, columns);
        page.Margin = new(28, 20, 28, 24);
        Content = page;
    }

    private IEnumerable<MonthDots> Dots => _months.Children.OfType<StackPanel>().Select(s => s.Children[1]).OfType<MonthDots>();

    /// <summary>Everything that belongs to a time away: days off, with the weekends and holidays next to them.</summary>
    private static HashSet<DateOnly> Away(Tracker t, int year)
    {
        var away = new HashSet<DateOnly>();
        foreach (var (date, _) in t.Absences.Where(a => Math.Abs(a.Key.Year - year) <= 1 && a.Value is { Kind: not AbsenceKind.Sick, Half: false } && t.Goals.IsWorkday(a.Key)))
            foreach (var step in new[] { -1, 1 })
                for (var (d, i) = (date, 0); i < 60 && (d == date || !t.Goals.IsWorkday(d)); d = d.AddDays(step), i++)
                    away.Add(d);
        return away;
    }

    /// <summary>When the vacation of a month is, in a few words: "9 to 20" or "2 breaks".</summary>
    private string? Planned(DateOnly month, HashSet<DateOnly> away)
    {
        var breaks = new List<(int From, int To)>();
        for (var d = month; d.Month == month.Month; d = d.AddDays(1))
        {
            if (_tracker.AbsenceOn(d) is not { Kind: AbsenceKind.Vacation, Half: false } || !_tracker.Goals.IsWorkday(d))
                continue;
            if (breaks.Count > 0 && Enumerable.Range(breaks[^1].To, d.Day - breaks[^1].To).All(i => away.Contains(month.AddDays(i - 1))))
                breaks[^1] = (breaks[^1].From, d.Day);
            else
                breaks.Add((d.Day, d.Day));
        }
        return breaks switch
        {
            [] => null,
            [var (a, b)] => a == b ? T($"{a}", $"{a}.") : T($"{a} to {b}", $"{a}. bis {b}."),
            _ => T($"{breaks.Count} breaks", $"{breaks.Count} Auszeiten"),
        };
    }

    // Next to a year to plan

    private IEnumerable<Control> Planning(int year, Action<int> show)
    {
        var vacation = _tracker.VacationIn(_tracker.VacationYear(new(year, 12, 31)));
        var left = Look.Heading(Words.Days(vacation.Available), 24, vacation.Available < 0 ? "Hot" : "Ink");
        left.Name = "YearVacation";
        yield return Look.Stack(12, Row(Tile(Umbrella, "#35A57F"), Look.Stack(0, left, Look.Label(T("left to plan", "noch zu verplanen"), 14, color: "Dim"))), VacationDots.Fits(vacation) ? new VacationDots(vacation) : VacationBar.Of(vacation));

        var heading = Look.Label(T("Good breaks", "Gute Auszeiten"));
        heading.Margin = new(0, 12, 0, 0);
        yield return heading;
        yield return Look.Choice(("BreaksShort", T("Weekends", "Wochenenden"), !_weeks, () => { _weeks = false; show(year); }), ("BreaksLong", T("Whole weeks", "Ganze Wochen"), _weeks, () => { _weeks = true; show(year); }));
        var found = Breaks.Find(_tracker, year, _weeks);
        var fit = found.Where(b => b.Cost <= _tracker.VacationIn(_tracker.VacationYear(b.Take[0])).Available).ToList();
        yield return Look.Stack(2, fit.Select(Suggestion));
        if (fit.Count > 0)
            yield break;
        yield return Look.Label(found.Count > 0 ? T("You don’t have enough vacation days left for one.", "Dafür reichen deine Urlaubstage nicht mehr.") : T($"There are no more in {year}.", $"{year} gibt es keine mehr."), 14, color: "Dim");
        if (found.Count == 0)
            yield return Look.Button("LookAhead", T($"Look at {year + 1}", $"{year + 1} ansehen"), () => show(year + 1));
    }

    private Button Suggestion(FreeTime free)
    {
        var (icon, color) = Season(free.Reason);
        var pips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new(0, 4, 0, 0) };
        for (var d = free.From; d <= free.To; d = d.AddDays(1))
            pips.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new(4) }.Paint(Border.BackgroundProperty, free.Take.Contains(d) ? "Vacation" : _tracker.Goals.HolidayOn(d) is not null ? "HolidayDot" : "Filled"));
        var (span, says) = (Words.Span(free.From, free.To), T($"{free.Days} days off, {Words.Number(free.Cost)} vacation", $"{free.Days} Tage frei, {Words.Number(free.Cost)} Urlaub"));
        var texts = Look.Stack(0, Look.Label(span), Look.Label(says, 13, color: "Dim"), pips);
        var button = Look.Row($"Break_{free.From:MMdd}", Row(Tile(icon, color), texts), () => _tracker.SetAbsence(free.Take, new Absence(AbsenceKind.Vacation, false))).Say($"{span}, {says}");
        (button.Padding, button.Margin, button.CornerRadius) = (new(8, 7), new(-8, 0), new(12));
        void Show(bool on)
        {
            foreach (var dots in Dots)
                dots.Point(on ? free : null, color);
        }
        button.PointerEntered += (_, _) => Show(true);
        button.PointerExited += (_, _) => Show(false);
        button.GotFocus += (_, _) => Show(true);
        button.LostFocus += (_, _) => Show(false);
        return button;
    }

    /// <summary>An icon and a colour for the time of the year, so the breaks are easy to tell apart.</summary>
    private static (string Icon, string Color) Season(Holiday holiday) => holiday.Id switch
    {
        "easter-monday" or "good-friday" => ("M12 3c3.5 0 6.5 5.5 6.5 10a6.5 6.5 0 0 1-13 0C5.5 8.5 8.5 3 12 3Z M5.8 11l2.6 2 2.4-2 2.4 2 2.4-2 2.6 2", "#C9568C"),
        "whit-monday" => ("M12 10.5a2 2 0 1 0 0 4a2 2 0 0 0 0-4Z M12 10.5a3 3 0 1 1 0-6a3 3 0 0 1 0 6Z M14 12.5a3 3 0 1 1 6 0a3 3 0 0 1-6 0Z M12 14.5a3 3 0 1 1 0 6a3 3 0 0 1 0-6Z M10 12.5a3 3 0 1 1-6 0a3 3 0 0 1 6 0Z", "#8A5CC2"),
        "corpus-christi" => Sunny,
        _ => holiday.In(2027).Month switch
        {
            1 or 2 => ("M12 3v18 M4.2 7.5l15.6 9 M19.8 7.5l-15.6 9 M9.5 4.5L12 7l2.5-2.5 M9.5 19.5L12 17l2.5 2.5", "#3B7DC4"),
            3 or 4 or 5 => ("M12 21v-9 M12 12c0-4 2.5-7 7-7c0 4.500-2.500 7-7 7Z M12 16c0-3.500-2.500-5.500-6.500-5.500C5.500 14 8 16 12 16Z", "#3F9A4D"),
            6 or 7 or 8 => Sunny,
            12 => ("M12 3L7 9h2.500L5.500 14H9l-4 4.500h14L15 14h3.500l-4-5H17Z M12 18.500V21", "#2F8F7A"),
            _ => ("M5 20L13 11 M6.500 18C3 11 8 4 19 4c1 10-5 16-12.500 14Z", "#CF5A2A"),
        },
    };
    private static readonly (string, string) Sunny = (DayStyle.VacationIcon, "#E08A1E");

    // Next to a year that is over

    private IEnumerable<Control> Looking(int year)
    {
        var start = _tracker.StartingPoint.Date;
        var days = Enumerable.Range(0, 366).Select(new DateOnly(year, 1, 1).AddDays).Where(d => d.Year == year && d >= start).ToList();
        var worked = days.Sum(_tracker.Worked);
        var more = worked - days.Sum(_tracker.ContractOn);
        decimal Off(AbsenceKind kind) => days.Where(d => _tracker.AbsenceOn(d)?.Kind == kind && _tracker.Goals.IsWorkday(d)).Sum(d => _tracker.DaysOf(d, _tracker.AbsenceOn(d)!.Value));
        if (worked == 0)
            return [Look.Label(T("No work here yet", "Hier gibt es noch keine Arbeit"), color: "Dim")];
        return
        [
            Fact(T("Worked", "Gearbeitet"), $"{worked / 60} h", T($"{Signed(more)} to the standard hours", $"{Signed(more)} zur Sollzeit")),
            Fact(T("Vacation", "Urlaub"), Words.Days(Off(AbsenceKind.Vacation)), null),
            Fact(T("Sick", "Krank"), Words.Days(Off(AbsenceKind.Sick)), null),
            Look.Label(T("A bigger dot is a longer day.", "Ein größerer Punkt ist ein längerer Tag."), 14, color: "Dim"),
        ];

        static StackPanel Fact(string caption, string value, string? note) => Look.Stack(0, new[] { Look.Label(caption, 14, color: "Dim"), Look.Heading(value, 24) }.Concat(note is null ? [] : [Look.Label(note, 14, color: "Dim")]));
    }

    private static Grid Row(Control icon, Control texts)
    {
        Grid.SetColumn(texts, 1);
        return new() { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Children = { icon, texts } };
    }

    private static Border Tile(string icon, string color) => new()
    {
        Width = 42, Height = 42, CornerRadius = new(13), VerticalAlignment = VerticalAlignment.Top, Background = Look.Tint(color, .17), Child = DayStyle.Mark(icon, Look.Paint(color), 24),
    };

    // Dragging across days takes them off, and across days that are all vacation gives them back. Days gone by and other
    // days off stay as they are; the month view is there for them.

    private DateOnly? At(PointerEventArgs e) => Dots.Select(m => m.DateAt(e.GetPosition(m))).FirstOrDefault(d => d is not null);

    private List<DateOnly> Chosen()
    {
        if (_from is not { } from)
            return [];
        var (a, b) = from < _to ? (from, _to) : (_to, from);
        return [.. Enumerable.Range(0, b.DayNumber - a.DayNumber + 1).Select(a.AddDays).Where(d => d >= _tracker.Today && _tracker.Worked(d) == 0 && _tracker.Goals.IsWorkday(d) && _tracker.AbsenceOn(d) is null or { Kind: AbsenceKind.Vacation })];
    }

    private void Mark()
    {
        var chosen = Chosen().ToHashSet();
        foreach (var dots in Dots)
            dots.Choose(chosen);
    }

    private void Press(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_months).Properties.IsLeftButtonPressed || At(e) is not { } date)
            return;
        (_from, _to, Dragging) = (date, date, true);
        e.Pointer.Capture(_months);
        Mark();
    }

    private void Move(object? sender, PointerEventArgs e)
    {
        var at = At(e);
        ToolTip.SetTip(_months, at is { } day && _from is null ? Says(day) : null);
        if (_from is null || at is not { } date || date == _to)
            return;
        _to = date;
        Mark();
    }

    private void Release(IPointer pointer)
    {
        var days = Chosen(); // before the capture ends, which cancels
        Cancel();
        pointer.Capture(null);
        if (days.Count > 0)
            _tracker.SetAbsence(days, days.All(d => _tracker.AbsenceOn(d) is not null) ? null : new Absence(AbsenceKind.Vacation, false));
    }

    private void Cancel()
    {
        if (_from is null)
            return;
        (_from, Dragging) = (null, false);
        Mark();
    }

    private string Says(DateOnly date) => string.Join(", ", new[] { date.In("dddd, d MMMM"), _tracker.Goals.HolidayOn(date)?.Name, _tracker.AbsenceOn(date) is { } off ? Words.DayOff(off) : null, _tracker.Worked(date) is > 0 and var worked ? Duration(worked) : null }.Where(t => t is not null));
}

/// <summary>One month as dots with their number: a row for each week from Monday on, and colour only where something is.</summary>
internal sealed class MonthDots : Control
{
    private const double Row = 24, Head = 18, Size = 18;
    private readonly Tracker _tracker;
    private readonly DateOnly _month;
    private readonly HashSet<DateOnly> _away;
    private readonly int _blanks, _days;
    private IReadOnlySet<DateOnly> _chosen = new HashSet<DateOnly>();
    private FreeTime? _pointed;
    private string _color = "";

    public MonthDots(Tracker tracker, DateOnly month, HashSet<DateOnly> away)
    {
        (_tracker, _month, _away) = (tracker, month, away);
        (_blanks, _days) = (((int)month.DayOfWeek + 6) % 7, DateTime.DaysInMonth(month.Year, month.Month));
        (Name, Height) = ($"Dots_{month.Month}", Head + 6 * Row);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>Lights up a break while the mouse is on it in the list.</summary>
    public void Point(FreeTime? free, string color)
    {
        (_pointed, _color) = (free, color);
        InvalidateVisual();
    }

    public void Choose(IReadOnlySet<DateOnly> days)
    {
        _chosen = days;
        InvalidateVisual();
    }

    private double Column => Bounds.Width / 7;

    public DateOnly? DateAt(Point at)
    {
        if (at.X < 0 || at.Y < Head || at.X >= Bounds.Width || at.Y >= Bounds.Height)
            return null;
        var day = (int)((at.Y - Head) / Row) * 7 + (int)(at.X / Column) - _blanks;
        return day >= 0 && day < _days ? _month.AddDays(day) : null;
    }

    internal Point Center(DateOnly date) => (date.Day - 1 + _blanks) is var i ? new((i % 7 + .5) * Column, Head + (i / 7 + .5) * Row) : default;

    private static readonly DateOnly Monday = new(2027, 1, 4);

    private static FormattedText Write(string text, IBrush brush) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Look.Text), 11, brush);

    public override void Render(DrawingContext g)
    {
        IBrush C(string name) => Look.Brush(this, name);
        var days = Enumerable.Range(0, _days).Select(_month.AddDays).ToList();
        Bands(_away.Contains, C("VacationBg"));
        if (_pointed is { } pointed)
            Bands(d => d >= pointed.From && d <= pointed.To, Look.Tint(_color, .28));

        for (var i = 0; i < 7; i++)
        {
            var letter = Write(Monday.AddDays(i).In("ddd")[..1], C("Dim"));
            g.DrawText(letter, new((i + .5) * Column - letter.Width / 2, 0));
        }

        foreach (var date in days)
        {
            var (at, goals) = (Center(date), _tracker.Goals);
            var (work, off, holiday, worked) = (goals.IsWorkday(date), _tracker.AbsenceOn(date), goals.HolidayOn(date) is not null, _tracker.Worked(date));
            if (_chosen.Contains(date))
                Dot(C("Hot"), Size);
            else if (_pointed?.Take.Contains(date) == true)
            {
                g.DrawEllipse(C("Bg"), new Pen(C("Vacation"), 2), at, Size / 2 - 1, Size / 2 - 1);
                Number(C("Ink"));
            }
            else if (work && off is { Half: false } whole)
                Dot(C(DayStyle.Color(whole.Kind)), Size);
            else if (worked > 0)
                Dot(C("Clocked"), Math.Clamp(17 + (worked - goals.ContractOn(date)) / 28.0, 14, 19.5));
            else if (holiday && !goals.IsHalfHoliday(date) || holiday && !work)
                Dot(C("HolidayDot"), Size);
            else if (work)
                Dot(C("Side"), Size, C("Ink"));
            else
                Number(C("Dim"));
            // Half days off and half holidays: the right half has the colour.
            if (work && !_chosen.Contains(date) && _pointed?.Take.Contains(date) != true && (off is { Half: true } ? DayStyle.Color(off.Value.Kind) : off is null && holiday ? "HolidayDot" : null) is { } half)
                using (g.PushClip(new Rect(at.X, at.Y - Size / 2, Size / 2, Size)))
                    Dot(C(half), Size);
            if (date == _tracker.Today)
                g.DrawEllipse(null, new Pen(C("Hot"), 1.5), at, 11, 11);

            void Dot(IBrush color, double size, IBrush? ink = null)
            {
                g.DrawEllipse(color, null, at, size / 2, size / 2);
                Number(ink ?? Look.On(color));
            }

            void Number(IBrush color)
            {
                var number = Write(date.Day.ToString(CultureInfo.InvariantCulture), color);
                g.DrawText(number, new(at.X - number.Width / 2, at.Y - number.Height / 2));
            }
        }

        // One rounded band for each week, with the days next to each other joined.
        void Bands(Func<DateOnly, bool> inside, IBrush brush)
        {
            for (var i = 0; i < days.Count; i++)
            {
                if (!inside(days[i]))
                    continue;
                var from = i;
                while (i + 1 < days.Count && inside(days[i + 1]) && (i + 1 + _blanks) % 7 != 0)
                    i++;
                var (a, b) = (Center(days[from]), Center(days[i]));
                g.DrawRectangle(brush, null, new RoundedRect(new Rect(a.X - 10.5, a.Y - 10.5, b.X - a.X + 21, 21), 10.5));
            }
        }
    }
}

/// <summary>Every vacation day of the year as a dot. Planned ones have the colour of vacation, used ones are pale.</summary>
internal sealed class VacationDots : Control
{
    private const int PerRow = 13, Rows = 3;
    private const double Step = 18, Size = 13;
    private readonly VacationDays _days;

    public VacationDots(VacationDays days)
    {
        _days = days;
        (Name, Width, HorizontalAlignment) = ("VacationDots", PerRow * Step, HorizontalAlignment.Left);
        Height = Math.Max(1, Math.Ceiling((double)Total(days) / PerRow)) * Step;
        this.Say(T($"{Words.Number(days.Available)} available, {Words.Number(days.Planned)} planned, {Words.Number(days.Used)} used", $"{Words.Number(days.Available)} verfügbar, {Words.Number(days.Planned)} geplant, {Words.Number(days.Used)} verbraucht"));
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    private static decimal Total(VacationDays d) => Math.Max(0, d.Available) + d.Planned + d.Used;
    public static bool Fits(VacationDays days) => Total(days) <= PerRow * Rows;

    public override void Render(DrawingContext g)
    {
        var (free, planned) = ((double)Math.Max(0, _days.Available), (double)_days.Planned);
        var total = (double)Total(_days);
        IBrush? Color(double day) => day >= total ? null : day < free ? Look.Available : Look.Brush(this, day < free + planned ? "Vacation" : "Filled");
        for (var i = 0; i < Math.Ceiling(total); i++)
        {
            var at = new Point(i % PerRow * Step + Size / 2, i / PerRow * Step + Size / 2);
            // The right half has its own colour when only half a day was taken.
            var (left, right) = (Color(i), Color(i + .5));
            if (left == right)
                g.DrawEllipse(left, null, at, Size / 2, Size / 2);
            else
                foreach (var (brush, x) in new[] { (left, at.X - Size / 2), (right, at.X) })
                    using (g.PushClip(new Rect(x, at.Y - Size / 2, Size / 2, Size)))
                        g.DrawEllipse(brush, null, at, Size / 2, Size / 2);
        }
    }
}
