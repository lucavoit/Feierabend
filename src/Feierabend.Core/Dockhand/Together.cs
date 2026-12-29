using System.Globalization;
using System.Text.Json.Nodes;

namespace Feierabend.Core.Dockhand;

/// <summary>What Feierabend and Dockhand tell each other. Dockhand keeps these switches for both.</summary>
public sealed record DeckLinks(bool End = true, bool Ride = true, bool Heli = true)
{
    public const string EndName = "end", RideName = "ride", HeliName = "heli";
}

/// <summary>The ride home that fits the end of the day, in local time.</summary>
public sealed record RideHome(string Line, DateTime Leave, DateTime Departs);

/// <summary>The connection to Dockhand beyond the keys: the end of the workday, the ride home and where the two otters are: Helpmut lives here, Dockmar in Dockhand.</summary>
public sealed partial class DeckLink
{
    private const string DayPath = "together";
    private bool _front, _meadow;
    private (OtterKit.SmallWin Win, bool Calm)? _cheer;

    /// <summary>Helpmut can be seen here, also while he still walks out.</summary>
    public bool HeliIsHere { get; private set; }

    /// <summary>He is in the reward for the end of the day, so he is neither on the deck nor on his meadow.</summary>
    public bool HeliIsInReward { get; private set; }

    /// <summary>He has no time to walk out first.</summary>
    public bool HeliHurries { get; private set; }

    /// <summary>True while Dockhand runs and knows this connection. Everything below only counts then.</summary>
    public bool IsTogether { get; private set; }

    /// <summary>The switches. While Dockhand isn't running, what they were the last time.</summary>
    public DeckLinks Links => _links ??= ReadLinks();
    private DeckLinks? _links;

    /// <summary>The ride to show under the day, or null.</summary>
    public RideHome? Ride { get; private set; }

    /// <summary>True while Heli is on the deck and not here.</summary>
    public bool HeliIsOnDeck { get; private set; }

    /// <summary>Dockmar is on his way here or here already.</summary>
    public bool DockmarComes { get; private set; }

    /// <summary>He can be seen here, also while he still walks out.</summary>
    public bool DockmarIsHere { get; private set; }

    /// <summary>This Dockhand has Dockmar, and the two may visit each other.</summary>
    public bool DockmarMayVisit { get; private set; }

    /// <summary>The reward for the end of the day is open. He comes along to it.</summary>
    private bool _dayEnded;

    /// <summary>How long before you have to leave he brings the ride home.</summary>
    private static readonly TimeSpan BeforeLeaving = TimeSpan.FromMinutes(15);

    public event Action? TogetherChanged;

    /// <summary>The window is in use and Helpmut is in view. On his meadow there is also room for Dockmar.</summary>
    public void SetFront(bool front, bool meadow = false)
    {
        if ((_front, _meadow) == (front, meadow))
            return;
        (_front, _meadow) = (front, meadow);
        TellDay();
    }

    public void SetDockmarHere(bool here)
    {
        if (DockmarIsHere == here)
            return;
        DockmarIsHere = here;
        TellDay();
    }

    public void SetHeliHere(bool here)
    {
        if (HeliIsHere == here)
            return;
        HeliIsHere = here;
        TellDay();
    }

    public void SetHeliInReward(bool inReward, bool atOnce = false, bool dayEnded = false)
    {
        (HeliIsInReward, HeliHurries, _dayEnded) = (inReward, atOnce, dayEnded);
        TellDay();
    }

    /// <summary>A small win: he cheers on the deck too, if he is there. Null once it is over.</summary>
    public void SetCheer(OtterKit.SmallWin? win, bool calm = false)
    {
        _cheer = win is { } w ? (w, calm) : null;
        TellDay();
    }

    /// <summary>Asks whether Dockhand runs and has Dockmar. That needs no permission.</summary>
    public async Task<bool> HasDockmar()
    {
        try
        {
            using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var answer = JsonNode.Parse(await Call(HttpMethod.Get, "", null, null, soon.Token).ConfigureAwait(false)) as JsonObject;
            return answer?["dockmar"] is JsonValue has && has.TryGetValue<bool>(out var there) && there;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or System.Text.Json.JsonException or OperationCanceledException or RefusedException or ObjectDisposedException)
        {
            return false;
        }
    }

    public void Switch(string name, bool on)
    {
        if (IsTogether)
            _outbox?.Writer.TryWrite(("links", new JsonObject { [name] = on }.ToJsonString()));
    }

