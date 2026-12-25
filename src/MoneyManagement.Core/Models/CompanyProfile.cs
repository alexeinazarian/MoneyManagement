namespace MoneyManagement.Core.Models;

/// <summary>
/// Persisted knowledge about a recognised company, its aliases, optional license plate (kenteken)
/// prefixes, assigned category, and any unresolved conflicting candidate categories.
/// </summary>
public sealed class CompanyProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Canonical human-readable name (e.g. "Albert Heijn").
    /// </summary>
    public string CanonicalName { get; set; } = string.Empty;

    /// <summary>
    /// Normalised form used for matching (e.g. "albert heijn").
    /// </summary>
    public string NormalizedName { get; set; } = string.Empty;

    /// <summary>
    /// Assigned QIF category full name (e.g. "food:supermarket" or "?").
    /// </summary>
    public string AssignedCategory { get; set; } = CategoryDefinition.UnknownCategoryName;

    /// <summary>
    /// Exact original company names confirmed to belong to this company.
    /// </summary>
    public List<string> Aliases { get; set; } = [];

    /// <summary>
    /// Optional 8-character Dutch license plate (kenteken) prefixes matched in descriptions/names
    /// (preserved from the original C code, e.g. "26-SVH-3" -> "passat:tax").
    /// </summary>
    public List<string> KentekenPrefixes { get; set; } = [];

    /// <summary>
    /// Candidate categories when conflicting historical mappings exist (for example OpGroen mapping
    /// to house:AON, passat:AON, and peugeot:AON in the original C code). Empty when unambiguous.
    /// </summary>
    public List<string> ConflictCandidates { get; set; } = [];

    /// <summary>
    /// Optional note describing how this profile was imported or created.
    /// </summary>
    public string? Notes { get; set; }

    public bool HasConflict => ConflictCandidates.Count > 1;
}
