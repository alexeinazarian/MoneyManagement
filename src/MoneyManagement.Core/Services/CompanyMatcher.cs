using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Matches transactions to saved company profiles using strict priority:
///   1. Kenteken (8-char license plate prefix) match
///   2. Exact canonical name or exact alias match
///   3. Normalised name match
///   4. Fuzzy match (marked RequiresConfirmation = true so uncertain matches are never auto-saved)
///   5. Unmatched ("?")
/// Also detects conflicting candidate categories and returns "?" until resolved.
/// </summary>
public sealed class CompanyMatcher
{
    public const double FuzzyMatchThreshold = 0.72;
    public const double ConflictMargin = 0.05;

    private readonly AppDataStore _store;
    private readonly CompanyNameNormalizer _normalizer;

    public CompanyMatcher(AppDataStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _normalizer = new CompanyNameNormalizer(store.Abbreviations);
    }

    public CompanyNameNormalizer Normalizer => _normalizer;

    public MatchResult MatchTransaction(TransactionRecord tx)
    {
        // 1. Kenteken prefix match across candidate fields (exact C behaviour: first 8 chars of token)
        foreach (var candidate in tx.MatchCandidates)
        {
            var kentekenMatch = FindKentekenMatch(candidate);
            if (kentekenMatch != null)
            {
                tx.MatchedKenteken = kentekenMatch.Value.Prefix;
                return BuildProfileResult(
                    kentekenMatch.Value.Profile,
                    MatchKind.KentekenMatch,
                    1.0,
                    $"Matched license plate (kenteken) '{kentekenMatch.Value.Prefix}'",
                    requiresConfirmation: false);
            }
        }

        // 2. Match by primary company name
        var result = MatchCompanyName(tx.OriginalCompanyName);
        if (result.Kind != MatchKind.Unmatched)
        {
            return result;
        }

        // 3. Fallback: check secondary candidate fields for exact/alias matches only
        foreach (var candidate in tx.MatchCandidates)
        {
            if (string.Equals(candidate, tx.OriginalCompanyName, StringComparison.Ordinal))
            {
                continue;
            }

            var exact = FindExactOrAliasMatch(candidate);
            if (exact != null)
            {
                return BuildProfileResult(
                    exact.Value.Profile,
                    exact.Value.IsCanonical ? MatchKind.ExactMatch : MatchKind.AliasMatch,
                    1.0,
                    $"Matched '{candidate}' in transaction details",
                    requiresConfirmation: false);
            }
        }

        return result;
    }

