using FinanceManagerApi.DbContext;
using FinanceManagerApi.Models.DTO;
using FinanceManagerApi.Models.Entity;
using Microsoft.EntityFrameworkCore;

namespace FinanceManagerApi.Services;

public interface IEventService
{
    /// <summary>Every event of the caller, newest first; <paramref name="search"/> filters by name.</summary>
    Task<IReadOnlyList<EventDto>> GetAllAsync(string? search);

    Task<EventDto?> GetByIdAsync(long id);

    Task<EventDto> CreateAsync(CreateEventDto request);

    /// <summary>Replaces the header. Null when the event does not exist or belongs to someone else.</summary>
    Task<EventDto?> UpdateAsync(long id, UpdateEventDto request);

    Task<bool> DeleteAsync(long id);

    /// <summary>Adds a line. Null when the event does not exist or belongs to someone else.</summary>
    Task<EventExpenseDto?> AddExpenseAsync(long eventId, EventExpenseWriteDto request);

    Task<EventExpenseDto?> UpdateExpenseAsync(long eventId, long expenseId, EventExpenseWriteDto request);

    Task<bool> DeleteExpenseAsync(long eventId, long expenseId);
}

/// <summary>
/// Owner-scoped events and their expense lines.
///
/// Two rules drive the shape of this service:
/// 1. Every read is filtered by <see cref="ICurrentUser.UserId"/>. An event that exists
///    but belongs to another account answers 404, not 403, so ids cannot be probed.
/// 2. The total is never stored. It is summed from the lines on every read, so editing
///    or deleting a line is always reflected without a second write.
/// </summary>
public sealed class EventService : IEventService
{
    private readonly FinanceDbContext _db;
    private readonly ICurrentUser _currentUser;

    public EventService(FinanceDbContext db, ICurrentUser currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<EventDto>> GetAllAsync(string? search)
    {
        var ownerId = _currentUser.UserId;
        var query = _db.Events
            .AsNoTracking()
            .Include(item => item.Expenses)
            .Where(item => item.CreatedBy == ownerId);

        var term = search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term))
        {
            // Lower-case + Contains rather than ILIKE: the term is a literal substring,
            // so a user typing "%" searches for "%" instead of matching everything.
            query = query.Where(item => item.Name.ToLower().Contains(term));
        }

        var events = await query
            // Dated events first, newest date first; undated ones fall to the end
            // ordered by when they were created.
            .OrderByDescending(item => item.EventDate.HasValue)
            .ThenByDescending(item => item.EventDate)
            .ThenByDescending(item => item.EntryDate)
            .ToListAsync();

