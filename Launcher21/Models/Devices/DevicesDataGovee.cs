using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Minimal client for the Govee LAN API (UDP).
    /// Scan: multicast 239.255.255.250:4001, responses on local port 4002.
    /// Control: unicast to device port 4003, status responses on local port 4002.
    /// </summary>
    internal static class GoveeLan
    {
        private const string MulticastAddress = "239.255.255.250";
        private const int ScanPort = 4001;
        private const int ListenPort = 4002;
        private const int ControlPort = 4003;

        // Port 4002 can only be bound once at a time -> serialize all receiving operations.
        private static readonly SemaphoreSlim _receiveLock = new(1, 1);

        internal sealed record GoveeFoundDevice(string Id, string Ip, string Sku);

        internal sealed record GoveeStatus(bool On, int Brightness, byte R, byte G, byte B, int ColorTemperatureKelvin);

        private static UdpClient CreateListener()
        {
            var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, ListenPort));
            return udp;
        }

        public static async Task<List<GoveeFoundDevice>> ScanAsync(TimeSpan duration, CancellationToken ct)
        {
            var result = new Dictionary<string, GoveeFoundDevice>();

            await _receiveLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using var udp = CreateListener();
                var request = Encoding.UTF8.GetBytes("{\"msg\":{\"cmd\":\"scan\",\"data\":{\"account_topic\":\"reserve\"}}}");
                var target = new IPEndPoint(IPAddress.Parse(MulticastAddress), ScanPort);
                await udp.SendAsync(request, request.Length, target).ConfigureAwait(false);
                await udp.SendAsync(request, request.Length, target).ConfigureAwait(false);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(duration);

                try
                {
                    while (!timeoutCts.IsCancellationRequested)
                    {
                        var received = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                        var found = ParseScan(received.Buffer);
                        if (found is not null)
                            result[found.Id] = found;
                    }
                }
                catch (OperationCanceledException)
                {
                    // Scan window elapsed
                }
            }
            finally
            {
                _receiveLock.Release();
            }

            return [.. result.Values];
        }

        public static async Task<GoveeStatus?> GetStatusAsync(string ip, CancellationToken ct, int timeoutMs = 2000)
        {
            await _receiveLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using var udp = CreateListener();
                var request = Encoding.UTF8.GetBytes("{\"msg\":{\"cmd\":\"devStatus\",\"data\":{}}}");
                await udp.SendAsync(request, request.Length, new IPEndPoint(IPAddress.Parse(ip), ControlPort)).ConfigureAwait(false);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeoutMs);

                try
                {
                    while (!timeoutCts.IsCancellationRequested)
                    {
                        var received = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                        if (!received.RemoteEndPoint.Address.Equals(IPAddress.Parse(ip)))
                            continue;

                        var status = ParseStatus(received.Buffer);
                        if (status is not null)
                            return status;
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // Device did not answer in time
                }

                return null;
            }
            finally
            {
                _receiveLock.Release();
            }
        }

        public static async Task SendAsync(string ip, string cmd, object data)
        {
            var json = JsonSerializer.Serialize(new { msg = new { cmd, data } });
            var bytes = Encoding.UTF8.GetBytes(json);
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(IPAddress.Parse(ip), ControlPort)).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends raw BLE packets through the LAN API (ptReal). Used for segment control on RGBIC devices.
        /// </summary>
        public static Task SendPtRealAsync(string ip, params byte[][] packets) =>
            SendAsync(ip, "ptReal", new { command = packets.Select(Convert.ToBase64String).ToArray() });

        private static GoveeFoundDevice? ParseScan(byte[] buffer)
        {
            try
            {
                using var doc = JsonDocument.Parse(buffer);
                var msg = doc.RootElement.GetProperty("msg");
                if (msg.GetProperty("cmd").GetString() != "scan")
                    return null;

                var data = msg.GetProperty("data");
                var ip = data.GetProperty("ip").GetString();
                var id = data.GetProperty("device").GetString();
                var sku = data.TryGetProperty("sku", out var skuEl) ? skuEl.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrEmpty(ip) || string.IsNullOrEmpty(id))
                    return null;

                return new GoveeFoundDevice(id, ip, sku);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static GoveeStatus? ParseStatus(byte[] buffer)
        {
            try
            {
                using var doc = JsonDocument.Parse(buffer);
                var msg = doc.RootElement.GetProperty("msg");
                if (msg.GetProperty("cmd").GetString() != "devStatus")
                    return null;

                var data = msg.GetProperty("data");
                bool on = data.GetProperty("onOff").GetInt32() == 1;
                int brightness = data.GetProperty("brightness").GetInt32();
                var color = data.GetProperty("color");
                byte r = (byte)color.GetProperty("r").GetInt32();
                byte g = (byte)color.GetProperty("g").GetInt32();
                byte b = (byte)color.GetProperty("b").GetInt32();
                int kelvin = data.TryGetProperty("colorTemInKelvin", out var kEl) ? kEl.GetInt32() : 0;

                return new GoveeStatus(on, brightness, r, g, b, kelvin);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public static partial class DataPoolDevices
    {
        private static byte FromGoveeBrightness(int percent) =>
            (byte)Math.Clamp((int)Math.Round(percent / 100.0 * 254), 1, 254);

        private static int ToGoveeBrightness(byte brightness) =>
            Math.Clamp((int)Math.Round(brightness / 254.0 * 100), 1, 100);

        private static async Task DiscoverGoveeDevices()
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var found = await GoveeLan.ScanAsync(TimeSpan.FromSeconds(4), cts.Token).ConfigureAwait(false);
                bool added = false;

                foreach (var g in found)
                {
                    lock (_lockObject)
                    {
                        var existing = _devices.Find(x => x.Identifier == g.Id);
                        if (existing is not null)
                        {
                            existing.SourceType = DeviceSourceType.Govee;
                            existing.NetworkAddress = g.Ip;
                            continue;
                        }
                    }

                    var savedInfo = _devicesInfo.Find(x => x.Identifier == g.Id);
                    string suffix = g.Id.Replace(":", "");
                    suffix = suffix.Length > 4 ? suffix[^4..] : suffix;
                    string label = savedInfo is { IsNameCustomized: true } && !string.IsNullOrEmpty(savedInfo.Label)
                        ? savedInfo.Label
                        : $"Govee {g.Sku} {suffix}".Replace("  ", " ").Trim();

                    var newDevice = new DeviceItem(g.Id, g.Sku, g.Ip, g.Id, label, "light",
                        savedInfo?.SortPosition ?? _devices.Count + 1, savedInfo?.Favorite ?? false,
                        savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                        true, savedInfo?.Calls ?? 0, savedInfo?.Hide ?? false, true, false,
                        Android.Graphics.Color.White, 254)
                    {
                        SourceType = DeviceSourceType.Govee,
                        WifiSSID = GetCurrentSSID(),
                        Type = savedInfo is not null && savedInfo.Type is DeviceType.LightRGB or DeviceType.LightCT or DeviceType.LightWhite or DeviceType.LightRGBCT
                            ? savedInfo.Type
                            : GetGoveeDefaultType(g.Sku),
                        IsOnline = true,
                        IsNameCustomized = savedInfo?.IsNameCustomized ?? false,
                        SegmentCount = savedInfo?.SegmentCount ?? 0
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

        private static async Task PollGoveeDevice(DeviceItem device, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(device.NetworkAddress))
                return;

            var status = await GoveeLan.GetStatusAsync(device.NetworkAddress, token).ConfigureAwait(false);
            if (status is null)
                throw new TimeoutException("Govee device did not answer");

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

                byte brightness = FromGoveeBrightness(status.Brightness);
                if (device.LightBrightness != brightness)
                {
                    device.LightBrightness = brightness;
                    stateChanged = true;
                }

                if (status.ColorTemperatureKelvin > 0)
                {
                    stateChanged |= ApplyReportedColorTemperature(device, 1000000 / status.ColorTemperatureKelvin);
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

        private const int GoveeCommandGapMs = 120;

        private static readonly Dictionary<string, DeviceType> GoveeModelTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["H60A6"] = DeviceType.LightRGBCT,
            ["H6008"] = DeviceType.LightRGBCT,
            ["H6006"] = DeviceType.LightCT,
            ["H6052"] = DeviceType.LightRGBCT,
            ["H6022"] = DeviceType.LightRGBCT,
            ["H6076"] = DeviceType.LightRGBCT,
            ["H6079"] = DeviceType.LightRGBCT,
            ["H607C"] = DeviceType.LightRGBCT,
            ["H7060"] = DeviceType.LightRGBCT,
            ["H70A1"] = DeviceType.LightRGBCT,
        };

        private static DeviceType GetGoveeDefaultType(string sku) =>
            GoveeModelTypes.TryGetValue(sku, out var type) ? type : DeviceType.LightRGB;

        private static async Task SetGoveeDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(device.NetworkAddress))
                    return;

                string ip = device.NetworkAddress;

                await GoveeLan.SendAsync(ip, "turn", new { value = device.On ? 1 : 0 }).ConfigureAwait(false);
                if (!device.On)
                    return;

                if (changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                {
                    await Task.Delay(GoveeCommandGapMs).ConfigureAwait(false);
                    await GoveeLan.SendAsync(ip, "brightness", new { value = ToGoveeBrightness(device.LightBrightness) }).ConfigureAwait(false);
                }

                if (changeFlags.HasFlag(DeviceChangeFlags.Color))
                {
                    await Task.Delay(GoveeCommandGapMs).ConfigureAwait(false);
                    var c = device.LightColor;
                    await GoveeLan.SendAsync(ip, "colorwc", new
                    {
                        color = new { r = (int)c.R, g = (int)c.G, b = (int)c.B },
                        colorTemInKelvin = 0
                    }).ConfigureAwait(false);

                    Android.Util.Log.Debug("Launcher21.Govee", $"{device.Label}: colorwc r={c.R} g={c.G} b={c.B}");
                }
                else if (changeFlags.HasFlag(DeviceChangeFlags.ColorTemperature) && device.LightColorTemperature > 0)
                {
                    await Task.Delay(GoveeCommandGapMs).ConfigureAwait(false);
                    int kelvin = Math.Clamp(1000000 / device.LightColorTemperature, 2000, 9000);
                    await GoveeLan.SendAsync(ip, "colorwc", new
                    {
                        color = new { r = 0, g = 0, b = 0 },
                        colorTemInKelvin = kelvin
                    }).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                MarkDeviceOffline(device, "Send failed");
            }
        }
    }
}
