using System.Globalization;
using static Feierabend.Core.Texts;

namespace Feierabend.Core;

public enum Theme { Windows, Light, Dark }

/// <summary>How days are shown and drawn. Times are minutes of the day.</summary>
public sealed record Preferences
{
    public static readonly int[] Steps = [5, 10, 15, 30];

    public Theme Theme { get; init; }
    public Language Language { get; init; }
    /// <summary>The small rewards, for example at the end of the day.</summary>
    public Liveliness Liveliness { get; init; } = Liveliness.Normal;
    /// <summary>The hours a calendar always shows. It shows more when there is work outside of them.</summary>
    public int ShowFrom { get; init; } = 6 * 60;
    public int ShowTo { get; init; } = 21 * 60;
    /// <summary>What drawing with the mouse snaps to.</summary>
    public int Step { get; init; } = 15;
    /// <summary>When a day begins that is filled in for you, and where a break goes that is added for you.</summary>
    public int UsualStart { get; init; } = 8 * 60;
    public int UsualBreak { get; init; } = 12 * 60;

    /// <summary>The usual time for the break, or the middle of the day when that isn't within work.</summary>
    public int BreakStart(int came, int left, int minutes) => came < UsualBreak && left >= UsualBreak + minutes ? UsualBreak : (came + left) / 2;
}

public sealed partial class Tracker
{
    public Preferences Preferences { get; private set; }

    public void SetPreferences(Preferences p)
    {
        _store.SaveSetting("theme", p.Theme.ToString());
        _store.SaveSetting("language", p.Language.ToString());
        _store.SaveSetting("rewards", p.Liveliness.ToString());
        _store.SaveSetting("calendar", string.Create(CultureInfo.InvariantCulture, $"{p.ShowFrom} {p.ShowTo} {p.Step} {p.UsualStart} {p.UsualBreak}"));
        Preferences = p;
        Texts.Use(p.Language);
        Projects = LoadProjects();
        Raise(null);
    }

    private Preferences LoadPreferences()
    {
        var p = new Preferences { Theme = Enum.TryParse<Theme>(_store.Setting("theme"), out var theme) ? theme : Theme.Windows, Language = Enum.TryParse<Language>(_store.Setting("language"), out var language) ? language : Language.System, Liveliness = Enum.TryParse<Liveliness>(_store.Setting("rewards"), out var lively) ? lively : Liveliness.Normal };
        return _store.Setting("calendar")?.Split(' ').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray() is [var from, var to, var step, var start, var pause]
            ? p with { ShowFrom = from, ShowTo = to, Step = step, UsualStart = start, UsualBreak = pause } : p;
    }
}
