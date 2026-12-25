using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

public interface IOnlineCompanyLookupService
{
    /// <summary>
    /// Searches public web sources using ONLY the company name (never amounts, dates,
    /// account numbers, balances, or other financial information).
    /// </summary>
    Task<OnlineLookupResult> LookupAsync(
        string companyName,
        IReadOnlyCollection<CategoryDefinition> existingCategories,
        CancellationToken cancellationToken = default);
}
