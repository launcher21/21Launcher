using Microsoft.Maui.Networking;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher21;

/// <summary>
/// Loads Bing daily wallpapers from the public HPImageArchive API.
/// No API key required – fully F-Droid compatible.
/// Results are cached per market to avoid redundant network calls.
/// </summary>
public static class BingWallpaperService
{
    private const string BaseUrl = "https://www.bing.com/HPImageArchive.aspx";
    private const string BingImageBaseUrl = "https://www.bing.com";

    // Fetch up to 7 batches of 8 images, stepping by ImagesPerRequest to avoid overlapping days
    private const int ImagesPerRequest = 8;
    private const int MaxBatches = 7;

    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

    // Cache per market code; refreshed once per day
    private static readonly Dictionary<string, (List<BingImage> Images, DateTime FetchTime)> _cache = [];
    private static readonly object _cacheLock = new();
    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(24);

    // ISO 3166-1 alpha-2 → Bing market code
    private static readonly Dictionary<string, string> MarketMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DE"] = "de-DE",
        ["AT"] = "de-AT",
        ["CH"] = "de-CH",
        ["US"] = "en-US",
        ["GB"] = "en-GB",
        ["CA"] = "en-CA",
        ["AU"] = "en-AU",
        ["FR"] = "fr-FR",
        ["IT"] = "it-IT",
        ["ES"] = "es-ES",
        ["NL"] = "nl-NL",
        ["BE"] = "nl-BE",
        ["DK"] = "da-DK",
        ["SE"] = "sv-SE",
        ["NO"] = "nb-NO",
        ["FI"] = "fi-FI",
        ["PL"] = "pl-PL",
        ["CZ"] = "cs-CZ",
        ["SK"] = "sk-SK",
        ["HU"] = "hu-HU",
        ["RO"] = "ro-RO",
        ["BG"] = "bg-BG",
        ["JP"] = "ja-JP",
        ["CN"] = "zh-CN",
    };

    private static string GetMarket(string countryCode) =>
        MarketMap.TryGetValue(countryCode, out var mkt) ? mkt : "en-US";

    /// <summary>
    /// Returns Bing daily wallpapers as <see cref="BingImage"/> objects.
    /// Uses country code to select the correct market locale.
    /// Returns cached results if available and fresh; empty list on failure.
    /// </summary>
    public static async Task<List<BingImage>> GetImagesAsync(string countryCode)
    {
        var market = GetMarket(countryCode);

        // Return cache if still fresh
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(market, out var cached) &&
                DateTime.Now - cached.FetchTime < CacheDuration)
                return [.. cached.Images];
        }

        if (Connectivity.NetworkAccess != NetworkAccess.Internet)
        {
            lock (_cacheLock)
            {
                return _cache.TryGetValue(market, out var stale) ? [.. stale.Images] : [];
            }
        }

        var allImages = new List<BingImage>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int batch = 0; batch < MaxBatches; batch++)
        {
            int idx = batch * ImagesPerRequest;
            try
            {
                var url = $"{BaseUrl}?format=js&idx={idx}&n={ImagesPerRequest}&mkt={market}";
                using var response = await _httpClient.GetAsync(url).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) continue;

                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var apiResponse = JsonSerializer.Deserialize<BingHpApiResponse>(json);

                if (apiResponse?.Images is null) continue;

                foreach (var img in apiResponse.Images)
                {
                    if (string.IsNullOrEmpty(img.Url)) continue;

                    // Extract unique image ID from the URL (the "id=OHR.XYZ" part)
                    string rawUrl = img.Url;
                    string imageId = ExtractImageId(rawUrl);

                    // Skip duplicates (same image in different resolutions)
                    if (!string.IsNullOrEmpty(imageId) && !seenIds.Add(imageId))
                        continue;

                    // Build full URL with forced 1920x1080 resolution
                    string baseImgUrl = rawUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? rawUrl
                        : BingImageBaseUrl + rawUrl;

                    // Strip any existing resolution suffix and append 1920x1080
                    string fullUrl = System.Text.RegularExpressions.Regex.Replace(
                        baseImgUrl, @"_\d+x\d+\.jpg", "_1920x1080.jpg");
                    if (!fullUrl.Contains("_1920x1080.jpg"))
                        fullUrl += "_1920x1080.jpg";

                    DateTime date = ParseBingDate(img.StartDate);
                    string caption = img.Copyright ?? img.Title ?? string.Empty;

                    allImages.Add(new BingImage(
                        id: allImages.Count + 1,
                        description: caption,
                        link: fullUrl,
                        date: date));
                }
            }
            catch
            {
                // Skip failed batches silently
            }
        }

        if (allImages.Count > 0)
        {
            lock (_cacheLock)
                _cache[market] = (allImages, DateTime.Now);
        }
        else
        {
            lock (_cacheLock)
            {
                if (_cache.TryGetValue(market, out var stale))
                    return [.. stale.Images];
            }
        }

        return [.. allImages];
    }

    /// <summary>
    /// Extracts the unique image identifier from a Bing wallpaper URL.
    /// Bing URLs look like: /th?id=OHR.SomeName_DE-DE1234567890.jpg&amp;...
    /// We use the "id=" value (without resolution suffix) as the dedup key.
    /// </summary>
    private static string ExtractImageId(string url)
    {
        // Try to extract the "id=OHR.XYZ" query parameter
        var match = System.Text.RegularExpressions.Regex.Match(url, @"[?&]id=([^&]+)");
        if (match.Success)
        {
            // Strip resolution suffix like "_DE-DE1234567890" or "_1920x1080" to get the base name
            return System.Text.RegularExpressions.Regex.Replace(
                match.Groups[1].Value, @"_[A-Z]{2}-[A-Z]{2}\d*|_\d+x\d+", "");
        }
        return url;
    }

    private static DateTime ParseBingDate(string? dateStr)
    {
        // Format: "20250115"
        if (!string.IsNullOrEmpty(dateStr) &&
            dateStr.Length == 8 &&
            int.TryParse(dateStr[..4], out int y) &&
            int.TryParse(dateStr[4..6], out int m) &&
            int.TryParse(dateStr[6..8], out int d))
        {
            try { return new DateTime(y, m, d); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        return DateTime.Now;
    }

    // ── JSON DTOs ────────────────────────────────────────────────────────

    private sealed class BingHpApiResponse
    {
        [JsonPropertyName("images")]
        public List<BingHpApiImage>? Images { get; init; }
    }

    private sealed class BingHpApiImage
    {
        [JsonPropertyName("startdate")]  public string? StartDate  { get; init; }
        [JsonPropertyName("url")]        public string? Url        { get; init; }
        [JsonPropertyName("copyright")]  public string? Copyright  { get; init; }
        [JsonPropertyName("title")]      public string? Title      { get; init; }
    }


}

/// <summary>Represents a single Bing wallpaper image.</summary>
public sealed class BingImage
{
    public int ID { get; init; }
    public string Description { get; init; } = "";
    public string Link { get; init; } = "";
    public DateTime Date { get; init; }

    public BingImage(int id, string description, string link, DateTime date)
    {
        ID = id;
        Description = description ?? "";
        Link = link ?? "";
        Date = date;
    }
}
