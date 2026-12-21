using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Minimal client for the local WiZ API (UDP JSON on port 38899).
    /// Discovery: broadcast getPilot, devices answer unicast to the sender port.
    /// Control: setPilot / getPilot / getSystemConfig unicast to the device.
    /// </summary>
    internal static class WizLan
    {
        private const int Port = 38899;

        internal sealed record WizFoundDevice(string Mac, string Ip);

        internal sealed record WizStatus(bool On, int Dimming, int R, int G, int B, int Temp, int SceneId);

        private static UdpClient CreateClient()
        {
            var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            return udp;
        }

        public static async Task<List<WizFoundDevice>> ScanAsync(TimeSpan duration, CancellationToken ct)
        {
            var result = new Dictionary<string, WizFoundDevice>();
            using var udp = CreateClient();
            var request = Encoding.UTF8.GetBytes("{\"method\":\"getPilot\",\"params\":{}}");
            var target = new IPEndPoint(IPAddress.Broadcast, Port);
            await udp.SendAsync(request, request.Length, target).ConfigureAwait(false);
            await udp.SendAsync(request, request.Length, target).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(duration);

            try
            {
                while (!timeoutCts.IsCancellationRequested)
                {
                    var received = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                    string? mac = ParseMac(received.Buffer);
                    if (!string.IsNullOrEmpty(mac))
                        result[mac] = new WizFoundDevice(mac, received.RemoteEndPoint.Address.ToString());
                }
            }
            catch (OperationCanceledException)
            {
                // Scan window elapsed
            }

            return [.. result.Values];
        }

        private static async Task<byte[]?> RequestAsync(string ip, string json, CancellationToken ct, int timeoutMs)
        {
            using var udp = CreateClient();
            var bytes = Encoding.UTF8.GetBytes(json);
            var address = IPAddress.Parse(ip);
            await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(address, Port)).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);
            try
            {
                while (!timeoutCts.IsCancellationRequested)
                {
                    var received = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                    if (received.RemoteEndPoint.Address.Equals(address))
                        return received.Buffer;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Device did not answer in time
            }
            return null;
        }

        public static async Task<WizStatus?> GetStatusAsync(string ip, CancellationToken ct, int timeoutMs = 2000)
        {
            var buffer = await RequestAsync(ip, "{\"method\":\"getPilot\",\"params\":{}}", ct, timeoutMs).ConfigureAwait(false);
            return buffer is null ? null : ParseStatus(buffer);
        }

        public static async Task<string> GetModuleNameAsync(string ip, CancellationToken ct)
        {
            try
            {
                var buffer = await RequestAsync(ip, "{\"method\":\"getSystemConfig\",\"params\":{}}", ct, 1500).ConfigureAwait(false);
                if (buffer is null) return string.Empty;
                using var doc = JsonDocument.Parse(buffer);
                return doc.RootElement.TryGetProperty("result", out var res) && res.TryGetProperty("moduleName", out var m)
                    ? m.GetString() ?? string.Empty
                    : string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        public static async Task SetPilotAsync(string ip, Dictionary<string, object> parameters)
        {
            var json = JsonSerializer.Serialize(new Dictionary<string, object> { ["method"] = "setPilot", ["params"] = parameters });
            var bytes = Encoding.UTF8.GetBytes(json);
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(IPAddress.Parse(ip), Port)).ConfigureAwait(false);
        }

        private static string? ParseMac(byte[] buffer)
        {
            try
            {
                using var doc = JsonDocument.Parse(buffer);
                return doc.RootElement.TryGetProperty("result", out var res) && res.TryGetProperty("mac", out var mac)
                    ? mac.GetString()
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static int GetInt(JsonElement el, string name) =>
            el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

        private static WizStatus? ParseStatus(byte[] buffer)
        {
            try
            {
                using var doc = JsonDocument.Parse(buffer);
                if (!doc.RootElement.TryGetProperty("result", out var res))
                    return null;
                return ParseStatusElement(res);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Parses a pushed syncPilot message (sent by registered bulbs to UDP port 38900).</summary>
        public static WizStatus? ParseSyncPilot(byte[] buffer)
        {
            try
            {
                using var doc = JsonDocument.Parse(buffer);
                if (!doc.RootElement.TryGetProperty("method", out var m) || m.GetString() != "syncPilot" ||
                    !doc.RootElement.TryGetProperty("params", out var p))
                    return null;
                return ParseStatusElement(p);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Registers this phone as push receiver; the bulb then sends syncPilot to port 38900.</summary>
        public static async Task RegisterPushAsync(string ip)
        {
            var address = IPAddress.Parse(ip);
            string localIp;
            using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                probe.Connect(new IPEndPoint(address, Port));
                localIp = ((IPEndPoint)probe.LocalEndPoint!).Address.ToString();
            }
            var json = $"{{\"method\":\"registration\",\"params\":{{\"phoneMac\":\"AAAAAAAAAAAA\",\"register\":true,\"phoneIp\":\"{localIp}\",\"id\":\"1\"}}}}";
            var bytes = Encoding.UTF8.GetBytes(json);
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(address, Port)).ConfigureAwait(false);
        }

        private static WizStatus ParseStatusElement(JsonElement res)
        {
            bool on = res.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.True;
            return new WizStatus(on, GetInt(res, "dimming"), GetInt(res, "r"), GetInt(res, "g"), GetInt(res, "b"),
                GetInt(res, "temp"), GetInt(res, "sceneId"));
        }
    }

    public static partial class DataPoolDevices
    {
        /// <summary>Built-in WiZ scenes (sceneId, name).</summary>
        internal static readonly (int Id, string Name)[] WizScenes =
        [
            (1, "Ocean"), (2, "Romance"), (3, "Sunset"), (4, "Party"), (5, "Fireplace"), (6, "Cozy"),
            (7, "Forest"), (8, "Pastel Colors"), (9, "Wake up"), (10, "Bedtime"), (11, "Warm White"),
            (12, "Daylight"), (13, "Cool white"), (14, "Night light"), (15, "Focus"), (16, "Relax"),
            (17, "True colors"), (18, "TV time"), (19, "Plantgrowth"), (20, "Spring"), (21, "Summer"),
            (22, "Fall"), (23, "Deepdive"), (24, "Jungle"), (25, "Mojito"), (26, "Club"),
            (27, "Christmas"), (28, "Halloween"), (29, "Candlelight"), (30, "Golden white"),
            (31, "Pulse"), (32, "Steampunk")
        ];

        /// <summary>Scenes supported by tunable/dimmable white WiZ lights (no RGB).</summary>
        internal static readonly HashSet<int> WizWhiteScenes = [6, 9, 10, 11, 12, 13, 14, 15, 16, 29, 30];

        internal static bool SupportsWizScene(DeviceItem device, int sceneId) =>
            device.Type is DeviceType.LightRGB or DeviceType.LightRGBCT || WizWhiteScenes.Contains(sceneId);

        internal static void SetWizScene(DeviceItem device, int sceneId)
        {
            if (string.IsNullOrWhiteSpace(device.NetworkAddress) || !SupportsWizScene(device, sceneId))
                return;

            device.On = true;
            string ip = device.NetworkAddress;
            _ = Task.Run(async () =>
            {
                try
                {
                    await WizLan.SetPilotAsync(ip, new Dictionary<string, object> { ["state"] = true, ["sceneId"] = sceneId, ["speed"] = GetWizSceneSpeed() }).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    MarkDeviceOffline(device, "Send failed");
                }
            });
        }

        /// <summary>Ends a running WiZ scene by restoring the last known color or white tone.</summary>
        internal static void StopWizScene(DeviceItem device)
        {
            var flags = device.Type is DeviceType.LightRGB || (device.Type is DeviceType.LightRGBCT && device.LightColorTemperature <= 0)
                ? DeviceChangeFlags.Color | DeviceChangeFlags.Brightness
                : DeviceChangeFlags.ColorTemperature | DeviceChangeFlags.Brightness;
            _ = SetWizDeviceValues(device, flags);
        }

        /// <summary>Maps the shared effect speed slider to the WiZ scene speed (20-200).</summary>
        private static int GetWizSceneSpeed() =>
            Math.Clamp((int)Math.Round(20 + LightEffectEngine.SpeedFraction * 180), 20, 200);

        private static byte FromWizDimming(int percent) =>
            (byte)Math.Clamp((int)Math.Round(percent / 100.0 * 254), 1, 254);

        internal static int ToWizDimming(int brightness) =>
            Math.Clamp((int)Math.Round(brightness / 254.0 * 100), 10, 100);

        private static DeviceType GetWizDefaultType(string moduleName)
        {
            string m = moduleName.ToUpperInvariant();
            if (m.Contains("RGB")) return DeviceType.LightRGBCT;
            if (m.Contains("TW")) return DeviceType.LightCT;
            return string.IsNullOrEmpty(m) ? DeviceType.LightRGBCT : DeviceType.LightWhite;
        }

        private static async Task DiscoverWizDevices()
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var found = await WizLan.ScanAsync(TimeSpan.FromSeconds(4), cts.Token).ConfigureAwait(false);
                bool added = false;

                foreach (var w in found)
                {
                    lock (_lockObject)
                    {
                        var existing = _devices.Find(x => x.Identifier == w.Mac);
                        if (existing is not null)
                        {
                            existing.SourceType = DeviceSourceType.Wiz;
                            existing.NetworkAddress = w.Ip;
                            continue;
                        }
                    }

                    string moduleName = await WizLan.GetModuleNameAsync(w.Ip, cts.Token).ConfigureAwait(false);
                    var savedInfo = _devicesInfo.Find(x => x.Identifier == w.Mac);
                    string suffix = w.Mac.Length > 4 ? w.Mac[^4..] : w.Mac;
                    string label = savedInfo is { IsNameCustomized: true } && !string.IsNullOrEmpty(savedInfo.Label)
                        ? savedInfo.Label
                        : $"WiZ {suffix.ToUpperInvariant()}";

                    var newDevice = new DeviceItem(w.Mac, moduleName, w.Ip, w.Mac, label, "light",
                        savedInfo?.SortPosition ?? _devices.Count + 1, savedInfo?.Favorite ?? false,
                        savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                        true, savedInfo?.Calls ?? 0, savedInfo?.Hide ?? false, true, false,
                        Android.Graphics.Color.White, 254)
                    {
                        SourceType = DeviceSourceType.Wiz,
                        WifiSSID = GetCurrentSSID(),
                        Type = GetWizDefaultType(moduleName),
                        IsOnline = true,
                        IsNameCustomized = savedInfo?.IsNameCustomized ?? false
                    };

                    AddDeviceItem(newDevice);
                    _saveRequired = true;
                    added = true;
                }

                if (added)
                    NotifyItemsBulkUpdated();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static async Task PollWizDevice(DeviceItem device, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(device.NetworkAddress))
                return;

            if (CanSkipWizPoll(device))
                return;

            var status = await WizLan.GetStatusAsync(device.NetworkAddress, token).ConfigureAwait(false);
            if (status is null)
                throw new TimeoutException("WiZ device did not answer");

            ApplyWizStatus(device, status);
        }

        private static void ApplyWizStatus(DeviceItem device, WizLan.WizStatus status)
        {
            if (IsDeviceUpdating(device.ID))
                return;

            bool stateChanged;
            lock (_lockObject)
            {
                stateChanged = MarkDeviceOnlineInternal(device);

                if (IsDeviceUpdating(device.ID))
                    return;

                if (device.On != status.On)
                {
                    device.On = status.On;
                    stateChanged = true;
                }

                if (status.Dimming > 0)
                {
                    byte brightness = FromWizDimming(status.Dimming);
                    if (device.LightBrightness != brightness)
                    {
                        device.LightBrightness = brightness;
                        stateChanged = true;
                    }
                }

                if (status.Temp > 0)
                {
                    stateChanged |= ApplyReportedColorTemperature(device, 1000000 / status.Temp);
                }
                else if (status.R + status.G + status.B > 0)
                {
                    var color = Android.Graphics.Color.Rgb(status.R, status.G, status.B);
                    if (device.LightColor.ToArgb() != color.ToArgb())
                    {
                        device.LightColor = color;
                        stateChanged = true;
                    }
                }
            }

            if (stateChanged)
            {
                var deviceId = device.ID;
                _mainHandler.Post(() =>
                {
                    try { ItemUpdated?.Invoke(null, deviceId); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }

        private static async Task SetWizDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(device.NetworkAddress))
                    return;

                var p = new Dictionary<string, object> { ["state"] = device.On };
                if (device.On)
                {
                    if (changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                        p["dimming"] = ToWizDimming(device.LightBrightness);

                    if (changeFlags.HasFlag(DeviceChangeFlags.Color))
                    {
                        var c = device.LightColor;
                        p["r"] = (int)c.R;
                        p["g"] = (int)c.G;
                        p["b"] = (int)c.B;
                    }
                    else if (changeFlags.HasFlag(DeviceChangeFlags.ColorTemperature) && device.LightColorTemperature > 0)
                    {
                        p["temp"] = Math.Clamp(1000000 / device.LightColorTemperature, 2200, 6500);
                    }
                }

                await WizLan.SetPilotAsync(device.NetworkAddress, p).ConfigureAwait(false);
            }
            catch (Exception)
            {
                MarkDeviceOffline(device, "Send failed");
            }
        }

        internal static Task SendWizColorAsync(DeviceItem device, int r, int g, int b, int? brightness)
        {
            if (string.IsNullOrWhiteSpace(device.NetworkAddress))
                return Task.CompletedTask;

            var p = new Dictionary<string, object> { ["state"] = true, ["r"] = r, ["g"] = g, ["b"] = b };
            if (brightness is int bri)
                p["dimming"] = ToWizDimming(bri);
            return WizLan.SetPilotAsync(device.NetworkAddress, p);
        }

        internal static Task SendWizBrightnessAsync(DeviceItem device, int brightness)
        {
            if (string.IsNullOrWhiteSpace(device.NetworkAddress))
                return Task.CompletedTask;

            return WizLan.SetPilotAsync(device.NetworkAddress,
                new Dictionary<string, object> { ["state"] = true, ["dimming"] = ToWizDimming(brightness) });
        }
    }
}
