using System.Globalization;
using System.Text.RegularExpressions;

namespace Feierabend.Core;

/// <summary>The language of the app. System is German on a German Windows, and English everywhere else.</summary>
public enum Language { System, English, German }

/// <summary>
/// Both languages are written next to each other where a text is used, so neither can be missing or out of date.
/// The names of holidays and states are not here, because they are German in both.
/// </summary>
public static partial class Texts
{
    private static readonly CultureInfo Austrian = MakeAustrian();
    private static readonly string[] EnglishDays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
    private static readonly string[] GermanDays = ["Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag", "Sonntag"];

    public static bool German { get; private set; }

    /// <summary>For numbers and dates that are shown. What is saved is always invariant.</summary>
    public static CultureInfo Culture => German ? Austrian : CultureInfo.InvariantCulture;

    /// <summary>The days of the week from Monday on.</summary>
    public static IReadOnlyList<string> Days => German ? GermanDays : EnglishDays;
    /// <summary>Mon or Mo</summary>
    public static string ShortDay(int day) => Days[day][..(German ? 2 : 3)];

    public static void Use(Language language) =>
        German = language == Language.German || (language == Language.System && CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "de");

    /// <summary>The text in the language of the app.</summary>
    public static string T(string english, string german) => German ? german : english;

    /// <summary>A date in the language of the app. In German, the day gets its full stop: "14 Jan" → "14. Jän".</summary>
    public static string In(this DateOnly date, string format) => date.ToString(German ? LoneDay().Replace(format, "d.") : format, Culture);

    [GeneratedRegex("(?<!d)d(?!d)")] private static partial Regex LoneDay();

    /// <summary>Written down here, so it is the same on every computer and says Jänner.</summary>
    private static CultureInfo MakeAustrian()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        var format = culture.DateTimeFormat;
        format.DayNames = ["Sonntag", "Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag"];
        format.AbbreviatedDayNames = ["So", "Mo", "Di", "Mi", "Do", "Fr", "Sa"];
        format.MonthNames = format.MonthGenitiveNames = ["Jänner", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember", ""];
        format.AbbreviatedMonthNames = format.AbbreviatedMonthGenitiveNames = ["Jän", "Feb", "Mär", "Apr", "Mai", "Jun", "Jul", "Aug", "Sep", "Okt", "Nov", "Dez", ""];
        culture.NumberFormat.NumberDecimalSeparator = ",";
        return CultureInfo.ReadOnly(culture);
    }
}
