namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Constants for device category names used throughout the application.
    /// Centralizes category strings to prevent typos and enable easy refactoring.
    /// </summary>
    public static class DeviceCategoryNames
    {
        public const string Light = "light";
        public const string Switch = "switch";
        public const string Sensor = "sensor";
        public const string Climate = "climate";

        /// <summary>
        /// Checks if a category represents a battery-powered device that may be sleeping.
        /// These devices should not be marked offline on communication timeout.
        /// </summary>
        public static bool IsBatteryPoweredCategory(string category) =>
            category is Sensor or Climate;

        /// <summary>Battery-powered devices only count as offline when their last report is older than this.</summary>
        public static readonly TimeSpan SleepingDeviceOfflineAfter = TimeSpan.FromHours(48);

        /// <summary>
        /// True if a sleeping (battery-powered) device has not reported for longer than <see cref="SleepingDeviceOfflineAfter"/>.
        /// Without a known report time the device is assumed to be sleeping (not stale).
        /// </summary>
        public static bool IsSleepingDeviceStale(DateTime? lastReportUtc) =>
            lastReportUtc is { } last && DateTime.UtcNow - last > SleepingDeviceOfflineAfter;

        /// <summary>
        /// Checks if a device item represents a battery-powered device.
        /// InputDigital and InputAnalog are mains-powered input modules (e.g. Shelly Plus i4DC)
        /// and must be marked offline on communication failure despite being in the sensor category.
        /// The same applies to power meters / inverters (e.g. Shelly EM, Solarman logger).
        /// </summary>
        public static bool IsBatteryPowered(DeviceItem device) =>
            IsBatteryPoweredCategory(device.Category) &&
            device.Type != DeviceType.InputDigital &&
            device.Type != DeviceType.InputAnalog &&
            device.Type != DeviceType.PowerMeter &&
            !device.IsSolarProducer;

        /// <summary>
        /// Gets all valid category names.
        /// </summary>
        public static IReadOnlyList<string> All { get; } = [Light, Switch, Sensor, Climate];

        /// <summary>
        /// Validates if a string is a valid category name.
        /// </summary>
        public static bool IsValid(string? category) =>
            !string.IsNullOrEmpty(category) && All.Contains(category);
    }
}
