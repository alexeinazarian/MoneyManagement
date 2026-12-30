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

        if (cleanParent != null && HasEmptyPathSegment(cleanParent))
        {
            throw new ArgumentException("Parent category path contains an empty segment.");
        }

        var fullName = cleanParent == null ? cleanName : $"{cleanParent}:{cleanName}";
        if (string.Equals(fullName, CategoryDefinition.UnknownCategoryName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The special '?' category already exists.");
        }

        var normalized = CategoryDefinition.NormalizePathForComparison(fullName);
        var existing = Store.Categories.FirstOrDefault(c =>
            string.Equals(CategoryDefinition.NormalizePathForComparison(c.FullName), normalized, StringComparison.Ordinal));
        if (existing != null)
        {
            throw new InvalidOperationException($"Category '{existing.FullName}' already exists.");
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

    public sealed record CategoryChangeResult(
        string OldFullName,
        string? NewFullName,
        int UpdatedProfiles,
        int UpdatedConflictProfiles,
        int UpdatedActiveGroups);

    public CategoryChangeResult RenameCategory(
        string existingFullName,
        string newName,
        string? newParent = null,
        IEnumerable<CompanyGroup>? activeGroups = null)
    {
        var category = Store.FindCategory(existingFullName)
                       ?? throw new InvalidOperationException($"Category '{existingFullName}' was not found.");

        if (category.IsSystem)
        {
            throw new InvalidOperationException("The special '?' category cannot be renamed.");
        }

        var cleanName = (newName ?? string.Empty).Trim();
        var cleanParent = string.IsNullOrWhiteSpace(newParent) ? null : newParent.Trim();

        if (string.IsNullOrWhiteSpace(cleanName))
        {
            throw new ArgumentException("Category name cannot be empty.");
        }

        if (cleanName.Contains(':'))
        {
            throw new ArgumentException("Category name should not contain ':'. Use the parent field to set a parent category.");
        }

        if (cleanParent != null && HasEmptyPathSegment(cleanParent))
        {
            throw new ArgumentException("Parent category path contains an empty segment.");
        }

        var oldFullName = category.FullName;
        var newFullName = cleanParent == null ? cleanName : $"{cleanParent}:{cleanName}";

        if (string.Equals(newFullName, CategoryDefinition.UnknownCategoryName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The special '?' category name is reserved.");
        }

        if (string.Equals(oldFullName, newFullName, StringComparison.Ordinal))
        {
            return new CategoryChangeResult(oldFullName, newFullName, 0, 0, 0);
        }

        var collision = Store.Categories.FirstOrDefault(c =>
            !ReferenceEquals(c, category) &&
            string.Equals(c.FullName, newFullName, StringComparison.OrdinalIgnoreCase));
        if (collision != null)
        {
            throw new InvalidOperationException($"Category '{collision.FullName}' already exists.");
        }

        category.Name = cleanName;
        category.Parent = cleanParent;

        var updatedProfiles = 0;
        var updatedConflictProfiles = 0;
        foreach (var profile in Store.Companies)
        {
            if (string.Equals(profile.AssignedCategory, oldFullName, StringComparison.OrdinalIgnoreCase))
            {
                profile.AssignedCategory = newFullName;
                updatedProfiles++;
            }

            if (ReplaceConflictCandidate(profile.ConflictCandidates, oldFullName, newFullName))
            {
                updatedConflictProfiles++;
            }
        }

        var updatedActiveGroups = 0;
        if (activeGroups != null)
        {
            foreach (var group in activeGroups)
            {
                var touched = false;
                if (string.Equals(group.SelectedCategory, oldFullName, StringComparison.OrdinalIgnoreCase))
                {
                    group.SelectedCategory = newFullName;
                    touched = true;
                }

                if (ReplaceConflictCandidate(group.ConflictCandidates, oldFullName, newFullName))
                {
                    group.HasConflict = group.ConflictCandidates.Count > 1;
                    touched = true;
                }

                if (touched)
                {
                    updatedActiveGroups++;
                }

                _amountRuleService.EvaluateCompanyGroup(group, Store);
            }
        }

        _storageService.SaveData(Store);
        return new CategoryChangeResult(oldFullName, newFullName, updatedProfiles, updatedConflictProfiles, updatedActiveGroups);
    }

    public CategoryChangeResult DeleteCategory(
        string existingFullName,
        IEnumerable<CompanyGroup>? activeGroups = null)
    {
        var category = Store.FindCategory(existingFullName)
                       ?? throw new InvalidOperationException($"Category '{existingFullName}' was not found.");

        if (category.IsSystem)
        {
            throw new InvalidOperationException("The special '?' category cannot be deleted.");
        }

        var oldFullName = category.FullName;
        Store.Categories.Remove(category);

        var updatedProfiles = 0;
        var updatedConflictProfiles = 0;
        foreach (var profile in Store.Companies)
        {
            if (string.Equals(profile.AssignedCategory, oldFullName, StringComparison.OrdinalIgnoreCase))
            {
                profile.AssignedCategory = CategoryDefinition.UnknownCategoryName;
                updatedProfiles++;
            }

            if (RemoveConflictCandidate(profile.ConflictCandidates, oldFullName))
            {
                updatedConflictProfiles++;
            }
        }

        var updatedActiveGroups = 0;
        if (activeGroups != null)
        {
            foreach (var group in activeGroups)
            {
                var touched = false;
                if (string.Equals(group.SelectedCategory, oldFullName, StringComparison.OrdinalIgnoreCase))
                {
                    group.SelectedCategory = CategoryDefinition.UnknownCategoryName;
                    touched = true;
                }

                if (RemoveConflictCandidate(group.ConflictCandidates, oldFullName))
                {
                    group.HasConflict = group.ConflictCandidates.Count > 1;
                    touched = true;
                }

                if (touched)
                {
                    updatedActiveGroups++;
                }

                _amountRuleService.EvaluateCompanyGroup(group, Store);
            }
        }

        _storageService.SaveData(Store);
        return new CategoryChangeResult(oldFullName, null, updatedProfiles, updatedConflictProfiles, updatedActiveGroups);
    }

    public List<string> GetCompaniesUsingCategory(string categoryFullName)
        => Store.Companies
            .Where(c => string.Equals(c.AssignedCategory, categoryFullName, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.CanonicalName)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public List<string> GetConflictCompaniesUsingCategory(string categoryFullName)
        => Store.Companies
            .Where(c => c.ConflictCandidates.Any(cand =>
                string.Equals(cand, categoryFullName, StringComparison.OrdinalIgnoreCase)))
            .Select(c => c.CanonicalName)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static bool ReplaceConflictCandidate(IList<string> candidates, string oldFullName, string newFullName)
    {
        var changed = false;
        for (var i = candidates.Count - 1; i >= 0; i--)
        {
            if (!string.Equals(candidates[i], oldFullName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (candidates.Any(c => !string.Equals(c, oldFullName, StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals(c, newFullName, StringComparison.OrdinalIgnoreCase)))
            {
                candidates.RemoveAt(i);
            }
            else
            {
                candidates[i] = newFullName;
            }
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Imports selected categories from a parsed Category List PDF report atomically (all-or-nothing).
    /// Existing categories, assignments, aliases, and amount lists are never overwritten or deleted.
    /// New categories start unlinked with an empty amount list of their own.
    /// </summary>
    public PdfCategoryImportSummary ImportCategoriesFromPdf(
        ParsedPdfCategoryReport report,
        IEnumerable<string> selectedFullPaths)
    {
        if (report == null)
        {
            throw new ArgumentNullException(nameof(report));
        }

        var selectedSet = (selectedFullPaths ?? [])
            .Select(CategoryDefinition.NormalizePathForComparison)
            .Where(s => s.Length > 0)
            .ToHashSet(StringComparer.Ordinal);

        // Include any new ancestor paths required by selected subcategories.
        var expandedSelected = new HashSet<string>(selectedSet, StringComparer.Ordinal);
        foreach (var entry in report.Entries.Where(e => e.IsImportable))
        {
            var norm = CategoryDefinition.NormalizePathForComparison(entry.FullPath);
            if (!selectedSet.Contains(norm))
            {
                continue;
            }

            var parentPath = entry.ParentPath;
            while (!string.IsNullOrWhiteSpace(parentPath))
            {
                expandedSelected.Add(CategoryDefinition.NormalizePathForComparison(parentPath));
                var (nextParent, _) = CategoryDefinition.SplitFullName(parentPath);
                parentPath = nextParent;
            }
        }

        // Build a working copy of categories so saving is strictly all-or-nothing.
        var workingCategories = Store.Categories.ToList();
        var existingNormalized = workingCategories
            .Select(c => CategoryDefinition.NormalizePathForComparison(c.FullName))
            .ToHashSet(StringComparer.Ordinal);
        existingNormalized.Add(CategoryDefinition.NormalizePathForComparison(CategoryDefinition.UnknownCategoryName));

        var addedPaths = new List<string>();
        var alreadyExistingCount = 0;

        foreach (var entry in report.Entries)
        {
            if (!entry.IsImportable)
            {
                continue;
            }

            var normalized = CategoryDefinition.NormalizePathForComparison(entry.FullPath);
            if (existingNormalized.Contains(normalized))
            {
                alreadyExistingCount++;
                continue;
            }

            if (!expandedSelected.Contains(normalized))
            {
                continue;
            }

            var (parent, name) = CategoryDefinition.SplitFullName(entry.FullPath);
            workingCategories.Add(new CategoryDefinition
            {
                Parent = parent,
                Name = name,
                AmountValues = [],
                IsSystem = false
            });
            existingNormalized.Add(normalized);
            addedPaths.Add(entry.FullPath);
        }

        if (addedPaths.Count > 0)
        {
            // Persist a staged copy first; only mutate in-memory Store if writing succeeds.
            var stagedStore = new AppDataStore
            {
                SchemaVersion = Store.SchemaVersion,
                Categories = workingCategories,
                Companies = Store.Companies,
                Abbreviations = Store.Abbreviations
            };

            _storageService.SaveData(stagedStore);
            Store.Categories = workingCategories;
        }

        return new PdfCategoryImportSummary
        {
            TotalEntriesInPdf = report.TotalEntryCount,
            ExcludedByTypeCount = report.ExcludedByTypeCount,
            SkippedExcludedParentCount = report.SkippedExcludedParentCount,
            AlreadyExistingCount = alreadyExistingCount,
            AddedCategoryPaths = addedPaths
        };
    }

    private static bool HasEmptyPathSegment(string path)
        => path.Split(':').Any(seg => string.IsNullOrWhiteSpace(seg));

    private static bool RemoveConflictCandidate(IList<string> candidates, string oldFullName)
    {
        var changed = false;
        for (var i = candidates.Count - 1; i >= 0; i--)
        {
            if (string.Equals(candidates[i], oldFullName, StringComparison.OrdinalIgnoreCase))
            {
                candidates.RemoveAt(i);
                changed = true;
            }
        }

        return changed;
    }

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
