using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Normalises bank transaction company names by stripping terminal prefixes, payment processor
/// suffixes, legal forms, store numbers, common Dutch branch/location tokens, punctuation,
/// casing, extra spaces, and expanding known abbreviations (e.g. "AH" -> "albert heijn").
/// </summary>
public sealed partial class CompanyNameNormalizer
{
    private readonly Dictionary<string, string> _abbreviations;

    private static readonly string[] TerminalPrefixes =
    [
        "ccv*", "bck*", "nyx*", "sumup *", "zettle_*", "iz *"
    ];

    private static readonly string[] NoiseTokens =
    [
        "eindhoven", "einhoven", "eindhov", "eindho",
        "utrecht", "amsterdam", "rotterdam", "breda", "tilburg",
        "leenderweg", "tongelresestraat", "heezerweg", "cath",
        "nederland", "benelux", "europe",
        "bv", "nv", "vof", "sarl", "sca", "gmbh", "ltd", "inc", "en", "co", "zb"
    ];

    private static readonly string[] DutchStreetSuffixes =
    [
        "straat", "weg", "laan", "plein", "dijk", "gracht", "kade", "singel", "seind", "eind"
    ];

    private static readonly HashSet<string> NoiseTokenSet = new(NoiseTokens, StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\s+via\s+.+$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PaymentProcessorSuffixRegex();

    [GeneratedRegex(@"^\s*[a-z]{2}\d{3,}\s*[-:]\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StoreCodePrefixRegex();

    [GeneratedRegex(@"\b[bB]\.[vV]\.|\b[nN]\.[vV]\.|\b[vV]\.[oO]\.[fF]\.|\b[hH]\.[cC]ath\.", RegexOptions.Compiled)]
    private static partial Regex DottedLegalFormRegex();

    [GeneratedRegex(@"[^\p{L}\p{N}\s]", RegexOptions.Compiled)]
    private static partial Regex NonAlphanumericRegex();

    [GeneratedRegex(@"\d+", RegexOptions.Compiled)]
    private static partial Regex DigitsRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();

    public CompanyNameNormalizer(Dictionary<string, string>? abbreviations = null)
    {
        _abbreviations = abbreviations != null
            ? new Dictionary<string, string>(abbreviations, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ah"] = "albert heijn"
            };
    }

    public string Normalize(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        var text = rawName.Trim();

        // Remove known payment terminal prefixes (e.g. "CCV*", "BCK*", "NYX*")
        foreach (var prefix in TerminalPrefixes)
        {
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                text = text[prefix.Length..].Trim();
            }
        }

        // Remove store-code prefixes like "NL0143 - H&M"
        text = StoreCodePrefixRegex().Replace(text, string.Empty);

        // Remove payment processor suffixes like "via Stichting Mollie Payments"
        text = PaymentProcessorSuffixRegex().Replace(text, string.Empty);

        // Remove dotted legal forms ("B.V.", "N.V.", "V.O.F.") and branch abbreviations ("H.Cath.")
        text = DottedLegalFormRegex().Replace(text, " ");

        // Remove diacritics (e.g. "é" -> "e", "ë" -> "e")
        text = RemoveDiacritics(text);

        // Lowercase and replace punctuation with spaces
        text = text.ToLowerInvariant();
        text = NonAlphanumericRegex().Replace(text, " ");

        // Remove digits (store numbers, branch numbers, e.g. 1626, 8563, 047, 609)
        text = DigitsRegex().Replace(text, " ");

        // Collapse whitespace and tokenize
        var rawTokens = WhitespaceRegex().Split(text.Trim())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .ToList();

        var expandedTokens = new List<string>();
        foreach (var token in rawTokens)
        {
            if (_abbreviations.TryGetValue(token, out var expansion))
            {
                if (!string.IsNullOrWhiteSpace(expansion))
                {
                    expandedTokens.AddRange(expansion.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
                }
                continue;
            }

            if (NoiseTokenSet.Contains(token))
            {
                continue;
            }

            if (expandedTokens.Count > 0 && IsDutchStreetName(token))
            {
                continue;
            }

            expandedTokens.Add(token);
        }

        // Drop common leading Dutch article "de" when there are remaining tokens
        if (expandedTokens.Count > 1 && expandedTokens[0] == "de")
        {
            expandedTokens.RemoveAt(0);
        }

        // Deduplicate consecutive repeated words ("gall gall" -> "gall", "eindhoven eindhoven" -> "eindhoven")
        var deduped = new List<string>();
        foreach (var token in expandedTokens)
        {
            if (deduped.Count == 0 || !string.Equals(deduped[^1], token, StringComparison.Ordinal))
            {
                deduped.Add(token);
            }
        }

        var result = string.Join(" ", deduped).Trim();

        // Fallback if stripping noise/digits emptied the whole name
        if (string.IsNullOrEmpty(result))
        {
            result = WhitespaceRegex().Replace(NonAlphanumericRegex().Replace(rawName.ToLowerInvariant(), " "), " ").Trim();
        }

        return result;
    }

    private static string RemoveDiacritics(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static bool IsDutchStreetName(string token)
    {
        if (token.Length < 7)
        {
            return false;
        }

        foreach (var suffix in DutchStreetSuffixes)
        {
            if (token.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
