using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Feierabend.Core;
using static Feierabend.Tests.WindowTests;

namespace Feierabend.Tests;

/// <summary>Colours, icons and groups of projects, and choosing one in the small timer.</summary>
public sealed class ProjectTests
{
    /// <summary>The example day with nine projects in three groups.</summary>
    internal static TestTracker Grouped()
    {
        var t = Example();
        var x = t.Tracker;
        var (one, two, own) = (x.AddGroup("Alpenhof"), x.AddGroup("Nordlicht"), x.AddGroup("Internal"));
        x.SaveProject(x.Find(1) with { Icon = "shopping-cart", Group = one });
        x.SaveProject(x.Find(2) with { Icon = "users", Group = two });
        x.SaveProject(x.Find(3) with { Icon = "headphones", Group = two });
        x.AddProject("Booking app", Look.Palette[8], "4712", "brand:figma", one);
        x.AddProject("Newsletter", "#FFD400", "4711", "mail", one);
        x.AddProject("Data migration", Look.Palette[5], "4821", "database", two);
        x.AddProject("Intranet", Look.Palette[3], "5000", "house", own);
        x.AddProject("Recruiting", Look.Palette[7], "5000", "", own);
        x.AddProject("Training", Look.Palette[6], "5010", "graduation-cap");
        return t;
    }

    private static Task On(Action<TestTracker> test) => Session.Dispatch(() =>
    {
        using var t = Grouped();
        test(t);
    }, CancellationToken.None);

    private static MainWindow Projects(TestTracker t)
    {
        var w = OpenWindow(t);
        w.Go("Projects");
        Settle();
        return w;
    }

    private static T In<T>(Button opener, string name) where T : Control
    {
        Settle();
        return ((Control)((Flyout)opener.Flyout!).Content!).GetVisualDescendants().OfType<T>().First(c => c.Name == name);
    }

