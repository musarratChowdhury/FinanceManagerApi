namespace FinanceManagerApi.Models.Entity;

/// <summary>
/// One line of spending inside an <see cref="Event"/>.
///
/// The date comes from the event (one date per outing), and there is no category:
/// event spending is self-contained and intentionally does not participate in the
/// category budgets.
/// </summary>
public class EventExpense
{
    public long Id { get; set; }

    public long EventId { get; set; }
    public Event? Event { get; set; }

    /// <summary>What the money went on ("Fuel", "Hotel", "Lunch").</summary>
    public string Cause { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    /// <summary>
    /// Marked by the user as more than expected. Rendering only: the API stores the
    /// flag and the screen draws the amount in red.
    /// </summary>
    public bool IsOverspend { get; set; }

    /// <summary>Mirrors the event owner, so a line can be scoped without a join.</summary>
    public Guid CreatedBy { get; set; }

    public DateTime EntryDate { get; set; } = DateTime.UtcNow;
}
