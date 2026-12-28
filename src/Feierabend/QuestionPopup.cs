using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Feierabend.Core;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// A question in the corner by the tray, with two large answers that say when Feierabend is. It stays until it is answered,
/// put off, or no longer makes sense. Closing it is the same as "Later".
/// </summary>
internal sealed class QuestionPopup : Window
{
    private readonly Tracker _t;
    private readonly Presence _presence;
    private readonly Border _box;
    private readonly DispatcherTimer _goodbye = new() { Interval = TimeSpan.FromSeconds(6) };
    private bool _more, _answered, _busy;

    public Question Question { get; }

    public QuestionPopup(Tracker tracker, Presence presence, Question question)
    {
        (_t, _presence, Question) = (tracker, presence, question);
        Title = T("Question from Feierabend", "Frage von Feierabend");
        Width = 396;
        SizeToContent = SizeToContent.Height;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false; // whatever is being typed right now stays where it belongs
        Topmost = true;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Content = _box = new Border { Margin = new(12), Padding = new(18, 16, 18, 12), CornerRadius = new(16), BorderThickness = new(1), BoxShadow = BoxShadows.Parse("0 4 10 0 #50000000") }
            .Paint(Border.BackgroundProperty, "Bg").Paint(Border.BorderBrushProperty, "Line");
        Ask();
        SizeChanged += (_, _) => RewardPopup.Place(this);
        Opened += (_, _) => RewardPopup.Place(this);
        _goodbye.Tick += (_, _) => Close();
        _t.Changed += OnChanged;
        Closed += (_, _) =>
        {
            _goodbye.Stop();
            _t.Changed -= OnChanged;
            if (!_answered && _presence.Applies(Question))
                _presence.PutOff(Question);
        };
    }

    /// <summary>The day was changed somewhere else. The question may be answered by that.</summary>
    private void OnChanged(string? label)
    {
        if (!_busy && (_answered || !_presence.Applies(Question)))
            Close();
    }

    /// <summary>Once a minute, for the times on the answers.</summary>
    public void Tick()
    {
        if (!_answered && !_more && Question.Kind != QuestionKind.ClockOut)
            Ask();
    }

    private void Ask() => _box.Child = Look.Stack(12, Question.Kind switch
    {
        QuestionKind.Away => Away(),
        QuestionKind.BreakOver =>
        [
            Head(T("Is your break over?", "Ist deine Pause vorbei?"), T($"{Long(_t.Now - Question.From)} so far", $"Bisher {Long(_t.Now - Question.From)}")),
            Answers(Answer("Back", T("Yes", "Ja"), Feierabend(0), () => Do(_t.EndBreak, T("Back to work", "Weiter geht’s")), true), Answer("Stay", T("Not yet", "Noch nicht"), T("keeps running", "läuft weiter"), Nothing)),
        ],
        QuestionKind.ClockIn =>
        [
            Head(T($"Clock in from {Clock(Question.From)}?", $"Ab {Clock(Question.From)} einstempeln?"), T("Your computer has been in use since then.", "Seitdem ist dein Computer in Verwendung.")),
            Answers(Answer("From", T($"From {Clock(Question.From)}", $"Ab {Clock(Question.From)}"), Feierabend(0, Question.From), () => Do(() => _t.ClockInFrom(Question.From), T($"Clocked in at {Clock(Question.From)}", $"Eingestempelt um {Clock(Question.From)}")), true),
                Answer("Now", T("From now", "Ab jetzt"), Feierabend(0, _t.Now), () => Do(_t.ClockIn, T($"Clocked in at {Clock(_t.Now)}", $"Eingestempelt um {Clock(_t.Now)}")))),
            Link("NotToday", T("Not working today", "Heute arbeite ich nicht"), Nothing),
        ],
        _ => Left(),
    });

