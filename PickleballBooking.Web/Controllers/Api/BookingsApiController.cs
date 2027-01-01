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
    [HttpGet]
    public async Task<ActionResult<IReadOnlyCollection<BookingResponse>>> Mine(CancellationToken cancellationToken)
    {
        if (GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        var bookings = await bookingService.GetMyBookingsAsync(userId, cancellationToken);
        return BookingResponseFactory.CreateGroups(bookings, bookingService).ToArray();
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

        if ((body.CourtNumber is null) == (body.CourtNumbers is null))
        {
            return BadRequest(new ApiError("invalid_courts", "Choose your courts."));
        }

        var courtNumbers = body.CourtNumbers ?? [body.CourtNumber!.Value];
        var result = await bookingService.BookAsync(
            userId,
            courtNumbers,
            body.Date,
            body.StartHour,
            cancellationToken,
            body.DurationHours);

        return result switch
        {
            BookingResult.Booked => StatusCode(StatusCodes.Status201Created, new MessageResponse(
                courtNumbers.Length == 1 ? "Your court is booked." : "Your courts are booked.")),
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
            BookingResult.InvalidCourts => BadRequest(new ApiError(
                "invalid_courts", $"Choose different courts, at most {bookingService.Rules.MaxCourts}.")),
            BookingResult.AlreadyBookedAtTime => Conflict(new ApiError(
                "already_booked",
                "You already have a booking during this time. Cancel it to choose again.")),
            BookingResult.InvalidDuration => BadRequest(new ApiError(
                "invalid_duration", $"Hours per booking must be from 1 to {bookingService.Rules.MaxHours}.")),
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
            BookingCancellationResult.Cancelled => Ok(new MessageResponse("Your booking was cancelled. The courts are open again.")),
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
