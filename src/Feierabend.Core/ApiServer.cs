using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Feierabend.Core;

/// <summary>
/// The export interface for other programs (docs/EXPORT.md): the reading part of the Toggl Track API v9 on
/// 127.0.0.1 only, with a key in place of the API token. Requests from web pages are refused. <paramref name="onAppThread"/> runs the work where the tracker lives.
/// </summary>
public sealed class ApiServer(Tracker tracker, Exporter exporter, Store store, Func<Func<(int, string)>, Task<(int, string)>> onAppThread) : IDisposable
{
    public const int DefaultPort = 8767;
    private const int MaxHeader = 16 * 1024, MaxBody = 256 * 1024;
    /// <summary>Goes where a program has https://api.track.toggl.com/api/v9.</summary>
    public const string BasePath = "/api/v9";
    private readonly TogglFormat _format = new(tracker, exporter);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _connections = new(8);
    private TcpListener? _listener;
    private CancellationTokenSource _stop = new();

    public bool Enabled => store.Setting("api") == "1";
    public int Port { get; private set; }
    /// <summary>Why it isn't running although it is switched on.</summary>
    public string? Problem { get; private set; }
    public string Key => store.Setting("api-key") ?? CreateKey();

    /// <summary>The old key stops working.</summary>
    public void NewKey()
    {
        CreateKey();
        tracker.Announce();
    }

    private string CreateKey()
    {
        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        store.SaveSetting("api-key", key);
        return key;
    }

    public void SetEnabled(bool on)
    {
        store.SaveSetting("api", on ? "1" : "0");
        Stop();
        if (on)
            Start();
        tracker.Announce();
    }

    public void Start(int port = DefaultPort)
    {
        Problem = null;
        try
        {
            _listener = new(IPAddress.Loopback, port);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _stop = new();
            _ = Accept(_listener, _stop.Token);
        }
        catch (SocketException e)
        {
            Problem = $"Port {port} can't be used: {e.Message}";
            Stop();
        }
    }

    private void Stop()
    {
        _stop.Cancel();
        _listener?.Stop();
        _listener = null;
        Port = 0;
    }

    public void Dispose() => Stop();