    private Control[] Away()
    {
        var project = _presence.ProjectDuring(Question) ?? Project.General;
        var pause = Answer("Break", T("Break", "Pause"), Feierabend(Question.Minutes), () => Give(Project.Break, Question.From, Question.To), _presence.WasProbablyBreak(Question));
        var still = Answer("Still", project == Project.General ? T("Kept working", "Weitergearbeitet") : T($"Still {_t.Find(project).Name}", $"Weiter {_t.Find(project).Name}"), Feierabend(0), Nothing, !_presence.WasProbablyBreak(Question));
        var links = Look.Line(Link("More", _more ? T("Less", "Weniger") : T("Something else", "Etwas anderes"), () => { _more = !_more; Ask(); }), Link("Later", T("Later", "Später"), Close));
        var head = Head(T($"You were away for {Long(Question.Minutes)}", $"Du warst {Long(Question.Minutes)} weg"), T($"{Clock(Question.From)} to {Clock(Question.To)}", $"{Clock(Question.From)} bis {Clock(Question.To)}"));
        var answers = _presence.WasProbablyBreak(Question) ? Answers(pause, still) : Answers(still, pause);
        return _more ? [head, answers, Other(project), links] : [head, answers, links];
    }

    /// <summary>Only a part of the time, another project, or it was already Feierabend.</summary>
    private StackPanel Other(int project)
    {
        var (from, to, error) = (Time("AwayFrom", Question.From, T("From", "Von")), Time("AwayTo", Question.To, T("To", "Bis")), Look.Label("", 14, FontWeight.Medium, "Hot"));
        var choices = _t.ActiveProjects.Where(p => p.Id != project).Select(p => (p.Id, p.Name)).Prepend((Id: Project.Break, Name: T("Break", "Pause"))).ToList();
        var what = new ComboBox { Name = "AwayWhat", ItemsSource = choices.Select(c => c.Name).ToList(), SelectedIndex = 0, MinHeight = 38, HorizontalAlignment = HorizontalAlignment.Stretch }.Say(T("What it was", "Was es war"));
        void Save()
        {
            if (Parse(from.Text) is not { } start || Parse(to.Text) is not { } end || start >= end || end > _t.Now)
                error.Text = T("Type two times like 12:00 and 12:30.", "Gib zwei Zeiten ein wie 12:00 und 12:30.");
            else if (Give(choices[what.SelectedIndex].Id, start, end) is { } wrong)
                error.Text = wrong;
            error.IsVisible = error.Text != "";
        }
        error.IsVisible = false;
        error.Name = "AwayProblem";
        Grid.SetColumn(to, 1);
        Grid.SetColumn(what, 2);
        var set = Look.Button("AwaySet", T("Set", "Eintragen"), Save);
        Grid.SetColumn(set, 3);
        return Look.Stack(6, new Grid { ColumnDefinitions = new("Auto,Auto,*,Auto"), ColumnSpacing = 6, Children = { from, to, what, set } }, error,
            Link("AwayLeft", T($"I had clocked out at {Clock(Question.From)}", $"Um {Clock(Question.From)} war Feierabend"), () => Do(() => _t.ClockOutAt(Question.From), T($"Clocked out at {Clock(Question.From)}", $"Ausgestempelt um {Clock(Question.From)}"))));
    }

    private Control[] Left()
    {
        var date = Question.Date;
        var day = date == _t.Today.AddDays(-1) ? T("yesterday", "gestern") : T("on ", "am ") + date.In("dddd");
        var (time, error) = (Time("LeftAt", null, T("Time you left", "Wann du gegangen bist")), Look.Label("", 14, FontWeight.Medium, "Hot"));
        (time.PlaceholderText, error.IsVisible) = ("17:00", false);
        void At(int minute)
        {
            error.IsVisible = minute <= _t[date].LastKnown;
            error.Text = T($"It has to be after {Clock(_t[date].LastKnown)}.", $"Es muss nach {Clock(_t[date].LastKnown)} sein.");
            if (!error.IsVisible)
                Do(() => _t.ClockOutLater(date, minute), T($"Clocked out at {Clock(minute)}", $"Ausgestempelt um {Clock(minute)}"));
        }
        void Save()
        {
            if (Parse(time.Text) is { } minute)
                At(minute);
            else
                (error.Text, error.IsVisible) = (T("Type a time like 17:00.", "Gib eine Zeit ein wie 17:00."), true);
        }
        time.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        var worked = Duration(_t[date].Segments(Question.From).Where(s => s.Project != Project.Break).Sum(s => s.Minutes));
        var yes = Answer("Yes", T($"Yes, at {Clock(Question.From)}", $"Ja, um {Clock(Question.From)}"), T($"{worked} worked", $"{worked} gearbeitet"), () => At(Question.From), true);
        return
        [
            Head(T($"Did you leave at {Clock(Question.From)} {day}?", $"Bist du {day} um {Clock(Question.From)} gegangen?"), T("You didn’t clock out, and that was the last time your computer was in use.", "Du hast nicht ausgestempelt, und da war dein Computer zuletzt in Verwendung.")),
            yes, Look.Line(Look.Label(T("Another time", "Andere Zeit"), color: "Dim"), Look.Side(time, Look.Button("LeftSet", T("Set", "Eintragen"), Save))), error,
            Link("Later", T("Later", "Später"), Close),
        ];
    }

