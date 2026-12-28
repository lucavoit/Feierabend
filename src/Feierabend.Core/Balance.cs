using System.Globalization;
using static Feierabend.Core.Texts;

namespace Feierabend.Core;

public enum AbsenceKind { Vacation, Sick, TimeOff }

/// <summary>A day off, or half of one. Vacation and sick days need no work; time off is paid with overtime.</summary>
public readonly record struct Absence(AbsenceKind Kind, bool Half)
{
    public decimal Days => Half ? 0.5m : 1;
}

/// <summary>A change of the balance by hand, for example when overtime is paid out.</summary>
public sealed record Correction(int Id, DateOnly Date, int Minutes, string Note);

/// <summary>What the balance and the vacation days were on the day counting began.</summary>
public sealed record StartingPoint(DateOnly Date, int Balance, decimal Vacation);

/// <summary>Vacation days of one vacation year. Days that are left over move on to the next year.</summary>
public readonly record struct VacationDays(decimal Available, decimal Planned, decimal Used);

/// <summary>The change of vacation days and balance (in minutes) that some days off would bring.</summary>
public readonly record struct AbsencePreview(int Days, decimal Available, decimal Planned, decimal Used, int Balance);

/// <summary>The hour balance runs on forever: hours worked minus contract hours, from the starting point on.</summary>
public sealed partial class Tracker
{
    private readonly Dictionary<DateOnly, Absence> _absences;
    private (DateOnly Today, int Minutes)? _untilYesterday;

    public IReadOnlyDictionary<DateOnly, Absence> Absences => _absences;
    public IReadOnlyList<Correction> Corrections { get; private set; }
    public decimal VacationPerYear { get; private set; }
    /// <summary>The month in which the new vacation days are added.</summary>
    public int VacationMonth { get; private set; }

    /// <summary>Until it is set, counting begins with the first day that was tracked.</summary>
    public StartingPoint StartingPoint => _start ?? new(_store.FirstDay() ?? Today, 0, VacationPerYear);
    private StartingPoint? _start;

    /// <summary>What kind of day off today is while nobody has clocked in, or null. A half day off is a workday.</summary>
    public OtterKit.DayOff? Off => Status != Status.NotIn ? null
        : AbsenceOn(Today) is { Half: false } a ? a.Kind switch { AbsenceKind.Vacation => OtterKit.DayOff.Vacation, AbsenceKind.Sick => OtterKit.DayOff.Sick, _ => OtterKit.DayOff.Rest }
        : Goals.HolidayOn(Today) is not null && !Goals.IsHalfHoliday(Today) ? OtterKit.DayOff.Rest : null;

    public Absence? AbsenceOn(DateOnly date) => _absences.TryGetValue(date, out var a) ? a : null;

    /// <summary>Contract hours of the day. Time off for overtime doesn't lower them, so it uses up the balance.</summary>
    public int ContractOn(DateOnly date) => Share(date, false, Goals.ContractOn(date));

    /// <summary>The own goal of the day, less what is taken off.</summary>
    public int OwnOn(DateOnly date) => Share(date, true, Goals.OwnOn(date));

    private int Share(DateOnly date, bool timeOffCounts, int minutes) =>
        AbsenceOn(date) is not { } a || (a.Kind == AbsenceKind.TimeOff && !timeOffCounts) ? minutes : a.Half && !Goals.IsHalfHoliday(date) ? minutes / 2 : 0;

    /// <summary>How much of a vacation day an absence uses. On a half holiday only the other half is left to take.</summary>
    public decimal DaysOf(DateOnly date, Absence absence) => Goals.IsHalfHoliday(date) ? 0.5m : absence.Days;

    /// <summary>The balance at this moment. Today counts from the moment of clocking in.</summary>
    public int Balance => _start?.Date > Today ? _start.Balance : UntilYesterday + CorrectionsOn(Today) + (this[Today].IsEmpty ? 0 : Worked(Today) - ContractOn(Today));

    /// <summary>What the balance will be when today's own goal is reached.</summary>
    public int BalanceAtFeierabend => Balance + Math.Max(0, OwnOn(Today) - Worked(Today));

