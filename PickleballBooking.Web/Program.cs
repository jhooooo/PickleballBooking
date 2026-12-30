using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using PickleballBooking.Web.Data;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;
using PickleballBooking.Web.Features.NaturalLanguageSearch;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddSingleton(TimeProvider.System);
var searchLimitShared = builder.Configuration.GetValue("AiSearch:SharedAcrossVisitors", true);
builder.Services.AddRateLimiter(options => AvailabilitySearchRateLimitPolicy.Configure(options, searchLimitShared));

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
    builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
        {
            options.User.RequireUniqueEmail = true;
        })
        .AddEntityFrameworkStores<BookingDbContext>()
        .AddDefaultTokenProviders();
}

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Home/RateLimitNotice", "?statusCode={0}");
app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();
