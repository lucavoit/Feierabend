using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Feierabend.Core;

namespace Feierabend;

/// <summary>How a day off looks wherever days are shown: its own colour and icon, and a muted day. The same for every week and month.</summary>
internal static class DayStyle
{
    /// <summary>Line icons on a 24 × 24 grid.</summary>
    public const string VacationIcon = "M12 8a4 4 0 1 0 0 8a4 4 0 0 0 0-8Z M12 2v2 M12 20v2 M2 12h2 M20 12h2 M4.9 4.9l1.4 1.4 M17.7 17.7l1.4 1.4 M4.9 19.1l1.4-1.4 M17.7 6.3l1.4-1.4";
    public const string SickIcon = "M9 3h6v6h6v6h-6v6H9v-6H3V9h6Z";
    public const string TimeOffIcon = "M12 3a9 9 0 1 0 0 18a9 9 0 0 0 0-18Z M12 7v5l3 2";
    public const string HolidayIcon = "M5 21V4 M5 4h12l-2 4l2 4H5";

    /// <summary>The name of the colour, and its muted background with "Bg" added.</summary>
    public static string Color(AbsenceKind kind) => kind switch { AbsenceKind.Vacation => "Vacation", AbsenceKind.Sick => "Sick", _ => "TimeOff" };

    public static string Icon(AbsenceKind kind) => kind switch { AbsenceKind.Vacation => VacationIcon, AbsenceKind.Sick => SickIcon, _ => TimeOffIcon };

    /// <summary>The colour name and the icon of a day, or null for a day at work. Time off wins over a holiday.</summary>
    public static (string Color, string Icon)? Of(Tracker t, DateOnly date) =>
        t.AbsenceOn(date) is { } off ? (Color(off.Kind), Icon(off.Kind))
        : t.Goals.HolidayOn(date) is not null && !t.Goals.IsHalfHoliday(date) ? ("Holiday", HolidayIcon) : null;

    /// <summary>The icon in the colour of its kind, which follows light and dark mode.</summary>
    public static Control Mark(string icon, string color, double size = 16) => Mark(icon, size, p => p.Paint(Avalonia.Controls.Shapes.Shape.StrokeProperty, color));

    /// <summary>In a colour that is the same in light and dark.</summary>
    public static Control Mark(string icon, IBrush brush, double size) => Mark(icon, size, p => p.Stroke = brush);

    private static Viewbox Mark(string icon, double size, Action<Avalonia.Controls.Shapes.Path> paint)
    {
        var path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(icon), StrokeThickness = 2.2, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round };
        paint(path);
        return new() { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
    }
}
