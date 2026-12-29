using Feierabend.Core;
using Microsoft.Data.Sqlite;

namespace Feierabend.Tests;

public sealed class ConnectorTests : IDisposable
{
    private static readonly DateOnly Today = TestTracker.Thursday;
    private static readonly ExportRule Thursdays = new(RuleKind.Weekly, 3), MonthEnd = new(RuleKind.Last);
    private readonly TestTracker _t = new();
    private readonly Exporter _e;
    private readonly int _a;

    public ConnectorTests()
    {
        _a = _t.Tracker.AddProject("A", "#C2452A", "4711");
        _t.Tracker.SaveProject(_t.Tracker.Find(0) with { CostCentres = [new(new(2000, 1, 1), "1000")] });
        _e = new(_t.Tracker, _t.Store);
    }

    public void Dispose() => _t.Dispose();

    private static bool Workday(DateOnly date) => Goals.Default.IsWorkday(date);

    private static string Dates(DateOnly from, DateOnly to, WhenFree free, params ExportRule[] rules) =>
        string.Join(", ", ExportDates.Between(from, to, rules, free, Workday).Select(d => $"{d.Date:d.M.}"));

    [Fact]
    public void Every_Thursday_and_the_last_workday_of_the_month()
    {
        Assert.Equal("14.1., 21.1., 28.1., 29.1., 4.2.", Dates(Today, new(2027, 2, 5), WhenFree.Before, Thursdays, MonthEnd));
        // 6 May is Christi Himmelfahrt, 27 May Fronleichnam
        Assert.Equal("5.5., 13.5., 20.5., 26.5., 31.5.", Dates(new(2027, 5, 1), new(2027, 5, 31), WhenFree.Before, Thursdays, MonthEnd));
        Assert.Equal("7.5., 13.5., 20.5., 28.5., 31.5.", Dates(new(2027, 5, 1), new(2027, 5, 31), WhenFree.After, Thursdays, MonthEnd));
        Assert.Equal("13.5., 20.5., 31.5.", Dates(new(2027, 5, 1), new(2027, 5, 31), WhenFree.Skip, Thursdays, MonthEnd));
        var moved = ExportDates.Between(new(2027, 5, 5), new(2027, 5, 5), [Thursdays], WhenFree.Before, Workday);
        Assert.Equal(new ExportReason(RuleKind.Weekly, new(2027, 5, 6)), Assert.Single(Assert.Single(moved).Reasons));
    }

