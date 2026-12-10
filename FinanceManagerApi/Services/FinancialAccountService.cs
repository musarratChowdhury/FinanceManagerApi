using System.Data;
using FinanceManagerApi.DbContext;
using FinanceManagerApi.Models.DTO;
using FinanceManagerApi.Models.Entity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FinanceManagerApi.Services;

public interface IFinancialAccountService
{
    Task<IReadOnlyList<FinancialAccountDto>> GetAllAsync(string? type, string? status);
    Task<FinancialAccountDto?> GetByIdAsync(Guid id);
    Task<FinancialAccountDto> CreateAsync(CreateFinancialAccountDto request);
    Task<FinancialAccountDto?> UpdateAsync(Guid id, UpdateFinancialAccountDto request);
    Task<bool> DeleteAsync(Guid id);
    Task<AccountEntryDto?> CreateEntryAsync(Guid accountId, AccountEntryWriteDto request);
    Task<AccountEntryDto?> UpdateEntryAsync(Guid entryId, AccountEntryWriteDto request);
    Task<bool> DeleteEntryAsync(Guid entryId);
    Task<FinancialAccountSummaryDto> GetSummaryAsync(DateOnly asOf);
}

/// <summary>
/// Owner-scoped account and entry ledger. Linked cash rows and ledger changes are saved in one
/// database transaction; balances and cash effects are always derived from the ledger.
/// </summary>
public sealed class FinancialAccountService : IFinancialAccountService
{
    private static readonly HashSet<string> EntryKinds = new(StringComparer.Ordinal)
    {
        "opening", "disbursement", "repayment", "installment", "adjustment",
        "refund", "maturity", "write_off"
    };

    private readonly FinanceDbContext _db;
    private readonly ICurrentUser _currentUser;

