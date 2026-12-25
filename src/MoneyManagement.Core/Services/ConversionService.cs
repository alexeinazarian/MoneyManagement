using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Orchestrates CSV parsing, company grouping, matching, alias learning, category &amp; amount
/// rule management, and QIF generation while preserving every transaction in its original order.
/// </summary>
public sealed class ConversionService
{
    private readonly RabobankCsvParser _csvParser;
    private readonly QifWriter _qifWriter;
    private readonly AmountRuleService _amountRuleService;
    private readonly JsonStorageService _storageService;

    public AppDataStore Store { get; private set; }
    public AppSettings Settings { get; private set; }

    public ConversionService(
        JsonStorageService? storageService = null,
        RabobankCsvParser? csvParser = null,
        QifWriter? qifWriter = null,
        AmountRuleService? amountRuleService = null)
    {
        _storageService = storageService ?? new JsonStorageService();
        _csvParser = csvParser ?? new RabobankCsvParser();
        _qifWriter = qifWriter ?? new QifWriter();
        _amountRuleService = amountRuleService ?? new AmountRuleService();

        Store = _storageService.LoadData();
        Settings = _storageService.LoadSettings();
    }

    public JsonStorageService StorageService => _storageService;
    public AmountRuleService AmountRuleService => _amountRuleService;
    public QifWriter QifWriter => _qifWriter;

    public (List<TransactionRecord> Transactions, List<CompanyGroup> Groups) LoadCsv(string csvPath)
    {
        var transactions = _csvParser.ParseFile(csvPath);
        var groups = BuildReviewGroups(transactions);
        return (transactions, groups);
    }

    public List<CompanyGroup> BuildReviewGroups(List<TransactionRecord> transactions)
    {
        var matcher = new CompanyMatcher(Store);
        var normalizer = matcher.Normalizer;
        var groupsByKey = new Dictionary<string, CompanyGroup>(StringComparer.OrdinalIgnoreCase);
        var orderedGroups = new List<CompanyGroup>();

        foreach (var tx in transactions)
        {
            var match = matcher.MatchTransaction(tx);
            var normalized = !string.IsNullOrWhiteSpace(tx.MatchedKenteken)
                ? tx.MatchedKenteken.ToLowerInvariant()
                : normalizer.Normalize(tx.OriginalCompanyName);

            string groupKey;
            string canonicalDisplay;
            string normalizedDisplay;

            if (match.MatchedProfile != null && !match.RequiresConfirmation)
            {
                // Confirmed/exact/alias/kenteken/normalised match -> group together by profile
                groupKey = $"profile:{match.MatchedProfile.Id}";
                canonicalDisplay = match.MatchedProfile.CanonicalName;
                normalizedDisplay = !string.IsNullOrWhiteSpace(match.MatchedProfile.NormalizedName)
                    ? match.MatchedProfile.NormalizedName
                    : normalizer.Normalize(match.MatchedProfile.CanonicalName);
            }
            else if (match.MatchedProfile != null && match.Kind == MatchKind.Conflict)
            {
                // Known profile with unresolved conflict (e.g. OpGroen)
                groupKey = $"profile:{match.MatchedProfile.Id}";
                canonicalDisplay = match.MatchedProfile.CanonicalName;
                normalizedDisplay = !string.IsNullOrWhiteSpace(match.MatchedProfile.NormalizedName)
                    ? match.MatchedProfile.NormalizedName
                    : normalizer.Normalize(match.MatchedProfile.CanonicalName);
            }
            else if (match.Kind == MatchKind.FuzzyMatch)
            {
                // Do NOT silently merge uncertain fuzzy matches into saved profiles!
                groupKey = $"fuzzy:{normalized}";
                canonicalDisplay = tx.OriginalCompanyName;
                normalizedDisplay = normalized;
            }
            else
            {
                groupKey = $"norm:{(string.IsNullOrEmpty(normalized) ? tx.OriginalCompanyName.ToLowerInvariant() : normalized)}";
                canonicalDisplay = tx.OriginalCompanyName;
                normalizedDisplay = normalized;
            }

            if (!groupsByKey.TryGetValue(groupKey, out var group))
            {
                group = new CompanyGroup
                {
                    GroupKey = groupKey,
                    CanonicalName = canonicalDisplay,
                    NormalizedName = normalizedDisplay,
                    MatchedProfile = match.MatchedProfile,
                    SelectedCategory = match.ProposedCategory,
                    MatchKind = match.Kind,
                    Confidence = match.Confidence,
                    MatchExplanation = match.Explanation,
                    RequiresAliasConfirmation = match.RequiresConfirmation,
                    HasConflict = match.Kind == MatchKind.Conflict
                };

                foreach (var candidate in match.ConflictCandidates)
                {
                    group.ConflictCandidates.Add(candidate);
                }

                groupsByKey[groupKey] = group;
                orderedGroups.Add(group);
            }

            var originalNameForGroup = !string.IsNullOrWhiteSpace(tx.MatchedKenteken)
                ? $"{tx.OriginalCompanyName} [{tx.MatchedKenteken}]"
                : tx.OriginalCompanyName;

            if (!group.OriginalNames.Contains(originalNameForGroup, StringComparer.OrdinalIgnoreCase))
            {
                group.OriginalNames.Add(originalNameForGroup);
            }

            group.Transactions.Add(tx);
        }

        foreach (var group in orderedGroups)
        {
            group.NotifyTransactionsChanged();
            _amountRuleService.EvaluateCompanyGroup(group, Store);
        }

        return orderedGroups;
    }

