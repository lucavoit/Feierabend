using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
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
        var monday = today.AddDays(-ExportDates.Weekday(today) - Back * 7);
        return (monday, monday.AddDays(6));
    }
}

/// <summary>What is open on the export page. Lives as long as the window, because the page is built anew after every change.</summary>
internal sealed class ExportState
{
    public int? Selected { get; set; }
    /// <summary>A connector that is being set up. It isn't saved before the last step.</summary>
    public Connector? Draft { get; set; }
    public bool Details { get; set; }
    public bool Settings { get; set; }
    public bool Once { get; set; }
    public ExportPeriod Period { get; set; } = new(false, 0);
    /// <summary>The day whose projects are shown.</summary>
    public DateOnly? Open { get; set; }
    /// <summary>What is typed as the name of a new connector.</summary>
    public string? Name { get; set; }
    /// <summary>Asks once more before a connector is removed.</summary>
    public bool Removing { get; set; }
    /// <summary>A new key was made, and the program that had the old one needs it.</summary>
    public bool NewKey { get; set; }
    /// <summary>The program of the user that is sending right now.</summary>
    public ProgramRun? Run { get; set; }
    /// <summary>What went wrong the last time, until the next try.</summary>
    public (int Connector, string Text)? Problem { get; set; }

    /// <summary>Back to the days of a connector.</summary>
    public void Close() => (Draft, Name, Details, Settings, Once, Open, Removing, NewKey) = (null, null, false, false, false, null, false, false);
}

/// <summary>The connectors on top, and below them the days of one, its settings or the few questions that set it up.</summary>
internal sealed class ExportView : UserControl
{
    private static readonly int[] Steps = [0, 5, 15, 30];
    private const string Guide = "https://github.com/madebyotters/feierabend/blob/main/docs/EXPORT.md";
    private const string CalendarIcon = "M4,6h16v14H4ZM4,10h16M8,3v4M16,3v4";

    internal static readonly IReadOnlyDictionary<ExportFormat, (string Color, string Icon)> Looks = new Dictionary<ExportFormat, (string, string)>
    {
        [ExportFormat.Api] = ("#3B7DC4", "M8,3v5M16,3v5M6,8h12v4a6,6 0 0 1 -12,0ZM12,18v3"),
        [ExportFormat.Excel] = ("#23866A", "M4,5h16v14H4ZM4,10h16M4,14.5h16M10,5v14"),
        [ExportFormat.Json] = ("#8A5CC2", "M9,4c-3,0 -2,3 -2,5s-1,3 -3,3c2,0 3,1 3,3s-1,5 2,5M15,4c3,0 2,3 2,5s1,3 3,3c-2,0 -3,1 -3,3s1,5 -2,5"),
    };

    private static readonly (RuleKind Kind, string Color, string Icon)[] RuleLooks =
    [
        (RuleKind.Weekly, "#3B7DC4", CalendarIcon + "M8,15h8"), (RuleKind.Biweekly, "#8A5CC2", CalendarIcon + "M8,14h3M13,17h3"),
        (RuleKind.First, "#23866A", CalendarIcon + "M8,14h0.1"), (RuleKind.Last, "#E08A1E", CalendarIcon + "M16,16.5h0.1"),
        (RuleKind.Monthly, "#C9568C", CalendarIcon + "M11,13.5l1.5,-1v5"), (RuleKind.Daily, "#1B6F8A", CalendarIcon + "M9,15l2,2 4,-4"),
    ];

    private readonly Tracker _tracker;
    private readonly Exporter _exporter;
    private readonly ApiServer _api;
    private readonly ExportState _state;
    private readonly Action _build;
    private readonly Action<DateOnly> _showWeek;
    private readonly Func<string, Control?> _says;
    private TextBlock? _name, _said;

    public ExportView(Tracker tracker, Exporter exporter, ApiServer api, ExportState state, Action build, Action<DateOnly> showWeek, Func<string, Control?> says)
    {
        (_tracker, _exporter, _api, _state, _build, _showWeek, _says) = (tracker, exporter, api, state, build, showWeek, says);
        var connectors = exporter.Connectors;
        if (state.Selected is not { } chosen || exporter[chosen] is null)
            state.Selected = (connectors.FirstOrDefault(c => exporter.DueSince(c) is not null) ?? connectors.FirstOrDefault())?.Id;

        var body = Look.Stack(24);
        if (state.Once)
            Once(body);
        else if (state.Draft is { } draft)
            body.Children.Add(state.Details ? Details(draft) : When(draft));
        else if (state.Selected is { } id && exporter[id] is { } connector)
            body.Children.AddRange([Look.Stack(10, Tiles(), Add()), state.Settings ? Settings(connector) : Days(connector)]);
        else
            body.Children.AddRange(
            [
                Look.Stack(6, Look.Heading(T("Where do your hours go?", "Wohin gehen deine Stunden?"), 24),
                    Look.Label(T("Pick a format, and two short questions set up your first connector. You can add more at any time.", "Wähl ein Format aus, zwei kurze Fragen richten deinen ersten Connector ein. Weitere kannst du jederzeit dazunehmen."), color: "Dim")),
                Formats(), OnceLink(),
            ]);
        body.Margin = new(28, 22);
        Content = new Grid { ColumnDefinitions = { new(GridLength.Star) { MaxWidth = 900 } }, Children = { body } };
    }

    private Button OnceLink()
    {
        var link = Look.Quiet("ExportOnce", T("Just export once", "Nur einmal exportieren"), () => Show(s => s.Once = true));
        (link.HorizontalAlignment, link.Margin) = (HorizontalAlignment.Left, new(-8, 0, 0, 0));
        return link;
    }

    private void Show(Action<ExportState> change)
    {
        change(_state);
        _build();
    }

    internal static string NameOf(ExportFormat format) => format switch
    {
        ExportFormat.Api => "API",
        ExportFormat.Excel => "Excel/CSV",
        _ => "JSON",
    };

    private static string About(ExportFormat format) => format switch
    {
        ExportFormat.Api => T("Your own program reads your hours and enters them somewhere", "Dein eigenes Programm liest deine Stunden und trägt sie irgendwo ein"),
        ExportFormat.Excel => T("Saves a table you can send or copy from", "Speichert eine Tabelle zum Schicken oder Kopieren"),
        _ => T("Saves a file for tools that read JSON", "Speichert eine Datei für Werkzeuge, die JSON lesen"),
    };

    /// <summary>An icon on a square in its colour.</summary>
    private static Border Badge(string icon, string color, double size = 40) => new()
    {
        Width = size, Height = size, CornerRadius = new(size / 4), Background = Look.Paint(color), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
        Child = Look.Line(icon, Look.White, size * .58),
    };

