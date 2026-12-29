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
using static Feierabend.Core.Texts;

namespace Feierabend;

internal sealed class SettingsView : UserControl
{
    /// <summary>The sections, in the order of the tabs.</summary>
    private static (string Name, string Title)[] Sections => [("Hours", T("Work hours", "Arbeitszeit")), ("DaysOff", T("Days off", "Freie Tage")), ("Reminders", T("Reminders", "Erinnerungen")), ("Display", T("Display", "Anzeige")), ("App", "App")];
    private static IReadOnlyList<string> Weekday => Days;
    private readonly Tracker _tracker;
    private readonly DeckLink _deck;
    private RewardPopup? _example;
    private readonly StackPanel _newContract = new() { Spacing = 8, IsVisible = false };
    private readonly Action _reset;

    public SettingsView(Tracker tracker, DeckLink deck, Presence presence, Action setUp, string section, Action<string> show, Updates? updates = null)
    {
        (_tracker, _deck) = (tracker, deck);
        _reset = () => show(section);
        var tabs = new WrapPanel { ItemSpacing = 26 }.With(Sections.Select(s =>
        {
            var on = s.Name == section;
            var tab = Look.Quiet("Section_" + s.Name, s.Title, () => show(s.Name), on ? "Ink" : "Dim");
            (tab.Padding, tab.CornerRadius, tab.BorderThickness, tab.MinHeight) = (new(0, 4), default, new(0, 0, 0, 2), 42);
            tab.Resources["ButtonBackgroundPointerOver"] = tab.Resources["ButtonBackgroundPressed"] = Brushes.Transparent;
            foreach (var state in new[] { "PointerOver", "Pressed" })
                tab.Resources["ButtonBorderBrush" + state] = on ? Orange : Brushes.Transparent;
            tab.BorderBrush = on ? Orange : Brushes.Transparent;
            if (on)
                tab.Say(s.Title + T(", open", ", offen"));
            return tab;
        }));
        var line = new Border { BorderThickness = new(0, 0, 0, 1), Margin = new(0, 0, 0, 8), Child = tabs }.Paint(Border.BorderBrushProperty, "Line");
        var body = Look.Stack(10, [Look.Heading(T("Settings", "Einstellungen"), 24), line, .. section switch
        {
            "DaysOff" => DaysOff(),
            "Reminders" => Reminders(presence),
            "Display" => Display(),
            "App" => AppItself(deck, setUp, updates),
            _ => WorkHours(),
        }]);
        body.MaxWidth = 680;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        body.Margin = new(28, 22);
        Content = body;
    }

    private static readonly IBrush Orange = Look.Paint("#F0603F");
    private Goals Goals => _tracker.Goals;

    // Work hours

