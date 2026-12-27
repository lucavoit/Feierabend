namespace Feierabend.Core;

/// <summary>A stretch of project time or a break. <see cref="To"/> is null while it is running.</summary>
public readonly record struct Block(int Project, int From, int? To)
{
    public bool IsBreak => Project == Core.Project.Break;
    public bool Running => To is null;
}

/// <summary>A part of a day as it is shown. General time is filled in, so segments have no gaps.</summary>
public readonly record struct Segment(int Project, int From, int To, bool Running)
{
    public int Minutes => To - From;
}

/// <summary>
/// One working day. Coming, going and breaks decide how long it was; projects only divide that time up.
/// Time at work without a block is General, so it is never stored as a block.
/// </summary>
public sealed class Day(DateOnly date)
{
    public const int Length = 24 * 60;

    public DateOnly Date { get; } = date;
    public int? Came { get; set; }
    /// <summary>Null while at work.</summary>
    public int? Left { get; set; }
    public List<Block> Blocks { get; private set; } = [];

    public bool IsEmpty => Came is null;
    public bool IsOpen => Came is not null && Left is null;
    public Block? RunningBlock => Blocks.Where(b => b.Running).Select(b => (Block?)b).FirstOrDefault();

    public Day Clone() => new(Date) { Came = Came, Left = Left, Blocks = [.. Blocks] };

    /// <summary>The latest time this day knows about. Stands in for "now" when a past day was never clocked out.</summary>
    public int LastKnown => Blocks.SelectMany(b => new[] { b.From, b.To ?? 0 }).Append(Left ?? Came ?? 0).Max();

    public int Breaks(int now) => Came is null ? 0 : Blocks.Where(b => b.IsBreak).Sum(b => (b.To ?? now) - b.From);

    public int Worked(int now) => Came is { } came ? Math.Max(0, (Left ?? now) - came - Breaks(now)) : 0;

    /// <summary>The whole day from coming to going, with General time filled in.</summary>
    public IReadOnlyList<Segment> Segments(int now)
    {
        if (Came is not { } at)
            return [];
        var end = Left ?? now;
        var result = new List<Segment>();
        foreach (var b in Blocks)
        {
            if (b.From > at)
                result.Add(new(Project.General, at, b.From, false));
            var to = b.To ?? now;
            if (to > b.From)
                result.Add(new(b.Project, b.From, to, b.Running));
            at = Math.Max(at, to);
        }
        if (end > at)
            result.Add(new(Project.General, at, end, IsOpen && RunningBlock is null));
        return result;
    }

    /// <summary>Minutes per project, breaks left out. They always add up to <see cref="Worked"/>.</summary>
    public IReadOnlyDictionary<int, int> PerProject(int now) =>
        Segments(now).Where(s => s.Project != Project.Break).GroupBy(s => s.Project).ToDictionary(g => g.Key, g => g.Sum(s => s.Minutes));

    /// <summary>
    /// Puts a project, General time or a break into the day and replaces what was there.
    /// Work outside the present hours extends the day; the gap in between becomes a break.
    /// Returns false for a break outside the hours at work.
    /// </summary>
    public bool Put(int project, int from, int to)
    {
        if (to <= from)
            return false;
        if (Came is not { } came)
        {
            if (project == Project.Break)
                return false;
            (Came, Left) = (from, to);
        }
        else
        {
            if (project == Project.Break && (from < came || to > (Left ?? Length)))
                return false;
            Cut(from, to);
            if (Left is { } left)
            {
                if (from > left)
                    Blocks.Add(new(Project.Break, left, from));
                Left = Math.Max(left, to);
            }
            if (to < came)
                Blocks.Add(new(Project.Break, to, came));
            Came = Math.Min(came, from);
        }
        if (project != Project.General)
            Blocks.Add(new(project, from, to));
        Tidy();
        return true;
    }

    /// <summary>Takes time out. At the start or end of the day this shortens it; in between, the time becomes General.</summary>
    public void Remove(int from, int to)
    {
        if (Came is not { } came)
            return;
        Cut(from, to);
        if (from <= came && Left is { } l && to >= l)
        {
            Clear();
            return;
        }
        if (from <= came)
            Came = Math.Max(came, to);
        else if (Left is { } left && to >= left)
            Left = from;
        Tidy();
    }

    public void Clear()
    {
        (Came, Left) = (null, null);
        Blocks.Clear();
    }

    /// <summary>Sorts blocks, joins neighbours of the same project and drops breaks at the edges of the day.</summary>
    public void Tidy()
    {
        var tidy = new List<Block>();
        foreach (var b in Blocks.Where(b => b.To is null || b.To > b.From).OrderBy(b => b.From))
        {
            if (tidy.Count > 0 && tidy[^1] is var last && last.Project == b.Project && last.To == b.From)
                tidy[^1] = last with { To = b.To };
            else
                tidy.Add(b);
        }
        while (tidy.Count > 0 && tidy[0] is { IsBreak: true, To: { } to } first && first.From <= Came)
        {
            Came = to;
            tidy.RemoveAt(0);
        }
        while (tidy.Count > 0 && tidy[^1] is { IsBreak: true } last && Left is { } left && last.To >= left)
        {
            Left = last.From;
            tidy.RemoveAt(tidy.Count - 1);
        }
        Blocks = tidy;
        if (Left <= Came)
            Clear();
    }

    private void Cut(int from, int to)
    {
        var kept = new List<Block>();
        foreach (var b in Blocks)
        {
            var end = b.To ?? int.MaxValue;
            if (end <= from || b.From >= to)
            {
                kept.Add(b);
                continue;
            }
            if (b.From < from)
                kept.Add(b with { To = from });
            if (end > to)
                kept.Add(b with { From = to });
        }
        Blocks = kept;
    }
}
