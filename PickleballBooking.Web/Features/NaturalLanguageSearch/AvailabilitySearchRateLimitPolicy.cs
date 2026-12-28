using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace PickleballBooking.Web.Features.NaturalLanguageSearch;

public static class AvailabilitySearchRateLimitPolicy
{
    public const string Name = "AvailabilitySearch";

    public static void Configure(RateLimiterOptions options)
    {
        options.AddPolicy(Name, CreatePartition);
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    }

    public static RateLimitPartition<string> CreatePartition(HttpContext context)
    {
        var partitionKey = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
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
