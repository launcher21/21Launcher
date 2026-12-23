using System.Globalization;

namespace Launcher21.Tests;

public class RegionalNumericTextTests
{
    [Theory]
    [InlineData("de-DE", "12.30", "12,30")]
    [InlineData("en-US", "12.30", "12.30")]
    [InlineData("de-DE", "-0.5", "-0,5")]
    [InlineData("de-DE", "100", "100")]
    public void LocalizesDecimalSeparatorWithoutChangingPrecision(string culture, string input, string expected) =>
        Assert.Equal(expected, RegionalNumericText.FormatInvariant(input, CultureInfo.GetCultureInfo(culture)));

    [Theory]
    [InlineData("de-DE", "-12.30 °C", "-12,30 °C")]
    [InlineData("en-US", "-12.30 °C", "-12.30 °C")]
    [InlineData("de-DE", "1.50e-3 V", "1,50e-3 V")]
    [InlineData("de-DE", "12,30 °C", "12,30 °C")]
    [InlineData("de-DE", "1.2.3", "1.2.3")]
    [InlineData("de-DE", "10.5 V2", "10.5 V2")]
    [InlineData("de-DE", "state 10.5", "state 10.5")]
    [InlineData("de-DE", "", "")]
    public void FormatsOnlyUnambiguousNumericReadings(string culture, string input, string expected) =>
        Assert.Equal(expected, RegionalNumericText.FormatSensorReading(input, CultureInfo.GetCultureInfo(culture)));
}
