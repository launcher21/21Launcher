namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        /// <summary>
        /// SwitchBot Cloud. Cameras are only listed by the cloud (no status, no stream); their live view runs
        /// over the local RTSP access of the camera (Camera Account of the SwitchBot app): live0 = main stream, live1 = sub stream.
        /// </summary>
        private sealed class SwitchBotProvider : IDeviceProvider, ICameraProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.SwitchBot;
            public int Priority => PriorityDirect - 20;
            public bool RequiresLocalNetwork => false;

            public Task PollAsync(DeviceItem device, CancellationToken token) => PollSwitchBotDevice(device, token);

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) => SetSwitchBotDeviceValues(device, changeFlags);

            public bool UsesCameraAccess(DeviceItem device) => true;

            public CameraCapabilities GetCameraCapabilities(DeviceItem device) => CameraCapabilities.Stream;

            public Task<byte[]?> GetSnapshotAsync(DeviceItem device, CancellationToken token) => Task.FromResult<byte[]?>(null);

            public Task<CameraStream?> GetStreamAsync(DeviceItem device, CancellationToken token) =>
                Task.FromResult<CameraStream?>(GetCameraAccess(device) is { } access
                    ? new CameraStream(access.BuildRtspUrl("live0", "live1"), CameraStreamProtocol.Rtsp)
                    : null);
        }
    }
}
