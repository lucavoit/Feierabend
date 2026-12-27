namespace Feierabend.Core;

/// <summary>Austrian public holidays.</summary>
public static class Holidays
{
    public static string? Name(DateOnly date) => (date.Month, date.Day) switch
    {
        (1, 1) => "New Year",
        (1, 6) => "Epiphany",
        (5, 1) => "Labour Day",
        (8, 15) => "Assumption Day",
        (10, 26) => "National Day",
        (11, 1) => "All Saints' Day",
        (12, 8) => "Immaculate Conception",
        (12, 25) => "Christmas Day",
        (12, 26) => "St Stephen's Day",
        _ => (date.DayNumber - Easter(date.Year).DayNumber) switch
        {
            1 => "Easter Monday",
            39 => "Ascension Day",
            50 => "Whit Monday",
            60 => "Corpus Christi",
            _ => null,
        },
    };

    /// <summary>Easter Sunday in the Gregorian calendar (Meeus/Jones/Butcher).</summary>
    public static DateOnly Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451, n = h + l - 7 * m + 114;
        return new(year, n / 31, n % 31 + 1);
    }
}
