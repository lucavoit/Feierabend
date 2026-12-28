using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>Projects with a readable name, a colour and the cost centre they are booked on.</summary>
internal sealed class ProjectsView : UserControl
{
    private readonly Tracker _tracker;
    private readonly ContentControl _body = new();
    private static bool _showArchived;

    public ProjectsView(Tracker tracker)
    {
        _tracker = tracker;
        Content = new Border { Padding = new(28, 22), Child = _body };
        ShowList();
    }

    private void ShowList()
    {
        var archived = _tracker.Projects.Where(p => p.Archived).ToList();
        var title = Look.Heading(T("Projects", "Projekte"), 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var top = new Grid { MinHeight = 38, ColumnDefinitions = new("*,Auto"), Children = { title } };
        var body = Look.Stack(18, top, Tiles(_tracker.ActiveProjects, true));
        if (archived.Count > 0)
        {
            var old = Tiles(archived, false);
            old.IsVisible = _showArchived;
            var show = Look.Button("ShowArchived", T("Archived", "Archiviert"), () => old.IsVisible = _showArchived = !_showArchived);
            Grid.SetColumn(show, 1);
            top.Children.Add(show);
            body.Children.Add(old);
        }
        body.MaxWidth = 860;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        _body.Content = body;
    }

    private void ShowNew()
    {
        var name = new TextBox { Name = "NewName", MaxLength = 80 };
        var code = new TextBox { Name = "NewCode", PlaceholderText = T("None yet", "Noch keine"), MaxLength = 40 };
        void Add()
        {
            if (string.IsNullOrWhiteSpace(name.Text))
                name.Focus();
            else
                _tracker.AddProject(name.Text.Trim(), Look.Palette.OrderBy(c => _tracker.ActiveProjects.Count(p => p.Color == c)).First(), code.Text);
        }
        foreach (var box in new[] { name, code })
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };
        var body = Look.Stack(14, Look.Heading(T("New project", "Neues Projekt"), 24), Field("Name", name), Field(T("Cost centre", "Kostenstelle"), code),
            Look.Side(Look.Button("AddProject", T("Add project", "Projekt anlegen"), Add, true), Look.Button("CancelProject", T("Cancel", "Abbrechen"), ShowList)));
        (body.Width, body.HorizontalAlignment) = (380, HorizontalAlignment.Left);
        name.AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => name.Focus());
        _body.Content = body;
    }

    private WrapPanel Tiles(IEnumerable<Project> projects, bool add)
    {
        var tiles = new WrapPanel { ItemSpacing = 14, LineSpacing = 14 }.With(projects.Select(p =>
        {
            var code = p.CostCentreOn(_tracker.Today);
            var name = Look.Label(p.Name, 16);
            (name.MaxLines, name.TextTrimming) = (2, TextTrimming.CharacterEllipsis);
            var dot = Look.Dot(p.Color);
            (dot.HorizontalAlignment, dot.VerticalAlignment, dot.Width, dot.Height) = (HorizontalAlignment.Left, VerticalAlignment.Top, 14, 14);
            var texts = Look.Stack(2, name, Look.Label(code ?? T("No cost centre", "Keine Kostenstelle"), 14, color: code is null ? "Hot" : "Dim"));
            texts.VerticalAlignment = VerticalAlignment.Bottom;
            var tile = Tile("Project_" + p.Id, new Panel { Children = { dot, texts } }, () => ShowProject(p));
            Look.Fill(tile, Look.Tint(p.Color, .13), null);
            tile.Resources["ButtonBackgroundPointerOver"] = Look.Tint(p.Color, .22);
            tile.Opacity = p.Archived ? .6 : 1;
            return (Control)tile;
        }));
        if (add)
        {
            var text = Look.Label(T("Add project", "Projekt anlegen"), color: "Dim");
            text.HorizontalAlignment = HorizontalAlignment.Center;
            tiles.Children.Add(Tile("NewProject", text, ShowNew));
        }
        return tiles;
    }

    private static Button Tile(string name, Control content, Action click)
    {
        var tile = Look.Button(name, content, click);
        (tile.Width, tile.Height, tile.CornerRadius, tile.Padding) = (240, 116, new(16), new(18, 16));
        (tile.HorizontalContentAlignment, tile.VerticalContentAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        return tile;
    }

    private void ShowProject(Project p)
    {
        var general = p.Id == Project.General;
        var name = new TextBox { Name = "EditName", Text = p.Name, MaxLength = 80, IsEnabled = !general };
        var current = p.CostCentreOn(_tracker.Today);
        var code = new TextBox { Name = "EditCode", Text = current ?? "", MaxLength = 40, PlaceholderText = T("None yet", "Noch keine") };
        var from = Look.DateField("EditCodeFrom", _tracker.Today);
        var since = Look.Stack(4, Look.Label(T("Use the new cost centre from", "Die neue Kostenstelle gilt ab"), 14, color: "Dim"), from);
        since.IsVisible = false;
        code.TextChanged += (_, _) => since.IsVisible = current is not null && !string.IsNullOrWhiteSpace(code.Text) && code.Text.Trim() != current;

        var color = p.Color;
        var colors = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        void ShowColors()
        {
            colors.Children.Clear();
            foreach (var c in Look.Palette)
            {
                var swatch = Look.Button("Color_" + c[1..], c == color ? "✓" : "", () => { color = c; ShowColors(); }).Say(T("Colour ", "Farbe ") + (Array.IndexOf(Look.Palette, c) + 1));
                (swatch.Width, swatch.Height, swatch.Padding) = (38, 38, new(0));
                Look.Fill(swatch, Look.Paint(c), Look.White);
                colors.Children.Add(swatch);
            }
        }
        ShowColors();

        void Save()
        {
            if (string.IsNullOrWhiteSpace(name.Text))
            {
                name.Focus();
                return;
            }
            var centres = p.CostCentres.ToList();
            var typed = code.Text?.Trim() ?? "";
            if (typed.Length > 0 && typed != current)
            {
                var start = current is null ? new DateOnly(2000, 1, 1) : DateOnly.FromDateTime(from.SelectedDate ?? _tracker.Clock);
                centres.RemoveAll(c => c.From >= start);
                centres.Add(new(start, typed));
            }
            else if (typed.Length == 0)
                centres.Clear();
            _tracker.SaveProject(p with { Name = name.Text.Trim(), Color = color, CostCentres = centres });
        }

        var buttons = Look.Side(Look.Button("SaveProject", T("Save", "Speichern"), Save, true), Look.Button("CancelProject", T("Cancel", "Abbrechen"), ShowList));
        if (!general)
            buttons.Children.Add(Look.Button("ArchiveProject", p.Archived ? T("Use again", "Wieder verwenden") : T("Archive", "Archivieren"), () => _tracker.SaveProject(p with { Archived = !p.Archived })));
        var body = Look.Stack(14, Look.Heading(p.Name, 24), Field("Name", name), Field(T("Cost centre", "Kostenstelle"), code), since);
        if (p.CostCentres.Count > 1)
            body.Children.Add(Look.Label(T("Before: ", "Vorher: ") + string.Join(", ", p.CostCentres.OrderBy(c => c.From).SkipLast(1).Select((c, i) => $"{c.Code} {T("until", "bis")} {p.CostCentres.OrderBy(x => x.From).ElementAt(i + 1).From.AddDays(-1).In("d MMM yyyy")}")), 14, color: "Dim"));
        if (!general)
            body.Children.Add(Field(T("Colour", "Farbe"), colors));
        body.Children.Add(buttons);
        body.MaxWidth = 460;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        body.MinWidth = 380;
        _body.Content = body;
    }

    private static StackPanel Field(string label, Control field) => Look.Stack(4, Look.Label(label, 14, FontWeight.Medium), field);
}
