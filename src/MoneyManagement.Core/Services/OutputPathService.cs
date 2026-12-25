using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

public sealed record ResolvedOutputDirectory(
    string DirectoryPath,
    bool UsedFallback,
    string? WarningMessage);

/// <summary>
/// Resolves default and remembered output directories, verifies writability,
/// and computes the output QIF file path using the input file's base name.
/// </summary>
public sealed class OutputPathService
{
    public ResolvedOutputDirectory ResolveOutputDirectory(string inputCsvPath, AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(inputCsvPath))
        {
            throw new ArgumentException("Input CSV file path cannot be empty.", nameof(inputCsvPath));
        }

        var inputDir = Path.GetDirectoryName(Path.GetFullPath(inputCsvPath))
                       ?? Environment.CurrentDirectory;

        // First time used: default output directory is the input file's folder.
        if (string.IsNullOrWhiteSpace(settings.LastOutputDirectory))
        {
            return new ResolvedOutputDirectory(inputDir, UsedFallback: false, WarningMessage: null);
        }

        var remembered = settings.LastOutputDirectory.Trim();
        if (!Directory.Exists(remembered))
        {
            return new ResolvedOutputDirectory(
                inputDir,
                UsedFallback: true,
                WarningMessage: $"The remembered output folder no longer exists:\n{remembered}\n\nFalling back to the input file's folder:\n{inputDir}");
        }

        if (!IsDirectoryWritable(remembered, out var error))
        {
            return new ResolvedOutputDirectory(
                inputDir,
                UsedFallback: true,
                WarningMessage: $"The remembered output folder is not writable:\n{remembered}\n({error})\n\nFalling back to the input file's folder:\n{inputDir}");
        }

        return new ResolvedOutputDirectory(remembered, UsedFallback: false, WarningMessage: null);
    }

    public string GetOutputQifPath(string inputCsvPath, string outputDirectory)
    {
        var baseName = Path.GetFileNameWithoutExtension(inputCsvPath);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            throw new ArgumentException("Could not determine base file name from input CSV path.", nameof(inputCsvPath));
        }

        return Path.Combine(outputDirectory, $"{baseName}.qif");
    }

    public bool IsDirectoryWritable(string directoryPath, out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                errorMessage = "Directory path is empty.";
                return false;
            }

            if (!Directory.Exists(directoryPath))
            {
                errorMessage = "Directory does not exist.";
                return false;
            }

            var probePath = Path.Combine(directoryPath, $".mm_write_test_{Guid.NewGuid():N}.tmp");
            using (var fs = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.WriteByte(0);
            }

            File.Delete(probePath);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }
}
