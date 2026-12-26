using PickleballBooking.Web.Models;

namespace PickleballBooking.Tests;

public sealed class HomeViewModelTests
{
    [Theory]
    [InlineData(7, 12)]
    [InlineData(12, 18)]
    [InlineData(18, 21)]
    [InlineData(19, 23)]
    [InlineData(19, 20)]
    public void VisibleHours_InSearchModeOnlyIncludesHoursInHalfOpenRange(int startHour, int endHour)
    {
        var model = new HomeViewModel
        {
            IsSearchMode = true,
            SearchStartHour = startHour,
            SearchEndHour = endHour
        };

        Assert.Equal(Enumerable.Range(startHour, endHour - startHour), model.VisibleHours);
    }

    [Fact]
    public void VisibleHours_WithoutSearchTimeIncludesTheFullOperatingDay()
    {
        var model = new HomeViewModel
        {
            IsSearchMode = true,
            SelectedDate = new DateOnly(2026, 12, 27),
            MinDate = new DateOnly(2026, 12, 26)
        };

        Assert.Equal(Enumerable.Range(7, 16), model.VisibleHours);
    }
}
