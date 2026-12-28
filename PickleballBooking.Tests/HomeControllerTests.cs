using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using PickleballBooking.Web.Controllers;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Tests;

public sealed class HomeControllerTests
{
    [Fact]
    public void RateLimitNotice_ShowsRecoveryMessageAndKeepsTooManyRequestsStatus()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        var controller = new HomeController(timeProvider: new FixedTimeProvider(
            new DateTimeOffset(2026, 12, 28, 4, 0, 0, TimeSpan.Zero)))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new EmptyTempDataProvider())
        };

        var result = controller.RateLimitNotice(StatusCodes.Status429TooManyRequests);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Index", view.ViewName);
        var model = Assert.IsType<HomeViewModel>(view.Model);
        Assert.True(model.IsSearchMode);
        Assert.Equal(
            "You've reached the AI search limit. Please wait a minute or use the date search below.",
            model.SearchError);
        Assert.Equal(StatusCodes.Status429TooManyRequests, httpContext.Response.StatusCode);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class EmptyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