    [Fact]
    public void The_other_rules()
    {
        var (from, to) = (new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 1));
        Assert.Equal("4.1., 1.2., 1.3.", Dates(from, to, WhenFree.Before, new ExportRule(RuleKind.First))); // 1 January is a holiday, then a weekend
        Assert.Equal("29.1., 26.2.", Dates(from, to, WhenFree.Before, new ExportRule(RuleKind.Monthly, 31))); // Sundays
        Assert.Equal("15.1., 15.2.", Dates(from, to, WhenFree.Before, new ExportRule(RuleKind.Monthly, 15)));
        Assert.Equal("4.1., 5.1., 7.1., 8.1.", Dates(from, new(2027, 1, 10), WhenFree.Before, new ExportRule(RuleKind.Daily)));
        var even = Dates(from, new(2027, 1, 31), WhenFree.Before, new ExportRule(RuleKind.Biweekly, 3)).Split(", ");
        var odd = Dates(from, new(2027, 1, 31), WhenFree.Before, new ExportRule(RuleKind.Biweekly, 3, true)).Split(", ");
        Assert.Equal(["14.1.", "21.1.", "28.1.", "7.1."], even.Concat(odd).Order(StringComparer.Ordinal));
        Assert.Empty(ExportDates.Between(from, to, [Thursdays], WhenFree.Before, _ => false));
    }

    private Connector SetUp(ExportFormat format = ExportFormat.Api, Func<Connector, Connector>? change = null)
    {
        var c = _e.Draft(format) with { Rules = [Thursdays, MonthEnd] };
        return _e.Save(change?.Invoke(c) ?? c);
    }

    private string Lines(int id = 1) => string.Join(", ", _e.Lines(_e[id]!).Select(l => $"{l.Date.Day} {l.State}{(l.LacksBreak ? "!" : "")}"));

    private void Send(int id = 1) => _e.MarkSent(_e.Lines(_e[id]!).Where(l => l.CanSend).Select(l => (l.Date, l.Day!.Revision)), id);

    [Fact]
    public void A_connector_is_remembered_with_everything()
    {
        Assert.Empty(_e.Connectors);
        Assert.False(_e.AnyDue);
        var saved = SetUp(ExportFormat.Excel, c => c with { Name = "Payroll", WhenFree = WhenFree.After, Today = TodaysHours.Next, CheckBreaks = false, Rounding = 15, Target = @"C:\Users\Ä" });
        var again = Assert.Single(new Exporter(_t.Tracker, _t.Store).Connectors);
        Assert.Equal([Thursdays, MonthEnd], again.Rules);
        Assert.Equal(saved with { Rules = [] }, again with { Rules = [] }, (a, b) => a!.ToString() == b!.ToString().Replace(b.Rules.ToString()!, a.Rules.ToString()));
        _e.Rename(saved.Id, "Wages");
        Assert.Equal("Wages", new Exporter(_t.Tracker, _t.Store)[saved.Id]!.Name);
        _e.Remove(saved.Id);
        Assert.Empty(new Exporter(_t.Tracker, _t.Store).Connectors);
    }

    [Fact]
    public void Several_with_the_same_format_have_their_own_name_key_and_record()
    {
        _t.Tracker.Draw(Today.AddDays(-1), _a, 480, 720);
        var (first, second) = (SetUp(), SetUp());
        Assert.Equal((1, 2, "My program", "My program 2"), (first.Id, second.Id, first.Name, second.Name));
        Assert.NotEqual(first.Key, second.Key);
        Assert.Equal("", SetUp(ExportFormat.Json).Key);
        Send(2);
        Assert.Equal(("13 Ready", "13 Sent"), (Lines(1), Lines(2)));
        _e.Remove(2);
        Assert.Equal((4, "13 Ready"), (SetUp().Id, Lines(4))); // a new one never takes over the record of one that was removed
    }

    [Fact]
    public void Lines_say_what_stands_in_the_way()
    {
        _t.Tracker.Draw(Today.AddDays(-3), _a, 480, 960); // Monday without a break
        _t.At("08:00", -2); _t.Tracker.ClockIn(); // Tuesday is never clocked out
        _t.At("08:00"); _t.Tracker.ClockIn();
        SetUp();
        Assert.Equal("11 Ready!, 12 Open, 13 Missing, 14 Running", Lines());
        Assert.Equal(Today, _e.DueSince(_e[1]!));
        _e.AcceptNoBreak(Today.AddDays(-3));
        _t.Tracker.ClockOutLater(Today.AddDays(-2), 800);
        _t.Tracker.SetAbsence(Today.AddDays(-1), Today.AddDays(-1), new(AbsenceKind.Sick, false));
        Assert.Equal("11 Ready, 12 Ready, 14 Running", Lines());
        var b = _t.Tracker.AddProject("B", "#2F6F9F", null);
        _t.Tracker.Draw(Today.AddDays(-2), b, 500, 600);
        Assert.Equal("11 Ready, 12 Waits, 14 Running", Lines());
        _t.Tracker.SaveProject(_t.Tracker.Find(b) with { CostCentres = [new(new(2000, 1, 1), "4712")] });
        Send();
        Assert.Equal("11 Sent, 12 Sent, 14 Running", Lines());
        _t.At("12:00"); _t.Tracker.ClockOut();
        Assert.Equal("11 Sent, 12 Sent, 14 Ready", Lines());
        Assert.True(_e.AnyDue);
        Send();
        Assert.False(_e.AnyDue);
        _t.Tracker.Draw(Today.AddDays(-3), _a, 960, 990);
        Assert.Equal("11 Changed!, 12 Sent, 14 Sent", Lines().Replace("11 Changed,", "11 Changed!,"));
        _e.MarkNotSent(Today, 1);
        Assert.EndsWith("14 Ready", Lines());
    }

    [Fact]
    public void Every_connector_has_its_own_list()
    {
        _t.Tracker.Draw(Today.AddDays(-1), _a, 480, 720);
        SetUp();
        SetUp(ExportFormat.Excel, c => c with { Rules = [MonthEnd] });
        Send();
        Assert.Equal(("13 Sent", "13 Ready"), (Lines(), Lines(2)));
        Assert.Null(_e.DueSince(_e[2]!));
        Assert.Equal(new DateOnly(2027, 1, 29), _e.Coming(_e[2]!, 1)[0].Date);
        Assert.Equal(["28.2.", "31.3."], ExportDates.Between(new(2027, 2, 1), new(2027, 3, 31), [new(RuleKind.Monthly, 31)], WhenFree.Skip, _ => true).Select(d => $"{d.Date:d.M.}"));
    }

    [Fact]
    public void A_missed_day_stays_due_but_not_from_before_it_was_set_up()
    {
        _t.Tracker.Draw(Today.AddDays(-1), _a, 480, 720);
        SetUp();
        _t.At("08:00", 1); // Friday
        Assert.Equal(Today, _e.DueSince(_e[1]!));
        Send();
        _t.At("12:00", 1);
        _t.Tracker.Draw(Today.AddDays(1), _a, 480, 720);
        Assert.Null(_e.DueSince(_e[1]!)); // Friday goes with the next one
        SetUp(ExportFormat.Json); // set up on Friday
        Assert.Null(_e.DueSince(_e[2]!));
    }

    [Fact]
    public void Today_can_count_up_to_Feierabend_or_wait()
    {
        _t.Tracker.ClockIn();
        _t.Tracker.Start(_a);
        _t.At("10:00");
        SetUp(change: c => c with { Today = TodaysHours.Expected });
        var day = Assert.Single(_e.Days(Today, Today, _e[1]));
        Assert.Equal((462, 30), (day.Minutes, day.Times.Breaks(day.Times.Left!.Value)));
        Assert.Equal(_t.Tracker.Feierabend, day.Times.Left);
        Assert.False(_e.Lines(_e[1]!)[^1].LacksBreak);
        Send();
        _t.At("12:00"); _t.Tracker.StartBreak();
        _t.At("12:30"); _t.Tracker.EndBreak();
        Assert.EndsWith("14 Sent", Lines()); // as expected
        _t.At("15:00"); _t.Tracker.ClockOut();
        Assert.EndsWith("14 Changed", Lines());
        _e.Save(_e[1]! with { Today = TodaysHours.Next });
        _e.MarkNotSent(Today, 1);
        Assert.EndsWith("14 Next", Lines());
    }

    [Fact]
    public void A_vacation_moves_the_export_day()
    {
        SetUp();
        _t.Tracker.SetAbsence(Today.AddDays(6), Today.AddDays(12), new(AbsenceKind.Vacation, false));
        Assert.Equal(["14.1.", "19.1.", "28.1.", "29.1."], _e.Coming(_e[1]!, 4).Select(d => $"{d.Date:d.M.}"));
    }

    [Fact]
    public void What_was_sent_and_the_key_from_before_there_were_connectors_stay()
    {
        var file = Path.Combine(_t.Folder, "old.db");
        new Store(file).Dispose();
        using (var db = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            db.Open();
            var c = db.CreateCommand();
            c.CommandText = """
                DROP TABLE sent_to; DROP TABLE no_break; DROP TABLE connector;
                ALTER TABLE project DROP COLUMN project_group; ALTER TABLE project DROP COLUMN icon; DROP TABLE project_group; DROP TABLE picture;
                CREATE TABLE sent (date TEXT PRIMARY KEY, revision TEXT NOT NULL); INSERT INTO sent VALUES ('2027-01-11', 'abc');
                INSERT INTO setting (key, value) VALUES ('api', '1'), ('api-key', 'old key'); PRAGMA user_version = 3;
                """;
            c.ExecuteNonQuery();
        }
        using var store = new Store(file);
        var tracker = new Tracker(store, _t);
        var moved = Assert.Single(new Exporter(tracker, store).Connectors);
        Assert.Equal((ExportFormat.Api, "old key", new DateOnly(2027, 1, 11)), (moved.Format, moved.Key, moved.From));
        Assert.Equal("abc", store.LoadSent(moved.Id)[new(2027, 1, 11)]);
        Assert.Single(new Exporter(tracker, store).Connectors); // only once
    }
}
