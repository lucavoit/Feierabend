using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Feierabend.Core;

/// <summary>
/// The export interface for other programs (docs/EXPORT.md): JSON over HTTP on 127.0.0.1 only, with a key.
/// Requests from web pages are refused. <paramref name="onAppThread"/> runs the work where the tracker lives.
/// </summary>
public sealed class ApiServer(Tracker tracker, Exporter exporter, Store store, Func<Func<(int, string)>, Task<(int, string)>> onAppThread) : IDisposable
{
    public const int DefaultPort = 8767;
    private const int MaxHeader = 16 * 1024, MaxBody = 256 * 1024, MaxDays = 400;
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
        var given = r.Headers.GetValueOrDefault("Authorization", "");
        if (!given.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given[7..].Trim()), Encoding.UTF8.GetBytes(Key)))
            return Error(401, "Send the key from the settings of Feierabend as: Authorization: Bearer <key>");
        return (r.Method, r.Path) switch
        {
            ("GET", "/v1/days") => GetDays(r),
            ("GET", "/v1/projects") => Ok(new { version = Exporter.FormatVersion, projects = tracker.Projects.Select(p => new { p.Name, CostCentre = p.CostCentreOn(tracker.Today), p.Archived }) }),
            ("POST", "/v1/exports") => PostExports(r),
            (_, "/v1/days" or "/v1/projects" or "/v1/exports") => Error(405, $"{r.Method} is not possible here."),
            _ => Error(404, "There is /v1/days, /v1/projects and /v1/exports."),
        };
    }

    private (int, string) GetDays(Request r)
    {
        if (!TryDate(r.Query.GetValueOrDefault("from"), out var from) || !TryDate(r.Query.GetValueOrDefault("to"), out var to))
            return Error(400, "Give the period as /v1/days?from=2027-01-01&to=2027-01-31.");
        if (to < from || to.DayNumber - from.DayNumber > MaxDays)
            return Error(400, $"\"to\" has to be after \"from\", and at most {MaxDays} days later.");
        return (200, Exporter.ToJson(exporter.Days(from, to)));
    }

    private sealed record SentDay(string? Date, string? Revision);
    private sealed record SentDays(IReadOnlyList<SentDay>? Days);

    private (int, string) PostExports(Request r)
    {
        SentDays? sent;
        try
        {
            sent = JsonSerializer.Deserialize<SentDays>(r.Body, Exporter.Json);
        }
        catch (JsonException)
        {
            sent = null;
        }
        if (sent?.Days is not { Count: > 0 } days)
            return Error(400, "Send {\"days\": [{\"date\": \"2027-01-11\", \"revision\": \"…\"}]}, with the revision from /v1/days.");
        var known = new List<(DateOnly, string)>();
        foreach (var d in days)
        {
            if (!TryDate(d?.Date, out var date) || exporter.Days(date, date) is not [var day])
                return Error(400, $"{d?.Date ?? "A day without a date"} is not a finished day.");
            known.Add((date, string.IsNullOrEmpty(d!.Revision) ? day.Revision : d.Revision));
        }
        exporter.MarkSent(known);
        return Ok(new { marked = known.Count });
    }

    private static bool TryDate(string? text, out DateOnly date) => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    private static (int, string) Ok(object body) => (200, JsonSerializer.Serialize(body, Exporter.Json));
    private static (int, string) Error(int status, string message) => (status, JsonSerializer.Serialize(new { error = message }, Exporter.Json));
}
