using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Feierabend.Core;
using Feierabend.Core.Dockhand;

namespace Feierabend.Tests;

public sealed class DeckTests : IDisposable
{
    private readonly TestTracker _t = new();
    private readonly int _a;

    public DeckTests()
    {
        _a = _t.Tracker.AddProject("A", "#C2452A", null);
        _t.Tracker.SetGoals(new(Goals.Week(462), [480, 480, 480, 480, 480]));
    }

    public void Dispose() => _t.Dispose();

    private string Shows(string action, JsonObject? options = null)
    {
        var s = DeckKeys.State(_t.Tracker, action, options);
        return s["title"] + (s["value"] is { } v ? "|" + v : "") + ((bool)s["busy"]! ? "|active" : "");
    }

    private void Press(string action, JsonObject? options = null) => DeckKeys.Press(_t.Tracker, action, options, () => { });
    private JsonObject A => new() { ["project"] = _a.ToString() };
    private static JsonObject Show(string what) => new() { ["show"] = what };

    [Fact]
    public void Keys_work_and_show_the_day()
    {
        Assert.Equal(("Clock in", "Break", "To go|8:00", "A"), (Shows("clock"), Shows("break"), Shows("today", Show("feierabend")), Shows("project", A)));
        Press("break");
        Assert.Equal("Break", Shows("break")); // nothing to pause
        Press("clock");
        Assert.Equal("Clock out|active", Shows("clock"));
        Press("project", A);
        _t.At("10:00");
        Assert.Equal("A|2:00|active", Shows("project", A));
        Press("break");
        _t.At("10:12");
        Assert.Equal(("End break|12 min|active", "A|2:00"), (Shows("break"), Shows("project", A)));
        Press("break");
        Assert.Equal("A|2:00|active", Shows("project", A));
        Press("project", A);
        Assert.Equal(("A|2:00", 0), (Shows("project", A), _t.Tracker.Running));
        // 8 hours and the rest of the 30 minute break
        Assert.Equal(("Feierabend|16:30", "Worked today|2:00", "To go|6:00"), (Shows("today", Show("feierabend")), Shows("today", Show("worked")), Shows("today", Show("left"))));
        _t.At("17:12");
        Assert.Equal("Over goal|+1:00", Shows("today", Show("feierabend")));
        Assert.Equal("Balance|+1:18", Shows("balance"));
        Press("clock");
        Assert.Equal(("Feierabend!", "Worked today|9:00"), (Shows("clock"), Shows("today", Show("feierabend"))));
        DeckKeys.Pick(_t.Tracker, "projects", _a.ToString());
        Assert.Equal(_a, _t.Tracker.Running);
    }

    [Fact]
    public async Task Connects_updates_keys_and_stays_quiet_after_a_no()
    {
        using var dockhand = new FakeDockhand();
        var gate = new object();
        void On(Action work) { lock (gate) work(); }
        using var link = new DeckLink(_t.Tracker, _t.Store, On, () => { }, "\"x\" --tray", dockhand.Port, TimeSpan.FromMilliseconds(50));
        On(() => link.SetEnabled(true));
        await Until(() => link.State == DeckState.Connected);
        dockhand.Emit("""{"event":"appear","action":"clock","instance":"main:key1","options":{}}""");
        await Until(() => dockhand.Saw("PUT /v1/apps/feierabend/instances/main%3Akey1/state", "Clock in"));
        dockhand.Emit("""{"event":"press","action":"clock","instance":"main:key1","options":{}}""");
        await Until(() => dockhand.Saw("PUT /v1/apps/feierabend/instances/main%3Akey1/state", "Clock out"));
        Assert.True(dockhand.Saw("PUT /v1/apps/feierabend/lists/projects", "\"A\""));

        // Dockhand restarts: the key comes back without asking again.
        dockhand.Drop();
        await Until(() => dockhand.Requests.Count(r => r.StartsWith("GET /v1/apps/feierabend/events")) == 2 && link.State == DeckState.Connected);
        dockhand.Emit("""{"event":"appear","action":"clock","instance":"main:key1","options":{}}""");
        await Until(() => dockhand.Requests.Count(r => r.Contains("key1/state") && r.Contains("Clock out")) == 2);
        Assert.Equal(1, dockhand.Asked);

        // Removed in Dockhand: off, and no new question.
        dockhand.Allowed = false;
        dockhand.Drop();
        await Until(() => link.State == DeckState.Refused);
        Assert.False(link.Enabled);
        Assert.Equal(1, dockhand.Asked);

        dockhand.Allowed = true;
        On(() => link.SetEnabled(true));
        await Until(() => link.State == DeckState.Connected);
        On(() => link.SetEnabled(false));
        await Until(() => dockhand.Requests.Any(r => r.StartsWith("DELETE /v1/apps/feierabend")));
        Assert.Equal(DeckState.Off, link.State);
    }

