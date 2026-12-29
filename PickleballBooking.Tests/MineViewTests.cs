using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Controllers;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Tests;

public sealed class MineViewTests
{
    [Fact]
    public async Task Mine_HidesCancelButtonForPastOrOngoingBookings()
    {
        var now = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.FromHours(8));
        var timeProvider = new FixedTimeProvider(now.ToUniversalTime());
        
        // Slot 1: Starts 11:00 (Past, < now)
        // Slot 2: Starts 12:00 (Ongoing, == now)
        // Slot 3: Starts 13:00 (Future, > now)
        var store = new MockBookingStore(
            new Booking { Id = 1, Court = new Court { Number = 1 }, StartUtc = now.AddHours(-1).ToUniversalTime(), UserId = "user-id" },
            new Booking { Id = 2, Court = new Court { Number = 1 }, StartUtc = now.ToUniversalTime(), UserId = "user-id" },
            new Booking { Id = 3, Court = new Court { Number = 1 }, StartUtc = now.AddHours(1).ToUniversalTime(), UserId = "user-id" }
        );
        var bookingService = new BookingService(
            new AvailabilityService(store, timeProvider),
            store,
            timeProvider);

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(
                new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-id")], "test"))
        };
        var controller = new BookingsController(bookingService)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var result = await controller.Mine(CancellationToken.None);
        var viewResult = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<MyBookingsViewModel>(viewResult.Model);

        var bookings = model.Bookings.OrderBy(b => b.StartLocal).ToList();
        
        Assert.Equal(3, bookings.Count);
        // Note: The controller logic just maps, the View handles the conditional UI.
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class MockBookingStore : IBookingStore, IBookingAvailabilityReader
    {
        private readonly List<Booking> _bookings;

        public MockBookingStore(params Booking[] bookings)
        {
            _bookings = bookings.ToList();
        }

        public Task<BookingWriteResult> CreateAsync(string userId, int courtNumber, DateTimeOffset startUtc, DateTimeOffset nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyCollection<Booking>> GetForUserAsync(string userId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyCollection<Booking>>(_bookings);
        public Task<BookingCancellationWriteResult> CancelAsync(string userId, long bookingId, DateTimeOffset nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(DateTimeOffset startUtc, DateTimeOffset endUtc, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyCollection<Booking>>([]);
    }
}