    public void AssignCategory(
        CompanyGroup group,
        string categoryFullName,
        bool saveToStore = true,
        bool confirmAliasMerge = false,
        MatchKind? sourceKind = null)
    {
        var trimmed = string.IsNullOrWhiteSpace(categoryFullName)
            ? CategoryDefinition.UnknownCategoryName
            : categoryFullName.Trim();

        EnsureCategoryExists(trimmed);

        group.SelectedCategory = trimmed;
        group.HasConflict = false;
        group.ConflictCandidates.Clear();
        group.RequiresAliasConfirmation = false;
        group.MatchKind = sourceKind ?? MatchKind.ManualAssignment;
        group.Confidence = 1.0;
        group.MatchExplanation = sourceKind == MatchKind.InternetSearch
            ? $"Confirmed from internet search → '{trimmed}'"
            : $"Assigned '{trimmed}'";

        if (saveToStore)
        {
            PersistGroupAssignment(group, trimmed, confirmAliasMerge);
        }

        _amountRuleService.EvaluateCompanyGroup(group, Store);
    }

    public void ConfirmFuzzyAlias(CompanyGroup group)
    {
        if (group.MatchedProfile == null)
        {
            return;
        }

        var profile = group.MatchedProfile;
        foreach (var original in group.OriginalNames)
        {
            var clean = StripKentekenSuffix(original);
            if (!profile.Aliases.Contains(clean, StringComparer.OrdinalIgnoreCase))
            {
                profile.Aliases.Add(clean);
            }
        }

        group.CanonicalName = profile.CanonicalName;
        group.SelectedCategory = profile.HasConflict ? CategoryDefinition.UnknownCategoryName : profile.AssignedCategory;
        group.RequiresAliasConfirmation = false;
        group.MatchKind = MatchKind.AliasMatch;
        group.Confidence = 1.0;
        group.MatchExplanation = $"Confirmed alias of '{profile.CanonicalName}'";
        group.HasConflict = profile.HasConflict;
        group.ConflictCandidates.Clear();
        foreach (var c in profile.ConflictCandidates)
        {
            group.ConflictCandidates.Add(c);
        }

        _storageService.SaveData(Store);
        _amountRuleService.EvaluateCompanyGroup(group, Store);
    }

    public CategoryDefinition CreateCategory(string name, string? parent = null, IEnumerable<int>? amountValues = null)
    {
        var cleanName = (name ?? string.Empty).Trim();
        var cleanParent = string.IsNullOrWhiteSpace(parent) ? null : parent.Trim();

        if (string.IsNullOrWhiteSpace(cleanName))
        {
            throw new ArgumentException("Category name cannot be empty.");
        }

        if (cleanName.Contains(':'))
        {
            throw new ArgumentException("Category name should not contain ':'. Use the parent field to create a subcategory.");
        }

        var fullName = cleanParent == null ? cleanName : $"{cleanParent}:{cleanName}";
        var existing = Store.FindCategory(fullName);
        if (existing != null)
        {
            throw new InvalidOperationException($"Category '{fullName}' already exists.");
        }

        var category = new CategoryDefinition
        {
            Name = cleanName,
            Parent = cleanParent,
            AmountValues = amountValues?.Distinct().ToList() ?? []
        };

        Store.Categories.Add(category);
        _storageService.SaveData(Store);
        return category;
    }

