using System.Collections.Specialized;
using System.Diagnostics;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.Tests;

public sealed class CategorySearchTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _storageDir;

    private static string SamplePdfPath => Path.Combine(AppContext.BaseDirectory, "SampleData", "categories.pdf");

    public CategorySearchTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mm_search_{Guid.NewGuid():N}");
        _storageDir = Path.Combine(_tempDir, "storage");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void LargeCategoryList_FiltersCaseInsensitivelyAnywhereInFullPath_IncludingThirdLevelAndQuestionMark()
    {
        var service = new ConversionService(new JsonStorageService(_storageDir));
        var report = new CategoryListPdfParser().ParseFile(SamplePdfPath);
        service.ImportCategoriesFromPdf(report, new PdfImportPreviewViewModel(report, service.Store.Categories).GetSelectedNewFullPaths());

        // Add extra synthetic categories so list exceeds 500 items
        for (var i = 0; i < 350; i++)
        {
            service.Store.Categories.Add(CategoryDefinition.FromFullName($"extra{i}:sub{i}:item{i}"));
        }

        var vm = new MainViewModel(service, new NoOpLookup(), new NoOpDialog());
        Assert.True(vm.AvailableCategories.Count > 500);

        // Substring match anywhere in path (case-insensitive)
        var supMatches = CategorySearchFilter.Filter(vm.AvailableCategories, "sup");
        Assert.Contains("food:supermarket", supMatches);
        Assert.DoesNotContain("clothes", supMatches);

        // Parent match includes parent itself AND all subcategories
        var foodMatches = CategorySearchFilter.Filter(vm.AvailableCategories, "food");
        Assert.Contains("food", foodMatches);
        Assert.Contains("food:supermarket", foodMatches);
        Assert.Contains("food:restaurant", foodMatches);
        Assert.Contains("food:cantine", foodMatches);

        // Third-level match (case-insensitive)
        var thirdLevelMatches = CategorySearchFilter.Filter(vm.AvailableCategories, "MAMA");
        Assert.Contains("health:eigen_risico:mama", thirdLevelMatches);

        var parent3Matches = CategorySearchFilter.Filter(vm.AvailableCategories, "EIGEN_RISICO");
        Assert.Contains("health:eigen_risico", parent3Matches);
        Assert.Contains("health:eigen_risico:mama", parent3Matches);
        Assert.Contains("health:eigen_risico:papa", parent3Matches);

        // Special '?' category is always findable
        var unknownMatches = CategorySearchFilter.Filter(vm.AvailableCategories, "?");
        Assert.Equal(["?"], unknownMatches);

        // Empty query returns full list
        Assert.Equal(vm.AvailableCategories.Count, CategorySearchFilter.Filter(vm.AvailableCategories, "").Count);

        // Responsiveness check with 500+ categories
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 100; i++)
        {
            _ = CategorySearchFilter.Filter(vm.AvailableCategories, "auto");
        }
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 250, $"Filtering 500+ categories 100 times took {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public void SelectingThroughSearch_AssignsSavesPersistsAndAppliesAmountRuleToQif()
    {
        var csvPath = WriteSampleCsv(
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2026-01-01\",\"2026-01-01\",\"-14,38\",\"500,00\",\"\",\"New Telecom Co\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"2\",\"2026-01-02\",\"2026-01-02\",\"-99,00\",\"401,00\",\"\",\"New Telecom Co\"\n");

        var service = new ConversionService(new JsonStorageService(_storageDir));
        var vm = new MainViewModel(service, new NoOpLookup(), new NoOpDialog());
        vm.LoadCsvFile(csvPath);

        var group = vm.CompanyGroups.Single();
        Assert.Equal("?", group.SelectedCategory);

        // Search and select "phone:tele2" (which has amount list [-14, -17])
        var session = new CategorySearchFilter.SearchSession();
        session.Begin(group.SelectedCategory, vm.AvailableCategories);
        session.UpdateQuery("tele", vm.AvailableCategories);
        Assert.Contains("phone:tele2", session.FilteredCategories);

        var (committed, chosen) = session.Commit("phone:tele2");
        Assert.True(committed);
        Assert.Equal("phone:tele2", chosen);

        vm.AssignCategoryToGroup(group, chosen, confirmAliasMerge: false, sourceKind: MatchKind.ManualAssignment);
        Assert.Equal("phone:tele2", group.SelectedCategory);
        Assert.True(group.HasAmountWarning);
        Assert.Equal("phone:tele2", group.Transactions[0].ResolvedCategory);
        Assert.Equal("?", group.Transactions[1].ResolvedCategory);

        // Verify QIF output respects amount rules
        var qifPath = Path.Combine(_tempDir, "sample.qif");
        vm.GenerateQif();
        var qif = File.ReadAllText(qifPath).Replace("\r\n", "\n");
        Assert.Contains("U-14.38\nT-14.38\nLphone:tele2\n^", qif);
        Assert.Contains("U-99.00\nT-99.00\nL?\n^", qif);

        // Restart application and confirm saved assignment is still shown
        var restarted = new MainViewModel(new ConversionService(new JsonStorageService(_storageDir)), new NoOpLookup(), new NoOpDialog());
        restarted.LoadCsvFile(csvPath);
        Assert.Equal("phone:tele2", restarted.CompanyGroups.Single().SelectedCategory);
    }

    [Fact]
    public void EscapeOrClickingAwayOrNoMatch_RestoresPreviousAssignmentAndCreatesNoCategory()
    {
        var csvPath = WriteSampleCsv(
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2026-01-01\",\"2026-01-01\",\"-12,34\",\"500,00\",\"\",\"Albert Heijn 1626\"\n");

        var service = new ConversionService(new JsonStorageService(_storageDir));
        var vm = new MainViewModel(service, new NoOpLookup(), new NoOpDialog());
        vm.LoadCsvFile(csvPath);

        var initialCategoryCount = service.Store.Categories.Count;
        var group = vm.CompanyGroups.Single();
        Assert.Equal("food:supermarket", group.SelectedCategory);

        // Typing without selecting + Escape/cancel restores original
        var session = new CategorySearchFilter.SearchSession();
        session.Begin(group.SelectedCategory, vm.AvailableCategories);
        session.UpdateQuery("cloth", vm.AvailableCategories);
        Assert.Contains("clothes", session.FilteredCategories);
        Assert.Equal("food:supermarket", group.SelectedCategory);

        var (committedCancel, restoredCancel) = session.Cancel();
        Assert.False(committedCancel);
        Assert.Equal("food:supermarket", restoredCancel);
        Assert.Equal("food:supermarket", group.SelectedCategory);

        // Query matching nothing shows "No matching category", commits nothing, creates no category
        session.Begin(group.SelectedCategory, vm.AvailableCategories);
        session.UpdateQuery("zzznosuchcategory", vm.AvailableCategories);
        Assert.True(session.HasNoMatches);
        Assert.Empty(session.FilteredCategories);
        Assert.Equal("No matching category", CategorySearchFilter.NoMatchMessage);

        var (committedNoMatch, restoredNoMatch) = session.Commit(null);
        Assert.False(committedNoMatch);
        Assert.Equal("food:supermarket", restoredNoMatch);
        Assert.Equal("food:supermarket", group.SelectedCategory);
        Assert.Equal(initialCategoryCount, service.Store.Categories.Count);

        // Attempting to commit typed text not in filtered results is rejected
        session.Begin(group.SelectedCategory, vm.AvailableCategories);
        session.UpdateQuery("zzznosuchcategory", vm.AvailableCategories);
        var (committedInvalid, restoredInvalid) = session.Commit("zzznosuchcategory");
        Assert.False(committedInvalid);
        Assert.Equal("food:supermarket", restoredInvalid);
    }

    [Fact]
    public void QuestionMarkCategory_CanBeFoundAndSelectedThroughSearch()
    {
        var csvPath = WriteSampleCsv(
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2026-01-01\",\"2026-01-01\",\"-12,34\",\"500,00\",\"\",\"Albert Heijn 1626\"\n");

        var service = new ConversionService(new JsonStorageService(_storageDir));
        var vm = new MainViewModel(service, new NoOpLookup(), new NoOpDialog());
        vm.LoadCsvFile(csvPath);

        var group = vm.CompanyGroups.Single();
        Assert.Equal("food:supermarket", group.SelectedCategory);

        var session = new CategorySearchFilter.SearchSession();
        session.Begin(group.SelectedCategory, vm.AvailableCategories);
        session.UpdateQuery("?", vm.AvailableCategories);
        Assert.Equal(["?"], session.FilteredCategories);

        var (committed, chosen) = session.Commit("?");
        Assert.True(committed);
        vm.AssignCategoryToGroup(group, chosen);
        Assert.Equal("?", group.SelectedCategory);
    }

    [Fact]
    public void Regression_OpenCategoryManagerCancelOrSave_ThenSearch_NeverBlanksOrResetsAssignments()
    {
        var csvPath = WriteSampleCsv(
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2026-01-01\",\"2026-01-01\",\"-12,34\",\"500,00\",\"\",\"Albert Heijn 1626\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"2\",\"2026-01-02\",\"2026-01-02\",\"-20,00\",\"480,00\",\"\",\"de Bijenkorf\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"3\",\"2026-01-03\",\"2026-01-03\",\"-5,00\",\"475,00\",\"\",\"Mystery Shop\"\n");

        var service = new ConversionService(new JsonStorageService(_storageDir));
        var events = new List<NotifyCollectionChangedAction>();
        var dialog = new NoOpDialog();
        var vm = new MainViewModel(service, new NoOpLookup(), dialog);
        vm.LoadCsvFile(csvPath);
        vm.AvailableCategories.CollectionChanged += (_, e) => events.Add(e.Action);

        // 1. Open and cancel Category Manager
        vm.OpenCategoryManager();
        Assert.Empty(events);
        Assert.All(vm.CompanyGroups, g => Assert.False(string.IsNullOrWhiteSpace(g.SelectedCategory)));

        // 2. Open Category Manager, add a new subcategory and save an amount list
        dialog.OnOpenCategoryManager = () =>
        {
            service.CreateCategory("coffee", parent: "food");
            service.UpdateCategoryAmountValues("food:supermarket", [-12, -50]);
        };
        vm.OpenCategoryManager();
        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, events);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Remove, events);

        // 3. Search for the newly added subcategory and assign it to Mystery Shop
        var mystery = vm.CompanyGroups.Single(g => g.CanonicalName == "Mystery Shop");
        var session = new CategorySearchFilter.SearchSession();
        session.Begin(mystery.SelectedCategory, vm.AvailableCategories);
        session.UpdateQuery("cof", vm.AvailableCategories);
        Assert.Equal(["food:coffee"], session.FilteredCategories);

        var (committed, chosen) = session.Commit("food:coffee");
        Assert.True(committed);
        vm.AssignCategoryToGroup(mystery, chosen);

        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, events);
        Assert.Equal("food:supermarket", vm.CompanyGroups.Single(g => g.CanonicalName == "Albert Heijn").SelectedCategory);
        Assert.Equal("clothes", vm.CompanyGroups.Single(g => g.CanonicalName == "de Bijenkorf").SelectedCategory);
        Assert.Equal("food:coffee", mystery.SelectedCategory);
    }

    private string WriteSampleCsv(string rows)
    {
        var path = Path.Combine(_tempDir, "sample.csv");
        var header = "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n";
        File.WriteAllText(path, header + rows);
        return path;
    }

    private sealed class NoOpLookup : IOnlineCompanyLookupService
    {
        public Task<OnlineLookupResult> LookupAsync(string companyName, IReadOnlyCollection<CategoryDefinition> existingCategories, CancellationToken cancellationToken = default)
            => Task.FromResult(new OnlineLookupResult { QueryCompanyName = companyName, ProposedCategory = "?" });
    }

    private sealed class NoOpDialog : IDialogService
    {
        public Action? OnOpenCategoryManager { get; set; }
        public string? PickInputCsvFile(string? initialDirectory) => null;
        public string? PickOutputDirectory(string? initialDirectory) => null;
        public bool ConfirmOverwrite(string filePath) => true;
        public void ShowInfo(string title, string message) { }
        public void ShowWarning(string title, string message) { }
        public void ShowError(string title, string message) { }
        public void OpenCategoryManager() => OnOpenCategoryManager?.Invoke();
        public void OpenTransactionsViewer(CompanyGroup group) { }
        public void OpenOnlineLookup(CompanyGroup group, OnlineLookupResult result) { }
    }
}
