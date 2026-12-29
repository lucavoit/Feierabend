using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Rendering;
using Avalonia.Threading;
using Feierabend.Core;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>Where he is in the window: on the meadow of the day, or on a page that has nothing to show yet.</summary>
internal enum HeliPlace { Meadow, Paper, Week }

/// <summary>
/// Heli in the window, mostly on the meadow of the day. He breathes, blinks and looks around, and his eyes follow the mouse. While Dockhand runs
/// he walks over when it is time to go home, and Dockmar visits him here. There is one of these for as long as the window lives, so he goes on where he was when
/// the page is built anew. It draws only when something about him changed, and rests while nobody can see it.
/// </summary>
internal sealed class HeliView : Control, ICustomHitTest
{
    /// <summary>His pixels are this large, and he walks this many of our units a second.</summary>
    private const double Size = 2, Speed = 130;
    /// <summary>The mouse stands still for so long that he goes on with his own things.</summary>
    private const int Forgets = 4000;

    private readonly Tracker _tracker;
    private readonly DeckLink _deck;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly Gaze _gaze = new();
    private TopLevel? _top;
    private Point? _mouse;
    private long _mouseAt;
    private (string Move, long At)? _reaction;
    private (SmallWin Win, bool Jumps, long At)? _win;
    private long? _doneSince;
    private string? _hat;
    private double _up;
    private HeliPlace _on;
    /// <summary>How far he is from his place, to the right. Null while he is with Dockhand.</summary>
    private double? _way = 0;
    /// <summary>The same for Dockmar. He is only here on a visit.</summary>
    private double? _guest;
    private long _guestAt;
    private long _last;
    private string _seen = "";

    public HeliView(Tracker tracker, DeckLink deck)
    {
        (_tracker, _deck) = (tracker, deck);
        Name = "Heli";
        AutomationProperties.SetName(this, "Heli");
        ClipToBounds = true;
        _timer.Tick += (_, _) => Tick();
        PointerPressed += (_, e) =>
        {
            _reaction = (_tracker.Off == DayOff.Sick ? "blink2" : "giggle", Now);
            e.Handled = true;
            Tick();
        };
    }

    public HeliPlace On
    {
        get => _on;
        set
        {
            _on = value;
            IsHitTestVisible = value != HeliPlace.Week; // the days behind him can still be drawn in
        }
    }

    /// <summary>A small win: he cheers right where he is.</summary>
    public void Cheer(SmallWin win, bool jumps)
    {
        _win = (win, jumps, Now);
        Tick();
    }

    /// <summary>For tests: the time in ms instead of the clock.</summary>
    internal long? Moment { get; set; }
    /// <summary>For tests and pictures: the last pose, or null while he is away.</summary>
    internal string? Pose { get; private set; }
    internal bool IsWalking => _way is > 0;
    /// <summary>Dockmar's last pose, or null while he isn't here.</summary>
    internal string? GuestPose { get; private set; }

    private long Now => Moment ?? _watch.ElapsedMilliseconds;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        _top?.AddHandler(PointerMovedEvent, OnMouse, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (Now - _last > 1000) // the page was closed meanwhile: he is where he belongs, without a walk
            (_way, _guest) = (Leaves ? null : 0, HasGuest ? 0 : null);
        _last = Now;
        _timer.Start();
        Tick();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _top?.RemoveHandler(PointerMovedEvent, OnMouse);
        _timer.Stop();
        // The page is often only built anew, which puts him right back.
        Dispatcher.UIThread.Post(() => { if (TopLevel.GetTopLevel(this) is null) { _deck.SetHeliHere(false); _deck.SetDockmarHere(false); } }, DispatcherPriority.Background);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Tick(); // he is there with the first picture of the page
    }

    private void OnMouse(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        _mouse = new Rect(Bounds.Size).Contains(at) ? at : null;
        _mouseAt = Now;
        if (_mouse is not null && _timer.Interval.TotalMilliseconds > 40)
            Tick();
    }

