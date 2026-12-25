using System.Text.Json;
using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Performs user-initiated internet searches using strictly the company name.
/// Queries public DuckDuckGo Instant Answer and Wikipedia APIs without sending any
/// financial information. Proposes an existing category with confidence, or "?" on failure.
/// </summary>
public sealed class OnlineCompanyLookupService : IOnlineCompanyLookupService
{
    private readonly HttpClient _httpClient;

    private static readonly (string CategoryHint, string[] Keywords)[] CategoryKeywordMap =
    [
        ("food:supermarket", ["supermarket", "grocery", "groceries", "supermarkt", "bakker", "slager", "winkelketen", "food retail", "discount retailer", "liquor", "slijterij", "coffee", "tea", "koffie", "thee"]),
        ("food:cantine", ["catering", "canteen", "kantine", "vending", "restaurant", "cafe", "lunch"]),
        ("hygiene:drogist", ["drugstore", "drogisterij", "cosmetics", "perfume", "parfumerie", "skincare", "pharmacy", "health and beauty", "cosmetica", "huidverzorging"]),
        ("hygiene:haircut", ["hair", "salon", "barber", "kapper", "kapsalon", "hairdresser"]),
        ("clothes", ["clothing", "fashion", "apparel", "shoes", "shoe", "kleding", "mode", "schoenen", "department store", "warenhuis", "lingerie", "footwear", "textile"]),
        ("clothes:jewellery", ["jewelry", "jewellery", "juwelier", "watch", "watches", "sieraden"]),
        ("house:repair", ["hardware", "diy", "bouwmarkt", "home improvement", "tools", "garden center", "tuincentrum"]),
        ("house:kitchen", ["household", "kitchen", "huishoud", "keuken", "tableware"]),
        ("house:small stuff", ["discount store", "e-commerce", "online marketplace", "retail", "variety store", "general merchandise", "webshop"]),
        ("house:energy", ["energy", "electricity", "natural gas", "energie", "stroom", "renewable energy", "utility"]),
        ("house:water", ["water supply", "drinking water", "waterbedrijf", "drinkwater"]),
        ("house:tax", ["municipality", "gemeente", "tax", "belasting"]),
        ("sport:basicfit", ["fitness", "gym", "sportschool", "health club"]),
        ("sport:waterpolo", ["swimming", "zwembad", "zwemsport", "water polo", "waterpolo", "aquatics"]),
        ("sport:pilates", ["pilates", "yoga", "studio"]),
        ("sport:accessories", ["sporting goods", "sportswear", "sportwinkel", "decathlon"]),
        ("travel:trein", ["railway", "rail", "train", "trein", "spoorwegen", "public transport", "openbaar vervoer"]),
        ("phone", ["telecom", "telecommunications", "mobile", "internet service", "isp", "sim-only", "telefoon", "mobiel", "broadband"]),
        ("bank", ["bank", "banking", "financial services", "credit card", "verzekering", "insurance"]),
        ("present", ["florist", "flower", "bloemen", "toy", "toys", "speelgoed", "gift", "gifts", "cadeau"]),
        ("Kancelyaria", ["bookstore", "books", "stationery", "kantoor", "boekwinkel", "kantoorartikelen", "post office", "postkantoor"]),
        ("child", ["laptop", "education", "school", "student"])
    ];

