using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using static Feierabend.Core.TimeText;

namespace Feierabend;

internal sealed class SettingsView : UserControl
{
    private static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"];
    private readonly Tracker _tracker;

    public SettingsView(Tracker tracker)
    {
        _tracker = tracker;
        var goals = tracker.Goals;

        var contract = Hours("Contract", ((decimal)goals.Contract / 60).ToString("0.##", CultureInfo.InvariantCulture), "Contract hours per weekday", m => Goals with { Contract = m });
        var own = new UniformGrid { Columns = 5, ColumnSpacing = 8 };
        for (var i = 0; i < 5; i++)
        {
            var day = i;
            own.Children.Add(Look.Stack(4, Look.Label(Days[i], 14), Hours("Own" + i, Duration(goals.Own[i]), Days[i], m => Goals with { Own = [.. Goals.Own.Select((x, n) => n == day ? m : x)] })));
        }
        var difference = goals.Own.Sum() - goals.Contract * 5;
        var week = $"{Duration(goals.Own.Sum())} per week, " + (difference == 0 ? "the same as your contract." : $"{Signed(difference)} compared with your contract.");

        var remind = Check("Remind", "Remind me when I work more than 6 hours without 30 minutes of break", tracker.RemindOfBreak, tracker.SetRemindOfBreak);
        var autostart = Check("Autostart", "Start with Windows", Autostart.On, on => Autostart.On = on);
        autostart.IsVisible = Autostart.Available;

        var body = Look.Stack(10,
            Look.Heading("Settings", 24),
            Title("Contract hours"), Look.Label("The same every weekday. Your balance is measured against them.", 14, color: "Dim"),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { contract, Look.Label($"hours, that is {Duration(goals.Contract)} a day") } },
            Title("My own goals"), Look.Label("They decide when it is time for Feierabend. Type 8:30 or 8.5.", 14, color: "Dim"),
            own, Look.Label(week, weight: FontWeight.SemiBold),
            Title("Everything else"), remind, autostart,
            Look.Label("Austrian public holidays have no goal.", color: "Dim"),
            Look.Label($"Your data and its daily backups are in {Program.DataFolder}", 14, color: "Dim"));
        body.MaxWidth = 640;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        body.Margin = new(28, 22);
        Content = new ScrollViewer { Content = body };
    }

    private Goals Goals => _tracker.Goals;

    private static TextBlock Title(string text)
    {
        var title = Look.Label(text, 16, FontWeight.Bold);
        title.Margin = new(0, 14, 0, 0);
        return title;
    }

    /// <summary>Saves when you leave the field or press Enter. Something that isn't a number goes back to what it was.</summary>
    private TextBox Hours(string name, string value, string label, Func<int, Goals> change)
    {
        var box = new TextBox { Name = name, Text = value, Width = name == "Contract" ? 90 : double.NaN, MinWidth = 0, MaxLength = 5 }.Say(label);
        void Save()
        {
            if (box.Text == value)
                return;
            if (ParseHours(box.Text) is { } minutes)
                _tracker.SetGoals(change(minutes));
            else
                box.Text = value;
        }
        box.LostFocus += (_, _) => Save();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        return box;
    }

    private static CheckBox Check(string name, string text, bool on, Action<bool> change)
    {
        var box = new CheckBox { Name = name, Content = text, IsChecked = on };
        box.IsCheckedChanged += (_, _) => change(box.IsChecked == true);
        return box;
    }
}
