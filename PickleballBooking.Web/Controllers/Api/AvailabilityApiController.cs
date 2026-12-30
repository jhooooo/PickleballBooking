using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.NaturalLanguageSearch;

namespace PickleballBooking.Web.Controllers.Api;

[ApiController]
[Route("api/availability")]
public sealed class AvailabilityApiController(
    AvailabilityService? availabilityService = null,
    AvailabilitySearchService? availabilitySearchService = null,
    TimeProvider? timeProvider = null,
    ILogger<AvailabilityApiController>? logger = null) : ControllerBase
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    [HttpGet]
    public async Task<ActionResult<AvailabilityResponse>> Get(DateOnly? date, CancellationToken cancellationToken)
    {
        if (availabilityService is null)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new ApiError("unavailable", "Live availability is unavailable until a SQL Server connection is configured."));
        }

        var today = SingaporeTime.Today(_timeProvider);
        var selectedDate = date ?? today;

        try
        {
            var slots = await availabilityService.GetFreeSlotsAsync(selectedDate, cancellationToken);
            return new AvailabilityResponse(
                selectedDate,
                today,
                today.AddDays(14),
                slots.Select(ToResponse).ToList());
        }
        catch (ArgumentOutOfRangeException)
        {
            return BadRequest(new ApiError("date_outside_window", "Choose a date from today through 14 days ahead."));
        }
    }

    [HttpPost("search")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(AvailabilitySearchRateLimitPolicy.Name)]
    public async Task<ActionResult<SearchResponse>> Search(
        [FromBody] SearchRequest body,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(body.Request))
        {
            return BadRequest(new ApiError("empty_request", "Enter a date or time to search."));
        }

        if (availabilitySearchService is null)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new ApiError("search_unavailable", "Natural-language search is unavailable until Gemini is configured."));
        }

        try
        {
            var result = await availabilitySearchService.SearchAsync(body.Request, cancellationToken);
            var message = result.Message
                ?? (result.Slots.Count == 0
                    ? "No free courts match this request."
                    : $"Found {result.Slots.Count} matching free slot(s).");

            return new SearchResponse(
                result.Date,
                result.StartHour,
                result.EndHour,
                result.DisplayRange,
                message,
                result.Slots.Select(ToResponse).ToList());
        }
        catch (ArgumentOutOfRangeException exception)
        {
            logger?.LogInformation(exception, "Availability search date was outside the booking window.");
            return BadRequest(new ApiError("date_outside_window", "Choose a date from today through 14 days ahead."));
        }
        catch (AvailabilityInterpretationException exception)
        {
            logger?.LogWarning(exception, "Could not interpret a natural-language availability request.");
            return UnprocessableEntity(new ApiError(
                "not_understood",
                "The request could not be interpreted. Try a date and time such as “tomorrow 7pm”."));
        }
    }

    private static SlotResponse ToResponse(AvailableSlot slot)
    {
        return new SlotResponse(slot.CourtNumber, slot.StartLocal, slot.StartLocal.Hour, slot.PriceSgd);
    }
}
