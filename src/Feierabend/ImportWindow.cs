using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>Copies projects and entries from Toggl: look first, then import.</summary>
internal sealed class ImportWindow : Window
{
    private readonly CancellationTokenSource _closed = new();

    public ImportWindow(Tracker tracker, HttpMessageHandler? handler = null)
    {
        Title = T("Import from Toggl", "Aus Toggl importieren");
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Paint(BackgroundProperty, "Bg");

        var http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(60);
        var import = new TogglImport(tracker, http, TimeZoneInfo.Local);
        Closed += (_, _) => { _closed.Cancel(); http.Dispose(); };

        var token = new TextBox { Name = "TogglToken", PasswordChar = '•', PlaceholderText = T("API token", "API-Token") }.Say(T("Toggl API token", "API-Token von Toggl"));
        var from = Look.DateField("TogglFrom", new(tracker.Today.Year, 1, 1));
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

        look = Look.Button("TogglLook", T("Look up", "Nachsehen"), async () =>
        {
            if (string.IsNullOrWhiteSpace(token.Text))
            {
                token.Focus();
                return;
            }
            look.IsEnabled = go.IsVisible = false;
            Say(T("Asking Toggl…", "Frage Toggl …"));
            try
            {
                plan = import.Plan(await import.Download(token.Text, DateOnly.FromDateTime(from.SelectedDate ?? tracker.Clock), tracker.Today.AddDays(-1), _closed.Token));
                Say(Describe(plan));
                go.Content = plan.Days.Count == 0 ? T("Take over the groups", "Gruppen übernehmen") : T($"Import {Words.Count(plan.Days.Count, "day")}", $"{Words.Count(plan.Days.Count, "day")} importieren");
                go.IsVisible = plan.Days.Count + plan.Groups.Count > 0;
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
            Say(count == 0 ? T("Your projects are in their groups now.", "Deine Projekte sind jetzt in ihren Gruppen.") : T($"{(count == 1 ? "1 day is" : $"{count} days are")} in Feierabend now. Add the cost centres under Projects.", $"{(count == 1 ? "1 Tag ist" : $"{count} Tage sind")} jetzt in Feierabend. Trag die Kostenstellen unter Projekte ein."));
            go.IsVisible = look.IsVisible = false;
        }, true);
        go.IsVisible = false;

        Content = new Border
        {
            Padding = new(24, 20),
            Child = Look.Stack(12,
                Look.Heading(T("Import from Toggl", "Aus Toggl importieren"), 22),
                Look.Label(T("Copies your projects and the entries up to yesterday. Your clients in Toggl become groups. Gaps between entries become breaks, so each day keeps its hours. Nothing changes in Toggl.", "Übernimmt deine Projekte und die Einträge bis gestern. Kunden aus Toggl werden zu Gruppen. Lücken zwischen Einträgen werden zu Pausen, so behält jeder Tag seine Stunden. In Toggl ändert sich nichts."), color: "Dim"),
                Look.Stack(4, Look.Label(T("API token", "API-Token"), 14, FontWeight.Medium), token, Look.Label(T("You find it at the bottom of your profile page in Toggl. It is used once and not saved.", "Du findest ihn unten auf deiner Profilseite in Toggl. Er wird einmal verwendet und nicht gespeichert."), 14, color: "Dim")),
                Look.Stack(4, Look.Label(T("Start with", "Beginnen mit"), 14, FontWeight.Medium), from),
                status,
                Look.Side(go, look, Look.Button("TogglClose", T("Close", "Schließen"), Close))),
        };
    }

    private static string Describe(ImportPlan plan)
    {
        if (plan.Days.Count == 0)
            return plan.Groups.Count > 0 ? T("There are no new days, but your projects can get their groups: ", "Es gibt keine neuen Tage, aber deine Projekte können ihre Gruppen bekommen: ") + string.Join(", ", plan.Groups.Select(g => g.Group).Distinct()) + "."
                : plan.Skipped > 0 ? T("All these days already have times in Feierabend.", "An all diesen Tagen gibt es schon Zeiten in Feierabend.") : T("No entries in this period.", "Keine Einträge in diesem Zeitraum.");
        var text = T($"Found {Words.Count(plan.Days.Count, "day")}, from {plan.Days[0].Date.In("d MMM yyyy")} to {plan.Days[^1].Date.In("d MMM yyyy")}.", $"{Words.Count(plan.Days.Count, "day")} gefunden, von {plan.Days[0].Date.In("d MMM yyyy")} bis {plan.Days[^1].Date.In("d MMM yyyy")}.");
        if (plan.NewProjects.Count > 0)
            text += T(" New projects: ", " Neue Projekte: ") + string.Join(", ", plan.NewProjects.Take(8)) + (plan.NewProjects.Count > 8 ? T($" and {plan.NewProjects.Count - 8} more", $" und {plan.NewProjects.Count - 8} weitere") : "") + ".";
        if (plan.Skipped > 0)
            text += T($" {(plan.Skipped == 1 ? "1 day is" : $"{plan.Skipped} days are")} left out because you already have times there.", $" {(plan.Skipped == 1 ? "1 Tag wird" : $"{plan.Skipped} Tage werden")} ausgelassen, weil du dort schon Zeiten hast.");
        return text;
    }
}
