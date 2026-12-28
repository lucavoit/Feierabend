using System.Globalization;

namespace Feierabend.Core;

public enum QuestionKind
{
    /// <summary>The screen was locked while a project was running.</summary>
    Away,
    /// <summary>A break is still running although someone is back.</summary>
    BreakOver,
    /// <summary>The computer is in use on a workday, but nobody clocked in.</summary>
    ClockIn,
    /// <summary>An earlier day without a clock-out, and when the screen was locked for the last time on it.</summary>
    ClockOut,
}

/// <summary>Something to ask. <see cref="From"/> and <see cref="To"/> are minutes of the day; only being away has an end.</summary>
public sealed record Question(QuestionKind Kind, DateOnly Date, int From, int To = 0)
{
    public int Minutes => To - From;
}

/// <summary>
/// Notices from locking and unlocking the screen what someone may have forgotten, and asks. It never changes a time by itself,
/// and it knows nothing but when the screen was locked.
/// </summary>
public sealed class Presence
{
    public static readonly int[] Lengths = [5, 10, 20, 30];
    /// <summary>So long someone has to be back, and a break to have been a break, before it is worth a question.</summary>
    private const int Settled = 10, ShortBreak = 3;
    private readonly Tracker _tracker;
    private readonly Store _store;
    private bool _away = true, _starts = true;
    private DateTime? _left, _first;
    private DateOnly _askedToClockIn;

    /// <summary>Raised when there is something to ask.</summary>
    public event Action<Question>? Asked;
    public void Ask(Question q) => Asked?.Invoke(q);

    public Presence(Tracker tracker, Store store)
    {
        (_tracker, _store) = (tracker, store);
        (_left, _first) = (Time("left-at"), Time("first-seen"));
        _askedToClockIn = Time("asked-clock-in") is { } asked ? DateOnly.FromDateTime(asked) : default;
        Open = [.. (store.Setting("away-open") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Split('/')).Where(p => p.Length == 3)
            .Select(p => new Question(QuestionKind.Away, DateOnly.ParseExact(p[0], "yyyy-MM-dd", CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture), int.Parse(p[2], CultureInfo.InvariantCulture)))];
    }

    // What to ask about

    public bool AskAway => _store.Setting("ask-away") != "0";
    public bool AskClockIn => _store.Setting("ask-clock-in") != "0";
    public bool AskClockOut => _store.Setting("ask-clock-out") != "0";
    /// <summary>Being away for less than this many minutes is not worth a question.</summary>
    public int AtLeast => int.TryParse(_store.Setting("away-minutes"), CultureInfo.InvariantCulture, out var m) ? m : 10;

    public void SetAskAway(bool on) => Set("ask-away", on ? "1" : "0");
    public void SetAskClockIn(bool on) => Set("ask-clock-in", on ? "1" : "0");
    public void SetAskClockOut(bool on) => Set("ask-clock-out", on ? "1" : "0");
    public void SetAtLeast(int minutes) => Set("away-minutes", minutes.ToString(CultureInfo.InvariantCulture));

    private void Set(string key, string value)
    {
        _store.SaveSetting(key, value);
        _tracker.Announce();
    }

    // Coming and going

    /// <summary>The screen was locked, or the app ends.</summary>
    public void Leave()
    {
        if (_away)
            return;
        _away = true;
        Remember("left-at", _left = _tracker.Clock);
    }

    /// <summary>The screen was unlocked, or the app has started.</summary>
    public void Return()
    {
        if (!_away)
            return;
        var starts = _starts;
        (_away, _starts) = (false, false);
        var (now, today) = (_tracker.Clock, _tracker.Today);
        if (_first is not { } first || DateOnly.FromDateTime(first) != today)
            Remember("first-seen", _first = now);
        if (Open.Any(q => q.Date != today))
            Keep([.. Open.Where(q => q.Date == today)]);
        if (_left is not { } left)
            return;
        var (date, from) = (DateOnly.FromDateTime(left), (int)left.TimeOfDay.TotalMinutes);
        if (date != today)
        {
            if (AskClockOut && _tracker.Forgotten is { } forgotten && LastSeen(forgotten) is { } at)
                Asked?.Invoke(new(QuestionKind.ClockOut, forgotten, at));
            return; // the time is still needed, for the note on the page of today
        }
        Remember("left-at", _left = null);
        if (starts || !AskAway) // the app was closed, which says nothing about where someone was
            return;
        var question = new Question(_tracker.Status == Status.OnBreak ? QuestionKind.BreakOver : QuestionKind.Away, today, _tracker.Status == Status.OnBreak ? _tracker.RunningSince!.Value : from, _tracker.Now);
        if (_tracker.Now - from >= (question.Kind == QuestionKind.BreakOver ? ShortBreak : AtLeast) && Applies(question))
            Asked?.Invoke(question);
    }