        return events.Select(ToDto).ToList();
    }

    public async Task<EventDto?> GetByIdAsync(long id)
    {
        var ownerId = _currentUser.UserId;
        var item = await _db.Events
            .AsNoTracking()
            .Include(entity => entity.Expenses)
            .FirstOrDefaultAsync(entity => entity.Id == id && entity.CreatedBy == ownerId);
        return item is null ? null : ToDto(item);
    }

    public async Task<EventDto> CreateAsync(CreateEventDto request)
    {
        var ownerId = _currentUser.UserId;
        var name = ValidateName(request.Name);
        var entryDate = DateTime.UtcNow;

        var entity = new Event
        {
            Name = name,
            EventDate = request.EventDate,
            Notes = CleanNote(request.Notes),
            CreatedBy = ownerId,
            EntryDate = entryDate
        };

        foreach (var line in request.Expenses)
        {
            entity.Expenses.Add(MakeExpense(line, ownerId, entryDate));
        }

        _db.Events.Add(entity);
        await _db.SaveChangesAsync();

        return await GetByIdAsync(entity.Id) ?? ToDto(entity);
    }

    public async Task<EventDto?> UpdateAsync(long id, UpdateEventDto request)
    {
        var ownerId = _currentUser.UserId;
        var entity = await _db.Events
            .FirstOrDefaultAsync(item => item.Id == id && item.CreatedBy == ownerId);
        if (entity is null)
        {
            return null;
        }

        entity.Name = ValidateName(request.Name);
        entity.EventDate = request.EventDate;
        entity.Notes = CleanNote(request.Notes);

        await _db.SaveChangesAsync();
        return await GetByIdAsync(id);
    }

    public async Task<bool> DeleteAsync(long id)
    {
        var ownerId = _currentUser.UserId;
        var entity = await _db.Events
            .Include(item => item.Expenses)
            .FirstOrDefaultAsync(item => item.Id == id && item.CreatedBy == ownerId);
        if (entity is null)
        {
            return false;
        }

        // Removed explicitly as well as by the cascade: the database enforces
        // ON DELETE CASCADE, and this keeps the same intent in one place for the
        // in-memory provider the tests use.
        _db.EventExpenses.RemoveRange(entity.Expenses);
        _db.Events.Remove(entity);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<EventExpenseDto?> AddExpenseAsync(long eventId, EventExpenseWriteDto request)
    {
        var ownerId = _currentUser.UserId;
        var ownsEvent = await _db.Events
            .AsNoTracking()
            .AnyAsync(item => item.Id == eventId && item.CreatedBy == ownerId);
        if (!ownsEvent)
        {
            return null;
        }

        var expense = MakeExpense(request, ownerId, DateTime.UtcNow);
        expense.EventId = eventId;

        _db.EventExpenses.Add(expense);
        await _db.SaveChangesAsync();
        return ToDto(expense);
    }

    public async Task<EventExpenseDto?> UpdateExpenseAsync(
        long eventId,
        long expenseId,
        EventExpenseWriteDto request)
    {
        var ownerId = _currentUser.UserId;
        var expense = await _db.EventExpenses
            .FirstOrDefaultAsync(item =>
                item.Id == expenseId &&
                item.EventId == eventId &&
                item.CreatedBy == ownerId);
        if (expense is null)
        {
            return null;
        }

        expense.Cause = ValidateCause(request.Cause);
        expense.Amount = ValidateAmount(request.Amount);
        expense.IsOverspend = request.IsOverspend;

        await _db.SaveChangesAsync();
        return ToDto(expense);
    }

    public async Task<bool> DeleteExpenseAsync(long eventId, long expenseId)
    {
        var ownerId = _currentUser.UserId;
        var expense = await _db.EventExpenses
            .FirstOrDefaultAsync(item =>
                item.Id == expenseId &&
                item.EventId == eventId &&
                item.CreatedBy == ownerId);
        if (expense is null)
        {
            return false;
        }

        _db.EventExpenses.Remove(expense);
        await _db.SaveChangesAsync();
        return true;
    }

    private static EventExpense MakeExpense(
        EventExpenseWriteDto request,
        Guid ownerId,
        DateTime entryDate) => new()
        {
            Cause = ValidateCause(request.Cause),
            Amount = ValidateAmount(request.Amount),
            IsOverspend = request.IsOverspend,
            CreatedBy = ownerId,
            EntryDate = entryDate
        };

    private static EventDto ToDto(Event entity)
    {
        // Sum in memory over the included lines: the total is a property of the
        // response, not of the row, so it needs no projection trickery.
        var expenses = entity.Expenses
            .OrderBy(expense => expense.Id)
            .Select(ToDto)
            .ToList();

        return new EventDto
        {
            Id = entity.Id,
            Name = entity.Name,
            EventDate = entity.EventDate,
            Notes = entity.Notes,
            Total = expenses.Sum(expense => expense.Amount),
            ExpenseCount = expenses.Count,
            CreatedBy = entity.CreatedBy,
            EntryDate = entity.EntryDate,
            Expenses = expenses
        };
    }

    private static EventExpenseDto ToDto(EventExpense expense) => new()
    {
        Id = expense.Id,
        Cause = expense.Cause,
        Amount = expense.Amount,
        IsOverspend = expense.IsOverspend
    };

    private static string ValidateName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw Invalid("An event needs a name.");
        }
        if (trimmed.Length > 120)
        {
            throw Invalid("An event name can be at most 120 characters.");
        }
        return trimmed;
    }

    private static string ValidateCause(string? cause)
    {
        var trimmed = cause?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw Invalid("An expense needs a cause.");
        }
        if (trimmed.Length > 160)
        {
            throw Invalid("An expense cause can be at most 160 characters.");
        }
        return trimmed;
    }

    private static decimal ValidateAmount(decimal amount)
    {
        if (amount <= 0m)
        {
            throw Invalid("An expense amount must be greater than zero.");
        }
        if (decimal.Round(amount, 2) != amount)
        {
            throw Invalid("An expense amount can have at most 2 decimal places.");
        }
        return amount;
    }

    private static string? CleanNote(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static EventServiceException Invalid(string message) =>
        new(StatusCodes.Status400BadRequest, message);
}
