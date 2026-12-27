using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.TimeText;

namespace Feierabend;

/// <summary>The balance now, a month as a calendar, days off and corrections.</summary>
internal sealed class BalanceView : UserControl
{
    private static readonly string[] Kinds = ["Vacation", "Sick", "Time off for overtime"];
    private readonly Tracker _tracker;
    private readonly Action<DateOnly> _show;
    private readonly DateOnly _month;
    private readonly Action<DateOnly> _openWeek;

    // The days that are picked for a day off stay while the month changes or the page is built anew.
    private static readonly SortedSet<DateOnly> Picked = [];
    private static AbsenceKind? _pickedKind = AbsenceKind.Vacation;
    private static bool _pickedHalf, _shift;
    private static DateOnly? _anchor;

    /// <summary>True while days are picked, so the page isn't built anew under the mouse.</summary>
    internal static bool Picking => Picked.Count > 0;

    internal static void Reset()
    {
        Picked.Clear();
        (_anchor, _pickedKind, _pickedHalf) = (null, AbsenceKind.Vacation, false);
    }

    /// <summary>The popup that is open. The page isn't built anew while something is typed there.</summary>
    internal static Flyout? Current { get; private set; }

    public BalanceView(Tracker tracker, DateOnly month, Action<DateOnly> show, Action<DateOnly> openWeek)
    {
        (_tracker, _show, _month, _openWeek) = (tracker, show, month, openWeek);
        var (first, last) = (month, month.AddMonths(1).AddDays(-1));
        var (today, start) = (tracker.Today, tracker.StartingPoint);
        var until = tracker[today].IsEmpty ? today.AddDays(-1) : today;
        var days = tracker.BalancePerDay(last < until ? last : until).Where(d => d.Date >= first).Select(d => d.Date == today ? (d.Date, tracker.Balance) : d).ToList();

        var headline = Look.Heading(Signed(tracker.Balance), 40, "White");
        headline.Name = "BalanceNow";
        var hero = Look.Stack(4, Look.Label("Balance now", color: "White"), headline, Look.Label($"You are {Words.Ahead(tracker.Balance)}.", 16, FontWeight.SemiBold, "White"));
        if (!tracker[today].IsEmpty)
            hero.Children.Add(Look.Label($"{Signed(tracker.UntilYesterday)} until yesterday, {Signed(tracker.Balance - tracker.UntilYesterday)} today", 14, color: "White"));
        hero.Children.Add(Look.Label(start.Date > today ? $"Counting starts on {Date(start.Date)}" : $"Counted since {Date(start.Date)}", 14, color: "White"));
        (hero.Margin, hero.Width, hero.HorizontalAlignment) = (new(28, 24), 330, HorizontalAlignment.Left);

        var title = Look.Heading(month.ToString("MMMM yyyy", CultureInfo.InvariantCulture), 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var nav = Look.Side(title, Look.Button("PreviousMonth", "‹", () => show(month.AddMonths(-1))).Say("Previous month"), Look.Button("NextMonth", "›", () => show(month.AddMonths(1))).Say("Next month"));
        if (month != new DateOnly(today.Year, today.Month, 1))
            nav.Children.Add(Look.Button("ThisMonth", "This month", () => show(new(today.Year, today.Month, 1))));
        Button absence = null!, correct = null!;
        absence = Look.Button("AddAbsence", "Add days off", () => AddAbsence(tracker, absence, today < first || today > last ? first : today));
        correct = Look.Button("Correct", "Correct balance", () => AddCorrection(correct));
        var actions = Look.Side(absence, correct);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(actions, 1);
        var top = new Grid { ColumnDefinitions = new("Auto,*"), Children = { nav, actions } };

        var (weekdays, calendar) = (new UniformGrid { Columns = 7, ColumnSpacing = 5 }, new UniformGrid { Columns = 7, ColumnSpacing = 5, RowSpacing = 5 });
        foreach (var name in new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" })
        {
            var label = Look.Label(name, 13, color: "Dim");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            weekdays.Children.Add(label);
        }
        for (var i = ((int)first.DayOfWeek + 6) % 7; i > 0; i--)
            calendar.Children.Add(new Control());
        for (var date = first; date <= last; date = date.AddDays(1))
            calendar.Children.Add(DayButton(date, openWeek));

        var aside = Look.Stack(18);
        var counted = Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(first.AddDays).Where(d => d >= start.Date && d < today).ToList();
        if (counted.Count > 0)
        {
            var sum = counted.Sum(Difference);
            aside.Children.Add(Look.Stack(2, Look.Label($"{month.ToString("MMMM", CultureInfo.InvariantCulture)}{(last >= today ? " until yesterday" : "")}", 14, color: "Dim"), Look.Heading(Signed(sum), 26, sum < 0 ? "Hot" : "Good")));
        }
        var year = tracker.VacationYear(month);
        var absenceNow = _pickedKind is { } picked ? new Absence(picked, _pickedHalf) : (Absence?)null;
        var preview = Picking ? tracker.Preview(Picked, absenceNow, year) : default;
        if (Picking)
            aside.Children.Add(PickPanel(preview, absenceNow));
        aside.Children.Add(VacationBox(year, preview));
        var corrections = tracker.Corrections.Where(c => c.Date >= start.Date).Reverse().Take(8).ToList();
        if (corrections.Count > 0)
            aside.Children.Add(Look.Stack(2, [Look.Label("Corrections", 14, color: "Dim"), .. corrections.Select(c =>
                (Control)Look.Line(Look.Label($"{Signed(c.Minutes)} on {Date(c.Date)}{(c.Note.Length > 0 ? ", " + c.Note : "")}", 14), Remove(c)))]));

        Grid.SetColumn(aside, 1);
        var columns = new Grid { ColumnDefinitions = new("*,215"), ColumnSpacing = 24, Children = { Look.Stack(5, weekdays, calendar, Look.Label("Each day shows the hours you worked, and below how much that was over (+) or under (−) your standard hours. Click a day to pick it for a day off, hold Shift to pick all days up to it.", 14, color: "Dim")), aside } };
        var page = Look.Stack(12, top, columns);
        page.Margin = new(28, 20, 28, 24);
        Content = Look.Stack(0, new Panel { MinHeight = 190, Children = { new Hill(days), hero } }, page);
    }

    private static string Date(DateOnly d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private int Difference(DateOnly date) => _tracker.Worked(date) - _tracker.ContractOn(date);

    private Button Remove(Correction c)
    {
        var button = Look.Button("RemoveCorrection_" + c.Id, "Remove", () => _tracker.RemoveCorrection(c));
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
            var part = Look.Stack(3, number, new Border { Height = 4, Background = brush, CornerRadius = new(2) }, Look.Label(name, 13, color: "Dim"));
            part.Name = "Vacation_" + name;
            Grid.SetColumn(part, i);
            numbers.Children.Add(part);
        }
        var box = Look.Stack(8, Look.Label(_tracker.VacationMonth == 1 ? $"Vacation days {year}" : $"Vacation days from {new DateOnly(year, _tracker.VacationMonth, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture)}", 14, color: "Dim"), VacationBar.Of(v), numbers);
        if (preview.Available != 0 || preview.Planned != 0 || preview.Used != 0)
            box.Children.Add(Look.Label($"Before: {Words.Number(was.Available)} available, {Words.Number(was.Planned)} planned, {Words.Number(was.Used)} used.", 14, color: "Dim"));
        var planned = _tracker.VacationTaken.Where(a => a.Key > _tracker.Today && _tracker.VacationYear(a.Key) == year).OrderBy(a => a.Key).ToList();
        if (planned.Count > 0)
            box.Children.Add(Look.Label("Next: " + string.Join(", ", planned.Take(4).Select(a => a.Key.ToString("d MMM", CultureInfo.InvariantCulture) + (a.Value.Half ? " (half)" : ""))) + (planned.Count > 4 ? " …" : ""), 14, color: "Dim"));
        return box;
    }

    private Button DayButton(DateOnly date, Action<DateOnly> openWeek)
    {
        var (worked, off, holiday) = (_tracker.Worked(date), _tracker.AbsenceOn(date), _tracker.Goals.HolidayOn(date));
        var style = DayStyle.Of(_tracker, date);
        var picked = Picked.Contains(date);
        var color = style?.Color ?? (holiday is not null ? "Holiday" : "Ink");
        var texts = Look.Stack(0, Look.Label(date.Day.ToString(CultureInfo.InvariantCulture), 14, FontWeight.Bold, style is null ? "Ink" : "Dim"));
        void Add(string text, string color = "Ink")
        {
            var label = Look.Label(text, 13, color: color);
            (label.TextWrapping, label.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
            texts.Children.Add(label);
        }
        if (holiday is not null)
            Add(holiday.Name + (_tracker.Goals.IsHalfHoliday(date) ? " ½" : ""), "Holiday");
        if (off is { } a)
            Add(Words.DayOff(a), color);
        if (worked > 0)
            Add(Duration(worked), style is null ? "Ink" : "Dim");
        if (_tracker.IsMissing(date))
            Add("missing", "Hot");
        else if (date < _tracker.Today && date >= _tracker.StartingPoint.Date && Difference(date) is var x && (x != 0 || worked > 0))
            Add(Signed(x), x < 0 ? "Hot" : "Good");

        var mark = style is { } s ? s : holiday is not null ? ("Holiday", DayStyle.HolidayIcon) : ((string, string)?)null;
        var content = new Grid { Children = { texts } };
        if (mark is { } m)
            content.Children.Add(new Panel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Children = { DayStyle.Mark(m.Item2, m.Item1, 15) } });

        var button = Look.Card("Day_" + date.Day, content, () => Pick(date), picked);
        (button.MinHeight, button.Padding) = (74, new(8, 5));
        button.AddHandler(PointerPressedEvent, (_, e) => _shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Avalonia.Automation.AutomationProperties.SetName(button, date.ToString("dddd, d MMMM", CultureInfo.InvariantCulture) + (off is { } o ? ", " + Words.DayOff(o) : holiday is not null ? ", " + holiday.Name : "") + (picked ? ", picked" : ""));
        var weekend = !_tracker.Goals.IsWeekday(date);
        if (!picked && (style is not null || holiday is not null || weekend))
        {
            button.Paint(BackgroundProperty, style is { } st ? st.Color + "Bg" : holiday is not null ? "HolidayBg" : "Side");
            button.BorderThickness = new(0);
        }
        if (date == _tracker.Today && !picked)
        {
            button.BorderThickness = new(2);
            button.Paint(BorderBrushProperty, "Hot");
        }
        return button;
    }

    /// <summary>A click picks a day or takes it away again; with Shift it picks all days up to it.</summary>
    private void Pick(DateOnly date)
    {
        if (_shift && _anchor is { } from)
            for (var d = from < date ? from : date; d <= (from < date ? date : from); d = d.AddDays(1))
                Picked.Add(d);
        else if (!Picked.Remove(date))
            Picked.Add(date);
        (_anchor, _shift) = (Picked.Contains(date) ? date : null, false);
        _show(_month);
    }

    /// <summary>What to do with the picked days, and what that would change, before it is done.</summary>
    private Control PickPanel(AbsencePreview preview, Absence? absence)
    {
        var workdays = Picked.Count(_tracker.Goals.IsWorkday);
        var (first, last) = (Picked.Min, Picked.Max);
        var span = first == last ? first.ToString("ddd d MMM", CultureInfo.InvariantCulture) : $"{first.ToString("d MMM", CultureInfo.InvariantCulture)} to {last.ToString("d MMM", CultureInfo.InvariantCulture)}";
        var panel = Look.Stack(8, Look.Heading(Words.Count(workdays, "workday") + " picked", 17), Look.Label(span, 14, color: "Dim"));
        if (workdays < Picked.Count)
            panel.Children.Add(Look.Label($"{Words.Count(Picked.Count - workdays, "day")} without work {(Picked.Count - workdays == 1 ? "is" : "are")} left out.", 14, color: "Dim"));

        Button Choice(string name, string text, AbsenceKind? kind)
        {
            var on = _pickedKind == kind;
            var label = Look.Label(text, 15, on ? FontWeight.Bold : FontWeight.Medium);
            var row = Look.Row(name, Look.Line(kind is { } k ? DayStyle.Mark(DayStyle.Icon(k), DayStyle.Color(k), 18) : new Control { Width = 18 }, label), () => { _pickedKind = kind; _show(_month); }, on);
            (row.MinHeight, row.Padding) = (38, new(10, 4));
            return row;
        }
        panel.Children.Add(Look.Stack(0, Choice("PickVacation", "Vacation", AbsenceKind.Vacation), Choice("PickSick", "Sick", AbsenceKind.Sick), Choice("PickTimeOff", "Time off for overtime", AbsenceKind.TimeOff), Choice("PickNone", "No day off", null)));
        if (_pickedKind is not null)
        {
            var half = new CheckBox { Name = "PickHalf", Content = "Only half days", IsChecked = _pickedHalf };
            half.IsCheckedChanged += (_, _) => { _pickedHalf = half.IsChecked == true; _show(_month); };
            panel.Children.Add(half);
        }
        if (preview.Days > 0 && preview.Balance != 0)
            panel.Children.Add(Look.Label($"Your balance goes {(preview.Balance > 0 ? "up" : "down")} by {Long(Math.Abs(preview.Balance))}.", 14, FontWeight.SemiBold, preview.Balance > 0 ? "Good" : "Hot"));
        if (preview.Days == 0)
            panel.Children.Add(Look.Label(workdays == 0 ? "No workday is picked." : "This is set already.", 14, color: "Dim"));
        var apply = Look.Button("PickApply", absence is null ? "Remove days off" : $"Set {Words.Count(preview.Days, "day")}", () =>
        {
            var days = Picked.ToList();
            Reset();
            _tracker.SetAbsence(days, absence);
            _show(_month);
        }, true);
        apply.IsEnabled = preview.Days > 0;
        var actions = Look.Side(apply, Look.Button("PickClear", "Clear", () => { Reset(); _show(_month); }));
        if (Picked.Count == 1 && first <= _tracker.Today)
            actions.Children.Add(Look.Button("DayTimes", "Show times", () => { var day = first; Reset(); _openWeek(day); }));
        panel.Children.Add(actions);
        return new Border { Padding = new(14), CornerRadius = new(12), Child = panel }.Paint(Border.BackgroundProperty, "Side");
    }

    internal static void AddAbsence(Tracker tracker, Button at, DateOnly first)
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var kind = new ComboBox { Name = "AbsenceKind", ItemsSource = Kinds, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch }.Say("Kind");
        var (from, to) = (Picker("AbsenceFrom", first), Picker("AbsenceTo", first));
        from.SelectedDateChanged += (_, _) => { if (to.SelectedDate < from.SelectedDate) to.SelectedDate = from.SelectedDate; };
        var half = new CheckBox { Name = "AbsenceHalf", Content = "Only half days" };
        var error = Look.Label("", 14, FontWeight.SemiBold, "Hot");
        error.IsVisible = false;
        var save = Look.Button("AbsenceSave", "Add", () =>
        {
            if (from.SelectedDate is not { } a || to.SelectedDate is not { } b || b < a || (b - a).TotalDays > 366)
                error.Text = "Check the two dates.";
            else if (tracker.SetAbsence(DateOnly.FromDateTime(a), DateOnly.FromDateTime(b), new((AbsenceKind)kind.SelectedIndex, half.IsChecked == true)) == 0)
                error.Text = "There is no workday to change in there.";
            else
                flyout.Hide();
            error.IsVisible = true;
        }, true);
        Open(flyout, at, Look.Stack(10, kind, Field("From", from), Field("Until", to), half, Look.Label("Free days and holidays in between are skipped.", 14, color: "Dim"), error, save));
    }

    private void AddCorrection(Button at)
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var date = Picker("CorrectionDate", _tracker.Today);
        var hours = new TextBox { Name = "CorrectionHours", PlaceholderText = "-5 or 2:30", MaxLength = 8 }.Say("Hours to add, or to take away with a minus");
        var note = new TextBox { Name = "CorrectionNote", PlaceholderText = "Overtime paid out", MaxLength = 80 }.Say("Reason");
        var error = Look.Label("Type hours like -5 or 2:30.", 14, FontWeight.SemiBold, "Hot");
        error.IsVisible = false;
        void Save()
        {
            if (ParseBalance(hours.Text) is not { } minutes || minutes == 0 || date.SelectedDate is not { } day)
            {
                error.IsVisible = true;
                return;
            }
            flyout.Hide();
            _tracker.AddCorrection(DateOnly.FromDateTime(day), minutes, note.Text?.Trim() ?? "");
        }
        var body = Look.Stack(10, Field("Hours, with a minus to take away", hours), Field("Reason", note), Field("On", date), error, Look.Button("CorrectionSave", "Correct balance", Save, true));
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

    private static CalendarDatePicker Picker(string name, DateOnly date) => new() { Name = name, SelectedDate = date.ToDateTime(TimeOnly.MinValue), HorizontalAlignment = HorizontalAlignment.Stretch };

    private static StackPanel Field(string label, Control field) => Look.Stack(4, Look.Label(label, 14, FontWeight.SemiBold), field);
}