    private void TellDay()
    {
        if (_outbox is not null)
            Send(DayPath, DayFor(_tracker, Links, _front && _tracker.HeliOn, heliLeft: !HeliIsHere, HeliIsInReward, _cheer, Invites, DockmarIsHere));
    }

    /// <summary>
    /// When Dockmar comes over: in a break, with the ride home shortly before you have to leave, and to the reward at the end
    /// of the day. The window has to be in use, or he would be missing on the deck for nothing.
    /// </summary>
    internal bool Invites => _tracker.HeliOn && DockmarMayVisit && (_dayEnded || _front && _meadow
        && (_tracker.Status == Status.OnBreak || _tracker.Status == Status.Working && Ride is { } ride && _tracker.Clock >= ride.Leave - BeforeLeaving));

    internal static JsonObject DayFor(Tracker t, DeckLinks links, bool front, bool heliLeft, bool inReward = false, (OtterKit.SmallWin Win, bool Calm)? cheer = null, bool invites = false, bool dockmarHere = false)
    {
        var working = t.Status is Status.Working or Status.OnBreak;
        var day = new JsonObject
        {
            ["status"] = t.Status switch { Status.NotIn => "notIn", Status.Working => "working", Status.OnBreak => "break", _ => "done" },
            // On a workday, in the hours after you usually start. Later you may have the day off.
            ["clockInDue"] = t.Status == Status.NotIn && t.OwnOn(t.Today) > 0 && t.Now >= t.Preferences.UsualStart && t.Now < t.Preferences.UsualStart + 4 * 60,
            ["breakDue"] = t.Status == Status.Working && t.RemindOfBreak && t.LacksBreak(t.Today),
            ["front"] = front || inReward,
            ["heliLeft"] = heliLeft && !inReward,
            ["met"] = t.HeliMet,
            ["dockmarLeft"] = !dockmarHere,
        };
        if (inReward)
            day["inReward"] = true;
        if (invites)
            day["invites"] = true;
        if (t.Off is { } off)
            day["dayOff"] = off switch { OtterKit.DayOff.Vacation => "vacation", OtterKit.DayOff.Sick => "sick", _ => "rest" };
        if (cheer is { } c)
            (day["cheer"], day["calm"]) = (c.Win == OtterKit.SmallWin.Goal ? "goal" : "plus", c.Calm);
        if (working && links.End && t.OwnOn(t.Today) > 0)
        {
            var end = t.Today.ToDateTime(TimeOnly.MinValue).AddMinutes(t.Feierabend);
            day["dayEnds"] = new DateTimeOffset(end, t.Zone.GetUtcOffset(end)).ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
        }
        return day;
    }

    internal void HandleTogether(JsonObject e)
    {
        bool On(string name) => e["links"] is not JsonObject links || links[name] is not JsonValue v || !v.TryGetValue<bool>(out var on) || on;
        DateTime? At(JsonNode? node, string name) => DateTimeOffset.TryParse(DeckKeys.Text(node as JsonObject, name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? TimeZoneInfo.ConvertTime(at, _tracker.Zone).DateTime : null;
        _links = new(On(DeckLinks.EndName), On(DeckLinks.RideName), On(DeckLinks.HeliName));
        _store.SaveSetting("dockhand-links", string.Join(' ', new[] { _links.End, _links.Ride, _links.Heli }.Select(l => l ? "1" : "0")));
        Ride = _links.Ride && At(e["ride"], "leave") is { } leave && At(e["ride"], "departs") is { } departs && DeckKeys.Text(e["ride"] as JsonObject, "line") is { } line ? new(line, leave, departs) : null;
        HeliIsOnDeck = _links.Heli && DeckKeys.Text(e, "heli") == "deck";
        DockmarMayVisit = _links.Heli && e["dockmar"] is not null;
        DockmarComes = DockmarMayVisit && DeckKeys.Text(e, "dockmar") == "app";
        IsTogether = true;
        TellDay(); // the end of the day is only sent while its switch is on
        TogetherChanged?.Invoke();
    }

    internal void EndTogether()
    {
        if (!IsTogether)
            return;
        (IsTogether, Ride, HeliIsOnDeck, DockmarComes, DockmarMayVisit) = (false, null, false, false, false); // Helpmut is here on his own again
        TogetherChanged?.Invoke();
    }

    private DeckLinks ReadLinks() => _store.Setting("dockhand-links")?.Split(' ') is [var end, var ride, var heli] ? new(end != "0", ride != "0", heli != "0") : new();
}
