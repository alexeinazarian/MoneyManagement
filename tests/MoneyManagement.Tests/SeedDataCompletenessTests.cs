using MoneyManagement.Core.Data;

namespace MoneyManagement.Tests;

public sealed class SeedDataCompletenessTests
{
    [Fact]
    public void SeedData_ContainsSpecialUnknownCategoryAndImportedCCodeMappings()
    {
        var store = SeedData.CreateDefaultStore();

        var unknown = store.FindCategory("?");
        Assert.NotNull(unknown);
        Assert.True(unknown!.IsSystem);
        Assert.Empty(unknown.AmountValues);

        // Verify key amount-dependent categories imported from C code
        Assert.Equal([-6, 0], store.FindCategory("bank:rabototaal pakket")!.AmountValues.OrderBy(v => v));
        Assert.Equal([-9], store.FindCategory("fiets:InShared")!.AmountValues);
        Assert.Equal([-17, -14], store.FindCategory("phone:tele2")!.AmountValues.OrderBy(v => v));
        Assert.Equal([-51, -38], store.FindCategory("phone:online")!.AmountValues.OrderBy(v => v));
        Assert.Equal([-159, -145], store.FindCategory("house:energy")!.AmountValues.OrderBy(v => v));
        Assert.Equal([-10, -5], store.FindCategory("phone:simple")!.AmountValues.OrderBy(v => v));
        Assert.Equal([-14], store.FindCategory("phone:odido")!.AmountValues);
        Assert.Equal([-45, -6], store.FindCategory("house:AON")!.AmountValues.OrderBy(v => v));
        Assert.Equal([-56], store.FindCategory("passat:AON")!.AmountValues);
        Assert.Equal([-54], store.FindCategory("peugeot:AON")!.AmountValues);

        // Verify kenteken prefixes
        Assert.Contains(store.Companies, c => c.KentekenPrefixes.Contains("26-SVH-3") && c.AssignedCategory == "passat:tax");
        Assert.Contains(store.Companies, c => c.KentekenPrefixes.Contains("Z-652-PD") && c.AssignedCategory == "peugeot:tax");

        // Verify OpGroen conflict imported
        var opGroen = store.Companies.First(c => c.Aliases.Contains("OpGroen (VH AON) / KNMV"));
        Assert.True(opGroen.HasConflict);
        Assert.Equal(3, opGroen.ConflictCandidates.Count);
    }
}
