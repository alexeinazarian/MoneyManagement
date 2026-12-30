using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Parses Quicken-style multi-page "Category List" PDF reports using word bounding-box positions.
/// Dynamically detects column headings ("Category", "Hide", "Type", "Tax Line Item") on each page,
/// clusters Category X offsets to determine indentation levels, preserves hierarchy across page
/// breaks, and filters strictly by Type ("Personal Expense" or "Personal Income").
/// Reads PDF files strictly locally without network access.
/// </summary>
public sealed class CategoryListPdfParser
{
    public const string PersonalExpenseType = "Personal Expense";
    public const string PersonalIncomeType = "Personal Income";

    private const double RowVerticalTolerance = 4.0;
    private const double ColumnBoundaryMargin = 4.0;
    private const double IndentClusterTolerance = 2.5;

    private sealed record PageColumnLayout(
        double HeaderY,
        double CategoryLeft,
        double HideOrTypeLeft,
        double TypeLeft,
        double? TaxLeft);

    private sealed record RawRow(
        int PageNumber,
        string CategoryText,
        double CategoryLeft,
        string TypeText);

    public ParsedPdfCategoryReport ParseFile(string pdfPath)
    {
        if (string.IsNullOrWhiteSpace(pdfPath))
        {
            throw new PdfImportException("No PDF file path was specified.");
        }

        if (!File.Exists(pdfPath))
        {
            throw new PdfImportException($"The PDF file could not be found:\n{pdfPath}");
        }

        try
        {
            using var stream = File.OpenRead(pdfPath);
            return ParseStream(stream);
        }
        catch (PdfImportException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PdfImportException($"The PDF file could not be opened:\n{pdfPath}\n\n{ex.Message}", ex);
        }
        catch (Exception ex)
        {
            throw new PdfImportException($"The selected file is not a valid readable PDF:\n{pdfPath}\n\n{ex.Message}", ex);
        }
    }

