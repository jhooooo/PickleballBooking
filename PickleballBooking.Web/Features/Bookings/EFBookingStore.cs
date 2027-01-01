using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PickleballBooking.Web.Data;
using PickleballBooking.Web.Domain;

namespace PickleballBooking.Web.Features.Bookings;

public sealed class EFBookingStore(BookingDbContext dbContext) : IBookingStore
{
    public async Task<BookingWriteResult> CreateAsync(
        string userId,
        IReadOnlyCollection<int> courtNumbers,
        DateTimeOffset startUtc,
        int durationHours,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var startTimes = Enumerable.Range(0, durationHours)
            .Select(hour => startUtc.ToUniversalTime().AddHours(hour))
            .ToArray();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            await AcquireUserLockAsync(userId, cancellationToken);

            var alreadyBookedAtTime = await dbContext.Bookings.AnyAsync(
                booking => booking.UserId == userId
                    && booking.CancelledUtc == null
                    && startTimes.Contains(booking.StartUtc),
                cancellationToken);
            var upcomingCount = await dbContext.Bookings.CountAsync(
                booking => booking.UserId == userId
                    && booking.CancelledUtc == null
                    && booking.ParentBookingId == null
                    && booking.StartUtc > nowUtc,
                cancellationToken);

            if (alreadyBookedAtTime)
            {
                await transaction.RollbackAsync(cancellationToken);
                return BookingWriteResult.AlreadyBookedAtTime;
            }

            if (upcomingCount >= 2)
            {
                await transaction.RollbackAsync(cancellationToken);
                return BookingWriteResult.UpcomingLimitReached;
            }

            var courtIds = await dbContext.Courts
                .Where(court => courtNumbers.Contains(court.Number))
                .OrderBy(court => court.Number)
                .Select(court => court.Id)
                .ToListAsync(cancellationToken);

            if (courtIds.Count != courtNumbers.Count)
            {
                await transaction.RollbackAsync(cancellationToken);
                return BookingWriteResult.CourtNotFound;
            }

            try
            {
                long? parentId = null;
                // Earliest hour first: the parent row's start drives the cancellation cutoff.
                foreach (var startTime in startTimes)
                {
                    foreach (var courtId in courtIds)
                    {
                        var booking = new Booking
                        {
                            ParentBookingId = parentId,
                            CourtId = courtId,
                            UserId = userId,
                            StartUtc = startTime
                        };
                        dbContext.Bookings.Add(booking);
                        await dbContext.SaveChangesAsync(cancellationToken);
                        parentId ??= booking.Id;
                    }
                }
            }
            catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                return BookingWriteResult.SlotTaken;
            }

            await transaction.CommitAsync(cancellationToken);
            return BookingWriteResult.Created;
        }
        catch (SqlException exception) when (exception.Number == 51000)
        {
            await transaction.RollbackAsync(cancellationToken);
            return BookingWriteResult.LockUnavailable;
        }
    }

    public async Task<IReadOnlyCollection<Booking>> GetForUserAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        return await dbContext.Bookings
            .AsNoTracking()
            .Include(booking => booking.Court)
            .Where(booking => booking.UserId == userId && booking.CancelledUtc == null)
            .OrderBy(booking => booking.StartUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task<BookingCancellationWriteResult> CancelAsync(
        string userId,
        long bookingId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await AcquireUserLockAsync(userId, cancellationToken);
        var bookingStartUtc = await dbContext.Bookings
            .Where(booking => booking.Id == bookingId
                && booking.UserId == userId
                && booking.ParentBookingId == null
                && booking.CancelledUtc == null)
            .Select(booking => (DateTimeOffset?)booking.StartUtc)
            .SingleOrDefaultAsync(cancellationToken);

        if (bookingStartUtc is null)
        {
            return BookingCancellationWriteResult.NotFound;
        }

        var cancellationCutoffUtc = nowUtc.AddHours(BookingService.CancellationNoticeHours);
        if (bookingStartUtc.Value < cancellationCutoffUtc)
        {
            return BookingCancellationWriteResult.TooLate;
        }

        var updatedRows = await dbContext.Bookings
            .Where(booking => (booking.Id == bookingId || booking.ParentBookingId == bookingId)
                && booking.UserId == userId
                && booking.CancelledUtc == null
                && booking.StartUtc >= cancellationCutoffUtc)
            .ExecuteUpdateAsync(
                updates => updates.SetProperty(booking => booking.CancelledUtc, nowUtc),
                cancellationToken);

        if (updatedRows == 0)
        {
            return BookingCancellationWriteResult.NotFound;
        }

        await transaction.CommitAsync(cancellationToken);
        return BookingCancellationWriteResult.Cancelled;
    }

    private Task<int> AcquireUserLockAsync(string userId, CancellationToken cancellationToken)
    {
        var lockName = $"PickleballBooking:User:{userId}";
        return dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            DECLARE @lockResult int;
            EXEC @lockResult = sys.sp_getapplock
                @Resource = {lockName},
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = 10000;
            IF @lockResult < 0 THROW 51000, 'Could not acquire the user booking lock.', 1;
            """,
            cancellationToken);
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        return exception.GetBaseException() is SqlException { Number: 2601 or 2627 };
    }
}
