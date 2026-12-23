using System.Globalization;

namespace Launcher21.Tests;

public class TemperatureDisplayFormatterTests
{
    [Theory]
    [InlineData("en-US", 21.5, "°C", "21.5 °C")]
    [InlineData("de-DE", 21.5, "°C", "21,5 °C")]
    [InlineData("en-US", 70.7, "°F", "70.7 °F")]
    [InlineData("de-DE", 70.7, "°F", "70,7 °F")]
    [InlineData("de-DE", -3.2, "°C", "-3,2 °C")]
    [InlineData("en-US", 21.0, "°C", "21 °C")]
    public void FormatsConvertedTemperatureUsingRegionalDecimalSeparator(string culture, double value, string unit, string expected) =>
        Assert.Equal(expected, TemperatureDisplayFormatter.Format(value, unit, CultureInfo.GetCultureInfo(culture)));
}