    private static void ShotOf(Control inPopup, string name)
    {
        Settle();
        if (Environment.GetEnvironmentVariable("FEIERABEND_SHOTS") is { Length: > 0 } folder && TopLevel.GetTopLevel(inPopup) is { } top)
            top.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    [Fact]
    public void Groups_stay_after_a_restart_and_leave_their_projects_when_removed()
    {
        using var t = new TestTracker();
        var group = t.Tracker.AddGroup(" Alpenhof ");
        Assert.Equal(group, t.Tracker.AddGroup("alpenhof"));
        var id = t.Tracker.AddProject("Webshop", "#FFD400", null, "mail", group);
        var other = t.Tracker.AddGroup("Internal");
        Assert.False(t.Tracker.RenameGroup(other, "ALPENHOF"));
        Assert.True(t.Tracker.RenameGroup(group, "AlpenHof"));
        t.Restart();
        Assert.Equal(("mail", group, "#FFD400"), (t.Tracker.Find(id).Icon, t.Tracker.Find(id).Group, t.Tracker.Find(id).Color));
        Assert.Equal([null, "AlpenHof"], t.Tracker.Grouped(t.Tracker.Projects).Select(g => g.Group?.Name));
        Assert.Equal([null, "AlpenHof", "Internal"], t.Tracker.Grouped(t.Tracker.Projects, empty: true).Select(g => g.Group?.Name));
        t.Tracker.RemoveGroup(group);
        t.Restart();
        Assert.Null(t.Tracker.Find(id).Group);
    }

    [Fact]
    public Task A_picture_is_made_small_and_goes_with_its_project() => On(t =>
    {
        var file = Path.Combine(Path.GetTempPath(), $"feierabend-{Guid.NewGuid():N}.png");
        using (var big = new RenderTargetBitmap(new(600, 300)))
            big.Save(file, PngBitmapEncoderOptions.Default);
        var icon = ProjectLook.Keep(t.Tracker, file)!;
        File.WriteAllText(file, "not a picture");
        Assert.Null(ProjectLook.Keep(t.Tracker, file));
        File.Delete(file);
        using (var small = new Bitmap(new MemoryStream(t.Tracker.Picture(icon)!)))
            Assert.Equal(new PixelSize(128, 64), small.PixelSize);
        t.Tracker.SaveProject(t.Tracker.Find(1) with { Icon = icon });
        t.Restart();
        Assert.NotNull(t.Tracker.Picture(t.Tracker.Find(1).Icon));
        t.Tracker.SaveProject(t.Tracker.Find(1) with { Icon = "" });
        Assert.Null(t.Tracker.Picture(icon)); // nobody uses it any more
    });

    [Fact]
    public Task Color_and_icon_are_chosen_on_the_tile() => On(t =>
    {
        var w = Projects(t);
        Shot(w, "groups");
        var look = Find<Button>(w, "Look_8");
        look.Flyout!.ShowAt(look);
        Click(In<Button>(look, "ColorOwn"));
        In<TextBox>(look, "PickerHex").Text = "#12ab9f";
        Settle();
        In<TextBox>(look, "IconSearch").Text = "recruit";
        In<TextBox>(look, "IconSearch").Text = "handshake";
        ShotOf((Control)((Flyout)look.Flyout).Content!, "look-menu");
        Click(In<Button>(look, "Icon_handshake"));
        look.Flyout.Hide();
        Settle();
        Assert.Equal(("#12AB9F", "handshake"), (t.Tracker.Find(8).Color, t.Tracker.Find(8).Icon));
        w.Close();
    });

    [Fact]
    public Task A_project_is_dragged_into_a_group() => On(t =>
    {
        var w = Projects(t);
        Point Middle(string name) => Find<Control>(w, name) is var c ? c.TranslatePoint(new(c.Bounds.Width / 2, c.Bounds.Height * .7), w)!.Value : default;
        var (from, to) = (Middle("Project_9"), Middle("Group_1"));
        w.MouseMove(from);
        w.MouseDown(from, MouseButton.Left);
        w.MouseMove(new(from.X + 20, from.Y + 20));
        w.MouseMove(to);
        Shot(w, "groups-drag");
        w.MouseUp(to, MouseButton.Left);
        Settle();
        Assert.Equal(1, t.Tracker.Find(9).Group);
        Find<Button>(w, "Project_9"); // the list is still open, a drag is not a click
        w.Close();
    });

    [Fact]
    public Task Groups_are_added_renamed_and_removed() => On(t =>
    {
        var w = Projects(t);
        Click(Find<Button>(w, "NewGroup"));
        Find<TextBox>(w, "GroupName").Text = "Zebra";
        w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle();
        Assert.Contains(t.Tracker.Groups, g => g.Name == "Zebra");
        Click(Find<Button>(w, "RenameGroup_1"));
        Find<TextBox>(w, "GroupName").Text = "Never";
        w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Click(Find<Button>(w, "RemoveGroup_2"));
        Assert.Equal(["Alpenhof", "Internal", "Zebra"], t.Tracker.Groups.Select(g => g.Name));
        Assert.Null(t.Tracker.Find(2).Group);

        Click(Find<Button>(w, "NewProject"));
        Find<TextBox>(w, "NewName").Text = "Shop";
        Click(Find<Button>(w, "FormNewGroup"));
        Find<TextBox>(w, "FormGroupName").Text = "Acme";
        Click(Find<Button>(w, "AddProject"));
        Assert.Equal("Acme", t.Tracker.Groups.Single(g => g.Id == t.Tracker.Projects.Single(p => p.Name == "Shop").Group).Name);
        Click(Find<Button>(w, "Project_1"));
        Shot(w, "project-form");
        w.Close();
    });

    [Fact]
    public Task The_mini_timer_finds_projects_by_name_and_group() => On(t =>
    {
        var mini = new MiniTimer(t.Tracker, () => { });
        mini.ShowTimer();
        Settle();
        List<string> Rows() { Settle(); return [.. mini.GetVisualDescendants().OfType<Button>().Select(b => b.Name).OfType<string>().Where(n => n.StartsWith("Mini_") || n == "MiniAdd")]; }
        void Press(Key key, PhysicalKey physical) { mini.KeyPress(key, RawInputModifiers.None, physical, null); Settle(); }
        Shot(mini, "mini-closed");
        Assert.Equal(["Mini_2", "Mini_0", "Mini_3"], Rows()); // the last used, not the running one

        mini.KeyTextInput("n");
        Assert.Contains("Mini_7", Rows());
        var search = Find<TextBox>(mini, "MiniSearch");
        Assert.True(search.IsFocused);
        mini.KeyTextInput("o");
        Settle();
        Assert.Equal("no", search.Text);
        search.Text = "";
        Assert.Equal(10, Rows().Count);
        Shot(mini, "mini-open");
        mini.Tick(); // a new minute doesn't take away what is typed
        search.Text = "nord";
        Assert.Equal(["Mini_2", "Mini_6", "Mini_3", "MiniAdd"], Rows());
        t.At("14:22:00"); mini.Tick();
        Shot(mini, "mini-search");
        Press(Key.Down, PhysicalKey.ArrowDown);
        Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal(6, t.Tracker.Running);
        Assert.Equal(["Mini_1", "Mini_2", "Mini_0"], Rows());

        Click(Find<Button>(mini, "MiniProject"));
        Find<TextBox>(mini, "MiniSearch").Text = "Audit";
        Settle();
        Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal("Audit", t.Tracker.Find(t.Tracker.Running!.Value).Name);
        Click(Find<Button>(mini, "MiniProject"));
        Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal(3, Rows().Count);
        Assert.True(mini.IsVisible);
        Press(Key.Escape, PhysicalKey.Escape);
        Assert.False(mini.IsVisible);
    });

    [Fact]
    public Task Icons_and_pictures_show_in_light_and_dark() => On(t =>
    {
        var file = Path.Combine(t.Folder, "logo.png");
        using (var logo = new RenderTargetBitmap(new(200, 200)))
        {
            using (var g = logo.CreateDrawingContext())
            {
                g.DrawEllipse(Look.Paint("#1B73BA"), null, new Point(100, 100), 90, 90);
                g.DrawEllipse(Look.Sun, null, new Point(100, 118), 46, 46);
            }
            logo.Save(file, PngBitmapEncoderOptions.Default);
        }
        t.Tracker.SaveProject(t.Tracker.Find(2) with { Icon = ProjectLook.Keep(t.Tracker, file)! });
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current!.RequestedThemeVariant = theme;
                var w = OpenWindow(t);
                Shot(w, "today-icons-" + theme);
                Assert.Contains(Find<Button>(w, "Start_2").GetVisualDescendants(), c => c is Image);
                w.Go("Projects");
                Shot(w, "groups-" + theme);
                w.Close();
                var mini = new MiniTimer(t.Tracker, () => { });
                mini.ShowTimer();
                Shot(mini, "mini-closed-" + theme);
                Click(Find<Button>(mini, "MiniProject"));
                Shot(mini, "mini-open-" + theme);
                mini.Hide();
            }
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
        }
    });
}
