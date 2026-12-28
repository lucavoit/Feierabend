using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Feierabend.Core;

namespace Feierabend;

/// <summary>
/// Heli in the reward for the end of the day. What he does depends on the day, but he is never disappointed. After a full
/// week his tribe comes along. Like the rest of the reward, everything is worked out from the time since it opened.
/// </summary>
internal sealed class HeliParty(RewardKind kind, Liveliness lively) : Control
{
    private const int Ground = 7, HopMs = 520, TribeWalks = 1100;
    private const double Size = 2;
    private static readonly (double Along, int Turn)[] Places = [(.115, 0), (.295, 1), (.72, 2), (.895, 3)];
    private long _now;

    private bool Week => kind == RewardKind.WeekDone;
    private bool Jumps => lively != Liveliness.Calm;
    private int Hops => Week ? 5 : 4;
    /// <summary>He is there from the start on a short day, and slow after a long one.</summary>
    private int Arrives => kind switch { RewardKind.Short => 0, RewardKind.Overtime => 2000, _ => 1300 };

    public void At(double seconds)
    {
        _now = (long)(seconds * 1000);
        InvalidateVisual();
    }

    /// <summary>What he does that long after he arrived.</summary>
    internal Act Does(long ms) => kind switch
    {
        RewardKind.Short => new(ms % 9000 < 3000 ? Moves.Waving(ms) : Moves.Idle(ms)),
        RewardKind.Overtime => new(Moves.Stretch(ms)),
        _ => Moves.Cheer(ms, Hops, Jumps) ?? new(ms < Hops * HopMs + 3600 ? Moves.Waving(ms) : Moves.Idle(ms)),
    };

    public override void Render(DrawingContext g)
    {
        var (width, feet) = (Bounds.Width, Bounds.Height - Ground);
        if (Week)
        {
            for (var i = 0; i < Places.Length; i++)
                Guest(g, Otter.Tribe[i], Math.Round(width * Places[i].Along), feet - 8, Places[i].Turn);
        }
        var hat = lively == Liveliness.Party && kind != RewardKind.Short ? Otter.PartyHat : null;
        var x = Week ? Math.Round(width / 2) - 2 : 92;
        if (_now < Arrives)
        {
            OtterArt.Stand(g, Moves.Walking(kind == RewardKind.Overtime ? _now * 6 / 10 : _now), Math.Round(x - (1 - _now / (double)Arrives) * (x + 70)), feet, Size, hat);
            return;
        }
        var act = Does(_now - Arrives);
        OtterArt.Stand(g, act.Pose, x, Math.Round(feet - 34 * act.Up), Size, hat);
    }

    /// <summary>One of the tribe walks in from the nearer side and jumps a little after the one before.</summary>
    private void Guest(DrawingContext g, Otter who, double x, double feet, int turn)
    {
        var side = turn < 2 ? -1 : 1;
        var come = Math.Clamp((_now - 700 - turn * 160) / (double)TribeWalks, 0, 1);
        if (come < 1)
        {
            OtterArt.Stand(g, Moves.Walking(_now + turn * 60), Math.Round(x + side * (1 - come) * 150), feet, 1, left: side > 0, who: who);
            return;
        }
        var ms = _now - Arrives - HopMs - (long)(Places[turn].Along * 700);
        var act = (Jumps ? Moves.Cheer(ms) : null) ?? new(ms is > 0 and < 5600 ? turn % 2 == 1 ? "happy" : "cheer" : Moves.Idle(_now + turn * 1700));
        OtterArt.Stand(g, act.Pose, x, Math.Round(feet - 24 * act.Up), 1, who: who);
    }
}

/// <summary>He looks into a short note, in place of the sun, when he can't be seen anywhere else.</summary>
internal sealed class HeliNote(SmallWin win, bool jumps) : Control
{
    private long _now;

    public void At(double seconds)
    {
        _now = (long)(seconds * 1000);
        InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        var act = Moves.Win(win, _now, jumps) ?? new(Moves.Idle(_now));
        var sky = new PixelSheet(72, 80);
        if (jumps)
            Moves.Sparkle(sky, win, _now, 33, 46);
        OtterArt.Draw(g, sky, 0, Bounds.Height - 80, 1);
        OtterArt.Stand(g, act.Pose, 33, Math.Round(Bounds.Height + 60 * (1 - Math.Min(1, _now / 350.0)) - 18 * act.Up), 1);
    }
}
