using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Feierabend.Core;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>How a project is shown: its colour, and its icon or picture when it has one.</summary>
internal static class ProjectLook
{
    /// <summary>Enough for the largest place on a sharp screen, and small in the data file.</summary>
    private const int PictureSize = 128;
    private static readonly Dictionary<string, Bitmap?> Pictures = [];
    private static readonly IBrush Dark = Look.Paint("#12242E");

    private static readonly string[] Common =
    [
        "briefcase", "code", "terminal", "bug", "git-branch", "database", "server", "globe", "shopping-cart", "users", "phone", "mail", "message-circle", "calendar", "file-text", "folder",
        "pen-tool", "palette", "camera", "video", "megaphone", "chart-line", "graduation-cap", "wrench", "settings", "house", "star", "coffee", "rocket", "shield", "truck", "leaf",
    ];

    private static readonly string[] Brands = ["github", "gitlab", "figma", "jira", "docker", "notion", "toggl", "wordpress", "shopify", "react", "dotnet", "sap", "googlechrome", "youtube", "discord", "spotify"];

    /// <summary>White or dark, whatever can be read on a colour. The colours of the app all take white.</summary>
    public static IBrush On(string color) => 1.05 / (Luminance(Color.Parse(color)) + .05) >= 3.4 ? Look.White : Dark;

    private static double Luminance(Color c)
    {
        static double Part(byte v) => v / 255.0 is var x && x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        return .2126 * Part(c.R) + .7152 * Part(c.G) + .0722 * Part(c.B);
    }

    /// <summary>General is gray, unless it got a colour.</summary>
    public static bool Colored(Project p) => p.Id != Project.General || !string.Equals(p.Color, "#62747C", StringComparison.OrdinalIgnoreCase);

