using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Data;
using PickleballBooking.Web.Domain;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Features.Mcp;
using PickleballBooking.Web.Features.NaturalLanguageSearch;

namespace PickleballBooking.Tests;

// Requests go through the real ASP.NET Core pipeline; only storage, the clock, sign-in and Gemini are faked.
public sealed class ApiPipelineTests
{
    private static readonly DateTimeOffset NowUtc = new(2026, 12, 26, 17, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Friday = new(2027, 1, 8);

    [Fact]
    public void ConfiguredBookingDatabase_UsesRetryingExecutionStrategy()
    {
        using var factory = new TestFactory();
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookingDbContext>();

        Assert.True(dbContext.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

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
    public async Task SignedIn_CanSubmitTwoCourtsAndRejectsDuplicateCourts()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient("user-a");
        var token = await GetToken(client);
        client.DefaultRequestHeaders.Add(ApiSecurity.AntiforgeryHeaderName, token);

        var response = await client.PostAsJsonAsync("/api/bookings", new
        {
            date = "2027-01-08", courtNumbers = new[] { 1, 2 }, startHour = 16
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([1, 2], factory.Store.CreatedCourtNumbers);
        Assert.Equal(1, factory.Store.CreatedDurationHours);

        var threeHours = await client.PostAsJsonAsync("/api/bookings", new
        {
            date = "2027-01-08", courtNumbers = new[] { 1, 2 }, startHour = 15, durationHours = 3
        });
        Assert.Equal(HttpStatusCode.Created, threeHours.StatusCode);
        Assert.Equal(3, factory.Store.CreatedDurationHours);

        var tooLong = await client.PostAsJsonAsync("/api/bookings", new
        {
            date = "2027-01-08", courtNumber = 1, startHour = 15, durationHours = 4
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

        var invalid = await client.PostAsJsonAsync("/api/bookings", new
        {
            date = "2027-01-08", courtNumbers = new[] { 1, 1 }, startHour = 16
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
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

        var page = await client.GetAsync("/Home/RateLimitNotice?statusCode=429");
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

    [Fact]
    public async Task Mcp_ListsOnlyGetFreeSlotsAndReturnsApiAvailabilityWithoutBookerDetails()
    {
        using var factory = new TestFactory();
        factory.Store.Bookings.Add(NewBooking(7, "private-user-id"));
        using var httpClient = factory.CreateTestClient();
        await using var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(httpClient.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp
            },
            httpClient);
        await using var mcpClient = await McpClient.CreateAsync(
            transport,
            cancellationToken: CancellationToken.None);

        var tools = await mcpClient.ListToolsAsync(cancellationToken: CancellationToken.None);

        var tool = Assert.Single(tools);
        Assert.Equal("get_free_slots", tool.Name);
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);

        var result = await mcpClient.CallToolAsync(
            "get_free_slots",
            new Dictionary<string, object?> { ["date"] = Friday.ToString("yyyy-MM-dd") },
            cancellationToken: CancellationToken.None);
        var apiBody = await httpClient.GetStringAsync(
            $"/api/availability?date={Friday:yyyy-MM-dd}");

        Assert.NotEqual(true, result.IsError);
        var structured = Assert.NotNull(result.StructuredContent);
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(structured.GetRawText()),
            JsonNode.Parse(apiBody)));
        Assert.DoesNotContain("private-user-id", structured.GetRawText(), StringComparison.Ordinal);

        var apiAvailability = JsonSerializer.Deserialize<AvailabilityResponse>(
            apiBody,
            JsonSerializerOptions.Web)!;
        Assert.DoesNotContain(apiAvailability.Slots, slot => slot.CourtNumber == 1 && slot.StartHour == 16);
    }

    [Fact]
    public async Task McpAccount_RequiresBearerAndAdvertisesProtectedResourceMetadata()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient();
        client.BaseAddress = new Uri("https://booking.test/");
        using var request = McpListToolsRequest(1, "/mcp/account");

        using var response = await client.SendAsync(request);

        Assert.True(
            response.StatusCode == HttpStatusCode.Unauthorized,
            await response.Content.ReadAsStringAsync());
        Assert.Contains(
            response.Headers.WwwAuthenticate,
            header => header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
                && header.Parameter?.Contains(
                    "https://booking.test/.well-known/oauth-protected-resource/mcp/account",
                    StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task McpAccount_DoesNotAcceptWebsiteIdentityCookie()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient();
        client.BaseAddress = new Uri("https://booking.test/");
        var cookieOptions = factory.Services
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "user-a")],
                IdentityConstants.ApplicationScheme)),
            IdentityConstants.ApplicationScheme);
        var protectedTicket = cookieOptions.TicketDataFormat!.Protect(ticket);
        var cookieName = cookieOptions.Cookie.Name
            ?? CookieAuthenticationDefaults.CookiePrefix + IdentityConstants.ApplicationScheme;
        client.DefaultRequestHeaders.Add("Cookie", $"{cookieName}={protectedTicket}");

        using var request = McpListToolsRequest(1, "/mcp/account");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task McpAccount_RequiresBookingsReadScope()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient();
        client.BaseAddress = new Uri("https://booking.test/");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", "wrong-scope");
        using var request = McpListToolsRequest(1, "/mcp/account");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task McpAccount_ReturnsOnlyTheBearerUsersBookings()
    {
        using var factory = new TestFactory();
        factory.Store.Bookings.Add(NewBooking(7, "user-a"));
        factory.Store.Bookings.Add(NewBooking(8, "user-b"));
        var secondCourt = NewBooking(9, "user-a");
        secondCourt.ParentBookingId = 7;
        secondCourt.CourtId = 2;
        secondCourt.Court = new Court { Id = 2, Number = 2 };
        factory.Store.Bookings.Add(secondCourt);
        using var httpClient = factory.CreateTestClient();
        httpClient.BaseAddress = new Uri("https://booking.test/");
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", "user-a");
        await using var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(httpClient.BaseAddress!, "/mcp/account"),
                TransportMode = HttpTransportMode.StreamableHttp
            },
            httpClient);
        await using var mcpClient = await McpClient.CreateAsync(
            transport,
            cancellationToken: CancellationToken.None);

        var tool = Assert.Single(await mcpClient.ListToolsAsync(cancellationToken: CancellationToken.None));
        Assert.Equal("get_my_bookings", tool.Name);
        var result = await mcpClient.CallToolAsync(
            "get_my_bookings",
            new Dictionary<string, object?>(),
            cancellationToken: CancellationToken.None);

        Assert.NotEqual(true, result.IsError);
        var bookings = JsonSerializer.Deserialize<List<BookingResponse>>(
            result.StructuredContent!.Value.GetRawText(),
            JsonSerializerOptions.Web);
        var booking = Assert.Single(bookings!);
        Assert.Equal(7L, booking.Id);
        Assert.Equal([1, 2], booking.CourtNumbers);
        Assert.Equal(120m, booking.PriceSgd);
    }

