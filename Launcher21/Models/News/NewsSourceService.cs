using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher21;

/// <summary>
/// Loads news feed sources from the embedded newssources.json raw resource
/// and provides feeds filtered by the user's selected country.
/// </summary>
public static class NewsSourceService
{
    private const string SettingsKey = "NewsCountry";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Maps JSON category keys to the internal category names used by <see cref="DataPoolNews"/>.
    /// </summary>
    private static readonly Dictionary<string, string> CategoryMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TopNews"] = "topnews",
        ["Politics"] = "politics",
        ["Economy"] = "economy",
        ["Sport"] = "sport",
        ["Tech"] = "technology",
        ["Panorama"] = "panorama",
        ["Culture"] = "culture"
    };

    private static Dictionary<string, Dictionary<string, List<NewsSourceEntry>>>? _allSources;

    /// <summary>
    /// Returns the sorted list of available country names from the JSON.
    /// </summary>
    public static List<string> GetAvailableCountries()
    {
        EnsureLoaded();
        return _allSources?.Keys.OrderBy(k => k).ToList() ?? [];
    }

    /// <summary>
    /// Returns the news feeds for the given country as <see cref="NewsSource"/> list,
    /// with category names mapped to internal values.
    /// </summary>
    public static List<NewsSource> GetFeedsForCountry(string countryName)
    {
        EnsureLoaded();

        if (_allSources is null || !_allSources.TryGetValue(countryName, out var categories))
            return [];

        var feeds = new List<NewsSource>();
        foreach (var (jsonCategory, sources) in categories)
        {
            string internalCategory = CategoryMap.GetValueOrDefault(jsonCategory, jsonCategory.ToLowerInvariant());
            foreach (var source in sources)
            {
                if (!string.IsNullOrEmpty(source.Url))
                {
                    feeds.Add(new NewsSource(internalCategory, source.Url, source.Name));
                }
            }
        }

        return feeds;
    }

    /// <summary>
    /// Gets the currently configured country from user settings,
    /// falling back to system locale auto-detection, then to "Germany".
    /// </summary>
    public static string GetSelectedCountry()
    {
        if (AppLayout.storageUserSettings is null)
            return DetectCountryFromLocale();

        var saved = AppLayout.storageUserSettings.Get(SettingsKey, "");
        if (!string.IsNullOrEmpty(saved))
            return saved;

        return DetectCountryFromLocale();
    }

    /// <summary>
    /// Saves the selected country to user settings.
    /// </summary>
    public static void SetSelectedCountry(string countryName)
    {
        if (AppLayout.storageUserSettings is null)
            return;

        AppLayout.storageUserSettings.Put(SettingsKey, countryName);
    }

    /// <summary>
    /// Detects the best matching country from the device's current locale.
    /// </summary>
    public static string DetectCountryFromLocale() =>
        CountryService.DetectFromLocale().EnglishName;

    private static readonly object _loadLock = new();

    private static void EnsureLoaded()
    {
        if (_allSources is not null)
            return;

        lock (_loadLock)
        {
            if (_allSources is not null)
                return;

            try
            {
                var context = Android.App.Application.Context;
                using var stream = context.Resources!.OpenRawResource(Resource.Raw.newssources);
                using var reader = new System.IO.StreamReader(stream);
                string json = reader.ReadToEnd();

                _allSources = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, List<NewsSourceEntry>>>>(json, _jsonOptions)
                               ?? [];
            }
            catch
            {
                _allSources = [];
            }
        }
    }

    /// <summary>
    /// DTO for individual feed entries in the JSON.
    /// </summary>
    private sealed class NewsSourceEntry
    {
        public string Name { get; set; } = "";
        public string Url { get; set; } = "";
        public string Type { get; set; } = "";
        public string Language { get; set; } = "";
        public string CountryCode { get; set; } = "";
    }
}
