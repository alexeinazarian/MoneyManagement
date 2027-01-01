using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Fast, case-insensitive substring filtering for full category paths (including subcategories
/// and third-level paths like "health:eigen_risico:mama", plus the special "?" category).
/// </summary>
public static class CategorySearchFilter
{
    public const string NoMatchMessage = "No matching category";

    public static List<string> Filter(IEnumerable<string>? categories, string? searchText)
    {
        if (categories == null)
        {
            return [];
        }

        var query = (searchText ?? string.Empty).Trim();
        var results = new List<string>();

        if (query.Length == 0)
        {
            results.AddRange(categories);
            return results;
        }

        foreach (var category in categories)
        {
            if (string.IsNullOrEmpty(category))
            {
                continue;
            }

            if (category.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                results.Add(category);
            }
        }

        return results;
    }

    /// <summary>
    /// Tracks an in-progress category search interaction so typing, no-match queries, Escape,
    /// and losing focus never mutate the currently assigned category.
    /// </summary>
    public sealed class SearchSession
    {
        public string OriginalCategory { get; private set; } = CategoryDefinition.UnknownCategoryName;
        public string QueryText { get; private set; } = string.Empty;
        public List<string> FilteredCategories { get; private set; } = [];
        public bool IsOpen { get; private set; }
        public bool HasNoMatches => IsOpen && QueryText.Trim().Length > 0 && FilteredCategories.Count == 0;

        public void Begin(string? currentCategory, IEnumerable<string> availableCategories)
        {
            OriginalCategory = string.IsNullOrWhiteSpace(currentCategory)
                ? CategoryDefinition.UnknownCategoryName
                : currentCategory;
            QueryText = string.Empty;
            FilteredCategories = Filter(availableCategories, null);
            IsOpen = true;
        }

        public void UpdateQuery(string? typedText, IEnumerable<string> availableCategories)
        {
            QueryText = typedText ?? string.Empty;
            FilteredCategories = Filter(availableCategories, QueryText);
            IsOpen = true;
        }

        /// <summary>
        /// Commits a selection only if the chosen value exists in the currently filtered results.
        /// Returns the previous category unchanged when nothing valid is selected.
        /// </summary>
        public (bool Committed, string ResultingCategory) Commit(string? selectedItem)
        {
            if (!IsOpen || string.IsNullOrEmpty(selectedItem))
            {
                return Cancel();
            }

            var match = FilteredCategories.FirstOrDefault(c =>
                string.Equals(c, selectedItem, StringComparison.Ordinal));
            if (match == null)
            {
                return Cancel();
            }

            OriginalCategory = match;
            QueryText = string.Empty;
            IsOpen = false;
            return (true, match);
        }

        public (bool Committed, string ResultingCategory) Cancel()
        {
            QueryText = string.Empty;
            IsOpen = false;
            return (false, OriginalCategory);
        }
    }
}