    /// <summary>A rounded square in the project's colour with the icon on it. Without an icon it is the small square alone.</summary>
    public static Control Mark(Tracker tracker, Project p, double size = 24)
    {
        var box = new Border { Width = size, Height = size, CornerRadius = new(size * .3), VerticalAlignment = VerticalAlignment.Center };
        if (Picture(tracker, p.Icon) is { } picture)
        {
            (box.Background, box.BorderBrush, box.BorderThickness, box.Padding) = (Look.White, Look.Paint(p.Color), new(size * .08), new(size * .04));
            box.Child = new Border { CornerRadius = new(size * .2), ClipToBounds = true, Child = new Image { Source = picture, Stretch = Stretch.Uniform } };
        }
        else if (KitIcons.Find(p.Icon) is { } icon)
        {
            box.Background = Look.Paint(p.Color);
            var art = IconArt.Draw(icon, size * .62, On(p.Color));
            (art.HorizontalAlignment, art.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
            box.Child = art;
        }
        else
        {
            var dot = Look.Dot(p.Color);
            dot.HorizontalAlignment = HorizontalAlignment.Center;
            box.Child = dot;
        }
        return box;
    }

    /// <summary>The icon on an area that already has the project's colour. False when there is none.</summary>
    public static bool Draw(DrawingContext g, Tracker tracker, Project p, Rect at, IBrush ink)
    {
        if (Picture(tracker, p.Icon) is { } picture)
        {
            var scale = Math.Min(at.Width / picture.Size.Width, at.Height / picture.Size.Height);
            var size = picture.Size * scale;
            g.DrawRectangle(Look.White, null, new RoundedRect(at.Inflate(1), 4));
            g.DrawImage(picture, new Rect(at.X + (at.Width - size.Width) / 2, at.Y + (at.Height - size.Height) / 2, size.Width, size.Height));
            return true;
        }
        if (KitIcons.Find(p.Icon) is not { } icon)
            return false;
        using var _ = g.PushTransform(Matrix.CreateScale(at.Width / 24, at.Height / 24) * Matrix.CreateTranslation(at.X, at.Y));
        g.DrawGeometry(icon.IsBrand ? ink : null, icon.IsBrand ? null : new Pen(ink, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse(icon.PathData));
        return true;
    }

    private static Bitmap? Picture(Tracker tracker, string icon)
    {
        if (!icon.StartsWith(Project.PicturePrefix, StringComparison.Ordinal))
            return null;
        if (!Pictures.TryGetValue(icon, out var picture) && tracker.Picture(icon) is { } png)
            Pictures[icon] = picture = new(new MemoryStream(png));
        return picture;
    }

    /// <summary>Makes a file small and keeps it. Null when it isn't a picture.</summary>
    public static string? Keep(Tracker tracker, string file)
    {
        try
        {
            using var whole = new Bitmap(file);
            var scale = (double)PictureSize / Math.Max(whole.PixelSize.Width, whole.PixelSize.Height);
            using var small = scale < 1 ? whole.CreateScaledBitmap(new(Math.Max(1, (int)(whole.PixelSize.Width * scale)), Math.Max(1, (int)(whole.PixelSize.Height * scale))), BitmapInterpolationMode.HighQuality) : null;
            var png = new MemoryStream();
            (small ?? whole).Save(png, PngBitmapEncoderOptions.Default);
            return tracker.AddPicture(png.ToArray());
        }
        catch (Exception)
        {
            return null; // each decoder has its own exceptions
        }
    }

    /// <summary>The colours of the app, and a last one for any other.</summary>
    public static StackPanel Colors(string color, Action<string> pick, double size = 32)
    {
        var swatches = new WrapPanel { ItemSpacing = 5, LineSpacing = 5 };
        var whole = Look.Stack(10, swatches);
        ColorPicker? picker = null;
        void Show()
        {
            swatches.Children.Clear();
            var known = Array.FindIndex(Look.Palette, c => string.Equals(c, color, StringComparison.OrdinalIgnoreCase));
            foreach (var (c, i) in Look.Palette.Select((c, i) => (c, i)))
                Add("Color_" + c[1..], Look.Paint(c), i == known, On(c), T("Colour ", "Farbe ") + (i + 1), () =>
                {
                    if (picker is not null)
                        whole.Children.Remove(picker);
                    picker = null;
                    Pick(c);
                });
            Add("ColorOwn", known < 0 ? Look.Paint(color) : Rainbow, known < 0, On(color), T("Your own colour", "Eigene Farbe"), () =>
            {
                if (picker is not null)
                {
                    whole.Children.Remove(picker);
                    picker = null;
                    return;
                }
                picker = new(color, T("Your own colour", "Eigene Farbe"), T) { Margin = new(0) };
                picker.Picked += c => Pick(c.ToUpperInvariant());
                whole.Children.Add(picker);
            });
        }
        void Pick(string c)
        {
            color = c;
            pick(c);
            Show();
        }
        void Add(string name, IBrush back, bool on, IBrush ink, string say, Action click)
        {
            var swatch = Look.Button(name, on ? "✓" : "", click).Say(on ? say + T(", chosen", ", gewählt") : say);
            (swatch.Width, swatch.Height, swatch.MinHeight, swatch.Padding) = (size, size, size, new(0));
            Look.Fill(swatch, back, ink);
            swatches.Children.Add(swatch);
        }
        Show();
        return whole;
    }

    private static readonly IBrush Rainbow = new ConicGradientBrush
    {
        GradientStops = { new(Color.Parse("#E33333"), 0), new(Color.Parse("#EECC33"), .2), new(Color.Parse("#33BB55"), .4), new(Color.Parse("#33BBDD"), .55), new(Color.Parse("#5544DD"), .72), new(Color.Parse("#DD33AA"), .88), new(Color.Parse("#E33333"), 1) },
    }.ToImmutable();

    /// <summary>The icon menu from Dockhand. It gives an icon, or a picture that is kept already.</summary>
    public static Control Icons(Tracker tracker, Action<string> pick)
    {
        var error = Look.Label(T("This file can't be read as a picture.", "Diese Datei lässt sich nicht als Bild lesen."), 14, color: "Hot");
        (error.Name, error.IsVisible) = ("PictureProblem", false);
        var menu = new IconMenu(new(T, i => i.BrandColor is { } c && Luminance(Color.Parse(c)) is > .06 and < .6 ? Look.Paint(c) : Look.Brush(error, "Ink"), Look.Brush(error, "Dim"), b => b.VerticalContentAlignment = VerticalAlignment.Center, () =>
        [
            (T("On your projects", "Bei deinen Projekten"), KitIcons.Named(tracker.Projects.Select(p => p.Icon).Distinct())),
            (T("Often used", "Oft verwendet"), KitIcons.Named(Common)),
            (T("Brands", "Marken"), KitIcons.Named(Brands.Select(b => KitIcons.BrandPrefix + b))),
        ], T("No icon", "Kein Symbol")));
        menu.Picked += picked =>
        {
            var icon = picked.Length == 0 || KitIcons.Contains(picked) ? picked : Keep(tracker, picked);
            error.IsVisible = icon is null;
            if (icon is not null)
                pick(icon);
        };
        menu.Begin();
        return Look.Stack(6, menu, error);
    }

    /// <summary>What is above the projects of a group in a list.</summary>
    public static TextBlock GroupLabel(string name)
    {
        var label = Look.Label(name, 14, color: "Dim");
        (label.Margin, label.TextWrapping, label.TextTrimming) = (new(12, 8, 12, 2), TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        return label;
    }
}
