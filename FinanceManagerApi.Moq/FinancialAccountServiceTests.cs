using FinanceManagerApi.DbContext;
using FinanceManagerApi.Models.DTO;
using FinanceManagerApi.Models.Entity;
using FinanceManagerApi.Repository;
using FinanceManagerApi.Services;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace FinanceManagerApi.Moq;

public sealed class FinancialAccountServiceTests
{
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task CreateAndReplayEntry_IsIdempotentAndLinksIncomeOnce()
    {
        await using var db = CreateDb();
        var service = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        var entryId = Guid.NewGuid();
        var account = await service.CreateAsync(NewAccount(accountId, "lent", new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 1), Kind = "disbursement", PrincipalDelta = 5000m
        }));

        var repayment = new AccountEntryWriteDto
        {
            Id = entryId,
            Date = new DateOnly(2026, 12, 10),
            Kind = "repayment",
            PrincipalDelta = -5000m,
            IncomeAmount = 500m
        };
        var first = await service.CreateEntryAsync(accountId, repayment);
        var replay = await service.CreateEntryAsync(accountId, repayment);

        Assert.NotNull(first);
        Assert.NotNull(replay);
        Assert.Equal(first!.Id, replay!.Id);
        Assert.Equal(5500m, first.CashEffect);
        Assert.Equal(500m, first.IncomeAmount);
        Assert.Equal(1, await db.Incomes.CountAsync());
        Assert.Equal(entryId, (await db.Incomes.SingleAsync()).AccountEntryId);
        Assert.Equal(accountId, (await db.Incomes.SingleAsync()).FinancialAccountId);
        Assert.Equal(0m, (await service.GetByIdAsync(accountId))!.Outstanding);
        Assert.Equal("closed", (await service.GetByIdAsync(accountId))!.Status);

        var linkedIncome = await db.Incomes.SingleAsync();
        var incomeService = new IncomeService(
            Mock.Of<Microsoft.Extensions.Logging.ILogger<IncomeService>>(),
            Mock.Of<AutoMapper.IMapper>(),
            new GenericRepository<Income>(db),
            CreateCurrentUser(OwnerId));
        Assert.False(await incomeService.DeleteIncomeAsync(linkedIncome.Id));
        Assert.False(await incomeService.UpdateIncomeAsync(linkedIncome.Id, new IncomeDto
        {
            Id = linkedIncome.Id, Note = "edited", Amount = 1
        }));
        Assert.Equal(1, await db.Incomes.CountAsync());
        Assert.Equal(accountId, account.Id);

        Assert.True(await service.DeleteEntryAsync(entryId));
        Assert.Empty(await db.Incomes.ToListAsync());
        Assert.Equal(1, await db.AccountEntries.CountAsync());
        Assert.Equal(5000m, (await service.GetByIdAsync(accountId))!.Outstanding);
        Assert.Equal("active", (await service.GetByIdAsync(accountId))!.Status);
    }

    [Fact]
    public async Task LoanEntry_CreatesLinkedExpenseWithUserScopedCategoryAndLocksItFromEditDelete()
    {
        await using var db = CreateDb();
        var service = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        await service.CreateAsync(NewAccount(accountId, "loan", new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 1, 1), Kind = "opening", PrincipalDelta = 100000m
        }));

        var entry = await service.CreateEntryAsync(accountId, new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 10), Kind = "repayment",
            PrincipalDelta = -8000m, ExpenseAmount = 2000m
        });

        var expense = await db.Expenses.SingleAsync();
        Assert.NotNull(entry?.LinkedExpenseId);
        Assert.Equal(entry!.Id, expense.AccountEntryId);
        Assert.Equal(accountId, expense.FinancialAccountId);
        Assert.Equal(2000d, expense.Amount);
        Assert.Equal("Loan interest", (await db.ExpenseCategories.SingleAsync()).Name);

        var expenseService = new ExpenseService(
            Mock.Of<Microsoft.Extensions.Logging.ILogger<ExpenseService>>(),
            Mock.Of<AutoMapper.IMapper>(),
            new GenericRepository<Expense>(db),
            CreateCurrentUser(OwnerId));
        Assert.False(await expenseService.DeleteExpenseAsync(expense.Id));
        Assert.False(await expenseService.UpdateExpenseAsync(expense.Id, new FinanceManagerApi.Models.DTO.ExpenseDto
        {
            Id = expense.Id, Cause = "edited", Amount = 1
        }));
        Assert.Equal(1, await db.Expenses.CountAsync());
    }

    [Fact]
    public async Task DpsMaturity_ClosesAccountAndPaysOutPrincipalPlusProfit()
    {
        await using var db = CreateDb();
        var service = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        await service.CreateAsync(NewAccount(accountId, "dps", new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 1, 1), Kind = "opening", PrincipalDelta = 60000m
        }));

        var maturity = await service.CreateEntryAsync(accountId, new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 10), Kind = "maturity",
            PrincipalDelta = -60000m, IncomeAmount = 10000m
        });

        Assert.NotNull(maturity);
        Assert.Equal(70000m, maturity!.CashEffect);
        Assert.Equal(10000m, maturity.IncomeAmount);
        var account = (await service.GetByIdAsync(accountId))!;
        Assert.Equal(0m, account.Outstanding);
        Assert.Equal("closed", account.Status);
        Assert.Equal(10000d, (await db.Incomes.SingleAsync()).Amount);
    }

    [Fact]
    public async Task LoanFullyRepaid_ClosesAccount()
    {
        await using var db = CreateDb();
        var service = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        await service.CreateAsync(NewAccount(accountId, "loan", new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 1, 1), Kind = "opening", PrincipalDelta = 8000m
        }));

        var payoff = await service.CreateEntryAsync(accountId, new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 10), Kind = "repayment",
            PrincipalDelta = -8000m, ExpenseAmount = 250m
        });

        Assert.NotNull(payoff);
        Assert.Equal(-8250m, payoff!.CashEffect);
        var account = (await service.GetByIdAsync(accountId))!;
        Assert.Equal(0m, account.Outstanding);
        Assert.Equal("closed", account.Status);
    }

    [Fact]
    public async Task Summary_DueDay31ClampsToLastDayOfFebruary()
    {
        await using var db = CreateDb();
        var service = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        await service.CreateAsync(new CreateFinancialAccountDto
        {
            Id = accountId,
            Type = "loan",
            Name = "Home loan",
            OpenedOn = new DateOnly(2026, 1, 1),
            DueDay = 31,
            FirstEntry = new AccountEntryWriteDto
            {
                Id = Guid.NewGuid(), Date = new DateOnly(2026, 1, 1), Kind = "opening", PrincipalDelta = 50000m
            }
        });

        var summary = await service.GetSummaryAsync(new DateOnly(2026, 2, 10));

        var due = Assert.Single(summary.UpcomingDues);
        Assert.Equal(new DateOnly(2026, 2, 28), due.DueDate);
    }

    [Fact]
    public async Task OverRepayment_IsRejectedWithoutWritingAnyRows()
    {
        await using var db = CreateDb();
        var service = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        await service.CreateAsync(NewAccount(accountId, "lent", new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 1), Kind = "disbursement", PrincipalDelta = 5000m
        }));

        var error = await Assert.ThrowsAsync<AccountServiceException>(() => service.CreateEntryAsync(accountId, new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 2), Kind = "repayment", PrincipalDelta = -5001m
        }));

        Assert.Equal(400, error.StatusCode);
        Assert.Equal(1, await db.AccountEntries.CountAsync());
        Assert.Equal(5000m, (await service.GetByIdAsync(accountId))!.Outstanding);
    }

    [Fact]
    public async Task EditingEarlierEntry_CannotMakeLaterOutstandingNegative()
    {
        await using var db = CreateDb();
        var service = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        var openingId = Guid.NewGuid();
        await service.CreateAsync(NewAccount(accountId, "lent", new AccountEntryWriteDto
        {
            Id = openingId, Date = new DateOnly(2026, 12, 1), Kind = "opening", PrincipalDelta = 5000m
        }));
        await service.CreateEntryAsync(accountId, new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 2), Kind = "repayment", PrincipalDelta = -1000m
        });

        var error = await Assert.ThrowsAsync<AccountServiceException>(() => service.UpdateEntryAsync(openingId, new AccountEntryWriteDto
        {
            Date = new DateOnly(2026, 12, 1), Kind = "opening", PrincipalDelta = 500m
        }));

        Assert.Equal(400, error.StatusCode);
        Assert.Equal(4000m, (await service.GetByIdAsync(accountId))!.Outstanding);
    }

    [Fact]
    public async Task RentAdvance_CannotBeAppliedTwiceInOneMonth()
    {
        await using var db = CreateDb();
        var service = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        await service.CreateAsync(NewAccount(accountId, "rent_advance", new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 1, 1), Kind = "opening", PrincipalDelta = 12000m
        }));
        var apply = new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 10), Kind = "adjustment",
            PrincipalDelta = -3000m, ExpenseAmount = 3000m
        };
        await service.CreateEntryAsync(accountId, apply);

        var error = await Assert.ThrowsAsync<AccountServiceException>(() => service.CreateEntryAsync(accountId, new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 20), Kind = "adjustment",
            PrincipalDelta = -3000m, ExpenseAmount = 3000m
        }));

        Assert.Equal(400, error.StatusCode);
        Assert.Single(await db.Expenses.ToListAsync());
        Assert.Equal(9000m, (await service.GetByIdAsync(accountId))!.Outstanding);
    }

    [Fact]
    public async Task DeleteAccount_RemovesItsLedgerAndLinkedExpenseTogether()
    {
        await using var db = CreateDb();
        var service = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        await service.CreateAsync(NewAccount(accountId, "loan", new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 1, 1), Kind = "opening", PrincipalDelta = 20000m
        }));
        await service.CreateEntryAsync(accountId, new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 10), Kind = "repayment",
            PrincipalDelta = -1000m, ExpenseAmount = 100m
        });

        Assert.True(await service.DeleteAsync(accountId));

        Assert.Empty(await db.FinancialAccounts.ToListAsync());
        Assert.Empty(await db.AccountEntries.ToListAsync());
        Assert.Empty(await db.Expenses.ToListAsync());
    }

    [Fact]
    public async Task LinkedCategorySelection_IsScopedToTheCurrentOwner()
    {
        await using var db = CreateDb();
        var foreignCategory = new ExpenseCategory
        {
            Name = "Private category", CreatedBy = OwnerId, EntryDate = DateTime.UtcNow
        };
        db.ExpenseCategories.Add(foreignCategory);
        await db.SaveChangesAsync();

        var otherService = CreateService(db, OtherId);
        var accountId = Guid.NewGuid();
        await otherService.CreateAsync(NewAccount(accountId, "security_deposit", new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 1, 1), Kind = "opening", PrincipalDelta = 1000m
        }));

        var error = await Assert.ThrowsAsync<AccountServiceException>(() => otherService.CreateEntryAsync(accountId, new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 10), Kind = "refund",
            PrincipalDelta = -100m, ExpenseAmount = 5m, ExpenseCategoryId = foreignCategory.Id
        }));

        Assert.Equal(400, error.StatusCode);
        Assert.Empty(await db.Expenses.ToListAsync());
        Assert.Single(await db.FinancialAccounts.ToListAsync());
    }

    [Fact]
    public async Task ReadsAndWrites_AreScopedToTheAuthenticatedOwner()
    {
        await using var db = CreateDb();
        var ownerService = CreateService(db, OwnerId);
        var accountId = Guid.NewGuid();
        await ownerService.CreateAsync(NewAccount(accountId, "borrowed"));

        var otherService = CreateService(db, OtherId);
        Assert.Null(await otherService.GetByIdAsync(accountId));
        Assert.Null(await otherService.CreateEntryAsync(accountId, new AccountEntryWriteDto
        {
            Id = Guid.NewGuid(), Date = new DateOnly(2026, 12, 10), Kind = "disbursement", PrincipalDelta = 50m
        }));
        Assert.Empty(await otherService.GetAllAsync(null, null));
        Assert.Single(await db.FinancialAccounts.ToListAsync());
    }

    private static CreateFinancialAccountDto NewAccount(Guid id, string type, AccountEntryWriteDto? firstEntry = null) => new()
    {
        Id = id,
        Type = type,
        Name = $"Test {type}",
        OpenedOn = new DateOnly(2026, 1, 1),
        FirstEntry = firstEntry
    };

    private static FinanceDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new FinanceDbContext(options);
    }

    private static FinancialAccountService CreateService(FinanceDbContext db, Guid ownerId) =>
        new(db, CreateCurrentUser(ownerId));

    private static ICurrentUser CreateCurrentUser(Guid id)
    {
        var currentUser = new Mock<ICurrentUser>();
        currentUser.Setup(user => user.UserId).Returns(id);
        currentUser.Setup(user => user.IsAuthenticated).Returns(true);
        return currentUser.Object;
    }
}
