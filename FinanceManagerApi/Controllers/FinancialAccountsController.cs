using FinanceManagerApi.Models.DTO;
using FinanceManagerApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinanceManagerApi.Controllers;

[ApiController]
[Authorize]
[Route("api/accounts")]
public sealed class FinancialAccountsController : ControllerBase
{
    private readonly IFinancialAccountService _accounts;

    public FinancialAccountsController(IFinancialAccountService accounts)
    {
        _accounts = accounts;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? type, [FromQuery] string? status)
    {
        try
        {
            return Ok(await _accounts.GetAllAsync(type, status));
        }
        catch (AccountServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary([FromQuery] DateOnly? asOf = null)
    {
        try
        {
            return Ok(await _accounts.GetSummaryAsync(asOf ?? DateOnly.FromDateTime(DateTime.UtcNow)));
        }
        catch (AccountServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var account = await _accounts.GetByIdAsync(id);
        return account is null ? NotFound() : Ok(account);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateFinancialAccountDto request)
    {
        try
        {
            return Ok(await _accounts.CreateAsync(request));
        }
        catch (AccountServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateFinancialAccountDto request)
    {
        try
        {
            var account = await _accounts.UpdateAsync(id, request);
            return account is null ? NotFound() : Ok(account);
        }
        catch (AccountServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        try
        {
            return await _accounts.DeleteAsync(id) ? NoContent() : NotFound();
        }
        catch (AccountServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpPost("{id:guid}/entries")]
    public async Task<IActionResult> CreateEntry(Guid id, [FromBody] AccountEntryWriteDto request)
    {
        try
        {
            var entry = await _accounts.CreateEntryAsync(id, request);
            return entry is null ? NotFound() : Ok(entry);
        }
        catch (AccountServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpPatch("/api/entries/{entryId:guid}")]
    public async Task<IActionResult> UpdateEntry(Guid entryId, [FromBody] AccountEntryWriteDto request)
    {
        try
        {
            var entry = await _accounts.UpdateEntryAsync(entryId, request);
            return entry is null ? NotFound() : Ok(entry);
        }
        catch (AccountServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }

    [HttpDelete("/api/entries/{entryId:guid}")]
    public async Task<IActionResult> DeleteEntry(Guid entryId)
    {
        try
        {
            return await _accounts.DeleteEntryAsync(entryId) ? NoContent() : NotFound();
        }
        catch (AccountServiceException error)
        {
            return StatusCode(error.StatusCode, new { message = error.Message });
        }
    }
}
