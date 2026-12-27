namespace Feierabend.Core;

/// <summary>A project as it is typed in at the first start. An id is there when the project already exists.</summary>
public sealed class SetupProject(int? id, string name, string costCentre)
{
    public int? Id { get; } = id;
    public string Name { get; set; } = name;
    public string CostCentre { get; set; } = costCentre;
}

/// <summary>
/// The answers of the first start. Nothing changes until <see cref="Apply"/>. It can be repeated later: it begins with what is
/// set now, and only what was changed gets saved.
/// </summary>
public sealed class Setup
{
    private readonly Tracker _tracker;
    private readonly int _oldBalance;
    private readonly decimal _oldVacation;

    public Setup(Tracker tracker)
    {
        _tracker = tracker;
        Goals = tracker.Goals;
        // Times from Toggl don't count at the first start: the numbers of today already have them in.
        Balance = _oldBalance = tracker.NeedsSetup ? 0 : tracker.UntilYesterday;
        // Days that are planned in the calendar are still part of what is left.
        VacationLeft = _oldVacation = tracker.NeedsSetup ? tracker.VacationPerYear : tracker.Vacation.Available + tracker.VacationTakenFrom(tracker.Today);
        VacationPerYear = tracker.VacationPerYear;
        ReadProjects();
    }

    public Goals Goals { get; set; }
    /// <summary>Before today.</summary>
    public int Balance { get; set; }
    public decimal VacationLeft { get; set; }
    public decimal VacationPerYear { get; set; }
    public List<SetupProject> Projects { get; } = [];
    /// <summary>Time without a project.</summary>
    public SetupProject General { get; private set; } = null!;

    public IEnumerable<SetupProject> NamedProjects => Projects.Where(p => !string.IsNullOrWhiteSpace(p.Name));

    /// <summary>Minutes for each weekday from Monday on. When this is repeated later, days gone by keep their standard hours.</summary>
    public void SetHours(IReadOnlyList<int> standard, IReadOnlyList<int> own)
    {
        var old = _tracker.Goals;
        var next = standard.SequenceEqual(old.Contract) ? old : old.WithContract([.. standard], _tracker.StartingPoint.Date < _tracker.Today && !_tracker.NeedsSetup ? _tracker.Today : null);
        Goals = next with { Own = [.. standard.Zip(own, (s, o) => s == 0 || s == o ? (int?)null : o)], Free = Goals.Free, State = Goals.State };
    }

    /// <summary>The days worked, from Monday on.</summary>
    public IReadOnlyList<int> Weekdays => [.. Enumerable.Range(0, 7).Where(i => Goals.Contract[i] > 0)];

    /// <summary>Takes in projects that were added elsewhere in the meantime, by the import from Toggl. What was typed stays.</summary>
    public void ReadProjects()
    {
        var typed = Projects.Where(p => p.Id is null && !string.IsNullOrWhiteSpace(p.Name)).ToList();
        var known = Projects.Where(p => p.Id is not null).ToDictionary(p => p.Id!.Value);
        SetupProject Read(Project p) => known.GetValueOrDefault(p.Id) ?? new(p.Id, p.Name, p.CostCentreOn(_tracker.Today) ?? typed.Find(t => Same(t, p))?.CostCentre ?? "");
        General ??= Read(_tracker.Find(Project.General));
        var active = _tracker.ActiveProjects.Where(p => p.Id != Project.General).ToList();
        Projects.Clear();
        Projects.AddRange(active.Select(Read));
        Projects.AddRange(typed.Where(t => !active.Exists(p => Same(t, p))));

        static bool Same(SetupProject typed, Project p) => string.Equals(typed.Name.Trim(), p.Name, StringComparison.CurrentCultureIgnoreCase);
    }

    /// <summary>A colour for each new project, the ones that are used least first.</summary>
    public IReadOnlyDictionary<SetupProject, string> ColorsOf(IReadOnlyList<string> colors)
    {
        var used = _tracker.ActiveProjects.Select(p => p.Color).ToList();
        var result = new Dictionary<SetupProject, string>();
        foreach (var p in Projects.Where(p => p.Id is null))
            used.Add(result[p] = colors.MinBy(c => used.Count(u => u == c))!);
        return result;
    }

    public void Apply(IReadOnlyList<string> colors)
    {
        var fresh = ColorsOf(colors);
        var today = _tracker.Today;
        if (Goals != _tracker.Goals)
            _tracker.SetGoals(Goals);
        if (VacationPerYear != _tracker.VacationPerYear)
            _tracker.SetVacationPerYear(VacationPerYear);
        // Always at the first start, so that counting begins today and not with the first day from Toggl.
        if (_tracker.NeedsSetup || Balance != _oldBalance || VacationLeft != _oldVacation)
            _tracker.SetStart(new(today, Balance, VacationLeft));
        foreach (var p in NamedProjects.Append(General))
        {
            var (name, code) = (p.Name.Trim(), p.CostCentre.Trim());
            if (p.Id is not { } id)
                _tracker.AddProject(name, fresh[p], code);
            else if (_tracker.Find(id) is var old && (old.Name != name || (old.CostCentreOn(today) ?? "") != code))
                _tracker.SaveProject(old with { Name = name, CostCentres = CostCentres(old, code, today) });
        }
        _tracker.FinishSetup();
    }

    /// <summary>The first cost centre counts for days tracked before, too. Another one counts from today on.</summary>
    private static IReadOnlyList<CostCentre> CostCentres(Project p, string code, DateOnly today) =>
        code.Length == 0 ? []
        : p.CostCentreOn(today) == code ? p.CostCentres
        : p.CostCentres.Count == 0 ? [new(new(2000, 1, 1), code)]
        : [.. p.CostCentres.Where(c => c.From < today), new(today, code)];
}

public sealed partial class Tracker
{
    /// <summary>Asks for the first start when nothing was tracked or set yet. Someone who used the app before is not asked.</summary>
    public bool NeedsSetup => _store.Setting("setup") switch
    {
        "done" => false,
        "open" => true,
        _ => _store.FirstDay() is null && _start is null && Projects.Count == 1 && _store.Setting("contract") is null,
    };

    /// <summary>From now on it is asked for until it is finished, also when the import from Toggl has brought times by then.</summary>
    public void BeginSetup()
    {
        if (NeedsSetup)
            _store.SaveSetting("setup", "open");
    }

    internal void FinishSetup() => _store.SaveSetting("setup", "done");

    /// <summary>Vacation days from this day on that are already in the calendar.</summary>
    internal decimal VacationTakenFrom(DateOnly date) =>
        VacationTaken.Where(a => a.Key >= date && VacationYear(a.Key) <= VacationYear(Today)).Sum(a => a.Value.Days);
}
