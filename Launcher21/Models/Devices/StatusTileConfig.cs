namespace Launcher21.Models.Devices;

/// <summary>
/// Position of the status tile overlay on the floor plan
/// </summary>
public enum StatusTilePosition
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

/// <summary>
/// A single item to display in the status tile (either a built-in counter or a sensor)
/// </summary>
public sealed class StatusTileItem
{
    /// <summary>
    /// Unique key: "OpenWindows", "Motion", "Alarms", "LightsOn", "SwitchesOn"
    /// or "sensor:{DeviceId}:{SensorId}:{SensorType}" for individual sensors
    /// </summary>
    public string Key { get; set; } = string.Empty;
    
    /// <summary>
    /// Display name shown in the config dialog
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Optional sub-label shown below the display name (e.g. sensor name under device name)
    /// </summary>
    public string SubLabel { get; set; } = string.Empty;
    
    /// <summary>
    /// Whether this item is enabled for display
    /// </summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Configuration for the overview status tile, persisted per SSID
/// </summary>
public sealed class StatusTileConfig
{
    public bool Enabled { get; set; } = true;
    public StatusTilePosition Position { get; set; } = StatusTilePosition.TopLeft;
    public bool Collapsed { get; set; } = false;
    public List<StatusTileItem> Items { get; set; } = GetDefaultItems();
    
    public static List<StatusTileItem> GetDefaultItems() =>
    [
        new() { Key = "Alarms", DisplayName = "Alarms", Enabled = true },
        new() { Key = "SensorWarnings", DisplayName = "SensorWarnings", Enabled = true },
        new() { Key = "BatteryAlarms", DisplayName = "BatteryAlarms", Enabled = true },
        new() { Key = "OpenWindows", DisplayName = "OpenWindows", Enabled = true },
        new() { Key = "Motion", DisplayName = "Motion", Enabled = true },
        new() { Key = "LightsOn", DisplayName = "LightsOn", Enabled = true },
        new() { Key = "SwitchesOn", DisplayName = "SwitchesOn", Enabled = true },
        new() { Key = "DevicesOffline", DisplayName = "DevicesOffline", Enabled = true }
    ];

    /// <summary>
    /// Keys of default built-in items
    /// </summary>
    public static readonly HashSet<string> DefaultKeys = ["OpenWindows", "Motion", "Alarms", "SensorWarnings", "BatteryAlarms", "LightsOn", "SwitchesOn", "DevicesOffline"];

    /// <summary>
    /// Unique key for a sensor item. Includes the sensor type because several sensors of one device can share the same Id.
    /// </summary>
    public static string GetSensorKey(DeviceItem device, SensorItem sensor) =>
        $"sensor:{device.Identifier}:{sensor.Id}:{sensor.Type}";

    /// <summary>
    /// Resolves a sensor key by comparing against generated keys (no parsing, so identifiers containing ':' are safe).
    /// </summary>
    public static (DeviceItem? device, SensorItem? sensor) ResolveSensorKey(string key, IEnumerable<DeviceItem> devices)
    {
        foreach (var device in devices)
        {
            if (device.Sensors == null) continue;
            foreach (var sensor in device.Sensors)
            {
                if (GetSensorKey(device, sensor) == key) return (device, sensor);
            }
        }
        return (null, null);
    }
}