    private async Task Accept(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
                if (_connections.Wait(0, CancellationToken.None))
                    _ = Task.Run(() => Serve(client, stop), CancellationToken.None);
                else
                    client.Dispose();
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                if (e is not SocketException)
                    return;
            }
        }
    }

    private async Task Serve(TcpClient client, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(Timeout);
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var request = await Read(stream, limit.Token).ConfigureAwait(false);
                var (status, body) = request is null ? Error(400, "This is not a request the export interface understands.") : Gate(request) ?? await onAppThread(() => Answer(request)).ConfigureAwait(false);
                var content = Encoding.UTF8.GetBytes(body);
                var head = $"HTTP/1.1 {status} {(HttpStatusCode)status}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {content.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), limit.Token).ConfigureAwait(false);
                await stream.WriteAsync(content, limit.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // The other program went away.
        }
        finally
        {
            _connections.Release();
        }
    }

    private sealed record Request(string Method, string Path, IReadOnlyDictionary<string, string> Query, IReadOnlyDictionary<string, string> Headers, string Body);

    private static async Task<Request?> Read(NetworkStream stream, CancellationToken ct)
    {
        var data = new byte[MaxHeader + MaxBody];
        int length = 0, end;
        while ((end = data.AsSpan(0, length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (length >= MaxHeader || await stream.ReadAsync(data.AsMemory(length, MaxHeader - length), ct).ConfigureAwait(false) is not (> 0 and var read))
                return null;
            length += read;
        }
        var lines = Encoding.ASCII.GetString(data, 0, end).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3)
            return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
            if (line.IndexOf(':') is > 0 and var colon)
                headers.TryAdd(line[..colon].Trim(), line[(colon + 1)..].Trim());

        var start = end + 4;
        string body;
        if (headers.TryGetValue("Transfer-Encoding", out var encoding))
        {
            // .NET's HttpClient sends JSON in chunks when it doesn't know the length.
            if (!encoding.Equals("chunked", StringComparison.OrdinalIgnoreCase))
                return null;
            var content = new List<byte>();
            while (true)
            {
                int line;
                while ((line = data.AsSpan(start, length - start).IndexOf("\r\n"u8)) < 0)
                    if (!await More().ConfigureAwait(false))
                        return null;
                if (!int.TryParse(Encoding.ASCII.GetString(data, start, line).Split(';')[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size) || size > MaxBody)
                    return null;
                start += line + 2;
                while (length - start < size + 2)
                    if (!await More().ConfigureAwait(false))
                        return null;
                if (size == 0)
                    break;
                content.AddRange(data.AsSpan(start, size));
                start += size + 2;
            }
            body = Encoding.UTF8.GetString([.. content]);
        }
        else
        {
            var size = 0;
            if (headers.TryGetValue("Content-Length", out var text) && (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out size) || size > MaxBody))
                return null;
            while (length - start < size)
                if (!await More().ConfigureAwait(false))
                    return null;
            body = Encoding.UTF8.GetString(data, start, size);
        }

        var target = first[1].Split('?', 2);
        var query = (target.Length > 1 ? target[1] : "").Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First().ElementAtOrDefault(1) ?? ""));
        return new(first[0], target[0].TrimEnd('/'), query, headers, body);

        async Task<bool> More()
        {
            if (length >= data.Length || await stream.ReadAsync(data.AsMemory(length), ct).ConfigureAwait(false) is not (> 0 and var read))
                return false;
            length += read;
            return true;
        }
    }

    /// <summary>Browsers send an Origin, and a page that tricks its way here through DNS has another Host.</summary>
    private (int, string)? Gate(Request r)
    {
        var host = r.Headers.GetValueOrDefault("Host", "");
        if (r.Headers.ContainsKey("Origin") || (host != $"127.0.0.1:{Port}" && host != $"localhost:{Port}"))
            return Error(403, "Only programs on this computer can use the export interface.");
        return null;
    }

    private (int, string) Answer(Request r)
    {
        // Like Toggl: the key is the user name, the password is the word "api_token".
        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(Key + ":api_token"));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(r.Headers.GetValueOrDefault("Authorization", "")), Encoding.UTF8.GetBytes(expected)))
            return Error(403, "Incorrect username and/or password. Use the key from the settings of Feierabend as user name and api_token as password.");
        if (!r.Path.StartsWith(BasePath + "/", StringComparison.Ordinal))
            return Error(404, $"Addresses start with {BasePath}.");
        var path = r.Path[BasePath.Length..];
        if (path == "/me/days/sent")
            return r.Method == "POST" ? PostSent(r) : Error(405, "Use POST.");
        if (r.Method != "GET")
            return Error(405, "Feierabend can only be read this way. Change your times in the app.");
        return path switch
        {
            "/me" => Ok(_format.Me()),
            "/me/time_entries" => GetEntries(r),
            "/me/time_entries/current" => Ok(_format.Current()),
            "/me/projects" => Ok(_format.Projects(r.Query.GetValueOrDefault("include_archived") == "true")),
            "/me/workspaces" or "/workspaces" => Ok(_format.Workspaces()),
            "/workspaces/1/projects" => Ok(_format.Projects(true)),
            "/me/days" => GetDays(r),
            _ => Error(404, "Feierabend doesn't have this address. See docs/EXPORT.md for the ones it has."),
        };
    }

    /// <summary>Without a period: the last nine days. As in Toggl, the end date itself is not included.</summary>
    private (int, string) GetEntries(Request r)
    {
        if (r.Query.ContainsKey("since"))
            return Error(400, "\"since\" is not supported. Use start_date and end_date.");
        DateTime from = tracker.Today.AddDays(-9).ToDateTime(TimeOnly.MinValue), before = DateTime.MaxValue;
        foreach (var name in new[] { "start_date", "end_date", "before" })
        {
            if (!r.Query.TryGetValue(name, out var text))
                continue;
            if (Moment(text) is not { } moment)
                return Error(400, $"{name} has to look like 2027-01-31 or 2027-01-31T00:00:00Z.");
            if (name == "start_date")
                from = moment;
            else
                before = moment;
            if (name == "before" && !r.Query.ContainsKey("start_date"))
                from = moment.AddDays(-9);
        }
        if (before <= from)
            return Error(400, "end_date must be greater than start_date");
        return Ok(_format.Entries(from, before));
    }

    private (int, string) GetDays(Request r)
    {
        if (Moment(r.Query.GetValueOrDefault("start_date")) is not { } from || Moment(r.Query.GetValueOrDefault("end_date")) is not { } before)
            return Error(400, "Give a period, such as start_date=2027-01-01&end_date=2027-02-01. The end date itself is not included.");
        if (before <= from || (before - from).TotalDays > 400)
            return Error(400, "end_date must be greater than start_date, by at most 400 days");
        return Ok(_format.Days(DateOnly.FromDateTime(from), DateOnly.FromDateTime(before)));
    }

    /// <summary>A date, or a moment with its offset, in local time.</summary>
    private DateTime? Moment(string? text)
    {
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.ToDateTime(TimeOnly.MinValue);
        // A "+" that wasn't escaped arrives here as it is, since it is not a form.
        return text?.Contains('T') == true && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment) ? TimeZoneInfo.ConvertTime(moment, tracker.Zone).DateTime : null;
    }

    private sealed record SentDay(string? Date, string? Revision);

    private (int, string) PostSent(Request r)
    {
        IReadOnlyList<SentDay?>? days;
        try
        {
            days = JsonSerializer.Deserialize<IReadOnlyList<SentDay?>>(r.Body, TogglFormat.Json);
        }
        catch (JsonException)
        {
            days = null;
        }
        if (days is not { Count: > 0 })
            return Error(400, "Send a list such as [{\"date\": \"2027-01-11\", \"revision\": \"…\"}], with the revision from /me/days.");
        var known = new List<(DateOnly, string)>();
        foreach (var d in days)
        {
            if (!DateOnly.TryParseExact(d?.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || exporter.Days(date, date) is not [var day])
                return Error(400, $"{d?.Date ?? "A day without a date"} is not a finished day.");
            known.Add((date, string.IsNullOrEmpty(d!.Revision) ? day.Revision : d.Revision));
        }
        exporter.MarkSent(known);
        return Ok(new { Marked = known.Count });
    }

    private static (int, string) Ok(object? body) => (200, JsonSerializer.Serialize(body, TogglFormat.Json));
    /// <summary>Toggl's errors are a plain JSON text, too.</summary>
    private static (int, string) Error(int status, string message) => (status, JsonSerializer.Serialize(message, TogglFormat.Json));
}