    /// <summary>When the screen was locked for the last time on a day that was never clocked out.</summary>
    public int? LastSeen(DateOnly date) =>
        _left is { } left && DateOnly.FromDateTime(left) == date && (int)left.TimeOfDay.TotalMinutes is var at && at > _tracker[date].LastKnown ? at : null;

    /// <summary>Once a minute. Asks for a forgotten clock-in when someone has been here for a while.</summary>
    public void Tick()
    {
        if (_away || !AskClockIn || _askedToClockIn == _tracker.Today || _first is not { } first || DateOnly.FromDateTime(first) != _tracker.Today)
            return;
        var question = new Question(QuestionKind.ClockIn, _tracker.Today, (int)first.TimeOfDay.TotalMinutes);
        if (_tracker.Now - question.From < Settled || _tracker.OwnOn(_tracker.Today) == 0 || !Applies(question))
            return;
        Remember("asked-clock-in", _tracker.Clock);
        _askedToClockIn = _tracker.Today;
        Asked?.Invoke(question);
    }

    /// <summary>Whether a question still makes sense. It doesn't when the day was changed by hand in the meantime.</summary>
    public bool Applies(Question q) => q.Kind switch
    {
        QuestionKind.Away => q.Date == _tracker.Today && _tracker.Status is Status.Working or Status.OnBreak && ProjectDuring(q) is not null,
        QuestionKind.BreakOver => q.Date == _tracker.Today && _tracker.Status == Status.OnBreak && _tracker.RunningSince == q.From,
        QuestionKind.ClockIn => q.Date == _tracker.Today && _tracker.Status == Status.NotIn,
        _ => _tracker.Forgotten == q.Date,
    };

    /// <summary>The project that was running the whole time someone was away.</summary>
    public int? ProjectDuring(Question q) =>
        _tracker[q.Date].Segments(_tracker.NowOn(q.Date)).Where(s => s.Project != Project.Break && s.From <= q.From && s.To >= q.To).Select(s => (int?)s.Project).FirstOrDefault();

    /// <summary>Around the usual time for a break that wasn't taken yet, it most likely was the break.</summary>
    public bool WasProbablyBreak(Question q)
    {
        const int Around = 90;
        var usual = _tracker.Preferences.UsualBreak;
        return q.Minutes is >= 15 and <= 120 && _tracker.Breaks(q.Date) < _tracker.Goals.Break && q.From <= usual + Around && q.To >= usual - Around;
    }

    // Questions that were put off

    /// <summary>Times away of today that nobody has answered yet.</summary>
    public IReadOnlyList<Question> Open { get; private set; }

    /// <summary>Stays on the page of today until it is answered.</summary>
    public void PutOff(Question q)
    {
        if (q.Kind == QuestionKind.Away && !Open.Contains(q))
            Keep([.. Open, q]);
    }

    public void Answered(Question q)
    {
        if (Open.Contains(q))
            Keep([.. Open.Where(o => o != q)]);
    }

    private void Keep(IReadOnlyList<Question> open)
    {
        Open = open;
        Set("away-open", string.Join(' ', open.Select(q => string.Create(CultureInfo.InvariantCulture, $"{q.Date:yyyy-MM-dd}/{q.From}/{q.To}"))));
    }

    private DateTime? Time(string key) => DateTime.TryParseExact(_store.Setting(key), "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
    private void Remember(string key, DateTime? time) => _store.SaveSetting(key, time?.ToString("s", CultureInfo.InvariantCulture) ?? "");
}
