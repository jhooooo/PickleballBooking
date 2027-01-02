using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;
using ModelContextProtocol.AspNetCore;
using PickleballBooking.Web.Api;
using PickleballBooking.Web.Data;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Features.Frontend;
using PickleballBooking.Web.Features.Mcp;
using PickleballBooking.Web.Features.NaturalLanguageSearch;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddAntiforgery(ApiSecurity.ConfigureAntiforgery);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<FrontendAssetResolver>();
builder.Services.AddSingleton(BookingRules.Read(builder.Configuration));
var searchLimitShared = builder.Configuration.GetValue("AiSearch:SharedAcrossVisitors", true);

builder.Services.AddRateLimiter(options =>
{
    AvailabilitySearchRateLimitPolicy.Configure(options, searchLimitShared);
    McpRateLimitPolicy.Configure(options);
});

var bookingConnectionString = builder.Configuration.GetConnectionString("Booking");
if (!string.IsNullOrWhiteSpace(bookingConnectionString))
{
    var oauthUrls = McpOAuthConfiguration.ReadUrls(
        builder.Configuration,
        requireHttps: builder.Environment.IsProduction());
    var oauthCertificates = builder.Environment.IsProduction()
        ? McpOAuthCertificates.LoadProduction(builder.Configuration)
        : null;
    if (oauthCertificates is not null)
    {
        builder.Services.AddSingleton(oauthCertificates);
    }

    builder.Services.AddDbContext<BookingDbContext>(options =>
    {
        options.UseSqlServer(bookingConnectionString, sql =>
            sql.EnableRetryOnFailure(maxRetryCount: 10, maxRetryDelay: TimeSpan.FromSeconds(30), errorNumbersToAdd: null));
    });
    builder.Services.AddScoped<IBookingAvailabilityReader, EFBookingAvailabilityReader>();
    builder.Services.AddScoped<AvailabilityService>();
    builder.Services.AddNaturalLanguageSearch(
        builder.Configuration["Gemini:ApiKey"],
        builder.Configuration["Gemini:Model"]);
    builder.Services.AddScoped<IBookingStore, EFBookingStore>();
    builder.Services.AddScoped<BookingService>();
    builder.Services.AddMcpServer()
        .WithHttpTransport(options =>
        {
            options.SessionMode = HttpServerSessionMode.Stateless;
            options.ConfigureSessionOptions = (context, serverOptions, _) =>
            {
                var allowedToolName = context.Request.Path.Equals("/mcp/account", StringComparison.OrdinalIgnoreCase)
                    ? "get_my_bookings"
                    : context.Request.Path.Equals("/mcp", StringComparison.OrdinalIgnoreCase)
                        ? "get_free_slots"
                        : null;
                var tools = new ModelContextProtocol.Server.McpServerPrimitiveCollection<ModelContextProtocol.Server.McpServerTool>();
                if (allowedToolName is not null && serverOptions.ToolCollection is { } registeredTools)
                {
                    foreach (var tool in registeredTools)
                    {
                        if (string.Equals(tool.ProtocolTool.Name, allowedToolName, StringComparison.Ordinal))
                        {
                            tools.Add(tool);
                        }
                    }
                }

                serverOptions.ToolCollection = tools;
                return Task.CompletedTask;
            };
        })
        .WithTools<AvailabilityMcpTools>()
        .WithTools<MyBookingsMcpTools>();
    builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
        {
            options.User.RequireUniqueEmail = true;
        })
        .AddEntityFrameworkStores<BookingDbContext>()
        .AddDefaultTokenProviders();
    builder.Services.ConfigureApplicationCookie(ApiSecurity.ConfigureCookie);
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddSingleton(oauthUrls);

    builder.Services.AddOpenIddict()
        .AddCore(options =>
        {
            options.UseEntityFrameworkCore()
                .UseDbContext<BookingDbContext>();
        })
        .AddServer(options =>
        {
            options.SetIssuer(oauthUrls.Issuer)
                .SetConfigurationEndpointUris(
                    "/.well-known/openid-configuration",
                    "/.well-known/oauth-authorization-server")
                .SetJsonWebKeySetEndpointUris("/.well-known/jwks")
                .SetAuthorizationEndpointUris(McpOAuthConfiguration.AuthorizationEndpoint)
                .SetTokenEndpointUris(McpOAuthConfiguration.TokenEndpoint)
                .AllowAuthorizationCodeFlow()
                .AllowRefreshTokenFlow()
                .RequireProofKeyForCodeExchange()
                .RegisterScopes(
                    McpOAuthConfiguration.ApiScope,
                    OpenIddictConstants.Scopes.OfflineAccess)
                .SetAccessTokenLifetime(TimeSpan.FromMinutes(5))
                .SetRefreshTokenLifetime(TimeSpan.FromDays(30))
                .DisableSlidingRefreshTokenExpiration();

            if (oauthCertificates is null)
            {
                options.AddDevelopmentSigningCertificate()
                    .AddDevelopmentEncryptionCertificate();
            }
            else
            {
                foreach (var certificate in oauthCertificates.Signing)
                {
                    options.AddSigningCertificate(certificate);
                }

                foreach (var certificate in oauthCertificates.Encryption)
                {
                    options.AddEncryptionCertificate(certificate);
                }
            }

            var aspNetCore = options.UseAspNetCore()
                .EnableAuthorizationEndpointPassthrough()
                .EnableTokenEndpointPassthrough();

            if (!builder.Environment.IsProduction())
            {
                aspNetCore.DisableTransportSecurityRequirement();
            }
        })
        .AddValidation(options =>
        {
            options.SetIssuer(oauthUrls.Issuer);
            options.AddAudiences(oauthUrls.Resource.AbsoluteUri);
            options.UseLocalServer();
            options.EnableTokenEntryValidation();
            options.EnableAuthorizationEntryValidation();
            options.UseAspNetCore();
        });

    builder.Services.AddAuthorization(options =>
    {
        options.AddPolicy(McpOAuthConfiguration.AuthorizationPolicy, policy =>
        {
            policy.AddAuthenticationSchemes(
                McpOAuthConfiguration.BearerScheme,
                McpOAuthConfiguration.AuthenticationScheme);
            policy.RequireAuthenticatedUser();
            policy.RequireAssertion(context =>
                !string.IsNullOrWhiteSpace(context.User.FindFirst(OpenIddictConstants.Claims.Subject)?.Value)
                && context.User.FindAll(OpenIddictConstants.Claims.Scope)
                    .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    .Contains(McpOAuthConfiguration.ApiScope, StringComparer.Ordinal));
        });
    });

    builder.Services.AddAuthentication()
        .AddPolicyScheme(
            McpOAuthConfiguration.BearerScheme,
            "MCP OAuth bearer validation",
            options => options.ForwardDefault = McpOAuthConfiguration.ValidationScheme)
        .AddMcp(McpOAuthConfiguration.AuthenticationScheme, "MCP OAuth metadata", options =>
        {
            var resourceMetadataUri = new Uri(
                $"{oauthUrls.Resource.GetLeftPart(UriPartial.Authority)}/.well-known/oauth-protected-resource/mcp/account");
            options.ResourceMetadataUri = resourceMetadataUri;
            options.ResourceMetadata = new()
            {
                Resource = oauthUrls.Resource.AbsoluteUri,
                AuthorizationServers = { oauthUrls.Issuer.AbsoluteUri },
                ScopesSupported = [McpOAuthConfiguration.ApiScope]
            };
        });

    if (!builder.Environment.IsEnvironment("Testing"))
    {
        builder.Services.AddHostedService<McpOAuthClientSeeder>();
    }
}

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsProduction())
{
    app.Use(async (context, next) =>
    {
        context.Request.Scheme = Uri.UriSchemeHttps;
        await next();
    });
}

app.UseWhen(
    context => ApiSecurity.IsApiRequest(context.Request),
    api => api.UseExceptionHandler(handler => handler.Run(ApiSecurity.WriteServerError)));

if (!app.Environment.IsDevelopment())
{
    app.UseWhen(
        context => !ApiSecurity.IsApiRequest(context.Request),
        pages => pages.UseExceptionHandler("/Home/Error"));
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseWhen(
    context => !ApiSecurity.IsApiRequest(context.Request),
    pages => pages.UseStatusCodePagesWithReExecute("/Home/RateLimitNotice", "?statusCode={0}"));
app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapStaticAssets();

if (!string.IsNullOrWhiteSpace(bookingConnectionString))
{
    app.MapMcp("/mcp").RequireRateLimiting(McpRateLimitPolicy.Name);
    app.MapMcp(McpOAuthConfiguration.AccountResourcePath)
        .RequireAuthorization(McpOAuthConfiguration.AuthorizationPolicy)
        .RequireRateLimiting(McpOAuthConfiguration.AccountRateLimitPolicy);
}

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program;
