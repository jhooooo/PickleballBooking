using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Web.Features.NaturalLanguageSearch;

public sealed record AvailabilitySearchResult(
    DateOnly? Date,
    int? StartHour,
    int? EndHour,
    IReadOnlyCollection<AvailableSlot> Slots,
    string? DisplayRange,
    string? Message);
