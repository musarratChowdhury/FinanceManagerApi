using FinanceManagerApi.Models.Entity;
using FinanceManagerApi.Models.Entity.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace FinanceManagerApi.DbContext;
using Microsoft.EntityFrameworkCore;

public class FinanceDbContext :  IdentityDbContext<UserProfile>
{
    public FinanceDbContext(DbContextOptions<FinanceDbContext> options) : base(options)
    {
    }
    
    public DbSet<Expense> Expenses { get; set; }
    public DbSet<ExpenseCategory> ExpenseCategories { get; set; }
    public DbSet<IncomeCategory> IncomeCategories { get; set; }
    public DbSet<Income> Incomes { get; set; }
    public DbSet<Receipt> Receipts { get; set; }
    public DbSet<ReceiptImage> ReceiptImages { get; set; }
    public DbSet<Settings> Settings { get; set; }
    public DbSet<BudgetLimit> BudgetLimits { get; set; }
    public DbSet<SavingsGoal> SavingsGoals { get; set; }
    public DbSet<GoalContribution> GoalContributions { get; set; }
    public DbSet<FinancialAccount> FinancialAccounts { get; set; }
    public DbSet<AccountEntry> AccountEntries { get; set; }
    public DbSet<Event> Events { get; set; }
    public DbSet<EventExpense> EventExpenses { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Expense>()
            .HasOne(e => e.ExpenseCategory) 
            .WithMany(ec => ec.Expenses) 
            .HasForeignKey(e => e.ExpenseCategoryId);
        
        modelBuilder.Entity<Income>()
            .HasOne(i => i.IncomeCategory)
            .WithMany(ic => ic.Incomes)
            .HasForeignKey(i => i.IncomeCategoryId);

        modelBuilder.Entity<Expense>()
            .HasOne<AccountEntry>()
            .WithOne()
            .HasForeignKey<Expense>(expense => expense.AccountEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Expense>()
            .HasOne<FinancialAccount>()
            .WithMany()
            .HasForeignKey(expense => expense.FinancialAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Expense>()
            .HasIndex(expense => expense.AccountEntryId)
            .IsUnique();

        modelBuilder.Entity<Income>()
            .HasOne<AccountEntry>()
            .WithOne()
            .HasForeignKey<Income>(income => income.AccountEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Income>()
            .HasOne<FinancialAccount>()
            .WithMany()
            .HasForeignKey(income => income.FinancialAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Income>()
            .HasIndex(income => income.AccountEntryId)
            .IsUnique();
        
        modelBuilder.Entity<Expense>()
            .HasOne(e => e.Receipt) 
            .WithMany(ec => ec.Expenses) 
            .HasForeignKey(e => e.ReceiptId);

        // One softcopy per receipt: the unique index is what makes "replace"
        // unambiguous, and it is the last line of defence against a double upload.
        modelBuilder.Entity<ReceiptImage>()
            .HasOne(image => image.Receipt)
            .WithMany(receipt => receipt.Images)
            .HasForeignKey(image => image.ReceiptId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ReceiptImage>()
            .HasIndex(image => image.ReceiptId)
            .IsUnique();

        modelBuilder.Entity<ReceiptImage>()
            .HasIndex(image => image.ObjectKey)
            .IsUnique();

        modelBuilder.Entity<ReceiptImage>()
            .HasIndex(image => image.CreatedBy);

        // One row per setting key.
        modelBuilder.Entity<Settings>()
            .HasIndex(s => s.Key)
            .IsUnique();

        // One ceiling per (user, category): the limit carries forward into every new
        // month, so a second row for the same pair would make "the limit" ambiguous.
        modelBuilder.Entity<BudgetLimit>()
            .HasOne(b => b.ExpenseCategory)
            .WithMany()
            .HasForeignKey(b => b.ExpenseCategoryId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<BudgetLimit>()
            .HasIndex(b => new { b.CreatedBy, b.ExpenseCategoryId })
            .IsUnique();

        modelBuilder.Entity<SavingsGoal>()
            .HasIndex(g => g.CreatedBy);

        // Deleting a goal takes its ledger with it - a contribution without a goal
        // would be an orphaned amount nothing can explain.
        modelBuilder.Entity<GoalContribution>()
            .HasOne(c => c.SavingsGoal)
            .WithMany(g => g.Contributions)
            .HasForeignKey(c => c.SavingsGoalId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<GoalContribution>()
            .HasIndex(c => c.SavingsGoalId);

        modelBuilder.Entity<FinancialAccount>()
            .Property(account => account.InterestRate)
            .HasPrecision(8, 4);
        modelBuilder.Entity<FinancialAccount>()
            .Property(account => account.Version)
            .IsConcurrencyToken();
        modelBuilder.Entity<FinancialAccount>()
            .Property(account => account.InstallmentAmount)
            .HasPrecision(18, 2);
        modelBuilder.Entity<FinancialAccount>()
            .Property(account => account.ExpectedMaturityAmount)
            .HasPrecision(18, 2);
        modelBuilder.Entity<FinancialAccount>()
            .Property(account => account.OpenedOn)
            .HasColumnType("date");
        modelBuilder.Entity<FinancialAccount>()
            .Property(account => account.DueOn)
            .HasColumnType("date");
        modelBuilder.Entity<FinancialAccount>()
            .HasIndex(account => new { account.CreatedBy, account.Type, account.Status });

        modelBuilder.Entity<AccountEntry>()
            .Property(entry => entry.Date)
            .HasColumnType("date");
        modelBuilder.Entity<AccountEntry>()
            .Property(entry => entry.PrincipalDelta)
            .HasPrecision(18, 2);
        modelBuilder.Entity<AccountEntry>()
            .Property(entry => entry.IncomeAmount)
            .HasPrecision(18, 2);
        modelBuilder.Entity<AccountEntry>()
            .Property(entry => entry.ExpenseAmount)
            .HasPrecision(18, 2);
        modelBuilder.Entity<AccountEntry>()
            .HasOne(entry => entry.Account)
            .WithMany(account => account.Entries)
            .HasForeignKey(entry => entry.AccountId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AccountEntry>()
            .HasIndex(entry => new { entry.CreatedBy, entry.AccountId, entry.Date });

        // Events own their lines outright: an event without its expenses is
        // meaningless, so the cascade is the correct behaviour (and deleting an
        // event is one DELETE instead of a client-side loop).
        modelBuilder.Entity<Event>()
            .Property(item => item.EventDate)
            .HasColumnType("date");
        modelBuilder.Entity<Event>()
            .HasIndex(item => new { item.CreatedBy, item.EventDate });

        modelBuilder.Entity<EventExpense>()
            .Property(expense => expense.Amount)
            .HasPrecision(18, 2);
        modelBuilder.Entity<EventExpense>()
            .HasOne(expense => expense.Event)
            .WithMany(item => item.Expenses)
            .HasForeignKey(expense => expense.EventId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<EventExpense>()
            .HasIndex(expense => expense.EventId);

        modelBuilder.Entity<IdentityUserLogin<string>>().HasNoKey();
        modelBuilder.Entity<IdentityUserRole<string>>().HasNoKey();
        modelBuilder.Entity<IdentityUserToken<string>>().HasNoKey();
        modelBuilder.Entity<IdentityPasskeyData>().HasNoKey();
        modelBuilder.Entity<IdentityUserPasskey<string>>().HasNoKey();
        modelBuilder.Entity<IdentityUserPasskey<string>>().Ignore(p => p.Data);
        
    }
}
