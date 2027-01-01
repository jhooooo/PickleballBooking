using System.Threading.RateLimiting;
using System.Security.Claims;
using Microsoft.AspNetCore.RateLimiting;
using OpenIddict.Abstractions;

namespace PickleballBooking.Web.Features.Mcp;

public static class McpRateLimitPolicy
{
    public const string Name = "McpShared";

    public const string SharedKey = "all-mcp-callers";

    public static void Configure(RateLimiterOptions options)
    {
        options.AddPolicy(
            Name,
            _ => CreateLimiter(SharedKey, 60));
        options.AddPolicy(
            McpOAuthConfiguration.AccountRateLimitPolicy,
            context => CreateLimiter(
                context.User.FindFirstValue(OpenIddictConstants.Claims.Subject) ?? "missing-sub",
                60));
        options.AddPolicy(
            McpOAuthConfiguration.AuthorizationRateLimitPolicy,
            context => CreateLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", 20));
        options.AddPolicy(
            McpOAuthConfiguration.TokenRateLimitPolicy,
            context => CreateLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", 30));
    }

    private static RateLimitPartition<string> CreateLimiter(string partitionKey, int permitLimit)
    {
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = permitLimit,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(1)
            });
    }
}
