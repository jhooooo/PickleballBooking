using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Web.Features.Bookings;

public sealed class BookingService(
    AvailabilityService availabilityService,
    IBookingStore bookingStore,
    TimeProvider timeProvider,
    BookingRules? rules = null)
{
    public const int CancellationNoticeHours = 25;

    public BookingRules Rules { get; } = rules ?? new BookingRules();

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
        return await BookAsync(userId, [courtNumber], date, startHour, cancellationToken);
    }

    public async Task<BookingResult> BookAsync(
        string userId,
        IReadOnlyCollection<int> courtNumbers,
        DateOnly date,
        int startHour,
        CancellationToken cancellationToken = default,
        int durationHours = 1)
    {
        if (durationHours < 1 || durationHours > Rules.MaxHours)
        {
            return BookingResult.InvalidDuration;
        }

        if (courtNumbers.Count < 1 || courtNumbers.Count > Rules.MaxCourts
            || courtNumbers.Distinct().Count() != courtNumbers.Count
            || courtNumbers.Any(court => court is < 1 or > AvailabilityService.CourtCount))
        {
            return BookingResult.InvalidCourts;
        }

        IReadOnlyCollection<AvailableSlot> availableSlots;
        try
        {
            availableSlots = await availabilityService.GetFreeSlotsAsync(date, cancellationToken);
        }
        catch (ArgumentOutOfRangeException)
        {
            return BookingResult.DateOutsideBookingWindow;
        }

        var selectedSlots = availableSlots.Where(slot =>
            courtNumbers.Contains(slot.CourtNumber)
            && slot.StartLocal.Hour >= startHour
            && slot.StartLocal.Hour < startHour + durationHours).ToArray();

        if (selectedSlots.Length != courtNumbers.Count * durationHours)
        {
            return BookingResult.SlotUnavailable;
        }

        var writeResult = await bookingStore.CreateAsync(
            userId,
            courtNumbers,
            selectedSlots.Min(slot => slot.StartLocal).ToUniversalTime(),
            durationHours,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return writeResult switch
        {
            BookingWriteResult.Created => BookingResult.Booked,
            BookingWriteResult.UpcomingLimitReached => BookingResult.UpcomingLimitReached,
            BookingWriteResult.SlotTaken => BookingResult.SlotTaken,
            BookingWriteResult.CourtNotFound => BookingResult.SlotUnavailable,
            BookingWriteResult.LockUnavailable => BookingResult.TryAgain,
            BookingWriteResult.AlreadyBookedAtTime => BookingResult.AlreadyBookedAtTime,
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
    TryAgain,
    InvalidCourts,
    AlreadyBookedAtTime,
    InvalidDuration
}

public enum BookingCancellationResult
{
    Cancelled,
    TooLate,
    NotFound
}
