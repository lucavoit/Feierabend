using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Feierabend.Core;

namespace Feierabend;

/// <summary>Colours, fonts and the few controls everything is built from. Follows the light or dark mode of Windows.</summary>
internal static class Look
{
    public static readonly FontFamily Text = new("avares://Feierabend/Assets/Fonts#Figtree");

    /// <summary>Project colours. White text is readable on all of them.</summary>
    public static readonly string[] Palette = ["#D0432A", "#1B73BA", "#17805F", "#A8571A", "#B03A6B", "#1F7A7A", "#7D6420", "#3F5BB5", "#7A4FA3", "#5B6470"];

    private static readonly Dictionary<string, (string Light, string Dark)> Colors = new()
    {
        ["Bg"] = ("#FFFFFF", "#10212B"),
        ["Side"] = ("#F0F4F4", "#182E3A"),
        ["Soft"] = ("#FDEEE9", "#4A3029"),
        ["Ink"] = ("#12242E", "#EEF4F5"),
        ["Dim"] = ("#55676F", "#A5BAC2"),
        ["Line"] = ("#D9E2E3", "#2C4756"),
        ["Field"] = ("#84979F", "#6F8995"), // the edge of something to type in
        ["Hot"] = ("#C93F20", "#FF8A6B"),
        ["Good"] = ("#1F7A4D", "#6FD3A0"),
        ["Filled"] = ("#CDD8DA", "#405A66"),
        ["Plan"] = ("#FDF3E3", "#2B2F2A"),
        ["Clocked"] = ("#1B6F8A", "#3B9DB9"),
        ["Planned"] = ("#DCE9EE", "#1B3A47"),
        ["Off"] = ("#FCE8C3", "#4C3F20"),
        ["Nav"] = ("#0F4152", "#0B2C39"),
        ["NavOn"] = ("#1C1210", "#1C1210"),
        ["NavInk"] = ("#E4F0F3", "#E4F0F3"),
        ["HolidayDot"] = ("#F59E0B", "#F0AE3A"),
        ["OwnMark"] = ("#F59E0B", "#F5B13D"),
        ["Contract"] = ("#0F4152", "#8FC4D6"),
        ["Plus"] = ("#7FE0B0", "#7FE0B0"), // Good and Hot on the dark side and on pictures
        ["Minus"] = ("#FFA58C", "#FFA58C"),
        ["White"] = ("#FFFFFF", "#FFFFFF"),
        ["Night"] = ("#0C2B37", "#0C2B37"), // text on white, in dark mode too
        // Days off. The Bg colours are the muted day, for a card or a column.
        ["Vacation"] = ("#0E7C90", "#5CC8DC"), ["VacationBg"] = ("#DCEBEE", "#1B3A41"),
        ["Sick"] = ("#B23A6C", "#F08AB4"), ["SickBg"] = ("#F0DEE6", "#3D2531"),
        ["TimeOff"] = ("#5B4BB5", "#A99BFF"), ["TimeOffBg"] = ("#E4E0F2", "#2A2945"),
        ["Holiday"] = ("#9A6212", "#F0B84A"), ["HolidayBg"] = ("#EFE6D2", "#3A3426"),
    };

    public static readonly IBrush Go = Paint("#C93F20");
    public static readonly IBrush Sun = Paint("#F59E0B");
    public static readonly IBrush White = Paint("#FFFFFF");
    public static readonly IBrush Night = Paint("#0C2B37");
    /// <summary>A main button that must not look like a warning. Stands out on light and dark.</summary>
    public static readonly IBrush Petrol = Paint("#1F5F76"), PetrolOver = Paint("#2A7490");
    public static readonly IBrush Used = Paint("#8BA0A8"), Available = Paint("#35A57F");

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
            ("ToggleButtonForegroundChecked", "Hot"), ("ToggleButtonForegroundCheckedPointerOver", "Hot"), ("ToggleButtonForegroundCheckedPressed", "Hot"),
            ("ToggleButtonBorderBrush", "Line"), ("ToggleButtonBorderBrushPointerOver", "Line"), ("ToggleButtonBorderBrushChecked", "Hot"), ("ToggleButtonBorderBrushCheckedPointerOver", "Hot"),
            ("TextControlBackground", "Bg"), ("TextControlBackgroundPointerOver", "Bg"), ("TextControlBackgroundFocused", "Bg"), ("TextControlBackgroundDisabled", "Side"), ("TextControlBorderBrushDisabled", "Line"), ("TextControlForegroundDisabled", "Dim"),
            ("TextControlBorderBrush", "Field"), ("ComboBoxBorderBrush", "Field"), ("TextControlForeground", "Ink"), ("TextControlForegroundPointerOver", "Ink"), ("TextControlForegroundFocused", "Ink"),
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
        TitleBar.Style(app, White, Paint("#2CFFFFFF"), Paint("#1CFFFFFF"));