    [Fact]
    public async Task Shares_the_day_and_follows_the_switches_while_Dockhand_runs()
    {
        using var dockhand = new FakeDockhand();
        var gate = new object();
        void On(Action work) { lock (gate) work(); }
        using var link = new DeckLink(_t.Tracker, _t.Store, On, () => { }, "\"x\" --tray", dockhand.Port, TimeSpan.FromMilliseconds(50));
        const string day = "PUT /v1/apps/feierabend/together";
        On(() => { _t.Tracker.ClockIn(); link.SetEnabled(true); });
        await Until(() => dockhand.Saw(day, "\"dayEnds\":\"2027-"));
        Assert.False(link.IsTogether); // it has the keys, but said nothing about the rest

        dockhand.Emit("""{"event":"together","links":{"end":true,"ride":true,"heli":true},"ride":{"line":"S31","leave":"2027-01-14T16:34:00","departs":"2027-01-14T16:42:00"},"heli":"deck","dockmar":"deck","met":true}""");
        await Until(() => link.IsTogether);
        Assert.Equal(("S31", new TimeSpan(16, 42, 0)), (link.Ride!.Line, link.Ride.Departs.TimeOfDay));
        Assert.True(link is { HeliIsOnDeck: true, DockmarMayVisit: true, DockmarComes: false });
        On(() => link.SetFront(true));
        await Until(() => dockhand.Saw(day, "\"front\":true"));
        On(() => link.Switch(DeckLinks.RideName, false));
        await Until(() => dockhand.Saw("PUT /v1/apps/feierabend/links", "\"ride\":false"));

        dockhand.Emit("""{"event":"together","links":{"end":false,"ride":false,"heli":false},"heli":"both"}""");
        await Until(() => link.Links == new DeckLinks(false, false, false) && dockhand.Requests.Last(r => r.StartsWith(day)) is var last && !last.Contains("dayEnds"));
        Assert.Null(link.Ride);
        Assert.False(link.HeliIsOnDeck);

        dockhand.Allowed = false;
        dockhand.Drop();
        await Until(() => !link.IsTogether);
        Assert.Equal(new DeckLinks(false, false, false), link.Links); // remembered
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
            await Task.Delay(20);
        Assert.True(done());
    }

    /// <summary>The part of Dockhand's interface that Feierabend uses.</summary>
    private sealed class FakeDockhand : IDisposable
    {
        private readonly HttpListener _http = new();
        private volatile HttpListenerResponse? _stream;
        public int Port { get; }
        public volatile bool Allowed = true;
        public int Asked;
        public ConcurrentQueue<string> Requests { get; } = [];

        public FakeDockhand()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _http.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _http.Start();
            _ = Listen();
        }

        public bool Saw(string request, string content) => Requests.Any(r => r.StartsWith(request) && r.Contains(content));

        public void Emit(string e)
        {
            _stream!.OutputStream.Write(Encoding.UTF8.GetBytes($"data: {e}\n\n"));
            _stream.OutputStream.Flush();
        }

        public void Drop()
        {
            var stream = _stream;
            _stream = null;
            stream!.Close();
        }

        private async Task Listen()
        {
            while (_http.IsListening)
            {
                HttpListenerContext c;
                try { c = await _http.GetContextAsync(); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
                var path = c.Request.RawUrl!;
                Requests.Enqueue($"{c.Request.HttpMethod} {path} {new StreamReader(c.Request.InputStream).ReadToEnd()}");
                if (path.EndsWith("/events"))
                {
                    c.Response.SendChunked = true;
                    c.Response.OutputStream.Write("data: {\"event\":\"hello\"}\n\n"u8);
                    c.Response.OutputStream.Flush();
                    _stream = c.Response;
                    continue;
                }
                var known = c.Request.Headers["Authorization"] == "Bearer secret";
                if (!Allowed || path != "/v1/" && path != "/v1/apps" && !known)
                    c.Response.StatusCode = 401;
                var answer = "{}";
                if (path == "/v1/apps" && !known)
                {
                    Asked++;
                    answer = """{"ok":true,"token":"secret"}""";
                }
                c.Response.Close(Encoding.UTF8.GetBytes(answer), false);
            }
        }

        public void Dispose() => _http.Close();
    }
}
