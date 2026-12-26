using Microsoft.EntityFrameworkCore;
using PickleballBooking.Web.Data;
using PickleballBooking.Web.Domain;

namespace PickleballBooking.Web.Features.Availability;

public sealed class EFBookingAvailabilityReader(BookingDbContext dbContext) : IBookingAvailabilityReader
{
    public async Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken cancellationToken)
    {
        return await dbContext.Bookings
            .AsNoTracking()
            .Include(x => x.Court)
            .Where(x => x.CancelledUtc == null && x.StartUtc >= startUtc && x.StartUtc < endUtc)
            .ToListAsync(cancellationToken);
    }
}
