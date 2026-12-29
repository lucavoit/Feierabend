using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Feierabend.Core;

namespace Feierabend.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });
}

/// <summary>Clicks through the real windows. With FEIERABEND_SHOTS set to a folder, it also saves pictures there.</summary>
public sealed class WindowTests
{
    internal static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));
    private static readonly DateOnly Today = TestTracker.Thursday, Monday = Today.AddDays(-3);

    /// <summary>Thursday, 14:20: four days with made-up projects, the last one still running.</summary>
    internal static TestTracker Example()
    {
        var t = new TestTracker();
        var (a, b, c) = (t.Tracker.AddProject("Webshop relaunch", Look.Palette[0], "4711"), t.Tracker.AddProject("Customer portal", Look.Palette[1], "4820"), t.Tracker.AddProject("Support", Look.Palette[2], null));
        t.Tracker.SetGoals(new(Goals.Week(462), [525, 510, 480, 465, 330]));
        void Draw(int day, int project, int from, int to) => Assert.Null(t.Tracker.Draw(Monday.AddDays(day), project, from, to));
        t.At("20:00", -1);
        Draw(0, a, 480, 720); Draw(0, b, 755, 930); Draw(0, 0, 930, 1010);
        Draw(1, c, 485, 600); Draw(1, a, 600, 990);
        Draw(2, b, 470, 720); Draw(2, b, 750, 840); Draw(2, 0, 840, 950);
        t.At("08:05"); t.Tracker.ClockIn();
        t.At("08:20"); t.Tracker.Start(a);
        t.At("10:45"); t.Tracker.Start(b);
        t.At("12:00"); t.Tracker.StartBreak();
        t.At("12:30"); t.Tracker.EndBreak();
        t.At("13:05"); t.Tracker.Start(a);
        t.At("14:20:12");
        return t;
    }

    private static Task On(Action<TestTracker> test) => Session.Dispatch(() =>
    {
        using var t = Example();
        test(t);
    }, CancellationToken.None);

    private static Task OnAsync(Func<TestTracker, Task> test) => Session.Dispatch(async () =>
    {
        using var t = Example();
        await test(t);
        return true;
    }, CancellationToken.None);

    internal static void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    internal static T Find<T>(Visual root, string name) where T : Control
    {
        Settle();
        return TopLevel.GetTopLevel(root)!.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name) ?? throw new InvalidOperationException("No " + name);
    }

    private static T InPopup<T>(string name) where T : Control
    {
        Settle();
        var body = BlockEditor.Current?.Content as Control ?? throw new InvalidOperationException("No popup is open");
        return body.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name) ?? throw new InvalidOperationException("No " + name + " in the popup");
    }

    internal static void Click(Button b)
    {
        if (b is Avalonia.Controls.Primitives.ToggleButton toggle)
            toggle.IsChecked = !toggle.IsChecked;
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Settle();
    }

    private static MainWindow Open(TestTracker t, string page)
    {
        var w = OpenWindow(t);
        w.Go(page);
        Settle();
        return w;
    }

    internal static MainWindow OpenWindow(TestTracker t, OtterKit.Updates? updates = null)
    {
        var exporter = new Exporter(t.Tracker, t.Store);
        var w = new MainWindow(t.Tracker, exporter, new ApiServer(t.Tracker, exporter, f => Task.FromResult(f())), new(t.Tracker, t.Store, work => Dispatcher.UIThread.Post(work), () => { }, port: 1), new Presence(t.Tracker, t.Store), updates);
        w.Show();
        Settle();
        return w;
    }

    private static void Section(Window w, string name)
    {
        Click(Find<Button>(w, "Section_" + name));
        Assert.EndsWith("open", Avalonia.Automation.AutomationProperties.GetName(Find<Button>(w, "Section_" + name)));
    }

    private static void Drag(Window w, Point from, Point to)
    {
        w.MouseMove(from);
        w.MouseDown(from, MouseButton.Left);
        w.MouseMove(new((from.X + to.X) / 2, (from.Y + to.Y) / 2));
        w.MouseMove(to);
        w.MouseUp(to, MouseButton.Left);
        Settle();
    }

    private static Point At(Window w, int day, int minute)
    {
        var face = Find<Calendar.Face>(w, "Calendar");
        return face.TranslatePoint(new(face.Column(day).Center.X, face.Y(minute)), w)!.Value;
    }

    internal static void Shot(Window w, string name)
    {
        if (Environment.GetEnvironmentVariable("FEIERABEND_SHOTS") is not { Length: > 0 } folder)
            return;
        Settle();
        Directory.CreateDirectory(folder);
        w.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [Fact]
    public Task The_taskbar_timer_shows_what_is_running() => On(t =>
    {
        var clicked = 0;
        var bar = new TaskbarTimer(t.Tracker, () => clicked++);
        string Texts() { Settle(); return string.Join("|", bar.GetVisualDescendants().OfType<TextBlock>().Select(b => b.Text)); }
        bar.Build();
        bar.Show();
        Assert.Equal("Webshop relaunch|1:15|:12|Feierabend|16:20", Texts());
        Shot(bar, "taskbar");
        t.At("14:20:13");
        bar.Tick();
        Assert.Equal("Webshop relaunch|1:15|:13|Feierabend|16:20", Texts());
        t.Tracker.SetTaskbar(true, TaskbarLayout.Balance);
        bar.Build();
        Assert.Equal("Webshop relaunch|1:15|:13|Feierabend|16:20|Balance|−0:53", Texts());
        Shot(bar, "taskbar-balance");
        t.Tracker.SetTaskbar(true, TaskbarLayout.Small);
        bar.Build();
        Assert.Equal("1:15", Texts());
        t.At("14:21:13");
        bar.Tick();
        Assert.Equal("1:16", Texts());
        t.At("14:20:13");
        t.Tracker.SetTaskbar(true, TaskbarLayout.Time);
        t.Tracker.StartBreak();
        bar.Build();
        Assert.Equal("On a break|0:00|:00", Texts());
        t.Tracker.ClockOut();
        bar.Build();
        Assert.Equal("Feierabend!|5:45 worked", Texts());
        Click(Find<Button>(bar, "Taskbar"));
        Assert.Equal(1, clicked);
        Assert.Equal(TaskbarLayout.Time, new Tracker(t.Store).TaskbarLayout); // it is remembered
        bar.Close();
    });

    /// <summary>Calls of a few minutes, on Tuesday and on Thursday from 9:06 to 9:21.</summary>
    private static void AddTiny(TestTracker t)
    {
        void Draw(int day, int project, int from, int to) => Assert.Null(t.Tracker.Draw(Monday.AddDays(day), project, from, to));
        Draw(1, 3, 680, 684); Draw(1, 2, 691, 696);
        Draw(3, 3, 546, 549); Draw(3, 2, 554, 556); Draw(3, 3, 556, 561);
    }

    private static void Wheel(Window w, Point at, double by, int times = 1, RawInputModifiers keys = RawInputModifiers.Control)
    {
        w.MouseMove(at);
        for (var i = 0; i < times; i++)
            w.MouseWheel(at, new(0, by), keys);
        Settle();
    }

    /// <summary>The buttons move there in a moment.</summary>
    private static async Task Glided()
    {
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(10);
            Settle();
        }
    }

    [Fact]
    public Task Ctrl_and_the_wheel_zoom_in_until_tiny_entries_can_be_read_and_changed() => On(t =>
    {
        AddTiny(t);
        var w = Open(t, "Week");
        var face = Find<Calendar.Face>(w, "Calendar");
        Assert.True(face.Whole);
        Assert.False(Find<Button>(w, "WholeDay").IsVisible);
        Assert.False(Find<Button>(w, "ZoomOut").IsEnabled);
        Shot(w, "zoom-whole");
        var spot = At(w, 3, 547);
        Wheel(w, spot, 1, 20);
        Assert.Equal(spot.Y, At(w, 3, 547).Y, 1.0); // what is under the mouse stays there
        Assert.Equal(Zoom.Closest, face.Scale, 3);
        Assert.True(Find<Button>(w, "WholeDay").IsVisible);
        Assert.False(Find<Button>(w, "ZoomIn").IsEnabled);
        w.MouseMove(new(5, 5));
        Shot(w, "zoom-close");
        w.RequestedThemeVariant = ThemeVariant.Dark;
        Shot(w, "zoom-close-dark");
        w.RequestedThemeVariant = ThemeVariant.Light;
        Settle();

        // Close up, an entry is changed by single minutes: the call from 9:16 to 9:21 ends at 9:23
        var end = At(w, 3, 561);
        Drag(w, new(end.X, end.Y - 2), new(end.X, At(w, 3, 563).Y - 1));
        Assert.Contains(t.Tracker[Today].Segments(t.Tracker.Now), s => s is { Project: 3, From: 556, To: 563 });

        // The plain wheel scrolls, and stops at the ends of the day
        var before = face.Y(547);
        Wheel(w, spot, -1, keys: RawInputModifiers.None);
        Assert.Equal(before - 60, face.Y(547), 1.0);
        Wheel(w, spot, 1, 400, RawInputModifiers.None);
        Assert.Equal(Calendar.Face.Header, face.Y(360), 1.0);
        Wheel(w, spot, -1, 400, RawInputModifiers.None);
        Assert.Equal(face.Bounds.Height - Calendar.Face.Below, face.Y(21 * 60), 1.0);

        // All the way out is the whole day again
        Wheel(w, spot, -1, 20);
        Assert.True(face.Whole);
        Assert.Equal(Calendar.Face.Header, face.Y(360), 1.0);
        w.Close();
    });

    [Fact]
    public Task The_zoom_stays_with_its_page_and_has_buttons_and_keys() => OnAsync(async t =>
    {
        AddTiny(t);
        var w = Open(t, "Week");
        Calendar.Face Face() => Find<Calendar.Face>(w, "Calendar");
        var fit = Face().Scale;
        Click(Find<Button>(w, "ZoomIn"));
        await Glided();
        Assert.Equal(fit * 2, Face().Scale, 3);
        Click(Find<Button>(w, "PreviousWeek"));
        Assert.Equal(fit * 2, Face().Scale, 3);
        w.Go("Today");
        Assert.True(Face().Whole);
        var spot = At(w, 0, 552);
        Wheel(w, spot, 1, 12);
        Shot(w, "zoom-today");
        w.Go("Week");
        Assert.Equal(fit * 2, Face().Scale, 3);

        w.KeyPress(Key.D0, RawInputModifiers.Control, PhysicalKey.Digit0, "0");
        await Glided();
        Assert.True(Face().Whole);
        w.KeyPress(Key.OemPlus, RawInputModifiers.Control, PhysicalKey.Equal, "+");
        await Glided();
        Assert.Equal(fit * 2, Face().Scale, 3);
        w.KeyPress(Key.OemMinus, RawInputModifiers.Control, PhysicalKey.Minus, "-");
        await Glided();
        Assert.True(Face().Whole);

        // An entry chosen with the arrow keys comes into sight
        Wheel(w, At(w, 0, 1200), 1, 20);
        Face().Focus();
        w.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Assert.InRange(Face().Y(480), Calendar.Face.Header, Face().Bounds.Height);
        Click(Find<Button>(w, "WholeDay"));
        await Glided();
        Assert.True(Face().Whole);
        w.Close();
    });

    /// <summary>Writes the example week for the test on the desktop (.github/scripts/desktop-test.ps1) when that asks for it.</summary>
    [Fact]
    public void Example_for_the_desktop_test()
    {
        if (Environment.GetEnvironmentVariable("FEIERABEND_EXAMPLE") is not { Length: > 0 } folder)
            return;
        using var t = Example();
        t.Tracker.SaveProject(t.Tracker.Find(3) with { CostCentres = [new(new(2000, 1, 1), "2300")] });
        t.Tracker.SaveProject(t.Tracker.Find(0) with { CostCentres = [new(new(2000, 1, 1), "1000")] });
        t.Tracker.SetStart(new(new(2027, 1, 4), 390, 25));
        t.Tracker.SetAbsence(new(2027, 1, 4), new(2027, 1, 8), new(AbsenceKind.Vacation, false));
        t.Tracker.SetAbsence(new(2027, 1, 22), new(2027, 1, 22), new(AbsenceKind.Vacation, false));
        t.Tracker.SetAbsence(new(2027, 1, 29), new(2027, 1, 29), new(AbsenceKind.Vacation, true));
        t.Store.SaveSetting("api", "1");
        t.Store.SaveSetting("api-key", "desktop-test");
        t.Store.Dispose();
        Directory.CreateDirectory(folder);
        File.Copy(t.File, Path.Combine(folder, "feierabend.db"), true);
    }

    [Fact]
    public Task Today_shows_when_it_is_time_to_go() => On(t =>
    {
        var w = Open(t, "Today");
        Assert.Equal("Feierabend at 16:20", Find<TextBlock>(w, "Headline").Text);
        Assert.Contains("Working on Webshop relaunch since 13:05", Find<TextBlock>(w, "StatusLine").Text);
        Shot(w, "today");
        Click(Find<Button>(w, "Start_3"));
        Assert.Equal(3, t.Tracker.Running);
        Click(Find<Button>(w, "Break"));
        Assert.Equal(Status.OnBreak, t.Tracker.Status);
        Click(Find<Button>(w, "Undo"));
        Click(Find<Button>(w, "ClockOut"));
        Assert.Equal("Feierabend!", Find<TextBlock>(w, "Headline").Text);
        w.Close();
    });

    [Fact]
    public Task Rewards_pop_up_and_say_what_happened() => On(t =>
    {
        IReadOnlyList<SunDay> Week(int reached) => [.. Enumerable.Range(0, 5).Select(i => new SunDay(Monday.AddDays(i), i < reached, i == Math.Max(3, reached - 1)))];
        void Show(string name, Reward r, Liveliness lively, double at, string title, string balance)
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                var w = new RewardPopup(r, lively) { RequestedThemeVariant = theme };
                w.Show();
                w.Hold(at);
                Assert.Equal(title, Find<TextBlock>(w, "RewardTitle").Text);
                if (r.EndsDay)
                    Assert.Equal(balance, Find<TextBlock>(w, "RewardBalance").Text);
                Shot(w, $"reward-{name}-{theme.ToString().ToLowerInvariant()}");
                Click(Find<Button>(w, "RewardClose"));
                Assert.False(w.IsVisible);
            }
        }
        var day = new Reward(RewardKind.Reached, 980, 465, 465, 52, 64) { Week = Week(4), Feierabend = 980 };
        Show("start", day, Liveliness.Normal, .4, "Feierabend!", "+0:52");
        Show("reached", day, Liveliness.Normal, 1.9, "Feierabend!", "+1:04");
        Show("party", day, Liveliness.Party, 2, "Feierabend!", "+1:04");
        Show("calm", day, Liveliness.Calm, 0, "Feierabend!", "+1:04");
        Show("overtime", day with { Kind = RewardKind.Overtime, Now = 1060, Worked = 545, Balance = 144 }, Liveliness.Normal, 5, "Feierabend! And then some.", "+2:24");
        Show("short", day with { Kind = RewardKind.Short, Now = 910, Worked = 430, Balance = 17, Week = Week(3) }, Liveliness.Normal, 5, "Done for today", "+0:17");
        Show("week", day with { Kind = RewardKind.WeekDone, Now = 890, WorkedThisWeek = 1930, Balance = 94, Week = Week(5) }, Liveliness.Normal, 2.1, "Week done!", "+1:34");
        Show("goal", day with { Kind = RewardKind.Goal }, Liveliness.Normal, 5, "Goal reached", "");
        Show("plus", day with { Kind = RewardKind.BackInPlus, Balance = 4 }, Liveliness.Normal, 5, "Back in the plus", "");
        Show("morning", day with { Kind = RewardKind.Morning, Now = 485 }, Liveliness.Normal, 5, "Good morning", "");
        Show("break", day with { Kind = RewardKind.BreakDone }, Liveliness.Normal, 5, "Welcome back", "");

        var settings = Open(t, "Settings");
        Click(Find<Button>(settings, "Section_Reminders"));
        Shot(settings, "settings-reminders");
        Find<ComboBox>(settings, "Liveliness").SelectedIndex = 0;
        Settle();
        Assert.Equal(Liveliness.Off, t.Tracker.Preferences.Liveliness);
        Assert.False(Find<Button>(settings, "ShowReward").IsVisible);
        settings.Close();
    });

    /// <summary>Opens what the app would show in the corner.</summary>
    private static QuestionPopup Ask(TestTracker t, Presence presence, QuestionKind kind, DateOnly date, int from, int to = 0)
    {
        var w = new QuestionPopup(t.Tracker, presence, new(kind, date, from, to));
        w.Show();
        Settle();
        return w;
    }

    private static string Text(Window w, string name) => Find<TextBlock>(w, name).Text!;
    private static string Says(Window w, string button) => Avalonia.Automation.AutomationProperties.GetName(Find<Button>(w, button))!;

    [Fact]
    public Task Coming_back_can_be_answered_with_one_click() => On(t =>
    {
        var presence = new Presence(t.Tracker, t.Store);
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var shown = new QuestionPopup(t.Tracker, presence, new(QuestionKind.Away, Today, 825, 855)) { RequestedThemeVariant = theme };
            shown.Show();
            Settle();
            Shot(shown, "question-away-" + theme);
            Click(Find<Button>(shown, "More"));
            Shot(shown, "question-more-" + theme);
            Click(Find<Button>(shown, "Answer_Still"));
            Assert.False(shown.IsVisible);
        }
        var w = Ask(t, presence, QuestionKind.Away, Today, 825, 855);
        Assert.Equal(("You were away for 30 min", "13:45 to 14:15"), (Text(w, "QuestionTitle"), Text(w, "QuestionText")));
        Assert.Equal($"Still Webshop relaunch, Feierabend {Words.Moment(t.Tracker.Feierabend)}", Says(w, "Answer_Still"));
        Assert.Equal($"Break, Feierabend {Words.Moment(t.Tracker.Feierabend + 30)}", Says(w, "Answer_Break"));
        var before = t.Show();
        Click(Find<Button>(w, "Answer_Break"));
        Assert.Contains("13:45-14:15 break", t.Show());
        Assert.Equal("Break, 13:45 to 14:15", Text(w, "QuestionDone"));
        Shot(w, "question-done");
        Click(Find<Button>(w, "QuestionUndo"));
        Assert.Equal(before, t.Show());

        Click(Find<Button>(w, "More"));
        Find<TextBox>(w, "AwayFrom").Text = "14:30";
        Click(Find<Button>(w, "AwaySet"));
        Assert.StartsWith("Type two times", Text(w, "AwayProblem"));
        Find<TextBox>(w, "AwayFrom").Text = "13:50";
        Find<TextBox>(w, "AwayTo").Text = "1410";
        Find<ComboBox>(w, "AwayWhat").SelectedIndex = 2;
        Click(Find<Button>(w, "AwaySet"));
        Assert.Contains("13:50-14:10 Customer portal", t.Show());
        t.Tracker.StartBreak(); // something else happened
        Assert.False(w.IsVisible);
        t.Tracker.EndBreak();

        w = Ask(t, presence, QuestionKind.Away, Today, 852, 860);
        Click(Find<Button>(w, "More"));
        Click(Find<Button>(w, "AwayLeft"));
        Assert.Equal((Status.Done, 852), (t.Tracker.Status, t.Tracker[Today].Left));
        w.Close();
        Assert.Empty(presence.Open);
    });

    [Fact]
    public Task A_question_put_off_waits_on_the_page_of_today() => On(t =>
    {
        var presence = new Presence(t.Tracker, t.Store);
        Click(Find<Button>(Ask(t, presence, QuestionKind.Away, Today, 825, 855), "Later"));
        Assert.Single(presence.Open);
        var w = Open(t, "Today");
        Shot(w, "today-away");
        Find<Button>(w, "AnswerAway_825");
        var popup = Ask(t, presence, QuestionKind.Away, Today, 825, 855);
        Click(Find<Button>(popup, "Answer_Break"));
        popup.Close();
        Assert.Empty(presence.Open);
        w.Close();
    });

    [Fact]
    public Task Forgotten_breaks_clock_ins_and_clock_outs_are_asked_for() => On(t =>
    {
        var presence = new Presence(t.Tracker, t.Store);
        t.Tracker.StartBreak();
        t.At("14:54");
        var w = Ask(t, presence, QuestionKind.BreakOver, Today, 860, 894);
        Assert.Equal("34 min so far", Text(w, "QuestionText"));
        Shot(w, "question-break");
        t.At("14:55");
        w.Tick();
        Assert.Equal("35 min so far", Text(w, "QuestionText"));
        Click(Find<Button>(w, "Answer_Back"));
        Assert.Equal(Status.Working, t.Tracker.Status);
        w.Close();

        t.At("07:55", 1);
        w = Ask(t, presence, QuestionKind.ClockOut, Today, 1008);
        Assert.Equal("Did you leave at 16:48 yesterday?", Text(w, "QuestionTitle"));
        Shot(w, "question-left");
        Click(Find<Button>(w, "Answer_Yes"));
        Assert.Equal(1008, t.Tracker[Today].Left);
        Click(Find<Button>(w, "QuestionUndo"));
        Find<TextBox>(w, "LeftAt").Text = "17:10";
        Click(Find<Button>(w, "LeftSet"));
        Assert.Equal(1030, t.Tracker[Today].Left);
        w.Close();

        t.At("08:20", 1);
        w = Ask(t, presence, QuestionKind.ClockIn, Today.AddDays(1), 472);
        Shot(w, "question-morning");
        Assert.StartsWith("From 07:52, Feierabend ", Says(w, "Answer_From"));
        Click(Find<Button>(w, "Answer_From"));
        Assert.Equal(472, t.Tracker[Today.AddDays(1)].Came);
        w.Close();
    });

    [Fact]
    public Task When_to_ask_can_be_set() => On(t =>
    {
        var w = Open(t, "Settings");
        Section(w, "Reminders");
        var presence = new Presence(t.Tracker, t.Store);
        Find<ComboBox>(w, "AwayMinutes").SelectedIndex = 2;
        Assert.Equal(20, presence.AtLeast);
        foreach (var name in new[] { "AskAway", "AskClockIn", "AskClockOut" })
            Find<CheckBox>(w, name).IsChecked = false;
        Settle();
        Assert.Equal((false, false, false), (presence.AskAway, presence.AskClockIn, presence.AskClockOut));
        Assert.False(Find<ComboBox>(w, "AwayMinutes").IsEnabled);
        w.Close();
    });

    [Fact]
    public void Both_goals_are_marked_on_the_bar_of_the_week()
    {
        (double?, double?) Marks(int worked, int own, int contract) => new WeekBar([("#D0432A", worked)], own, contract).Marks(1000);
        Assert.Equal((800d, 998d), Marks(500, 800, 1000));
        Assert.Equal((500d, 400d), Marks(2000, 1000, 800)); // beyond both
        Assert.Equal((998d, 991d), Marks(100, 1000, 1000)); // the same: next to each other
        Assert.Equal((null, 998d), Marks(0, 0, 1000));
        Assert.Equal((991d, 998d), Marks(0, 999, 1000));
    }

    [Fact]
    public Task Entries_are_drawn_moved_and_resized_with_the_mouse() => On(t =>
    {
        var w = Open(t, "Week");
        var peer = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(Find<Calendar.Face>(w, "Calendar"));
        Assert.Equal(("Entries of the week", true), (peer.GetName(), peer.IsControlElement())); // for screen readers
        Drag(w, At(w, 0, 17 * 60), At(w, 0, 18 * 60 + 30));
        Assert.EndsWith("16:50-17:00 break, 17:00-18:30 Webshop relaunch", t.Show(Monday));
        Shot(w, "week");
        Click(InPopup<Button>("Pick_3"));
        Assert.EndsWith("17:00-18:30 Support", t.Show(Monday));

        Drag(w, At(w, 0, 17 * 60 + 45), At(w, 2, 18 * 60 + 45)); // to Wednesday, an hour later
        Assert.EndsWith("15:50-18:00 break, 18:00-19:30 Support", t.Show(Monday.AddDays(2)));
        Drag(w, At(w, 2, 19 * 60 + 28), At(w, 2, 20 * 60)); // its lower edge
        Assert.EndsWith("18:00-20:00 Support", t.Show(Monday.AddDays(2)));
        w.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
        Settle();
        Assert.EndsWith("18:00-19:30 Support", t.Show(Monday.AddDays(2)));

        Drag(w, At(w, 0, 16 * 60), At(w, 0, 16 * 60 + 30)); // on General time a new entry is drawn
        Assert.Contains("15:30-16:00 G, 16:00-16:30 Support, 16:30-16:50 G", t.Show(Monday));
        w.Close();
    });

    [Fact]
    public Task Deleting_an_entry_asks_again_on_the_button() => On(t =>
    {
        var w = Open(t, "Week");
        Drag(w, At(w, 0, 17 * 60), At(w, 0, 18 * 60 + 30));
        Click(InPopup<Button>("Pick_3"));
        Assert.EndsWith("17:00-18:30 Support", t.Show(Monday));
        Drag(w, At(w, 0, 17 * 60 + 45), At(w, 0, 17 * 60 + 45)); // a click on the entry opens its popup
        var delete = InPopup<Button>("EditDelete");
        Click(delete);
        Assert.EndsWith("17:00-18:30 Support", t.Show(Monday)); // the first click only asks
        Assert.Equal("armed", delete.Tag);
        Shot(w, "delete-asks");
        Click(delete);
        Assert.DoesNotContain("Support", t.Show(Monday));
        w.Close();
    });

    [Fact]
    public Task Nothing_can_be_drawn_into_the_future() => On(t =>
    {
        var w = Open(t, "Week");
        Drag(w, At(w, 4, 9 * 60), At(w, 4, 11 * 60));
        Assert.Equal("", t.Show(Today.AddDays(1)));
        Drag(w, At(w, 3, 15 * 60), At(w, 3, 17 * 60));
        Assert.EndsWith("13:05- Webshop relaunch", t.Show());
        w.Close();
    });

    [Fact]
    public Task Times_can_be_typed_and_blocks_reached_with_the_keyboard() => On(t =>
    {
        var w = Open(t, "Week");
        Find<Calendar.Face>(w, "Calendar").Focus();
        foreach (var key in new[] { Key.Down, Key.Down, Key.Down, Key.Enter }) // Monday: project, break, project
            w.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        var to = InPopup<TextBox>("EditTo");
        Assert.Equal("15:30", to.Text);
        to.Text = "nonsense";
        Click(InPopup<Button>("EditDone"));
        Assert.True(InPopup<TextBlock>("EditProblem").IsVisible);
        to.Text = "1615";
        Click(InPopup<Button>("EditDone"));
        Assert.Contains("12:35-16:15 Customer portal, 16:15-16:50 G", t.Show(Monday));

        Click(Find<Button>(w, "AddTime"));
        InPopup<ComboBox>("NewDay").SelectedIndex = 1;
        InPopup<TextBox>("NewFrom").Text = "18";
        InPopup<TextBox>("NewTo").Text = "19:00";
        Click(InPopup<Button>("Pick_2"));
        Assert.EndsWith("16:30-18:00 break, 18:00-19:00 Customer portal", t.Show(Monday.AddDays(1)));
        w.Close();
    });

    [Fact]
    public Task The_mini_timer_runs_and_switches() => On(t =>
    {
        var opened = false;
        var mini = new MiniTimer(t.Tracker, () => opened = true);
        mini.ShowTimer();
        Shot(mini, "mini");
        Assert.Equal(["1:15", ":12"], Find<StackPanel>(mini, "MiniTime").Children.OfType<TextBlock>().Select(x => x.Text));
        t.At("14:20:13"); mini.Tick();
        Assert.Equal(":13", Find<StackPanel>(mini, "MiniTime").Children.OfType<TextBlock>().Last().Text);
        Click(Find<Button>(mini, "Mini_2"));
        Assert.Equal(2, t.Tracker.Running);
        Click(Find<Button>(mini, "MiniBreak"));
        Shot(mini, "mini-break");
        Click(Find<Button>(mini, "MiniMain"));
        Assert.Equal(2, t.Tracker.Running);
        Click(Find<Button>(mini, "MiniMain"));
        Assert.Equal(Status.Done, t.Tracker.Status);
        Shot(mini, "mini-done");
        Click(Find<Button>(mini, "MiniOpen"));
        Assert.True(opened);
        Assert.False(mini.IsVisible);
    });

    [Fact]
    public Task Projects_and_goals_are_edited() => On(t =>
    {
        var w = Open(t, "Projects");
        Click(Find<Button>(w, "NewProject"));
        Shot(w, "project-new");
        Find<TextBox>(w, "NewName").Text = "Intranet";
        Find<TextBox>(w, "NewCode").Text = "5000";
        Click(Find<Button>(w, "AddProject"));
        Assert.Equal("5000", t.Tracker.Find(4).CostCentreOn(Monday));
        Shot(w, "projects");
        Click(Find<Button>(w, "Project_1"));
        Find<TextBox>(w, "EditCode").Text = "4712";
        Shot(w, "project");
        Click(Find<Button>(w, "SaveProject"));
        Assert.Equal(("4711", "4712"), (t.Tracker.Find(1).CostCentreOn(Monday), t.Tracker.Find(1).CostCentreOn(Today)));
        Click(Find<Button>(w, "Project_4"));
        Click(Find<Button>(w, "ArchiveProject"));
        Assert.DoesNotContain(t.Tracker.ActiveProjects, p => p.Id == 4);
        Assert.False(Find<Button>(w, "Project_4").IsEffectivelyVisible);
        Click(Find<Button>(w, "ShowArchived"));
        Assert.True(Find<Button>(w, "Project_4").IsEffectivelyVisible);
        Click(Find<Button>(w, "ShowArchived"));

        w.Go("Settings");
        Shot(w, "settings");
        Find<TextBox>(w, "Own4").Focus();
        Find<TextBox>(w, "Own4").Text = "5";
        Find<TextBox>(w, "Contract0").Focus();
        Settle();
        Assert.Equal(300, t.Tracker.Goals.OwnFor(4));
        Assert.Equal(462, t.Tracker.Goals.Contract[0]);
        w.Close();
    });

    [Fact]
    public Task Balance_and_vacation_are_on_every_page() => On(t =>
    {
        t.Tracker.SetStart(new(Monday, 390, 25));
        var w = Open(t, "Today");
        foreach (var page in new[] { "Today", "Week", "Month", "Year", "WhatIf", "Projects", "Export", "Settings" })
        {
            w.Go(page);
            Assert.Equal(("+5:37", "25 days"), (Find<TextBlock>(w, "VitalBalance").Text, Find<TextBlock>(w, "VitalVacation").Text));
        }
        w.Go("Settings");
        t.At("14:21");
        w.Tick();
        Assert.Equal("+5:38", Find<TextBlock>(w, "VitalBalance").Text); // it moves while working
        Find<TextBox>(w, "StartBalance").Focus();
        t.At("14:22");
        w.Tick();
        Assert.Equal("+5:39", Find<TextBlock>(w, "VitalBalance").Text); // also while something is typed
        Find<TextBox>(w, "StartBalance").Text = "-2:30";
        Find<TextBox>(w, "StartVacation").Focus();
        Settle();
        Assert.Equal(-150, t.Tracker.StartingPoint.Balance);
        Assert.Equal("−3:21", Find<TextBlock>(w, "VitalBalance").Text);
        w.Close();
    });

    private static T InBalancePopup<T>(string name) where T : Control
    {
        Settle();
        return (BalanceView.Current?.Content as Control)!.GetVisualDescendants().OfType<T>().First(c => c.Name == name);
    }

    [Fact]
    public Task Days_off_and_corrections_are_added_on_the_balance_page() => On(t =>
    {
        t.Tracker.SetStart(new(new(2027, 1, 4), 390, 25));
        var w = Open(t, "Month");
        Click(Find<Button>(w, "AddAbsence"));
        InBalancePopup<CalendarDatePicker>("AbsenceFrom").SelectedDate = new(2027, 1, 4);
        InBalancePopup<CalendarDatePicker>("AbsenceTo").SelectedDate = new(2027, 1, 8);
        Click(InBalancePopup<Button>("AbsenceSave"));
        Assert.Equal(21, t.Tracker.Vacation.Available); // Epiphany is free anyway
        Click(Find<Button>(w, "Day_22"));
        Click(Find<Button>(w, "PickVacation"));
        Assert.DoesNotContain(w.GetVisualDescendants(), c => c is CheckBox { Name: "PickHalf" }); // not every employer has half days
        t.Tracker.SetHalfDays(AbsenceKind.Vacation, true);
        Find<CheckBox>(w, "PickHalf").IsChecked = true;
        Click(Find<Button>(w, "PickSick"));
        Assert.DoesNotContain(w.GetVisualDescendants(), c => c is CheckBox { Name: "PickHalf" }); // sick days are still whole days
        Click(Find<Button>(w, "PickVacation"));
        Assert.Equal("20.5", ((TextBlock)Find<StackPanel>(w, "Vacation_available").Children[0]).Text); // before it is set, the page already says what it will be
        Assert.Equal(21, t.Tracker.Vacation.Available);
        Click(Find<Button>(w, "PickApply"));
        Assert.Equal(new VacationDays(20.5m, 0.5m, 4), t.Tracker.Vacation);
        Click(Find<Button>(w, "Correct"));
        InBalancePopup<TextBox>("CorrectionHours").Text = "five";
        Click(InBalancePopup<Button>("CorrectionSave"));
        Assert.Empty(t.Tracker.Corrections);
        InBalancePopup<TextBox>("CorrectionHours").Text = "-1,5";
        Click(InBalancePopup<Button>("CorrectionSave"));
        Assert.Equal("+4:07", Find<TextBlock>(w, "BalanceNow").Text);
        Shot(w, "balance");
        Click(Find<Button>(w, "RemoveCorrection_1"));
        Assert.Equal("+5:37", Find<TextBlock>(w, "BalanceNow").Text);
        Click(Find<Button>(w, "NextMonth"));
        Click(Find<Button>(w, "PreviousMonth"));
        Click(Find<Button>(w, "Day_12"));
        Click(Find<Button>(w, "DayTimes"));
        Assert.Equal(Monday, Find<Calendar.Face>(w, "Calendar").Dates[0]);
        w.Close();
    });

    [Fact]
    public Task Several_days_are_picked_for_a_longer_leave_and_the_vacation_updates_before_it_is_set() => On(t =>
    {
        t.Tracker.SetStart(new(new(2027, 1, 4), 390, 25));
        t.Tracker.SetGoals(t.Tracker.Goals.WithHoliday("christmas-eve", true, true));
        var w = Open(t, "Month");
        string Available() => ((TextBlock)Find<StackPanel>(w, "Vacation_available").Children[0]).Text!;
        foreach (var day in new[] { 18, 19, 20, 21 })
            Click(Find<Button>(w, "Day_" + day));
        Click(Find<Button>(w, "Day_19")); // picked again, so it is taken away
        Assert.Equal(("22", 25m), (Available(), t.Tracker.Vacation.Available)); // 18, 20 and 21 January: 3 days
        Click(Find<Button>(w, "PickSick"));
        Assert.Equal("25", Available()); // sick days take no vacation
        Click(Find<Button>(w, "PickVacation"));
        Shot(w, "balance-picked");
        Click(Find<Button>(w, "PickApply"));
        Assert.Equal((22m, 3m), (t.Tracker.Vacation.Available, t.Tracker.Vacation.Planned + t.Tracker.Vacation.Used));
        Assert.Equal("22", Available());
        Assert.False(BalanceView.Picking);
        t.Tracker.SetAbsence(Monday, Monday, new(AbsenceKind.Sick, false));
        t.Tracker.SetAbsence(Monday.AddDays(1), Monday.AddDays(1), new(AbsenceKind.Vacation, false));
        t.Tracker.SetAbsence(Monday.AddDays(2), Monday.AddDays(2), new(AbsenceKind.TimeOff, true));
        w.Go("Week");
        Shot(w, "week-days-off");
        w.Close();
    });

    [Fact]
    public Task Days_are_picked_with_the_mouse_like_cells_in_Excel() => On(t =>
    {
        t.Tracker.SetStart(new(new(2027, 1, 4), 390, 25));
        var w = Open(t, "Month");
        Point Day(int day) => Find<Button>(w, "Day_" + day) is var b ? b.TranslatePoint(new(b.Bounds.Width / 2, b.Bounds.Height / 2), w)!.Value : default;
        string Picked() => string.Join(' ', Enumerable.Range(1, 31).Where(d => Find<Button>(w, "Day_" + d).Tag is true));
        void Mouse(int from, int to, RawInputModifiers keys = RawInputModifiers.None)
        {
            var (a, b) = (Day(from), Day(to));
            w.MouseDown(a, MouseButton.Left, keys);
            w.MouseMove(new((a.X + b.X) / 2, (a.Y + b.Y) / 2), keys | RawInputModifiers.LeftMouseButton);
            w.MouseMove(b, keys | RawInputModifiers.LeftMouseButton);
            Settle();
            w.MouseUp(b, MouseButton.Left, keys);
            Settle();
        }
        Mouse(20, 26);
        Assert.Equal("20 21 22 25 26", Picked()); // no weekend
        Assert.Equal("20", ((TextBlock)Find<StackPanel>(w, "Vacation_available").Children[0]).Text);
        Mouse(21, 22, RawInputModifiers.Control); // begins on a picked day, so it takes away
        Assert.Equal("20 25 26", Picked());
        Mouse(28, 29, RawInputModifiers.Control);
        Assert.Equal("20 25 26 28 29", Picked());
        Shot(w, "balance-dragged");
        Mouse(19, 18); // a new selection, backwards
        Assert.Equal("18 19", Picked());
        Mouse(21, 21, RawInputModifiers.Shift);
        Assert.Equal("19 20 21", Picked());
        Mouse(20, 20);
        Assert.Equal("20", Picked());
        Mouse(20, 20); // clicked again
        Assert.Equal("", Picked());

        var start = Day(20);
        w.MouseDown(start, MouseButton.Left);
        w.MouseMove(Day(21), RawInputModifiers.LeftMouseButton);
        t.At("14:21");
        w.Tick(); // the minute must not end the drag
        w.MouseMove(Day(22), RawInputModifiers.LeftMouseButton);
        w.MouseUp(Day(22), MouseButton.Left);
        Assert.Equal("20 21 22", Picked());
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Equal("", Picked());
        Mouse(20, 22);
        Click(Find<Button>(w, "PickApply"));
        Assert.Equal((3, 22m), (t.Tracker.Absences.Count, t.Tracker.Vacation.Available));
        t.Tracker.SetGoals(t.Tracker.Goals.WithHoliday("christmas-eve", true, true).WithHoliday("new-years-eve", true, true));
        for (var month = 1; month < 12; month++)
            Click(Find<Button>(w, "NextMonth"));
        Mouse(20, 31);
        Assert.Equal("13", ((TextBlock)Find<StackPanel>(w, "Vacation_available").Children[0]).Text); // 8 whole days, and half of 24 and 31 December
        Shot(w, "balance-december");
        w.Close();
    });

    [Fact]
    public Task Week_month_and_year_are_one_page() => On(t =>
    {
        var w = Open(t, "Calendar");
        double Right() => Find<Border>(w, "Views") is var v ? v.TranslatePoint(new(v.Bounds.Width, 0), w)!.Value.X : 0;
        double Top() => Find<Border>(w, "Views").TranslatePoint(default, w)!.Value.Y;
        Assert.Equal(Monday, Find<Calendar.Face>(w, "Calendar").Dates[0]); // the week is what it starts with
        var (x, y) = (Right(), Top());
        foreach (var view in new[] { "Month", "Year", "Week" })
        {
            Click(Find<Button>(w, "Show" + view));
            Assert.Equal((x, y), (Right(), Top())); // the switch doesn't move under the mouse
        }
        Click(Find<Button>(w, "PreviousWeek"));
        Click(Find<Button>(w, "PreviousWeek")); // 28 December to 3 January
        Click(Find<Button>(w, "ShowMonth"));
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == "December 2026");
        Click(Find<Button>(w, "ShowYear"));
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == "2026");
        Click(Find<Button>(w, "ShowWeek"));
        Assert.Equal(new DateOnly(2026, 11, 30), Find<Calendar.Face>(w, "Calendar").Dates[0]);
        w.Go("Year");
        Click(Find<Button>(w, "NextYear"));
        Click(Find<Button>(w, "ShowWeek")); // the week has nothing to show in the future
        Assert.Equal(Monday, Find<Calendar.Face>(w, "Calendar").Dates[0]);
        w.Go("Month");
        w.Go("Today");
        Click(Find<Button>(w, "NavCalendar"));
        Assert.True(w.IsOn("Month")); // it opens as it was left
        w.Close();
        t.Restart();
        Assert.Equal("Month", t.Tracker.CalendarView);
    });

    [Fact]
    public Task Breaks_are_planned_in_the_year() => On(t =>
    {
        t.Tracker.SetStart(new(new(2027, 1, 4), 390, 25));
        t.Tracker.SetAbsence(new DateOnly(2027, 8, 9), new(2027, 8, 20), new(AbsenceKind.Vacation, false));
        var w = Open(t, "Month");
        Click(Find<Button>(w, "ShowYear"));
        string Left() => Find<TextBlock>(w, "YearVacation").Text!;
        Assert.Equal("15 days", Left());
        var may = Find<Button>(w, "Break_0506");
        w.MouseMove(may.TranslatePoint(new(30, 20), w)!.Value);
        Settle();
        Shot(w, "year");
        Click(may);
        Assert.Equal(("14 days", AbsenceKind.Vacation), (Left(), t.Tracker.AbsenceOn(new(2027, 5, 7))!.Value.Kind));
        Assert.DoesNotContain(w.GetVisualDescendants(), c => c is Button { Name: "Break_0506" });

        Point Day(DateOnly d) => Find<MonthDots>(w, "Dots_" + d.Month) is var m ? m.TranslatePoint(m.Center(d), w)!.Value : default;
        void Drag(DateOnly a, DateOnly b)
        {
            w.MouseDown(Day(a), MouseButton.Left);
            w.MouseMove(Day(b), RawInputModifiers.LeftMouseButton);
            t.At("14:21");
            w.Tick(); // the minute must not end the drag
            Assert.True(YearView.Dragging);
            w.MouseUp(Day(b), MouseButton.Left);
            Settle();
            Assert.False(YearView.Dragging);
        }
        Drag(new(2027, 2, 18), new(2027, 2, 23)); // over a weekend
        Assert.Equal("10 days", Left());
        Drag(new(2027, 2, 19), new(2027, 2, 18));
        Assert.Equal("12 days", Left());
        Drag(new(2027, 1, 4), new(2027, 1, 5)); // gone by
        Assert.Equal("12 days", Left());

        Click(Find<Button>(w, "BreaksLong"));
        Shot(w, "year-weeks");
        Click(Find<Button>(w, "PreviousYear"));
        Click(Find<Button>(w, "ThisYear"));
        Click(Find<Button>(w, "BreaksShort"));
        Click(Find<Button>(w, "OpenMonth_8"));
        Assert.True(Find<Button>(w, "Day_9").IsVisible);

        t.At("09:00", 365);
        w.Go("Today");
        t.Tracker.AddDays("Import", [.. Enumerable.Range(0, 340).Select(Today.AddDays).Where(d => t.Tracker.Goals.IsWorkday(d) && t.Tracker.AbsenceOn(d) is null)
            .Select(d => new Day(d) { Came = 480, Left = 950 + d.Day * 7 % 90 })]); // a year of longer and shorter days
        w.Go("Today");
        w.Go("Month");
        Click(Find<Button>(w, "ShowYear"));
        Click(Find<Button>(w, "PreviousYear"));
        Shot(w, "year-over");
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), b => b.Text?.EndsWith("to the standard hours") == true);
        t.At("14:20");
        w.Go("Today");
        w.Close();
    });

    [Fact]
    public Task The_app_quits_when_the_installer_closes_the_taskbar_timer() => On(t =>
    {
        var bar = new TaskbarTimer(t.Tracker, () => { });
        var asked = 0;
        bar.AskedToClose += () => asked++;
        bar.Show();
        bar.Close();
        Settle();
        Assert.Equal((1, true), (asked, bar.IsVisible)); // still there until the app itself ends
    });

    [Fact]
    public Task A_scenario_starts_from_what_happened_and_the_goal() => On(t =>
    {
        t.Tracker.SetStart(new(Monday, 390, 25));
        var w = Open(t, "WhatIf");
        string Value(string name) => Find<TextBlock>(w, name).Text!;
        var balance = Value("PlanBalanceWeek");
        var (scenario, store) = t.Tracker.Scenario();
        using (store)
        {
            var next = Enumerable.Range(1, 7).Select(Today.AddDays).First(d => scenario.OwnOn(d) > 0);
            Assert.Equal(scenario.OwnOn(next), scenario.Worked(next)); // filled up to the goal
            Assert.True(t.Tracker[next].IsEmpty); // the real days stay as they are
        }
        Assert.False(Find<Button>(w, "StartOver").IsEnabled);
        Assert.StartsWith("+", balance);
        Shot(w, "whatif");
        var before = Find<TextBlock>(w, "PlanBalanceWeek").Text;
        Drag(w, At(w, 4, 13 * 60 + 28), At(w, 4, 16 * 60)); // the sun of Friday moves to 16:00
        BlockEditor.Current?.Hide();
        Assert.NotEqual(before, Find<TextBlock>(w, "PlanBalanceWeek").Text);
        Assert.True(Find<Button>(w, "StartOver").IsEnabled);
        Shot(w, "whatif-moved");
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        Shot(w, "whatif-dark");
        w.Close();
        // A day off in the real data shows in a what-if without goal hours, in the days-off look.
        var day = Enumerable.Range(1, 7).Select(Today.AddDays).First(d => t.Tracker.Goals.IsWorkday(d));
        t.Tracker.SetAbsence(day, day, new(AbsenceKind.Vacation, false));
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        var off = Open(t, "WhatIf");
        Assert.Empty(t.Tracker.HalfDays);
        Shot(off, "whatif-day-off");
        off.Close();
    });

    [Fact]
    public Task Timers_have_layouts_and_new_standard_hours_ask_from_when() => On(t =>
    {
        var w = Open(t, "Settings");
        Section(w, "Display");
        Click(Find<Button>(w, "Mini_Medium"));
        Assert.Equal((true, MiniLayout.Medium), (t.Tracker.MiniOn, t.Tracker.MiniLayout));
        if (OperatingSystem.IsWindows())
        {
            Click(Find<Button>(w, "Taskbar_Small"));
            Find<CheckBox>(w, "TaskbarOn").IsChecked = false;
            Settle();
            Assert.Equal((false, TaskbarLayout.Small), (t.Tracker.TaskbarOn, t.Tracker.TaskbarLayout));
        }
        else // there is nothing to switch on
            Assert.DoesNotContain(w.GetVisualDescendants().OfType<Control>(), c => c.Name == "TaskbarOn" || c.Name?.StartsWith("Taskbar_") == true);
        // GNOME has room for a text in its top bar.
        w.Close();
        t.Tracker.SetTaskbar(true, TaskbarLayout.Balance);
        Assert.Equal("Webshop relaunch 1:15  ·  Feierabend 16:20  ·  Balance −0:53", Words.Panel(t.Tracker));
        var real = LinuxTray.ShowsText;
        LinuxTray.ShowsText = true;
        w = Open(t, "Settings");
        Section(w, "Display");
        Shot(w, "settings-display-gnome");
        Click(Find<Button>(w, "Taskbar_Small"));
        Assert.Equal("1:15", Words.Panel(t.Tracker));
        LinuxTray.ShowsText = real;
        var heights = new List<double>();
        foreach (var layout in Enum.GetValues<MiniLayout>())
        {
            t.Tracker.SetMini(true, layout);
            var mini = new MiniTimer(t.Tracker, () => { });
            mini.ShowTimer();
            Settle();
            heights.Add(mini.Bounds.Height);
            Shot(mini, "mini-" + layout);
            mini.Hide();
        }
        Assert.True(heights[0] < heights[1] && heights[1] < heights[2]);
        Section(w, "Hours");

        Find<TextBox>(w, "Contract0").Focus();
        Find<TextBox>(w, "Contract0").Text = "6";
        Find<TextBox>(w, "Contract3").Focus();
        Find<TextBox>(w, "Contract3").Text = "5.5";
        Find<TextBox>(w, "Contract0").Focus();
        Settle();
        Assert.Equal(462, t.Tracker.Goals.Contract[0]);
        Shot(w, "settings-top");
        Click(Find<Button>(w, "ContractFromDay"));
        Assert.Equal((462, 330, 360), (t.Tracker.ContractOn(Monday), t.Tracker.ContractOn(Today), t.Tracker.ContractOn(Monday.AddDays(7))));
        Click(Find<Button>(w, "SameHours"));
        Click(Find<Button>(w, "ContractFromDay"));
        Assert.Equal(Goals.Week(360), t.Tracker.Goals.Contract);
        w.Close();
    });

    [Fact]
    public Task The_deck_is_switched_on_in_the_settings() => On(t =>
    {
        var w = Open(t, "Settings");
        Section(w, "App");
        Assert.False(Find<ContentControl>(w, "DockhandState").IsVisible);
        Find<CheckBox>(w, "Dockhand").IsChecked = true;
        Assert.StartsWith("Dockhand isn't running", ((TextBlock)Find<ContentControl>(w, "DockhandState").Content!).Text);
        Assert.False(Find<StackPanel>(w, "TogetherSwitches").IsEnabled);
        Assert.StartsWith("Dockhand isn't running", Find<TextBlock>(w, "TogetherWhy").Text);
        Find<StackPanel>(w, "TogetherSwitches").BringIntoView();
        Shot(w, "settings-dockhand");
        Find<CheckBox>(w, "Dockhand").IsChecked = false;
        Assert.False(Find<ContentControl>(w, "DockhandState").IsVisible);
        w.Close();
    });

    [Fact]
    public Task Holidays_workdays_and_breaks_are_settings() => On(t =>
    {
        t.Tracker.SetStart(new(new(2027, 1, 4), 0, 25));
        var w = Open(t, "Settings");
        Assert.Equal(2310, t.Tracker.Goals.ContractPerWeek);
        Find<CheckBox>(w, "Workday4").IsChecked = false;
        Find<CheckBox>(w, "Workday5").IsChecked = true;
        Settle();
        Shot(w, "settings-hours");
        Assert.Equal(Goals.Week(462), t.Tracker.Goals.Contract); // it asks first
        Find<CheckBox>(w, "Workday5").IsChecked = false;
        Click(Find<Button>(w, "ContractFromDay"));
        Assert.Equal(1848, t.Tracker.Goals.ContractPerWeek);
        Assert.Equal((462, 0), (t.Tracker.ContractOn(new(2027, 1, 8)), t.Tracker.ContractOn(Today.AddDays(1))));
        Find<TextBox>(w, "BreakAfter").Text = "9";
        Find<TextBox>(w, "BreakMinutes").Focus();
        Find<TextBox>(w, "BreakAfter").Focus();
        Find<TextBox>(w, "BreakMinutes").Focus();
        Settle();
        Assert.False(t.Tracker.LacksBreak(Monday.AddDays(1)));

        Section(w, "DaysOff");
        Assert.Equal(13, t.Tracker.Goals.Free.Count);
        Find<ComboBox>(w, "State").SelectedIndex = 2;
        Assert.False(Find<CheckBox>(w, "Holiday_plebiscite").IsChecked);
        Find<CheckBox>(w, "Holiday_plebiscite").IsChecked = true;
        Find<CheckBox>(w, "Holiday_epiphany").IsChecked = false;
        Find<ComboBox>(w, "Holiday_christmas-eve").SelectedIndex = 1; // half a day
        Find<ComboBox>(w, "Holiday_new-years-eve").SelectedIndex = 2;
        Assert.Equal(("christmas-eve", true), (string.Join(' ', t.Tracker.Goals.Half), t.Tracker.Goals.Free.Contains("new-years-eve")));
        Assert.Equal(15, t.Tracker.Goals.Free.Count);
        Assert.Equal(462, t.Tracker.ContractOn(new(2027, 1, 6)));
        Find<CheckBox>(w, "HalfDaysVacation").IsChecked = true;
        Find<CheckBox>(w, "HalfDaysTimeOff").IsChecked = true;
        Find<CheckBox>(w, "HalfDaysVacation").IsChecked = false;
        Settle();
        Assert.Equal([AbsenceKind.TimeOff], t.Tracker.HalfDays);
        Shot(w, "settings-daysoff");
        Find<ComboBox>(w, "Holiday_christmas-eve").BringIntoView();
        Shot(w, "settings-daysoff-end");

        Section(w, "App");
        Shot(w, "settings-app");
        Section(w, "Display");
        Shot(w, "settings-display");
        Find<ComboBox>(w, "Theme").SelectedIndex = 2;
        Find<TextBox>(w, "ShowFrom").Focus();
        Find<TextBox>(w, "ShowFrom").Text = "7";
        Find<TextBox>(w, "ShowTo").Focus();
        Find<TextBox>(w, "ShowTo").Text = "9"; // less than four hours
        Find<TextBox>(w, "ShowFrom").Focus();
        Find<ComboBox>(w, "Step").SelectedIndex = 0;
        Shot(w, "settings-display-dark");
        Assert.Equal(new Preferences { Theme = Theme.Dark, Language = Language.English, ShowFrom = 420, Step = 5 }, new Tracker(t.Store).Preferences);
        w.Close();
    });

    [Fact]
    public Task Every_page_says_what_matters_in_one_sentence() => On(t =>
    {
        t.Tracker.SetStart(new(Monday, 390, 25));
        var w = Open(t, "Week");
        string Text(string name) => Find<TextBlock>(w, name).Text!;
        Assert.Equal("29 h 55 min worked, 8 h 35 min to go", Text("WeekAnswer"));
        w.Go("WhatIf");
        Assert.StartsWith("+", Text("PlanBalanceWeek"));
        w.Close();
    });

    [Fact]
    public Task The_export_page_starts_empty_and_asks_two_questions() => On(t =>
    {
        t.Tracker.SetStart(new(Monday, 390, 25));
        var w = Open(t, "Export");
        string Text(string name) => Find<TextBlock>(w, name).Text!;
        bool Has(string name) { Settle(); return w.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name); }
        Shot(w, "export-first");
        Assert.All(new[] { "Add_Api", "Add_Excel", "Add_Json" }, name => Assert.True(Has(name)));
        Assert.False(Has("ExportSun"));

        Click(Find<Button>(w, "Add_Api"));
        Assert.False(Find<Button>(w, "ExportNextStep").IsEnabled);
        Click(Find<Button>(w, "Rule_Weekly"));
        Click(Find<Button>(w, "Weekly_3"));
        Click(Find<Button>(w, "Weekly_4")); // Friday was only the suggestion
        Click(Find<Button>(w, "Rule_Last"));
        Shot(w, "export-when");
        Click(Find<Button>(w, "ExportNextStep"));
        Type(w, "ConnectorName", "Company sync");
        Find<ComboBox>(w, "ExportRounding").SelectedIndex = 2; // builds the page anew, and the name stays
        Assert.Equal("Company sync", Find<TextBox>(w, "ConnectorName").Text);
        Shot(w, "export-details");
        Assert.Empty(new Exporter(t.Tracker, t.Store).Connectors); // nothing is saved before the end
        Click(Find<Button>(w, "ExportDone"));
        Assert.Equal([new(RuleKind.Weekly, 3), new(RuleKind.Last)], new Exporter(t.Tracker, t.Store)[1]!.Rules);
        Assert.Equal("Company sync", new Exporter(t.Tracker, t.Store)[1]!.Name);
        Assert.Equal(("Sync today", "Due today"), (Text("ExportAnswer"), Text("Connector_1")));
        Assert.True(Has("ExportSun"));
        Shot(w, "export-open");

        // A cost centre is missing, for Support and for time without a project
        Assert.Equal("Waits for the cost centre", Text("Status_11"));
        foreach (var id in new[] { 0, 3 })
        {
            Find<TextBox>(w, "CostCentre_" + id).Text = "100" + id;
            Click(Find<Button>(w, "SaveCostCentre_" + id));
        }
        Assert.Equal("1003", t.Tracker.Find(3).CostCentreOn(Today));
        Click(Find<Button>(w, "AddBreak_12"));
        Assert.Equal("Ready to go", Text("ExportNote"));
        Shot(w, "export-ready");
        Click(Find<Button>(w, "Day_11"));
        Click(Find<Button>(w, "MarkSent"));
        Assert.Equal("Sent", Text("Status_11"));
        Click(Find<Button>(w, "MarkNotSent"));
        Shot(w, "export-day");

        // A second one with the same format has its own name and days, and leaves the first one alone
        Click(Find<Button>(w, "Add_Api"));
        Click(Find<Button>(w, "NoRules"));
        Click(Find<Button>(w, "ExportDone"));
        Assert.Equal(("No fixed days", "Due today"), (Text("Connector_2"), Text("Connector_1")));
        Click(Find<Button>(w, "ChangeConnector"));
        Click(Find<Button>(w, "AddRule"));
        Find<ComboBox>(w, "RuleKind_0").SelectedIndex = 4;
        Find<ComboBox>(w, "RuleValue_0").SelectedIndex = 19;
        var key = new Exporter(t.Tracker, t.Store)[2]!.Key;
        Click(Find<Button>(w, "NewKey"));
        Assert.Equal(key, new Exporter(t.Tracker, t.Store)[2]!.Key); // it asks once more
        Click(Find<Button>(w, "NewKey"));
        Type(w, "ConnectorName", " ");
        Type(w, "ConnectorName", "Time sheet");
        var second = new Exporter(t.Tracker, t.Store)[2]!;
        Assert.Equal(("Time sheet", 20), (second.Name, second.Rules[0].Value));
        Assert.NotEqual(key, second.Key);
        Shot(w, "export-settings");
        Click(Find<Button>(w, "AddRule")); // the name is kept by what comes after it
        Assert.Equal("Time sheet", new Exporter(t.Tracker, t.Store)[2]!.Name);
        Click(Find<Button>(w, "Add_Excel"));
        Click(Find<Button>(w, "NoRules"));
        Click(Find<Button>(w, "ExportDone"));
        Click(Find<Button>(w, "Add_Json"));
        Click(Find<Button>(w, "NoRules"));
        Click(Find<Button>(w, "ExportDone"));
        Shot(w, "export-four");
        Click(Find<Button>(w, "ChangeConnector"));
        Click(Find<Button>(w, "RemoveConnector"));
        Click(Find<Button>(w, "KeepConnector"));
        Assert.True(Has("Tile_4"));
        Click(Find<Button>(w, "RemoveConnector"));
        Click(Find<Button>(w, "RemoveForGood"));
        Assert.False(Has("Tile_4"));
        Assert.Equal("Sync today", Text("ExportAnswer"));
        w.RequestedThemeVariant = ThemeVariant.Dark;
        Shot(w, "export-dark");
        w.Close();
    });

    [Fact]
    public Task Files_are_saved_and_the_days_are_done() => On(t =>
    {
        foreach (var id in new[] { 0, 3 })
            t.Tracker.SaveProject(t.Tracker.Find(id) with { CostCentres = [new(new(2000, 1, 1), "1000")] });
        t.Tracker.SetStart(new(Monday, 390, 25));
        var folder = Path.Combine(t.Folder, "files");
        var exporter = new Exporter(t.Tracker, t.Store);
        exporter.Save(exporter.Draft(ExportFormat.Excel) with { Rules = [new(RuleKind.Weekly, 3)], Target = folder });
        var w = Open(t, "Export");
        Assert.Equal("Clock out and export 4 days", Find<Button>(w, "ExportGo").Content);
        Click(Find<Button>(w, "WithoutToday"));
        Assert.Equal(["feierabend-2027-01-11-2027-01-13.csv"], Directory.GetFiles(folder).Select(Path.GetFileName));
        Assert.Equal("Exported", Find<TextBlock>(w, "Status_11").Text);
        Assert.Equal(Status.Working, t.Tracker.Status);
        Click(Find<Button>(w, "ExportGo"));
        Assert.Equal(Status.Done, t.Tracker.Status);
        Assert.Contains("feierabend-2027-01-14-2027-01-14.csv", Directory.GetFiles(folder).Select(Path.GetFileName));
        Assert.Equal("Everything is exported", Find<TextBlock>(w, "ExportAnswer").Text);
        Shot(w, "export-done");
        w.Close();
    });

    [Theory]
    [InlineData("echo \"$FEIERABEND_URL $FEIERABEND_KEY\"\nexit 0", null, "http://127.0.0.1:8767 secret")]
    [InlineData("echo Entering Monday\nexit 3", "Entering Monday", "Entering Monday")]
    [InlineData("exit 3", "send.sh stopped with error 3.", null)]
    [InlineData("echo Entering Monday\nprintf 'Unhandled exception. System.TimeoutException: The page didn’t open.\\n   at Program.Main()\\n' >&2\nexit 1", "The page didn’t open.", "Entering Monday")]
    [InlineData("echo Done\nsleep 30 &\nexit 0", null, "Done")] // like a browser that stays open
    public Task The_program_gets_the_key_and_says_how_it_goes(string text, string? problem, string? line) => OnAsync(async t =>
    {
        if (OperatingSystem.IsWindows())
            return; // the script is for a Unix shell
        var script = Path.Combine(t.Folder, "send.sh");
        File.WriteAllText(script, $"#!/bin/sh\n{text}\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var ended = new TaskCompletionSource<string?>();
        var run = new ProgramRun(() => "http://127.0.0.1:8767", new(1, ExportFormat.Api) { Key = "secret" }, [Monday, Today]);
        run.Finished += ended.SetResult;
        run.Start(script);
        for (var i = 0; i < 100 && !ended.Task.IsCompleted; i++)
        {
            await Task.Delay(50);
            Settle();
        }
        Assert.True(ended.Task.IsCompleted);
        Assert.Equal(problem, await ended.Task);
        Assert.Equal(line, run.Line);
        Assert.Equal(["-NoProfile", "-File", "a b.ps1"], run.Command("a b.ps1").ArgumentList);
    });

    [Fact]
    public Task The_page_shows_what_the_program_says_and_what_went_wrong() => OnAsync(async t =>
    {
        if (OperatingSystem.IsWindows())
            return; // the script is for a Unix shell
        foreach (var id in new[] { 0, 3 })
            t.Tracker.SaveProject(t.Tracker.Find(id) with { CostCentres = [new(new(2000, 1, 1), "1000")] });
        var (script, go) = (Path.Combine(t.Folder, "send.sh"), Path.Combine(t.Folder, "go"));
        File.WriteAllText(script, $"#!/bin/sh\necho Entering 11 January\nwhile [ ! -e '{go}' ]; do sleep 0.05; done\necho The page did not open >&2\nexit 1\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var exporter = new Exporter(t.Tracker, t.Store);
        exporter.Save(exporter.Draft(ExportFormat.Api) with { Name = "Company sync", Target = script });
        var w = Open(t, "Export");
        async Task Until(string name, string text)
        {
            for (var i = 0; i < 100 && w.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(b => b.Name == name)?.Text != text; i++)
            {
                await Task.Delay(50);
                Settle();
            }
            Assert.Equal(text, Find<TextBlock>(w, name).Text);
        }
        Click(Find<Button>(w, "ExportGo"));
        await Until("ProgramLine", "Entering 11 January");
        Shot(w, "export-running");
        File.WriteAllText(go, "");
        await Until("ProgramProblem", "The page did not open");
        Assert.True(Find<Button>(w, "ExportGo").IsEnabled);
        Shot(w, "export-problem");
        w.Close();
    });

    [Fact]
    public Task Any_week_or_month_can_be_saved_once() => On(t =>
    {
        var w = Open(t, "Export");
        Click(Find<Button>(w, "ExportOnce"));
        Find<Button>(w, "SaveCsv");
        Find<ComboBox>(w, "ExportRounding").SelectedIndex = 2;
        Assert.Equal(15, new Exporter(t.Tracker, t.Store).Rounding);
        Find<ComboBox>(w, "ExportKind").SelectedIndex = 1;
        Shot(w, "export-once");
        Click(Find<Button>(w, "ExportPrevious"));
        Assert.Throws<InvalidOperationException>(() => Find<Button>(w, "SaveCsv"));
        Click(Find<Button>(w, "ExportBack"));
        Find<Button>(w, "Add_Excel");

        w.Go("Settings");
        Section(w, "App");
        Shot(w, "settings");
        w.Close();
    });

    /// <summary>Text on a white bubble stays dark when the window turns dark.</summary>
    private static void ReadableInTheDark(Window w, string name)
    {
        w.RequestedThemeVariant = ThemeVariant.Dark;
        Settle();
        var bubble = Find<Panel>(w, name);
        var back = Assert.IsAssignableFrom<ISolidColorBrush>(bubble.Children.OfType<Border>().Single().Background).Color;
        Assert.All(bubble.GetVisualDescendants().OfType<TextBlock>(), l => Assert.InRange(Look.Contrast(Assert.IsAssignableFrom<ISolidColorBrush>(l.Foreground).Color, back), 4.5, 21));
    }

    private static void Type(Window w, string name, string text)
    {
        Find<TextBox>(w, name).Text = text;
        Settle();
    }

    private static void Pick(Window w, string name) => Click(Find<Avalonia.Controls.Primitives.ToggleButton>(w, name));

    [Fact]
    public Task The_first_start_sets_everything_up() => Session.Dispatch(() =>
    {
        using var t = new TestTracker();
        var w = OpenWindow(t);
        string Text(string name) => Find<TextBlock>(w, name).Text!;
        Shot(w, "setup-welcome");
        ReadableInTheDark(w, "HeliSays");
        Shot(w, "setup-welcome-dark");
        w.RequestedThemeVariant = null;
        Click(Find<Button>(w, "SetupStart"));

        Assert.Equal("Feierabend at 16:12", Text("PreviewHome"));
        Shot(w, "setup-hours");
        Pick(w, "OwnPerDay");
        Type(w, "Own0", "8:45");
        Assert.Equal("Feierabend at 17:15", Text("PreviewHome"));
        Type(w, "Own4", "5,5");
        Type(w, "Own1", "nonsense");
        Find<ComboBox>(w, "SetupState").SelectedIndex = 9;
        Shot(w, "setup-hours-per-day");
        Click(Find<Button>(w, "SetupNext"));

        Pick(w, "BalancePlus");
        Type(w, "SetupBalance", "12:30");
        Assert.Equal("+12:30", Text("PreviewBalance"));
        Type(w, "SetupVacation", "14");
        Shot(w, "setup-numbers");
        Click(Find<Button>(w, "SetupBack"));
        Assert.Equal("8:45", Find<TextBox>(w, "Own0").Text);
        Click(Find<Button>(w, "SetupNext"));
        Assert.Equal("12:30", Find<TextBox>(w, "SetupBalance").Text);
        Click(Find<Button>(w, "SetupNext"));

        Type(w, "SetupName0", "Webshop");
        Type(w, "SetupCode0", "4711");
        Type(w, "SetupName1", "Customer portal");
        Click(Find<Button>(w, "SetupAdd"));
        Type(w, "SetupName2", "Wrong one");
        Click(Find<Button>(w, "SetupRemove2"));
        Shot(w, "setup-projects");
        Click(Find<Button>(w, "SetupNext"));

        Assert.Equal(("+12:30", "14 days left", "Webshop, Customer portal"), (Text("SummaryBalance"), Text("SummaryVacation"), Text("SummaryProjects")));
        var setup = w.GetVisualDescendants().OfType<SetupView>().Single();
        foreach (var moment in new[] { 0, 1800, 2900, 3600, 4300, 6500 })
        {
            setup.Helpmut!.Moment = moment;
            setup.Helpmut.InvalidateVisual();
            Shot(w, "setup-heli-" + moment);
        }
        Shot(w, "setup-summary");
        ReadableInTheDark(w, "HeliSays");
        Shot(w, "setup-summary-dark");
        w.RequestedThemeVariant = null;
        Find<CheckBox>(w, "SetupHeli").IsChecked = false;
        Assert.False(setup.Helpmut!.IsVisible);
        Find<CheckBox>(w, "SetupHeli").IsChecked = true;
        Assert.Single(t.Tracker.Projects);
        // Leaves the registry of the computer that runs this test as it is
        Find<CheckBox>(w, "SetupAutostart").IsChecked = Autostart.On;
        Click(Find<Button>(w, "SetupClockIn"));

        Assert.Equal("Feierabend at 16:12", Text("Headline")); // Thursday
        Assert.Equal((Status.Working, 525, 330, "vienna"), (t.Tracker.Status, t.Tracker.Goals.OwnFor(0), t.Tracker.Goals.OwnFor(4), t.Tracker.Goals.State));
        Assert.Equal((750, 14m), (t.Tracker.StartingPoint.Balance, t.Tracker.Vacation.Available));
        Assert.True(t.Tracker.HeliMet);
        var pose = Find<HeliView>(w, "Heli").Pose; // already there; which pose depends on the moment
        Assert.NotNull(pose);
        Assert.DoesNotContain("walk", pose);
        Shot(w, "setup-done");
        w.Close();
        w = OpenWindow(t);
        Find<Button>(w, "NavToday");
        w.Close();
    }, CancellationToken.None);

    [Fact]
    public Task The_first_start_shares_the_week_among_the_days_worked() => Session.Dispatch(() =>
    {
        using var t = new TestTracker();
        var w = OpenWindow(t);
        Click(Find<Button>(w, "SetupStart"));
        foreach (var day in new[] { 1, 3, 4 })
            Pick(w, "SetupDay" + day);
        Type(w, "SetupWeek", "16");
        Assert.Equal("hours a week, that is 8 h a day", Find<TextBlock>(w, "SetupPerDay").Text);
        Pick(w, "StandardPerDay");
        Type(w, "Standard2", "6");
        Assert.Equal("14 h a week", Find<TextBlock>(w, "SetupPerDay").Text);
        Shot(w, "setup-two-days");
        Pick(w, "SetupDay0");
        Pick(w, "SetupDay2"); // the last day stays
        Assert.True(Find<Avalonia.Controls.Primitives.ToggleButton>(w, "SetupDay2").IsChecked);
        w.Close();
    }, CancellationToken.None);

    [Fact]
    public Task The_first_start_can_be_skipped_and_repeated() => Session.Dispatch(() =>
    {
        using var t = new TestTracker();
        var w = OpenWindow(t);
        Click(Find<Button>(w, "SetupSkip"));
        Find<CheckBox>(w, "SetupAutostart").IsChecked = Autostart.On;
        Click(Find<Button>(w, "SetupOpen"));
        Assert.Equal((Status.NotIn, false), (t.Tracker.Status, t.Tracker.NeedsSetup));
        w.Go("Settings");
        Section(w, "App");
        Click(Find<Button>(w, "SetUpAgain"));
        Find<Button>(w, "SetupStart");
        w.Close();
    }, CancellationToken.None);

    private sealed class NoToggl : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden) { Content = new StringContent("") });
    }

    [Fact]
    public Task A_wrong_Toggl_token_is_explained() => On(t =>
    {
        var w = new ImportWindow(t.Tracker, new NoToggl());
        w.Show();
        Find<TextBox>(w, "TogglToken").Text = "wrong";
        Click(Find<Button>(w, "TogglLook"));
        for (var i = 0; i < 50 && Find<TextBlock>(w, "TogglStatus").Text!.StartsWith("Asking", StringComparison.Ordinal); i++)
        {
            Thread.Sleep(20);
            Settle();
        }
        Assert.Equal("Toggl doesn't accept this token.", Find<TextBlock>(w, "TogglStatus").Text);
        Shot(w, "import");
        w.Close();
    });

    [Fact]
    public Task Notes_ask_for_what_is_missing() => On(t =>
    {
        t.At("08:00", 1);
        var w = Open(t, "Today");
        Shot(w, "forgotten");
        Find<TextBox>(w, "ForgottenTime").Text = "16:45";
        Click(Find<Button>(w, "ForgottenSave"));
        Assert.Null(t.Tracker.Forgotten);
        w.Go("Week");
        Click(Find<Button>(w, "AddBreak_12"));
        Assert.False(t.Tracker.LacksBreak(Monday.AddDays(1)));
        Assert.DoesNotContain(w.GetVisualDescendants(), c => c is Button { Name: "AddBreak_12" });
        w.MouseMove(At(w, 0, 9 * 60)); // the times are there when you point at an entry
        Shot(w, "week-pointed");
        w.MouseMove(At(w, 0, 12 * 60 + 20));
        Shot(w, "week-pointed-break");
        t.Tracker.SetGoals(new(Goals.Week(462), [525, 540, 480, 540, 540]));
        w.Go("Week");
        Shot(w, "week-goals");
        w.Close();
    });

    [Fact]
    public Task Holidays_on_days_without_work_are_shown() => On(t =>
    {
        var labour = new DateOnly(2027, 5, 1); // a Saturday
        t.Tracker.SetStart(new(new(2027, 1, 4), 390, 25));
        t.Tracker.SetGoals(t.Tracker.Goals.WithHoliday("christmas-eve", true, true).WithHoliday("new-years-eve", true, true));
        var w = Open(t, "Month");
        Click(Find<Button>(w, "ShowYear"));
        Click(Find<Button>(w, "BreaksLong"));
        var pips = Find<Button>(w, "Break_0501").GetVisualDescendants().OfType<Border>().Where(b => b.Width == 8).ToList();
        Assert.Same(Look.Brush(w, "HolidayDot"), pips[0].Background);
        Assert.Same(Look.Brush(w, "Filled"), pips[1].Background);
        w.RequestedThemeVariant = ThemeVariant.Dark;
        Shot(w, "year-dark");
        w.RequestedThemeVariant = null;
        Click(Find<Button>(w, "BreaksShort"));

        t.At("14:00", labour.DayNumber - Today.DayNumber - 1);
        w.Go("Today");
        w.Go("Week");
        var face = Find<Calendar.Face>(w, "Calendar");
        Assert.Equal(labour, face.Dates[5]);
        Assert.Equal(face.Column(4).Width, face.Column(5).Width, 1); // room for its name
        Assert.True(face.Column(6).Width < face.Column(5).Width);
        Shot(w, "week-holiday");
        w.Close();
    });

    [Fact]
    public Task Dark_and_small_windows_work() => On(t =>
    {
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        var w = Open(t, "Week");
        (w.Width, w.Height) = (w.MinWidth, w.MinHeight);
        Shot(w, "week-dark-small");
        w.Go("Today");
        Shot(w, "today-dark-small");
        w.Go("Month");
        Click(Find<Button>(w, "ShowYear"));
        Shot(w, "year-dark-small");
        Click(Find<Button>(w, "ShowMonth"));
        Shot(w, "month-dark-small");
        var mini = new MiniTimer(t.Tracker, () => { });
        mini.ShowTimer();
        Shot(mini, "mini-dark");
        mini.Hide();
        w.Close();
        Application.Current.RequestedThemeVariant = ThemeVariant.Default;
    });
}
