namespace PickleballBooking.Web.Features.Availability;

public sealed record AvailableSlot(
    int CourtNumber,
    DateTimeOffset StartLocal,
    decimal PriceSgd);
