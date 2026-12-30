using System.Globalization;
using static Feierabend.Core.Texts;

namespace Feierabend.Core;

/// <summary>How much the timer in the taskbar shows, from the smallest to the largest.</summary>
public enum TaskbarLayout { Small, Time, Full, Balance }

/// <summary>How much the mini timer shows: what is running, the projects too, the balance and vacation too.</summary>
public enum MiniLayout { Small, Medium, Large }

public enum Status { NotIn, Working, OnBreak, Done }

/// <summary>What the app does with time: the running day, changes to any day, projects and goals. Use it from one thread.</summary>
public sealed partial class Tracker
{
    private readonly Store _store;
    private readonly TimeProvider _time;
    private readonly Dictionary<DateOnly, Day> _days = [];
    private readonly Stack<Action> _undo = [];
    private (DateOnly Day, int Minute, DateTime At)? _started;
    private (DateOnly Day, int Minute, int Project)? _paused;
    private DateTime? _left;

    public Tracker(Store store, TimeProvider? time = null)
    {
        _store = store;
        _time = time ?? TimeProvider.System;
        Preferences = LoadPreferences();
        Texts.Use(Preferences.Language);
        (Projects, Groups) = (LoadProjects(), store.LoadGroups());
        Goals = LoadGoals();
        RemindOfBreak = store.Setting("remind") != "0";
        RemindOfExport = store.Setting("remind-export") != "0";
        HalfDays = (store.Setting("half-days-off") ?? "").Split(' ').Where(k => Enum.TryParse<AbsenceKind>(k, out _) && !char.IsDigit(k[0])).Select(Enum.Parse<AbsenceKind>).ToHashSet();
        CalendarView = store.Setting("calendar-view") is "Month" or "Year" ? store.Setting("calendar-view")! : "Week";
        HeliOn = store.Setting("heli") != "0";
        HeliMet = store.Setting("heli-met") == "1";
        TaskbarOn = store.Setting("taskbar-on") != "0";
        TaskbarLayout = Enum.TryParse<TaskbarLayout>(store.Setting("taskbar"), out var bar) ? bar : TaskbarLayout.Full;
        MiniOn = store.Setting("mini-on") != "0";
        MiniLayout = Enum.TryParse<MiniLayout>(store.Setting("mini"), out var mini) ? mini : MiniLayout.Large;
        _absences = store.LoadAbsences();
        Corrections = store.LoadCorrections();
        VacationPerYear = LoadVacation();
        VacationMonth = int.TryParse(store.Setting("vacation-month"), CultureInfo.InvariantCulture, out var month) ? month : 1;
        _start = LoadStart();
    }

    /// <summary>After every change. The text says what happened when it can be undone.</summary>
    public event Action<string?>? Changed;

    public IReadOnlyList<Project> Projects { get; private set; }
    public IReadOnlyList<ProjectGroup> Groups { get; private set; }
    public IEnumerable<Project> ActiveProjects => Projects.Where(p => !p.Archived);
    public Goals Goals { get; private set; }
    public bool RemindOfBreak { get; private set; }
    /// <summary>Opens the export page after clocking out on an export day.</summary>
    public bool RemindOfExport { get; private set; }
    /// <summary>The kinds of days off that can be half a day. Half days that are set already stay.</summary>
    public IReadOnlySet<AbsenceKind> HalfDays { get; private set; }
    /// <summary>Heli lives on the meadow of the day.</summary>
    public bool HeliOn { get; private set; }
    /// <summary>Helpmut said hello at the first start.</summary>
    public bool HeliMet { get; private set; }
    public bool TaskbarOn { get; private set; }
    public TaskbarLayout TaskbarLayout { get; private set; }
    public bool MiniOn { get; private set; }
    public MiniLayout MiniLayout { get; private set; }

    public TimeZoneInfo Zone => _time.LocalTimeZone;
    public DateTime Clock => _time.GetLocalNow().DateTime;
    public DateOnly Today => DateOnly.FromDateTime(Clock);
    public int Now => (int)Clock.TimeOfDay.TotalMinutes;

    public Project Find(int id) => Projects.FirstOrDefault(p => p.Id == id) ?? Projects[0];

