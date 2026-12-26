using PickleballBooking.Web.Domain;

namespace PickleballBooking.Web.Features.Availability;

public interface IBookingAvailabilityReader
{
    Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken cancellationToken);
}
