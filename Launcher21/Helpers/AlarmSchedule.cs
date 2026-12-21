namespace Launcher21;

/// <summary>
/// Pure calculation of the next alarm clock occurrence (no Android dependencies, unit-tested).
/// Alarm 1 rings daily, alarm 2 Monday to Friday, alarm 3 on Saturday and Sunday.
/// </summary>
public static class AlarmSchedule
{
    public const int AlarmDaily = 1;
    public const int AlarmWeekdays = 2;
    public const int AlarmWeekend = 3;

    /// <summary>
    /// Returns the first point in time strictly after <paramref name="now"/> at which the given alarm rings.
    /// </summary>
    public static DateTime? NextOccurrence(DateTime now, TimeSpan timeOfDay, int alarmNum)
    {
        for (int day = 0; day <= 7; day++)
        {
            var candidate = now.Date.AddDays(day).Add(timeOfDay);
            if (candidate > now && RingsOn(candidate.DayOfWeek, alarmNum))
                return candidate;
        }

        return null;
    }

    /// <summary>
    /// Returns the alarm that rings next among the active alarms, or null if none is active.
    /// </summary>
    public static (int AlarmNum, DateTime Time)? Earliest(DateTime now, IEnumerable<(int AlarmNum, TimeSpan TimeOfDay)> activeAlarms)
    {
        (int AlarmNum, DateTime Time)? earliest = null;

        foreach (var (alarmNum, timeOfDay) in activeAlarms)
        {
            var next = NextOccurrence(now, timeOfDay, alarmNum);
            if (next is not null && (earliest is null || next.Value < earliest.Value.Time))
                earliest = (alarmNum, next.Value);
        }

        return earliest;
    }

    private static bool RingsOn(DayOfWeek day, int alarmNum) => alarmNum switch
    {
        AlarmWeekdays => day is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
        AlarmWeekend => day is DayOfWeek.Saturday or DayOfWeek.Sunday,
        _ => true
    };
}
