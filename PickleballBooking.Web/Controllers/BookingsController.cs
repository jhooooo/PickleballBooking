using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Web.Controllers;

[Authorize]
public sealed class BookingsController(BookingService bookingService) : Controller
{
    private static readonly TimeSpan SingaporeOffset = TimeSpan.FromHours(8);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(BookSlotViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["BookingError"] = "The selected booking details are invalid.";
            return RedirectToAction("Index", "Home", new { date = model.Date });
        }

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Challenge();
        }

        var result = await bookingService.BookAsync(
            userId,
            model.CourtNumber,
            model.Date,
            model.StartHour,
            cancellationToken);

        if (result == BookingResult.Booked)
        {
            TempData["BookingMessage"] = "Your court is booked.";
            return RedirectToAction(nameof(Mine));
        }

        TempData["BookingError"] = result switch
        {
            BookingResult.DateOutsideBookingWindow => "Choose a date from today through 14 days ahead.",
            BookingResult.SlotUnavailable => "That slot is no longer available. Choose another.",
            BookingResult.UpcomingLimitReached => "You can have at most two upcoming bookings.",
            BookingResult.SlotTaken => "That slot was just booked. Choose another.",
            BookingResult.TryAgain => "Booking is busy right now. Please try again.",
            _ => "The booking could not be completed. Please try again."
        };

        return RedirectToAction("Index", "Home", new { date = model.Date });
    }

    [HttpGet]
    public async Task<IActionResult> Mine(CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Challenge();
        }

        var bookings = await bookingService.GetMyBookingsAsync(userId, cancellationToken);
        var model = new MyBookingsViewModel
        {
            Bookings = bookings.Select(booking =>
            {
                var startLocal = booking.StartUtc.ToOffset(SingaporeOffset);
                return new MyBookingItem(
                    booking.Id,
                    booking.Court.Number,
                    startLocal,
                    AvailabilityService.GetPrice(startLocal));
            }).ToList()
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(long id, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Challenge();
        }

        var result = await bookingService.CancelAsync(userId, id, cancellationToken);
        if (result == BookingCancellationResult.Cancelled)
        {
            TempData["BookingMessage"] = "Your booking was cancelled. The slot is available again.";
        }
        else
        {
            TempData["BookingError"] = result switch
            {
                BookingCancellationResult.TooLate => "Cancellation is only allowed at least 25 hours before the slot starts.",
                _ => "That booking was not found or is no longer active."
            };
        }

        return RedirectToAction(nameof(Mine));
    }
}
