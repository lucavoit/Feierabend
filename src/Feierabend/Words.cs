using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>What the app says about the day, the same in the window, the mini timer and the tray.</summary>
internal static class Words
{
    public static string Headline(Tracker t) => t.Status switch
    {
        Status.NotIn => T("Not clocked in", "Nicht eingestempelt"),
        Status.Done => "Feierabend!",
        _ when t.Worked(t.Today) >= t.OwnOn(t.Today) => T("Time for Feierabend", "Zeit für Feierabend"),
        _ => T($"Feierabend at {Moment(t.Feierabend)}", $"Feierabend um {Moment(t.Feierabend)}"),
    };

    public static string Progress(Tracker t)
    {
        var goal = t.OwnOn(t.Today);
        if (t.Status == Status.NotIn)
            return goal > 0 ? T($"Your goal today is {Long(goal)}", $"Dein Ziel heute: {Long(goal)}") : t.AbsenceOn(t.Today) is { } off ? T($"Today: {DayOff(off).ToLowerInvariant()}", $"Heute: {DayOff(off)}") : t.Goals.HolidayOn(t.Today) is { } holiday ? T($"Today is {holiday.Name}", $"Heute ist {holiday.Name}") : T("No goal today", "Heute kein Ziel");
        var worked = t.Worked(t.Today);
        var rest = worked < goal ? T($"{Long(goal - worked)} to go", $"noch {Long(goal - worked)}") : goal == 0 ? T("no goal today", "heute kein Ziel") : worked == goal ? T("goal reached", "Ziel erreicht") : T($"{Long(worked - goal)} over your goal", $"{Long(worked - goal)} über deinem Ziel");
        return T($"{Long(worked)} worked, {rest}", $"{Long(worked)} gearbeitet, {rest}");
    }

    /// <summary>A smaller line below: the break still to take.</summary>
    public static IEnumerable<string> Notes(Tracker t)
    {
        if (t.Status is not (Status.Working or Status.OnBreak))
            yield break;
        var worked = t.Worked(t.Today);
        var missing = t.Goals.MissingBreak(Math.Max(worked, t.OwnOn(t.Today)), t.Breaks(t.Today));
        if (missing > 0)
            yield return worked < t.OwnOn(t.Today) ? T($"With the {Long(missing)} of break you still need", $"Mit den {Long(missing)} Pause, die dir noch fehlen") : T($"You still need {Long(missing)} of break", $"Dir fehlen noch {Long(missing)} Pause");
    }

    public static string Tray(Tracker t) => t.Status switch
    {
        Status.Working => $"{t.Find(t.Running!.Value).Name} {Duration((int)t.Elapsed.TotalMinutes)}\n{Headline(t)}",
        Status.OnBreak => T($"On a break since {Clock(t.RunningSince!.Value)}\n{Headline(t)}", $"Pause seit {Clock(t.RunningSince!.Value)}\n{Headline(t)}"),
        _ => $"Feierabend\n{Headline(t)}",
    };

    /// <summary>The running time as one line of text, for GNOME's top bar.</summary>
    public static string Panel(Tracker t, TaskbarLayout? layout = null)
    {
        var show = layout ?? t.TaskbarLayout;
        var (small, live) = (show == TaskbarLayout.Small, t.Status is Status.Working or Status.OnBreak);
        var time = live ? $"{(int)t.Elapsed.TotalHours}:{t.Elapsed.Minutes:00}" : t.Status == Status.Done ? Duration(t.Worked(t.Today)) : "";
        if (small)
            return time;
        var name = t.Status switch { Status.Working => t.Find(t.Running!.Value).Name, Status.OnBreak => T("Break", "Pause"), Status.Done => "Feierabend!", _ => T("Not clocked in", "Nicht eingestempelt") };
        var parts = new List<string> { $"{(name.Length > 24 ? name[..23].TrimEnd() + "…" : name)} {time}".TrimEnd() };
        if (live && show >= TaskbarLayout.Full)
            parts.Add("Feierabend " + (t.Worked(t.Today) >= t.OwnOn(t.Today) ? T("now", "jetzt") : Moment(t.Feierabend)));
        if (show == TaskbarLayout.Balance)
            parts.Add(T("Balance ", "Saldo ") + Signed(t.Balance));
        return string.Join("  ·  ", parts);
    }

    public static string DayOff(Absence a) => (a.Half ? "½ " : "") + a.Kind switch { AbsenceKind.Vacation => T("Vacation", "Urlaub"), AbsenceKind.Sick => T("Sick", "Krank"), _ => T("Time off", "Zeitausgleich") };

    /// <summary>22.5 → "22.5 days"</summary>
    public static string Days(decimal days) => Number(days) + (days == 1 ? T(" day", " Tag") : T(" days", " Tage"));
    public static string Number(decimal n) => n.ToString("0.##", Culture).Replace('-', '−');

    /// <summary>What the balance will be when the goal is reached, while that is still ahead.</summary>
    public static string? Later(Tracker t) => t.Status is Status.Working or Status.OnBreak && t.Worked(t.Today) < t.OwnOn(t.Today) ? T($"{Signed(t.BalanceAtFeierabend)} at Feierabend", $"{Signed(t.BalanceAtFeierabend)} zu Feierabend") : null;

    /// <summary>247 → "4 h 7 min ahead"</summary>
    public static string Ahead(int balance) => balance == 0 ? T("exactly even", "genau ausgeglichen") : $"{Long(balance)} {(balance < 0 ? T("behind", "im Minus") : T("ahead", "im Plus"))}";

    public static string BreakNeeded(Tracker t) => T($"Time for a break. You worked more than {Long(t.Goals.BreakAfter)} without {Long(t.Goals.Break)} of break.", $"Zeit für eine Pause. Du hast mehr als {Long(t.Goals.BreakAfter)} gearbeitet, ohne {Long(t.Goals.Break)} Pause zu machen.");

    /// <summary>1, "day" → "1 day"; 2, "day" → "2 days"</summary>
    public static string Count(int n, string what) => !German ? $"{n} {what}{(n == 1 ? "" : "s")}" : what switch
    {
        "day" => n == 1 ? "1 Tag" : $"{n} Tage",
        "workday" => n == 1 ? "1 Arbeitstag" : $"{n} Arbeitstage",
        "holiday" => n == 1 ? "1 Feiertag" : $"{n} Feiertage",
        "project" => n == 1 ? "1 Projekt" : $"{n} Projekte",
        _ => throw new ArgumentException(what),
    };

    /// <summary>5 → "on 5 days"</summary>
    public static string OnDays(int n) => T("on " + Count(n, "day"), n == 1 ? "an 1 Tag" : $"an {n} Tagen");

    /// <summary>"11 to 17 January"</summary>
    public static string Span(DateOnly from, DateOnly to) => $"{(from.Month == to.Month ? from.Day + T("", ".") : from.In("d MMMM"))} {T("to", "bis")} {to.In("d MMMM")}";

    public static string Moment(int minutes) => Clock(minutes % Day.Length);
}
