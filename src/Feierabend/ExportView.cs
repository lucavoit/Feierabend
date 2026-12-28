using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>A week or a month, counted back from the current one.</summary>
internal sealed record ExportPeriod(bool Month, int Back)
{
    public (DateOnly From, DateOnly To) Dates(DateOnly today)
    {
        if (Month)
        {
            var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-Back);
            return (first, first.AddMonths(1).AddDays(-1));
        }
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7) - Back * 7);
        return (monday, monday.AddDays(6));
    }
}

/// <summary>Hours per cost centre and day, ready to hand over.</summary>
internal sealed class ExportView : UserControl
{
    private static readonly int[] Steps = [0, 5, 15, 30];

    public ExportView(Tracker tracker, Exporter exporter, ExportPeriod period, Action<ExportPeriod> show, Func<string, Control?> says)
    {
        var (from, to) = period.Dates(tracker.Today);
        var days = exporter.Days(from, to);
        string Date(DateOnly d, string format) => d.In(format);

        var title = Look.Heading(period.Month ? Date(from, "MMMM yyyy") : $"{Date(from, "d MMM")} {T("to", "bis")} {Date(to, "d MMM")}", 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var next = Look.Arrow("ExportNext", "›", () => show(period with { Back = period.Back - 1 })).Say(T("Later", "Später"));
        next.IsEnabled = period.Back > 0;
        var kind = new ComboBox { Name = "ExportKind", ItemsSource = new[] { T("Week", "Woche"), T("Month", "Monat") }, SelectedIndex = period.Month ? 1 : 0, MinHeight = 38 }.Say(T("Period", "Zeitraum"));
        kind.SelectionChanged += (_, _) => show(new(kind.SelectedIndex == 1, 0));
        var rounding = new ComboBox { Name = "ExportRounding", ItemsSource = new[] { T("Exact minutes", "Genaue Minuten"), T("Rounded to 5 minutes", "Auf 5 Minuten gerundet"), T("Rounded to 15 minutes", "Auf 15 Minuten gerundet"), T("Rounded to 30 minutes", "Auf 30 Minuten gerundet") }, SelectedIndex = Math.Max(0, Array.IndexOf(Steps, exporter.Rounding)), MinHeight = 38 }.Say(T("Rounding", "Rundung"));
        rounding.SelectionChanged += (_, _) => exporter.SetRounding(Steps[rounding.SelectedIndex]);
        var body = Look.Stack(14, Look.Side(title, Look.Arrow("ExportPrevious", "‹", () => show(period with { Back = period.Back + 1 })).Say(T("Earlier", "Früher")), next, kind, rounding));
        body.Margin = new(28, 22);
        Content = new Grid { ColumnDefinitions = { new(GridLength.Star) { MaxWidth = 860 } }, Children = { body } };

        if (days.Count == 0)
        {
            body.Children.Add(says(T("No finished days here yet. Clock out once, and that day is ready to send.", "Hier gibt es noch keine fertigen Tage. Stemple einmal aus, dann kannst du den Tag übermitteln."))
                ?? Look.Label(T("No finished days here yet.", "Hier gibt es noch keine fertigen Tage."), color: "Dim"));
            return;
        }

        var (unsent, changed) = (days.Count(d => d.Status == SentStatus.New), days.Count(d => d.Status == SentStatus.Changed));
        var answer = Look.Label((unsent, changed) switch
        {
            (0, 0) => T("Everything here is sent", "Hier ist alles übermittelt"),
            (0, _) => T($"{Words.Count(changed, "day")} changed after you sent {(changed == 1 ? "it" : "them")}", $"{Words.Count(changed, "day")} nach dem Übermitteln geändert"),
            (_, 0) => T($"{Words.Count(unsent, "day")} still to send, {Long(days.Where(d => d.Status == SentStatus.New).Sum(d => d.Minutes))}", $"{Words.Count(unsent, "day")} noch zu übermitteln, {Long(days.Where(d => d.Status == SentStatus.New).Sum(d => d.Minutes))}"),
            _ => T($"{Words.Count(unsent, "day")} still to send, {changed} changed after you sent {(changed == 1 ? "it" : "them")}", $"{Words.Count(unsent, "day")} noch zu übermitteln, {changed} nach dem Übermitteln geändert"),
        }, 16);
        answer.Name = "ExportAnswer";
        body.Children.Add(answer);
        var pending = days.Where(d => d.Status != SentStatus.Sent).ToList();
        var mark = Look.Button("MarkSent", T("Mark as sent", "Als übermittelt markieren"), () => exporter.MarkSent(pending.Select(d => (d.Date, d.Revision))));
        mark.IsEnabled = pending.Count > 0;
        var name = $"feierabend-{Date(from, "yyyy-MM-dd")}-{Date(to, "yyyy-MM-dd")}";
        body.Children.Add(Look.Side(
            Look.Button("SaveCsv", T("Save for Excel", "Für Excel speichern"), () => Save(name + ".csv", T("Table", "Tabelle"), Exporter.ToCsv(days, CultureInfo.CurrentCulture), true), true),
            Look.Button("SaveJson", T("Save as JSON", "Als JSON speichern"), () => Save(name + ".json", "JSON", new TogglFormat(tracker, exporter).DaysAsJson(from, to), false)),
            mark));

        var missing = days.SelectMany(d => d.Entries).Where(e => e.CostCentre is null).Select(e => e.Project.Name).Distinct().ToList();
        if (missing.Count > 0)
            body.Children.Add(Note(T($"No cost centre yet: {string.Join(", ", missing)}. Add it under Projects.", $"Noch ohne Kostenstelle: {string.Join(", ", missing)}. Trag sie unter Projekte ein.")));
        var open = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays).Where(d => d < tracker.Today && tracker[d].IsOpen).ToList();
        if (open.Count > 0)
            body.Children.Add(Note(T($"Without a clock-out and not included: {string.Join(", ", open.Select(d => Date(d, "ddd d MMM")))}.", $"Nicht ausgestempelt und deshalb nicht dabei: {string.Join(", ", open.Select(d => Date(d, "ddd d MMM")))}.")));

        var totals = days.SelectMany(d => d.Entries).GroupBy(e => (e.CostCentre, Name: e.CostCentre is null ? e.Project.Name : "")).Select(g => (g.Key, Names: string.Join(", ", g.Select(e => e.Project.Name).Distinct()), Minutes: g.Sum(e => e.Minutes))).OrderByDescending(g => g.Minutes).ToList();
        var table = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto"), ColumnSpacing = 18 };
        void Line(Control?[] cells, bool rule)
        {
            var row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new(GridLength.Auto));
            if (rule)
            {
                var line = new Border { BorderThickness = new(0, 1, 0, 0) }.Paint(Border.BorderBrushProperty, "Line");
                Grid.SetRow(line, row);
                Grid.SetColumnSpan(line, 4);
                table.Children.Add(line);
            }
            for (var i = 0; i < cells.Length; i++)
                if (cells[i] is { } cell)
                {
                    cell.Margin = new(0, 9);
                    Grid.SetRow(cell, row);
                    Grid.SetColumn(cell, i);
                    table.Children.Add(cell);
                }
        }
        TextBlock Hours(int minutes, FontWeight weight)
        {
            var text = Look.Label(Duration(minutes), 15, weight);
            text.TextAlignment = TextAlignment.Right;
            return text;
        }
        foreach (var d in days)
        {
            var parts = new WrapPanel { ItemSpacing = 16, LineSpacing = 4 }.With(d.Entries.Select(e => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Look.Dot(e.Project.Color), Look.Label($"{e.Project.Name} {Duration(e.Minutes)}", 14) } }));
            var (word, color) = d.Status switch { SentStatus.Sent => (T("Sent", "Übermittelt"), "Dim"), SentStatus.Changed => (T("Changed since", "Seither geändert"), "Hot"), _ => (T("Not sent", "Nicht übermittelt"), "Ink") };
            var status = Look.Label(word, 15, d.Status == SentStatus.Changed ? FontWeight.Medium : FontWeight.Normal, color);
            status.Name = $"Status_{d.Date.Day}";
            Line([Look.Label(Date(d.Date, "ddd d MMM"), color: "Ink"), parts, Hours(d.Minutes, FontWeight.Normal), status], table.RowDefinitions.Count > 0);
        }
        Line([Look.Label(T("Total", "Summe"), weight: FontWeight.Medium), null, Hours(days.Sum(d => d.Minutes), FontWeight.Medium)], true);
        body.Children.Add(table);

        var sum = Look.Stack(6, Look.Label(T("Per cost centre", "Je Kostenstelle"), weight: FontWeight.Medium));
        foreach (var t in totals)
            sum.Children.Add(Look.Line(Look.Label(t.Key.CostCentre is { } code ? $"{code}  ({t.Names})" : t.Names), Hours(t.Minutes, FontWeight.Normal)));
        sum.Width = 420;
        sum.HorizontalAlignment = HorizontalAlignment.Left;

        body.Children.Add(sum);
        body.Children.Add(Look.Label(T("Other programs can also read these days directly. Switch that on in the settings, under App.", "Andere Programme können diese Tage auch direkt lesen. Schalte das in den Einstellungen unter App ein."), 14, color: "Dim"));
    }

    private static Border Note(string text) => new Border { Padding = new(14, 10), CornerRadius = new(10), Child = Look.Label(text) }.Paint(Border.BackgroundProperty, "Soft");

    private async void Save(string name, string kind, string text, bool forExcel)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = name, FileTypeChoices = [new(kind) { Patterns = ["*" + Path.GetExtension(name)] }] });
        if (file is null)
            return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(forExcel)); // Excel needs the mark at the start to read umlauts
            await writer.WriteAsync(text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (top as MainWindow)?.Tell(T("The file can't be saved. Is it open in another program?", "Die Datei kann nicht gespeichert werden. Ist sie in einem anderen Programm offen?"));
        }
    }
}
