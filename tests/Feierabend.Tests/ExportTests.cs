using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Feierabend.Core;

namespace Feierabend.Tests;

public sealed class ExportTests : IDisposable
{
    private static readonly DateOnly Today = TestTracker.Thursday, Yesterday = Today.AddDays(-1);
    private readonly TestTracker _t = new();
    private readonly Exporter _e;
    private readonly int _a, _b;

    public ExportTests()
    {
        _a = _t.Tracker.AddProject("A; \"quoted\"", "#C2452A", "4711");
        _b = _t.Tracker.AddProject("B", "#2F6F9F", null);
        _e = new(_t.Tracker, _t.Store);
        _t.Tracker.Draw(Yesterday, 0, 480, 1020);
        _t.Tracker.Draw(Yesterday, _a, 490, 683);
        _t.Tracker.Draw(Yesterday, _b, 750, 903);
        _t.Tracker.Draw(Yesterday, Project.Break, 720, 750);
        _t.Tracker.ClockIn(); // today is still running
    }

    public void Dispose() => _t.Dispose();

    [Fact]
    public void Only_finished_days_with_their_cost_centres()
    {
        var day = Assert.Single(_e.Days(Yesterday.AddDays(-30), Today.AddDays(30)));
        Assert.Equal(510, day.Minutes);
        Assert.Equal([("A; \"quoted\"", "4711", 193), ("B", null, 153), ("General", null, 164)], day.Entries.Select(e => (e.Project.Name, e.CostCentre, e.Minutes)));
    }

    [Theory]
    [InlineData(5), InlineData(15), InlineData(30)]
    public void Rounded_projects_add_up_to_the_rounded_day(int step)
    {
        _e.SetRounding(step);
        var day = _e.Days(Yesterday, Yesterday)[0];
        Assert.Equal(510, day.Minutes);
        Assert.All(day.Entries, e => Assert.Equal(0, e.Minutes % step));
        var random = new Random(1);
        for (var i = 0; i < 500; i++)
        {
            var minutes = Enumerable.Range(0, random.Next(1, 8)).ToDictionary(p => p, _ => random.Next(0, 300));
            var rounded = Exporter.Round(minutes, step);
            Assert.Equal((int)Math.Round(minutes.Values.Sum() / (double)step, MidpointRounding.AwayFromZero) * step, rounded.Values.Sum());
            Assert.All(rounded, r => Assert.InRange(r.Value - minutes[r.Key], -step + 1, step - 1));
        }
    }

    [Fact]
    public void A_day_that_changes_after_sending_is_marked()
    {
        var c = _e.Save(_e.Draft(ExportFormat.Excel));
        ExportDay Day() => _e.Days(Yesterday, Yesterday, c)[0];
        Assert.Equal(SentStatus.New, Day().Status);
        _e.MarkSent([(Yesterday, Day().Revision)], c.Id);
        Assert.Equal(SentStatus.Sent, Day().Status);
        _t.Tracker.SaveProject(_t.Tracker.Find(_a) with { Name = "Renamed" });
        Assert.Equal(SentStatus.Sent, Day().Status);
        _t.Tracker.Draw(Yesterday, _b, 1020, 1050);
        Assert.Equal(SentStatus.Changed, Day().Status);
        _t.Tracker.Undo();
        Assert.Equal(SentStatus.Sent, Day().Status);
    }

    [Fact]
    public void The_table_opens_in_a_German_and_an_English_Excel()
    {
        var days = _e.Days(Yesterday, Yesterday);
        Assert.Contains("2027-01-13;\"A; \"\"quoted\"\"\";4711;3,22;193\r\n", Exporter.ToCsv(days, CultureInfo.GetCultureInfo("de-AT")));
        Assert.Contains("2027-01-13,B,,2.55,153\r\n", Exporter.ToCsv(days, CultureInfo.GetCultureInfo("en-US")));
    }

    private static AuthenticationHeaderValue Login(string key) => new("Bearer", key);

    private Connector _c = null!;

