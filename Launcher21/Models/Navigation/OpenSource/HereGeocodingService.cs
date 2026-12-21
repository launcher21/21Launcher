using Newtonsoft.Json;
using System.Globalization;
using System.Net;

namespace Launcher21
{
    /// <summary>
    /// Text-based place/POI search via HERE Discover API v1.
    /// Requires a HERE API key. Used for the Standard tier.
    /// </summary>
    internal static class HereGeocodingService
    {
        private const string BaseUrl = "https://discover.search.hereapi.com/v1/discover";
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

        private static string GetApiKey() => global::Launcher21.NavigationSettingsDialog.GetHereApiKey();

        /// <summary>
        /// Searches for places matching the given text query.
        /// Passing a userLocation enables proximity-based ranking and increases result count.
        /// </summary>
        internal static async Task<List<(string name, string label, LatLng location)>> SearchAsync(string query, string lang, LatLng? userLocation = null)
        {
            try
            {
                string apiKey = GetApiKey();
                if (string.IsNullOrEmpty(apiKey) || apiKey == "YOUR_HERE_API_KEY_HERE")
                    return [];

                string encodedQuery = WebUtility.UrlEncode(query);
                // HERE Discover requires either 'at' (point) or 'in' (area); 'at' gives best proximity results.
                // Fall back to a broad circle covering most of the world when no location is available.
                string at = userLocation is not null
                    ? $"{userLocation.Latitude.ToString(CultureInfo.InvariantCulture)},{userLocation.Longitude.ToString(CultureInfo.InvariantCulture)}"
                    : "0,0;r=20000000";
                string url = $"{BaseUrl}?q={encodedQuery}&at={at}&lang={lang}&limit=8&apiKey={apiKey}";
                string json = await _httpClient.GetStringAsync(url);
                var response = JsonConvert.DeserializeObject<HereGeocodeResponse>(json);
                if (response?.items is null) return [];

                return response.items
                    .Where(i => !string.IsNullOrEmpty(i.title) && i.position is not null)
                    .Select(i => (i.title, i.title, new LatLng(i.position!.lat, i.position.lng)))
                    .ToList();
            }
            catch
            {
                return [];
            }
        }

        private class HereGeocodeResponse
        {
            public List<HereGeocodeItem>? items { get; set; }
        }

        private class HereGeocodeItem
        {
            public string title { get; set; } = "";
            public HerePosition? position { get; set; }
        }

        private class HerePosition
        {
            public double lat { get; set; }
            public double lng { get; set; }
        }
    }
}
