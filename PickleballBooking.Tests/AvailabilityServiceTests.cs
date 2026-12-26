using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Tests;

public sealed class AvailabilityServiceTests
{
    [Fact]
    public async Task GetFreeSlotsAsync_ExcludesStartedAndOccupiedSlots()
    {
        var now = new DateTimeOffset(2026, 12, 26, 2, 30, 0, TimeSpan.Zero);
        var occupiedStart = new DateTimeOffset(2026, 12, 26, 3, 0, 0, TimeSpan.Zero);
        var reader = new StubAvailabilityReader(
        [
            new Booking { CourtId = 1, StartUtc = occupiedStart },
            new Booking { CourtId = 2, StartUtc = occupiedStart }
        ]);
        var service = new AvailabilityService(reader, new FixedTimeProvider(now));

        var slots = await service.GetFreeSlotsAsync(new DateOnly(2026, 12, 26));

        Assert.Equal(34, slots.Count);
        Assert.DoesNotContain(slots, slot => slot.StartLocal.Hour < 11);
        Assert.DoesNotContain(slots, slot => (slot.CourtNumber is 1 or 2) && slot.StartLocal.Hour == 11);
        Assert.Contains(slots, slot => slot.CourtNumber == 3 && slot.StartLocal.Hour == 11);
    }

    [Theory]
    [InlineData(2026, 12, 25)]
    [InlineData(2027, 1, 10)]
    public async Task GetFreeSlotsAsync_RejectsDatesOutsideSingaporeBookingWindow(int year, int month, int day)
    {
        var service = new AvailabilityService(
            new StubAvailabilityReader([]),
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 25, 18, 30, 0, TimeSpan.Zero)));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.GetFreeSlotsAsync(new DateOnly(year, month, day)));
    }

    [Fact]
    public async Task GetFreeSlotsAsync_AllowsFourteenthDayUsingSingaporeDate()
    {
        var service = new AvailabilityService(
            new StubAvailabilityReader([]),
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 25, 18, 30, 0, TimeSpan.Zero)));

        var slots = await service.GetFreeSlotsAsync(new DateOnly(2027, 1, 9));

        Assert.Equal(48, slots.Count);
    }

    [Theory]
    [InlineData(2026, 12, 25, 15, 50)]
    [InlineData(2026, 12, 25, 16, 60)]
    [InlineData(2026, 12, 26, 7, 60)]
    [InlineData(2026, 12, 27, 22, 60)]
    [InlineData(2026, 12, 28, 7, 50)]
    public void GetPrice_UsesSingaporeSlotStartTime(int year, int month, int day, int hour, decimal expectedPrice)
    {
        var singaporeOffset = TimeSpan.FromHours(8);
        var startLocal = new DateTimeOffset(year, month, day, hour, 0, 0, singaporeOffset);

        Assert.Equal(expectedPrice, AvailabilityService.GetPrice(startLocal));
    }

    private sealed class StubAvailabilityReader(IReadOnlyCollection<Booking> bookings) : IBookingAvailabilityReader
    {
        public Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(bookings);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}