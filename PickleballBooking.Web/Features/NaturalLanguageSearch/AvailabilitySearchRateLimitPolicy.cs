using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace PickleballBooking.Web.Features.NaturalLanguageSearch;

public static class AvailabilitySearchRateLimitPolicy
{
    public const string Name = "AvailabilitySearch";

    public const string SharedKey = "all-visitors";

    public static void Configure(RateLimiterOptions options, bool sharedAcrossVisitors = true)
    {
        options.AddPolicy(Name, context => CreatePartition(context, sharedAcrossVisitors));
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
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
