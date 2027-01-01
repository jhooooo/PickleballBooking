using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;

namespace PickleballBooking.Web.Api;

public static class BookingResponseFactory
{
    private static readonly TimeSpan SingaporeOffset = TimeSpan.FromHours(8);

    public static BookingResponse Create(Booking booking, BookingService bookingService)
    {
        var startLocal = booking.StartUtc.ToOffset(SingaporeOffset);
        return new BookingResponse(
            booking.Id,
            booking.Court.Number,
            startLocal,
            AvailabilityService.GetPrice(startLocal),
            bookingService.CanCancel(booking.StartUtc));
    }
}
