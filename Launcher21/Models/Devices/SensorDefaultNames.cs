namespace Launcher21.Models.Devices;

public enum SensorDefaultName
{
    None,
    Battery,
    Connection,
    BatteryAndConnection
}

internal static class SensorDefaultNames
{
    internal static SensorDefaultName ForBatteryAndConnection(bool lowBattery, bool disconnected) =>
        lowBattery ? SensorDefaultName.Battery : disconnected ? SensorDefaultName.Connection : SensorDefaultName.BatteryAndConnection;

    internal static string? PreferredName(string? userName, string? sourceName) =>
        !string.IsNullOrEmpty(userName) ? userName : !string.IsNullOrWhiteSpace(sourceName) ? sourceName : null;
}
