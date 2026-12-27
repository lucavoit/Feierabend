using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Feierabend.Core;
using Feierabend.Core.Dockhand;
using static Feierabend.Core.TimeText;

namespace Feierabend;

internal sealed class SettingsView : UserControl
{
    private static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"];
    private readonly Tracker _tracker;

    public SettingsView(Tracker tracker, ApiServer api, DeckLink deck)
    {
        _tracker = tracker;
        var goals = tracker.Goals;

        var contract = Hours("Contract", ((decimal)goals.Contract / 60).ToString("0.##", CultureInfo.InvariantCulture), "Standard hours per weekday", AskSince);
        var own = new UniformGrid { Columns = 5, ColumnSpacing = 8 };
        for (var i = 0; i < 5; i++)
        {
            var day = i;
            own.Children.Add(Look.Stack(4, Look.Label(Days[i], 14), Hours("Own" + i, Duration(goals.Own[i]), Days[i], m => tracker.SetGoals(Goals with { Own = [.. Goals.Own.Select((x, n) => n == day ? m : x)] }))));
        }
        var difference = goals.Own.Sum() - goals.Contract * 5;
        var week = $"{Duration(goals.Own.Sum())} per week, " + (difference == 0 ? "the same as your standard hours." : $"{Signed(difference)} compared with your standard hours.");

        var remind = Check("Remind", "Remind me when I work more than 6 hours without 30 minutes of break", tracker.RemindOfBreak, tracker.SetRemindOfBreak);
        var autostart = Check("Autostart", "Start with Windows", Autostart.On, on => Autostart.On = on);
        autostart.IsVisible = Autostart.Available;

        var bar = Cards(2, tracker.TaskbarOn, new[] { ("Time", "Smallest"), ("Project and time", ""), ("With Feierabend", ""), ("With balance", "Largest") }.Select((c, i) =>
        {
            var preview = TaskbarTimer.Parts(tracker, (TaskbarLayout)i, out _, out _);
            preview.HorizontalAlignment = HorizontalAlignment.Left;
            preview.Height = 40;
            return Choice("Taskbar_" + (TaskbarLayout)i, new Viewbox { Child = preview, StretchDirection = StretchDirection.DownOnly, Height = 40, HorizontalAlignment = HorizontalAlignment.Left }, c.Item1, c.Item2, () => tracker.SetTaskbar(true, (TaskbarLayout)i), (int)tracker.TaskbarLayout == i);
        }));
        var mini = Cards(3, tracker.MiniOn, new[] { ("Small", "Only what is running"), ("Medium", "With your projects"), ("Large", "With balance and vacation") }.Select((c, i) =>
            Choice("Mini_" + (MiniLayout)i, MiniPreview(i), c.Item1, c.Item2, () => tracker.SetMini(true, (MiniLayout)i), (int)tracker.MiniLayout == i)));

        var start = tracker.StartingPoint;
        var since = new CalendarDatePicker { Name = "StartDate", SelectedDate = start.Date.ToDateTime(TimeOnly.MinValue), MinWidth = 150 }.Say("Counting starts on");
        since.SelectedDateChanged += (_, _) => { if (since.SelectedDate is { } d && DateOnly.FromDateTime(d) != start.Date) tracker.SetStart(start with { Date = DateOnly.FromDateTime(d) }); };
        var balance = Box("StartBalance", start.Balance < 0 ? "-" + Duration(start.Balance) : Duration(start.Balance), "Balance on that day", t => { if (ParseBalance(t) is not { } m) return false; tracker.SetStart(start with { Balance = m }); return true; });
        var vacation = Box("StartVacation", start.Vacation.ToString("0.##", CultureInfo.InvariantCulture), "Vacation days left on that day", t => { if (DayCount(t) is not { } d) return false; tracker.SetStart(start with { Vacation = d }); return true; });
        var perYear = Box("VacationPerYear", tracker.VacationPerYear.ToString("0.##", CultureInfo.InvariantCulture), "Vacation days per year", t => { if (DayCount(t) is not { } d) return false; tracker.SetVacationPerYear(d); return true; });

        var import = Look.Button("Import", "Import from Toggl", () => { if (TopLevel.GetTopLevel(this) is Window w) _ = new ImportWindow(tracker).ShowDialog(w); });
        import.HorizontalAlignment = HorizontalAlignment.Left;

        var body = Look.Stack(10,
            Look.Heading("Settings", 24),
            Title("Standard hours"), Look.Label("The hours in your contract, the same every weekday. Your balance is measured against them.", 14, color: "Dim"),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { contract, Look.Label($"hours, that is {Duration(goals.Contract)} a day") } }, _newContract,
            Title("Your goals"), Look.Label("They decide when it is time for Feierabend. Type 8:30 or 8.5.", 14, color: "Dim"),
            own, Look.Label(week, weight: FontWeight.SemiBold),
            Title("Balance and vacation"), Look.Label("Where counting starts. Take the numbers from your old list.", 14, color: "Dim"),
            Setting("Counting starts on", since), Setting("Balance on that day, in hours", balance), Setting("Vacation days left on that day", vacation), Setting("New vacation days every January", perYear),
            Title("Timer in the taskbar"), Check("TaskbarOn", "Show the running time in the taskbar", tracker.TaskbarOn, on => tracker.SetTaskbar(on, tracker.TaskbarLayout)), bar,
            Title("Mini timer"), Look.Label("Opens when you click the time in the taskbar or the tray icon. Switched off, a click opens this window.", 14, color: "Dim"),
            Check("MiniOn", "Use the mini timer", tracker.MiniOn, on => tracker.SetMini(on, tracker.MiniLayout)), mini,
            Title("Dockhand"), Look.Label("Keys on your deck to clock in and out, take a break and switch projects. They also show your day, balance and vacation.", 14, color: "Dim"), new DeckSettings(deck),
            Title("Export interface"), Look.Label("Lets other programs on this computer read your times, such as a helper that enters them somewhere else.", 14, color: "Dim"), Interface(api),
            Title("Move over from Toggl"), import,
            Title("Everything else"), remind, autostart,
            Look.Label("Austrian public holidays have no goal.", color: "Dim"),
            Look.Label($"Your data and its daily backups are in {Program.DataFolder}", 14, color: "Dim"),
            Look.Label($"Version {typeof(Program).Assembly.GetName().Version?.ToString(3)}", 14, color: "Dim"));
        body.MaxWidth = 640;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        body.Margin = new(28, 22);
        Content = body;
    }

    private Goals Goals => _tracker.Goals;
    private readonly StackPanel _newContract = new() { Spacing = 8, IsVisible = false };

    /// <summary>New contract hours must not change the balance of earlier days by accident, so this asks from when they apply.</summary>
    private void AskSince(int minutes)
    {
        if (_tracker.StartingPoint.Date >= _tracker.Today)
        {
            _tracker.SetGoals(Goals.WithContract(minutes, null));
            return;
        }
        var from = new CalendarDatePicker { Name = "ContractFrom", SelectedDate = _tracker.Today.ToDateTime(TimeOnly.MinValue), MinWidth = 150 }.Say("From this day");
        _newContract.Children.Clear();
        _newContract.Children.Add(Look.Label($"From when do {Duration(minutes)} hours a day apply?", weight: FontWeight.SemiBold));
        _newContract.Children.Add(Look.Side(from,
            Look.Button("ContractFromDay", "From this day", () => _tracker.SetGoals(Goals.WithContract(minutes, DateOnly.FromDateTime(from.SelectedDate ?? _tracker.Clock))), true),
            Look.Button("ContractAlways", "For all days", () => _tracker.SetGoals(Goals.WithContract(minutes, null)))));
        _newContract.IsVisible = true;
    }

    private static decimal? DayCount(string? text) => decimal.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) && d <= 400 ? d : null;

    private static Grid Setting(string text, Control field) => Look.Line(Look.Label(text), field);

    private static UniformGrid Cards(int columns, bool on, IEnumerable<Control> cards) =>
        new UniformGrid { Columns = columns, ColumnSpacing = 10, RowSpacing = 10, IsEnabled = on, Opacity = on ? 1 : .45 }.With(cards);

    private static Button Choice(string name, Control preview, string title, string text, Action click, bool selected)
    {
        var texts = Look.Stack(1, preview, Look.Label(title, weight: FontWeight.Bold));
        preview.Margin = new(0, 0, 0, 8);
        if (text.Length > 0)
            texts.Children.Add(Look.Label(text, 14, color: "Dim"));
        return Look.Card(name, texts, click, selected).Say(selected ? title + ", chosen" : title);
    }

    private static Border MiniPreview(int size)
    {
        var parts = Look.Stack(4, new Border { Height = 15, Background = Look.Paint(Look.Palette[0]) });
        for (var i = 0; i < 3 && size > 0; i++)
            parts.Children.Add(new Border { Height = 5, Margin = new(7, 0), CornerRadius = new(2), Opacity = .45 }.Paint(Border.BackgroundProperty, "Dim"));
        if (size == 2)
            parts.Children.Add(new Border { Height = 9, Margin = new(7, 0), CornerRadius = new(2), Background = Look.Available });
        return new Border { Width = 84, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new(7), ClipToBounds = true, BorderThickness = new(1), Padding = new(0, 0, 0, 5), Child = parts }
            .Paint(Border.BackgroundProperty, "Side").Paint(Border.BorderBrushProperty, "Line");
    }

    private StackPanel Interface(ApiServer api)
    {
        var on = Check("Api", "Other programs can read my hours", api.Enabled, api.SetEnabled);
        var body = Look.Stack(8, on);
        if (!api.Enabled)
            return body;
        if (api.Problem is { } problem)
            body.Children.Add(Look.Label(problem, 14, FontWeight.SemiBold, "Hot"));
        var address = new TextBox { Name = "ApiAddress", Text = $"http://127.0.0.1:{(api.Port == 0 ? ApiServer.DefaultPort : api.Port)}", IsReadOnly = true, Width = 320, HorizontalAlignment = HorizontalAlignment.Left }.Say("Address");
        var key = new TextBox { Name = "ApiKey", Text = api.Key, IsReadOnly = true, PasswordChar = '•', Width = 320 }.Say("Key");
        Button copy = null!;
        copy = Look.Button("CopyKey", "Copy key", async () =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(api.Key);
                copy.Content = "Copied";
            }
        });
        body.Children.Add(address);
        body.Children.Add(Look.Side(key, copy, Look.Button("NewKey", "New key", api.NewKey).Say("The old key stops working")));
        return body;
    }

    private static TextBlock Title(string text)
    {
        var title = Look.Label(text, 16, FontWeight.Bold);
        title.Margin = new(0, 14, 0, 0);
        return title;
    }

    private TextBox Hours(string name, string value, string label, Action<int> change)
    {
        var box = Box(name, value, label, text =>
        {
            if (ParseHours(text) is not { } minutes)
                return false;
            change(minutes);
            return true;
        });
        box.Width = name == "Contract" ? 90 : double.NaN;
        return box;
    }

    /// <summary>Saves when you leave the field or press Enter. Something that can't be read goes back to what it was.</summary>
    private static TextBox Box(string name, string value, string label, Func<string?, bool> save)
    {
        var box = new TextBox { Name = name, Text = value, Width = 150, MinWidth = 0, MaxLength = 8 }.Say(label);
        var saved = value;
        void Save()
        {
            if (box.Text == saved)
                return;
            if (save(box.Text))
                saved = box.Text;
            else
                box.Text = saved;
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
