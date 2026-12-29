using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// The day as a landscape. The sun travels from clocking in to Feierabend and sets when the day is done.
/// Drawn on a grid of 1000 × 300 that is anchored at the right. The left side is darkened, so that the text there is easy to read.
/// Without a tracker it shows one moment, for the first start. An open one has no text on it: no dark side, and the sun can be seen setting.
/// </summary>
internal sealed class Landscape(Tracker? tracker, double moment = 0, bool open = false) : Control
{
    /// <summary>The moment shown without a tracker: 0 in the morning, 1 at Feierabend, 1.2 at night.</summary>
    public double Moment
    {
        get => moment;
        set
        {
            moment = value;
            InvalidateVisual();
        }
    }

    private const double W = 1000, H = 300, TextWidth = 450;

    /// <summary>Sky left, sky right, far mountains, hills, foreground, at a part of the day.</summary>
    private static readonly (double At, Color[] Colors)[] Times =
    [
        (0, Parse("#2B6A80", "#FFC79C", "#D3A28C", "#5F8A86", "#1D4C50")),
        (.3, Parse("#14608F", "#9DDAF2", "#93BCCB", "#4F9775", "#1D5A49")),
        (.7, Parse("#A3511A", "#FFD269", "#DCA35C", "#8D8145", "#3B5238")),
        (1, Parse("#A02F22", "#FF9350", "#C8664A", "#7C4437", "#2D3032")),
        (Night, Parse("#0A1D30", "#235470", "#1F465C", "#143546", "#091C27")),
    ];
    public const double Night = 1.2;
    private const double Midday = .3;

    /// <summary>Without the houses and trees, to make room.</summary>
    public bool Bare { get; init; }

    private static readonly Geometry
        Far = Geometry.Parse("M470,300L530,238L560,252L610,176L652,212L700,190L782,246L842,196L880,222L935,182L1000,236V300Z"),
        Snow = Geometry.Parse("M610,176L640,202L622,200L611,212L596,196L588,196ZM935,182L962,204L944,202L934,212L920,199L912,200Z"),
        Hills = Geometry.Parse("M300,300Q470,226 640,258T1000,238V300Z"),
        Trees = Geometry.Parse(string.Concat(new[] { (560, 262, 34), (580, 266, 26), (905, 256, 38), (928, 258, 28), (948, 256, 34) }.Select(t => FormattableString.Invariant($"M{t.Item1},{t.Item2 - t.Item3}l{t.Item3 * .28},{t.Item3}h{t.Item3 * -.56}Z")))),
        Ground = Geometry.Parse("M0,286Q300,262 560,276T1000,262V300H0Z"),
        Houses = Geometry.Parse("M700,274V240L728,220L756,240V274ZM770,272V222L779,186L788,222V272ZM786,272V246L806,232L826,246V272Z"),
        Windows = Geometry.Parse("M711,246h10v12h-10ZM734,246h10v12h-10ZM800,252h9v10h-9ZM776,228h6v9h-6Z"),
        Moon = Geometry.Parse("M850,40a34,34 0 1 0 30,50a27,27 0 1 1 -30,-50Z"),
        LeftCloud = Geometry.Parse("M545,96q4,-20 24,-18q10,-18 30,-8q20,-4 22,14q16,2 14,12Z"),
        RightCloud = Geometry.Parse("M812,60q4,-14 18,-12q10,-14 26,-4q16,0 16,16Z");

    /// <summary>0 before clocking in, 1 at Feierabend, more once the day is done.</summary>
    public static double Progress(Tracker t) => t.Status switch
    {
        Status.NotIn => 0,
        Status.Done => Night,
        _ => Math.Min(1, (t.Now - t[t.Today].Came!.Value) / (double)Math.Max(1, t.Feierabend - t[t.Today].Came!.Value)),
    };

    private static Color[] Parse(params string[] colors) => [.. colors.Select(Color.Parse)];

