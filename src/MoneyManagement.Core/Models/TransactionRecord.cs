namespace MoneyManagement.Core.Models;

/// <summary>
/// Represents one parsed bank transaction row from the input CSV file.
/// </summary>
public sealed class TransactionRecord
{
    /// <summary>
    /// 1-based line number in the CSV file (for clear error reporting).
    /// </summary>
    public int LineNumber { get; init; }

    /// <summary>
    /// Account IBAN (e.g. NL87RABO0394497392).
    /// </summary>
    public string Account { get; init; } = string.Empty;

    /// <summary>
    /// Raw date string from CSV (YYYY-MM-DD).
    /// </summary>
    public string RawDate { get; init; } = string.Empty;

    /// <summary>
    /// Parsed date value.
    /// </summary>
    public DateOnly Date { get; init; }

    /// <summary>
    /// Original raw amount string as it appeared in CSV (e.g. "-12,34").
    /// </summary>
    public string RawAmount { get; init; } = string.Empty;

    /// <summary>
    /// Exact integer part string preserving leading sign (e.g. "-12", "-0", "+5").
    /// </summary>
    public string IntegerPartText { get; init; } = string.Empty;

    /// <summary>
    /// Exact decimal digits string (e.g. "34").
    /// </summary>
    public string DecimalPartText { get; init; } = string.Empty;

    /// <summary>
    /// Parsed decimal amount.
    /// </summary>
    public decimal Amount { get; init; }

    /// <summary>
    /// Signed integer part obtained by truncating towards zero (49.99 -> 49, -49.99 -> -49).
    /// </summary>
    public int TruncatedIntegerAmount => (int)decimal.Truncate(Amount);

    /// <summary>
    /// Counterparty / company name extracted from the CSV row.
    /// </summary>
    public string OriginalCompanyName { get; init; } = string.Empty;

    /// <summary>
    /// Combined description fields used for kenteken prefix detection and user inspection.
    /// </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// Candidate text fields examined for company/kenteken matching.
    /// </summary>
    public List<string> MatchCandidates { get; init; } = [];

    /// <summary>
    /// Original CSV field values preserved for inspection/diagnostics.
    /// </summary>
    public string[] RawFields { get; init; } = [];

    /// <summary>
    /// Matched kenteken prefix (e.g. "26-SVH-3"), if any.
    /// </summary>
    public string? MatchedKenteken { get; set; }

    /// <summary>
    /// Final QIF category written for this individual transaction (may be "?" due to amount rule).
    /// </summary>
    public string ResolvedCategory { get; set; } = CategoryDefinition.UnknownCategoryName;

    /// <summary>
    /// Explanation of why this individual transaction received ResolvedCategory.
    /// </summary>
    public string ResolutionNote { get; set; } = string.Empty;

    /// <summary>
    /// True when this transaction received "?" specifically because its amount was not in the
    /// assigned category's non-empty integer amount list.
    /// </summary>
    public bool OverriddenByAmountRule { get; set; }

    /// <summary>
    /// Formats the QIF date field (without the leading 'D'), preserving the C code: MM/DD'YY.
    /// </summary>
    public string QifDate => $"{Date.Month:00}/{Date.Day:00}'{Date.Year % 100:00}";

    /// <summary>
    /// Formats the QIF amount string (without leading 'U'/'T'), preserving the C code:
    /// comma decimal separator converted to dot, sign preserved verbatim.
    /// </summary>
    public string QifAmount => $"{IntegerPartText}.{DecimalPartText}";
}
