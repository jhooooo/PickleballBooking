using Microsoft.AspNetCore.Identity;

namespace PickleballBooking.Web.Domain;

public sealed class Booking
{
    public long Id { get; set; }

    public long? ParentBookingId { get; set; }

    public int CourtId { get; set; }

    public Court Court { get; set; } = null!;

    public string UserId { get; set; } = string.Empty;

    public IdentityUser User { get; set; } = null!;

    public DateTimeOffset StartUtc { get; set; }

    public DateTimeOffset? CancelledUtc { get; set; }
}
