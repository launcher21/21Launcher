using Newtonsoft.Json;
using System.Globalization;
using System.Net;

namespace Launcher21
{
    /// <summary>
    /// Text-based place search via Nominatim (OpenStreetMap).
    /// No API key required. Used for the Free tier.
    /// </summary>
    internal static class NominatimGeocodingService
    {
        private const string BaseUrl = "https://nominatim.openstreetmap.org/search";
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

        // Nominatim usage policy: max. 1 request per second (absolute, app-wide)
        private static readonly SemaphoreSlim _rateGate = new(1, 1);
        private static DateTime _lastRequestUtc = DateTime.MinValue;

        // Small in-memory cache to avoid repeating identical queries
        private static readonly Dictionary<string, List<(string name, string label, LatLng location)>> _cache = new();
        private const int MaxCacheEntries = 50;

        /// <summary>
        /// True if the last request failed (network error, timeout, HTTP error) instead of returning no results.
        /// </summary>
        internal static bool LastRequestFailed { get; private set; }

        static NominatimGeocodingService()
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Launcher21/1.0");
        }

        /// <summary>
        /// Searches for places matching the given text query.
        /// </summary>
        internal static async Task<List<(string name, string label, LatLng location)>> SearchAsync(string query, string lang,
            LatLng? near = null, CancellationToken ct = default)
        {
            LastRequestFailed = false;
            try
            {
                string encodedQuery = WebUtility.UrlEncode(query);
                string url = $"{BaseUrl}?q={encodedQuery}&format=json&limit=8&accept-language={lang}&addressdetails=0&namedetails=1";
                if (near is not null)
                {
                    // Prefer (but do not restrict to) results around the user (~50 km box)
                    const double d = 0.5;
                    string vb = string.Join(",",
                        (near.Longitude - d).ToString("F4", CultureInfo.InvariantCulture),
                        (near.Latitude + d).ToString("F4", CultureInfo.InvariantCulture),
                        (near.Longitude + d).ToString("F4", CultureInfo.InvariantCulture),
                        (near.Latitude - d).ToString("F4", CultureInfo.InvariantCulture));
                    url += $"&viewbox={vb}&bounded=0";
                }

                lock (_cache)
                {
                    if (_cache.TryGetValue(url, out var cached)) return cached;
                }

                await _rateGate.WaitAsync(ct);
                string json;
                try
                {
                    var wait = _lastRequestUtc.AddMilliseconds(1100) - DateTime.UtcNow;
                    if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
                    _lastRequestUtc = DateTime.UtcNow;
                    json = await _httpClient.GetStringAsync(url, ct);
                }
                finally
                {
                    _rateGate.Release();
                }

                var results = JsonConvert.DeserializeObject<List<NominatimSearchResult>>(json);
                if (results is null) return [];

                var list = results
                    .Where(r => !string.IsNullOrEmpty(r.display_name) && r.lat != null && r.lon != null)
                    .Select(r =>
                    {
                        // Short name for the TextView after selection
                        string name = !string.IsNullOrWhiteSpace(r.namedetails?.name)
                            ? r.namedetails!.name
                            : r.display_name.Split(',')[0].Trim();
                        // Full display_name for the list so the user can identify the result
                        string label = r.display_name;
                        return (name, label, new LatLng(
                            double.Parse(r.lat!, CultureInfo.InvariantCulture),
                            double.Parse(r.lon!, CultureInfo.InvariantCulture)));
                    })
                    .GroupBy(r => r.label)
                    .Select(g => g.First())
                    .ToList();

                lock (_cache)
                {
                    if (_cache.Count >= MaxCacheEntries) _cache.Clear();
                    _cache[url] = list;
                }
                return list;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return [];
            }
            catch
            {
                LastRequestFailed = true;
                return [];
            }
        }

        private class NominatimSearchResult
        {
            public string display_name { get; set; } = "";
            public string? lat { get; set; }
            public string? lon { get; set; }
            public NominatimNameDetails? namedetails { get; set; }
        }

        private class NominatimNameDetails
        {
            public string? name { get; set; }
        }
    }
}
