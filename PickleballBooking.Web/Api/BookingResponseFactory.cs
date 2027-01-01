using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;

namespace PickleballBooking.Web.Api;

public static class BookingResponseFactory
{
    private static readonly TimeSpan SingaporeOffset = TimeSpan.FromHours(8);

    public static IReadOnlyCollection<BookingResponse> CreateGroups(
        IEnumerable<Booking> bookings,
        BookingService bookingService)
    {
        return bookings.GroupBy(booking => booking.ParentBookingId ?? booking.Id)
            .Select(group =>
            {
                var startUtc = group.Min(booking => booking.StartUtc);
                var courts = group.Select(booking => booking.Court.Number).Distinct().Order().ToArray();
                return new BookingResponse(
                    group.Key,
                    courts[0],
                    startUtc.ToOffset(SingaporeOffset),
                    group.Sum(booking => AvailabilityService.GetPrice(booking.StartUtc.ToOffset(SingaporeOffset))),
                    bookingService.CanCancel(startUtc),
                    courts,
                    group.Select(booking => booking.StartUtc).Distinct().Count());
            })
            .ToArray();
    }
}
