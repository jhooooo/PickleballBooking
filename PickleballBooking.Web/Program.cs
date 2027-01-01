using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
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
var searchLimitShared = builder.Configuration.GetValue("AiSearch:SharedAcrossVisitors", true);
builder.Services.AddRateLimiter(options =>
{
    AvailabilitySearchRateLimitPolicy.Configure(options, searchLimitShared);
    McpRateLimitPolicy.Configure(options);
});

var bookingConnectionString = builder.Configuration.GetConnectionString("Booking");
if (!string.IsNullOrWhiteSpace(bookingConnectionString))
{
    builder.Services.AddDbContext<BookingDbContext>(options => options.UseSqlServer(bookingConnectionString));
    builder.Services.AddScoped<IBookingAvailabilityReader, EFBookingAvailabilityReader>();
    builder.Services.AddScoped<AvailabilityService>();
    builder.Services.AddNaturalLanguageSearch(
        builder.Configuration["Gemini:ApiKey"],
        builder.Configuration["Gemini:Model"]);
    builder.Services.AddScoped<IBookingStore, EFBookingStore>();
    builder.Services.AddScoped<BookingService>();
    builder.Services.AddMcpServer()
        .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
        .WithTools<AvailabilityMcpTools>();
    builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
        {
            options.User.RequireUniqueEmail = true;
        })
        .AddEntityFrameworkStores<BookingDbContext>()
        .AddDefaultTokenProviders();
    builder.Services.ConfigureApplicationCookie(ApiSecurity.ConfigureCookie);
}

var app = builder.Build();

// Configure the HTTP request pipeline.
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
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

if (!string.IsNullOrWhiteSpace(bookingConnectionString))
{
    app.MapMcp("/mcp").RequireRateLimiting(McpRateLimitPolicy.Name);
}

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program;
