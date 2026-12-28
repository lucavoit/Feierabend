using Feierabend.Core;

namespace Feierabend.Tests;

public sealed class PresenceTests : IDisposable
{
    private static readonly DateOnly Today = TestTracker.Thursday;
    private readonly TestTracker _t = new();
    private readonly List<Question> _asked = [];
    private readonly int _a;
    private Presence _p;

    public PresenceTests()
    {
        _a = _t.Tracker.AddProject("A", "#C2452A", null);
        _p = New();
        _t.At("07:52");
        _p.Return();
    }

    public void Dispose() => _t.Dispose();

    private Presence New()
    {
        var p = new Presence(_t.Tracker, _t.Store);
        p.Asked += _asked.Add;
        return p;
    }

    private void Away(string from, string to)
    {
        _t.At(from);
        _p.Leave();
        _t.At(to);
        _p.Return();
    }

    private void Work()
    {
        _t.At("08:00");
        _t.Tracker.ClockIn();
        _t.Tracker.Start(_a);
    }

    [Fact]
    public void Coming_back_asks_what_it_was()
    {
        Work();
        Away("09:00", "09:09");
        Assert.Empty(_asked); // only nine minutes
        Away("12:04", "12:41");
        var q = Assert.Single(_asked);
        Assert.Equal(new(QuestionKind.Away, Today, 724, 761), q);
        Assert.True(_p.WasProbablyBreak(q));
        Assert.Equal(_a, _p.ProjectDuring(q));
        Assert.Equal((8 * 60 + 462 + 37, 8 * 60 + 462 + 30), (_t.Tracker.FeierabendWith(37), _t.Tracker.Feierabend));
        Assert.Equal("08:00- A", _t.Show()); // nothing changes by itself
        Assert.Null(_t.Tracker.Draw(Today, Project.Break, q.From, q.To));
        _t.At("12:50");
        Assert.Equal("08:00-12:04 A, 12:04-12:41 break, 12:41- A", _t.Show());
        Assert.False(_p.Applies(q));
        _asked.Clear();
        Away("14:00", "14:30");
        Assert.False(_p.WasProbablyBreak(Assert.Single(_asked))); // there was one already
    }

    [Fact]
    public void Not_asked_when_nothing_was_running_or_it_is_switched_off()
    {
        Away("09:00", "10:00");
        Work();
        _t.At("11:00"); _p.Leave();
        _t.At("11:30"); _t.Tracker.ClockOut(); // from the deck
        _t.At("12:00"); _p.Return();
        _t.Tracker.ClockIn();
        _p.SetAskAway(false);
        Away("13:00", "14:00");
        _p.SetAskAway(true);
        _p.SetAtLeast(30);
        Away("15:00", "15:20");
        Assert.Empty(_asked);
        Away("16:00", "16:30");
        Assert.Single(_asked);
    }

    [Fact]
    public void A_break_that_still_runs()
    {
        Work();
        _t.At("12:00"); _t.Tracker.StartBreak();
        Away("12:01", "12:02");
        Assert.Empty(_asked);
        Away("12:03", "12:38");
        Assert.Equal(new(QuestionKind.BreakOver, Today, 720, 758), Assert.Single(_asked));
        _t.Tracker.EndBreak();
        Assert.False(_p.Applies(_asked[0]));
    }

    [Fact]
    public void A_forgotten_clock_in_is_asked_for_once_a_day()
    {
        _t.At("08:01"); _p.Tick();
        Assert.Empty(_asked);
        _t.At("08:20"); _p.Tick(); _p.Tick();
        Assert.Equal(new(QuestionKind.ClockIn, Today, 472), Assert.Single(_asked));
        Assert.Equal(472 + 462 + 30, _t.Tracker.FeierabendWith(0, 472));
        _p = New(); // not again after a restart
        _p.Return(); _p.Tick();
        Assert.Single(_asked);
        _t.Tracker.ClockInFrom(472);
        Assert.Equal("07:52- G", _t.Show());

        _t.At("08:00", 1); _p.Leave(); _p.Return();
        _t.Tracker.SetAbsence(Today.AddDays(1), Today.AddDays(1), new(AbsenceKind.Vacation, false));
        _t.At("09:00", 1); _p.Tick();
        _t.At("08:00", 2); _p.Leave(); _p.Return(); // Saturday
        _t.At("09:00", 2); _p.Tick();
        Assert.DoesNotContain(_asked, q => q.Kind == QuestionKind.ClockIn && q.Date > Today);
    }

    [Fact]
    public void A_forgotten_clock_out_is_suggested_the_next_day()
    {
        Work();
        Away("12:00", "12:05");
        _t.At("16:48"); _p.Leave();
        _t.Restart(); // switched off over night
        _p = New();
        _t.At("07:55", 1); _p.Return();
        Assert.Equal(new(QuestionKind.ClockOut, Today, 1008), Assert.Single(_asked));
        Assert.Equal(1008, _p.LastSeen(Today));
        Assert.True(_t.Tracker.ClockOutLater(Today, 1008));
        Assert.Equal("08:00-16:48 A", _t.Show());
        Assert.False(_p.Applies(_asked[0]));
    }

    [Fact]
    public void Leaving_in_the_middle_of_the_day_can_be_the_end_of_it()
    {
        Work();
        Away("14:00", "20:00");
        _t.Tracker.ClockOutAt(840);
        Assert.Equal("08:00-14:00 A", _t.Show());
        Assert.Equal(Status.Done, _t.Tracker.Status);
        _t.Tracker.Undo();
        Assert.Equal(Status.Working, _t.Tracker.Status);
    }

    [Fact]
    public void A_question_can_wait_until_the_end_of_the_day()
    {
        Work();
        Away("10:00", "10:30");
        _p.PutOff(_asked[0]);
        _p.PutOff(_asked[0]);
        _p = New();
        Assert.Equal(_asked, _p.Open);
        _p.Return();
        _p.Answered(_asked[0]);
        Assert.Empty(New().Open);
        _p.PutOff(_asked[0]);
        _t.At("12:00"); _t.Tracker.ClockOut();
        _p.Leave();
        _t.At("08:00", 1); _p.Return();
        Assert.Empty(_p.Open);
    }
}
