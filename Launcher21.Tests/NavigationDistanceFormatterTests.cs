using System.Globalization;

namespace Launcher21.Tests;

public class NavigationDistanceFormatterTests
{
    [Theory]
    [InlineData(16900, true, "en-US", "10.5 mi")]
    [InlineData(16900, false, "en-US", "16.9 km")]
    [InlineData(16900, true, "de-DE", "10,5 mi")]
    [InlineData(16900, false, "de-DE", "16,9 km")]
    [InlineData(100, true, "en-US", "328 ft")]
    [InlineData(999, false, "en-US", "999 m")]
    [InlineData(1000, false, "en-US", "1 km")]
    [InlineData(1609.344, true, "en-US", "1 mi")]
    [InlineData(0, true, "en-US", "0 ft")]
    [InlineData(0, false, "en-US", "0 m")]
    public void FormatsDistancesForSelectedUnitsAndCulture(double meters, bool imperial, string culture, string expected)
    {
        Assert.Equal(expected, NavigationDistanceFormatter.Format(meters, imperial, CultureInfo.GetCultureInfo(culture)));
    }

    [Theory]
    [InlineData("Walk (421 m)", "421 m", "1381 ft", "Walk (1381 ft)")]
    [InlineData("Zu Fuß (421 m)", "421 m", "1381 ft", "Zu Fuß (1381 ft)")]
    [InlineData("Walk toward 421 m Street", "421 m", "1381 ft", "Walk toward 421 m Street")]
    public void UpdatesOnlyMatchingWalkingInstructions(string instruction, string source, string display, string expected)
    {
        Assert.Equal(expected, NavigationDistanceFormatter.FormatWalkingInstruction(instruction, source, display));
    }
}
