using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using PickleballBooking.Web.Data;
using PickleballBooking.Web.Features.Availability;
using PickleballBooking.Web.Features.Bookings;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddSingleton(TimeProvider.System);

var bookingConnectionString = builder.Configuration.GetConnectionString("Booking");
if (!string.IsNullOrWhiteSpace(bookingConnectionString))
{
    builder.Services.AddDbContext<BookingDbContext>(options => options.UseSqlServer(bookingConnectionString));
    builder.Services.AddScoped<IBookingAvailabilityReader, EFBookingAvailabilityReader>();
    builder.Services.AddScoped<AvailabilityService>();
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

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();