    private static Color Mix(Color a, Color b, double t) => new(255, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static Color[] Tones(double at)
    {
        var i = 0;
        while (i < Times.Length - 2 && at > Times[i + 1].At)
            i++;
        var (a, b) = (Times[i], Times[i + 1]);
        var part = Math.Clamp((at - a.At) / (b.At - a.At), 0, 1);
        return [.. a.Colors.Zip(b.Colors, (x, y) => Mix(x, y, part))];
    }

    public override void Render(DrawingContext g)
    {
        var at = tracker is null ? moment : tracker.Off is null ? Progress(tracker) : Midday; // a day off doesn't wait for anybody to clock in
        var (c, sun, night) = (Tones(at), Math.Min(at, 1), at > 1);
        var dusk = Math.Clamp((at - 1) / (Night - 1), 0, 1); // while the sun sinks
        var size = Bounds.Size;
        g.FillRectangle(new ImmutableSolidColorBrush(c[0]), new(size));
        var scale = Math.Max(size.Width / W, size.Height / H);
        using var clip = g.PushClip(new Rect(size));
        using var move = g.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(size.Width - W * scale, size.Height - H * scale));
        // In a narrow window the sun rises further right, so its path doesn't cross the text.
        var rise = open ? 541 : Math.Clamp((TextWidth - size.Width) / scale + W, 541, 860);
        var (middle, across, up) = ((rise + 955) / 2, (955 - rise) / 2, Math.Min(Math.Min(168, (955 - rise) * .7), size.Height / scale - 64 - 54));
        IBrush B(Color color, double opacity = 1) => new ImmutableSolidColorBrush(color, opacity);

        g.FillRectangle(new ImmutableLinearGradientBrush([new(.34 + (rise - 541) / W, c[0]), new(1, c[1])], 1, null, null, GradientSpreadMethod.Pad, new(0, 0, RelativeUnit.Relative), new(1, 0, RelativeUnit.Relative)), new(0, 0, W, H));
        if (night)
        {
            foreach (var (x, y) in new[] { (575, 88), (640, 30), (700, 70), (770, 36), (835, 82), (905, 44), (960, 96), (610, 130), (880, 130) })
                g.DrawEllipse(B(Colors.White, dusk), null, new Point(x, y), x % 3 == 0 ? 1.6 : 2.4, x % 3 == 0 ? 1.6 : 2.4);
            g.DrawGeometry(B(Color.Parse("#FFE9B0"), dusk), null, Moon);
        }
        if (dusk < 1)
        {
            var angle = Math.PI * (1 - sun);
            var p = new Point(middle + across * Math.Cos(angle), 236 - up * Math.Sin(angle) + 80 * dusk);
            if (!night)
                g.DrawGeometry(null, new Pen(B(Colors.White, .55), 2.5, new DashStyle([.8, 3.6], 0), PenLineCap.Round), Arc(new(955, 236)));
            if (sun > 0 && !night)
                g.DrawGeometry(null, new Pen(Look.White, 3.5, lineCap: PenLineCap.Round), Arc(p));
            g.DrawEllipse(B(Colors.White, .16), null, p, 46, 46);
            g.DrawEllipse(B(Mix(Color.Parse("#FFD23F"), Color.Parse("#FF9D2E"), sun)), null, p, 31, 31);
        }
        if (sun < .75)
            foreach (var cloud in rise > 541 ? [RightCloud] : new[] { LeftCloud, RightCloud }) // none behind the text
                g.DrawGeometry(B(Colors.White, .75), null, cloud);
        g.DrawGeometry(B(c[2]), null, Far);
        g.DrawGeometry(B(Colors.White, night ? .25 : .8), null, Snow);
        g.DrawGeometry(B(c[3]), null, Hills);
        var dark = Mix(c[0], Color.Parse("#081C26"), .62);
        Color Shade(byte alpha) => new(alpha, dark.R, dark.G, dark.B);
        if (!open)
            g.FillRectangle(new ImmutableLinearGradientBrush([new(0, Shade(235)), new(.72, Shade(205)), new(1, Shade(0))], 1, null, null, GradientSpreadMethod.Pad, new(0, 0, RelativeUnit.Relative), new(1, 0, RelativeUnit.Relative)), new(0, 0, rise, H));
        foreach (var front in Bare ? [Ground] : new[] { Trees, Ground, Houses })
            g.DrawGeometry(B(c[4]), null, front);
        if (!Bare)
            g.DrawGeometry(B(at > .88 ? Color.Parse("#FFD36B") : Mix(c[4], Colors.White, .18)), null, Windows);

        Geometry Arc(Point to) => Geometry.Parse(FormattableString.Invariant($"M{rise:0.##},236A{across:0.##},{up:0.##} 0 0 1 {to.X:0.##},{to.Y:0.##}"));
    }
}

