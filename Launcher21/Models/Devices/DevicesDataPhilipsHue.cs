using System.Collections.Concurrent;
using System.Text.Json;
using Tmds.MDns;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Philips Hue Integration Layer (CLIP API v2)
    /// Handles Bridge discovery, authentication, light discovery, and control
    /// </summary>
    public static class DevicesDataPhilipsHue
    {
        private const int DiscoveryTimeoutMs = 5000;
        private const int HttpTimeoutMs = 3000;
        private const string AppName = "Launcher21";
        private const string DeviceName = "AndroidDevice";

        // Hue bridges use a self-signed certificate on the local network (HTTPS is mandatory for API v2).
        // The certificate fingerprint is pinned on first contact (pairing) and verified afterwards.
        // One shared HTTP/2 connection (multiplexed) avoids a TLS handshake per light when many lights are switched at once.
        private static readonly HttpClient _httpClient = new(new SocketsHttpHandler
        {
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(10),
            PooledConnectionLifetime = TimeSpan.FromHours(1),
            KeepAlivePingDelay = TimeSpan.FromSeconds(30),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(10),
            KeepAlivePingPolicy = HttpKeepAlivePingPolicy.Always,
            EnableMultipleHttp2Connections = false,
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (sender, cert, chain, errors) =>
                    ValidateBridgeCertificateHost((sender as System.Net.Security.SslStream)?.TargetHostName, cert as System.Security.Cryptography.X509Certificates.X509Certificate2 ?? (cert is null ? null : new System.Security.Cryptography.X509Certificates.X509Certificate2(cert)))
            }
        })
        {
            Timeout = TimeSpan.FromMilliseconds(HttpTimeoutMs),
            DefaultRequestVersion = System.Net.HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };

        private static readonly ConcurrentDictionary<string, string> _certFingerprintCache = new();

        private static readonly object _certLock = new();

        /// <summary>
        /// Trust-on-first-use validation: accepts the bridge certificate if its SHA-256 fingerprint matches the stored one.
        /// If no fingerprint is stored for the bridge yet, the presented one is stored and accepted.
        /// </summary>
        public static bool ValidateBridgeCertificate(HttpRequestMessage request, System.Security.Cryptography.X509Certificates.X509Certificate2? cert, System.Security.Cryptography.X509Certificates.X509Chain? chain, System.Net.Security.SslPolicyErrors errors)
        {
            try
            {
                return ValidateBridgeCertificateHost(request.RequestUri?.Host, cert);
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return false;
            }
        }

        private static bool ValidateBridgeCertificateHost(string? host, System.Security.Cryptography.X509Certificates.X509Certificate2? cert)
        {
            try
            {
                if (cert is null || string.IsNullOrEmpty(host)) return false;

                string fingerprint = cert.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);

                if (_certFingerprintCache.TryGetValue(host, out var cached) && cached.Length > 0)
                    return string.Equals(cached, fingerprint, StringComparison.OrdinalIgnoreCase);

                lock (_certLock)
                {
                    var storage = new SimpleStorage("PhilipsHueBridges");
                    string stored = storage.Get($"CertSha256_{host}", string.Empty);
                    if (string.IsNullOrEmpty(stored))
                    {
                        storage.Put($"CertSha256_{host}", fingerprint);
                        _certFingerprintCache[host] = fingerprint;
                        return true;
                    }
                    _certFingerprintCache[host] = stored;
                    bool match = string.Equals(stored, fingerprint, StringComparison.OrdinalIgnoreCase);
                    if (!match)
                        Android.Util.Log.Debug("Launcher21.Hue", $"Certificate fingerprint mismatch for {host}: stored={stored}, presented={fingerprint}");
                    return match;
                }
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return false;
            }
        }

        /// <summary>
        /// Removes the pinned certificate fingerprint of a bridge (e.g. before re-pairing).
        /// </summary>
        public static void ClearPinnedCertificate(string bridgeIP)
        {
            try
            {
                lock (_certLock)
                {
                    _certFingerprintCache.TryRemove(bridgeIP, out _);
                    new SimpleStorage("PhilipsHueBridges").Put($"CertSha256_{bridgeIP}", string.Empty);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Maps the v2 owner device id (zigbee_connectivity.owner.rid) to the v2 light id.
        /// Needed to attribute connectivity events to a light.
        /// </summary>
        public static readonly ConcurrentDictionary<string, string> OwnerToLightId = new();

        #region API v2 helpers

        private static HttpRequestMessage CreateRequest(HttpMethod method, string bridgeIP, string apiKey, string path, object? payload)
        {
            var request = new HttpRequestMessage(method, $"https://{bridgeIP}/clip/v2/{path}");
            request.Headers.Add("hue-application-key", apiKey);
            if (payload is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");
            }
            return request;
        }

        /// <summary>
        /// Sends a request to the CLIP v2 API (path relative to /clip/v2/, e.g. "resource/light").
        /// </summary>
        public static async Task<HttpResponseMessage> SendAsync(string bridgeIP, string apiKey, HttpMethod method, string path, object? payload = null, CancellationToken ct = default)
        {
            // Local bridge preferred; Hue Remote API (cloud) as fallback while the bridge is not reachable locally
            if (DevicesDataHueCloud.IsCloudAddress(bridgeIP) || DevicesDataHueCloud.ShouldUseCloud(bridgeIP))
            {
                return await DevicesDataHueCloud.SendViaCloudAsync(bridgeIP, method, path, payload, ct).ConfigureAwait(false)
                    ?? throw new HttpRequestException("Hue bridge not reachable (local and cloud)");
            }

            try
            {
                var response = await SendLocalAsync(bridgeIP, apiKey, method, path, payload, ct).ConfigureAwait(false);
                DevicesDataHueCloud.MarkLocalOk(bridgeIP);
                DevicesDataHueCloud.RememberLocalBridgeId(bridgeIP, apiKey);
                return response;
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                if (!DevicesDataHueCloud.HasCloudForBridge(bridgeIP)) throw;
                DevicesDataHueCloud.MarkLocalFailed(bridgeIP);
                return await DevicesDataHueCloud.SendViaCloudAsync(bridgeIP, method, path, payload, ct).ConfigureAwait(false)
                    ?? throw new HttpRequestException("Hue bridge not reachable (local and cloud)", ex);
            }
        }

        private static async Task<HttpResponseMessage> SendLocalAsync(string bridgeIP, string apiKey, HttpMethod method, string path, object? payload, CancellationToken ct)
        {
            using var request = CreateRequest(method, bridgeIP, apiKey, path, payload);
            return await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        }

        /// <summary>GETs a v2 resource from the local bridge only (no cloud fallback).</summary>
        internal static async Task<JsonElement?> GetLocalData(string bridgeIP, string apiKey, string path, CancellationToken ct = default)
        {
            using var response = await SendLocalAsync(bridgeIP, apiKey, HttpMethod.Get, path, null, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
            return data.Clone();
        }

        /// <summary>
        /// GETs a v2 resource and returns the "data" array (cloned, so it stays valid), or null on failure.
        /// </summary>
        public static async Task<JsonElement?> GetData(string bridgeIP, string apiKey, string path, CancellationToken ct = default)
        {
            using var response = await SendAsync(bridgeIP, apiKey, HttpMethod.Get, path, null, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Android.Util.Log.Debug("Launcher21.Hue", $"GET {bridgeIP}/clip/v2/{path} failed: HTTP {(int)response.StatusCode} {response.StatusCode}");
                return null;
            }

            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
            return data.Clone();
        }

        /// <summary>
        /// Converts the app brightness scale (1-254) to the v2 percent scale (1-100).
        /// </summary>
        public static double BrightnessToPercent(int bri254)
            => Math.Clamp(Math.Round((Math.Clamp(bri254, 1, 254) - 1) / 253.0 * 100.0, 1), 1.0, 100.0);

        /// <summary>
        /// Converts the v2 percent scale (0-100) to the app brightness scale (1-254).
        /// </summary>
        public static byte PercentToBrightness(double percent)
            => (byte)Math.Clamp((int)Math.Round(percent / 100.0 * 253 + 1), 1, 254);

        /// <summary>
        /// Builds a v2 light state payload. Only non-null parts are included.
        /// durationMs maps to dynamics.duration (transition time).
        /// </summary>
        public static Dictionary<string, object> BuildLightState(bool? on = null, int? brightness254 = null, (double x, double y)? xy = null, int? mirek = null, int? durationMs = null)
        {
            var state = new Dictionary<string, object>();
            if (on.HasValue) state["on"] = new { on = on.Value };
            if (brightness254.HasValue) state["dimming"] = new { brightness = BrightnessToPercent(brightness254.Value) };
            if (xy.HasValue) state["color"] = new { xy = new { x = xy.Value.x, y = xy.Value.y } };
            if (mirek.HasValue) state["color_temperature"] = new { mirek = Math.Clamp(mirek.Value, 153, 500) };
            if (durationMs.HasValue) state["dynamics"] = new { duration = Math.Max(0, durationMs.Value) };
            return state;
        }

        /// <summary>
        /// Sends a state change to a single light (PUT /resource/light/{id}). Returns true on success.
        /// Exceptions (network, cancellation) are propagated to the caller.
        /// </summary>
        public static async Task<bool> PutLightState(DeviceItem device, Dictionary<string, object> state, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey) || string.IsNullOrEmpty(device.HueLightId))
                return false;

            // The bridge drops/rejects (429/503) bursts of parallel commands. Send commands one at a time
            // with a small spacing and retry rejected ones so that every light of a group receives its command.
            const int maxAttempts = 3;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                await _putGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    long wait = PutMinSpacingMs - (Environment.TickCount64 - _lastPutTick);
                    if (wait > 0) await Task.Delay((int)wait, ct).ConfigureAwait(false);

                    try
                    {
                        using var response = await SendAsync(device.NetworkAddress, device.HueApiKey, HttpMethod.Put,
                            $"resource/light/{device.HueLightId}", state, ct).ConfigureAwait(false);
                        _lastPutTick = Environment.TickCount64;
                        if (response.IsSuccessStatusCode) return true;

                        int code = (int)response.StatusCode;
                        if (code != 429 && code < 500) return false;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        _lastPutTick = Environment.TickCount64;
                        if (attempt == maxAttempts) throw;
                    }
                }
                finally { _putGate.Release(); }

                await Task.Delay(150 * attempt, ct).ConfigureAwait(false);
            }
            return false;
        }

        private const int PutMinSpacingMs = 60;
        private static readonly SemaphoreSlim _putGate = new(1, 1);
        private static long _lastPutTick;

        /// <summary>
        /// Converts Hue-style hue (0-65535) and saturation (0-254) at full value to XY.
        /// </summary>
        public static (double x, double y) HueSatToXY(int hue, int saturation)
        {
            double h = Math.Clamp(hue, 0, 65535) / 65535.0 * 360.0;
            double s = Math.Clamp(saturation, 0, 254) / 254.0;
            double c = s;
            double hp = h / 60.0;
            double x = c * (1 - Math.Abs(hp % 2 - 1));
            double m = 1 - c;
            (double r, double g, double b) = (int)Math.Floor(hp) switch
            {
                0 => (c, x, 0.0),
                1 => (x, c, 0.0),
                2 => (0.0, c, x),
                3 => (0.0, x, c),
                4 => (x, 0.0, c),
                _ => (c, 0.0, x)
            };
            var color = Android.Graphics.Color.Rgb(
                (int)Math.Round((r + m) * 255),
                (int)Math.Round((g + m) * 255),
                (int)Math.Round((b + m) * 255));
            return RGBtoXY(color);
        }

        #endregion

        /// <summary>
        /// Discovers Philips Hue Bridges via mDNS (same method as WLED)
        /// Hue Bridges advertise themselves as "_hue._tcp.local"
        /// </summary>
        public static async Task<List<DiscoveredDevice>> DiscoverBridges()
        {
            List<DiscoveredDevice> discoveredBridges = [];

            try
            {
                var mdnsDevices = await DiscoverViaMDNS();

                foreach (var device in mdnsDevices)
                {
                    discoveredBridges.Add(device);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return discoveredBridges;
        }

        /// <summary>
        /// Discovers Hue Bridges via mDNS
        /// </summary>
        private static async Task<List<DiscoveredDevice>> DiscoverViaMDNS()
        {
            List<DiscoveredDevice> bridges = [];

            try
            {
                var serviceBrowser = new ServiceBrowser();

                serviceBrowser.ServiceAdded += (sender, args) =>
                {
                    try
                    {
                        var announcement = args.Announcement;
                        if (announcement is null) return;

                        string? ip = announcement.Addresses?.FirstOrDefault()?.ToString();
                        if (string.IsNullOrEmpty(ip)) return;

                        string name = announcement.Hostname ?? "Hue Bridge";

                        string mac = "unknown";
                        if (announcement.Txt != null)
                        {
                            foreach (var txt in announcement.Txt)
                            {
                                if (txt.StartsWith("bridgeid=", StringComparison.OrdinalIgnoreCase))
                                {
                                    mac = txt.Substring(9);
                                    break;
                                }
                            }
                        }

                        bridges.Add(new DiscoveredDevice(
                            networkName: name,
                            networkAddress: ip,
                            macAddress: mac,
                            sourceType: DeviceSourceType.PhilipsHue,
                            deviceName: name,
                            deviceType: "Hue Bridge"
                        ));
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                };

                serviceBrowser.StartBrowse("_hue._tcp");

                await Task.Delay(DiscoveryTimeoutMs);

                serviceBrowser.StopBrowse();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return bridges;
        }

        /// <summary>
        /// Authenticates with a Hue Bridge by creating a new application key.
        /// User must press the physical button on the bridge within 30 seconds!
        /// Returns the application key on success, null on failure.
        /// (The key is still requested via POST /api; it is used as "hue-application-key" in API v2.)
        /// </summary>
        public static async Task<string?> AuthenticateBridge(string bridgeIP)
        {
            try
            {
                // Explicit (re-)pairing: pin the certificate presented by the bridge now
                ClearPinnedCertificate(bridgeIP);

                var payload = new
                {
                    devicetype = $"{AppName}#{DeviceName}",
                    generateclientkey = true
                };

                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

                using var response = await _httpClient.PostAsync($"https://{bridgeIP}/api", content);

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                string responseBody = await response.Content.ReadAsStringAsync();

                // Response: [{"success":{"username":"..."}}] or [{"error":{"type":101,"description":"link button not pressed"}}]
                var jsonArray = JsonSerializer.Deserialize<JsonElement[]>(responseBody);

                if (jsonArray is null || jsonArray.Length == 0) return null;

                var firstElement = jsonArray[0];

                if (firstElement.TryGetProperty("success", out var successObj) &&
                    successObj.TryGetProperty("username", out var username))
                {
                    return username.GetString() ?? string.Empty;
                }

                return null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Discovers all lights connected to a Hue Bridge (GET /resource/light).
        /// Requires a valid application key obtained via AuthenticateBridge().
        /// HueLightId contains the v2 light UUID.
        /// </summary>
        public static async Task<List<DiscoveredDevice>> DiscoverLights(string bridgeIP, string apiKey)
        {
            List<DiscoveredDevice> lights = [];

            try
            {
                var data = await GetData(bridgeIP, apiKey, "resource/light");
                if (data is null) return lights;

                foreach (var lightData in data.Value.EnumerateArray())
                {
                    try
                    {
                        string? lightId = lightData.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        if (string.IsNullOrEmpty(lightId)) continue;

                        string name = lightData.TryGetProperty("metadata", out var meta) && meta.TryGetProperty("name", out var nameEl)
                            ? nameEl.GetString() ?? $"Light {lightId}"
                            : $"Light {lightId}";

                        // Synthesize the capability description used by DetermineHueLightType
                        string type = lightData.TryGetProperty("color", out _) ? "Extended color light"
                            : lightData.TryGetProperty("color_temperature", out _) ? "Color temperature light"
                            : lightData.TryGetProperty("dimming", out _) ? "Dimmable light"
                            : "On/Off light";

                        string? ownerId = null;
                        if (lightData.TryGetProperty("owner", out var owner) && owner.TryGetProperty("rid", out var ridEl) && ridEl.GetString() is { Length: > 0 } rid)
                        {
                            OwnerToLightId[rid] = lightId;
                            ownerId = rid;
                        }

                        lights.Add(new DiscoveredDevice(
                            networkName: name,
                            networkAddress: bridgeIP,
                            // v2 device UUID: shared with sensors of the same device and with Home Assistant's Hue identifier
                            macAddress: ownerId ?? lightId,
                            sourceType: DeviceSourceType.PhilipsHue,
                            deviceName: name,
                            deviceType: type
                        )
                        {
                            SourceId = lightId
                        });
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return lights;
        }

        private static readonly HashSet<string> SensorServiceTypes = ["motion", "contact", "temperature", "light_level", "device_power", "zigbee_connectivity"];

        /// <summary>
        /// Discovers motion and contact sensors (GET /resource/device). SourceId = v2 device UUID,
        /// deviceType = "motion" or "contact".
        /// </summary>
        public static async Task<List<DiscoveredDevice>> DiscoverSensors(string bridgeIP, string apiKey)
        {
            List<DiscoveredDevice> sensors = [];
            try
            {
                var data = await GetData(bridgeIP, apiKey, "resource/device");
                if (data is null) return sensors;

                foreach (var dev in data.Value.EnumerateArray())
                {
                    try
                    {
                        string? id = dev.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        if (string.IsNullOrEmpty(id) || !dev.TryGetProperty("services", out var services) || services.ValueKind != JsonValueKind.Array)
                            continue;
                        var rtypes = services.EnumerateArray()
                            .Select(s => s.TryGetProperty("rtype", out var rt) ? rt.GetString() : null)
                            .ToHashSet();
                        string? kind = rtypes.Contains("motion") ? "motion" : rtypes.Contains("contact") ? "contact" : null;
                        if (kind is null) continue;

                        string name = dev.TryGetProperty("metadata", out var meta) && meta.TryGetProperty("name", out var nameEl)
                            ? nameEl.GetString() ?? $"Sensor {id}"
                            : $"Sensor {id}";

                        sensors.Add(new DiscoveredDevice(
                            networkName: name,
                            networkAddress: bridgeIP,
                            macAddress: id,
                            sourceType: DeviceSourceType.PhilipsHue,
                            deviceName: name,
                            deviceType: kind
                        )
                        {
                            SourceId = id
                        });
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return sensors;
        }

        /// <summary>
        /// Reads all sensor-related service resources (motion, contact, temperature, light_level, device_power,
        /// zigbee_connectivity) of a Hue device. Returns null if the bridge is not reachable.
        /// </summary>
        public static async Task<List<JsonElement>?> GetSensorResources(string bridgeIP, string apiKey, string deviceId, CancellationToken ct = default)
        {
            try
            {
                var data = await GetData(bridgeIP, apiKey, $"resource/device/{deviceId}", ct).ConfigureAwait(false);
                if (data is null || data.Value.GetArrayLength() == 0) return null;
                var result = new List<JsonElement>();
                if (!data.Value[0].TryGetProperty("services", out var services) || services.ValueKind != JsonValueKind.Array)
                    return result;
                foreach (var svc in services.EnumerateArray())
                {
                    string? rid = svc.TryGetProperty("rid", out var r) ? r.GetString() : null;
                    string? rtype = svc.TryGetProperty("rtype", out var t) ? t.GetString() : null;
                    if (string.IsNullOrEmpty(rid) || rtype is null || !SensorServiceTypes.Contains(rtype)) continue;
                    var res = await GetData(bridgeIP, apiKey, $"resource/{rtype}/{rid}", ct).ConfigureAwait(false);
                    if (res is not null && res.Value.GetArrayLength() > 0) result.Add(res.Value[0]);
                }
                return result;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return null;
            }
        }

        /// <summary>
        /// Gets the current status of a Philips Hue light including color information
        /// </summary>
        public static async Task<DeviceStatus?> GetStatus(DeviceItem device)
        {
            if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey) || string.IsNullOrEmpty(device.HueLightId))
            {
                Android.Util.Log.Debug("Launcher21.Hue", $"GetStatus {device.Label}: missing data (address={!string.IsNullOrEmpty(device.NetworkAddress)}, apiKey={!string.IsNullOrEmpty(device.HueApiKey)}, lightId={!string.IsNullOrEmpty(device.HueLightId)})");
                return null;
            }

            try
            {
                var data = await GetData(device.NetworkAddress, device.HueApiKey, $"resource/light/{device.HueLightId}");
                if (data is null || data.Value.GetArrayLength() == 0) return null;

                var light = data.Value[0];

                bool isOn = light.TryGetProperty("on", out var onObj) && onObj.TryGetProperty("on", out var onEl) && onEl.ValueKind == JsonValueKind.True;
                byte brightness = 0;
                Android.Graphics.Color color = Android.Graphics.Color.White;
                int? colorTemperature = null;

                if (light.TryGetProperty("dimming", out var dim) && dim.TryGetProperty("brightness", out var briEl) && briEl.ValueKind == JsonValueKind.Number)
                {
                    brightness = PercentToBrightness(briEl.GetDouble());
                }

                bool hasColorXY = false;
                if (light.TryGetProperty("color", out var colorObj) &&
                    colorObj.TryGetProperty("xy", out var xyEl) &&
                    xyEl.TryGetProperty("x", out var xEl) && xyEl.TryGetProperty("y", out var yEl))
                {
                    double x = xEl.GetDouble();
                    double y = yEl.GetDouble();
                    if (y > 0)
                    {
                        hasColorXY = true;
                        color = XYtoRGB(x, y, brightness);
                    }
                }

                if (light.TryGetProperty("color_temperature", out var ctObj) &&
                    ctObj.TryGetProperty("mirek", out var mirekEl) && mirekEl.ValueKind == JsonValueKind.Number)
                {
                    int ct = mirekEl.GetInt32();
                    if (ct > 0) colorTemperature = ct;
                }

                string name = light.TryGetProperty("metadata", out var meta) && meta.TryGetProperty("name", out var nameEl)
                    ? nameEl.GetString() ?? device.Label
                    : device.Label;

                // Reachability is reported by the zigbee_connectivity service of the owning device
                bool isReachable = true;
                if (light.TryGetProperty("owner", out var owner) && owner.TryGetProperty("rid", out var ridEl) && ridEl.GetString() is { Length: > 0 } ownerId)
                {
                    OwnerToLightId[ownerId] = device.HueLightId;

                    var connectivity = await GetData(device.NetworkAddress, device.HueApiKey, "resource/zigbee_connectivity");
                    if (connectivity is not null)
                    {
                        foreach (var entry in connectivity.Value.EnumerateArray())
                        {
                            if (entry.TryGetProperty("owner", out var eOwner) &&
                                eOwner.TryGetProperty("rid", out var eRid) && eRid.GetString() == ownerId)
                            {
                                if (entry.TryGetProperty("status", out var stEl))
                                {
                                    string? zigbeeStatus = stEl.GetString();
                                    isReachable = zigbeeStatus == "connected";
                                    Android.Util.Log.Debug("Launcher21.Hue", $"{device.Label}: zigbee_connectivity status={zigbeeStatus}");
                                }
                                break;
                            }
                        }
                    }
                    else
                    {
                        Android.Util.Log.Debug("Launcher21.Hue", $"{device.Label}: zigbee_connectivity request failed");
                    }
                }

                return new DeviceStatus
                {
                    IsOn = isOn,
                    Brightness = brightness,
                    Name = name,
                    Color = color,
                    IsReachable = isReachable,
                    ColorTemperature = colorTemperature,
                    HasColorXY = hasColorXY,
                    HasColorTemperatureCapability = light.TryGetProperty("color_temperature", out _)
                };
            }
            catch (Exception ex)
            {
                Android.Util.Log.Debug("Launcher21.Hue", $"GetStatus {device.Label} ({device.NetworkAddress}) failed: {ex.GetType().Name}: {ex.GetBaseException().Message}");
                return null;
            }
        }

        /// <summary>
        /// Sets the power state (on/off) of a Hue light
        /// </summary>
        public static async Task<bool> SetPower(DeviceItem device, bool on)
        {
            try
            {
                return await PutLightState(device, BuildLightState(on: on));
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Sets the brightness of a Hue light (1-254)
        /// </summary>
        public static async Task<bool> SetBrightness(DeviceItem device, byte brightness)
        {
            try
            {
                return await PutLightState(device, BuildLightState(on: true, brightness254: brightness));
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Sets the color of a Hue light (RGB)
        /// Hue uses XY color space, so we convert RGB to XY
        /// </summary>
        public static async Task<bool> SetColor(DeviceItem device, ColorRGBW color)
        {
            try
            {
                var xy = RGBtoXY(color.RGB);
                int brightness = Math.Clamp(color.RGB.R + color.RGB.G + color.RGB.B / 3, 1, 254);

                return await PutLightState(device, BuildLightState(on: true, brightness254: brightness, xy: xy));
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Converts XY color space (CIE 1931) back to RGB
        /// </summary>
        private static Android.Graphics.Color XYtoRGB(double x, double y, byte brightness)
        {
            double Y = brightness / 254.0;
            double X = (Y / y) * x;
            double Z = (Y / y) * (1.0 - x - y);

            double r =  X * 1.656492 - Y * 0.354851 - Z * 0.255038;
            double g = -X * 0.707196 + Y * 1.655397 + Z * 0.036152;
            double b =  X * 0.051713 - Y * 0.121364 + Z * 1.011530;

            r = (r <= 0.0031308) ? (12.92 * r) : (1.055 * Math.Pow(r, 1.0 / 2.4) - 0.055);
            g = (g <= 0.0031308) ? (12.92 * g) : (1.055 * Math.Pow(g, 1.0 / 2.4) - 0.055);
            b = (b <= 0.0031308) ? (12.92 * b) : (1.055 * Math.Pow(b, 1.0 / 2.4) - 0.055);

            int ri = (int)Math.Clamp(r * 255, 0, 255);
            int gi = (int)Math.Clamp(g * 255, 0, 255);
            int bi = (int)Math.Clamp(b * 255, 0, 255);

            return Android.Graphics.Color.Rgb(ri, gi, bi);
        }

        /// <summary>
        /// Converts RGB color to XY color space (CIE 1931)
        /// Philips Hue uses XY coordinates for color representation
        /// </summary>
        public static (double x, double y) RGBtoXY(Android.Graphics.Color rgb)
        {
            double r = rgb.R / 255.0;
            double g = rgb.G / 255.0;
            double b = rgb.B / 255.0;

            r = (r > 0.04045) ? Math.Pow((r + 0.055) / 1.055, 2.4) : (r / 12.92);
            g = (g > 0.04045) ? Math.Pow((g + 0.055) / 1.055, 2.4) : (g / 12.92);
            b = (b > 0.04045) ? Math.Pow((b + 0.055) / 1.055, 2.4) : (b / 12.92);

            double X = r * 0.649926 + g * 0.103455 + b * 0.197109;
            double Y = r * 0.234327 + g * 0.743075 + b * 0.022598;
            double Z = r * 0.000000 + g * 0.053077 + b * 1.035763;

            double sum = X + Y + Z;
            if (sum == 0)
            {
                return (0.3127, 0.3290); // Default white point
            }

            double x = X / sum;
            double y = Y / sum;

            x = Math.Clamp(x, 0, 1);
            y = Math.Clamp(y, 0, 1);

            return (x, y);
        }

        /// <summary>
        /// Fetches rooms and zones from the bridge and returns a mapping of lightId (v2 UUID) -> (DeviceGroup, customGroupName?).
        /// Uses the standardized Hue room archetype for matching; falls back to the room name if unrecognized.
        /// </summary>
        public static async Task<Dictionary<string, (DeviceGroup Group, string? CustomGroupName)>> GetRoomGroupMap(
            string bridgeIP, string apiKey)
        {
            var map = new Dictionary<string, (DeviceGroup, string?)>(StringComparer.OrdinalIgnoreCase);

            try
            {
                // Rooms reference devices; map device (owner) id -> light id
                var ownerToLight = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var lightData = await GetData(bridgeIP, apiKey, "resource/light");
                if (lightData is null) return map;

                foreach (var light in lightData.Value.EnumerateArray())
                {
                    if (light.TryGetProperty("id", out var idEl) && idEl.GetString() is { Length: > 0 } lightId &&
                        light.TryGetProperty("owner", out var owner) && owner.TryGetProperty("rid", out var ridEl) &&
                        ridEl.GetString() is { Length: > 0 } rid)
                    {
                        ownerToLight[rid] = lightId;
                    }
                }

                // Rooms first (take priority), then zones
                foreach (var resource in new[] { "resource/room", "resource/zone" })
                {
                    var groups = await GetData(bridgeIP, apiKey, resource);
                    if (groups is null) continue;

                    foreach (var groupEl in groups.Value.EnumerateArray())
                    {
                        string groupName = "";
                        string archetype = "";
                        if (groupEl.TryGetProperty("metadata", out var meta))
                        {
                            groupName = meta.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
                            archetype = meta.TryGetProperty("archetype", out var archEl) ? archEl.GetString() ?? "" : "";
                        }
                        var (deviceGroup, customGroupName) = DeviceGroupMapper.Resolve(groupName, archetype);

                        if (!groupEl.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array) continue;

                        foreach (var child in children.EnumerateArray())
                        {
                            string? rid = child.TryGetProperty("rid", out var cRid) ? cRid.GetString() : null;
                            string? rtype = child.TryGetProperty("rtype", out var cType) ? cType.GetString() : null;
                            if (string.IsNullOrEmpty(rid)) continue;

                            string? lightId = rtype == "light" ? rid
                                : ownerToLight.TryGetValue(rid, out var mapped) ? mapped
                                : null;

                            if (!string.IsNullOrEmpty(lightId) && !map.ContainsKey(lightId))
                                map[lightId] = (deviceGroup, customGroupName);

                            // Sensors (motion/contact) are referenced by their device id
                            if (rtype == "device" && !map.ContainsKey(rid))
                                map[rid] = (deviceGroup, customGroupName);
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return map;
        }

        /// <summary>
        /// Gets available presets (scenes) from a Hue Bridge
        /// </summary>
        public static async Task<List<DevicePreset>> GetPresets(DeviceItem device)
        {
            List<DevicePreset> presets = [];

            if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey))
            {
                return presets;
            }

            try
            {
                var data = await GetData(device.NetworkAddress, device.HueApiKey, "resource/scene");
                if (data is null) return presets;

                int id = 1;
                foreach (var sceneData in data.Value.EnumerateArray())
                {
                    try
                    {
                        string sceneId = sceneData.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                        string name = sceneData.TryGetProperty("metadata", out var meta) && meta.TryGetProperty("name", out var nameEl)
                            ? nameEl.GetString() ?? $"Scene {sceneId}"
                            : $"Scene {sceneId}";

                        bool isDynamic = IsDynamicScene(sceneData);
                        presets.Add(new DevicePreset(
                            id: id++,
                            name: name,
                            quickLoad: false
                        ) { SceneId = sceneId, IsDynamic = isDynamic, MemberIds = GetSceneLightIds(sceneData) });
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return presets;
        }

        /// <summary>
        /// Activates a Hue scene (preset) via PUT /resource/scene/{id} with recall action
        /// </summary>
        public static async Task<bool> ActivateScene(DeviceItem device, string sceneId, CancellationToken ct = default, bool dynamic = false)
        {
            if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey))
            {
                return false;
            }

            try
            {
                // Speed is a scene property: set it separately (like Home Assistant), so a rejected speed cannot block the recall
                if (dynamic)
                    await SendSceneUpdate(device, sceneId, new { speed = Math.Round(LightEffectEngine.SpeedFraction, 2) }, ct).ConfigureAwait(false);

                object payload = new { recall = new { action = dynamic ? "dynamic_palette" : "active" } };
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (attempt > 0) await Task.Delay(1000, ct).ConfigureAwait(false);
                    var (ok, retry) = await SendSceneUpdate(device, sceneId, payload, ct).ConfigureAwait(false);
                    if (ok) return true;
                    if (!retry) break;
                }
                if (dynamic) _lastDynamicRecall.TryRemove(sceneId, out _);
                return false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Android.Util.Log.Debug("Launcher21.Hue", $"Scene {sceneId} recall failed: {ex.GetType().Name} {ex.Message}");
                if (dynamic) _lastDynamicRecall.TryRemove(sceneId, out _);
                return false;
            }
        }

        /// <summary>PUTs a scene update. Returns success and whether a retry makes sense (429/5xx).</summary>
        private static async Task<(bool Ok, bool Retry)> SendSceneUpdate(DeviceItem device, string sceneId, object payload, CancellationToken ct)
        {
            using var response = await SendAsync(device.NetworkAddress, device.HueApiKey, HttpMethod.Put,
                $"resource/scene/{sceneId}", payload, ct).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            bool hasErrors = body.Contains("\"description\"", StringComparison.Ordinal);
            if (response.IsSuccessStatusCode && !hasErrors) return (true, false);

            int status = (int)response.StatusCode;
            Android.Util.Log.Debug("Launcher21.Hue", $"PUT scene {sceneId} {JsonSerializer.Serialize(payload)}: HTTP {status} {body}");
            return (false, status == 429 || status >= 500);
        }

        public static async Task<bool> StopDynamicScene(DeviceItem device, string sceneId, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey))
                return false;

            try
            {
                var (ok, _) = await SendSceneUpdate(device, sceneId, new { recall = new { action = "static" } }, ct).ConfigureAwait(false);
                return ok;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // Only auto_dynamic scenes count as effects; every v2 scene has a palette object, so it is no indicator.
        public static bool IsDynamicScene(JsonElement scene) =>
            scene.TryGetProperty("auto_dynamic", out var dynamic) && dynamic.ValueKind == JsonValueKind.True;

        private static readonly ConcurrentDictionary<string, long> _lastDynamicRecall = new();

        /// <summary>
        /// A dynamic scene recall affects all lights of the scene. When several of its lights are selected,
        /// recall it only once instead of restarting the effect for every light.
        /// </summary>
        public static bool ShouldRecallDynamicScene(string sceneId)
        {
            long now = Environment.TickCount64;
            bool recall = true;
            _lastDynamicRecall.AddOrUpdate(sceneId, now, (_, last) =>
            {
                if (now - last < 2000) { recall = false; return last; }
                return now;
            });
            return recall;
        }

        /// <summary>
        /// Collects the light resource IDs targeted by a scene's actions.
        /// </summary>
        public static HashSet<string> GetSceneLightIds(JsonElement scene)
        {
            var ids = new HashSet<string>();
            if (scene.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in actions.EnumerateArray())
                {
                    if (entry.TryGetProperty("target", out var target) && target.TryGetProperty("rid", out var rid) && rid.GetString() is { } id)
                        ids.Add(id);
                }
            }
            return ids;
        }

        /// <summary>
        /// Applies a Hue scene to a single light only: reads
        /// sends it via PUT /resource/light/{id}, so other lights of the scene stay untouched.
        /// </summary>
        public static async Task<bool> ActivateSceneForLight(DeviceItem device, string sceneId, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey) || string.IsNullOrEmpty(device.HueLightId))
                return false;

            var data = await GetData(device.NetworkAddress, device.HueApiKey, $"resource/scene/{sceneId}", ct).ConfigureAwait(false);
            if (data is null || data.Value.ValueKind != JsonValueKind.Array) return false;

            foreach (var scene in data.Value.EnumerateArray())
            {
                if (!scene.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array) continue;
                foreach (var entry in actions.EnumerateArray())
                {
                    if (!entry.TryGetProperty("target", out var target)
                        || !target.TryGetProperty("rid", out var rid)
                        || rid.GetString() != device.HueLightId
                        || !entry.TryGetProperty("action", out var action)
                        || action.ValueKind != JsonValueKind.Object)
                        continue;

                    var state = new Dictionary<string, object>();
                    foreach (var prop in action.EnumerateObject())
                        state[prop.Name] = prop.Value.Clone();
                    state["on"] = new { on = true };
                    return await PutLightState(device, state, ct).ConfigureAwait(false);
                }
            }
            return false;
        }

        /// <summary>
        /// Gets the stored API key for a specific Hue Bridge
        /// </summary>
        public static string? GetStoredApiKey(string bridgeIP) => DeviceConnectionStore.GetSecret(bridgeIP);

        /// <summary>
        /// Stores the API key for a specific Hue Bridge
        /// </summary>
        public static void StoreApiKey(string bridgeIP, string apiKey) => DeviceConnectionStore.SetSecret(bridgeIP, apiKey);
    }
}
