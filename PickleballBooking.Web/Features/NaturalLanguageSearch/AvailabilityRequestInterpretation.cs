namespace PickleballBooking.Web.Features.NaturalLanguageSearch;

public sealed record AvailabilityRequestInterpretation(DateOnly? Date, int? StartHour, int? EndHour);