/// <summary>Hours worked today in one thin bar on the picture, with both goals below.</summary>
internal sealed class GoalBar : StackPanel
{
    public GoalBar(int worked, int contract, int own)
    {
        (Name, Spacing) = ("GoalBar", 8);
        var goal = own > 0 ? own : contract;
        var part = Math.Min(1, worked / (double)goal);
        Children.Add(new Border
        {
            Height = 6, CornerRadius = new(3), Background = Look.Paint("#47FFFFFF"), ClipToBounds = true,
            Child = new Grid { ColumnDefinitions = { new(part, GridUnitType.Star), new(1 - part, GridUnitType.Star) }, Children = { new Border { Background = Look.Paint("#FFD23F"), CornerRadius = new(3) } } },
        });
        var labels = new WrapPanel { ItemSpacing = 18, Children = { Look.Label(T($"{Duration(worked)} of {Duration(goal)}, your goal", $"{Duration(worked)} von {Duration(goal)}, dein Ziel"), color: "White") } };
        if (contract > 0 && contract != goal)
            labels.Children.Add(Look.Label(T("Standard ", "Sollzeit ") + Duration(contract), color: "White"));
        labels.Children[^1].Opacity = labels.Children.Count > 1 ? .8 : 1;
        Children.Add(labels);
    }
}

/// <summary>A thin bar with the time of each project. Two marks show where your own goal and the standard hours are.</summary>
internal sealed class WeekBar : Control
{
    public const string Own = "OwnMark", Contract = "Contract";
    private const double Gap = 3, Thick = 7, Mark = 4;
    private readonly IReadOnlyList<(string Color, int Minutes)> _projects;
    private readonly int _own, _contract;

