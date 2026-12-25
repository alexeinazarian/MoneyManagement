namespace MoneyManagement.Core.Models;

/// <summary>
/// Result of a user-initiated internet lookup using strictly the company name.
/// </summary>
public sealed class OnlineLookupResult
{
    public string QueryCompanyName { get; init; } = string.Empty;

    public bool Succeeded { get; init; }

    public string Summary { get; init; } = string.Empty;

    public List<OnlineLookupSource> Sources { get; init; } = [];

    /// <summary>
    /// Proposed existing category (or "?" if unavailable/uncertain). Never silently applied.
    /// </summary>
    public string ProposedCategory { get; init; } = CategoryDefinition.UnknownCategoryName;

    /// <summary>
    /// Confidence score between 0.0 and 1.0.
    /// </summary>
    public double Confidence { get; init; }

    public string? ErrorMessage { get; init; }

    public string ConfidenceDisplay => Confidence switch
    {
        >= 0.75 => $"High ({Confidence:P0})",
        >= 0.45 => $"Medium ({Confidence:P0})",
        > 0 => $"Low ({Confidence:P0})",
        _ => "None"
    };
}

public sealed class OnlineLookupSource
{
    public string Title { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string Snippet { get; init; } = string.Empty;
}
