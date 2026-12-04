using FinanceManagerApi.Models.DTO;
using FinanceManagerApi.Models.Entity;
using FinanceManagerApi.Repository;

namespace FinanceManagerApi.Services;

public interface IBudgetService
{
    /// <summary>Category limits and spend for the selected month.</summary>
    Task<BudgetMonthDto> GetMonthAsync(int month, int year);

    /// <summary>Insert or update the caller's ceiling for one category. Null when the category does not exist.</summary>
    Task<BudgetLimitDto?> UpsertLimitAsync(SaveBudgetLimitDto dto);

    /// <summary>Remove the caller's ceiling for a category. False when there was none.</summary>
    Task<bool> DeleteLimitAsync(long categoryId);
}

/// <summary>
/// Category ceilings for the Budgets screen.
///
/// Two rules drive everything here:
/// 1. A limit is a single current value per (user, category) that carries forward every
///    month — it is not copied per month, so a new month starts with the same ceiling.
/// 2. Spend is always computed for the month being viewed, from the user's own expenses,
///    so spending resets on the 1st without touching the limit.
/// </summary>
public class BudgetService : IBudgetService
{
    private readonly ILogger<BudgetService> _logger;
    private readonly IGenericRepository<BudgetLimit> _budgetRepository;
    private readonly IGenericRepository<ExpenseCategory> _categoryRepository;
    private readonly IExpenseService _expenseService;
    private readonly ICurrentUser _currentUser;

    public BudgetService(
        ILogger<BudgetService> logger,
        IGenericRepository<BudgetLimit> budgetRepository,
        IGenericRepository<ExpenseCategory> categoryRepository,
        IExpenseService expenseService,
        ICurrentUser currentUser)
    {
        _logger = logger;
        _budgetRepository = budgetRepository;
        _categoryRepository = categoryRepository;
        _expenseService = expenseService;
        _currentUser = currentUser;
    }

    public async Task<BudgetMonthDto> GetMonthAsync(int month, int year)
    {
        if (month < 1 || month > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(month), "Month number must be between 1 and 12.");
        }

        var currentYear = DateTime.UtcNow.Year;
        if (year < 1 || year > currentYear + 1)
        {
            throw new ArgumentOutOfRangeException(nameof(year), $"Year must be between 1 and {currentYear + 1}.");
        }

        try
        {
            var limits = (await _budgetRepository.Filter(
                x => x.CreatedBy == _currentUser.UserId,
                "ExpenseCategory")).ToList();

            // Spend is already grouped per category and scoped to the caller by the
            // expense service, so the same predicate is not duplicated here.
            var groups = (await _expenseService.GetExpensesOfAMonthAsync(month, year)).ToList();
            var categoriesForUser = await _categoryRepository.Filter(
                x => x.CreatedBy == _currentUser.UserId || x.CreatedBy == Guid.Empty);

            var limitByCategory = new Dictionary<long, BudgetLimit>();
            foreach (var limit in limits)
            {
                limitByCategory[limit.ExpenseCategoryId] = limit;
            }

            var spentByCategory = new Dictionary<long, double>();
            foreach (var group in groups)
            {
                spentByCategory[group.CategoryId] = group.TotalAmount;
            }

            var categoryNameById = categoriesForUser.ToDictionary(category => category.Id, category => category.Name);
            var categoryIds = new SortedSet<long>(categoryNameById.Keys);
            foreach (var categoryId in limitByCategory.Keys)
            {
                categoryIds.Add(categoryId);
            }

            foreach (var group in groups)
            {
                categoryIds.Add(group.CategoryId);
                categoryNameById.TryAdd(group.CategoryId, group.CategoryName);
            }

            var categories = new List<BudgetCategoryDto>(categoryIds.Count);
            foreach (var categoryId in categoryIds)
            {
                limitByCategory.TryGetValue(categoryId, out var limit);
                spentByCategory.TryGetValue(categoryId, out var spent);

                var limitAmount = limit?.MonthlyLimit ?? 0;
                var name = limit?.ExpenseCategory?.Name
                    ?? categoryNameById.GetValueOrDefault(categoryId)
                    ?? "Uncategorised";

                categories.Add(new BudgetCategoryDto
                {
                    CategoryId = categoryId,
                    CategoryName = name,
                    Limit = limitAmount,
                    Spent = spent,
                    UsedPercent = PercentOf(limitAmount, spent),
                    Status = ResolveStatus(limitAmount, spent),
                    EffectiveFrom = limit?.EffectiveFrom
                });
            }


            return new BudgetMonthDto
            {
                Month = month,
                Year = year,
                Categories = categories
                    .OrderByDescending(c => c.Spent)
                    .ThenBy(c => c.CategoryName)
                    .ToList()
            };
        }
        catch (Exception e)
        {
            _logger.LogError(e, e.Message);
            throw;
        }
    }

    public async Task<BudgetLimitDto?> UpsertLimitAsync(SaveBudgetLimitDto dto)
    {
        var category = (await _categoryRepository.Filter(
            x => x.Id == dto.CategoryId &&
                 (x.CreatedBy == _currentUser.UserId || x.CreatedBy == Guid.Empty)))
            .FirstOrDefault();
        if (category is null)
        {
            return null;
        }

        var existing = (await _budgetRepository.Filter(
            x => x.CreatedBy == _currentUser.UserId && x.ExpenseCategoryId == dto.CategoryId))
            .FirstOrDefault();

        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        if (existing is null)
        {
            existing = new BudgetLimit
            {
                ExpenseCategoryId = dto.CategoryId,
                MonthlyLimit = dto.MonthlyLimit,
                EffectiveFrom = monthStart,
                CreatedAt = now,
                UpdatedAt = now,
                CreatedBy = _currentUser.UserId
            };
            await _budgetRepository.InsertAsync(existing);
        }
        else
        {
            // Ownership and the category id are server-owned; only the value changes.
            existing.MonthlyLimit = dto.MonthlyLimit;
            existing.EffectiveFrom = monthStart;
            existing.UpdatedAt = now;
            await _budgetRepository.UpdateAsync(existing);
        }

        return new BudgetLimitDto
        {
            Id = existing.Id,
            CategoryId = dto.CategoryId,
            CategoryName = category.Name,
            MonthlyLimit = existing.MonthlyLimit,
            EffectiveFrom = existing.EffectiveFrom
        };
    }

    public async Task<bool> DeleteLimitAsync(long categoryId)
    {
        var existing = (await _budgetRepository.Filter(
            x => x.CreatedBy == _currentUser.UserId && x.ExpenseCategoryId == categoryId))
            .FirstOrDefault();

        if (existing is null)
        {
            return false;
        }

        await _budgetRepository.DeleteAsync(existing.Id);
        return true;
    }


    private static double PercentOf(double limit, double spent)
    {
        if (limit <= 0)
        {
            return 0;
        }

        return spent / limit * 100;
    }

    private static string ResolveStatus(double limit, double spent)
    {
        if (limit <= 0)
        {
            return "noBudget";
        }

        var ratio = spent / limit;
        if (ratio > 1)
        {
            return "over";
        }

        return ratio >= 0.8 ? "near" : "onTrack";
    }
}
