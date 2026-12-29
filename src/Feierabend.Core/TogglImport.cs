using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using static Feierabend.Core.Texts;

namespace Feierabend.Core;

/// <param name="Client">Who the project is for in Toggl. It becomes the group.</param>
public sealed record TogglEntry(string? Project, DateTime Start, DateTime Stop, string? Client = null, string? Color = null);

/// <summary>What an import would do. Nothing is saved until <see cref="TogglImport.Apply"/>.</summary>
public sealed record ImportPlan(IReadOnlyList<Day> Days, IReadOnlyList<string> NewProjects, int Skipped, IReadOnlyList<TogglEntry> Entries)
{
    /// <summary>Projects here that get the group they have in Toggl.</summary>
    public IReadOnlyList<(string Project, string Group)> Groups { get; init; } = [];
}

/// <summary>
/// Copies time entries from Toggl. A day goes from its first to its last entry, and the gaps in between become breaks,
/// so the hours of a day stay what they were in Toggl. Toggl is only read, and the token is not kept.
/// </summary>
public sealed partial class TogglImport(Tracker tracker, HttpClient http, TimeZoneInfo zone)
{
    private const string Api = "https://api.track.toggl.com";
    [System.Text.RegularExpressions.GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial System.Text.RegularExpressions.Regex Hex();
    private const int PageSize = 500, MaxPages = 25; // free accounts get 30 requests an hour

    public async Task<IReadOnlyList<TogglEntry>> Download(string token, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (me, _) = await Call(token, HttpMethod.Get, "/api/v9/me", null, ct);
        var (user, workspace) = (me.GetProperty("id").GetInt64(), me.GetProperty("default_workspace_id").GetInt64());
        var (list, _) = await Call(token, HttpMethod.Get, "/api/v9/me/projects?include_archived=true", null, ct);
        var projects = list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToDictionary(p => p.GetProperty("id").GetInt64(), p => (Name: p.GetProperty("name").GetString()!, Client: Word(p, "client_name"), Color: Word(p, "color"))) : [];

        var result = new List<TogglEntry>();
        // The reports take at most a year at a time.
        for (var start = from; start <= to; start = start.AddYears(1))
        {
            var end = start.AddYears(1).AddDays(-1);
            var body = new Dictionary<string, object>
            {
                ["start_date"] = Text(start), ["end_date"] = Text(end < to ? end : to), ["user_ids"] = new[] { user }, ["page_size"] = PageSize, ["order_by"] = "date", ["order_dir"] = "ASC",
            };
            for (var page = 0; ; page++)
            {
                if (page == MaxPages)
                    throw new InvalidOperationException(T("That is too much for one import. Choose a later start date.", "Das ist zu viel für einen Import. Wähl ein späteres Startdatum."));
                var (rows, headers) = await Call(token, HttpMethod.Post, $"/reports/api/v3/workspace/{workspace}/search/time_entries", body, ct);
                if (rows.ValueKind != JsonValueKind.Array)
                    break;
                foreach (var row in rows.EnumerateArray())
                {
                    (string Name, string? Client, string? Color)? project = row.TryGetProperty("project_id", out var p) && p.ValueKind == JsonValueKind.Number ? projects.GetValueOrDefault(p.GetInt64(), (T("Unknown Toggl project", "Unbekanntes Toggl-Projekt"), null, null)) : null;
                    foreach (var e in row.GetProperty("time_entries").EnumerateArray())
                        if (e.TryGetProperty("stop", out var stop) && stop.ValueKind == JsonValueKind.String) // not the running one
                            result.Add(new(project?.Name, Local(e.GetProperty("start").GetDateTimeOffset()), Local(stop.GetDateTimeOffset()), project?.Client, project?.Color));
                }
                var next = false;
                foreach (var (header, field) in new[] { ("X-Next-ID", "first_id"), ("X-Next-Row-Number", "first_row_number"), ("X-Next-Timestamp", "first_timestamp") })
                    if (headers.TryGetValues(header, out var values) && long.TryParse(values.First(), CultureInfo.InvariantCulture, out var value) && value > 0)
                    {
                        next |= !body.TryGetValue(field, out var old) || !old.Equals(value);
                        body[field] = value;
                    }
                if (!next)
                    break;
            }
        }
        return result;
    }

    private static string? Word(JsonElement of, string name) => of.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
    private DateTime Local(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, zone).DateTime;
    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task<(JsonElement, HttpResponseHeaders)> Call(string token, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, Api + path);
        request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(token.Trim() + ":api_token")));
        if (body is not null)
            request.Content = JsonContent.Create(body);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new InvalidOperationException(T("Toggl can't be reached.", "Toggl ist nicht erreichbar."));
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var said = (await response.Content.ReadAsStringAsync(ct)).Trim(' ', '"', '\n');
                throw new InvalidOperationException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => T("Toggl doesn't accept this token.", "Toggl akzeptiert diesen Token nicht."),
                    HttpStatusCode.PaymentRequired or HttpStatusCode.TooManyRequests => T("Toggl refuses more requests for now. Free accounts have a limit per hour, so try again in an hour.", "Toggl nimmt gerade keine weiteren Anfragen an. Gratiskonten haben ein Limit pro Stunde, also versuch es in einer Stunde noch einmal."),
                    _ => T($"Toggl answered with an error ({(int)response.StatusCode}).", $"Toggl hat mit einem Fehler geantwortet ({(int)response.StatusCode})."),
                } + (said.Length is > 0 and < 200 ? T($" It said: {said}", $" Antwort: {said}") : ""));
            }
            try
            {
                return (await response.Content.ReadFromJsonAsync<JsonElement>(ct), response.Headers);
            }
            catch (JsonException)
            {
                throw new InvalidOperationException(T("Toggl's answer could not be read.", "Die Antwort von Toggl war nicht lesbar."));
            }
        }
    }

    /// <summary>Works out the days. The project ids in them are only right after <see cref="Apply"/>.</summary>
    public ImportPlan Plan(IReadOnlyList<TogglEntry> entries)
    {
        var known = Known();
        var fresh = entries.Select(e => e.Project).OfType<string>().Distinct(StringComparer.CurrentCultureIgnoreCase).Where(p => !known.ContainsKey(p)).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var days = Build(entries, known);
        var add = days.Where(d => d.Date < tracker.Today && tracker[d.Date].IsEmpty).ToList();
        return new(add, fresh, days.Count - add.Count, entries) { Groups = GroupsOf(entries) };
    }

    public int Apply(ImportPlan plan, IReadOnlyList<string> colors)
    {
        var toggl = plan.Entries.Where(e => e.Project is not null).DistinctBy(e => e.Project, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var e in toggl.Where(e => plan.NewProjects.Contains(e.Project!, StringComparer.CurrentCultureIgnoreCase)))
            tracker.AddProject(e.Project!, e.Color is { } c && Hex().IsMatch(c) ? c.ToUpperInvariant() : colors[(tracker.Projects.Count - 1) % colors.Count], null);
        foreach (var (name, group) in GroupsOf(plan.Entries))
            tracker.SaveProject(tracker.Find(Known()[name]) with { Group = tracker.AddGroup(group) });
        return tracker.AddDays(T("Toggl entries imported", "Einträge aus Toggl importiert"), Build(plan.Entries, Known()));
    }

    /// <summary>Projects from an earlier import get their group, too. One that was chosen here stays.</summary>
    private List<(string Project, string Group)> GroupsOf(IReadOnlyList<TogglEntry> entries)
    {
        var known = Known();
        return [.. entries.Where(e => e is { Project: not null, Client: not null }).DistinctBy(e => e.Project, StringComparer.CurrentCultureIgnoreCase)
            .Where(e => known.TryGetValue(e.Project!, out var id) && id != Project.General && tracker.Find(id).Group is null).Select(e => (e.Project!, e.Client!))];
    }

    private Dictionary<string, int> Known()
    {
        var known = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var p in tracker.Projects)
            known.TryAdd(p.Name, p.Id);
        return known;
    }

    private static List<Day> Build(IReadOnlyList<TogglEntry> entries, Dictionary<string, int> projects)
    {
        var days = new SortedDictionary<DateOnly, Day>();
        foreach (var e in entries.OrderBy(e => e.Start))
        {
            var project = e.Project is null ? Project.General : projects.GetValueOrDefault(e.Project, Project.General);
            // An entry over midnight belongs to both days.
            for (var date = DateOnly.FromDateTime(e.Start); date <= DateOnly.FromDateTime(e.Stop); date = date.AddDays(1))
            {
                var midnight = date.ToDateTime(TimeOnly.MinValue);
                var from = Minute(e.Start - midnight);
                var to = Minute(e.Stop - midnight);
                if (to <= from)
                    continue;
                if (!days.TryGetValue(date, out var day))
                    days[date] = day = new(date);
                day.Put(project, from, to);
            }
        }
        return [.. days.Values];

        static int Minute(TimeSpan t) => Math.Clamp((int)Math.Round(t.TotalMinutes, MidpointRounding.AwayFromZero), 0, Day.Length);
    }
}
