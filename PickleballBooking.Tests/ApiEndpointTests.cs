using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Controllers.Api;
using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Features.NaturalLanguageSearch;

namespace PickleballBooking.Tests;

public sealed class ApiEndpointTests
{
    // 2026-12-26 17:30 UTC is already 2026-12-27 01:30 in Singapore.
    private static readonly DateTimeOffset NowUtc = new(2026, 12, 26, 17, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Availability_DefaultsToTheSingaporeDateWhenTheServerDateIsEarlier()
    {
        var controller = new AvailabilityApiController(CreateAvailability(), null, new FixedTimeProvider(NowUtc));

        var response = Assert.IsType<AvailabilityResponse>((await controller.Get(null, default)).Value);

        Assert.Equal(new DateOnly(2026, 12, 27), response.Date);
        Assert.Equal(new DateOnly(2026, 12, 27), response.MinDate);
        Assert.Equal(new DateOnly(2027, 1, 10), response.MaxDate);
        Assert.All(response.Slots, slot => Assert.True(slot.StartHour >= 7));
    }

    [Theory]
    [InlineData(2026, 12, 26)]
    [InlineData(2027, 1, 11)]
    public async Task Availability_RejectsDatesOutsideTheBookingWindow(int year, int month, int day)
    {
        var controller = new AvailabilityApiController(CreateAvailability(), null, new FixedTimeProvider(NowUtc));

        var result = await controller.Get(new DateOnly(year, month, day), default);

        var error = Assert.IsType<ApiError>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
        Assert.Equal("date_outside_window", error.Code);
    }

    [Fact]
    public async Task Availability_AcceptsTheLastDayOfTheWindowAndOmitsOccupiedSlotsAndBookerDetails()
    {
        var occupied = new Booking
        {
            CourtId = 1,
            UserId = "someone-else",
            StartUtc = new DateTimeOffset(2027, 1, 8, 8, 0, 0, TimeSpan.Zero)
        };
        var controller = new AvailabilityApiController(CreateAvailability(occupied), null, new FixedTimeProvider(NowUtc));

        var response = Assert.IsType<AvailabilityResponse>((await controller.Get(new DateOnly(2027, 1, 10), default)).Value);
        Assert.NotEmpty(response.Slots);

        var friday = Assert.IsType<AvailabilityResponse>((await controller.Get(new DateOnly(2027, 1, 8), default)).Value);
        Assert.DoesNotContain(friday.Slots, slot => slot.CourtNumber == 1 && slot.StartHour == 16);
        Assert.Contains(friday.Slots, slot => slot.CourtNumber == 2 && slot.StartHour == 15 && slot.PriceSgd == 50m);
        Assert.Contains(friday.Slots, slot => slot.CourtNumber == 2 && slot.StartHour == 16 && slot.PriceSgd == 60m);

        var json = JsonSerializer.Serialize(friday);
        Assert.DoesNotContain("someone-else", json);
        Assert.DoesNotContain("user", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Availability_ReportsServiceUnavailableWithoutADatabase()
    {
        var controller = new AvailabilityApiController();

        var result = await controller.Get(null, default);

        Assert.Equal(503, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    [Fact]
    public async Task Search_RejectsBlankRequestsAndReportsMissingGemini()
    {
        var blank = new AvailabilityApiController(CreateAvailability(), null, new FixedTimeProvider(NowUtc));
        var blankResult = await blank.Search(new SearchRequest { Request = "  " }, default);
        Assert.IsType<BadRequestObjectResult>(blankResult.Result);

        var withoutGemini = await blank.Search(new SearchRequest { Request = "tomorrow 7pm" }, default);
        Assert.Equal(503, Assert.IsType<ObjectResult>(withoutGemini.Result).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task MissingGeminiRegistration_StillAllowsDateAvailabilityAndReportsSearchUnavailable(string? apiKey)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new FixedTimeProvider(NowUtc));
        services.AddSingleton<IBookingAvailabilityReader>(new FakeStore());
        services.AddScoped<AvailabilityService>();
        services.AddNaturalLanguageSearch(apiKey, null);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var controller = ActivatorUtilities.CreateInstance<AvailabilityApiController>(scope.ServiceProvider);

        var available = Assert.IsType<AvailabilityResponse>((await controller.Get(null, default)).Value);
        Assert.NotEmpty(available.Slots);
        var search = await controller.Search(new SearchRequest { Request = "tomorrow" }, default);
        var error = Assert.IsType<ApiError>(Assert.IsType<ObjectResult>(search.Result).Value);
        Assert.Equal("Natural-language search is unavailable until Gemini is configured.", error.Message);
    }

    [Fact]
    public void ConfiguredGeminiKey_RegistersNaturalLanguageSearchForTheApi()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new FixedTimeProvider(NowUtc));
        services.AddSingleton<IBookingAvailabilityReader>(new FakeStore());
        services.AddScoped<AvailabilityService>();
        services.AddNaturalLanguageSearch("test-key", null);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.IsType<AvailabilitySearchService>(scope.ServiceProvider.GetRequiredService<AvailabilitySearchService>());
    }

    [Fact]
    public async Task Search_ReturnsMatchingSlotsWithTheInterpretedRange()
    {
        var availability = CreateAvailability();
        var search = CreateSearch(availability, new AvailabilityRequestInterpretation(new DateOnly(2027, 1, 8), 15, 17));
        var controller = new AvailabilityApiController(availability, search, new FixedTimeProvider(NowUtc));

        var result = await controller.Search(new SearchRequest { Request = "friday afternoon" }, default);

        var response = Assert.IsType<SearchResponse>(result.Value);
        Assert.Equal(new DateOnly(2027, 1, 8), response.Date);
        Assert.Equal(6, response.Slots.Count);
        Assert.All(response.Slots, slot => Assert.InRange(slot.StartHour, 15, 16));
        Assert.Contains(response.Slots, slot => slot.StartHour == 16 && slot.PriceSgd == 60m);
    }

    [Fact]
    public async Task Search_MapsADateOutsideTheWindowAndAnUnreadableRequestToClientErrors()
    {
        var availability = CreateAvailability();
        var outside = CreateSearch(availability, new AvailabilityRequestInterpretation(new DateOnly(2027, 2, 1), null, null));
        var outsideResult = await new AvailabilityApiController(availability, outside, new FixedTimeProvider(NowUtc))
            .Search(new SearchRequest { Request = "next month" }, default);
        Assert.IsType<BadRequestObjectResult>(outsideResult.Result);

        var invalid = CreateSearch(availability, new AvailabilityRequestInterpretation(new DateOnly(2027, 1, 8), 20, 19));
        var invalidResult = await new AvailabilityApiController(availability, invalid, new FixedTimeProvider(NowUtc))
            .Search(new SearchRequest { Request = "gibberish" }, default);
        Assert.IsType<UnprocessableEntityObjectResult>(invalidResult.Result);
    }

    [Theory]
    [InlineData(BookingWriteResult.Created, 201, null)]
    [InlineData(BookingWriteResult.UpcomingLimitReached, 409, "upcoming_limit")]
    [InlineData(BookingWriteResult.SlotTaken, 409, "slot_taken")]
    [InlineData(BookingWriteResult.CourtNotFound, 409, "slot_unavailable")]
    [InlineData(BookingWriteResult.LockUnavailable, 503, "try_again")]
    public async Task Book_MapsEachResultAndBooksForTheSignedInUser(
        BookingWriteResult writeResult,
        int expectedStatus,
        string? expectedCode)
    {
        var store = new FakeStore { CreateResult = writeResult };
        var controller = CreateBookings(store, "user-a");

        var result = await controller.Create(
            new CreateBookingRequest { CourtNumber = 2, Date = new DateOnly(2027, 1, 8), StartHour = 16 },
            default);

        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(expectedStatus, objectResult.StatusCode);
        if (expectedCode is not null)
        {
            Assert.Equal(expectedCode, Assert.IsType<ApiError>(objectResult.Value).Code);
        }

        Assert.Equal("user-a", store.CreatedUserId);
        Assert.Equal(new DateTimeOffset(2027, 1, 8, 8, 0, 0, TimeSpan.Zero), store.CreatedStartUtc);
    }

    [Theory]
    [InlineData(2026, 12, 26)]
    [InlineData(2027, 1, 11)]
    public async Task Book_RejectsDatesOutsideTheWindowWithoutWriting(int year, int month, int day)
    {
        var store = new FakeStore();
        var controller = CreateBookings(store, "user-a");

        var result = await controller.Create(
            new CreateBookingRequest { CourtNumber = 1, Date = new DateOnly(year, month, day), StartHour = 10 },
            default);

        Assert.Equal(400, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        Assert.Null(store.CreatedUserId);
    }

    [Fact]
    public async Task Book_RejectsASlotThatAlreadyStarted()
    {
        var store = new FakeStore();
        var controller = CreateBookings(store, "user-a");

        var result = await controller.Create(
            new CreateBookingRequest { CourtNumber = 1, Date = new DateOnly(2026, 12, 27), StartHour = 1 },
            default);

        Assert.Equal(409, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        Assert.Null(store.CreatedUserId);
    }

    [Fact]
    public async Task Mine_ReturnsOnlyTheCurrentUsersBookingsWithPriceAndCancelFlag()
    {
        var store = new FakeStore();
        store.Bookings.Add(NewBooking(1, "user-a", new DateTimeOffset(2027, 1, 8, 8, 0, 0, TimeSpan.Zero)));
        store.Bookings.Add(NewBooking(2, "user-b", new DateTimeOffset(2027, 1, 9, 8, 0, 0, TimeSpan.Zero)));
        var controller = CreateBookings(store, "user-a");

        var result = await controller.Mine(default);

        var booking = Assert.Single(Assert.IsAssignableFrom<IReadOnlyCollection<BookingResponse>>(result.Value));
        Assert.Equal(1, booking.Id);
        Assert.Equal(60m, booking.PriceSgd);
        Assert.Equal(16, booking.StartLocal.Hour);
        Assert.True(booking.CanCancel);
    }

    [Fact]
    public async Task Mine_MapsPastOngoingAndFutureBookings()
    {
        var store = new FakeStore();
        store.Bookings.Add(NewBooking(1, "user-a", NowUtc.AddHours(-1)));
        store.Bookings.Add(NewBooking(2, "user-a", NowUtc));
        store.Bookings.Add(NewBooking(3, "user-a", NowUtc.AddHours(1)));
        var controller = CreateBookings(store, "user-a");

        var result = await controller.Mine(default);

        var bookings = Assert.IsAssignableFrom<IReadOnlyCollection<BookingResponse>>(result.Value);
        Assert.Equal(3, bookings.Count);
        Assert.Equal(new long[] { 1, 2, 3 }, bookings.Select(booking => booking.Id));
        Assert.All(bookings, booking => Assert.False(booking.CanCancel));
    }

    [Fact]
    public void CanCancel_IncludesExactlyTwentyFiveHoursBeforeStart()
    {
        var service = new BookingService(CreateAvailability(), new FakeStore(), new FixedTimeProvider(NowUtc));

        Assert.True(service.CanCancel(NowUtc.AddHours(25)));
        Assert.False(service.CanCancel(NowUtc.AddHours(25).AddSeconds(-1)));
    }

    [Theory]
    [InlineData(BookingCancellationWriteResult.Cancelled, 200, null)]
    [InlineData(BookingCancellationWriteResult.TooLate, 409, "too_late")]
    [InlineData(BookingCancellationWriteResult.NotFound, 404, "not_found")]
    public async Task Cancel_MapsEachResultAndCancelsAsTheSignedInUser(
        BookingCancellationWriteResult writeResult,
        int expectedStatus,
        string? expectedCode)
    {
        var store = new FakeStore { CancelResult = writeResult };
        var controller = CreateBookings(store, "user-a");

        var result = await controller.Cancel(42, default);

        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(expectedStatus, objectResult.StatusCode);
        if (expectedCode is not null)
        {
            Assert.Equal(expectedCode, Assert.IsType<ApiError>(objectResult.Value).Code);
        }
        else
        {
            Assert.Equal("Your booking was cancelled. The courts are open again.", Assert.IsType<MessageResponse>(objectResult.Value).Message);
        }

        Assert.Equal("user-a", store.CancelledUserId);
        Assert.Equal(42, store.CancelledBookingId);
    }

    [Fact]
    public async Task BookingEndpointsRejectARequestWithoutASignedInUser()
    {
        var controller = CreateBookings(new FakeStore(), userId: null);

        Assert.IsType<UnauthorizedResult>((await controller.Mine(default)).Result);
        Assert.IsType<UnauthorizedResult>(await controller.Cancel(1, default));
    }

    [Fact]
    public void BookingEndpointsRequireSignInAndEveryPostRequiresTheAntiforgeryToken()
    {
        Assert.NotNull(typeof(BookingsApiController).GetCustomAttributes(typeof(AuthorizeAttribute), true).SingleOrDefault());
        Assert.Empty(typeof(AvailabilityApiController).GetCustomAttributes(typeof(AuthorizeAttribute), true));

        var postActions = new[] { typeof(BookingsApiController), typeof(AvailabilityApiController) }
            .SelectMany(type => type.GetMethods())
            .Where(method => method.GetCustomAttributes(typeof(HttpPostAttribute), true).Length > 0)
            .ToList();

        Assert.Equal(3, postActions.Count);
        Assert.All(postActions, method =>
            Assert.NotEmpty(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), true)));
        Assert.NotEmpty(typeof(AvailabilityApiController).GetMethod(nameof(AvailabilityApiController.Search))!
            .GetCustomAttributes(typeof(EnableRateLimitingAttribute), true));
    }

    [Fact]
    public void Session_ReturnsSingaporeDatesAndAnAntiforgeryToken()
    {
        using var provider = CreateAntiforgeryProvider();
        var httpContext = new DefaultHttpContext { RequestServices = provider };
        var controller = new SessionApiController(
            provider.GetRequiredService<IAntiforgery>(),
            new FixedTimeProvider(NowUtc),
            new BookingRules(MaxCourts: 3, MaxHours: 4))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var response = Assert.IsType<SessionResponse>(controller.Get().Value);

        Assert.Equal(3, response.MaxCourts);
        Assert.Equal(4, response.MaxHours);
        Assert.False(response.IsAuthenticated);
        Assert.Null(response.Email);
        Assert.Equal(new DateOnly(2026, 12, 27), response.Today);
        Assert.Equal(new DateOnly(2027, 1, 10), response.MaxDate);
        Assert.Equal("X-CSRF-TOKEN", response.AntiforgeryHeaderName);
        Assert.NotEmpty(response.AntiforgeryToken);
    }

    [Fact]
    public async Task Antiforgery_AcceptsTheHeaderTokenFromTheSessionEndpointAndRejectsMissingOrWrongTokens()
    {
        using var provider = CreateAntiforgeryProvider();
        var antiforgery = provider.GetRequiredService<IAntiforgery>();
        var issuing = new DefaultHttpContext { RequestServices = provider };
        var tokens = antiforgery.GetAndStoreTokens(issuing);
        var cookie = issuing.Response.Headers.SetCookie.ToString().Split(';')[0];

        DefaultHttpContext Post(string? headerToken)
        {
            var context = new DefaultHttpContext { RequestServices = provider };
            context.Request.Method = "POST";
            context.Request.ContentType = "application/json";
            context.Request.Headers.Cookie = cookie;
            if (headerToken is not null)
            {
                context.Request.Headers["X-CSRF-TOKEN"] = headerToken;
            }

            return context;
        }

        await antiforgery.ValidateRequestAsync(Post(tokens.RequestToken));
        await Assert.ThrowsAsync<AntiforgeryValidationException>(() => antiforgery.ValidateRequestAsync(Post(null)));
        await Assert.ThrowsAsync<AntiforgeryValidationException>(() => antiforgery.ValidateRequestAsync(Post("wrong")));
    }

    [Fact]
    public async Task Cookie_ReturnsStatusCodesForApiRequestsAndKeepsRedirectsForPages()
    {
        var options = new CookieAuthenticationOptions();
        ApiSecurity.ConfigureCookie(options);
        var scheme = new AuthenticationScheme("Identity.Application", null, typeof(CookieAuthenticationHandler));

        var api = new DefaultHttpContext();
        api.Request.Path = "/api/bookings";
        await options.Events.OnRedirectToLogin(
            new RedirectContext<CookieAuthenticationOptions>(api, scheme, options, new AuthenticationProperties(), "/Account/Login"));
        Assert.Equal(401, api.Response.StatusCode);

        var apiDenied = new DefaultHttpContext();
        apiDenied.Request.Path = "/api/bookings";
        await options.Events.OnRedirectToAccessDenied(
            new RedirectContext<CookieAuthenticationOptions>(apiDenied, scheme, options, new AuthenticationProperties(), "/denied"));
        Assert.Equal(403, apiDenied.Response.StatusCode);

        var page = new DefaultHttpContext();
        page.Request.Path = "/Bookings/Mine";
        await options.Events.OnRedirectToLogin(
            new RedirectContext<CookieAuthenticationOptions>(page, scheme, options, new AuthenticationProperties(), "/Account/Login"));
        Assert.Equal(302, page.Response.StatusCode);
    }

    [Fact]
    public async Task RateLimitRejection_WritesJsonForApiRequestsAndNothingForPages()
    {
        var api = new DefaultHttpContext();
        api.Request.Path = "/api/availability/search";
        api.Response.Body = new MemoryStream();
        await AvailabilitySearchRateLimitPolicy.WriteApiRejection(
            new OnRejectedContext { HttpContext = api, Lease = null! },
            default);
        Assert.Equal(429, api.Response.StatusCode);
        api.Response.Body.Position = 0;
        var error = await JsonSerializer.DeserializeAsync<ApiError>(
            api.Response.Body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("rate_limited", error!.Code);

        var page = new DefaultHttpContext();
        page.Request.Path = "/Home/Search";
        page.Response.Body = new MemoryStream();
        await AvailabilitySearchRateLimitPolicy.WriteApiRejection(
            new OnRejectedContext { HttpContext = page, Lease = null! },
            default);
        Assert.Equal(0, page.Response.Body.Length);
    }

    private static ServiceProvider CreateAntiforgeryProvider()
    {
        return new ServiceCollection()
            .AddLogging()
            .AddAntiforgery(ApiSecurity.ConfigureAntiforgery)
            .BuildServiceProvider();
    }

    private static Booking NewBooking(long id, string userId, DateTimeOffset startUtc)
    {
        return new Booking
        {
            Id = id,
            UserId = userId,
            StartUtc = startUtc,
            CourtId = 1,
            Court = new Court { Id = 1, Number = 1 }
        };
    }

    private static AvailabilityService CreateAvailability(params Booking[] occupied)
    {
        return new AvailabilityService(new FakeStore { Bookings = [.. occupied] }, new FixedTimeProvider(NowUtc));
    }

    private static AvailabilitySearchService CreateSearch(
        AvailabilityService availability,
        AvailabilityRequestInterpretation interpretation)
    {
        return new AvailabilitySearchService(
            new StubInterpreter(interpretation),
            availability,
            new FixedTimeProvider(NowUtc),
            NullLogger<AvailabilitySearchService>.Instance);
    }

    private static BookingsApiController CreateBookings(FakeStore store, string? userId)
    {
        var timeProvider = new FixedTimeProvider(NowUtc);
        var service = new BookingService(new AvailabilityService(store, timeProvider), store, timeProvider);
        var claims = userId is null ? [] : new[] { new Claim(ClaimTypes.NameIdentifier, userId) };
        return new BookingsApiController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))
                }
            }
        };
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StubInterpreter(AvailabilityRequestInterpretation interpretation) : IAvailabilityRequestInterpreter
    {
        public Task<AvailabilityRequestInterpretation> InterpretAsync(
            string request,
            DateOnly singaporeToday,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(interpretation);
        }
    }

