namespace Feierabend.Core;

public enum HolidayKind { Public, State, Often }

/// <summary>A day that can be free every year. The id is what gets saved.</summary>
public sealed record Holiday(string Id, string Name, HolidayKind Kind, Func<int, DateOnly> In, bool CanBeHalf = false)
{
    /// <summary>The first time from this day on.</summary>
    public DateOnly Next(DateOnly from) => In(from.Year) is var d && d >= from ? d : In(from.Year + 1);
}

/// <summary>A federal state and the days of its patron saint or its history.</summary>
public sealed record State(string Id, string Name, IReadOnlyList<string> Days);

/// <summary>
/// The holidays of Austria. They are fixed by law (Arbeitsruhegesetz, § 7), so they are written down here and those
/// around Easter are calculated. Nothing is asked for online.
/// </summary>
public static class Holidays
{
    public static IReadOnlyList<Holiday> All { get; } =
    [
        On("new-year", "New Year", 1, 1),
        On("epiphany", "Epiphany", 1, 6),
        AfterEaster("easter-monday", "Easter Monday", 1),
        On("labour-day", "Labour Day", 5, 1),
        AfterEaster("ascension", "Ascension Day", 39),
        AfterEaster("whit-monday", "Whit Monday", 50),
        AfterEaster("corpus-christi", "Corpus Christi", 60),
        On("assumption", "Assumption Day", 8, 15),
        On("national-day", "National Day", 10, 26),
        On("all-saints", "All Saints' Day", 11, 1),
        On("immaculate-conception", "Immaculate Conception", 12, 8),
        On("christmas", "Christmas Day", 12, 25),
        On("st-stephen", "St Stephen's Day", 12, 26),
        // Not free by law, only at some employers
        On("st-joseph", "St Joseph's Day", 3, 19, HolidayKind.State),
        On("st-florian", "St Florian's Day", 5, 4, HolidayKind.State),
        On("st-rupert", "St Rupert's Day", 9, 24, HolidayKind.State),
        On("plebiscite", "Carinthian Plebiscite Day", 10, 10, HolidayKind.State),
        On("st-martin", "St Martin's Day", 11, 11, HolidayKind.State),
        On("st-leopold", "St Leopold's Day", 11, 15, HolidayKind.State),
        AfterEaster("good-friday", "Good Friday", -2, HolidayKind.Often),
        On("christmas-eve", "Christmas Eve", 12, 24, HolidayKind.Often, true),
        On("new-years-eve", "New Year's Eve", 12, 31, HolidayKind.Often, true),
    ];

    public static IReadOnlyList<State> States { get; } =
    [
        new("burgenland", "Burgenland", ["st-martin"]),
        new("carinthia", "Carinthia", ["st-joseph", "plebiscite"]),
        new("lower-austria", "Lower Austria", ["st-leopold"]),
        new("salzburg", "Salzburg", ["st-rupert"]),
        new("styria", "Styria", ["st-joseph"]),
        new("tyrol", "Tyrol", ["st-joseph"]),
        new("upper-austria", "Upper Austria", ["st-florian"]),
        new("vienna", "Vienna", ["st-leopold"]),
        new("vorarlberg", "Vorarlberg", ["st-joseph"]),
    ];

    /// <summary>The 13 days that are free for everyone.</summary>
    public static IReadOnlySet<string> ByLaw { get; } = All.Where(h => h.Kind == HolidayKind.Public).Select(h => h.Id).ToHashSet();

    private static Holiday On(string id, string name, int month, int day, HolidayKind kind = HolidayKind.Public, bool half = false) => new(id, name, kind, year => new(year, month, day), half);
    private static Holiday AfterEaster(string id, string name, int days, HolidayKind kind = HolidayKind.Public) => new(id, name, kind, year => Easter(year).AddDays(days));

    /// <summary>Easter Sunday in the Gregorian calendar (Meeus/Jones/Butcher).</summary>
    public static DateOnly Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451, n = h + l - 7 * m + 114;
        return new(year, n / 31, n % 31 + 1);
    }
}
