namespace MoneyManagement.Core.Models;

/// <summary>
/// Root schema persisted in data.json.
/// </summary>
public sealed class AppDataStore
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>
    /// All known categories and subcategories, including the built-in "?" category.
    /// </summary>
    public List<CategoryDefinition> Categories { get; set; } = [];

    /// <summary>
    /// Recognised companies with confirmed aliases and category assignments.
    /// </summary>
    public List<CompanyProfile> Companies { get; set; } = [];

    /// <summary>
    /// Abbreviation expansions applied during company-name normalisation (e.g. "ah" -> "albert heijn").
    /// </summary>
    public Dictionary<string, string> Abbreviations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Ensures the built-in "?" category exists and returns it.
    /// </summary>
    public CategoryDefinition EnsureUnknownCategory()
    {
        var existing = Categories.FirstOrDefault(c =>
            string.Equals(c.FullName, CategoryDefinition.UnknownCategoryName, StringComparison.Ordinal));
        if (existing != null)
        {
            existing.IsSystem = true;
            existing.AmountValues.Clear();
            return existing;
        }

        var unknown = new CategoryDefinition
        {
            Name = CategoryDefinition.UnknownCategoryName,
            IsSystem = true
        };
        Categories.Insert(0, unknown);
        return unknown;
    }

    public CategoryDefinition? FindCategory(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return null;
        }

        var trimmed = fullName.Trim();
        return Categories.FirstOrDefault(c =>
            string.Equals(c.FullName, trimmed, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// User preferences persisted in settings.json.
/// </summary>
public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>
    /// Remembers the last output directory chosen by the user.
    /// Null or empty on first use (defaults to the input CSV file's folder).
    /// </summary>
    public string? LastOutputDirectory { get; set; }

    /// <summary>
    /// Optional last opened input CSV file directory to make file picking convenient.
    /// </summary>
    public string? LastInputDirectory { get; set; }
}
