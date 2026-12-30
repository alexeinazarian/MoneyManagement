namespace MoneyManagement.Core.Models;

/// <summary>
/// Exception raised when a PDF file cannot be opened, is invalid, or does not match the Category List report format.
/// </summary>
public sealed class PdfImportException : Exception
{
    public PdfImportException(string message) : base(message) { }
    public PdfImportException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Raw category entry extracted from a Category List PDF report.
/// </summary>
public sealed class ParsedPdfCategoryEntry
{
    /// <summary>
    /// Exact category name as printed in the Category column (preserving case, spaces, underscores, commas, hyphens).
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Full colon-separated path including ancestors (e.g. "health:eigen_risico:mama").
    /// </summary>
    public string FullPath { get; init; } = string.Empty;

    /// <summary>
    /// Optional full parent path (e.g. "health:eigen_risico"), null for top-level entries.
    /// </summary>
    public string? ParentPath { get; init; }

    /// <summary>
    /// Zero-based indentation level (0 = top-level, 1 = subcategory, 2 = third level, ...).
    /// </summary>
    public int Level { get; init; }

    /// <summary>
    /// Exact Type column value as printed (e.g. "Personal Expense", "Personal Income", "Business Expense", "Transfer").
    /// </summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>
    /// True when Type is exactly "Personal Expense" or "Personal Income".
    /// </summary>
    public bool HasImportableType { get; init; }

    /// <summary>
    /// True when this entry has an importable Type but sits under an ancestor whose Type is excluded.
    /// </summary>
    public bool HasExcludedParent { get; init; }

    /// <summary>
    /// Full path of the excluded ancestor when HasExcludedParent is true.
    /// </summary>
    public string? ExcludedParentPath { get; init; }

    /// <summary>
    /// True if this entry can be imported (or matched as already existing) in the preview.
    /// </summary>
    public bool IsImportable => HasImportableType && !HasExcludedParent;

    /// <summary>
    /// 1-based page number where this entry appeared.
    /// </summary>
    public int PageNumber { get; init; }
}

/// <summary>
/// Full result of parsing a Category List PDF report.
/// </summary>
public sealed class ParsedPdfCategoryReport
{
    public int PageCount { get; init; }

    public List<ParsedPdfCategoryEntry> Entries { get; init; } = [];

    public int TotalEntryCount => Entries.Count;

    public int ImportableCount => Entries.Count(e => e.IsImportable);

    public int ExcludedByTypeCount => Entries.Count(e => !e.HasImportableType);

    public int SkippedExcludedParentCount => Entries.Count(e => e.HasExcludedParent);

    public IEnumerable<ParsedPdfCategoryEntry> PreviewEntries => Entries.Where(e => e.HasImportableType);

    public IEnumerable<ParsedPdfCategoryEntry> ExcludedByTypeEntries => Entries.Where(e => !e.HasImportableType);
}

/// <summary>
/// Summary returned after committing a PDF category import.
/// </summary>
public sealed class PdfCategoryImportSummary
{
    public int TotalEntriesInPdf { get; init; }
    public int ExcludedByTypeCount { get; init; }
    public int SkippedExcludedParentCount { get; init; }
    public int AlreadyExistingCount { get; init; }
    public List<string> AddedCategoryPaths { get; init; } = [];
    public int AddedCount => AddedCategoryPaths.Count;

    public string FormatReport()
    {
        var lines = new List<string>
        {
            $"Entries found in PDF: {TotalEntriesInPdf}",
            $"Excluded (non-Personal Type): {ExcludedByTypeCount}"
        };

        if (SkippedExcludedParentCount > 0)
        {
            lines.Add($"Skipped (parent excluded): {SkippedExcludedParentCount}");
        }

        lines.Add($"Already existed (skipped): {AlreadyExistingCount}");
        lines.Add($"New categories added: {AddedCount}");

        if (AddedCount == 0)
        {
            lines.Add(string.Empty);
            lines.Add("No new categories were added (all selected importable entries already exist).");
        }
        else
        {
            lines.Add(string.Empty);
            lines.Add("Newly added categories:");
            var previewLimit = 30;
            foreach (var path in AddedCategoryPaths.Take(previewLimit))
            {
                lines.Add($"  • {path}");
            }

            if (AddedCategoryPaths.Count > previewLimit)
            {
                lines.Add($"  … and {AddedCategoryPaths.Count - previewLimit} more.");
            }
        }

        return string.Join("\n", lines);
    }
}
