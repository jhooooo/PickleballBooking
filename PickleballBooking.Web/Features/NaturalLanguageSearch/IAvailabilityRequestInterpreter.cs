namespace PickleballBooking.Web.Features.NaturalLanguageSearch;

public interface IAvailabilityRequestInterpreter
{
    Task<AvailabilityRequestInterpretation> InterpretAsync(
        string request,
        DateOnly singaporeToday,
        CancellationToken cancellationToken);
}
