using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Tmds.MDns;

namespace Launcher21.Models.Devices
{
    public sealed record HomeAssistantInstance(string Name, string BaseUrl);

    /// <summary>Energy dashboard data of today (see <see cref="HomeAssistantClient.GetEnergySnapshotAsync"/>).</summary>
    /// <param name="Hourly">Statistic id → hour start (Unix ms) → change in kWh.</param>
    /// <param name="FossilEnergy">Fossil part of the grid import in kWh (null without CO2 data).</param>
    public sealed record HaEnergySnapshot(EnergySourceConfig Config, IReadOnlyDictionary<string, IReadOnlyDictionary<long, double>> Hourly,
        double? FossilEnergy, string? Co2EntityId);

    /// <summary>Consumption statistics of the last 30 days and today (see <see cref="HomeAssistantClient.GetConsumptionSnapshotAsync"/>).</summary>
    /// <param name="Units">Display unit per gas/water/heat statistic.</param>
    /// <param name="Stats">Statistic id → period start (Unix ms) → change: daily rows for past days, hourly rows for today.</param>
    /// <param name="AutoCosts">Energy meter → cost statistic HA generates from a configured price.</param>
    public sealed record HaConsumptionSnapshot(EnergySourceConfig Config, IReadOnlyDictionary<string, string> Units,
        IReadOnlyDictionary<string, IReadOnlyDictionary<long, double>> Stats, IReadOnlyDictionary<string, string> AutoCosts, string? Currency);

    /// <summary>
    /// Home Assistant client: discovery (mDNS), authentication (long-lived token / browser login),
    /// REST API and WebSocket helpers.
    /// </summary>
    public static class HomeAssistantClient
    {
        private const int DefaultPort = 8123;
        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

        /// <summary>
        /// Normalizes user input to "scheme://host[:port][/path]". Local hosts without port get http/8123,
        /// public hosts (reverse proxy) default to https and the standard port; a sub path is preserved.
        /// </summary>
        public static string? NormalizeBaseUrl(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            string url = input.Trim().TrimEnd('/');
            bool hasScheme = url.Contains("://", StringComparison.Ordinal);
            if (!hasScheme) url = "http://" + url;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                return null;

            string hostPart = url[(url.IndexOf("://", StringComparison.Ordinal) + 3)..];
            int slash = hostPart.IndexOf('/');
            if (slash >= 0) hostPart = hostPart[..slash];
            bool hasPort = hostPart.LastIndexOf(':') > hostPart.LastIndexOf(']');
            bool local = IsLocalHost(uri.Host);

            string scheme = uri.Scheme;
            if (!hasScheme && !local) scheme = "https";
            int port = hasPort ? uri.Port : (scheme == "https" ? 443 : (local ? DefaultPort : 80));

            string path = uri.AbsolutePath.TrimEnd('/');
            var builder = new UriBuilder(scheme, uri.Host, port);
            return builder.Uri.GetLeftPart(UriPartial.Authority) + path;
        }

