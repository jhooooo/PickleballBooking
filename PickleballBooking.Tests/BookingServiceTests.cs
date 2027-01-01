using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Data;
using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;

namespace PickleballBooking.Tests;

public sealed class BookingServiceTests
{
    private static readonly DateTimeOffset NowUtc = new(2026, 12, 26, 2, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task BookAsync_CreatesTheSelectedAvailableSlotForTheCurrentUser()
    {
        var store = new InMemoryBookingStore();
        var service = CreateService(store);

        var result = await service.BookAsync("user-a", 2, new DateOnly(2026, 12, 27), 10);

        Assert.Equal(BookingResult.Booked, result);
        var booking = Assert.Single(store.CreatedBookings);
        Assert.Equal("user-a", booking.UserId);
        Assert.Equal(2, booking.CourtId);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 2, 0, 0, TimeSpan.Zero), booking.StartUtc);
    }

    [Fact]
    public async Task BookAsync_RejectsDateOutsideBookingWindowWithoutWriting()
    {
        var store = new InMemoryBookingStore();
        var service = CreateService(store);

        var result = await service.BookAsync("user-a", 1, new DateOnly(2027, 1, 10), 10);

        Assert.Equal(BookingResult.DateOutsideBookingWindow, result);
        Assert.Empty(store.CreatedBookings);
    }

    [Fact]
    public async Task BookAsync_RejectsAStartedOrOccupiedSlot()
    {
        var occupied = new Booking
        {
            CourtId = 2,
            StartUtc = new DateTimeOffset(2026, 12, 27, 2, 0, 0, TimeSpan.Zero)
        };
        var store = new InMemoryBookingStore();
        var service = CreateService(store, [occupied]);

        var result = await service.BookAsync("user-a", 2, new DateOnly(2026, 12, 27), 10);

        Assert.Equal(BookingResult.SlotUnavailable, result);
        Assert.Empty(store.CreatedBookings);
    }

    [Fact]
    public async Task BookAsync_EnforcesTwoUpcomingBookingsPerUser()
    {
        var store = new InMemoryBookingStore();
        var service = CreateService(store);
        var date = new DateOnly(2026, 12, 27);

        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", 1, date, 7));
        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", 1, date, 8));
        Assert.Equal(BookingResult.UpcomingLimitReached, await service.BookAsync("user-a", 1, date, 9));
        Assert.Equal(2, store.CreatedBookings.Count);
    }

    [Fact]
    public async Task BookAsync_TwoCourtsShareOneSlotAndCancelTogether()
    {
        var store = new InMemoryBookingStore();
        var service = CreateService(store);
        var date = new DateOnly(2026, 12, 28);

        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", [1, 2], date, 10));
        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", [1, 2], date, 11));
        Assert.Equal(BookingResult.UpcomingLimitReached, await service.BookAsync("user-a", 1, date, 12));
        var group = store.CreatedBookings.Where(booking => booking.StartUtc.Hour == 2).OrderBy(booking => booking.Id).ToArray();
        Assert.Equal(2, group.Length);
        Assert.Equal(group[0].Id, group[1].ParentBookingId);

        Assert.Equal(BookingCancellationResult.Cancelled, await service.CancelAsync("user-a", group[0].Id));
        Assert.All(group, booking => Assert.NotNull(booking.CancelledUtc));
        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", 1, date, 12));
    }

    [Fact]
    public async Task BookAsync_RejectsAnotherCourtAtAnAlreadyBookedTime()
    {
        var store = new InMemoryBookingStore();
        var service = CreateService(store);
        var date = new DateOnly(2026, 12, 27);

        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", 1, date, 10));
        Assert.Equal(BookingResult.AlreadyBookedAtTime, await service.BookAsync("user-a", 2, date, 10));
        Assert.Single(store.CreatedBookings);
    }

    [Fact]
    public async Task BookAsync_ThreeHoursOnTwoCourtsIsOneBookingPricedPerCourtHour()
    {
        var store = new InMemoryBookingStore();
        var service = CreateService(store);
        var friday = new DateOnly(2027, 1, 8);

        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", [1, 2], friday, 15, default, 3));

        var booking = Assert.Single(BookingResponseFactory.CreateGroups(store.CreatedBookings, service));
        Assert.Equal(3, booking.DurationHours);
        Assert.Equal([1, 2], booking.CourtNumbers);
        Assert.Equal(15, booking.StartLocal.Hour);
        Assert.Equal(340m, booking.PriceSgd);
        Assert.Equal(6, store.CreatedBookings.Count);
        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", 1, friday, 18));
        Assert.Equal(BookingResult.UpcomingLimitReached, await service.BookAsync("user-a", 1, friday, 19));

        Assert.Equal(BookingCancellationResult.Cancelled, await service.CancelAsync("user-a", booking.Id));
        Assert.Equal(1, store.CreatedBookings.Count(row => row.CancelledUtc is null));
    }

    [Fact]
    public async Task BookAsync_RejectsHoursThatOverlapTheUsersOwnBooking()
    {
        var store = new InMemoryBookingStore();
        var service = CreateService(store);
        var date = new DateOnly(2026, 12, 27);
        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", 1, date, 12));

        var result = await service.BookAsync("user-a", [2], date, 10, default, 3);

        Assert.Equal(BookingResult.AlreadyBookedAtTime, result);
        Assert.Single(store.CreatedBookings);
    }

    [Theory]
    [InlineData(10, 0, BookingResult.InvalidDuration)]
    [InlineData(10, 4, BookingResult.InvalidDuration)]
    [InlineData(21, 3, BookingResult.SlotUnavailable)]
    public async Task BookAsync_RejectsBadDurationsAndHoursPastClosing(int startHour, int hours, BookingResult expected)
    {
        var store = new InMemoryBookingStore();
        var service = CreateService(store);

        var result = await service.BookAsync("user-a", [1], new DateOnly(2026, 12, 27), startHour, default, hours);

        Assert.Equal(expected, result);
        Assert.Empty(store.CreatedBookings);
    }

    [Fact]
    public async Task BookAsync_UsesTheConfiguredCourtAndHourLimits()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BookingRules:MaxCourts"] = "3",
                ["BookingRules:MaxHours"] = "1"
            })
            .Build();
        var rules = BookingRules.Read(configuration);
        var store = new InMemoryBookingStore();
        var service = new BookingService(
            new AvailabilityService(store, new FixedTimeProvider(NowUtc)), store, new FixedTimeProvider(NowUtc), rules);
        var date = new DateOnly(2026, 12, 27);

        Assert.Equal(BookingResult.InvalidDuration, await service.BookAsync("user-a", [1], date, 10, default, 2));
        Assert.Equal(BookingResult.Booked, await service.BookAsync("user-a", [1, 2, 3], date, 10));
    }

    [Theory]
    [InlineData("BookingRules:MaxCourts", "0")]
    [InlineData("BookingRules:MaxCourts", "4")]
    [InlineData("BookingRules:MaxHours", "17")]
    public void BookingRules_RejectsValuesOutsideTheVenueLimits(string key, string value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = value })
            .Build();

        Assert.Throws<InvalidOperationException>(() => BookingRules.Read(configuration));
    }

    [Fact]
    public async Task CancelAsync_UsesTheFirstHourForThe25HourCutoff()
    {
        var store = new InMemoryBookingStore();
        var date = new DateOnly(2026, 12, 28);
        Assert.Equal(BookingResult.Booked,
            await CreateService(store).BookAsync("user-a", [1], date, 10, default, 3));
        var later = CreateService(store, nowUtc: new DateTimeOffset(2026, 12, 27, 1, 1, 0, TimeSpan.Zero));

        var result = await later.CancelAsync("user-a", store.CreatedBookings.Min(booking => booking.Id));

        Assert.Equal(BookingCancellationResult.TooLate, result);
        Assert.All(store.CreatedBookings, booking => Assert.Null(booking.CancelledUtc));
    }

    [Fact]
    public async Task BookAsync_RejectsInvalidOrPartlyUnavailableSelectionsWithoutWriting()
    {
        var occupied = new Booking { CourtId = 2, StartUtc = new DateTimeOffset(2026, 12, 27, 2, 0, 0, TimeSpan.Zero) };
        var store = new InMemoryBookingStore();
        var service = CreateService(store, [occupied]);
        var date = new DateOnly(2026, 12, 27);

        Assert.Equal(BookingResult.InvalidCourts, await service.BookAsync("user-a", [1, 1], date, 10));
        Assert.Equal(BookingResult.InvalidCourts, await service.BookAsync("user-a", [1, 2, 3], date, 10));
        Assert.Equal(BookingResult.SlotUnavailable, await service.BookAsync("user-a", [1, 2], date, 10));
        Assert.Empty(store.CreatedBookings);
    }

    [Fact]
    public async Task ConcurrentAttemptsForTheSameCourtAndTime_OnlyOneSucceeds()
    {
        var store = new InMemoryBookingStore();
        var service = CreateService(store, []);
        var date = new DateOnly(2026, 12, 27);

        var results = await Task.WhenAll(
            service.BookAsync("user-a", 1, date, 10),
            service.BookAsync("user-b", 1, date, 10));

        Assert.Single(results, result => result == BookingResult.Booked);
        Assert.Single(results, result => result == BookingResult.SlotTaken);
        Assert.Single(store.CreatedBookings);
    }

    [Fact]
    public async Task GetMyBookingsAsync_ReturnsOnlyBookingsForRequestedUser()
    {
        var store = new InMemoryBookingStore();
        store.Seed("user-a", 1, new DateTimeOffset(2026, 12, 27, 2, 0, 0, TimeSpan.Zero));
        store.Seed("user-b", 2, new DateTimeOffset(2026, 12, 27, 3, 0, 0, TimeSpan.Zero));
        var service = CreateService(store);

        var bookings = await service.GetMyBookingsAsync("user-a");

        var booking = Assert.Single(bookings);
        Assert.Equal("user-a", booking.UserId);
    }

    [Fact]
    public async Task CancelAsync_AllowsExactly25HoursBeforeStartAndReleasesTheSlot()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 26, 2, 0, 0, TimeSpan.Zero);
        var startUtc = new DateTimeOffset(2026, 12, 27, 3, 0, 0, TimeSpan.Zero);
        var store = new InMemoryBookingStore();
        var bookingId = store.Seed("user-a", 1, startUtc);
        var service = CreateService(store, nowUtc: nowUtc);

        var result = await service.CancelAsync("user-a", bookingId);

        Assert.Equal(BookingCancellationResult.Cancelled, result);
        Assert.Empty(await service.GetMyBookingsAsync("user-a"));

        var availability = new AvailabilityService(store, new FixedTimeProvider(nowUtc));
        var slots = await availability.GetFreeSlotsAsync(new DateOnly(2026, 12, 27));
        Assert.Contains(slots, slot => slot.CourtNumber == 1 && slot.StartLocal.Hour == 11);
    }

    [Fact]
    public async Task CancelAsync_RejectsCancellationAt24Hours59Minutes()
    {
        var nowUtc = new DateTimeOffset(2026, 12, 26, 2, 1, 0, TimeSpan.Zero);
        var startUtc = new DateTimeOffset(2026, 12, 27, 3, 0, 0, TimeSpan.Zero);
        var store = new InMemoryBookingStore();
        var bookingId = store.Seed("user-a", 1, startUtc);
        var service = CreateService(store, nowUtc: nowUtc);

        var result = await service.CancelAsync("user-a", bookingId);

        Assert.Equal(BookingCancellationResult.TooLate, result);
        Assert.Single(await service.GetMyBookingsAsync("user-a"));
        Assert.Null(Assert.Single(store.CreatedBookings).CancelledUtc);
    }

    [Fact]
    public async Task CancelAsync_DoesNotAllowAnotherUserToCancelTheBooking()
    {
        var startUtc = new DateTimeOffset(2026, 12, 27, 3, 0, 0, TimeSpan.Zero);
        var store = new InMemoryBookingStore();
        var bookingId = store.Seed("user-a", 1, startUtc);
        var service = CreateService(store, nowUtc: new DateTimeOffset(2026, 12, 26, 2, 0, 0, TimeSpan.Zero));

        var result = await service.CancelAsync("user-b", bookingId);

        Assert.Equal(BookingCancellationResult.NotFound, result);
        Assert.Single(await service.GetMyBookingsAsync("user-a"));
        Assert.Empty(await service.GetMyBookingsAsync("user-b"));
    }

    [Fact]
    public void BookingModel_HasUniqueFilteredCourtAndStartIndex()
    {
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseSqlServer("Server=(local);Database=ModelOnly;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var dbContext = new BookingDbContext(options);
        var bookingEntity = dbContext.Model.FindEntityType(typeof(Booking));
        Assert.NotNull(bookingEntity);

        var index = Assert.Single(bookingEntity.GetIndexes(), candidate =>
            candidate.Properties.Select(property => property.Name).SequenceEqual([nameof(Booking.CourtId), nameof(Booking.StartUtc)]));

        Assert.True(index.IsUnique);
        Assert.Equal("[CancelledUtc] IS NULL", index.GetFilter());
    }

    private static BookingService CreateService(
        IBookingStore store,
        IReadOnlyCollection<Booking>? occupied = null,
        DateTimeOffset? nowUtc = null)
    {
        var currentTime = nowUtc ?? NowUtc;
        var availabilityService = new AvailabilityService(
            occupied is null ? (IBookingAvailabilityReader)store : new StubAvailabilityReader(occupied),
            new FixedTimeProvider(currentTime));
        return new BookingService(availabilityService, store, new FixedTimeProvider(currentTime));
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

    private sealed class InMemoryBookingStore : IBookingStore, IBookingAvailabilityReader
    {
        private readonly object _sync = new();
        private readonly List<Booking> _bookings = [];
        private long _nextId = 1;

        public IReadOnlyCollection<Booking> CreatedBookings
        {
            get
            {
                lock (_sync)
                {
                    return _bookings.ToList();
                }
            }
        }

        public Task<BookingWriteResult> CreateAsync(
            string userId,
            IReadOnlyCollection<int> courtNumbers,
            DateTimeOffset startUtc,
            int durationHours,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                var startTimes = Enumerable.Range(0, durationHours)
                    .Select(hour => startUtc.ToUniversalTime().AddHours(hour))
                    .ToArray();
                if (_bookings.Any(booking => booking.UserId == userId
                    && booking.CancelledUtc is null && startTimes.Contains(booking.StartUtc)))
                {
                    return Task.FromResult(BookingWriteResult.AlreadyBookedAtTime);
                }

                var upcomingCount = _bookings.Count(booking =>
                    booking.UserId == userId && booking.ParentBookingId is null
                    && booking.CancelledUtc is null && booking.StartUtc > nowUtc);
                if (upcomingCount >= 2)
                {
                    return Task.FromResult(BookingWriteResult.UpcomingLimitReached);
                }

                if (_bookings.Any(booking =>
                    courtNumbers.Contains(booking.CourtId)
                    && startTimes.Contains(booking.StartUtc.ToUniversalTime())
                    && booking.CancelledUtc is null))
                {
                    return Task.FromResult(BookingWriteResult.SlotTaken);
                }

                long? parentId = null;
                foreach (var startTime in startTimes)
                {
                    foreach (var courtNumber in courtNumbers)
                    {
                        var booking = new Booking
                        {
                            Id = _nextId++,
                            ParentBookingId = parentId,
                            CourtId = courtNumber,
                            UserId = userId,
                            StartUtc = startTime,
                            Court = new Court { Id = courtNumber, Number = courtNumber, Name = $"Court {courtNumber}" }
                        };
                        _bookings.Add(booking);
                        parentId ??= booking.Id;
                    }
                }
                return Task.FromResult(BookingWriteResult.Created);
            }
        }

        public Task<IReadOnlyCollection<Booking>> GetForUserAsync(
            string userId,
            CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                IReadOnlyCollection<Booking> result = _bookings
                    .Where(booking => booking.UserId == userId && booking.CancelledUtc is null)
                    .ToList();
                return Task.FromResult(result);
            }
        }

        public Task<BookingCancellationWriteResult> CancelAsync(
            string userId,
            long bookingId,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                var booking = _bookings.SingleOrDefault(candidate =>
                    candidate.Id == bookingId
                    && candidate.UserId == userId
                    && candidate.ParentBookingId is null
                    && candidate.CancelledUtc is null);

                if (booking is null)
                {
                    return Task.FromResult(BookingCancellationWriteResult.NotFound);
                }

                if (booking.StartUtc < nowUtc.AddHours(25))
                {
                    return Task.FromResult(BookingCancellationWriteResult.TooLate);
                }

                foreach (var courtBooking in _bookings.Where(candidate =>
                    candidate.Id == bookingId || candidate.ParentBookingId == bookingId))
                {
                    courtBooking.CancelledUtc = nowUtc;
                }
                return Task.FromResult(BookingCancellationWriteResult.Cancelled);
            }
        }

        public Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                IReadOnlyCollection<Booking> result = _bookings
                    .Where(booking => booking.CancelledUtc is null
                        && booking.StartUtc >= startUtc
                        && booking.StartUtc < endUtc)
                    .ToList();
                return Task.FromResult(result);
            }
        }

        public long Seed(string userId, int courtNumber, DateTimeOffset startUtc)
        {
            lock (_sync)
            {
                var id = _nextId++;
                _bookings.Add(new Booking
                {
                    Id = id,
                    CourtId = courtNumber,
                    UserId = userId,
                    StartUtc = startUtc,
                    Court = new Court { Id = courtNumber, Number = courtNumber, Name = $"Court {courtNumber}" }
                });
                return id;
            }
        }
    }
}
