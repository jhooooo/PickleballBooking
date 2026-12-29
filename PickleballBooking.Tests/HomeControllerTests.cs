using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using PickleballBooking.Web.Controllers;
using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.NaturalLanguageSearch;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Tests;

public sealed class HomeControllerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task MissingGeminiKey_AllowsDateAvailabilityAndReportsSearchUnavailable(string? apiKey)
    {
        var services = CreateServices(apiKey);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var controller = ActivatorUtilities.CreateInstance<HomeController>(scope.ServiceProvider);
        var httpContext = new DefaultHttpContext();
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        controller.TempData = new TempDataDictionary(httpContext, new EmptyTempDataProvider());
        var now = new DateOnly(2026, 12, 28);

        var index = Assert.IsType<ViewResult>(await controller.Index(now, CancellationToken.None));
        var indexModel = Assert.IsType<HomeViewModel>(index.Model);
        Assert.Null(indexModel.Notice);
        Assert.NotEmpty(indexModel.Slots);

        var search = Assert.IsType<ViewResult>(await controller.Search("tomorrow", CancellationToken.None));
        var searchModel = Assert.IsType<HomeViewModel>(search.Model);
        Assert.Equal("Natural-language search is unavailable until Gemini is configured.", searchModel.SearchError);
    }

    [Fact]
    public void ConfiguredGeminiKey_RegistersNaturalLanguageSearch()
    {
        var services = CreateServices("test-key");
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.IsType<AvailabilitySearchService>(
            scope.ServiceProvider.GetRequiredService<AvailabilitySearchService>());
    }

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
            "You've reached the AI search limit. Please wait one minute, or search by date below.",
            model.SearchError);
        Assert.Equal(StatusCodes.Status429TooManyRequests, httpContext.Response.StatusCode);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private static ServiceCollection CreateServices(string? apiKey)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new FixedTimeProvider(
            new DateTimeOffset(2026, 12, 28, 4, 0, 0, TimeSpan.Zero)));
        services.AddSingleton<IBookingAvailabilityReader, EmptyAvailabilityReader>();
        services.AddScoped<AvailabilityService>();
        services.AddNaturalLanguageSearch(apiKey, null);
        return services;
    }

    private sealed class EmptyAvailabilityReader : IBookingAvailabilityReader
    {
        public Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<Booking>>([]);
    }

    private sealed class EmptyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
