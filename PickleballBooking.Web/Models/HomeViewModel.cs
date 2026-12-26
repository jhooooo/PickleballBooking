using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Web.Models;

public sealed class HomeViewModel
{
    public DateOnly SelectedDate { get; set; }

    public DateOnly MinDate { get; init; }

    public DateOnly MaxDate { get; init; }

    public IReadOnlyCollection<AvailableSlot> Slots { get; set; } = [];

    public string? Notice { get; set; }

    public string? BookingMessage { get; init; }

    public string? BookingError { get; init; }

    public bool CanBook { get; init; }

    public string? SearchRequest { get; set; }

    public string? SearchMessage { get; set; }

    public string? SearchRange { get; set; }

    public int? SearchStartHour { get; set; }

    public int? SearchEndHour { get; set; }

    public string? SearchError { get; set; }

    public bool IsSearchMode { get; set; }

    public IEnumerable<int> VisibleHours
    {
        get
        {
            if (IsSearchMode && SearchStartHour is { } startHour && SearchEndHour is { } endHour)
            {
                return Enumerable.Range(startHour, endHour - startHour);
            }

            var firstVisibleHour = SelectedDate == MinDate && Slots.Count > 0
                ? Slots.Min(slot => slot.StartLocal.Hour)
                : 7;

            return Enumerable.Range(firstVisibleHour, 23 - firstVisibleHour);
        }
    }
}