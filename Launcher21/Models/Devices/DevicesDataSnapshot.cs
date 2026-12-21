namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        /// <summary>
        /// Returns a shallow thread-safe snapshot of all known devices.
        /// Intended for read-only consumers such as the Android Auto integration.
        /// </summary>
        public static List<DeviceItem> GetSnapshot()
        {
            lock (_lockObject)
            {
                return new List<DeviceItem>(_devices);
            }
        }
    }
}
