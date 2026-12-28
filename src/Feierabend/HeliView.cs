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
using Feierabend.Core.Companion;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// Heli on the meadow of the day. He breathes, blinks and looks around, and his eyes follow the mouse. While Dockhand runs
/// he walks between the two apps. There is one of these for as long as the window lives, so he goes on where he was when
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
    private long? _doneSince;
    /// <summary>How far he is from his place, to the right. Null while he is with Dockhand.</summary>
    private double? _way = 0;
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
            _reaction = ("giggle", Now);
            e.Handled = true;
            Tick();
        };
    }

    /// <summary>For tests: the time in ms instead of the clock.</summary>
    internal long? Moment { get; set; }
    /// <summary>For tests and pictures: the last pose, or null while he is away.</summary>
    internal string? Pose { get; private set; }
    internal bool IsWalking => _way is > 0;

    private long Now => Moment ?? _watch.ElapsedMilliseconds;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        _top?.AddHandler(PointerMovedEvent, OnMouse, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (Now - _last > 1000) // the page was closed meanwhile: he is where he belongs, without a walk
            _way = _deck.HeliIsOnDeck ? null : 0;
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
        Dispatcher.UIThread.Post(() => { if (TopLevel.GetTopLevel(this) is null) _deck.SetHeliHere(false); }, DispatcherPriority.Background);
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
            _way = _deck.HeliIsOnDeck ? null : 0;
            _deck.SetHeliHere(_way is not null);
            _last = Now;
            return;
        }
        if (Bounds.Width == 0)
            return;
        var now = Now;
        var step = Math.Clamp(now - _last, 0, 200) / 1000.0 * Speed;
        _last = now;
        var outside = Bounds.Width - Place.X + 70;
        if (_deck.HeliIsOnDeck)
            _way = _way is { } way && way + step < outside ? way + step : null;
        else
            _way = Math.Max(0, (_way ?? outside) - step);
        _deck.SetHeliHere(_way is not null);

        Pose = _way is null ? null : _way > 0 ? now / 130 % 2 == 0 ? "walk0" : "walk1" : Standing(now);
        var seen = $"{Pose} {_way:0} {Visitor(now)?.Along}";
        if (seen != _seen)
            InvalidateVisual();
        _seen = seen;
        // Every picture of the screen while he moves softly, eight looks a second otherwise.
        var wait = TimeSpan.FromMilliseconds(_gaze.Busy && _way == 0 ? 16 : _way > 0 ? 33 : 120);
        if (_timer.Interval != wait)
            _timer.Interval = wait;
    }

    private bool Evening => _tracker.Clock.Hour is < 7 or >= 18;

    private Visitor? Visitor(long now) => _tracker.Status is Status.OnBreak or Status.Done ? null : Heli.Passing(now, _gaze.Busy ? 60 : 240);

    private string Standing(long now)
    {
        _doneSince = _tracker.Status == Status.Done ? _doneSince ?? now : null;
        if (_reaction is { } r)
        {
            if (Heli.During(r.Move, now - r.At) is { } pose)
                return pose;
            _reaction = null;
        }
        var follows = _mouse is not null && now - _mouseAt < Forgets;
        switch (_tracker.Status)
        {
            case Status.Done when _tracker.Celebrating || now - _doneSince < 8000:
                return now % 1400 < 1000 ? "wave" : "happy";
            case Status.Done when !follows:
                return Heli.Asleep(now);
            case Status.OnBreak when !follows:
                return Heli.Drinking(now);
        }
        var own = Heli.Idle(now, late: Landscape.Progress(_tracker) > .85);
        // From his eyes to what he looks at: the mouse, then whoever flies by, then his own glances.
        var eyes = new Point(Place.X, Place.Y - 38 * Size);
        (double, double)? to = follows ? Heli.Aim(_mouse!.Value.X - eyes.X, _mouse.Value.Y - eyes.Y)
            : Visitor(now) is { } v ? Heli.Aim(XOf(v) - eyes.X, 24 - eyes.Y) : Heli.Glance(own);
        return _gaze.Step(now, to) is { } looks && (to is not null || own is "sit" or "breath" or "blink" || Heli.Glance(own) is not null) ? looks : own;
    }

    private static int SkyPixels => 110;
    private double XOf(Visitor v) => Place.X - SkyPixels + (-4 + (SkyPixels + 8) * v.Along) * Size;

    public override void Render(DrawingContext g)
    {
        if (_way is not { } way || Pose is not { } pose)
            return;
        var place = Place;
        if (Visitor(Now) is { } visitor)
        {
            var sky = new PixelSheet(SkyPixels, 24);
            Heli.Draw(sky, visitor, 12, Evening);
            HeliArt.Draw(g, sky, Math.Round(place.X - SkyPixels), Math.Round(place.Y - 76 * Size), Size);
        }
        // He looks where he walks: in from the right he comes to the left, and out again to the right.
        HeliArt.Stand(g, pose, Math.Round(place.X + way), Math.Round(place.Y), Size, left: way > 0 && !_deck.HeliIsOnDeck);
    }
}
