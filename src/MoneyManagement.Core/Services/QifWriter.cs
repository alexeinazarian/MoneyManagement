using System.Text;
using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Writes QIF output strictly preserving the original C code format:
///   DMM/DD'YY
///   U&lt;amount&gt;.&lt;decimals&gt;
///   T&lt;amount&gt;.&lt;decimals&gt;
///   L&lt;category&gt;
///   ^
/// No !Type:Bank header, no payee/memo lines.
/// </summary>
public sealed class QifWriter
{
    public string FormatQif(IEnumerable<TransactionRecord> transactions, string? newLine = null)
    {
        var lineEnding = newLine ?? Environment.NewLine;
        var sb = new StringBuilder();

        foreach (var tx in transactions)
        {
            var category = string.IsNullOrWhiteSpace(tx.ResolvedCategory)
                ? CategoryDefinition.UnknownCategoryName
                : tx.ResolvedCategory.Trim();

            sb.Append('D').Append(tx.QifDate).Append(lineEnding);
            sb.Append('U').Append(tx.QifAmount).Append(lineEnding);
            sb.Append('T').Append(tx.QifAmount).Append(lineEnding);
            sb.Append('L').Append(category).Append(lineEnding);
            sb.Append('^').Append(lineEnding);
        }

        return sb.ToString();
    }

    public void WriteToFile(string outputPath, IEnumerable<TransactionRecord> transactions, string? newLine = null)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new IOException("Output QIF file path cannot be empty.");
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new IOException($"Invalid output directory for path: {outputPath}");
        }

        try
        {
            Directory.CreateDirectory(directory);
            var content = FormatQif(transactions, newLine);
            var tempPath = outputPath + ".tmp";
            File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, outputPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            throw new IOException($"Could not write QIF file to:\n{outputPath}\n\n{ex.Message}", ex);
        }
    }
}
