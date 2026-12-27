using System.Globalization;
using System.Text.Json.Nodes;
using static Feierabend.Core.TimeText;

namespace Feierabend.Core.Dockhand;

/// <summary>The keys Feierabend offers to Dockhand: what each one shows and does. The format is Dockhand's docs/CONNECT.md.</summary>
internal static class DeckKeys
{
    /// <summary>Keys in a deck's profile refer to these names, so they never change.</summary>
    public const string Clock = "clock", Break = "break", Work = "project", Today = "today", Balance = "balance", Vacation = "vacation", Projects = "projects";
    private const string Green = "#3FA66B", Coral = "#F0603F", Amber = "#F59E0B", Grey = "#8A9099";

    public static JsonObject Actions() => new()
    {
        ["actions"] = new JsonArray(
            Action(Clock, "Clock in or out", "Starts your day, and ends it when you press again", "log-in"),
            Action(Break, "Break", "Starts a break, and goes back to work when you press again", "coffee"),
            Action(Work, "Project", "Starts a project, and goes back to General when you press again. Shows today's time on it.", "briefcase",
                new JsonObject { ["key"] = "project", ["label"] = "Project", ["type"] = "choice", ["choicesFrom"] = Projects, ["required"] = true },
                new JsonObject { ["key"] = "icon", ["label"] = "Icon", ["type"] = "icon" }),
            Action(Today, "Today", "Shows how far your day is. A press opens Feierabend.", "sunset",
                new JsonObject
                {
                    ["key"] = "show", ["label"] = "Shows", ["type"] = "choice", ["default"] = "feierabend",
                    ["choices"] = new JsonArray(Item("feierabend", "When Feierabend is"), Item("worked", "Hours worked"), Item("left", "Hours to go")),
                }),
            Action(Balance, "Balance", "Shows your hour balance, live. A press opens Feierabend.", "scale"),
            Action(Vacation, "Vacation", "Shows the vacation days you have left. A press opens Feierabend.", "tree-palm")),
    };

    /// <summary>For the project setting of a key. Dockhand also offers the list as a menu.</summary>
    public static JsonObject ProjectList(Tracker t) => new()
    {
        ["items"] = new JsonArray([.. t.ActiveProjects.Select(p => Item(p.Id.ToString(CultureInfo.InvariantCulture), p.Name.Length > 60 ? p.Name[..60] : p.Name))]),
    };

    public static void Press(Tracker t, string action, JsonObject? options, Action open)
    {
        switch (action)
        {
            case Clock when AtWork(t):
                t.ClockOut();
                break;
            case Clock:
                t.ClockIn();
                break;
            case Break when t.Status == Status.OnBreak:
                t.EndBreak();
                break;
            case Break:
                t.StartBreak();
                break;
            case Work when ProjectOf(t, Text(options, "project")) is { } project:
                t.Start(t.Running == project.Id ? Project.General : project.Id);
                break;
            case Today or Balance or Vacation:
                open();
                break;
        }
    }

    /// <summary>An entry of the project menu was chosen.</summary>
    public static void Pick(Tracker t, string? list, string? value)
    {
        if (list == Projects && ProjectOf(t, value) is { } project)
            t.Start(project.Id);
    }

    public static JsonObject State(Tracker t, string action, JsonObject? options) => action switch
    {
        Clock when t.Celebrating => Show("Feierabend!", color: Amber, icon: "sunset"),
        Clock => AtWork(t) ? Show("Clock out", color: Coral, icon: "log-out", busy: true) : Show("Clock in", color: Green, icon: "log-in"),
        Break => t.Status == Status.OnBreak ? Show("End break", $"{(int)t.Elapsed.TotalMinutes} min", Amber, busy: true) : Show("Break", color: AtWork(t) ? Amber : Grey),
        Work => WorkState(t, ProjectOf(t, Text(options, "project"))),
        Today => TodayState(t, Text(options, "show")),
        Balance => Show("Balance", Signed(t.Balance), t.Balance < 0 ? Coral : Green),
        Vacation => Show("Vacation left", t.Vacation.Available.ToString("0.##", CultureInfo.InvariantCulture).Replace('-', '−'), Green),
        _ => Show(null),
    };

    private static JsonObject WorkState(Tracker t, Project? project)
    {
        if (project is null)
            return Show(null);
        var running = t.Running == project.Id;
        var minutes = t[t.Today].PerProject(t.Now).GetValueOrDefault(project.Id);
        return Show(project.Name.Length > 64 ? project.Name[..64] : project.Name, running || minutes > 0 ? Duration(minutes) : null, project.Color, busy: running);
    }

    private static JsonObject TodayState(Tracker t, string? show)
    {
        var (goal, worked) = (t.OwnOn(t.Today), t.Worked(t.Today));
        double? done = goal > 0 ? Math.Min(1, (double)worked / goal) : null;
        if (show == "worked" || t.Status == Status.Done && show != "left")
            return Show("Worked today", Duration(worked), Amber, progress: done);
        if (goal == 0)
            return worked == 0 ? Show("No goal today", color: Grey) : Show("Worked today", Duration(worked), Amber);
        if (worked >= goal)
            return Show("Over goal", Signed(worked - goal), Green, progress: 1);
        return show != "left" && AtWork(t)
            ? Show("Feierabend", TimeText.Clock(t.Feierabend % Day.Length), Amber, progress: done)
            : Show("To go", Duration(goal - worked), Amber, progress: done);
    }

    private static bool AtWork(Tracker t) => t.Status is Status.Working or Status.OnBreak;

    private static Project? ProjectOf(Tracker t, string? id) => t.ActiveProjects.FirstOrDefault(p => p.Id.ToString(CultureInfo.InvariantCulture) == id);

    public static string? Text(JsonObject? from, string name) => from?[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;

    /// <summary>Always every field: Dockhand keeps the ones that are missing and clears the ones that are null.</summary>
    private static JsonObject Show(string? title, string? value = null, string? color = null, string? icon = null, double? progress = null, bool busy = false) => new()
    {
        ["title"] = title, ["value"] = value, ["color"] = color, ["icon"] = icon, ["progress"] = progress, ["busy"] = busy,
    };

    private static JsonObject Item(string value, string label) => new() { ["value"] = value, ["label"] = label };

    private static JsonObject Action(string id, string name, string description, string icon, params JsonObject[] options) => new()
    {
        ["id"] = id, ["name"] = name, ["description"] = description, ["icon"] = icon, ["live"] = true, ["options"] = new JsonArray([.. options]),
    };
}
