using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;

namespace Feierabend;

/// <summary>Copies projects and entries from Toggl: look first, then import.</summary>
internal sealed class ImportWindow : Window
{
    private readonly CancellationTokenSource _closed = new();

    public ImportWindow(Tracker tracker, HttpMessageHandler? handler = null)
    {
        Title = "Import from Toggl";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Paint(BackgroundProperty, "Bg");

        var http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(60);
        var import = new TogglImport(tracker, http, TimeZoneInfo.Local);
        Closed += (_, _) => { _closed.Cancel(); http.Dispose(); };

        var token = new TextBox { Name = "TogglToken", PasswordChar = '•', PlaceholderText = "API token" }.Say("Toggl API token");
        var from = new CalendarDatePicker { Name = "TogglFrom", SelectedDate = new DateTime(tracker.Today.Year, 1, 1), HorizontalAlignment = HorizontalAlignment.Left };
        var status = Look.Label("");
        status.Name = "TogglStatus";
        status.IsVisible = false;
        ImportPlan? plan = null;
        Button look = null!, go = null!;

        void Say(string text)
        {
            status.Text = text;
            status.IsVisible = true;
        }

        look = Look.Button("TogglLook", "Look up", async () =>
        {
            if (string.IsNullOrWhiteSpace(token.Text))
            {
                token.Focus();
                return;
            }
            look.IsEnabled = go.IsVisible = false;
            Say("Asking Toggl…");
            try
            {
                plan = import.Plan(await import.Download(token.Text, DateOnly.FromDateTime(from.SelectedDate ?? tracker.Clock), tracker.Today.AddDays(-1), _closed.Token));
                Say(Describe(plan));
                go.Content = plan.Days.Count == 1 ? "Import 1 day" : $"Import {plan.Days.Count} days";
                go.IsVisible = plan.Days.Count > 0;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (InvalidOperationException e)
            {
                Say(e.Message);
            }
            look.IsEnabled = true;
        });
        go = Look.Button("TogglImport", "", () =>
        {
            var count = import.Apply(plan!, Look.Palette);
            Say($"{(count == 1 ? "1 day is" : $"{count} days are")} in Feierabend now. Add the cost centres under Projects.");
            go.IsVisible = look.IsVisible = false;
        }, true);
        go.IsVisible = false;

        Content = new Border
        {
            Padding = new(24, 20),
            Child = Look.Stack(12,
                Look.Heading("Import from Toggl", 22),
                Look.Label("Copies your projects and the entries up to yesterday. Gaps between entries become breaks, so each day keeps its hours. Nothing changes in Toggl.", color: "Dim"),
                Look.Stack(4, Look.Label("API token", 14, FontWeight.SemiBold), token, Look.Label("You find it at the bottom of your profile page in Toggl. It is used once and not saved.", 14, color: "Dim")),
                Look.Stack(4, Look.Label("Start with", 14, FontWeight.SemiBold), from),
                status,
                Look.Side(go, look, Look.Button("TogglClose", "Close", Close))),
        };
    }

    private static string Describe(ImportPlan plan)
    {
        if (plan.Days.Count == 0)
            return plan.Skipped > 0 ? "All these days already have times in Feierabend." : "No entries in this period.";
        var text = $"Found {(plan.Days.Count == 1 ? "1 day" : $"{plan.Days.Count} days")}, from {plan.Days[0].Date.ToString("d MMM yyyy", CultureInfo.InvariantCulture)} to {plan.Days[^1].Date.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}.";
        if (plan.NewProjects.Count > 0)
            text += $" New projects: {string.Join(", ", plan.NewProjects.Take(8))}{(plan.NewProjects.Count > 8 ? $" and {plan.NewProjects.Count - 8} more" : "")}.";
        if (plan.Skipped > 0)
            text += $" {(plan.Skipped == 1 ? "1 day is" : $"{plan.Skipped} days are")} left out because you already have times there.";
        return text;
    }
}
