using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Feierabend.Core;
using Feierabend.Core.Dockhand;
using static Feierabend.Tests.WindowTests;

namespace Feierabend.Tests;

/// <summary>Heli on the meadow, and what the windows show while Dockhand runs.</summary>
public sealed class HeliTests
{
    private static JsonObject News(string heli, string dockmar = "deck") => (JsonObject)JsonNode.Parse($$"""{"event":"together","links":{"end":true,"ride":true,"heli":true},"ride":{"line":"S31","leave":"2027-01-14T16:34:00","departs":"2027-01-14T16:42:00"},"heli":"{{heli}}","dockmar":"{{dockmar}}","met":true}""")!;

    private static Task On(Action<TestTracker, MainWindow, HeliView> test) => Session.Dispatch(() =>
    {
        using var t = Example();
        var w = OpenWindow(t);
        test(t, w, Find<HeliView>(w, "Heli"));
        w.Close();
    }, CancellationToken.None);

    private static void Pass(HeliView heli, int ms, int step = 40)
    {
        for (var i = 0; i < ms; i += step)
        {
            heli.Moment += step;
            heli.Tick();
        }
    }

    [Fact]
    public Task Follows_the_mouse_softly_and_giggles() => On((_, w, heli) =>
    {
        heli.Moment = 100_000;
        heli.Tick();
        Shot(w, "heli-sits");
        var at = heli.TranslatePoint(new(heli.Bounds.Width - 60, 30), w)!.Value;
        w.MouseMove(at);
        Pass(heli, 1500, 16);
        Assert.StartsWith("@", heli.Pose);
        Shot(w, "heli-follows-right");
        w.MouseMove(heli.TranslatePoint(new(20, heli.Bounds.Height - 10), w)!.Value);
        Pass(heli, 1500, 16);
        Shot(w, "heli-follows-left");
        var him = Enumerable.Range(0, (int)heli.Bounds.Width).Select(x => new Point(x, heli.Bounds.Height - 50)).First(heli.HitTest);
        w.MouseDown(heli.TranslatePoint(him + new Point(40, 0), w)!.Value, Avalonia.Input.MouseButton.Left);
        Assert.Equal("happy", heli.Pose);
        Shot(w, "heli-giggles");
    });

    [Fact]
    public Task Walks_to_the_deck_and_back() => On((_, w, heli) =>
    {
        var deck = w.Deck;
        heli.Moment = 100_000;
        heli.Tick();
        deck.HandleTogether(News("deck"));
        Settle();
        Assert.Equal("Leave at 16:34 for the S31 at 16:42", Find<TextBlock>(w, "RideLine").Text);
        Pass(heli, 1200);
        Assert.StartsWith("walk", heli.Pose);
        Shot(w, "heli-walks");
        Pass(heli, 8000);
        Assert.Null(heli.Pose);
        Shot(w, "heli-away");
        deck.HandleTogether(News("app"));
        Pass(heli, 10000);
        Assert.False(heli.IsWalking);
        Assert.NotNull(heli.Pose);
        Shot(w, "heli-with-ride");

        // Minimized he doesn't walk out where nobody looks, or he would still be here when the window is back.
        w.WindowState = WindowState.Minimized;
        deck.HandleTogether(News("deck"));
        Pass(heli, 120);
        w.WindowState = WindowState.Normal;
        Pass(heli, 120);
        Assert.Null(heli.Pose);
    });

    [Fact]
    public Task Dockmar_brings_the_ride_home_and_comes_for_a_coffee() => On((t, w, heli) =>
    {
        var deck = w.Deck;
        heli.Moment = 100_000;
        heli.Tick();
        deck.HandleTogether(News("app"));
        deck.SetFront(true, meadow: true);
        Assert.False(deck.Invites); // far too early for the ride
        t.At("16:20");
        Assert.True(deck.Invites);
        deck.SetFront(true, meadow: false);
        Assert.False(deck.Invites);
        deck.SetFront(true, meadow: true);

        deck.HandleTogether(News("app", "app"));
        Pass(heli, 1000);
        Assert.StartsWith("walk", heli.GuestPose);
        Assert.True(deck.DockmarIsHere);
        Pass(heli, 9000);
        Shot(w, "dockmar-brings-ride");
        t.Tracker.StartBreak();
        Settle();
        Pass(heli, 3000);
        Shot(w, "dockmar-coffee");
        Assert.True(deck.Invites);

        deck.HandleTogether(News("app"));
        Pass(heli, 9000);
        Assert.Null(heli.GuestPose);
        Assert.False(deck.DockmarIsHere);
        Assert.NotNull(heli.Pose); // it is Helpmut's meadow
    });

    [Fact]
    public Task The_switches_work_while_Dockhand_runs() => On((t, w, _) =>
    {
        w.Deck.HandleTogether(News("app"));
        w.Go("Settings");
        Settle();
        Click(Find<Button>(w, "Section_App"));
        Assert.True(Find<StackPanel>(w, "TogetherSwitches").IsEnabled);
        Find<StackPanel>(w, "TogetherSwitches").BringIntoView();
        Shot(w, "settings-together-on");
        w.Deck.EndTogether();
        Settle();
        Assert.False(Find<StackPanel>(w, "TogetherSwitches").IsEnabled);
        Find<CheckBox>(w, "HeliOn").IsChecked = false;
        Settle();
        Assert.False(t.Tracker.HeliOn);
        w.Go("Today");
        Settle();
        Assert.Empty(w.GetVisualDescendants().OfType<HeliView>());
    });

    [Fact]
    public Task With_Dockhand_Dockmar_stands_beside_him() => Session.Dispatch(() =>
    {
        using var t = new TestTracker();
        var w = OpenWindow(t);
        Shot(w, "setup-welcome");
        w.GetVisualDescendants().OfType<SetupView>().Single().WithDockmar = true;
        Settle();
        Assert.Contains(Find<Panel>(w, "HeliSays").GetVisualDescendants().OfType<TextBlock>(), l => l.Text!.Contains("Dockmar from Dockhand"));
        w.GetVisualDescendants().OfType<SetupView>().Single().Helpmut!.Moment = 1200; // both wave
        w.GetVisualDescendants().OfType<HeliHello>().Single().InvalidateVisual();
        Shot(w, "setup-both");
        w.Close();
    }, CancellationToken.None);
}
