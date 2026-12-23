using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        // WebSocket connections keyed by NetworkAddress (e.g., "http://192.168.1.100/")
        private static readonly ConcurrentDictionary<string, ShellyWsConnection> _shellyWebSockets = new();

        // Last WS update timestamp per Device ID — used to decide if HTTP polling can be skipped
        private static readonly ConcurrentDictionary<string, DateTime> _wsLastUpdate = new();

        // A WS update within this window is considered "fresh" → HTTP poll skipped
        private static readonly TimeSpan WsFreshnessThreshold =
            TimeSpan.FromSeconds(StatusPollingIntervalSeconds * 2.5);

        // -----------------------------------------------------------------------------------------
        // Internal WS connection handle
        // -----------------------------------------------------------------------------------------

        private sealed class ShellyWsConnection : IAsyncDisposable
        {
            public string NetworkAddress { get; }
            public CancellationTokenSource Cts { get; } = new();
            public Task? ReceiveTask { get; set; }
            public DateTime ConnectedAt { get; set; } = DateTime.MinValue;
            public int ReconnectAttempts { get; set; }
            /// <summary>True while the WebSocket handshake has succeeded and the receive loop is running.</summary>
            public bool IsConnected { get; set; }

            public ShellyWsConnection(string networkAddress) => NetworkAddress = networkAddress;

            public async ValueTask DisposeAsync()
            {
                Cts.Cancel();
                if (ReceiveTask != null)
                    try { await ReceiveTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                Cts.Dispose();
            }
        }

        // -----------------------------------------------------------------------------------------
        // Public lifecycle API
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// Returns true if a WebSocket last updated this device recently enough
        /// that the HTTP polling cycle can be skipped.
        /// </summary>
        internal static bool IsWebSocketFresh(DeviceItem device)
        {
            if (!_wsLastUpdate.TryGetValue(device.ID, out var ts)) return false;

            // Connected socket that already delivered state since (re)connect: Shelly only pushes on change,
            // so silence means "unchanged" — HTTP polling only as rare safety net
            if (device.IsOnline &&
                !string.IsNullOrEmpty(device.NetworkAddress) &&
                _shellyWebSockets.TryGetValue(device.NetworkAddress, out var live) &&
                live.IsConnected && live.ReceiveTask is { IsCompleted: false } &&
                ts >= live.ConnectedAt)
            {
                var now = DateTime.UtcNow;
                if (_lastPushSafetyPoll.TryGetValue(device.ID, out var last) && now - last < PushSafetyPollInterval) return true;
                _lastPushSafetyPoll[device.ID] = now;
                return false;
            }

            if ((DateTime.Now - ts) >= WsFreshnessThreshold) return false;

            // Also require the gateway WS to be currently connected.
            // If the loop is alive but in reconnect backoff, IsConnected is false and we
            // fall through to HTTP polling so state changes are not missed during the gap.
            if (!string.IsNullOrEmpty(device.NetworkAddress) &&
                _shellyWebSockets.TryGetValue(device.NetworkAddress, out var conn) &&
                !conn.IsConnected)
                return false;

            return true;
        }

        /// <summary>
        /// Ensures WebSocket connections exist for all Gen2+ Shelly main devices.
        /// Only effective after DataPoolDevices has been initialized.
        /// </summary>
        public static void StartShellyWebSockets()
        {
            if (!_isInitialized) return;
            if (!IsLocalNetworkAvailable()) return;

            List<string> addresses;
            lock (_lockObject)
            {
                addresses = _devices
                    .Where(d => d.SourceType == DeviceSourceType.Shelly &&
                                d.ShellyGen >= 2 &&
                                !string.IsNullOrEmpty(d.NetworkAddress))
                    .Select(d => d.NetworkAddress)
                    .Distinct()
                    .ToList();
            }

            foreach (var addr in addresses)
                EnsureShellyWebSocket(addr);
        }

        /// <summary>
        /// Stops and disposes all active WebSocket connections.
        /// Call when the devices page is hidden or the network changes.
        /// </summary>
        public static void StopShellyWebSockets()
        {
            var keys = _shellyWebSockets.Keys.ToList();
            foreach (var key in keys)
            {
                if (_shellyWebSockets.TryRemove(key, out var conn))
                    _ = conn.DisposeAsync();
            }
            _wsLastUpdate.Clear();
        }

        // -----------------------------------------------------------------------------------------
        // Internal connection management
        // -----------------------------------------------------------------------------------------

        private static void EnsureShellyWebSocket(string networkAddress)
        {
            if (string.IsNullOrEmpty(networkAddress)) return;

            if (_shellyWebSockets.TryGetValue(networkAddress, out var existing))
            {
                if (existing.ReceiveTask is { IsCompleted: false })
                    return; // still alive

                // Dead connection — remove and recreate
                _shellyWebSockets.TryRemove(networkAddress, out _);
                _ = existing.DisposeAsync();
            }

            var conn = new ShellyWsConnection(networkAddress);
            _shellyWebSockets[networkAddress] = conn;
            conn.ReceiveTask = Task.Run(() => RunShellyWebSocketLoopAsync(networkAddress, conn));
        }

        private static async Task RunShellyWebSocketLoopAsync(string networkAddress, ShellyWsConnection conn)
        {
            const int BaseDelayMs = 2_000;
            const int MaxDelayMs = 60_000;

            while (!conn.Cts.Token.IsCancellationRequested)
            {
                using var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);

                try
                {
                    var wsUri = BuildShellyWsUri(networkAddress);
                    await ws.ConnectAsync(wsUri, conn.Cts.Token);

                    conn.ConnectedAt = DateTime.Now;
                    conn.ReconnectAttempts = 0;
                    conn.IsConnected = true;

                    // Request full initial state so the device is immediately up-to-date
                    await SendWsRpcAsync(ws, 1, "Shelly.GetStatus", conn.Cts.Token);

                    await ReceiveShellyWsMessagesAsync(ws, networkAddress, conn.Cts.Token);
                }
                catch (OperationCanceledException) { break; }
                catch { /* connection error — fall through to reconnect */ }
                finally
                {
                    conn.IsConnected = false;
                    try
                    {
                        if (ws.State == WebSocketState.Open)
                            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure,
                                string.Empty, CancellationToken.None);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                if (conn.Cts.Token.IsCancellationRequested) break;

                // Exponential back-off before the next reconnect attempt
                conn.ReconnectAttempts++;
                int delay = Math.Min(BaseDelayMs << Math.Min(conn.ReconnectAttempts - 1, 5), MaxDelayMs);
                try { await Task.Delay(delay, conn.Cts.Token); }
                catch (OperationCanceledException) { break; }
            }
        }

        private static async Task ReceiveShellyWsMessagesAsync(
            ClientWebSocket ws, string networkAddress, CancellationToken token)
        {
            var buffer = new byte[16_384];
            using var ms = new System.IO.MemoryStream();

            while (ws.State == WebSocketState.Open && !token.IsCancellationRequested)
            {
                ms.SetLength(0);
                WebSocketReceiveResult result;

                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token);

                    if (result.MessageType == WebSocketMessageType.Close)
                        return;

                    ms.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result.MessageType != WebSocketMessageType.Text) continue;

                var json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                if (!string.IsNullOrWhiteSpace(json))
                    ProcessShellyWsMessage(networkAddress, json);
            }
        }

        private static async Task SendWsRpcAsync(
            ClientWebSocket ws, int id, string method, CancellationToken token)
        {
            try
            {
                var json = $"{{\"id\":{id},\"src\":\"launcher21\",\"method\":\"{method}\"}}";
                var bytes = Encoding.UTF8.GetBytes(json);
                await ws.SendAsync(
                    new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static Uri BuildShellyWsUri(string networkAddress)
        {
            // "http://192.168.1.100/" → "ws://192.168.1.100/rpc"
            var addr = networkAddress.TrimEnd('/');
            if (addr.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                addr = "ws://" + addr["http://".Length..];
            else if (!addr.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
                addr = "ws://" + addr;
            return new Uri(addr + "/rpc");
        }

        // -----------------------------------------------------------------------------------------
        // Message parsing
        // -----------------------------------------------------------------------------------------

        private static void ProcessShellyWsMessage(string networkAddress, string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("method", out var methodEl))
                {
                    string? method = methodEl.GetString();

                    // NotifyStatus — device pushes partial state on change
                    if (method == "NotifyStatus" &&
                        root.TryGetProperty("params", out var paramsEl))
                    {
                        ApplyShellyWsUpdate(networkAddress, paramsEl);
                        return;
                    }

                    // NotifyEvent — BLE sensor state change (e.g. BLU D/W door open/close)
                    if (method == "NotifyEvent" &&
                        root.TryGetProperty("params", out var eventParamsEl))
                    {
#if DEBUG
                        // Gateway scripts (e.g. a BLE scanner script) can emit several events per
                        // second; only log the ones we actually process.
                        if (json.Contains("\"bthome", StringComparison.Ordinal))
                            System.Diagnostics.Debug.WriteLine(
                                $"[ShellyWS] NotifyEvent {networkAddress}: {json}");
#endif
                        ProcessBtHomeNotifyEvents(networkAddress, eventParamsEl);
                        return;
                    }
                }

                // Response to our Shelly.GetStatus RPC call (id=1)
                if (root.TryGetProperty("id", out var idEl) && idEl.GetInt32() == 1 &&
                    root.TryGetProperty("result", out var resultEl) &&
                    resultEl.ValueKind == JsonValueKind.Object)
                {
                    ApplyShellyWsUpdate(networkAddress, resultEl);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Applies a Shelly status payload (from NotifyStatus or GetStatus response)
        /// to all matching devices at <paramref name="networkAddress"/>.
        /// NotifyStatus payloads are partial — only changed components are present.
        /// </summary>
        private static void ApplyShellyWsUpdate(string networkAddress, JsonElement payload)
        {
            List<DeviceItem> devicesAtIp;
            lock (_lockObject)
            {
                devicesAtIp = _devices
                    .Where(d => d.NetworkAddress == networkAddress &&
                                d.SourceType == DeviceSourceType.Shelly)
                    .ToList();
            }
            if (devicesAtIp.Count == 0) return;

            // ---- Parse all components present in the payload --------------------------------

            bool? globalOn = null;
            byte? globalBrightness = null;

            // channel → on/off state
            var switchStates = new Dictionary<int, bool>();
            // channel → (on, brightness?)
            var lightStates = new Dictionary<int, (bool On, byte? Brightness)>();
            // channel → cover opening position (0-100)
            var coverStates = new Dictionary<int, int>();
            // "Type_Id" → (value, unit) for sensor badge updates
            var sensorUpdates = new Dictionary<string, (float Value, string Unit)>();
            // "Type_Id" → xpercent from Shelly voltmeter API (device-calculated percentage)
            var xpercentUpdates = new Dictionary<string, float>();
            // bthomesensor component index → raw value for ShellyBluetooth device updates
            var btHomeSensorUpdates = new Dictionary<int, double>();

            foreach (var prop in payload.EnumerateObject())
            {
                try
                {
                    if (prop.Name.StartsWith("switch:") && prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        int ch = GetIdFromKey(prop.Name);
                        if (prop.Value.TryGetProperty("output", out var output))
                        {
                            bool isOn = output.GetBoolean();
                            switchStates[ch] = isOn;
                            if (ch == 0) globalOn = isOn;
                        }
                        if (prop.Value.TryGetProperty("apower", out var apower) &&
                            apower.ValueKind == JsonValueKind.Number)
                            sensorUpdates[$"Power_{ch}"] = ((float)apower.GetDouble(), " W");
                        if (prop.Value.TryGetProperty("voltage", out var voltage) &&
                            voltage.ValueKind == JsonValueKind.Number)
                            sensorUpdates[$"Voltage_{ch}"] = ((float)voltage.GetDouble(), " V");
                    }
                    else if (prop.Name.StartsWith("light:") && prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        int ch = GetIdFromKey(prop.Name);
                        bool lightOn = prop.Value.TryGetProperty("output", out var lo) && lo.GetBoolean();
                        byte? lightBri = null;
                        if (prop.Value.TryGetProperty("brightness", out var bri) &&
                            bri.ValueKind == JsonValueKind.Number)
                            lightBri = (byte)Math.Clamp(
                                (int)Math.Round(bri.GetDouble() / 100.0 * 253 + 1), 1, 254);
                        lightStates[ch] = (lightOn, lightBri);
                        if (ch == 0) { globalOn = lightOn; globalBrightness = lightBri; }
                    }
                    else if (prop.Name.StartsWith("cover:") && prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        // Partial notifications may omit current_pos while moving; only apply complete info
                        int coverId = GetIdFromKey(prop.Name);
                        if (prop.Value.TryGetProperty("current_pos", out var cp) && cp.ValueKind == JsonValueKind.Number)
                            coverStates[coverId] = Math.Clamp(cp.GetInt32(), 0, 100);
                        else if (prop.Value.TryGetProperty("state", out var cs) && cs.ValueKind == JsonValueKind.String
                                 && cs.GetString() is "open" or "closed")
                            coverStates[coverId] = cs.GetString() == "open" ? 100 : 0;
                    }
                    else if (prop.Name.StartsWith("temperature:") &&
                             prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        int id = GetIdFromKey(prop.Name);
                        string tempKey = UnitsService.IsImperial ? "tF" : "tC";
                        string unit = UnitsService.GetTempUnit();
                        if (prop.Value.TryGetProperty(tempKey, out var tVal) &&
                            tVal.ValueKind == JsonValueKind.Number)
                            sensorUpdates[$"Temperature_{id}"] = ((float)tVal.GetDouble(), unit);
                    }
                    else if (prop.Name.StartsWith("humidity:") &&
                             prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        int id = GetIdFromKey(prop.Name);
                        if (prop.Value.TryGetProperty("rh", out var rh) &&
                            rh.ValueKind == JsonValueKind.Number)
                            sensorUpdates[$"Humidity_{id}"] = ((float)rh.GetDouble(), " %");
                    }
                    else if (prop.Name.StartsWith("input:") &&
                             prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        int id = GetIdFromKey(prop.Name);
                        if (prop.Value.TryGetProperty("percent", out var pct) &&
                            pct.ValueKind == JsonValueKind.Number)
                        {
                            sensorUpdates[$"InputAnalog_{id}"] = ((float)pct.GetDouble(), "%");
                        }
                        else if (prop.Value.TryGetProperty("state", out var state))
                        {
                            float val = state.ValueKind == JsonValueKind.True ? 1f :
                                        state.ValueKind == JsonValueKind.False ? 0f :
                                        state.ValueKind == JsonValueKind.Number
                                            ? (float)state.GetDouble() : 0f;
                            sensorUpdates[$"InputDigital_{id}"] = (val, string.Empty);
                        }
                    }
                    else if (prop.Name.StartsWith("voltmeter:") &&
                             prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        int id = GetIdFromKey(prop.Name);
                        if (prop.Value.TryGetProperty("voltage", out var volt) &&
                            volt.ValueKind == JsonValueKind.Number)
                            sensorUpdates[$"Voltage_{id}"] = ((float)volt.GetDouble(), " V");
                        // ? NEW: Parse device-calculated percentage
                        if (prop.Value.TryGetProperty("xpercent", out var xpct) &&
                            xpct.ValueKind == JsonValueKind.Number)
                            xpercentUpdates[$"Voltage_{id}"] = (float)xpct.GetDouble();
                    }
                    else if (prop.Name.StartsWith("thermostat:") &&
                             prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        if (prop.Value.TryGetProperty("output", out var output))
                            globalOn = output.GetBoolean();
                        string tempKey = UnitsService.IsImperial ? "current_F" : "current_C";
                        string unit = UnitsService.GetTempUnit();
                        if (prop.Value.TryGetProperty(tempKey, out var ct) &&
                            ct.ValueKind == JsonValueKind.Number)
                            sensorUpdates[$"Temperature_0"] = ((float)ct.GetDouble(), unit);
                    }
                    else if (prop.Name.StartsWith("bthomesensor:") &&
                             prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        int bleId = GetIdFromKey(prop.Name);
                        if (prop.Value.TryGetProperty("value", out var val))
                        {
                            double numVal = val.ValueKind == JsonValueKind.True ? 1.0 :
                                            val.ValueKind == JsonValueKind.False ? 0.0 :
                                            val.ValueKind == JsonValueKind.Number
                                                ? val.GetDouble() : double.NaN;
                            if (!double.IsNaN(numVal))
                                btHomeSensorUpdates[bleId] = numVal;
                        }
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            // ---- Apply parsed values to device items ----------------------------------------

            var updatedIds = new List<string>();

            lock (_lockObject)
            {
                foreach (var device in devicesAtIp)
                {
                    bool changed = MarkDeviceOnlineInternal(device);

                    int ch = device.ShellyOutputChannel; // -1 = main device, ≥0 = virtual channel

                    bool? newOn = null;
                    byte? newBri = null;

                    if (ch >= 0)
                    {
                        // Virtual output-channel device (e.g. Shelly Uni ch1)
                        if (switchStates.TryGetValue(ch, out bool swOn)) newOn = swOn;
                        if (lightStates.TryGetValue(ch, out var ls)) { newOn = ls.On; newBri = ls.Brightness; }
                    }
                    else
                    {
                        // Main device — use switch:0 / light:0 or globalOn
                        if (globalOn.HasValue) newOn = globalOn;
                        if (globalBrightness.HasValue) newBri = globalBrightness;
                    }

                    if (device.Type == DeviceType.Cover && coverStates.TryGetValue(ch >= 0 ? ch : 0, out int coverPos))
                    {
                        newOn = coverPos > 0;
                        if (device.CoverPosition != coverPos)
                        {
                            device.CoverPosition = coverPos;
                            changed = true;
                        }
                    }

                    if (newOn.HasValue && device.On != newOn.Value)
                    {
                        device.On = newOn.Value;
                        changed = true;
                    }
                    if (newBri.HasValue && device.LightBrightness != newBri.Value)
                    {
                        device.LightBrightness = newBri.Value;
                        changed = true;
                    }

                    // Sensor badge updates — for main devices AND virtual channel devices
                    if (sensorUpdates.Count > 0 && device.Sensors?.Count > 0)
                    {
                        foreach (var (sensorKey, (value, unit)) in sensorUpdates)
                        {
                            var sep = sensorKey.LastIndexOf('_');
                            if (sep < 0 || !int.TryParse(sensorKey[(sep + 1)..], out int sensorId))
                                continue;
                            string sensorType = sensorKey[..sep];

                            var sensor = device.Sensors.FirstOrDefault(
                                s => s.Type == sensorType && s.Id == sensorId);
                            if (sensor == null) continue;

                            string newVal = value.ToString(
                                sensorType is "Temperature" or "Dewpoint" ? "F1" :
                                sensorType is "Voltage" ? "F2" : "F0",
                                System.Globalization.CultureInfo.InvariantCulture);

                            if (sensor.Value != newVal)
                            {
                                sensor.Value = newVal;
                                changed = true;
                            }
                            if (!string.IsNullOrEmpty(unit) && sensor.Unit != unit)
                            {
                                sensor.Unit = unit;
                                changed = true;
                            }
                            // ? NEW: Apply xpercent from Shelly voltmeter API
                            if (xpercentUpdates.TryGetValue(sensorKey, out float xpct))
                            {
                                sensor.XPercent = xpct;
                            }
                        }

                        if (changed)
                            device.SetSensorText(GetDefaultSensorValue(device, null, device.Type), keepRaw: true);
                    }

                    // Propagate updated sensor values to virtual sensor tiles so the tile
                    // reflects the WebSocket update immediately without waiting for HTTP polling.
                    // Virtual sensor devices (IDs: parentId + "_S_" + sensorType + "_" + sensorId)
                    // cache their own SensorValue which the tile binding reads directly.
                    if (changed && ch < 0 && sensorUpdates.Count > 0)
                    {
                        string virtualPrefix = device.ID + "_S_";
                        foreach (var virtualDevice in _devices.Where(d => d.ID.StartsWith(virtualPrefix, StringComparison.Ordinal)))
                        {
                            bool vChanged = false;
                            foreach (var (sensorKey, (value, unit)) in sensorUpdates)
                            {
                                var sep = sensorKey.LastIndexOf('_');
                                if (sep < 0 || !int.TryParse(sensorKey[(sep + 1)..], out int vSensorId))
                                    continue;
                                string vSensorType = sensorKey[..sep];
                                var vSensor = virtualDevice.Sensors?.FirstOrDefault(s => s.Type == vSensorType && s.Id == vSensorId);
                                if (vSensor == null) continue;
                                string newVal = value.ToString(
                                    vSensorType is "Temperature" or "Dewpoint" ? "F1" :
                                    vSensorType is "Voltage" ? "F2" : "F0",
                                    System.Globalization.CultureInfo.InvariantCulture);
                                if (vSensor.Value != newVal) { vSensor.Value = newVal; vChanged = true; }
                                if (!string.IsNullOrEmpty(unit) && vSensor.Unit != unit) { vSensor.Unit = unit; vChanged = true; }
                                if (xpercentUpdates.TryGetValue(sensorKey, out float vXpct)) vSensor.XPercent = vXpct;
                            }
                            if (vChanged)
                                virtualDevice.SetSensorText(GetDefaultSensorValue(virtualDevice, null, virtualDevice.Type), keepRaw: true);
                        }
                    }

                    // Always record freshness so HTTP polling knows WS is active
                    _wsLastUpdate[device.ID] = DateTime.Now;

                    if (changed)
                        updatedIds.Add(device.ID);
                }
            }

            if (updatedIds.Count > 0)
            {
                _mainHandler.Post(() =>
                {
                    try
                    {
                        foreach (var id in updatedIds)
                            ItemUpdated?.Invoke(null, id);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }

            if (btHomeSensorUpdates.Count > 0)
                ApplyBtHomeSensorUpdates(networkAddress, btHomeSensorUpdates);
        }

        /// <summary>
        /// Applies bthomesensor:N values received via NotifyStatus to the matching
        /// ShellyBluetooth device sensors, avoiding HTTP polling for fresh data.
        /// </summary>
        private static void ApplyBtHomeSensorUpdates(string networkAddress, Dictionary<int, double> updates)
        {
            List<DeviceItem> bleDevices;
            lock (_lockObject)
            {
                bleDevices = _devices
                    .Where(d => d.NetworkAddress == networkAddress &&
                                d.SourceType == DeviceSourceType.ShellyBluetooth)
                    .ToList();
            }
            if (bleDevices.Count == 0) return;

            var updatedIds = new List<string>();

            lock (_lockObject)
            {
                foreach (var device in bleDevices)
                {
                    if (device.Sensors == null || device.Sensors.Count == 0) continue;

                    bool changed = false;
                    bool reported = false;
                    string tempUnit = SensorTypes.GetCanonicalUnit(SensorTypes.Temperature);

                    foreach (var sensor in device.Sensors)
                    {
                        if (!updates.TryGetValue(sensor.Id, out double rawValue)) continue;
                        reported = true;

                        // Stored in canonical °C; conversion to the display unit happens in SensorItem.FullValue
                        double displayValue = rawValue;
                        if (sensor.Type is "Temperature" or "Dewpoint")
                        {
                            if (sensor.Unit != tempUnit)
                                sensor.Unit = tempUnit;
                        }

                        string format = sensor.Type switch
                        {
                            "Temperature" or "Dewpoint" => "F1",
                            "Voltage" or "Voltmeter" => "F2",
                            _ => "F0"
                        };

                        string newVal = displayValue.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
                        if (sensor.Value == newVal && !sensor.IsUnknown) continue;

                        sensor.Value = newVal;
                        changed = true;
                    }

                    if (reported)
                    {
                        device.LastReport = DateTime.Now;
                        device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogGatewayWebSocket,
                            string.Join(", ", device.Sensors.Where(s => s is not null).Select(s => $"{s.Type}={s.Value}"))));
                    }
                    if (!changed && !reported) continue;

                    MarkDeviceOnlineInternal(device);
                    _wsLastUpdate[device.ID] = DateTime.Now;

                    device.SetSensorText(GetDefaultSensorValue(device, null, device.Type), keepRaw: true);

                    updatedIds.Add(device.ID);
                }
            }

            if (updatedIds.Count == 0) return;

            _mainHandler.Post(() =>
            {
                try { foreach (var id in updatedIds) ItemUpdated?.Invoke(null, id); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        /// <summary>
        /// Handles NotifyEvent messages from the gateway for BLE bthomesensor components.
        /// Parses BTHome data fields (e.g. window, motion, temp_0) and updates matching
        /// ShellyBluetooth device sensors in real-time without an HTTP poll.
        /// </summary>
        private static void ProcessBtHomeNotifyEvents(string networkAddress, JsonElement paramsEl)
        {
            if (!paramsEl.TryGetProperty("events", out var eventsArr) ||
                eventsArr.ValueKind != JsonValueKind.Array) return;

            // Pass 1: collect (primaryId, sensorType, value) from all BLE data events (no lock)
            var typeValues = new List<(int PrimaryId, string SensorType, double Value)>();

            foreach (var ev in eventsArr.EnumerateArray())
            {
                try
                {
                    if (!ev.TryGetProperty("component", out var comp)) continue;
                    string? compStr = comp.GetString();
                    if (compStr == null ||
                        (!compStr.StartsWith("bthomesensor:", StringComparison.Ordinal) &&
                         !compStr.StartsWith("bthomedevice:", StringComparison.Ordinal))) continue;
                    if (!ev.TryGetProperty("event", out var evType) ||
                        evType.GetString() != "data") continue;
                    if (!ev.TryGetProperty("data", out var data) ||
                        data.ValueKind != JsonValueKind.Object) continue;

                    int primaryId = GetIdFromKey(compStr);

                    foreach (var field in data.EnumerateObject())
                    {
                        string? sensorType = BtHomeFieldNameToSensorType(field.Name);
                        if (sensorType == null) continue;

                        double val = field.Value.ValueKind == JsonValueKind.True ? 1.0 :
                                     field.Value.ValueKind == JsonValueKind.False ? 0.0 :
                                     field.Value.ValueKind == JsonValueKind.Number
                                         ? field.Value.GetDouble() : 0.0;

                        typeValues.Add((primaryId, sensorType, val));
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            if (typeValues.Count == 0) return;

            // Pass 2: match to sensor IDs under a single lock, then apply
            var updates = new Dictionary<int, double>();
            lock (_lockObject)
            {
                var bleDevices = _devices
                    .Where(d => d.NetworkAddress == networkAddress &&
                                d.SourceType == DeviceSourceType.ShellyBluetooth &&
                                d.Sensors?.Count > 0)
                    .ToList();

                foreach (var (primaryId, sensorType, value) in typeValues)
                {
                    // Prefer the sensor whose Id matches the component's bthomesensor index
                    int? matched = null;
                    foreach (var device in bleDevices)
                    {
                        var s = device.Sensors!.FirstOrDefault(
                            x => x.Id == primaryId && x.Type == sensorType);
                        if (s != null) { matched = s.Id; break; }
                    }

                    // Fallback: any sensor of this type at the gateway
                    if (matched == null)
                    {
                        foreach (var device in bleDevices)
                        {
                            var s = device.Sensors!.FirstOrDefault(x => x.Type == sensorType);
                            if (s != null) { matched = s.Id; break; }
                        }
                    }

                    if (matched.HasValue)
                        updates[matched.Value] = value;
                }
            }

            if (updates.Count > 0)
                ApplyBtHomeSensorUpdates(networkAddress, updates);
        }

        private static string? BtHomeFieldNameToSensorType(string name) => name switch
        {
            "window" or "door" or "window_state" => "DoorWindow",
            "opening" => "Opening",
            "motion" => "Motion",
            "presence" => "Presence",
            "temp_0" or "temp" or "temperature" => "Temperature",
            "humidity_0" or "humidity" => "Humidity",
            "battery" => "Battery",
            "voltage" => "Voltage",
            "illuminance_0" or "illuminance" => "Illuminance",
            "co2" => "CO2",
            "flood" => "Flood",
            "smoke" => "Smoke",
            "tilt" or "rotation" => "Tilt",
            _ => null
        };
    }
}
