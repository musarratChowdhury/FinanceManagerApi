namespace FinanceManagerApi.Models.DTO;

/// <summary>One line of an event, as the screen renders it.</summary>
public sealed class EventExpenseDto
{
    public long Id { get; set; }
    public string Cause { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public bool IsOverspend { get; set; }
}

/// <summary>An event together with its lines and the derived total.</summary>
public sealed class EventDto
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly? EventDate { get; set; }
    public string? Notes { get; set; }

    /// <summary>Sum of the lines. Derived on every read, never stored.</summary>
    public decimal Total { get; set; }

    /// <summary>How many lines the event has — shown on the collapsed card.</summary>
    public int ExpenseCount { get; set; }

    public Guid CreatedBy { get; set; }
    public DateTime EntryDate { get; set; }

    public List<EventExpenseDto> Expenses { get; set; } = new();
}

/// <summary>Request body for creating an event, optionally with its first lines.</summary>
public sealed class CreateEventDto
{
    public string Name { get; set; } = string.Empty;
    public DateOnly? EventDate { get; set; }
    public string? Notes { get; set; }
    public List<EventExpenseWriteDto> Expenses { get; set; } = new();
}

/// <summary>
/// Request body for editing the event header. Full replace: whatever is omitted is
/// cleared, which is what lets the date be removed again.
/// </summary>
public sealed class UpdateEventDto
{
    public string Name { get; set; } = string.Empty;
    public DateOnly? EventDate { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Request body for adding or editing one line.</summary>
public sealed class EventExpenseWriteDto
{
    public string Cause { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public bool IsOverspend { get; set; }
}

public sealed class EventServiceException : Exception
{
    public EventServiceException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }

    public int StatusCode { get; }
}
