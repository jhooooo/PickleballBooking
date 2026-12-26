namespace PickleballBooking.Web.Features.Availability;

public sealed class AvailabilityService
{
    public const int CourtCount = 3;

    private static readonly TimeSpan SingaporeOffset = TimeSpan.FromHours(8);
    private readonly IBookingAvailabilityReader _bookingReader;
    private readonly TimeProvider _timeProvider;

    public AvailabilityService(IBookingAvailabilityReader bookingReader, TimeProvider timeProvider)
    {
        _bookingReader = bookingReader;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyCollection<AvailableSlot>> GetFreeSlotsAsync(
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var todayLocal = DateOnly.FromDateTime(ToSingaporeLocal(nowUtc).DateTime);

        if (date < todayLocal || date > todayLocal.AddDays(14))
        {
            throw new ArgumentOutOfRangeException(nameof(date), "Date must be from today through 14 days ahead.");
        }

        var firstUtc = ToUtc(date, 7);
        var endUtc = ToUtc(date, 23);
        var occupied = await _bookingReader.GetActiveBookingsAsync(firstUtc, endUtc, cancellationToken);
        var occupiedKeys = occupied
            .Select(x => (x.CourtId, x.StartUtc.ToUniversalTime()))
            .ToHashSet();

        var result = new List<AvailableSlot>();

        for (var hour = 7; hour < 23; hour++)
        {
            var startUtc = ToUtc(date, hour);

            if (startUtc <= nowUtc)
            {
                continue;
            }

            for (var courtNumber = 1; courtNumber <= CourtCount; courtNumber++)
            {
                var courtId = courtNumber;

                if (occupiedKeys.Contains((courtId, startUtc)))
                {
                    continue;
                }

                var startLocal = new DateTimeOffset(
                    date.Year,
                    date.Month,
                    date.Day,
                    hour,
                    0,
                    0,
                    SingaporeOffset);

                result.Add(new AvailableSlot(courtNumber, startLocal, GetPrice(startLocal)));
            }
        }

        return result;
    }

    public static decimal GetPrice(DateTimeOffset startLocal)
    {
        var isPeak = startLocal.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
            || startLocal.DayOfWeek == DayOfWeek.Friday && startLocal.Hour >= 16;

        return isPeak ? 60m : 50m;
    }

    private static DateTimeOffset ToSingaporeLocal(DateTimeOffset utc)
    {
        return utc.ToOffset(SingaporeOffset);
    }

    private static DateTimeOffset ToUtc(DateOnly date, int hour)
    {
        return new DateTimeOffset(
            date.Year,
            date.Month,
            date.Day,
            hour,
            0,
            0,
            SingaporeOffset).ToUniversalTime();
    }
}
