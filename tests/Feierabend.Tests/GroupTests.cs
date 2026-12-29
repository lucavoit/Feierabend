using Avalonia.Controls;
using Avalonia.Input;
using Feierabend.Core;

namespace Feierabend.Tests;

[Collection(nameof(GermanTests))] // it changes the language, which is one for the whole app
public sealed class GroupTests
{
    [Fact]
    public void A_removed_group_comes_back_with_its_projects()
    {
        using var t = new TestTracker();
        var group = t.Tracker.AddGroup("Customers");
        var (a, b) = (t.Tracker.AddProject("A", "#111111", "1", group: group), t.Tracker.AddProject("B", "#222222", null, group: group));
        var other = t.Tracker.AddProject("C", "#333333", null);
        string? said = null;
        t.Tracker.Changed += label => said ??= label;
        t.Tracker.RemoveGroup(group);
        Assert.Equal("Group removed", said);
        Assert.Empty(t.Tracker.Groups);
        t.Tracker.SaveProject(t.Tracker.Find(a) with { Name = "A2" }); // what happened since stays

        t.Tracker.Undo();
        var back = Assert.Single(t.Tracker.Groups);
        Assert.Equal("Customers", back.Name);
        Assert.Equal([back.Id, back.Id, null], new[] { a, b, other }.Select(p => t.Tracker.Find(p).Group));
        Assert.Equal(("A2", "1"), (t.Tracker.Find(a).Name, t.Tracker.Find(a).CostCentreOn(TestTracker.Thursday)));
        t.Restart();
        Assert.Equal(2, t.Tracker.Projects.Count(p => p.Group == back.Id));
    }

    [Fact]
    public void Undo_joins_a_group_that_got_the_name_since()
    {
        using var t = new TestTracker();
        var group = t.Tracker.AddGroup("Customers");
        var a = t.Tracker.AddProject("A", "#111111", null, group: group);
        t.Tracker.RemoveGroup(group);
        var again = t.Tracker.AddGroup("customers");
        t.Tracker.Undo();
        Assert.Equal(again, Assert.Single(t.Tracker.Groups).Id);
        Assert.Equal(again, t.Tracker.Find(a).Group);
    }

    [Theory]
    [InlineData(Language.English, "Another group is called Inside. Choose another name.", "The project needs a name.")]
    [InlineData(Language.German, "Eine andere Gruppe heißt schon Inside. Nimm einen anderen Namen.", "Das Projekt braucht einen Namen.")]
    public Task A_name_that_does_not_work_says_why(Language language, string taken, string missing) => WindowTests.Session.Dispatch(() =>
    {
        using var t = new TestTracker();
        try
        {
            t.Tracker.ClockIn(); // no first start
            t.Tracker.SetPreferences(t.Tracker.Preferences with { Language = language });
            t.Tracker.AddGroup("Inside");
            var id = t.Tracker.AddGroup("Outside");
            var w = WindowTests.OpenWindow(t);
            w.Go("Projects");
            WindowTests.Click(WindowTests.Find<Button>(w, "RenameGroup_" + id));
            void Enter(string name)
            {
                var box = WindowTests.Find<TextBox>(w, "GroupName");
                box.Text = name;
                box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            }
            Enter("inside ");
            Assert.Equal(taken.Replace("Inside", "inside"), WindowTests.Find<TextBlock>(w, "GroupTaken").Text);
            WindowTests.Shot(w, "group-taken-" + language);
            Enter("Elsewhere");
            Assert.Equal(["Elsewhere", "Inside"], t.Tracker.Groups.Select(g => g.Name));

            WindowTests.Click(WindowTests.Find<Button>(w, "NewProject"));
            var note = WindowTests.Find<TextBlock>(w, "NoName");
            Assert.False(note.IsVisible);
            WindowTests.Click(WindowTests.Find<Button>(w, "AddProject"));
            Assert.Equal((true, missing), (note.IsVisible, note.Text));
            WindowTests.Find<TextBox>(w, "NewName").Text = "Webshop";
            WindowTests.Settle();
            Assert.False(note.IsVisible);
            w.Close();
        }
        finally
        {
            Texts.Use(Language.English);
        }
    }, CancellationToken.None);
}
