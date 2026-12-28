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

/// <summary>The connection to Dockhand beyond the keys: the end of the workday, the ride home and where Heli is.</summary>
public sealed partial class DeckLink
{
    private const string DayPath = "together";
    private bool _front, _heliHere;

    /// <summary>True while Dockhand runs and knows this connection. Everything below only counts then.</summary>
    public bool IsTogether { get; private set; }

    /// <summary>The switches. While Dockhand isn't running, what they were the last time.</summary>
    public DeckLinks Links => _links ??= ReadLinks();
    private DeckLinks? _links;

    /// <summary>The ride to show under the day, or null.</summary>
    public RideHome? Ride { get; private set; }

    /// <summary>True while Heli is on the deck and not here.</summary>
    public bool HeliIsOnDeck { get; private set; }

    /// <summary>Dockhand introduced Helpmut already.</summary>
    public bool HeliIsKnown { get; private set; }

    public event Action? TogetherChanged;

    /// <summary>The meadow is in view, in the window that is in use: Heli may come over.</summary>
    public void SetFront(bool front)
    {
        if (_front == front)
            return;
        _front = front;
        TellDay();
    }

    /// <summary>He can be seen here, also while he still walks out.</summary>
    public void SetHeliHere(bool here)
    {
        if (_heliHere == here)
            return;
        _heliHere = here;
        TellDay();
    }

    /// <summary>Asks Dockhand, if it runs, whether it introduced Helpmut. That needs no permission.</summary>
    public async Task<bool> KnowsHeli()
    {
        try
        {
            using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var answer = JsonNode.Parse(await Call(HttpMethod.Get, "", null, null, soon.Token).ConfigureAwait(false)) as JsonObject;
            return answer?["helpmut"] is JsonValue met && met.TryGetValue<bool>(out var known) && known;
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
            Send(DayPath, DayFor(_tracker, Links, _front && _tracker.HeliOn, heliLeft: !_heliHere));
    }

    internal static JsonObject DayFor(Tracker t, DeckLinks links, bool front, bool heliLeft)
    {
        var working = t.Status is Status.Working or Status.OnBreak;
        var day = new JsonObject
        {
            ["status"] = t.Status switch { Status.NotIn => "notIn", Status.Working => "working", Status.OnBreak => "break", _ => "done" },
            // On a workday, in the hours after you usually start. Later you may have the day off.
            ["clockInDue"] = t.Status == Status.NotIn && t.OwnOn(t.Today) > 0 && t.Now >= t.Preferences.UsualStart && t.Now < t.Preferences.UsualStart + 4 * 60,
            ["breakDue"] = t.Status == Status.Working && t.RemindOfBreak && t.LacksBreak(t.Today),
            ["front"] = front,
            ["heliLeft"] = heliLeft,
            ["met"] = t.HeliMet,
        };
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
        HeliIsKnown = e["met"] is JsonValue met && met.TryGetValue<bool>(out var known) && known;
        IsTogether = true;
        TellDay(); // the end of the day is only sent while its switch is on
        TogetherChanged?.Invoke();
    }

    internal void EndTogether()
    {
        if (!IsTogether)
            return;
        (IsTogether, Ride, HeliIsOnDeck) = (false, null, false); // he is here on his own again
        TogetherChanged?.Invoke();
    }

    private DeckLinks ReadLinks() => _store.Setting("dockhand-links")?.Split(' ') is [var end, var ride, var heli] ? new(end != "0", ride != "0", heli != "0") : new();
}
