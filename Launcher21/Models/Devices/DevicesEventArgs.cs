using System;

namespace Launcher21.Models.Devices
{
    public class DeviceRemovedEventArgs : EventArgs
    {
        public string DeviceId { get; }
        public int Index { get; }

        public DeviceRemovedEventArgs(string deviceId, int index)
        {
            DeviceId = deviceId;
            Index = index;
        }
    }

    public class DeviceAddedEventArgs : EventArgs
    {
        public string DeviceId { get; }
        public int Index { get; }

        public DeviceAddedEventArgs(string deviceId, int index)
        {
            DeviceId = deviceId;
            Index = index;
        }
    }
}
