using Microsoft.Extensions.Logging.Abstractions;
using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.NaturalLanguageSearch;

namespace PickleballBooking.Tests;

public sealed class AvailabilitySearchServiceTests
{
    [Fact]
    public async Task SearchAsync_UsesSingaporeDateAndReturnsOnlyFreeMatchingHour()
    {
        var now = new DateTimeOffset(2026, 12, 25, 16, 30, 0, TimeSpan.Zero);
        var occupiedStart = new DateTimeOffset(2026, 12, 27, 11, 0, 0, TimeSpan.Zero);
        var reader = new StubAvailabilityReader([new Booking { CourtId = 1, StartUtc = occupiedStart }]);
        var interpreter = new StubRequestInterpreter(
            new AvailabilityRequestInterpretation(new DateOnly(2026, 12, 27), 19, 20));
        var service = CreateService(interpreter, reader, now);

        var result = await service.SearchAsync("tomorrow 7pm");

        Assert.Equal(new DateOnly(2026, 12, 26), interpreter.SingaporeToday);
        Assert.Equal("tomorrow 7pm", interpreter.Request);
        Assert.Equal(new DateOnly(2026, 12, 27), result.Date);
        Assert.Equal(19, result.StartHour);
        Assert.Equal(20, result.EndHour);
        Assert.Equal("Sun 27 Dec, 7pm", result.DisplayRange);
        Assert.Equal([2, 3], result.Slots.Select(slot => slot.CourtNumber));
        Assert.All(result.Slots, slot => Assert.Equal(19, slot.StartLocal.Hour));
    }

    [Theory]
    [InlineData(7, 12, 15, "Sun 27 Dec, 7am to 12pm")]
    [InlineData(12, 18, 18, "Sun 27 Dec, 12pm to 6pm")]
    [InlineData(18, 21, 9, "Sun 27 Dec, 6pm to 9pm")]
    [InlineData(19, 23, 12, "Sun 27 Dec, 7pm to 11pm")]
    public async Task SearchAsync_FiltersNamedPeriodUsingEndExclusiveRange(
        int startHour,
        int endHour,
        int expectedSlotCount,
        string expectedDisplayRange)
    {
        var interpreter = new StubRequestInterpreter(
            new AvailabilityRequestInterpretation(new DateOnly(2026, 12, 27), startHour, endHour));
        var service = CreateService(
            interpreter,
            new StubAvailabilityReader([]),
            new DateTimeOffset(2026, 12, 25, 16, 30, 0, TimeSpan.Zero));

        var result = await service.SearchAsync("day after tomorrow period");

        Assert.Equal(expectedSlotCount, result.Slots.Count);
        Assert.Equal(expectedDisplayRange, result.DisplayRange);
        Assert.Equal(
            Enumerable.Range(startHour, endHour - startHour),
            result.Slots.Select(slot => slot.StartLocal.Hour).Distinct().Order());
        Assert.DoesNotContain(result.Slots, slot => slot.StartLocal.Hour == endHour);
    }

    [Fact]
    public async Task SearchAsync_WithoutTimeReturnsAllFreeSlotsForInterpretedDate()
    {
        var interpreter = new StubRequestInterpreter(
            new AvailabilityRequestInterpretation(new DateOnly(2026, 12, 27), null, null));
        var service = CreateService(
            interpreter,
            new StubAvailabilityReader([]),
            new DateTimeOffset(2026, 12, 25, 16, 30, 0, TimeSpan.Zero));

        var result = await service.SearchAsync("tomorrow");

        Assert.Equal(48, result.Slots.Count);
        Assert.Equal("Sun 27 Dec, all available times", result.DisplayRange);
        Assert.Null(result.Message);
    }

    [Fact]
    public async Task SearchAsync_RequestsDateWhenInterpretationDoesNotContainOne()
    {
        var reader = new StubAvailabilityReader([]);
        var interpreter = new StubRequestInterpreter(new AvailabilityRequestInterpretation(null, 19, 20));
        var service = CreateService(
            interpreter,
            reader,
            new DateTimeOffset(2026, 12, 25, 16, 30, 0, TimeSpan.Zero));

        var result = await service.SearchAsync("7pm");

        Assert.Empty(result.Slots);
        Assert.NotNull(result.Message);
        Assert.Equal(0, reader.ReadCount);
    }

    [Fact]
    public async Task SearchAsync_RejectsDateBeyondAvailabilityWindow()
    {
        var interpreter = new StubRequestInterpreter(
            new AvailabilityRequestInterpretation(new DateOnly(2027, 1, 10), 19, 20));
        var service = CreateService(
            interpreter,
            new StubAvailabilityReader([]),
            new DateTimeOffset(2026, 12, 25, 16, 30, 0, TimeSpan.Zero));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.SearchAsync("next month 7pm"));
    }

    private static AvailabilitySearchService CreateService(
        IAvailabilityRequestInterpreter interpreter,
        StubAvailabilityReader reader,
        DateTimeOffset now)
    {
        return new AvailabilitySearchService(
            interpreter,
            new AvailabilityService(reader, new FixedTimeProvider(now)),
            new FixedTimeProvider(now),
            NullLogger<AvailabilitySearchService>.Instance);
    }

    private sealed class StubRequestInterpreter(AvailabilityRequestInterpretation interpretation)
        : IAvailabilityRequestInterpreter
    {
        public string? Request { get; private set; }

        public DateOnly? SingaporeToday { get; private set; }

        public Task<AvailabilityRequestInterpretation> InterpretAsync(
            string request,
            DateOnly singaporeToday,
            CancellationToken cancellationToken)
        {
            Request = request;
            SingaporeToday = singaporeToday;
            return Task.FromResult(interpretation);
        }
    }

    private sealed class StubAvailabilityReader(IReadOnlyCollection<Booking> bookings) : IBookingAvailabilityReader
    {
        public int ReadCount { get; private set; }

        public Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            CancellationToken cancellationToken)
        {
            ReadCount++;
            return Task.FromResult(bookings);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
