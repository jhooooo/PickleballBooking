namespace PickleballBooking.Web.Api;

public static class SingaporeTime
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    public static DateOnly Today(TimeProvider timeProvider)
    {
        return DateOnly.FromDateTime(timeProvider.GetUtcNow().ToOffset(Offset).DateTime);
    }
}
