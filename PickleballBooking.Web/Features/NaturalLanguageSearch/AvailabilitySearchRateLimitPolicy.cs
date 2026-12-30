using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using PickleballBooking.Web.Api;

namespace PickleballBooking.Web.Features.NaturalLanguageSearch;

public static class AvailabilitySearchRateLimitPolicy
{
    public const string Name = "AvailabilitySearch";

    public const string SharedKey = "all-visitors";

    public static void Configure(RateLimiterOptions options, bool sharedAcrossVisitors = true)
    {
        options.AddPolicy(Name, context => CreatePartition(context, sharedAcrossVisitors));
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = WriteApiRejection;
    }

    // Page requests keep the empty 429 so the status-code page can show the notice; API calls get JSON.
    public static async ValueTask WriteApiRejection(OnRejectedContext context, CancellationToken cancellationToken)
    {
        if (!ApiSecurity.IsApiRequest(context.HttpContext.Request))
        {
            return;
        }

        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(
            new ApiError(
                "rate_limited",
                "You've reached the AI search limit. Please wait one minute, or search by date below."),
            cancellationToken);
    }

    public static RateLimitPartition<string> CreatePartition(HttpContext context, bool sharedAcrossVisitors = true)
    {
        var partitionKey = sharedAcrossVisitors
            ? SharedKey
            : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 10,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(1)
            });
    }
}
