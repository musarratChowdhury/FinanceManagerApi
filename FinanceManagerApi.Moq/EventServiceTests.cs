using FinanceManagerApi.DbContext;
using FinanceManagerApi.Models.DTO;
using FinanceManagerApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace FinanceManagerApi.Moq;

/// <summary>
/// Runs <see cref="EventService"/> against a real <see cref="FinanceDbContext"/> (in-memory
/// provider) so the things Moq cannot see — the "Expenses" include, the persisted order and
/// the relationship between a line and its event — are exercised too.
///
/// The invariant worth protecting is that the total is never stored: every read sums the
/// lines, so an add, an edit or a delete is reflected without a second write.
/// </summary>
public class EventServiceTests
{
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private sealed class StubCurrentUser : ICurrentUser
    {
        public StubCurrentUser(Guid userId) => UserId = userId;
        public Guid UserId { get; }
        public bool IsAuthenticated => true;
    }

    private static FinanceDbContext CreateContext()
        => new(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase($"events-{Guid.NewGuid()}")
            .Options);

    private static EventService CreateService(FinanceDbContext context, Guid userId)
        => new(context, new StubCurrentUser(userId));

    private static CreateEventDto TourWithTwoLines() => new()
    {
        Name = "  Cox Bazar tour  ",
        EventDate = new DateOnly(2026, 11, 14),
        Notes = "  with friends  ",
        Expenses = new List<EventExpenseWriteDto>
        {
            new() { Cause = "Fuel", Amount = 4500.50m },
            new() { Cause = "Hotel", Amount = 9200m, IsOverspend = true },
        },
    };

    [Fact]
    public async Task CreateAsync_ShouldTrimHeaderFields_AndSumTheLines()
    {
        await using var context = CreateContext();
        var sut = CreateService(context, OwnerId);

        var created = await sut.CreateAsync(TourWithTwoLines());

        Assert.Equal("Cox Bazar tour", created.Name);
        Assert.Equal("with friends", created.Notes);
        Assert.Equal(new DateOnly(2026, 11, 14), created.EventDate);
        Assert.Equal(2, created.ExpenseCount);
        Assert.Equal(13700.50m, created.Total);
        Assert.Contains(created.Expenses, line => line is { Cause: "Hotel", IsOverspend: true });
    }

    [Fact]
    public async Task CreateAsync_ShouldAllowAnEventWithNoDateAndNoLines()
    {
        await using var context = CreateContext();
        var sut = CreateService(context, OwnerId);

        var created = await sut.CreateAsync(new CreateEventDto { Name = "Office picnic" });

        Assert.Null(created.EventDate);
        Assert.Equal(0m, created.Total);
        Assert.Empty(created.Expenses);
    }

    [Fact]
    public async Task Total_ShouldFollowEveryLineChange_WithoutBeingStored()
    {
        await using var context = CreateContext();
        var sut = CreateService(context, OwnerId);
        var created = await sut.CreateAsync(TourWithTwoLines());

        var added = await sut.AddExpenseAsync(
            created.Id,
            new EventExpenseWriteDto { Cause = "Lunch", Amount = 1200m });
        Assert.NotNull(added);
        Assert.Equal(14900.50m, (await sut.GetByIdAsync(created.Id))!.Total);

        var updated = await sut.UpdateExpenseAsync(
            created.Id,
            added!.Id,
            new EventExpenseWriteDto { Cause = "Lunch (big group)", Amount = 1500.75m, IsOverspend = true });
        Assert.NotNull(updated);
        Assert.Equal(15201.25m, (await sut.GetByIdAsync(created.Id))!.Total);

        Assert.True(await sut.DeleteExpenseAsync(created.Id, added.Id));
        var afterDelete = await sut.GetByIdAsync(created.Id);
        Assert.Equal(13700.50m, afterDelete!.Total);
        Assert.Equal(2, afterDelete.ExpenseCount);
    }

    [Fact]
    public async Task UpdateAsync_ShouldBeAbleToClearTheOptionalDate()
    {
        await using var context = CreateContext();
        var sut = CreateService(context, OwnerId);
        var created = await sut.CreateAsync(TourWithTwoLines());

        var updated = await sut.UpdateAsync(
            created.Id,
            new UpdateEventDto { Name = "Cox Bazar tour", EventDate = null, Notes = null });

        Assert.NotNull(updated);
        Assert.Null(updated!.EventDate);
        Assert.Null(updated.Notes);
        // Clearing the header must not touch the lines.
        Assert.Equal(13700.50m, updated.Total);
    }

