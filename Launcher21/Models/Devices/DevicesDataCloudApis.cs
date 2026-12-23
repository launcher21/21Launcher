using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Cloud integrations with account credentials: Govee (Open API), SwitchBot (API v1.1) and tado° (device code login).
    /// SourceConnectionId = cloud connection, SourceId = provider specific device/zone id.
    /// The cloud APIs are rate limited, therefore polling is throttled per device (tado: per home).
    /// </summary>
    public static partial class DataPoolDevices
    {
        private static readonly HttpClient _cloudHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
        private static readonly ConcurrentDictionary<string, DateTime> _cloudLastPoll = new(StringComparer.Ordinal);
        private static readonly TimeSpan CloudPollInterval = TimeSpan.FromSeconds(60);

        // -----------------------------------------------------------------------------------------
        // Connection storage (shared by all account based clouds)
        // -----------------------------------------------------------------------------------------

        private static string CloudListKey(DeviceSourceType source) => $"{source}Connections";

        public static IReadOnlyList<string> GetCloudConnections(DeviceSourceType source) =>
            new SimpleStorage(ScStorageName).Get(CloudListKey(source), string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries);

        public static string GetCloudConnectionName(string connectionId) =>
            NullIfEmpty(new SimpleStorage(ScStorageName).Get($"CloudName_{connectionId}", string.Empty)) ?? connectionId;

        private static string? GetCloudSetting(string connectionId, string key) =>
            NullIfEmpty(new SimpleStorage(ScStorageName).Get($"Cloud{key}_{connectionId}", string.Empty));

        private static void SetCloudSetting(string connectionId, string key, string? value) =>
            new SimpleStorage(ScStorageName).Put($"Cloud{key}_{connectionId}", value ?? string.Empty);

        private static void SaveCloudConnection(DeviceSourceType source, string connectionId, string name, string secret)
        {
            var storage = new SimpleStorage(ScStorageName);
            storage.Put($"CloudName_{connectionId}", name);
            DeviceConnectionStore.SetSecret(connectionId, secret);
            var list = GetCloudConnections(source).ToList();
            if (!list.Contains(connectionId, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(connectionId);
                storage.Put(CloudListKey(source), string.Join(';', list));
            }
            ClearTadoAccessToken(connectionId);
            _tadoStateCache.TryRemove(connectionId, out _);
            _tadoAuthExpired.TryRemove(connectionId, out _);
            _tadoBlockedUntil.TryRemove(connectionId, out _);
        }

        /// <summary>Removes a cloud connection including its credentials; devices are kept.</summary>
        public static void RemoveCloudConnection(DeviceSourceType source, string connectionId)
        {
            var storage = new SimpleStorage(ScStorageName);
            var list = GetCloudConnections(source).Where(x => !string.Equals(x, connectionId, StringComparison.OrdinalIgnoreCase)).ToList();
            storage.Put(CloudListKey(source), string.Join(';', list));
            storage.Put($"CloudName_{connectionId}", string.Empty);
            SetCloudSetting(connectionId, "Home", null);
            DeviceConnectionStore.RemoveSecret(connectionId);
            ClearTadoAccessToken(connectionId);
            _tadoStateCache.TryRemove(connectionId, out _);
            _tadoAuthExpired.TryRemove(connectionId, out _);
        }

        /// <summary>Checks the stored credentials of a connection.</summary>
        public static async Task<bool> TestCloudConnectionAsync(DeviceSourceType source, string connectionId, CancellationToken ct)
        {
            try
            {
                string? secret = DeviceConnectionStore.GetSecret(connectionId);
                if (string.IsNullOrEmpty(secret)) return false;
                return source switch
                {
                    DeviceSourceType.GoveeCloud => await GoveeCloudGetDevicesAsync(secret, ct).ConfigureAwait(false) is not null,
                    DeviceSourceType.SwitchBot => SplitSwitchBotSecret(secret) is { } sb
                        && await SwitchBotGetDevicesAsync(sb.Token, sb.Secret, ct).ConfigureAwait(false) is not null,
                    DeviceSourceType.Tado => await GetTadoAccessTokenAsync(connectionId, ct).ConfigureAwait(false) is not null,
                    _ => false
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); return false; }
        }

        /// <summary>Imports the devices of a cloud connection. Must run inside a discovery session. Returns -1 on error.</summary>
        public static Task<int> ImportCloudDevicesAsync(DeviceSourceType source, string connectionId, CancellationToken ct) => source switch
        {
            DeviceSourceType.GoveeCloud => ImportGoveeCloudDevicesAsync(connectionId, ct),
            DeviceSourceType.SwitchBot => ImportSwitchBotDevicesAsync(connectionId, ct),
            DeviceSourceType.Tado => ImportTadoDevicesAsync(connectionId, ct),
            _ => Task.FromResult(-1)
        };

        // -----------------------------------------------------------------------------------------
        // Shared helpers
        // -----------------------------------------------------------------------------------------

        private static async Task<JsonElement?> CloudSendAsync(HttpRequestMessage request, CancellationToken ct, Action<HttpResponseMessage>? onError = null)
        {
            using (request)
            {
                using var response = await _cloudHttp.SendAsync(request, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    global::Launcher21.AppLog.Swallowed(new HttpRequestException($"{request.RequestUri?.Host}: {(int)response.StatusCode}"));
                    onError?.Invoke(response);
                    return null;
                }
                string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json)) return default(JsonElement);
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.Clone();
            }
        }

        /// <summary>True if the device should be polled now (cloud rate limits).</summary>
        private static bool IsCloudPollDue(DeviceItem device, TimeSpan interval)
        {
            var now = DateTime.UtcNow;
            if (_cloudLastPoll.TryGetValue(device.ID, out var last) && now - last < interval) return false;
            _cloudLastPoll[device.ID] = now;
            return true;
        }

        private static string? CloudString(JsonElement el, string property) =>
            el.ValueKind == JsonValueKind.Object && el.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static double? CloudNumber(JsonElement el, params string[] path)
        {
            foreach (var p in path)
                if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(p, out el)) return null;
            return el.ValueKind == JsonValueKind.Number ? el.GetDouble() : null;
        }

        private static int ToCloudPercent(byte brightness) => (int)Math.Clamp(Math.Round((brightness - 1) / 253.0 * 100), 1, 100);

        private static byte FromCloudPercent(double percent) => (byte)Math.Clamp(Math.Round(1 + percent / 100.0 * 253), 1, 254);

        private static DeviceItem CreateCloudDeviceItem(DeviceSourceType source, string connectionId, string sourceId, string address,
            string name, DeviceType type, List<SensorItem> sensors)
        {
            string id = DeviceIdentifiers.Build(source, sourceId, connectionId);
            lock (_lockObject)
            {
                var savedInfo = _devicesInfo.Find(x => x.Identifier == id);
                string label = savedInfo is { IsNameCustomized: true } && !string.IsNullOrEmpty(savedInfo.Label) ? savedInfo.Label : name;
                var item = new DeviceItem(id, sourceId, address, id, label, DevicesPersistence.MapDeviceTypeToCategory(type),
                    savedInfo?.SortPosition ?? _devices.Count + 1, savedInfo?.Favorite ?? false,
                    savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                    true, savedInfo?.Calls ?? 0, savedInfo?.Hide ?? false, true, false,
                    Android.Graphics.Color.White, 254)
                {
                    SourceType = source,
                    SourceId = sourceId,
                    SourceConnectionId = connectionId,
                    Type = type,
                    IsOnline = true,
                    IsNameCustomized = savedInfo?.IsNameCustomized ?? false
                };
                MergeSensorConfigs(sensors, savedInfo?.Sensors, type);
                item.Sensors = sensors;
                return item;
            }
        }

        private static void FinishCloudImport(DeviceSourceType source, string connectionId, ISet<string> presentIdentifiers)
        {
            MarkMissingAtSource(source, connectionId, presentIdentifiers);
            _saveRequired = true;
            CheckToSave();
            NotifyItemsBulkUpdated();
        }

        private static bool SetCloudOffline(DeviceItem device) => SetOfflineUnlessIgnored(device);

        private static bool SetCloudOnline(DeviceItem device)
        {
            bool changed = !device.IsOnline;
            device.IsOnline = true;
            return changed;
        }

        private static bool SetCloudOn(DeviceItem device, bool on)
        {
            if (device.On == on) return false;
            device.On = on;
            return true;
        }

        private static bool SetCloudBrightness(DeviceItem device, double percent)
        {
            byte value = FromCloudPercent(percent);
            if (device.LightBrightness == value) return false;
            device.LightBrightness = value;
            return true;
        }

        private static bool SetCloudColor(DeviceItem device, int r, int g, int b)
        {
            if (r + g + b <= 0) return false;
            var color = Android.Graphics.Color.Rgb(r, g, b);
            if (device.LightColor.ToArgb() == color.ToArgb()) return false;
            device.LightColor = color;
            return true;
        }

        private static bool SetCloudKelvin(DeviceItem device, double kelvin)
        {
            if (kelvin <= 0) return false;
            return ApplyReportedColorTemperature(device, (int)Math.Round(1000000 / kelvin));
        }

        private static SensorItem CloudSensor(string type, double value, string format, string unit) =>
            new() { Type = type, Value = value.ToString(format, System.Globalization.CultureInfo.InvariantCulture), Unit = unit, ShowOnDeviceTile = true };

        // -----------------------------------------------------------------------------------------
        // Govee Open API (https://developer.govee.com)
        // -----------------------------------------------------------------------------------------

        private const string GoveeCloudApi = "https://openapi.api.govee.com/router/api/v1";

        private static HttpRequestMessage GoveeCloudRequest(string apiKey, HttpMethod method, string path, object? body)
        {
            var request = new HttpRequestMessage(method, GoveeCloudApi + path);
            request.Headers.Add("Govee-API-Key", apiKey);
            if (body is not null) request.Content = JsonContent.Create(body);
            return request;
        }

        private static async Task<List<JsonElement>?> GoveeCloudGetDevicesAsync(string apiKey, CancellationToken ct)
        {
            var root = await CloudSendAsync(GoveeCloudRequest(apiKey, HttpMethod.Get, "/user/devices", null), ct).ConfigureAwait(false);
            if (root is not { ValueKind: JsonValueKind.Object } r || CloudNumber(r, "code") != 200) return null;
            return r.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data.EnumerateArray().ToList() : [];
        }

        /// <summary>Validates the API key and stores the connection. Returns the connection id or null.</summary>
        public static async Task<string?> ConnectGoveeCloudAsync(string apiKey, CancellationToken ct)
        {
            if (await GoveeCloudGetDevicesAsync(apiKey, ct).ConfigureAwait(false) is null) return null;
            string id = "goveecloud_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)))[..12].ToLowerInvariant();
            SaveCloudConnection(DeviceSourceType.GoveeCloud, id, $"Govee ({apiKey[..Math.Min(4, apiKey.Length)]}…)", apiKey);
            return id;
        }

        private static HashSet<string> GoveeInstances(JsonElement device) =>
            device.TryGetProperty("capabilities", out var caps) && caps.ValueKind == JsonValueKind.Array
                ? caps.EnumerateArray().Select(c => CloudString(c, "instance")).OfType<string>().ToHashSet(StringComparer.Ordinal)
                : [];

        private static DeviceType? MapGoveeCloudType(JsonElement device)
        {
            var inst = GoveeInstances(device);
            if (!inst.Contains("powerSwitch")) return null;
            if (inst.Contains("colorRgb")) return inst.Contains("colorTemperatureK") ? DeviceType.LightRGBCT : DeviceType.LightRGB;
            if (inst.Contains("colorTemperatureK")) return DeviceType.LightCT;
            if (inst.Contains("brightness")) return DeviceType.Dimmer;
            string? goveeType = CloudString(device, "type");
            string sku = CloudString(device, "sku") ?? string.Empty;
            if (goveeType == "devices.types.light" || sku.Contains("Group", StringComparison.OrdinalIgnoreCase)
                || (CloudString(device, "deviceName") ?? string.Empty).Contains("DreamView", StringComparison.OrdinalIgnoreCase))
                return DeviceType.Light;
            return goveeType == "devices.types.socket" ? DeviceType.Plug : DeviceType.Switch;
        }

        private static async Task<int> ImportGoveeCloudDevicesAsync(string connectionId, CancellationToken ct)
        {
            string? key = DeviceConnectionStore.GetSecret(connectionId);
            if (string.IsNullOrEmpty(key)) return -1;
            List<JsonElement>? devices;
            try { devices = await GoveeCloudGetDevicesAsync(key, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); return -1; }
            if (devices is null) return -1;

            var present = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in devices)
            {
                string? sku = CloudString(d, "sku"), mac = CloudString(d, "device");
                if (sku is null || mac is null || MapGoveeCloudType(d) is not { } type) continue;
                string name = CloudString(d, "deviceName") is { Length: > 0 } n ? n : $"Govee {sku}";
                var item = CreateCloudDeviceItem(DeviceSourceType.GoveeCloud, connectionId, $"{sku}|{mac}", "openapi.api.govee.com", name, type, []);
                item.ShellyModelType = sku;
                AddDeviceItem(item);
                present.Add(item.Identifier);
                var inst = GoveeInstances(d);
                if (inst.Contains("lightScene") || inst.Contains("diyScene"))
                {
                    try { await LoadGoveeCloudScenesAsync(key, sku, mac, inst, ct).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); }
                }
            }
            FinishCloudImport(DeviceSourceType.GoveeCloud, connectionId, present);
            return present.Count;
        }

        private sealed record GoveeCloudScene(string Name, string Instance, JsonElement Value);

        private static readonly ConcurrentDictionary<string, List<GoveeCloudScene>> _goveeCloudScenes = new(StringComparer.Ordinal);

        private static async Task LoadGoveeCloudScenesAsync(string key, string sku, string mac, HashSet<string> inst, CancellationToken ct)
        {
            var scenes = new List<GoveeCloudScene>();
            foreach (var (path, instance) in new[] { ("/device/scenes", "lightScene"), ("/device/diy-scenes", "diyScene") })
            {
                if (!inst.Contains(instance)) continue;
                var root = await CloudSendAsync(GoveeCloudRequest(key, HttpMethod.Post, path,
                    new { requestId = Guid.NewGuid().ToString("N"), payload = new { sku, device = mac } }), ct).ConfigureAwait(false);
                if (root is not { ValueKind: JsonValueKind.Object } r || !r.TryGetProperty("payload", out var payload)
                    || !payload.TryGetProperty("capabilities", out var caps) || caps.ValueKind != JsonValueKind.Array) continue;
                foreach (var cap in caps.EnumerateArray())
                {
                    if (!cap.TryGetProperty("parameters", out var p) || !p.TryGetProperty("options", out var options)
                        || options.ValueKind != JsonValueKind.Array) continue;
                    foreach (var o in options.EnumerateArray())
                        if (CloudString(o, "name") is { Length: > 0 } name && o.TryGetProperty("value", out var v))
                            scenes.Add(new GoveeCloudScene(name, CloudString(cap, "instance") ?? instance, v.Clone()));
                }
            }
            _goveeCloudScenes[$"{sku}|{mac}"] = scenes;
        }

        private static void ApplyGoveeCloudScene(DeviceItem device, GoveeCloudScene scene) => RunDetached(async () =>
        {
            if (!TrySplitCloudSourceId(device.SourceId, out var sku, out var mac)) return;
            string? key = DeviceConnectionStore.GetSecret(device.SourceConnectionId);
            if (string.IsNullOrEmpty(key)) return;
            await CloudSendAsync(GoveeCloudRequest(key, HttpMethod.Post, "/device/control", new
            {
                requestId = Guid.NewGuid().ToString("N"),
                payload = new { sku, device = mac, capability = new { type = "devices.capabilities.dynamic_scene", instance = scene.Instance, value = scene.Value } }
            }), CancellationToken.None).ConfigureAwait(false);
        });

        private sealed class GoveeCloudCapabilities : DeviceCapabilityProvider
        {
            private static List<GoveeCloudScene> Scenes(DeviceItem device) =>
                device.SourceId is { } id && _goveeCloudScenes.TryGetValue(id, out var s) ? s : [];

            public override string GetSourceDisplayName(DeviceItem device) => "Govee Cloud";
            public override string GetPresetSourceName(DeviceItem device) => "Govee";
            public override bool SupportsEffects(DeviceItem device) => Scenes(device).Count > 0;
            public override bool SupportsCustomEffects(DeviceItem device) => false;
            public override bool SupportsGroupEffects(DeviceItem device) => false;

            public override List<SimpleSelectionBoxItem> GetNativeEffects(DeviceItem device) =>
                Scenes(device).Select((s, i) => new SimpleSelectionBoxItem(i, s.Name, key: s.Name)).ToList();

            public override bool ApplyNativeEffect(DeviceItem device, SimpleSelectionBoxItem effect)
            {
                var scene = Scenes(device).FirstOrDefault(s => string.Equals(s.Name, effect.Title, StringComparison.OrdinalIgnoreCase));
                if (scene is not null) ApplyGoveeCloudScene(device, scene);
                return false;
            }
        }

        private static bool TrySplitCloudSourceId(string? sourceId, out string first, out string second)
        {
            first = second = string.Empty;
            int sep = sourceId?.IndexOf('|') ?? -1;
            if (sep <= 0) return false;
            first = sourceId![..sep];
            second = sourceId[(sep + 1)..];
            return second.Length > 0;
        }

		private static bool IsGoveeStatelessDevice(DeviceItem device, string sku) =>
			device.Type == DeviceType.Switch
			|| sku.Contains("Group", StringComparison.OrdinalIgnoreCase)
			|| sku.Contains("Scene", StringComparison.OrdinalIgnoreCase)
			|| (device.Label ?? string.Empty).Contains("DreamView", StringComparison.OrdinalIgnoreCase);
        private static async Task PollGoveeCloudDevice(DeviceItem device, CancellationToken token)
        {
            if (!TrySplitCloudSourceId(device.SourceId, out var sku, out var mac) || !IsCloudPollDue(device, CloudPollInterval)) return;
            string? key = DeviceConnectionStore.GetSecret(device.SourceConnectionId);
			if (string.IsNullOrEmpty(key)) return;

			if (!_goveeCloudScenes.ContainsKey($"{sku}|{mac}"))
			{
				_goveeCloudScenes[$"{sku}|{mac}"] = [];
				RunDetached(async () =>
				{
					try
					{
						await LoadGoveeCloudScenesAsync(key, sku, mac, ["lightScene", "diyScene"], CancellationToken.None).ConfigureAwait(false);
						NotifyItemUpdated(device.ID);
					}
					catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
				});
			}

			// Govee groups/scenes have no device state of their own: keep them online, the state query is best effort only
			bool stateless = IsGoveeStatelessDevice(device, sku);
			if (stateless && SetCloudOnline(device)) NotifyItemUpdated(device.ID);

			JsonElement? response;
			try
			{
				response = await CloudSendAsync(GoveeCloudRequest(key, HttpMethod.Post, "/device/state",
					new { requestId = Guid.NewGuid().ToString("N"), payload = new { sku, device = mac } }), token).ConfigureAwait(false);
			}
			catch (Exception) when (stateless) { return; }
			if (response is not { } root)
			{
				if (stateless) return;
				throw new TimeoutException("Govee Cloud not reachable");
			}
            if (IsDeviceUpdating(device.ID)) return;
            if (!root.TryGetProperty("payload", out var payload) || !payload.TryGetProperty("capabilities", out var caps) || caps.ValueKind != JsonValueKind.Array) return;

            bool changed = false;
            lock (_lockObject)
            {
                foreach (var cap in caps.EnumerateArray())
                {
                    if (!cap.TryGetProperty("state", out var state) || !state.TryGetProperty("value", out var value)) continue;
                    switch (CloudString(cap, "instance"))
                    {
                        case "online":
                            bool online = value.ValueKind != JsonValueKind.False
                                && !(value.ValueKind == JsonValueKind.String && value.GetString() is "false" or "0")
                                || stateless || IsIgnoreConnectionStatusActive(device);
                            changed |= online ? SetCloudOnline(device) : SetCloudOffline(device);
                            break;
                        case "powerSwitch" when value.ValueKind == JsonValueKind.Number:
                            changed |= SetCloudOn(device, value.GetInt32() == 1);
                            break;
                        case "brightness" when value.ValueKind == JsonValueKind.Number:
                            changed |= SetCloudBrightness(device, value.GetDouble());
                            break;
                        case "colorRgb" when value.ValueKind == JsonValueKind.Number && value.GetInt32() > 0:
                            int rgb = value.GetInt32();
                            changed |= SetCloudColor(device, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
                            break;
                        case "colorTemperatureK" when value.ValueKind == JsonValueKind.Number:
                            changed |= SetCloudKelvin(device, value.GetDouble());
                            break;
                    }
                }
            }
            if (changed) NotifyItemUpdated(device.ID);
        }

        private static async Task SetGoveeCloudDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags)
        {
            if (!TrySplitCloudSourceId(device.SourceId, out var sku, out var mac)) return;
            string? key = DeviceConnectionStore.GetSecret(device.SourceConnectionId);
            if (string.IsNullOrEmpty(key)) return;

            var commands = new List<(string Type, string Instance, object Value)>();
            if (changeFlags.HasFlag(DeviceChangeFlags.Power) || !device.On)
                commands.Add(("devices.capabilities.on_off", "powerSwitch", device.On ? 1 : 0));
            if (device.On)
            {
                if (changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                    commands.Add(("devices.capabilities.range", "brightness", ToCloudPercent(device.LightBrightness)));
                if (changeFlags.HasFlag(DeviceChangeFlags.Color))
                    commands.Add(("devices.capabilities.color_setting", "colorRgb", (device.LightColor.R << 16) | (device.LightColor.G << 8) | device.LightColor.B));
                else if (changeFlags.HasFlag(DeviceChangeFlags.ColorTemperature) && device.LightColorTemperature > 0)
                    commands.Add(("devices.capabilities.color_setting", "colorTemperatureK", Math.Clamp(1000000 / device.LightColorTemperature, 2000, 9000)));
            }

            try
            {
                foreach (var (type, instance, value) in commands)
                    await CloudSendAsync(GoveeCloudRequest(key, HttpMethod.Post, "/device/control", new
                    {
                        requestId = Guid.NewGuid().ToString("N"),
                        payload = new { sku, device = mac, capability = new { type, instance, value } }
                    }), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        // -----------------------------------------------------------------------------------------
        // SwitchBot API v1.1 (https://github.com/OpenWonderLabs/SwitchBotAPI)
        // -----------------------------------------------------------------------------------------

        private const string SwitchBotApi = "https://api.switch-bot.com/v1.1";

        private static (string Token, string Secret)? SplitSwitchBotSecret(string? stored)
        {
            int sep = stored?.IndexOf('\n') ?? -1;
            return sep <= 0 ? null : (stored![..sep], stored[(sep + 1)..]);
        }

        private static HttpRequestMessage SwitchBotRequest(string token, string secret, HttpMethod method, string path, object? body)
        {
            string t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
            string nonce = Guid.NewGuid().ToString("N");
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            string sign = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(token + t + nonce)));
            var request = new HttpRequestMessage(method, SwitchBotApi + path);
            request.Headers.TryAddWithoutValidation("Authorization", token);
            request.Headers.Add("sign", sign);
            request.Headers.Add("t", t);
            request.Headers.Add("nonce", nonce);
            if (body is not null) request.Content = JsonContent.Create(body);
            return request;
        }

        private static async Task<JsonElement?> SwitchBotSendAsync(string token, string secret, HttpMethod method, string path, object? body, CancellationToken ct)
        {
            var root = await CloudSendAsync(SwitchBotRequest(token, secret, method, path, body), ct).ConfigureAwait(false);
            return root is { ValueKind: JsonValueKind.Object } r ? r : null;
        }

        private static async Task<List<JsonElement>?> SwitchBotGetDevicesAsync(string token, string secret, CancellationToken ct) =>
            (await SwitchBotGetDeviceListsAsync(token, secret, ct).ConfigureAwait(false))?.Devices;

        private static async Task<(List<JsonElement> Devices, List<JsonElement> Remotes)?> SwitchBotGetDeviceListsAsync(string token, string secret, CancellationToken ct)
        {
            var root = await SwitchBotSendAsync(token, secret, HttpMethod.Get, "/devices", null, ct).ConfigureAwait(false);
            if (root is not { } r || CloudNumber(r, "statusCode") != 100) return null;
            if (!r.TryGetProperty("body", out var body)) return ([], []);
            static List<JsonElement> List(JsonElement b, string name) =>
                b.TryGetProperty(name, out var l) && l.ValueKind == JsonValueKind.Array ? l.EnumerateArray().ToList() : [];
            return (List(body, "deviceList"), List(body, "infraredRemoteList"));
        }

        // ---- SwitchBot virtual infrared remotes (sent via Hub; no status feedback, state is assumed) ----

        private const string SwitchBotIrPrefix = "IR:";
        private static readonly string[] SwitchBotIrClimateModes = ["auto", "cool", "dry", "fan_only", "heat"];
        private static readonly string[] SwitchBotIrFanModes = ["low", "medium", "high"];
        private static readonly ConcurrentDictionary<string, string> _switchBotIrModes = new(StringComparer.Ordinal);

        private static bool IsSwitchBotIr(DeviceItem device) =>
            device.SourceType == DeviceSourceType.SwitchBot && TrySplitCloudSourceId(device.SourceId, out _, out var t) && t.StartsWith(SwitchBotIrPrefix, StringComparison.Ordinal);

        private static DeviceType? MapSwitchBotIrType(string remoteType)
        {
            string t = remoteType.StartsWith("DIY ", StringComparison.OrdinalIgnoreCase) ? remoteType[4..] : remoteType;
            return t switch
            {
                "Air Conditioner" => DeviceType.Climate,
                "Fan" => DeviceType.Fan,
                "TV" or "IPTV" or "Set Top Box" or "Projector" => DeviceType.TV,
                                "Speaker" => DeviceType.Speaker,
                                "Streamer" or "DVD" => DeviceType.MediaPlayer,
                "Others" => null, // only user-defined buttons, names are not provided by the API
                _ => DeviceType.Switch
            };
        }

        private static async Task SetSwitchBotIrValues(DeviceItem device, string deviceId, string remoteType, (string Token, string Secret) creds, bool modeChanged)
        {
            var commands = new List<(string Command, object Parameter)>();
            string mode = _switchBotIrModes.TryGetValue(device.ID, out var m) ? m : string.Empty;
            switch (device.Type)
            {
                case DeviceType.Climate:
                    int modeNo = Array.IndexOf(SwitchBotIrClimateModes, mode) is >= 0 and var i ? i + 1 : 1;
                    int temp = (int)Math.Round(Math.Clamp(device.TargetTemperature, 16f, 30f));
                    commands.Add(("setAll", $"{temp},{modeNo},1,{(device.On ? "on" : "off")}"));
                    break;
                case DeviceType.Fan when modeChanged && device.On && mode.Length > 0:
                    commands.Add((mode switch { "low" => "lowSpeed", "high" => "highSpeed", _ => "middleSpeed" }, "default"));
                    break;
                default:
                    commands.Add((device.On ? "turnOn" : "turnOff", "default"));
                    break;
            }
            await SendSwitchBotCommandsAsync(creds, deviceId, commands).ConfigureAwait(false);
        }

        private static async Task SendSwitchBotCommandsAsync((string Token, string Secret) creds, string deviceId, List<(string Command, object Parameter)> commands)
        {
            try
            {
                foreach (var (command, parameter) in commands)
                    await SwitchBotSendAsync(creds.Token, creds.Secret, HttpMethod.Post, $"/devices/{Uri.EscapeDataString(deviceId)}/commands",
                        new { command, parameter, commandType = "command" }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        private static void SendSwitchBotIrCommand(DeviceItem device, string command)
        {
            if (!TrySplitCloudSourceId(device.SourceId, out var deviceId, out _)) return;
            if (SplitSwitchBotSecret(DeviceConnectionStore.GetSecret(device.SourceConnectionId)) is not { } creds) return;
            _ = SendSwitchBotCommandsAsync(creds, deviceId, [(command, "default")]);
        }

        private sealed class SwitchBotCapabilities : DeviceCapabilityProvider
        {
            public override string GetSourceDisplayName(DeviceItem device) => "SwitchBot Cloud";

            public override (string Current, string[] Modes)? GetModes(DeviceItem device)
            {
                if (!IsSwitchBotIr(device)) return null;
                string[]? modes = device.Type switch
                {
                    DeviceType.Climate => SwitchBotIrClimateModes,
                    DeviceType.Fan => SwitchBotIrFanModes,
                    _ => null
                };
                return modes is null ? null : (_switchBotIrModes.TryGetValue(device.ID, out var m) ? m : modes[0], modes);
            }

            public override void SetMode(DeviceItem device, string mode)
            {
                if (!IsSwitchBotIr(device)) return;
                _switchBotIrModes[device.ID] = mode;
                if (!TrySplitCloudSourceId(device.SourceId, out var deviceId, out var t)) return;
                if (SplitSwitchBotSecret(DeviceConnectionStore.GetSecret(device.SourceConnectionId)) is not { } creds) return;
                _ = SetSwitchBotIrValues(device, deviceId, t[SwitchBotIrPrefix.Length..], creds, true);
            }

            public override (float Min, float Max)? GetTargetTemperatureRange(DeviceItem device) =>
                IsSwitchBotIr(device) && device.Type == DeviceType.Climate ? (16f, 30f) : null;

            public override bool SupportsAction(DeviceItem device, DeviceAction action) =>
                IsSwitchBotIr(device) && device.Type is (DeviceType.MediaPlayer or DeviceType.TV or DeviceType.Speaker) && action is (DeviceAction.MediaPrevious or DeviceAction.MediaNext);

            public override void RunAction(DeviceItem device, DeviceAction action, string? code = null)
            {
                if (!SupportsAction(device, action)) return;
                bool tv = TrySplitCloudSourceId(device.SourceId, out _, out var t) && t is "IR:TV" or "IR:IPTV" or "IR:Streamer" or "IR:Set Top Box" or "IR:DIY TV";
                SendSwitchBotIrCommand(device, action == DeviceAction.MediaNext ? (tv ? "channelAdd" : "Next") : (tv ? "channelSub" : "Previous"));
            }

            public override int? GetVolume(DeviceItem device) =>
                IsSwitchBotIr(device) && device.Type is (DeviceType.MediaPlayer or DeviceType.TV or DeviceType.Speaker) ? 50 : null;

            public override void SetVolume(DeviceItem device, int percent) =>
                SendSwitchBotIrCommand(device, percent >= 50 ? "volumeAdd" : "volumeSub");
        }

        /// <summary>Validates token/secret from the SwitchBot app and stores the connection. Returns the connection id or null.</summary>
        public static async Task<string?> ConnectSwitchBotAsync(string token, string secret, CancellationToken ct)
        {
            if (await SwitchBotGetDevicesAsync(token, secret, ct).ConfigureAwait(false) is null) return null;
            string id = "switchbot_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))[..12].ToLowerInvariant();
            SaveCloudConnection(DeviceSourceType.SwitchBot, id, $"SwitchBot ({token[..Math.Min(4, token.Length)]}…)", token + "\n" + secret);
            return id;
        }

        /// <summary>Validates and replaces the credentials of an existing Govee/SwitchBot connection; the connection id and its devices are kept.</summary>
        public static async Task<bool> UpdateCloudCredentialsAsync(DeviceSourceType source, string connectionId, string key, string? secret, CancellationToken ct)
        {
            bool valid = source switch
            {
                DeviceSourceType.GoveeCloud => await GoveeCloudGetDevicesAsync(key, ct).ConfigureAwait(false) is not null,
                DeviceSourceType.SwitchBot when !string.IsNullOrEmpty(secret) => await SwitchBotGetDevicesAsync(key, secret, ct).ConfigureAwait(false) is not null,
                _ => false
            };
            if (!valid) return false;
            DeviceConnectionStore.SetSecret(connectionId, source == DeviceSourceType.SwitchBot ? key + "\n" + secret : key);
            return true;
        }

        private static DeviceType? MapSwitchBotType(string type) => type switch
        {
            "Plug" or "Plug Mini (US)" or "Plug Mini (JP)" or "Plug Mini (EU)" => DeviceType.Plug,
            "Bot" or "Relay Switch 1" or "Relay Switch 1PM" => DeviceType.Switch,
            "Color Bulb" or "Strip Light" or "Strip Light 3" or "Floor Lamp" => DeviceType.LightRGBCT,
            "Ceiling Light" or "Ceiling Light Pro" => DeviceType.LightCT,
            "Curtain" or "Curtain3" or "Roller Shade" => DeviceType.Cover,
            "Smart Lock" or "Smart Lock Pro" or "Smart Lock Ultra" => DeviceType.Lock,
            "Meter" or "MeterPlus" or "Meter Pro" or "Meter Pro CO2" or "WoIOSensor" or "Hub 2" => DeviceType.TemperatureSensor,
            // Only the cameras with documented RTSP access (Camera Account)
            "Pan/Tilt Cam Plus 2K" or "Pan/Tilt Cam Plus 3K" => DeviceType.Camera,
            _ => null
        };

        private static async Task<int> ImportSwitchBotDevicesAsync(string connectionId, CancellationToken ct)
        {
            if (SplitSwitchBotSecret(DeviceConnectionStore.GetSecret(connectionId)) is not { } creds) return -1;
            (List<JsonElement> Devices, List<JsonElement> Remotes)? lists;
            try { lists = await SwitchBotGetDeviceListsAsync(creds.Token, creds.Secret, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); return -1; }
            if (lists is not { } l) return -1;
            var devices = l.Devices;

            var present = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in l.Remotes)
            {
                string? deviceId = CloudString(r, "deviceId"), remoteType = CloudString(r, "remoteType");
                if (deviceId is null || remoteType is null || MapSwitchBotIrType(remoteType) is not { } type) continue;
                string name = CloudString(r, "deviceName") is { Length: > 0 } n ? n : $"SwitchBot {remoteType}";
                var item = CreateCloudDeviceItem(DeviceSourceType.SwitchBot, connectionId, $"{deviceId}|{SwitchBotIrPrefix}{remoteType}", "api.switch-bot.com", name, type, []);
                item.ShellyModelType = remoteType;
                AddDeviceItem(item);
                present.Add(item.Identifier);
            }
            foreach (var d in devices)
            {
                string? deviceId = CloudString(d, "deviceId"), deviceType = CloudString(d, "deviceType");
                if (deviceId is null || deviceType is null || MapSwitchBotType(deviceType) is not { } type) continue;
                string name = CloudString(d, "deviceName") is { Length: > 0 } n ? n : $"SwitchBot {deviceType}";
                var item = CreateCloudDeviceItem(DeviceSourceType.SwitchBot, connectionId, $"{deviceId}|{deviceType}", "api.switch-bot.com", name, type, []);
                item.ShellyModelType = deviceType;
                AddDeviceItem(item);
                present.Add(item.Identifier);
            }
            FinishCloudImport(DeviceSourceType.SwitchBot, connectionId, present);
            return present.Count;
        }

        /// <summary>Spreads the status calls so that the account stays below the SwitchBot limit of 10000 calls per day.</summary>
        private static TimeSpan SwitchBotPollInterval(DeviceItem device)
        {
            int count;
            lock (_lockObject)
                count = _devices.Count(d => d.SourceType == DeviceSourceType.SwitchBot && d.SourceConnectionId == device.SourceConnectionId
                    && d.Type != DeviceType.Camera && d.SourceId?.Contains("|" + SwitchBotIrPrefix, StringComparison.Ordinal) != true);
            return TimeSpan.FromSeconds(Math.Max(CloudPollInterval.TotalSeconds, count * 86400.0 / 8000));
        }

        private static async Task PollSwitchBotDevice(DeviceItem device, CancellationToken token)
        {
            if (!TrySplitCloudSourceId(device.SourceId, out var deviceId, out var deviceType)) return;
            if (device.Type == DeviceType.Camera || deviceType.StartsWith(SwitchBotIrPrefix, StringComparison.Ordinal))
            {
                // The cloud delivers no status for cameras (live view uses the local RTSP access) and virtual IR remotes; no API call needed
                if (IsCloudPollDue(device, CloudPollInterval) && SetCloudOnline(device)) NotifyItemUpdated(device.ID);
                return;
            }
            if (!IsCloudPollDue(device, SwitchBotPollInterval(device))) return;
            if (SplitSwitchBotSecret(DeviceConnectionStore.GetSecret(device.SourceConnectionId)) is not { } creds) return;

            var root = await SwitchBotSendAsync(creds.Token, creds.Secret, HttpMethod.Get, $"/devices/{Uri.EscapeDataString(deviceId)}/status", null, token).ConfigureAwait(false);
            if (root is not { } response)
            {
                // HTTP error of the API (e.g. daily limit exceeded): says nothing about the device, keep its state
                device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogSwitchBotApiError));
                return;
            }
            root = response;
            if (IsDeviceUpdating(device.ID)) return;

            bool changed;
            lock (_lockObject)
            {
                int? code = (int?)CloudNumber(root.Value, "statusCode");
                if (code != 100 || !root.Value.TryGetProperty("body", out var s) || s.ValueKind != JsonValueKind.Object)
                {
                    // 161/171: device or hub offline. Other codes (e.g. 190: not synchronized with the server) keep the state
                    if (code is 161 or 171) changed = SetCloudOffline(device);
                    else
                    {
                        device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogSwitchBotStatus, code?.ToString() ?? string.Empty));
                        changed = false;
                    }
                }
                else
                {
                    changed = SetCloudOnline(device);
                    if (CloudString(s, "power") is { } power) changed |= SetCloudOn(device, power == "on");
                    if (CloudString(s, "lockState") is { } lockState) changed |= SetCloudOn(device, lockState == "locked");
                    if (CloudNumber(s, "brightness") is { } bri) changed |= SetCloudBrightness(device, bri);
                    if (CloudNumber(s, "colorTemperature") is { } k) changed |= SetCloudKelvin(device, k);
                    if (CloudString(s, "color")?.Split(':') is { Length: 3 } rgb
                        && int.TryParse(rgb[0], out var r) && int.TryParse(rgb[1], out var g) && int.TryParse(rgb[2], out var b))
                        changed |= SetCloudColor(device, r, g, b);
                    if (CloudNumber(s, "slidePosition") is { } slide)
                    {
                        // SwitchBot: 0 = open, 100 = closed
                        int position = Math.Clamp(100 - (int)slide, 0, 100);
                        if (device.CoverPosition != position) { device.CoverPosition = position; changed = true; }
                    }

                    if (CloudNumber(s, "temperature") is { } temp)
                        changed |= device.SetSensorReading(temp, SensorTypes.GetCanonicalUnit(SensorTypes.Temperature), "0.#");
                    var sensors = new List<SensorItem>();
                    if (CloudNumber(s, "humidity") is { } hum) sensors.Add(CloudSensor(SensorTypes.Humidity, hum, "F0", "%"));
                    if (CloudNumber(s, "CO2") is { } co2) sensors.Add(CloudSensor(SensorTypes.CO2, co2, "F0", " ppm"));
                    if (CloudNumber(s, "battery") is { } bat) sensors.Add(CloudSensor(SensorTypes.Battery, bat, "F0", "%"));
                    if (CloudNumber(s, "weight") is { } watt && deviceType.StartsWith("Plug", StringComparison.Ordinal))
                        sensors.Add(CloudSensor(SensorTypes.Power, watt, "F1", " W"));
                    changed |= UpdateShellyCloudSensors(device, sensors);
                }
            }
            if (changed) NotifyItemUpdated(device.ID);
        }

        private static async Task SetSwitchBotDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags)
        {
            if (!TrySplitCloudSourceId(device.SourceId, out var deviceId, out var deviceType)) return;
            if (SplitSwitchBotSecret(DeviceConnectionStore.GetSecret(device.SourceConnectionId)) is not { } creds) return;
            if (deviceType.StartsWith(SwitchBotIrPrefix, StringComparison.Ordinal))
            {
                await SetSwitchBotIrValues(device, deviceId, deviceType[SwitchBotIrPrefix.Length..], creds, false).ConfigureAwait(false);
                return;
            }

            var commands = new List<(string Command, object Parameter)>();
            switch (device.Type)
            {
                case DeviceType.TemperatureSensor:
                case DeviceType.Camera:
                    return;
                case DeviceType.Cover:
                    if (!changeFlags.HasFlag(DeviceChangeFlags.CoverPosition)) return;
                    int closed = Math.Clamp(100 - device.CoverPosition, 0, 100);
                    commands.Add(("setPosition", deviceType == "Roller Shade" ? closed : $"0,ff,{closed}"));
                    break;
                case DeviceType.Lock:
                    commands.Add((device.On ? "lock" : "unlock", "default"));
                    break;
                default:
                    if (changeFlags.HasFlag(DeviceChangeFlags.Power) || !device.On)
                        commands.Add((device.On ? "turnOn" : "turnOff", "default"));
                    if (device.On && changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                        commands.Add(("setBrightness", ToCloudPercent(device.LightBrightness)));
                    if (device.On && changeFlags.HasFlag(DeviceChangeFlags.Color))
                        commands.Add(("setColor", $"{device.LightColor.R}:{device.LightColor.G}:{device.LightColor.B}"));
                    else if (device.On && changeFlags.HasFlag(DeviceChangeFlags.ColorTemperature) && device.LightColorTemperature > 0)
                        commands.Add(("setColorTemperature", Math.Clamp(1000000 / device.LightColorTemperature, 2700, 6500)));
                    break;
            }

            await SendSwitchBotCommandsAsync(creds, deviceId, commands).ConfigureAwait(false);
        }

        // -----------------------------------------------------------------------------------------
        // tado
        // Free accounts are limited to about 100 API calls per day, therefore the zone states are cached per home.
        // -----------------------------------------------------------------------------------------

        private const string TadoAuth = "https://login.tado.com/oauth2";
        private const string TadoApi = "https://my.tado.com/api/v2";
        private const string TadoClientId = "1bb50063-6b0c-4d11-bd99-387f4a91cc46";
        private static readonly TimeSpan TadoCacheDuration = TimeSpan.FromMinutes(15);

        // The refresh token rotates on every use. A refresh that times out after tado° already rotated it loses the login,
        // therefore token requests get much more time than normal API calls.
        private static readonly HttpClient _tadoAuthHttp = new() { Timeout = TimeSpan.FromSeconds(60) };

        private static readonly ConcurrentDictionary<string, (string Token, DateTime Expires)> _tadoTokens = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, (DateTime Time, JsonElement States)> _tadoStateCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> _tadoLocks = new(StringComparer.OrdinalIgnoreCase);

        public sealed record TadoLoginRequest(string DeviceCode, string UserCode, string VerificationUrl, int Interval, int ExpiresIn);

        /// <summary>Starts the tado° login. The user confirms the code at VerificationUrl in the browser.</summary>
        public static async Task<TadoLoginRequest?> StartTadoLoginAsync(CancellationToken ct)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Post, $"{TadoAuth}/device_authorize")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = TadoClientId, ["scope"] = "offline_access" })
                };
                var root = await CloudSendAsync(request, ct).ConfigureAwait(false);
                if (root is not { ValueKind: JsonValueKind.Object } r || CloudString(r, "device_code") is not { } deviceCode) return null;
                return new TadoLoginRequest(deviceCode, CloudString(r, "user_code") ?? string.Empty,
                    CloudString(r, "verification_uri_complete") ?? CloudString(r, "verification_uri") ?? "https://login.tado.com",
                    (int)(CloudNumber(r, "interval") ?? 5), (int)(CloudNumber(r, "expires_in") ?? 300));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); return null; }
        }

        /// <summary>Waits for the browser confirmation and stores the first home as connection. Returns the connection id or null.</summary>
        public static async Task<string?> CompleteTadoLoginAsync(TadoLoginRequest login, CancellationToken ct)
        {
            var end = DateTime.UtcNow.AddSeconds(login.ExpiresIn);
            int interval = Math.Max(2, login.Interval);
            while (DateTime.UtcNow < end)
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), ct).ConfigureAwait(false);
                HttpResponseMessage response;
                string json;
                try
                {
                    response = await _tadoAuthHttp.PostAsync($"{TadoAuth}/token", new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["client_id"] = TadoClientId,
                        ["device_code"] = login.DeviceCode,
                        ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
                    }), ct).ConfigureAwait(false);
                    json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
                {
                    global::Launcher21.AppLog.Swallowed(ex);
                    continue;
                }

                JsonElement root;
                using (response)
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
                        root = doc.RootElement.Clone();
                    }
                    catch (JsonException)
                    {
                        // Error pages (e.g. 5xx HTML) are transient: keep polling. Unparsable success responses are not usable.
                        if (response.IsSuccessStatusCode) return null;
                        continue;
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        string? error = CloudString(root, "error");
                        if (error == "slow_down") interval += 5;
                        if (error is "authorization_pending" or "slow_down") continue;
                        if (error is null && ((int)response.StatusCode == 429 || (int)response.StatusCode >= 500)) continue;
                        return null;
                    }
                }
                if (CloudString(root, "access_token") is not { } access || CloudString(root, "refresh_token") is not { } refresh) return null;

                // The device code is already consumed – retry once instead of losing the login.
                var me = await TryGetTadoMeAsync(access, ct).ConfigureAwait(false);
                if (me is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                    me = await TryGetTadoMeAsync(access, ct).ConfigureAwait(false);
                }
                if (me is not { ValueKind: JsonValueKind.Object } m || !m.TryGetProperty("homes", out var homes)
                    || homes.ValueKind != JsonValueKind.Array || homes.GetArrayLength() == 0) return null;
                var home = homes[0];
                string homeId = CloudNumber(home, "id")?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                if (homeId.Length == 0) return null;

                string id = "tado_" + homeId;
                SaveCloudConnection(DeviceSourceType.Tado, id, CloudString(home, "name") is { Length: > 0 } n ? $"tado° {n}" : "tado°", refresh);
                SetCloudSetting(id, "Home", homeId);
                _tadoAuthExpired.TryRemove(id, out _);
                _tadoBlockedUntil.TryRemove(id, out _);
                _tadoStateCache.TryRemove(id, out _);
                StoreTadoAccessToken(id, access, root);
                return id;
            }
            return null;
        }

        private static async Task<JsonElement?> TryGetTadoMeAsync(string access, CancellationToken ct)
        {
            try { return await CloudSendAsync(TadoRequest(access, HttpMethod.Get, "/me", null), ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        // ---- tado° rate limit / login state and visibility based polling ----

        // Free accounts allow about 100 requests per day: poll often only while a tile is on screen, otherwise hourly
        private static readonly TimeSpan TadoGeofenceVisibleInterval = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan TadoZoneVisibleInterval = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan TadoHiddenInterval = TimeSpan.FromMinutes(60);
        private static readonly TimeSpan TadoDefaultBlock = TimeSpan.FromMinutes(60);

        private static readonly ConcurrentDictionary<string, bool> _tadoAuthExpired = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, DateTime> _tadoBlockedUntil = new(StringComparer.OrdinalIgnoreCase);

        public enum TadoIssue { None, RateLimited, LoginExpired }

        public static TadoIssue GetTadoIssue(string connectionId) =>
            _tadoAuthExpired.ContainsKey(connectionId) || string.IsNullOrEmpty(DeviceConnectionStore.GetSecret(connectionId)) ? TadoIssue.LoginExpired
            : _tadoBlockedUntil.TryGetValue(connectionId, out var until) && until > DateTime.UtcNow ? TadoIssue.RateLimited
            : TadoIssue.None;

        private static void OnTadoError(string connectionId, HttpResponseMessage response)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter is { } ra
                    ? ra.Delta ?? (ra.Date is { } date ? date.UtcDateTime - DateTime.UtcNow : TadoDefaultBlock)
                    : TadoDefaultBlock;
                _tadoBlockedUntil[connectionId] = DateTime.UtcNow + (retry > TimeSpan.Zero ? retry : TadoDefaultBlock);
            }
            else if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                ClearTadoAccessToken(connectionId);
        }

        private static Task<JsonElement?> TadoSendAsync(string connectionId, HttpRequestMessage request, CancellationToken ct) =>
            GetTadoIssue(connectionId) is not TadoIssue.None
                ? DisposeAndReturnNull(request)
                : CloudSendAsync(request, ct, response => OnTadoError(connectionId, response));

        private static Task<JsonElement?> DisposeAndReturnNull(HttpRequestMessage request)
        {
            request.Dispose();
            return Task.FromResult<JsonElement?>(null);
        }

        private static bool IsAnyTadoZoneVisible(string connectionId)
        {
            lock (_lockObject)
                return _devices.Any(d => d.SourceType == DeviceSourceType.Tado && d.Type != DeviceType.Geofence
                    && string.Equals(d.SourceConnectionId, connectionId, StringComparison.OrdinalIgnoreCase) && IsDeviceVisible(d.ID));
        }

        /// <summary>Tiles became visible: rate limited cloud devices are refreshed on the next poll cycle.</summary>
        private static void OnDevicesBecameVisible(IEnumerable<string> deviceIds)
        {
            foreach (var id in deviceIds)
            {
                DeviceItem? device;
                lock (_lockObject) device = _devices.FirstOrDefault(d => d.ID == id);
                if (device is { SourceType: DeviceSourceType.HomeAssistant, Type: DeviceType.EnergyFlow }) { OnHaEnergyBecameVisible(device); continue; }
                if (device is { SourceType: DeviceSourceType.HomeAssistant, Type: DeviceType.EnergyConsumption }) { OnHaConsumptionBecameVisible(device); continue; }
                if (device?.SourceType != DeviceSourceType.Tado || string.IsNullOrEmpty(device.SourceConnectionId)) continue;
                if (device.Type == DeviceType.Geofence) _cloudLastPoll.TryRemove(id, out _);
                else if (_tadoStateCache.TryGetValue(device.SourceConnectionId, out var c) && DateTime.UtcNow - c.Time > TadoZoneVisibleInterval)
                    _tadoStateCache.TryRemove(device.SourceConnectionId, out _);
            }
        }

        private static HttpRequestMessage TadoRequest(string accessToken, HttpMethod method, string path, object? body)
        {
            var request = new HttpRequestMessage(method, TadoApi + path);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            if (body is not null) request.Content = JsonContent.Create(body);
            return request;
        }

        /// <summary>Valid access token from memory or storage. Persisting it means an app restart within its lifetime does not rotate the refresh token.</summary>
        private static string? GetCachedTadoAccessToken(string connectionId)
        {
            if (_tadoTokens.TryGetValue(connectionId, out var cached) && cached.Expires > DateTime.UtcNow) return cached.Token;
            if (GetCloudSetting(connectionId, "Access") is { } token
                && DateTime.TryParse(GetCloudSetting(connectionId, "AccessExpires"), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var expires)
                && expires > DateTime.UtcNow)
            {
                _tadoTokens[connectionId] = (token, expires);
                return token;
            }
            return null;
        }

        private static void StoreTadoAccessToken(string connectionId, string access, JsonElement root)
        {
            var expires = DateTime.UtcNow.AddSeconds((CloudNumber(root, "expires_in") ?? 600) - 30);
            _tadoTokens[connectionId] = (access, expires);
            SetCloudSetting(connectionId, "Access", access);
            SetCloudSetting(connectionId, "AccessExpires", expires.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        }

        private static void ClearTadoAccessToken(string connectionId)
        {
            _tadoTokens.TryRemove(connectionId, out _);
            SetCloudSetting(connectionId, "Access", null);
            SetCloudSetting(connectionId, "AccessExpires", null);
        }

        /// <summary>Returns a valid access token; refreshes it with the (rotating) refresh token if necessary.</summary>
        private static async Task<string?> GetTadoAccessTokenAsync(string connectionId, CancellationToken ct)
        {
            if (GetCachedTadoAccessToken(connectionId) is { } cachedToken) return cachedToken;
            if (GetTadoIssue(connectionId) is not TadoIssue.None) return null;
            var gate = _tadoLocks.GetOrAdd(connectionId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (GetCachedTadoAccessToken(connectionId) is { } token) return token;
                string? refresh = DeviceConnectionStore.GetSecret(connectionId);
                if (string.IsNullOrEmpty(refresh)) return null;

                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (attempt > 0) await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                    using var request = new HttpRequestMessage(HttpMethod.Post, $"{TadoAuth}/token")
                    {
                        Content = new FormUrlEncodedContent(new Dictionary<string, string>
                        {
                            ["client_id"] = TadoClientId,
                            ["grant_type"] = "refresh_token",
                            ["refresh_token"] = refresh
                        })
                    };

                    // The refresh token rotates: once sent, the answer must be read and stored even if the caller
                    // cancels (e.g. app suspend), otherwise the new token is lost and a new login is required.
                    HttpResponseMessage response;
                    string json;
                    try
                    {
                        response = await _tadoAuthHttp.SendAsync(request, CancellationToken.None).ConfigureAwait(false);
                        json = await response.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                    {
                        global::Launcher21.AppLog.Swallowed(ex);
                        continue;
                    }

                    using (response)
                    {
                        JsonElement root;
                        try
                        {
                            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
                            root = doc.RootElement.Clone();
                        }
                        catch (JsonException) { root = default; }

                        if (!response.IsSuccessStatusCode)
                        {
                            global::Launcher21.AppLog.Swallowed(new HttpRequestException($"tado token refresh: {(int)response.StatusCode}"));
                            if (root.ValueKind == JsonValueKind.Object
                                && CloudString(root, "error") is "invalid_grant" or "invalid_token" or "access_denied")
                            {
                                _tadoAuthExpired[connectionId] = true;
                                return null;
                            }
                            if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                            {
                                OnTadoError(connectionId, response);
                                return null;
                            }
                            if ((int)response.StatusCode >= 500) continue;
                            return null;
                        }

                        if (root.ValueKind != JsonValueKind.Object || CloudString(root, "access_token") is not { } access) return null;
                        if (CloudString(root, "refresh_token") is { Length: > 0 } newRefresh)
                            DeviceConnectionStore.SetSecret(connectionId, newRefresh);
                        _tadoAuthExpired.TryRemove(connectionId, out _);
                        _tadoBlockedUntil.TryRemove(connectionId, out _);
                        StoreTadoAccessToken(connectionId, access, root);
                        return access;
                    }
                }
                return null;
            }
            finally { gate.Release(); }
        }

        private static async Task<JsonElement?> GetTadoZoneStatesAsync(string connectionId, bool force, CancellationToken ct, TimeSpan? maxAge = null)
        {
            // A stale cache is better than nothing while rate limited; an expired login must become visible (devices go offline)
            if (!force && _tadoStateCache.TryGetValue(connectionId, out var cached)
                && (DateTime.UtcNow - cached.Time < (maxAge ?? TadoCacheDuration) || GetTadoIssue(connectionId) == TadoIssue.RateLimited))
                return cached.States;
            string? home = GetCloudSetting(connectionId, "Home");
            if (home is null || await GetTadoAccessTokenAsync(connectionId, ct).ConfigureAwait(false) is not { } access) return null;
            var root = await TadoSendAsync(connectionId, TadoRequest(access, HttpMethod.Get, $"/homes/{home}/zoneStates", null), ct).ConfigureAwait(false);
            if (root is not { ValueKind: JsonValueKind.Object } r || !r.TryGetProperty("zoneStates", out var states)) return null;
            _tadoStateCache[connectionId] = (DateTime.UtcNow, states.Clone());
            return states;
        }

        private static async Task<int> ImportTadoDevicesAsync(string connectionId, CancellationToken ct)
        {
            try
            {
                string? home = GetCloudSetting(connectionId, "Home");
                if (home is null || await GetTadoAccessTokenAsync(connectionId, ct).ConfigureAwait(false) is not { } access) return -1;
                var zones = await TadoSendAsync(connectionId, TadoRequest(access, HttpMethod.Get, $"/homes/{home}/zones", null), ct).ConfigureAwait(false);
                if (zones is not { ValueKind: JsonValueKind.Array } list) return -1;
                _tadoZonesCache[connectionId] = (DateTime.UtcNow, list.Clone());
                var states = await GetTadoZoneStatesAsync(connectionId, true, ct).ConfigureAwait(false);

                var present = new HashSet<string>(StringComparer.Ordinal);
                foreach (var zone in list.EnumerateArray())
                {
                    string? zoneId = CloudNumber(zone, "id")?.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string? zoneType = CloudString(zone, "type");
                    DeviceType? type = zoneType switch
                    {
                        "HEATING" => IsTadoTrvOnlyZone(zone) ? DeviceType.TRV : DeviceType.Climate,
                        "AIR_CONDITIONING" => DeviceType.Climate,
                        "HOT_WATER" => DeviceType.WaterHeater,
                        _ => null
                    };
                    if (zoneId is null || zoneType is null || type is null) continue;
                    var item = CreateCloudDeviceItem(DeviceSourceType.Tado, connectionId, $"{zoneId}|{zoneType}", "my.tado.com",
                        CloudString(zone, "name") ?? $"tado° {zoneId}", type.Value, []);
                    if (states is { } s && s.TryGetProperty(zoneId, out var state)) ApplyTadoState(item, state);
                    ApplyTadoZoneHealth(item, zone);
                    AddDeviceItem(item);
                    present.Add(item.Identifier);
                }
                var geofence = CreateCloudDeviceItem(DeviceSourceType.Tado, connectionId, $"{home}|{TadoGeofenceZone}", "my.tado.com",
                    $"{GetCloudConnectionName(connectionId)} Geofencing", DeviceType.Geofence, []);
                await RefreshTadoGeofenceAsync(geofence, connectionId, home, ct).ConfigureAwait(false);
                AddDeviceItem(geofence);
                present.Add(geofence.Identifier);
                FinishCloudImport(DeviceSourceType.Tado, connectionId, present);
                return present.Count;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); return -1; }
        }

        // ---- tado° zone hardware (thermostat type, battery, connection) ----

        private static readonly TimeSpan TadoZonesCacheDuration = TimeSpan.FromMinutes(30);
        private static readonly ConcurrentDictionary<string, (DateTime Time, JsonElement Zones)> _tadoZonesCache = new(StringComparer.OrdinalIgnoreCase);

        private static IEnumerable<JsonElement> GetTadoZoneDevices(JsonElement zone) =>
            zone.TryGetProperty("devices", out var d) && d.ValueKind == JsonValueKind.Array ? d.EnumerateArray() : [];

        /// <summary>Heating zone made of radiator thermostats only (VA01/VA02, no wall thermostat or bridge-controlled boiler unit).</summary>
        private static bool IsTadoTrvOnlyZone(JsonElement zone)
        {
            var types = GetTadoZoneDevices(zone).Select(d => CloudString(d, "deviceType") ?? string.Empty).ToList();
            return types.Count > 0 && types.All(t => t.StartsWith("VA", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Combined "problem" sensor of a zone: active when any thermostat reports low battery or is disconnected.</summary>
        private static bool ApplyTadoZoneHealth(DeviceItem device, JsonElement zone)
        {
            var devices = GetTadoZoneDevices(zone).ToList();
            if (devices.Count == 0) return false;
            bool lowBattery = devices.Any(d => CloudString(d, "batteryState") is { } b && b != "NORMAL");
            bool disconnected = devices.Any(d => d.TryGetProperty("connectionState", out var c) && c.ValueKind == JsonValueKind.Object
                && c.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.False);
            var sensor = new SensorItem
            {
                Id = 1,
                Type = SensorTypes.Problem,
                Value = lowBattery || disconnected ? "1" : "0",
                DefaultName = SensorDefaultNames.ForBatteryAndConnection(lowBattery, disconnected),
                ShowOnDeviceTile = true,
                WarningOnState = "1"
            };
            var existing = device.Sensors.Find(x => x.Type == SensorTypes.Problem && x.Id == 1);
            if (existing is null)
            {
                device.Sensors.Add(sensor);
                _saveRequired = true;
                return true;
            }
            bool changed = DeviceItem.ReportSensorValue(existing, sensor.Value);
            if (existing.DefaultName == sensor.DefaultName) return changed;
            existing.DefaultName = sensor.DefaultName;
            _saveRequired = true;
            return true;
        }

        private static async Task<bool> RefreshTadoZoneHealthAsync(DeviceItem device, string connectionId, string zoneId, CancellationToken ct)
        {
            if (!_tadoZonesCache.TryGetValue(connectionId, out var cached) || DateTime.UtcNow - cached.Time > TadoZonesCacheDuration)
            {
                string? home = GetCloudSetting(connectionId, "Home");
                if (home is null || await GetTadoAccessTokenAsync(connectionId, ct).ConfigureAwait(false) is not { } access) return false;
                if (await TadoSendAsync(connectionId, TadoRequest(access, HttpMethod.Get, $"/homes/{home}/zones", null), ct).ConfigureAwait(false) is not { ValueKind: JsonValueKind.Array } zones)
                    return false;
                cached = (DateTime.UtcNow, zones.Clone());
                _tadoZonesCache[connectionId] = cached;
            }
            foreach (var zone in cached.Zones.EnumerateArray())
                if (CloudNumber(zone, "id")?.ToString(System.Globalization.CultureInfo.InvariantCulture) == zoneId)
                    lock (_lockObject) return ApplyTadoZoneHealth(device, zone);
            return false;
        }

        // ---- tado° geofencing (home presence + mobile devices) ----

        private const string TadoGeofenceZone = "GEOFENCE";
        private static readonly ConcurrentDictionary<string, IReadOnlyList<GeofenceRadarView.Blip>> _geofenceBlips = new(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, (string Current, string[] Modes)> _geofenceModes = new(StringComparer.Ordinal);
        private static readonly string[] GeofenceModes = ["auto", "home", "away"];

        /// <summary>Persons shown on the radar of a geofencing device (any source).</summary>
        public static IReadOnlyList<GeofenceRadarView.Blip> GetGeofenceBlips(string deviceId) =>
            _geofenceBlips.TryGetValue(deviceId, out var b) ? b : [];

        private static bool IsTadoGeofence(DeviceItem device) =>
            TrySplitCloudSourceId(device.SourceId, out _, out var kind) && kind == TadoGeofenceZone;

        private static async Task<bool> RefreshTadoGeofenceAsync(DeviceItem device, string connectionId, string home, CancellationToken ct)
        {
            if (await GetTadoAccessTokenAsync(connectionId, ct).ConfigureAwait(false) is not { } access) return SetCloudOffline(device);
            var state = await TadoSendAsync(connectionId, TadoRequest(access, HttpMethod.Get, $"/homes/{home}/state", null), ct).ConfigureAwait(false);
            if (state is not { ValueKind: JsonValueKind.Object } s) return SetCloudOffline(device);
            // Radar data (one request per poll) only while the tile is on screen
            var mobiles = IsDeviceVisible(device.ID) || !_geofenceBlips.ContainsKey(device.ID)
                ? await TadoSendAsync(connectionId, TadoRequest(access, HttpMethod.Get, $"/homes/{home}/mobileDevices", null), ct).ConfigureAwait(false)
                : null;

            bool changed = SetCloudOnline(device);
            bool atHome = CloudString(s, "presence") == "HOME";
            changed |= SetCloudOn(device, atHome);
            bool locked = s.TryGetProperty("presenceLocked", out var pl) && pl.ValueKind == JsonValueKind.True;
            string mode = locked ? (atHome ? "home" : "away") : "auto";
            if (!_geofenceModes.TryGetValue(device.ID, out var m) || m.Current != mode) { _geofenceModes[device.ID] = (mode, GeofenceModes); changed = true; }

            if (mobiles is null && _geofenceBlips.TryGetValue(device.ID, out var known))
            {
                int knownHome = known.Count(b => b.AtHome);
                var c = Android.App.Application.Context;
                changed |= device.SetSensorText(known.Count > 0
                    ? $"{knownHome}/{known.Count} {c.GetString(Resource.String.GeofenceHome)}"
                    : c.GetString(atHome ? Resource.String.GeofenceHome : Resource.String.WaterHeaterAway));
                return changed;
            }

            var blips = new List<GeofenceRadarView.Blip>();
            if (mobiles is { ValueKind: JsonValueKind.Array } list)
                foreach (var md in list.EnumerateArray())
                {
                    if (!md.TryGetProperty("location", out var loc) || loc.ValueKind != JsonValueKind.Object) continue;
                    bool home1 = loc.TryGetProperty("atHome", out var ah) && ah.ValueKind == JsonValueKind.True;
                    double? bearing = loc.TryGetProperty("bearingFromHome", out var bh) && bh.ValueKind == JsonValueKind.Object
                        ? CloudNumber(bh, "degrees") : null;
                    blips.Add(new(CloudString(md, "name") ?? "?", home1, CloudNumber(loc, "relativeDistanceFromHomeFence") ?? 1, home1 ? null : bearing));
                }
            int homeCount = blips.Count(b => b.AtHome);
            var ctx = Android.App.Application.Context;
            changed |= device.SetSensorText(blips.Count > 0
                ? $"{homeCount}/{blips.Count} {ctx.GetString(Resource.String.GeofenceHome)}"
                : ctx.GetString(atHome ? Resource.String.GeofenceHome : Resource.String.WaterHeaterAway));
            if (!_geofenceBlips.TryGetValue(device.ID, out var old) || !old.SequenceEqual(blips)) { _geofenceBlips[device.ID] = blips; changed = true; }
            return changed;
        }

        private static async Task PollTadoGeofence(DeviceItem device, CancellationToken token)
        {
            if (string.IsNullOrEmpty(device.SourceConnectionId) || !TrySplitCloudSourceId(device.SourceId, out var home, out _)) return;
            if (GetTadoIssue(device.SourceConnectionId) == TadoIssue.LoginExpired) { if (SetCloudOffline(device)) NotifyItemUpdated(device.ID); return; }
            if (GetTadoIssue(device.SourceConnectionId) is not TadoIssue.None
                || !IsCloudPollDue(device, IsDeviceVisible(device.ID) ? TadoGeofenceVisibleInterval : TadoHiddenInterval)) return;
            bool changed = await RefreshTadoGeofenceAsync(device, device.SourceConnectionId, home, token).ConfigureAwait(false);
            if (changed) NotifyItemUpdated(device.ID);
        }

        /// <summary>mode: "auto" = tado° geofencing decides, "home"/"away" = presence locked.</summary>
        private static async Task SetTadoGeofenceModeAsync(DeviceItem device, string mode)
        {
            string? connectionId = device.SourceConnectionId;
            if (string.IsNullOrEmpty(connectionId) || !TrySplitCloudSourceId(device.SourceId, out var home, out _)) return;
            try
            {
                if (await GetTadoAccessTokenAsync(connectionId, CancellationToken.None).ConfigureAwait(false) is not { } access) return;
                var request = mode == "auto"
                    ? TadoRequest(access, HttpMethod.Delete, $"/homes/{home}/presenceLock", null)
                    : TadoRequest(access, HttpMethod.Put, $"/homes/{home}/presenceLock", new { homePresence = mode == "home" ? "HOME" : "AWAY" });
                await TadoSendAsync(connectionId, request, CancellationToken.None).ConfigureAwait(false);
                _tadoStateCache.TryRemove(connectionId, out _);
                await RefreshTadoGeofenceAsync(device, connectionId, home, CancellationToken.None).ConfigureAwait(false);
                NotifyItemUpdated(device.ID);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        private static bool ApplyTadoState(DeviceItem device, JsonElement state)
        {
            bool changed = SetCloudOnline(device);
            if (state.TryGetProperty("link", out var link) && CloudString(link, "state") == "OFFLINE")
                return SetCloudOffline(device) | changed;
            bool manual = state.TryGetProperty("overlay", out var overlay) && overlay.ValueKind == JsonValueKind.Object;
            if (!_tadoManual.TryGetValue(device.ID, out var wasManual) || wasManual != manual) { _tadoManual[device.ID] = manual; changed = true; }
            if (state.TryGetProperty("setting", out var setting))
            {
                bool on = CloudString(setting, "power") == "ON";
                changed |= SetCloudOn(device, on);
                if (on && CloudNumber(setting, "temperature", "celsius") is { } target)
                {
                    float t = (float)Math.Round(target, 1);
                    if (Math.Abs(device.TargetTemperature - t) > 0.01f) { device.TargetTemperature = t; changed = true; }
                    if (t > 5f) device.LastTargetTemperature = t;
                }
            }
            var sensors = new List<SensorItem>();
            if (CloudNumber(state, "sensorDataPoints", "insideTemperature", "celsius") is { } inside)
            {
                changed |= device.SetSensorReading(inside, SensorTypes.GetCanonicalUnit(SensorTypes.Temperature), "0.#");
                sensors.Add(CloudSensor(SensorTypes.Temperature, inside, "F1", SensorTypes.GetCanonicalUnit(SensorTypes.Temperature)));
            }
            if (CloudNumber(state, "sensorDataPoints", "humidity", "percentage") is { } hum)
                sensors.Add(CloudSensor(SensorTypes.Humidity, hum, "F0", "%"));
            if (sensors.Count > 0)
                changed |= UpdateShellyCloudSensors(device, sensors);
            // Room temperature is the main sensor of a tado° zone (unless the user chose another one)
            if (device.Sensors.Count > 0 && !device.Sensors.Any(x => x.IsDefaultSensor)
                && device.Sensors.Find(x => x.Type == SensorTypes.Temperature) is { } temp)
            {
                temp.IsDefaultSensor = true;
                changed = true;
            }
            return changed;
        }

        private static async Task PollTadoDevice(DeviceItem device, CancellationToken token)
        {
            if (device.Type == DeviceType.Geofence) { await PollTadoGeofence(device, token).ConfigureAwait(false); return; }
            if (string.IsNullOrEmpty(device.SourceConnectionId) || !TrySplitCloudSourceId(device.SourceId, out var zoneId, out _)) return;
            var states = await GetTadoZoneStatesAsync(device.SourceConnectionId, false, token,
                    IsAnyTadoZoneVisible(device.SourceConnectionId) ? TadoZoneVisibleInterval : TadoHiddenInterval).ConfigureAwait(false)
                ?? throw new TimeoutException(GetTadoIssue(device.SourceConnectionId) == TadoIssue.LoginExpired ? "tado° login expired" : "tado° not reachable");
            if (IsDeviceUpdating(device.ID)) return;
            bool changed;
            lock (_lockObject)
                changed = states.TryGetProperty(zoneId, out var state) ? ApplyTadoState(device, state) : SetCloudOffline(device);
            changed |= await RefreshTadoZoneHealthAsync(device, device.SourceConnectionId, zoneId, token).ConfigureAwait(false);
            if (changed)
            {
                NotifyItemUpdated(device.ID);
                CheckToSave();
            }
        }

        private static async Task SetTadoDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags)
        {
            if (device.Type == DeviceType.Geofence)
            {
                if (changeFlags.HasFlag(DeviceChangeFlags.Power)) await SetTadoGeofenceModeAsync(device, device.On ? "home" : "away").ConfigureAwait(false);
                return;
            }
            string? connectionId = device.SourceConnectionId;
            if (string.IsNullOrEmpty(connectionId) || !TrySplitCloudSourceId(device.SourceId, out var zoneId, out var zoneType)) return;
            try
            {
                string? home = GetCloudSetting(connectionId, "Home");
                if (home is null || await GetTadoAccessTokenAsync(connectionId, CancellationToken.None).ConfigureAwait(false) is not { } access) return;

                bool off = !device.On || (changeFlags.HasFlag(DeviceChangeFlags.TargetTemperature) && device.TargetTemperature <= 5f);
                float target = device.TargetTemperature > 5f ? device.TargetTemperature : device.LastTargetTemperature;
                var setting = new Dictionary<string, object> { ["type"] = zoneType, ["power"] = off ? "OFF" : "ON" };
                if (!off && zoneType != "HOT_WATER") setting["temperature"] = new { celsius = Math.Round(Math.Clamp(target, 5f, 30f), 1) };
                await TadoSendAsync(connectionId, TadoRequest(access, HttpMethod.Put, $"/homes/{home}/zones/{zoneId}/overlay", new
                {
                    setting,
                    termination = new { typeSkillBasedApp = "MANUAL" }
                }), CancellationToken.None).ConfigureAwait(false);
                _tadoManual[device.ID] = true;
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            finally { _tadoStateCache.TryRemove(connectionId, out _); }
        }

        /// <summary>tado° mode: "auto" = follow the smart schedule (remove overlay), "manual" = keep current setting permanently.</summary>
        private static async Task SetTadoModeAsync(DeviceItem device, string mode)
        {
            string? connectionId = device.SourceConnectionId;
            if (string.IsNullOrEmpty(connectionId) || !TrySplitCloudSourceId(device.SourceId, out var zoneId, out _)) return;
            if (mode != TadoModeAuto) { await SetTadoDeviceValues(device, DeviceChangeFlags.None).ConfigureAwait(false); NotifyItemUpdated(device.ID); return; }
            try
            {
                string? home = GetCloudSetting(connectionId, "Home");
                if (home is null || await GetTadoAccessTokenAsync(connectionId, CancellationToken.None).ConfigureAwait(false) is not { } access) return;
                await TadoSendAsync(connectionId, TadoRequest(access, HttpMethod.Delete, $"/homes/{home}/zones/{zoneId}/overlay", null), CancellationToken.None).ConfigureAwait(false);
                _tadoManual[device.ID] = false;
                if (await GetTadoZoneStatesAsync(connectionId, true, CancellationToken.None).ConfigureAwait(false) is { } states
                    && states.TryGetProperty(zoneId, out var state))
                    lock (_lockObject) ApplyTadoState(device, state);
                NotifyItemUpdated(device.ID);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        private const string TadoModeAuto = "auto";
        private const string TadoModeManual = "manual";
        private static readonly ConcurrentDictionary<string, bool> _tadoManual = new(StringComparer.Ordinal);

        private sealed class TadoCapabilities() : DeviceCapabilityProvider
        {
            private static readonly string[] Modes = [TadoModeAuto, TadoModeManual];
            public override string GetSourceDisplayName(DeviceItem device) => "tado°";

            public override (string Current, string[] Modes)? GetModes(DeviceItem device) =>
                device.Type == DeviceType.Geofence
                    ? (_geofenceModes.TryGetValue(device.ID, out var g) ? g : null)
                    : _tadoManual.TryGetValue(device.ID, out var manual) ? (manual ? TadoModeManual : TadoModeAuto, Modes) : null;

            public override void SetMode(DeviceItem device, string mode)
            {
                if (device.Type == DeviceType.Geofence)
                {
                    if (_geofenceModes.TryGetValue(device.ID, out var g)) _geofenceModes[device.ID] = (mode, g.Modes);
                    _ = SetTadoGeofenceModeAsync(device, mode);
                    return;
                }
                _tadoManual[device.ID] = mode == TadoModeManual;
                _ = SetTadoModeAsync(device, mode);
            }
        }

        // -----------------------------------------------------------------------------------------
        // Providers / capabilities
        // -----------------------------------------------------------------------------------------

        private sealed class CloudProvider(DeviceSourceType sourceType, Func<DeviceItem, CancellationToken, Task> poll,
            Func<DeviceItem, DeviceChangeFlags, Task> apply) : IDeviceProvider
        {
            public DeviceSourceType SourceType => sourceType;
            public int Priority => PriorityDirect - 20;
            public bool RequiresLocalNetwork => false;
            public Task PollAsync(DeviceItem device, CancellationToken token) => poll(device, token);
            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) => apply(device, changeFlags);
        }

        private sealed class CloudCapabilities(string displayName) : DeviceCapabilityProvider
        {
            public override string GetSourceDisplayName(DeviceItem device) => displayName;
        }
    }
}