    /// <summary>His place: the middle of him, right of the text and left of the houses, and the grass under his feet.</summary>
    private Point Place
    {
        get
        {
            if (_on != HeliPlace.Meadow)
                return new(Bounds.Width / 2, Bounds.Height - 2);
            var scale = Math.Max(Bounds.Width / 1000, Bounds.Height / 300);
            return new(Math.Max(Bounds.Width - 385 * scale, 480), Bounds.Height - 16 * scale);
        }
    }

    public bool HitTest(Point point) => _way == 0 && new Rect(Place.X - 25 * Size, Place.Y - 56 * Size, 50 * Size, 56 * Size).Contains(point);

    internal void Tick()
    {
        if (_top is Window { WindowState: WindowState.Minimized })
        {
            // Nobody sees him walk, so he is where he should be at once, and never in both apps.
            (_way, _guest) = (Leaves ? null : 0, HasGuest ? 0 : null);
            _deck.SetHeliHere(_way is not null);
            _deck.SetDockmarHere(_guest is not null);
            _last = Now;
            return;
        }
        if (Bounds.Width == 0)
            return;
        var now = Now;
        var step = Math.Clamp(now - _last, 0, 200) / 1000.0 * (_deck.HeliIsInReward ? 4 * Speed : Speed);
        _last = now;
        var outside = Bounds.Width - Place.X + 70;
        if (_deck is { HeliIsInReward: true, HeliHurries: true })
            _way = null;
        else if (Leaves)
            _way = _way is { } way && way + step < outside ? way + step : null;
        else
            _way = Math.Max(0, (_way ?? outside) - step);
        _deck.SetHeliHere(_way is not null);
        Visit(now, step);

        (_hat, _up) = (null, 0);
        Pose = _way is null ? null : _way > 0 ? now / 130 % 2 == 0 ? "walk0" : "walk1" : Standing(now);
        var seen = $"{Pose} {_way:0} {GuestPose} {_guest:0} {Visitor(now)?.Along} {(_win is null && _tracker.Off != DayOff.Sick ? 0 : now / 16)}";
        if (seen != _seen)
            InvalidateVisual();
        _seen = seen;
        // Every picture of the screen while he moves softly, eight looks a second otherwise.
        var wait = TimeSpan.FromMilliseconds((_gaze.Busy || _win is not null) && _way == 0 ? 16 : _way > 0 || _guest > 0 ? 33 : 120);
        if (_timer.Interval != wait)
            _timer.Interval = wait;
    }

    // ---- Dockmar ----

    private bool HasGuest => _deck is { DockmarComes: true, HeliIsInReward: false } && _on == HeliPlace.Meadow;

    /// <summary>Beside Helpmut: left of him, or right of him where the text needs the room.</summary>
    private double GuestX => Place.X + (Place.X > 560 ? -52 : 52) * Size;

    private void Visit(long now, double step)
    {
        var outside = Bounds.Width - GuestX + 70;
        var before = _guest;
        _guest = HasGuest ? Math.Max(0, (_guest ?? outside) - step) : _guest is { } way && way + step < outside && _on == HeliPlace.Meadow ? way + step : null;
        if (_guest == 0 && before != 0)
            _guestAt = now;
        _deck.SetDockmarHere(_guest is not null);
        GuestPose = _guest is null ? null : _guest > 0 ? Moves.Walking(now + 60)
            : now - _guestAt < 2400 ? Moves.Waving(now - _guestAt) // hello
            : _tracker.Status == Status.OnBreak ? Moves.Drinking(now + 2100) : Moves.Idle(now + 2700);
    }

    private bool Leaves => _deck.HeliIsOnDeck || _deck.HeliIsInReward;
    private bool Evening => _tracker.Clock.Hour is < 7 or >= 18;

    private Visitor? Visitor(long now) => _on != HeliPlace.Meadow || _tracker.Status is Status.OnBreak or Status.Done || _tracker.Off is DayOff.Sick or DayOff.Rest ? null : Moves.Passing(now, _gaze.Busy ? 60 : 240);