    public int UntilYesterday
    {
        get
        {
            if (_untilYesterday is { } known && known.Today == Today)
                return known.Minutes;
            var minutes = BalancePerDay(Today.AddDays(-1)).Select(d => (int?)d.Balance).LastOrDefault() ?? StartingPoint.Balance;
            _untilYesterday = (Today, minutes);
            return minutes;
        }
    }

    /// <summary>The balance at the end of each day since the starting point.</summary>
    public IReadOnlyList<(DateOnly Date, int Balance)> BalancePerDay(DateOnly to)
    {
        var start = StartingPoint;
        foreach (var day in _store.LoadDays(start.Date, to))
            _days.TryAdd(day.Date, day);
        var result = new List<(DateOnly, int)>();
        var balance = start.Balance;
        for (var date = start.Date; date <= to; date = date.AddDays(1))
        {
            // A day that isn't saved is empty, so there is no need to ask for it.
            balance += (_days.ContainsKey(date) ? Worked(date) : 0) - ContractOn(date) + CorrectionsOn(date);
            result.Add((date, balance));
        }
        return result;
    }

    private int CorrectionsOn(DateOnly date) => Corrections.Where(c => c.Date == date).Sum(c => c.Minutes);

    /// <summary>A workday that counts towards the balance but has neither times nor a day off.</summary>
    public bool IsMissing(DateOnly date) => date < Today && date >= StartingPoint.Date && this[date].IsEmpty && AbsenceOn(date) is null && ContractOn(date) > 0;

    /// <summary>A vacation year has the number of the calendar year it begins in.</summary>
    public int VacationYear(DateOnly date) => date.Month < VacationMonth ? date.Year - 1 : date.Year;

    /// <summary>Vacation days, without those that became a holiday or are no workday any more.</summary>
    public IEnumerable<KeyValuePair<DateOnly, Absence>> VacationTaken => _absences.Where(a => a.Value.Kind == AbsenceKind.Vacation && Goals.IsWorkday(a.Key));

    public VacationDays VacationIn(int year)
    {
        var start = StartingPoint;
        var taken = VacationTaken.Where(a => a.Key >= start.Date && VacationYear(a.Key) <= year).ToList();
        var thisYear = taken.Where(a => VacationYear(a.Key) == year).ToList();
        return new(
            start.Vacation + VacationPerYear * Math.Max(0, year - VacationYear(start.Date)) - taken.Sum(a => DaysOf(a.Key, a.Value)),
            thisYear.Where(a => a.Key > Today).Sum(a => DaysOf(a.Key, a.Value)),
            thisYear.Where(a => a.Key <= Today).Sum(a => DaysOf(a.Key, a.Value)));
    }

    public VacationDays Vacation => VacationIn(VacationYear(Today));

    /// <summary>What setting days off would change, before it is done: vacation days of one vacation year and the balance.</summary>
    public AbsencePreview Preview(IEnumerable<DateOnly> days, Absence? absence, int year)
    {
        var (available, planned, used, balance, count) = (0m, 0m, 0m, 0, 0);
        var start = StartingPoint.Date;
        foreach (var date in days.Distinct().Where(d => Goals.IsWorkday(d) && AbsenceOn(d) != absence))
        {
            count++;
            var (before, after) = (AbsenceOn(date), absence);
            var (was, will) = (before is { Kind: AbsenceKind.Vacation } b ? DaysOf(date, b) : 0m, after is { Kind: AbsenceKind.Vacation } a ? DaysOf(date, a) : 0m);
            if (date >= start && VacationYear(date) <= year)
                available -= will - was;
            if (date >= start && VacationYear(date) == year)
                (date > Today ? ref planned : ref used) += will - was;
            if (date >= start && (date < Today || (date == Today && !this[date].IsEmpty)))
                balance += Share(date, false, Goals.ContractOn(date)) - ContractAfter(date, after);
        }
        return new(count, available, planned, used, balance);

        int ContractAfter(DateOnly date, Absence? absence) =>
            absence is not { } x || x.Kind == AbsenceKind.TimeOff ? Goals.ContractOn(date) : x.Half && !Goals.IsHalfHoliday(date) ? Goals.ContractOn(date) / 2 : 0;
    }

