using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Feierabend.Core;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>Projects with a readable name, a colour, an icon and the cost centre they are booked on, in groups of your own.</summary>
internal sealed class ProjectsView : UserControl
{
    private readonly Tracker _tracker;
    private readonly ContentControl _body = new();
    private readonly List<(Border Box, int? Group)> _sections = [];
    private static bool _showArchived;
    /// <summary>The group whose name is being typed.</summary>
    private static string? _renaming;

    /// <summary>For when the page is left with a name half typed.</summary>
    internal static void Reset() => _renaming = null;

    public ProjectsView(Tracker tracker)
    {
        _tracker = tracker;
        Content = new Border { Padding = new(16, 22, 28, 22), Child = _body };
        ShowList();
    }

    private void ShowList()
    {
        var archived = _tracker.Projects.Where(p => p.Archived).ToList();
        var title = Look.Heading(T("Projects", "Projekte"), 24);
        title.VerticalAlignment = VerticalAlignment.Center;
        var buttons = Look.Side(
            Look.Button("NewGroup", T("Add group", "Gruppe anlegen"), AddGroup),
            Look.Button("NewProject", T("Add project", "Projekt anlegen"), () => ShowProject(null), true));
        Grid.SetColumn(buttons, 1);
        var top = new Grid { MinHeight = 38, Margin = new(12, 0), ColumnDefinitions = new("*,Auto"), Children = { title, buttons } };
        _sections.Clear();
        var body = Look.Stack(6, top);
        body.Children.AddRange(_tracker.Grouped(_tracker.ActiveProjects, empty: true).Select(g => Section(g.Group, g.Projects)));
        if (archived.Count > 0)
        {
            var old = Tiles(archived);
            (old.IsVisible, old.Margin) = (_showArchived, new(12, 0));
            buttons.Children.Insert(0, Look.Button("ShowArchived", T("Archived", "Archiviert"), () => old.IsVisible = _showArchived = !_showArchived));
            body.Children.Add(old);
        }
        body.MaxWidth = 884;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        _body.Content = body;
    }

    private void AddGroup()
    {
        var name = T("New group", "Neue Gruppe");
        for (var i = 2; _tracker.Groups.Any(g => g.Name == name); i++)
            name = T("New group ", "Neue Gruppe ") + i;
        _renaming = name;
        _tracker.AddGroup(name); // shows the page anew
    }

    /// <summary>A group with its projects. Projects can be dragged onto it.</summary>
    private Border Section(ProjectGroup? group, IReadOnlyList<Project> projects)
    {
        var content = Look.Stack(4);
        var section = new Border { Name = "Group_" + (group?.Id ?? 0), Padding = new(10, 6, 10, 10), CornerRadius = new(16), BorderThickness = new(2), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent, Child = content };
        _sections.Add((section, group?.Id));
        if (group is not null)
        {
            var remove = Look.Quiet("RemoveGroup_" + group.Id, T("Remove group", "Gruppe entfernen"), () => _tracker.RemoveGroup(group.Id), "Dim").Say(T("Remove the group, its projects stay", "Gruppe entfernen, die Projekte bleiben"));
            remove.Opacity = 0;
            section.PointerEntered += (_, _) => remove.Opacity = 1;
            section.PointerExited += (_, _) => remove.Opacity = remove.IsFocused ? 1 : 0;
            remove.GotFocus += (_, _) => remove.Opacity = 1;
            remove.LostFocus += (_, _) => remove.Opacity = 0;
            Grid.SetColumn(remove, 1);
            content.Children.Add(new Grid { MinHeight = 40, ColumnDefinitions = new("*,Auto"), Children = { _renaming == group.Name ? NameBox(group) : NameButton(group), remove } });
        }
        if (projects.Count > 0)
            content.Children.Add(Tiles(projects));
        else
        {
            var hint = Look.Label(T("Drag a project here", "Zieh ein Projekt hierher"), color: "Dim");
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            content.Children.Add(new Border { Height = 64, CornerRadius = new(16), BorderThickness = new(1), Child = hint }.Paint(Border.BorderBrushProperty, "Line"));
        }
        return section;
    }

