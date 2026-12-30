using System.ComponentModel.DataAnnotations;

namespace PickleballBooking.Web.Api;

public sealed record ApiError(string Code, string Message);

public sealed record SessionResponse(
    bool IsAuthenticated,
    string? Email,
    string AntiforgeryHeaderName,
    string AntiforgeryToken,
    DateOnly Today,
    DateOnly MaxDate);

public sealed record SlotResponse(int CourtNumber, DateTimeOffset StartLocal, int StartHour, decimal PriceSgd);

public sealed record AvailabilityResponse(
    DateOnly Date,
    DateOnly MinDate,
    DateOnly MaxDate,
    IReadOnlyCollection<SlotResponse> Slots);

public sealed class SearchRequest
{
    [Required]
    [StringLength(500)]
    public string? Request { get; set; }
}

public sealed record SearchResponse(
    DateOnly? Date,
    int? StartHour,
    int? EndHour,
    string? DisplayRange,
    string Message,
    IReadOnlyCollection<SlotResponse> Slots);

public sealed class CreateBookingRequest
{
    public DateOnly Date { get; set; }

    [Range(1, 3)]
    public int CourtNumber { get; set; }

    [Range(7, 22)]
    public int StartHour { get; set; }
}

public sealed record BookingResponse(
    long Id,
    int CourtNumber,
    DateTimeOffset StartLocal,
    decimal PriceSgd,
    bool CanCancel);

public sealed record MessageResponse(string Message);
