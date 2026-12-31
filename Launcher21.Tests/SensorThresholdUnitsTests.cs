using Launcher21.Models.Devices;

namespace Launcher21.Tests;

public class SensorThresholdUnitsTests
{
    [Theory]
    [InlineData("Temperature", "°F", 95, 35f)]
    [InlineData("Temperature", " °F", 41, 5f)]
    [InlineData("Temperature", "°F", 176, 80f)]
    [InlineData("Temperature", "°C", 21.5, 21.5f)]
    [InlineData("Temperature", "", 21.5, 21.5f)]
    [InlineData("Dewpoint", "°F", 50, 10f)]
    [InlineData("Humidity", "%", 70, 70f)]
    [InlineData("Power", " W", 2500, 2500f)]
    [InlineData("Pressure", " hPa", 1013, 1013f)]
    public void ReadingIsComparedInThresholdUnit(string type, string unit, double reading, float expected) =>
        Assert.Equal(expected, SensorThresholdUnits.ToThresholdUnit(reading, type, unit));

    [Theory]
    [InlineData(5f, 41f)]
    [InlineData(35f, 95f)]
    [InlineData(80f, 176f)]
    [InlineData(-40f, -40f)]
    public void DefaultsAreShownAndSavedInFahrenheit(float celsius, float fahrenheit)
    {
        Assert.Equal(fahrenheit, SensorThresholdUnits.ToDisplay(celsius, true));
        Assert.Equal(celsius, SensorThresholdUnits.FromDisplay(fahrenheit, null, true));
    }

    [Theory]
    [InlineData(100f)]
    [InlineData(77.5f)]
    [InlineData(-3.2f)]
    public void EnteredFahrenheitIsShownUnchanged(float entered)
    {
        float? stored = SensorThresholdUnits.FromDisplay(entered, null, true);
        Assert.Equal(entered, SensorThresholdUnits.ToDisplay(stored!.Value, true));
    }

    [Fact]
    public void ReadingEqualToEnteredFahrenheitThresholdDoesNotExceedIt()
    {
        float? stored = SensorThresholdUnits.FromDisplay(100f, null, true);
        Assert.Equal(stored, SensorThresholdUnits.ToThresholdUnit(100, "Temperature", "°F"));
        Assert.True(SensorThresholdUnits.ToThresholdUnit(100.1, "Temperature", "°F") > stored);
    }

    [Fact]
    public void UnchangedInputKeepsStoredThreshold()
    {
        const float stored = 21.337f;
        float shown = SensorThresholdUnits.ToDisplay(stored, true);
        Assert.Equal(stored, SensorThresholdUnits.FromDisplay(shown, stored, true));
    }

    [Fact]
    public void CelsiusAndEmptyInputStayUnchanged()
    {
        Assert.Equal(21.337f, SensorThresholdUnits.ToDisplay(21.337f, false));
        Assert.Equal(25f, SensorThresholdUnits.FromDisplay(25f, 30f, false));
        Assert.Null(SensorThresholdUnits.FromDisplay(null, 30f, true));
    }
}
