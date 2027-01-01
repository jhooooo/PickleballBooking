using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Web.Features.Mcp;

[McpServerToolType]
public sealed class AvailabilityMcpTools
{
    [McpServerTool(
        Name = "get_free_slots",
        Title = "Get free court slots",
        ReadOnly = true,
        Idempotent = true,
        Destructive = false,
        UseStructuredContent = true)]
    [Description("Returns free one-hour pickleball court slots for a date in the Singapore booking window.")]
    public static async Task<AvailabilityResponse> GetFreeSlotsAsync(
        [Description("The booking date in yyyy-MM-dd format.")] string date,
        AvailabilityService availabilityService,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!DateOnly.TryParseExact(
            date,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var selectedDate))
        {
            throw new McpException("Date must use the yyyy-MM-dd format.");
        }

        try
        {
            var slots = await availabilityService.GetFreeSlotsAsync(selectedDate, cancellationToken);
            return AvailabilityResponseFactory.Create(selectedDate, slots, timeProvider);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new McpException("Choose a date from today through 14 days ahead.");
        }
    }
}
