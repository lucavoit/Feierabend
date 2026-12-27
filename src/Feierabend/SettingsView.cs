using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.TimeText;

namespace Feierabend;

internal sealed class SettingsView : UserControl
{
    /// <summary>The sections, in the order of the tabs.</summary>
    private static readonly (string Name, string Title)[] Sections = [("Hours", "Work hours"), ("DaysOff", "Days off"), ("Balance", "Balance"), ("Timer", "Timer"), ("Calendar", "Calendar"), ("Programs", "Other programs"), ("App", "App")];
    private static readonly string[] Weekday = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
    private readonly Tracker _tracker;
    private readonly StackPanel _newContract = new() { Spacing = 8, IsVisible = false };
    private readonly Action _reset;

    public SettingsView(Tracker tracker, ApiServer api, DeckLink deck, Action setUp, string section, Action<string> show)
    {
        _tracker = tracker;
        _reset = () => show(section);
        var tabs = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 }.With(Sections.Select(s =>
        {
            var tab = Look.Button("Section_" + s.Name, s.Title, () => show(s.Name));
            if (s.Name == section)
            {
                tab.Paint(BackgroundProperty, "Soft").Paint(BorderBrushProperty, "Hot");
                tab.Say(s.Title + ", open");
            }
            return tab;
        }));
        var (summary, parts) = section switch
        {
            "DaysOff" => DaysOff(),
            "Balance" => Start(),
            "Timer" => Timer(),
            "Calendar" => CalendarHours(),
            "Programs" => Programs(api, deck),
            "App" => AppItself(setUp),
            _ => WorkHours(),
        };
        // What is set right now, in one sentence
        var answer = Look.Label(summary, 18, FontWeight.Bold);
        answer.Name = "SettingsAnswer";
        answer.Margin = new(0, 10, 0, 0);
        var body = Look.Stack(10, [Look.Heading("Settings", 24), tabs, answer, .. parts]);
        body.MaxWidth = 680;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        body.Margin = new(28, 22);
        Content = body;
    }

    private Goals Goals => _tracker.Goals;

    // Work hours

    private (string, Control[]) WorkHours()
    {
        var goals = Goals;
        var week = goals.Contract.ToArray(); // what is typed here, until it is saved
        var usual = week.Where(m => m > 0).GroupBy(m => m).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(Goals.Default.Contract[0]);
        var table = new Grid { ColumnDefinitions = new("170,150,150"), ColumnSpacing = 16, RowSpacing = 6 };
        void Row(params Control[] cells)
        {
            table.RowDefinitions.Add(new(GridLength.Auto));
            foreach (var (column, cell) in cells.Index())
            {
                Grid.SetRow(cell, table.RowDefinitions.Count - 1);
                Grid.SetColumn(cell, column);
                table.Children.Add(cell);
            }
        }
        Row(Look.Label("Workday", 14, FontWeight.SemiBold), Look.Label("Standard hours", 14, FontWeight.SemiBold), Look.Label("Your goal", 14, FontWeight.SemiBold));
        var (standard, own) = (new TextBox[7], new TextBox[7]);
        var difference = goals.OwnPerWeek - goals.ContractPerWeek;
        var sum = Look.Label(difference == 0 ? "Your goals add up to your standard hours." : $"Your goals add up to {Long(goals.OwnPerWeek)}, {Long(difference)} {(difference > 0 ? "more" : "less")} than your standard hours.", weight: FontWeight.SemiBold);
        Button same = null!;
        same = Look.Button("SameHours", "", () =>
        {
            var hours = week.First(m => m > 0);
            foreach (var i in Enumerable.Range(0, 7).Where(i => week[i] > 0))
                (week[i], standard[i].Text) = (hours, Duration(hours));
            Changed();
        });
        same.HorizontalAlignment = HorizontalAlignment.Left;
        void OfferSame()
        {
            same.IsVisible = week.Where(m => m > 0).Distinct().Count() > 1;
            same.Content = $"{Weekday[Math.Max(0, Array.FindIndex(week, m => m > 0))]}'s hours on every workday";
        }
        void Changed()
        {
            OfferSame();
            sum.IsVisible = false; // it is about what was saved
            foreach (var box in own)
                box.IsEnabled = false; // saving one would throw away what is typed in the other column
            AskSince([.. week]);
        }
        for (var i = 0; i < 7; i++)
        {
            var day = i;
            standard[day] = Box("Contract" + day, week[day] > 0 ? Duration(week[day]) : "", Weekday[day] + ", standard hours", t => ParseHours(t) is { } m and > 0 && Do(() => { week[day] = m; Changed(); }));
            own[day] = Box("Own" + day, week[day] > 0 ? Duration(goals.OwnFor(day)) : "", Weekday[day] + ", your goal", t => ParseHours(t) is { } m && Do(() => _tracker.SetGoals(Goals.WithOwn(day, m))));
            standard[day].IsEnabled = own[day].IsEnabled = week[day] > 0;
            Row(Check("Workday" + day, Weekday[day], week[day] > 0, on =>
            {
                week[day] = on ? usual : 0;
                standard[day].IsEnabled = on;
                standard[day].Text = on ? Duration(usual) : "";
                Changed();
            }), standard[day], own[day]);
        }
        OfferSame();
        var days = week.Count(m => m > 0);

        return ($"{Long(goals.ContractPerWeek)} a week, on {Words.Count(days, "day")}",
        [
            Title("Your week"), Hint("Standard hours are the ones in your contract. Your balance is measured against them. Your goal decides when it is time for Feierabend. Type 7:42 or 7.7."),
            table, same, _newContract,
            sum,
            Title("Break"), Hint("The break you need on long days. In Austria that is 30 minutes when you work more than 6 hours. Type 0 minutes for no break."),
            Setting("Needed when you work more than, in hours", Hours("BreakAfter", Duration(goals.BreakAfter), "Hours of work without a break", m => _tracker.SetGoals(Goals with { BreakAfter = m }), 150)),
            Setting("Minutes of break", Box("BreakMinutes", Text(goals.Break), "Minutes of break", t => Number(t, 0, 240) is { } n && Do(() => _tracker.SetGoals(Goals with { Break = n })))),
            Check("Remind", "Remind me when the break is due", _tracker.RemindOfBreak, _tracker.SetRemindOfBreak),
        ]);
    }

    /// <summary>New standard hours must not change the balance of earlier days by accident, so this asks from when they apply.</summary>
    private void AskSince(IReadOnlyList<int> week)
    {
        if (_tracker.StartingPoint.Date >= _tracker.Today)
        {
            _tracker.SetGoals(Goals.WithContract(week, null));
            return;
        }
        var from = new CalendarDatePicker { Name = "ContractFrom", SelectedDate = _tracker.Today.ToDateTime(TimeOnly.MinValue), MinWidth = 150 }.Say("From this day");
        _newContract.Children.Clear();
        _newContract.Children.Add(Look.Label($"From when do you work {Long(week.Sum())} a week, on {Words.Count(week.Count(m => m > 0), "day")}?", weight: FontWeight.SemiBold));
        _newContract.Children.Add(Look.Side(from,
            Look.Button("ContractFromDay", "From this day", () => _tracker.SetGoals(Goals.WithContract(week, DateOnly.FromDateTime(from.SelectedDate ?? _tracker.Clock))), true),
            Look.Button("ContractAlways", "For all days", () => _tracker.SetGoals(Goals.WithContract(week, null))),
            Look.Button("ContractCancel", "Cancel", _reset)));
        _newContract.IsVisible = true;
    }

    // Days off

    private (string, Control[]) DaysOff()
    {
        var goals = Goals;
        var state = Holidays.States.FirstOrDefault(s => s.Id == goals.State);
        var choice = new ComboBox { Name = "State", ItemsSource = new[] { "Not chosen" }.Concat(Holidays.States.Select(s => s.Name)).ToList(), SelectedIndex = state is null ? 0 : Holidays.States.ToList().IndexOf(state) + 1, MinWidth = 150, MinHeight = 38 }.Say("Your state");
        choice.SelectionChanged += (_, _) => _tracker.SetGoals(Goals.WithState(choice.SelectedIndex > 0 ? Holidays.States[choice.SelectedIndex - 1] : null));

        UniformGrid Days(Func<Holiday, bool> which) => new UniformGrid { Columns = 2, ColumnSpacing = 24 }.With(Holidays.All.Where(which).OrderBy(h => !h.CanBeHalf).ThenBy(h => h.Next(_tracker.Today)).Select(h =>
        {
            var next = h.Next(_tracker.Today);
            if (h.CanBeHalf)
                return (Control)new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { Look.Label($"{h.Name}, {next.ToString("d MMM", CultureInfo.InvariantCulture)}"), HalfChoice(h, () => Goals, g => _tracker.SetGoals(g), "Holiday_" + h.Id) } };
            var box = Check("Holiday_" + h.Id, h.Name, goals.Free.Contains(h.Id), on => _tracker.SetGoals(Goals.WithHoliday(h.Id, on)));
            var date = Look.Label(next.ToString("ddd d MMM", CultureInfo.InvariantCulture), 14, color: "Dim");
            Grid.SetColumn(date, 1);
            return (Control)new Grid { ColumnDefinitions = new("*,Auto"), Children = { box, date } };
        }));

        var perYear = Box("VacationPerYear", _tracker.VacationPerYear.ToString("0.##", CultureInfo.InvariantCulture), "Vacation days per year", t => DayCount(t) is { } d && Do(() => _tracker.SetVacationPerYear(d)));
        var month = new ComboBox { Name = "VacationMonth", ItemsSource = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToList(), SelectedIndex = _tracker.VacationMonth - 1, MinWidth = 150, MinHeight = 38 }.Say("New vacation days in");
        month.SelectionChanged += (_, _) => _tracker.SetVacationMonth(month.SelectedIndex + 1);

        List<Control> parts =
        [
            Title("Vacation"), Setting("Vacation days per year", perYear), Setting("New days are added at the start of", month),
            Title("Half days off"), Hint("Tick what your employer lets you take as half a day."),
            Look.Side(new[] { ("Vacation", AbsenceKind.Vacation), ("Sick days", AbsenceKind.Sick), ("Time off for overtime", AbsenceKind.TimeOff) }.Select(k =>
            {
                var box = Check("HalfDays" + k.Item2, k.Item1, _tracker.HalfDays.Contains(k.Item2), on => _tracker.SetHalfDays(k.Item2, on));
                box.Margin = new(0, 0, 24, 0);
                return (Control)box;
            })),
            Title("Public holidays in Austria"), Hint("Free by law for everyone. Take the tick away from a day you work. A change counts for past days, too, so it can move your balance."), Days(h => h.Kind == HolidayKind.Public),
            Title("Your state"), Hint("The day of your state is not free by law, but some employers give it. Tick it if yours does."), Setting("State", choice),
        ];
        if (state is not null)
            parts.Add(Days(h => state.Days.Contains(h.Id)));
        parts.AddRange([Title("24 and 31 December, Good Friday"), Hint("Not free by law, but many employers give them. With half a day free, only half of your hours count on that day."), Days(h => h.Kind == HolidayKind.Often)]);
        return ($"{Words.Count(goals.Free.Count, "holiday")} and {Words.Days(_tracker.VacationPerYear)} of vacation a year", [.. parts]);
    }

    /// <summary>Work, half a day free or a whole day free. Goes into the second column of its row.</summary>
    internal static ComboBox HalfChoice(Holiday h, Func<Goals> get, Action<Goals> set, string name)
    {
        var choice = new ComboBox { Name = name, ItemsSource = new[] { "Work", "Half day free", "Whole day free" }, SelectedIndex = !get().Free.Contains(h.Id) ? 0 : get().Half.Contains(h.Id) ? 1 : 2, MinWidth = 150, MinHeight = 38 }.Say(h.Name);
        Grid.SetColumn(choice, 1);
        choice.SelectionChanged += (_, _) => set(get().WithHoliday(h.Id, choice.SelectedIndex > 0, choice.SelectedIndex == 1));
        return choice;
    }

    // Balance

    private (string, Control[]) Start()
    {
        var (tracker, start) = (_tracker, _tracker.StartingPoint);
        var since = new CalendarDatePicker { Name = "StartDate", SelectedDate = start.Date.ToDateTime(TimeOnly.MinValue), MinWidth = 150 }.Say("Counting starts on");
        since.SelectedDateChanged += (_, _) => { if (since.SelectedDate is { } d && DateOnly.FromDateTime(d) != start.Date) tracker.SetStart(start with { Date = DateOnly.FromDateTime(d) }); };
        var balance = Box("StartBalance", start.Balance < 0 ? "-" + Duration(start.Balance) : Duration(start.Balance), "Balance on that day", t => ParseBalance(t) is { } m && Do(() => tracker.SetStart(start with { Balance = m })));
        var vacation = Box("StartVacation", start.Vacation.ToString("0.##", CultureInfo.InvariantCulture), "Vacation days left on that day", t => DayCount(t) is { } d && Do(() => tracker.SetStart(start with { Vacation = d })));
        return ($"Counted since {start.Date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}, starting with {Signed(start.Balance)}",
        [
            Title("Where counting starts"), Hint("Take the numbers from your old list. Everything after that day is counted for you."),
            Setting("Counting starts on", since), Setting("Balance on that day, in hours", balance), Setting("Vacation days left on that day", vacation),
            Hint("Was overtime paid out later? Use Correct balance on the balance page."),
        ]);
    }

    // Timer

    private (string, Control[]) Timer()
    {
        var tracker = _tracker;
        var bar = Cards(2, tracker.TaskbarOn, new[] { ("Time", "Smallest"), ("Project and time", ""), ("With Feierabend", ""), ("With balance", "Largest") }.Select((c, i) =>
        {
            var preview = TaskbarTimer.Parts(tracker, (TaskbarLayout)i, out _, out _);
            preview.HorizontalAlignment = HorizontalAlignment.Left;
            preview.Height = 40;
            return Choice("Taskbar_" + (TaskbarLayout)i, new Viewbox { Child = preview, StretchDirection = StretchDirection.DownOnly, Height = 40, HorizontalAlignment = HorizontalAlignment.Left }, c.Item1, c.Item2, () => tracker.SetTaskbar(true, (TaskbarLayout)i), (int)tracker.TaskbarLayout == i);
        }));
        var mini = Cards(3, tracker.MiniOn, new[] { ("Small", "Only what is running"), ("Medium", "With your projects"), ("Large", "With balance and vacation") }.Select((c, i) =>
            Choice("Mini_" + (MiniLayout)i, MiniPreview(i), c.Item1, c.Item2, () => tracker.SetMini(true, (MiniLayout)i), (int)tracker.MiniLayout == i)));
        return ($"Taskbar timer {(tracker.TaskbarOn ? "on" : "off")}, mini timer {(tracker.MiniOn ? "on" : "off")}",
        [
            Title("Timer in the taskbar"), Check("TaskbarOn", "Show the running time in the taskbar", tracker.TaskbarOn, on => tracker.SetTaskbar(on, tracker.TaskbarLayout)), bar,
            Title("Mini timer"), Hint("Opens when you click the time in the taskbar or the tray icon. Switched off, a click opens this window."),
            Check("MiniOn", "Use the mini timer", tracker.MiniOn, on => tracker.SetMini(on, tracker.MiniLayout)), mini,
        ]);
    }

    // Calendar

    private (string, Control[]) CalendarHours()
    {
        var p = _tracker.Preferences;
        TextBox Time(string name, int value, string label, Func<int, Preferences> with, Func<int, bool> fits) =>
            Box(name, Clock(value), label, t => Parse(t) is { } m && fits(m) && Do(() => _tracker.SetPreferences(with(m))));
        // Whole hours, at least four of them, so that there is something to draw in
        var from = Time("ShowFrom", p.ShowFrom, "Show the day from", m => p with { ShowFrom = m / 60 * 60 }, m => p.ShowTo - m / 60 * 60 >= 240);
        var to = Time("ShowTo", p.ShowTo, "Show the day until", m => p with { ShowTo = (m + 59) / 60 * 60 }, m => (m + 59) / 60 * 60 - p.ShowFrom >= 240);
        var step = new ComboBox { Name = "Step", ItemsSource = Preferences.Steps.Select(s => $"{s} minutes").ToList(), SelectedIndex = Math.Max(0, Array.IndexOf(Preferences.Steps, p.Step)), MinWidth = 150, MinHeight = 38 }.Say("Drawing snaps to");
        step.SelectionChanged += (_, _) => _tracker.SetPreferences(p with { Step = Preferences.Steps[step.SelectedIndex] });
        return ($"Days are shown from {Clock(p.ShowFrom)} to {Clock(p.ShowTo)}",
        [
            Title("What a day shows"), Hint("Work outside of these hours is always shown, too."),
            Setting("From", from), Setting("Until", to), Setting("Drawing with the mouse snaps to", step),
            Title("Days that are filled in for you"), Hint("Used when you fill a week in What if, and when a missing break is added."),
            Setting("You usually start at", Time("UsualStart", p.UsualStart, "Usual start", m => p with { UsualStart = m }, m => m < Day.Length)),
            Setting("You usually take your break at", Time("UsualBreak", p.UsualBreak, "Usual break", m => p with { UsualBreak = m }, m => m < Day.Length)),
        ]);
    }

    // Other programs

    private (string, Control[]) Programs(ApiServer api, DeckLink deck)
    {
        var import = Look.Button("Import", "Import from Toggl", () => { if (TopLevel.GetTopLevel(this) is Window w) _ = new ImportWindow(_tracker).ShowDialog(w); });
        import.HorizontalAlignment = HorizontalAlignment.Left;
        var summary = (deck.Enabled, api.Enabled) switch
        {
            (true, true) => "Your deck and other programs can use Feierabend",
            (true, false) => "Only your deck can use Feierabend",
            (false, true) => "Other programs can read your hours",
            _ => "No other program can read your hours",
        };
        return (summary,
        [
            Title("Dockhand"), Hint("Keys on your deck to clock in and out, take a break and switch projects. They also show your day, balance and vacation."), new DeckSettings(deck),
            Title("Export interface"), Hint("Lets other programs on this computer read your times, such as a helper that enters them somewhere else."), Interface(api),
            Title("Move over from Toggl"), import,
        ]);
    }

    // App

    private (string, Control[]) AppItself(Action setUp)
    {
        var themes = new ComboBox { Name = "Theme", ItemsSource = new[] { "Like Windows", "Light", "Dark" }, SelectedIndex = (int)_tracker.Preferences.Theme, MinWidth = 150, MinHeight = 38 }.Say("Colours");
        themes.SelectionChanged += (_, _) => _tracker.SetPreferences(_tracker.Preferences with { Theme = (Theme)themes.SelectedIndex });
        var autostart = Check("Autostart", "Start with Windows", Autostart.On, on => Autostart.On = on);
        autostart.IsVisible = Autostart.Available;
        var lively = new ComboBox { Name = "Liveliness", ItemsSource = new[] { "Off", "Calm", "Normal", "Party" }, SelectedIndex = (int)_tracker.Preferences.Liveliness, MinWidth = 150, MinHeight = 38 }.Say("How lively");
        lively.SelectionChanged += (_, _) => _tracker.SetPreferences(_tracker.Preferences with { Liveliness = (Liveliness)lively.SelectedIndex });
        var show = Look.Button("ShowReward", "Show me", () => new RewardPopup(RewardPopup.Example(_tracker), _tracker.Preferences.Liveliness).Show());
        (show.HorizontalAlignment, show.IsVisible) = (HorizontalAlignment.Left, _tracker.Preferences.Liveliness != Liveliness.Off);
        var again = Look.Button("SetUpAgain", "Go through it again", setUp);
        again.HorizontalAlignment = HorizontalAlignment.Left;
        return ($"Feierabend {typeof(Program).Assembly.GetName().Version?.ToString(3)}",
        [
            Setting("Colours", themes), autostart,
            Title("Small rewards"), Hint("A little sunset when you clock out, and a short note when you reach your goal, get back into the plus, clock in or finish your break."),
            Setting("How lively", lively), show,
            Title("First start"), Hint("Goes through hours, balance, vacation and projects once more. Nothing changes until the end."), again,
            Title("Your data"), Hint($"Your times and a backup copy for each of the last {Store.BackupsKept} days are in {Program.DataFolder}"),
        ]);
    }

    private static bool Do(Action change)
    {
        change();
        return true;
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
    private static int? Number(string? text, int low, int high) => int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= low && n <= high ? n : null;
    private static TextBlock Hint(string text) => Look.Label(text, 14, color: "Dim");

    private static decimal? DayCount(string? text) => decimal.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) && d <= 400 ? d : null;

    private static Grid Setting(string text, Control field) => Look.Line(Look.Label(text), field);

    private static UniformGrid Cards(int columns, bool on, IEnumerable<Control> cards) =>
        new UniformGrid { Columns = columns, ColumnSpacing = 10, RowSpacing = 10, IsEnabled = on, Opacity = on ? 1 : .45 }.With(cards);

    private static Button Choice(string name, Control preview, string title, string text, Action click, bool selected)
    {
        var texts = Look.Stack(1, preview, Look.Label(title, weight: FontWeight.Bold));
        preview.Margin = new(0, 0, 0, 8);
        if (text.Length > 0)
            texts.Children.Add(Look.Label(text, 14, color: "Dim"));
        return Look.Card(name, texts, click, selected).Say(selected ? title + ", chosen" : title);
    }

    private static Border MiniPreview(int size)
    {
        var parts = Look.Stack(4, new Border { Height = 15, Background = Look.Paint(Look.Palette[0]) });
        for (var i = 0; i < 3 && size > 0; i++)
            parts.Children.Add(new Border { Height = 5, Margin = new(7, 0), CornerRadius = new(2), Opacity = .45 }.Paint(Border.BackgroundProperty, "Dim"));
        if (size == 2)
            parts.Children.Add(new Border { Height = 9, Margin = new(7, 0), CornerRadius = new(2), Background = Look.Available });
        return new Border { Width = 84, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new(7), ClipToBounds = true, BorderThickness = new(1), Padding = new(0, 0, 0, 5), Child = parts }
            .Paint(Border.BackgroundProperty, "Side").Paint(Border.BorderBrushProperty, "Line");
    }

    private StackPanel Interface(ApiServer api)
    {
        var on = Check("Api", "Other programs can read my hours", api.Enabled, api.SetEnabled);
        var body = Look.Stack(8, on);
        if (!api.Enabled)
            return body;
        if (api.Problem is { } problem)
            body.Children.Add(Look.Label(problem, 14, FontWeight.SemiBold, "Hot"));
        var address = new TextBox { Name = "ApiAddress", Text = $"http://127.0.0.1:{(api.Port == 0 ? ApiServer.DefaultPort : api.Port)}", IsReadOnly = true, Width = 320, HorizontalAlignment = HorizontalAlignment.Left }.Say("Address");
        var key = new TextBox { Name = "ApiKey", Text = api.Key, IsReadOnly = true, PasswordChar = '•', Width = 320 }.Say("Key");
        Button copy = null!;
        copy = Look.Button("CopyKey", "Copy key", async () =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(api.Key);
                copy.Content = "Copied";
            }
        });
        body.Children.Add(address);
        body.Children.Add(Look.Side(key, copy, Look.Button("NewKey", "New key", api.NewKey).Say("The old key stops working")));
        return body;
    }

    private static TextBlock Title(string text)
    {
        var title = Look.Label(text, 16, FontWeight.Bold);
        title.Margin = new(0, 14, 0, 0);
        return title;
    }

    private TextBox Hours(string name, string value, string label, Action<int> change, double width)
    {
        var box = Box(name, value, label, text =>
        {
            if (ParseHours(text) is not { } minutes)
                return false;
            change(minutes);
            return true;
        });
        box.Width = width;
        return box;
    }

    /// <summary>Saves when you leave the field or press Enter. Something that can't be read goes back to what it was.</summary>
    private static TextBox Box(string name, string value, string label, Func<string?, bool> save)
    {
        var box = new TextBox { Name = name, Text = value, Width = 150, MinWidth = 0, MaxLength = 8 }.Say(label);
        var saved = value;
        void Save()
        {
            if (box.Text == saved)
                return;
            if (save(box.Text))
                saved = box.Text;
            else
                box.Text = saved;
        }
        box.LostFocus += (_, _) => Save();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        return box;
    }

    private static CheckBox Check(string name, string text, bool on, Action<bool> change)
    {
        var box = new CheckBox { Name = name, Content = text, IsChecked = on };
        box.IsCheckedChanged += (_, _) => change(box.IsChecked == true);
        return box;
    }
}
