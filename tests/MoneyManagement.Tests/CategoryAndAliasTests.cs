using System.Collections.Specialized;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.Tests;

public sealed class CategoryAndAliasTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _storageDir;
    private readonly ConversionService _service;

    public CategoryAndAliasTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mm_cat_{Guid.NewGuid():N}");
        _storageDir = Path.Combine(_tempDir, "storage");
        Directory.CreateDirectory(_tempDir);
        _service = new ConversionService(new JsonStorageService(_storageDir));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void CanCreateCategoryAndSubcategory_AndFormatAsParentColonSub()
    {
        var topLevel = _service.CreateCategory("subscriptions");
        var sub = _service.CreateCategory("streaming", parent: "subscriptions");

        Assert.Equal("subscriptions", topLevel.FullName);
        Assert.Equal("subscriptions:streaming", sub.FullName);

        // Reload from JSON to ensure persistence
        var reloaded = new ConversionService(new JsonStorageService(_storageDir));
        Assert.NotNull(reloaded.Store.FindCategory("subscriptions"));
        Assert.NotNull(reloaded.Store.FindCategory("subscriptions:streaming"));
    }

    [Fact]
    public void CanAssignQuestionMarkCategory_AndManuallyReassignCompany()
    {
        var groups = _service.BuildReviewGroups([
            new TransactionRecord
            {
                LineNumber = 1,
                Date = new DateOnly(2025, 4, 1),
                IntegerPartText = "-19",
                DecimalPartText = "99",
                Amount = -19.99m,
                OriginalCompanyName = "Brand New Service",
                MatchCandidates = ["Brand New Service"]
            }
        ]);

        Assert.Single(groups);
        Assert.Equal("?", groups[0].SelectedCategory);

        // Manually assign to new subcategory
        _service.CreateCategory("music", parent: "hobby");
        _service.AssignCategory(groups[0], "hobby:music");
        Assert.Equal("hobby:music", groups[0].SelectedCategory);
        Assert.Equal("hobby:music", groups[0].Transactions[0].ResolvedCategory);

        // Reassign back to "?"
        _service.AssignCategory(groups[0], "?");
        Assert.Equal("?", groups[0].SelectedCategory);
        Assert.Equal("?", groups[0].Transactions[0].ResolvedCategory);
    }

    [Fact]
    public void ReusesSavedAliasesAndAssignmentsAcrossReload()
    {
        var first = _service.BuildReviewGroups([
            new TransactionRecord
            {
                LineNumber = 1,
                Date = new DateOnly(2025, 4, 2),
                IntegerPartText = "-25",
                DecimalPartText = "00",
                Amount = -25.00m,
                OriginalCompanyName = "Bakkerij Janssen Eindhoven",
                MatchCandidates = ["Bakkerij Janssen Eindhoven"]
            }
        ]);

        _service.AssignCategory(first[0], "food:supermarket");

        // Reload fresh service instance from disk
        var reloaded = new ConversionService(new JsonStorageService(_storageDir));
        var second = reloaded.BuildReviewGroups([
            new TransactionRecord
            {
                LineNumber = 1,
                Date = new DateOnly(2025, 4, 15),
                IntegerPartText = "-7",
                DecimalPartText = "50",
                Amount = -7.50m,
                OriginalCompanyName = "Bakkerij Janssen Eindhoven",
                MatchCandidates = ["Bakkerij Janssen Eindhoven"]
            }
        ]);

        Assert.Single(second);
        Assert.Equal("food:supermarket", second[0].SelectedCategory);
        Assert.True(second[0].MatchKind is MatchKind.ExactMatch or MatchKind.AliasMatch);

        // Also confirm a second branch name as an alias and verify reuse
        second[0].OriginalNames.Add("Bakkerij Janssen Centrum");
        reloaded.AssignCategory(second[0], "food:supermarket", saveToStore: true, confirmAliasMerge: true);

        var reloadedAgain = new ConversionService(new JsonStorageService(_storageDir));
        var third = reloadedAgain.BuildReviewGroups([
            new TransactionRecord
            {
                LineNumber = 1,
                Date = new DateOnly(2025, 4, 22),
                IntegerPartText = "-5",
                DecimalPartText = "00",
                Amount = -5.00m,
                OriginalCompanyName = "Bakkerij Janssen Centrum",
                MatchCandidates = ["Bakkerij Janssen Centrum"]
            }
        ]);

        Assert.Single(third);
        Assert.Equal("food:supermarket", third[0].SelectedCategory);
        Assert.Equal(MatchKind.AliasMatch, third[0].MatchKind);
    }

    [Fact]
    public void CategoryManagerViewModel_ShowsSharedCompaniesWarning()
    {
        var vm = new CategoryManagerViewModel(_service);
        var supermarket = vm.Categories.First(c => c.FullName == "food:supermarket");
        vm.SelectedCategory = supermarket;

        Assert.Contains("food:supermarket", vm.SharedCompaniesWarning);
        Assert.Contains("Albert Heijn", vm.SharedCompaniesWarning);
    }

    [Fact]
    public void OpenCategoryManager_WithoutChanges_DoesNotResetCategoriesOrChangeAssignments()
    {
        var csvPath = Path.Combine(_tempDir, "sample.csv");
        File.WriteAllText(csvPath,
            "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2025-03-10\",\"2025-03-10\",\"-12,34\",\"100,00\",\"\",\"Albert Heijn 1626\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"2\",\"2025-03-11\",\"2025-03-11\",\"-5,00\",\"95,00\",\"\",\"Unknown Place\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"3\",\"2025-03-12\",\"2025-03-12\",\"-20,00\",\"75,00\",\"\",\"de Bijenkorf\"\n");

        var events = new List<NotifyCollectionChangedAction>();
        var vm = new MainViewModel(_service, new NoOpLookupService(), new NoOpDialogService());
        vm.LoadCsvFile(csvPath);
        vm.AvailableCategories.CollectionChanged += (_, e) => events.Add(e.Action);

        var before = vm.CompanyGroups.ToDictionary(g => g.CanonicalName, g => g.SelectedCategory);
        vm.OpenCategoryManager();

        Assert.Empty(events);
        Assert.Equal(before, vm.CompanyGroups.ToDictionary(g => g.CanonicalName, g => g.SelectedCategory));
        Assert.Contains("?", vm.CompanyGroups.Select(g => g.SelectedCategory));
        Assert.Contains("food:supermarket", vm.CompanyGroups.Select(g => g.SelectedCategory));
        Assert.Contains("clothes", vm.CompanyGroups.Select(g => g.SelectedCategory));
    }

    [Fact]
    public void ChangingOneCompanyCategory_DoesNotResetCategoriesOrChangeOtherAssignments()
    {
        var csvPath = Path.Combine(_tempDir, "sample.csv");
        File.WriteAllText(csvPath,
            "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2025-03-10\",\"2025-03-10\",\"-12,34\",\"100,00\",\"\",\"Albert Heijn 1626\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"2\",\"2025-03-11\",\"2025-03-11\",\"-5,00\",\"95,00\",\"\",\"Unknown Place\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"3\",\"2025-03-12\",\"2025-03-12\",\"-20,00\",\"75,00\",\"\",\"de Bijenkorf\"\n");

        var events = new List<NotifyCollectionChangedAction>();
        var vm = new MainViewModel(_service, new NoOpLookupService(), new NoOpDialogService());
        vm.LoadCsvFile(csvPath);
        vm.AvailableCategories.CollectionChanged += (_, e) => events.Add(e.Action);

        var target = vm.CompanyGroups.Single(g => g.CanonicalName == "Unknown Place");
        vm.AssignCategoryToGroup(target, "present");

        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, events);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Remove, events);
        Assert.Equal("present", target.SelectedCategory);
        Assert.Equal("food:supermarket", vm.CompanyGroups.Single(g => g.CanonicalName == "Albert Heijn").SelectedCategory);
        Assert.Equal("clothes", vm.CompanyGroups.Single(g => g.CanonicalName == "de Bijenkorf").SelectedCategory);
    }

    [Fact]
    public void OpenCategoryManager_AddingCategoryAndSavingAmountRule_PreservesExistingAssignmentsWithoutReset()
    {
        var csvPath = Path.Combine(_tempDir, "sample.csv");
        File.WriteAllText(csvPath,
            "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2025-03-10\",\"2025-03-10\",\"-12,34\",\"100,00\",\"\",\"Albert Heijn 1626\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"2\",\"2025-03-11\",\"2025-03-11\",\"-5,00\",\"95,00\",\"\",\"Unknown Place\"\n");

        var events = new List<NotifyCollectionChangedAction>();
        var dialog = new NoOpDialogService
        {
            OnOpenCategoryManager = () =>
            {
                _service.CreateCategory("coffee", parent: "food");
                _service.UpdateCategoryAmountValues("food:supermarket", [-12, -50]);
            }
        };

        var vm = new MainViewModel(_service, new NoOpLookupService(), dialog);
        vm.LoadCsvFile(csvPath);
        vm.AvailableCategories.CollectionChanged += (_, e) => events.Add(e.Action);

        vm.OpenCategoryManager();

        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, events);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Remove, events);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Move, events);
        Assert.Equal([NotifyCollectionChangedAction.Add], events);
        Assert.Contains("food:coffee", vm.AvailableCategories);
        Assert.Equal("food:supermarket", vm.CompanyGroups.Single(g => g.CanonicalName == "Albert Heijn").SelectedCategory);
        Assert.Equal("?", vm.CompanyGroups.Single(g => g.CanonicalName == "Unknown Place").SelectedCategory);
    }

    private sealed class NoOpLookupService : IOnlineCompanyLookupService
    {
        public Task<OnlineLookupResult> LookupAsync(string companyName, IReadOnlyCollection<CategoryDefinition> existingCategories, CancellationToken cancellationToken = default)
            => Task.FromResult(new OnlineLookupResult { QueryCompanyName = companyName, ProposedCategory = "?" });
    }

    private sealed class NoOpDialogService : IDialogService
    {
        public Action? OnOpenCategoryManager { get; set; }
        public string? PickInputCsvFile(string? initialDirectory) => null;
        public string? PickOutputDirectory(string? initialDirectory) => null;
        public bool ConfirmOverwrite(string filePath) => false;
        public void ShowInfo(string title, string message) { }
        public void ShowWarning(string title, string message) { }
        public void ShowError(string title, string message) { }
        public void OpenCategoryManager() => OnOpenCategoryManager?.Invoke();
        public void OpenTransactionsViewer(CompanyGroup group) { }
        public void OpenOnlineLookup(CompanyGroup group, OnlineLookupResult result) { }
    }
}
