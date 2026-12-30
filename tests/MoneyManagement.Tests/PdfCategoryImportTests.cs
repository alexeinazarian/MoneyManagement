using System.Collections.Specialized;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;
using MoneyManagement.Core.ViewModels;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace MoneyManagement.Tests;

public sealed class PdfCategoryImportTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _storageDir;

    private static string SamplePdfPath => Path.Combine(AppContext.BaseDirectory, "SampleData", "categories.pdf");

    public PdfCategoryImportTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mm_pdf_{Guid.NewGuid():N}");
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
    public void RealCategoriesPdf_ParsesExactCountsHierarchyAndExclusions()
    {
        Assert.True(File.Exists(SamplePdfPath), $"Missing sample PDF fixture at {SamplePdfPath}");

        var parser = new CategoryListPdfParser();
        var report = parser.ParseFile(SamplePdfPath);

        Assert.Equal(4, report.PageCount);
        Assert.Equal(184, report.TotalEntryCount);
        Assert.Equal(169, report.ImportableCount);
        Assert.Equal(15, report.ExcludedByTypeCount);
        Assert.Equal(0, report.SkippedExcludedParentCount);

        var importablePaths = report.Entries
            .Where(e => e.IsImportable)
            .Select(e => e.FullPath)
            .ToList();

        Assert.Contains("?", importablePaths);
        Assert.Contains("salary:ASML", importablePaths);
        Assert.Contains("food:supermarket", importablePaths);
        Assert.Contains("health:eigen_risico:mama", importablePaths);
        Assert.Contains("MANT:auto:gas", importablePaths);
        Assert.Contains("outdoor:film", importablePaths);
        Assert.Contains("outdoor:museum", importablePaths);
        Assert.Contains("outdoor:teatr", importablePaths);
        Assert.Contains("outdoor:workshop", importablePaths);
        Assert.Contains("Thrown Away Money", importablePaths);
        Assert.Contains("bank:rabototaal pakket", importablePaths);
        Assert.Contains("travel:ov-chipkaart", importablePaths);
        Assert.Contains("x", importablePaths);

        // Same subcategory name under different parents kept distinct
        Assert.Contains("arteon:gas", importablePaths);
        Assert.Contains("aygo:gas", importablePaths);
        Assert.Contains("passat:gas", importablePaths);
        Assert.Contains("peugeot:gas", importablePaths);

        // Excluded entries must NOT be importable
        Assert.DoesNotContain("Not Sure, Biz", importablePaths);
        Assert.DoesNotContain("[Rabobank]", importablePaths);
        Assert.Contains(report.ExcludedByTypeEntries, e => e.FullPath == "Not Sure, Biz" && e.Type == "Business Expense");
        Assert.Contains(report.ExcludedByTypeEntries, e => e.FullPath == "[Rabobank]" && e.Type == "Transfer");

        // No leakage from Hide, Type, or Tax Line Item columns
        Assert.DoesNotContain(importablePaths, p =>
            p == "T" ||
            p.Contains("Personal Expense", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Personal Income", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("Schedule ", StringComparison.OrdinalIgnoreCase));

        // '?' is shown as already existing in preview
        var preview = new PdfImportPreviewViewModel(report, [CategoryDefinition.FromFullName("?", isSystem: true)]);
        var unknownItem = preview.Items.Single(i => i.FullPath == "?");
        Assert.True(unknownItem.AlreadyExists);
        Assert.False(unknownItem.IsNew);
        Assert.False(unknownItem.CanSelect);
        Assert.Equal(168, preview.NewCount);
        Assert.Equal(1, preview.AlreadyExistingCount);
    }

    [Fact]
    public void ImportIntoEmptyStore_ImportsAllNewExceptQuestionMark_UnlinkedEmptyAmounts_AndPersistsAcrossRestart()
    {
        var storage = new JsonStorageService(_storageDir);
        var service = new ConversionService(storage);
        service.Store.Categories.Clear();
        service.Store.Companies.Clear();
        service.Store.EnsureUnknownCategory();
        storage.SaveData(service.Store);

        var report = new CategoryListPdfParser().ParseFile(SamplePdfPath);
        var preview = new PdfImportPreviewViewModel(report, service.Store.Categories);
        var summary = service.ImportCategoriesFromPdf(report, preview.GetSelectedNewFullPaths());

        Assert.Equal(184, summary.TotalEntriesInPdf);
        Assert.Equal(15, summary.ExcludedByTypeCount);
        Assert.Equal(1, summary.AlreadyExistingCount); // "?"
        Assert.Equal(168, summary.AddedCount);
        Assert.Empty(service.Store.Companies);

        // Reload to confirm persistence across restart
        var reloaded = new ConversionService(new JsonStorageService(_storageDir));
        Assert.Equal(169, reloaded.Store.Categories.Count);
        Assert.All(reloaded.Store.Categories, c => Assert.Empty(c.AmountValues));
        Assert.NotNull(reloaded.Store.FindCategory("health:eigen_risico:mama"));
        Assert.NotNull(reloaded.Store.FindCategory("MANT:auto:gas"));
        Assert.NotNull(reloaded.Store.FindCategory("outdoor:film"));
        Assert.Equal("health:eigen_risico", reloaded.Store.FindCategory("health:eigen_risico:mama")!.Parent);
        Assert.Equal("mama", reloaded.Store.FindCategory("health:eigen_risico:mama")!.Name);

        // Re-importing same PDF adds nothing
        var secondSummary = reloaded.ImportCategoriesFromPdf(report, new PdfImportPreviewViewModel(report, reloaded.Store.Categories).GetSelectedNewFullPaths());
        Assert.Equal(0, secondSummary.AddedCount);
        Assert.Equal(169, secondSummary.AlreadyExistingCount);
        Assert.Contains("already exist", secondSummary.FormatReport(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ImportPreservesExistingCategoriesAssignmentsAliasesAndAmountLists_AndMatchesCaseAndWhitespaceInsensitively()
    {
        var storage = new JsonStorageService(_storageDir);
        var service = new ConversionService(storage);
        service.Store.Categories.Clear();
        service.Store.Companies.Clear();
        service.Store.EnsureUnknownCategory();
        // Existing category with different case and extra spaces + amount list + company assignment
        service.Store.Categories.Add(new CategoryDefinition
        {
            Parent = "Food ",
            Name = " Supermarket",
            AmountValues = [-10, -25]
        });
        service.Store.Categories.Add(new CategoryDefinition
        {
            Parent = null,
            Name = "CustomOnly",
            AmountValues = [42]
        });
        service.Store.Companies.Add(new CompanyProfile
        {
            CanonicalName = "Albert Heijn",
            NormalizedName = "albert heijn",
            AssignedCategory = "Food : Supermarket",
            Aliases = ["AH 1626"]
        });
        storage.SaveData(service.Store);

        var pdfBytes = BuildSyntheticPdf(
            [
                (0, "food", "Personal Expense"),
                (1, "supermarket", "Personal Expense"),
                (1, "bakery", "Personal Expense"),
                (0, "Not Sure, Biz", "Business Expense"),
                (1, "sub_of_excluded", "Personal Expense"),
                (0, "arteon", "Personal Expense"),
                (1, "gas", "Personal Expense"),
                (0, "passat", "Personal Expense"),
                (1, "gas", "Personal Expense")
            ]);

        using var ms = new MemoryStream(pdfBytes);
        var report = new CategoryListPdfParser().ParseStream(ms);

        // Subcategory under excluded parent must be skipped, not imported
        var skipped = report.Entries.Single(e => e.Name == "sub_of_excluded");
        Assert.True(skipped.HasExcludedParent);
        Assert.False(skipped.IsImportable);

        var preview = new PdfImportPreviewViewModel(report, service.Store.Categories);
        var skippedPreview = preview.Items.Single(i => i.Name == "sub_of_excluded");
        Assert.False(skippedPreview.CanSelect);
        Assert.Contains("excluded", skippedPreview.StatusText, StringComparison.OrdinalIgnoreCase);

        // Existing "Food : Supermarket" matches "food:supermarket" case/space-insensitively
        var existingSupermarket = preview.Items.Single(i => i.FullPath == "food:supermarket");
        Assert.True(existingSupermarket.AlreadyExists);

        var summary = service.ImportCategoriesFromPdf(report, preview.GetSelectedNewFullPaths());
        Assert.Contains("food:bakery", summary.AddedCategoryPaths);
        Assert.Contains("arteon:gas", summary.AddedCategoryPaths);
        Assert.Contains("passat:gas", summary.AddedCategoryPaths);
        Assert.DoesNotContain("food:supermarket", summary.AddedCategoryPaths);
        Assert.DoesNotContain(summary.AddedCategoryPaths, p => p.Contains("sub_of_excluded"));

        // Existing category, amount list, assignment, and CustomOnly category are completely unchanged
        var kept = service.Store.Categories.Single(c => c.Name.Trim() == "Supermarket");
        Assert.Equal("Food ", kept.Parent);
        Assert.Equal(" Supermarket", kept.Name);
        Assert.Equal([-10, -25], kept.AmountValues);
        Assert.NotNull(service.Store.FindCategory("CustomOnly"));
        Assert.Equal("Food : Supermarket", service.Store.Companies.Single(c => c.CanonicalName == "Albert Heijn").AssignedCategory);
        Assert.Contains("AH 1626", service.Store.Companies.Single(c => c.CanonicalName == "Albert Heijn").Aliases);
        // New subcategory does NOT inherit parent's amount list
        Assert.Empty(service.Store.FindCategory("food:bakery")!.AmountValues);
    }

    [Fact]
    public void PreviewDeselection_AutoIncludesAncestors_AndCancelLeavesDataUnchanged()
    {
        var service = new ConversionService(new JsonStorageService(_storageDir));
        var pdfBytes = BuildSyntheticPdf(
            [
                (0, "health", "Personal Expense"),
                (1, "eigen_risico", "Personal Expense"),
                (2, "mama", "Personal Expense"),
                (2, "papa", "Personal Expense")
            ]);

        using var ms = new MemoryStream(pdfBytes);
        var report = new CategoryListPdfParser().ParseStream(ms);

        // Deselect parent -> descendants deselect; select grandchild -> ancestors auto-select
        var preview = new PdfImportPreviewViewModel(report, service.Store.Categories);
        preview.Items.Single(i => i.FullPath == "health").IsSelected = false;
        Assert.Empty(preview.GetSelectedNewFullPaths());

        preview.Items.Single(i => i.FullPath == "health:eigen_risico:mama").IsSelected = true;
        var selected = preview.GetSelectedNewFullPaths();
        Assert.Contains("health", selected);
        Assert.Contains("health:eigen_risico", selected);
        Assert.Contains("health:eigen_risico:mama", selected);
        Assert.DoesNotContain("health:eigen_risico:papa", selected);

        // Cancel preview leaves store unchanged
        var initialCount = service.Store.Categories.Count;
        var managerVm = new CategoryManagerViewModel(
            service,
            pickPdfFile: () => WriteTempPdf("cancel.pdf", pdfBytes),
            showImportPreview: (_, _) => null);
        managerVm.ImportCategoriesFromPdf();
        Assert.Equal(initialCount, service.Store.Categories.Count);

        // Commit only selected subset
        var summary = service.ImportCategoriesFromPdf(report, selected);
        Assert.Equal(["health", "health:eigen_risico", "health:eigen_risico:mama"], summary.AddedCategoryPaths);
        Assert.Null(service.Store.FindCategory("health:eigen_risico:papa"));
    }

    [Fact]
    public void QifWriter_OutputsFullThirdLevelCategoryPath()
    {
        var tx = new TransactionRecord
        {
            LineNumber = 1,
            Date = new DateOnly(2026, 12, 30),
            IntegerPartText = "-75",
            DecimalPartText = "50",
            Amount = -75.50m,
            OriginalCompanyName = "Apotheek",
            ResolvedCategory = "health:eigen_risico:mama"
        };

        var qif = new QifWriter().FormatQif([tx], "\n");
        Assert.Equal("D12/30'26\nU-75.50\nT-75.50\nLhealth:eigen_risico:mama\n^\n", qif);
    }

    [Fact]
    public void MainViewModel_PdfImportRefreshesDropdownsWithoutReset()
    {
        var service = new ConversionService(new JsonStorageService(_storageDir));
        var csvPath = Path.Combine(_tempDir, "sample.csv");
        File.WriteAllText(csvPath,
            "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n" +
            "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2025-03-10\",\"2025-03-10\",\"-12,34\",\"100,00\",\"\",\"Albert Heijn 1626\"\n");

        var events = new List<NotifyCollectionChangedAction>();
        var dialog = new ImportDialogStub
        {
            OnOpenCategoryManager = () =>
            {
                var report = new CategoryListPdfParser().ParseFile(SamplePdfPath);
                service.ImportCategoriesFromPdf(report, new PdfImportPreviewViewModel(report, service.Store.Categories).GetSelectedNewFullPaths());
            }
        };

        var vm = new MainViewModel(service, new NoOpLookupStub(), dialog);
        vm.LoadCsvFile(csvPath);
        vm.AvailableCategories.CollectionChanged += (_, e) => events.Add(e.Action);

        vm.OpenCategoryManager();

        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, events);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Remove, events);
        Assert.Contains("health:eigen_risico:mama", vm.AvailableCategories);
        Assert.Equal("food:supermarket", vm.CompanyGroups.Single().SelectedCategory);
    }

    [Fact]
    public void InvalidOrNonCategoryListPdf_ThrowsClearErrorAndSavesNothing()
    {
        var parser = new CategoryListPdfParser();

        // Not a valid PDF
        var garbagePath = Path.Combine(_tempDir, "not_a_pdf.pdf");
        File.WriteAllText(garbagePath, "hello world");
        Assert.Throws<PdfImportException>(() => parser.ParseFile(garbagePath));

        // Valid PDF, but not a Category List report
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4);
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        page.AddText("Monthly Bank Statement", 14, new PdfPoint(50, 780), font);
        page.AddText("Some unrelated text", 11, new PdfPoint(50, 750), font);
        var nonReportBytes = builder.Build();

        using var ms = new MemoryStream(nonReportBytes);
        var ex = Assert.Throws<PdfImportException>(() => parser.ParseStream(ms));
        Assert.Contains("Category List", ex.Message);
    }

    private string WriteTempPdf(string fileName, byte[] bytes)
    {
        var path = Path.Combine(_tempDir, fileName);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] BuildSyntheticPdf(IReadOnlyList<(int Level, string Name, string Type)> rows)
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4);
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        page.AddText("Category List", 14, new PdfPoint(250, 794), font);
        page.AddText("30/12/2026 - test", 10, new PdfPoint(36, 780), font);
        page.AddText("Page 1", 10, new PdfPoint(530, 780), font);
        page.AddText("Category", 10, new PdfPoint(86, 766), font);
        page.AddText("Hide", 10, new PdfPoint(222, 766), font);
        page.AddText("Type", 10, new PdfPoint(245, 766), font);
        page.AddText("Tax Line Item", 10, new PdfPoint(355, 766), font);

        var y = 746.0;
        foreach (var (level, name, type) in rows)
        {
            var x = 86.0 + level * 8.0;
            page.AddText(name, 10, new PdfPoint(x, y), font);
            page.AddText(type, 10, new PdfPoint(245, y), font);
            y -= 14.0;
        }

        return builder.Build();
    }

    private sealed class NoOpLookupStub : IOnlineCompanyLookupService
    {
        public Task<OnlineLookupResult> LookupAsync(string companyName, IReadOnlyCollection<CategoryDefinition> existingCategories, CancellationToken cancellationToken = default)
            => Task.FromResult(new OnlineLookupResult { QueryCompanyName = companyName, ProposedCategory = "?" });
    }

    private sealed class ImportDialogStub : IDialogService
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
