using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.NaturalLanguageSearch;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Web.Controllers;

public class HomeController(
    AvailabilityService? availabilityService = null,
    TimeProvider? timeProvider = null,
    AvailabilitySearchService? availabilitySearchService = null,
    ILogger<HomeController>? logger = null) : Controller
{
    private static readonly TimeSpan SingaporeOffset = TimeSpan.FromHours(8);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IActionResult> Index(DateOnly? date, CancellationToken cancellationToken)
    {
        var todayInSingapore = GetTodayInSingapore();
        var selectedDate = date ?? todayInSingapore;
        var model = CreateHomeViewModel(todayInSingapore, selectedDate);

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

    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(AvailabilitySearchRateLimitPolicy.Name)]
    public async Task<IActionResult> Search(string? searchRequest, CancellationToken cancellationToken)
    {
        var todayInSingapore = GetTodayInSingapore();
        var model = CreateHomeViewModel(todayInSingapore, todayInSingapore);
        model.IsSearchMode = true;
        model.SearchRequest = searchRequest;

        if (string.IsNullOrWhiteSpace(searchRequest))
        {
            ModelState.AddModelError(nameof(model.SearchRequest), "Enter a date or time to search.");
            return View("Index", model);
        }

        if (availabilitySearchService is null)
        {
            model.SearchError = "Natural-language search is unavailable until Gemini is configured.";
            return View("Index", model);
        }

        try
        {
            var result = await availabilitySearchService.SearchAsync(searchRequest, cancellationToken);
            if (result.Date is { } requestedDate)
            {
                model.SelectedDate = requestedDate;
            }

            model.Slots = result.Slots;
            model.SearchRange = result.DisplayRange;
            model.SearchStartHour = result.StartHour;
            model.SearchEndHour = result.EndHour;
            model.SearchMessage = result.Message
                ?? (result.Slots.Count == 0
                    ? "No free courts match this request."
                    : $"Found {result.Slots.Count} matching free slot(s).");
        }
        catch (ArgumentOutOfRangeException exception)
        {
            logger?.LogInformation(exception, "Availability search date was outside the booking window.");
            ModelState.AddModelError(
                nameof(model.SearchRequest),
                "Choose a date from today through 14 days ahead.");
        }
        catch (AvailabilityInterpretationException exception)
        {
            logger?.LogWarning(exception, "Could not interpret a natural-language availability request.");
            model.SearchError = "The request could not be interpreted. Try a date and time such as “tomorrow 7pm”.";
        }

        return View("Index", model);
    }

    public IActionResult RateLimitNotice(int statusCode)
    {
        if (statusCode != StatusCodes.Status429TooManyRequests)
        {
            return new EmptyResult();
        }

        HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        var todayInSingapore = GetTodayInSingapore();
        var model = CreateHomeViewModel(todayInSingapore, todayInSingapore);
        model.IsSearchMode = true;
        model.SearchError = "You've reached the AI search limit. Please wait a minute or use the date search below.";

        return View("Index", model);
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

    private DateOnly GetTodayInSingapore()
    {
        return DateOnly.FromDateTime(
            _timeProvider.GetUtcNow().ToOffset(SingaporeOffset).DateTime);
    }

    private HomeViewModel CreateHomeViewModel(DateOnly todayInSingapore, DateOnly selectedDate)
    {
        return new HomeViewModel
        {
            SelectedDate = selectedDate,
            MinDate = todayInSingapore,
            MaxDate = todayInSingapore.AddDays(14),
            CanBook = User.Identity?.IsAuthenticated == true,
            BookingMessage = TempData["BookingMessage"] as string,
            BookingError = TempData["BookingError"] as string
        };
    }
}
