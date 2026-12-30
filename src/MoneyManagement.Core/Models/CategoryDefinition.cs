using System.Text.Json.Serialization;

namespace MoneyManagement.Core.Models;

/// <summary>
/// Represents a category or subcategory (formatted as "Parent:Subcategory" in QIF).
/// The amount list belongs to the category itself and applies to every company assigned to it.
/// </summary>
public sealed class CategoryDefinition
{
    public const string UnknownCategoryName = "?";

    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Optional parent category name. Empty for top-level categories.
    /// </summary>
    public string? Parent { get; set; }

    /// <summary>
    /// Optional list of signed integer amount values (truncated towards zero).
    /// When empty, every transaction for a company assigned to this category receives it.
    /// When non-empty, only transactions whose signed integer part is in this list receive it;
    /// others receive "?".
    /// </summary>
    public List<int> AmountValues { get; set; } = [];

    /// <summary>
    /// True for the built-in "?" category, which cannot be deleted or given amount restrictions.
    /// </summary>
    public bool IsSystem { get; set; }

    [JsonIgnore]
    public string FullName => string.IsNullOrWhiteSpace(Parent)
        ? Name.Trim()
        : $"{Parent.Trim()}:{Name.Trim()}";

    [JsonIgnore]
    public bool HasAmountRule => AmountValues.Count > 0;

    [JsonIgnore]
    public string AmountRuleDisplay => AmountValues.Count == 0
        ? "All amounts"
        : string.Join(", ", AmountValues.OrderBy(v => v));

    public static (string? Parent, string Name) SplitFullName(string fullName)
    {
        var trimmed = (fullName ?? string.Empty).Trim();
        var idx = trimmed.LastIndexOf(':');
        if (idx < 0)
        {
            return (null, trimmed);
        }

        var parent = trimmed[..idx].Trim();
        var sub = trimmed[(idx + 1)..].Trim();
        return string.IsNullOrWhiteSpace(parent) ? (null, sub) : (parent, sub);
    }

    /// <summary>
    /// Normalises a full category path for duplicate comparison: ignores case and trims/collapses
    /// spaces around and inside each segment while preserving the hierarchy separator ':'.
    /// </summary>
    public static string NormalizePathForComparison(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return string.Empty;
        }

        var segments = fullName.Split(':')
            .Select(seg => string.Join(' ', seg.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant());

        return string.Join(':', segments);
    }

    public static CategoryDefinition FromFullName(string fullName, IEnumerable<int>? amountValues = null, bool isSystem = false)
    {
        var (parent, name) = SplitFullName(fullName);
        return new CategoryDefinition
        {
            Parent = parent,
            Name = name,
            AmountValues = amountValues?.Distinct().ToList() ?? [],
            IsSystem = isSystem
        };
    }

    public override string ToString() => FullName;
}
