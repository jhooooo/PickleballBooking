using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Web.Features.Bookings;

public sealed record BookingRules(int MaxCourts = 2, int MaxHours = 3)
{
    private const int DailySlotCount = 16;

    public static BookingRules Read(IConfiguration configuration)
    {
        var defaults = new BookingRules();
        var rules = new BookingRules(
            configuration.GetValue("BookingRules:MaxCourts", defaults.MaxCourts),
            configuration.GetValue("BookingRules:MaxHours", defaults.MaxHours));

        if (rules.MaxCourts is < 1 or > AvailabilityService.CourtCount)
        {
            throw new InvalidOperationException(
                $"BookingRules:MaxCourts must be from 1 to {AvailabilityService.CourtCount}.");
        }

        if (rules.MaxHours is < 1 or > DailySlotCount)
        {
            throw new InvalidOperationException($"BookingRules:MaxHours must be from 1 to {DailySlotCount}.");
        }

        return rules;
    }
}