    private sealed class FakeStore : IBookingStore, IBookingAvailabilityReader
    {
        public List<Booking> Bookings { get; set; } = [];

        public BookingWriteResult CreateResult { get; set; } = BookingWriteResult.Created;

        public BookingCancellationWriteResult CancelResult { get; set; } = BookingCancellationWriteResult.Cancelled;

        public string? CreatedUserId { get; private set; }

        public DateTimeOffset? CreatedStartUtc { get; private set; }

        public string? CancelledUserId { get; private set; }

        public long CancelledBookingId { get; private set; }

        public Task<BookingWriteResult> CreateAsync(
            string userId,
            IReadOnlyCollection<int> courtNumbers,
            DateTimeOffset startUtc,
            int durationHours,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            CreatedUserId = userId;
            CreatedStartUtc = startUtc;
            return Task.FromResult(CreateResult);
        }

        public Task<IReadOnlyCollection<Booking>> GetForUserAsync(string userId, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyCollection<Booking>>(Bookings.Where(booking => booking.UserId == userId).ToList());
        }

        public Task<BookingCancellationWriteResult> CancelAsync(
            string userId,
            long bookingId,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            CancelledUserId = userId;
            CancelledBookingId = bookingId;
            return Task.FromResult(CancelResult);
        }

        public Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyCollection<Booking>>(
                Bookings.Where(booking => booking.StartUtc >= startUtc && booking.StartUtc < endUtc).ToList());
        }
    }
}