    private Control[] WorkHours()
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
        Row(Look.Label(T("Workday", "Arbeitstag"), 14, FontWeight.Medium), Look.Label(T("Standard hours", "Sollzeit"), 14, FontWeight.Medium), Look.Label(T("Your goal", "Dein Ziel"), 14, FontWeight.Medium));
        var (standard, own) = (new TextBox[7], new TextBox[7]);
        var difference = goals.OwnPerWeek - goals.ContractPerWeek;
        var sum = Hint(difference == 0 ? T("Your goals add up to your standard hours.", "Deine Ziele ergeben zusammen deine Sollzeit.") : T($"Your goals add up to {Long(goals.OwnPerWeek)}, {Long(difference)} {(difference > 0 ? "more" : "less")} than your standard hours.", $"Deine Ziele ergeben {Long(goals.OwnPerWeek)}, das sind {Long(difference)} {(difference > 0 ? "mehr" : "weniger")} als deine Sollzeit."));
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
            same.Content = Weekday[Math.Max(0, Array.FindIndex(week, m => m > 0))] is var day0 && German ? $"Zeiten vom {day0} für alle Arbeitstage" : $"{day0}'s hours on every workday";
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
            standard[day] = Box("Contract" + day, week[day] > 0 ? Duration(week[day]) : "", Weekday[day] + T(", standard hours", ", Sollzeit"), t => ParseHours(t) is { } m and > 0 && Do(() => { week[day] = m; Changed(); }));
            own[day] = Box("Own" + day, week[day] > 0 ? Duration(goals.OwnFor(day)) : "", Weekday[day] + T(", your goal", ", dein Ziel"), t => ParseHours(t) is { } m && Do(() => _tracker.SetGoals(Goals.WithOwn(day, m))));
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
        return
        [
            table, same, _newContract,
            Hint(T("Standard hours decide your balance, your goal decides Feierabend.", "Die Sollzeit bestimmt deinen Saldo, dein Ziel den Feierabend.")), sum,
            Title(T("Break", "Pause")), Hint(T("In Austria 30 minutes when you work more than 6 hours. Type 0 for none.", "In Österreich 30 Minuten bei mehr als 6 Stunden Arbeit. Mit 0 brauchst du keine.")),
            Setting(T("Needed when you work more than, in hours", "Nötig bei mehr als so vielen Stunden Arbeit"), Hours("BreakAfter", Duration(goals.BreakAfter), T("Hours of work without a break", "Stunden Arbeit ohne Pause"), m => _tracker.SetGoals(Goals with { BreakAfter = m }), 150)),
            Setting(T("Minutes of break", "Minuten Pause"), Box("BreakMinutes", Text(goals.Break), T("Minutes of break", "Minuten Pause"), t => Number(t, 0, 240) is { } n && Do(() => _tracker.SetGoals(Goals with { Break = n })))),
            .. UsualDay(),
            .. Start(),
        ];
    }

    /// <summary>New standard hours must not change the balance of earlier days by accident, so this asks from when they apply.</summary>
    private void AskSince(IReadOnlyList<int> week)
    {
        if (_tracker.StartingPoint.Date >= _tracker.Today)
        {
            _tracker.SetGoals(Goals.WithContract(week, null));
            return;
        }
        var from = Look.DateField("ContractFrom", _tracker.Today).Say(T("From this day", "Ab diesem Tag"));
        _newContract.Children.Clear();
        _newContract.Children.Add(Look.Label(T($"From when do you work {Long(week.Sum())} a week, {Words.OnDays(week.Count(m => m > 0))}?", $"Ab wann arbeitest du {Long(week.Sum())} pro Woche, {Words.OnDays(week.Count(m => m > 0))}?"), weight: FontWeight.Medium));
        _newContract.Children.Add(Look.Side(from,
            Look.Button("ContractFromDay", T("From this day", "Ab diesem Tag"), () => _tracker.SetGoals(Goals.WithContract(week, DateOnly.FromDateTime(from.SelectedDate ?? _tracker.Clock))), true),
            Look.Button("ContractAlways", T("For all days", "Für alle Tage"), () => _tracker.SetGoals(Goals.WithContract(week, null))),
            Look.Button("ContractCancel", T("Cancel", "Abbrechen"), _reset)));
        _newContract.IsVisible = true;
    }

    // Days off

    private Control[] DaysOff()
    {
        var goals = Goals;
        var state = Holidays.States.FirstOrDefault(s => s.Id == goals.State);
        var choice = new ComboBox { Name = "State", ItemsSource = new[] { T("Not chosen", "Nicht gewählt") }.Concat(Holidays.States.Select(s => s.Name)).ToList(), SelectedIndex = state is null ? 0 : Holidays.States.ToList().IndexOf(state) + 1, MinWidth = 150, MinHeight = 38 }.Say(T("Your state", "Dein Bundesland"));
        choice.SelectionChanged += (_, _) => _tracker.SetGoals(Goals.WithState(choice.SelectedIndex > 0 ? Holidays.States[choice.SelectedIndex - 1] : null));

        UniformGrid Days(Func<Holiday, bool> which) => new UniformGrid { Columns = 2, ColumnSpacing = 24 }.With(Holidays.All.Where(which).OrderBy(h => !h.CanBeHalf).ThenBy(h => h.Next(_tracker.Today)).Select(h =>
        {
            var next = h.Next(_tracker.Today);
            if (h.CanBeHalf)
                return (Control)new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { Look.Label($"{h.Name}, {next.In("d MMM")}"), HalfChoice(h, () => Goals, g => _tracker.SetGoals(g), "Holiday_" + h.Id) } };
            var box = Check("Holiday_" + h.Id, h.Name, goals.Free.Contains(h.Id), on => _tracker.SetGoals(Goals.WithHoliday(h.Id, on)));
            var date = Look.Label(next.In("ddd d MMM"), 14, color: "Dim");
            Grid.SetColumn(date, 1);
            return (Control)new Grid { ColumnDefinitions = new("*,Auto"), Children = { box, date } };
        }));

        var perYear = Box("VacationPerYear", _tracker.VacationPerYear.ToString("0.##", Culture), T("Vacation days per year", "Urlaubstage pro Jahr"), t => DayCount(t) is { } d && Do(() => _tracker.SetVacationPerYear(d)));
        var month = new ComboBox { Name = "VacationMonth", ItemsSource = Culture.DateTimeFormat.MonthNames.Take(12).ToList(), SelectedIndex = _tracker.VacationMonth - 1, MinWidth = 150, MinHeight = 38 }.Say(T("New vacation days in", "Neue Urlaubstage im"));
        month.SelectionChanged += (_, _) => _tracker.SetVacationMonth(month.SelectedIndex + 1);

        List<Control> parts =
        [
            Title(T("Vacation", "Urlaub")), Setting(T("Vacation days per year", "Urlaubstage pro Jahr"), perYear), Setting(T("New days are added at the start of", "Neue Tage kommen dazu am Anfang vom"), month),
            Title(T("Half days off", "Halbe freie Tage")), Hint(T("Tick what your employer lets you take as half a day.", "Hak an, was du bei deinem Arbeitgeber auch halbtags nehmen kannst.")),
            Look.Side(new[] { (T("Vacation", "Urlaub"), AbsenceKind.Vacation), (T("Sick days", "Krankenstand"), AbsenceKind.Sick), (T("Time off for overtime", "Zeitausgleich"), AbsenceKind.TimeOff) }.Select(k =>
            {
                var box = Check("HalfDays" + k.Item2, k.Item1, _tracker.HalfDays.Contains(k.Item2), on => _tracker.SetHalfDays(k.Item2, on));
                box.Margin = new(0, 0, 24, 0);
                return (Control)box;
            })),
            Title(T("Public holidays in Austria", "Feiertage in Österreich")), Hint(T("Free by law for everyone. Take the tick away from a day you work. A change counts for past days, too, so it can move your balance.", "Für alle gesetzlich frei. Nimm das Häkchen weg, wenn du an dem Tag arbeitest. Das gilt auch für vergangene Tage und kann deinen Saldo ändern.")), Days(h => h.Kind == HolidayKind.Public),
            Title(T("Your state", "Dein Bundesland")), Hint(T("The day of your state is not free by law, but some employers give it. Tick it if yours does.", "Der Landesfeiertag ist nicht gesetzlich frei, aber manche Arbeitgeber geben ihn. Hak ihn an, wenn deiner das tut.")), Setting(T("State", "Bundesland"), choice),
        ];
        if (state is not null)
            parts.Add(Days(h => state.Days.Contains(h.Id)));
        parts.AddRange([Title(T("24 and 31 December, Good Friday", "24. und 31. Dezember, Karfreitag")), Hint(T("Not free by law, but many employers give them. With half a day free, only half of your hours count on that day.", "Nicht gesetzlich frei, aber viele Arbeitgeber geben sie. Bei einem halben freien Tag zählt nur die halbe Sollzeit.")), Days(h => h.Kind == HolidayKind.Often)]);
        return [.. parts];
    }

    /// <summary>Work, half a day free or a whole day free. Goes into the second column of its row.</summary>
    internal static ComboBox HalfChoice(Holiday h, Func<Goals> get, Action<Goals> set, string name)
    {
        var choice = new ComboBox { Name = name, ItemsSource = new[] { T("Work", "Arbeit"), T("Half day free", "Halber Tag frei"), T("Whole day free", "Ganzer Tag frei") }, SelectedIndex = !get().Free.Contains(h.Id) ? 0 : get().Half.Contains(h.Id) ? 1 : 2, MinWidth = 150, MinHeight = 38 }.Say(h.Name);
        Grid.SetColumn(choice, 1);
        choice.SelectionChanged += (_, _) => set(get().WithHoliday(h.Id, choice.SelectedIndex > 0, choice.SelectedIndex == 1));
        return choice;
    }

    // Balance

    private Control[] Start()
    {
        var (tracker, start) = (_tracker, _tracker.StartingPoint);
        var since = Look.DateField("StartDate", start.Date).Say(T("Counting starts on", "Gezählt wird ab"));
        since.SelectedDateChanged += (_, _) => { if (since.SelectedDate is { } d && DateOnly.FromDateTime(d) != start.Date) tracker.SetStart(start with { Date = DateOnly.FromDateTime(d) }); };
        var balance = Box("StartBalance", start.Balance < 0 ? "-" + Duration(start.Balance) : Duration(start.Balance), T("Balance on that day", "Saldo an dem Tag"), t => ParseBalance(t) is { } m && Do(() => tracker.SetStart(start with { Balance = m })));
        var vacation = Box("StartVacation", start.Vacation.ToString("0.##", Culture), T("Vacation days left on that day", "Offene Urlaubstage an dem Tag"), t => DayCount(t) is { } d && Do(() => tracker.SetStart(start with { Vacation = d })));
        return
        [
            Title(T("Where counting starts", "Wo das Zählen beginnt")), Hint(T("Take the numbers from your old list. Everything after that day is counted for you.", "Nimm die Zahlen aus deiner alten Liste. Alles nach diesem Tag wird für dich gezählt.")),
            Setting(T("Counting starts on", "Gezählt wird ab"), since), Setting(T("Balance on that day, in hours", "Saldo an dem Tag, in Stunden"), balance), Setting(T("Vacation days left on that day", "Offene Urlaubstage an dem Tag"), vacation),
            Hint(T("Was overtime paid out later? Use Correct balance in the calendar, under Month.", "Wurden später Überstunden ausbezahlt? Nimm „Saldo korrigieren“ im Kalender unter Monat.")),
        ];
    }

    // Reminders

    private Control[] Reminders(Presence presence)
    {
        var minutes = new ComboBox { Name = "AwayMinutes", ItemsSource = Presence.Lengths.Select(Long).ToList(), SelectedIndex = Math.Max(0, Array.IndexOf(Presence.Lengths, presence.AtLeast)), MinWidth = 150, MinHeight = 38, IsEnabled = presence.AskAway }.Say(T("Away for at least", "Mindestens so lange weg"));
        minutes.SelectionChanged += (_, _) => presence.SetAtLeast(Presence.Lengths[minutes.SelectedIndex]);
        var lively = new ComboBox { Name = "Liveliness", ItemsSource = new[] { T("Off", "Aus"), T("Calm", "Ruhig"), "Normal", T("Party", "Party") }, SelectedIndex = (int)_tracker.Preferences.Liveliness, MinWidth = 150, MinHeight = 38 }.Say(T("How lively", "Wie lebhaft"));
        lively.SelectionChanged += (_, _) => _tracker.SetPreferences(_tracker.Preferences with { Liveliness = (Liveliness)lively.SelectedIndex });
        var show = Look.Button("ShowReward", T("Show me", "Zeig mal"), () =>
        {
            _example?.Close();
            _example = RewardPopup.For(RewardPopup.Example(_tracker), _tracker, _deck);
            _example.Show();
        });
        show.IsVisible = _tracker.Preferences.Liveliness != Liveliness.Off;
        return
        [
            Check("Remind", T("Remind me when the break is due", "Erinnere mich, wenn die Pause fällig ist"), _tracker.RemindOfBreak, _tracker.SetRemindOfBreak),
            Check("RemindExport", T("Show the export page when I clock out on an export day", "Zeig mir den Export, wenn ich an einem Exporttag ausstemple"), _tracker.RemindOfExport, _tracker.SetRemindOfExport),
            Title(T("When I come back", "Wenn ich zurückkomme")), Hint(T("Feierabend notices when the screen is locked, nothing else. It asks and never changes a time by itself.", "Feierabend merkt nur, wann der Bildschirm gesperrt ist. Es fragt nach und ändert nie von selbst eine Zeit.")),
            Check("AskAway", T("Ask what it was after the screen was locked", "Frag mich, was war, wenn der Bildschirm gesperrt war"), presence.AskAway, presence.SetAskAway),
            Setting(T("Away for at least", "Mindestens so lange weg"), minutes),
            Check("AskClockIn", T("Ask when I forgot to clock in", "Frag nach, wenn ich nicht eingestempelt habe"), presence.AskClockIn, presence.SetAskClockIn),
            Check("AskClockOut", T("Suggest a time when I forgot to clock out", "Schlag eine Zeit vor, wenn ich nicht ausgestempelt habe"), presence.AskClockOut, presence.SetAskClockOut),
            Title(T("Small rewards", "Kleine Belohnungen")), Hint(T("A little sunset when you clock out, and a short note at nice moments in between.", "Ein kleiner Sonnenuntergang beim Ausstempeln und ein kurzer Hinweis bei schönen Momenten dazwischen.")),
            Setting(T("How lively", "Wie lebhaft"), Look.Side(show, lively)),
        ];
    }

    // Display

    private Control[] Display()
    {
        var themes = new ComboBox { Name = "Theme", ItemsSource = new[] { T("Like the system", "Wie das System"), T("Light", "Hell"), T("Dark", "Dunkel") }, SelectedIndex = (int)_tracker.Preferences.Theme, MinWidth = 150, MinHeight = 38 }.Say(T("Colours", "Farben"));
        themes.SelectionChanged += (_, _) => _tracker.SetPreferences(_tracker.Preferences with { Theme = (Theme)themes.SelectedIndex });
        var languages = new ComboBox { Name = "Language", ItemsSource = new[] { T("Like the system", "Wie das System"), "English", "Deutsch" }, SelectedIndex = (int)_tracker.Preferences.Language, MinWidth = 150, MinHeight = 38 }.Say(T("Language", "Sprache"));
        languages.SelectionChanged += (_, _) => _tracker.SetPreferences(_tracker.Preferences with { Language = (Language)languages.SelectedIndex });
        return [Setting(T("Language", "Sprache"), languages), Setting(T("Colours", "Farben"), themes), .. Timer(), .. CalendarHours()];
    }

    private Control[] Timer()
    {
        var tracker = _tracker;
        var bar = Cards(2, tracker.TaskbarOn, new[] { (T("Time", "Zeit"), T("Smallest", "Am kleinsten")), (T("Project and time", "Projekt und Zeit"), ""), (T("With Feierabend", "Mit Feierabend"), ""), (T("With balance", "Mit Saldo"), T("Largest", "Am größten")) }.Select((c, i) =>
        {
            Control preview = LinuxTray.ShowsText ? Look.Label(Words.Panel(tracker, (TaskbarLayout)i) is { Length: > 0 } text ? text : "–", 14, FontWeight.Medium) : TaskbarTimer.Parts(tracker, (TaskbarLayout)i, out _, out _);
            preview.HorizontalAlignment = HorizontalAlignment.Left;
            preview.Height = 40;
            return Choice("Taskbar_" + (TaskbarLayout)i, new Viewbox { Child = preview, StretchDirection = StretchDirection.DownOnly, Height = 40, HorizontalAlignment = HorizontalAlignment.Left }, c.Item1, c.Item2, () => tracker.SetTaskbar(true, (TaskbarLayout)i), (int)tracker.TaskbarLayout == i);
        }));
        var mini = Cards(3, tracker.MiniOn, new[] { (T("Small", "Klein"), T("Only what is running", "Nur was gerade läuft")), (T("Medium", "Mittel"), T("With your projects", "Mit deinen Projekten")), (T("Large", "Groß"), T("With balance and vacation", "Mit Saldo und Urlaub")) }.Select((c, i) =>
            Choice("Mini_" + (MiniLayout)i, MiniPreview(i), c.Item1, c.Item2, () => tracker.SetMini(true, (MiniLayout)i), (int)tracker.MiniLayout == i)));
        Control[] miniTimer =
        [
            Title(T("Mini timer", "Mini-Timer")),
            Hint(TaskbarTimer.Available
                ? T("Opens when you click the time in the taskbar or the tray icon. Switched off, a click opens this window.", "Öffnet sich, wenn du auf die Zeit in der Taskleiste oder das Symbol daneben klickst. Ausgeschaltet öffnet ein Klick dieses Fenster.")
                : T("Opens when you click the tray icon. In GNOME, double-click or middle-click it. It is in the icon's menu, too.", "Öffnet sich, wenn du auf das Symbol neben der Uhr klickst. In GNOME mit einem Doppelklick oder der mittleren Maustaste. Er steht auch im Menü des Symbols.")),
            Check("MiniOn", T("Use the mini timer", "Mini-Timer verwenden"), tracker.MiniOn, on => tracker.SetMini(on, tracker.MiniLayout)), mini,
        ];
        if (LinuxTray.ShowsText)
            return
            [
                Title(T("Time in the top bar", "Zeit in der oberen Leiste")), Check("TaskbarOn", T("Show the running time next to the tray icon", "Laufende Zeit neben dem Symbol zeigen"), tracker.TaskbarOn, on => tracker.SetTaskbar(on, tracker.TaskbarLayout)), bar,
                .. miniTimer,
            ];
        if (!TaskbarTimer.Available)
            return miniTimer;
        return
        [
            Title(T("Timer in the taskbar", "Timer in der Taskleiste")), Check("TaskbarOn", T("Show the running time in the taskbar", "Laufende Zeit in der Taskleiste zeigen"), tracker.TaskbarOn, on => tracker.SetTaskbar(on, tracker.TaskbarLayout)), bar,
            .. miniTimer,
        ];
    }

    // Calendar

    private Control[] CalendarHours()
    {
        var p = _tracker.Preferences;
        // Whole hours, at least four of them, so that there is something to draw in
        var from = Time("ShowFrom", p.ShowFrom, T("Show the day from", "Den Tag zeigen ab"), m => p with { ShowFrom = m / 60 * 60 }, m => p.ShowTo - m / 60 * 60 >= 240);
        var to = Time("ShowTo", p.ShowTo, T("Show the day until", "Den Tag zeigen bis"), m => p with { ShowTo = (m + 59) / 60 * 60 }, m => (m + 59) / 60 * 60 - p.ShowFrom >= 240);
        var step = new ComboBox { Name = "Step", ItemsSource = Preferences.Steps.Select(s => T($"{s} minutes", $"{s} Minuten")).ToList(), SelectedIndex = Math.Max(0, Array.IndexOf(Preferences.Steps, p.Step)), MinWidth = 150, MinHeight = 38 }.Say(T("Drawing snaps to", "Zeichnen rastet ein auf"));
        step.SelectionChanged += (_, _) => _tracker.SetPreferences(p with { Step = Preferences.Steps[step.SelectedIndex] });
        return
        [
            Title(T("What a day shows", "Was ein Tag zeigt")), Hint(T("Work outside of these hours is always shown, too.", "Arbeit außerhalb dieser Zeiten siehst du trotzdem immer.")),
            Setting(T("From", "Von"), from), Setting(T("Until", "Bis"), to), Setting(T("Drawing with the mouse snaps to", "Zeichnen mit der Maus rastet ein auf"), step),
        ];
    }

    private TextBox Time(string name, int value, string label, Func<int, Preferences> with, Func<int, bool> fits) =>
        Box(name, Clock(value), label, t => Parse(t) is { } m && fits(m) && Do(() => _tracker.SetPreferences(with(m))));

    private Control[] UsualDay()
    {
        var p = _tracker.Preferences;
        return
        [
            Title(T("Days that are filled in for you", "Tage, die für dich ausgefüllt werden")), Hint(T("Used when you fill a week in What if, and when a missing break is added.", "Gilt für die Wochen in „Was wäre wenn“ und wenn eine fehlende Pause eingetragen wird.")),
            Setting(T("You usually start at", "Du beginnst meistens um"), Time("UsualStart", p.UsualStart, T("Usual start", "Üblicher Beginn"), m => p with { UsualStart = m }, m => m < Day.Length)),
            Setting(T("You usually take your break at", "Du machst meistens Pause um"), Time("UsualBreak", p.UsualBreak, T("Usual break", "Übliche Pause"), m => p with { UsualBreak = m }, m => m < Day.Length)),
        ];
    }

    // App

    private Control[] AppItself(DeckLink deck, Action setUp, Updates? updates)
    {
        var import = Look.Button("Import", T("Import from Toggl", "Aus Toggl importieren"), () => { if (TopLevel.GetTopLevel(this) is Window w) _ = new ImportWindow(_tracker).ShowDialog(w); });
        var autostart = Check("Autostart", T("Start when I sign in", "Beim Anmelden starten"), Autostart.On, on => Autostart.On = on);
        autostart.IsVisible = Autostart.Available;
        var again = Look.Button("SetUpAgain", T("Open", "Öffnen"), setUp);
        return
        [
            autostart,
            Check("HeliOn", T("Heli the otter lives on the meadow of your day", "Heli, der Otter, wohnt auf der Wiese deines Tages"), _tracker.HeliOn, _tracker.SetHeli),
            Title("Dockhand"), Hint(T("Keys on your deck to clock in and out, take a break and switch projects. They also show your day, balance and vacation.", "Tasten auf deinem Deck zum Ein- und Ausstempeln, für Pausen und zum Wechseln der Projekte. Sie zeigen auch deinen Tag, Saldo und Urlaub.")), new DeckSettings(deck),
            Title(T("Together with Dockhand", "Gemeinsam mit Dockhand")), new TogetherSettings(deck),
            Title(T("More", "Mehr")),
            Setting(T("Move over from Toggl", "Von Toggl umsteigen"), import),
            Setting(T("Go through the first start again", "Den ersten Start noch einmal durchgehen"), again),
            Title(T("Your data", "Deine Daten")), Hint(T($"Your times and a backup copy for each of the last {Store.BackupsKept} days are in {Program.DataFolder}", $"Deine Zeiten und je eine Sicherung der letzten {Store.BackupsKept} Tage liegen in {Program.DataFolder}")),
            .. App.BackupProblem is { } problem ? new[] { (Control)Look.Label(T($"The last backup didn’t work: {problem}", $"Die letzte Sicherung hat nicht geklappt: {problem}"), 14, color: "Hot") } : [],
            .. updates is null ? new[] { (Control)Hint($"Feierabend {Program.Version.ToString(3)}") } :
            [
                Title(T("New versions", "Neue Versionen")),
                new UpdateSetting(updates, NewVersions.In(_tracker), (text, on, set) => Check("LookForVersions", text, on, set), (name, text, click) => Look.Button(name, text, click)),
            ],
            new MadeByOtters(NewVersions.In(_tracker)),
        ];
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
        var texts = Look.Stack(1, preview, Look.Label(title, weight: FontWeight.Medium));
        preview.Margin = new(0, 0, 0, 8);
        if (text.Length > 0)
            texts.Children.Add(Look.Label(text, 14, color: "Dim"));
        return Look.Card(name, texts, click, selected).Say(selected ? title + T(", chosen", ", gewählt") : title);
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

    private static TextBlock Title(string text)
    {
        var title = Look.Label(text, 16, FontWeight.Medium);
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