    /// <summary>A day as saved. Change it only through the methods here.</summary>
    public Day this[DateOnly date] => _days.TryGetValue(date, out var day) ? day : _days[date] = _store.LoadDay(date);

    /// <summary>"Now" for calculations on that day.</summary>
    public int NowOn(DateOnly date) => date == Today ? Now : this[date].LastKnown;

    public int Worked(DateOnly date) => this[date].Worked(NowOn(date));
    public int Breaks(DateOnly date) => this[date].Breaks(NowOn(date));
    public bool LacksBreak(DateOnly date) => Goals.MissingBreak(Worked(date), Breaks(date)) > 0;

    // The running day

    public Status Status => this[Today] switch
    {
        { IsEmpty: true } => Status.NotIn,
        { IsOpen: false } => Status.Done,
        { RunningBlock.IsBreak: true } => Status.OnBreak,
        _ => Status.Working,
    };

    /// <summary>The project being worked on, General included. Null when not working.</summary>
    public int? Running => Status == Status.Working ? this[Today].RunningBlock?.Project ?? Project.General : null;

    /// <summary>When the running project or break began.</summary>
    public int? RunningSince
    {
        get
        {
            var day = this[Today];
            if (!day.IsOpen)
                return null;
            return day.RunningBlock?.From ?? Math.Max(day.Came!.Value, day.Blocks.Select(b => b.To ?? 0).DefaultIfEmpty().Max());
        }
    }

    /// <summary>Time on the running project or break, to the second when it was started in this session.</summary>
    public TimeSpan Elapsed
    {
        get
        {
            if (RunningSince is not { } since)
                return TimeSpan.Zero;
            var start = _started is { } s && s.Day == Today && s.Minute == since ? s.At : Today.ToDateTime(TimeOnly.MinValue).AddMinutes(since);
            var elapsed = Clock - start;
            return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
        }
    }

    /// <summary>When today's own goal is reached, with the break that is still missing.</summary>
    public int Feierabend => ReachedAt(OwnOn(Today));
    public int ContractReached => ReachedAt(ContractOn(Today));
    private int ReachedAt(int goal) => Goals.ReachedAt(goal, Worked(Today), Breaks(Today), Now);

    /// <summary>What the other Otterwerk apps may know: whether you are at work right now.</summary>
    public OtterKit.App.Clock Signal(DateTimeOffset at) => new(at, Today, Status is Status.Working or Status.OnBreak, Status == Status.OnBreak);

    public void ClockIn()
    {
        if (Status is Status.NotIn or Status.Done)
            Change(T("Clocked in", "Eingestempelt"), Today, BeAtWork);
    }

    /// <summary>For a clock-in that was forgotten.</summary>
    public void ClockInFrom(int minute)
    {
        if (Status == Status.NotIn && minute <= Now)
            Change(T("Clocked in", "Eingestempelt"), Today, day => day.Came = minute);
    }

    /// <summary>For a clock-out that was forgotten earlier today. What came after it is taken out.</summary>
    public void ClockOutAt(int minute)
    {
        if (Status is not (Status.Working or Status.OnBreak) || this[Today].Came >= minute || minute > Now)
            return;
        Change(T("Clocked out", "Ausgestempelt"), Today, day =>
        {
            End(day, Now);
            day.Remove(minute, Day.Length);
        });
    }

    /// <summary>When it would be time for Feierabend if more of today was a break, or if it had begun at another time.</summary>
    public int FeierabendWith(int moreBreak, int? came = null) => came is { } from
        ? Goals.ReachedAt(OwnOn(Today), Now - from, 0, Now)
        : Goals.ReachedAt(OwnOn(Today), Worked(Today) - moreBreak, Breaks(Today) + moreBreak, Now);

    public void ClockOut()
    {
        if (Status is not (Status.Working or Status.OnBreak))
            return;
        _left = Clock;
        Change(T("Clocked out", "Ausgestempelt"), Today, day => End(day, Now));
    }

    /// <summary>How long a key on the deck celebrates.</summary>
    public static readonly TimeSpan Celebration = TimeSpan.FromSeconds(8);

    /// <summary>Clocked out a few seconds ago with the goal reached.</summary>
    /// <summary>What the calendar page showed last: Week, Month or Year.</summary>
    public string CalendarView { get; private set; }

