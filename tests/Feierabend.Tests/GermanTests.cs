using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Feierabend.Core;
using Feierabend.Core.Dockhand;

namespace Feierabend.Tests;

/// <summary>The language is the same for the whole app, so nothing else may run while it is German.</summary>
[CollectionDefinition(nameof(GermanTests), DisableParallelization = true)]
public sealed class GermanTests_Alone;

[Collection(nameof(GermanTests))]
public sealed class GermanTests
{
    /// <summary>Words that are the same in both languages, and names people gave.</summary>
    private static readonly HashSet<string> Same = ["Feierabend", "Heli", "Feierabend!", "Export", "Timer", "App", "Dockhand", "Normal", "Party", "English", "Deutsch", "min", "OK", "Name", "JSON", "API", "Excel/CSV", "Webshop relaunch", "Customer portal", "Support",
        "April", "August", "September", "November",
        "Line up", "Line down", "Page up", "Page down", "Position"]; // what Avalonia says itself

    [Fact]
    public void Dates_and_numbers_are_written_as_in_Austria()
    {
        using var t = new TestTracker();
        try
        {
            Assert.Equal(("14 Jan", "Thursday 14", "General"), (TestTracker.Thursday.In("d MMM"), TestTracker.Thursday.In("dddd d"), t.Tracker.Find(0).Name));
            t.Tracker.SetPreferences(t.Tracker.Preferences with { Language = Language.German });
            t.Restart();
            Assert.Equal(("14. Jän", "Donnerstag 14.", "Do 14. Jän", "Jänner 2027", "2027-01-14"),
                (TestTracker.Thursday.In("d MMM"), TestTracker.Thursday.In("dddd d"), TestTracker.Thursday.In("ddd d MMM"), TestTracker.Thursday.In("MMMM yyyy"), TestTracker.Thursday.In("yyyy-MM-dd")));
            Assert.Equal(("22,5 Tage", "1 Tag", "an 5 Tagen", "Allgemein"), (Words.Days(22.5m), Words.Days(1), Words.OnDays(5), t.Tracker.Find(0).Name));
            Assert.Equal("22,5", (22.5m).ToString("0.##", Texts.Culture));
        }
        finally
        {
            Texts.Use(Language.English);
        }
    }

    [Fact]
    public void Holidays_and_states_have_their_German_names_in_English_too()
    {
        Assert.False(Texts.German);
        Assert.Equal("Fronleichnam", Goals.Default.HolidayOn(new(2027, 5, 27))?.Name);
        Assert.Equal(["Burgenland", "Kärnten", "Niederösterreich", "Oberösterreich", "Salzburg", "Steiermark", "Tirol", "Vorarlberg", "Wien"], Holidays.States.Select(s => s.Name));
    }

    [Fact]
    public Task A_date_can_be_typed_the_German_way() => WindowTests.Session.Dispatch(() =>
    {
        try
        {
            Texts.Use(Language.German);
            var field = Look.DateField("Date", new(2027, 1, 14));
            var w = new Window { Content = field };
            w.Show();
            WindowTests.Settle();
            Assert.Equal("14.1.2027", field.Text);
            foreach (var (typed, day) in new[] { ("3.2.2027", 3), ("04.02.2027", 4) })
            {
                field.Text = typed;
                Assert.Equal(new DateTime(2027, 2, day), field.SelectedDate);
            }
            w.Close();
        }
        finally
        {
            Texts.Use(Language.English);
        }
    }, CancellationToken.None);

    /// <summary>Goes through the whole app in both languages. A text that comes out the same was forgotten.</summary>
    [Fact]
    public Task Nothing_is_left_in_English() => WindowTests.Session.Dispatch(() =>
    {
        try
        {
            var english = Walk(Language.English);
            var german = Walk(Language.German);
            var left = english.Intersect(german).Where(text => !Same.Contains(text)).Order().ToList();
            Assert.True(left.Count == 0, "Not translated: " + string.Join(" | ", left));
        }
        finally
        {
            Texts.Use(Language.English);
        }
    }, CancellationToken.None);

