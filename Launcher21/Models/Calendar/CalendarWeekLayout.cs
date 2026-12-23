using System.Globalization;

namespace Launcher21.Models.Calendar;

internal static class CalendarWeekLayout
{
    internal static int FirstDayOffset(DateTime firstOfMonth, CultureInfo culture) =>
        ((int)firstOfMonth.DayOfWeek - (int)culture.DateTimeFormat.FirstDayOfWeek + 7) % 7;

    internal static string[] WeekdayNames(CultureInfo culture)
    {
        var format = culture.DateTimeFormat;
        return Enumerable.Range(0, 7)
            .Select(i => format.GetAbbreviatedDayName((DayOfWeek)(((int)format.FirstDayOfWeek + i) % 7)))
            .ToArray();
    }
}