    public void ShowsCalendar(string view)
    {
        if (view == CalendarView)
            return;
        CalendarView = view;
        _store.SaveSetting("calendar-view", view);
    }

    public bool Celebrating => Preferences.Liveliness != Liveliness.Off && Status == Status.Done && Worked(Today) >= OwnOn(Today)
        && _left is { } left && Clock - left is var since && since >= TimeSpan.Zero && since < Celebration;

    public void StartBreak()
    {
        if (Running is not { } project)
            return;
        _paused = (Today, Now, project);
        Change(T("Break started", "Pause begonnen"), Today, day => Switch(day, Project.Break));
    }

    /// <summary>Goes back to what was running before the break.</summary>
    public void EndBreak()
    {
        if (Status == Status.OnBreak)
            Change(T("Break ended", "Pause beendet"), Today, day => Switch(day, BeforeBreak(day)));
    }

    /// <summary>Works on a project from now on. Clocks in or ends the break when needed.</summary>
    public void Start(int project)
    {
        if (Running == project)
            return;
        Change(T($"{Find(project).Name} started", $"{Find(project).Name} gestartet"), Today, day =>
        {
            BeAtWork(day);
            Switch(day, project);
        });
    }

    private void BeAtWork(Day day)
    {
        if (day.Came is null)
            day.Came = Now;
        else if (day.Left is { } left)
        {
            if (left < Now)
                day.Blocks.Add(new(Project.Break, left, Now));
            day.Left = null;
        }
        Began();
    }

    private void Switch(Day day, int project)
    {
        Close(day, Now);
        if (project != Project.General)
            day.Blocks.Add(new(project, Now, null));
        Began();
    }

    private void Began() => _started = (Today, Now, Clock);

    /// <summary>After a restart this is the block that ended when the break began.</summary>
    private int BeforeBreak(Day day)
    {
        var since = day.RunningBlock?.From;
        return _paused is { } p && p.Day == day.Date && p.Minute == since ? p.Project
            : day.Blocks.Where(b => b.To == since).Select(b => b.Project).FirstOrDefault(Project.General);
    }

    private static void Close(Day day, int at)
    {
        for (var i = 0; i < day.Blocks.Count; i++)
            if (day.Blocks[i].Running)
                day.Blocks[i] = day.Blocks[i] with { To = at };
    }

    private static void End(Day day, int at)
    {
        Close(day, at);
        day.Left = at;
    }

    /// <summary>Today as it will be when the goal is reached, with the break that is still missing from now on.</summary>
    internal Day ExpectedToday()
    {
        var day = this[Today].Clone();
        var (now, end) = (Now, Math.Min(Day.Length, Math.Max(Now, Feierabend)));
        var missing = Goals.MissingBreak(Math.Max(Worked(Today), OwnOn(Today)), Breaks(Today));
        End(day, day.RunningBlock is { IsBreak: true } ? now : end);
        day.Left = end;
        if (missing > 0 && now + missing < end)
            day.Put(Project.Break, now, now + missing);
        day.Tidy();
        return day;
    }

    // A day that was never clocked out

    public DateOnly? Forgotten => _store.OpenDayBefore(Today);

    public bool ClockOutLater(DateOnly date, int left)
    {
        if (left <= this[date].LastKnown)
            return false;
        Change(T("Clock-out added", "Ausstempeln nachgetragen"), date, day => End(day, left));
        return true;
    }

    // Changes by hand. They return what is wrong, or null.

    public string? Draw(DateOnly date, int project, int from, int to) =>
        Check(date, from, to) ?? Try(T("Time added", "Zeit eingetragen"), [date], () => _days[date].Put(project, from, to));

    public string? Move(DateOnly date, Segment s, DateOnly target, int from) =>
        Check(target, from, from + s.Minutes) ?? Try(T("Time moved", "Zeit verschoben"), [date, target], () =>
        {
            _days[date].Remove(s.From, s.To);
            return _days[target].Put(s.Project, from, from + s.Minutes);
        });

    public string? Resize(DateOnly date, Segment s, int from, int to) =>
        Check(date, from, to) ?? Try(T("Time changed", "Zeit geändert"), [date], () =>
        {
            var day = _days[date];
            if (s.Running)
                return SetStart(day, s, from);
            if (from > s.From)
                day.Remove(s.From, from);
            if (to < s.To)
                day.Remove(to, s.To);
            return (from >= s.From || day.Put(s.Project, from, s.From)) && (to <= s.To || day.Put(s.Project, s.To, to));
        });

