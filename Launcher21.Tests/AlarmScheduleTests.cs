namespace Launcher21.Tests
{
    public class AlarmScheduleTests
    {
        // 2026-12-14 is a Monday.
        private static DateTime Day(DayOfWeek dayOfWeek, int hour, int minute = 0) =>
            new DateTime(2026, 12, 14).AddDays(((int)dayOfWeek + 6) % 7).AddHours(hour).AddMinutes(minute);

        private static readonly TimeSpan Seven = TimeSpan.FromHours(7);

        [Fact]
        public void Daily_LaterToday_RingsToday()
        {
            var now = Day(DayOfWeek.Wednesday, 6);
            Assert.Equal(Day(DayOfWeek.Wednesday, 7), AlarmSchedule.NextOccurrence(now, Seven, AlarmSchedule.AlarmDaily));
        }

        [Fact]
        public void Daily_AtExactRingTime_RingsTomorrow()
        {
            var now = Day(DayOfWeek.Wednesday, 7);
            Assert.Equal(Day(DayOfWeek.Thursday, 7), AlarmSchedule.NextOccurrence(now, Seven, AlarmSchedule.AlarmDaily));
        }

        [Fact]
        public void Daily_Midnight_IsScheduled()
        {
            var now = Day(DayOfWeek.Wednesday, 22);
            Assert.Equal(Day(DayOfWeek.Thursday, 0), AlarmSchedule.NextOccurrence(now, TimeSpan.Zero, AlarmSchedule.AlarmDaily));
        }

        [Theory]
        [InlineData(DayOfWeek.Friday, 8, DayOfWeek.Monday)]
        [InlineData(DayOfWeek.Saturday, 6, DayOfWeek.Monday)]
        [InlineData(DayOfWeek.Sunday, 8, DayOfWeek.Monday)]
        [InlineData(DayOfWeek.Monday, 6, DayOfWeek.Monday)]
        [InlineData(DayOfWeek.Tuesday, 8, DayOfWeek.Wednesday)]
        public void Weekdays_SkipWeekend(DayOfWeek today, int hour, DayOfWeek expectedDay)
        {
            var now = Day(today, hour);
            var next = AlarmSchedule.NextOccurrence(now, Seven, AlarmSchedule.AlarmWeekdays);

            Assert.NotNull(next);
            Assert.Equal(expectedDay, next.Value.DayOfWeek);
            Assert.Equal(Seven, next.Value.TimeOfDay);
            Assert.True(next.Value > now && next.Value - now < TimeSpan.FromDays(4));
        }

        [Theory]
        [InlineData(DayOfWeek.Monday, 8, DayOfWeek.Saturday)]
        [InlineData(DayOfWeek.Friday, 8, DayOfWeek.Saturday)]
        [InlineData(DayOfWeek.Saturday, 6, DayOfWeek.Saturday)]
        [InlineData(DayOfWeek.Saturday, 8, DayOfWeek.Sunday)]
        [InlineData(DayOfWeek.Sunday, 8, DayOfWeek.Saturday)]
        public void Weekend_OnlySaturdayAndSunday(DayOfWeek today, int hour, DayOfWeek expectedDay)
        {
            var now = Day(today, hour);
            var next = AlarmSchedule.NextOccurrence(now, Seven, AlarmSchedule.AlarmWeekend);

            Assert.NotNull(next);
            Assert.Equal(expectedDay, next.Value.DayOfWeek);
            Assert.Equal(Seven, next.Value.TimeOfDay);
            Assert.True(next.Value > now && next.Value - now < TimeSpan.FromDays(7));
        }

        [Fact]
        public void Earliest_PicksNearestActiveAlarm()
        {
            var now = Day(DayOfWeek.Friday, 22);
            var next = AlarmSchedule.Earliest(now,
            [
                (AlarmSchedule.AlarmWeekdays, TimeSpan.FromHours(6)),
                (AlarmSchedule.AlarmWeekend, TimeSpan.FromHours(9)),
                (AlarmSchedule.AlarmDaily, TimeSpan.FromHours(10)),
            ]);

            Assert.Equal((AlarmSchedule.AlarmWeekend, Day(DayOfWeek.Saturday, 9)), next);
        }

        [Fact]
        public void Earliest_NoActiveAlarms_ReturnsNull()
        {
            Assert.Null(AlarmSchedule.Earliest(Day(DayOfWeek.Monday, 12), []));
        }
    }
}
