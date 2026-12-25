namespace MoneyManagement.Core.Models;

/// <summary>
/// Describes how a company's proposed category was determined.
/// </summary>
public enum MatchKind
{
    Unmatched,
    ExactMatch,
    AliasMatch,
    KentekenMatch,
    NormalizedMatch,
    FuzzyMatch,
    Conflict,
    InternetSearch,
    ManualAssignment
}

public sealed class MatchResult
{
    public MatchKind Kind { get; init; } = MatchKind.Unmatched;

    /// <summary>
    /// The matched company profile, if any.
    /// </summary>
    public CompanyProfile? MatchedProfile { get; init; }

    /// <summary>
    /// Proposed QIF category full name (defaults to "?" when unmatched or conflicted).
    /// </summary>
    public string ProposedCategory { get; init; } = CategoryDefinition.UnknownCategoryName;

    /// <summary>
    /// Confidence score between 0.0 and 1.0.
    /// </summary>
    public double Confidence { get; init; }

    /// <summary>
    /// Human-readable explanation shown in the UI.
    /// </summary>
    public string Explanation { get; init; } = "No matching rule found";

    /// <summary>
    /// True when the match is uncertain (e.g. fuzzy match) and requires user confirmation before
    /// saving the alias permanently.
    /// </summary>
    public bool RequiresConfirmation { get; init; }

    /// <summary>
    /// Conflicting candidate categories when Kind == Conflict.
    /// </summary>
    public List<string> ConflictCandidates { get; init; } = [];

    public static string ToDisplayText(MatchKind kind) => kind switch
    {
        MatchKind.ExactMatch => "Exact match",
        MatchKind.AliasMatch => "Alias match",
        MatchKind.KentekenMatch => "Kenteken match",
        MatchKind.NormalizedMatch => "Normalised match",
        MatchKind.FuzzyMatch => "Fuzzy match (confirm)",
        MatchKind.Conflict => "Conflict — choose category",
        MatchKind.InternetSearch => "Internet search",
        MatchKind.ManualAssignment => "Manual assignment",
        _ => "Unknown"
    };
}
