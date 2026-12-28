// Takes the hours from Feierabend and enters them somewhere else.
// Everything about that other place belongs into Enter. The rest can stay as it is.
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8; // Feierabend shows what is printed here
var tryOnly = args.Contains("--try"); // prints what it would do, and enters and reports nothing

// Feierabend sets both when it starts this program. To start it yourself, set FEIERABEND_KEY.
var url = Environment.GetEnvironmentVariable("FEIERABEND_URL") ?? "http://127.0.0.1:8767";
if (Environment.GetEnvironmentVariable("FEIERABEND_KEY") is not { Length: > 0 } key)
    return Fail("FEIERABEND_KEY is missing. Copy the key of your connector from the export page.");

var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
using var feierabend = new HttpClient { BaseAddress = new Uri(url) };
feierabend.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);

try
{
    var days = await feierabend.GetFromJsonAsync<Day[]>("/days/ready", json) ?? [];
    foreach (var day in days)
    {
        Console.WriteLine($"Entering {day.Date:d MMMM}");
        await Enter(day);
        if (tryOnly)
            continue;
        // Report each day right away. If a later one fails, this one isn't entered twice.
        var answer = await feierabend.PostAsJsonAsync("/days/sent", new[] { new { day.Date, day.Revision } }, json);
        answer.EnsureSuccessStatusCode();
    }
    Console.WriteLine(days.Length == 0 ? "Nothing to enter" : $"Done, {days.Length} days");
    return 0;
}
catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized)
{
    return Fail("Feierabend doesn't know this key.");
}
catch (HttpRequestException e) when (e.StatusCode is null)
{
    return Fail("Feierabend can't be reached. Is it running?");
}
catch (Exception e)
{
    return Fail(e.Message);
}

async Task Enter(Day day)
{
    foreach (var booking in day.CostCentres)
    {
        var hours = booking.Duration / 3600m;
        if (tryOnly)
        {
            Console.WriteLine($"  {booking.CostCentre}: {hours:0.00} h");
            continue;
        }
        // Enter it here, for example with Playwright.
        await Task.CompletedTask;
    }
}

static int Fail(string text)
{
    Console.Error.WriteLine(text); // Feierabend shows it on the export page
    return 1;
}

record Day(DateOnly Date, Booking[] CostCentres, string Revision);
record Booking(string? CostCentre, int Duration);
