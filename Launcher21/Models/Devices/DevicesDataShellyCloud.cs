using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Shelly Cloud integration (Cloud Control API with auth key).
    /// SourceConnectionId = cloud connection (server), SourceId = "{deviceId}/{component}:{channel}".
    /// The cloud allows about one request per second, so the status of all devices is fetched with one
    /// call per connection and cached.
    /// </summary>
    public static partial class DataPoolDevices
    {
        private const string ScStorageName = "DeviceConnections";
        private const string ScConnectionsKey = "ShellyCloudConnections";
        private static readonly TimeSpan ScStatusCacheDuration = TimeSpan.FromSeconds(15);

        private static readonly HttpClient _scHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
        private static readonly ConcurrentDictionary<string, (DateTime Time, Dictionary<string, JsonElement> Status)> _scStatusCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> _scLocks = new(StringComparer.OrdinalIgnoreCase);
        private static (string Server, string AuthKey, DateTime Time, Dictionary<string, JsonElement> Status)? _scLastValidated;
        private static readonly TimeSpan ScRequestGap = TimeSpan.FromMilliseconds(1100);

        public static IReadOnlyList<string> GetShellyCloudConnections() =>
            new SimpleStorage(ScStorageName).Get(ScConnectionsKey, string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries);

        public static string? GetShellyCloudServer(string? connectionId) =>
            string.IsNullOrEmpty(connectionId) ? null : NullIfEmpty(new SimpleStorage(ScStorageName).Get($"ScServer_{connectionId}", string.Empty));

        public static string? GetShellyCloudName(string? connectionId) =>
            string.IsNullOrEmpty(connectionId) ? null : NullIfEmpty(new SimpleStorage(ScStorageName).Get($"ScName_{connectionId}", string.Empty));

        public static void SetShellyCloudName(string connectionId, string? name) =>
            new SimpleStorage(ScStorageName).Put($"ScName_{connectionId}", name?.Trim() ?? string.Empty);

        /// <summary>Next free default name: Home, Home2, Home3, ...</summary>
        public static string GetNextShellyCloudDefaultName()
        {
            var used = GetShellyCloudConnections().Select(GetShellyCloudName).Where(n => n is not null)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!used.Contains("Home")) return "Home";
            int i = 2;
            while (used.Contains($"Home{i}")) i++;
            return $"Home{i}";
        }

        /// <summary>Display name of a connection: user-defined name, otherwise host plus the end of the auth key.</summary>
        public static string GetShellyCloudDisplayName(string connectionId)
        {
            if (GetShellyCloudName(connectionId) is { } name) return name;
            string? server = GetShellyCloudServer(connectionId);
            string host = server is not null && Uri.TryCreate(server, UriKind.Absolute, out var uri) ? uri.Host : connectionId;
            string? key = DeviceConnectionStore.GetSecret(connectionId);
            return string.IsNullOrEmpty(key) || key.Length < 4 ? host : $"{host} (…{key[^4..]})";
        }

        /// <summary>Normalizes the server shown in the Shelly app (e.g. "shelly-49-eu.shelly.cloud") to https://host.</summary>
        public static string? NormalizeShellyCloudServer(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            string value = input.Trim();
            if (!value.Contains("://")) value = "https://" + value;
            return Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host) ? $"https://{uri.Host}" : null;
        }

        public static string SaveShellyCloudConnection(string server, string authKey)
        {
            // Each Shelly location (house) has its own auth key, so the key is part of the connection id
            string keyHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(authKey)))[..8].ToLowerInvariant();
            string id = "shellycloud_" + new Uri(server).Host.ToLowerInvariant() + "_" + keyHash;
            var storage = new SimpleStorage(ScStorageName);
            storage.Put($"ScServer_{id}", server);
            DeviceConnectionStore.SetSecret(id, authKey);
            var list = GetShellyCloudConnections().ToList();
            if (!list.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(id);
                storage.Put(ScConnectionsKey, string.Join(';', list));
            }
            if (_scLastValidated is { } v && v.Server == server && v.AuthKey == authKey)
                _scStatusCache[id] = (v.Time, v.Status);
            else
                _scStatusCache.TryRemove(id, out _);
            _scLastValidated = null;
            return id;
        }

        private static (string Server, string AuthKey)? GetShellyCloudCredentials(string? connectionId)
        {
            string? server = GetShellyCloudServer(connectionId);
            string? key = DeviceConnectionStore.GetSecret(connectionId);
            return server is null || string.IsNullOrEmpty(key) ? null : (server, key);
        }

        /// <summary>Checks server and auth key. Returns false if the cloud rejects them.</summary>
        public static async Task<bool> ValidateShellyCloudAsync(string server, string authKey, CancellationToken ct)
        {
            try
            {
                var status = await FetchShellyCloudStatusAsync(server, authKey, ct).ConfigureAwait(false);
                if (status is null) return false;
                // The cloud allows ~1 request/s: keep the result so the following import does not have to ask again
                _scLastValidated = (server, authKey, DateTime.UtcNow, status);
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); return false; }
        }

        private static async Task<Dictionary<string, JsonElement>?> FetchShellyCloudStatusAsync(string server, string authKey, CancellationToken ct)
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["auth_key"] = authKey });
            using var response = await _scHttp.PostAsync($"{server}/device/all_status", content, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("isok", out var ok) || ok.ValueKind != JsonValueKind.True) return null;
            if (!root.TryGetProperty("data", out var data) || !data.TryGetProperty("devices_status", out var devices) || devices.ValueKind != JsonValueKind.Object)
                return [];
            return devices.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        }

        private static async Task<Dictionary<string, JsonElement>?> GetShellyCloudStatusAsync(string connectionId, bool force, CancellationToken ct)
        {
            var creds = GetShellyCloudCredentials(connectionId);
            if (creds is null) return null;
            var gate = _scLocks.GetOrAdd(connectionId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!force && _scStatusCache.TryGetValue(connectionId, out var cached) && DateTime.UtcNow - cached.Time < ScStatusCacheDuration)
                    return cached.Status;
                var status = await FetchShellyCloudStatusAsync(creds.Value.Server, creds.Value.AuthKey, ct).ConfigureAwait(false);
                if (status is not null)
                    _scStatusCache[connectionId] = (DateTime.UtcNow, status);
                return status;
            }
            finally { gate.Release(); }
        }

        /// <summary>
        /// Sensors of a locally connected device as reported by Shelly Cloud (matched by cloud id or MAC).
        /// Used when the gateway currently has no data for the device.
        /// </summary>
        private static async Task<(List<SensorItem> Sensors, DeviceType Type)> GetShellyCloudSensorsForLocalAsync(DeviceItem device)
        {
            string mac = NormalizeMac(device.MACAddress);
            string? cloudId = device.SourceMetadata.GetValueOrDefault(SourceMetadataKeys.ShellyCloudId)
                ?? _bluCloudIds.GetValueOrDefault(mac.ToLowerInvariant());
            foreach (var connectionId in GetShellyCloudConnections())
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    var status = await GetShellyCloudStatusAsync(connectionId, false, cts.Token).ConfigureAwait(false);
                    if (status is null) continue;
                    JsonElement? match = cloudId is not null && status.TryGetValue(cloudId, out var byId) ? byId : null;
                    match ??= status.Where(s => NormalizeMac(GetShellyCloudMac(s.Value, s.Key)) == mac).Select(s => (JsonElement?)s.Value).FirstOrDefault();
                    if (match is not { } entry) continue;
                    var sensors = GetShellyCloudSensors(entry, null);
                    string model = entry.TryGetProperty("_dev_info", out var info) && info.TryGetProperty("code", out var code) ? code.GetString() ?? string.Empty : string.Empty;
                    return (sensors, sensors.Count > 0 ? GetShellyCloudSensorDeviceType(model, sensors) : DeviceType.Unknown);
                }
                catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            }
            return ([], DeviceType.Unknown);
        }

        // -----------------------------------------------------------------------------------------
        // Components
        // -----------------------------------------------------------------------------------------

        private sealed record ScComponent(string Kind, int Channel, JsonElement State);

        /// <summary>Extracts switch/light/cover components from a Gen1 (/status) or Gen2+ (Shelly.GetStatus) status.</summary>
        private static List<ScComponent> GetShellyCloudComponents(JsonElement status)
        {
            var result = new List<ScComponent>();
            if (status.ValueKind != JsonValueKind.Object) return result;

            void AddArray(string property, string kind)
            {
                if (!status.TryGetProperty(property, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
                int i = 0;
                foreach (var item in arr.EnumerateArray())
                    result.Add(new ScComponent(kind, i++, item));
            }

            bool gen1 = status.TryGetProperty("relays", out _) || status.TryGetProperty("rollers", out _) || status.TryGetProperty("lights", out _);
            if (gen1)
            {
                // Gen1 in roller mode still reports relays; the rollers win then
                if (status.TryGetProperty("rollers", out var rollers) && rollers.ValueKind == JsonValueKind.Array && rollers.GetArrayLength() > 0)
                    AddArray("rollers", "cover");
                else
                    AddArray("relays", "switch");
                // Gen1 RGBW in color mode reports red/green/blue in the light state
                if (status.TryGetProperty("lights", out var lights) && lights.ValueKind == JsonValueKind.Array)
                {
                    int i = 0;
                    foreach (var light in lights.EnumerateArray())
                        result.Add(new ScComponent(light.TryGetProperty("red", out _) ? "rgbw" : "light", i++, light));
                }
                return result;
            }

            foreach (var prop in status.EnumerateObject())
            {
                int colon = prop.Name.IndexOf(':');
                if (colon <= 0 || !int.TryParse(prop.Name[(colon + 1)..], out int channel)) continue;
                string kind = prop.Name[..colon];
                if (kind is "switch" or "light" or "cover" or "rgb" or "rgbw")
                    result.Add(new ScComponent(kind, channel, prop.Value));
            }
            if (result.Count == 0 && GetShellyCloudSensors(status, null).Count > 0)
                result.Add(new ScComponent("sensor", 0, status));
            return result.OrderBy(c => c.Kind).ThenBy(c => c.Channel).ToList();
        }

        private static DeviceType MapShellyCloudType(string kind) => kind switch
        {
            "light" => DeviceType.Dimmer,
            "rgb" => DeviceType.LightRGB,
            "rgbw" => DeviceType.LightRGBW,
            "cover" => DeviceType.Cover,
            "sensor" => DeviceType.TemperatureSensor,
            _ => DeviceType.Switch
        };

        /// <summary>Device type of a pure sensor device: known model first, otherwise derived from the measured values.</summary>
        private static DeviceType GetShellyCloudSensorDeviceType(string model, List<SensorItem> sensors)
        {
            if (DevicesShellyDiscovery.GetModelInfo(model) is { Category: not (DeviceType.Switch or DeviceType.Relay or DeviceType.Unknown) } info)
                return info.Category;
            bool Has(string t) => sensors.Any(s => s.Type == t);
            if (Has(SensorTypes.DoorWindow)) return DeviceType.DoorWindowSensor;
            if (Has(SensorTypes.Motion)) return DeviceType.MotionSensor;
            if (Has(SensorTypes.Temperature)) return DeviceType.TemperatureSensor;
            if (Has(SensorTypes.Humidity)) return DeviceType.HumiditySensor;
            if (Has(SensorTypes.Illuminance)) return DeviceType.IlluminanceSensor;
            return DeviceType.TemperatureSensor;
        }

        private static double? ScNumber(JsonElement el, params string[] path)
        {
            foreach (var p in path)
                if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(p, out el)) return null;
            return el.ValueKind == JsonValueKind.Number ? el.GetDouble() : null;
        }

        private static string ScFormat(double value, string format) =>
            value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// Builds the sensors of a device status. With component, only channel-related measurements
        /// (power, voltage, energy) of that component plus device-wide climate/battery values are returned.
        /// </summary>
        private static List<SensorItem> GetShellyCloudSensors(JsonElement status, ScComponent? component)
        {
            var sensors = new List<SensorItem>();
            if (status.ValueKind != JsonValueKind.Object) return sensors;
            void Add(string type, double? value, string format, string unit, int id = 0)
            {
                if (value is { } v) sensors.Add(new SensorItem { Id = id, Type = type, Value = ScFormat(v, format), Unit = unit, ShowOnDeviceTile = true });
            }

            if (component is { } comp && comp.Kind != "sensor")
            {
                bool gen1 = status.TryGetProperty("relays", out _) || status.TryGetProperty("rollers", out _) || status.TryGetProperty("lights", out _);
                if (gen1)
                {
                    if (status.TryGetProperty("meters", out var meters) && meters.ValueKind == JsonValueKind.Array && meters.GetArrayLength() > comp.Channel)
                    {
                        var meter = meters[comp.Channel];
                        Add(SensorTypes.Power, ScNumber(meter, "power"), "F1", " W");
                        // Gen1 totals are in watt-minutes
                        if (ScNumber(meter, "total") is { } wmin) Add(SensorTypes.Energy, wmin / 60000.0, "F2", " kWh");
                    }
                    Add(SensorTypes.Power, ScNumber(comp.State, "power"), "F1", " W");
                }
                else
                {
                    Add(SensorTypes.Power, ScNumber(comp.State, "apower"), "F1", " W");
                    Add(SensorTypes.Voltage, ScNumber(comp.State, "voltage"), "F1", " V");
                    if (ScNumber(comp.State, "aenergy", "total") is { } wh) Add(SensorTypes.Energy, wh / 1000.0, "F2", " kWh");
                }
            }

            bool imperial = UnitsService.IsImperial;
            // Door/window contact: Gen2/BLU "window:0".open, Gen1 "sensor".state
            bool? open = status.TryGetProperty("window:0", out var win) && win.TryGetProperty("open", out var o) && o.ValueKind is JsonValueKind.True or JsonValueKind.False ? o.GetBoolean()
                : status.TryGetProperty("sensor", out var gen1Sensor) && gen1Sensor.ValueKind == JsonValueKind.Object && gen1Sensor.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String
                    ? string.Equals(st.GetString(), "open", StringComparison.OrdinalIgnoreCase) : null;
            if (open is { } isOpen)
                sensors.Add(new SensorItem { Id = 0, Type = SensorTypes.DoorWindow, Value = isOpen ? "1" : "0", Unit = string.Empty, ShowOnDeviceTile = true });
            // Motion: Gen1 "sensor".motion, Gen2/BLU "motion:0".motion or "presence:0".value
            static bool? ScBool(JsonElement el, string obj, string prop) =>
                el.TryGetProperty(obj, out var o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty(prop, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
            bool? motion = ScBool(status, "motion:0", "motion") ?? ScBool(status, "motion:0", "value") ?? ScBool(status, "presence:0", "value") ?? ScBool(status, "sensor", "motion");
            if (motion is { } isMotion)
                sensors.Add(new SensorItem { Id = 0, Type = SensorTypes.Motion, Value = isMotion ? "1" : "0", Unit = string.Empty, ShowOnDeviceTile = true });
            string tempUnit = UnitsService.GetTempUnit();
            Add(SensorTypes.Temperature,
                ScNumber(status, "temperature:0", imperial ? "tF" : "tC")
                ?? ScNumber(status, "tmp", imperial ? "tF" : "tC")
                ?? (imperial ? null : ScNumber(status, "tmp", "value")),
                "F1", tempUnit);
            Add(SensorTypes.Humidity, ScNumber(status, "humidity:0", "rh") ?? ScNumber(status, "hum", "value"), "F0", "%");
            Add(SensorTypes.Illuminance, ScNumber(status, "illuminance:0", "lux") ?? ScNumber(status, "lux", "value"), "F0", " lx");
            Add(SensorTypes.Battery, ScNumber(status, "devicepower:0", "battery", "percent") ?? ScNumber(status, "bat", "value"), "F0", "%");
            return sensors;
        }

        /// <summary>Updates sensor values (matched by type and id). Returns true if anything changed.</summary>
        private static bool UpdateShellyCloudSensors(DeviceItem device, List<SensorItem> sensors)
        {
            bool changed = false;
            foreach (var s in sensors)
            {
                var existing = device.Sensors.Find(x => x.Type == s.Type && x.Id == s.Id)
                    ?? device.Sensors.Find(x => x.Type == s.Type);
                if (existing is null) { device.Sensors.Add(s); changed = true; }
                else if (existing.Value != s.Value || existing.Unit != s.Unit || existing.IsUnknown) { existing.Value = s.Value; existing.Unit = s.Unit; changed = true; }
            }
            return changed;
        }

        private static string? GetShellyCloudMac(JsonElement status)
        {
            string? mac = status.TryGetProperty("sys", out var sys) && sys.TryGetProperty("mac", out var m) ? m.GetString()
                : status.TryGetProperty("mac", out var m1) ? m1.GetString() : null;
            if (!string.IsNullOrEmpty(mac)) return mac.ToUpperInvariant();
            return status.TryGetProperty("_dev_info", out var devInfo) ? FindMacInJson(devInfo, 0) : null;
        }

        private static readonly string[] ScMacKeys = ["mac", "addr", "address", "bdaddr", "ble_mac", "bt_mac"];

        /// <summary>
        /// Searches typical MAC fields (BLU devices in the cloud have ids like "XB..." and carry the MAC separately).
        /// </summary>
        private static string? FindMacInJson(JsonElement element, int depth)
        {
            if (element.ValueKind != JsonValueKind.Object || depth > 2) return null;
            foreach (var prop in element.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String
                    && ScMacKeys.Contains(prop.Name, StringComparer.OrdinalIgnoreCase)
                    && NormalizeMac(prop.Value.GetString()) is { Length: 12 } normalized)
                    return normalized;
            }
            foreach (var prop in element.EnumerateObject())
            {
                if (FindMacInJson(prop.Value, depth + 1) is { } nested) return nested;
            }
            return null;
        }

        /// <summary>
        /// MAC of a cloud device; BLU devices have no "sys.mac" but their cloud id is the MAC (e.g. "b0c7de06b5c0").
        /// Needed so local BLE devices (via gateway) and their cloud counterparts are detected as duplicates.
        /// </summary>
        private static string? GetShellyCloudMac(JsonElement? status, string deviceId)
        {
            if (status is { } s && GetShellyCloudMac(s) is { } mac) return mac;
            // Cloud ids are either the plain MAC or carry it as suffix (e.g. "sbdw-002c-b0c7de06b5c0")
            var match = System.Text.RegularExpressions.Regex.Match(deviceId, "(?<![0-9a-fA-F])([0-9a-fA-F]{2}[:\\-]?){5}[0-9a-fA-F]{2}$");
            return match.Success ? new string(match.Value.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant() : null;
        }

        private static bool IsShellyCloudOffline(JsonElement status)
        {
            bool reportedOffline = status.TryGetProperty("_dev_info", out var info) && info.TryGetProperty("online", out var online)
                && (online.ValueKind == JsonValueKind.False || (online.ValueKind == JsonValueKind.Number && online.GetInt32() == 0));
            if (!reportedOffline) return false;
            // Battery devices (BLU, H&T, door/window) sleep between reports and are reported offline by the cloud
            // meanwhile - they only count as offline when the last report is too old.
            return !IsShellyCloudBatteryDevice(status) || DeviceCategoryNames.IsSleepingDeviceStale(GetShellyCloudLastReport(status));
        }

        private static bool IsShellyCloudBatteryDevice(JsonElement status) =>
            status.ValueKind == JsonValueKind.Object
            && (status.TryGetProperty("devicepower:0", out _) || status.TryGetProperty("bat", out _));

        /// <summary>Last report time (UTC) of a cloud status: "_updated" (UTC string), "sys.unixtime" or "unixtime".</summary>
        private static DateTime? GetShellyCloudLastReport(JsonElement status)
        {
            if (status.TryGetProperty("_updated", out var updated) && updated.ValueKind == JsonValueKind.String
                && DateTime.TryParse(updated.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var parsed))
                return parsed;
            if ((ScNumber(status, "sys", "unixtime") ?? ScNumber(status, "unixtime")) is { } unix && unix > 0)
                return DateTimeOffset.FromUnixTimeSeconds((long)unix).UtcDateTime;
            return null;
        }

        private static bool TryParseShellyCloudSourceId(string? sourceId, out string deviceId, out string kind, out int channel)
        {
            deviceId = kind = string.Empty;
            channel = 0;
            if (string.IsNullOrEmpty(sourceId)) return false;
            int slash = sourceId.LastIndexOf('/');
            if (slash <= 0) return false;
            string comp = sourceId[(slash + 1)..];
            int colon = comp.IndexOf(':');
            if (colon <= 0 || !int.TryParse(comp[(colon + 1)..], out channel)) return false;
            deviceId = sourceId[..slash];
            kind = comp[..colon];
            return true;
        }

        private static JsonElement? FindShellyCloudComponentState(JsonElement status, string kind, int channel) =>
            GetShellyCloudComponents(status).FirstOrDefault(c => c.Kind == kind && c.Channel == channel)?.State;

        /// <summary>Applies the state of a component to the device. Returns true if anything changed.</summary>
        private static bool ApplyShellyCloudState(DeviceItem device, string kind, JsonElement state)
        {
            bool changed = false;
            if (!device.IsOnline) { device.IsOnline = true; changed = true; }

            if (kind == "cover")
            {
                if (state.TryGetProperty("current_pos", out var pos) && pos.ValueKind == JsonValueKind.Number)
                {
                    int value = Math.Clamp(pos.GetInt32(), 0, 100);
                    if (device.CoverPosition != value) { device.CoverPosition = value; changed = true; }
                }
                return changed;
            }

            bool? on = state.TryGetProperty("output", out var o) && o.ValueKind is JsonValueKind.True or JsonValueKind.False ? o.GetBoolean()
                : state.TryGetProperty("ison", out var i) && i.ValueKind is JsonValueKind.True or JsonValueKind.False ? i.GetBoolean()
                : null;
            if (on is { } isOn && device.On != isOn) { device.On = isOn; changed = true; }

            // Gen1 color mode reports the brightness as "gain"
            double? bri = kind == "rgbw" || kind == "rgb" ? ScNumber(state, "gain") ?? ScNumber(state, "brightness") : ScNumber(state, "brightness");
            if (kind != "switch" && bri is { } b)
            {
                byte value = (byte)Math.Clamp(Math.Round(b / 100.0 * 253 + 1), 1, 254);
                if (device.LightBrightness != value) { device.LightBrightness = value; changed = true; }
            }

            if (kind is "rgb" or "rgbw")
            {
                int? r = null, g = null, bl = null;
                if (state.TryGetProperty("rgb", out var rgb) && rgb.ValueKind == JsonValueKind.Array && rgb.GetArrayLength() >= 3)
                { r = rgb[0].GetInt32(); g = rgb[1].GetInt32(); bl = rgb[2].GetInt32(); }
                else if (ScNumber(state, "red") is { } rr && ScNumber(state, "green") is { } gg && ScNumber(state, "blue") is { } bb)
                { r = (int)rr; g = (int)gg; bl = (int)bb; }
                if (r is not null)
                {
                    var color = Android.Graphics.Color.Rgb(Math.Clamp(r.Value, 0, 255), Math.Clamp(g!.Value, 0, 255), Math.Clamp(bl!.Value, 0, 255));
                    if (device.LightColor != color) { device.LightColor = color; changed = true; }
                }
                if (ScNumber(state, "white") is { } w)
                {
                    int white = Math.Clamp((int)w, 0, 255);
                    if (device.LightWhiteIntensity != white) { device.LightWhiteIntensity = white; changed = true; }
                }
            }
            return changed;
        }

        // -----------------------------------------------------------------------------------------
        // Import
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// Imports all switch/light/cover channels of the Shelly Cloud account. Must run inside a discovery session.
        /// Returns the number of imported channels or -1 on error.
        /// </summary>
        public static async Task<int> ImportShellyCloudDevicesAsync(string connectionId, CancellationToken ct)
        {
            Dictionary<string, JsonElement>? status;
            bool fresh = _scStatusCache.TryGetValue(connectionId, out var cachedStatus) && DateTime.UtcNow - cachedStatus.Time < ScStatusCacheDuration;
            try { status = await GetShellyCloudStatusAsync(connectionId, !fresh, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); return -1; }
            if (status is null) return -1;

            string server = GetShellyCloudServer(connectionId) ?? string.Empty;
            await Task.Delay(ScRequestGap, ct).ConfigureAwait(false);
            var listed = new Dictionary<string, (string Model, HashSet<int> Channels)>(StringComparer.OrdinalIgnoreCase);
            var listMacs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var listRooms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var names = await FetchShellyCloudNamesAsync(connectionId, ct, listed, listRooms, listMacs).ConfigureAwait(false);
            await AddShellyCloudSettingsNamesAsync(connectionId, status.Keys.Union(listed.Keys, StringComparer.OrdinalIgnoreCase), names, ct).ConfigureAwait(false);
            var presentIdentifiers = new HashSet<string>(StringComparer.Ordinal);
            int count = 0;
            foreach (var (deviceId, deviceStatus) in status)
            {
                string model = deviceStatus.TryGetProperty("_dev_info", out var info) && info.TryGetProperty("code", out var code)
                    ? code.GetString() ?? string.Empty : string.Empty;
                string? mac = GetShellyCloudMac(deviceStatus, deviceId) ?? listMacs.GetValueOrDefault(deviceId);
                var components = GetShellyCloudComponents(deviceStatus);
                foreach (var comp in components)
                {
                    string name;
                    if (names.TryGetValue($"{deviceId}_{comp.Channel}", out var channelName) || (comp.Channel == 0 && names.TryGetValue(deviceId, out channelName)))
                        name = channelName;
                    else if (names.TryGetValue(deviceId, out var deviceName))
                        name = components.Count > 1 ? $"{deviceName} ({comp.Channel + 1})" : deviceName;
                    else
                    {
                        string shortId = deviceId.Length > 6 ? deviceId[^6..] : deviceId;
                        string baseName = string.IsNullOrEmpty(model) ? $"Shelly {shortId}" : $"Shelly {model} {shortId}";
                        name = components.Count > 1 ? $"{baseName} ({comp.Channel + 1})" : baseName;
                    }
                    var item = CreateShellyCloudDeviceItem(connectionId, server, deviceId, comp, name, model,
                        mac is null ? null : components.Count > 1 ? $"{mac}_Channel_{comp.Channel}" : mac,
                        GetShellyCloudSensors(deviceStatus, comp));
                    ApplyShellyCloudState(item, comp.Kind, comp.State);
                    item.IsOnline = !IsShellyCloudOffline(deviceStatus);
                    ApplyShellyCloudRoom(item, listRooms.GetValueOrDefault(deviceId));
                    AddDeviceItem(item);
                    presentIdentifiers.Add(item.Identifier);
                    count++;
                }
            }

            // Devices known to the account but without status (offline/sleeping): create from the model code
            foreach (var (deviceId, (listModel, channels)) in listed)
            {
                if (status.ContainsKey(deviceId)) continue;
                string kind = DevicesShellyDiscovery.GetModelInfo(listModel)?.Category switch
                {
                    DeviceType.Cover => "cover",
                    DeviceType.Dimmer => "light",
                    DeviceType.LightRGB => "rgb",
                    DeviceType.LightRGBW => "rgbw",
                    DeviceType.Switch or DeviceType.Relay or DeviceType.Plug => "switch",
                    null => string.Empty,
                    _ => "sensor"
                };
                if (kind.Length == 0) continue;
                var chList = kind == "sensor" ? [0] : channels.OrderBy(c => c).ToList();
                foreach (int channel in chList)
                {
                    string shortId = deviceId.Length > 6 ? deviceId[^6..] : deviceId;
                    string name = names.TryGetValue($"{deviceId}_{channel}", out var n) ? n
                        : names.TryGetValue(deviceId, out var dn) ? dn
                        : string.IsNullOrEmpty(listModel) ? $"Shelly {shortId}" : $"Shelly {listModel} {shortId}";
                    var item = CreateShellyCloudDeviceItem(connectionId, server, deviceId, new ScComponent(kind, channel, default), name, listModel,
                        GetShellyCloudMac(null, deviceId) ?? listMacs.GetValueOrDefault(deviceId), []);
                    item.IsOnline = false;
                    ApplyShellyCloudRoom(item, listRooms.GetValueOrDefault(deviceId));
                    bool withoutData = IsNewShellySensorWithoutData(item);
                    AddDeviceItem(item);
                    presentIdentifiers.Add(item.Identifier);
                    if (withoutData) LogShellyCloud($"Sensor {deviceId} is listed without status, no tile created");
                    else count++;
                }
            }

            MarkMissingAtSource(DeviceSourceType.ShellyCloud, connectionId, presentIdentifiers);
            _saveRequired = true;
            CheckToSave();
            NotifyItemsBulkUpdated();
            return count;
        }

        /// <summary>
        /// Reads the device/channel names given in the Shelly app. Keys: "{deviceId}" and "{deviceId}_{channel}".
        /// Returns an empty dictionary if the cloud does not provide them.
        /// </summary>
        private static async Task<Dictionary<string, string>> FetchShellyCloudNamesAsync(string connectionId, CancellationToken ct,
            Dictionary<string, (string Model, HashSet<int> Channels)>? listed = null, Dictionary<string, string>? rooms = null,
            Dictionary<string, string>? macs = null)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var creds = GetShellyCloudCredentials(connectionId);
            if (creds is null) return result;
            try
            {
                using var doc = await PostShellyCloudAsync($"{creds.Value.Server}/interface/device/get_all_lists",
                    () => new FormUrlEncodedContent(new Dictionary<string, string> { ["auth_key"] = creds.Value.AuthKey }), ct).ConfigureAwait(false);
                if (doc is null) return result;
                var root = doc.RootElement;
                if (!root.TryGetProperty("isok", out var ok) || ok.ValueKind != JsonValueKind.True
                    || !root.TryGetProperty("data", out var data) || !data.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Object)
                {
                    LogShellyCloud("Device list has no devices object");
                    return result;
                }
                var roomNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (rooms is not null && data.TryGetProperty("rooms", out var roomList) && roomList.ValueKind == JsonValueKind.Object)
                {
                    foreach (var room in roomList.EnumerateObject())
                    {
                        if (room.Value.ValueKind == JsonValueKind.Object && room.Value.TryGetProperty("name", out var rn)
                            && rn.ValueKind == JsonValueKind.String && rn.GetString() is { Length: > 0 } roomName)
                            roomNames[room.Name] = roomName;
                    }
                }
                foreach (var entry in devices.EnumerateObject())
                {
                    if (entry.Value.ValueKind != JsonValueKind.Object) continue;
                    string id = ScText(entry.Value, "id") is { Length: > 0 } i ? i : entry.Name;
                    int channel = int.TryParse(ScText(entry.Value, "channel"), out var c) ? c : 0;
                    if (rooms is not null && entry.Value.TryGetProperty("room_id", out var rid)
                        && roomNames.TryGetValue(rid.ToString(), out var deviceRoom))
                        rooms.TryAdd(id, deviceRoom);
                    if (macs is not null && FindMacInJson(entry.Value, 0) is { } listMac)
                        macs.TryAdd(id, listMac);
                    if (listed is not null)
                    {
                        string listModel = entry.Value.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? string.Empty : string.Empty;
                        if (!listed.TryGetValue(id, out var l)) listed[id] = l = (listModel, []);
                        l.Channels.Add(channel);
                    }
                    if (ScText(entry.Value, "name") is not { Length: > 0 } name) continue;
                    result[$"{id}_{channel}"] = name;
                    result.TryAdd(id, name);
                }
                if (result.Count == 0 && devices.EnumerateObject().FirstOrDefault().Value is { ValueKind: JsonValueKind.Object } sample)
                    LogShellyCloud($"Device list has no names, entry fields: {string.Join(", ", sample.EnumerateObject().Select(p => p.Name))}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); }
            return result;
        }

        /// <summary>
        /// Reads the names from the device settings (documented v2 API, max. 10 devices per request)
        /// for all devices the device list has no name for.
        /// </summary>
        private static async Task AddShellyCloudSettingsNamesAsync(string connectionId, IEnumerable<string> deviceIds,
            Dictionary<string, string> names, CancellationToken ct)
        {
            var creds = GetShellyCloudCredentials(connectionId);
            var unnamed = deviceIds.Where(id => !names.ContainsKey(id)).ToList();
            if (creds is null || unnamed.Count == 0) return;
            try
            {
                string url = $"{creds.Value.Server}/v2/devices/api/get?auth_key={Uri.EscapeDataString(creds.Value.AuthKey)}";
                foreach (var batch in unnamed.Chunk(10))
                {
                    await Task.Delay(ScRequestGap, ct).ConfigureAwait(false);
                    using var doc = await PostShellyCloudAsync(url,
                        () => JsonContent.Create(new Dictionary<string, string[]> { ["ids"] = batch, ["select"] = ["settings"] }), ct).ConfigureAwait(false);
                    if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                    foreach (var device in doc.RootElement.EnumerateArray())
                    {
                        if (ScText(device, "id") is { Length: > 0 } id
                            && device.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object)
                            AddShellyCloudSettingsNames(id, settings, names);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); }
            LogShellyCloud($"{unnamed.Count} devices without name in the list, {unnamed.Count(id => !names.ContainsKey(id))} without device name in the settings");
        }

        private static void AddShellyCloudSettingsNames(string id, JsonElement settings, Dictionary<string, string> names)
        {
            foreach (var prop in settings.EnumerateObject())
            {
                // Gen2+: "switch:0": { "name": ... }, Gen1: "relays": [ { "name": ... } ]
                int colon = prop.Name.IndexOf(':');
                if (colon > 0 && prop.Name[..colon] is "switch" or "light" or "cover" or "rgb" or "rgbw"
                    && int.TryParse(prop.Name[(colon + 1)..], out int channel))
                {
                    if (ScText(prop.Value, "name") is { Length: > 0 } name) names.TryAdd($"{id}_{channel}", name);
                }
                else if (prop.Name is "relays" or "rollers" or "lights" && prop.Value.ValueKind == JsonValueKind.Array)
                {
                    int index = 0;
                    foreach (var output in prop.Value.EnumerateArray())
                    {
                        if (ScText(output, "name") is { Length: > 0 } name) names.TryAdd($"{id}_{index}", name);
                        index++;
                    }
                }
            }
            if ((ScText(settings, "sys", "device", "name") ?? ScText(settings, "name") ?? ScText(settings, "device", "name")) is { Length: > 0 } deviceName)
                names.TryAdd(id, deviceName);
        }

        /// <summary>POST that waits and retries if the cloud rejects it because of its rate limit. Null on failure.</summary>
        private static async Task<JsonDocument?> PostShellyCloudAsync(string url, Func<HttpContent> createContent, CancellationToken ct)
        {
            for (int attempt = 1; ; attempt++)
            {
                using var content = createContent();
                using var response = await _scHttp.PostAsync(url, content, ct).ConfigureAwait(false);
                string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                bool rateLimited = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests
                    || (body.Length < 500 && body.Contains("max_req", StringComparison.Ordinal));
                if (response.IsSuccessStatusCode && !rateLimited) return JsonDocument.Parse(body);
                if (!rateLimited || attempt >= 3)
                {
                    // Path only: the query of the v2 API contains the auth key
                    LogShellyCloud($"{new Uri(url).AbsolutePath} failed: HTTP {(int)response.StatusCode} {body[..Math.Min(body.Length, 200)]}");
                    return null;
                }
                await Task.Delay(ScRequestGap * attempt, ct).ConfigureAwait(false);
            }
        }

        private static void LogShellyCloud(string message) => Android.Util.Log.Warn("Launcher21", "ShellyCloud: " + message);

        private static string? ScText(JsonElement element, params string[] path)
        {
            foreach (var key in path)
            {
                if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out element)) return null;
            }
            return element.ValueKind switch
            {
                JsonValueKind.String => element.GetString(),
                JsonValueKind.Number => element.GetRawText(),
                _ => null
            };
        }

        /// <summary>
        /// Applies the Shelly app room to a cloud device, unless the device already has a room in Launcher21.
        /// </summary>
        private static void ApplyShellyCloudRoom(DeviceItem item, string? room)
        {
            if (string.IsNullOrEmpty(room)) return;
            lock (_lockObject)
            {
                var known = _devices.Find(d => d.Identifier == item.Identifier);
                var saved = _devicesInfo.Find(i => i.Identifier == item.Identifier);
                bool hasRoom = (known is not null && known.Group != DeviceGroup.None)
                    || (saved is not null && !string.IsNullOrEmpty(saved.DeviceGroup) && saved.DeviceGroup != nameof(DeviceGroup.None));
                if (hasRoom) return;
                if (known is not null)
                {
                    DeviceGroupMapper.Apply(known, room);
                    _saveRequired = true;
                }
            }
            DeviceGroupMapper.Apply(item, room);
        }

        private static DeviceItem CreateShellyCloudDeviceItem(string connectionId, string server, string deviceId, ScComponent comp, string name,
            string model, string? mac, List<SensorItem> sensors)
        {
            string sourceId = $"{deviceId}/{comp.Kind}:{comp.Channel}";
            string id = DeviceIdentifiers.Build(DeviceSourceType.ShellyCloud, sourceId, connectionId);
            var type = comp.Kind == "sensor" ? GetShellyCloudSensorDeviceType(model, sensors) : MapShellyCloudType(comp.Kind);
            lock (_lockObject)
            {
                var savedInfo = _devicesInfo.Find(x => x.Identifier == id);
                string label = savedInfo is { IsNameCustomized: true } && !string.IsNullOrEmpty(savedInfo.Label) ? savedInfo.Label : name;
                var item = new DeviceItem(id, sourceId, server, mac ?? id, label, DevicesPersistence.MapDeviceTypeToCategory(type),
                    savedInfo?.SortPosition ?? _devices.Count + 1, savedInfo?.Favorite ?? false,
                    savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                    true, savedInfo?.Calls ?? 0, savedInfo?.Hide ?? false, true, false,
                    Android.Graphics.Color.White, 254)
                {
                    SourceType = DeviceSourceType.ShellyCloud,
                    SourceId = sourceId,
                    SourceConnectionId = connectionId,
                    Type = type,
                    IsOnline = true,
                    IsNameCustomized = savedInfo?.IsNameCustomized ?? false,
                    ShellyOutputChannel = comp.Channel,
                    ShellyModelType = model
                };
                MergeSensorConfigs(sensors, savedInfo?.Sensors, type);
                item.Sensors = sensors;
                if (comp.Kind == "sensor")
                    DevicesShellyBTParser.ApplyPrimarySensor(item, type, sensors, GetLocalizedSensorValue);
                return item;
            }
        }

        // -----------------------------------------------------------------------------------------
        // Polling / control
        // -----------------------------------------------------------------------------------------

        private static async Task PollShellyCloudDevice(DeviceItem device, CancellationToken token)
        {
            if (string.IsNullOrEmpty(device.SourceConnectionId)
                || !TryParseShellyCloudSourceId(device.SourceId, out var deviceId, out var kind, out var channel))
            {
                device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogCloudInvalidSource, device.SourceId ?? string.Empty));
                return;
            }

            var status = await GetShellyCloudStatusAsync(device.SourceConnectionId, false, token).ConfigureAwait(false)
                ?? throw new TimeoutException("Shelly Cloud not reachable");
            if (IsDeviceUpdating(device.ID)) return;

            bool changed;
            lock (_lockObject)
            {
                if (!status.TryGetValue(deviceId, out var deviceStatus))
                {
                    device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogCloudStatusMissing, deviceId));
                    // Sleeping battery devices may be missing from the cloud status: keep the last known state
                    bool keep = !ShouldMarkDeviceOffline(device);
                    changed = !keep && device.IsOnline;
                    if (!keep) device.IsOnline = false;
                }
                else if (IsShellyCloudOffline(deviceStatus))
                {
                    device.Log(() => $"Cloud ({deviceId}): offline");
                    changed = SetOfflineUnlessIgnored(device);
                }
                else
                {
                    var comp = GetShellyCloudComponents(deviceStatus).FirstOrDefault(c => c.Kind == kind && c.Channel == channel);
                    changed = comp is not null && ApplyShellyCloudState(device, kind, comp.State);
                    var cloudSensors = GetShellyCloudSensors(deviceStatus, comp);
                    changed |= UpdateShellyCloudSensors(device, cloudSensors);
                    bool wasUnknown = device.IsStateUnknown;
                    // Every cloud report confirms the main value, even if it did not change
                    if (kind == "sensor" && (changed || wasUnknown))
                    {
                        DevicesShellyBTParser.ApplyPrimarySensor(device, device.Type, device.Sensors, GetLocalizedSensorValue);
                        device.IsStateConfirmed = true;
                        changed = true;
                    }
                    if (GetShellyCloudLastReport(deviceStatus) is { } report && device.LastReport != report.ToLocalTime())
                    {
                        device.LastReport = report.ToLocalTime();
                        changed = true;
                    }
                    if (!device.IsOnline) { device.IsOnline = true; changed = true; }
                    device.Log(() =>
                    {
                        var context = Android.App.Application.Context;
                        string values = cloudSensors.Count == 0 ? context.GetString(Resource.String.DeviceLogNoSensorValues) : string.Join(", ", cloudSensors.Select(s => $"{s.Type}={s.Value}"));
                        string reportText = GetShellyCloudLastReport(deviceStatus) is { } r
                            ? context.GetString(Resource.String.DeviceLogReport, r.ToLocalTime().ToString("G"))
                            : context.GetString(Resource.String.DeviceLogNoTimestamp);
                        string message = context.GetString(Resource.String.DeviceLogCloudValues, deviceId, values) + "; "
                            + context.GetString(Resource.String.DeviceLogValue, device.SensorValue) + ", " + reportText;
                        if (comp is null)
                            message += "; " + context.GetString(Resource.String.DeviceLogComponentMissing, $"{kind}:{channel}");
                        return message + "; " + context.GetString(Resource.String.DeviceLogFields, string.Join(", ", deviceStatus.EnumerateObject().Select(p => p.Name)));
                    });
                }
            }
            if (changed) NotifyItemUpdated(device.ID);
        }

        private static Task SetShellyCloudDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags) =>
            TryParseShellyCloudSourceId(device.SourceId, out var deviceId, out var kind, out var channel)
                ? SendShellyCloudCommandAsync(device, changeFlags, device.SourceConnectionId, deviceId, kind, channel)
                : Task.CompletedTask;

        private static async Task SendShellyCloudCommandAsync(DeviceItem device, DeviceChangeFlags changeFlags, string? connectionId, string deviceId, string kind, int channel)
        {
            var creds = GetShellyCloudCredentials(connectionId);
            if (creds is null) return;

            string endpoint;
            Dictionary<string, object> body = new() { ["id"] = deviceId, ["channel"] = channel };
            if (kind == "cover")
            {
                if (!changeFlags.HasFlag(DeviceChangeFlags.CoverPosition)) return;
                endpoint = "cover";
                body["position"] = Math.Clamp(device.CoverPosition, 0, 100);
            }
            else if (kind == "sensor")
                return;
            else
            {
                bool isColor = kind is "rgb" or "rgbw";
                endpoint = kind == "light" || isColor ? "light" : "switch";
                body["on"] = device.On;
                int bri = (int)Math.Clamp(Math.Round((device.LightBrightness - 1) / 253.0 * 100), 1, 100);
                if (isColor && device.On)
                {
                    body["mode"] = "color";
                    body["gain"] = bri;
                    if (changeFlags.HasFlag(DeviceChangeFlags.Color))
                    {
                        body["red"] = (int)device.LightColor.R;
                        body["green"] = (int)device.LightColor.G;
                        body["blue"] = (int)device.LightColor.B;
                        if (kind == "rgbw") body["white"] = Math.Clamp(device.LightWhiteIntensity, 0, 255);
                    }
                }
                else if (kind == "light" && device.On)
                    body["brightness"] = bri;
            }

            try
            {
                using var response = await _scHttp.PostAsJsonAsync(
                    $"{creds.Value.Server}/v2/devices/api/set/{endpoint}?auth_key={Uri.EscapeDataString(creds.Value.AuthKey)}", body).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    global::Launcher21.AppLog.Swallowed(new HttpRequestException($"Shelly Cloud set {endpoint}: {(int)response.StatusCode}"));
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            finally { _scStatusCache.TryRemove(connectionId!, out _); }
        }

        // -----------------------------------------------------------------------------------------
        // Remote access for locally integrated Shelly devices
        // -----------------------------------------------------------------------------------------

        private const string ScMetaCloudId = "ShellyCloudId";
        private const string ScMetaCloudConnection = "ShellyCloudConnection";

        private static readonly ConcurrentDictionary<string, byte> _scLocalFallback = new(StringComparer.Ordinal);

        /// <summary>Last Shelly Cloud request per device for an unconfirmed state (retried every few minutes).</summary>
        private static readonly ConcurrentDictionary<string, DateTime> _scUnknownTried = new(StringComparer.Ordinal);

        private static readonly TimeSpan ScUnknownRetry = TimeSpan.FromMinutes(5);

        /// <summary>True if the cloud should be asked for an unconfirmed state now (rate limited per device).</summary>
        private static bool ShouldAskCloudForUnknown(DeviceItem device)
        {
            if (!device.HasUnknownValues) return false;
            var now = DateTime.UtcNow;
            if (_scUnknownTried.TryGetValue(device.Identifier, out var last) && now - last < ScUnknownRetry) return false;
            _scUnknownTried[device.Identifier] = now;
            return true;
        }

        /// <summary>True if a Shelly Cloud connection is configured that could serve this local Shelly device.</summary>
        private static bool HasShellyCloudConnection(DeviceItem device) =>
            device.SourceType is DeviceSourceType.Shelly or DeviceSourceType.ShellyBluetooth && GetShellyCloudConnections().Count > 0;

        /// <summary>True if a local Shelly device has been matched to a device of a configured Shelly Cloud connection.</summary>
        internal static bool HasShellyCloudRemote(DeviceItem device)
        {
            if (!HasShellyCloudConnection(device)) return false;
            lock (_lockObject)
                return device.SourceMetadata.TryGetValue(ScMetaCloudId, out var id) && !string.IsNullOrEmpty(id);
        }

        /// <summary>True if the device is in the home WLAN but locally unreachable and currently served via Shelly Cloud.</summary>
        private static bool IsShellyCloudFallbackActive(DeviceItem device) => _scLocalFallback.ContainsKey(device.Identifier);

        /// <summary>
        /// Polls a local Shelly device: locally whenever possible, via Shelly Cloud outside the home WLAN
        /// or if the device is not reachable locally.
        /// </summary>
        internal static async Task PollShellyWithCloudFallbackAsync(DeviceItem device, CancellationToken ct)
        {
            if (!HasShellyCloudConnection(device))
            {
                device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogLocalNoCloud));
                await PollShellyDevice(device, ct).ConfigureAwait(false);
                return;
            }
            if (IsShellyRemote(device))
            {
                device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogAwayCloud));
                _scLocalFallback.TryRemove(device.Identifier, out _);
                await PollShellyViaCloudAsync(device, ct).ConfigureAwait(false);
                return;
            }
            if (IsShellyCloudFallbackActive(device))
            {
                if (await GetShellyStatus(device.NetworkAddress, device.ShellyGen).ConfigureAwait(false) is null)
                {
                    device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogLocalUnavailableCloud));
                    await PollShellyViaCloudAsync(device, ct).ConfigureAwait(false);
                    return;
                }
                device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogLocalRestored));
                _scLocalFallback.TryRemove(device.Identifier, out _);
            }

            await PollShellyDevice(device, ct).ConfigureAwait(false);
            device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogLocalResult, device.IsOnline ? "online" : "offline", device.SensorValue));

            try
            {
                if (!device.IsOnline || ShouldAskCloudForUnknown(device))
                {
                    if (device.IsOnline) device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogUnknownCloud));
                    if (await FindShellyCloudStatusForLocalAsync(device, ct).ConfigureAwait(false) is null) { device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogCloudDeviceMissing)); return; }
                    if (!device.IsOnline) _scLocalFallback[device.Identifier] = 0;
                    await PollShellyViaCloudAsync(device, ct).ConfigureAwait(false);
                }
                else if (!HasShellyCloudRemote(device))
                {
                    // Link the device to its cloud counterpart while at home, so it stays reachable when away
                    await FindShellyCloudStatusForLocalAsync(device, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        /// <summary>
        /// Polls a BLU sensor: via its gateway whenever possible, via Shelly Cloud if the gateway is remote,
        /// served via cloud or offline, or if the gateway does not deliver the sensor.
        /// </summary>
        internal static async Task PollBluetoothWithCloudFallbackAsync(DeviceItem device, CancellationToken ct)
        {
            if (!HasShellyCloudConnection(device))
            {
                device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogShellyLocalOnly));
                await PollBluetoothDevice(device, ct).ConfigureAwait(false);
                return;
            }
            DeviceItem? gateway;
            lock (_lockObject)
                gateway = _devices.Find(d => d.NetworkAddress == device.NetworkAddress && d.SourceType == DeviceSourceType.Shelly);

            bool viaCloud = IsShellyRemote(gateway ?? device)
                || (gateway is not null && (!gateway.IsOnline || IsShellyCloudFallbackActive(gateway) || IsShellyRemote(gateway)));
            if (!viaCloud)
            {
                await PollBluetoothDevice(device, ct).ConfigureAwait(false);
                if (device.IsOnline && !ShouldAskCloudForUnknown(device)) return;
                device.Log(() => Android.App.Application.Context.GetString(device.IsOnline ? Resource.String.DeviceLogUnknownCloud : Resource.String.DeviceLogGatewayNoDataCloud));
            }
            else device.Log(() => Android.App.Application.Context.GetString(gateway is null ? Resource.String.DeviceLogGatewayUnknownCloud : Resource.String.DeviceLogGatewayUnavailableCloud));
            try
            {
                if (await FindShellyCloudStatusForLocalAsync(device, ct).ConfigureAwait(false) is null) { device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogCloudDeviceMissing)); return; }
                await PollShellyViaCloudAsync(device, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        /// <summary>Controls a local Shelly device via Shelly Cloud if it is remote or locally unreachable, otherwise locally.</summary>
        internal static Task ApplyShellyWithCloudFallbackAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
            HasShellyCloudConnection(device) && (IsShellyRemote(device) || IsShellyCloudFallbackActive(device))
                ? SetShellyViaCloudAsync(device, changeFlags)
                : SetShellyDeviceValues(device, changeFlags);

        /// <summary>True if the device stays reachable without the home WLAN (cloud source, HA with external URL, Shelly via cloud).</summary>
        internal static bool IsRemoteReachable(DeviceItem device) =>
            HasShellyCloudRemote(device)
            || (IsSsidIndependent(device.SourceType)
                && !(device.SourceType == DeviceSourceType.HomeAssistant && IsHomeAssistantLocalOnly(device.SourceConnectionId)));

        public static void SetShellyCloudConnection(string connectionId, string server, string authKey)
        {
            new SimpleStorage(ScStorageName).Put($"ScServer_{connectionId}", server);
            DeviceConnectionStore.SetSecret(connectionId, authKey);
            _scStatusCache.TryRemove(connectionId, out _);
        }

        /// <summary>Removes a Shelly Cloud connection including the auth key; devices are kept.</summary>
        public static void RemoveShellyCloudConnection(string connectionId)
        {
            var storage = new SimpleStorage(ScStorageName);
            var list = GetShellyCloudConnections().Where(x => !string.Equals(x, connectionId, StringComparison.OrdinalIgnoreCase)).ToList();
            storage.Put(ScConnectionsKey, string.Join(';', list));
            storage.Put($"ScServer_{connectionId}", string.Empty);
            DeviceConnectionStore.RemoveSecret(connectionId);
            _scStatusCache.TryRemove(connectionId, out _);
        }

        public static string? GetShellyCloudAuthKey(string connectionId) => DeviceConnectionStore.GetSecret(connectionId);

        private static string? NormalizeSsid(string? ssid)
        {
            ssid = ssid?.Trim().Trim('"');
            return string.IsNullOrEmpty(ssid) || ssid == "<unknown ssid>" ? null : ssid;
        }

        /// <summary>True if the device's home WLAN is not available (mobile data or another WLAN).</summary>
        internal static bool IsShellyRemote(DeviceItem device)
        {
            if (!IsLocalNetworkAvailable()) return true;
            string? home = NormalizeSsid(device.WifiSSID);
            string? current = NormalizeSsid(GetCurrentSSID());
            return home is not null && current is not null && !string.Equals(home, current, StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<(string ConnectionId, string DeviceId, JsonElement Status)?> FindShellyCloudStatusForLocalAsync(DeviceItem device, CancellationToken ct)
        {
            string mac = NormalizeMac(device.MACAddress?.Split("_Channel_")[0]);
            if (mac.Length < 12) return null;
            string? knownConnection, knownId;
            lock (_lockObject)
            {
                device.SourceMetadata.TryGetValue(ScMetaCloudConnection, out knownConnection);
                device.SourceMetadata.TryGetValue(ScMetaCloudId, out knownId);
            }

            foreach (var connection in GetShellyCloudConnections().OrderByDescending(c => c == knownConnection))
            {
                var status = await GetShellyCloudStatusAsync(connection, false, ct).ConfigureAwait(false);
                if (status is null) continue;
                if (connection == knownConnection && !string.IsNullOrEmpty(knownId) && status.TryGetValue(knownId, out var known))
                    return (connection, knownId, known);
                // BLU devices are listed under their own cloud id (e.g. "XB...") that only the device list maps to the MAC
                string? bluId;
                lock (_lockObject)
                    bluId = device.SourceMetadata.GetValueOrDefault(SourceMetadataKeys.ShellyCloudId);
                bluId ??= _bluCloudIds.GetValueOrDefault(mac.ToLowerInvariant());
                if (!string.IsNullOrEmpty(bluId) && status.TryGetValue(bluId, out var blu))
                {
                    lock (_lockObject)
                    {
                        device.SourceMetadata[ScMetaCloudConnection] = connection;
                        device.SourceMetadata[ScMetaCloudId] = bluId;
                        _isDataChanged = true;
                    }
                    return (connection, bluId, blu);
                }
                foreach (var (id, deviceStatus) in status)
                {
                    if (NormalizeMac(GetShellyCloudMac(deviceStatus)) != mac && NormalizeMac(id) != mac) continue;
                    lock (_lockObject)
                    {
                        device.SourceMetadata[ScMetaCloudConnection] = connection;
                        device.SourceMetadata[ScMetaCloudId] = id;
                        _isDataChanged = true;
                    }
                    return (connection, id, deviceStatus);
                }
            }
            return null;
        }

        private static ScComponent? FindShellyCloudComponentForLocal(DeviceItem device, JsonElement status)
        {
            int channel = Math.Max(device.ShellyOutputChannel, 0);
            var components = GetShellyCloudComponents(status).Where(c => c.Channel == channel && c.Kind != "sensor").ToList();
            string preferred = device.Type switch
            {
                DeviceType.Cover => "cover",
                DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT => "rgb",
                DeviceType.Dimmer or DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT or DeviceType.Bulb => "light",
                _ => "switch"
            };
            return components.FirstOrDefault(c => c.Kind == preferred || (preferred == "rgb" && c.Kind == "rgbw")) ?? components.FirstOrDefault();
        }

        /// <summary>Sensor types that describe the same measurement in different sources (e.g. BLU "Opening" vs. cloud "DoorWindow").</summary>
        private static bool IsEquivalentSensorType(string a, string b)
        {
            static int Group(string t) => t switch
            {
                SensorTypes.Door or SensorTypes.Window or SensorTypes.DoorWindow or SensorTypes.Opening => 1,
                SensorTypes.Motion or "Presence" => 2,
                _ => 0
            };
            int g = Group(a);
            return g != 0 && g == Group(b);
        }

        /// <summary>Polls a locally integrated Shelly device via Shelly Cloud (matched by MAC).</summary>
        internal static async Task PollShellyViaCloudAsync(DeviceItem device, CancellationToken ct)
        {
            var found = await FindShellyCloudStatusForLocalAsync(device, ct).ConfigureAwait(false)
                ?? throw new TimeoutException("Shelly device not reachable via Shelly Cloud");
            if (IsDeviceUpdating(device.ID)) return;

            bool changed;
            lock (_lockObject)
            {
                // Locally known battery devices sleep between reports even if the cloud status lacks battery fields
                bool offline = IsShellyCloudOffline(found.Status)
                    && (!DeviceCategoryNames.IsBatteryPowered(device) || DeviceCategoryNames.IsSleepingDeviceStale(GetShellyCloudLastReport(found.Status)));
                if (offline)
                {
                    device.Log(() => $"Cloud ({found.DeviceId}): offline");
                    changed = SetOfflineUnlessIgnored(device);
                }
                else
                {
                    changed = !device.IsOnline;
                    device.IsOnline = true;
                    if (GetShellyCloudLastReport(found.Status) is { } report && device.LastReport != report.ToLocalTime())
                    {
                        device.LastReport = report.ToLocalTime();
                        changed = true;
                    }
                    var comp = FindShellyCloudComponentForLocal(device, found.Status);
                    if (comp is not null) changed |= ApplyShellyCloudState(device, comp.Kind, comp.State);
                    // Update local sensors; sensors missing locally (e.g. sleeping devices) are taken from the cloud
                    var cloudSensors = GetShellyCloudSensors(found.Status, comp);
                    device.Log(() =>
                    {
                        var context = Android.App.Application.Context;
                        string values = cloudSensors.Count == 0 ? context.GetString(Resource.String.DeviceLogNoSensorValues) : string.Join(", ", cloudSensors.Select(s => $"{s.Type}={s.Value}"));
                        return context.GetString(Resource.String.DeviceLogCloudValues, found.DeviceId, values) + "; "
                            + context.GetString(Resource.String.DeviceLogKnownLocally, string.Join(", ", device.Sensors.Select(s => s.Type))) + "; "
                            + context.GetString(Resource.String.DeviceLogFields, string.Join(", ", found.Status.EnumerateObject().Select(p => p.Name)));
                    });
                    foreach (var s in cloudSensors)
                    {
                        var existing = device.Sensors.Find(x => x.Type == s.Type)
                            ?? device.Sensors.Find(x => IsEquivalentSensorType(x.Type, s.Type));
                        if (existing is null)
                        {
                            // Sleeping devices may never have reported this sensor locally: take it from the cloud
                            device.Sensors.Add(s);
                            changed = true;
                        }
                        else
                        {
                            if (existing.Value != s.Value || existing.IsUnknown) { existing.Value = s.Value; changed = true; }
                            if (UnitsService.IsTemperatureUnit(s.Unit) && existing.Unit != s.Unit) { existing.Unit = s.Unit; changed = true; }
                        }
                    }
                    if (comp is null && device.SetSensorText(GetDefaultSensorValue(device, null, device.Type), keepRaw: true))
                        changed = true;
                    if (comp is not null && !device.IsStateConfirmed) { device.IsStateConfirmed = true; changed = true; }
                    device.Log(() =>
                    {
                        var context = Android.App.Application.Context;
                        string reportText = GetShellyCloudLastReport(found.Status) is { } r
                            ? context.GetString(Resource.String.DeviceLogReport, r.ToLocalTime().ToString("G"))
                            : context.GetString(Resource.String.DeviceLogNoTimestamp);
                        string message = $"Cloud ({found.DeviceId}): " + context.GetString(Resource.String.DeviceLogValue, device.SensorValue) + ", " + reportText;
                        if (device.IsStateUnknown) message += ", " + context.GetString(Resource.String.DeviceLogMainStillUnknown);
                        if (device.Sensors.Any(s => s.IsUnknown)) message += ", " + context.GetString(Resource.String.DeviceLogNotReported, string.Join(", ", device.Sensors.Where(s => s.IsUnknown).Select(s => s.Type)));
                        return message;
                    });
                }
            }
            if (changed) NotifyItemUpdated(device.ID);
        }

        /// <summary>Controls a locally integrated Shelly device via Shelly Cloud.</summary>
        internal static async Task SetShellyViaCloudAsync(DeviceItem device, DeviceChangeFlags changeFlags)
        {
            try
            {
                var found = await FindShellyCloudStatusForLocalAsync(device, CancellationToken.None).ConfigureAwait(false);
                if (found is null) return;
                var comp = FindShellyCloudComponentForLocal(device, found.Value.Status);
                if (comp is null) return;
                await SendShellyCloudCommandAsync(device, changeFlags, found.Value.ConnectionId, found.Value.DeviceId, comp.Kind, comp.Channel).ConfigureAwait(false);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        private sealed class ShellyCloudProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.ShellyCloud;
            public int Priority => PriorityDirect - 20;
            public bool RequiresLocalNetwork => false;

            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollShellyCloudDevice(device, token);

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                SetShellyCloudDeviceValues(device, changeFlags);
        }

        private sealed class ShellyCloudCapabilities : DeviceCapabilityProvider
        {
            public override string GetSourceDisplayName(DeviceItem device) => "Shelly Cloud";
        }
    }
}