    private static HashSet<string> Walk(Language language)
    {
        using var t = WindowTests.Example();
        t.Tracker.SetPreferences(t.Tracker.Preferences with { Language = language });
        t.Tracker.SetStart(new(new(2027, 1, 4), 390, 25));
        t.Tracker.SetGoals(t.Tracker.Goals.WithState(Holidays.States[1]));
        t.Tracker.SetAbsence(new(2027, 1, 4), new(2027, 1, 5), new(AbsenceKind.Vacation, false));
        t.Tracker.SetAbsence(new(2027, 1, 7), new(2027, 1, 7), new(AbsenceKind.Sick, false));
        t.Tracker.SetAbsence(new(2027, 1, 8), new(2027, 1, 8), new(AbsenceKind.TimeOff, false));
        t.Tracker.SetAbsence(new(2027, 1, 22), new(2027, 1, 22), new(AbsenceKind.Vacation, true));
        t.Tracker.SetHalfDays(AbsenceKind.Vacation, true);
        for (var i = 0; i < 9; i++)
            t.Tracker.AddCorrection(new(2027, 1, 12), i == 0 ? -60 : 1, "");
        var found = new HashSet<string>();
        var names = t.Tracker.Projects.Skip(1).Select(p => p.Name).Concat(Holidays.All.Select(h => h.Name)).Concat(Holidays.States.Select(s => s.Name)).ToList();
        var w = WindowTests.OpenWindow(t);

        void Read(Avalonia.Visual root, string shot)
        {
            WindowTests.Settle();
            if (language == Language.German && root is Window shown)
                WindowTests.Shot(shown, "de-" + shot);
            foreach (var c in root.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
            {
                Add((c as TextBlock)?.Text);
                Add((c as TextBox)?.PlaceholderText);
                Add(AutomationProperties.GetName(c));
                Add(ToolTip.GetTip(c) as string);
                foreach (var item in (c as ComboBox)?.ItemsSource?.OfType<string>() ?? [])
                    Add(item);
            }
            void Add(string? text)
            {
                foreach (var name in names)
                    text = text?.Replace(name, "");
                if (text?.Trim(' ', ',', '½', '.', '(', ')') is { } word && word.Count(char.IsLetter) > 1 && !System.Text.RegularExpressions.Regex.IsMatch(word, @"^(Feierabend )?[\d\s:+−-]*(h|min|s)?[\d\s]*(min)?$"))
                    if (!word.StartsWith("Feierabend 0") && !(Path.IsPathFullyQualified(word) && word.EndsWith("Feierabend"))) // the version, and the folder for exports
                        found.Add(word);
            }
        }
        void Page(string page)
        {
            w.Go(page);
            Read(w, page.ToLowerInvariant());
        }
        void Press(string name) => WindowTests.Click(WindowTests.Find<Button>(w, name));

        foreach (var page in new[] { "Today", "Week", "WhatIf", "Projects", "Export" })
            Page(page);
        foreach (var format in new[] { "Api", "Excel" })
        {
            Press("Add_" + format);
            foreach (var rule in new[] { "Weekly", "Biweekly", "Monthly", "First", "Last", "Daily" })
                Press("Rule_" + rule);
            Read(w, "export-when-" + format);
            Press("ExportNextStep");
            Read(w, "export-details-" + format);
            Press("ExportDone");
            Read(w, "export-days-" + format);
            Press("Day_11");
            Read(w, "export-day-" + format);
            Press("ChangeConnector");
            Read(w, "export-settings-" + format);
            if (format == "Api")
            {
                Press("NewKey");
                Read(w, "export-key-sure");
                Press("NewKey");
                Read(w, "export-key-new");
            }
            Press("RemoveConnector");
            Read(w, "export-remove-" + format);
        }
        w.Go("Export");
        Press("ExportOnce");
        Read(w, "export-once");
        w.Go("Projects");
        Press("Project_1");
        Read(w, "project");
        Press("CancelProject");
        Press("NewProject");
        Press("FormNewGroup");
        Read(w, "project-new");
        Press("CancelProject");
        Press("NewGroup");
        Read(w, "groups-new");
        t.Tracker.RemoveGroup(1);
        Page("Month");
        Press("Day_18");
        Press("Day_19");
        Read(w, "balance-picked");
        Press("PickNone");
        Read(w, "balance-none");
        Press("AllCorrections");
        Read(w, "balance-all");
        Press("PickClear");
        Press("AddAbsence");
        Read(((Control)BalanceView.Current!.Content!), "");
        BalanceView.Current!.Hide();
        Press("Correct");
        WindowTests.Settle();
        T Correction<T>(string name) where T : Control => ((Control)BalanceView.Current!.Content!).GetVisualDescendants().OfType<T>().First(c => c.Name == name);
        WindowTests.Click(Correction<Button>("CorrectionSave"));
        Read(((Control)BalanceView.Current!.Content!), "");
        Correction<TextBox>("CorrectionHours").Text = "2";
        Correction<CalendarDatePicker>("CorrectionDate").SelectedDate = new(2020, 1, 1);
        WindowTests.Click(Correction<Button>("CorrectionSave"));
        Read(((Control)BalanceView.Current!.Content!), "");
        BalanceView.Current!.Hide();
        Press("ShowYear");
        Read(w, "year");
        Press("BreaksLong");
        Read(w, "year-weeks");
        Press("BreaksShort");
        Press("PreviousYear");
        Read(w, "year-before");
        Press("ThisYear");
        Press("ShowMonth");
        w.Width = w.MinWidth;
        foreach (var (view, back) in new[] { ("Week", "PreviousWeek"), ("Month", "PreviousMonth"), ("Year", "PreviousYear") })
        {
            Page(view);
            Press(back);
            if (view == "Week")
                Press(back); // 28 December to 3 January, the longest title
            else if (view == "Month")
                for (var i = 0; i < 2; i++)
                    Press(back); // Oktober
            Read(w, "small-" + view.ToLowerInvariant());
        }
        w.Width = 1160;
        w.Go("Settings");
        foreach (var section in new[] { "Hours", "DaysOff", "Reminders", "Display", "App" })
        {
            Press("Section_" + section);
            Read(w, "settings-" + section.ToLowerInvariant());
        }
        w.Go("Today");
        t.Tracker.StartBreak();
        Read(w, "break");
        t.Tracker.ClockOut();
        Read(w, "done");

        w.SetUp();
        Read(w, "setup");
        Press("SetupStart");
        Read(w, "setup-hours");
        Press("SetupNext");
        Read(w, "setup-numbers");
        Press("SetupNext");
        Read(w, "setup-projects");
        Press("SetupNext");
        Read(w, "setup-summary");
        w.Close();

        var place = Directory.CreateTempSubdirectory("feierabend-").FullName;
        void Rescue(Exception error, string shot)
        {
            var rescue = new RescueWindow(error, Path.Combine(place, "feierabend.db"), () => true);
            rescue.Show();
            Read(rescue, "rescue-" + shot);
            rescue.Close();
        }
        Rescue(new InvalidOperationException(), "newer");
        Rescue(new IOException("…"), "closed");
        Rescue(new FormatException(), "fresh");
        t.Store.Backup(Path.Combine(place, "backups"), t.Tracker.Today);
        Rescue(new FormatException(), "backup");
        Texts.Use(language); // the backup was tried out, which has its own
        Directory.Delete(place, true);

        var presence = new Presence(t.Tracker, t.Store);
        void Question(QuestionKind kind, int from, int to, params string[] press)
        {
            var popup = new QuestionPopup(t.Tracker, presence, new(kind, t.Tracker.Today, from, to));
            popup.Show();
            Read(popup, "question-" + kind.ToString().ToLowerInvariant());
            foreach (var name in press)
            {
                WindowTests.Click(WindowTests.Find<Button>(popup, name));
                Read(popup, $"question-{kind.ToString().ToLowerInvariant()}-{name}");
            }
            popup.Close();
        }
        t.Tracker.Undo();
        Question(QuestionKind.BreakOver, t.Tracker.RunningSince!.Value, 0);
        t.Tracker.EndBreak();
        Question(QuestionKind.Away, 825, 855, "More", "AwaySet", "QuestionUndo");
        w = WindowTests.OpenWindow(t);
        Read(w, "today-away");
        w.Close();
        t.At("08:20", 1);
        var left = new QuestionPopup(t.Tracker, presence, new(QuestionKind.ClockOut, TestTracker.Thursday, 1008));
        left.Show();
        Read(left, "question-clockout");
        WindowTests.Click(WindowTests.Find<Button>(left, "LeftSet"));
        WindowTests.Click(WindowTests.Find<Button>(left, "Answer_Yes"));
        Read(left, "question-clockout-done");
        left.Close();
        Question(QuestionKind.ClockIn, 472, 0, "Answer_From");
        t.At("14:20:12");

        foreach (var kind in Enum.GetValues<RewardKind>())
        {
            var popup = new RewardPopup(RewardPopup.Example(t.Tracker) with { Kind = kind }, Liveliness.Calm, heli: true);
            popup.Show();
            Read(popup, "reward-" + kind.ToString().ToLowerInvariant());
            popup.Close();
        }
        var import = new ImportWindow(t.Tracker);
        import.Show();
        Read(import, "import");
        import.Close();
        foreach (var action in DeckActions())
            found.Add(action);
        return found;
    }

    private static IEnumerable<string> DeckActions() =>
        DeckKeys.Actions()["actions"]!.AsArray().SelectMany(a => new[] { a!["name"]!.GetValue<string>(), a["description"]!.GetValue<string>() });
}
