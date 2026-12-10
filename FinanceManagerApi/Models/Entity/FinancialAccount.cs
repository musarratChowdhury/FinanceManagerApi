namespace FinanceManagerApi.Models.Entity;

/// <summary>
/// A tracked asset or liability. The account balance is derived from its entry ledger.
/// </summary>
public class FinancialAccount
{
    /// <summary>Client-generated UUID; available before an offline account is replayed.</summary>
    public Guid Id { get; set; }

    public string Type { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateOnly OpenedOn { get; set; }
    public DateOnly? DueOn { get; set; }
    public string Status { get; set; } = "active";
    public string? Note { get; set; }
    public decimal? InterestRate { get; set; }
    public int? TenureMonths { get; set; }
    public decimal? InstallmentAmount { get; set; }
    public int? DueDay { get; set; }
    public decimal? ExpectedMaturityAmount { get; set; }

    /// <summary>Set from the authenticated caller; never trusted from a request body.</summary>
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Optimistic concurrency token, incremented for every ledger mutation.</summary>
    public int Version { get; set; }

    public ICollection<AccountEntry> Entries { get; set; } = new List<AccountEntry>();
}
