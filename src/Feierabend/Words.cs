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
        _ when t.Worked(t.Today) >= t.Goals.OwnOn(t.Today) => "Time for Feierabend",
        _ => $"Feierabend at {Moment(t.Feierabend)}",
    };

    public static string Progress(Tracker t)
    {
        var goal = t.Goals.OwnOn(t.Today);
        if (t.Status == Status.NotIn)
            return goal > 0 ? $"Your goal today is {Duration(goal)}" : Holidays.Name(t.Today) is { } holiday ? $"Today is {holiday}" : "No goal today";
        var worked = t.Worked(t.Today);
        var rest = worked < goal ? $"{Duration(goal - worked)} to go" : goal == 0 ? "no goal today" : worked == goal ? "goal reached" : $"{Duration(worked - goal)} over your goal";
        return $"{Duration(worked)} worked, {rest}";
    }

    /// <summary>Smaller lines below: the break still to take and the contract hours.</summary>
    public static IEnumerable<string> Notes(Tracker t)
    {
        if (t.Status is not (Status.Working or Status.OnBreak))
            yield break;
        var worked = t.Worked(t.Today);
        var missing = Goals.MissingBreak(Math.Max(worked, t.Goals.OwnOn(t.Today)), t.Breaks(t.Today));
        if (missing > 0)
            yield return $"{(worked < t.Goals.OwnOn(t.Today) ? "Includes" : "You still have to take")} {missing} minutes of break{(worked < t.Goals.OwnOn(t.Today) ? " you still have to take" : "")}";
        if (worked < t.Goals.ContractOn(t.Today))
            yield return $"Contract hours reached at {Moment(t.ContractReached)}";
    }

    public static string Tray(Tracker t) => t.Status switch
    {
        Status.Working => $"{t.Find(t.Running!.Value).Name} {Duration((int)t.Elapsed.TotalMinutes)}\n{Headline(t)}",
        Status.OnBreak => $"On a break since {Clock(t.RunningSince!.Value)}\n{Headline(t)}",
        _ => $"Feierabend\n{Headline(t)}",
    };

    private static string Moment(int minutes) => Clock(minutes % Day.Length);
}
