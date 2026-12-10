using FinanceManagerApi.Services;

namespace FinanceManagerApi.Moq;

public class AccountMoneyRulesTests
{
    public static IEnumerable<object[]> CashEffectCases => new[]
    {
        new object[] { "Lend 5,000", "lent", "disbursement", 5000m, 0m, 0m, -5000m },
        new object[] { "Repayment plus interest", "lent", "repayment", -5000m, 500m, 0m, 5500m },
        new object[] { "Borrow 2,000", "borrowed", "disbursement", 2000m, 0m, 0m, 2000m },
        new object[] { "EMI with 2,000 interest", "loan", "repayment", -8000m, 0m, 2000m, -10000m },
        new object[] { "DPS installment", "dps", "installment", 5000m, 0m, 0m, -5000m },
        new object[] { "DPS maturity", "dps", "maturity", -60000m, 10000m, 0m, 70000m },
        new object[] { "Rent applied from advance", "rent_advance", "adjustment", -3000m, 0m, 3000m, 0m },
        new object[] { "Security deposit returned with deduction", "security_deposit", "refund", -20000m, 0m, 2000m, 18000m },
        new object[] { "Existing loan opening balance", "loan", "opening", 100000m, 0m, 0m, 0m },
    };

    [Theory]
    [MemberData(nameof(CashEffectCases))]
    public void CashEffect_MatchesLedgerRules(
        string name,
        string accountType,
        string entryKind,
        decimal principalDelta,
        decimal income,
        decimal expense,
        decimal expected)
    {
        var actual = AccountMoneyRules.CashEffect(
            accountType,
            entryKind,
            principalDelta,
            income,
            expense);

        Assert.True(actual == expected, $"{name}: expected {expected}, got {actual}.");
    }

    [Fact]
    public void WriteOff_DoesNotChangeCashEvenWhenAssetPrincipalIsReduced()
    {
        Assert.Equal(0m, AccountMoneyRules.CashEffect("lent", "write_off", -5000m, 0m, 0m));
    }

    [Fact]
    public void TypeClassification_CoversEveryPlannedAccountType()
    {
        Assert.All(
            new[] { "lent", "dps", "fdr", "rent_advance", "security_deposit" },
            type => Assert.True(AccountMoneyRules.IsAsset(type)));
        Assert.All(
            new[] { "borrowed", "loan" },
            type => Assert.True(AccountMoneyRules.IsLiability(type)));
        Assert.All(
            new[] { "lent", "borrowed", "loan", "dps", "fdr", "rent_advance", "security_deposit" },
            type => Assert.True(AccountMoneyRules.IsSupportedType(type)));
    }
}
