using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Features.NaturalLanguageSearch;

namespace PickleballBooking.Tests;

// Requests go through the real ASP.NET Core pipeline; only storage, the clock, sign-in and Gemini are faked.
public sealed class ApiPipelineTests
{
    private static readonly DateTimeOffset NowUtc = new(2026, 12, 26, 17, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Friday = new(2027, 1, 8);

    [Fact]
    public async Task SignedOut_BookingsApiReturns401InsteadOfARedirect()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient();

        var api = await client.GetAsync("/api/bookings");
        var page = await client.GetAsync("/Bookings/Mine");

        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
        Assert.Null(api.Headers.Location);
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Contains("/Account/Login", page.Headers.Location!.ToString());
    }

    [Fact]
    public async Task SignedIn_MyBookingsRendersReactShell()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient("user-a");

        var page = await client.GetAsync("/Bookings/Mine");

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("<div id=\"root\">", await page.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SignedIn_PostWithMissingOrWrongTokenIsRejectedAndNothingIsBooked(bool sendWrongToken)
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient("user-a");
        await GetToken(client);

        using var request = BookingRequest();
        if (sendWrongToken)
        {
            request.Headers.Add(ApiSecurity.AntiforgeryHeaderName, "wrong-token");
        }

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(factory.Store.CreatedUserId);
    }

    [Fact]
    public async Task SignedIn_PostWithTheSessionTokenIsAcceptedForTheSignedInUser()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient("user-a");
        var token = await GetToken(client);

