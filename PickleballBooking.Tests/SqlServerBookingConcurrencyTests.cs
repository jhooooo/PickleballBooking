using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using OpenIddict.Abstractions;
using System.Data.Common;
using System.Text.RegularExpressions;
using PickleballBooking.Web.Data;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Features.Mcp;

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

        var resultCounts = Enum.GetValues<BookingResult>()
            .ToDictionary(result => result, result => results.Count(actual => actual == result));
        var resultCountsMessage = string.Join(
            ", ",
            resultCounts.Select(pair => $"{pair.Key}={pair.Value}"));
        Assert.True(
            resultCounts[BookingResult.Booked] == 1
                && results.All(result =>
                    result is BookingResult.Booked or BookingResult.SlotTaken or BookingResult.SlotUnavailable),
            $"Expected exactly one booked result; every other result must be SlotTaken or SlotUnavailable. Result counts: {resultCountsMessage}");

        await using var dbContext = database.CreateDbContext();
        var startUtc = ToUtc(date, 10);
        var activeBookingCount = await dbContext.Bookings.CountAsync(booking =>
            booking.CourtId == 1
                && booking.StartUtc == startUtc
                && booking.CancelledUtc == null);
        Assert.True(
            activeBookingCount == 1,
            $"Expected exactly one active booking for court 1 at {startUtc:O}, found {activeBookingCount}. Result counts: {resultCountsMessage}");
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

    [Fact]
    public async Task ConcurrentSameTimeRequestsByOneUser_ExactlyOneSucceeds()
    {
        var date = GetBookableDate(DateTimeOffset.UtcNow, daysAhead: 5);
        var userId = $"same-time-{Guid.NewGuid():N}";
        await database.AddUsersAsync([userId]);

        var results = await RunTogetherAsync([
            () => BookAsync(userId, 2, date, 10),
            () => BookAsync(userId, 3, date, 10)
        ]);
        Assert.Single(results, result => result == BookingResult.Booked);
        Assert.Single(results, result => result == BookingResult.AlreadyBookedAtTime);

        await using var dbContext = database.CreateDbContext();
        Assert.Equal(1, await dbContext.Bookings.CountAsync(booking => booking.UserId == userId));
    }

    [Fact]
    public async Task ThreeHourWrite_GroupsRowsAndRollsBackWhenALaterHourIsTaken()
    {
        var date = GetBookableDate(DateTimeOffset.UtcNow, daysAhead: 8);
        var owner = $"later-owner-{Guid.NewGuid():N}";
        var requester = $"long-request-{Guid.NewGuid():N}";
        await database.AddUsersAsync([owner, requester]);
        Assert.Equal(BookingResult.Booked, await BookAsync(owner, 2, date, 12));

        await using var dbContext = database.CreateDbContext();
        var store = new EFBookingStore(dbContext);
        Assert.Equal(BookingWriteResult.SlotTaken,
            await store.CreateAsync(requester, [1, 2], ToUtc(date, 10), 3, DateTimeOffset.UtcNow, default));
        dbContext.ChangeTracker.Clear();
        Assert.Equal(0, await dbContext.Bookings.CountAsync(booking => booking.UserId == requester));

        Assert.Equal(BookingWriteResult.Created,
            await store.CreateAsync(requester, [1, 3], ToUtc(date, 10), 3, DateTimeOffset.UtcNow, default));
        var rows = await dbContext.Bookings.Where(booking => booking.UserId == requester).OrderBy(booking => booking.Id).ToArrayAsync();
        Assert.Equal(6, rows.Length);
        Assert.Equal(ToUtc(date, 10), rows[0].StartUtc);
        Assert.All(rows.Skip(1), row => Assert.Equal(rows[0].Id, row.ParentBookingId));
        Assert.Equal(BookingWriteResult.AlreadyBookedAtTime,
            await store.CreateAsync(requester, [2], ToUtc(date, 11), 2, DateTimeOffset.UtcNow, default));
    }

    [Fact]
    public async Task MultiCourtWrite_WhenOneCourtIsTaken_RollsBackBoth()
    {
        var date = GetBookableDate(DateTimeOffset.UtcNow, daysAhead: 6);
        var owner = $"occupied-{Guid.NewGuid():N}";
        var requester = $"multi-request-{Guid.NewGuid():N}";
        await database.AddUsersAsync([owner, requester]);
        Assert.Equal(BookingResult.Booked, await BookAsync(owner, 2, date, 10));

        await using var dbContext = database.CreateDbContext();
        var store = new EFBookingStore(dbContext);
        var result = await store.CreateAsync(requester, [1, 2], ToUtc(date, 10), 1, DateTimeOffset.UtcNow, default);
        Assert.Equal(BookingWriteResult.SlotTaken, result);
        Assert.Equal(0, await dbContext.Bookings.CountAsync(booking => booking.UserId == requester));
    }

    [Fact]
    public async Task TwoCourtsBookedTogether_CreateOneGroup()
    {
        var date = GetBookableDate(DateTimeOffset.UtcNow, daysAhead: 7);
        var userId = $"two-courts-{Guid.NewGuid():N}";
        await database.AddUsersAsync([userId]);
        await using var dbContext = database.CreateDbContext();
        var service = new BookingService(
            new AvailabilityService(new EFBookingAvailabilityReader(dbContext), TimeProvider.System),
            new EFBookingStore(dbContext),
            TimeProvider.System);

        Assert.Equal(BookingResult.Booked, await service.BookAsync(userId, [1, 2], date, 10));
        var rows = await dbContext.Bookings.Where(booking => booking.UserId == userId).OrderBy(booking => booking.Id).ToArrayAsync();
        Assert.Equal(2, rows.Length);
        Assert.Null(rows[0].ParentBookingId);
        Assert.Equal(rows[0].Id, rows[1].ParentBookingId);

        Assert.Equal(BookingCancellationResult.Cancelled, await service.CancelAsync(userId, rows[0].Id));
        Assert.Equal(0, await dbContext.Bookings.CountAsync(booking => booking.UserId == userId && booking.CancelledUtc == null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BookingRetry_ReplaysRollbackOrRecognizesCommittedGroup(bool failAfterCommit)
    {
        var userId = $"retry-booking-{Guid.NewGuid():N}";
        await database.AddUsersAsync([userId]);
        var saveFailure = new FailAfterSave(2);
        var commitFailure = new FailAfterCommit();
        await using var dbContext = CreateRetryDbContext(failAfterCommit ? commitFailure : saveFailure);
        var store = new EFBookingStore(dbContext);
        var startUtc = ToUtc(GetBookableDate(DateTimeOffset.UtcNow, failAfterCommit ? 9 : 11), 10);

        var result = await store.CreateAsync(userId, [1, 2], startUtc, 3, DateTimeOffset.UtcNow, default);

        Assert.Equal(BookingWriteResult.Created, result);
        Assert.True(failAfterCommit ? commitFailure.Failed : saveFailure.Failed);
        var rows = await dbContext.Bookings.AsNoTracking().Where(booking => booking.UserId == userId).ToArrayAsync();
        Assert.Equal(6, rows.Length);
        var parent = Assert.Single(rows, booking => booking.ParentBookingId is null);
        Assert.All(rows.Where(booking => booking.Id != parent.Id), booking => Assert.Equal(parent.Id, booking.ParentBookingId));
        Assert.Equal(6, rows.Select(booking => (booking.CourtId, booking.StartUtc)).Distinct().Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationRetry_ReplaysRollbackOrRecognizesCommit(bool failAfterCommit)
    {
        var userId = $"retry-cancel-{Guid.NewGuid():N}";
        await database.AddUsersAsync([userId]);
        var startUtc = ToUtc(GetBookableDate(DateTimeOffset.UtcNow, 10), 10);
        await using (var setup = database.CreateDbContext())
        {
            Assert.Equal(BookingWriteResult.Created,
                await new EFBookingStore(setup).CreateAsync(userId, [1, 2], startUtc, 2, DateTimeOffset.UtcNow, default));
        }

        var interceptor = new FailCancellationCommit(failAfterCommit);
        await using var dbContext = CreateRetryDbContext(interceptor);
        var parentId = await dbContext.Bookings.Where(booking => booking.UserId == userId && booking.ParentBookingId == null)
            .Select(booking => booking.Id).SingleAsync();
        var result = await new EFBookingStore(dbContext).CancelAsync(userId, parentId, DateTimeOffset.UtcNow, default);

        Assert.Equal(BookingCancellationWriteResult.Cancelled, result);
        Assert.True(interceptor.Failed);
        Assert.Equal(4, await dbContext.Bookings.CountAsync(booking => booking.UserId == userId && booking.CancelledUtc != null));
    }

    [Fact]
    public async Task OAuthSeeder_RetriesRepeatedConnectionFailuresAndIsIdempotentAfterSave()
    {
        var connectionFailure = new FailConnectionOpening(7);
        var saveFailure = new FailAfterSave(1);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<BookingDbContext>(options => ConfigureRetryOptions(options)
            .AddInterceptors(connectionFailure, saveFailure));
        services.AddOpenIddict().AddCore(options => options.UseEntityFrameworkCore().UseDbContext<BookingDbContext>());
        await using var provider = services.BuildServiceProvider();
        var seeder = new McpOAuthClientSeeder(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new TestEnvironment(),
            NullLogger<McpOAuthClientSeeder>.Instance);

        await seeder.StartAsync(default);

        Assert.Equal(7, connectionFailure.Failures);
        Assert.True(saveFailure.Failed);
        await using var scope = provider.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        Assert.NotNull(await manager.FindByClientIdAsync(McpOAuthConfiguration.ClientId));
        await seeder.StartAsync(default);
    }

    [Fact]
    public async Task Migration_MergesActiveSameTimeBookingsAndPreservesCancelledHistory()
    {
        var isolated = new SqlServerTestDatabase();
        await isolated.InitializeAsync();
        try
        {
            await using var dbContext = isolated.CreateDbContext();
            var migrator = dbContext.GetService<IMigrator>();
            await migrator.MigrateAsync("20270101094024_AddMcpOAuth");
            var userId = $"migration-{Guid.NewGuid():N}";
            await isolated.AddUsersAsync([userId]);
            var start = ToUtc(GetBookableDate(DateTimeOffset.UtcNow, 2), 10);
            var cancelled = DateTimeOffset.UtcNow;
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO [Bookings] ([CourtId], [UserId], [StartUtc], [CancelledUtc]) VALUES (1, {userId}, {start}, NULL), (2, {userId}, {start}, NULL), (3, {userId}, {start}, {cancelled})");

            var script = migrator.GenerateScript(
                "20270101094024_AddMcpOAuth",
                "20270101155247_AddMultiCourtBookings",
                MigrationsSqlGenerationOptions.Idempotent);
            await dbContext.Database.OpenConnectionAsync();
            foreach (var _ in Enumerable.Range(0, 2))
            {
                foreach (var batch in Regex.Split(script, @"(?im)^[ \t]*GO[ \t]*\r?$"))
                {
                    if (string.IsNullOrWhiteSpace(batch))
                    {
                        continue;
                    }

                    await using var command = dbContext.Database.GetDbConnection().CreateCommand();
                    command.CommandText = batch;
                    await command.ExecuteNonQueryAsync();
                }
            }
            var rows = await dbContext.Bookings.Where(booking => booking.UserId == userId).OrderBy(booking => booking.Id).ToArrayAsync();
            Assert.Equal(3, rows.Length);
            Assert.Null(rows[0].ParentBookingId);
            Assert.Equal(rows[0].Id, rows[1].ParentBookingId);
            Assert.Null(rows[2].ParentBookingId);
            Assert.NotNull(rows[2].CancelledUtc);
        }
        finally
        {
            await isolated.DisposeAsync();
        }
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

    private BookingDbContext CreateRetryDbContext(IInterceptor interceptor)
    {
        var options = new DbContextOptionsBuilder<BookingDbContext>();
        ConfigureRetryOptions(options).AddInterceptors(interceptor);
        return new BookingDbContext(options.Options);
    }

    private DbContextOptionsBuilder ConfigureRetryOptions(DbContextOptionsBuilder options) =>
        options.UseSqlServer(database.ConnectionString, sql => sql.EnableRetryOnFailure(
            maxRetryCount: 10, maxRetryDelay: TimeSpan.FromMilliseconds(1), errorNumbersToAdd: null));

    private sealed class FailAfterSave(int saveNumber) : SaveChangesInterceptor
    {
        public bool Failed { get; private set; }
        private int _saveCount;

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (!Failed && ++_saveCount == saveNumber)
            {
                Failed = true;
                throw new TimeoutException("Simulated transient failure after saving.");
            }

            return base.SavedChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class FailAfterCommit : DbTransactionInterceptor
    {
        public bool Failed { get; private set; }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (!Failed)
            {
                Failed = true;
                throw new TimeoutException("Simulated lost commit acknowledgement.");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FailCancellationCommit(bool afterCommit) : DbTransactionInterceptor
    {
        public bool Failed { get; private set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            if (!afterCommit && !Failed)
            {
                Failed = true;
                throw new TimeoutException("Simulated failure before commit.");
            }

            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (afterCommit && !Failed)
            {
                Failed = true;
                throw new TimeoutException("Simulated lost commit acknowledgement.");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FailConnectionOpening(int failures) : DbConnectionInterceptor
    {
        public int Failures { get; private set; }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            if (Failures < failures)
            {
                Failures++;
                throw new TimeoutException("Simulated database resuming.");
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "PickleballBooking.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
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