    // Answers

    private string? Give(int project, int from, int to)
    {
        string? wrong = null;
        Do(() => wrong = _t.Draw(Question.Date, project, from, to), $"{(project == Project.Break ? T("Break", "Pause") : _t.Find(project).Name)}, {Clock(from)} {T("to", "bis")} {Clock(to)}", () => wrong is null);
        return wrong;
    }

    private void Do(Action change, string said, Func<bool>? worked = null)
    {
        _busy = true;
        change();
        _busy = false;
        if (worked?.Invoke() == false)
            return;
        _answered = true;
        _busy = true;
        _presence.Answered(Question);
        _busy = false;
        var undo = Link("QuestionUndo", T("Undo", "Rückgängig"), () =>
        {
            _goodbye.Stop();
            (_answered, _busy) = (false, true);
            _t.Undo();
            _busy = false;
            if (_presence.Applies(Question))
                Ask();
            else
                Close();
        });
        var text = Named(Look.Heading(said, 18), "QuestionDone");
        text.VerticalAlignment = VerticalAlignment.Center;
        _box.Child = Look.Line(text, undo);
        _goodbye.Start();
    }

    /// <summary>The day is already right.</summary>
    private void Nothing()
    {
        _answered = true;
        _busy = true;
        _presence.Answered(Question);
        Close();
    }

    /// <summary>When Feierabend is if this much more of today was a break, or if the day began at another time.</summary>
    private string Feierabend(int moreBreak, int? came = null)
    {
        var goal = _t.OwnOn(_t.Today);
        if (goal == 0)
            return T("no goal today", "heute kein Ziel");
        var worked = came is { } from ? _t.Now - from : _t.Worked(_t.Today) - moreBreak;
        return worked >= goal ? T("goal reached", "Ziel erreicht") : $"Feierabend {Words.Moment(_t.FeierabendWith(moreBreak, came))}";
    }

    // Parts

    private static StackPanel Head(string title, string text) => Look.Stack(2, Named(Look.Heading(title, 18), "QuestionTitle"), Named(Look.Label(text, color: "Dim"), "QuestionText"));

    private static T Named<T>(T control, string name) where T : Control
    {
        control.Name = name;
        return control;
    }

    /// <summary>Its text starts where all other texts start.</summary>
    private static Button Link(string name, string text, Action click)
    {
        var link = Look.Quiet(name, text, click);
        (link.HorizontalAlignment, link.Margin) = (HorizontalAlignment.Left, new(-link.Padding.Left, -4, 0, -4));
        return link;
    }

    private static Grid Answers(Button first, Button second)
    {
        Grid.SetColumn(second, 1);
        return new() { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, Children = { first, second } };
    }

    private static Button Answer(string name, string text, string note, Action click, bool main = false)
    {
        var (large, small) = (Look.Label(text, 16, color: main ? "White" : "Ink"), Look.Label(note, 13, color: main ? "White" : "Dim"));
        (large.TextWrapping, large.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var button = Look.Button("Answer_" + name, Look.Stack(1, large, small), click).Say($"{text}, {note}");
        (button.HorizontalAlignment, button.HorizontalContentAlignment, button.CornerRadius, button.Padding) = (HorizontalAlignment.Stretch, HorizontalAlignment.Left, new(10), new(14, 9));
        if (main)
        {
            Look.Fill(button, Look.Petrol, Look.White);
            button.Resources["ButtonBackgroundPointerOver"] = Look.PetrolOver;
        }
        return button;
    }

    private static TextBox Time(string name, int? value, string label) =>
        new TextBox { Name = name, Text = value is { } v ? Clock(v) : "", Width = 66, MaxLength = 5 }.Say(label);
}