    /// <summary>Gives a stretch of time to another project, to General or to a break.</summary>
    public string? Assign(DateOnly date, Segment s, int project) => Try(T($"{(project == Project.Break ? "Break" : Find(project).Name)} set", $"{(project == Project.Break ? "Pause" : Find(project).Name)} gesetzt"), [date], () =>
    {
        var day = _days[date];
        if (!s.Running)
            return day.Put(project, s.From, s.To);
        day.Blocks.RemoveAll(b => b.Running);
        if (project != Project.General)
            day.Blocks.Add(new(project, s.From, null));
        day.Tidy();
        return true;
    });

    public void Delete(DateOnly date, Segment s) => Change(T("Time deleted", "Zeit gelöscht"), date, day => day.Remove(s.From, s.To));

    /// <summary>General time in the middle of a day can't be deleted, only given to a project or a break.</summary>
    public bool CanDelete(DateOnly date, Segment s) =>
        !s.Running && (s.Project != Project.General || s.From == this[date].Came || s.To == this[date].Left);

    /// <summary>Adds the missing minutes at the usual time for a break.</summary>
    public void AddMissingBreak(DateOnly date)
    {
        var day = this[date];
        var missing = Goals.MissingBreak(Worked(date), Breaks(date));
        if (missing == 0 || day.Came is not { } came)
            return;
        var end = day.Left ?? NowOn(date);
        var from = Preferences.BreakStart(came, end, missing);
        Change(T("Break added", "Pause eingetragen"), date, d => d.Put(Project.Break, from, from + missing));
    }

    /// <summary>A running stretch keeps running; only its start moves.</summary>
    private static bool SetStart(Day day, Segment s, int from)
    {
        day.Blocks.RemoveAll(b => b.Running);
        if (from > s.From)
        {
            if (s.From == day.Came)
                day.Came = from;
        }
        else if (!day.Put(Project.General, from, s.From)) // clears the way
            return false;
        if (s.Project != Project.General)
            day.Blocks.Add(new(s.Project, from, null));
        day.Tidy();
        return true;
    }

    private string? Check(DateOnly date, int from, int to)
    {
        if (to <= from || from < 0 || to > Day.Length)
            return T("The end has to be after the start.", "Das Ende muss nach dem Beginn sein.");
        return IsScenario ? null : date > Today || (date == Today && to > Now) ? T("That is still in the future.", "Das liegt noch in der Zukunft.") : null;
    }

    private string? Try(string label, DateOnly[] dates, Func<bool> change)
    {
        var before = dates.Distinct().Select(d => this[d].Clone()).ToArray();
        if (!change())
        {
            foreach (var day in before)
                _days[day.Date] = day;
            return T("A break has to be inside your time at work.", "Eine Pause muss innerhalb deiner Arbeitszeit liegen.");
        }
        if (IsScenario)
            foreach (var day in before)
                TakeBreak(_days[day.Date]);
        Keep(label, before);
        return null;
    }

    private void Change(string label, DateOnly date, Action<Day> change)
    {
        var before = this[date].Clone();
        change(_days[date]);
        _days[date].Tidy();
        Keep(label, [before]);
    }

    private void Keep(string label, Day[] before)
    {
        _store.SaveDays(before.Select(d => _days[d.Date]));
        _undo.Push(() =>
        {
            foreach (var day in before)
                _days[day.Date] = day;
            _store.SaveDays(before);
        });
        Raise(label);
    }

    public bool CanUndo => _undo.Count > 0;

    /// <summary>Takes back the last change to a day, a day off or the balance, or brings back a group.</summary>
    public void Undo()
    {
        if (!_undo.TryPop(out var undo))
            return;
        undo();
        Raise(null);
    }

    /// <summary>Fills empty days, for example from an import, as one change. Days that already have times are left alone.</summary>
    public int AddDays(string label, IReadOnlyCollection<Day> days)
    {
        var fresh = days.Where(d => !d.IsEmpty && d.Date < Today && this[d.Date].IsEmpty).ToList();
        if (fresh.Count == 0)
            return 0;
        var before = fresh.Select(d => this[d.Date].Clone()).ToArray();
        foreach (var day in fresh)
            _days[day.Date] = day.Clone();
        Keep(label, before);
        return fresh.Count;
    }

