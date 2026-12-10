namespace FinanceManagerApi.Models.Entity;

/// <summary>
/// One immutable-in-meaning financial event. Outstanding principal is derived by summing
/// PrincipalDelta; cash-flow records are linked by their existing database IDs.
/// </summary>
public class AccountEntry
{
    /// <summary>Client-generated UUID; also serves as the POST idempotency key.</summary>
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }
    public FinancialAccount? Account { get; set; }
    public DateOnly Date { get; set; }
    public string Kind { get; set; } = string.Empty;
    public decimal PrincipalDelta { get; set; }
    public decimal IncomeAmount { get; set; }
    public decimal ExpenseAmount { get; set; }
    public long? LinkedExpenseId { get; set; }
    public long? LinkedIncomeId { get; set; }
    public string? Note { get; set; }

    /// <summary>Mirrors the account owner for safe, scoped entry queries.</summary>
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
