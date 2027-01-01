using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Features.Bookings;

namespace PickleballBooking.Web.Features.Mcp;

[McpServerToolType]
public sealed class MyBookingsMcpTools
{
    [McpServerTool(
        Name = "get_my_bookings",
        Title = "Get my bookings",
        ReadOnly = true,
        Idempotent = true,
        Destructive = false,
        UseStructuredContent = true)]
    [Description("Returns the signed-in user's active pickleball bookings. No user selector is accepted.")]
    public static async Task<IReadOnlyCollection<BookingResponse>> GetMyBookingsAsync(
        IHttpContextAccessor httpContextAccessor,
        BookingService bookingService,
        CancellationToken cancellationToken)
    {
        var userId = httpContextAccessor.HttpContext?.User.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new McpException("The access token does not identify a signed-in user.");
        }

        var bookings = await bookingService.GetMyBookingsAsync(userId, cancellationToken);
        return bookings.Select(booking => BookingResponseFactory.Create(booking, bookingService)).ToArray();
    }
}
