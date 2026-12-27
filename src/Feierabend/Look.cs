using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;

namespace Feierabend;

/// <summary>Colours, fonts and the few controls everything is built from. Follows the light or dark mode of Windows.</summary>
internal static class Look
{
    public static readonly FontFamily Text = new("avares://Feierabend/Assets/Fonts#Figtree");
    public static readonly FontFamily Display = new("avares://Feierabend/Assets/Fonts#Sora");

    /// <summary>Project colours. White text is readable on all of them.</summary>
    public static readonly string[] Palette = ["#C2452A", "#2F6F9F", "#7A4FA3", "#2E7D55", "#A8571A", "#B03A6B", "#3F5BB5", "#1F7A7A", "#7D6420", "#5B6470"];

    private static readonly Dictionary<string, (string Light, string Dark)> Colors = new()
    {
        ["Bg"] = ("#FFFFFF", "#1F1722"),
        ["Side"] = ("#F5EFF3", "#2A2030"),
        ["Soft"] = ("#FDEBE6", "#46272B"),
        ["Ink"] = ("#2B1A2E", "#F5EAF2"),
        ["Dim"] = ("#6A576B", "#BBA8B9"),
        ["Line"] = ("#E3D8E0", "#43344B"),
        ["Hot"] = ("#C93F20", "#FF8A6B"),
        ["Filled"] = ("#D8C9D4", "#584560"),
        ["White"] = ("#FFFFFF", "#FFFFFF"),
    };

    public static readonly IBrush Go = Paint("#C93F20");
    public static readonly IBrush Sun = Paint("#F59E0B");
    public static readonly IBrush White = Paint("#FFFFFF");

    public static IBrush Paint(string color) => new ImmutableSolidColorBrush(Color.Parse(color));

    public static void Apply(Application app)
    {
        ResourceDictionary light = [], dark = [];
        foreach (var (name, (l, d)) in Colors)
            (light[name], dark[name]) = (Paint(l), Paint(d));
        // The Fluent theme's own controls in the same colours
        foreach (var (key, name) in new[]
        {
            ("ButtonBackground", "Bg"), ("ButtonBackgroundPointerOver", "Soft"), ("ButtonBackgroundPressed", "Line"), ("ButtonBackgroundDisabled", "Bg"),
            ("ButtonBorderBrush", "Line"), ("ButtonBorderBrushPointerOver", "Line"), ("ButtonBorderBrushPressed", "Line"), ("ButtonBorderBrushDisabled", "Line"),
            ("ButtonForeground", "Ink"), ("ButtonForegroundPointerOver", "Ink"), ("ButtonForegroundPressed", "Ink"),
            ("ToggleButtonBackground", "Bg"), ("ToggleButtonBackgroundPointerOver", "Soft"), ("ToggleButtonBackgroundPressed", "Line"),
            ("ToggleButtonBackgroundChecked", "Soft"), ("ToggleButtonBackgroundCheckedPointerOver", "Soft"), ("ToggleButtonBackgroundCheckedPressed", "Line"),
            ("ToggleButtonBorderBrush", "Line"), ("ToggleButtonBorderBrushPointerOver", "Line"), ("ToggleButtonBorderBrushChecked", "Hot"), ("ToggleButtonBorderBrushCheckedPointerOver", "Hot"),
            ("TextControlBackground", "Bg"), ("TextControlBackgroundPointerOver", "Bg"), ("TextControlBackgroundFocused", "Bg"),
            ("TextControlBorderBrush", "Dim"), ("TextControlForeground", "Ink"), ("TextControlForegroundPointerOver", "Ink"), ("TextControlForegroundFocused", "Ink"),
            ("TextControlPlaceholderForeground", "Dim"), ("TextControlPlaceholderForegroundPointerOver", "Dim"), ("TextControlPlaceholderForegroundFocused", "Dim"),
            ("FlyoutPresenterBackground", "Bg"), ("FlyoutBorderThemeBrush", "Line"),
        })
            (light[key], dark[key]) = (light[name], dark[name]);
        app.Resources.ThemeDictionaries[ThemeVariant.Light] = light;
        app.Resources.ThemeDictionaries[ThemeVariant.Dark] = dark;
        app.Resources["SystemAccentColor"] = Color.Parse("#C93F20");
        app.Resources["ContentControlThemeFontFamily"] = Text; // popups are not inside a window
        app.Resources["ControlCornerRadius"] = new CornerRadius(8);
        app.Resources["OverlayCornerRadius"] = new CornerRadius(12);

        app.Styles.Add(new Style(x => x.Is<Window>()) { Setters = { new Setter(Window.FontFamilyProperty, Text), new Setter(Window.FontSizeProperty, 15d) } });
        app.Styles.Add(new Style(x => x.OfType<TextBox>()) { Setters = { new Setter(Layoutable.MinHeightProperty, 38d), new Setter(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center) } });
        app.Styles.Add(new Style(x => x.OfType<Button>()) { Setters = { new Setter(Layoutable.MinHeightProperty, 38d), new Setter(Avalonia.Controls.Button.FontWeightProperty, FontWeight.SemiBold), new Setter(Avalonia.Controls.Button.PaddingProperty, new Thickness(14, 6)), new Setter(Avalonia.Controls.Button.BorderThicknessProperty, new Thickness(1)) } });
    }