    private async Task<(HttpClient Client, ApiServer Server)> Serve()
    {
        var gate = new SemaphoreSlim(1);
        _c = _e.Save(_e.Draft(ExportFormat.Api) with { CheckCostCentres = false, Rounding = _e.Rounding });
        var server = new ApiServer(_t.Tracker, _e, async f => { await gate.WaitAsync(); try { return f(); } finally { gate.Release(); } });
        server.Start(0);
        var client = new HttpClient { BaseAddress = new($"http://127.0.0.1:{server.Port}/") };
        client.DefaultRequestHeaders.Authorization = Login(_c.Key);
        await Task.Yield();
        return (client, server);
    }

    [Fact]
    public async Task Entries_and_projects_look_like_in_Toggl()
    {
        var (client, server) = await Serve();
        using var _ = server;
        var projects = await client.GetFromJsonAsync<JsonElement>("projects");
        var names = projects.EnumerateArray().ToDictionary(p => p.GetProperty("id").GetInt32(), p => p.GetProperty("name").GetString());
        Assert.DoesNotContain(0, names.Keys);

        var entries = (await client.GetFromJsonAsync<JsonElement>("entries?from=2027-01-13&to=2027-01-13")).EnumerateArray().ToList();
        Assert.Equal(510 * 60, entries.Sum(e => e.GetProperty("duration").GetInt32())); // breaks are not entries
        Assert.Equal(["General", "B", "General", "A; \"quoted\"", "General"], entries.Select(e => names[e.GetProperty("project_id").GetInt32()]));
        var a = entries[3];
        Assert.Equal(("2027-01-13T08:10:00+00:00", "2027-01-13T11:23:00+00:00", 193 * 60, "4711"),
            (a.GetProperty("start").GetString(), a.GetProperty("stop").GetString(), a.GetProperty("duration").GetInt32(), a.GetProperty("cost_centre").GetString()));
        Assert.Equal(entries.Count, entries.Select(e => e.GetProperty("id").GetInt64()).Distinct().Count());

        _t.At("09:00");
        var current = await client.GetFromJsonAsync<JsonElement>("running");
        Assert.Equal((-1, JsonValueKind.Null), (current.GetProperty("duration").GetInt32(), current.GetProperty("stop").ValueKind));
        Assert.Equal(6, (await client.GetFromJsonAsync<JsonElement>("entries")).GetArrayLength());
        _t.Tracker.Start(2);
        current = await client.GetFromJsonAsync<JsonElement>("running"); // in its first minute
        Assert.Equal(("B", "2027-01-14T09:00:00+00:00"), (current.GetProperty("project_name").GetString(), current.GetProperty("start").GetString()));
        _t.Tracker.StartBreak();
        Assert.Equal("null", await client.GetStringAsync("running"));
    }

    [Fact]
    public async Task The_client_of_the_import_can_read_Feierabend()
    {
        // The answers, read with the same code that reads Toggl.
        var (client, server) = await Serve();
        using var _ = server;
        var entries = await client.GetFromJsonAsync<JsonElement>("entries?from=2027-01-13&to=2027-01-13");
        var read = entries.EnumerateArray().Select(e => new TogglEntry(e.GetProperty("project_name").GetString(), e.GetProperty("start").GetDateTimeOffset().UtcDateTime, e.GetProperty("stop").GetDateTimeOffset().UtcDateTime)).ToList();
        using var other = new TestTracker();
        var import = new TogglImport(other.Tracker, new(), TimeZoneInfo.Utc);
        Assert.Equal(1, import.Apply(import.Plan(read), ["#C2452A"]));
        Assert.Equal(_t.Show(Yesterday), other.Show(Yesterday));
    }

