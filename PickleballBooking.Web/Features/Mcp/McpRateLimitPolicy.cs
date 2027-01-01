using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace PickleballBooking.Web.Features.Mcp;

public static class McpRateLimitPolicy
{
    public const string Name = "McpShared";

    public const string SharedKey = "all-mcp-callers";

    public static void Configure(RateLimiterOptions options)
    {
        options.AddPolicy(
            Name,
            _ => RateLimitPartition.GetFixedWindowLimiter(
                SharedKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    AutoReplenishment = true,
                    PermitLimit = 60,
                    QueueLimit = 0,
                    Window = TimeSpan.FromMinutes(1)
                }));
    }
}
