using System.Globalization;

namespace Feierabend.Core;

/// <summary>Times of day and durations are whole minutes. This turns them into text and back.</summary>
public static class TimeText
{
    /// <summary>495 → "08:15"</summary>
    public static string Clock(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    /// <summary>495 → "8:15"</summary>
    public static string Duration(int minutes) => $"{Math.Abs(minutes) / 60}:{Math.Abs(minutes) % 60:00}";

    /// <summary>495 → "8 h 15 min", for sentences</summary>
    public static string Long(int minutes) => (Math.Abs(minutes) / 60, Math.Abs(minutes) % 60) switch
    {
        (0, var m) => $"{m} min",
        (var h, 0) => $"{h} h",
        var (h, m) => $"{h} h {m} min",
    };

    /// <summary>15 → "+0:15", -15 → "−0:15"</summary>
    public static string Signed(int minutes) => (minutes < 0 ? "−" : "+") + Duration(minutes);

    /// <summary>Reads what people type: "8", "815", "8:15", "8.15". Null when it isn't a time of day.</summary>
    public static int? Parse(string? text)
    {
        text = text?.Trim() ?? "";
        var parts = text.Split(':', '.', ',');
        if (parts.Length > 2 || parts.Any(p => p.Length == 0 || !p.All(char.IsAsciiDigit)) || text.Length > 5)
            return null;
        string hour, minute;
        if (parts.Length == 2)
            (hour, minute) = (parts[0], parts[1]);
        else if (text.Length <= 2)
            (hour, minute) = (text, "0");
        else
            (hour, minute) = (text[..^2], text[^2..]);
        if (hour.Length > 2 || minute.Length > 2)
            return null;
        var (h, m) = (int.Parse(hour, CultureInfo.InvariantCulture), int.Parse(minute, CultureInfo.InvariantCulture));
        return m < 60 && h * 60 + m <= Day.Length ? h * 60 + m : null;
    }

    /// <summary>Reads a balance: like hours, but with a minus or plus and without a limit of 24 hours.</summary>
    public static int? ParseBalance(string? text)
    {
        text = text?.Trim().Replace('−', '-').Replace(',', '.') ?? "";
        var sign = text.StartsWith('-') ? -1 : 1;
        text = text.TrimStart('-', '+').Trim();
        if (text.Split(':') is [var h, var m])
            return int.TryParse(h, NumberStyles.None, CultureInfo.InvariantCulture, out var hour) && int.TryParse(m, NumberStyles.None, CultureInfo.InvariantCulture, out var minute) && minute < 60 && hour < 10_000 ? sign * (hour * 60 + minute) : null;
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var hours) && hours < 10_000 ? sign * (int)Math.Round(hours * 60) : null;
    }

    /// <summary>Reads a number of hours: "7.7" and "7,7" are decimal, "7:42" is hours and minutes. Null above 24 hours.</summary>
    public static int? ParseHours(string? text)
    {
        text = text?.Trim().Replace(',', '.') ?? "";
        if (text.Contains(':'))
            return Parse(text);
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var hours) && hours <= 24 ? (int)Math.Round(hours * 60) : null;
    }
}