        using var request = BookingRequest();
        request.Headers.Add(ApiSecurity.AntiforgeryHeaderName, token);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("user-a", factory.Store.CreatedUserId);
        Assert.Equal(new DateTimeOffset(2027, 1, 8, 8, 0, 0, TimeSpan.Zero), factory.Store.CreatedStartUtc);
    }

    [Fact]
    public async Task User_CannotCancelAnotherUsersBooking()
    {
        using var factory = new TestFactory();
        factory.Store.Bookings.Add(NewBooking(7, "user-b"));
        using var client = factory.CreateTestClient("user-a");
        var token = await GetToken(client);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/bookings/7/cancel");
        request.Headers.Add(ApiSecurity.AntiforgeryHeaderName, token);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(factory.Store.Bookings, booking => booking.Id == 7 && booking.CancelledUtc is null);

        var mine = await client.GetFromJsonAsync<List<BookingResponse>>("/api/bookings");
        Assert.Empty(mine!);
    }

    [Fact]
    public async Task OwnerCanCancelTheirOwnBooking()
    {
        using var factory = new TestFactory();
        factory.Store.Bookings.Add(NewBooking(7, "user-a"));
        using var client = factory.CreateTestClient("user-a");
        var token = await GetToken(client);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/bookings/7/cancel");
        request.Headers.Add(ApiSecurity.AntiforgeryHeaderName, token);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(factory.Store.Bookings.Single().CancelledUtc);
    }

    [Fact]
    public async Task AiSearchOverTheLimit_ReturnsJson429OnApiAndTheFriendlyNoticeOnThePage()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient();
        var token = await GetToken(client);

        for (var attempt = 1; attempt <= 10; attempt++)
        {
            using var allowed = SearchRequest(token);
            var ok = await client.SendAsync(allowed);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var limited = SearchRequest(token);
        var api = await client.SendAsync(limited);
        Assert.Equal(HttpStatusCode.TooManyRequests, api.StatusCode);
        Assert.Equal("application/json", api.Content.Headers.ContentType?.MediaType);
        var error = await api.Content.ReadFromJsonAsync<ApiError>();
        Assert.Equal("rate_limited", error!.Code);

        // The limit is shared, so the normal page is limited as well.
        var page = await client.PostAsync("/Home/Search", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["searchRequest"] = "tomorrow 7pm"
        }));
        Assert.Equal(HttpStatusCode.TooManyRequests, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        Assert.Contains("AI search limit", await page.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnhandledErrorsOnApiReturnJsonWithoutDetails()
    {
        using var factory = new TestFactory();
        factory.Store.FailReads = true;
        using var client = factory.CreateTestClient("user-a");

        var response = await client.GetAsync("/api/bookings");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("server_error", body);
        Assert.DoesNotContain("boom", body);
    }

    private static async Task<string> GetToken(HttpClient client)
    {
        var session = await client.GetFromJsonAsync<SessionResponse>("/api/session");
        return session!.AntiforgeryToken;
    }

    private static HttpRequestMessage BookingRequest()
    {
        return new HttpRequestMessage(HttpMethod.Post, "/api/bookings")
        {
            Content = JsonContent.Create(new { date = "2027-01-08", courtNumber = 2, startHour = 16 })
        };
    }

    private static HttpRequestMessage SearchRequest(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/availability/search")
        {
            Content = JsonContent.Create(new { request = "friday afternoon" })
        };
        request.Headers.Add(ApiSecurity.AntiforgeryHeaderName, token);
        return request;
    }

    private static Booking NewBooking(long id, string userId)
    {
        return new Booking
        {
            Id = id,
            UserId = userId,
            CourtId = 1,
            Court = new Court { Id = 1, Number = 1 },
            StartUtc = new DateTimeOffset(2027, 1, 8, 8, 0, 0, TimeSpan.Zero)
        };
    }

    private sealed class TestFactory : WebApplicationFactory<Program>
    {
        public FakeStore Store { get; } = new();

        public HttpClient CreateTestClient(string? userId = null)
        {
            var client = CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true
            });
            if (userId is not null)
            {
                client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, userId);
            }

            return client;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // The connection string only turns on the database-backed services; the fakes below replace storage.
            builder.UseSetting("ConnectionStrings:Booking", "Server=127.0.0.1,1;Database=unused;Connect Timeout=1");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTimeProvider(NowUtc));
                services.RemoveAll<IBookingStore>();
                services.RemoveAll<IBookingAvailabilityReader>();
                services.AddSingleton<IBookingStore>(Store);
                services.AddSingleton<IBookingAvailabilityReader>(Store);

                services.AddSingleton<IAvailabilityRequestInterpreter>(new FakeGemini());
                services.AddScoped<AvailabilitySearchService>();

                services.AddAuthentication()
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Scheme, _ => { });
                services.PostConfigure<AuthenticationOptions>(options =>
                    options.DefaultAuthenticateScheme = TestAuthHandler.Scheme);
            });
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeGemini : IAvailabilityRequestInterpreter
    {
        public Task<AvailabilityRequestInterpretation> InterpretAsync(
            string request,
            DateOnly singaporeToday,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new AvailabilityRequestInterpretation(Friday, 15, 17));
        }
    }

    // Signs in as the user named in the test header; without the header the request stays signed out.
    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Scheme = "Test";
        public const string UserHeader = "X-Test-User";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var userId) || string.IsNullOrEmpty(userId))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], Scheme);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
        }
    }

    private sealed class FakeStore : IBookingStore, IBookingAvailabilityReader
    {
        public List<Booking> Bookings { get; } = [];

        public bool FailReads { get; set; }

        public string? CreatedUserId { get; private set; }

        public DateTimeOffset? CreatedStartUtc { get; private set; }

        public Task<BookingWriteResult> CreateAsync(
            string userId,
            int courtNumber,
            DateTimeOffset startUtc,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            CreatedUserId = userId;
            CreatedStartUtc = startUtc;
            return Task.FromResult(BookingWriteResult.Created);
        }

        public Task<IReadOnlyCollection<Booking>> GetForUserAsync(string userId, CancellationToken cancellationToken)
        {
            if (FailReads)
            {
                throw new InvalidOperationException("boom");
            }

            return Task.FromResult<IReadOnlyCollection<Booking>>(
                Bookings.Where(booking => booking.UserId == userId && booking.CancelledUtc is null).ToList());
        }

        public Task<BookingCancellationWriteResult> CancelAsync(
            string userId,
            long bookingId,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            var booking = Bookings.SingleOrDefault(item =>
                item.Id == bookingId && item.UserId == userId && item.CancelledUtc is null);
            if (booking is null)
            {
                return Task.FromResult(BookingCancellationWriteResult.NotFound);
            }

            booking.CancelledUtc = nowUtc;
            return Task.FromResult(BookingCancellationWriteResult.Cancelled);
        }

        public Task<IReadOnlyCollection<Booking>> GetActiveBookingsAsync(
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyCollection<Booking>>(
                Bookings.Where(booking => booking.CancelledUtc is null
                    && booking.StartUtc >= startUtc
                    && booking.StartUtc < endUtc).ToList());
        }
    }
}
