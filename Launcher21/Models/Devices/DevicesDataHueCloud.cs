using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Hue Remote API (cloud) as fallback connection for locally paired Hue bridges.
    /// OAuth2 authorization code flow with PKCE; the bearer token is bound to one bridge.
    /// Client-ID / Client-Secret are optional Android string resources (secrets.xml: hue_client_id, hue_client_secret).
    /// </summary>
    public static class DevicesDataHueCloud
    {
        public const string RedirectScheme = "de.launcher21.launcher21";
        public const string RedirectHost = "hue-auth";
        private const string AuthorizeUrl = "https://api.meethue.com/v2/oauth2/authorize";
        private const string TokenUrl = "https://api.meethue.com/v2/oauth2/token";
        private const string RouteBase = "https://api.meethue.com/route";
        private const string StorageName = "HueCloud";
        private const string ConnectionPrefix = "huecloud_";

        private static readonly TimeSpan LocalRetryInterval = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan CollectionCacheTime = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan RateLimitBackoff = TimeSpan.FromSeconds(60);

        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
        private static readonly SimpleStorage _storage = new(StorageName);
        private static readonly SemaphoreSlim _tokenGate = new(1, 1);

        private static readonly ConcurrentDictionary<string, DateTime> _localFailedUntil = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, (DateTime Time, JsonElement Data)> _collectionCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, string> _bridgeIdCache = new(StringComparer.OrdinalIgnoreCase);
        private static DateTime _blockedUntil = DateTime.MinValue;

        /// <summary>Reason of the last failed login (for display).</summary>
        public static string? LastError { get; private set; }

        private static void SetError(int resourceId, params object?[] args)
        {
            string template = Android.App.Application.Context.GetString(resourceId);
            string error = args.Length == 0 ? template : string.Format(template, args);
            LastError = error;
            Android.Util.Log.Warn("Launcher21.HueCloud", error);
        }

        private static async Task<string> DescribeAsync(HttpResponseMessage response, CancellationToken ct)
        {
            string body = string.Empty;
            try { body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            if (body.Length > 200) body = body[..200];
            return $"HTTP {(int)response.StatusCode} {body}".Trim();
        }

        private static TaskCompletionSource<Android.Net.Uri?>? _pendingAuth;
        private static string? _pendingState;

        private sealed class CloudCredentials
        {
            public string AccessToken { get; set; } = string.Empty;
            public string RefreshToken { get; set; } = string.Empty;
            public DateTime ExpiresUtc { get; set; }
            public string Username { get; set; } = string.Empty;
            public string BridgeId { get; set; } = string.Empty;
        }

        #region Configuration

        private static string GetResourceString(string name)
        {
            try
            {
                var ctx = Android.App.Application.Context;
                int id = ctx.Resources?.GetIdentifier(name, "string", ctx.PackageName) ?? 0;
                if (id == 0) return string.Empty;
                string value = ctx.Resources?.GetString(id) ?? string.Empty;
                return value.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase) ? string.Empty : value.Trim();
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return string.Empty;
            }
        }

        private static string ClientId => GetResourceString("hue_client_id");
        private static string ClientSecret => GetResourceString("hue_client_secret");

        /// <summary>True if Client-ID and Client-Secret are bundled via secrets.</summary>
        public static bool IsConfigured => ClientId.Length > 0 && ClientSecret.Length > 0;

        #endregion

        #region Connections

        public static IReadOnlyList<string> GetConnections() =>
            _storage.Get("Connections", string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        public static string GetDisplayName(string connectionId) =>
            "Hue Bridge " + (connectionId.StartsWith(ConnectionPrefix, StringComparison.Ordinal) ? connectionId[ConnectionPrefix.Length..] : connectionId).ToUpperInvariant();

        public static void RemoveConnection(string connectionId)
        {
            var list = GetConnections().Where(c => !string.Equals(c, connectionId, StringComparison.OrdinalIgnoreCase));
            _storage.Put("Connections", string.Join(",", list));
            DeviceConnectionStore.RemoveSecret(connectionId);
            _collectionCache.Clear();
        }

        private static void AddConnection(string connectionId)
        {
            var list = GetConnections().ToList();
            if (!list.Contains(connectionId, StringComparer.OrdinalIgnoreCase)) list.Add(connectionId);
            _storage.Put("Connections", string.Join(",", list));
        }

        private static CloudCredentials? LoadCredentials(string connectionId)
        {
            try
            {
                string? json = DeviceConnectionStore.GetSecret(connectionId);
                return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<CloudCredentials>(json);
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return null;
            }
        }

        private static void SaveCredentials(string connectionId, CloudCredentials credentials) =>
            DeviceConnectionStore.SetSecret(connectionId, JsonSerializer.Serialize(credentials));

        /// <summary>Finds the cloud connection belonging to a local bridge (via bridge_id; single connection as fallback).</summary>
        private static string? FindConnectionForBridge(string bridgeIP)
        {
            var connections = GetConnections();
            if (connections.Count == 0) return null;
            if (IsCloudAddress(bridgeIP))
            {
                string cloudId = ConnectionPrefix + bridgeIP[CloudAddressPrefix.Length..];
                return connections.Contains(cloudId, StringComparer.OrdinalIgnoreCase) ? cloudId : null;
            }
            string? bridgeId = GetKnownBridgeId(bridgeIP);
            if (!string.IsNullOrEmpty(bridgeId))
            {
                string id = ConnectionPrefix + bridgeId.ToLowerInvariant();
                if (connections.Contains(id, StringComparer.OrdinalIgnoreCase)) return id;
                return null;
            }
            return connections.Count == 1 ? connections[0] : null;
        }

        public static bool HasCloudForBridge(string? bridgeIP) =>
            IsConfigured && !string.IsNullOrEmpty(bridgeIP) && FindConnectionForBridge(bridgeIP) is not null;

        private const string CloudAddressPrefix = "hue-cloud:";

        /// <summary>Pseudo network address of a bridge that is only reachable via the cloud (one per bridge_id).</summary>
        public static bool IsCloudAddress(string? address) =>
            address is not null && address.StartsWith(CloudAddressPrefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Returns address, bridge id and application key for importing the bridge of a cloud connection.
        /// Each connection belongs to exactly one bridge, so multiple bridges of an account stay separated.
        /// The remote username is registered on the bridge itself and is therefore also stored as local key
        /// if the bridge was not paired locally yet.
        /// </summary>
        internal static (string Address, string BridgeId, string ApiKey)? PrepareImport(string connectionId)
        {
            if (LoadCredentials(connectionId) is not { } credentials || credentials.Username.Length == 0) return null;
            string bridgeId = (credentials.BridgeId.Length > 0 ? credentials.BridgeId : connectionId[ConnectionPrefix.Length..]).ToLowerInvariant();
            string? apiKey = DevicesDataPhilipsHue.GetStoredApiKey(bridgeId);
            if (string.IsNullOrEmpty(apiKey))
            {
                apiKey = credentials.Username;
                DevicesDataPhilipsHue.StoreApiKey(bridgeId, apiKey);
            }
            return (CloudAddressPrefix + bridgeId, bridgeId, apiKey);
        }

        private static string? GetKnownBridgeId(string bridgeIP)
        {
            if (_bridgeIdCache.TryGetValue(bridgeIP, out var cached)) return cached;
            string stored = _storage.Get($"BridgeId_{bridgeIP}", string.Empty);
            if (stored.Length == 0) return null;
            _bridgeIdCache[bridgeIP] = stored;
            return stored;
        }

        /// <summary>Remembers the bridge_id of a locally reachable bridge (needed to assign the cloud connection).</summary>
        internal static void RememberLocalBridgeId(string bridgeIP, string apiKey)
        {
            if (GetConnections().Count == 0 || GetKnownBridgeId(bridgeIP) is not null) return;
            _bridgeIdCache[bridgeIP] = string.Empty;
            _ = Task.Run(async () =>
            {
                try
                {
                    var data = await DevicesDataPhilipsHue.GetLocalData(bridgeIP, apiKey, "resource/bridge").ConfigureAwait(false);
                    if (data is { } d && d.GetArrayLength() > 0 && d[0].TryGetProperty("bridge_id", out var idEl) && idEl.GetString() is { Length: > 0 } id)
                    {
                        _bridgeIdCache[bridgeIP] = id.ToLowerInvariant();
                        _storage.Put($"BridgeId_{bridgeIP}", id.ToLowerInvariant());
                        return;
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                _bridgeIdCache.TryRemove(bridgeIP, out _);
            });
        }

        #endregion

        #region OAuth

        private static string Base64Url(byte[] bytes) =>
            Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>
        /// Runs the complete login: browser authorization (PKCE), token exchange, bridge link (linkbutton + username).
        /// Returns the connection id or null.
        /// </summary>
        public static async Task<string?> ConnectAsync(Android.Content.Context context, CancellationToken ct)
        {
            LastError = null;
            if (!IsConfigured) { SetError(Resource.String.HueCloudErrorMissingCredentials); return null; }

            string state = Base64Url(RandomNumberGenerator.GetBytes(16));

            var tcs = new TaskCompletionSource<Android.Net.Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingAuth?.TrySetResult(null);
            _pendingAuth = tcs;
            _pendingState = state;

            string url = $"{AuthorizeUrl}?client_id={Uri.EscapeDataString(ClientId)}&response_type=code&state={state}";
            var intent = new Android.Content.Intent(Android.Content.Intent.ActionView, Android.Net.Uri.Parse(url));
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
            context.StartActivity(intent);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            Android.Net.Uri? callback;
            try { callback = await tcs.Task.WaitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { SetError(Resource.String.HueCloudErrorBrowserTimeout); return null; }
            finally { if (_pendingAuth == tcs) _pendingAuth = null; }

            if (callback is null) { SetError(Resource.String.HueCloudErrorLoginCancelled); return null; }
            if (callback.GetQueryParameter("error") is { Length: > 0 } authError)
            {
                string details = $"{authError} {callback.GetQueryParameter("error_description")}".Trim();
                SetError(Resource.String.HueCloudErrorAuthorizationRejected, details);
                return null;
            }
            string? code = callback.GetQueryParameter("code");
            if (string.IsNullOrEmpty(code)) { SetError(Resource.String.HueCloudErrorMissingCode); return null; }
            if (callback.GetQueryParameter("state") != state) { SetError(Resource.String.HueCloudErrorInvalidState); return null; }

            var credentials = await RequestTokenAsync(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code
            }, ct).ConfigureAwait(false);
            if (credentials is null) return null;

            if (!await LinkBridgeAsync(credentials, ct).ConfigureAwait(false)) return null;

            string connectionId = ConnectionPrefix + credentials.BridgeId;
            SaveCredentials(connectionId, credentials);
            AddConnection(connectionId);
            _localFailedUntil.Clear();
            return connectionId;
        }

        /// <summary>Called by the callback activity with the redirect URI.</summary>
        internal static void HandleCallback(Android.Net.Uri? uri)
        {
            if (uri is null || _pendingAuth is null) return;
            if (_pendingState is not null && uri.GetQueryParameter("state") != _pendingState) return;
            _pendingAuth.TrySetResult(uri);
        }

        private static async Task<CloudCredentials?> RequestTokenAsync(Dictionary<string, string> form, CancellationToken ct, CloudCredentials? existing = null)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = new FormUrlEncodedContent(form) };
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ClientId}:{ClientSecret}")));
                using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    SetError(Resource.String.HueCloudErrorTokenRequestFailed, await DescribeAsync(response, ct).ConfigureAwait(false));
                    return null;
                }
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                var root = doc.RootElement;
                var result = existing ?? new CloudCredentials();
                result.AccessToken = root.GetProperty("access_token").GetString() ?? string.Empty;
                if (root.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { Length: > 0 } refresh)
                    result.RefreshToken = refresh;
                int expiresIn = root.TryGetProperty("expires_in", out var ex) && ex.ValueKind == JsonValueKind.Number ? ex.GetInt32() : 3600;
                result.ExpiresUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 300));
                if (result.AccessToken.Length == 0) { SetError(Resource.String.HueCloudErrorMissingAccessToken); return null; }
                return result;
            }
            catch (Exception ex)
            {
                SetError(Resource.String.HueCloudErrorTokenRequest, ex.GetType().Name, ex.Message);
                return null;
            }
        }

        private static async Task<string?> GetAccessTokenAsync(string connectionId, CloudCredentials credentials, CancellationToken ct)
        {
            if (credentials.ExpiresUtc > DateTime.UtcNow) return credentials.AccessToken;
            await _tokenGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var current = LoadCredentials(connectionId) ?? credentials;
                if (current.ExpiresUtc > DateTime.UtcNow) return current.AccessToken;
                var refreshed = await RequestTokenAsync(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = current.RefreshToken
                }, ct, current).ConfigureAwait(false);
                if (refreshed is null) return null;
                // The refresh token is replaced on every refresh: persist immediately
                SaveCredentials(connectionId, refreshed);
                return refreshed.AccessToken;
            }
            finally { _tokenGate.Release(); }
        }

        private static async Task<bool> LinkBridgeAsync(CloudCredentials credentials, CancellationToken ct)
        {
            try
            {
                using (var link = new HttpRequestMessage(HttpMethod.Put, $"{RouteBase}/api/0/config")
                {
                    Content = new StringContent("{\"linkbutton\":true}", Encoding.UTF8, "application/json")
                })
                {
                    link.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.AccessToken);
                    using var r = await _httpClient.SendAsync(link, ct).ConfigureAwait(false);
                    if (!r.IsSuccessStatusCode) { SetError(Resource.String.HueCloudErrorLinkButton, await DescribeAsync(r, ct).ConfigureAwait(false)); return false; }
                }

                using (var create = new HttpRequestMessage(HttpMethod.Post, $"{RouteBase}/api")
                {
                    Content = new StringContent("{\"devicetype\":\"Launcher21#Remote\"}", Encoding.UTF8, "application/json")
                })
                {
                    create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.AccessToken);
                    using var r = await _httpClient.SendAsync(create, ct).ConfigureAwait(false);
                    if (!r.IsSuccessStatusCode) { SetError(Resource.String.HueCloudErrorCreateUser, await DescribeAsync(r, ct).ConfigureAwait(false)); return false; }
                    string body = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var entry in doc.RootElement.EnumerateArray())
                        {
                            if (entry.TryGetProperty("success", out var s) && s.TryGetProperty("username", out var u))
                                credentials.Username = u.GetString() ?? string.Empty;
                        }
                    }
                    if (credentials.Username.Length == 0)
                    {
                        SetError(Resource.String.HueCloudErrorCreateUser, body.Length > 200 ? body[..200] : body);
                        return false;
                    }
                }

                using var bridgeRequest = CreateCloudRequest(HttpMethod.Get, credentials.AccessToken, credentials.Username, "resource/bridge", null);
                using var br = await _httpClient.SendAsync(bridgeRequest, ct).ConfigureAwait(false);
                if (!br.IsSuccessStatusCode) { SetError(Resource.String.HueCloudErrorQueryBridge, await DescribeAsync(br, ct).ConfigureAwait(false)); return false; }
                using var bdoc = JsonDocument.Parse(await br.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (bdoc.RootElement.TryGetProperty("data", out var data) && data.GetArrayLength() > 0 &&
                    data[0].TryGetProperty("bridge_id", out var idEl))
                    credentials.BridgeId = (idEl.GetString() ?? string.Empty).ToLowerInvariant();
                if (credentials.BridgeId.Length == 0) { SetError(Resource.String.HueCloudErrorMissingBridgeId); return false; }
                return true;
            }
            catch (Exception ex)
            {
                SetError(Resource.String.HueCloudErrorLinkBridge, ex.GetType().Name, ex.Message);
                return false;
            }
        }

        #endregion

        #region Requests / Fallback

        private static HttpRequestMessage CreateCloudRequest(HttpMethod method, string accessToken, string username, string path, object? payload)
        {
            var request = new HttpRequestMessage(method, $"{RouteBase}/clip/v2/{path}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Add("hue-application-key", username);
            if (payload is not null)
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            return request;
        }

        /// <summary>True while the local bridge is known to be unreachable and the cloud should be used directly.</summary>
        internal static bool ShouldUseCloud(string bridgeIP) =>
            _localFailedUntil.TryGetValue(bridgeIP, out var until) && until > DateTime.UtcNow && HasCloudForBridge(bridgeIP);

        internal static void MarkLocalFailed(string bridgeIP) => _localFailedUntil[bridgeIP] = DateTime.UtcNow + LocalRetryInterval;

        internal static void MarkLocalOk(string bridgeIP) => _localFailedUntil.TryRemove(bridgeIP, out _);

        /// <summary>Sends a CLIP v2 request via the Hue Remote API. Returns null if no cloud connection is available.</summary>
        internal static async Task<HttpResponseMessage?> SendViaCloudAsync(string bridgeIP, HttpMethod method, string path, object? payload, CancellationToken ct)
        {
            if (DateTime.UtcNow < _blockedUntil) return null;
            string? connectionId = FindConnectionForBridge(bridgeIP);
            if (connectionId is null || LoadCredentials(connectionId) is not { } credentials) return null;
            string? token = await GetAccessTokenAsync(connectionId, credentials, ct).ConfigureAwait(false);
            if (token is null) return null;

            // Aggregate single resource reads to one collection read (cached) to keep the cloud request count low
            if (method == HttpMethod.Get)
            {
                var parts = path.Split('/');
                if (parts.Length is 2 or 3 && parts[0] == "resource")
                {
                    var collection = await GetCollectionAsync(connectionId, token, credentials.Username, parts[1], ct).ConfigureAwait(false);
                    if (collection is null) return null;
                    JsonElement data = collection.Value;
                    if (parts.Length == 3)
                    {
                        var match = data.EnumerateArray().Where(e => e.TryGetProperty("id", out var id) && id.GetString() == parts[2]).ToList();
                        data = JsonSerializer.SerializeToElement(match);
                    }
                    return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { errors = Array.Empty<object>(), data }), Encoding.UTF8, "application/json")
                    };
                }
            }
            else
            {
                _collectionCache.Clear();
            }

            using var request = CreateCloudRequest(method, token, credentials.Username, path, payload);
            var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            CheckRateLimit(response);
            return response;
        }

        private static async Task<JsonElement?> GetCollectionAsync(string connectionId, string token, string username, string type, CancellationToken ct)
        {
            string key = $"{connectionId}|{type}";
            if (_collectionCache.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.Time < CollectionCacheTime)
                return cached.Data;

            using var request = CreateCloudRequest(HttpMethod.Get, token, username, $"resource/{type}", null);
            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            CheckRateLimit(response);
            if (!response.IsSuccessStatusCode)
            {
                Android.Util.Log.Debug("Launcher21.HueCloud", $"GET resource/{type} failed: HTTP {(int)response.StatusCode}");
                return null;
            }
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
            var clone = data.Clone();
            _collectionCache[key] = (DateTime.UtcNow, clone);
            return clone;
        }

        private static void CheckRateLimit(HttpResponseMessage response)
        {
            int code = (int)response.StatusCode;
            if (code == 429 || code == 503)
            {
                var retry = response.Headers.RetryAfter?.Delta ?? RateLimitBackoff;
                _blockedUntil = DateTime.UtcNow + (retry > TimeSpan.Zero ? retry : RateLimitBackoff);
                Android.Util.Log.Debug("Launcher21.HueCloud", $"Rate limited (HTTP {code}), pausing cloud requests");
            }
        }

        #endregion
    }

    /// <summary>Receives the OAuth redirect (de.launcher21.launcher21://hue-auth) of the Hue login.</summary>
    [Android.App.Activity(Exported = true, NoHistory = true, Theme = "@android:style/Theme.NoDisplay")]
    [Android.App.IntentFilter([Android.Content.Intent.ActionView],
        Categories = [Android.Content.Intent.CategoryDefault, Android.Content.Intent.CategoryBrowsable],
        DataScheme = DevicesDataHueCloud.RedirectScheme, DataHost = DevicesDataHueCloud.RedirectHost)]
    public sealed class HueAuthCallbackActivity : Android.App.Activity
    {
        protected override void OnCreate(Android.OS.Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            DevicesDataHueCloud.HandleCallback(Intent?.Data);
            Finish();
        }
    }
}
