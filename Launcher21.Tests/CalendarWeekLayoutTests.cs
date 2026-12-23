using System.Globalization;
using Launcher21.Models.Calendar;

namespace Launcher21.Tests;

public class CalendarWeekLayoutTests
{
    [Theory]
    [InlineData("en-US", 2026, 2, 0)]
    [InlineData("de-DE", 2026, 2, 6)]
    [InlineData("en-GB", 2026, 2, 6)]
    [InlineData("en-US", 2026, 6, 1)]
    [InlineData("de-DE", 2026, 6, 0)]
    [InlineData("en-US", 2026, 8, 6)]
    public void FirstDayFitsRegionalWeek(string cultureName, int year, int month, int expected) =>
        Assert.Equal(expected, CalendarWeekLayout.FirstDayOffset(new DateTime(year, month, 1), CultureInfo.GetCultureInfo(cultureName)));

    [Theory]
    [InlineData("en-US", DayOfWeek.Sunday)]
    [InlineData("en-GB", DayOfWeek.Monday)]
    [InlineData("de-DE", DayOfWeek.Monday)]
    public void WeekdayNamesMatchEachGridColumn(string cultureName, DayOfWeek firstDay)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        var names = CalendarWeekLayout.WeekdayNames(culture);
        Assert.Equal(7, names.Length);
        for (int i = 0; i < names.Length; i++)
        {
            var day = (DayOfWeek)(((int)firstDay + i) % 7);
            Assert.Equal(culture.DateTimeFormat.GetAbbreviatedDayName(day), names[i]);
        }
    }
}
