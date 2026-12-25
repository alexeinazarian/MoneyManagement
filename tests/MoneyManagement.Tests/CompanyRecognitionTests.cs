using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;

namespace MoneyManagement.Tests;

public sealed class CompanyRecognitionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ConversionService _service;

    public CompanyRecognitionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mm_rec_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _service = new ConversionService(new JsonStorageService(Path.Combine(_tempDir, "storage")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void RecognisesAlbertHeijnVariants_AsSingleCompanyGroup()
    {
        var normalizer = new CompanyNameNormalizer(_service.Store.Abbreviations);

        Assert.Equal("albert heijn", normalizer.Normalize("Albert Heijn 1626"));
        Assert.Equal("albert heijn", normalizer.Normalize("AH Leenderweg"));
        Assert.Equal("albert heijn", normalizer.Normalize("AH Eindhoven 8563"));
        Assert.Equal("albert heijn", normalizer.Normalize("AH  Stratumseind 9912!"));

        var transactions = new List<TransactionRecord>
        {
            MakeTx("Albert Heijn 1626", -15.20m),
            MakeTx("AH Leenderweg", -8.99m),
            MakeTx("AH Eindhoven 8563", -42.10m),
            MakeTx("AH Stratumseind 9912", -5.00m)
        };

        var groups = _service.BuildReviewGroups(transactions);
        Assert.Single(groups);
        Assert.Equal("Albert Heijn", groups[0].CanonicalName);
        Assert.Equal("food:supermarket", groups[0].SelectedCategory);
        Assert.Equal(4, groups[0].TransactionCount);
        Assert.Equal(4, groups[0].OriginalNames.Count);
    }

    [Fact]
    public void ExactMatchesTakePrecedence_OverNormalizationForDistinctCategories()
    {
        var transactions = new List<TransactionRecord>
        {
            MakeTx("AH to go ASML 5513", -4.50m),
            MakeTx("Rabobank 3572", -6.00m),
            MakeTx("Rabobank", -6.00m)
        };

        var groups = _service.BuildReviewGroups(transactions);
        Assert.Equal(3, groups.Count);
        Assert.Equal("food:cantine", groups[0].SelectedCategory);
        Assert.Equal("food:cantine", groups[1].SelectedCategory);
        Assert.Equal("bank:rabototaal pakket", groups[2].SelectedCategory);
    }

    [Fact]
    public void DetectsKentekenPrefixes_InDescriptionFields()
    {
        var transactions = new List<TransactionRecord>
        {
            new()
            {
                LineNumber = 1,
                Date = new DateOnly(2025, 1, 10),
                IntegerPartText = "-180",
                DecimalPartText = "00",
                Amount = -180.00m,
                OriginalCompanyName = "Belastingdienst",
                Description = "26-SVH-3 motorrijtuigenbelasting",
                MatchCandidates = ["Belastingdienst", "26-SVH-3 motorrijtuigenbelasting"]
            },
            new()
            {
                LineNumber = 2,
                Date = new DateOnly(2025, 1, 11),
                IntegerPartText = "-120",
                DecimalPartText = "00",
                Amount = -120.00m,
                OriginalCompanyName = "Belastingdienst",
                Description = "Z-652-PD motorrijtuigenbelasting",
                MatchCandidates = ["Belastingdienst", "Z-652-PD motorrijtuigenbelasting"]
            }
        };

        var groups = _service.BuildReviewGroups(transactions);
        Assert.Equal(2, groups.Count);
        Assert.Equal("passat:tax", groups[0].SelectedCategory);
        Assert.Equal("peugeot:tax", groups[1].SelectedCategory);
    }

    [Fact]
    public void UncertainFuzzyMatch_IsNotAutoMergedUntilConfirmed_AndThenRemembered()
    {
        // Slight typo / variant that requires fuzzy matching
        var tx = MakeTx("Albert Heijns XL", -22.00m);
        var groups = _service.BuildReviewGroups([tx]);

        Assert.Single(groups);
        Assert.Equal(MatchKind.FuzzyMatch, groups[0].MatchKind);
        Assert.True(groups[0].RequiresAliasConfirmation);

        // Confirm alias and verify it is saved for future runs
        _service.ConfirmFuzzyAlias(groups[0]);
        Assert.False(groups[0].RequiresAliasConfirmation);
        Assert.Equal(MatchKind.AliasMatch, groups[0].MatchKind);

        var reloaded = new ConversionService(new JsonStorageService(Path.Combine(_tempDir, "storage")));
        var nextGroups = reloaded.BuildReviewGroups([MakeTx("Albert Heijns XL", -10.00m)]);
        Assert.Single(nextGroups);
        Assert.Equal(MatchKind.AliasMatch, nextGroups[0].MatchKind);
        Assert.False(nextGroups[0].RequiresAliasConfirmation);
        Assert.Equal("food:supermarket", nextGroups[0].SelectedCategory);
    }

    [Fact]
    public void OpGroenConflict_IsFlaggedAndUsesQuestionMarkUntilResolved()
    {
        var groups = _service.BuildReviewGroups([MakeTx("OpGroen (VH AON) / KNMV", -56.00m)]);

        Assert.Single(groups);
        Assert.True(groups[0].HasConflict);
        Assert.Equal(MatchKind.Conflict, groups[0].MatchKind);
        Assert.Equal("?", groups[0].SelectedCategory);
        Assert.Contains("house:AON", groups[0].ConflictCandidates);
        Assert.Contains("passat:AON", groups[0].ConflictCandidates);
        Assert.Contains("peugeot:AON", groups[0].ConflictCandidates);

        // Resolving conflict saves user's choice
        _service.AssignCategory(groups[0], "passat:AON");
        Assert.False(groups[0].HasConflict);
        Assert.Equal("passat:AON", groups[0].SelectedCategory);
    }

    private static TransactionRecord MakeTx(string company, decimal amount)
    {
        var intPart = ((int)decimal.Truncate(amount)).ToString();
        var decPart = ((int)(Math.Abs(amount - decimal.Truncate(amount)) * 100)).ToString("00");
        return new TransactionRecord
        {
            LineNumber = 1,
            Date = new DateOnly(2025, 3, 1),
            RawDate = "2025-03-01",
            IntegerPartText = intPart,
            DecimalPartText = decPart,
            Amount = amount,
            OriginalCompanyName = company,
            MatchCandidates = [company]
        };
    }
}