    public ParsedPdfCategoryReport ParseStream(Stream pdfStream)
    {
        if (pdfStream == null)
        {
            throw new ArgumentNullException(nameof(pdfStream));
        }

        PdfDocument document;
        try
        {
            document = PdfDocument.Open(pdfStream);
        }
        catch (Exception ex)
        {
            throw new PdfImportException($"The selected file is not a valid PDF.\n\n{ex.Message}", ex);
        }

        using (document)
        {
            var foundCategoryListTitle = false;
            var foundColumnHeaders = false;
            var rawRows = new List<RawRow>();

            foreach (var page in document.GetPages())
            {
                var words = page.GetWords().ToList();
                if (words.Count == 0)
                {
                    continue;
                }

                var lines = GroupWordsIntoLines(words);

                // Check for report title "Category List"
                if (lines.Any(l =>
                    {
                        var text = JoinWords(l.Words);
                        return text.Contains("Category List", StringComparison.OrdinalIgnoreCase);
                    }))
                {
                    foundCategoryListTitle = true;
                }

                var layout = DetectColumnLayout(lines);
                if (layout == null)
                {
                    continue;
                }

                foundColumnHeaders = true;

                foreach (var line in lines)
                {
                    // Skip title, metadata header, column headings, and anything above/on the header line.
                    if (line.BaselineY >= layout.HeaderY - 2.0)
                    {
                        continue;
                    }

                    // Skip obvious page footer lines (e.g. "Page 2").
                    var fullLineText = JoinWords(line.Words);
                    if (IsPageFooter(fullLineText))
                    {
                        continue;
                    }

                    var categoryWords = new List<Word>();
                    var typeWords = new List<Word>();

                    foreach (var word in line.Words)
                    {
                        var left = word.BoundingBox.Left;

                        // Ignore Hide-column markers printed left of the Category column (e.g. "T").
                        if (left < layout.CategoryLeft - ColumnBoundaryMargin)
                        {
                            continue;
                        }

                        // Category column: between Category header and Hide (or Type) header.
                        if (left < layout.HideOrTypeLeft - ColumnBoundaryMargin)
                        {
                            categoryWords.Add(word);
                            continue;
                        }

                        // Ignore anything between Hide and Type headers.
                        if (left < layout.TypeLeft - ColumnBoundaryMargin)
                        {
                            continue;
                        }

                        // Type column: from Type header up to Tax Line Item header (if present).
                        if (!layout.TaxLeft.HasValue || left < layout.TaxLeft.Value - ColumnBoundaryMargin)
                        {
                            typeWords.Add(word);
                        }

                        // Tax Line Item column is ignored completely.
                    }

                    if (categoryWords.Count == 0)
                    {
                        continue;
                    }

                    var orderedCatWords = categoryWords.OrderBy(w => w.BoundingBox.Left).ToList();
                    var categoryText = JoinWords(orderedCatWords);
                    var typeText = JoinWords(typeWords.OrderBy(w => w.BoundingBox.Left).ToList());

                    if (string.IsNullOrWhiteSpace(categoryText) || string.IsNullOrWhiteSpace(typeText))
                    {
                        continue;
                    }

                    rawRows.Add(new RawRow(
                        PageNumber: page.Number,
                        CategoryText: categoryText,
                        CategoryLeft: orderedCatWords[0].BoundingBox.Left,
                        TypeText: typeText));
                }
            }

            if (!foundCategoryListTitle || !foundColumnHeaders)
            {
                throw new PdfImportException(
                    "The selected PDF does not look like a 'Category List' report " +
                    "(missing the 'Category List' title or the 'Category' / 'Type' column headings).");
            }

            if (rawRows.Count == 0)
            {
                throw new PdfImportException(
                    "No readable category entries were found in the selected PDF.");
            }

            var indentLevels = BuildIndentClusters(rawRows.Select(r => r.CategoryLeft));
            var entries = BuildHierarchy(rawRows, indentLevels);

            if (!entries.Any(e => e.HasImportableType))
            {
                throw new PdfImportException(
                    $"Found {entries.Count} entry/entries in the PDF, but none have Type '{PersonalExpenseType}' or '{PersonalIncomeType}'.");
            }

            return new ParsedPdfCategoryReport
            {
                PageCount = document.NumberOfPages,
                Entries = entries
            };
        }
    }

    private sealed record TextLine(double BaselineY, List<Word> Words);

    private static List<TextLine> GroupWordsIntoLines(List<Word> words)
    {
        // Order top-to-bottom (higher PDF Y first), then cluster words whose vertical bottom
        // sits within RowVerticalTolerance so minor font metric differences (e.g. "x" vs
        // "Personal Expense" at page bottom) remain on the same row.
        var sorted = words
            .OrderByDescending(w => w.BoundingBox.Bottom)
            .ThenBy(w => w.BoundingBox.Left)
            .ToList();

        var lines = new List<TextLine>();
        foreach (var word in sorted)
        {
            var y = word.BoundingBox.Bottom;
            var match = lines.FirstOrDefault(l => Math.Abs(l.BaselineY - y) <= RowVerticalTolerance);
            if (match != null)
            {
                match.Words.Add(word);
            }
            else
            {
                lines.Add(new TextLine(y, [word]));
            }
        }

        foreach (var line in lines)
        {
            line.Words.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
        }

        return lines.OrderByDescending(l => l.BaselineY).ToList();
    }