    public OnlineCompanyLookupService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("MoneyManagementDesktop/1.0");
        }
    }

    public async Task<OnlineLookupResult> LookupAsync(
        string companyName,
        IReadOnlyCollection<CategoryDefinition> existingCategories,
        CancellationToken cancellationToken = default)
    {
        // Privacy guarantee: only the sanitized company name string is ever transmitted.
        var query = SanitizeQuery(companyName);
        if (string.IsNullOrWhiteSpace(query))
        {
            return new OnlineLookupResult
            {
                QueryCompanyName = companyName,
                Succeeded = false,
                Summary = "No searchable company name was provided.",
                ProposedCategory = CategoryDefinition.UnknownCategoryName,
                Confidence = 0.0,
                ErrorMessage = "Empty company name."
            };
        }

        var sources = new List<OnlineLookupSource>();
        var summaryParts = new List<string>();
        var errors = new List<string>();

        try
        {
            await QueryDuckDuckGoAsync(query, sources, summaryParts, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            errors.Add($"DuckDuckGo lookup failed: {ex.Message}");
        }

        try
        {
            if (sources.Count == 0 || summaryParts.Count == 0)
            {
                await QueryWikipediaAsync(query, "en", sources, summaryParts, cancellationToken);
            }

            if (sources.Count == 0 || summaryParts.Count == 0)
            {
                await QueryWikipediaAsync(query, "nl", sources, summaryParts, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            errors.Add($"Wikipedia lookup failed: {ex.Message}");
        }

        if (summaryParts.Count == 0 && sources.Count == 0)
        {
            return new OnlineLookupResult
            {
                QueryCompanyName = query,
                Succeeded = false,
                Summary = errors.Count > 0
                    ? "Internet search could not be completed. Proposed category '?' — you can assign a category manually."
                    : $"No useful public information was found for '{query}'. Proposed category '?' — you can assign a category manually.",
                Sources = sources,
                ProposedCategory = CategoryDefinition.UnknownCategoryName,
                Confidence = 0.0,
                ErrorMessage = errors.Count > 0 ? string.Join(" | ", errors) : null
            };
        }

        var combinedText = string.Join(" ", summaryParts.Concat(sources.Select(s => $"{s.Title} {s.Snippet}")));
        var summary = summaryParts.Count > 0
            ? Truncate(summaryParts[0], 450)
            : Truncate(sources[0].Snippet, 450);

        var (proposed, confidence) = ProposeExistingCategory(combinedText, existingCategories);

        return new OnlineLookupResult
        {
            QueryCompanyName = query,
            Succeeded = true,
            Summary = summary,
            Sources = sources.DistinctBy(s => s.Url).Take(5).ToList(),
            ProposedCategory = proposed,
            Confidence = confidence
        };
    }

    /// <summary>
    /// Strips any accidental digits that look like IBANs or long numbers so only the company name is sent.
    /// </summary>
    public static string SanitizeQuery(string rawCompanyName)
    {
        if (string.IsNullOrWhiteSpace(rawCompanyName))
        {
            return string.Empty;
        }

        var trimmed = rawCompanyName.Trim();
        // Keep short branch numbers out? Better: keep human-readable company name words, strip IBAN-like tokens.
        var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !(t.Length >= 10 && t.Any(char.IsDigit) && t.Any(char.IsLetter)));

        return string.Join(" ", tokens).Trim();
    }

    private async Task QueryDuckDuckGoAsync(
        string query,
        List<OnlineLookupSource> sources,
        List<string> summaryParts,
        CancellationToken cancellationToken)
    {
        var encoded = Uri.EscapeDataString(query);
        var url = $"https://api.duckduckgo.com/?q={encoded}&format=json&no_html=1&skip_disambig=1";

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = doc.RootElement;

        if (root.TryGetProperty("AbstractText", out var abstractEl))
        {
            var abstractText = abstractEl.GetString();
            if (!string.IsNullOrWhiteSpace(abstractText))
            {
                summaryParts.Add(abstractText.Trim());
                var sourceUrl = root.TryGetProperty("AbstractURL", out var urlEl) ? urlEl.GetString() ?? string.Empty : string.Empty;
                var heading = root.TryGetProperty("Heading", out var headingEl) ? headingEl.GetString() ?? query : query;
                var sourceName = root.TryGetProperty("AbstractSource", out var srcEl) ? srcEl.GetString() ?? heading : heading;

                sources.Add(new OnlineLookupSource
                {
                    Title = string.IsNullOrWhiteSpace(sourceName) ? heading : $"{heading} ({sourceName})",
                    Url = string.IsNullOrWhiteSpace(sourceUrl) ? "https://duckduckgo.com" : sourceUrl,
                    Snippet = Truncate(abstractText.Trim(), 200)
                });
            }
        }

        if (root.TryGetProperty("RelatedTopics", out var topicsEl) && topicsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var topic in topicsEl.EnumerateArray())
            {
                if (sources.Count >= 3)
                {
                    break;
                }

                if (topic.TryGetProperty("Text", out var textEl) &&
                    topic.TryGetProperty("FirstURL", out var firstUrlEl))
                {
                    var text = textEl.GetString();
                    var firstUrl = firstUrlEl.GetString();
                    if (!string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(firstUrl))
                    {
                        if (summaryParts.Count == 0)
                        {
                            summaryParts.Add(text.Trim());
                        }

                        sources.Add(new OnlineLookupSource
                        {
                            Title = Truncate(text.Trim(), 80),
                            Url = firstUrl,
                            Snippet = Truncate(text.Trim(), 200)
                        });
                    }
                }
            }
        }
    }

    private async Task QueryWikipediaAsync(
        string query,
        string lang,
        List<OnlineLookupSource> sources,
        List<string> summaryParts,
        CancellationToken cancellationToken)
    {
        var encoded = Uri.EscapeDataString(query);
        var url = $"https://{lang}.wikipedia.org/w/api.php?action=query&list=search&srsearch={encoded}&format=json&srlimit=3";

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (!doc.RootElement.TryGetProperty("query", out var queryEl) ||
            !queryEl.TryGetProperty("search", out var searchEl) ||
            searchEl.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in searchEl.EnumerateArray())
        {
            var title = item.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? string.Empty : string.Empty;
            var snippet = item.TryGetProperty("snippet", out var sEl) ? StripSimpleHtml(sEl.GetString() ?? string.Empty) : string.Empty;
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(snippet))
            {
                continue;
            }

            if (summaryParts.Count == 0)
            {
                summaryParts.Add(snippet);
            }

            sources.Add(new OnlineLookupSource
            {
                Title = $"{title} ({lang.ToUpperInvariant()} Wikipedia)",
                Url = $"https://{lang}.wikipedia.org/wiki/{Uri.EscapeDataString(title.Replace(' ', '_'))}",
                Snippet = Truncate(snippet, 200)
            });
        }
    }

    public static (string Category, double Confidence) ProposeExistingCategory(
        string text,
        IReadOnlyCollection<CategoryDefinition> existingCategories)
    {
        if (string.IsNullOrWhiteSpace(text) || existingCategories.Count == 0)
        {
            return (CategoryDefinition.UnknownCategoryName, 0.0);
        }

        var lower = text.ToLowerInvariant();
        var bestCategory = CategoryDefinition.UnknownCategoryName;
        var bestScore = 0;

        foreach (var (hint, keywords) in CategoryKeywordMap)
        {
            var hits = keywords.Count(k => lower.Contains(k, StringComparison.OrdinalIgnoreCase));
            if (hits == 0 || hits <= bestScore)
            {
                continue;
            }

            // Find an existing category matching this hint exactly or by parent prefix
            var match = existingCategories.FirstOrDefault(c =>
                            string.Equals(c.FullName, hint, StringComparison.OrdinalIgnoreCase))
                        ?? existingCategories.FirstOrDefault(c =>
                            c.FullName.StartsWith(hint + ":", StringComparison.OrdinalIgnoreCase))
                        ?? existingCategories.FirstOrDefault(c =>
                            c.Name.Equals(hint, StringComparison.OrdinalIgnoreCase));

            if (match != null)
            {
                bestScore = hits;
                bestCategory = match.FullName;
            }
        }

        if (bestScore == 0)
        {
            return (CategoryDefinition.UnknownCategoryName, 0.0);
        }

        var confidence = bestScore switch
        {
            >= 3 => 0.85,
            2 => 0.70,
            _ => 0.45
        };

        return (bestCategory, confidence);
    }

    private static string StripSimpleHtml(string html)
        => System.Text.RegularExpressions.Regex.Replace(html, "<.*?>", string.Empty)
            .Replace("&quot;", "\"")
            .Replace("&amp;", "&")
            .Replace("&#039;", "'")
            .Trim();

    private static string Truncate(string text, int maxLength)
        => text.Length <= maxLength ? text : text[..(maxLength - 1)].TrimEnd() + "…";
}
