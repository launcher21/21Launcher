using System.Globalization;

namespace Launcher21.Tests;

public class NavigationTimeFormatterTests
{
    [Theory]
    [InlineData("en-US", "4:57 PM")]
    [InlineData("de-DE", "16:57")]
    public void UsesTimestampAndSelectedCulture(string cultureName, string expected)
    {
        var culture = TestCulture(cultureName);
        int timestamp = (int)new DateTimeOffset(2026, 12, 22, 16, 57, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        Assert.Equal(expected, NavigationTimeFormatter.Format(timestamp, "incorrect provider text", culture, TimeZoneInfo.Utc));
    }

    [Fact]
    public void ConvertsTimestampToLocalTimeZone()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(1), "Test", "Test");
        int timestamp = (int)new DateTimeOffset(2026, 12, 22, 16, 57, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        Assert.Equal("17:57", NavigationTimeFormatter.Format(timestamp, "", CultureInfo.GetCultureInfo("de-DE"), zone));
    }

    [Theory]
    [InlineData("16:57", "en-US", "4:57 PM")]
    [InlineData("4:57 PM", "de-DE", "16:57")]
    public void FormatsProviderTimeWhenTimestampIsMissing(string text, string culture, string expected)
    {
        Assert.Equal(expected, NavigationTimeFormatter.Format(null, text, TestCulture(culture), TimeZoneInfo.Utc));
    }

    [Fact]
    public void PreservesUnrecognizedProviderTime() =>
        Assert.Equal("not a time", NavigationTimeFormatter.Format(null, "not a time", CultureInfo.GetCultureInfo("en-US"), TimeZoneInfo.Utc));

    private static CultureInfo TestCulture(string name)
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
        culture.DateTimeFormat.ShortTimePattern = name == "en-US" ? "h:mm tt" : "HH:mm";
        return culture;
    }
}
