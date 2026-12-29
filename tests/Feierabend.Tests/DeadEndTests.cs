using Avalonia.Controls;
using Avalonia.VisualTree;
using Feierabend.Core;
using Microsoft.Data.Sqlite;

namespace Feierabend.Tests;

/// <summary>Places that once had no way on, or ended the app without a word.</summary>
public sealed class DeadEndTests
{
    private static Task On(Action<TestTracker> test) => WindowTests.Session.Dispatch(() =>
    {
        using var t = new TestTracker();
        test(t);
    }, CancellationToken.None);

    private static Button Button(Window w, string name) => WindowTests.Find<Button>(w, name);
    private static bool Has(Window w, string name)
    {
        try
        {
            Button(w, name);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    [Fact]
    public Task Without_a_workday_the_first_start_suggests_Monday_to_Friday() => On(t =>
    {
        t.Tracker.ClockIn();
        t.Tracker.SetGoals(new(new int[7], []));
        var w = WindowTests.OpenWindow(t);
        w.SetUp();
        WindowTests.Click(Button(w, "SetupStart"));
        Assert.Equal("38.5", WindowTests.Find<TextBox>(w, "SetupWeek").Text);
        w.Close();
    });

    [Fact]
    public Task Repeating_the_first_start_can_be_cancelled() => On(t =>
    {
        t.Tracker.ClockIn();
        var before = t.Tracker.Goals;
        var w = WindowTests.OpenWindow(t);
        w.SetUp();
        Assert.True(Has(w, "SetupCancel"));
        WindowTests.Click(Button(w, "SetupStart"));
        WindowTests.Find<TextBox>(w, "SetupWeek").Text = "20";
        WindowTests.Shot(w, "setup-cancel");
        WindowTests.Click(Button(w, "SetupCancel"));
        Assert.True(w.IsOn("Settings"));
        Assert.False(Has(w, "SetupNext"));
        Assert.Equal(before, t.Tracker.Goals);
        w.Close();
    });

    [Fact]
    public Task The_first_start_goes_on_where_its_window_was_closed() => On(t =>
    {
        var w = WindowTests.OpenWindow(t);
        Assert.False(Has(w, "SetupCancel"));
        WindowTests.Click(Button(w, "SetupStart"));
        WindowTests.Find<TextBox>(w, "SetupWeek").Text = "20";
        WindowTests.Settle();
        w.Close();

        w = WindowTests.OpenWindow(t);
        Assert.Equal("20", WindowTests.Find<TextBox>(w, "SetupWeek").Text);
        for (var i = 0; i < 3; i++)
            WindowTests.Click(Button(w, "SetupNext"));
        WindowTests.Click(Button(w, "SetupOpen"));
        Assert.True(w.IsOn("Today"));
        Assert.Equal(1200, t.Tracker.Goals.ContractPerWeek);
        w.Close();
    });

    [Fact]
    public void A_damaged_file_is_noticed_and_a_backup_takes_its_place()
    {
        using var t = new TestTracker();
        var backups = Path.Combine(t.Folder, "backups");
        t.Tracker.ClockIn();
        t.Store.Backup(backups, TestTracker.Thursday.AddDays(-1));
        File.WriteAllText(Path.Combine(backups, "feierabend-2027-01-14.db"), "broken too");
        t.Store.Dispose();
        File.WriteAllText(t.File, "this is not a database, and it is long enough to be taken for one of its pages");
        Assert.True(DamagedData.IsDamage(Record.Exception(() => new Store(t.File))!));

        var backup = DamagedData.NewestBackup(backups)!.Value;
        Assert.Equal(new(2027, 1, 13), backup.Day);
        var aside = DamagedData.Replace(t.File, backup.File, new(2027, 1, 14, 9, 0, 0));
        Assert.StartsWith("this is not", File.ReadAllText(aside));
        t.Restart();
        Assert.Equal(Status.Working, t.Tracker.Status);
        Assert.True(File.Exists(backup.File));
    }

    [Fact]
    public void Data_of_a_newer_version_is_no_damage()
    {
        using var t = new TestTracker();
        using (var db = new SqliteConnection($"Data Source={t.File};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }
        var error = Record.Exception(() => new Store(t.File));
        Assert.True(DamagedData.IsNewer(error!));
        Assert.False(DamagedData.IsDamage(error!));
    }

    [Fact]
    public Task The_window_for_damaged_data_uses_the_backup() => On(t =>
    {
        t.Store.Backup(Path.Combine(t.Folder, "backups"), TestTracker.Thursday);
        t.Store.Dispose();
        File.WriteAllText(t.File, "broken");
        var started = 0;
        var w = new RescueWindow(new FormatException(), t.File, () => ++started > 0);
        w.Show();
        WindowTests.Click(Button(w, "RescueBackup"));
        Assert.Equal((1, false), (started, w.IsVisible));
        t.Restart();
        Assert.Single(Directory.GetFiles(t.Folder, "*.damaged"));
    });

    [Fact]
    public void A_backup_that_was_cut_short_does_not_count()
    {
        using var t = new TestTracker();
        var backups = Path.Combine(t.Folder, "backups");
        Directory.CreateDirectory(backups);
        File.WriteAllText(Path.Combine(backups, "feierabend-2027-01-14.db.new"), "half");
        t.Store.Backup(backups, TestTracker.Thursday);
        Assert.Equal(TestTracker.Thursday, DamagedData.NewestBackup(backups)?.Day);
        Assert.Single(Directory.GetFiles(backups));
    }

    [Fact]
    public void On_Linux_a_second_start_finds_the_lock_of_the_first()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var t = new TestTracker();
        var first = Program.Lock(t.Folder);
        Assert.NotNull(first);
        Assert.Null(Program.Lock(t.Folder));
        first.Dispose();
        using var next = Program.Lock(t.Folder);
        Assert.NotNull(next);
    }

    [Fact]
    public Task A_correction_before_counting_began_is_refused_with_the_first_day() => On(t =>
    {
        t.Tracker.SetStart(new(TestTracker.Thursday.AddDays(-3), 0, 25));
        var w = WindowTests.OpenWindow(t);
        w.Go("Month");
        WindowTests.Click(Button(w, "Correct"));
        T In<T>(string name) where T : Control => ((Control)BalanceView.Current!.Content!).GetVisualDescendants().OfType<T>().First(c => c.Name == name);
        WindowTests.Settle();
        In<TextBox>("CorrectionHours").Text = "2";
        In<CalendarDatePicker>("CorrectionDate").SelectedDate = new(2027, 1, 10);
        WindowTests.Click(In<Button>("CorrectionSave"));
        Assert.Equal("Your balance counts from 11 Jan 2027. Choose that day or a later one.", In<TextBlock>("CorrectionError").Text);
        Assert.Empty(t.Tracker.Corrections);
        In<CalendarDatePicker>("CorrectionDate").SelectedDate = new(2027, 1, 11);
        WindowTests.Click(In<Button>("CorrectionSave"));
        Assert.Single(t.Tracker.Corrections);
        w.Close();
    });

    [Fact]
    public Task All_corrections_can_be_shown() => On(t =>
    {
        t.Tracker.SetStart(new(TestTracker.Thursday.AddDays(-3), 0, 25));
        for (var i = 0; i < 10; i++)
            t.Tracker.AddCorrection(TestTracker.Thursday, 10 + i, "");
        var w = WindowTests.OpenWindow(t);
        w.Go("Month");
        int Shown() => w.GetVisualDescendants().OfType<Button>().Count(b => b.Name?.StartsWith("RemoveCorrection_") == true);
        WindowTests.Settle();
        Assert.Equal(8, Shown());
        WindowTests.Click(Button(w, "AllCorrections"));
        Assert.Equal(10, Shown());
        WindowTests.Shot(w, "corrections");
        WindowTests.Click(Button(w, "AllCorrections"));
        Assert.Equal(8, Shown());
        w.Close();
    });

    [Fact]
    public Task The_week_bar_has_no_marks_without_room() => On(_ =>
    {
        foreach (var width in new[] { 0, 1, 3.9 })
            Assert.Equal((null, null), new WeekBar([("#111111", 60)], 480, 460).Marks(width));
    });
}
