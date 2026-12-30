using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Web.Features.Bookings;

public sealed class BookingService(
    AvailabilityService availabilityService,
    IBookingStore bookingStore,
    TimeProvider timeProvider)
{
    public const int CancellationNoticeHours = 25;

    public bool CanCancel(DateTimeOffset startUtc)
    {
        return startUtc >= timeProvider.GetUtcNow().AddHours(CancellationNoticeHours);
    }

    public async Task<BookingResult> BookAsync(
        string userId,
        int courtNumber,
        DateOnly date,
        int startHour,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyCollection<AvailableSlot> availableSlots;
        try
        {
            availableSlots = await availabilityService.GetFreeSlotsAsync(date, cancellationToken);
        }
        catch (ArgumentOutOfRangeException)
        {
            return BookingResult.DateOutsideBookingWindow;
        }

        var selectedSlot = availableSlots.FirstOrDefault(slot =>
            slot.CourtNumber == courtNumber && slot.StartLocal.Hour == startHour);

        if (selectedSlot is null)
        {
            return BookingResult.SlotUnavailable;
        }

        var writeResult = await bookingStore.CreateAsync(
            userId,
            selectedSlot.CourtNumber,
            selectedSlot.StartLocal.ToUniversalTime(),
            timeProvider.GetUtcNow(),
            cancellationToken);

        return writeResult switch
        {
            BookingWriteResult.Created => BookingResult.Booked,
            BookingWriteResult.UpcomingLimitReached => BookingResult.UpcomingLimitReached,
            BookingWriteResult.SlotTaken => BookingResult.SlotTaken,
            BookingWriteResult.CourtNotFound => BookingResult.SlotUnavailable,
            BookingWriteResult.LockUnavailable => BookingResult.TryAgain,
            _ => throw new ArgumentOutOfRangeException(nameof(writeResult))
        };
    }

    public Task<IReadOnlyCollection<Booking>> GetMyBookingsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        return bookingStore.GetForUserAsync(userId, cancellationToken);
    }

    public async Task<BookingCancellationResult> CancelAsync(
        string userId,
        long bookingId,
        CancellationToken cancellationToken = default)
    {
        var writeResult = await bookingStore.CancelAsync(
            userId,
            bookingId,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return writeResult switch
        {
            BookingCancellationWriteResult.Cancelled => BookingCancellationResult.Cancelled,
            BookingCancellationWriteResult.TooLate => BookingCancellationResult.TooLate,
            BookingCancellationWriteResult.NotFound => BookingCancellationResult.NotFound,
            _ => throw new ArgumentOutOfRangeException(nameof(writeResult))
        };
    }
}

public enum BookingResult
{
    Booked,
    DateOutsideBookingWindow,
    SlotUnavailable,
    UpcomingLimitReached,
    SlotTaken,
    TryAgain
}

public enum BookingCancellationResult
{
    Cancelled,
    TooLate,
    NotFound
}
