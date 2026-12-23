using System.Globalization;

namespace Launcher21.Tests;

public class WeatherValueFormatterTests
{
    [Theory]
    [InlineData("en-US", 0.25, "0.25")]
    [InlineData("de-DE", 0.25, "0,25")]
    [InlineData("en-US", 2.0, "2")]
    [InlineData("de-DE", 2.0, "2")]
    [InlineData("de-DE", 0.039, "0,039")]
    public void RainPreservesPrecisionAndUsesRegionalDecimalSeparator(string culture, double value, string expected) =>
        Assert.Equal(expected, WeatherValueFormatter.Rain(value, CultureInfo.GetCultureInfo(culture)));

    [Theory]
    [InlineData("en-US", 1013.2, "1013.2")]
    [InlineData("de-DE", 1013.2, "1013,2")]
    [InlineData("en-US", 29.0, "29.0")]
    [InlineData("de-DE", 29.0, "29,0")]
    public void PressureKeepsOneDecimalAndUsesRegionalSeparator(string culture, double value, string expected) =>
        Assert.Equal(expected, WeatherValueFormatter.Pressure(value, CultureInfo.GetCultureInfo(culture)));

    [Theory]
    [InlineData("en-US", 0, 0, 0, 0, "No rain")]
    [InlineData("de-DE", 0, 0, 0, 30, "Kein Regen (30%)")]
    [InlineData("en-US", 0.25, 0, 0, 0, "0.25 mm")]
    [InlineData("de-DE", 0.25, 0, 0, 0, "0,25 mm")]
    [InlineData("de-DE", 0, 0.25, 0.25, 0, "0,25 mm")]
    [InlineData("en-US", 0, 0, 1.5, 50, "Up to 1.5 mm (50%)")]
    [InlineData("de-DE", 0, 0, 1.5, 50, "Bis 1,5 mm (50%)")]
    [InlineData("en-US", 0, 0.25, 1.5, 0, "0.25–1.5 mm")]
    [InlineData("de-DE", 0, 0.25, 1.5, 0, "0,25–1,5 mm")]
    public void RainSummaryFormatsAllVariants(string culture, double rain, double min, double max, int probability, string expected)
    {
        bool german = culture == "de-DE";
        Assert.Equal(expected, WeatherValueFormatter.RainSummary(rain, min, max, "mm", probability,
            german ? "Kein Regen" : "No rain", german ? "Bis" : "Up to", CultureInfo.GetCultureInfo(culture)));
    }
}