    internal void Announce() => Raise(null);

    private void Raise(string? label)
    {
        _untilYesterday = null;
        Changed?.Invoke(label);
    }

    // Projects and settings

    public int AddProject(string name, string color, string? costCentre, string icon = "", int? group = null)
    {
        var id = _store.AddProject(name, color);
        // The cost centre counts for days tracked before the project was entered, too.
        _store.SaveProject(new(id, name, color, false, string.IsNullOrWhiteSpace(costCentre) ? [] : [new(new(2000, 1, 1), costCentre.Trim())], icon, group));
        ProjectsChanged();
        return id;
    }

    public void SaveProject(Project project)
    {
        _store.SaveProject(project);
        ProjectsChanged();
    }

    /// <summary>The id of the group with this name, which is added when there is none.</summary>
    public int AddGroup(string name)
    {
        if (GroupNamed(name) is { } known)
            return known.Id;
        var id = _store.AddGroup(name.Trim());
        ProjectsChanged();
        return id;
    }

    /// <summary>False when another group has this name.</summary>
    public bool RenameGroup(int id, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || IsTaken(id, name))
            return false;
        _store.RenameGroup(id, name.Trim());
        ProjectsChanged();
        return true;
    }

    /// <summary>True when another group has this name.</summary>
    public bool IsTaken(int id, string name) => GroupNamed(name) is { } known && known.Id != id;

    /// <summary>Its projects stay. Undo brings the group back with them.</summary>
    public void RemoveGroup(int id)
    {
        if (Groups.FirstOrDefault(g => g.Id == id) is not { } group)
            return;
        var members = Projects.Where(p => p.Group == id).Select(p => p.Id).ToList();
        _store.RemoveGroup(id);
        _undo.Push(() =>
        {
            // A group that got the name in the meantime takes them in.
            var back = GroupNamed(group.Name)?.Id ?? _store.AddGroup(group.Name);
            foreach (var p in Projects.Where(p => p.Group is null && members.Contains(p.Id)))
                _store.SaveProject(p with { Group = back });
            (Projects, Groups) = (LoadProjects(), _store.LoadGroups());
        });
        (Projects, Groups) = (LoadProjects(), _store.LoadGroups());
        Raise(T("Group removed", "Gruppe entfernt"));
    }

    private ProjectGroup? GroupNamed(string name) => Groups.FirstOrDefault(g => string.Equals(g.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>First the projects without a group, then every group that has some, or all groups when <paramref name="empty"/> is set.</summary>
    public IEnumerable<(ProjectGroup? Group, IReadOnlyList<Project> Projects)> Grouped(IEnumerable<Project> projects, bool empty = false)
    {
        var all = projects.ToLookup(p => p.Group);
        return Groups.Select(g => ((ProjectGroup?)g, (IReadOnlyList<Project>)[.. all[g.Id]])).Prepend((null, [.. all[null]])).Where(g => empty || g.Item2.Count > 0);
    }

    /// <summary>The projects to switch to without searching: the ones used last, filled up with others.</summary>
    public IReadOnlyList<Project> LastUsed(int count)
    {
        var used = this[Today].Segments(Now).Reverse()
            .Concat(_store.LoadDays(Today.AddDays(-30), Today.AddDays(-1)).OrderByDescending(d => d.Date).SelectMany(d => d.Segments(d.LastKnown).Reverse())).Select(s => s.Project);
        return [.. used.Concat(Projects.Select(p => p.Id)).Distinct().Where(id => id != Project.Break && id != Running).Select(Find).Where(p => !p.Archived).Take(count)];
    }

    /// <summary>Keeps a small PNG and gives the icon that stands for it. It only stays when a project gets it next.</summary>
    public string AddPicture(byte[] png)
    {
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png))[..16];
        _store.SavePicture(key, png);
        return Project.PicturePrefix + key;
    }

    public byte[]? Picture(string icon) => icon.StartsWith(Project.PicturePrefix, StringComparison.Ordinal) ? _store.Picture(icon[Project.PicturePrefix.Length..]) : null;

    /// <summary>General is the only project the app names itself, so its name follows the language.</summary>
    private IReadOnlyList<Project> LoadProjects() => [.. _store.LoadProjects().Select(p => p.Id == Project.General ? p with { Name = T("General", "Allgemein") } : p)];

    private void ProjectsChanged()
    {
        (Projects, Groups) = (LoadProjects(), _store.LoadGroups());
        Raise(null);
    }

    public void SetGoals(Goals goals)
    {
        _store.SaveSetting("contract", string.Join(' ', goals.Contract));
        _store.SaveSetting("contract-before", string.Join(' ', goals.Before.Select(b => string.Create(CultureInfo.InvariantCulture, $"{b.Until:yyyy-MM-dd}={string.Join(',', b.Week)}"))));
        _store.SaveSetting("own", string.Join(' ', goals.Own.Select(m => m ?? -1)));
        _store.SaveSetting("holidays", string.Join(' ', goals.Free.Order(StringComparer.Ordinal)));
        _store.SaveSetting("holidays-half", string.Join(' ', goals.Half.Order(StringComparer.Ordinal)));
        _store.SaveSetting("state", goals.State ?? "");
        _store.SaveSetting("break", string.Create(CultureInfo.InvariantCulture, $"{goals.BreakAfter} {goals.Break}"));
        Goals = goals;
        Raise(null);
    }

    public void SetHalfDays(AbsenceKind kind, bool on)
    {
        HalfDays = (on ? HalfDays.Append(kind) : HalfDays.Where(k => k != kind)).ToHashSet();
        _store.SaveSetting("half-days-off", string.Join(' ', HalfDays.Order()));
        Raise(null);
    }

    public void SetHeli(bool on)
    {
        HeliOn = on;
        _store.SaveSetting("heli", on ? "1" : "0");
        Raise(null);
    }

    public void MeetHeli()
    {
        if (HeliMet)
            return;
        HeliMet = true;
        _store.SaveSetting("heli-met", "1");
        Raise(null);
    }

    public void SetRemindOfBreak(bool on)
    {
        _store.SaveSetting("remind", on ? "1" : "0");
        RemindOfBreak = on;
        Raise(null);
    }

    public void SetRemindOfExport(bool on)
    {
        _store.SaveSetting("remind-export", on ? "1" : "0");
        RemindOfExport = on;
        Raise(null);
    }

    public void SetTaskbar(bool on, TaskbarLayout layout)
    {
        _store.SaveSetting("taskbar-on", on ? "1" : "0");
        _store.SaveSetting("taskbar", layout.ToString());
        (TaskbarOn, TaskbarLayout) = (on, layout);
        Raise(null);
    }

    public void SetMini(bool on, MiniLayout layout)
    {
        _store.SaveSetting("mini-on", on ? "1" : "0");
        _store.SaveSetting("mini", layout.ToString());
        (MiniOn, MiniLayout) = (on, layout);
        Raise(null);
    }

    private Goals LoadGoals()
    {
        var own = (_store.Setting("own") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(m => int.Parse(m, CultureInfo.InvariantCulture)).Select(m => m < 0 ? (int?)null : m);
        var pause = _store.Setting("break")?.Split(' ').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
        return new(_store.Setting("contract") is { } contract ? Week(contract) : Goals.Default.Contract, [.. own])
        {
            Before = [.. (_store.Setting("contract-before") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(b => b.Split('='))
                .Select(b => new EarlierContract(DateOnly.ParseExact(b[0], "yyyy-MM-dd", CultureInfo.InvariantCulture), Week(b[1])))],
            Free = _store.Setting("holidays") is { } free ? free.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet() : Holidays.ByLaw,
            Half = (_store.Setting("holidays-half") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(),
            State = _store.Setting("state") is { Length: > 0 } state ? state : null,
            BreakAfter = pause?[0] ?? Goals.Default.BreakAfter,
            Break = pause?[1] ?? Goals.Default.Break,
        };

        // The first version saved one number, the same from Monday to Friday.
        static IReadOnlyList<int> Week(string text) => text.Split(' ', ',').Select(m => int.Parse(m, CultureInfo.InvariantCulture)).ToArray() is { Length: 7 } week ? week : Goals.Week(int.Parse(text, CultureInfo.InvariantCulture));
    }
}
