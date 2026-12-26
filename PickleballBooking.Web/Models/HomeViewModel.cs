using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Web.Models;

public sealed class HomeViewModel
{
    public DateOnly SelectedDate { get; init; }

    public DateOnly MinDate { get; init; }

    public DateOnly MaxDate { get; init; }

    public IReadOnlyCollection<AvailableSlot> Slots { get; set; } = [];

    public string? Notice { get; set; }

    public string? BookingMessage { get; init; }

    public string? BookingError { get; init; }

    public bool CanBook { get; init; }
}