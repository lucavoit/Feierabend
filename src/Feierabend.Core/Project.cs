namespace Feierabend.Core;

/// <summary>A cost centre applies from a date on, so older days keep the one they had.</summary>
public sealed record CostCentre(DateOnly From, string Code);

/// <summary>Holds projects that belong together, for example everything for one customer.</summary>
public sealed record ProjectGroup(int Id, string Name);

/// <param name="Icon">"" for none, the name of a <see cref="OtterKit.KitIcon"/>, or <see cref="PicturePrefix"/> and the key of a picture of your own.</param>
/// <param name="Group">The id of its <see cref="ProjectGroup"/>, or null.</param>
public sealed record Project(int Id, string Name, string Color, bool Archived, IReadOnlyList<CostCentre> CostCentres, string Icon = "", int? Group = null)
{
    /// <summary>Time at work without a project.</summary>
    public const int General = 0;
    /// <summary>Not a real project: marks a block as a break.</summary>
    public const int Break = -1;
    public const string PicturePrefix = "picture:";

    public string? CostCentreOn(DateOnly date) => CostCentres.Where(c => c.From <= date).MaxBy(c => c.From)?.Code;
}
