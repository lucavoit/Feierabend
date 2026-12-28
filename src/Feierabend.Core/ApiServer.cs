using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static Feierabend.Core.Texts;

namespace Feierabend.Core;

/// <summary>
/// The export interface for other programs (docs/EXPORT.md), on 127.0.0.1 only and with a key. The answers look
/// like those of the Toggl Track API. Requests from web pages are refused. <paramref name="onAppThread"/> runs the work where the tracker lives.
/// </summary>
public sealed class ApiServer(Tracker tracker, Exporter exporter, Func<Func<(int, string)>, Task<(int, string)>> onAppThread) : IDisposable
{
    public const int DefaultPort = 8767;
    private const int MaxHeader = 16 * 1024, MaxBody = 256 * 1024;
    private readonly TogglFormat _format = new(tracker, exporter);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _connections = new(8);
    private TcpListener? _listener;
    private bool _wanted;
    private CancellationTokenSource _stop = new();

    public int Port { get; private set; }
    /// <summary>Why it isn't running although it should.</summary>
    public string? Problem { get; private set; }

    /// <summary>Runs as long as there is a connector whose program could ask.</summary>
    public void Follow()
    {
        var wanted = exporter.Connectors.Any(c => c.Format == ExportFormat.Api);
        if (wanted == _wanted)
            return;
        _wanted = wanted;
        Stop();
        Problem = null;
        if (wanted)
            Start();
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
            Problem = T($"Port {port} can't be used: {e.Message}", $"Port {port} kann nicht verwendet werden: {e.Message}");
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
        if (Asking(r.Headers.GetValueOrDefault("Authorization", "")) is not { } connector)
            return Error(401, "The key is missing or wrong. Send \"Authorization: Bearer\" and the key of your connector from the export page of Feierabend.");
        if (r.Path == "/days/sent")
            return r.Method == "POST" ? PostSent(r, connector) : Error(405, "Use POST.");
        if (r.Method != "GET")
            return Error(405, "Feierabend can only be read this way. Change your times in the app.");
        return r.Path switch
        {
            "/entries" => Period(r) is ({ } from, { } to) ? Ok(_format.Entries(from, to)) : WrongPeriod,
            "/running" => Ok(_format.Current()),
            "/projects" => Ok(_format.Projects()),
            "/days" => Period(r) is ({ } from, { } to) ? Ok(_format.Days(from, to, connector)) : WrongPeriod,
            "/days/ready" => Ok(_format.Ready(connector)),
            _ => Error(404, "Feierabend doesn't have this address. See docs/EXPORT.md for the ones it has."),
        };
    }

    /// <summary>Every program has its own key, so the key says which connector is asking.</summary>
    private Connector? Asking(string login)
    {
        Connector? found = null;
        foreach (var c in exporter.Connectors)
            if (c.Key != "" && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(login), Encoding.UTF8.GetBytes("Bearer " + c.Key)))
                found = c;
        return found;
    }

    private static (int, string) WrongPeriod => Error(400, "Give a period such as from=2027-01-01&to=2027-01-31, at most 400 days. Both days are included.");

    /// <summary>Both days are included. Without them: the last 30 days.</summary>
    private (DateOnly From, DateOnly To)? Period(Request r)
    {
        DateOnly from, to = tracker.Today;
        if (r.Query.TryGetValue("to", out var text) && !Date(text, out to))
            return null;
        from = to.DayNumber > 30 ? to.AddDays(-29) : to;
        if (r.Query.TryGetValue("from", out text) && !Date(text, out from))
            return null;
        return to < from || to.DayNumber - from.DayNumber > 400 ? null : (from, to);
    }

    private static bool Date(string? text, out DateOnly date) => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private sealed record SentDay(string? Date, string? Revision);

    private (int, string) PostSent(Request r, Connector connector)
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
            return Error(400, "Send a list such as [{\"date\": \"2027-01-11\", \"revision\": \"…\"}], with the revision you got with the day.");
        var known = new List<(DateOnly, string)>();
        foreach (var d in days)
        {
            if (!Date(d?.Date, out var date) || exporter.Days(date, date, connector) is not [var day])
                return Error(400, $"{d?.Date ?? "A day without a date"} is not a finished day.");
            known.Add((date, string.IsNullOrEmpty(d!.Revision) ? day.Revision : d.Revision));
        }
        exporter.MarkSent(known, connector.Id);
        return Ok(new { Marked = known.Count });
    }

    private static (int, string) Ok(object? body) => (200, JsonSerializer.Serialize(body, TogglFormat.Json));
    /// <summary>Errors are a plain JSON text, as in Toggl.</summary>
    private static (int, string) Error(int status, string message) => (status, JsonSerializer.Serialize(message, TogglFormat.Json));
}