        /// <summary>True for hosts in the local network (mDNS, single-label names, private IPv4).</summary>
        public static bool IsLocalHost(string host)
        {
            if (host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || !host.Contains('.')) return true;
            if (!IPAddress.TryParse(host, out var ip)) return false;
            var b = ip.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168));
        }

        public static string BuildConnectionId(string baseUrl)
        {
            var uri = new Uri(baseUrl);
            string path = uri.AbsolutePath.Trim('/').Replace('/', '_');
            string id = path.Length > 0 ? $"{uri.Host}_{uri.Port}_{path}" : $"{uri.Host}_{uri.Port}";
            return id.ToLowerInvariant().Replace(':', '_').Replace(';', '_');
        }

        public static Uri BuildWebSocketUri(string baseUrl)
        {
            var uri = new Uri(baseUrl);
            string scheme = uri.Scheme == "https" ? "wss" : "ws";
            return new Uri($"{scheme}://{uri.Authority}{uri.AbsolutePath.TrimEnd('/')}/api/websocket");
        }

        private static HttpRequestMessage CreateRequest(HttpMethod method, string url, string token)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return request;
        }

        public static async Task<bool> ValidateAsync(string baseUrl, string token, CancellationToken ct)
        {
            try
            {
                using var request = CreateRequest(HttpMethod.Get, $"{baseUrl}/api/", token);
                using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return false;
            }
        }

        /// <summary>Returns the configured instance name (location_name) or null.</summary>
        public static async Task<string?> GetLocationNameAsync(string baseUrl, string token, CancellationToken ct)
        {
            try
            {
                using var request = CreateRequest(HttpMethod.Get, $"{baseUrl}/api/config", token);
                using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return null;
                string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.TryGetProperty("location_name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        /// <summary>Returns the temperature unit of the instance ("°C"/"°F") or null.</summary>
        public static async Task<string?> GetTemperatureUnitAsync(string baseUrl, string token, CancellationToken ct)
        {
            try
            {
                using var request = CreateRequest(HttpMethod.Get, $"{baseUrl}/api/config", token);
                using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return null;
                string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.TryGetProperty("unit_system", out var us) && us.TryGetProperty("temperature", out var t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString() : null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        public static async Task<List<JsonElement>> GetStatesAsync(string baseUrl, string token, CancellationToken ct)
        {
            using var request = CreateRequest(HttpMethod.Get, $"{baseUrl}/api/states", token);
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToList()
                : [];
        }

        public static async Task<JsonElement?> GetStateAsync(string baseUrl, string token, string entityId, CancellationToken ct)
        {
            using var request = CreateRequest(HttpMethod.Get, $"{baseUrl}/api/states/{entityId}", token);
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        public static async Task CallServiceAsync(string baseUrl, string token, string domain, string service, Dictionary<string, object> data)
        {
            using var request = CreateRequest(HttpMethod.Post, $"{baseUrl}/api/services/{domain}/{service}", token);
            request.Content = new StringContent(JsonSerializer.Serialize(data), Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
        }

        // -----------------------------------------------------------------------------------------
        // mDNS discovery
        // -----------------------------------------------------------------------------------------

        public static async Task<List<HomeAssistantInstance>> DiscoverAsync(TimeSpan duration, CancellationToken ct)
        {
            var result = new ConcurrentDictionary<string, HomeAssistantInstance>(StringComparer.OrdinalIgnoreCase);
            var browser = new ServiceBrowser();
            browser.ServiceAdded += (_, args) =>
            {
                try
                {
                    var announcement = args.Announcement;
                    if (announcement is null) return;

                    var txt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in announcement.Txt ?? [])
                    {
                        int eq = entry.IndexOf('=');
                        if (eq > 0) txt[entry[..eq]] = entry[(eq + 1)..];
                    }

                    string? url = null;
                    var ip = announcement.Addresses?.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                        ?? announcement.Addresses?.FirstOrDefault();
                    if (ip is not null && announcement.Port > 0)
                        url = NormalizeBaseUrl($"http://{(ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString())}:{announcement.Port}");
                    url ??= NormalizeBaseUrl(txt.GetValueOrDefault("internal_url")) ?? NormalizeBaseUrl(txt.GetValueOrDefault("base_url"));
                    if (string.IsNullOrEmpty(url)) return;

                    string name = txt.GetValueOrDefault("location_name") ?? announcement.Hostname ?? "Home Assistant";
                    string key = txt.GetValueOrDefault("uuid") ?? url;
                    result[key] = new HomeAssistantInstance(name, url);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            };

            browser.StartBrowse("_home-assistant._tcp");
            try { await Task.Delay(duration, ct).ConfigureAwait(false); }
            finally { browser.StopBrowse(); }
            return [.. result.Values];
        }

        // -----------------------------------------------------------------------------------------
        // Camera
        // -----------------------------------------------------------------------------------------

        /// <summary>Returns the current camera image via /api/camera_proxy or null.</summary>
        public static async Task<byte[]?> GetCameraSnapshotAsync(string baseUrl, string token, string entityId, CancellationToken ct)
        {
            try
            {
                using var request = CreateRequest(HttpMethod.Get, $"{baseUrl}/api/camera_proxy/{entityId}", token);
                using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return null;
                return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        /// <summary>Requests an HLS stream of a camera (WebSocket camera/stream) and returns the absolute URL or null.</summary>
        public static async Task<string?> GetCameraStreamUrlAsync(string baseUrl, string token, string entityId, CancellationToken ct)
        {
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(BuildWebSocketUri(baseUrl), ct).ConfigureAwait(false);
                if (!await AuthenticateWebSocketAsync(ws, token, ct).ConfigureAwait(false))
                    return null;
                await SendJsonAsync(ws, new { id = 1, type = "camera/stream", entity_id = entityId, format = "hls" }, ct).ConfigureAwait(false);
                while (ws.State == WebSocketState.Open)
                {
                    string? json = await ReceiveTextAsync(ws, ct).ConfigureAwait(false);
                    if (json is null) return null;
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("type", out var type) || type.GetString() != "result") continue;
                    if (!root.TryGetProperty("success", out var ok) || ok.ValueKind != JsonValueKind.True) return null;
                    string? path = root.TryGetProperty("result", out var r) && r.TryGetProperty("url", out var u) ? u.GetString() : null;
                    if (string.IsNullOrEmpty(path)) return null;
                    try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return path;
                    var uri = new Uri(baseUrl);
                    return $"{uri.GetLeftPart(UriPartial.Authority)}{path}";
                }
                return null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        // -----------------------------------------------------------------------------------------
        // WebSocket helpers
        // -----------------------------------------------------------------------------------------

        public static async Task<string?> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
        {
            var buffer = new byte[16_384];
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close) return null;
                ms.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);
            return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
        }

        public static Task SendJsonAsync(ClientWebSocket ws, object payload, CancellationToken ct)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
            return ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
        }

        private static string? GetMessageType(string? json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
        }

        /// <summary>Performs the WebSocket auth handshake. Returns true on auth_ok.</summary>
        public static async Task<bool> AuthenticateWebSocketAsync(ClientWebSocket ws, string token, CancellationToken ct)
        {
            if (GetMessageType(await ReceiveTextAsync(ws, ct).ConfigureAwait(false)) != "auth_required")
                return false;
            await SendJsonAsync(ws, new { type = "auth", access_token = token }, ct).ConfigureAwait(false);
            return GetMessageType(await ReceiveTextAsync(ws, ct).ConfigureAwait(false)) == "auth_ok";
        }

        /// <summary>
        /// Reads entity and device registry via WebSocket and returns entity_id → (device_id, device name).
        /// Entities without a device are not contained. Returns an empty map on failure.
        /// </summary>
        public static async Task<Dictionary<string, (string? DeviceId, string? DeviceName, string? AreaName, string? Manufacturer, bool Hidden, string? Mac, string? EntityCategory, bool IsMobile)>> GetEntityDeviceMapAsync(string baseUrl, string token, CancellationToken ct)
        {
            var map = new Dictionary<string, (string?, string?, string?, string?, bool, string?, string?, bool)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(BuildWebSocketUri(baseUrl), ct).ConfigureAwait(false);
                if (!await AuthenticateWebSocketAsync(ws, token, ct).ConfigureAwait(false))
                    return map;

                await SendJsonAsync(ws, new { id = 1, type = "config/device_registry/list" }, ct).ConfigureAwait(false);
                await SendJsonAsync(ws, new { id = 2, type = "config/entity_registry/list" }, ct).ConfigureAwait(false);
                await SendJsonAsync(ws, new { id = 3, type = "config/area_registry/list" }, ct).ConfigureAwait(false);

                var deviceNames = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                var deviceAreas = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                var deviceMakers = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                var deviceMacs = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                var mobileDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var areaNames = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                var entityDevices = new List<(string EntityId, string? DeviceId, string? AreaId, bool Hidden, string? Category)>();
                int pending = 3;
                while (pending > 0 && ws.State == WebSocketState.Open)
                {
                    string? json = await ReceiveTextAsync(ws, ct).ConfigureAwait(false);
                    if (json is null) break;
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("type", out var type) || type.GetString() != "result") continue;
                    int id = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt32() : 0;
                    pending--;
                    if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array) continue;

                    foreach (var entry in result.EnumerateArray())
                    {
                        if (id == 1)
                        {
                            string? devId = entry.TryGetProperty("id", out var d) ? d.GetString() : null;
                            if (string.IsNullOrEmpty(devId)) continue;
                            string? name = entry.TryGetProperty("name_by_user", out var nu) && nu.ValueKind == JsonValueKind.String ? nu.GetString() : null;
                            if (string.IsNullOrEmpty(name) && entry.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) name = n.GetString();
                            deviceNames[devId] = name;
                            deviceAreas[devId] = GetOptionalString(entry, "area_id");
                            deviceMakers[devId] = GetOptionalString(entry, "manufacturer");
                            if (entry.TryGetProperty("connections", out var cons) && cons.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var c in cons.EnumerateArray())
                                {
                                    if (c.ValueKind == JsonValueKind.Array && c.GetArrayLength() == 2
                                        && c[0].GetString() == "mac" && c[1].GetString() is { Length: > 0 } mac)
                                    {
                                        deviceMacs[devId] = mac;
                                        break;
                                    }
                                }
                            }
                            // Smartphones/tablets of the HA companion app
                            if (entry.TryGetProperty("identifiers", out var mIdents) && mIdents.ValueKind == JsonValueKind.Array
                                && mIdents.EnumerateArray().Any(i => i.ValueKind == JsonValueKind.Array && i.GetArrayLength() == 2 && i[0].GetString() == "mobile_app"))
                                mobileDevices.Add(devId);
                            // Hue devices carry no MAC; their v2 device UUID matches the directly integrated Hue device
                            if (GetOptionalString(entry, "via_device_id") is not null
                                && entry.TryGetProperty("identifiers", out var idents) && idents.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var i in idents.EnumerateArray())
                                {
                                    if (i.ValueKind == JsonValueKind.Array && i.GetArrayLength() == 2
                                        && i[0].GetString() == "hue" && i[1].GetString() is { Length: > 0 } hueId)
                                    {
                                        deviceMacs[devId] = hueId;
                                        break;
                                    }
                                }
                            }
                        }
                        else if (id == 2)
                        {
                            string? entityId = entry.TryGetProperty("entity_id", out var e) ? e.GetString() : null;
                            string? devId = GetOptionalString(entry, "device_id");
                            string? areaId = GetOptionalString(entry, "area_id");
                            bool hidden = !string.IsNullOrEmpty(GetOptionalString(entry, "hidden_by"));
                            if (!string.IsNullOrEmpty(entityId) && (hidden || !string.IsNullOrEmpty(devId) || !string.IsNullOrEmpty(areaId)))
                                entityDevices.Add((entityId, devId, areaId, hidden, GetOptionalString(entry, "entity_category")));
                        }
                        else if (id == 3)
                        {
                            string? areaId = GetOptionalString(entry, "area_id");
                            if (!string.IsNullOrEmpty(areaId))
                                areaNames[areaId] = GetOptionalString(entry, "name");
                        }
                    }
                }

                foreach (var (entityId, devId, entityAreaId, hidden, category) in entityDevices)
                {
                    string? areaId = !string.IsNullOrEmpty(entityAreaId) ? entityAreaId
                        : devId is not null ? deviceAreas.GetValueOrDefault(devId) : null;
                    string? areaName = areaId is not null ? areaNames.GetValueOrDefault(areaId) : null;
                    map[entityId] = (devId, devId is not null ? deviceNames.GetValueOrDefault(devId) : null, areaName,
                        devId is not null ? deviceMakers.GetValueOrDefault(devId) : null, hidden,
                        devId is not null ? deviceMacs.GetValueOrDefault(devId) : null, category,
                        devId is not null && mobileDevices.Contains(devId));
                }

                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, string.Empty, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
            }
            return map;
        }

        private static string? GetOptionalString(JsonElement entry, string name)
            => entry.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        // -----------------------------------------------------------------------------------------
        // Energy dashboard
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// Energy dashboard data of today, queried like the HA energy dashboard: hourly long-term statistics (completed
        /// hours only) and the fossil grid energy of the CO2 Signal / Electricity Maps integration (null without it).
        /// Returns null if no energy dashboard is configured; throws on connection/auth failures.
        /// </summary>
        /// <param name="co2EntityId">Known fossil fuel percentage sensor; null with <paramref name="lookupCo2"/> searches the registry.</param>
        public static async Task<HaEnergySnapshot?> GetEnergySnapshotAsync(string baseUrl, string token, string? co2EntityId, bool lookupCo2, CancellationToken ct)
        {
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(BuildWebSocketUri(baseUrl), ct).ConfigureAwait(false);
            if (!await AuthenticateWebSocketAsync(ws, token, ct).ConfigureAwait(false))
                throw new UnauthorizedAccessException("Home Assistant WebSocket authentication failed");

            try
            {
                var first = new List<(int, object)> { (1, new { id = 1, type = "energy/get_prefs" }) };
                if (lookupCo2) first.Add((2, new { id = 2, type = "config/entity_registry/list" }));
                var results = await RequestAsync(ws, first, ct).ConfigureAwait(false);
                if (!results.TryGetValue(1, out var prefs)) return null;
                var config = EnergySourceConfig.Parse(prefs);
                if (config.IsEmpty) return null;
                if (lookupCo2)
                    co2EntityId = results.TryGetValue(2, out var registry) ? FindFossilShareEntity(registry) : null;

                // Day of the device time zone, like the HA frontend with the default time zone setting
                var now = DateTimeOffset.Now;
                var midnight = new DateTimeOffset(now.Date, now.Offset);
                var nextMidnight = new DateTimeOffset(now.Date.AddDays(1), TimeZoneInfo.Local.GetUtcOffset(now.Date.AddDays(1)));
                string start = midnight.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);
                string end = nextMidnight.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);
                // HA requires increasing message ids per connection
                var requests = new List<(int, object)>
                {
                    (3, new
                    {
                        id = 3,
                        type = "recorder/statistics_during_period",
                        start_time = start,
                        end_time = end,
                        statistic_ids = config.AllStatisticIds.ToList(),
                        period = "hour",
                        types = new[] { "change" },
                        units = new { energy = "kWh" }
                    })
                };
                bool fossil = co2EntityId is not null && config.GridFrom.Count > 0;
                if (fossil)
                    requests.Add((4, new
                    {
                        id = 4,
                        type = "energy/fossil_energy_consumption",
                        start_time = start,
                        end_time = end,
                        energy_statistic_ids = config.GridFrom,
                        co2_statistic_id = co2EntityId,
                        period = "hour"
                    }));
                results = await RequestAsync(ws, requests, ct).ConfigureAwait(false);

                var hourly = new Dictionary<string, IReadOnlyDictionary<long, double>>(StringComparer.OrdinalIgnoreCase);
                if (results.TryGetValue(3, out var stats) && stats.ValueKind == JsonValueKind.Object)
                    foreach (var stat in stats.EnumerateObject())
                    {
                        if (stat.Value.ValueKind != JsonValueKind.Array) continue;
                        var rows = new Dictionary<long, double>();
                        foreach (var row in stat.Value.EnumerateArray())
                            if (row.ValueKind == JsonValueKind.Object
                                && row.TryGetProperty("change", out var c) && c.ValueKind == JsonValueKind.Number
                                && row.TryGetProperty("start", out var st) && ParseStatisticTime(st) is { } t)
                                rows[t] = rows.GetValueOrDefault(t) + c.GetDouble();
                        hourly[stat.Name] = rows;
                    }

                double? fossilEnergy = fossil && results.TryGetValue(4, out var fossilResult) ? SumNumbers(fossilResult) : null;

                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, string.Empty, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                return new HaEnergySnapshot(config, hourly, fossilEnergy, co2EntityId);
            }
            finally
            {
                if (ws.State == WebSocketState.Open)
                {
                    try { ws.Abort(); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
        }

        /// <summary>
        /// Consumption of the energy dashboard meters (electricity balance, gas, water, heat) plus their costs: daily
        /// statistics of the last <see cref="ConsumptionData.PastDays"/> days and hourly statistics of today (like the HA
        /// energy dashboard). Returns null if no consumption is configured; throws on connection/auth failures.
        /// </summary>
        public static async Task<HaConsumptionSnapshot?> GetConsumptionSnapshotAsync(string baseUrl, string token, CancellationToken ct)
        {
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(BuildWebSocketUri(baseUrl), ct).ConfigureAwait(false);
            if (!await AuthenticateWebSocketAsync(ws, token, ct).ConfigureAwait(false))
                throw new UnauthorizedAccessException("Home Assistant WebSocket authentication failed");

            try
            {
                var results = await RequestAsync(ws,
                [
                    (1, new { id = 1, type = "energy/get_prefs" }),
                    (2, new { id = 2, type = "energy/info" }),
                    (3, new { id = 3, type = "get_config" })
                ], ct).ConfigureAwait(false);
                if (!results.TryGetValue(1, out var prefs)) return null;
                var config = EnergySourceConfig.Parse(prefs);
                if (!config.HasConsumption) return null;

                var autoCosts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (results.TryGetValue(2, out var info) && info.ValueKind == JsonValueKind.Object
                    && info.TryGetProperty("cost_sensors", out var costSensors) && costSensors.ValueKind == JsonValueKind.Object)
                    foreach (var p in costSensors.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: > 0 } costId)
                            autoCosts[p.Name] = costId;
                string? currency = results.TryGetValue(3, out var haConfig) && haConfig.ValueKind == JsonValueKind.Object
                    ? GetOptionalString(haConfig, "currency") : null;

                var meters = config.HasElectricity ? config.AllStatisticIds.ToList() : [];
                var otherMeters = config.Gas.Concat(config.Water).Concat(config.Heat).ToList();
                meters.AddRange(otherMeters);
                var costIds = config.GridFrom.Concat(config.GridTo).Concat(otherMeters)
                    .Select(m => config.CostStats.GetValueOrDefault(m) ?? config.CompensationStats.GetValueOrDefault(m) ?? autoCosts.GetValueOrDefault(m))
                    .OfType<string>();
                var statisticIds = meters.Concat(costIds).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

                // Days of the device time zone, like the HA frontend with the default time zone setting
                static string Iso(DateTime local) =>
                    new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local))
                        .ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);
                var today = DateTime.Today;
                // HA requires increasing message ids per connection
                var requests = new List<(int, object)>
                {
                    (4, new
                    {
                        id = 4,
                        type = "recorder/statistics_during_period",
                        start_time = Iso(today.AddDays(-ConsumptionData.PastDays)),
                        end_time = Iso(today),
                        statistic_ids = statisticIds,
                        period = "day",
                        types = new[] { "change" },
                        units = new { energy = "kWh" }
                    }),
                    (5, new
                    {
                        id = 5,
                        type = "recorder/statistics_during_period",
                        start_time = Iso(today),
                        end_time = Iso(today.AddDays(1)),
                        statistic_ids = statisticIds,
                        period = "hour",
                        types = new[] { "change" },
                        units = new { energy = "kWh" }
                    })
                };
                if (otherMeters.Count > 0)
                    requests.Add((6, new { id = 6, type = "recorder/get_statistics_metadata", statistic_ids = otherMeters }));
                results = await RequestAsync(ws, requests, ct).ConfigureAwait(false);

                // Past days only from the daily, today only from the hourly statistics: HA may also return the started
                // day in the daily result, it would be counted twice
                static long Ms(DateTime local) => new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUnixTimeMilliseconds();
                long todayMs = Ms(today), tomorrowMs = Ms(today.AddDays(1));
                var stats = new Dictionary<string, IReadOnlyDictionary<long, double>>(StringComparer.OrdinalIgnoreCase);
                foreach (var (id, from, to) in new[] { (4, long.MinValue, todayMs), (5, todayMs, tomorrowMs) })
                {
                    if (!results.TryGetValue(id, out var result) || result.ValueKind != JsonValueKind.Object) continue;
                    foreach (var stat in result.EnumerateObject())
                    {
                        if (stat.Value.ValueKind != JsonValueKind.Array) continue;
                        if (!stats.TryGetValue(stat.Name, out var existing)) stats[stat.Name] = existing = new Dictionary<long, double>();
                        var rows = (Dictionary<long, double>)existing;
                        foreach (var row in stat.Value.EnumerateArray())
                            if (row.ValueKind == JsonValueKind.Object
                                && row.TryGetProperty("change", out var c) && c.ValueKind == JsonValueKind.Number
                                && row.TryGetProperty("start", out var st) && ParseStatisticTime(st) is { } t
                                && t >= from && t < to)
                                rows[t] = c.GetDouble();
                    }
                }

                var units = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (results.TryGetValue(6, out var metadata) && metadata.ValueKind == JsonValueKind.Array)
                    foreach (var entry in metadata.EnumerateArray())
                    {
                        if (entry.ValueKind != JsonValueKind.Object || GetOptionalString(entry, "statistic_id") is not { } statId) continue;
                        string unit = GetOptionalString(entry, "statistics_unit_of_measurement") ?? string.Empty;
                        // Energy is converted to kWh by the query
                        units[statId] = GetOptionalString(entry, "unit_class") == "energy" || unit is "Wh" or "kWh" or "MWh" or "GWh"
                            ? "kWh"
                            : unit.Replace("m3", "m³", StringComparison.Ordinal);
                    }

                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, string.Empty, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                return new HaConsumptionSnapshot(config, units, stats, autoCosts, currency);
            }
            finally
            {
                if (ws.State == WebSocketState.Open)
                {
                    try { ws.Abort(); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
        }

        /// <summary>Sends the requests and returns the results of the successful ones by id.</summary>
        private static async Task<Dictionary<int, JsonElement>> RequestAsync(ClientWebSocket ws, List<(int Id, object Payload)> requests, CancellationToken ct)
        {
            var results = new Dictionary<int, JsonElement>();
            var pending = new HashSet<int>(requests.Select(r => r.Id));
            foreach (var (_, payload) in requests)
                await SendJsonAsync(ws, payload, ct).ConfigureAwait(false);
            while (pending.Count > 0 && ws.State == WebSocketState.Open)
            {
                string? json = await ReceiveTextAsync(ws, ct).ConfigureAwait(false);
                if (json is null) throw new WebSocketException("Home Assistant closed the connection");
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var type) || type.GetString() != "result") continue;
                if (!root.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number || !pending.Remove(idEl.GetInt32())) continue;
                if (root.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True && root.TryGetProperty("result", out var result))
                    results[idEl.GetInt32()] = result.Clone();
            }
            return results;
        }

        /// <summary>Fossil fuel percentage sensor of the CO2 Signal / Electricity Maps integration.</summary>
        private static string? FindFossilShareEntity(JsonElement registry)
        {
            if (registry.ValueKind != JsonValueKind.Array) return null;
            string? fallback = null;
            foreach (var entry in registry.EnumerateArray())
            {
                if (GetOptionalString(entry, "platform") is not ("co2signal" or "electricity_maps")) continue;
                if (GetOptionalString(entry, "disabled_by") is not null) continue;
                if (GetOptionalString(entry, "entity_id") is not { } entityId || !entityId.StartsWith("sensor.", StringComparison.Ordinal)) continue;
                if (GetOptionalString(entry, "translation_key") == "fossil_fuel_percentage") return entityId;
                if (entityId.Contains("fossil", StringComparison.OrdinalIgnoreCase)
                    || (GetOptionalString(entry, "unique_id")?.Contains("fossil", StringComparison.OrdinalIgnoreCase) ?? false))
                    fallback ??= entityId;
            }
            return fallback;
        }

        private static double SumNumbers(JsonElement element)
        {
            double sum = 0;
            if (element.ValueKind == JsonValueKind.Object)
                foreach (var p in element.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.Number) sum += p.Value.GetDouble();
            return sum;
        }

        /// <summary>Statistic timestamp as Unix ms (current HA: number in ms, older versions: ISO string).</summary>
        private static long? ParseStatisticTime(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Number => (long)value.GetDouble(),
            JsonValueKind.String when DateTimeOffset.TryParse(value.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var time) => time.ToUnixTimeMilliseconds(),
            _ => null
        };

        private static async Task<string?> CreateLongLivedTokenAsync(string baseUrl, string accessToken, CancellationToken ct)
        {
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(BuildWebSocketUri(baseUrl), ct).ConfigureAwait(false);
            if (!await AuthenticateWebSocketAsync(ws, accessToken, ct).ConfigureAwait(false))
                return null;

            string clientName = $"Launcher21 {Android.OS.Build.Model} {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
            await SendJsonAsync(ws, new { id = 1, type = "auth/long_lived_access_token", client_name = clientName, lifespan = 3650 }, ct).ConfigureAwait(false);

            while (ws.State == WebSocketState.Open)
            {
                string? json = await ReceiveTextAsync(ws, ct).ConfigureAwait(false);
                if (json is null) return null;
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var type) || type.GetString() != "result") continue;
                bool success = root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
                return success && root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            }
            return null;
        }

        // -----------------------------------------------------------------------------------------
        // Browser login (OAuth2 authorization code flow with loopback redirect)
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// Opens the Home Assistant login page in the browser, waits for the redirect to a local loopback listener,
        /// exchanges the code and creates a long-lived access token. Returns null on failure/cancel.
        /// </summary>
        public static async Task<string?> LoginInBrowserAsync(Android.Content.Context context, string baseUrl, CancellationToken ct)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                string clientId = $"http://127.0.0.1:{port}/";
                string redirectUri = $"http://127.0.0.1:{port}/auth_callback";
                string state = Guid.NewGuid().ToString("N");

                string url = $"{baseUrl}/auth/authorize?response_type=code" +
                    $"&client_id={Uri.EscapeDataString(clientId)}" +
                    $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                    $"&state={state}";

                var intent = new Android.Content.Intent(Android.Content.Intent.ActionView, Android.Net.Uri.Parse(url));
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                context.StartActivity(intent);

                string? code = await WaitForAuthCodeAsync(listener, state, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(code)) return null;

                using var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["code"] = code,
                    ["client_id"] = clientId
                });
                using var response = await _http.PostAsync($"{baseUrl}/auth/token", form, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return null;

                string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                string? accessToken = doc.RootElement.TryGetProperty("access_token", out var at) ? at.GetString() : null;
                if (string.IsNullOrEmpty(accessToken)) return null;

                return await CreateLongLivedTokenAsync(baseUrl, accessToken, ct).ConfigureAwait(false);
            }
            finally
            {
                listener.Stop();
            }
        }

        private static async Task<string?> WaitForAuthCodeAsync(TcpListener listener, string expectedState, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
                string? requestLine = await reader.ReadLineAsync(ct).ConfigureAwait(false);

                string? code = null;
                bool isCallback = false;
                var parts = requestLine?.Split(' ');
                if (parts is { Length: >= 2 } && parts[1].StartsWith("/auth_callback", StringComparison.Ordinal))
                {
                    isCallback = true;
                    var query = ParseQuery(parts[1]);
                    if (query.TryGetValue("state", out var st) && st == expectedState)
                        query.TryGetValue("code", out code);
                }

                string body = isCallback
                    ? "<html><body style=\"font-family:sans-serif;text-align:center;padding-top:40px\"><h2>Launcher21</h2><p>" +
                      WebUtility.HtmlEncode(Android.App.Application.Context.GetString(code is not null
                          ? Resource.String.HaBrowserLoginSuccess : Resource.String.HaBrowserLoginFailed)) +
                      "</p></body></html>"
                    : string.Empty;
                string status = isCallback ? "200 OK" : "404 Not Found";
                byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
                string header = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
                byte[] headerBytes = Encoding.ASCII.GetBytes(header);
                await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
                await stream.WriteAsync(bodyBytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);

                if (isCallback)
                    return code;
            }
            return null;
        }

        private static Dictionary<string, string> ParseQuery(string pathAndQuery)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            int q = pathAndQuery.IndexOf('?');
            if (q < 0) return result;
            foreach (var pair in pathAndQuery[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                result[Uri.UnescapeDataString(pair[..eq])] = Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            }
            return result;
        }
    }
}
