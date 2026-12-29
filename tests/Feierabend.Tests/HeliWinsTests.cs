using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Feierabend.Core;
using Feierabend.Core.Dockhand;
using static Feierabend.Tests.WindowTests;

namespace Feierabend.Tests;

/// <summary>Heli in the rewards, on days off and on pages that are still empty.</summary>
public sealed class HeliWinsTests
{
    private static readonly DateOnly Monday = TestTracker.Thursday.AddDays(-3);

    private static Task Do(Action test) => Session.Dispatch(test, CancellationToken.None);

    private static Reward Day(RewardKind kind, int reached = 4) => new(kind, 980, kind == RewardKind.Short ? 430 : 465, 465, 52, 64)
    {
        Week = [.. Enumerable.Range(0, 5).Select(i => new SunDay(Monday.AddDays(i), i < reached, i == Math.Max(3, reached - 1)))], WorkedThisWeek = 1930, Feierabend = 980,
    };

    [Fact]
    public Task Joins_the_reward_and_reacts_to_the_day() => Do(() =>
    {
        foreach (var (name, kind, lively, at) in new[]
        {
            ("walks-in", RewardKind.Reached, Liveliness.Normal, .9), ("jumps", RewardKind.Reached, Liveliness.Normal, 2.1), ("waves", RewardKind.Reached, Liveliness.Normal, 5),
            ("stretches", RewardKind.Overtime, Liveliness.Normal, 3.5), ("short", RewardKind.Short, Liveliness.Normal, .3), ("tribe-comes", RewardKind.WeekDone, Liveliness.Normal, 1.2),
            ("tribe", RewardKind.WeekDone, Liveliness.Normal, 2.9), ("tribe-party", RewardKind.WeekDone, Liveliness.Party, 2.7), ("calm", RewardKind.Reached, Liveliness.Calm, 2.1),
            ("goal", RewardKind.Goal, Liveliness.Normal, .8), ("plus", RewardKind.BackInPlus, Liveliness.Normal, 1),
        })
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                var w = new RewardPopup(Day(kind, kind == RewardKind.WeekDone ? 5 : 4), lively, heli: true) { RequestedThemeVariant = theme };
                w.Show();
                w.Hold(at);
                Shot(w, $"heli-reward-{name}-{theme.ToString().ToLowerInvariant()}");
                w.Close();
            }
        }
    });

    [Fact]
    public Task Dockmar_joins_the_reward_when_he_can() => Do(() =>
    {
        foreach (var kind in new[] { RewardKind.Reached, RewardKind.WeekDone })
        {
            var left = false;
            var w = new RewardPopup(Day(kind), Liveliness.Normal, heli: true, () => left);
            w.Show();
            Settle();
            w.Hold(1.5);
            left = true;
            w.Hold(2);
            Shot(w, $"dockmar-reward-{kind.ToString().ToLowerInvariant()}-walks");
            w.Hold(4.2);
            Shot(w, $"dockmar-reward-{kind.ToString().ToLowerInvariant()}");
            w.Close();
        }
    });

    [Fact]
    public void Is_never_disappointed_and_keeps_still_when_it_should_be_calm()
    {
        foreach (var kind in new[] { RewardKind.Reached, RewardKind.Overtime, RewardKind.Short, RewardKind.WeekDone })
        {
            foreach (var lively in new[] { Liveliness.Calm, Liveliness.Normal, Liveliness.Party })
            {
                var party = new HeliParty(kind, lively);
                var up = 0.0;
                for (var ms = 0; ms < 14_000; ms += 20)
                {
                    var act = party.Does(ms);
                    Assert.Contains(act.Pose, Otter.Helpmut.Poses);
                    up = Math.Max(up, act.Up);
                }
                Assert.Equal(lively != Liveliness.Calm && kind is RewardKind.Reached or RewardKind.WeekDone && lively != Liveliness.Calm, up > .9);
            }
        }
    }

    [Fact]
    public Task Is_only_ever_in_one_place() => Do(() =>
    {
        using var t = Example();
        var w = OpenWindow(t);
        var heli = Find<HeliView>(w, "Heli");
        heli.Moment = 100_000;
        heli.Tick();
        Assert.True(w.Deck.HeliIsHere);
        Assert.Empty(Note().GetVisualDescendants().OfType<HeliNote>()); // he cheers on his meadow, so the note keeps its sun

        var popup = RewardPopup.For(Day(RewardKind.Reached), t.Tracker, w.Deck);
        popup.Show();
        Settle();
        Assert.True(w.Deck.HeliIsInReward);
        Pass(heli, 3000);
        Assert.Null(heli.Pose);
        popup.Close();
        Settle();
        Pass(heli, 8000);
        Assert.NotNull(heli.Pose);

        w.Go("Projects");
        Settle();
        Assert.False(w.Deck.HeliIsHere);
        Assert.Single(Note().GetVisualDescendants().OfType<HeliNote>());
        t.Tracker.SetHeli(false);
        Assert.Empty(Note().GetVisualDescendants().OfType<HeliNote>());
        w.Close();

        RewardPopup Note()
        {
            var note = RewardPopup.For(Day(RewardKind.Goal), t.Tracker, w.Deck);
            note.Show();
            Settle();
            Dispatcher.UIThread.Post(note.Close);
            return note;
        }
    });

    [Fact]
    public Task Cheers_on_his_meadow() => Do(() =>
    {
        using var t = Example();
        var w = OpenWindow(t);
        var heli = Find<HeliView>(w, "Heli");
        heli.Moment = 100_000;
        heli.Tick();
        w.Cheer(SmallWin.Goal, true);
        Pass(heli, 800);
        Assert.Equal("cheer2", heli.Pose);
        Shot(w, "heli-cheers");
        w.Cheer(SmallWin.BackInPlus, true);
        Pass(heli, 1000);
        Shot(w, "heli-plus");
        Pass(heli, 3000);
        Assert.DoesNotContain("cheer", heli.Pose);
        w.Close();
    });

    [Theory]
    [InlineData("vacation"), InlineData("sick"), InlineData("rest")]
    public Task Dresses_for_the_day_off(string off) => Do(() =>
    {
        using var t = new TestTracker();
        t.Store.SaveSetting("setup", "done");
        t.Tracker.SetGoals(Goals.Default with { Contract = Goals.Week(465) });
        t.Tracker.SetAbsence(TestTracker.Thursday, TestTracker.Thursday, new(off switch { "vacation" => AbsenceKind.Vacation, "sick" => AbsenceKind.Sick, _ => AbsenceKind.TimeOff }, false));
        Assert.Equal(off, DeckLink.DayFor(t.Tracker, new(), false, false)["dayOff"]?.GetValue<string>());
        var w = OpenWindow(t);
        var heli = Find<HeliView>(w, "Heli");
        heli.Moment = 100_000;
        heli.Tick();
        Assert.StartsWith(off switch { "vacation" => "juice", "sick" => "tea", _ => "sleep" }, heli.Pose);
        Shot(w, "day-off-" + off);
        t.Tracker.ClockIn();
        Settle();
        heli.Tick();
        Assert.Null(t.Tracker.Off);
        Assert.DoesNotContain("tea", heli.Pose);
        w.Close();
    });

    [Fact]
    public Task Says_what_comes_next_on_an_empty_page() => Do(() =>
    {
        using var t = new TestTracker();
        t.Store.SaveSetting("setup", "done");
        t.Tracker.SetGoals(Goals.Default with { Contract = Goals.Week(465) });
        var w = OpenWindow(t);
        foreach (var page in new[] { "Export", "Week" })
        {
            Open(page);
            var heli = Find<HeliView>(w, "Heli");
            heli.Moment = 100_000;
            heli.Tick();
            Assert.True(Find<TextBlock>(w, "HeliText").Text!.Length > 20);
            Assert.NotNull(heli.Pose);
            Shot(w, $"empty-{page.ToLowerInvariant()}");
        }
        t.Tracker.ClockIn();
        Settle();
        Assert.Empty(w.GetVisualDescendants().OfType<HeliView>());
        t.Tracker.SetHeli(false);
        Open("Export");
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), l => l.Text == "No finished days here yet.");
        w.Close();

        // The list of days is behind the link, until there is a connector.
        void Open(string page)
        {
            w.Go(page);
            Settle();
            if (w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "ExportOnce") is { } once)
                Click(once);
            Settle();
        }
    });

    [Fact]
    public void Tells_Dockhand_about_a_win_and_the_reward()
    {
        using var t = new TestTracker();
        t.Store.SaveSetting("setup", "done");
        var day = DeckLink.DayFor(t.Tracker, new(), front: false, heliLeft: true, inReward: true, (SmallWin.BackInPlus, true));
        Assert.Equal((true, true, false, "plus", true), ((bool)day["inReward"]!, (bool)day["front"]!, (bool)day["heliLeft"]!, (string?)day["cheer"], (bool)day["calm"]!));
        Assert.Null(DeckLink.DayFor(t.Tracker, new(), false, false)["cheer"]);
    }

    private static void Pass(HeliView heli, int ms)
    {
        for (var i = 0; i < ms; i += 40)
        {
            heli.Moment += 40;
            heli.Tick();
        }
    }
}
