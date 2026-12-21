using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Push connections for WLED (WebSocket /ws) and Philips Hue (v2 event stream).
    /// HTTP polling stays active as safety net; pushed changes are applied immediately.
    /// </summary>
    public static partial class DataPoolDevices
    {
        private sealed class PushConnection
        {
            public CancellationTokenSource Cts { get; } = new();
            public Task? LoopTask { get; set; }
            /// <summary>True while the push channel is actually connected (not in reconnect backoff).</summary>
            public volatile bool Connected;
        }

        // While a push channel is connected, HTTP polling only runs as a rare safety net
        private static readonly TimeSpan PushSafetyPollInterval = TimeSpan.FromMinutes(5);
        private static readonly ConcurrentDictionary<string, DateTime> _lastPushSafetyPoll = new();

        /// <summary>
        /// Returns true when the regular poll can be skipped because the device is updated via a connected push channel.
        /// </summary>
        private static bool CanSkipPollForPush(ConcurrentDictionary<string, PushConnection> dict, string? key, DeviceItem device)
        {
            if (string.IsNullOrEmpty(key) || !device.IsOnline) return false;
            if (!dict.TryGetValue(key, out var conn) || !conn.Connected || conn.LoopTask is not { IsCompleted: false }) return false;
            var now = DateTime.UtcNow;
            if (_lastPushSafetyPoll.TryGetValue(device.ID, out var last) && now - last < PushSafetyPollInterval) return true;
            _lastPushSafetyPoll[device.ID] = now;
            return false;
        }

        private static readonly ConcurrentDictionary<string, PushConnection> _wledSockets = new();
        private static readonly ConcurrentDictionary<string, PushConnection> _hueStreams = new();

        // Hue bridges use a self-signed certificate; the fingerprint pinned during pairing is verified
        private static readonly HttpClient _hueStreamClient = new(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = DevicesDataPhilipsHue.ValidateBridgeCertificate
        })
        { Timeout = Timeout.InfiniteTimeSpan };

        private static void StopPushConnections()
        {
            StopWizPushListener();
            foreach (var dict in new[] { _wledSockets, _hueStreams, _haSockets })
            {
                foreach (var key in dict.Keys.ToList())
                {
                    if (dict.TryRemove(key, out var conn))
                    {
                        try { conn.Cts.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                }
            }
        }

        private static bool EnsurePushConnection(
            ConcurrentDictionary<string, PushConnection> dict, string key, Func<PushConnection, Task> loop)
        {
            if (dict.TryGetValue(key, out var existing))
            {
                if (existing.LoopTask is { IsCompleted: false }) return false;
                dict.TryRemove(key, out _);
                try { existing.Cts.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            var conn = new PushConnection();
            dict[key] = conn;
            conn.LoopTask = Task.Run(() => loop(conn));
            return true;
        }

        private static async Task<bool> PushBackoffAsync(int attempt, CancellationToken token)
        {
            int delay = Math.Min(2_000 << Math.Min(attempt - 1, 4), 30_000);
            try { await Task.Delay(delay, token); return true; }
            catch (OperationCanceledException) { return false; }
        }

        // -----------------------------------------------------------------------------------------
        // WLED
        // -----------------------------------------------------------------------------------------

        private static void EnsureWledWebSocket(string networkAddress)
        {
            if (string.IsNullOrEmpty(networkAddress)) return;
            EnsurePushConnection(_wledSockets, networkAddress, conn => RunWledWebSocketLoopAsync(networkAddress, conn));
        }

        private static Uri BuildWledWsUri(string networkAddress)
        {
            var addr = networkAddress.TrimEnd('/');
            if (addr.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                addr = addr["http://".Length..];
            else if (addr.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
                addr = addr["ws://".Length..];
            return new Uri("ws://" + addr + "/ws");
        }

        private static async Task RunWledWebSocketLoopAsync(string networkAddress, PushConnection conn)
        {
            int attempts = 0;
            while (!conn.Cts.Token.IsCancellationRequested)
            {
                using var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                try
                {
                    await ws.ConnectAsync(BuildWledWsUri(networkAddress), conn.Cts.Token);
                    attempts = 0;
                    conn.Connected = true;

                    var buffer = new byte[16_384];
                    using var ms = new MemoryStream();
                    while (ws.State == WebSocketState.Open && !conn.Cts.Token.IsCancellationRequested)
                    {
                        ms.SetLength(0);
                        WebSocketReceiveResult result;
                        do
                        {
                            result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), conn.Cts.Token);
                            if (result.MessageType == WebSocketMessageType.Close) break;
                            ms.Write(buffer, 0, result.Count);
                        }
                        while (!result.EndOfMessage);

                        if (result.MessageType == WebSocketMessageType.Close) break;
                        if (result.MessageType != WebSocketMessageType.Text) continue;

                        var json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                        if (!string.IsNullOrWhiteSpace(json))
                            ProcessWledWsMessage(networkAddress, json);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                finally
                {
                    conn.Connected = false;
                    try
                    {
                        if (ws.State == WebSocketState.Open)
                            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, string.Empty, CancellationToken.None);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                attempts++;
                if (!await PushBackoffAsync(attempts, conn.Cts.Token)) break;
            }
        }

        private static void ProcessWledWsMessage(string networkAddress, string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("state", out var state) ||
                    state.ValueKind != JsonValueKind.Object)
                    return;

                var updatedIds = new List<string>();

                lock (_lockObject)
                {
                    foreach (var device in _devices.Where(d =>
                        d.SourceType == DeviceSourceType.WLED && d.NetworkAddress == networkAddress))
                    {
                        if (IsDeviceUpdating(device.ID)) continue;

                        bool changed = MarkDeviceOnlineInternal(device);

                        if (state.TryGetProperty("on", out var onEl) &&
                            onEl.ValueKind is JsonValueKind.True or JsonValueKind.False &&
                            device.On != onEl.GetBoolean())
                        {
                            device.On = onEl.GetBoolean();
                            if (!device.On) LightEffectEngine.StopEffect(new List<DeviceItem> { device });
                            changed = true;
                        }

                        if (state.TryGetProperty("bri", out var briEl) && briEl.ValueKind == JsonValueKind.Number)
                        {
                            int bri = briEl.GetInt32();
                            byte converted = bri <= 0 ? (byte)1 : (byte)Math.Min(bri, 254);
                            if (device.LightBrightness != converted && !LightEffectEngine.IsEffectActiveFor(device))
                            {
                                device.LightBrightness = converted;
                                changed = true;
                            }
                        }

                        int preset = -1;
                        if (state.TryGetProperty("ps", out var psEl) && psEl.ValueKind == JsonValueKind.Number)
                            preset = psEl.GetInt32();
                        if (state.TryGetProperty("ps", out _) && device.LightPreset != preset)
                        {
                            device.LightPreset = preset;
                            changed = true;
                        }

                        if (preset <= 0 &&
                            state.TryGetProperty("seg", out var segs) &&
                            segs.ValueKind == JsonValueKind.Array && segs.GetArrayLength() > 0)
                        {
                            var seg = segs[0];

                            if (seg.TryGetProperty("fx", out var fxEl) && fxEl.ValueKind == JsonValueKind.Number &&
                                device.LightEffect != fxEl.GetInt32())
                            {
                                device.LightEffect = fxEl.GetInt32();
                                changed = true;
                            }

                            if (seg.TryGetProperty("col", out var cols) &&
                                cols.ValueKind == JsonValueKind.Array && cols.GetArrayLength() > 0 &&
                                cols[0].ValueKind == JsonValueKind.Array && cols[0].GetArrayLength() >= 3)
                            {
                                var c = cols[0];
                                var newColor = Android.Graphics.Color.Rgb(c[0].GetInt32(), c[1].GetInt32(), c[2].GetInt32());
                                int w = c.GetArrayLength() > 3 ? c[3].GetInt32() : 0;

                                if (device.LightColor.ToArgb() != newColor.ToArgb())
                                {
                                    device.LightColor = newColor;
                                    changed = true;
                                }
                                if (device.LightWhiteIntensity != w)
                                {
                                    device.LightWhiteIntensity = w;
                                    changed = true;
                                }
                            }
                        }

                        if (changed) updatedIds.Add(device.ID);
                    }
                }

                PostItemUpdates(updatedIds);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // -----------------------------------------------------------------------------------------
        // Philips Hue
        // -----------------------------------------------------------------------------------------

        private static void EnsureHueEventStream(string bridgeIp, string? apiKey)
        {
            if (string.IsNullOrEmpty(bridgeIp) || string.IsNullOrEmpty(apiKey)) return;
            EnsurePushConnection(_hueStreams, bridgeIp, conn => RunHueEventStreamLoopAsync(bridgeIp, apiKey, conn));
        }

        private static async Task RunHueEventStreamLoopAsync(string bridgeIp, string apiKey, PushConnection conn)
        {
            int attempts = 0;
            while (!conn.Cts.Token.IsCancellationRequested)
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, $"https://{bridgeIp}/eventstream/clip/v2");
                    request.Headers.Add("hue-application-key", apiKey);
                    request.Headers.Accept.ParseAdd("text/event-stream");

                    using var response = await _hueStreamClient.SendAsync(
                        request, HttpCompletionOption.ResponseHeadersRead, conn.Cts.Token);
                    response.EnsureSuccessStatusCode();

                    using var stream = await response.Content.ReadAsStreamAsync(conn.Cts.Token);
                    using var reader = new StreamReader(stream);
                    attempts = 0;
                    conn.Connected = true;

                    while (!conn.Cts.Token.IsCancellationRequested)
                    {
                        // The bridge sends keep-alives; a long silence means a dead connection
                        using var lineCts = CancellationTokenSource.CreateLinkedTokenSource(conn.Cts.Token);
                        lineCts.CancelAfter(TimeSpan.FromMinutes(3));

                        string? line = await reader.ReadLineAsync(lineCts.Token);
                        if (line is null) break;

                        if (line.StartsWith("data:", StringComparison.Ordinal))
                            ProcessHueEvent(bridgeIp, line[5..].Trim());
                    }
                }
                catch (OperationCanceledException) when (conn.Cts.Token.IsCancellationRequested) { conn.Connected = false; break; }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                conn.Connected = false;

                attempts++;
                if (!await PushBackoffAsync(attempts, conn.Cts.Token)) break;
            }
        }

        private static void ProcessHueEvent(string bridgeIp, string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return;

                var updatedIds = new List<string>();
                var offlineDevices = new List<DeviceItem>();

                lock (_lockObject)
                {
                    foreach (var evt in doc.RootElement.EnumerateArray())
                    {
                        if (!evt.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                            continue;

                        foreach (var entry in data.EnumerateArray())
                        {
                            string? type = entry.TryGetProperty("type", out var typeEl) ? typeEl.GetString() : null;

                            if (type is "motion" or "contact" or "temperature" or "light_level" or "device_power" or "zigbee_connectivity"
                                && entry.TryGetProperty("owner", out var sOwner) && sOwner.TryGetProperty("rid", out var sRid)
                                && sRid.GetString() is { Length: > 0 } sensorDeviceId)
                            {
                                var sensorDevice = _devices.FirstOrDefault(d =>
                                    IsHueSensor(d) && d.NetworkAddress == bridgeIp && d.SourceId == sensorDeviceId);
                                if (sensorDevice is not null)
                                {
                                    if (type == "zigbee_connectivity")
                                    {
                                        string? cst = entry.TryGetProperty("status", out var cstEl) ? cstEl.GetString() : null;
                                        if (cst == "connected") { if (MarkDeviceOnlineInternal(sensorDevice)) updatedIds.Add(sensorDevice.ID); }
                                        else if (!string.IsNullOrEmpty(cst) && ShouldMarkDeviceOffline(sensorDevice)) offlineDevices.Add(sensorDevice);
                                    }
                                    else
                                    {
                                        sensorDevice.RegisterReport(() => $"Hue-Push: {type}");
                                        if (ApplyHueSensorResource(sensorDevice, entry))
                                            updatedIds.Add(sensorDevice.ID);
                                    }
                                    continue;
                                }
                            }
                            string? lightId = null;
                            if (type == "light")
                            {
                                lightId = entry.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                            }
                            else if (type == "zigbee_connectivity" &&
                                entry.TryGetProperty("owner", out var ownerEl) &&
                                ownerEl.TryGetProperty("rid", out var ridEl) &&
                                ridEl.GetString() is { Length: > 0 } ownerId)
                            {
                                DevicesDataPhilipsHue.OwnerToLightId.TryGetValue(ownerId, out lightId);
                            }
                            if (string.IsNullOrEmpty(lightId)) continue;

                            var device = _devices.FirstOrDefault(d =>
                                d.SourceType == DeviceSourceType.PhilipsHue &&
                                d.NetworkAddress == bridgeIp &&
                                d.HueLightId == lightId);
                            if (device is null || IsDeviceUpdating(device.ID)) continue;

                            if (type == "zigbee_connectivity")
                            {
                                string? status = entry.TryGetProperty("status", out var stEl) ? stEl.GetString() : null;
                                if (status == "connected")
                                {
                                    if (MarkDeviceOnlineInternal(device)) updatedIds.Add(device.ID);
                                }
                                else if (!string.IsNullOrEmpty(status) && ShouldMarkDeviceOffline(device))
                                {
                                    offlineDevices.Add(device);
                                }
                                continue;
                            }

                            if (type != "light") continue;

                            bool changed = false;

                            if (entry.TryGetProperty("on", out var onObj) &&
                                onObj.TryGetProperty("on", out var onEl) &&
                                onEl.ValueKind is JsonValueKind.True or JsonValueKind.False &&
                                device.On != onEl.GetBoolean())
                            {
                                device.On = onEl.GetBoolean();
                                if (!device.On) LightEffectEngine.StopEffect(new List<DeviceItem> { device });
                                changed = true;
                            }

                            if (entry.TryGetProperty("dimming", out var dim) &&
                                dim.TryGetProperty("brightness", out var briEl) &&
                                briEl.ValueKind == JsonValueKind.Number)
                            {
                                byte bri = (byte)Math.Clamp((int)Math.Round(briEl.GetDouble() / 100.0 * 253 + 1), 1, 254);
                                if (device.LightBrightness != bri && !LightEffectEngine.IsEffectActiveFor(device))
                                {
                                    device.LightBrightness = bri;
                                    changed = true;
                                }
                            }

                            if (entry.TryGetProperty("color_temperature", out var ct) &&
                                ct.TryGetProperty("mirek", out var mirekEl) &&
                                mirekEl.ValueKind == JsonValueKind.Number)
                            {
                                changed |= ApplyReportedColorTemperature(device, mirekEl.GetInt32());
                            }

                            if (changed) updatedIds.Add(device.ID);
                        }
                    }
                }

                foreach (var device in offlineDevices)
                    MarkDeviceOffline(device, "Not reachable (Zigbee)");

                PostItemUpdates(updatedIds);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void PostItemUpdates(List<string> ids)
        {
            if (ids.Count == 0) return;
            _mainHandler.Post(() =>
            {
                try { foreach (var id in ids) ItemUpdated?.Invoke(null, id); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
    }
}
