namespace PickleballBooking.Web.Models;

public sealed class MyBookingsViewModel
{
    public IReadOnlyCollection<MyBookingItem> Bookings { get; init; } = [];
}

public sealed record MyBookingItem(
    long BookingId,
    int CourtNumber,
    DateTimeOffset StartLocal,
    decimal PriceSgd);