    public MatchResult MatchCompanyName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return new MatchResult
            {
                Kind = MatchKind.Unmatched,
                ProposedCategory = CategoryDefinition.UnknownCategoryName,
                Explanation = "Empty company name"
            };
        }

        // 1. Exact canonical name or saved alias match
        var exactMatch = FindExactOrAliasMatch(rawName);
        if (exactMatch != null)
        {
            var kind = exactMatch.Value.IsCanonical ? MatchKind.ExactMatch : MatchKind.AliasMatch;
            var reason = exactMatch.Value.IsCanonical
                ? $"Exact match to '{exactMatch.Value.Profile.CanonicalName}'"
                : $"Matched saved alias '{exactMatch.Value.MatchedAlias}' of '{exactMatch.Value.Profile.CanonicalName}'";

            return BuildProfileResult(exactMatch.Value.Profile, kind, 1.0, reason, requiresConfirmation: false);
        }

        // 2. Normalised match (store numbers, branch/locations, abbreviations, punctuation, etc.)
        var normalized = _normalizer.Normalize(rawName);
        if (!string.IsNullOrEmpty(normalized))
        {
            var normalizedMatches = _store.Companies
                .Where(c => string.Equals(GetProfileNormalized(c), normalized, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (normalizedMatches.Count == 1)
            {
                return BuildProfileResult(
                    normalizedMatches[0],
                    MatchKind.NormalizedMatch,
                    0.95,
                    $"Normalised '{rawName}' → '{normalized}' matched '{normalizedMatches[0].CanonicalName}'",
                    requiresConfirmation: false);
            }

            if (normalizedMatches.Count > 1)
            {
                var distinctCategories = normalizedMatches
                    .SelectMany(p => p.HasConflict ? p.ConflictCandidates : [p.AssignedCategory])
                    .Where(cat => !string.Equals(cat, CategoryDefinition.UnknownCategoryName, StringComparison.Ordinal))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (distinctCategories.Count > 1)
                {
                    return new MatchResult
                    {
                        Kind = MatchKind.Conflict,
                        ProposedCategory = CategoryDefinition.UnknownCategoryName,
                        Confidence = 0.0,
                        ConflictCandidates = distinctCategories,
                        RequiresConfirmation = true,
                        Explanation = $"Conflict: '{normalized}' matches multiple categories ({string.Join(", ", distinctCategories)})"
                    };
                }

                return BuildProfileResult(
                    normalizedMatches[0],
                    MatchKind.NormalizedMatch,
                    0.95,
                    $"Normalised '{rawName}' → '{normalized}' matched '{normalizedMatches[0].CanonicalName}'",
                    requiresConfirmation: false);
            }
        }

        // 3. Fuzzy match (never permanently saved without user confirmation)
        if (!string.IsNullOrEmpty(normalized))
        {
            var scored = new List<(CompanyProfile Profile, double Score)>();
            foreach (var profile in _store.Companies)
            {
                var profileNorm = GetProfileNormalized(profile);
                if (string.IsNullOrEmpty(profileNorm))
                {
                    continue;
                }

                var bestScore = ComputeSimilarity(normalized, profileNorm);
                foreach (var alias in profile.Aliases)
                {
                    var aliasNorm = _normalizer.Normalize(alias);
                    if (!string.IsNullOrEmpty(aliasNorm))
                    {
                        var aliasScore = ComputeSimilarity(normalized, aliasNorm);
                        if (aliasScore > bestScore)
                        {
                            bestScore = aliasScore;
                        }
                    }
                }

                if (bestScore >= FuzzyMatchThreshold)
                {
                    scored.Add((profile, bestScore));
                }
            }

            if (scored.Count > 0)
            {
                scored.Sort((a, b) => b.Score.CompareTo(a.Score));
                var top = scored[0];

                // Check for close conflict between different categories
                var closeDifferentCategories = scored
                    .Where(s => top.Score - s.Score <= ConflictMargin)
                    .SelectMany(s => s.Profile.HasConflict ? s.Profile.ConflictCandidates : [s.Profile.AssignedCategory])
                    .Where(cat => !string.Equals(cat, CategoryDefinition.UnknownCategoryName, StringComparison.Ordinal))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (closeDifferentCategories.Count > 1)
                {
                    return new MatchResult
                    {
                        Kind = MatchKind.Conflict,
                        ProposedCategory = CategoryDefinition.UnknownCategoryName,
                        Confidence = top.Score,
                        ConflictCandidates = closeDifferentCategories,
                        RequiresConfirmation = true,
                        Explanation = $"Conflicting fuzzy matches ({string.Join(", ", closeDifferentCategories)}); please choose"
                    };
                }

                return BuildProfileResult(
                    top.Profile,
                    MatchKind.FuzzyMatch,
                    top.Score,
                    $"Fuzzy match to '{top.Profile.CanonicalName}' ({top.Score:P0}) — confirm to remember alias",
                    requiresConfirmation: true);
            }
        }

        return new MatchResult
        {
            Kind = MatchKind.Unmatched,
            ProposedCategory = CategoryDefinition.UnknownCategoryName,
            Confidence = 0.0,
            Explanation = "Unknown company — assign a category or search online"
        };
    }

    private (CompanyProfile Profile, bool IsCanonical, string MatchedAlias)? FindExactOrAliasMatch(string rawName)
    {
        var trimmed = rawName.Trim();

        foreach (var profile in _store.Companies)
        {
            if (string.Equals(profile.CanonicalName.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return (profile, true, profile.CanonicalName);
            }
        }

        foreach (var profile in _store.Companies)
        {
            foreach (var alias in profile.Aliases)
            {
                if (string.Equals(alias.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return (profile, false, alias);
                }
            }
        }

        return null;
    }

    private (CompanyProfile Profile, string Prefix)? FindKentekenMatch(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        var trimmed = candidate.Trim();
        var head = trimmed.Length >= 8 ? trimmed[..8] : trimmed;

        foreach (var profile in _store.Companies)
        {
            foreach (var prefix in profile.KentekenPrefixes)
            {
                if (string.IsNullOrWhiteSpace(prefix))
                {
                    continue;
                }

                if (string.Equals(head, prefix, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return (profile, prefix);
                }
            }
        }

        return null;
    }

    private static MatchResult BuildProfileResult(
        CompanyProfile profile,
        MatchKind kind,
        double confidence,
        string explanation,
        bool requiresConfirmation)
    {
        if (profile.HasConflict)
        {
            return new MatchResult
            {
                Kind = MatchKind.Conflict,
                MatchedProfile = profile,
                ProposedCategory = CategoryDefinition.UnknownCategoryName,
                Confidence = confidence,
                ConflictCandidates = profile.ConflictCandidates.ToList(),
                RequiresConfirmation = true,
                Explanation = $"Conflict for '{profile.CanonicalName}': choose from {string.Join(", ", profile.ConflictCandidates)}"
            };
        }

        return new MatchResult
        {
            Kind = kind,
            MatchedProfile = profile,
            ProposedCategory = string.IsNullOrWhiteSpace(profile.AssignedCategory)
                ? CategoryDefinition.UnknownCategoryName
                : profile.AssignedCategory,
            Confidence = confidence,
            RequiresConfirmation = requiresConfirmation,
            Explanation = explanation
        };
    }

    private string GetProfileNormalized(CompanyProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.NormalizedName))
        {
            return profile.NormalizedName;
        }

        return _normalizer.Normalize(profile.CanonicalName);
    }

    public static double ComputeSimilarity(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return 0.0;
        }

        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return 1.0;
        }

        var lev = ComputeNormalizedLevenshtein(a, b);
        var tok = ComputeTokenSimilarity(a, b);
        return Math.Max(lev, tok);
    }

    private static double ComputeNormalizedLevenshtein(string a, string b)
    {
        var n = a.Length;
        var m = b.Length;
        var prev = new int[m + 1];
        var curr = new int[m + 1];

        for (var j = 0; j <= m; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= n; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= m; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(curr[j - 1] + 1, prev[j] + 1),
                    prev[j - 1] + cost);
            }

            (prev, curr) = (curr, prev);
        }

        var maxLen = Math.Max(n, m);
        return maxLen == 0 ? 1.0 : 1.0 - (double)prev[m] / maxLen;
    }

    private static double ComputeTokenSimilarity(string a, string b)
    {
        var tokensA = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tokensB = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (tokensA.Count == 0 || tokensB.Count == 0)
        {
            return 0.0;
        }

        var intersection = tokensA.Intersect(tokensB, StringComparer.OrdinalIgnoreCase).Count();
        if (intersection == 0)
        {
            return 0.0;
        }

        // Blend Jaccard with Dice/containment so e.g. "albert heijn" matches "albert heijn xl"
        // without aggressively matching single generic words.
        var union = tokensA.Union(tokensB, StringComparer.OrdinalIgnoreCase).Count();
        var jaccard = (double)intersection / union;
        var minCount = Math.Min(tokensA.Count, tokensB.Count);
        var containment = (double)intersection / minCount;

        return minCount >= 2 ? Math.Max(jaccard, containment * 0.85) : jaccard;
    }
}
