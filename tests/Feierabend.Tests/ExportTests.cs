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
        Assert.Equal(("08:00", "17:00", 510), (day.In, day.Out, day.Minutes));
        Assert.Equal([new("A; \"quoted\"", "4711", 193), new("B", null, 153), new("General", null, 164)], day.Entries);
        Assert.Equal([new ExportBreak("12:00", "12:30")], day.Breaks);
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
        ExportDay Day() => _e.Days(Yesterday, Yesterday)[0];
        Assert.Equal(SentStatus.New, Day().Status);
        _e.MarkSent([(Yesterday, Day().Revision)]);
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

    private async Task<(HttpClient Client, ApiServer Server)> Serve()
    {
        var gate = new SemaphoreSlim(1);
        var server = new ApiServer(_t.Tracker, _e, _t.Store, async f => { await gate.WaitAsync(); try { return f(); } finally { gate.Release(); } });
        server.Start(0);
        var client = new HttpClient { BaseAddress = new($"http://127.0.0.1:{server.Port}") };
        client.DefaultRequestHeaders.Authorization = new("Bearer", server.Key);
        await Task.Yield();
        return (client, server);
    }

    [Fact]
    public async Task A_helper_reads_days_and_reports_back()
    {
        var (client, server) = await Serve();
        using var _ = server;
        var json = await client.GetFromJsonAsync<JsonElement>("/v1/days?from=2027-01-01&to=2027-01-31");
        var day = json.GetProperty("days")[0];
        Assert.Equal("2027-01-13", day.GetProperty("date").GetString());
        Assert.Equal("new", day.GetProperty("status").GetString());
        Assert.Equal("4711", day.GetProperty("entries")[0].GetProperty("costCentre").GetString());

        var body = new { days = new[] { new { date = "2027-01-13", revision = day.GetProperty("revision").GetString() } } };
        var answer = await client.PostAsJsonAsync("/v1/exports", body); // chunked
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(SentStatus.Sent, _e.Days(Yesterday, Yesterday)[0].Status);
        answer = await client.PostAsync("/v1/exports", new StringContent("{\"days\":[{\"date\":\"2027-01-13\"}]}", Encoding.UTF8, "application/json")); // with a length
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);

        var projects = await client.GetFromJsonAsync<JsonElement>("/v1/projects");
        Assert.Equal(3, projects.GetProperty("projects").GetArrayLength());
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.GetStringAsync("/v1/days?from=2027-01-01&to=2027-01-31")));
    }

    [Fact]
    public async Task Wrong_requests_get_a_reason()
    {
        var (client, server) = await Serve();
        using var _ = server;
        async Task<HttpStatusCode> Get(string path) => (await client.GetAsync(path)).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Get("/v1/days"));
        Assert.Equal(HttpStatusCode.BadRequest, await Get("/v1/days?from=2027-01-31&to=2027-01-01"));
        Assert.Equal(HttpStatusCode.BadRequest, await Get("/v1/days?from=2020-01-01&to=2027-01-01"));
        Assert.Equal(HttpStatusCode.NotFound, await Get("/"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await Get("/v1/exports"));
        foreach (var bad in new[] { "", "[]", "{\"days\":[null]}", "{\"days\":[{\"date\":\"2027-01-14\"}]}" }) // today isn't finished
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/v1/exports", new StringContent(bad))).StatusCode);
        client.DefaultRequestHeaders.Add("Origin", "https://example.com");
        Assert.Equal(HttpStatusCode.Forbidden, await Get("/v1/projects"));
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Host = "example.com";
        Assert.Equal(HttpStatusCode.Forbidden, await Get("/v1/projects"));
        client.DefaultRequestHeaders.Host = null;
        client.DefaultRequestHeaders.Authorization = new("Bearer", "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/v1/projects"));
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/v1/projects"));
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
                response.Content = new StringContent("[{\"id\":1,\"name\":\"b\"},{\"id\":2,\"name\":\"New one\"}]");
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
        Assert.Equal(0, import.Apply(import.Plan(plan.Entries), ["#C2452A"])); // a second time adds nothing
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