    private static PageColumnLayout? DetectColumnLayout(List<TextLine> lines)
    {
        foreach (var line in lines)
        {
            var categoryWord = line.Words.FirstOrDefault(w =>
                string.Equals(w.Text, "Category", StringComparison.OrdinalIgnoreCase));
            var typeWord = line.Words.FirstOrDefault(w =>
                string.Equals(w.Text, "Type", StringComparison.OrdinalIgnoreCase));

            if (categoryWord == null || typeWord == null || typeWord.BoundingBox.Left <= categoryWord.BoundingBox.Left)
            {
                continue;
            }

            var hideWord = line.Words.FirstOrDefault(w =>
                string.Equals(w.Text, "Hide", StringComparison.OrdinalIgnoreCase) &&
                w.BoundingBox.Left > categoryWord.BoundingBox.Left &&
                w.BoundingBox.Left < typeWord.BoundingBox.Left);

            var taxWord = line.Words.FirstOrDefault(w =>
                string.Equals(w.Text, "Tax", StringComparison.OrdinalIgnoreCase) &&
                w.BoundingBox.Left > typeWord.BoundingBox.Left);

            return new PageColumnLayout(
                HeaderY: line.BaselineY,
                CategoryLeft: categoryWord.BoundingBox.Left,
                HideOrTypeLeft: hideWord?.BoundingBox.Left ?? typeWord.BoundingBox.Left,
                TypeLeft: typeWord.BoundingBox.Left,
                TaxLeft: taxWord?.BoundingBox.Left);
        }

        return null;
    }

    private static List<double> BuildIndentClusters(IEnumerable<double> xPositions)
    {
        var sorted = xPositions.OrderBy(x => x).ToList();
        var clusters = new List<(double Sum, int Count)>();

        foreach (var x in sorted)
        {
            if (clusters.Count == 0)
            {
                clusters.Add((x, 1));
                continue;
            }

            var last = clusters[^1];
            var center = last.Sum / last.Count;
            if (Math.Abs(x - center) <= IndentClusterTolerance)
            {
                clusters[^1] = (last.Sum + x, last.Count + 1);
            }
            else
            {
                clusters.Add((x, 1));
            }
        }

        return clusters.Select(c => c.Sum / c.Count).ToList();
    }

    private static int DetermineLevel(double categoryLeft, List<double> indentLevels)
    {
        var bestIndex = 0;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < indentLevels.Count; i++)
        {
            var dist = Math.Abs(categoryLeft - indentLevels[i]);
            if (dist < bestDistance)
            {
                bestDistance = dist;
                bestIndex = i;
            }
        }

        return bestIndex;
    }

    private static List<ParsedPdfCategoryEntry> BuildHierarchy(List<RawRow> rawRows, List<double> indentLevels)
    {
        var entries = new List<ParsedPdfCategoryEntry>(rawRows.Count);
        var stack = new List<(string Name, string FullPath, bool HasImportableType)>();

        foreach (var row in rawRows)
        {
            var level = DetermineLevel(row.CategoryLeft, indentLevels);

            // Clamp level so unexpected indentation jumps cannot crash; never reset stack across pages.
            if (level > stack.Count)
            {
                level = stack.Count;
            }

            while (stack.Count > level)
            {
                stack.RemoveAt(stack.Count - 1);
            }

            var parentPath = stack.Count > 0 ? stack[^1].FullPath : null;
            var fullPath = parentPath == null ? row.CategoryText : $"{parentPath}:{row.CategoryText}";

            var hasImportableType =
                string.Equals(row.TypeText, PersonalExpenseType, StringComparison.Ordinal) ||
                string.Equals(row.TypeText, PersonalIncomeType, StringComparison.Ordinal);

            var excludedAncestor = stack.FirstOrDefault(a => !a.HasImportableType);
            var hasExcludedParent = hasImportableType && excludedAncestor != default;

            entries.Add(new ParsedPdfCategoryEntry
            {
                Name = row.CategoryText,
                FullPath = fullPath,
                ParentPath = parentPath,
                Level = level,
                Type = row.TypeText,
                HasImportableType = hasImportableType,
                HasExcludedParent = hasExcludedParent,
                ExcludedParentPath = hasExcludedParent ? excludedAncestor.FullPath : null,
                PageNumber = row.PageNumber
            });

            stack.Add((row.CategoryText, fullPath, hasImportableType));
        }

        return entries;
    }

    private static string JoinWords(List<Word> words)
        => string.Join(' ', words.Select(w => w.Text.Trim()).Where(t => t.Length > 0));

    private static bool IsPageFooter(string text)
        => text.StartsWith("Page ", StringComparison.OrdinalIgnoreCase) &&
           text.Length <= 12 &&
           text[5..].Trim().All(char.IsDigit);
}
