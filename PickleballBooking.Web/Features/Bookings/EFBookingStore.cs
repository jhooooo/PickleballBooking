using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PickleballBooking.Web.Data;
using PickleballBooking.Web.Domain;

namespace PickleballBooking.Web.Features.Bookings;

public sealed class EFBookingStore(BookingDbContext dbContext) : IBookingStore
{
    public async Task<BookingWriteResult> CreateAsync(
        string userId,
        int courtNumber,
        DateTimeOffset startUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            var lockName = $"PickleballBooking:User:{userId}";
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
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

            var upcomingCount = await dbContext.Bookings.CountAsync(
                booking => booking.UserId == userId
                    && booking.CancelledUtc == null
                    && booking.StartUtc > nowUtc,
                cancellationToken);

            if (upcomingCount >= 2)
            {
                await transaction.RollbackAsync(cancellationToken);
                return BookingWriteResult.UpcomingLimitReached;
            }

            var courtId = await dbContext.Courts
                .Where(court => court.Number == courtNumber)
                .Select(court => (int?)court.Id)
                .SingleOrDefaultAsync(cancellationToken);

            if (courtId is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return BookingWriteResult.CourtNotFound;
            }

            dbContext.Bookings.Add(new Booking
            {
                CourtId = courtId.Value,
                UserId = userId,
                StartUtc = startUtc.ToUniversalTime()
            });

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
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
        var bookingStartUtc = await dbContext.Bookings
            .Where(booking => booking.Id == bookingId
                && booking.UserId == userId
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
            .Where(booking => booking.Id == bookingId
                && booking.UserId == userId
                && booking.CancelledUtc == null
                && booking.StartUtc >= cancellationCutoffUtc)
            .ExecuteUpdateAsync(
                updates => updates.SetProperty(booking => booking.CancelledUtc, nowUtc),
                cancellationToken);

        return updatedRows == 1
            ? BookingCancellationWriteResult.Cancelled
            : BookingCancellationWriteResult.NotFound;
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        return exception.GetBaseException() is SqlException { Number: 2601 or 2627 };
    }
}
