using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Applies category-level integer amount rules.
/// Amounts are truncated towards zero while preserving sign (49.99 -> 49, -49.99 -> -49).
/// If a category's amount list is non-empty and a transaction's truncated signed integer amount
/// is not in the list, that individual transaction receives "?" without altering the company's
/// category assignment.
/// </summary>
public sealed class AmountRuleService
{
    public static int TruncateTowardsZero(decimal amount) => (int)decimal.Truncate(amount);

    public void EvaluateTransaction(TransactionRecord tx, CategoryDefinition? category)
    {
        if (category == null || string.Equals(category.FullName, CategoryDefinition.UnknownCategoryName, StringComparison.Ordinal))
        {
            tx.ResolvedCategory = CategoryDefinition.UnknownCategoryName;
            tx.OverriddenByAmountRule = false;
            tx.ResolutionNote = "Assigned '?' (unknown/unassigned)";
            return;
        }

        if (category.AmountValues.Count == 0)
        {
            tx.ResolvedCategory = category.FullName;
            tx.OverriddenByAmountRule = false;
            tx.ResolutionNote = $"Category '{category.FullName}' applies to all amounts";
            return;
        }

        var integerAmount = TruncateTowardsZero(tx.Amount);
        if (category.AmountValues.Contains(integerAmount))
        {
            tx.ResolvedCategory = category.FullName;
            tx.OverriddenByAmountRule = false;
            tx.ResolutionNote = $"Amount {tx.QifAmount} (integer {integerAmount}) matched allowed list [{category.AmountRuleDisplay}]";
        }
        else
        {
            tx.ResolvedCategory = CategoryDefinition.UnknownCategoryName;
            tx.OverriddenByAmountRule = true;
            tx.ResolutionNote = $"Amount {tx.QifAmount} (integer {integerAmount}) is not in [{category.AmountRuleDisplay}] → '?'";
        }
    }

    public void EvaluateCompanyGroup(CompanyGroup group, AppDataStore store)
    {
        var category = store.FindCategory(group.SelectedCategory);
        var mismatchCount = 0;

        foreach (var tx in group.Transactions)
        {
            EvaluateTransaction(tx, category);
            if (tx.OverriddenByAmountRule)
            {
                mismatchCount++;
            }
        }

        group.AmountMismatchCount = mismatchCount;
        if (mismatchCount > 0 && category != null)
        {
            group.AmountWarningText =
                $"{mismatchCount} of {group.TransactionCount} transaction(s) will receive '?' because the amount is not in [{category.AmountRuleDisplay}]";
        }
        else
        {
            group.AmountWarningText = string.Empty;
        }
    }

    public static bool TryParseAmountList(string input, out List<int> values, out string? errorMessage)
    {
        values = [];
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(input))
        {
            return true;
        }

        var parts = input.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (!int.TryParse(part.Trim(), out var parsed))
            {
                errorMessage = $"Invalid integer value '{part.Trim()}'. Enter comma-separated whole numbers (e.g. -14, -17, 49).";
                values.Clear();
                return false;
            }

            if (!values.Contains(parsed))
            {
                values.Add(parsed);
            }
        }

        return true;
    }
}