    private Button NameButton(ProjectGroup group)
    {
        var label = Look.Label(group.Name, 16, FontWeight.Medium);
        (label.TextWrapping, label.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var name = Look.Button("RenameGroup_" + group.Id, label, () =>
        {
            _renaming = group.Name;
            ShowList();
        }).Say(T($"Rename {group.Name}", $"{group.Name} umbenennen"));
        (name.BorderThickness, name.Background, name.Padding, name.Margin, name.HorizontalAlignment) = (new(0), Brushes.Transparent, new(8, 4), new(-8, 0), HorizontalAlignment.Left);
        return name;
    }

    private StackPanel NameBox(ProjectGroup group)
    {
        var taken = Look.Label("", 14, FontWeight.Medium, "Hot");
        (taken.Name, taken.IsVisible) = ("GroupTaken", false);
        var box = new TextBox { Name = "GroupName", Text = group.Name, MaxLength = 60, Width = 260, HorizontalAlignment = HorizontalAlignment.Left }.Say(T("Name of the group", "Name der Gruppe"));
        void End(bool save)
        {
            if (_renaming is null)
                return;
            var name = box.Text?.Trim() ?? "";
            if (save && _tracker.IsTaken(group.Id, name))
            {
                (taken.Text, taken.IsVisible) = (T($"Another group is called {name}. Choose another name.", $"Eine andere Gruppe heißt schon {name}. Nimm einen anderen Namen."), true);
                return;
            }
            _renaming = null;
            if (!save || name == group.Name || !_tracker.RenameGroup(group.Id, name))
                ShowList();
        }
        box.LostFocus += (_, _) => End(true);
        box.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
                End(e.Key == Key.Enter);
        };
        box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); box.BringIntoView(); });
        return Look.Stack(4, box, taken);
    }

    private WrapPanel Tiles(IEnumerable<Project> projects) => new WrapPanel { ItemSpacing = 14, LineSpacing = 14 }.With(projects.Select(Tile));

    private Panel Tile(Project p)
    {
        var code = p.CostCentreOn(_tracker.Today);
        var name = Look.Label(p.Name, 16);
        (name.MaxLines, name.TextTrimming) = (2, TextTrimming.CharacterEllipsis);
        var texts = Look.Stack(2, name, Look.Label(code ?? T("No cost centre", "Keine Kostenstelle"), 14, color: code is null ? "Hot" : "Dim"));
        texts.VerticalAlignment = VerticalAlignment.Bottom;
        var open = Look.Button("Project_" + p.Id, texts, () => ShowProject(p));
        (open.CornerRadius, open.Padding) = (new(16), new(18, 14));
        (open.HorizontalAlignment, open.VerticalAlignment, open.HorizontalContentAlignment, open.VerticalContentAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);

        var look = Look.Button("Look_" + p.Id, "", () => { }).Say(T($"Colour and icon of {p.Name}", $"Farbe und Symbol von {p.Name}"));
        (look.Width, look.Height, look.MinHeight, look.Padding, look.CornerRadius) = (40, 40, 40, new(0), new(12));
        (look.HorizontalAlignment, look.VerticalAlignment, look.Margin) = (HorizontalAlignment.Left, VerticalAlignment.Top, new(14, 10, 0, 0));
        var tile = new Panel { Width = 240, Height = 116, Opacity = p.Archived ? .6 : 1, Children = { open, look } };

        var now = p;
        void Show()
        {
            Look.Fill(open, Look.Tint(now.Color, .13), null);
            open.Resources["ButtonBackgroundPointerOver"] = Look.Tint(now.Color, .22);
            Look.Fill(look, Brushes.Transparent, null);
            look.Resources["ButtonBackgroundPointerOver"] = Look.Tint(now.Color, .25);
            var mark = now.Icon.Length > 0 ? ProjectLook.Mark(_tracker, now, 32) : Look.Dot(now.Color);
            if (now.Icon.Length == 0)
                (mark.Width, mark.Height, mark.Margin) = (14, 14, new(0, 0, 18, 6));
            look.Content = mark;
        }
        Show();

        // Saving builds the page anew, which would close the menu. So that waits until it is closed.
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.Opening += (_, _) =>
        {
            var icons = ProjectLook.Icons(_tracker, i =>
            {
                now = now with { Icon = i };
                Show();
                if (!flyout.IsOpen) // the window for choosing a file closes the menu on some systems
                    _tracker.SaveProject(now);
            });
            var body = Look.Stack(10, ProjectLook.Colors(now.Color, c => { now = now with { Color = c }; Show(); }, 26), icons);
            body.Width = 344;
            flyout.Content = body;
        };
        flyout.Closed += (_, _) =>
        {
            if (now != p)
                _tracker.SaveProject(now);
        };
        look.Flyout = flyout;
        if (p.Id != Project.General && !p.Archived)
            Draggable(tile, open, p);
        return tile;
    }

    /// <summary>Moves a tile with the mouse, and the project into the group where it is dropped.</summary>
    private void Draggable(Panel tile, Button open, Project p)
    {
        Point? start = null;
        var moving = false;
        (Border Box, int? Group)? over = null;
        void Mark((Border Box, int? Group)? next)
        {
            if (over is { } old)
                (old.Box.BorderBrush, old.Box.Background) = (Brushes.Transparent, Brushes.Transparent);
            over = next;
            if (next is { } now)
                now.Box.Paint(Border.BorderBrushProperty, "OwnMark").Paint(Border.BackgroundProperty, "Side");
        }
        void End()
        {
            (start, moving, tile.RenderTransform, tile.Opacity, tile.ZIndex) = (null, false, null, 1, 0);
            foreach (var (box, _) in _sections)
                box.ZIndex = 0;
            Mark(null);
        }
        open.AddHandler(PointerPressedEvent, (_, e) => start = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? e.GetPosition(this) : null, RoutingStrategies.Tunnel);
        open.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (start is not { } from)
                return;
            var by = e.GetPosition(this) - from;
            if (!moving && Math.Abs(by.X) + Math.Abs(by.Y) < 8)
                return;
            if (!moving)
            {
                (moving, tile.Opacity, tile.ZIndex) = (true, .85, 1);
                foreach (var (box, group) in _sections)
                    box.ZIndex = group == p.Group ? 1 : 0;
            }
            tile.RenderTransform = new TranslateTransform(by.X, by.Y);
            var at = _sections.Find(s => new Rect(s.Box.Bounds.Size).Contains(e.GetPosition(s.Box)));
            Mark(at.Box is null || at.Group == p.Group ? null : at);
        }, RoutingStrategies.Tunnel);
        open.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            var (dropped, target) = (moving, over);
            End();
            if (!dropped)
                return;
            e.Handled = true; // not a click
            if (target is { } t)
                _tracker.SaveProject(p with { Group = t.Group });
            else
                ShowList();
        }, RoutingStrategies.Tunnel);
        open.PointerCaptureLost += (_, _) => End();
    }

    /// <summary>The form for a project, or for a new one.</summary>
    private void ShowProject(Project? known)
    {
        _renaming = null;
        var (fresh, general) = (known is null, known?.Id == Project.General);
        var p = known ?? new(-1, "", Look.Palette.MinBy(c => _tracker.ActiveProjects.Count(o => o.Color == c))!, false, []);
        var pre = fresh ? "New" : "Edit";
        var name = new TextBox { Name = pre + "Name", Text = p.Name, MaxLength = 80, IsEnabled = !general };
        var unnamed = Look.Label(T("The project needs a name.", "Das Projekt braucht einen Namen."), 14, FontWeight.Medium, "Hot");
        (unnamed.Name, unnamed.IsVisible) = ("NoName", false);
        name.TextChanged += (_, _) => unnamed.IsVisible = unnamed.IsVisible && string.IsNullOrWhiteSpace(name.Text);
        var current = p.CostCentreOn(_tracker.Today);
        var code = new TextBox { Name = pre + "Code", Text = current ?? "", MaxLength = 40, PlaceholderText = T("None yet", "Noch keine") };
        var from = Look.DateField("EditCodeFrom", _tracker.Today);
        var since = Look.Stack(4, Look.Label(T("Use the new cost centre from", "Die neue Kostenstelle gilt ab"), 14, color: "Dim"), from);
        since.IsVisible = false;
        code.TextChanged += (_, _) => since.IsVisible = current is not null && !string.IsNullOrWhiteSpace(code.Text) && code.Text.Trim() != current;

        var (color, icon, group, newGroup) = (p.Color, p.Icon, p.Group, (TextBox?)null);
        var mark = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        var iconName = Look.Label("", color: "Dim");
        void ShowIcon()
        {
            mark.Content = ProjectLook.Mark(_tracker, p with { Color = color, Icon = icon }, 36);
            iconName.Text = icon.Length == 0 ? T("No icon", "Kein Symbol") : KitIcons.Find(icon)?.Title ?? T("Your own picture", "Eigenes Bild");
        }
        ShowIcon();
        var choose = Look.Button("ChooseIcon", T("Choose…", "Wählen…"), () => { });
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.Opening += (_, _) =>
        {
            flyout.Content = ProjectLook.Icons(_tracker, i => { icon = i; ShowIcon(); flyout.Hide(); });
        };
        choose.Flyout = flyout;

        var groups = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        void ShowGroups(bool add = false)
        {
            groups.Children.Clear();
            newGroup = null;
            foreach (var g in _tracker.Groups.Select(g => ((int?)g.Id, g.Name)).Prepend((null, T("None", "Keine"))))
            {
                var on = g.Item1 == group && !add;
                var chip = Look.Button("Pick_group_" + (g.Item1 ?? 0), g.Name, () => { group = g.Item1; ShowGroups(); }).Say(on ? g.Name + T(", chosen", ", gewählt") : g.Name);
                (chip.CornerRadius, chip.MinHeight, chip.Padding) = (new(17), 34, new(14, 3));
                if (on)
                    Look.Fill(chip, Look.Petrol, Look.White);
                groups.Children.Add(chip);
            }
            if (add)
            {
                newGroup = new TextBox { Name = "FormGroupName", Width = 200, MaxLength = 60, PlaceholderText = T("Name of the group", "Name der Gruppe") }.Say(T("Name of the group", "Name der Gruppe"));
                newGroup.AttachedToVisualTree += (s, _) => Dispatcher.UIThread.Post(() => ((TextBox)s!).Focus());
                newGroup.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
                groups.Children.Add(newGroup);
                return;
            }
            var more = Look.Button("FormNewGroup", T("New group…", "Neue Gruppe…"), () => ShowGroups(true));
            (more.CornerRadius, more.MinHeight, more.Padding) = (new(17), 34, new(14, 3));
            groups.Children.Add(more);
        }
        ShowGroups();

        void Save()
        {
            if (string.IsNullOrWhiteSpace(name.Text))
            {
                unnamed.IsVisible = true;
                name.Focus();
                return;
            }
            var typed = code.Text?.Trim() ?? "";
            var centres = p.CostCentres.ToList();
            if (typed.Length > 0 && typed != current)
            {
                var start = current is null ? new DateOnly(2000, 1, 1) : DateOnly.FromDateTime(from.SelectedDate ?? _tracker.Clock);
                centres.RemoveAll(c => c.From >= start);
                centres.Add(new(start, typed));
            }
            else if (typed.Length == 0)
                centres.Clear();
            if (newGroup is { Text: { } wanted } && !string.IsNullOrWhiteSpace(wanted))
                group = _tracker.AddGroup(wanted);
            if (fresh)
                _tracker.AddProject(name.Text.Trim(), color, typed, icon, group);
            else
                _tracker.SaveProject(p with { Name = name.Text.Trim(), Color = color, CostCentres = centres, Icon = icon, Group = group });
        }
        foreach (var box in new[] { name, code })
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };

        var buttons = Look.Side(Look.Button(fresh ? "AddProject" : "SaveProject", fresh ? T("Add project", "Projekt anlegen") : T("Save", "Speichern"), Save, true), Look.Button("CancelProject", T("Cancel", "Abbrechen"), ShowList));
        if (!general && !fresh)
            buttons.Children.Add(Look.Button("ArchiveProject", p.Archived ? T("Use again", "Wieder verwenden") : T("Archive", "Archivieren"), () => _tracker.SaveProject(p with { Archived = !p.Archived })));
        var body = Look.Stack(14, Look.Heading(fresh ? T("New project", "Neues Projekt") : p.Name, 24), Field("Name", Look.Stack(4, name, unnamed)),
            Field(T("Colour", "Farbe"), ProjectLook.Colors(color, c => { color = c; ShowIcon(); })),
            Field(T("Icon", "Symbol"), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { mark, choose, iconName } }));
        if (!general)
            body.Children.Add(Field(T("Group", "Gruppe"), groups));
        body.Children.Add(Field(T("Cost centre", "Kostenstelle"), code));
        body.Children.Add(since);
        if (p.CostCentres.Count > 1)
            body.Children.Add(Look.Label(T("Before: ", "Vorher: ") + string.Join(", ", p.CostCentres.OrderBy(c => c.From).SkipLast(1).Select((c, i) => $"{c.Code} {T("until", "bis")} {p.CostCentres.OrderBy(x => x.From).ElementAt(i + 1).From.AddDays(-1).In("d MMM yyyy")}")), 14, color: "Dim"));
        body.Children.Add(buttons);
        (body.MaxWidth, body.MinWidth, body.HorizontalAlignment, body.Margin) = (460, 380, HorizontalAlignment.Left, new(12, 0, 0, 0));
        if (fresh)
            name.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => name.Focus());
        _body.Content = body;
    }

    private static StackPanel Field(string label, Control field) => Look.Stack(4, Look.Label(label, 14, FontWeight.Medium), field);
}
