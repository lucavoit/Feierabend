using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;

namespace Feierabend;

/// <summary>Projects with a readable name, a colour and the cost centre they are booked on.</summary>
internal sealed class ProjectsView : UserControl
{
    private readonly Tracker _tracker;
    private readonly ContentControl _body = new();

    public ProjectsView(Tracker tracker)
    {
        _tracker = tracker;
        Content = new Border { Padding = new(28, 22), Child = _body };
        ShowList();
    }

    private void ShowList()
    {
        var name = new TextBox { Name = "NewName", PlaceholderText = "Project name", MaxLength = 80, Width = 240 };
        var code = new TextBox { Name = "NewCode", PlaceholderText = "Cost centre", MaxLength = 40, Width = 150 };
        void Add()
        {
            if (string.IsNullOrWhiteSpace(name.Text))
                name.Focus();
            else
                _tracker.AddProject(name.Text.Trim(), Look.Palette.OrderBy(c => _tracker.ActiveProjects.Count(p => p.Color == c)).First(), code.Text);
        }
        foreach (var box in new[] { name, code })
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };

        var list = Tiles(_tracker.ActiveProjects);
        var without = _tracker.ActiveProjects.Count(p => p.CostCentreOn(_tracker.Today) is null);
        var answer = Look.Label(Words.Count(_tracker.ActiveProjects.Count(), "project") + (without == 0 ? ", all with a cost centre" : $", {without} without a cost centre"), 18, FontWeight.Bold);
        answer.Name = "ProjectsAnswer";
        var body = Look.Stack(14, Look.Heading("Projects", 24), answer, Look.Side(name, code, Look.Button("AddProject", "Add project", Add, true)), list);
        var archived = _tracker.Projects.Where(p => p.Archived).ToList();
        if (archived.Count > 0)
            body.Children.Add(Look.Stack(10, Look.Label("Archived", weight: FontWeight.Bold), Tiles(archived)));
        body.MaxWidth = 860;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        _body.Content = body;
    }

    /// <summary>Minutes on the project since Monday.</summary>
    private int ThisWeek(Project p)
    {
        var today = _tracker.Today;
        return Enumerable.Range(0, ((int)today.DayOfWeek + 6) % 7 + 1).Select(i => today.AddDays(-i)).Sum(d => _tracker[d].PerProject(_tracker.NowOn(d)).GetValueOrDefault(p.Id));
    }

    private WrapPanel Tiles(IEnumerable<Project> projects) => new WrapPanel { ItemSpacing = 10, LineSpacing = 10 }.With(projects.Select(p =>
    {
        var code = p.CostCentreOn(_tracker.Today);
        var name = Look.Heading(p.Name, 18, "White");
        (name.MaxLines, name.TextTrimming) = (2, TextTrimming.CharacterEllipsis);
        var texts = Look.Stack(4, name, Look.Label(ThisWeek(p) is > 0 and var minutes ? $"{TimeText.Long(minutes)} this week" : "Nothing this week", 14, color: "White"), Look.Label(code is null ? "No cost centre yet" : "Cost centre " + code, 14, code is null ? FontWeight.Bold : FontWeight.Normal, "White"));
        texts.VerticalAlignment = VerticalAlignment.Bottom;
        var tile = Look.Button("Project_" + p.Id, texts, () => ShowProject(p));
        (tile.Width, tile.Height, tile.CornerRadius, tile.Padding) = (200, 124, new(16), new(16, 14));
        (tile.HorizontalContentAlignment, tile.VerticalContentAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Bottom);
        Look.Fill(tile, Look.Paint(p.Color), Look.White);
        tile.Opacity = p.Archived ? .6 : 1;
        return (Control)tile;
    }));

    private void ShowProject(Project p)
    {
        var general = p.Id == Project.General;
        var name = new TextBox { Name = "EditName", Text = p.Name, MaxLength = 80, IsEnabled = !general };
        var current = p.CostCentreOn(_tracker.Today);
        var code = new TextBox { Name = "EditCode", Text = current ?? "", MaxLength = 40, PlaceholderText = "None yet" };
        var from = new CalendarDatePicker { Name = "EditCodeFrom", SelectedDate = _tracker.Today.ToDateTime(TimeOnly.MinValue), HorizontalAlignment = HorizontalAlignment.Left };
        var since = Look.Stack(4, Look.Label("Use the new cost centre from", 14, color: "Dim"), from);
        since.IsVisible = false;
        code.TextChanged += (_, _) => since.IsVisible = current is not null && !string.IsNullOrWhiteSpace(code.Text) && code.Text.Trim() != current;

        var color = p.Color;
        var colors = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        void ShowColors()
        {
            colors.Children.Clear();
            foreach (var c in Look.Palette)
            {
                var swatch = Look.Button("Color_" + c[1..], c == color ? "✓" : "", () => { color = c; ShowColors(); }).Say("Colour " + (Array.IndexOf(Look.Palette, c) + 1));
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

        var buttons = Look.Side(Look.Button("SaveProject", "Save", Save, true), Look.Button("CancelProject", "Cancel", ShowList));
        if (!general)
            buttons.Children.Add(Look.Button("ArchiveProject", p.Archived ? "Use again" : "Archive", () => _tracker.SaveProject(p with { Archived = !p.Archived })));
        var body = Look.Stack(14, Look.Heading(p.Name, 24), Field("Name", name), Field("Cost centre", code), since);
        if (p.CostCentres.Count > 1)
            body.Children.Add(Look.Label("Before: " + string.Join(", ", p.CostCentres.OrderBy(c => c.From).SkipLast(1).Select((c, i) => $"{c.Code} until {p.CostCentres.OrderBy(x => x.From).ElementAt(i + 1).From.AddDays(-1).ToString("d MMM yyyy", CultureInfo.InvariantCulture)}")), 14, color: "Dim"));
        if (!general)
            body.Children.Add(Field("Colour", colors));
        body.Children.Add(buttons);
        body.MaxWidth = 460;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        body.MinWidth = 380;
        _body.Content = body;
    }

    private static StackPanel Field(string label, Control field) => Look.Stack(4, Look.Label(label, 14, FontWeight.SemiBold), field);
}
