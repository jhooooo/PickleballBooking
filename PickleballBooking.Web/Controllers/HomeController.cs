using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Web.Controllers;

public class HomeController(
    AvailabilityService? availabilityService = null,
    TimeProvider? timeProvider = null) : Controller
{
    private static readonly TimeSpan SingaporeOffset = TimeSpan.FromHours(8);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IActionResult> Index(DateOnly? date, CancellationToken cancellationToken)
    {
        var todayInSingapore = DateOnly.FromDateTime(
            _timeProvider.GetUtcNow().ToOffset(SingaporeOffset).DateTime);
        var selectedDate = date ?? todayInSingapore;
        var model = new HomeViewModel
        {
            SelectedDate = selectedDate,
            MinDate = todayInSingapore,
            MaxDate = todayInSingapore.AddDays(14),
            CanBook = User.Identity?.IsAuthenticated == true,
            BookingMessage = TempData["BookingMessage"] as string,
            BookingError = TempData["BookingError"] as string
        };

        if (availabilityService is null)
        {
            model.Notice = "Live availability is unavailable until a SQL Server connection is configured.";
            return View(model);
        }

        try
        {
            model.Slots = await availabilityService.GetFreeSlotsAsync(selectedDate, cancellationToken);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            ModelState.AddModelError(nameof(date), exception.Message);
        }

        return View(model);
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
