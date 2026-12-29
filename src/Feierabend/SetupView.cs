using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Feierabend.Core;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// The first start: a welcome, three questions and a summary. The sun moves on with each of them, and next to the questions
/// you see what the answers do. It fills the whole window and saves everything at the end.
/// </summary>
internal sealed class SetupView : UserControl
{
    private const int Welcome = 0, Hours = 1, Numbers = 2, Projects = 3, Summary = 4;
    /// <summary>Where the sun is at each step, see <see cref="Landscape"/>.</summary>
    private static readonly double[] Sun = [.05, .3, .42, .75, .91];

    private readonly Tracker _tracker;
    private readonly Setup _setup;
    private readonly Action? _cancel;
    private Action _done;
    private readonly ContentControl _preview = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private int _step;
    /// <summary>1 for overtime, -1 for missing hours, 0 for a start at zero.</summary>
    private int _sign;
    private bool _differs, _ownDiffers;
    private bool _autostart;
    private bool _heli;
    /// <summary>Dockhand introduced Helpmut already, so he is short about it and comes small.</summary>
    private bool _withDockmar;

    /// <param name="cancel">Leaves without a change. Null at the real first start, which can only be finished.</param>
    public SetupView(Tracker tracker, DeckLink deck, Action done, Action? cancel = null)
    {
        (_tracker, _done, _cancel) = (tracker, done, cancel);
        (_heli, _withDockmar) = (tracker.HeliOn, deck.DockmarMayVisit);
        if (!_withDockmar)
            _ = Ask();
        // The first time it is suggested, later it shows what is set.
        _autostart = tracker.NeedsSetup || Autostart.On;
        _setup = new(tracker);
        tracker.BeginSetup();
        _sign = Math.Sign(_setup.Balance);
        ReadHours();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.Source is not TextBox || _step is Welcome or Summary)
                return;
            e.Handled = true;
            Show(_step + 1);
        };
        Show(Welcome);

        async Task Ask()
        {
            if (await deck.HasDockmar())
                Dispatcher.UIThread.Post(() => WithDockmar = true);
        }
    }

    internal bool WithDockmar
    {
        get => _withDockmar;
        set
        {
            _withDockmar = value;
            if (_step is Welcome or Summary)
                Build();
        }
    }

    /// <summary>Helpmut in the step on show, for tests.</summary>
    internal HeliHello? Helpmut { get; private set; }

    /// <summary>Goes on in a new window, at the step where the old one was closed.</summary>
    internal void Resume(Action done)
    {
        _done = done;
        Build();
    }

    private Button? CancelButton(bool onPicture)
    {
        if (_cancel is null)
            return null;
        return onPicture ? OnPicture("SetupCancel", T("Cancel", "Abbrechen"), _cancel, false) : Look.Button("SetupCancel", T("Cancel", "Abbrechen"), _cancel);
    }

    private void Show(int step)
    {
        _step = step;
        Build();
    }

    /// <summary>Builds the step anew after a choice that changes which fields there are.</summary>
    private void Build(string? focus = null)
    {
        Content = _step switch
        {
            Welcome => WelcomePage(),
            Hours => Question(T("How much do you work?", "Wie viel arbeitest du?"), T("Your standard hours. Your balance is measured against them.", "Deine Sollzeit. An ihr wird dein Saldo gemessen."), HoursFields(), T("If you start at ", "Bei Beginn um ") + Clock(_tracker.Preferences.UsualStart)),
            Numbers => Question(T("Where do you stand today?", "Wo stehst du heute?"), T("Take both numbers from your old list. Not at hand? Add them later in the settings.", "Nimm beide Zahlen aus deiner alten Liste. Nicht zur Hand? Trag sie später in den Einstellungen ein."), NumberFields(), T("You see this on every page", "Das siehst du auf jeder Seite")),
            Projects => Question(T("What do you work on?", "Woran arbeitest du?"), T("Give each project a name you recognise and the cost centre it is booked on.", "Gib jedem Projekt einen Namen, den du erkennst, und die Kostenstelle, auf die es gebucht wird."), ProjectFields(), T("One click starts a project", "Ein Klick startet ein Projekt")),
            _ => SummaryPage(),
        };
        Preview();
        if (focus is not null)
            Dispatcher.UIThread.Post(() => (TopLevel.GetTopLevel(this) as Window)?.Restore(focus), DispatcherPriority.Input);
    }

    private void Preview() => _preview.Content = _step switch
    {
        Hours => HoursPreview(),
        Numbers => NumbersPreview(),
        Projects => ProjectsPreview(),
        _ => null,
    };

    // The frame

    private Panel WelcomePage()
    {
        var start = OnPicture("SetupStart", T("Let’s go", "Los geht’s"), () => Show(Hours), true);
        var texts = Look.Stack(12,
            Look.Heading(T("Know when it’s time to go home", "Wissen, wann Feierabend ist"), 42, "White"),
            Look.Label(T("Three short questions, about a minute. You can change every answer later in the settings.", "Drei kurze Fragen, etwa eine Minute. Jede Antwort kannst du später in den Einstellungen ändern."), 18, FontWeight.Normal, "White"),
            Buttons(start, OnPicture("SetupSkip", T("Skip, use the usual values", "Überspringen, übliche Werte nehmen"), () => Show(Summary), false), CancelButton(true)));
        texts.Children[^1].Margin = new(0, 14, 0, 0);
        (texts.Width, texts.HorizontalAlignment, texts.VerticalAlignment, texts.Margin) = (400, HorizontalAlignment.Left, VerticalAlignment.Center, new(44, 0, 0, 120));

        var says = _withDockmar
            ? HeliHello.Says(T("Hi, I’m Helpmut!", "Hallo, ich bin Helpmut!"), T("I live on this meadow, and I’ll keep an eye on your workday. Dockmar from Dockhand visits me here, and I visit him there.", "Ich wohne auf dieser Wiese und passe auf deinen Arbeitstag auf. Dockmar aus Dockhand besucht mich hier, und ich besuche ihn dort."), true)
            : HeliHello.Says(T("Hi, I’m Helpmut!", "Hallo, ich bin Helpmut!"), T("My friends call me Heli. I come from a tribe of very friendly otters, and we love to help. I’ll keep an eye on your workday.", "Meine Freunde nennen mich Heli. Ich komme aus einer Sippe sehr freundlicher Otter, und wir helfen für unser Leben gern. Ich passe auf deinen Arbeitstag auf."), true);
        says.Name = "HeliSays";
        (says.Width, says.HorizontalAlignment, says.VerticalAlignment) = (340, HorizontalAlignment.Right, VerticalAlignment.Bottom);
        Helpmut = new(false, _withDockmar) { Width = _withDockmar ? 400 : 250, Height = 250, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        var page = new Panel { Children = { new Landscape(null, Sun[Welcome]), texts, Helpmut, says } };
        if (!_withDockmar)
        {
            var tribe = HeliHello.Tribe();
            (tribe.HorizontalAlignment, tribe.VerticalAlignment, tribe.Margin) = (HorizontalAlignment.Left, VerticalAlignment.Bottom, new(36, 0, 0, 10));
            page.Children.Insert(1, tribe);
        }
        var helpmut = Helpmut;
        page.SizeChanged += (_, e) =>
        {
            var right = _withDockmar ? 24 : Math.Clamp((e.NewSize.Width - 640) * .5, 100, 270);
            (helpmut.Margin, says.Margin) = (new(0, 0, right, 4), new(0, 0, _withDockmar ? 60 : Math.Max(24, right - 190), _withDockmar ? 240 : 252));
        };
        return page;
    }

    private static Button OnPicture(string name, string text, Action click, bool main)
    {
        var button = Look.Button(name, text, click, main);
        if (!main)
            Look.Fill(button, Look.White, Look.Night);
        (button.MinHeight, button.CornerRadius, button.Padding) = (44, new(12), new(20, 6));
        return button;
    }

    private Grid Question(string title, string text, Control fields, string caption)
    {
        (_preview.Parent as Panel)?.Children.Remove(_preview);
        var aside = Look.Stack(8, Look.Label(caption, 14, color: "Dim"), _preview);
        Grid.SetColumn(aside, 1);
        var next = Look.Button("SetupNext", T("Next", "Weiter"), () => Show(_step + 1), true);
        return Frame(T($"Question {_step} of 3", $"Frage {_step} von 3"), title, text, new Grid { ColumnDefinitions = new("*,310"), ColumnSpacing = 44, Children = { fields, aside } }, next);
    }

    private Grid Frame(string? small, string title, string text, Control body, params Control[] buttons)
    {
        var texts = Look.Stack(5, Look.Heading(title, 32, "White"), Look.Label(text, 16, FontWeight.Normal, "White"));
        if (small is not null)
            texts.Children.Insert(0, Look.Label(small, 15, FontWeight.Normal, "White"));
        texts.Children[^2].Name = "SetupTitle";
        (texts.Width, texts.HorizontalAlignment, texts.Margin) = (430, HorizontalAlignment.Left, new(36, 26, 0, 30));
        var top = new Panel { MinHeight = 236, Children = { new Landscape(null, Sun[_step]), texts } };

        body.Margin = new(36, 24);
        var scroll = new ScrollViewer { Content = body };
        Grid.SetRow(scroll, 1);

        var back = Look.Button("SetupBack", T("Back", "Zurück"), () => Show(_step == Summary ? Projects : _step - 1));
        var left = Buttons(back, CancelButton(false));
        var right = Look.Side(buttons);
        Grid.SetColumn(right, 1);
        foreach (var b in buttons.Concat(left.Children))
            (b.MinHeight, b.MinWidth) = (42, 96);
        var foot = new Border { BorderThickness = new(0, 1, 0, 0), Padding = new(36, 14), Child = new Grid { ColumnDefinitions = new("*,Auto"), Children = { left, right } } }.Paint(Border.BorderBrushProperty, "Line");
        Grid.SetRow(foot, 2);
        return new() { RowDefinitions = new("Auto,*,Auto"), Children = { top, scroll, foot } };
    }

    private static WrapPanel Buttons(params Control?[] buttons) => Look.Side(buttons.OfType<Control>());

    private static StackPanel Field(string title, params Control?[] parts) => Look.Stack(8, [Look.Label(title, 16, FontWeight.Medium), .. parts.OfType<Control>()]);

    private static TextBlock Hint(string text) => Look.Label(text, 14, color: "Dim");

    /// <summary>One of a few answers that exclude each other.</summary>
    private static ToggleButton Choice(string name, string text, bool on, Action click)
    {
        var button = new ToggleButton { Name = name, Content = text, IsChecked = on, MinHeight = 38, Padding = new(14, 6), FontWeight = FontWeight.Medium, VerticalContentAlignment = VerticalAlignment.Center };
        button.IsCheckedChanged += (_, _) => click(); // screen readers switch it without a click
        return button;
    }

    /// <summary>Takes over what is typed right away, as long as it can be read. When you leave, something unreadable goes back.</summary>
    private TextBox Box(string name, string value, string label, Func<string, bool> take, double width = 96, string? hint = null)
    {
        var box = new TextBox { Name = name, Text = value, MinWidth = 0, Width = width, MaxLength = 8, PlaceholderText = hint }.Say(label);
        var good = value;
        box.TextChanged += (_, _) =>
        {
            if (box.Text == good || !take(box.Text ?? ""))
                return;
            good = box.Text;
            Preview();
        };
        box.LostFocus += (_, _) => box.Text = good;
        return box;
    }

    private static string Text(decimal number) => number.ToString("0.##", Culture);
    private static StackPanel Unit(Control field, Control text) => new() { Orientation = Orientation.Horizontal, Spacing = 10, Children = { field, text } };

    // Hours

    private static IReadOnlyList<string> Names => Days;
    /// <summary>Minutes from Monday on, also for days that are not worked, in case they are switched on.</summary>
    private int[] _standard = [], _own = [];

    private void ReadHours()
    {
        if (_setup.Weekdays.Count == 0) // all of them can be switched off in the settings
            _setup.SetHours(Goals.Default.Contract, Goals.Default.Contract);
        var days = _setup.Weekdays;
        _standard = [.. _setup.Goals.Contract.Select(m => m > 0 ? m : _setup.Goals.Contract[days[0]])];
        _own = [.. Enumerable.Range(0, 7).Select(d => days.Contains(d) ? _setup.Goals.OwnFor(d) : _standard[d])];
        _differs = days.Select(d => _standard[d]).Distinct().Count() > 1;
        _ownDiffers = days.Any(d => _standard[d] != _own[d]);
    }

    /// <summary>Hands the hours over. A day that isn't worked has none.</summary>
    private void TakeHours(IEnumerable<int> days) => _setup.SetHours([.. _standard.Select((m, d) => days.Contains(d) ? m : 0)], _ownDiffers ? _own : _standard);

    private StackPanel HoursFields()
    {
        var days = _setup.Weekdays;
        var chips = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 }.With(Names.Select((name, i) => Choice("SetupDay" + i, ShortDay(i), days.Contains(i), () =>
        {
            int[] next = [.. Enumerable.Range(0, 7).Where(d => days.Contains(d) != (d == i))];
            if (next.Length > 0)
            {
                // The hours of the week stay and are shared by the new number of days.
                if (!_differs)
                    Share(days.Sum(d => _standard[d]), next.Length);
                TakeHours(next);
            }
            Build("SetupDay" + i);
        }).Say(name)));

        var perDay = Look.Label("");
        perDay.Name = "SetupPerDay";
        void Describe()
        {
            var worked = _setup.Weekdays;
            perDay.Text = _differs ? T($"{Long(worked.Sum(d => _standard[d]))} a week", $"{Long(worked.Sum(d => _standard[d]))} pro Woche") : T($"hours a week, that is {Long(_standard[worked[0]])} a day", $"Stunden pro Woche, das sind {Long(_standard[worked[0]])} am Tag");
        }
        Describe();
        var week = Box("SetupWeek", Text(days.Sum(d => _standard[d]) / 60m), T("Hours per week", "Stunden pro Woche"), t =>
        {
            if (ParseBalance(t) is not { } minutes || minutes <= 0 || minutes > days.Count * 24 * 60)
                return false;
            Share(minutes, days.Count);
            TakeHours(_setup.Weekdays);
            Describe();
            return true;
        });

        var state = Holidays.States.FirstOrDefault(s => s.Id == _setup.Goals.State);
        var states = new ComboBox { Name = "SetupState", ItemsSource = new[] { T("Choose your state", "Wähl dein Bundesland") }.Concat(Holidays.States.Select(s => s.Name)).ToList(), SelectedIndex = state is null ? 0 : Holidays.States.ToList().IndexOf(state) + 1, MinWidth = 200, MinHeight = 38 }.Say(T("Your state", "Dein Bundesland"));
        states.SelectionChanged += (_, _) =>
        {
            _setup.Goals = _setup.Goals.WithState(states.SelectedIndex > 0 ? Holidays.States[states.SelectedIndex - 1] : null);
            Build("SetupState");
        };
        var own = Holidays.All.Where(h => state?.Days.Contains(h.Id) == true).Select(h =>
        {
            var box = new CheckBox { Name = "SetupHoliday_" + h.Id, Content = T($"My employer also gives {h.Name}, {h.Next(_tracker.Today).In("d MMMM")}", $"Mein Arbeitgeber gibt auch {h.Name} frei, {h.Next(_tracker.Today).In("d MMMM")}"), IsChecked = _setup.Goals.Free.Contains(h.Id) };
            box.IsCheckedChanged += (_, _) => _setup.Goals = _setup.Goals.WithHoliday(h.Id, box.IsChecked == true);
            return box;
        });

        var eves = Holidays.All.Where(h => h.CanBeHalf).Select(h =>
        {
            var row = new Grid { ColumnDefinitions = new("150,Auto"), ColumnSpacing = 8, Children = { Look.Label(h.Name) } };
            var choice = SettingsView.HalfChoice(h, () => _setup.Goals, g => _setup.Goals = g, "SetupHoliday_" + h.Id);
            row.Children.Add(choice);
            return (Control)row;
        });

        return Look.Stack(24,
            Field(T("Which days do you work?", "An welchen Tagen arbeitest du?"), chips),
            Field(T("How many hours?", "Wie viele Stunden?"),
                Look.Side(Choice("StandardSame", T("The same every day", "Jeden Tag gleich"), !_differs, () => { if (_differs) { _differs = false; Share(days.Sum(d => _standard[d]), days.Count); TakeHours(_setup.Weekdays); } Build("SetupWeek"); }),
                    Choice("StandardPerDay", T("Different per day", "Je Tag verschieden"), _differs, () => { _differs = true; Build("Standard" + days[0]); })),
                _differs ? PerDay("Standard", _standard, Describe) : null,
                _differs ? perDay : Unit(week, perDay)),
            Field(T("When do you want to go home?", "Wann willst du heimgehen?"),
                Look.Side(Choice("OwnSame", T("After my standard hours", "Nach meiner Sollzeit"), !_ownDiffers, () => { _ownDiffers = false; TakeHours(_setup.Weekdays); Build("OwnSame"); }),
                    Choice("OwnPerDay", T("Different per day", "Je Tag verschieden"), _ownDiffers, () => { if (!_ownDiffers) _own = [.. _standard]; _ownDiffers = true; TakeHours(_setup.Weekdays); Build("Own" + days[0]); })),
                _ownDiffers ? PerDay("Own", _own, () => { }) : null),
            Field(T("Public holidays", "Feiertage"), Hint(T("The 13 public holidays of Austria are free.", "Die 13 gesetzlichen Feiertage in Österreich sind frei.")), states).With(own),
            Field(T("24 and 31 December", "24. und 31. Dezember"), Hint(T("Many employers give half of these days or all of them.", "Viele Arbeitgeber geben diese Tage halb oder ganz frei.")), Look.Stack(6, eves)));
    }

    /// <summary>The same share for every day, also for those that are not worked now.</summary>
    private void Share(int week, int days) => Array.Fill(_standard, (int)Math.Round((double)week / days, MidpointRounding.AwayFromZero));

    /// <summary>A field for each workday.</summary>
    private UniformGrid PerDay(string name, int[] minutes, Action changed) => new UniformGrid { Columns = Math.Max(5, _setup.Weekdays.Count), ColumnSpacing = 8, HorizontalAlignment = HorizontalAlignment.Left }.With(_setup.Weekdays.Select(d =>
        (Control)Look.Stack(3, Look.Label(ShortDay(d), 14, color: "Dim"), Box(name + d, Duration(minutes[d]), T($"{(name == "Own" ? "Your goal" : "Standard hours")} on {Names[d]}", $"{(name == "Own" ? "Dein Ziel" : "Sollzeit")} am {Names[d]}"), t =>
        {
            if (ParseHours(t) is not { } m || (m == 0 && name == "Standard"))
                return false;
            minutes[d] = m;
            TakeHours(_setup.Weekdays);
            changed();
            return true;
        }, 76))));

    private StackPanel HoursPreview()
    {
        var goals = _setup.Goals;
        var days = _setup.Weekdays;
        var most = Math.Max(1, days.Max(goals.OwnFor));
        var bars = new UniformGrid { Rows = 1, ColumnSpacing = 7, Height = 176 }.With(days.Select(d =>
        {
            var goal = goals.OwnFor(d);
            var home = Look.Label(Words.Moment(goals.ReachedAt(goal, 0, 0, _tracker.Preferences.UsualStart)), 14, FontWeight.Medium);
            var name = Look.Label(ShortDay(d), 14, color: "Dim");
            home.HorizontalAlignment = name.HorizontalAlignment = HorizontalAlignment.Center;
            var column = Look.Stack(4, home, new Border { Height = Math.Max(4, 118.0 * goal / most), CornerRadius = new(8, 8, 3, 3), Background = Look.Sun }, name);
            column.VerticalAlignment = VerticalAlignment.Bottom;
            return (Control)column;
        }));
        var first = Look.Heading(T("Feierabend at ", "Feierabend um ") + Words.Moment(goals.ReachedAt(goals.OwnFor(days[0]), 0, 0, _tracker.Preferences.UsualStart)), 22);
        first.Name = "PreviewHome";
        var pause = days.Any(d => goals.MissingBreak(goals.OwnFor(d), 0) > 0) ? T($"With {Long(goals.Break)} of break on days with more than {Long(goals.BreakAfter)}.", $"Mit {Long(goals.Break)} Pause an Tagen mit mehr als {Long(goals.BreakAfter)}.") : T($"Without a break. You need one on days with more than {Long(goals.BreakAfter)}.", $"Ohne Pause. Du brauchst eine an Tagen mit mehr als {Long(goals.BreakAfter)}.");
        return Look.Stack(10,
            new Border { CornerRadius = new(16), Padding = new(18, 16), Child = Look.Stack(14, Look.Stack(0, Look.Label(T("On a ", "An einem ") + Names[days[0]], 14, color: "Dim"), first), bars) }.Paint(Border.BackgroundProperty, "Side"),
            Hint(pause));
    }

    // Balance and vacation

    private StackPanel NumberFields()
    {
        void Pick(int sign)
        {
            _sign = sign;
            _setup.Balance = sign * Math.Abs(_setup.Balance);
            Build(sign == 0 ? "Balance0" : "SetupBalance");
        }
        var amount = _sign == 0 ? null : Unit(
            Box("SetupBalance", _setup.Balance == 0 ? "" : Duration(_setup.Balance), T("Hours", "Stunden"), t =>
            {
                var minutes = t.Trim().Length == 0 ? 0 : ParseBalance(t);
                if (minutes is not >= 0)
                    return false;
                _setup.Balance = _sign * minutes.Value;
                return true;
            }, hint: "12:30"),
            Look.Label(_sign > 0 ? T("hours of overtime, up to yesterday", "Überstunden, bis gestern") : T("hours missing, up to yesterday", "Minusstunden, bis gestern")));
        var left = Box("SetupVacation", Text(_setup.VacationLeft), T("Vacation days left", "Offene Urlaubstage"), t => DayCount(t) is { } d && Set(() => _setup.VacationLeft = d));
        var year = Box("SetupPerYear", Text(_setup.VacationPerYear), T("Vacation days per year", "Urlaubstage pro Jahr"), t => DayCount(t) is { } d && Set(() => _setup.VacationPerYear = d));
        var month = Culture.DateTimeFormat.GetMonthName(_tracker.VacationMonth);
        var vacation = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 24, Children = { Field(T("Vacation days left", "Offene Urlaubstage"), Unit(left, Look.Label(T("days", "Tage"))), Hint(T("With the days you have planned but not taken yet.", "Mit den Tagen, die du geplant, aber noch nicht genommen hast."))), Field(T($"New days every {month}", $"Neue Tage jeden {month}"), Unit(year, Look.Label(T("days", "Tage")))) } };
        Grid.SetColumn(vacation.Children[1], 1);
        return Look.Stack(26,
            Field(T("Your hour balance", "Dein Stundensaldo"), Look.Side(Choice("Balance0", T("Starts at zero", "Beginnt bei null"), _sign == 0, () => Pick(0)), Choice("BalancePlus", T("I have overtime", "Ich habe Überstunden"), _sign > 0, () => Pick(1)), Choice("BalanceMinus", T("I owe hours", "Mir fehlen Stunden"), _sign < 0, () => Pick(-1))), amount),
            vacation);
    }

    private static decimal? DayCount(string text) => decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) && d <= 400 ? d : null;

    private static bool Set(Action change)
    {
        change();
        return true;
    }

    private StackPanel NumbersPreview()
    {
        TextBlock Small(string text) => Look.Label(text, 14, color: "NavInk");
        var bar = VacationBar.Of(new(_setup.VacationLeft, 0, Math.Max(0, _setup.VacationPerYear - _setup.VacationLeft)));
        bar.Margin = new(0, 8, 0, 0);
        var balance = Look.Heading(Signed(_setup.Balance), 28, "White");
        balance.Name = "PreviewBalance";
        var vacation = Small(T("Vacation available", "Urlaub verfügbar"));
        vacation.Margin = new(0, 12, 0, 0);
        return Look.Stack(10,
            new Border { CornerRadius = new(16), Padding = new(20, 18), Child = Look.Stack(2, Small(T("Balance now", "Saldo jetzt")), balance, vacation, Look.Heading(Words.Days(_setup.VacationLeft), 28, "White"), bar) }.Paint(Border.BackgroundProperty, "Nav"),
            Hint(T("From today on, both are counted for you.", "Ab heute wird beides für dich gezählt.")));
    }

    // Projects

    private StackPanel ProjectFields()
    {
        if (_setup.Projects.Count == 0)
            _setup.Projects.AddRange([new(null, "", ""), new(null, "", "")]);
        var rows = Look.Stack(8, Row(null, Look.Label(T("Project", "Projekt"), 14, FontWeight.Medium), Look.Label(T("Cost centre", "Kostenstelle"), 14, FontWeight.Medium), null));
        for (var i = 0; i < _setup.Projects.Count; i++)
        {
            var p = _setup.Projects[i];
            var name = Free("SetupName" + i, p.Name, T("Project name", "Name des Projekts"), 80, t => p.Name = t);
            name.PlaceholderText = i == 0 ? T("For example Webshop", "Zum Beispiel Webshop") : null;
            // Projects that are in use are not deleted here. They can be archived on their page.
            var remove = p.Id is not null ? null : Look.Button("SetupRemove" + i, "×", () => { _setup.Projects.Remove(p); Build("SetupAdd"); }).Say(T("Remove this project", "Dieses Projekt entfernen"));
            if (remove is not null)
                (remove.Padding, remove.MinWidth) = (new(0), 38);
            rows.Children.Add(Row(ColorOf(p), name, Free("SetupCode" + i, p.CostCentre, T("Cost centre", "Kostenstelle"), 40, t => p.CostCentre = t), remove));
        }
        rows.Children.Add(Row(_tracker.Find(Project.General).Color, Look.Label(T("Everything without a project", "Alles ohne Projekt")), Free("SetupGeneral", _setup.General.CostCentre, T("Cost centre for everything without a project", "Kostenstelle für alles ohne Projekt"), 40, t => _setup.General.CostCentre = t), null));
        var add = Look.Button("SetupAdd", T("Add another project", "Weiteres Projekt"), () => { _setup.Projects.Add(new(null, "", "")); Build("SetupName" + (_setup.Projects.Count - 1)); });
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new(25, 0, 0, 0);
        rows.Children.Add(add);

        var toggl = Look.Button("SetupToggl", T("Copy them from Toggl", "Aus Toggl übernehmen"), async () =>
        {
            if (TopLevel.GetTopLevel(this) is not Window w)
                return;
            await new ImportWindow(_tracker).ShowDialog(w);
            _setup.ReadProjects();
            Build("SetupNext");
        });
        return Look.Stack(20, Look.Side(toggl, Hint(T("Your projects, and the times you tracked there", "Deine Projekte und die Zeiten, die du dort erfasst hast"))), rows);
    }

    private TextBox Free(string name, string value, string label, int length, Action<string> take)
    {
        var box = new TextBox { Name = name, Text = value, MaxLength = length, MinWidth = 0 }.Say(label);
        box.TextChanged += (_, _) =>
        {
            take(box.Text ?? "");
            Preview();
        };
        return box;
    }

    private static Grid Row(string? color, Control name, Control code, Control? remove)
    {
        var row = new Grid { ColumnDefinitions = new("13,*,130,38"), ColumnSpacing = 12 };
        var parts = new[] { color is null ? null : Look.Dot(color), name, code, remove };
        for (var i = 0; i < parts.Length; i++)
            if (parts[i] is { } part)
            {
                Grid.SetColumn(part, i);
                row.Children.Add(part);
            }
        return row;
    }

    /// <summary>The colour the project has or is going to get.</summary>
    private string ColorOf(SetupProject p) => p.Id is { } id ? _tracker.Find(id).Color : _setup.ColorsOf(Look.Palette)[p];

    private UniformGrid ProjectsPreview() => new UniformGrid { Columns = 2, ColumnSpacing = 10, RowSpacing = 10 }.With(_setup.NamedProjects.Prepend(_setup.General).Take(8).Select(p =>
    {
        var name = Look.Label(p.Name, 15, FontWeight.Medium, "White");
        (name.MaxLines, name.TextTrimming) = (2, TextTrimming.CharacterEllipsis);
        var code = Look.Label(string.IsNullOrWhiteSpace(p.CostCentre) ? T("No cost centre yet", "Ohne Kostenstelle") : T("Cost centre ", "Kostenstelle ") + p.CostCentre.Trim(), 13, color: "White");
        (code.MaxLines, code.TextTrimming) = (1, TextTrimming.CharacterEllipsis);
        var texts = Look.Stack(1, name, code);
        texts.VerticalAlignment = VerticalAlignment.Bottom;
        return (Control)new Border { Height = 88, CornerRadius = new(14), Padding = new(13, 10), Background = Look.Paint(ColorOf(p)), Child = texts };
    }));

    // Summary

    private Grid SummaryPage()
    {
        var goals = _setup.Goals;
        var named = _setup.NamedProjects.ToList();
        var missing = named.Count(p => string.IsNullOrWhiteSpace(p.CostCentre));
        var list = Look.Stack(0);
        foreach (var (name, text, more, step) in new[]
        {
            ("Work", T($"{Long(goals.ContractPerWeek)} a week, {Words.OnDays(_setup.Weekdays.Count)}", $"{Long(goals.ContractPerWeek)} pro Woche, {Words.OnDays(_setup.Weekdays.Count)}"), _ownDiffers ? T($"Your goals: {Long(goals.OwnPerWeek)} a week", $"Deine Ziele: {Long(goals.OwnPerWeek)} pro Woche") : "", Hours),
            ("Holidays", Words.Count(goals.Free.Count, "day") + T(" a year", " im Jahr"), Holidays.States.FirstOrDefault(s => s.Id == goals.State)?.Name ?? "", Hours),
            ("Balance", Signed(_setup.Balance), "", Numbers),
            ("Vacation", Words.Days(_setup.VacationLeft) + T(" left", " offen"), T($"{Words.Days(_setup.VacationPerYear)} a year", $"{Words.Days(_setup.VacationPerYear)} im Jahr"), Numbers),
            ("Projects", named.Count == 0 ? T("None yet, everything counts as General", "Noch keine, alles zählt als Allgemein") : string.Join(", ", named.Take(4).Select(p => p.Name.Trim())) + (named.Count > 4 ? T($" and {named.Count - 4} more", $" und {named.Count - 4} weitere") : ""), missing == 0 ? "" : T($"{missing} without a cost centre", $"{missing} ohne Kostenstelle"), Projects),
        })
        {
            var value = Look.Label(text, 17, FontWeight.Medium);
            value.Name = "Summary" + name;
            var title = name switch { "Work" => T("Work", "Arbeit"), "Holidays" => T("Holidays", "Feiertage"), "Balance" => T("Balance", "Saldo"), "Vacation" => T("Vacation", "Urlaub"), _ => T("Projects", "Projekte") };
            var texts = more.Length == 0 ? Look.Stack(0, value) : Look.Stack(0, value, Hint(more));
            texts.VerticalAlignment = VerticalAlignment.Center;
            var change = Look.Button("Change" + name, T("Change", "Ändern"), () => Show(step)).Say(T("Change " + name.ToLowerInvariant(), title + " ändern"));
            var line = new Grid { ColumnDefinitions = new("120,*,Auto"), ColumnSpacing = 12, MinHeight = 60, Children = { Look.Label(title, color: "Dim"), texts, change } };
            Grid.SetColumn(texts, 1);
            Grid.SetColumn(change, 2);
            change.VerticalAlignment = VerticalAlignment.Center;
            list.Children.Add(new Border { BorderThickness = new(0, 0, 0, 1), Child = line }.Paint(Border.BorderBrushProperty, "Line"));
        }
        var lives = new CheckBox { Name = "SetupHeli", Content = T("Lives on your meadow", "Wohnt auf deiner Wiese"), IsChecked = _heli, FontSize = 17 }.Say(T("Heli lives on your meadow", "Heli wohnt auf deiner Wiese"));
        var again = Look.Button("SetupHeliAgain", T("Show me again", "Noch einmal zeigen"), () => Helpmut?.Again());
        var his = new Grid { ColumnDefinitions = new("120,*,Auto"), ColumnSpacing = 12, MinHeight = 60, Children = { Look.Label("Heli", color: "Dim"), lives, again } };
        Grid.SetColumn(lives, 1);
        Grid.SetColumn(again, 2);
        (lives.VerticalAlignment, again.VerticalAlignment, again.IsVisible) = (VerticalAlignment.Center, VerticalAlignment.Center, _heli);
        list.Children.Add(new Border { BorderThickness = new(0, 0, 0, 1), Child = his }.Paint(Border.BorderBrushProperty, "Line"));

        var autostart = new CheckBox { Name = "SetupAutostart", Content = T("Start when I sign in, so the timer is there every morning", "Beim Anmelden starten, damit der Timer jeden Morgen da ist"), IsChecked = _autostart, IsVisible = Autostart.Available };
        autostart.IsCheckedChanged += (_, _) => _autostart = autostart.IsChecked == true;
        list.Children.Add(Look.Stack(4, autostart, Hint(TaskbarTimer.Available
            ? T("While you work, your time runs in the taskbar next to the clock. Click it to switch projects or take a break.", "Während du arbeitest, läuft deine Zeit in der Taskleiste neben der Uhr. Klick darauf, um das Projekt zu wechseln oder Pause zu machen.")
            : T("While you work, click the tray icon (in GNOME, double-click it) to see your time, switch projects or take a break.", "Klick während der Arbeit auf das Symbol neben der Uhr (in GNOME doppelt), um deine Zeit zu sehen, das Projekt zu wechseln oder Pause zu machen."))));
        list.Children[^1].Margin = new(0, 14, 0, 0);

        var open = Look.Button("SetupOpen", _tracker.Status == Status.NotIn ? T("Just open the app", "Nur die App öffnen") : T("Open the app", "App öffnen"), () => Finish(false), _tracker.Status != Status.NotIn);
        var frame = Frame(null, T("All set", "Alles bereit"), T("This is how Feierabend counts for you.", "So zählt Feierabend für dich."), list,
            _tracker.Status == Status.NotIn ? [open, Look.Button("SetupClockIn", T("Clock in now", "Jetzt einstempeln"), () => Finish(true), true)] : [open]);
        var picture = (Panel)frame.Children[0];
        Helpmut = new(true, false) { IsVisible = _heli };
        var says = HeliHello.Says(null, T("I live here, on your meadow. I make myself small, so I’m never in the way.", "Ich wohne hier, auf deiner Wiese. Ich mache mich klein, damit ich nie im Weg bin."), false);
        (says.Name, says.Width, says.HorizontalAlignment, says.VerticalAlignment, says.Margin, says.IsVisible) = ("HeliSays", 300, HorizontalAlignment.Left, VerticalAlignment.Bottom, new(36, 0, 0, 24), _heli);
        picture.Children.AddRange([Helpmut, says]);
        lives.IsCheckedChanged += (_, _) =>
        {
            _heli = Helpmut.IsVisible = says.IsVisible = again.IsVisible = lives.IsChecked == true;
            if (_heli)
                Helpmut.Again();
        };
        return frame;
    }

    private void Finish(bool clockIn)
    {
        _setup.Apply(Look.Palette);
        _tracker.SetHeli(_heli);
        _tracker.MeetHeli();
        if (Autostart.Available && _autostart != Autostart.On)
            Autostart.On = _autostart;
        if (clockIn)
            _tracker.ClockIn();
        _done();
    }
}
