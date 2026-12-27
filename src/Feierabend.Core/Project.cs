namespace Feierabend.Core;

/// <summary>A cost centre applies from a date on, so older days keep the one they had.</summary>
public sealed record CostCentre(DateOnly From, string Code);

public sealed record Project(int Id, string Name, string Color, bool Archived, IReadOnlyList<CostCentre> CostCentres)
{
    /// <summary>Time at work without a project.</summary>
    public const int General = 0;
    /// <summary>Not a real project: marks a block as a break.</summary>
    public const int Break = -1;

    public string? CostCentreOn(DateOnly date) => CostCentres.Where(c => c.From <= date).MaxBy(c => c.From)?.Code;
}
