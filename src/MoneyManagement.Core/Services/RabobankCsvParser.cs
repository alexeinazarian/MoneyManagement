using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Raised when a CSV file cannot be read or contains invalid/malformed data.
/// </summary>
public sealed class CsvImportException : Exception
{
    public CsvImportException(string message) : base(message) { }
    public CsvImportException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// RFC-4180 CSV parser tailored to Rabobank CSV exports (matching the original C converter).
/// Supports UTF-8 (with or without BOM) and automatically falls back to Windows-1252.
/// Supports both headered and headerless Rabobank CSV files, Dutch decimal commas,
/// and preserves exact transaction order and count.
/// </summary>
public sealed partial class RabobankCsvParser
{
    private static readonly Encoding Utf8Strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    [GeneratedRegex(@"^[A-Z]{2}\d{2}[A-Z0-9]{10,30}$", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex IbanRegex();

    [GeneratedRegex(@"^\s*([+-]?\d+)(?:[,.](\d+))?\s*$", RegexOptions.Compiled)]
    private static partial Regex AmountRegex();

    static RabobankCsvParser()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public List<TransactionRecord> ParseFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new CsvImportException("No CSV file path was specified.");
        }

        if (!File.Exists(filePath))
        {
            throw new CsvImportException($"The CSV file could not be found:\n{filePath}");
        }

        string content;
        try
        {
            content = ReadTextWithEncodingDetection(filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CsvImportException($"The CSV file could not be read:\n{filePath}\n\n{ex.Message}", ex);
        }

        return ParseContent(content);
    }

    public List<TransactionRecord> ParseContent(string csvContent)
    {
        if (string.IsNullOrWhiteSpace(csvContent))
        {
            throw new CsvImportException("The selected CSV file is empty.");
        }

        var rows = ParseRfc4180(csvContent);
        if (rows.Count == 0)
        {
            throw new CsvImportException("The selected CSV file contains no rows.");
        }

        var firstRow = rows[0].Fields;
        var hasHeader = LooksLikeHeader(firstRow);
        var columnMap = hasHeader ? BuildHeaderColumnMap(firstRow) : BuildDefaultRabobankColumnMap();
        var startIndex = hasHeader ? 1 : 0;

        if (hasHeader && !columnMap.ContainsKey("datum") && !columnMap.ContainsKey("bedrag"))
        {
            throw new CsvImportException(
                "Invalid CSV header: expected Rabobank columns including 'Datum' and 'Bedrag'.");
        }

        var transactions = new List<TransactionRecord>();
        for (var i = startIndex; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Fields.Length == 0 || row.Fields.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var account = GetField(row.Fields, columnMap, "iban", 0);
            if (!hasHeader && !IbanRegex().IsMatch(account))
            {
                // Matches original C behaviour of skipping non-transaction/metadata lines
                // when no header row is present.
                continue;
            }

            if (row.Fields.Length < 8)
            {
                throw new CsvImportException(
                    $"Malformed transaction on line {row.LineNumber}: expected at least 8 CSV columns, found {row.Fields.Length}.");
            }

            var rawDate = GetField(row.Fields, columnMap, "datum", 4);
            if (!TryParseDate(rawDate, out var parsedDate))
            {
                throw new CsvImportException(
                    $"Malformed date '{rawDate}' on line {row.LineNumber}. Expected format YYYY-MM-DD.");
            }

            var rawAmount = GetField(row.Fields, columnMap, "bedrag", 6);
            if (!TryParseAmount(rawAmount, out var intPart, out var decPart, out var amountValue))
            {
                throw new CsvImportException(
                    $"Malformed amount '{rawAmount}' on line {row.LineNumber}. Expected a numeric value such as -12,34 or +100,00.");
            }

            var counterparty = GetField(row.Fields, columnMap, "naam_tegenpartij", 9);
            var ultimateParty = GetField(row.Fields, columnMap, "naam_uiteindelijke_partij", 10);
            var initiatingParty = GetField(row.Fields, columnMap, "naam_initierende_partij", 11);
            var desc1 = GetField(row.Fields, columnMap, "omschrijving_1", 19);
            var desc2 = GetField(row.Fields, columnMap, "omschrijving_2", 20);
            var desc3 = GetField(row.Fields, columnMap, "omschrijving_3", 21);

            var companyName = FirstNonEmpty(counterparty, ultimateParty, initiatingParty, desc1, desc2, desc3, "Unknown");
            var description = string.Join(" ", new[] { desc1, desc2, desc3 }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();

            var matchCandidates = new List<string>();
            foreach (var candidate in new[] { counterparty, ultimateParty, initiatingParty, desc1, desc2, desc3 })
            {
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    matchCandidates.Add(candidate.Trim());
                }
            }

            transactions.Add(new TransactionRecord
            {
                LineNumber = row.LineNumber,
                Account = account,
                RawDate = rawDate,
                Date = parsedDate,
                RawAmount = rawAmount,
                IntegerPartText = intPart,
                DecimalPartText = decPart,
                Amount = amountValue,
                OriginalCompanyName = companyName,
                Description = description,
                MatchCandidates = matchCandidates,
                RawFields = row.Fields
            });
        }

        if (transactions.Count == 0)
        {
            throw new CsvImportException(
                "No valid Rabobank transactions were found in the CSV file.");
        }

        return transactions;
    }

    public static string ReadTextWithEncodingDetection(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        // Handle UTF-8 BOM explicitly
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        // Handle UTF-16 BOMs
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        // Try strict UTF-8; fall back to Windows-1252 (standard for Dutch bank CSV exports with accented characters)
        try
        {
            return Utf8Strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    public static bool TryParseAmount(string rawAmount, out string integerPartText, out string decimalPartText, out decimal amount)
    {
        integerPartText = string.Empty;
        decimalPartText = "00";
        amount = 0m;

        if (string.IsNullOrWhiteSpace(rawAmount))
        {
            return false;
        }

        var match = AmountRegex().Match(rawAmount);
        if (!match.Success)
        {
            return false;
        }

        integerPartText = match.Groups[1].Value;
        decimalPartText = match.Groups[2].Success ? match.Groups[2].Value : "00";

        var normalized = $"{integerPartText}.{decimalPartText}";
        return decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    public static bool TryParseDate(string rawDate, out DateOnly date)
    {
        var formats = new[] { "yyyy-MM-dd", "yyyy/MM/dd" };
        return DateOnly.TryParseExact(rawDate.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static bool LooksLikeHeader(string[] fields)
    {
        if (fields.Length == 0)
        {
            return false;
        }

        var first = fields[0].Trim();
        if (IbanRegex().IsMatch(first))
        {
            return false;
        }

        return fields.Any(f =>
        {
            var lower = f.Trim().ToLowerInvariant();
            return lower is "iban/bban" or "datum" or "bedrag" or "naam tegenpartij" or "volgnr";
        });
    }

    private static Dictionary<string, int> BuildHeaderColumnMap(string[] header)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Length; i++)
        {
            var name = header[i].Trim().ToLowerInvariant();
            switch (name)
            {
                case "iban/bban":
                    map["iban"] = i;
                    break;
                case "datum":
                    map["datum"] = i;
                    break;
                case "bedrag":
                    map["bedrag"] = i;
                    break;
                case "naam tegenpartij":
                    map["naam_tegenpartij"] = i;
                    break;
                case "naam uiteindelijke partij":
                    map["naam_uiteindelijke_partij"] = i;
                    break;
                case "naam initiërende partij":
                case "naam initierende partij":
                    map["naam_initierende_partij"] = i;
                    break;
                case "omschrijving-1":
                    map["omschrijving_1"] = i;
                    break;
                case "omschrijving-2":
                    map["omschrijving_2"] = i;
                    break;
                case "omschrijving-3":
                    map["omschrijving_3"] = i;
                    break;
            }
        }

        return map;
    }

    private static Dictionary<string, int> BuildDefaultRabobankColumnMap() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["iban"] = 0,
        ["datum"] = 4,
        ["bedrag"] = 6,
        ["naam_tegenpartij"] = 9,
        ["naam_uiteindelijke_partij"] = 10,
        ["naam_initierende_partij"] = 11,
        ["omschrijving_1"] = 19,
        ["omschrijving_2"] = 20,
        ["omschrijving_3"] = 21
    };

    private static string GetField(string[] fields, Dictionary<string, int> map, string key, int fallbackIndex)
    {
        var index = map.TryGetValue(key, out var mapped) ? mapped : fallbackIndex;
        return index >= 0 && index < fields.Length ? fields[index].Trim() : string.Empty;
    }

    private static string FirstNonEmpty(params string[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return string.Empty;
    }

    private sealed record CsvRow(int LineNumber, string[] Fields);

    private static List<CsvRow> ParseRfc4180(string content)
    {
        var rows = new List<CsvRow>();
        var currentFields = new List<string>();
        var currentField = new StringBuilder();
        var inQuotes = false;
        var lineNumber = 1;
        var rowStartLine = 1;
        var fieldHadContent = false;

        for (var i = 0; i < content.Length; i++)
        {
            var ch = content[i];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    if (ch == '\n')
                    {
                        lineNumber++;
                    }
                    currentField.Append(ch);
                }
            }
            else
            {
                if (ch == '"' && currentField.Length == 0)
                {
                    inQuotes = true;
                    fieldHadContent = true;
                }
                else if (ch == ',')
                {
                    currentFields.Add(currentField.ToString());
                    currentField.Clear();
                    fieldHadContent = true;
                }
                else if (ch == '\r')
                {
                    if (i + 1 < content.Length && content[i + 1] == '\n')
                    {
                        i++;
                    }

                    currentFields.Add(currentField.ToString());
                    currentField.Clear();
                    if (fieldHadContent || currentFields.Count > 1 || currentFields[0].Length > 0)
                    {
                        rows.Add(new CsvRow(rowStartLine, currentFields.ToArray()));
                    }
                    currentFields.Clear();
                    lineNumber++;
                    rowStartLine = lineNumber;
                    fieldHadContent = false;
                }
                else if (ch == '\n')
                {
                    currentFields.Add(currentField.ToString());
                    currentField.Clear();
                    if (fieldHadContent || currentFields.Count > 1 || currentFields[0].Length > 0)
                    {
                        rows.Add(new CsvRow(rowStartLine, currentFields.ToArray()));
                    }
                    currentFields.Clear();
                    lineNumber++;
                    rowStartLine = lineNumber;
                    fieldHadContent = false;
                }
                else
                {
                    currentField.Append(ch);
                    fieldHadContent = true;
                }
            }
        }

        if (inQuotes)
        {
            throw new CsvImportException($"Invalid CSV file: unclosed quoted field starting at line {rowStartLine}.");
        }

        if (fieldHadContent || currentFields.Count > 0 || currentField.Length > 0)
        {
            currentFields.Add(currentField.ToString());
            rows.Add(new CsvRow(rowStartLine, currentFields.ToArray()));
        }

        return rows;
    }
}