    public static IBrush Brush(Visual on, string name) =>
        Application.Current!.TryGetResource(name, (on as StyledElement)?.ActualThemeVariant, out var b) && b is IBrush brush ? brush : Brushes.Magenta;

    /// <summary>Binds a brush property to one of the colours above.</summary>
    public static T Paint<T>(this T control, AvaloniaProperty property, string color) where T : Control
    {
        control[!property] = new DynamicResourceExtension(color);
        return control;
    }

    public static TextBlock Label(string text, double size = 15, FontWeight weight = FontWeight.Normal, string color = "Ink") =>
        new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Paint(TextBlock.ForegroundProperty, color);

    public static TextBlock Heading(string text, double size, string color = "Ink") => new TextBlock
    {
        Text = text, FontSize = size, FontFamily = Display, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap,
    }.Paint(TextBlock.ForegroundProperty, color);

    public static Button Button(string name, object content, Action click, bool main = false)
    {
        var button = new Button { Name = name, Content = content, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        if (main)
            Fill(button, Go, White);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A fixed colour, also while the mouse is over the button.</summary>
    public static void Fill(Button button, IBrush background, IBrush foreground)
    {
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            button.Resources["ButtonBackground" + state] = background;
            button.Resources["ButtonForeground" + state] = foreground;
        }
        button.Background = background;
        button.Foreground = foreground;
        button.BorderThickness = new(0);
    }

    /// <summary>A full-width row that can be clicked.</summary>
    public static Button Row(string name, Control content, Action click, bool selected = false)
    {
        var row = Button(name, content, click);
        row.HorizontalAlignment = row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        row.Padding = new(12, 6);
        row.MinHeight = 46;
        row.BorderThickness = new(0);
        row.FontWeight = selected ? FontWeight.Bold : FontWeight.Medium;
        if (selected)
            row.Paint(Avalonia.Controls.Button.BackgroundProperty, "Soft");
        else
            row.Background = Brushes.Transparent;
        return row;
    }

    public static Control Dot(string color) => new Border { Width = 13, Height = 13, CornerRadius = new(4), Background = Paint(color), VerticalAlignment = VerticalAlignment.Center };

    public static Avalonia.Controls.Shapes.Path Icon(string data, double size, IBrush fill) => new() { Data = Geometry.Parse(data), Width = size, Height = size, Fill = fill, Stretch = Stretch.Uniform };
    public const string PlayIcon = "M0,0 L10,6 L0,12 Z", StopIcon = "M0,0 H10 V10 H0 Z";

    /// <summary>What a screen reader says for a control without text.</summary>
    public static T Say<T>(this T control, string text) where T : Control
    {
        AutomationProperties.SetName(control, text);
        ToolTip.SetTip(control, text);
        return control;
    }

    /// <summary>Left part takes the space, the others keep their size.</summary>
    public static Grid Line(params Control[] parts)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        for (var i = 0; i < parts.Length; i++)
        {
            grid.ColumnDefinitions.Add(new(parts[i] is TextBlock && !grid.ColumnDefinitions.Any(c => c.Width.IsStar) ? GridLength.Star : GridLength.Auto));
            Grid.SetColumn(parts[i], i);
            grid.Children.Add(parts[i]);
        }
        return grid;
    }

    public static StackPanel Stack(double spacing, params IEnumerable<Control> children)
    {
        var stack = new StackPanel { Spacing = spacing };
        stack.Children.AddRange(children);
        return stack;
    }

    public static WrapPanel Side(params IEnumerable<Control> children)
    {
        var panel = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        panel.Children.AddRange(children);
        return panel;
    }
}