    // The connectors stay on top, whatever is open below them.

    private UniformGrid Tiles()
    {
        var tiles = new UniformGrid { Columns = 3, ColumnSpacing = 14, RowSpacing = 12 };
        foreach (var c in _exporter.Connectors)
        {
            var (color, icon) = Looks[c.Format];
            var (on, due) = (_state.Selected == c.Id, _exporter.DueSince(c) is not null);
            var status = Look.Label(DueText(c), 14, color: due ? "Ink" : "Dim");
            status.Name = $"Connector_{c.Id}";
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            if (due)
                line.Children.Add(Sun());
            line.Children.Add(status);
            var name = Look.Label(c.Name);
            (name.TextWrapping, name.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
            if (on)
                _name = name;
            var tile = Tile($"Tile_{c.Id}", Beside(Badge(icon, color), Look.Stack(1, name, line)), color, () => Show(s => { s.Close(); s.Selected = c.Id; })).Say($"{c.Name}, {NameOf(c.Format)}, {status.Text}");
            (tile.Padding, tile.BorderThickness) = (new(14, 12), new(on ? 2 : 1));
            if (on)
                tile.BorderBrush = Look.Paint(color);
            tiles.Children.Add(tile);
        }
        return tiles;
    }

    /// <summary>All formats, to add another connector.</summary>
    private WrapPanel Add()
    {
        var label = Look.Label(T("Add", "Dazunehmen"), 14, color: "Dim");
        label.Margin = new(0, 0, 4, 0);
        return Look.Side([label, .. Enum.GetValues<ExportFormat>().Select(format =>
        {
            var (color, icon) = Looks[format];
            var add = Look.Quiet("Add_" + format, "", () => SetUp(format)).Say(T($"Add a connector: {NameOf(format)}", $"Connector dazunehmen: {NameOf(format)}"));
            add.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { Badge(icon, color, 22), Look.Label(NameOf(format), 14) } };
            return (Control)add;
        })]);
    }

