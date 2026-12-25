using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.Tests;

public sealed class OutputPathAndOverwriteTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _inputDir;
    private readonly string _outputDir;
    private readonly string _storageDir;
    private readonly string _csvPath;

    public OutputPathAndOverwriteTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mm_out_{Guid.NewGuid():N}");
        _inputDir = Path.Combine(_tempDir, "input");
        _outputDir = Path.Combine(_tempDir, "output");
        _storageDir = Path.Combine(_tempDir, "storage");
        Directory.CreateDirectory(_inputDir);
        Directory.CreateDirectory(_outputDir);

        _csvPath = Path.Combine(_inputDir, "transactions.csv");
        File.WriteAllText(_csvPath,
            "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2025-03-10\",\"2025-03-10\",\"-12,34\",\"100,00\",\"\",\"Albert Heijn 1626\"\n");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void FirstUse_DefaultsOutputDirectoryToInputFileFolder()
    {
        var service = new ConversionService(new JsonStorageService(_storageDir));
        var dialogs = new FakeDialogService();
        var vm = new MainViewModel(service, new FakeLookupService(), dialogs);

        Assert.True(vm.LoadCsvFile(_csvPath));
        Assert.Equal(_inputDir, vm.OutputDirectory);
        Assert.Equal(Path.Combine(_inputDir, "transactions.qif"), vm.OutputQifPathPreview);
        Assert.Empty(dialogs.Warnings);
    }

    [Fact]
    public void ChosenOutputDirectory_IsRememberedAcrossSessions()
    {
        var service1 = new ConversionService(new JsonStorageService(_storageDir));
        var vm1 = new MainViewModel(service1, new FakeLookupService(), new FakeDialogService());
        vm1.LoadCsvFile(_csvPath);
        Assert.True(vm1.SetOutputDirectory(_outputDir));

        // Simulate reopening the application
        var service2 = new ConversionService(new JsonStorageService(_storageDir));
        var dialogs2 = new FakeDialogService();
        var vm2 = new MainViewModel(service2, new FakeLookupService(), dialogs2);
        vm2.LoadCsvFile(_csvPath);

        Assert.Equal(_outputDir, vm2.OutputDirectory);
        Assert.Empty(dialogs2.Warnings);
    }

    [Fact]
    public void MissingRememberedDirectory_FallsBackToInputFolderAndWarnsUser()
    {
        var missingDir = Path.Combine(_tempDir, "deleted_folder");
        var service = new ConversionService(new JsonStorageService(_storageDir));
        service.SaveRememberedOutputDirectory(missingDir);

        var dialogs = new FakeDialogService();
        var vm = new MainViewModel(service, new FakeLookupService(), dialogs);
        vm.LoadCsvFile(_csvPath);

        Assert.Equal(_inputDir, vm.OutputDirectory);
        Assert.Single(dialogs.Warnings);
    }

    [Fact]
    public void ExistingQifFile_AsksBeforeOverwriting()
    {
        var service = new ConversionService(new JsonStorageService(_storageDir));
        var existingQif = Path.Combine(_outputDir, "transactions.qif");
        File.WriteAllText(existingQif, "ORIGINAL_CONTENT");

        // Decline overwrite
        var declineDialogs = new FakeDialogService { OverwriteAnswer = false };
        var vm = new MainViewModel(service, new FakeLookupService(), declineDialogs);
        vm.LoadCsvFile(_csvPath);
        vm.SetOutputDirectory(_outputDir);

        Assert.False(vm.GenerateQif());
        Assert.Equal(1, declineDialogs.OverwritePromptCount);
        Assert.Equal("ORIGINAL_CONTENT", File.ReadAllText(existingQif));

        // Confirm overwrite
        var confirmDialogs = new FakeDialogService { OverwriteAnswer = true };
        var vm2 = new MainViewModel(service, new FakeLookupService(), confirmDialogs);
        vm2.LoadCsvFile(_csvPath);
        vm2.SetOutputDirectory(_outputDir);

        Assert.True(vm2.GenerateQif());
        Assert.Equal(1, confirmDialogs.OverwritePromptCount);
        Assert.Contains("Lfood:supermarket", File.ReadAllText(existingQif));
    }

    private sealed class FakeLookupService : IOnlineCompanyLookupService
    {
        public Task<OnlineLookupResult> LookupAsync(string companyName, IReadOnlyCollection<CategoryDefinition> existingCategories, CancellationToken cancellationToken = default)
            => Task.FromResult(new OnlineLookupResult { QueryCompanyName = companyName, ProposedCategory = "?" });
    }

    private sealed class FakeDialogService : IDialogService
    {
        public bool OverwriteAnswer { get; set; }
        public int OverwritePromptCount { get; private set; }
        public List<string> Warnings { get; } = [];
        public List<string> Errors { get; } = [];

        public string? PickInputCsvFile(string? initialDirectory) => null;
        public string? PickOutputDirectory(string? initialDirectory) => null;

        public bool ConfirmOverwrite(string filePath)
        {
            OverwritePromptCount++;
            return OverwriteAnswer;
        }

        public void ShowInfo(string title, string message) { }
        public void ShowWarning(string title, string message) => Warnings.Add(message);
        public void ShowError(string title, string message) => Errors.Add(message);
        public void OpenCategoryManager() { }
        public void OpenTransactionsViewer(CompanyGroup group) { }
        public void OpenOnlineLookup(CompanyGroup group, OnlineLookupResult result) { }
    }
}
