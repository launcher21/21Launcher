using System.Globalization;
using Launcher21.Models.Devices;

namespace Launcher21.Tests;

public class SensorThresholdInputTests
{
    [Theory]
    [InlineData("de-DE", "12,5", 12.5f)]
    [InlineData("de-DE", "12.5", 12.5f)]
    [InlineData("en-US", "12.5", 12.5f)]
    [InlineData("de-DE", "-3,25", -3.25f)]
    [InlineData("en-US", "1.5E-05", 0.000015f)]
    public void ParsesLocalizedAndInvariantDecimalInput(string culture, string text, float expected)
    {
        Assert.True(SensorThresholdInput.TryParse(text, CultureInfo.GetCultureInfo(culture), out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void EmptyInputClearsThreshold(string? text)
    {
        Assert.True(SensorThresholdInput.TryParse(text, CultureInfo.GetCultureInfo("de-DE"), out var value));
        Assert.Null(value);
    }

    [Theory]
    [InlineData("-")]
    [InlineData("1,2.3")]
    [InlineData("12x")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e99")]
    public void InvalidOrNonFiniteInputIsRejected(string text)
    {
        Assert.False(SensorThresholdInput.TryParse(text, CultureInfo.GetCultureInfo("de-DE"), out var value));
        Assert.Null(value);
    }

    [Theory]
    [InlineData("de-DE", 12.5f, "12,5")]
    [InlineData("en-US", 12.5f, "12.5")]
    [InlineData("de-DE", -3.25f, "-3,25")]
    public void FormatRoundTripsThreshold(string cultureName, float original, string expected)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        string text = SensorThresholdInput.Format(original, culture);
        Assert.Equal(expected, text);
        Assert.True(SensorThresholdInput.TryParse(text, culture, out var value));
        Assert.Equal(original, value);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void ScientificNotationRoundTrips(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        const float original = 0.0000000125f;
        string text = SensorThresholdInput.Format(original, culture);
        Assert.True(SensorThresholdInput.TryParse(text, culture, out var value));
        Assert.Equal(original, value);
    }
}
