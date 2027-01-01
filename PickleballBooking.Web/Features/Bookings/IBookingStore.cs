using PickleballBooking.Web.Domain;

namespace PickleballBooking.Web.Features.Bookings;

public interface IBookingStore
{
    Task<BookingWriteResult> CreateAsync(
        string userId,
        IReadOnlyCollection<int> courtNumbers,
        DateTimeOffset startUtc,
        int durationHours,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    Task<IReadOnlyCollection<Booking>> GetForUserAsync(
        string userId,
        CancellationToken cancellationToken);

    Task<BookingCancellationWriteResult> CancelAsync(
        string userId,
        long bookingId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
}

public enum BookingWriteResult
{
    Created,
    UpcomingLimitReached,
    SlotTaken,
    CourtNotFound,
    LockUnavailable,
    AlreadyBookedAtTime
}

public enum BookingCancellationWriteResult
{
    Cancelled,
    TooLate,
    NotFound
}
