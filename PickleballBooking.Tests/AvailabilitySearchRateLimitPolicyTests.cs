using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using PickleballBooking.Web.Controllers.Api;
using PickleballBooking.Web.Features.NaturalLanguageSearch;

namespace PickleballBooking.Tests;

public sealed class AvailabilitySearchRateLimitPolicyTests
{
    [Fact]
    public async Task SearchPolicy_PerVisitorMode_AllowsTenRequestsPerVisitorAndSeparatesVisitors()
    {
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(
            context => AvailabilitySearchRateLimitPolicy.CreatePartition(context, sharedAcrossVisitors: false));
        var visitorOne = CreateContext("192.0.2.1");
        var visitorTwo = CreateContext("192.0.2.2");

        for (var request = 0; request < 10; request++)
        {
            using var lease = await limiter.AcquireAsync(visitorOne);
            Assert.True(lease.IsAcquired);
        }

        using (var excessLease = await limiter.AcquireAsync(visitorOne))
        {
            Assert.False(excessLease.IsAcquired);
        }

        using var otherVisitorLease = await limiter.AcquireAsync(visitorTwo);
        Assert.True(otherVisitorLease.IsAcquired);
    }

    [Fact]
    public async Task SearchPolicy_DefaultsToSharingTenRequestsAcrossAllVisitors()
    {
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(
            context => AvailabilitySearchRateLimitPolicy.CreatePartition(context));
        var visitorOne = CreateContext("192.0.2.1");
        var visitorTwo = CreateContext("192.0.2.2");

        for (var request = 0; request < 10; request++)
        {
            using var lease = await limiter.AcquireAsync(request % 2 == 0 ? visitorOne : visitorTwo);
            Assert.True(lease.IsAcquired);
        }

        using var excessLease = await limiter.AcquireAsync(visitorTwo);
        Assert.False(excessLease.IsAcquired);
    }

    [Fact]
    public void SearchAction_UsesAvailabilitySearchRateLimitPolicy()
    {
        var searchAction = typeof(AvailabilityApiController).GetMethod(nameof(AvailabilityApiController.Search));

        Assert.NotNull(searchAction);
        var rateLimitAttribute = Assert.Single(
            searchAction.GetCustomAttributes(typeof(EnableRateLimitingAttribute), inherit: true));
        Assert.Equal(
            AvailabilitySearchRateLimitPolicy.Name,
            ((EnableRateLimitingAttribute)rateLimitAttribute).PolicyName);
    }

    private static HttpContext CreateContext(string remoteIpAddress)
    {
        return new DefaultHttpContext
        {
            Connection =
            {
                RemoteIpAddress = IPAddress.Parse(remoteIpAddress)
            }
        };
    }
}
