using System.Net.Http.Headers;
using System.Text.Json;

namespace OtterKit;

/// <summary>A release that is newer than the running app, and the page to get it from.</summary>
public sealed record NewVersion(Version Version, string Page);

/// <summary>
/// Asks GitHub once a day for the latest release of an app. It only looks: it downloads and installs nothing, and it sends
/// nothing about the person or the PC. Without a connection it stays quiet and says what it knew before.
/// </summary>
/// <param name="repository">Owner and name, such as "lucavoit/dockhand".</param>
/// <param name="file">Where it remembers the last answer.</param>
public sealed class UpdateCheck(string repository, Version current, string file, HttpClient http, TimeProvider? time = null)
{
    private static readonly TimeSpan Between = TimeSpan.FromDays(1);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private sealed record Known(DateTimeOffset Looked, string? Version);

    /// <summary>The newer version, or null when this one is up to date.</summary>
    /// <param name="now">Ask now, even if the last answer is from today.</param>
    public async Task<NewVersion?> LookAsync(bool now = false, CancellationToken cancel = default)
    {
        var known = Read();
        var age = _time.GetUtcNow() - (known?.Looked ?? DateTimeOffset.MinValue);
        if (now || age >= Between || age < TimeSpan.Zero)
        {
            // A failed try counts as well, or an app without a connection would try again at every look.
            known = new(_time.GetUtcNow(), await AskAsync(cancel).ConfigureAwait(false) ?? known?.Version);
            Write(known);
        }
        return Parse(known?.Version) is { } latest && latest > Whole(current) ? new(latest, $"https://github.com/{repository}/releases/tag/{known!.Version}") : null;
    }

    private async Task<string?> AskAsync(CancellationToken cancel)
    {
        try
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository}/releases/latest");
            ask.Headers.UserAgent.Add(new ProductInfoHeaderValue("OtterKit", "1.0")); // GitHub wants a name
            ask.Headers.Accept.Add(new("application/vnd.github+json"));
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            using var answer = await http.SendAsync(ask, limit.Token).ConfigureAwait(false);
            if (!answer.IsSuccessStatusCode)
                return null;
            using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false));
            var tag = json.RootElement.TryGetProperty("tag_name", out var name) ? name.GetString() : null;
            return Parse(tag) is null ? null : tag;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException || e is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    private static Version? Parse(string? tag) => tag is not null && Version.TryParse(tag.StartsWith('v') ? tag[1..] : tag, out var version) ? Whole(version) : null;

    /// <summary>1.2 and 1.2.0.0 are the same version.</summary>
    private static Version Whole(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    private Known? Read()
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Known>(File.ReadAllText(file)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private void Write(Known known)
    {
        try { File.WriteAllText(file, JsonSerializer.Serialize(known)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // then it asks again next time
    }
}