    [Fact]
    public async Task Reads_ShouldBeScopedToTheOwner()
    {
        await using var context = CreateContext();
        var created = await CreateService(context, OwnerId).CreateAsync(TourWithTwoLines());
        var stranger = CreateService(context, OtherId);

        Assert.Empty(await stranger.GetAllAsync(null));
        Assert.Null(await stranger.GetByIdAsync(created.Id));
        Assert.Null(await stranger.UpdateAsync(created.Id, new UpdateEventDto { Name = "Stolen" }));
        Assert.False(await stranger.DeleteAsync(created.Id));

        // A stranger cannot add a line to, or remove a line from, someone else's event.
        Assert.Null(await stranger.AddExpenseAsync(
            created.Id,
            new EventExpenseWriteDto { Cause = "Mine", Amount = 1m }));
        Assert.False(await stranger.DeleteExpenseAsync(created.Id, created.Expenses[0].Id));

        var owner = await CreateService(context, OwnerId).GetByIdAsync(created.Id);
        Assert.Equal(13700.50m, owner!.Total);
    }

    [Fact]
    public async Task DeleteAsync_ShouldRemoveTheEventAndItsLines()
    {
        await using var context = CreateContext();
        var sut = CreateService(context, OwnerId);
        var created = await sut.CreateAsync(TourWithTwoLines());

        Assert.True(await sut.DeleteAsync(created.Id));

        Assert.Null(await sut.GetByIdAsync(created.Id));
        Assert.Empty(context.EventExpenses);
    }

    [Fact]
    public async Task GetAllAsync_ShouldFilterByName_CaseInsensitively()
    {
        await using var context = CreateContext();
        var sut = CreateService(context, OwnerId);
        await sut.CreateAsync(TourWithTwoLines());
        await sut.CreateAsync(new CreateEventDto { Name = "Office picnic", EventDate = new DateOnly(2026, 1, 5) });

        Assert.Equal("Cox Bazar tour", (await sut.GetAllAsync("COX")).Single().Name);
        Assert.Equal("Cox Bazar tour", (await sut.GetAllAsync("bazar")).Single().Name);
        Assert.Empty(await sut.GetAllAsync("nothing matches this"));
        Assert.Equal(2, (await sut.GetAllAsync(null)).Count);
    }

    [Fact]
    public async Task GetAllAsync_ShouldListDatedEventsNewestFirst_WithUndatedLast()
    {
        await using var context = CreateContext();
        var sut = CreateService(context, OwnerId);
        await sut.CreateAsync(new CreateEventDto { Name = "Undated" });
        await sut.CreateAsync(new CreateEventDto { Name = "Older", EventDate = new DateOnly(2025, 3, 2) });
        await sut.CreateAsync(new CreateEventDto { Name = "Newer", EventDate = new DateOnly(2026, 12, 1) });

        var names = (await sut.GetAllAsync(null)).Select(item => item.Name).ToList();

        Assert.Equal(new[] { "Newer", "Older", "Undated" }, names);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateAsync_ShouldRejectABlankName(string name)
    {
        await using var context = CreateContext();
        var sut = CreateService(context, OwnerId);

        var error = await Assert.ThrowsAsync<EventServiceException>(
            () => sut.CreateAsync(new CreateEventDto { Name = name }));

        Assert.Equal(StatusCodes.Status400BadRequest, error.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(10.555)]
    public async Task AddExpenseAsync_ShouldRejectAnInvalidAmount(decimal amount)
    {
        await using var context = CreateContext();
        var sut = CreateService(context, OwnerId);
        var created = await sut.CreateAsync(new CreateEventDto { Name = "Office picnic" });

        var error = await Assert.ThrowsAsync<EventServiceException>(
            () => sut.AddExpenseAsync(created.Id, new EventExpenseWriteDto { Cause = "Tea", Amount = amount }));

        Assert.Equal(StatusCodes.Status400BadRequest, error.StatusCode);
    }
}
