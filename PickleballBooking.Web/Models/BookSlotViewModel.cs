using System.ComponentModel.DataAnnotations;

namespace PickleballBooking.Web.Models;

public sealed class BookSlotViewModel
{
    public DateOnly Date { get; set; }

    [Range(1, 3)]
    public int CourtNumber { get; set; }

    [Range(7, 22)]
    public int StartHour { get; set; }
}