    /// <summary>All formats in large, as long as there is no connector.</summary>
    private Grid Formats()
    {
        var tiles = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 14 };
        foreach (var format in Enum.GetValues<ExportFormat>())
        {
            var (color, icon) = Looks[format];
            var texts = Look.Stack(6, Look.Label(NameOf(format), 17), Look.Label(About(format), 14, color: "Dim"), Look.Label(T("Set up", "Einrichten"), 14, color: "Clocked"));
            var tile = Tile("Add_" + format, Look.Stack(16, Badge(icon, color, 52), texts), color, () => SetUp(format)).Say($"{NameOf(format)}, {About(format)}");
            tile.Padding = new(20, 22);
            Grid.SetColumn(tile, (int)format);
            tiles.Children.Add(tile);
        }
        return tiles;
    }

    private static Button Tile(string name, Control content, string color, Action click)
    {
        var tile = Look.Card(name, content, click, false);
        ToolTip.SetTip(tile, null);
        tile.CornerRadius = new(14);
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
            tile.Resources["ButtonBackground" + state] = Look.Tint(color, state == "" ? .09 : .16);
        tile.Background = Look.Tint(color, .09);
        return tile;
    }

    private static Grid Beside(Control icon, Control texts)
    {
        Grid.SetColumn(texts, 1);
        return new() { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Children = { icon, texts } };
    }

    private static Ellipse Sun() => new() { Width = 9, Height = 9, Fill = Look.Sun, VerticalAlignment = VerticalAlignment.Center };

    private void SetUp(ExportFormat format) => Show(s =>
    {
        s.Close();
        s.Draft = _exporter.Draft(format) with { Target = format == ExportFormat.Api || Launch.InFlatpak ? null : DefaultFolder };
    });

    /// <summary>Null where there is no folder for documents. Then the app asks each time.</summary>
    private static string? DefaultFolder => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) is { Length: > 0 } documents ? System.IO.Path.Combine(documents, "Feierabend") : null;

    private string DueText(Connector c)
    {
        if (_exporter.DueSince(c) is { } due)
            return due == _tracker.Today ? T("Due today", "Heute fällig") : T($"Due since {due.In("ddd d MMM")}", $"Fällig seit {due.In("ddd d MMM")}");
        return _exporter.Coming(c, 2).FirstOrDefault(d => d.Date > _tracker.Today) is { } next ? T($"Next on {next.Date.In("ddd d MMM")}", $"Nächstes Mal {next.Date.In("ddd d MMM")}") : T("No fixed days", "Keine fixen Tage");
    }

    // Setting up: when, and a few details

    private Grid When(Connector draft)
    {
        var parts = Look.Stack(8, Step(1, draft.Format), Look.Heading(IsProgram(draft) ? T("When do you sync?", "Wann übermittelst du?") : T("When do you export?", "Wann exportierst du?"), 24));
        var hint = Look.Label(T("Pick one or more days. They can be combined.", "Wähl einen oder mehrere Tage aus, sie lassen sich kombinieren."), color: "Dim");
        hint.Margin = new(0, 0, 0, 10);
        parts.Children.Add(hint);
        foreach (var (kind, color, icon) in RuleLooks)
        {
            var on = draft.Rules.Any(r => r.Kind == kind);
            var label = Look.Label(RuleName(kind));
            Grid.SetColumn(label, 1);
            var row = Look.Row("Rule_" + kind, new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 14, Children = { Badge(icon, color, 34), label } }, () => Change(on ? [.. draft.Rules.Where(r => r.Kind != kind)] : [.. draft.Rules, NewRule(kind)]));
            row.Say(on ? T($"{label.Text}, chosen", $"{label.Text}, gewählt") : label.Text!);
            ToolTip.SetTip(row, null);
            row.Padding = new(12, 8);
            var item = new Border { CornerRadius = new(12), BorderThickness = new(1), Child = Look.Stack(0, row) };
            if (!on)
                item.Paint(Border.BorderBrushProperty, "Line");
            else
            {
                (item.Background, item.BorderBrush) = (Look.Tint(color, .1), Look.Paint(color));
                if (Choices(draft.Rules, kind, color, Change) is { } choices)
                {
                    choices.Margin = new(60, 0, 12, 12);
                    ((StackPanel)item.Child!).Children.Add(choices);
                }
            }
            parts.Children.Add(item);
        }
        var next = Look.Button("ExportNextStep", T("Continue", "Weiter"), () => Show(s => s.Details = true), true);
        next.IsEnabled = draft.Rules.Count > 0;
        parts.Children.Add(Foot(next, () => Show(s => s.Close())));
        parts.Children.Add(Left(Look.Quiet("NoRules", T("No fixed days, I export when I like", "Keine fixen Tage, ich exportiere, wann ich will"), () => Show(s => (s.Draft, s.Details) = (draft with { Rules = [] }, true)), "Dim")));

        return Columns(parts, draft.Rules.Count == 0 ? Look.Stack(0) : Look.Stack(18, Look.Label(Sentence(draft.Rules)), Upcoming(draft, 5)));

        void Change(IReadOnlyList<ExportRule> rules) => Show(s => s.Draft = draft with { Rules = rules });
    }

    /// <summary>The weekdays or the day of the month that belong to a rule.</summary>
    private Control? Choices(IReadOnlyList<ExportRule> rules, RuleKind kind, string color, Action<IReadOnlyList<ExportRule>> change)
    {
        if (kind == RuleKind.Monthly)
        {
            var rule = rules.First(r => r.Kind == kind);
            return DayOfMonth("RuleDay", rule, r => change([.. rules.Select(x => x == rule ? r : x)]));
        }
        if (kind is not (RuleKind.Weekly or RuleKind.Biweekly))
            return null;
        var mine = rules.Where(r => r.Kind == kind).ToList();
        var days = Enumerable.Range(0, 7).Where(d => _tracker.Goals.Contract[d] > 0 || mine.Any(r => r.Value == d)).ToList();
        var row = Look.Side((days.Count > 0 ? days : [0, 1, 2, 3, 4]).Select(d =>
        {
            var on = mine.Any(r => r.Value == d);
            var chip = Look.Button($"{kind}_{d}", ShortDay(d), () => change(on ? mine.Count == 1 ? rules : [.. rules.Where(r => r != mine.First(m => m.Value == d))] : [.. rules, mine[0] with { Value = d }]));
            (chip.Width, chip.Padding, chip.CornerRadius) = (50, new(0), new(10));
            if (on)
                Look.Fill(chip, Look.Paint(color), Look.White);
            chip.Say(on ? T($"{Texts.Days[d]}, chosen", $"{Texts.Days[d]}, gewählt") : Texts.Days[d]);
            return chip;
        }));
        if (kind == RuleKind.Biweekly)
            row.Children.Add(WhichWeek("RuleWeek", mine[0], r => change([.. rules.Select(x => x.Kind == kind ? x with { Odd = r.Odd } : x)])));
        return row;
    }

    private ComboBox WhichWeek(string name, ExportRule rule, Action<ExportRule> change)
    {
        var first = _tracker.Today.AddDays((rule.Value - ExportDates.Weekday(_tracker.Today) + 7) % 7);
        var weeks = Combo(name, T("Which weeks", "Welche Wochen"), [.. new[] { first, first.AddDays(7) }.Select(d => T($"from {d.In("d MMM")}", $"ab {d.In("d MMM")}"))], ExportDates.IsOdd(first) == rule.Odd ? 0 : 1, i => change(rule with { Odd = ExportDates.IsOdd(first.AddDays(7 * i)) }));
        weeks.MinWidth = 0;
        return weeks;
    }

    private static ComboBox DayOfMonth(string name, ExportRule rule, Action<ExportRule> change)
    {
        var day = Combo(name, T("Day of the month", "Tag im Monat"), [.. Enumerable.Range(1, 31).Select(d => T($"Day {d}", $"Am {d}."))], rule.Value - 1, i => change(rule with { Value = i + 1 }));
        day.MinWidth = 0;
        return day;
    }

    private static ExportRule NewRule(RuleKind kind) => new(kind, kind switch { RuleKind.Monthly => 15, RuleKind.Weekly or RuleKind.Biweekly => 4, _ => 0 });

    private Grid Details(Connector draft)
    {
        var hint = Look.Label(T("These suit most people. You can change them any time.", "Das passt für die meisten. Du kannst es jederzeit ändern."), color: "Dim");
        hint.Margin = new(0, 0, 0, 10);
        var done = Look.Button("ExportDone", T("Done", "Fertig"), () =>
        {
            var named = draft with { Name = _state.Name ?? draft.Name };
            _state.Close();
            _state.Selected = _exporter.Save(named).Id;
            Show(_ => { });
        }, true);
        var parts = Look.Stack(8, Step(2, draft.Format), Look.Heading(T("A few details", "Ein paar Details"), 24), hint, Fields(draft, c => Show(s => s.Draft = c)), Foot(done, () => Show(s => s.Details = false)));
        return Columns(parts, Look.Label(draft.Rules.Count > 0 ? Sentence(draft.Rules) : T("No fixed days", "Keine fixen Tage")));
    }

    private static StackPanel Step(int step, ExportFormat format)
    {
        var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new(0, 0, 0, 8) };
        var (color, icon) = Looks[format];
        var name = Look.Label(NameOf(format), 14, color: "Dim");
        name.Margin = new(4, 0, 10, 0);
        bars.Children.AddRange([Badge(icon, color, 28), name]);
        for (var i = 1; i <= 2; i++)
            bars.Children.Add(new Border { Width = 34, Height = 5, CornerRadius = new(3), VerticalAlignment = VerticalAlignment.Center }.Paint(Border.BackgroundProperty, i <= step ? "Hot" : "Line"));
        return bars.Say(T($"Step {step} of 2", $"Schritt {step} von 2"));
    }

    private static WrapPanel Foot(Button next, Action back)
    {
        (next.MinHeight, next.Padding) = (44, new(22, 6));
        var foot = Look.Side(next, Look.Quiet("ExportBack", T("Back", "Zurück"), back));
        foot.Margin = new(0, 18, 0, 0);
        return foot;
    }

    // Settings: the same details, and the rules as a list

    private Grid Settings(Connector c)
    {
        var title = Look.Heading(c.Name, 24);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.VerticalAlignment = VerticalAlignment.Center;
        var rules = Look.Stack(8, Look.Label(IsProgram(c) ? T("Sync days", "Tage zum Übermitteln") : T("Export days", "Tage zum Exportieren")));
        for (var i = 0; i < c.Rules.Count; i++)
        {
            var (at, rule) = (i, c.Rules[i]);
            void Set(ExportRule? r) => Save(c with { Rules = [.. c.Rules.Take(at), .. r is null ? Array.Empty<ExportRule>() : [r], .. c.Rules.Skip(at + 1)] });
            var row = Look.Side(Combo($"RuleKind_{i}", T("How often", "Wie oft"), [.. RuleLooks.Select(l => RuleName(l.Kind))], Array.FindIndex(RuleLooks, l => l.Kind == rule.Kind), k => Set(NewRule(RuleLooks[k].Kind))));
            if (rule.Kind is RuleKind.Weekly or RuleKind.Biweekly)
                row.Children.Add(Combo($"RuleValue_{i}", T("Weekday", "Wochentag"), [.. Texts.Days], rule.Value, d => Set(rule with { Value = d })));
            if (rule.Kind == RuleKind.Biweekly)
                row.Children.Add(WhichWeek($"RuleWeek_{i}", rule, Set));
            if (rule.Kind == RuleKind.Monthly)
                row.Children.Add(DayOfMonth($"RuleValue_{i}", rule, Set));
            row.Children.Add(Look.Quiet($"RemoveRule_{i}", T("Remove", "Entfernen"), () => Set(null), "Dim"));
            rules.Children.Add(row);
        }
        if (c.Rules.Count == 0)
            rules.Children.Add(Look.Label(T("None, you export whenever you like.", "Keine, du exportierst, wann du willst."), color: "Dim"));
        rules.Children.Add(Left(Look.Quiet("AddRule", T("Add a day", "Tag dazunehmen"), () => Save(c with { Rules = [.. c.Rules, NewRule(RuleKind.Weekly)] }))));
        Control remove = _state.Removing
            ? Look.Side(Look.Label(T("Its days and what was sent are forgotten.", "Die Tage und was übermittelt wurde, werden vergessen."), color: "Dim"), Look.Button("RemoveForGood", T("Remove", "Entfernen"), () =>
            {
                _state.Close();
                _exporter.Remove(c.Id);
            }), Look.Quiet("KeepConnector", T("Keep it", "Behalten"), () => Show(s => s.Removing = false)))
            : Left(Look.Quiet("RemoveConnector", T("Remove this connector", "Diesen Connector entfernen"), () => Show(s => s.Removing = true), "Dim"));
        remove.Margin = new(_state.Removing ? 0 : -8, 14, 0, 0);
        return Columns(Look.Stack(14, Look.Side(Look.Arrow("ExportBack", "‹", () => Show(s => s.Close())).Say(T("Back to your days", "Zurück zu deinen Tagen")), title), rules, Fields(c, Save, name =>
        {
            _exporter.Rename(c.Id, name);
            title.Text = name;
            _name?.Text = name;
        }), remove), Upcoming(c, 6));

        // The name is typed without building the page anew, so the page may still have the old one.
        void Save(Connector changed) => _exporter.Save(changed with { Name = _state.Name ?? changed.Name });
    }

    private StackPanel Fields(Connector c, Action<Connector> change, Action<string>? named = null)
    {
        var list = Look.Stack(0);
        void Field(string title, string hint, Control control)
        {
            var texts = Look.Stack(1, Look.Label(title));
            if (hint != "")
                texts.Children.Add(Look.Label(hint, 14, color: "Dim"));
            control.VerticalAlignment = texts.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            list.Children.Add(new Border { BorderThickness = new(0, 0, 0, 1), Padding = new(0, 10), MinHeight = 58, Child = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 16, Children = { texts, control } } }.Paint(Border.BorderBrushProperty, "Line"));
        }

        var called = new TextBox { Name = "ConnectorName", Text = _state.Name ?? c.Name, Width = 220, MaxLength = 40 }.Say(T("Name of the connector", "Name des Connectors"));
        called.TextChanged += (_, _) =>
        {
            if (called.Text?.Trim() is not { Length: > 0 } name || name == (_state.Name ?? c.Name))
                return;
            _state.Name = name;
            named?.Invoke(name);
        };
        Field("Name", "", called);
        if (IsProgram(c))
        {
            if (_api.Problem is { } problem)
                list.Children.Add(Look.Label(problem, 14, color: "Hot"));
            if (!Launch.InFlatpak)
                Field(T("Your program", "Dein Programm"), c.Target is { } file ? System.IO.Path.GetFileName(file) : T("Not chosen. You can also start it yourself.", "Nicht gewählt. Du kannst es auch selbst starten."), Look.Button("ChooseTarget", T("Choose", "Auswählen"), () => ChooseProgram(path => change(c with { Target = path }))));
            Button copy = null!;
            copy = Look.Button("CopyKey", T("Copy key", "Schlüssel kopieren"), async () =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                {
                    await clipboard.SetTextAsync(c.Key);
                    copy.Content = T("Copied", "Kopiert");
                }
            });
            Button fresh = null!;
            var sure = false;
            fresh = Look.Quiet("NewKey", T("New key", "Neuer Schlüssel"), () =>
            {
                if (sure)
                {
                    _state.NewKey = true;
                    change(c with { Key = Exporter.NewKey() });
                    return;
                }
                sure = true; // the old key can't be brought back, so it asks once more
                fresh.Content = Look.Label(T("Replace the old key?", "Alten Schlüssel ersetzen?"), color: "Hot");
                fresh.Say(T("Replace the old key? It stops working.", "Alten Schlüssel ersetzen? Er gilt dann nicht mehr."));
            }, "Dim").Say(T("New key. The old one stops working.", "Neuer Schlüssel. Der alte gilt dann nicht mehr."));
            Field(T("Key", "Schlüssel"), _state.NewKey ? T("There is a new key. Copy it into your program.", "Es gibt einen neuen Schlüssel. Kopier ihn in dein Programm.") : T("Your program only needs it when it runs by itself", "Dein Programm braucht ihn nur, wenn es von selbst läuft"),
                Look.Side(copy, fresh));
            Field(T("Guide", "Anleitung"), T("How a program reads your hours, with an example", "Wie ein Programm deine Stunden liest, mit einem Beispiel (Englisch)"), Look.Button("ExportGuide", T("Open", "Öffnen"), () => _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchUriAsync(new(Guide))));
        }
        else
            Field(T("Save to", "Speichern in"), c.Target ?? T("You are asked each time", "Du wirst jedes Mal gefragt"), Look.Button("ChooseTarget", T("Choose folder", "Ordner auswählen"), () => ChooseFolder(path => change(c with { Target = path }))));
        if (c.Rules.Count > 0)
        {
            Field(T("When that day is free", "Wenn der Tag frei ist"), T("A holiday or a day off", "Feiertag oder freier Tag"), Combo("WhenFree", T("When that day is free", "Wenn der Tag frei ist"), [T("The workday before", "Am Arbeitstag davor"), T("The workday after", "Am Arbeitstag danach"), T("Skip it", "Auslassen")], (int)c.WhenFree, i => change(c with { WhenFree = (WhenFree)i })));
            Field(T("Hours of that day", "Stunden von diesem Tag"), "", Combo("TodaysHours", T("Hours of that day", "Stunden von diesem Tag"), [T("Send when I clock out", "Nach dem Ausstempeln"), T("Count up to Feierabend", "Bis zum Feierabend zählen"), T("Send with the next one", "Beim nächsten Mal")], (int)c.Today, i => change(c with { Today = (TodaysHours)i })));
        }
        Field(T("Check for missing breaks", "Fehlende Pausen prüfen"), "", Switch("CheckBreaks", T("Check for missing breaks", "Fehlende Pausen prüfen"), c.CheckBreaks, on => change(c with { CheckBreaks = on })));
        Field(T("Check for cost centres", "Kostenstellen prüfen"), T("Switch it off if you don't use them", "Schalte es aus, wenn du keine verwendest"), Switch("CheckCostCentres", T("Check for cost centres", "Kostenstellen prüfen"), c.CheckCostCentres, on => change(c with { CheckCostCentres = on })));
        Field(T("Rounding", "Rundung"), "", Combo("ExportRounding", T("Rounding", "Rundung"), RoundingNames, Math.Max(0, Array.IndexOf(Steps, c.Rounding)), i => change(c with { Rounding = Steps[i] })));
        var from = Look.DateField("ExportFrom", c.From).Say(T("First day", "Erster Tag"));
        from.SelectedDateChanged += (_, _) =>
        {
            if (from.SelectedDate is { } d && DateOnly.FromDateTime(d) is var date && date != c.From && date <= _tracker.Today)
                change(c with { From = date });
        };
        Field(T("First day", "Erster Tag"), T("Earlier days are left out", "Frühere Tage bleiben weg"), from);
        return list;
    }

    private static string[] RoundingNames => [T("Exact minutes", "Genaue Minuten"), T("Rounded to 5 minutes", "Auf 5 Minuten gerundet"), T("Rounded to 15 minutes", "Auf 15 Minuten gerundet"), T("Rounded to 30 minutes", "Auf 30 Minuten gerundet")];

    private static ComboBox Combo(string name, string label, IReadOnlyList<string> items, int selected, Action<int> change)
    {
        var box = new ComboBox { Name = name, ItemsSource = items, SelectedIndex = selected, MinHeight = 38, MinWidth = 150 }.Say(label);
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) change(box.SelectedIndex); };
        return box;
    }

    private static CheckBox Switch(string name, string label, bool on, Action<bool> change)
    {
        var box = new CheckBox { Name = name, IsChecked = on, MinWidth = 0 }.Say(label);
        box.IsCheckedChanged += (_, _) => change(box.IsChecked == true);
        return box;
    }

    /// <summary>In line with the texts around it. A quiet button has 8 pixels of room at its sides.</summary>
    private static T Left<T>(T control) where T : Control
    {
        (control.HorizontalAlignment, control.Margin) = (HorizontalAlignment.Left, new(-8, 0, 0, 0));
        return control;
    }

    private static Grid Columns(Control main, Control side)
    {
        Grid.SetColumn(side, 1);
        side.VerticalAlignment = VerticalAlignment.Top;
        return new() { ColumnDefinitions = new("*,220"), ColumnSpacing = 44, Children = { main, side } };
    }

    // The days of a connector

    private static bool IsProgram(Connector c) => c.Format == ExportFormat.Api;

    private Grid Days(Connector c)
    {
        var today = _tracker.Today;
        var (all, due, isDay) = (_exporter.Lines(c), _exporter.DueSince(c), _exporter.IsExportDay(c, today));
        var monday = today.AddDays(-ExportDates.Weekday(today));
        var lines = all.Where(l => l.State != LineState.Sent || l.Date >= monday).ToList();
        var ready = all.Where(l => l.CanSend).ToList();
        var busy = _state.Run is { Ended: false }; // one at a time
        var running = busy && _state.Run!.Connector == c.Id;
        // Clocking out is only offered when today belongs to this export.
        var clockOut = isDay && all.Any(l => l.State == LineState.Running);
        var open = all.Count(l => l.State is not (LineState.Sent or LineState.Next or LineState.Running or LineState.Missing));
        var centres = all.Where(l => l.State == LineState.Waits).SelectMany(l => l.NoCostCentre).DistinctBy(p => p.Id).ToList();
        var issues = centres.Count + all.Count(l => l.State is LineState.Open or LineState.Missing || l.LacksBreak);

        var title = Look.Heading(due == today ? IsProgram(c) ? T("Sync today", "Heute übermitteln") : T("Export today", "Heute exportieren")
            : open > 0 ? IsProgram(c) ? T($"{Words.Count(open, "day")} not sent yet", $"{Words.Count(open, "day")} noch nicht übermittelt") : T($"{Words.Count(open, "day")} not exported yet", $"{Words.Count(open, "day")} noch nicht exportiert")
            : IsProgram(c) ? T("Everything is sent", "Alles ist übermittelt") : T("Everything is exported", "Alles ist exportiert"), 24);
        title.Name = "ExportAnswer";
        var note = Look.Label(issues > 0 ? issues == 1 ? T("1 thing to check first", "1 Sache ist noch zu prüfen") : T($"{issues} things to check first", $"{issues} Sachen sind noch zu prüfen")
            : ready.Count > 0 || clockOut ? T("Ready to go", "Es kann losgehen")
            : _exporter.Coming(c, 2).FirstOrDefault(d => d.Date > today) is { } next ? T($"Next on {next.Date.In("dddd, d MMMM")}", $"Nächstes Mal am {next.Date.In("dddd, d MMMM")}") : "");
        (note.Name, note.IsVisible) = ("ExportNote", note.Text != "");
        var list = Look.Stack(0, centres.Select(CostCentreRow).Concat(lines.Select(l => (Control)DayRow(c, l, running && ready.Count > 0 && ready[0].Date == l.Date))));

        var actions = Look.Side();
        actions.Margin = new(0, 18, 0, 0);
        var verb = (int n) => IsProgram(c) ? T($"Sync {Words.Count(n, "day")}", $"{Words.Count(n, "day")} übermitteln") : T($"Export {Words.Count(n, "day")}", $"{Words.Count(n, "day")} exportieren");
        var count = ready.Count + (clockOut ? 1 : 0);
        if (count > 0 || open > 0 || due is not null)
        {
            var go = Look.Button("ExportGo", running ? T("Your program is sending", "Dein Programm übermittelt") : count == 0 ? IsProgram(c) ? T("Sync", "Übermitteln") : T("Export", "Exportieren")
                : clockOut ? T($"Clock out and {(IsProgram(c) ? "sync" : "export")} {Words.Count(count, "day")}", $"Ausstempeln und {verb(count)}") : verb(count), () =>
            {
                if (clockOut)
                    _tracker.ClockOut();
                HandOver(c);
            }, true);
            (go.IsEnabled, go.MinHeight, go.Padding) = (count > 0 && !busy, 44, new(22, 6));
            actions.Children.Add(go);
            if (running)
            {
                var said = Look.Label(_state.Run!.Line ?? "", color: "Dim");
                (said.Name, said.TextTrimming, said.MaxLines) = ("ProgramLine", TextTrimming.CharacterEllipsis, 2);
                _said = said;
            }
            if (running)
                actions.Children.Add(Look.Quiet("StopWaiting", T("Stop waiting", "Nicht mehr warten"), () => Show(s => s.Run = null), "Dim"));
            else if (clockOut && ready.Count > 0)
                actions.Children.Add(Look.Quiet("WithoutToday", T("Without today", "Ohne heute"), () => HandOver(c)));
        }

        var side = Look.Stack(4);
        if (_exporter.Coming(c, 1) is [{ } first] && first.Date == today && first.Reasons.Any(r => r.Rule == RuleKind.Last))
        {
            var before = new DateOnly(today.Year, today.Month, 1).AddDays(-1);
            var change = _tracker.Balance - (_tracker.BalancePerDay(before) is [.., var end] ? end.Balance : _tracker.StartingPoint.Balance);
            var month = Look.Stack(1, Look.Label(today.In("MMMM"), 14, color: "Dim"), Look.Heading(Signed(change), 26));
            month.Margin = new(0, 0, 0, 20);
            side.Children.Add(month);
        }
        side.Children.Add(Look.Label(c.Rules.Count > 0 ? Sentence(c.Rules) : T("No fixed days", "Keine fixen Tage")));
        var changeLink = Left(Look.Quiet("ChangeConnector", T("Change", "Ändern"), () => Show(s => s.Settings = true)));
        changeLink.Margin = new(-8, 0, 0, 18);
        side.Children.Add(changeLink);
        side.Children.Add(Upcoming(c, 4, due is null));
        var once = OnceLink();
        once.Margin = new(-8, 18, 0, 0);
        side.Children.Add(once);
        var head = Look.Stack(4, title, note);
        head.Margin = new(0, 0, 0, 16);
        var parts = Look.Stack(0, head, list, actions);
        if (_said is { } line)
        {
            line.Margin = new(0, 10, 0, 0);
            parts.Children.Add(line);
        }
        if (!running && _state.Problem is { } failed && failed.Connector == c.Id)
        {
            var problem = Look.Label(failed.Text, color: "Hot");
            (problem.Name, problem.Margin) = ("ProgramProblem", new(0, 10, 0, 0));
            parts.Children.Add(problem);
        }
        return Columns(parts, side);
    }

    private static Border Line(Control content) => new Border { BorderThickness = new(0, 0, 0, 1), Padding = new(0, 5), MinHeight = 50, Child = content }.Paint(Border.BorderBrushProperty, "Line");

    /// <summary>A project without a cost centre holds up its days, so it can be filled in right here.</summary>
    private Border CostCentreRow(Project p)
    {
        var code = new TextBox { Name = "CostCentre_" + p.Id, Width = 130, MaxLength = 40, PlaceholderText = T("Cost centre", "Kostenstelle") }.Say(T($"Cost centre of {p.Name}", $"Kostenstelle von {p.Name}"));
        void Save()
        {
            if (code.Text?.Trim() is { Length: > 0 } text)
                _tracker.SaveProject(p with { CostCentres = [.. p.CostCentres, new(new(2000, 1, 1), text)] });
        }
        code.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        var fix = Look.Side(code, Look.Button("SaveCostCentre_" + p.Id, T("Save", "Speichern"), Save));
        Grid.SetColumn(fix, 1);
        return Line(new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 16, Children = { Look.Label(T($"{p.Name} has no cost centre", $"{p.Name} hat keine Kostenstelle"), color: "Hot"), fix } });
    }

    private Border DayRow(Connector c, ExportLine l, bool sending)
    {
        var day = Look.Label(l.Date.In("ddd d MMM"));
        var hours = Look.Label(l.Day is { } d ? Duration(d.Minutes) : "");
        hours.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(hours, 1);
        var open = Look.Row("Day_" + l.Date.Day, new Grid { ColumnDefinitions = new("90,50"), Children = { day, hours } }, () => Show(s => s.Open = s.Open == l.Date ? null : l.Date));
        (open.Padding, open.MinHeight, open.CornerRadius, open.Margin, open.IsHitTestVisible, open.Focusable) = (new(8, 6), 38, new(8), new(-8, 0, 0, 0), l.Day is not null, l.Day is not null);

        var rest = Look.Side();
        rest.VerticalAlignment = VerticalAlignment.Center;
        void Status(string text, string color)
        {
            var label = Look.Label(text, color: color);
            label.Name = "Status_" + l.Date.Day;
            rest.Children.Add(label);
        }
        switch (l.State)
        {
            case var _ when sending: Status(T("Sending…", "Wird übermittelt …"), "Ink"); break;
            case LineState.Sent: Status(IsProgram(c) ? T("Sent", "Übermittelt") : T("Exported", "Exportiert"), "Good"); break;
            case LineState.Waits when l.LacksBreak: break; // that comes first, and there is only so much room
            case LineState.Waits: Status(T("Waits for the cost centre", "Wartet auf die Kostenstelle"), "Dim"); break;
            case LineState.Running: Status(T("Still running", "Läuft noch"), "Dim"); break;
            case LineState.Next: Status(T("Goes with the next one", "Kommt beim nächsten Mal mit"), "Dim"); break;
            case LineState.Changed: Status(T("Changed since then", "Seither geändert"), "Dim"); break;
            case LineState.Ready when _tracker[l.Date].IsOpen: Status(T($"Up to {Clock(l.Day!.Times.Left!.Value)}", $"Bis {Clock(l.Day!.Times.Left!.Value)}"), "Dim"); break;
            case LineState.Open:
                Status(T("No clock-out", "Nicht ausgestempelt"), "Hot");
                var time = new TextBox { Name = "Left_" + l.Date.Day, Width = 76, PlaceholderText = "17:00", MaxLength = 5 }.Say(T("Time you left", "Wann du gegangen bist"));
                void Leave()
                {
                    if (Parse(time.Text) is not { } left)
                        Tell(T("Type a time like 17:00.", "Gib eine Zeit ein wie 17:00."));
                    else if (!_tracker.ClockOutLater(l.Date, left))
                        Tell(T($"It has to be after {Clock(_tracker[l.Date].LastKnown)}.", $"Es muss nach {Clock(_tracker[l.Date].LastKnown)} sein."));
                }
                time.KeyDown += (_, e) => { if (e.Key == Key.Enter) Leave(); };
                rest.Children.AddRange([time, Look.Button("SaveLeft_" + l.Date.Day, T("Save", "Speichern"), Leave)]);
                break;
            case LineState.Missing:
                Status(T("Nothing entered", "Nichts eingetragen"), "Hot");
                rest.Children.AddRange(
                [
                    Look.Button("Vacation_" + l.Date.Day, T("Vacation", "Urlaub"), () => _tracker.SetAbsence(l.Date, l.Date, new(AbsenceKind.Vacation, false))),
                    Look.Button("Sick_" + l.Date.Day, T("Sick", "Krank"), () => _tracker.SetAbsence(l.Date, l.Date, new(AbsenceKind.Sick, false))),
                    Look.Button("Worked_" + l.Date.Day, T("I worked", "Gearbeitet"), () => _showWeek(l.Date)),
                ]);
                break;
        }
        if (l.LacksBreak && !sending)
            rest.Children.AddRange(
            [
                Look.Label(T("No break", "Pause fehlt"), color: "Hot"),
                Look.Button("AddBreak_" + l.Date.Day, T("Add break", "Pause eintragen"), () => _tracker.AddMissingBreak(l.Date)),
                Look.Button("NoBreak_" + l.Date.Day, T("It's right", "Stimmt so"), () => _exporter.AcceptNoBreak(l.Date)),
            ]);
        Grid.SetColumn(rest, 1);
        var row = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 24, Children = { open, rest } };
        if (_state.Open != l.Date || l.Day is not { } shown)
            return Line(row);

        var parts = new WrapPanel { ItemSpacing = 18, LineSpacing = 4, Margin = new(0, 4, 0, 8) }.With(shown.Entries.Select(e => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { Look.Dot(e.Project.Color), Look.Label(e.Project.Name, 14), Look.Label(Duration(e.Minutes) + (e.CostCentre is { } code ? $", {code}" : ""), 14, color: "Dim") } }));
        // For hours that were entered by hand, or that got lost on the way
        parts.Children.Add(l.State == LineState.Sent
            ? Look.Quiet("MarkNotSent", T("Hand over again", "Noch einmal weitergeben"), () => _exporter.MarkNotSent(l.Date, c.Id))
            : Look.Quiet("MarkSent", T("Mark as done", "Als erledigt markieren"), () => _exporter.MarkSent([(l.Date, shown.Revision)], c.Id)));
        return Line(Look.Stack(0, row, parts));
    }

    /// <summary>Only the line changes. Building the page anew for each one would make it flicker.</summary>
    private void Heard(ProgramRun run)
    {
        if (_state.Run == run)
            _said?.Text = run.Line;
    }

    private void Tell(string text) => (TopLevel.GetTopLevel(this) as MainWindow)?.Tell(text);

    /// <summary>What is ready goes to the program or into a file. Asked for again here, because clocking out may just have added today.</summary>
    private async void HandOver(Connector c)
    {
        var window = TopLevel.GetTopLevel(this) as MainWindow ?? MainWindow.Shown;
        var days = _exporter.Lines(c).Where(l => l.CanSend).Select(l => l.Day!).ToList();
        if (days.Count == 0)
            return;
        if (IsProgram(c))
        {
            if (c.Target is null || Launch.InFlatpak)
            {
                window?.Tell(T("Start your program now. The days change to Sent as it reports them.", "Starte jetzt dein Programm. Die Tage gelten als übermittelt, sobald es sie meldet."));
                return;
            }
            var run = new ProgramRun(() => $"http://127.0.0.1:{(_api.Port == 0 ? ApiServer.DefaultPort : _api.Port)}", c, [.. days.Select(d => d.Date)]);
            run.Said += () => (MainWindow.Shown?.ExportPage ?? this).Heard(run);
            run.Finished += problem =>
            {
                if (_state.Run != run)
                    return;
                _state.Run = null;
                var left = _exporter[c.Id] is { } still ? _exporter.Lines(still).Count(l => l.CanSend && run.Days.Contains(l.Date)) : 0;
                if (problem is not null || left > 0)
                {
                    var text = problem ?? T($"Your program has ended, but {Words.Count(left, "day")} {(left == 1 ? "wasn't" : "weren't")} reported as sent.", $"Dein Programm ist fertig, hat aber {Words.Count(left, "day")} nicht als übermittelt gemeldet.");
                    _state.Problem = (c.Id, text);
                    if (window?.IsOn("Export") != true || _state.Selected != c.Id)
                        window?.Tell($"{c.Name}: {text}");
                }
                window?.ShowAgain();
            };
            _state.Problem = null;
            _state.Run = run;
            run.Start(c.Target);
            window?.ShowAgain();
            return;
        }

        var excel = c.Format == ExportFormat.Excel;
        var text = excel ? Exporter.ToCsv(days, CultureInfo.CurrentCulture) : new TogglFormat(_tracker, _exporter).DaysAsJson(days);
        var name = $"feierabend-{days[0].Date:yyyy-MM-dd}-{days[^1].Date:yyyy-MM-dd}{(excel ? ".csv" : ".json")}";
        if (c.Target is not { } folder)
        {
            if (window is not null && await ExportFile.Ask(window, name, text, excel))
                _exporter.MarkSent(days.Select(d => (d.Date, d.Revision)), c.Id);
            return;
        }
        if (ExportFile.Save(folder, name, text, excel) is { } path)
        {
            _exporter.MarkSent(days.Select(d => (d.Date, d.Revision)), c.Id);
            window?.Tell(T($"Saved as {path}", $"Gespeichert als {path}"));
        }
        else
            window?.Tell(T($"Nothing was saved. {folder} can't be written to.", $"Es wurde nichts gespeichert. In {folder} kann nicht geschrieben werden."));
    }

    private async void ChooseProgram(Action<string> choose)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        var types = OperatingSystem.IsWindows() ? new FilePickerFileType[] { new(T("Programs", "Programme")) { Patterns = [.. ProgramRun.WindowsTypes.Select(t => "*" + t)] } } : [];
        var files = await top.StorageProvider.OpenFilePickerAsync(new() { Title = T("Your program", "Dein Programm"), FileTypeFilter = types });
        if (files is [var file] && file.TryGetLocalPath() is { } path)
            choose(path);
    }

    private async void ChooseFolder(Action<string> choose)
    {
        if (TopLevel.GetTopLevel(this) is { } top && await top.StorageProvider.OpenFolderPickerAsync(new()) is [var folder] && folder.TryGetLocalPath() is { } path)
            choose(path);
    }

    // Words for rules and dates

    private static string RuleName(RuleKind kind) => kind switch
    {
        RuleKind.Weekly => T("Every week", "Jede Woche"),
        RuleKind.Biweekly => T("Every second week", "Jede zweite Woche"),
        RuleKind.First => T("First workday of the month", "Erster Arbeitstag im Monat"),
        RuleKind.Last => T("Last workday of the month", "Letzter Arbeitstag im Monat"),
        RuleKind.Monthly => T("A fixed day of the month", "Fixer Tag im Monat"),
        _ => T("Every workday", "Jeder Arbeitstag"),
    };

    /// <summary>"Every Thursday and the last workday of the month"</summary>
    internal static string Sentence(IReadOnlyList<ExportRule> rules)
    {
        var parts = rules.OrderBy(r => r.Kind).ThenBy(r => r.Value).Select(r => r.Kind switch
        {
            RuleKind.Weekly => T($"every {Texts.Days[r.Value]}", $"jeden {Texts.Days[r.Value]}"),
            RuleKind.Biweekly => T($"every second {Texts.Days[r.Value]}", $"jeden zweiten {Texts.Days[r.Value]}"),
            RuleKind.First => T("the first workday of the month", "am ersten Arbeitstag im Monat"),
            RuleKind.Last => T("the last workday of the month", "am letzten Arbeitstag im Monat"),
            RuleKind.Monthly => T($"day {r.Value} of the month", $"am {r.Value}. des Monats"),
            _ => T("every workday", "jeden Arbeitstag"),
        }).Distinct().ToList();
        var text = parts.Count > 1 ? $"{string.Join(", ", parts.SkipLast(1))} {T("and", "und")} {parts[^1]}" : parts.FirstOrDefault() ?? "";
        return text == "" ? "" : char.ToUpper(text[0], Culture) + text[1..];
    }

    private StackPanel Upcoming(Connector c, int count, bool withoutToday = false)
    {
        var dates = _exporter.Coming(c, count + 1).Where(d => !withoutToday || d.Date > _tracker.Today).Take(count).ToList();
        var list = Look.Stack(12);
        if (dates.Count == 0)
            return list;
        list.Children.Add(Look.Label(T("Coming up", "Als Nächstes"), color: "Dim"));
        foreach (var date in dates)
            list.Children.Add(Look.Stack(0, Look.Label(date.Date.In("ddd d MMM")), Look.Label(string.Join(", ", date.Reasons.Select(Reason).Distinct()), 13, color: "Dim")));
        return list;
    }

    private string Reason(ExportReason r) => r.InsteadOf is { } free
        ? _tracker.Goals.HolidayOn(free) is { } holiday ? T($"instead of {holiday.Name}", $"statt {holiday.Name}") : T($"instead of {free.In("dddd")}", $"statt {free.In("dddd")}")
        : r.Rule switch
        {
            RuleKind.Weekly => T("Weekly", "Wöchentlich"),
            RuleKind.Biweekly => T("Every second week", "Jede zweite Woche"),
            RuleKind.First => T("Month start", "Monatsanfang"),
            RuleKind.Last => T("Month end", "Monatsende"),
            RuleKind.Monthly => T("Monthly", "Monatlich"),
            _ => T("Every workday", "Jeder Arbeitstag"),
        };

    // Any week or month as a file, without a connector

    private void Once(StackPanel body)
    {
        var period = _state.Period;
        var (from, to) = period.Dates(_tracker.Today);
        var days = _exporter.Days(from, to, new(0, ExportFormat.Excel) { Rounding = _exporter.Rounding });
        void Turn(ExportPeriod p) => Show(s => s.Period = p);

        var title = Look.Heading(period.Month ? from.In("MMMM yyyy") : Words.Span(from, to), 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var next = Look.Arrow("ExportNext", "›", () => Turn(period with { Back = period.Back - 1 })).Say(T("Later", "Später"));
        next.IsEnabled = period.Back > 0;
        body.Children.Add(Look.Stack(12,
            Left(Look.Quiet("ExportBack", T("‹ Back", "‹ Zurück"), () => Show(s => s.Close()))),
            Look.Side(title, Look.Arrow("ExportPrevious", "‹", () => Turn(period with { Back = period.Back + 1 })).Say(T("Earlier", "Früher")), next,
                Combo("ExportKind", T("Period", "Zeitraum"), [T("Week", "Woche"), T("Month", "Monat")], period.Month ? 1 : 0, i => Turn(new(i == 1, 0))),
                Combo("ExportRounding", T("Rounding", "Rundung"), RoundingNames, Math.Max(0, Array.IndexOf(Steps, _exporter.Rounding)), i => _exporter.SetRounding(Steps[i])))));
        if (days.Count == 0)
        {
            body.Children.Add(_says(T("No finished days here yet. Clock out once, and that day is ready to export.", "Hier gibt es noch keine fertigen Tage. Stemple einmal aus, dann kannst du den Tag exportieren."))
                ?? Look.Label(T("No finished days here yet.", "Hier gibt es noch keine fertigen Tage."), color: "Dim"));
            return;
        }

        var list = Look.Stack(0);
        foreach (var d in days)
        {
            var parts = new WrapPanel { ItemSpacing = 16, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center }.With(d.Entries.Select(e => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { Look.Dot(e.Project.Color), Look.Label(e.Project.Name, 14), Look.Label(Duration(e.Minutes), 14, color: "Dim") } }));
            var row = new Grid { ColumnDefinitions = new("90,60,*"), Children = { Look.Label(d.Date.In("ddd d MMM")), Look.Label(Duration(d.Minutes)), parts } };
            for (var i = 0; i < 3; i++)
                Grid.SetColumn(row.Children[i], i);
            list.Children.Add(Line(row));
        }
        body.Children.Add(list);
        var name = $"feierabend-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}";
        body.Children.Add(Look.Side(
            Look.Button("SaveCsv", T("Save for Excel", "Für Excel speichern"), () => Save(name + ".csv", Exporter.ToCsv(days, CultureInfo.CurrentCulture), true), true),
            Look.Button("SaveJson", T("Save as JSON", "Als JSON speichern"), () => Save(name + ".json", new TogglFormat(_tracker, _exporter).DaysAsJson(days), false))));

        var centres = Look.Stack(6, Look.Label(T("Per cost centre", "Je Kostenstelle"), color: "Dim"));
        foreach (var g in days.SelectMany(d => d.Entries).GroupBy(e => (e.CostCentre, Name: e.CostCentre is null ? e.Project.Name : "")).OrderByDescending(g => g.Sum(e => e.Minutes)))
        {
            var names = string.Join(", ", g.Select(e => e.Project.Name).Distinct());
            centres.Children.Add(Look.Line(Look.Label(g.Key.CostCentre is { } code ? $"{code}  ({names})" : names), Look.Label(Duration(g.Sum(e => e.Minutes)))));
        }
        (centres.Width, centres.HorizontalAlignment) = (420, HorizontalAlignment.Left);
        body.Children.Add(centres);
    }

    private async void Save(string name, string text, bool forExcel)
    {
        if (TopLevel.GetTopLevel(this) is { } top)
            await ExportFile.Ask(top, name, text, forExcel);
    }
}
