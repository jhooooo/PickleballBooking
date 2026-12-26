namespace PickleballBooking.Web.Domain;

public sealed class Court
{
    public int Id { get; set; }

    public int Number { get; set; }

    public string Name { get; set; } = string.Empty;
}