    /// <summary>Weekends and holidays in between are skipped. Returns how many days were set.</summary>
    public int SetAbsence(DateOnly from, DateOnly to, Absence? absence)
    {
        var dates = new List<DateOnly>();
        for (var date = from; date <= to; date = date.AddDays(1))
            if (Goals.IsWorkday(date) && AbsenceOn(date) != absence)
                dates.Add(date);
        return SetAbsence(dates, absence);
    }

    /// <summary>Sets the same day off on several days that need not follow each other. Returns how many days were set.</summary>
    public int SetAbsence(IEnumerable<DateOnly> days, Absence? absence)
    {
        var dates = days.Distinct().Where(d => Goals.IsWorkday(d) && AbsenceOn(d) != absence).Order().ToList();
        if (dates.Count == 0)
            return 0;
        var before = dates.Select(d => (d, AbsenceOn(d))).ToList();
        // In a scenario the days to come are planned with the goal, so a day off takes that away and taking it back plans it again.
        var drawn = IsScenario ? dates.Where(d => d > Today).Select(d => this[d].Clone()).ToArray() : [];
        Save([.. dates.Select(d => (d, absence))]);
        if (drawn.Length > 0)
            Replan(drawn.Select(d => d.Date));
        _undo.Push(() =>
        {
            Save(before);
            if (drawn.Length > 0)
            {
                foreach (var day in drawn)
                    _days[day.Date] = day;
                _store.SaveDays(drawn);
            }
        });
        Raise(absence is null ? T("Day off removed", "Freier Tag entfernt") : dates.Count == 1 ? T("Day off added", "Freier Tag eingetragen") : T($"{dates.Count} days off added", $"{dates.Count} freie Tage eingetragen"));
        return dates.Count;

        void Save(IReadOnlyList<(DateOnly Date, Absence? Absence)> days)
        {
            _store.SaveAbsences(days);
            foreach (var (date, a) in days)
                if (a is { } off)
                    _absences[date] = off;
                else
                    _absences.Remove(date);
        }
    }

    public void AddCorrection(DateOnly date, int minutes, string note)
    {
        var id = _store.AddCorrection(new(0, date, minutes, note));
        _undo.Push(() => Delete(id));
        Corrections = _store.LoadCorrections();
        Raise(T("Balance corrected", "Saldo korrigiert"));
    }

    public void RemoveCorrection(Correction correction)
    {
        Delete(correction.Id);
        _undo.Push(() =>
        {
            _store.AddCorrection(correction);
            Corrections = _store.LoadCorrections();
        });
        Raise(T("Correction removed", "Korrektur entfernt"));
    }

    private void Delete(int correction)
    {
        _store.RemoveCorrection(correction);
        Corrections = _store.LoadCorrections();
    }

    public void SetStart(StartingPoint start)
    {
        _start = start;
        _store.SaveSetting("start", string.Create(CultureInfo.InvariantCulture, $"{start.Date:yyyy-MM-dd} {start.Balance} {start.Vacation}"));
        Raise(null);
    }

    public void SetVacationMonth(int month)
    {
        VacationMonth = month;
        _store.SaveSetting("vacation-month", month.ToString(CultureInfo.InvariantCulture));
        Raise(null);
    }

    public void SetVacationPerYear(decimal days)
    {
        VacationPerYear = days;
        _store.SaveSetting("vacation", days.ToString(CultureInfo.InvariantCulture));
        Raise(null);
    }

    private StartingPoint? LoadStart() => _store.Setting("start")?.Split(' ') is [var date, var balance, var vacation]
        ? new(DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture), int.Parse(balance, CultureInfo.InvariantCulture), decimal.Parse(vacation, CultureInfo.InvariantCulture)) : null;

    private decimal LoadVacation() => decimal.TryParse(_store.Setting("vacation"), CultureInfo.InvariantCulture, out var days) ? days : 25;
}
