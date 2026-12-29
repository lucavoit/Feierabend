using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>The month of the calendar page, with the balance now, days off and corrections.</summary>
internal sealed class BalanceView : UserControl
{
    private static string[] Kinds => [T("Vacation", "Urlaub"), T("Sick", "Krank"), T("Time off for overtime", "Zeitausgleich")];
    private readonly Tracker _tracker;
    private readonly Action<DateOnly> _show;
    private readonly DateOnly _month;
    private readonly Action<DateOnly> _openWeek;

    // The days that are picked for a day off stay while the month changes or the page is built anew.
    private static readonly SortedSet<DateOnly> Picked = [];
    private static AbsenceKind? _pickedKind = AbsenceKind.Vacation;
    private static bool _pickedHalf;
    private static DateOnly? _anchor;
    private static Drag? _drag;
    private const int FewCorrections = 8;
    private static bool _allCorrections;

    /// <summary>A selection while the mouse is held down: what was picked before, and whether the days in between are added or taken away.</summary>
    private sealed record Drag(DateOnly From, bool Add, IReadOnlySet<DateOnly> Before, bool Again);

    private readonly UniformGrid _calendar = new() { Name = "Month", Columns = 7, ColumnSpacing = 5, RowSpacing = 5, Background = Brushes.Transparent };
    private readonly StackPanel _aside = Look.Stack(18);
    private readonly int _blanks;

    internal static bool Picking => Picked.Count > 0;
    /// <summary>True while days are picked or the mouse is held down, so the page isn't built anew under it.</summary>
    internal static bool Busy => Picking || _drag is not null;

    internal static void Reset()
    {
        Picked.Clear();
        (_anchor, _drag, _pickedKind, _pickedHalf, _allCorrections) = (null, null, AbsenceKind.Vacation, false, false);
    }

    /// <summary>The popup that is open. The page isn't built anew while something is typed there.</summary>
    internal static Flyout? Current { get; private set; }

    public BalanceView(Tracker tracker, DateOnly month, Action<DateOnly> show, Action<DateOnly> openWeek, Control views)
    {
        (_tracker, _show, _month, _openWeek) = (tracker, show, month, openWeek);
        var (first, last) = (month, month.AddMonths(1).AddDays(-1));
        var (today, start) = (tracker.Today, tracker.StartingPoint);
        var until = tracker[today].IsEmpty ? today.AddDays(-1) : today;
        var days = tracker.BalancePerDay(last < until ? last : until).Where(d => d.Date >= first).Select(d => d.Date == today ? (d.Date, tracker.Balance) : d).ToList();

        var headline = Look.Heading(Signed(tracker.Balance), 40, Look.Sign(tracker.Balance, true));
        headline.Name = "BalanceNow";
        var hero = Look.Stack(4, Look.Label(T("Balance now", "Saldo jetzt"), color: "White"), headline, Look.Label(T($"You are {Words.Ahead(tracker.Balance)}.", $"Du bist {Words.Ahead(tracker.Balance)}."), 16, color: "White"));
        hero.Children.Add(Look.Label(start.Date > today ? T($"Counting starts on {Date(start.Date)}", $"Gezählt wird ab {Date(start.Date)}") : T($"Counted since {Date(start.Date)}", $"Gezählt seit {Date(start.Date)}"), 14, color: "White"));
        (hero.Margin, hero.Width, hero.HorizontalAlignment) = (new(22, 18), 330, HorizontalAlignment.Left);

        var title = Look.Heading(month.In("MMMM yyyy"), 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var nav = Look.Side(title, Look.Arrow("PreviousMonth", "‹", () => show(month.AddMonths(-1))).Say(T("Previous month", "Voriger Monat")), Look.Arrow("NextMonth", "›", () => show(month.AddMonths(1))).Say(T("Next month", "Nächster Monat")));
        if (month != new DateOnly(today.Year, today.Month, 1))
            nav.Children.Add(Look.Button("ThisMonth", T("This month", "Dieser Monat"), () => show(new(today.Year, today.Month, 1))));
        Button absence = null!;
        absence = Look.Button("AddAbsence", T("Add days off", "Freie Tage eintragen"), () => AddAbsence(tracker, absence, today < first || today > last ? first : today));
        var top = Look.Header(nav, absence, views);

        var weekdays = new UniformGrid { Columns = 7, ColumnSpacing = 5 };
        foreach (var name in Enumerable.Range(0, 7).Select(ShortDay))
        {
            var label = Look.Label(name, 13, color: "Dim");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            weekdays.Children.Add(label);
        }
        _blanks = ((int)first.DayOfWeek + 6) % 7;
        for (var i = _blanks; i > 0; i--)
            _calendar.Children.Add(new Control());
        for (var date = first; date <= last; date = date.AddDays(1))
            _calendar.Children.Add(DayButton(date));
        // The buttons only hear the keyboard; the mouse is for the whole month, so a selection can be drawn across the days.
        _calendar.AddHandler(PointerPressedEvent, Press, RoutingStrategies.Tunnel);
        _calendar.PointerMoved += (_, e) => { if (_drag is not null) Stretch(DateAt(e.GetPosition(_calendar))); };
        _calendar.PointerReleased += (_, e) => { if (_drag is not null) { Release(DateAt(e.GetPosition(_calendar))); e.Pointer.Capture(null); } };
        _calendar.PointerCaptureLost += (_, _) => _drag = null;
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !Busy)
                return;
            Reset();
            Repaint();
            e.Handled = true;
        };

