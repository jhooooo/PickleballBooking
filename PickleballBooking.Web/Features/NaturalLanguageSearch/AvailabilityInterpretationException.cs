namespace PickleballBooking.Web.Features.NaturalLanguageSearch;

public sealed class AvailabilityInterpretationException(string message, Exception? innerException = null)
    : Exception(message, innerException);
