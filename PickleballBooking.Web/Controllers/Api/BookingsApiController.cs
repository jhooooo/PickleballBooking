using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;

namespace PickleballBooking.Web.Controllers.Api;

[ApiController]
[Authorize]
[Route("api/bookings")]
public sealed class BookingsApiController(BookingService bookingService) : ControllerBase
{
    private static readonly TimeSpan SingaporeOffset = TimeSpan.FromHours(8);

    [HttpGet]
    public async Task<ActionResult<IReadOnlyCollection<BookingResponse>>> Mine(CancellationToken cancellationToken)
    {
        if (GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        var bookings = await bookingService.GetMyBookingsAsync(userId, cancellationToken);
        return bookings
            .Select(booking =>
            {
                var startLocal = booking.StartUtc.ToOffset(SingaporeOffset);
                return new BookingResponse(
                    booking.Id,
                    booking.Court.Number,
                    startLocal,
                    AvailabilityService.GetPrice(startLocal),
                    bookingService.CanCancel(booking.StartUtc));
            })
            .ToList();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        [FromBody] CreateBookingRequest body,
        CancellationToken cancellationToken)
    {
        if (GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        var result = await bookingService.BookAsync(
            userId,
            body.CourtNumber,
            body.Date,
            body.StartHour,
            cancellationToken);

        return result switch
        {
            BookingResult.Booked => StatusCode(StatusCodes.Status201Created, new MessageResponse("Your court is booked.")),
            BookingResult.DateOutsideBookingWindow => BadRequest(new ApiError(
                "date_outside_window",
                "Choose a date from today through 14 days ahead.")),
            BookingResult.SlotUnavailable => Conflict(new ApiError(
                "slot_unavailable",
                "That slot is no longer available. Choose another.")),
            BookingResult.UpcomingLimitReached => Conflict(new ApiError(
                "upcoming_limit",
                "You can have at most two upcoming bookings.")),
            BookingResult.SlotTaken => Conflict(new ApiError(
                "slot_taken",
                "That slot was just booked. Choose another.")),
            BookingResult.TryAgain => StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new ApiError("try_again", "Booking is busy right now. Please try again.")),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new ApiError("failed", "The booking could not be completed. Please try again."))
        };
    }

    [HttpPost("{id:long}/cancel")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(long id, CancellationToken cancellationToken)
    {
        if (GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        var result = await bookingService.CancelAsync(userId, id, cancellationToken);
        return result switch
        {
            BookingCancellationResult.Cancelled => Ok(new MessageResponse("Your booking was cancelled. The court is open again.")),
            BookingCancellationResult.TooLate => Conflict(new ApiError(
                "too_late",
                "Cancellation is only allowed at least 25 hours before the slot starts.")),
            _ => NotFound(new ApiError("not_found", "That booking was not found or is no longer active."))
        };
    }

    private string? GetUserId()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return string.IsNullOrWhiteSpace(userId) ? null : userId;
    }
}
