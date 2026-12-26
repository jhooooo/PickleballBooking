using Microsoft.EntityFrameworkCore;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;

namespace PickleballBooking.Tests;

[CollectionDefinition("SQL Server integration tests", DisableParallelization = true)]
public sealed class SqlServerIntegrationTestCollection : ICollectionFixture<SqlServerTestDatabase>
{
    public const string Name = "SQL Server integration tests";
}

[Collection(SqlServerIntegrationTestCollection.Name)]
public sealed class SqlServerBookingConcurrencyTests(SqlServerTestDatabase database)
{
    private static readonly TimeSpan SingaporeOffset = TimeSpan.FromHours(8);

    [Fact]
    public async Task ConcurrentUsersBookingSameCourtAndTime_ExactlyOneSucceeds()
    {
        const int userCount = 32;
        var nowUtc = DateTimeOffset.UtcNow;
        var date = GetBookableDate(nowUtc, daysAhead: 2);
        var userIds = Enumerable.Range(0, userCount)
            .Select(_ => $"same-slot-{Guid.NewGuid():N}")
            .ToArray();
        await database.AddUsersAsync(userIds);

        var results = await RunTogetherAsync(
            userIds.Select(userId =>
                (Func<Task<BookingResult>>)(() => BookAsync(userId, courtNumber: 1, date, startHour: 10))));

        Assert.Single(results, result => result == BookingResult.Booked);
        Assert.Equal(userCount - 1, results.Count(result => result == BookingResult.SlotTaken));

        await using var dbContext = database.CreateDbContext();
        var startUtc = ToUtc(date, 10);
        Assert.Equal(
            1,
            await dbContext.Bookings.CountAsync(booking =>
                booking.CourtId == 1 && booking.StartUtc == startUtc));
    }

    [Fact]
    public async Task ConcurrentBookingsByOneUser_ExactlyTwoSucceed()
    {
        const int bookingCount = 8;
        var nowUtc = DateTimeOffset.UtcNow;
        var date = GetBookableDate(nowUtc, daysAhead: 3);
        var userId = $"booking-limit-{Guid.NewGuid():N}";
        await database.AddUsersAsync([userId]);

        var results = await RunTogetherAsync(
            Enumerable.Range(7, bookingCount)
                .Select(startHour =>
                    (Func<Task<BookingResult>>)(() => BookAsync(userId, courtNumber: 1, date, startHour))));

        Assert.Equal(2, results.Count(result => result == BookingResult.Booked));
        Assert.Equal(bookingCount - 2, results.Count(result => result == BookingResult.UpcomingLimitReached));

        await using var dbContext = database.CreateDbContext();
        Assert.Equal(2, await dbContext.Bookings.CountAsync(booking => booking.UserId == userId));
    }

    [Fact]
    public async Task SameTimeOnDifferentCourts_BothBookingsSucceed()
    {
        var nowUtc = DateTimeOffset.UtcNow;
        var date = GetBookableDate(nowUtc, daysAhead: 4);
        var firstUserId = $"different-court-1-{Guid.NewGuid():N}";
        var secondUserId = $"different-court-2-{Guid.NewGuid():N}";
        await database.AddUsersAsync([firstUserId, secondUserId]);

        var results = await RunTogetherAsync(
        [
            () => BookAsync(firstUserId, courtNumber: 1, date, startHour: 10),
            () => BookAsync(secondUserId, courtNumber: 2, date, startHour: 10)
        ]);

        Assert.All(results, result => Assert.Equal(BookingResult.Booked, result));

        await using var dbContext = database.CreateDbContext();
        Assert.Equal(
            2,
            await dbContext.Bookings.CountAsync(booking =>
                (booking.UserId == firstUserId || booking.UserId == secondUserId)
                && booking.StartUtc == ToUtc(date, 10)));
    }

    private async Task<BookingResult> BookAsync(
        string userId,
        int courtNumber,
        DateOnly date,
        int startHour)
    {
        var nowUtc = DateTimeOffset.UtcNow;
        await using var dbContext = database.CreateDbContext();
        var availabilityService = new AvailabilityService(
            new EFBookingAvailabilityReader(dbContext),
            new FixedTimeProvider(nowUtc));
        var bookingService = new BookingService(
            availabilityService,
            new EFBookingStore(dbContext),
            new FixedTimeProvider(nowUtc));

        return await bookingService.BookAsync(userId, courtNumber, date, startHour);
    }

    private static async Task<IReadOnlyCollection<BookingResult>> RunTogetherAsync(
        IEnumerable<Func<Task<BookingResult>>> attempts)
    {
        var attemptFactories = attempts.ToArray();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;

        var tasks = attemptFactories.Select(async attempt =>
        {
            if (Interlocked.Increment(ref readyCount) == attemptFactories.Length)
            {
                ready.SetResult();
            }

            await start.Task;
            return await attempt();
        }).ToArray();

        await ready.Task;
        start.SetResult();
        return await Task.WhenAll(tasks);
    }

    private static DateOnly GetBookableDate(DateTimeOffset nowUtc, int daysAhead)
    {
        return DateOnly.FromDateTime(nowUtc.ToOffset(SingaporeOffset).DateTime).AddDays(daysAhead);
    }

    private static DateTimeOffset ToUtc(DateOnly date, int hour)
    {
        return new DateTimeOffset(
            date.Year,
            date.Month,
            date.Day,
            hour,
            0,
            0,
            SingaporeOffset).ToUniversalTime();
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
