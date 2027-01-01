using PickleballBooking.Web.Features.Availability;

namespace PickleballBooking.Web.Api;

public static class AvailabilityResponseFactory
{
    public static AvailabilityResponse Create(
        DateOnly selectedDate,
        IReadOnlyCollection<AvailableSlot> slots,
        TimeProvider timeProvider)
    {
        var today = SingaporeTime.Today(timeProvider);
        return new AvailabilityResponse(
            selectedDate,
            today,
            today.AddDays(14),
            slots.Select(ToResponse).ToList());
    }

    public static SlotResponse ToResponse(AvailableSlot slot)
    {
        return new SlotResponse(slot.CourtNumber, slot.StartLocal, slot.StartLocal.Hour, slot.PriceSgd);
    }
}
