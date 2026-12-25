using System.Text.Json;
using MoneyManagement.Core.Data;
using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Persists categories, amount lists, aliases, assignments, conflicts, abbreviations (data.json)
/// and user preferences such as the remembered output directory (settings.json).
/// </summary>
public sealed class JsonStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string StorageDirectory { get; }
    public string DataFilePath => Path.Combine(StorageDirectory, "data.json");
    public string SettingsFilePath => Path.Combine(StorageDirectory, "settings.json");

    public JsonStorageService(string? storageDirectory = null)
    {
        StorageDirectory = string.IsNullOrWhiteSpace(storageDirectory)
            ? GetDefaultStorageDirectory()
            : storageDirectory;
    }

    public static string GetDefaultStorageDirectory()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        return Path.Combine(appData, "MoneyManagement");
    }

    public AppDataStore LoadData()
    {
        if (!File.Exists(DataFilePath))
        {
            var seeded = SeedData.CreateDefaultStore();
            seeded.EnsureUnknownCategory();
            SaveData(seeded);
            return seeded;
        }

        var json = File.ReadAllText(DataFilePath);
        var store = JsonSerializer.Deserialize<AppDataStore>(json, JsonOptions)
                    ?? SeedData.CreateDefaultStore();
        store.EnsureUnknownCategory();
        return store;
    }

    public void SaveData(AppDataStore store)
    {
        store.EnsureUnknownCategory();
        WriteFileAtomic(DataFilePath, JsonSerializer.Serialize(store, JsonOptions));
    }

    public AppSettings LoadSettings()
    {
        if (!File.Exists(SettingsFilePath))
        {
            return new AppSettings();
        }

        try
        {
            var json = File.ReadAllText(SettingsFilePath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        WriteFileAtomic(SettingsFilePath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    private void WriteFileAtomic(string path, string content)
    {
        Directory.CreateDirectory(StorageDirectory);
        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, content);
        File.Move(tempPath, path, overwrite: true);
    }
}
