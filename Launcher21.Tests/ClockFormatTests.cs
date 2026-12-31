using System.Globalization;
using Launcher21.Helpers;

namespace Launcher21.Tests;

public class ClockFormatTests
{
    private static readonly DateTime Afternoon = new(2026, 12, 31, 13, 5, 9);

    [Theory]
    [InlineData("en-US", "h:mm tt", "h:mm:ss tt", true, "13:05", "13:05:09")]
    [InlineData("en-US", "h:mm tt", "h:mm:ss tt", false, "1:05 PM", "1:05:09 PM")]
    [InlineData("en-US", "h:mm\u202Ftt", "h:mm:ss\u202Ftt", true, "13:05", "13:05:09")]
    [InlineData("de-DE", "HH:mm", "HH:mm:ss", true, "13:05", "13:05:09")]
    [InlineData("de-DE", "HH:mm", "HH:mm:ss", false, "1:05 PM", "1:05:09 PM")]
    [InlineData("ko-KR", "tt h:mm", "tt h:mm:ss", true, "13:05", "13:05:09")]
    [InlineData("fr-CA", "HH 'h' mm", "HH 'h' mm 'min' ss 's'", false, "1 h 05 PM", "1 h 05 min 09 s PM")]
    public void TimesFollowTheClockSetting(string name, string shortPattern, string longPattern, bool is24Hour, string shortTime, string longTime)
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
        culture.DateTimeFormat.ShortTimePattern = shortPattern;
        culture.DateTimeFormat.LongTimePattern = longPattern;
        culture.DateTimeFormat.AMDesignator = "AM";
        culture.DateTimeFormat.PMDesignator = "PM";

        var result = ClockFormat.WithClock(culture, is24Hour);

        Assert.Equal(shortTime, Afternoon.ToString("t", result));
        Assert.Equal(longTime, Afternoon.ToString("T", result));
    }

    [Theory]
    [InlineData("en-US", true)]
    [InlineData("de-DE", false)]
    [InlineData("nl-NL", false)]
    [InlineData("fr-FR", false)]
    public void DatesAndNumbersStayUnchanged(string name, bool is24Hour)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        var result = ClockFormat.WithClock(culture, is24Hour);

        Assert.NotSame(culture, result);
        Assert.Equal(name, result.Name);
        Assert.Equal(Afternoon.ToString("d", culture), Afternoon.ToString("d", result));
        Assert.Equal(Afternoon.ToString("D", culture), Afternoon.ToString("D", result));
        Assert.Equal(1234.5.ToString("N2", culture), 1234.5.ToString("N2", result));
    }

    /// <summary>The route view reads displayed times back, also after the setting was switched.</summary>
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("nl-NL")]
    [InlineData("fr-FR")]
    public void DisplayedTimesCanBeReadBack(string name)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        var clock12 = ClockFormat.WithClock(culture, false);
        var clock24 = ClockFormat.WithClock(culture, true);

        foreach (var shown in new[] { clock12, clock24 })
            foreach (var reading in new[] { clock12, clock24 })
                foreach (int hour in new[] { 0, 1, 12, 13, 23 })
                {
                    var time = DateTime.Today.AddHours(hour).AddMinutes(5);
                    Assert.Equal(time, DateTime.Parse(time.ToString("t", shown), reading));
                }
    }

    [Fact]
    public async Task ApplyReachesOtherThreadsAndCanBeSwitchedBack()
    {
        var previous = CultureInfo.DefaultThreadCurrentCulture;
        try
        {
            ClockFormat.Apply(false);
            Assert.EndsWith("tt", await PatternOnNewThread());

            ClockFormat.Apply(true);
            string pattern = await PatternOnNewThread();
            Assert.Contains("H", pattern);
            Assert.DoesNotContain("t", pattern);
        }
        finally
        {
            CultureInfo.DefaultThreadCurrentCulture = previous;
        }
    }

    private static Task<string> PatternOnNewThread()
    {
        var result = new TaskCompletionSource<string>();
        // UnsafeStart: a culture set by the test runner must not flow into the thread
        new Thread(() => result.SetResult(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern)).UnsafeStart();
        return result.Task;
    }
}
