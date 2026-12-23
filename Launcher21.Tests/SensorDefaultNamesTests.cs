using Launcher21.Models.Devices;

namespace Launcher21.Tests;

public class SensorDefaultNamesTests
{
    [Theory]
    [InlineData(false, false, SensorDefaultName.BatteryAndConnection)]
    [InlineData(true, false, SensorDefaultName.Battery)]
    [InlineData(false, true, SensorDefaultName.Connection)]
    [InlineData(true, true, SensorDefaultName.Battery)]
    public void BatteryConnectionNameReflectsHealth(bool lowBattery, bool disconnected, SensorDefaultName expected) =>
        Assert.Equal(expected, SensorDefaultNames.ForBatteryAndConnection(lowBattery, disconnected));

    [Theory]
    [InlineData("My sensor", "Source", "My sensor")]
    [InlineData("My sensor", null, "My sensor")]
    [InlineData(null, "Source", "Source")]
    [InlineData("", "Source", "Source")]
    [InlineData(null, " ", null)]
    [InlineData(null, null, null)]
    public void CustomAndSourceNamesTakePrecedence(string? userName, string? sourceName, string? expected) =>
        Assert.Equal(expected, SensorDefaultNames.PreferredName(userName, sourceName));
}
