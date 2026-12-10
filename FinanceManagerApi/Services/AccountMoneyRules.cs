namespace FinanceManagerApi.Services;

/// <summary>Pure calculations shared by account writes, summaries, and tests.</summary>
public static class AccountMoneyRules
{
    private static readonly HashSet<string> AssetTypes = new(StringComparer.Ordinal)
    {
        "lent", "dps", "fdr", "rent_advance", "security_deposit"
    };

    private static readonly HashSet<string> LiabilityTypes = new(StringComparer.Ordinal)
    {
        "borrowed", "loan"
    };

    public static bool IsSupportedType(string type) =>
        AssetTypes.Contains(type) || LiabilityTypes.Contains(type);

    public static bool IsAsset(string type) =>
        AssetTypes.Contains(type);

    public static bool IsLiability(string type) =>
        LiabilityTypes.Contains(type);

    /// <summary>
    /// A transfer changes cash but is neither income nor spending. Opening balances
    /// predate tracking; write-offs are reported on the account only.
    /// </summary>
    public static decimal Transfer(string accountType, string entryKind, decimal principalDelta)
    {
        if (entryKind is "opening" or "write_off")
        {
            return 0m;
        }

        if (AssetTypes.Contains(accountType))
        {
            return -principalDelta;
        }

        if (LiabilityTypes.Contains(accountType))
        {
            return principalDelta;
        }

        throw new ArgumentOutOfRangeException(nameof(accountType), accountType, "Unsupported financial account type.");
    }

    public static decimal CashEffect(
        string accountType,
        string entryKind,
        decimal principalDelta,
        decimal incomeAmount,
        decimal expenseAmount) =>
        incomeAmount - expenseAmount + Transfer(accountType, entryKind, principalDelta);
}
