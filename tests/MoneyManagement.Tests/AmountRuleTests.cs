using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;

namespace MoneyManagement.Tests;

public sealed class AmountRuleTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ConversionService _service;

    public AmountRuleTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mm_amt_{Guid.NewGuid():N}");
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

    [Theory]
    [InlineData(49.99, 49)]
    [InlineData(49.01, 49)]
    [InlineData(-49.99, -49)]
    [InlineData(-49.01, -49)]
    [InlineData(-0.50, 0)]
    [InlineData(0.99, 0)]
    public void TruncatesTowardsZero_PreservingSign(double input, int expected)
    {
        Assert.Equal(expected, AmountRuleService.TruncateTowardsZero((decimal)input));
    }

    [Fact]
    public void NonEmptyAmountList_MatchesSignedIntegerOnly_AndOverridesNonMatchesToQuestionMark()
    {
        var category = _service.CreateCategory("plan", parent: "test", amountValues: [49, 99, 149]);
        var txs = new List<TransactionRecord>
        {
            MakeTx("Acme Plan", 49.95m),   // matches 49
            MakeTx("Acme Plan", 99.20m),   // matches 99
            MakeTx("Acme Plan", -49.95m),  // does NOT match 49 (wrong sign) -> ?
            MakeTx("Acme Plan", 50.00m)    // does NOT match -> ?
        };

        var groups = _service.BuildReviewGroups(txs);
        _service.AssignCategory(groups[0], category.FullName);

        Assert.Equal("test:plan", groups[0].SelectedCategory); // company assignment unchanged
        Assert.True(groups[0].HasAmountWarning);
        Assert.Equal(2, groups[0].AmountMismatchCount);

        Assert.Equal("test:plan", txs[0].ResolvedCategory);
        Assert.False(txs[0].OverriddenByAmountRule);
        Assert.Equal("test:plan", txs[1].ResolvedCategory);
        Assert.False(txs[1].OverriddenByAmountRule);

        Assert.Equal("?", txs[2].ResolvedCategory);
        Assert.True(txs[2].OverriddenByAmountRule);
        Assert.Equal("?", txs[3].ResolvedCategory);
        Assert.True(txs[3].OverriddenByAmountRule);
    }

    [Fact]
    public void NegativeAmountList_DoesNotMatchPositiveAmount()
    {
        var category = _service.CreateCategory("neg", parent: "test", amountValues: [-49]);
        var positive = MakeTx("RefundCo", 49.99m);
        var negative = MakeTx("RefundCo", -49.99m);

        var rules = new AmountRuleService();
        rules.EvaluateTransaction(positive, category);
        rules.EvaluateTransaction(negative, category);

        Assert.Equal("?", positive.ResolvedCategory);
        Assert.Equal("test:neg", negative.ResolvedCategory);
    }

    [Fact]
    public void EmptyAmountList_AppliesCategoryToAllTransactions()
    {
        var category = _service.CreateCategory("all", parent: "test", amountValues: []);
        var rules = new AmountRuleService();

        var tx1 = MakeTx("Any", -123.45m);
        var tx2 = MakeTx("Any", 999.99m);

        rules.EvaluateTransaction(tx1, category);
        rules.EvaluateTransaction(tx2, category);

        Assert.Equal("test:all", tx1.ResolvedCategory);
        Assert.Equal("test:all", tx2.ResolvedCategory);
        Assert.False(tx1.OverriddenByAmountRule);
        Assert.False(tx2.OverriddenByAmountRule);
    }

    [Fact]
    public void SharedCategoryAmountList_AppliesToEveryCompanyAssignedToIt()
    {
        var tx1 = MakeTx("Vandebron Energie B.V.", -145.50m); // matches -145
        var tx2 = MakeTx("GREENCHOICE", -200.00m);            // does NOT match [-145, -159] -> ?

        var groups = _service.BuildReviewGroups([tx1, tx2]);
        Assert.Equal(2, groups.Count);
        Assert.Equal("house:energy", tx1.ResolvedCategory);
        Assert.Equal("?", tx2.ResolvedCategory);
        Assert.True(tx2.OverriddenByAmountRule);

        // Edit shared category list and verify both active groups re-evaluate
        _service.UpdateCategoryAmountValues("house:energy", [-145, -159, -200], groups);
        Assert.Equal("house:energy", tx2.ResolvedCategory);
        Assert.False(tx2.OverriddenByAmountRule);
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