    public void UpdateCategoryAmountValues(string categoryFullName, IEnumerable<int> amountValues, IEnumerable<CompanyGroup>? activeGroups = null)
    {
        var category = Store.FindCategory(categoryFullName)
                       ?? throw new InvalidOperationException($"Category '{categoryFullName}' was not found.");

        if (category.IsSystem)
        {
            throw new InvalidOperationException("The special '?' category cannot have an amount restriction.");
        }

        category.AmountValues = amountValues.Distinct().OrderBy(v => v).ToList();
        _storageService.SaveData(Store);

        if (activeGroups != null)
        {
            foreach (var group in activeGroups)
            {
                _amountRuleService.EvaluateCompanyGroup(group, Store);
            }
        }
    }

    public List<string> GetCompaniesUsingCategory(string categoryFullName)
        => Store.Companies
            .Where(c => string.Equals(c.AssignedCategory, categoryFullName, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.CanonicalName)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public void ReevaluateAllGroups(IEnumerable<CompanyGroup> groups)
    {
        foreach (var group in groups)
        {
            _amountRuleService.EvaluateCompanyGroup(group, Store);
        }
    }

    public void SaveRememberedOutputDirectory(string outputDirectory)
    {
        Settings.LastOutputDirectory = outputDirectory;
        _storageService.SaveSettings(Settings);
    }

    public void SaveRememberedInputDirectory(string inputDirectory)
    {
        Settings.LastInputDirectory = inputDirectory;
        _storageService.SaveSettings(Settings);
    }

    public void ExportQif(string outputQifPath, IEnumerable<TransactionRecord> transactions, IEnumerable<CompanyGroup> groups)
    {
        // Re-evaluate all groups immediately before writing so every transaction's ResolvedCategory is current.
        ReevaluateAllGroups(groups);
        _qifWriter.WriteToFile(outputQifPath, transactions);
    }

    private void EnsureCategoryExists(string fullName)
    {
        if (Store.FindCategory(fullName) != null)
        {
            return;
        }

        var category = CategoryDefinition.FromFullName(fullName);
        Store.Categories.Add(category);
    }

    private void PersistGroupAssignment(CompanyGroup group, string assignedCategory, bool confirmAliasMerge)
    {
        var normalizer = new CompanyNameNormalizer(Store.Abbreviations);

        // If user confirmed merging a fuzzy match into an existing profile, reuse that profile.
        if (group.MatchedProfile != null && (confirmAliasMerge || group.MatchKind != MatchKind.FuzzyMatch && !group.RequiresAliasConfirmation))
        {
            var profile = group.MatchedProfile;
            profile.AssignedCategory = assignedCategory;
            profile.ConflictCandidates.Clear();

            foreach (var original in group.OriginalNames)
            {
                var clean = StripKentekenSuffix(original);
                if (!string.IsNullOrWhiteSpace(clean) && !profile.Aliases.Contains(clean, StringComparer.OrdinalIgnoreCase))
                {
                    profile.Aliases.Add(clean);
                }
            }

            group.CanonicalName = profile.CanonicalName;
            _storageService.SaveData(Store);
            return;
        }

        // Otherwise, create or update a profile specifically for this company group's names.
        var normalized = !string.IsNullOrWhiteSpace(group.NormalizedName)
            ? group.NormalizedName
            : normalizer.Normalize(group.CanonicalName);

        var existing = Store.Companies.FirstOrDefault(c =>
            c.Aliases.Any(a => group.OriginalNames.Select(StripKentekenSuffix).Contains(a, StringComparer.OrdinalIgnoreCase)));

        if (existing != null && !existing.HasConflict)
        {
            existing.AssignedCategory = assignedCategory;
            foreach (var original in group.OriginalNames)
            {
                var clean = StripKentekenSuffix(original);
                if (!string.IsNullOrWhiteSpace(clean) && !existing.Aliases.Contains(clean, StringComparer.OrdinalIgnoreCase))
                {
                    existing.Aliases.Add(clean);
                }
            }
            group.MatchedProfile = existing;
        }
        else
        {
            var newProfile = new CompanyProfile
            {
                CanonicalName = group.CanonicalName,
                NormalizedName = normalized,
                AssignedCategory = assignedCategory,
                Aliases = group.OriginalNames
                    .Select(StripKentekenSuffix)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                Notes = "Saved from user review"
            };
            Store.Companies.Add(newProfile);
            group.MatchedProfile = newProfile;
        }

        _storageService.SaveData(Store);
    }

    private static string StripKentekenSuffix(string value)
    {
        var idx = value.LastIndexOf(" [", StringComparison.Ordinal);
        return idx > 0 && value.EndsWith(']') ? value[..idx].Trim() : value.Trim();
    }
}