    public WeekBar(IReadOnlyList<(string Color, int Minutes)> projects, int own, int contract)
    {
        (Name, Height, _projects, _own, _contract) = ("WeekBar", 17, projects, own, contract);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>The middle of both marks. They stand next to each other when the goals are the same.</summary>
    internal (double? Own, double? Contract) Marks(double width)
    {
        if (width < Mark)
            return (null, null); // no room yet, before the page has its size
        double? At(int goal) => goal > 0 ? Math.Clamp(goal * width / Full, Mark / 2, width - Mark / 2) : null;
        var (own, contract) = (At(_own), At(_contract));
        if (own is not { } o || contract is not { } c || Math.Abs(o - c) >= Mark + Gap)
            return (own, contract);
        return _contract > _own ? (Math.Min(o, c - Mark - Gap), c) : (o, Math.Max(Mark / 2, Math.Min(c, o - Mark - Gap)));
    }

    private double Full => Math.Max(1, Math.Max(_projects.Sum(p => p.Minutes), Math.Max(_own, _contract)));

    public override void Render(DrawingContext g)
    {
        var (width, top) = (Bounds.Width, (Bounds.Height - Thick) / 2);
        g.DrawRectangle(Look.Brush(this, "Line"), null, new RoundedRect(new(0, top, width, Thick), 3));
        double from = 0;
        foreach (var (color, minutes) in _projects)
        {
            var to = from + minutes * width / Full;
            g.FillRectangle(Look.Brush(this, "Bg"), new(from, top, Math.Min(width, to) - from, Thick));
            g.DrawRectangle(Look.Paint(color), null, new RoundedRect(new(from, top, Math.Max(2, to - from - (to < width - 1 ? Gap : 0)), Thick), 3));
            from = to;
        }
        var (own, contract) = Marks(width);
        foreach (var (at, color) in new[] { (contract, Contract), (own, Own) })
        {
            if (at is not { } x)
                continue;
            g.FillRectangle(Look.Brush(this, "Bg"), new(x - Mark / 2 - 1.5, 0, Mark + 3, Bounds.Height));
            g.DrawRectangle(Look.Brush(this, color), null, new RoundedRect(new(x - Mark / 2, 0, Mark, Bounds.Height), 2));
        }
    }
}

/// <summary>The balance of the days shown, drawn as a hill.</summary>
internal sealed class Hill(IReadOnlyList<(DateOnly Date, int Balance)> days) : Control
{
    public override void Render(DrawingContext g)
    {
        var size = Bounds.Size;
        g.FillRectangle(new ImmutableLinearGradientBrush([new(.34, Color.Parse("#15608F")), new(1, Color.Parse("#8ED0EE"))], 1, null, null, GradientSpreadMethod.Pad, new(0, 0, RelativeUnit.Relative), new(1, 0, RelativeUnit.Relative)), new(size));
        if (days.Count == 0)
            return;
        double low = Math.Min(0, days.Min(d => d.Balance)), high = Math.Max(60, days.Max(d => d.Balance));
        double left = size.Width * .43, right = size.Width - 40, bottom = size.Height - 38;
        Point At(int i) => new(days.Count == 1 ? right : left + i * (right - left) / (days.Count - 1), bottom - (days[i].Balance - low) / (high - low) * (bottom - 34));
        var (first, last) = (At(0), At(days.Count - 1));
        StreamGeometry hill = new(), line = new();
        using (var h = hill.Open())
        {
            h.BeginFigure(new(size.Width * .3, size.Height), true);
            h.QuadraticBezierTo(new(size.Width * .37, size.Height - 10), first);
            for (var i = 1; i < days.Count; i++)
                h.LineTo(At(i));
            h.LineTo(new(size.Width, last.Y));
            h.LineTo(new(size.Width, size.Height));
            h.EndFigure(true);
        }
        g.DrawGeometry(Look.Paint("#1C4D68"), null, hill);
        if (days.Count > 1)
        {
            using (var l = line.Open())
            {
                l.BeginFigure(first, false);
                for (var i = 1; i < days.Count; i++)
                    l.LineTo(At(i));
                l.EndFigure(false);
            }
            g.DrawGeometry(null, new Pen(Look.White, 3, lineJoin: PenLineJoin.Round), line);
        }
        g.DrawEllipse(Look.Paint("#FFD23F"), null, last, 12, 12);
        Text(days[0].Date, false);
        if (days.Count > 1)
            Text(days[^1].Date, true);

        void Text(DateOnly date, bool end)
        {
            var text = new FormattedText(date.In("ddd d MMM"), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Look.Text, FontStyle.Normal, FontWeight.Medium), 14, Look.White);
            g.DrawText(text, new(end || days.Count == 1 ? right - text.Width : left, size.Height - 26));
        }
    }
}

/// <summary>Used, planned and available vacation days in one bar.</summary>
internal static class VacationBar
{
    public static Border Of(VacationDays v)
    {
        var parts = new Grid { ColumnSpacing = 2 };
        foreach (var (days, brush) in new[] { (v.Used, Look.Used), (v.Planned, Look.Sun), (Math.Max(0, v.Available), Look.Available) }.Where(p => p.Item1 > 0))
        {
            parts.ColumnDefinitions.Add(new((double)days, GridUnitType.Star));
            var part = new Border { Background = brush };
            Grid.SetColumn(part, parts.ColumnDefinitions.Count - 1);
            parts.Children.Add(part);
        }
        return new() { Height = 9, CornerRadius = new(5), ClipToBounds = true, Child = parts };
    }
}
