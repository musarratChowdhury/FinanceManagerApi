namespace FinanceManagerApi.Models.DTO;

public sealed class AccountEntryWriteDto
{
    public Guid Id { get; set; }
    public DateOnly Date { get; set; }
    public string Kind { get; set; } = string.Empty;
    public decimal PrincipalDelta { get; set; }
    public decimal IncomeAmount { get; set; }
    public decimal ExpenseAmount { get; set; }
    public long? IncomeCategoryId { get; set; }
    public long? ExpenseCategoryId { get; set; }
    public string? Note { get; set; }
}

public sealed class CreateFinancialAccountDto
{
    public Guid Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateOnly OpenedOn { get; set; }
    public DateOnly? DueOn { get; set; }
    public string? Note { get; set; }
    public decimal? InterestRate { get; set; }
    public int? TenureMonths { get; set; }
    public decimal? InstallmentAmount { get; set; }
    public int? DueDay { get; set; }
    public decimal? ExpectedMaturityAmount { get; set; }
    public AccountEntryWriteDto? FirstEntry { get; set; }
}

public sealed class UpdateFinancialAccountDto
{
    public string Name { get; set; } = string.Empty;
    public DateOnly? DueOn { get; set; }
    public string Status { get; set; } = "active";
    public string? Note { get; set; }
    public decimal? InterestRate { get; set; }
    public int? TenureMonths { get; set; }
    public decimal? InstallmentAmount { get; set; }
    public int? DueDay { get; set; }
    public decimal? ExpectedMaturityAmount { get; set; }
}

public sealed class FinancialAccountDto
{
    public Guid Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateOnly OpenedOn { get; set; }
    public DateOnly? DueOn { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Note { get; set; }
    public decimal? InterestRate { get; set; }
    public int? TenureMonths { get; set; }
    public decimal? InstallmentAmount { get; set; }
    public int? DueDay { get; set; }
    public decimal? ExpectedMaturityAmount { get; set; }
    public decimal Outstanding { get; set; }
    public int Version { get; set; }
    public IReadOnlyList<AccountEntryDto> Entries { get; set; } = Array.Empty<AccountEntryDto>();
}

public sealed class AccountEntryDto
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public DateOnly Date { get; set; }
    public string Kind { get; set; } = string.Empty;
    public decimal PrincipalDelta { get; set; }
    public decimal IncomeAmount { get; set; }
    public decimal ExpenseAmount { get; set; }
    public long? LinkedExpenseId { get; set; }
    public long? LinkedIncomeId { get; set; }
    public string? Note { get; set; }
    public decimal Transfer { get; set; }
    public decimal CashEffect { get; set; }
}

public sealed class FinancialAccountSummaryDto
{
    public decimal OwedToYou { get; set; }
    public decimal YouOwe { get; set; }
    public decimal DpsAndFdr { get; set; }
    public decimal AdvancesAndDeposits { get; set; }
    public decimal NetPositionExcludingCash => OwedToYou + DpsAndFdr + AdvancesAndDeposits - YouOwe;
    public IReadOnlyList<UpcomingAccountDueDto> UpcomingDues { get; set; } = Array.Empty<UpcomingAccountDueDto>();
    /// <summary>Signed net transfer by yyyy-MM; retained for API consumers that need a net figure.</summary>
    public IReadOnlyDictionary<string, decimal> TransfersByMonth { get; set; } = new Dictionary<string, decimal>();
    public IReadOnlyDictionary<string, decimal> MoneyMovedInByMonth { get; set; } = new Dictionary<string, decimal>();
    public IReadOnlyDictionary<string, decimal> MoneyMovedOutByMonth { get; set; } = new Dictionary<string, decimal>();
}

public sealed class UpcomingAccountDueDto
{
    public Guid AccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    public decimal Outstanding { get; set; }
}

public sealed class AccountServiceException : Exception
{
    public AccountServiceException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }
}
