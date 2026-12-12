using FinanceManagerApi.Models.DTO;
using FinanceManagerApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinanceManagerApi.Controllers;

/// <summary>
/// Events: a named outing with its own expense lines. Separate from the Expenses
/// ledger by design — see <see cref="Models.Entity.Event"/>.
/// </summary>
[ApiController]
[Authorize]
[Route("api/events")]
public sealed class EventsController : ControllerBase
{
    private readonly IEventService _events;

    public EventsController(IEventService events)
    {
        _events = events;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? search)
    {
        try
        {
            return Ok(await _events.GetAllAsync(search));
        }
        catch (EventServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        var item = await _events.GetByIdAsync(id);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateEventDto request)
    {
        try
        {
            var created = await _events.CreateAsync(request);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (EventServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpPatch("{id:long}")]
    public async Task<IActionResult> Update(long id, [FromBody] UpdateEventDto request)
    {
        try
        {
            var updated = await _events.UpdateAsync(id, request);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (EventServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        return await _events.DeleteAsync(id) ? NoContent() : NotFound();
    }

    [HttpPost("{id:long}/expenses")]
    public async Task<IActionResult> CreateExpense(long id, [FromBody] EventExpenseWriteDto request)
    {
        try
        {
            var created = await _events.AddExpenseAsync(id, request);
            return created is null ? NotFound() : Ok(created);
        }
        catch (EventServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpPatch("{id:long}/expenses/{expenseId:long}")]
    public async Task<IActionResult> UpdateExpense(
        long id,
        long expenseId,
        [FromBody] EventExpenseWriteDto request)
    {
        try
        {
            var updated = await _events.UpdateExpenseAsync(id, expenseId, request);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (EventServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpDelete("{id:long}/expenses/{expenseId:long}")]
    public async Task<IActionResult> DeleteExpense(long id, long expenseId)
    {
        return await _events.DeleteExpenseAsync(id, expenseId) ? NoContent() : NotFound();
    }
}
