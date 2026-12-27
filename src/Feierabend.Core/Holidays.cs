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
/// The holidays of Austria, by the names everyone there uses, whatever the language of the app is. They are fixed by law (Arbeitsruhegesetz, § 7), so they are written down here and those
/// around Easter are calculated. Nothing is asked for online.
/// </summary>
public static class Holidays
{
    public static IReadOnlyList<Holiday> All { get; } =
    [
        On("new-year", "Neujahr", 1, 1),
        On("epiphany", "Heilige Drei Könige", 1, 6),
        AfterEaster("easter-monday", "Ostermontag", 1),
        On("labour-day", "Staatsfeiertag", 5, 1),
        AfterEaster("ascension", "Christi Himmelfahrt", 39),
        AfterEaster("whit-monday", "Pfingstmontag", 50),
        AfterEaster("corpus-christi", "Fronleichnam", 60),
        On("assumption", "Mariä Himmelfahrt", 8, 15),
        On("national-day", "Nationalfeiertag", 10, 26),
        On("all-saints", "Allerheiligen", 11, 1),
        On("immaculate-conception", "Mariä Empfängnis", 12, 8),
        On("christmas", "Christtag", 12, 25),
        On("st-stephen", "Stefanitag", 12, 26),
        // Not free by law, only at some employers
        On("st-joseph", "Josefitag", 3, 19, HolidayKind.State),
        On("st-florian", "Florianitag", 5, 4, HolidayKind.State),
        On("st-rupert", "Rupertitag", 9, 24, HolidayKind.State),
        On("plebiscite", "Tag der Volksabstimmung", 10, 10, HolidayKind.State),
        On("st-martin", "Martinitag", 11, 11, HolidayKind.State),
        On("st-leopold", "Leopolditag", 11, 15, HolidayKind.State),
        AfterEaster("good-friday", "Karfreitag", -2, HolidayKind.Often),
        On("christmas-eve", "Heiliger Abend", 12, 24, HolidayKind.Often, true),
        On("new-years-eve", "Silvester", 12, 31, HolidayKind.Often, true),
    ];

    public static IReadOnlyList<State> States { get; } =
    [
        new("burgenland", "Burgenland", ["st-martin"]),
        new("carinthia", "Kärnten", ["st-joseph", "plebiscite"]),
        new("lower-austria", "Niederösterreich", ["st-leopold"]),
        new("upper-austria", "Oberösterreich", ["st-florian"]),
        new("salzburg", "Salzburg", ["st-rupert"]),
        new("styria", "Steiermark", ["st-joseph"]),
        new("tyrol", "Tirol", ["st-joseph"]),
        new("vorarlberg", "Vorarlberg", ["st-joseph"]),
        new("vienna", "Wien", ["st-leopold"]),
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
