using Feierabend.Core;
using static Feierabend.Core.TimeText;

namespace Feierabend;

/// <summary>What the app says about the day, the same in the window, the mini timer and the tray.</summary>
internal static class Words
{
    public static string Headline(Tracker t) => t.Status switch
    {
        Status.NotIn => "Not clocked in",
        Status.Done => "Feierabend!",
        _ when t.Worked(t.Today) >= t.OwnOn(t.Today) => "Time for Feierabend",
        _ => $"Feierabend at {Moment(t.Feierabend)}",
    };

    public static string Progress(Tracker t)
    {
        var goal = t.OwnOn(t.Today);
        if (t.Status == Status.NotIn)
            return goal > 0 ? $"Your goal today is {Long(goal)}" : t.AbsenceOn(t.Today) is { } off ? $"Today: {DayOff(off).ToLowerInvariant()}" : t.Goals.HolidayOn(t.Today) is { } holiday ? $"Today is {holiday.Name}" : "No goal today";
        var worked = t.Worked(t.Today);
        var rest = worked < goal ? $"{Long(goal - worked)} to go" : goal == 0 ? "no goal today" : worked == goal ? "goal reached" : $"{Long(worked - goal)} over your goal";
        return $"{Long(worked)} worked, {rest}";
    }

    /// <summary>A smaller line below: the break still to take.</summary>
    public static IEnumerable<string> Notes(Tracker t)
    {
        if (t.Status is not (Status.Working or Status.OnBreak))
            yield break;
        var worked = t.Worked(t.Today);
        var missing = t.Goals.MissingBreak(Math.Max(worked, t.OwnOn(t.Today)), t.Breaks(t.Today));
        if (missing > 0)
            yield return worked < t.OwnOn(t.Today) ? $"With the {Long(missing)} of break you still need" : $"You still need {Long(missing)} of break";
    }

    public static string Tray(Tracker t) => t.Status switch
    {
        Status.Working => $"{t.Find(t.Running!.Value).Name} {Duration((int)t.Elapsed.TotalMinutes)}\n{Headline(t)}",
        Status.OnBreak => $"On a break since {Clock(t.RunningSince!.Value)}\n{Headline(t)}",
        _ => $"Feierabend\n{Headline(t)}",
    };

    public static string DayOff(Absence a) => (a.Half ? "½ " : "") + a.Kind switch { AbsenceKind.Vacation => "Vacation", AbsenceKind.Sick => "Sick", _ => "Time off" };

    /// <summary>22.5 → "22.5 days"</summary>
    public static string Days(decimal days) => Number(days) + (days == 1 ? " day" : " days");
    public static string Number(decimal n) => n.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('-', '−');

    /// <summary>What the balance will be when the goal is reached, while that is still ahead.</summary>
    public static string? Later(Tracker t) => t.Status is Status.Working or Status.OnBreak && t.Worked(t.Today) < t.OwnOn(t.Today) ? $"{Signed(t.BalanceAtFeierabend)} at Feierabend" : null;

    /// <summary>247 → "4 h 7 min ahead"</summary>
    public static string Ahead(int balance) => balance == 0 ? "exactly even" : $"{Long(balance)} {(balance < 0 ? "behind" : "ahead")}";

    public static string BreakNeeded(Tracker t) => $"Time for a break. You worked more than {Long(t.Goals.BreakAfter)} without {Long(t.Goals.Break)} of break.";

    /// <summary>1, "day" → "1 day"; 2, "day" → "2 days"</summary>
    public static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    public static string Moment(int minutes) => Clock(minutes % Day.Length);
}
