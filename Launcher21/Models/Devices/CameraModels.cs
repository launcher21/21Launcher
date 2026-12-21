namespace Launcher21.Models.Devices
{
    public enum CameraStreamProtocol
    {
        Hls,
        Rtsp,
        Mjpeg
    }

    [Flags]
    public enum CameraCapabilities
    {
        None = 0,
        Snapshot = 1,
        Stream = 2,
        Light = 4,
        Siren = 8,
        Ptz = 16,
        Motion = 32
    }

    /// <summary>
    /// Live stream of a camera. Url may be short-lived (e.g. cloud or HA token URLs) and is therefore never persisted.
    /// </summary>
    public sealed record CameraStream(string Url, CameraStreamProtocol Protocol, IReadOnlyDictionary<string, string>? Headers = null);

    /// <summary>
    /// Vendor-neutral camera access. Implemented additionally by device providers that deliver cameras
    /// (Home Assistant, later Reolink, ONVIF, ...). UI code only uses this interface.
    /// </summary>
    internal interface ICameraProvider
    {
        CameraCapabilities GetCameraCapabilities(DeviceItem device);
        /// <summary>The stream needs a local access (host, user, password) entered by the user, see <see cref="DataPoolDevices.GetCameraAccess"/>.</summary>
        bool UsesCameraAccess(DeviceItem device) => false;
        /// <summary>Current still image (JPEG/PNG) or null.</summary>
        Task<byte[]?> GetSnapshotAsync(DeviceItem device, CancellationToken token);
        /// <summary>Starts/requests a live stream and returns it, or null if not available.</summary>
        Task<CameraStream?> GetStreamAsync(DeviceItem device, CancellationToken token);
        /// <summary>Releases a stream started via <see cref="GetStreamAsync"/>.</summary>
        Task StopStreamAsync(DeviceItem device) => Task.CompletedTask;
    }

    public static partial class DataPoolDevices
    {
        internal static ICameraProvider? GetCameraProvider(DeviceItem device) =>
            device.Type == DeviceType.Camera ? GetProvider(device) as ICameraProvider : null;

        public static bool IsCamera(DeviceItem device) => GetCameraProvider(device) is not null;

        public static Task<byte[]?> GetCameraSnapshotAsync(DeviceItem device, CancellationToken token) =>
            GetCameraProvider(device) is { } p ? p.GetSnapshotAsync(device, token) : Task.FromResult<byte[]?>(null);

        public static Task<CameraStream?> GetCameraStreamAsync(DeviceItem device, CancellationToken token) =>
            GetCameraProvider(device) is { } p ? p.GetStreamAsync(device, token) : Task.FromResult<CameraStream?>(null);

        public static Task StopCameraStreamAsync(DeviceItem device) =>
            GetCameraProvider(device) is { } p ? p.StopStreamAsync(device) : Task.CompletedTask;
    }
}