    private string Standing(long now)
    {
        _doneSince = _tracker.Status == Status.Done ? _doneSince ?? now : null;
        if (_win is { } w)
        {
            if (Moves.Win(w.Win, now - w.At, w.Jumps) is { } act)
            {
                _up = act.Up;
                return act.Pose;
            }
            _win = null;
        }
        var off = _on == HeliPlace.Meadow ? _tracker.Off : null;
        var (rests, hat) = off is { } day ? Moves.Off(day, now) : (null, null);
        _hat = hat;
        if (_reaction is { } r)
        {
            if (Moves.During(r.Move, now - r.At) is { } pose)
                return pose;
            _reaction = null;
        }
        if (_on == HeliPlace.Paper)
            return now % 5200 < 180 ? "paper2" : now % 2600 > 1700 ? "paperd" : "paper";
        if (rests is not null)
            return rests;
        var follows = _mouse is not null && now - _mouseAt < Forgets;
        if (_on == HeliPlace.Week && now % 15_000 < 2800)
            return Moves.Waving(now % 15_000);
        switch (_on == HeliPlace.Week ? Status.Working : _tracker.Status)
        {
            case Status.Done when _tracker.Celebrating || now - _doneSince < 8000:
                return now % 1400 < 1000 ? "wave" : "happy";
            case Status.Done when !follows:
                return Moves.Asleep(now);
            case Status.OnBreak when !follows:
                return Moves.Drinking(now);
        }
        var own = Moves.Idle(now, late: Landscape.Progress(_tracker) > .85);
        // From his eyes to what he looks at: the mouse, then whoever flies by, then his own glances.
        var eyes = new Point(Place.X, Place.Y - 38 * Size);
        (double, double)? to = follows ? Moves.Aim(_mouse!.Value.X - eyes.X, _mouse.Value.Y - eyes.Y)
            : Visitor(now) is { } v ? Moves.Aim(XOf(v) - eyes.X, 24 - eyes.Y) : Moves.Glance(own);
        return _gaze.Step(now, to) is { } looks && (to is not null || own is "sit" or "breath" or "blink" || Moves.Glance(own) is not null) ? looks : own;
    }

    private static int SkyPixels => 110;
    private double XOf(Visitor v) => Place.X - SkyPixels + (-4 + (SkyPixels + 8) * v.Along) * Size;

    public override void Render(DrawingContext g)
    {
        var place = Place;
        if (_way is not null && Visitor(Now) is { } visitor)
        {
            var sky = new PixelSheet(SkyPixels, 24);
            Moves.Draw(sky, visitor, 12, Evening);
            OtterArt.Draw(g, sky, Math.Round(place.X - SkyPixels), Math.Round(place.Y - 76 * Size), Size);
        }
        if (_way == 0 && _win is { Jumps: true } win)
        {
            var around = new PixelSheet(80, 80);
            Moves.Sparkle(around, win.Win, Now - win.At, 40, 40);
            OtterArt.Draw(g, around, Math.Round(place.X - 40 * Size), Math.Round(place.Y - 80 * Size), Size);
        }
        if (_guest is { } far && GuestPose is { } does && _on == HeliPlace.Meadow)
            OtterArt.Stand(g, does, Math.Round(GuestX + far), Math.Round(place.Y), Size, left: far > 0 && HasGuest, who: Otter.Dockmar);
        if (_way is not { } way || Pose is not { } pose)
            return;
        // He looks where he walks: in from the right he comes to the left, and out again to the right.
        OtterArt.Stand(g, pose, Math.Round(place.X + way), Math.Round(place.Y - 17 * Size * _up), Size, _hat, left: way > 0 && !Leaves);
        if (way == 0 && _hat is null && _on == HeliPlace.Meadow && _tracker.Off == DayOff.Sick)
        {
            var steam = new PixelSheet(40, 40);
            Moves.Steam(steam, Now, 20, 36);
            OtterArt.Draw(g, steam, Math.Round(place.X - 20 * Size), Math.Round(place.Y - 55 * Size), Size);
        }
    }
}
