using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Controllers;

namespace PickleballBooking.Tests;

public sealed class BookingsControllerTests
{
    [Fact]
    public async Task Cancel_SetsCorrectSuccessMessage()
    {
        var store = new CancelledBookingStore();
        var timeProvider = TimeProvider.System;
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
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new TestTempDataProvider())
        };

        await controller.Cancel(1, CancellationToken.None);

        Assert.Equal("Your booking was cancelled. The court is open again.", controller.TempData["BookingMessage"]);
        Assert.Equal("user-id", store.CancelledUserId);
        Assert.Equal(1, store.CancelledBookingId);
    }

    private sealed class CancelledBookingStore : IBookingStore, IBookingAvailabilityReader
    {
        public string? CancelledUserId { get; private set; }

        public long CancelledBookingId { get; private set; }

        public Task<BookingWriteResult> CreateAsync(
            string userId,
            int courtNumber,
            DateTimeOffset startUtc,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyCollection<Booking>> GetForUserAsync(
            string userId,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyCollection<Booking>>([]);
        }

        public Task<BookingCancellationWriteResult> CancelAsync(
            string userId,
            long bookingId,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            CancelledUserId = userId;
            CancelledBookingId = bookingId;
            return Task.FromResult(BookingCancellationWriteResult.Cancelled);
        }

        public Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyCollection<Booking>>([]);
        }
    }

    private sealed class TestTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