    [Fact]
    public async Task OAuthMetadata_ListsOfflineAccessOnlyAtAuthorizationServer()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient();
        client.BaseAddress = new Uri("https://booking.test/");

        var authorizationMetadata = await client.GetFromJsonAsync<JsonObject>(
            "/.well-known/openid-configuration");
        var protectedResourceMetadata = await client.GetFromJsonAsync<JsonObject>(
            "/.well-known/oauth-protected-resource/mcp/account");

        Assert.Contains(
            "offline_access",
            authorizationMetadata!["scopes_supported"]!.AsArray().Select(scope => scope!.GetValue<string>()));
        Assert.Contains(
            "bookings.read",
            authorizationMetadata["scopes_supported"]!.AsArray().Select(scope => scope!.GetValue<string>()));
        Assert.Equal(
            ["bookings.read"],
            protectedResourceMetadata!["scopes_supported"]!.AsArray()
                .Select(scope => scope!.GetValue<string>())
                .ToArray());
    }

    [Theory]
    [InlineData("January 8, 2027", "yyyy-MM-dd")]
    [InlineData("2027-01-11", "today through 14 days ahead")]
    public async Task Mcp_BadDateReturnsReadableNonHtmlToolError(string date, string expectedMessage)
    {
        using var factory = new TestFactory();
        var recorder = new RecordingHandler { InnerHandler = factory.Server.CreateHandler() };
        using var httpClient = new HttpClient(recorder)
        {
            BaseAddress = new Uri("http://localhost")
        };
        await using var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(httpClient.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp
            },
            httpClient);
        await using var mcpClient = await McpClient.CreateAsync(
            transport,
            cancellationToken: CancellationToken.None);

        var result = await mcpClient.CallToolAsync(
            "get_free_slots",
            new Dictionary<string, object?> { ["date"] = date },
            cancellationToken: CancellationToken.None);

        Assert.True(result.IsError);
        var text = Assert.Single(result.Content.OfType<TextContentBlock>()).Text;
        Assert.Contains(expectedMessage, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            recorder.MediaTypes,
            mediaType => string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Mcp_61stRequestReturnsNonHtml429()
    {
        using var factory = new TestFactory();
        using var client = factory.CreateTestClient();

        for (var requestNumber = 1; requestNumber <= 60; requestNumber++)
        {
            using var request = McpListToolsRequest(requestNumber);
            using var allowed = await client.SendAsync(request);
            Assert.True(
                allowed.StatusCode == HttpStatusCode.OK,
                $"Request {requestNumber}: {(int)allowed.StatusCode} {await allowed.Content.ReadAsStringAsync()}");
        }

        using var limitedRequest = McpListToolsRequest(61);
        using var limited = await client.SendAsync(limitedRequest);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotEqual("text/html", limited.Content.Headers.ContentType?.MediaType);
        var error = await limited.Content.ReadFromJsonAsync<ApiError>();
        Assert.Equal("rate_limited", error!.Code);
    }

    [Fact]
    public async Task Mcp_IsNotRegisteredWithoutDatabaseConnectionString()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Booking", string.Empty));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        using var request = McpListToolsRequest(1);

        using var response = await client.SendAsync(request);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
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

    private static HttpRequestMessage McpListToolsRequest(int id, string path = "/mcp")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new
            {
                jsonrpc = "2.0",
                id,
                method = "tools/list",
                @params = new
                {
                    _meta = new Dictionary<string, object>
                    {
                        ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28",
                        ["io.modelcontextprotocol/clientCapabilities"] = new { }
                    }
                }
            })
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", "tools/list");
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
            builder.UseEnvironment("Testing");
            builder.UseSetting("McpOAuth:Issuer", "https://booking.test/");
            builder.UseSetting("McpOAuth:Resource", "https://booking.test/mcp/account");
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
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                services.AddAuthentication()
                    .AddScheme<AuthenticationSchemeOptions, TestMcpBearerHandler>(
                        TestMcpBearerHandler.SchemeName,
                        _ => { });
                services.PostConfigure<PolicySchemeOptions>(
                    McpOAuthConfiguration.BearerScheme,
                    options => options.ForwardDefault = TestMcpBearerHandler.SchemeName);
                services.PostConfigure<AuthenticationOptions>(options =>
                    options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName);
            });
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingHandler : DelegatingHandler
    {
        public List<string?> MediaTypes { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            MediaTypes.Add(response.Content.Headers.ContentType?.MediaType);
            return response;
        }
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
        public const string SchemeName = "Test";
        public const string UserHeader = "X-Test-User";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var userId) || string.IsNullOrEmpty(userId))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], SchemeName);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }

    private sealed class TestMcpBearerHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestMcpBearer";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var authorization = Request.Headers.Authorization.ToString();
            if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var userId = authorization["Bearer ".Length..];
            var scope = string.Equals(userId, "wrong-scope", StringComparison.Ordinal)
                ? "availability.read"
                : McpOAuthConfiguration.ApiScope;
            var identity = new ClaimsIdentity(
                [
                    new Claim("sub", string.Equals(userId, "wrong-scope", StringComparison.Ordinal) ? "user-a" : userId),
                    new Claim("scope", scope)
                ],
                SchemeName);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }

    private sealed class FakeStore : IBookingStore, IBookingAvailabilityReader
    {
        public List<Booking> Bookings { get; } = [];

        public bool FailReads { get; set; }

        public string? CreatedUserId { get; private set; }

        public IReadOnlyCollection<int> CreatedCourtNumbers { get; private set; } = [];

        public int CreatedDurationHours { get; private set; }

        public DateTimeOffset? CreatedStartUtc { get; private set; }

        public Task<BookingWriteResult> CreateAsync(
            string userId,
            IReadOnlyCollection<int> courtNumbers,
            DateTimeOffset startUtc,
            int durationHours,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
        {
            CreatedUserId = userId;
            CreatedCourtNumbers = courtNumbers.ToArray();
            CreatedDurationHours = durationHours;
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
