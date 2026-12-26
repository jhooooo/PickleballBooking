using System.Globalization;
using Microsoft.Extensions.Logging;
using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Web.Features.NaturalLanguageSearch;

public sealed class AvailabilitySearchService(
    IAvailabilityRequestInterpreter interpreter,
    AvailabilityService availabilityService,
    TimeProvider timeProvider,
    ILogger<AvailabilitySearchService> logger)
{
    private static readonly TimeSpan SingaporeOffset = TimeSpan.FromHours(8);

    public async Task<AvailabilitySearchResult> SearchAsync(
        string request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request);

        var singaporeToday = DateOnly.FromDateTime(
            timeProvider.GetUtcNow().ToOffset(SingaporeOffset).DateTime);
        var interpretation = await interpreter.InterpretAsync(request, singaporeToday, cancellationToken);

        if (interpretation.StartHour.HasValue != interpretation.EndHour.HasValue
            || interpretation.StartHour is < 0 or > 23
            || interpretation.EndHour is < 1 or > 24
            || interpretation.StartHour is { } start && interpretation.EndHour is { } end && start >= end)
        {
            throw new AvailabilityInterpretationException("The interpreted availability time range is invalid.");
        }

        if (interpretation.Date is not { } date)
        {
            logger.LogInformation("Availability request did not contain a date.");
            return new AvailabilitySearchResult(
                null,
                interpretation.StartHour,
                interpretation.EndHour,
                [],
                null,
                "Please include a date, such as “tomorrow 7pm”.");
        }

        var availableSlots = await availabilityService.GetFreeSlotsAsync(date, cancellationToken);
        var matchingSlots = interpretation.StartHour is { } startHour
            ? availableSlots
                .Where(slot => slot.StartLocal.Hour >= startHour && slot.StartLocal.Hour < interpretation.EndHour)
                .ToArray()
            : availableSlots;
        var displayRange = FormatDisplayRange(date, interpretation.StartHour, interpretation.EndHour);

        logger.LogInformation(
            "Availability search interpreted as {Date} from hour {StartHour} to {EndHour}; found {SlotCount} matching slots.",
            date,
            interpretation.StartHour,
            interpretation.EndHour,
            matchingSlots.Count);

        return new AvailabilitySearchResult(
            date,
            interpretation.StartHour,
            interpretation.EndHour,
            matchingSlots,
            displayRange,
            null);
    }

    private static string FormatDisplayRange(DateOnly date, int? startHour, int? endHour)
    {
        var dateTime = date.ToDateTime(TimeOnly.MinValue);
        var dateLabel = dateTime.ToString("ddd d MMM", CultureInfo.InvariantCulture);
        if (startHour is null || endHour is null)
        {
            return $"{dateLabel}, all available times";
        }

        var start = dateTime.AddHours(startHour.Value);
        var end = dateTime.AddHours(endHour.Value);
        var startLabel = FormatHour(start);
        return endHour == startHour + 1
            ? $"{dateLabel}, {startLabel}"
            : $"{dateLabel}, {startLabel} to {FormatHour(end)}";
    }

    private static string FormatHour(DateTime dateTime)
    {
        return dateTime.ToString("%h", CultureInfo.InvariantCulture)
            + dateTime.ToString("tt", CultureInfo.InvariantCulture).ToLowerInvariant();
    }
}
