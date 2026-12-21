namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Instance-based access to the device pool for integrations (e.g. Home Assistant).
    /// Integrations depend on this interface instead of the static <see cref="DataPoolDevices"/>,
    /// so they can be developed and unit-tested in isolation with a fake implementation.
    /// </summary>
    public interface IDeviceRegistry
    {
        IReadOnlyList<DeviceItem> GetDevices();
        DeviceItem? GetDevice(string? deviceId);
        IReadOnlyList<string> CustomGroups { get; }
        bool AddCustomGroup(string groupName);
        void NotifyDeviceUpdated(string deviceId);
        void NotifyItemsBulkUpdated();
        Task SaveAsync();
    }

    /// <summary>
    /// Default <see cref="IDeviceRegistry"/> that forwards to the static <see cref="DataPoolDevices"/>.
    /// </summary>
    public sealed class DataPoolDeviceRegistry : IDeviceRegistry
    {
        public static IDeviceRegistry Default { get; } = new DataPoolDeviceRegistry();

        public IReadOnlyList<DeviceItem> GetDevices() => DataPoolDevices.GetDevices();
        public DeviceItem? GetDevice(string? deviceId) => DataPoolDevices.GetDevice(deviceId);
        public IReadOnlyList<string> CustomGroups => DataPoolDevices.CustomGroups;
        public bool AddCustomGroup(string groupName) => DataPoolDevices.AddCustomGroup(groupName);
        public void NotifyDeviceUpdated(string deviceId) => DataPoolDevices.NotifyItemUpdated(deviceId);
        public void NotifyItemsBulkUpdated() => DataPoolDevices.NotifyItemsBulkUpdated();
        public Task SaveAsync() => DataPoolDevices.ForceSave();
    }
}