        FillAside();
        Grid.SetColumn(_aside, 1);
        var columns = new Grid { ColumnDefinitions = new("*,215"), ColumnSpacing = 24, Children = { Look.Stack(5, weekdays, _calendar, Look.Label(T("Click a day or drag across several to take them off. Ctrl adds more.", "Klick einen Tag an oder zieh über mehrere, um sie freizunehmen. Mit Strg kommen weitere dazu."), 14, color: "Dim")), _aside } };
        var balance = new Border { CornerRadius = new(14), ClipToBounds = true, MinHeight = 170, Child = new Panel { Children = { new Hill(days), hero } } };
        var page = Look.Stack(16, top, balance, columns);
        page.Margin = new(28, 20, 28, 24);
        Content = page;
    }

    /// <summary>The numbers next to the calendar, and what to do with the picked days.</summary>
    private void FillAside()
    {
        var (tracker, month, aside) = (_tracker, _month, _aside);
        var (last, today, start) = (month.AddMonths(1).AddDays(-1), tracker.Today, tracker.StartingPoint);
        var first = month;
        aside.Children.Clear();
        var counted = Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(first.AddDays).Where(d => d >= start.Date && d < today).ToList();
        if (counted.Count > 0)
        {
            var sum = counted.Sum(Difference);
            aside.Children.Add(Look.Stack(2, Look.Label($"{month.In("MMMM")}{(last >= today ? T(" until yesterday", " bis gestern") : "")}", 14, color: "Dim"), Look.Heading(Signed(sum), 26, sum < 0 ? "Hot" : "Good")));
        }
        var year = tracker.VacationYear(month);
        var absenceNow = _pickedKind is { } picked ? new Absence(picked, _pickedHalf && tracker.HalfDays.Contains(picked)) : (Absence?)null;
        var preview = Picking ? tracker.Preview(Picked, absenceNow, year) : default;
        if (Picking)
            aside.Children.Add(PickPanel(preview, absenceNow));
        aside.Children.Add(VacationBox(year, preview));
        var corrections = tracker.Corrections.Where(c => c.Date >= start.Date).Reverse().ToList();
        Button correct = null!;
        correct = Look.Button("Correct", T("Correct balance", "Saldo korrigieren"), () => AddCorrection(correct));
        correct.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (corrections.Count > 0)
            aside.Children.Add(Look.Stack(2, [Look.Label(T("Corrections", "Korrekturen"), 14, color: "Dim"), .. corrections.Take(_allCorrections ? int.MaxValue : FewCorrections).Select(c =>
                (Control)Look.Line(Look.Label(T($"{Signed(c.Minutes)} on {Date(c.Date)}{(c.Note.Length > 0 ? ", " + c.Note : "")}", $"{Signed(c.Minutes)} am {Date(c.Date)}{(c.Note.Length > 0 ? ", " + c.Note : "")}"), 14), Remove(c)))]));
        if (corrections.Count > FewCorrections)
            aside.Children.Add(Look.Quiet("AllCorrections", _allCorrections ? T("Show fewer", "Weniger zeigen") : T($"Show all {corrections.Count}", $"Alle {corrections.Count} zeigen"), () =>
            {
                _allCorrections = !_allCorrections;
                FillAside();
            }));
        if (!Picking)
            aside.Children.Add(correct);
    }

    private static string Date(DateOnly d) => d.In("d MMM yyyy");

    private int Difference(DateOnly date) => _tracker.Worked(date) - _tracker.ContractOn(date);

    private Button Remove(Correction c)
    {
        var button = Look.Button("RemoveCorrection_" + c.Id, T("Remove", "Entfernen"), () => _tracker.RemoveCorrection(c));
        (button.FontSize, button.Padding, button.MinHeight) = (13, new(8, 2), 30);
        return button;
    }

    private StackPanel VacationBox(int year, AbsencePreview preview)
    {
        var was = _tracker.VacationIn(year);
        var v = new VacationDays(was.Available + preview.Available, was.Planned + preview.Planned, was.Used + preview.Used);
        var numbers = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 10 };
        foreach (var (i, name, days, brush) in new[] { (0, "available", v.Available, Look.Available), (1, "planned", v.Planned, Look.Sun), (2, "used", v.Used, Look.Used) })
        {
            var change = days - (name switch { "available" => was.Available, "planned" => was.Planned, _ => was.Used });
            var number = Look.Heading(Words.Number(days), 20, change == 0 ? "Ink" : "Hot");
            var part = Look.Stack(3, number, new Border { Height = 4, Background = brush, CornerRadius = new(2) }, Look.Label(name switch { "available" => T("available", "verfügbar"), "planned" => T("planned", "geplant"), _ => T("used", "verbraucht") }, 13, color: "Dim"));
            part.Name = "Vacation_" + name;
            Grid.SetColumn(part, i);
            numbers.Children.Add(part);
        }
        var box = Look.Stack(8, Look.Label(_tracker.VacationMonth == 1 ? T($"Vacation days {year}", $"Urlaubstage {year}") : T("Vacation days from ", "Urlaubstage ab ") + new DateOnly(year, _tracker.VacationMonth, 1).In("MMMM yyyy"), 14, color: "Dim"), VacationBar.Of(v), numbers);
        if (preview.Available != 0 || preview.Planned != 0 || preview.Used != 0)
            box.Children.Add(Look.Label(T($"Before: {Words.Number(was.Available)} available, {Words.Number(was.Planned)} planned, {Words.Number(was.Used)} used.", $"Vorher: {Words.Number(was.Available)} verfügbar, {Words.Number(was.Planned)} geplant, {Words.Number(was.Used)} verbraucht."), 14, color: "Dim"));
        var planned = _tracker.VacationTaken.Where(a => a.Key > _tracker.Today && _tracker.VacationYear(a.Key) == year).OrderBy(a => a.Key).ToList();
        if (planned.Count > 0)
            box.Children.Add(Look.Label(T("Next: ", "Als Nächstes: ") + string.Join(", ", planned.Take(4).Select(a => a.Key.In("d MMM") + (a.Value.Half ? T(" (half)", " (halb)") : ""))) + (planned.Count > 4 ? " …" : ""), 14, color: "Dim"));
        return box;
    }

    private Button DayButton(DateOnly date)
    {
        var (worked, off, holiday) = (_tracker.Worked(date), _tracker.AbsenceOn(date), _tracker.Goals.HolidayOn(date));
        var style = DayStyle.Of(_tracker, date);
        var picked = Picked.Contains(date);
        var color = style?.Color ?? (holiday is not null ? "Holiday" : "Ink");
        var texts = Look.Stack(0, Look.Label(date.Day.ToString(CultureInfo.InvariantCulture), 14, FontWeight.Normal, style is null ? "Ink" : "Dim"));
        void Add(string text, string color = "Ink")
        {
            var label = Look.Label(text, 13, color: color);
            (label.TextWrapping, label.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
            texts.Children.Add(label);
        }
        if (holiday is not null)
            Add((_tracker.Goals.IsHalfHoliday(date) ? "½ " : "") + holiday.Name, "Holiday");
        if (off is { } a)
            Add(Words.DayOff(a), color);
        if (worked > 0)
            Add(Duration(worked), style is null ? "Ink" : "Dim");
        if (_tracker.IsMissing(date))
            Add(T("missing", "fehlt"), "Hot");
        else if (date < _tracker.Today && date >= _tracker.StartingPoint.Date && Difference(date) is var x && (x != 0 || worked > 0))
            Add(Signed(x), x < 0 ? "Hot" : "Good");

        var mark = style is { } s ? s : holiday is not null ? ("Holiday", DayStyle.HolidayIcon) : ((string, string)?)null;
        var content = new Grid { Children = { texts } };
        if (mark is { } m)
            content.Children.Add(new Panel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Children = { DayStyle.Mark(m.Item2, m.Item1, 15) } });

        var button = Look.Card("Day_" + date.Day, content, () => Toggle(date), picked);
        (button.MinHeight, button.Padding, button.Tag) = (74, new(8, 5), picked);
        Avalonia.Automation.AutomationProperties.SetName(button, date.In("dddd, d MMMM") + (off is { } o ? ", " + Words.DayOff(o) : holiday is not null ? ", " + holiday.Name : "") + (picked ? T(", picked", ", ausgewählt") : ""));
        var weekend = !_tracker.Goals.IsWeekday(date);
        if (!picked && (style is not null || holiday is not null || weekend))
        {
            button.Paint(BackgroundProperty, style is { } st ? st.Color + "Bg" : holiday is not null ? "HolidayBg" : "Side");
            button.BorderThickness = new(0);
        }
        if (picked)
            button.Resources["ButtonBorderBrushPointerOver"] = Look.Go; // the mouse is over it at the end of a drag
        if (date == _tracker.Today && !picked)
        {
            button.BorderThickness = new(2);
            button.Paint(BorderBrushProperty, "Hot");
        }
        return button;
    }

    // Picking days works as with cells in Excel: a click or a drag begins a new selection, Shift stretches it, and Ctrl
    // adds to it. Ctrl on a picked day takes away instead.

    private void Press(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_calendar).Properties.IsLeftButtonPressed || _calendar.Children.FirstOrDefault(c => c is Button && c.Bounds.Contains(e.GetPosition(_calendar))) is not { } cell)
            return;
        var date = _month.AddDays(_calendar.Children.IndexOf(cell) - _blanks);
        var (ctrl, shift) = (e.KeyModifiers.HasFlag(KeyModifiers.Control), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        var again = !ctrl && !shift && Picked.Count == 1 && Picked.Contains(date);
        _drag = new(shift ? _anchor ?? date : date, !ctrl || !Picked.Contains(date), ctrl ? Picked.ToHashSet() : [], again);
        _anchor = _drag.From;
        e.Pointer.Capture(_calendar);
        e.Handled = true;
        Stretch(date);
        _calendar.Children[_blanks + date.Day - 1].Focus();
    }

    /// <summary>Picks from where the drag began up to this day. Days without work in between are left out.</summary>
    private void Stretch(DateOnly to)
    {
        var (from, add, before, _) = _drag!;
        var (a, b) = from < to ? (from, to) : (to, from);
        var range = Enumerable.Range(0, b.DayNumber - a.DayNumber + 1).Select(a.AddDays).Where(d => a == b || _tracker.Goals.IsWorkday(d));
        var next = (add ? before.Union(range) : before.Except(range)).ToHashSet();
        if (Picked.SetEquals(next))
            return;
        Picked.Clear();
        Picked.UnionWith(next);
        Repaint();
    }

    private void Release(DateOnly at)
    {
        var drag = _drag!;
        Stretch(at);
        _drag = null;
        if (drag.Again && at == drag.From) // a click on the only picked day
        {
            Picked.Clear();
            Repaint();
        }
    }

    /// <summary>The day under the mouse, or the nearest one while it is outside of the month.</summary>
    private DateOnly DateAt(Point at)
    {
        var rows = (_calendar.Children.Count + 6) / 7;
        var column = Math.Clamp((int)(at.X / _calendar.Bounds.Width * 7), 0, 6);
        var row = Math.Clamp((int)Math.Floor(at.Y / _calendar.Bounds.Height * rows), 0, rows - 1);
        return _month.AddDays(Math.Clamp(row * 7 + column, _blanks, _calendar.Children.Count - 1) - _blanks);
    }

    /// <summary>With the keyboard, each day is picked or taken away on its own.</summary>
    private void Toggle(DateOnly date)
    {
        if (!Picked.Remove(date))
            Picked.Add(date);
        _anchor = date;
        Repaint();
    }

    /// <summary>Shows what is picked now without building the page anew, which would end a drag.</summary>
    private void Repaint()
    {
        for (var i = _blanks; i < _calendar.Children.Count; i++)
        {
            var date = _month.AddDays(i - _blanks);
            var old = _calendar.Children[i];
            if (Equals(old.Tag, Picked.Contains(date)))
                continue;
            var focused = old.IsFocused;
            _calendar.Children[i] = DayButton(date);
            if (focused)
                _calendar.Children[i].Focus();
        }
        FillAside();
    }

    /// <summary>What to do with the picked days, and what that would change, before it is done.</summary>
    private Control PickPanel(AbsencePreview preview, Absence? absence)
    {
        var workdays = Picked.Count(_tracker.Goals.IsWorkday);
        var (first, last) = (Picked.Min, Picked.Max);
        var span = first == last ? first.In("ddd d MMM") : $"{first.In("d MMM")} {T("to", "bis")} {last.In("d MMM")}";
        var panel = Look.Stack(8, Look.Heading(Words.Count(workdays, "workday") + T(" picked", " ausgewählt"), 17), Look.Label(span, 14, color: "Dim"));
        if (workdays < Picked.Count)
            panel.Children.Add(Look.Label(Picked.Count - workdays is var idle && idle == 1 ? T("1 day without work is left out.", "1 arbeitsfreier Tag zählt nicht.") : T($"{idle} days without work are left out.", $"{idle} arbeitsfreie Tage zählen nicht."), 14, color: "Dim"));

        Button Choice(string name, string text, AbsenceKind? kind)
        {
            var on = _pickedKind == kind;
            var label = Look.Label(text, 15);
            var row = Look.Row(name, Look.Line(kind is { } k ? DayStyle.Mark(DayStyle.Icon(k), DayStyle.Color(k), 18) : new Control { Width = 18 }, label), () => { _pickedKind = kind; _show(_month); }, on);
            (row.MinHeight, row.Padding) = (38, new(10, 4));
            return row;
        }
        panel.Children.Add(Look.Stack(0, Choice("PickVacation", T("Vacation", "Urlaub"), AbsenceKind.Vacation), Choice("PickSick", T("Sick", "Krank"), AbsenceKind.Sick), Choice("PickTimeOff", T("Time off for overtime", "Zeitausgleich"), AbsenceKind.TimeOff), Choice("PickNone", T("No day off", "Kein freier Tag"), null)));
        if (_pickedKind is { } chosen && _tracker.HalfDays.Contains(chosen))
        {
            var half = new CheckBox { Name = "PickHalf", Content = T("Only half days", "Nur halbe Tage"), IsChecked = _pickedHalf };
            half.IsCheckedChanged += (_, _) => { _pickedHalf = half.IsChecked == true; _show(_month); };
            panel.Children.Add(half);
        }
        if (preview.Days > 0 && preview.Balance != 0)
            panel.Children.Add(Look.Label(preview.Balance > 0 ? T($"Your balance goes up by {Long(preview.Balance)}.", $"Dein Saldo steigt um {Long(preview.Balance)}.") : T($"Your balance goes down by {Long(preview.Balance)}.", $"Dein Saldo sinkt um {Long(preview.Balance)}."), 14, FontWeight.Medium, preview.Balance > 0 ? "Good" : "Hot"));
        if (preview.Days == 0)
            panel.Children.Add(Look.Label(workdays == 0 ? T("No workday is picked.", "Kein Arbeitstag ausgewählt.") : T("This is set already.", "Das ist schon eingetragen."), 14, color: "Dim"));
        var apply = Look.Button("PickApply", absence is null ? T("Remove days off", "Freie Tage entfernen") : T($"Set {Words.Count(preview.Days, "day")}", $"{Words.Count(preview.Days, "day")} eintragen"), () =>
        {
            var days = Picked.ToList();
            Reset();
            _tracker.SetAbsence(days, absence);
            _show(_month);
        }, true);
        apply.IsEnabled = preview.Days > 0;
        var actions = Look.Side(apply, Look.Button("PickClear", T("Clear", "Aufheben"), () => { Reset(); _show(_month); }));
        if (Picked.Count == 1 && first <= _tracker.Today)
            actions.Children.Add(Look.Button("DayTimes", T("Show times", "Zeiten zeigen"), () => { var day = first; Reset(); _openWeek(day); }));
        panel.Children.Add(actions);
        return new Border { Padding = new(14), CornerRadius = new(12), Child = panel }.Paint(Border.BackgroundProperty, "Side");
    }

    internal static void AddAbsence(Tracker tracker, Button at, DateOnly first)
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var kind = new ComboBox { Name = "AbsenceKind", ItemsSource = Kinds, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch }.Say(T("Kind", "Art"));
        var (from, to) = (Picker("AbsenceFrom", first), Picker("AbsenceTo", first));
        from.SelectedDateChanged += (_, _) => { if (to.SelectedDate < from.SelectedDate) to.SelectedDate = from.SelectedDate; };
        var half = new CheckBox { Name = "AbsenceHalf", Content = T("Only half days", "Nur halbe Tage"), IsVisible = tracker.HalfDays.Contains(AbsenceKind.Vacation) };
        kind.SelectionChanged += (_, _) => half.IsVisible = tracker.HalfDays.Contains((AbsenceKind)kind.SelectedIndex);
        var error = Look.Label("", 14, FontWeight.Medium, "Hot");
        error.IsVisible = false;
        var save = Look.Button("AbsenceSave", T("Add", "Eintragen"), () =>
        {
            if (from.SelectedDate is not { } a || to.SelectedDate is not { } b || b < a || (b - a).TotalDays > 366)
                error.Text = T("Check the two dates.", "Prüf die beiden Daten.");
            else if (tracker.SetAbsence(DateOnly.FromDateTime(a), DateOnly.FromDateTime(b), new((AbsenceKind)kind.SelectedIndex, half.IsVisible && half.IsChecked == true)) == 0)
                error.Text = T("There is no workday to change in there.", "In dem Zeitraum gibt es keinen Arbeitstag zu ändern.");
            else
                flyout.Hide();
            error.IsVisible = true;
        }, true);
        Open(flyout, at, Look.Stack(10, kind, Field(T("From", "Von"), from), Field(T("Until", "Bis"), to), half, Look.Label(T("Free days and holidays in between are skipped.", "Freie Tage und Feiertage dazwischen werden ausgelassen."), 14, color: "Dim"), error, save));
    }

    private void AddCorrection(Button at)
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var date = Picker("CorrectionDate", _tracker.Today);
        var hours = new TextBox { Name = "CorrectionHours", PlaceholderText = T("-5 or 2:30", "-5 oder 2:30"), MaxLength = 8 }.Say(T("Hours to add, or to take away with a minus", "Stunden dazu, oder mit Minus weg"));
        var note = new TextBox { Name = "CorrectionNote", PlaceholderText = T("Overtime paid out", "Überstunden ausbezahlt"), MaxLength = 80 }.Say(T("Reason", "Grund"));
        var error = Look.Label("", 14, FontWeight.Medium, "Hot");
        error.Name = "CorrectionError";
        error.IsVisible = false;
        void Save()
        {
            if (ParseBalance(hours.Text) is not { } minutes || minutes == 0 || date.SelectedDate is not { } day)
            {
                (error.Text, error.IsVisible) = (T("Type hours like -5 or 2:30.", "Gib Stunden ein wie -5 oder 2:30."), true);
                return;
            }
            var on = DateOnly.FromDateTime(day);
            var first = _tracker.StartingPoint.Date;
            if (on < first) // what was before is in the balance you started with
            {
                (error.Text, error.IsVisible) = (T($"Your balance counts from {Date(first)}. Choose that day or a later one.", $"Dein Saldo zählt ab {Date(first)}. Nimm diesen Tag oder einen späteren."), true);
                return;
            }
            flyout.Hide();
            _tracker.AddCorrection(on, minutes, note.Text?.Trim() ?? "");
        }
        var body = Look.Stack(10, Field(T("Hours, with a minus to take away", "Stunden, mit Minus zum Abziehen"), hours), Field(T("Reason", "Grund"), note), Field(T("On", "Am"), date), error, Look.Button("CorrectionSave", T("Correct balance", "Saldo korrigieren"), Save, true));
        body.KeyDown += (_, e) => { if (e.Key == Key.Enter && e.Source is TextBox) Save(); };
        Open(flyout, at, body);
    }

    private static void Open(Flyout flyout, Control at, StackPanel body)
    {
        body.Width = 250;
        flyout.Content = body;
        flyout.Closed += (_, _) => { if (Current == flyout) Current = null; };
        Current = flyout;
        flyout.ShowAt(at);
    }

    private static CalendarDatePicker Picker(string name, DateOnly date)
    {
        var picker = Look.DateField(name, date);
        picker.HorizontalAlignment = HorizontalAlignment.Stretch;
        return picker;
    }

    private static StackPanel Field(string label, Control field) => Look.Stack(4, Look.Label(label, 14, FontWeight.Medium), field);
}
