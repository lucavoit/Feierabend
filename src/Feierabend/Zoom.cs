using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Feierabend;

/// <summary>How closely a calendar is looked at. A page keeps its own while the app runs, also when it turns to another week.</summary>
internal sealed class Zoom
{
    /// <summary>So close that an entry of one minute has room for its name.</summary>
    public const double Closest = 16;
    /// <summary>From here on a single minute is big enough to be hit with the mouse.</summary>
    public const double Fine = 5;

    /// <summary>Pixels per minute, or 0 while the whole day fits.</summary>
    public double Scale { get; set; }
    /// <summary>The minute at the top.</summary>
    public double Top { get; set; }
}

/// <summary>Zoom out, zoom in, and back to the whole day once that isn't what you see.</summary>
internal sealed class ZoomButtons : Border
{
    private readonly Button _all, _out, _in;

    public ZoomButtons(Action all, Action closer, Action further)
    {
        _all = Flat("WholeDay", Look.Label(Core.Texts.T("Whole day", "Ganzer Tag"), 14), all);
        ToolTip.SetTip(_all, Core.Texts.T("Ctrl+0", "Strg+0"));
        _out = Flat("ZoomOut", Look.Line("M5,12h14", Brushes.Gray, 18), further);
        _in = Flat("ZoomIn", Look.Line("M5,12h14M12,5v14", Brushes.Gray, 18), closer);
        foreach (var (button, name, tip) in new[] { (_out, Core.Texts.T("Zoom out", "Verkleinern"), Core.Texts.T("Zoom out (Ctrl + mouse wheel)", "Verkleinern (Strg + Mausrad)")), (_in, Core.Texts.T("Zoom in", "Vergrößern"), Core.Texts.T("Zoom in (Ctrl + mouse wheel)", "Vergrößern (Strg + Mausrad)")) })
        {
            AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, tip);
            ((Avalonia.Controls.Shapes.Path)((Canvas)((Viewbox)button.Content!).Child!).Children[0]).Paint(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Ink");
        }
        (Name, CornerRadius, BorderThickness, ClipToBounds) = ("Zoom", new(10), new(1), true);
        (HorizontalAlignment, VerticalAlignment, Margin) = (HorizontalAlignment.Right, VerticalAlignment.Bottom, new(0, 0, 12, 18));
        this.Paint(BackgroundProperty, "Bg");
        this.Paint(BorderBrushProperty, "Line");
        Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _all, _out, _in } };

        static Button Flat(string name, Control content, Action click)
        {
            var button = Look.Button(name, content, click);
            (button.BorderThickness, button.CornerRadius, button.MinHeight, button.MinWidth, button.Padding) = (new(0), new(0), 34, 38, new(10, 4));
            button.Background = Brushes.Transparent;
            return button;
        }
    }

    public void Show(bool whole, bool closest)
    {
        (_all.IsVisible, _out.IsEnabled, _in.IsEnabled) = (!whole, !whole, !closest);
        (_out.Opacity, _in.Opacity) = (whole ? .35 : 1, closest ? .35 : 1);
    }
}