    [Fact]
    public async Task Days_have_their_breaks_and_are_reported_as_sent()
    {
        _e.SetRounding(15);
        var (client, server) = await Serve();
        using var _ = server;
        var days = await client.GetFromJsonAsync<JsonElement>("days?from=2027-01-01&to=2027-01-31");
        var day = Assert.Single(days.EnumerateArray());
        Assert.Equal(("2027-01-13", "new", 510 * 60), (day.GetProperty("date").GetString(), day.GetProperty("status").GetString(), day.GetProperty("duration").GetInt32()));
        Assert.True(day.GetProperty("ready").GetBoolean());
        Assert.Equal("2027-01-13", Assert.Single((await client.GetFromJsonAsync<JsonElement>("days/ready")).EnumerateArray()).GetProperty("date").GetString());
        _e.Save(_c with { CheckCostCentres = true }); // B has none
        Assert.Equal("[]", await client.GetStringAsync("days/ready"));
        Assert.False((await client.GetFromJsonAsync<JsonElement>("days?from=2027-01-13&to=2027-01-13"))[0].GetProperty("ready").GetBoolean());
        _e.Save(_c);
        var pause = Assert.Single(day.GetProperty("breaks").EnumerateArray());
        Assert.Equal(("2027-01-13T12:00:00+00:00", 1800), (pause.GetProperty("start").GetString(), pause.GetProperty("duration").GetInt32()));
        Assert.Equal(5, day.GetProperty("time_entries").GetArrayLength());
        Assert.Equal([195, 150, 165], day.GetProperty("totals").EnumerateArray().Select(t => t.GetProperty("duration").GetInt32() / 60));
        Assert.Equal([("4711", 195), (null, 315)], day.GetProperty("cost_centres").EnumerateArray().Select(c => (c.GetProperty("cost_centre").GetString(), c.GetProperty("duration").GetInt32() / 60)));

        var answer = await client.PostAsJsonAsync("days/sent", new[] { new { date = "2027-01-13", revision = day.GetProperty("revision").GetString() } }); // chunked
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(SentStatus.Sent, _e.Days(Yesterday, Yesterday, _c)[0].Status);
        Assert.Equal("[]", await client.GetStringAsync("days/ready"));
        // Another program with its own key hasn't entered anything yet.
        var other = _e.Save(_e.Draft(ExportFormat.Api) with { CheckCostCentres = false });
        client.DefaultRequestHeaders.Authorization = Login(other.Key);
        Assert.NotEqual("[]", await client.GetStringAsync("days/ready"));
        answer = await client.PostAsync("days/sent", new StringContent("[{\"date\":\"2027-01-13\"}]", Encoding.UTF8, "application/json")); // with a length
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.GetStringAsync("days?from=2027-01-01&to=2027-01-31")));
    }

    [Fact]
    public async Task Wrong_requests_get_a_reason()
    {
        var (client, server) = await Serve();
        using var _ = server;
        async Task<HttpStatusCode> Get(string path) => (await client.GetAsync(path)).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Get("days?from=2027-01"));
        Assert.Equal(HttpStatusCode.BadRequest, await Get("days?from=2027-01-31&to=2027-01-01"));
        Assert.Equal(HttpStatusCode.BadRequest, await Get("entries?from=yesterday"));
        Assert.Equal(HttpStatusCode.BadRequest, await Get("entries?from=2020-01-01&to=2027-01-01"));
        Assert.Equal(HttpStatusCode.NotFound, await Get("/"));
        Assert.Equal(HttpStatusCode.NotFound, await Get("me/time_entries"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await Get("days/sent"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsync("entries", new StringContent("{}"))).StatusCode);
        foreach (var bad in new[] { "", "{}", "[null]", "[{\"date\":\"2027-01-14\"}]" }) // today isn't finished
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("days/sent", new StringContent(bad))).StatusCode);
        client.DefaultRequestHeaders.Add("Origin", "https://example.com");
        Assert.Equal(HttpStatusCode.Forbidden, await Get("projects"));
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Host = "example.com";
        Assert.Equal(HttpStatusCode.Forbidden, await Get("projects"));
        client.DefaultRequestHeaders.Host = null;
        Assert.Equal(HttpStatusCode.OK, await Get("projects"));
        client.DefaultRequestHeaders.Authorization = Login("wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("projects"));
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("projects"));
    }

    /// <summary>Answers like Toggl's documentation describes it, two pages of entries.</summary>
    private sealed class FakeToggl : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(Convert.ToBase64String("secret:api_token"u8), request.Headers.Authorization?.Parameter);
            var path = request.RequestUri!.AbsolutePath;
            var response = new HttpResponseMessage(Status);
            if (path.EndsWith("/me", StringComparison.Ordinal))
                response.Content = new StringContent("{\"id\":7,\"default_workspace_id\":42}");
            else if (path.EndsWith("/projects", StringComparison.Ordinal))
                response.Content = new StringContent("[{\"id\":1,\"name\":\"b\",\"client_name\":\"Alpenhof\",\"color\":\"#0b83d9\"},{\"id\":2,\"name\":\"New one\",\"client_name\":\"Alpenhof\",\"color\":\"#c9806b\"}]");
            else
            {
                Assert.Equal("/reports/api/v3/workspace/42/search/time_entries", path);
                Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
                if (Bodies.Count == 1)
                {
                    response.Headers.Add("X-Next-ID", "99");
                    response.Headers.Add("X-Next-Row-Number", "3");
                    response.Content = new StringContent("""
                        [{"project_id":1,"time_entries":[{"start":"2027-01-11T08:00:20+01:00","stop":"2027-01-11T11:59:50+01:00"}]},
                         {"project_id":null,"time_entries":[{"start":"2027-01-11T12:30:00+01:00","stop":"2027-01-11T14:00:00+01:00"}]}]
                        """);
                }
                else
                    response.Content = new StringContent("""
                        [{"project_id":2,"time_entries":[{"start":"2027-01-11T14:00:00+01:00","stop":"2027-01-11T16:00:00+01:00"},{"start":"2027-01-12T22:00:00+01:00","stop":"2027-01-13T01:00:00+01:00"}]},
                         {"project_id":2,"time_entries":[{"start":"2027-01-14T07:00:00+01:00","stop":null}]}]
                        """);
            }
            return response;
        }
    }

    [Fact]
    public async Task Toggl_entries_become_days()
    {
        var toggl = new FakeToggl();
        var import = new TogglImport(_t.Tracker, new(toggl), TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test"));
        var plan = import.Plan(await import.Download(" secret ", new(2027, 1, 1), Today));
        Assert.Equal(["New one"], plan.NewProjects);
        Assert.Equal((2, 1), (plan.Days.Count, plan.Skipped)); // the 13th already has times
        Assert.Contains("\"first_row_number\":3", toggl.Bodies[1]);
        Assert.Contains("\"user_ids\":[7]", toggl.Bodies[0]);
        Assert.Equal(2, _t.Tracker.ActiveProjects.Count(p => p.Id != 0)); // nothing saved yet

        Assert.Equal(2, import.Apply(plan, ["#C2452A"]));
        Assert.Equal("08:00-12:00 B, 12:00-12:30 break, 12:30-14:00 G, 14:00-16:00 New one", _t.Show(new(2027, 1, 11)));
        Assert.Equal("22:00-24:00 New one", _t.Show(new(2027, 1, 12)));
        Assert.Equal(["B", "New one"], _t.Tracker.Projects.Where(p => p.Group is not null).Select(p => p.Name)); // clients become groups
        Assert.Equal(("Alpenhof", "#C9806B", "#2F6F9F"), (Assert.Single(_t.Tracker.Groups).Name, _t.Tracker.Projects.Single(p => p.Name == "New one").Color, _t.Tracker.Find(_b).Color));
        _t.Tracker.SaveProject(_t.Tracker.Find(_b) with { Group = null });
        Assert.Equal([("b", "Alpenhof")], import.Plan(plan.Entries).Groups); // an import from before there were groups
        Assert.Equal(0, import.Apply(import.Plan(plan.Entries), ["#C2452A"])); // a second time adds no days
        Assert.Empty(import.Plan(plan.Entries).Groups);
        _t.Tracker.Undo();
        Assert.True(_t.Tracker[new(2027, 1, 11)].IsEmpty);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "token"), InlineData(HttpStatusCode.PaymentRequired, "hour"), InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task Toggl_problems_are_explained(HttpStatusCode status, string word)
    {
        var import = new TogglImport(_t.Tracker, new(new FakeToggl { Status = status }), TimeZoneInfo.Utc);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => import.Download("secret", new(2027, 1, 1), Today));
        Assert.Contains(word, e.Message);
    }
}