        app.Styles.Add(new Style(x => x.Is<Window>()) { Setters = { new Setter(Window.FontFamilyProperty, Text), new Setter(Window.FontSizeProperty, 15d) } });
        app.Styles.Add(new Style(x => x.OfType<TextBox>()) { Setters = { new Setter(Layoutable.MinHeightProperty, 38d), new Setter(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center) } });
        app.Styles.Add(new Style(x => x.OfType<CheckBox>()) { Setters = { new Setter(CheckBox.CornerRadiusProperty, new CornerRadius(5)) } });
        app.Styles.Add(new Style(x => x.OfType<Button>()) { Setters = { new Setter(Layoutable.MinHeightProperty, 38d), new Setter(Avalonia.Controls.Button.PaddingProperty, new Thickness(14, 6)), new Setter(Avalonia.Controls.Button.BorderThicknessProperty, new Thickness(1)) } });
    }

    public static IBrush Brush(Visual on, string name) =>
        Application.Current!.TryGetResource(name, (on as StyledElement)?.ActualThemeVariant, out var b) && b is IBrush brush ? brush : Brushes.Magenta;

    /// <summary>White or dark for text on this colour, whichever is easier to read.</summary>
    public static IBrush On(IBrush color) => color is ISolidColorBrush { Color: var c } && Contrast(c, Avalonia.Media.Colors.White) < Contrast(c, Color.Parse("#0C2B37")) ? Night : White;

    /// <summary>Contrast of two colours as in WCAG, from 1 to 21.</summary>
    internal static double Contrast(Color a, Color b)
    {
        static double Channel(byte v) => v / 255.0 is var x && x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        static double Light(Color c) => .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
        var (x, y) = (Light(a), Light(b));
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    /// <summary>Binds a brush property to one of the colours above.</summary>
    public static T Paint<T>(this T control, AvaloniaProperty property, string color) where T : Control
    {
        control[!property] = new DynamicResourceExtension(color);
        return control;
    }

    public static TextBlock Label(string text, double size = 15, FontWeight weight = FontWeight.Normal, string color = "Ink") =>
        new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Paint(TextBlock.ForegroundProperty, color);

    /// <summary>The colour of a balance: green in the plus, red in the minus.</summary>
    public static string Sign(int balance, bool onDark = false) => balance == 0 ? onDark ? "White" : "Ink" : balance > 0 ? onDark ? "Plus" : "Good" : onDark ? "Minus" : "Hot";

    public static TextBlock Heading(string text, double size, string color = "Ink") => new TextBlock
    {
        Text = text, FontSize = size, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap,
    }.Paint(TextBlock.ForegroundProperty, color);

    /// <summary>A date to pick or type. German has its own format, English takes the one of the PC.</summary>
    public static CalendarDatePicker DateField(string name, DateOnly date)
    {
        var field = new CalendarDatePicker { Name = name, MinWidth = 150, HorizontalAlignment = HorizontalAlignment.Left };
        if (Texts.German)
        {
            field.CustomDateFormatString = "d.M.yyyy";
            field.SelectedDateFormat = CalendarDatePickerFormat.Custom;
            field.PlaceholderText = "TT.MM.JJJJ";
        }
        field.SelectedDate = date.ToDateTime(TimeOnly.MinValue);
        return field;
    }

    public static Button Button(string name, object content, Action click, bool main = false)
    {
        var button = new Button { Name = name, Content = content, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        if (main)
            Fill(button, Go, White);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Goes one week or month back or on.</summary>
    public static Button Arrow(string name, string text, Action click)
    {
        var button = Button(name, text, click);
        (button.BorderThickness, button.Background, button.FontSize, button.Width, button.Padding) = (new(0), Brushes.Transparent, 20, 38, new(0, 0, 0, 3));
        return button;
    }

    /// <summary>A few choices next to each other, one of them chosen.</summary>
    public static Border Choice(params (string Name, string Text, bool On, Action Click)[] choices)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (name, text, on, click) in choices)
        {
            var button = Button(name, text, click).Say(on ? text + Texts.T(", chosen", ", gewählt") : text);
            (button.MinHeight, button.Padding, button.CornerRadius, button.BorderThickness) = (32, new(11, 3), new(8), new(0));
            if (on)
                button.Paint(Avalonia.Controls.Button.BackgroundProperty, "Bg");
            else
                button.Background = Brushes.Transparent;
            row.Children.Add(button);
        }
        return new Border { Padding = new(3), CornerRadius = new(11), Child = row, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }.Paint(Border.BackgroundProperty, "Side");
    }

    /// <summary>The first line of the calendar page. In a small window, the action wraps with the bar and the views keep their place.</summary>
    public static Grid Header(Panel bar, Control action, Control views)
    {
        Grid.SetColumn(action, 1);
        Grid.SetColumn(views, 2);
        (action.VerticalAlignment, views.VerticalAlignment) = (VerticalAlignment.Top, VerticalAlignment.Top);
        var header = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 8, Children = { bar, action, views } };
        header.SizeChanged += (_, e) =>
        {
            var width = 16.0;
            foreach (var part in bar.Children.Append(action).Append(views).Distinct())
            {
                part.Measure(Size.Infinity);
                width += part.DesiredSize.Width + 8;
            }
            Panel now = action.Parent == bar ? bar : header, then = width <= e.NewSize.Width ? header : bar;
            if (now == then)
                return;
            now.Children.Remove(action);
            then.Children.Add(action);
        };
        return header;
    }

    /// <summary>A button that is only its text until the mouse is over it.</summary>
    public static Button Quiet(string name, string text, Action click, string color = "Clocked")
    {
        var button = Button(name, Label(text, color: color), click);
        button.BorderThickness = new(0);
        button.Background = Brushes.Transparent;
        button.Padding = new(8, 4);
        return button;
    }

    /// <summary>A fixed colour, also while the mouse is over the button.</summary>
    public static void Fill(Button button, IBrush background, IBrush? foreground)
    {
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            button.Resources["ButtonBackground" + state] = background;
            if (foreground is not null)
                button.Resources["ButtonForeground" + state] = foreground;
        }
        button.Background = background;
        if (foreground is not null)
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
        if (selected)
            row.Paint(Avalonia.Controls.Button.BackgroundProperty, "Soft");
        else
            row.Background = Brushes.Transparent;
        return row;
    }

    /// <summary>A light shade of a project's colour, for large areas.</summary>
    public static IBrush Tint(string color, double strength) => new ImmutableSolidColorBrush(Color.Parse(color), strength);

    public static Control Dot(string color) => new Border { Width = 10, Height = 10, CornerRadius = new(3), Background = Paint(color), VerticalAlignment = VerticalAlignment.Center };

    public static Avalonia.Controls.Shapes.Path Icon(string data, double size, IBrush? fill) => new() { Data = Geometry.Parse(data), Width = size, Height = size, Fill = fill, Stretch = Stretch.Uniform };
    public const string PlayIcon = "M0,0 L10,6 L0,12 Z", StopIcon = "M0,0 H10 V10 H0 Z";

    /// <summary>A line icon on a 24 × 24 grid.</summary>
    public static Viewbox Line(string data, IBrush stroke, double size = 22) => new()
    {
        Width = size, Height = size,
        Child = new Canvas { Width = 24, Height = 24, Children = { new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data), Stroke = stroke, StrokeThickness = 2, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round } } },
    };

    /// <summary>One of several choices, shown as a card.</summary>
    public static Button Card(string name, Control content, Action click, bool selected)
    {
        var card = Button(name, content, click);
        (card.HorizontalAlignment, card.HorizontalContentAlignment, card.VerticalAlignment, card.VerticalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch, VerticalAlignment.Stretch, VerticalAlignment.Top);
        (card.Padding, card.CornerRadius) = (new(12), new(12));
        if (selected)
        {
            card.BorderThickness = new(2);
            card.Paint(Avalonia.Controls.Button.BackgroundProperty, "Soft").Paint(Avalonia.Controls.Button.BorderBrushProperty, "Hot");
        }
        return card;
    }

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

    public static T With<T>(this T panel, IEnumerable<Control> children) where T : Panel
    {
        panel.Children.AddRange(children);
        return panel;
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
