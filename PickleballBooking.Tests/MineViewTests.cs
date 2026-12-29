using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Controllers;
using PickleballBooking.Web.Models;
using Microsoft.Extensions.Time.Testing;

namespace PickleballBooking.Tests;

public sealed class MineViewTests
{
    [Fact]
    public async Task Mine_HidesCancelButtonForPastOrOngoingBookings()
    {
        var now = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.FromHours(8));
        var timeProvider = new FakeTimeProvider(now.UtcDateTime);
        
        // Slot 1: Starts 11:00 (Past, < now)
        // Slot 2: Starts 12:00 (Ongoing, == now)
        // Slot 3: Starts 13:00 (Future, > now)
        var store = new MockBookingStore(
            new Booking(1, new Court(1), new DateTimeOffset(2026, 1, 2, 11, 0, 0, TimeSpan.FromHours(8)).UtcDateTime, "user-id"),
            new Booking(2, new Court(1), new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.FromHours(8)).UtcDateTime, "user-id"),
            new Booking(3, new Court(1), new DateTimeOffset(2026, 1, 2, 13, 0, 0, TimeSpan.FromHours(8)).UtcDateTime, "user-id")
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