    public FinancialAccountService(FinanceDbContext db, ICurrentUser currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<FinancialAccountDto>> GetAllAsync(string? type, string? status)
    {
        var ownerId = _currentUser.UserId;
        var query = _db.FinancialAccounts
            .AsNoTracking()
            .Include(account => account.Entries)
            .Where(account => account.CreatedBy == ownerId);

        if (!string.IsNullOrWhiteSpace(type))
        {
            var normalizedType = NormalizeType(type);
            query = query.Where(account => account.Type == normalizedType);
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim().ToLowerInvariant();
            query = query.Where(account => account.Status == normalizedStatus);
        }

        var accounts = await query
            .OrderBy(account => account.Name)
            .ToListAsync();
        return accounts.Select(ToDto).ToList();
    }

    public async Task<FinancialAccountDto?> GetByIdAsync(Guid id)
    {
        var ownerId = _currentUser.UserId;
        var account = await _db.FinancialAccounts
            .AsNoTracking()
            .Include(item => item.Entries)
            .FirstOrDefaultAsync(item => item.Id == id && item.CreatedBy == ownerId);
        return account is null ? null : ToDto(account);
    }

    public async Task<FinancialAccountDto> CreateAsync(CreateFinancialAccountDto request)
    {
        var ownerId = _currentUser.UserId;
        if (request.Id == Guid.Empty)
        {
            throw Invalid("A client-generated account id is required.");
        }

        var existing = await _db.FinancialAccounts
            .AsNoTracking()
            .Include(account => account.Entries)
            .FirstOrDefaultAsync(account => account.Id == request.Id);
        if (existing is not null)
        {
            if (existing.CreatedBy != ownerId)
            {
                throw Conflict("This account id is already in use.");
            }
            return ToDto(existing);
        }

        var type = NormalizeType(request.Type);
        ValidateAccountFields(type, request.Name, request.OpenedOn, request.DueOn,
            request.InterestRate, request.TenureMonths, request.InstallmentAmount,
            request.DueDay, request.ExpectedMaturityAmount);

        var account = new FinancialAccount
        {
            Id = request.Id,
            Type = type,
            Name = request.Name.Trim(),
            OpenedOn = request.OpenedOn,
            DueOn = request.DueOn,
            Status = "active",
            Note = CleanNote(request.Note),
            InterestRate = request.InterestRate,
            TenureMonths = request.TenureMonths,
            InstallmentAmount = request.InstallmentAmount,
            DueDay = request.DueDay,
            ExpectedMaturityAmount = request.ExpectedMaturityAmount,
            CreatedBy = ownerId,
            CreatedAt = DateTime.UtcNow
        };

        AccountEntry? firstEntry = null;
        Expense? linkedExpense = null;
        Income? linkedIncome = null;
        if (request.FirstEntry is not null)
        {
            ValidateEntry(type, request.FirstEntry, requireId: true);
            firstEntry = MakeEntry(account, request.FirstEntry, ownerId);
            ValidateLedger(type, Array.Empty<AccountEntry>(), firstEntry, null);
            _db.AccountEntries.Add(firstEntry);
            (linkedExpense, linkedIncome) = await AddLinkedRowsAsync(account, firstEntry, request.FirstEntry, ownerId);
            account.Version = 1;
        }

        _db.FinancialAccounts.Add(account);
        await SaveAtomicAsync(async () =>
        {
            await SaveWithConcurrencyAsync();
            if (firstEntry is not null)
            {
                await SaveLinkedIdsAsync(firstEntry, linkedExpense, linkedIncome);
            }
        });

        return await GetByIdAsync(account.Id) ?? ToDto(account);
    }

    public async Task<FinancialAccountDto?> UpdateAsync(Guid id, UpdateFinancialAccountDto request)
    {
        var ownerId = _currentUser.UserId;
        var account = await _db.FinancialAccounts
            .Include(item => item.Entries)
            .FirstOrDefaultAsync(item => item.Id == id && item.CreatedBy == ownerId);
        if (account is null)
        {
            return null;
        }

        var status = request.Status?.Trim().ToLowerInvariant();
        if (status is not ("active" or "closed"))
        {
            throw Invalid("Status must be active or closed.");
        }
        if (status == "closed" && account.Entries.Sum(entry => entry.PrincipalDelta) != 0m)
        {
            throw Invalid("An account can be closed only when its outstanding principal is zero.");
        }
        ValidateAccountFields(account.Type, request.Name, account.OpenedOn, request.DueOn,
            request.InterestRate, request.TenureMonths, request.InstallmentAmount,
            request.DueDay, request.ExpectedMaturityAmount);

        account.Name = request.Name.Trim();
        account.DueOn = request.DueOn;
        account.Status = status;
        account.Note = CleanNote(request.Note);
        account.InterestRate = request.InterestRate;
        account.TenureMonths = request.TenureMonths;
        account.InstallmentAmount = request.InstallmentAmount;
        account.DueDay = request.DueDay;
        account.ExpectedMaturityAmount = request.ExpectedMaturityAmount;
        account.Version++;

        await SaveAtomicAsync(SaveWithConcurrencyAsync);
        return await GetByIdAsync(id);
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var ownerId = _currentUser.UserId;
        var account = await _db.FinancialAccounts
            .Include(item => item.Entries)
            .FirstOrDefaultAsync(item => item.Id == id && item.CreatedBy == ownerId);
        if (account is null)
        {
            return false;
        }

        await SaveAtomicAsync(async () =>
        {
            var entryIds = account.Entries.Select(entry => entry.Id).ToArray();
            await RemoveLinkedRecordsAsync(entryIds, ownerId);
            _db.AccountEntries.RemoveRange(account.Entries);
            _db.FinancialAccounts.Remove(account);
            await SaveWithConcurrencyAsync();
        });
        return true;
    }

    public async Task<AccountEntryDto?> CreateEntryAsync(Guid accountId, AccountEntryWriteDto request)
    {
        var ownerId = _currentUser.UserId;
        if (request.Id == Guid.Empty)
        {
            throw Invalid("A client-generated entry id is required.");
        }

        var duplicate = await _db.AccountEntries
            .AsNoTracking()
            .FirstOrDefaultAsync(entry => entry.Id == request.Id);
        if (duplicate is not null)
        {
            if (duplicate.CreatedBy != ownerId || duplicate.AccountId != accountId)
            {
                throw Conflict("This entry id is already in use.");
            }
            return ToDto(duplicate, duplicate.Account?.Type ?? await GetAccountTypeAsync(accountId, ownerId));
        }

        var account = await _db.FinancialAccounts
            .Include(item => item.Entries)
            .FirstOrDefaultAsync(item => item.Id == accountId && item.CreatedBy == ownerId);
        if (account is null)
        {
            return null;
        }
        if (account.Status != "active")
        {
            throw Invalid("Reopen the account before adding entries.");
        }
        ValidateEntry(account.Type, request, requireId: true);
        await ValidateRentMonthAsync(account, request, null);

        var entry = MakeEntry(account, request, ownerId);
        ValidateLedger(account.Type, account.Entries, entry, null);
        var (expense, income) = await AddLinkedRowsAsync(account, entry, request, ownerId);
        account.Version++;

        await SaveAtomicAsync(async () =>
        {
            _db.AccountEntries.Add(entry);
            UpdateAccountStatus(account, account.Entries.Sum(item => item.PrincipalDelta));
            await SaveWithConcurrencyAsync();
            await SaveLinkedIdsAsync(entry, expense, income);
        });

        return ToDto(entry, account.Type);
    }

    public async Task<AccountEntryDto?> UpdateEntryAsync(Guid entryId, AccountEntryWriteDto request)
    {
        var ownerId = _currentUser.UserId;
        var entry = await _db.AccountEntries
            .Include(item => item.Account)
            .FirstOrDefaultAsync(item => item.Id == entryId && item.CreatedBy == ownerId);
        if (entry?.Account is null)
        {
            return null;
        }

        var account = await _db.FinancialAccounts
            .Include(item => item.Entries)
            .FirstAsync(item => item.Id == entry.AccountId && item.CreatedBy == ownerId);
        request.Id = entry.Id;
        ValidateEntry(account.Type, request, requireId: false);
        await ValidateRentMonthAsync(account, request, entry.Id);

        var proposed = MakeEntry(account, request, ownerId);
        proposed.Id = entry.Id;
        proposed.CreatedAt = entry.CreatedAt;
        ValidateLedger(account.Type, account.Entries, proposed, entry.Id);

        var expense = await _db.Expenses.FirstOrDefaultAsync(row => row.AccountEntryId == entry.Id && row.CreatedBy == ownerId);
        var income = await _db.Incomes.FirstOrDefaultAsync(row => row.AccountEntryId == entry.Id && row.CreatedBy == ownerId);

        entry.Date = proposed.Date;
        entry.Kind = proposed.Kind;
        entry.PrincipalDelta = proposed.PrincipalDelta;
        entry.IncomeAmount = proposed.IncomeAmount;
        entry.ExpenseAmount = proposed.ExpenseAmount;
        entry.Note = proposed.Note;
        var (updatedExpense, updatedIncome) = await SyncLinkedRowsAsync(
            account, entry, request, ownerId, expense, income);
        account.Version++;
        UpdateAccountStatus(account, account.Entries.Sum(item => item.PrincipalDelta));

        await SaveAtomicAsync(async () =>
        {
            await SaveWithConcurrencyAsync();
            await SaveLinkedIdsAsync(entry, updatedExpense, updatedIncome);
        });

        return ToDto(entry, account.Type);
    }

    public async Task<bool> DeleteEntryAsync(Guid entryId)
    {
        var ownerId = _currentUser.UserId;
        var entry = await _db.AccountEntries
            .Include(item => item.Account)
            .FirstOrDefaultAsync(item => item.Id == entryId && item.CreatedBy == ownerId);
        if (entry?.Account is null)
        {
            return false;
        }

        var account = await _db.FinancialAccounts
            .Include(item => item.Entries)
            .FirstAsync(item => item.Id == entry.AccountId && item.CreatedBy == ownerId);
        var remaining = account.Entries.Where(item => item.Id != entry.Id).ToList();
        ValidateLedger(account.Type, remaining, null, null);

        await SaveAtomicAsync(async () =>
        {
            await RemoveLinkedRecordsAsync(new[] { entry.Id }, ownerId);
            _db.AccountEntries.Remove(entry);
            account.Version++;
            account.Entries = remaining;
            UpdateAccountStatus(account, remaining.Sum(item => item.PrincipalDelta));
            await SaveWithConcurrencyAsync();
        });
        return true;
    }

    public async Task<FinancialAccountSummaryDto> GetSummaryAsync(DateOnly asOf)
    {
        var ownerId = _currentUser.UserId;
        var accounts = await _db.FinancialAccounts
            .AsNoTracking()
            .Include(account => account.Entries)
            .Where(account => account.CreatedBy == ownerId)
            .ToListAsync();

        decimal Sum(params string[] types) => accounts
            .Where(account => types.Contains(account.Type, StringComparer.Ordinal))
            .Sum(account => account.Entries.Sum(entry => entry.PrincipalDelta));

        var dues = accounts
            .Where(account => account.Status == "active")
            .Select(account => new { Account = account, DueDate = NextDueDate(account, asOf) })
            .Where(item => item.DueDate.HasValue && item.DueDate.Value <= asOf.AddDays(30))
            .Select(item => new UpcomingAccountDueDto
            {
                AccountId = item.Account.Id,
                Name = item.Account.Name,
                Type = item.Account.Type,
                DueDate = item.DueDate!.Value,
                Outstanding = item.Account.Entries.Sum(entry => entry.PrincipalDelta)
            })
            .OrderBy(item => item.DueDate >= asOf ? 1 : 0)
            .ThenBy(item => item.DueDate)
            .ToList();

        var transferRows = accounts.SelectMany(account => account.Entries.Select(entry => new
        {
            Key = $"{entry.Date:yyyy-MM}",
            Amount = AccountMoneyRules.Transfer(account.Type, entry.Kind, entry.PrincipalDelta)
        })).ToList();
        var transfersByMonth = transferRows.GroupBy(row => row.Key).ToList();

        return new FinancialAccountSummaryDto
        {
            OwedToYou = Sum("lent"),
            YouOwe = Sum("borrowed", "loan"),
            DpsAndFdr = Sum("dps", "fdr"),
            AdvancesAndDeposits = Sum("rent_advance", "security_deposit"),
            UpcomingDues = dues,
            TransfersByMonth = transfersByMonth.ToDictionary(group => group.Key, group => group.Sum(row => row.Amount)),
            MoneyMovedInByMonth = transfersByMonth.ToDictionary(
                group => group.Key,
                group => group.Where(row => row.Amount > 0m).Sum(row => row.Amount)),
            MoneyMovedOutByMonth = transfersByMonth.ToDictionary(
                group => group.Key,
                group => group.Where(row => row.Amount < 0m).Sum(row => -row.Amount))
        };
    }

    private async Task<(Expense? Expense, Income? Income)> AddLinkedRowsAsync(
        FinancialAccount account,
        AccountEntry entry,
        AccountEntryWriteDto request,
        Guid ownerId)
    {
        Expense? expense = null;
        Income? income = null;
        if (entry.ExpenseAmount > 0)
        {
            var category = await GetExpenseCategoryAsync(request.ExpenseCategoryId, DefaultExpenseCategory(account, entry), ownerId);
            expense = new Expense
            {
                Cause = LinkedNote(request.Note, entry.Kind),
                Amount = decimal.ToDouble(entry.ExpenseAmount),
                ExpenseDate = ToUtcMidnight(entry.Date),
                EntryDate = ToUtcMidnight(entry.Date),
                CreatedBy = ownerId,
                ExpenseCategory = category,
                AccountEntryId = entry.Id,
                FinancialAccountId = account.Id
            };
            _db.Expenses.Add(expense);
        }
        if (entry.IncomeAmount > 0)
        {
            var category = await GetIncomeCategoryAsync(request.IncomeCategoryId, ownerId);
            income = new Income
            {
                Note = LinkedNote(request.Note, "interest/profit"),
                Amount = decimal.ToDouble(entry.IncomeAmount),
                EntryDate = ToUtcMidnight(entry.Date),
                CreatedBy = ownerId,
                IncomeCategory = category,
                IncomeCategoryId = category.Id,
                AccountEntryId = entry.Id,
                FinancialAccountId = account.Id
            };
            _db.Incomes.Add(income);
        }
        return (expense, income);
    }

    private async Task<(Expense? Expense, Income? Income)> SyncLinkedRowsAsync(
        FinancialAccount account,
        AccountEntry entry,
        AccountEntryWriteDto request,
        Guid ownerId,
        Expense? expense,
        Income? income)
    {
        if (entry.ExpenseAmount == 0m)
        {
            if (expense is not null) _db.Expenses.Remove(expense);
            expense = null;
        }
        else if (expense is null)
        {
            var category = await GetExpenseCategoryAsync(request.ExpenseCategoryId, DefaultExpenseCategory(account, entry), ownerId);
            expense = new Expense
            {
                CreatedBy = ownerId,
                AccountEntryId = entry.Id,
                FinancialAccountId = account.Id,
                ExpenseCategory = category
            };
            _db.Expenses.Add(expense);
        }
        else if (request.ExpenseCategoryId.HasValue)
        {
            expense.ExpenseCategory = await GetExpenseCategoryAsync(request.ExpenseCategoryId, DefaultExpenseCategory(account, entry), ownerId);
        }

        if (expense is not null)
        {
            expense.Cause = LinkedNote(request.Note, entry.Kind);
            expense.Amount = decimal.ToDouble(entry.ExpenseAmount);
            expense.ExpenseDate = ToUtcMidnight(entry.Date);
            expense.EntryDate = ToUtcMidnight(entry.Date);
        }

        if (entry.IncomeAmount == 0m)
        {
            if (income is not null) _db.Incomes.Remove(income);
            income = null;
        }
        else if (income is null)
        {
            var category = await GetIncomeCategoryAsync(request.IncomeCategoryId, ownerId);
            income = new Income
            {
                CreatedBy = ownerId,
                AccountEntryId = entry.Id,
                FinancialAccountId = account.Id,
                IncomeCategory = category,
                IncomeCategoryId = category.Id
            };
            _db.Incomes.Add(income);
        }
        else if (request.IncomeCategoryId.HasValue)
        {
            var category = await GetIncomeCategoryAsync(request.IncomeCategoryId, ownerId);
            income.IncomeCategory = category;
            income.IncomeCategoryId = category.Id;
        }

        if (income is not null)
        {
            income.Note = LinkedNote(request.Note, "interest/profit");
            income.Amount = decimal.ToDouble(entry.IncomeAmount);
            income.EntryDate = ToUtcMidnight(entry.Date);
        }
        return (expense, income);
    }

    private async Task<ExpenseCategory> GetExpenseCategoryAsync(long? id, string defaultName, Guid ownerId)
    {
        if (id.HasValue)
        {
            var requested = await _db.ExpenseCategories
                .FirstOrDefaultAsync(category => category.Id == id.Value && category.CreatedBy == ownerId);
            return requested ?? throw Invalid("The selected expense category was not found.");
        }

        var normalized = defaultName.ToLowerInvariant();
        var existing = await _db.ExpenseCategories
            .FirstOrDefaultAsync(category => category.CreatedBy == ownerId && category.Name.ToLower() == normalized);
        if (existing is not null) return existing;

        var created = new ExpenseCategory
        {
            Name = defaultName,
            EntryDate = DateTime.UtcNow,
            CreatedBy = ownerId
        };
        _db.ExpenseCategories.Add(created);
        return created;
    }

    private async Task<IncomeCategory> GetIncomeCategoryAsync(long? id, Guid ownerId)
    {
        if (id.HasValue)
        {
            var requested = await _db.IncomeCategories
                .FirstOrDefaultAsync(category => category.Id == id.Value && category.CreatedBy == ownerId);
            return requested ?? throw Invalid("The selected income category was not found.");
        }

        const string defaultName = "Interest / profit";
        var existing = await _db.IncomeCategories
            .FirstOrDefaultAsync(category => category.CreatedBy == ownerId && category.Name.ToLower() == defaultName.ToLower());
        if (existing is not null) return existing;

        var created = new IncomeCategory
        {
            Name = defaultName,
            EntryDate = DateTime.UtcNow,
            CreatedBy = ownerId
        };
        _db.IncomeCategories.Add(created);
        return created;
    }

    private async Task SaveLinkedIdsAsync(AccountEntry entry, Expense? expense, Income? income)
    {
        var changed = false;
        if (entry.LinkedExpenseId != expense?.Id)
        {
            entry.LinkedExpenseId = expense?.Id;
            changed = true;
        }
        if (entry.LinkedIncomeId != income?.Id)
        {
            entry.LinkedIncomeId = income?.Id;
            changed = true;
        }
        if (changed)
        {
            await SaveWithConcurrencyAsync();
        }
    }

    private async Task RemoveLinkedRecordsAsync(IEnumerable<Guid> entryIds, Guid ownerId)
    {
        var ids = entryIds.ToArray();
        if (ids.Length == 0) return;
        var expenses = await _db.Expenses
            .Where(expense => expense.AccountEntryId.HasValue && ids.Contains(expense.AccountEntryId.Value)
                && expense.CreatedBy == ownerId)
            .ToListAsync();
        var incomes = await _db.Incomes
            .Where(income => income.AccountEntryId.HasValue && ids.Contains(income.AccountEntryId.Value)
                && income.CreatedBy == ownerId)
            .ToListAsync();
        _db.Expenses.RemoveRange(expenses);
        _db.Incomes.RemoveRange(incomes);
    }

    private async Task SaveWithConcurrencyAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Conflict("The account changed while this entry was being saved. Reload and retry.");
        }
    }

    private async Task SaveAtomicAsync(Func<Task> action)
    {
        IDbContextTransaction? transaction = null;
        if (_db.Database.IsRelational())
        {
            transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        }
        try
        {
            await action();
            if (transaction is not null) await transaction.CommitAsync();
        }
        catch
        {
            if (transaction is not null) await transaction.RollbackAsync();
            throw;
        }
        finally
        {
            if (transaction is not null) await transaction.DisposeAsync();
        }
    }

    private async Task<string> GetAccountTypeAsync(Guid accountId, Guid ownerId) =>
        await _db.FinancialAccounts
            .Where(account => account.Id == accountId && account.CreatedBy == ownerId)
            .Select(account => account.Type)
            .FirstOrDefaultAsync() ?? throw Conflict("This entry id is already in use.");

    private static AccountEntry MakeEntry(FinancialAccount account, AccountEntryWriteDto request, Guid ownerId) => new()
    {
        Id = request.Id,
        AccountId = account.Id,
        Account = account,
        Date = request.Date,
        Kind = request.Kind.Trim().ToLowerInvariant(),
        PrincipalDelta = request.PrincipalDelta,
        IncomeAmount = request.IncomeAmount,
        ExpenseAmount = request.ExpenseAmount,
        Note = CleanNote(request.Note),
        CreatedBy = ownerId,
        CreatedAt = DateTime.UtcNow
    };

    private static void ValidateAccountFields(
        string type,
        string name,
        DateOnly openedOn,
        DateOnly? dueOn,
        decimal? interestRate,
        int? tenureMonths,
        decimal? installmentAmount,
        int? dueDay,
        decimal? expectedMaturityAmount)
    {
        if (!AccountMoneyRules.IsSupportedType(type)) throw Invalid("Unsupported financial account type.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200) throw Invalid("A name of 1–200 characters is required.");
        if (openedOn == default) throw Invalid("An opened date is required.");
        if (dueOn.HasValue && dueOn.Value == default) throw Invalid("The due date is invalid.");
        if (interestRate is < 0m or > 100m) throw Invalid("Interest rate must be between 0 and 100 percent.");
        if (tenureMonths is <= 0) throw Invalid("Tenure must be greater than zero months.");
        if (installmentAmount is < 0m || expectedMaturityAmount is < 0m) throw Invalid("Amounts cannot be negative.");
        if (dueDay is < 1 or > 31) throw Invalid("Due day must be between 1 and 31.");
        ValidateScale(interestRate, 4, "Interest rate");
        ValidateScale(installmentAmount, 2, "Installment amount");
        ValidateScale(expectedMaturityAmount, 2, "Expected maturity amount");
    }

    private static void ValidateEntry(string accountType, AccountEntryWriteDto request, bool requireId)
    {
        if (requireId && request.Id == Guid.Empty) throw Invalid("A client-generated entry id is required.");
        if (request.Date == default) throw Invalid("An entry date is required.");
        if (string.IsNullOrWhiteSpace(request.Kind)) throw Invalid("An entry kind is required.");
        var kind = request.Kind.Trim().ToLowerInvariant();
        if (!EntryKinds.Contains(kind)) throw Invalid("Unsupported account entry kind.");
        if (request.IncomeAmount < 0m || request.ExpenseAmount < 0m) throw Invalid("Income and expense amounts cannot be negative.");
        ValidateScale(request.PrincipalDelta, 2, "Principal change");
        ValidateScale(request.IncomeAmount, 2, "Income amount");
        ValidateScale(request.ExpenseAmount, 2, "Expense amount");
        if (request.PrincipalDelta == 0m && request.IncomeAmount == 0m && request.ExpenseAmount == 0m)
        {
            throw Invalid("An entry must change principal or record income or expense.");
        }
        if (kind == "opening" && request.PrincipalDelta < 0m) throw Invalid("An opening balance cannot reduce principal.");
        if (kind == "disbursement" && request.PrincipalDelta < 0m) throw Invalid("A disbursement must increase principal.");
        if (kind is "repayment" or "write_off" && request.PrincipalDelta > 0m) throw Invalid("A repayment or write-off cannot increase principal.");
        if (kind == "write_off" && (accountType != "lent" || request.PrincipalDelta >= 0m || request.IncomeAmount != 0m || request.ExpenseAmount != 0m))
        {
            throw Invalid("A write-off must reduce a lent balance and cannot create linked income or expense.");
        }
    }

    private static void ValidateLedger(string accountType, IEnumerable<AccountEntry> existing, AccountEntry? candidate, Guid? replacingId)
    {
        var rows = existing.Where(entry => !replacingId.HasValue || entry.Id != replacingId.Value).ToList();
        if (candidate is not null) rows.Add(candidate);
        decimal outstanding = 0m;
        foreach (var entry in rows.OrderBy(entry => entry.Date).ThenBy(entry => entry.CreatedAt).ThenBy(entry => entry.Id))
        {
            outstanding += entry.PrincipalDelta;
            if (outstanding < 0m)
            {
                throw Invalid("This entry would make outstanding principal negative or repay more than was owed.");
            }
        }
        if (!AccountMoneyRules.IsSupportedType(accountType)) throw Invalid("Unsupported financial account type.");
    }

    private async Task ValidateRentMonthAsync(FinancialAccount account, AccountEntryWriteDto request, Guid? excludingEntryId)
    {
        if (account.Type != "rent_advance" || request.Kind.Trim().ToLowerInvariant() != "adjustment" || request.ExpenseAmount <= 0m) return;
        var monthStart = new DateOnly(request.Date.Year, request.Date.Month, 1);
        var monthEnd = monthStart.AddMonths(1);
        var duplicate = await _db.AccountEntries.AnyAsync(entry =>
            entry.AccountId == account.Id && entry.CreatedBy == account.CreatedBy &&
            entry.Kind == "adjustment" && entry.ExpenseAmount > 0m &&
            entry.Date >= monthStart && entry.Date < monthEnd &&
            (!excludingEntryId.HasValue || entry.Id != excludingEntryId.Value));
        if (duplicate) throw Invalid("Rent has already been applied from this advance for that month.");
    }

    private static void ValidateScale(decimal? value, int scale, string label)
    {
        if (value.HasValue && decimal.Round(value.Value, scale) != value.Value)
        {
            throw Invalid($"{label} supports at most {scale} decimal places.");
        }
    }

    private static void UpdateAccountStatus(FinancialAccount account, decimal outstanding)
    {
        // Any account whose ledger has returned to zero is finished: a lent or
        // borrowed amount repaid, a loan paid off, a DPS/FDR matured, or a
        // rent advance / security deposit fully applied or refunded. An
        // account with no entries yet stays active so it can receive its
        // first movement.
        if (outstanding == 0m && account.Entries.Count > 0)
        {
            account.Status = "closed";
        }
        else if (account.Status == "closed" && outstanding > 0m)
        {
            account.Status = "active";
        }
    }

    private static string DefaultExpenseCategory(FinancialAccount account, AccountEntry entry) => account.Type switch
    {
        "rent_advance" => "Rent",
        "security_deposit" => "Deposit deduction",
        "loan" when entry.Kind == "repayment" => "Loan interest",
        _ => "Bank charges"
    };

    private static string LinkedNote(string? note, string fallback) =>
        string.IsNullOrWhiteSpace(note) ? fallback : note.Trim();

    private static DateTime ToUtcMidnight(DateOnly date) =>
        new(date.Year, date.Month, date.Day, 0, 0, 0, DateTimeKind.Utc);

    private static FinancialAccountDto ToDto(FinancialAccount account)
    {
        var entries = account.Entries
            .OrderBy(entry => entry.Date)
            .ThenBy(entry => entry.CreatedAt)
            .Select(entry => ToDto(entry, account.Type))
            .ToList();
        return new FinancialAccountDto
        {
            Id = account.Id,
            Type = account.Type,
            Name = account.Name,
            OpenedOn = account.OpenedOn,
            DueOn = account.DueOn,
            Status = account.Status,
            Note = account.Note,
            InterestRate = account.InterestRate,
            TenureMonths = account.TenureMonths,
            InstallmentAmount = account.InstallmentAmount,
            DueDay = account.DueDay,
            ExpectedMaturityAmount = account.ExpectedMaturityAmount,
            Outstanding = entries.Sum(entry => entry.PrincipalDelta),
            Version = account.Version,
            Entries = entries
        };
    }

    private static AccountEntryDto ToDto(AccountEntry entry, string accountType)
    {
        var transfer = AccountMoneyRules.Transfer(accountType, entry.Kind, entry.PrincipalDelta);
        return new AccountEntryDto
        {
            Id = entry.Id,
            AccountId = entry.AccountId,
            Date = entry.Date,
            Kind = entry.Kind,
            PrincipalDelta = entry.PrincipalDelta,
            IncomeAmount = entry.IncomeAmount,
            ExpenseAmount = entry.ExpenseAmount,
            LinkedExpenseId = entry.LinkedExpenseId,
            LinkedIncomeId = entry.LinkedIncomeId,
            Note = entry.Note,
            Transfer = transfer,
            CashEffect = entry.IncomeAmount - entry.ExpenseAmount + transfer
        };
    }

    private static DateOnly? NextDueDate(FinancialAccount account, DateOnly asOf)
    {
        if (account.DueOn.HasValue) return account.DueOn.Value;
        if (!account.DueDay.HasValue) return null;

        var monthStart = new DateOnly(asOf.Year, asOf.Month, 1);
        var day = Math.Min(account.DueDay.Value, DateTime.DaysInMonth(asOf.Year, asOf.Month));
        var dueThisMonth = monthStart.AddDays(day - 1);
        if (dueThisMonth >= asOf) return dueThisMonth;

        var paidThisMonth = account.Entries.Any(entry =>
            entry.Date >= monthStart && entry.Date < monthStart.AddMonths(1) &&
            entry.Kind is "repayment" or "installment");
        if (!paidThisMonth) return dueThisMonth;

        var nextMonth = monthStart.AddMonths(1);
        var nextDay = Math.Min(account.DueDay.Value, DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month));
        return nextMonth.AddDays(nextDay - 1);
    }

    private static string NormalizeType(string? type) => type?.Trim().ToLowerInvariant() ?? string.Empty;
    private static string? CleanNote(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static AccountServiceException Invalid(string message) => new(StatusCodes.Status400BadRequest, message);
    private static AccountServiceException Conflict(string message) => new(StatusCodes.Status409Conflict, message);
}
