namespace FinanceManagerApi.Models.Entity;

/// <summary>
/// A named outing — a tour, a trip, a dinner with friends — that owns its own
/// expense lines.
///
/// Deliberately kept OUT of the main ledger: an <see cref="EventExpense"/> is not an
/// <see cref="Expense"/>, so event spending never reaches the dashboard, the budgets
/// or cash flow. The event's total is derived from its lines (see
/// <c>EventService.ToDto</c>) and is never stored, so it cannot drift when a line is
/// edited or deleted.
/// </summary>
public class Event
{
    public long Id { get; set; }

    /// <summary>The searchable name of the event ("Cox's Bazar tour").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Optional: an event can be kept before a date is known. A calendar date rather
    /// than an instant, so there is no timezone to get wrong on the way in.
    /// </summary>
    public DateOnly? EventDate { get; set; }

    public string? Notes { get; set; }

    /// <summary>Set from the authenticated caller; never trusted from a request body.</summary>
    public Guid CreatedBy { get; set; }

    public DateTime EntryDate { get; set; } = DateTime.UtcNow;

    public List<EventExpense> Expenses { get; set; } = new();
}
