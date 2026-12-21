namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Local RTSP access of a camera whose cloud (e.g. SwitchBot) delivers no stream.
    /// Stored with the other credentials (<see cref="DeviceConnectionStore"/>), never with the device data.
    /// </summary>
    /// <param name="Host">IP address or host name, optionally with port (default 554).</param>
    public sealed record CameraAccess(string Host, string User, string Password, bool SubStream = false)
    {
        public string BuildRtspUrl(string mainPath, string subPath)
        {
            string host = Host.Trim();
            if (host.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase)) host = host[7..];
            host = host.TrimEnd('/');
            string credentials = string.IsNullOrEmpty(User) ? string.Empty : $"{Uri.EscapeDataString(User)}:{Uri.EscapeDataString(Password)}@";
            return $"rtsp://{credentials}{host}/{(SubStream ? subPath : mainPath)}";
        }

        internal string Serialize() => string.Join('\n', Host, User, Password, SubStream ? "1" : "0");

        internal static CameraAccess? Parse(string? stored)
        {
            var parts = stored?.Split('\n');
            return parts is { Length: 4 } && parts[0].Length > 0 ? new CameraAccess(parts[0], parts[1], parts[2], parts[3] == "1") : null;
        }
    }

    public static partial class DataPoolDevices
    {
        private static string CameraAccessKey(DeviceItem device) => "cameraaccess_" + device.ID;

        /// <summary>The camera is streamed over a local RTSP access entered by the user (see <see cref="GetCameraAccess"/>).</summary>
        public static bool UsesCameraAccess(DeviceItem device) => GetCameraProvider(device)?.UsesCameraAccess(device) == true;

        public static CameraAccess? GetCameraAccess(DeviceItem device) =>
            CameraAccess.Parse(DeviceConnectionStore.GetSecret(CameraAccessKey(device)));

        public static void SetCameraAccess(DeviceItem device, CameraAccess? access)
        {
            if (access is null) DeviceConnectionStore.RemoveSecret(CameraAccessKey(device));
            else DeviceConnectionStore.SetSecret(CameraAccessKey(device), access.Serialize());
        }
    }
}
