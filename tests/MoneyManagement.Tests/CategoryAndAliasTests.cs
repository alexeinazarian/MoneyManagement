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

    [Fact]
    public void RenameCategory_UpdatesStoreProfilesActiveGroupsConflictsAndAmountRules()
    {
        var csvPath = Path.Combine(_tempDir, "sample.csv");
        File.WriteAllText(csvPath,
            "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2025-03-10\",\"2025-03-10\",\"-12,34\",\"100,00\",\"\",\"Albert Heijn 1626\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"2\",\"2025-03-11\",\"2025-03-11\",\"-20,00\",\"80,00\",\"\",\"de Bijenkorf\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"3\",\"2025-03-12\",\"2025-03-12\",\"-45,00\",\"35,00\",\"\",\"OpGroen (VH AON) / KNMV\"\n");

        var events = new List<(NotifyCollectionChangedAction Action, string? Item)>();
        var notifiedGroups = new List<string>();
        MainViewModel? vm = null;

        var dialog = new NoOpDialogService
        {
            OnOpenCategoryManager = () =>
            {
                var managerVm = new CategoryManagerViewModel(_service, vm!.CompanyGroups);
                managerVm.SelectedCategory = managerVm.Categories.First(c => c.FullName == "food:supermarket");
                managerVm.RenameCategoryParent = "food";
                managerVm.RenameCategoryName = "groceries";
                managerVm.RenameCategory();
                Assert.False(managerVm.HasError);

                // Also rename a conflict candidate category that has an amount list
                managerVm.SelectedCategory = managerVm.Categories.First(c => c.FullName == "house:AON");
                managerVm.RenameCategoryParent = "insurance";
                managerVm.RenameCategoryName = "AON";
                managerVm.RenameCategory();
                Assert.False(managerVm.HasError);
            }
        };

        vm = new MainViewModel(_service, new NoOpLookupService(), dialog);
        vm.LoadCsvFile(csvPath);
        foreach (var group in vm.CompanyGroups)
        {
            group.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CompanyGroup.SelectedCategory))
                {
                    notifiedGroups.Add(group.CanonicalName);
                }
            };
        }

        vm.AvailableCategories.CollectionChanged += (_, e) =>
        {
            var item = e.Action == NotifyCollectionChangedAction.Add ? e.NewItems?[0] as string
                : e.Action == NotifyCollectionChangedAction.Remove ? e.OldItems?[0] as string
                : null;
            events.Add((e.Action, item));
        };

        vm.OpenCategoryManager();

        Assert.DoesNotContain(events, e => e.Action == NotifyCollectionChangedAction.Reset);
        Assert.DoesNotContain(events, e => e.Action == NotifyCollectionChangedAction.Move);
        // Inserted before removing old name
        var addIndex = events.FindIndex(e => e is { Action: NotifyCollectionChangedAction.Add, Item: "food:groceries" });
        var removeIndex = events.FindIndex(e => e is { Action: NotifyCollectionChangedAction.Remove, Item: "food:supermarket" });
        Assert.True(addIndex >= 0 && removeIndex > addIndex);

        var ahGroup = vm.CompanyGroups.Single(g => g.CanonicalName == "Albert Heijn");
        var bijenkorfGroup = vm.CompanyGroups.Single(g => g.CanonicalName == "de Bijenkorf");
        var opGroenGroup = vm.CompanyGroups.Single(g => g.CanonicalName == "OpGroen (AON)");

        Assert.Equal("food:groceries", ahGroup.SelectedCategory);
        Assert.Equal("food:groceries", ahGroup.Transactions[0].ResolvedCategory);
        Assert.Contains("Albert Heijn", notifiedGroups);

        // Unrelated row untouched
        Assert.Equal("clothes", bijenkorfGroup.SelectedCategory);
        Assert.DoesNotContain("de Bijenkorf", notifiedGroups);

        // Conflict candidate updated consistently
        Assert.Contains("insurance:AON", opGroenGroup.ConflictCandidates);
        Assert.DoesNotContain("house:AON", opGroenGroup.ConflictCandidates);

        // Verify persistence after reload, including preserved amount list
        var reloaded = new ConversionService(new JsonStorageService(_storageDir));
        Assert.Null(reloaded.Store.FindCategory("food:supermarket"));
        Assert.NotNull(reloaded.Store.FindCategory("food:groceries"));
        Assert.Equal("food:groceries", reloaded.Store.Companies.First(c => c.CanonicalName == "Albert Heijn").AssignedCategory);
        Assert.Equal([-45, -6], reloaded.Store.FindCategory("insurance:AON")!.AmountValues.OrderBy(v => v));
        Assert.Contains("insurance:AON", reloaded.Store.Companies.First(c => c.CanonicalName == "OpGroen (AON)").ConflictCandidates);
    }

    [Fact]
    public void RenameCategory_ValidatesSystemReservedDuplicatesAndAllowsCaseOnlyRename()
    {
        Assert.Throws<InvalidOperationException>(() => _service.RenameCategory("?", "unknown"));
        Assert.Throws<ArgumentException>(() => _service.RenameCategory("present", "   "));
        Assert.Throws<ArgumentException>(() => _service.RenameCategory("present", "bad:name"));
        Assert.Throws<ArgumentException>(() => _service.RenameCategory("present", "gifts", "bad::parent"));
        Assert.Throws<ArgumentException>(() => _service.RenameCategory("present", "gifts", ":parent"));
        Assert.Throws<InvalidOperationException>(() => _service.RenameCategory("present", "clothes"));

        // Case-only rename succeeds and updates assigned profile
        var res = _service.RenameCategory("Kancelyaria", "kancelyaria");
        Assert.Equal("kancelyaria", res.NewFullName);
        Assert.NotNull(_service.Store.FindCategory("kancelyaria"));
        Assert.True(res.UpdatedProfiles > 0);
        Assert.Equal("kancelyaria", _service.Store.Companies.First(c => c.CanonicalName == "Bruna").AssignedCategory);
    }

    [Fact]
    public void DeleteCategory_HonoursCancel_AndWhenConfirmedReassignsToQuestionMarkWithoutReset()
    {
        var csvPath = Path.Combine(_tempDir, "sample.csv");
        File.WriteAllText(csvPath,
            "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2025-03-10\",\"2025-03-10\",\"-12,34\",\"100,00\",\"\",\"Albert Heijn 1626\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"2\",\"2025-03-11\",\"2025-03-11\",\"-20,00\",\"80,00\",\"\",\"de Bijenkorf\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"3\",\"2025-03-12\",\"2025-03-12\",\"-45,00\",\"35,00\",\"\",\"OpGroen (VH AON) / KNMV\"\n");

        var events = new List<NotifyCollectionChangedAction>();
        var confirmAnswer = false;
        string? lastConfirmMessage = null;
        var notifiedGroups = new List<string>();
        MainViewModel? vm = null;

        var dialog = new NoOpDialogService
        {
            OnOpenCategoryManager = () =>
            {
                var managerVm = new CategoryManagerViewModel(
                    _service,
                    vm!.CompanyGroups,
                    (_, message) =>
                    {
                        lastConfirmMessage = message;
                        return confirmAnswer;
                    });

                // Cannot delete built-in '?'
                managerVm.SelectedCategory = managerVm.Categories.First(c => c.FullName == "?");
                Assert.False(managerVm.CanModifySelectedCategory);
                Assert.False(managerVm.DeleteCategoryCommand.CanExecute(null));
                Assert.False(managerVm.RenameCategoryCommand.CanExecute(null));

                // Cancel deleting food:supermarket
                managerVm.SelectedCategory = managerVm.Categories.First(c => c.FullName == "food:supermarket");
                managerVm.DeleteCategory();
                Assert.NotNull(_service.Store.FindCategory("food:supermarket"));
                Assert.Contains("saved company/companies", lastConfirmMessage);

                // Confirm deleting food:supermarket
                confirmAnswer = true;
                managerVm.DeleteCategory();
                Assert.False(managerVm.HasError);

                // Confirm deleting a conflict candidate
                managerVm.SelectedCategory = managerVm.Categories.First(c => c.FullName == "house:AON");
                managerVm.DeleteCategory();
                Assert.False(managerVm.HasError);
            }
        };

        vm = new MainViewModel(_service, new NoOpLookupService(), dialog);
        vm.LoadCsvFile(csvPath);
        foreach (var group in vm.CompanyGroups)
        {
            group.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CompanyGroup.SelectedCategory))
                {
                    notifiedGroups.Add(group.CanonicalName);
                }
            };
        }

        vm.AvailableCategories.CollectionChanged += (_, e) => events.Add(e.Action);
        vm.OpenCategoryManager();

        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, events);
        Assert.DoesNotContain("food:supermarket", vm.AvailableCategories);
        Assert.DoesNotContain("house:AON", vm.AvailableCategories);

        var ahGroup = vm.CompanyGroups.Single(g => g.CanonicalName == "Albert Heijn");
        var bijenkorfGroup = vm.CompanyGroups.Single(g => g.CanonicalName == "de Bijenkorf");
        var opGroenGroup = vm.CompanyGroups.Single(g => g.CanonicalName == "OpGroen (AON)");

        Assert.Equal("?", ahGroup.SelectedCategory);
        Assert.Equal("?", ahGroup.Transactions[0].ResolvedCategory);
        Assert.Contains("Albert Heijn", notifiedGroups);

        // Unrelated row untouched
        Assert.Equal("clothes", bijenkorfGroup.SelectedCategory);
        Assert.DoesNotContain("de Bijenkorf", notifiedGroups);

        // Conflict candidate removed, remaining 2 still form conflict
        Assert.DoesNotContain("house:AON", opGroenGroup.ConflictCandidates);
        Assert.True(opGroenGroup.HasConflict);
        Assert.Equal(2, opGroenGroup.ConflictCandidates.Count);

        // Verify persistence after reload
        var reloaded = new ConversionService(new JsonStorageService(_storageDir));
        Assert.Null(reloaded.Store.FindCategory("food:supermarket"));
        Assert.Equal("?", reloaded.Store.Companies.First(c => c.CanonicalName == "Albert Heijn").AssignedCategory);
        Assert.DoesNotContain("house:AON", reloaded.Store.Companies.First(c => c.CanonicalName == "OpGroen (AON)").ConflictCandidates);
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
