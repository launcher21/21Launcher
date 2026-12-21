using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Fragt Hersteller- und Produktnamen aus dem öffentlichen CSA Distributed Compliance Ledger ab (mit Cache).</summary>
    public static class MatterDclClient
    {
        private const string BaseUrl = "https://on.dcl.csa-iot.org/dcl/";
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };
        private static readonly ConcurrentDictionary<string, string> Cache = new();
        private static readonly ConcurrentDictionary<string, bool> Misses = new();
        private static readonly SemaphoreSlim FileLock = new(1, 1);
        private static bool _loaded;

        private static string CacheFile => Path.Combine(Android.App.Application.Context.FilesDir?.AbsolutePath ?? Path.GetTempPath(), "matter_dcl_cache.json");

        public static async Task<string?> GetVendorNameAsync(ushort vendorId, CancellationToken ct = default)
        {
            if (vendorId == 0)
                return null;
            return await LookupAsync($"v:{vendorId}", $"vendorinfo/vendors/{vendorId.ToString(CultureInfo.InvariantCulture)}",
                root => root.TryGetProperty("vendorInfo", out var v) && v.TryGetProperty("vendorName", out var n) ? n.GetString() : null, ct).ConfigureAwait(false);
        }

        public static async Task<string?> GetProductNameAsync(ushort vendorId, ushort productId, CancellationToken ct = default)
        {
            if (vendorId == 0 || productId == 0)
                return null;
            return await LookupAsync($"m:{vendorId}:{productId}",
                $"model/models/{vendorId.ToString(CultureInfo.InvariantCulture)}/{productId.ToString(CultureInfo.InvariantCulture)}",
                root => root.TryGetProperty("model", out var m) && m.TryGetProperty("productName", out var n) ? n.GetString() : null, ct).ConfigureAwait(false);
        }

        private static async Task<string?> LookupAsync(string key, string path, Func<JsonElement, string?> extract, CancellationToken ct)
        {
            await EnsureLoadedAsync().ConfigureAwait(false);
            if (Cache.TryGetValue(key, out var cached))
                return cached;
            if (Misses.ContainsKey(key))
                return null;

            try
            {
                using var response = await Http.GetAsync(BaseUrl + path, ct).ConfigureAwait(false);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    Misses[key] = true;
                    return null;
                }
                if (!response.IsSuccessStatusCode)
                    return null;

                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                var name = extract(doc.RootElement);
                if (string.IsNullOrWhiteSpace(name))
                    return null;

                Cache[key] = name;
                await SaveAsync().ConfigureAwait(false);
                return name;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        private static async Task EnsureLoadedAsync()
        {
            if (_loaded)
                return;
            await FileLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_loaded)
                    return;
                _loaded = true;
                if (File.Exists(CacheFile))
                {
                    var data = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(CacheFile).ConfigureAwait(false));
                    if (data != null)
                        foreach (var kv in data)
                            Cache[kv.Key] = kv.Value;
                }
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            finally { FileLock.Release(); }
        }

        private static async Task SaveAsync()
        {
            await FileLock.WaitAsync().ConfigureAwait(false);
            try { await File.WriteAllTextAsync(CacheFile, JsonSerializer.Serialize(Cache)).ConfigureAwait(false); }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            finally { FileLock.Release(); }
        }
    }
}
