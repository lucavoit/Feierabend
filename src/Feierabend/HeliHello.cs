using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Feierabend;

/// <summary>
/// Helpmut at the first start. On the welcome he waves at full size. On the summary he turns into pixels and hops to the
/// place on the meadow where he lives from then on.
/// </summary>
internal sealed class HeliHello : Control
{
    private const int WalksIn = 1800;
    private readonly bool _changes, _known;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };

    /// <param name="changes">He turns into pixels.</param>
    /// <param name="known">Dockhand introduced him already, so he comes small.</param>
    public HeliHello(bool changes, bool known)
    {
        (_changes, _known, IsHitTestVisible) = (changes, known, false);
        _timer.Tick += (_, _) => InvalidateVisual();
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    /// <summary>For tests: a fixed moment in ms.</summary>
    internal long? Moment { get; set; }

    public void Again()
    {
        _watch.Restart();
        InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        var now = Moment ?? _watch.ElapsedMilliseconds;
        var (width, height) = (Bounds.Width, Bounds.Height);
        if (!_changes)
        {
            if (_known) // he comes in from the right, small already
            {
                var walks = now < WalksIn;
                OtterArt.Stand(g, walks ? now / 130 % 2 == 0 ? "walk0" : "walk1" : Moves.Idle(now), width / 2 + (walks ? 300 * (1 - now / (double)WalksIn) : 0), height - 14, 3, left: walks);
                return;
            }
            var size = height / 62;
            OtterArt.DrawFull(g, now, new((width - 56 * size) / 2, height - 58 * size, size));
            return;
        }
        var ground = height - 16;
        var to = new OtterSpot(Math.Max(width * .56, 560), ground - 112, 2);
        if (_known && now < WalksIn)
            OtterArt.Stand(g, now / 130 % 2 == 0 ? "walk0" : "walk1", to.X + 50 + (width - to.X) * (1 - now / (double)WalksIn), ground, 2, left: true);
        else if (!_known && now < OtterArt.Arrived)
            OtterArt.DrawChange(g, now, new(to.X - 190, ground - 168, 3), to);
        else
            OtterArt.Stand(g, Moves.Idle(now), to.X + 50, ground, 2);
    }

    /// <summary>The others of his tribe, small and pale behind him.</summary>
    public static StackPanel Tribe() => new()
    {
        Orientation = Orientation.Horizontal, Spacing = -14, IsHitTestVisible = false, Opacity = .5,
        Children = { One("grey", 92, 4), One("frido", 100, 8), One("dark", 96, 5), One("sand", 90, 0) },
    };

    private static Image One(string name, double width, double up) => new() { Source = OtterArt.Picture("tribe-" + name), Width = width, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, up) };

    /// <summary>What he says on a page, with a tip that points left to him.</summary>
    public static Panel Bubble(string text)
    {
        var words = Look.Label(text, 15);
        words.Name = "HeliText";
        return new()
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Border { CornerRadius = new(14), Padding = new(16, 12), Margin = new(12, 0, 0, 0), MaxWidth = 290, BorderThickness = new(1), Child = words }.Paint(Border.BackgroundProperty, "Bg").Paint(Border.BorderBrushProperty, "Line"),
                new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M13,0L0,14L13,19"), StrokeThickness = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }
                    .Paint(Avalonia.Controls.Shapes.Shape.FillProperty, "Bg").Paint(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Line"),
            },
        };
    }

    /// <summary>What he says, with a tip that points down to him or right.</summary>
    public static Panel Says(string? title, string text, bool down)
    {
        var words = Look.Stack(3, Look.Label(text, 15, FontWeight.Normal, "Ink"));
        if (title is not null)
            words.Children.Insert(0, Look.Label(title, 19, FontWeight.SemiBold));
        foreach (var line in words.Children.OfType<TextBlock>())
            line.Foreground = Look.Night; // on white in dark mode too
        var tip = new Avalonia.Controls.Shapes.Path
        {
            Fill = Look.White, Data = Geometry.Parse(down ? "M0,0H22L4,18Z" : "M0,0V20L16,14Z"),
            HorizontalAlignment = down ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = down ? VerticalAlignment.Bottom : VerticalAlignment.Center,
            Margin = down ? new(44, 0, 0, 0) : default,
        };
        return new() { Children = { tip, new Border { Background = Look.White, CornerRadius = new(14), Padding = new(16, 12), Margin = down ? new(0, 0, 0, 17) : new(0, 0, 15, 0), Child = words } } };
    }
}
