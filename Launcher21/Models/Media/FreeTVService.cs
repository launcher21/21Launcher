using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IOPath = System.IO.Path;

namespace Launcher21;

/// <summary>
/// Service for fetching and caching free IPTV stations from the Free-TV/IPTV GitHub repository.
/// Parses M3U8 playlists per country and converts them to MediaStation objects.
/// </summary>
public static partial class FreeTVService
{
    private const string PlaylistBaseUrl = "https://raw.githubusercontent.com/Free-TV/IPTV/master/playlists";
    private const string StationsCacheFileName = "FreeTVStations.json";
    private const string FavoritesFileName = "FreeTVFavorites.json";
    private const string SettingsStorageGroup = "FreeTV";
    private const int TvStationIdBase = 5000;
    private const int RefreshIntervalDays = 1;
    private const int HttpTimeoutSeconds = 30;

    private static readonly SemaphoreSlim _loadLock = new(1, 1);
    private static readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(HttpTimeoutSeconds)
    };

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static List<MediaStation> _cachedStations = [];
    private static HashSet<int> _favoriteIds = [];
    private static bool _isInitialized;
    private static bool _suppressAutoRefresh;

    public static bool IsInitialized => _isInitialized;

    /// <summary>
    /// Maps keywords found in channel names to local drawable resource names (without tv_dark_/tv_light_ prefix).
    /// Multiple keywords can map to the same drawable. First match wins.
    /// </summary>
    private static readonly Dictionary<string, string> DrawableLogoMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // German public broadcasters
        ["ARD alpha"] = "ardalpha",
        ["ARD Alpha"] = "ardalpha",
        ["ARD-alpha"] = "ardalpha",
        ["Das Erste"] = "daserste",
        ["ARD"] = "daserste",
        ["ZDF neo"] = "zdfneo",
        ["ZDFneo"] = "zdfneo",
        ["ZDF info"] = "zdfinfo",
        ["ZDFinfo"] = "zdfinfo",
        ["ZDF"] = "zdf",
        ["3sat"] = "3sat",
        ["3Sat"] = "3sat",
        ["Arte"] = "arte",
        ["ARTE"] = "arte",
        ["One"] = "one",
        ["ONE"] = "one",
        ["KiKA"] = "kika",
        ["Kika"] = "kika",
        ["Phoenix"] = "phonix",
        ["Phonix"] = "phonix",
        ["phoenix"] = "phonix",
        ["Tagesschau24"] = "tagesschau24",
        ["tagesschau24"] = "tagesschau24",
        ["Sportschau"] = "sportschau",

        // Regional broadcasters
        ["NDR"] = "ndr",
        ["WDR"] = "wdr",
        ["MDR"] = "mdr",
        ["SWR"] = "swr",
        ["BR "] = "br",
        ["BR-"] = "br",
        ["Bayerisches"] = "br",
        ["HR"] = "hr",
        ["hr-"] = "hr",
        ["Hessischer"] = "hr",
        ["RBB"] = "rbb",
        ["rbb"] = "rbb",
        ["Radio Bremen TV"] = "radiobrementv",
        ["Radio Bremen"] = "radiobrementv",
        ["SR"] = "sr",
        ["Saarländischer"] = "sr",

        // German private/niche channels
        ["Deutsche Welle"] = "deutschewelletv",
        ["DW"] = "deutschewelletv",
        ["DELUXE Music"] = "deluxemusic",
        ["Schlager DELUXE"] = "schlagerdeluxe",
        ["Schlager Deluxe"] = "schlagerdeluxe",
        ["Deutsches Musik Fernsehen"] = "dmfernsehen",
        ["ANIXE"] = "anixetv",
        ["Anixe"] = "anixetv",
        ["MyTVplus"] = "mytvplus",
        ["Bild"] = "bildtv",
        ["BILD"] = "bildtv",
        ["WELT"] = "welttv",
        ["Welt"] = "welttv",
        ["Bloomberg"] = "bloombergtv",
        ["health.tv"] = "healthtv",
        ["Health TV"] = "healthtv",
        ["eoTV"] = "eotv",
        ["EOTV"] = "eotv",
        ["MTV"] = "mtv",
        ["muxx.tv"] = "muxxtv",
        ["MUXX"] = "muxxtv",
        ["Nickelodeon"] = "nickelodeon",
        ["Nick"] = "nickelodeon",
        ["CBN"] = "cbnnews",

        // Austrian channels
        ["Servus TV"] = "servustv",
        ["ServusTV"] = "servustv",
        ["Kronehit"] = "kronehittv",
        ["oe24"] = "oe24tv",
        ["OE24"] = "oe24tv",
        ["ORF 1"] = "orf1",
        ["ORF1"] = "orf1",
        ["ORF 2"] = "orf2",
        ["ORF2"] = "orf2",
        ["ORF III"] = "orf3",
        ["ORF 3"] = "orf3",
        ["ORF3"] = "orf3",
        ["ORF Sport"] = "orf",
        ["ORF"] = "orf",
    };

    /// <summary>
    /// Known country-to-playlist mappings (ISO country code → playlist file name segment).
    /// </summary>
    private static readonly Dictionary<string, string> CountryPlaylistMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AL"] = "albania", ["AD"] = "andorra", ["AR"] = "argentina", ["AM"] = "armenia",
        ["AU"] = "australia", ["AT"] = "austria", ["AZ"] = "azerbaijan", ["BY"] = "belarus",
        ["BE"] = "belgium", ["BA"] = "bosnia_and_herzegovina", ["BR"] = "brazil", ["BG"] = "bulgaria",
        ["CA"] = "canada", ["TD"] = "chad", ["CL"] = "chile", ["CN"] = "china",
        ["CR"] = "costa_rica", ["HR"] = "croatia", ["CY"] = "cyprus", ["CZ"] = "czech_republic",
        ["DK"] = "denmark", ["DO"] = "dominican_republic", ["EG"] = "egypt", ["EE"] = "estonia",
        ["FO"] = "faroe_islands", ["FI"] = "finland", ["FR"] = "france", ["GE"] = "georgia",
        ["DE"] = "germany", ["GR"] = "greece", ["HK"] = "hong_kong", ["HU"] = "hungary",
        ["IS"] = "iceland", ["IN"] = "india", ["ID"] = "indonesia", ["IQ"] = "iraq",
        ["IE"] = "ireland", ["IL"] = "israel", ["IT"] = "italy", ["JP"] = "japan",
        ["KR"] = "korea", ["XK"] = "kosovo", ["LV"] = "latvia", ["LT"] = "lithuania",
        ["LU"] = "luxembourg", ["MO"] = "macau", ["MT"] = "malta", ["MX"] = "mexico",
        ["MD"] = "moldova", ["MC"] = "monaco", ["ME"] = "montenegro", ["NL"] = "netherlands",
        ["KP"] = "north_korea", ["MK"] = "north_macedonia", ["NO"] = "norway", ["PY"] = "paraguay",
        ["PE"] = "peru", ["PL"] = "poland", ["PT"] = "portugal", ["QA"] = "qatar",
        ["RO"] = "romania", ["RU"] = "russia", ["SM"] = "san_marino", ["SA"] = "saudi_arabia",
        ["RS"] = "serbia", ["SK"] = "slovakia", ["SI"] = "slovenia", ["SO"] = "somalia",
        ["ES"] = "spain", ["SE"] = "sweden", ["CH"] = "switzerland", ["TW"] = "taiwan",
        ["TT"] = "trinidad", ["TR"] = "turkey", ["GB"] = "uk", ["UA"] = "ukraine",
        ["AE"] = "united_arab_emirates", ["US"] = "usa", ["VE"] = "venezuela"
    };

    public static async Task Init(bool forceRefresh = false)
    {
        await _loadLock.WaitAsync();
        try
        {
            if (!IsEnabled())
            {
                _cachedStations.Clear();
                _isInitialized = true;
                return;
            }

            await LoadFavorites();

            // Honor suppression: after ClearAllStations, do NOT auto-refresh on the next
            // Init() call. Only an explicit RefreshStations() (forceRefresh=true) clears it.
            if (forceRefresh)
            {
                _suppressAutoRefresh = false;
            }
            bool needsRefresh = forceRefresh || (!_suppressAutoRefresh && IsRefreshNeeded());

            if (needsRefresh)
            {
                string countryCode = GetSelectedCountryCode();
                var stations = await FetchPlaylist(countryCode);

                if (stations.Count > 0)
                {
                    var previousStations = _cachedStations.Count > 0 ? _cachedStations : await LoadStationsCache();
                    DataPoolMedia.CarryOverStationCalls(previousStations, stations);
                    _cachedStations = stations;
                    ApplyFavoritesToCache();
                    await SaveStationsCache(_cachedStations);
                    UpdateLastRefreshTime();
                    _lastRefreshSucceeded = true;
                }
                else if (!_isInitialized)
                {
                    _cachedStations = await LoadStationsCache();
                    ApplyFavoritesToCache();
                }
            }
            else if (!_isInitialized)
            {
                _cachedStations = await LoadStationsCache();
                ApplyFavoritesToCache();
            }

            if (_cachedStations.Count > 0)
                await SeedDefaultFavoritesAsync(GetSelectedCountryCode());

            _isInitialized = true;
        }
        catch (Exception ex)
        {
            LogError("Init", ex);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    public static List<MediaStation> GetStations()
    {
        try
        {
            return [.. _cachedStations];
        }
        catch (Exception ex)
        {
            LogError("GetStations", ex);
            return [];
        }
    }

    /// <summary>
    /// Persists the current usage counters (Calls) of the cached TV stations to the
    /// stations cache file so the usage ranking survives app/data reloads.
    /// </summary>
    public static async Task PersistStationCalls()
    {
        await _loadLock.WaitAsync();
        try
        {
            if (_cachedStations.Count > 0)
                await SaveStationsCache(_cachedStations);
        }
        catch (Exception ex)
        {
            LogError("PersistStationCalls", ex);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    public static async Task<bool> RefreshStations()
    {
        _lastRefreshSucceeded = false;
        await Init(forceRefresh: true);
        if (_lastRefreshSucceeded)
            _ = DataPoolMedia.Init(forceInit: true);
        return _lastRefreshSucceeded;
    }

    private static bool _lastRefreshSucceeded;

    public static async Task ClearAllStations()
    {
        await _loadLock.WaitAsync();
        try
        {
            _cachedStations.Clear();
            _suppressAutoRefresh = true;

            string path = GetFilePath(StationsCacheFileName);
            if (File.Exists(path))
                File.Delete(path);

            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put("LastRefresh", DateTime.MinValue);
        }
        catch (Exception ex)
        {
            LogError("ClearAllStations", ex);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    #region Settings

    public static bool IsEnabled()
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            return storage.Get("Enabled", true);
        }
        catch { return true; }
    }

    public static void SetEnabled(bool enabled)
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put("Enabled", enabled);
        }
        catch (Exception ex) { LogError("SetEnabled", ex); }
    }

    public static string GetSelectedCountryCode()
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            string code = storage.Get("CountryCode", "");
            if (string.IsNullOrEmpty(code))
            {
                code = CountryService.DetectFromLocale().Code;
                storage.Put("CountryCode", code);
            }
            return code;
        }
        catch { return CountryService.DetectFromLocale().Code; }
    }

    public static void SetSelectedCountryCode(string countryCode)
    {
        try
        {
            bool changed = !string.Equals(GetSelectedCountryCode(), countryCode, StringComparison.OrdinalIgnoreCase);
            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put("CountryCode", countryCode.ToUpperInvariant());

            if (changed)
            {
                // Drop the old country's channels immediately so the UI does not show
                // the previous list while the new one is being loaded.
                _cachedStations = [];
                _ = DataPoolMedia.Init(forceInit: true);
            }
        }
        catch (Exception ex) { LogError("SetSelectedCountryCode", ex); }
    }

    #endregion

    #region Private Methods

    private static bool IsRefreshNeeded()
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            var lastRefresh = storage.Get("LastRefresh", DateTime.MinValue);
            return (DateTime.Now - lastRefresh).TotalDays >= RefreshIntervalDays;
        }
        catch { return true; }
    }

    private static void UpdateLastRefreshTime()
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put("LastRefresh", DateTime.Now);
        }
        catch (Exception ex) { LogError("UpdateLastRefreshTime", ex); }
    }

    private static async Task<List<MediaStation>> FetchPlaylist(string countryCode)
    {
        try
        {
            if (!CountryPlaylistMap.TryGetValue(countryCode, out string? playlistName))
                return [];

            string url = $"{PlaylistBaseUrl}/playlist_{playlistName}.m3u8";
            string content = await _httpClient.GetStringAsync(url);
            var stations = ParseM3U8(content);

            // Remove stations with YouTube URLs (not directly playable by ExoPlayer)
            stations.RemoveAll(s => IsYouTubeUrl(s.StreamLink));

            return stations;
        }
        catch (Exception ex)
        {
            LogError("FetchPlaylist", ex);
            return [];
        }
    }

    private static List<MediaStation> ParseM3U8(string content)
    {
        var stations = new List<MediaStation>();
        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var addedStreamUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (!line.StartsWith("#EXTINF:", StringComparison.Ordinal))
                continue;

            // Find the stream URL on the next non-comment line
            string streamUrl = "";
            for (int j = i + 1; j < lines.Length; j++)
            {
                string nextLine = lines[j].Trim();
                if (string.IsNullOrEmpty(nextLine) || nextLine.StartsWith('#'))
                    continue;
                streamUrl = nextLine;
                break;
            }

            if (string.IsNullOrEmpty(streamUrl))
                continue;

            // Skip duplicate streams
            if (!addedStreamUrls.Add(streamUrl))
                continue;

            // Parse EXTINF line
            string name = ParseExtInfAttribute(line, "tvg-name") ?? ParseChannelName(line);
            string logo = ParseExtInfAttribute(line, "tvg-logo") ?? "";

            // Clean name: remove Ⓖ, Ⓨ and other special markers
            name = CleanChannelName(name);

            if (string.IsNullOrEmpty(name))
                continue;

            int id = TvStationIdBase + GenerateStableId(streamUrl);
            string drawable = MatchDrawable(name);

            stations.Add(new MediaStation(
                id: id,
                label: name,
                description: name,
                category: "tv",
                icon: drawable,
                iconLink: string.IsNullOrEmpty(drawable) ? logo : "",
                streamLink: streamUrl,
                mediaLink: streamUrl,
                mediaLinkLastCheck: DateTime.Now.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                sortPosition: stations.Count,
                sortPositionDefault: stations.Count,
                favorite: false,
                favoriteDefault: false,
                favoriteSortPosition: stations.Count,
                favoriteSortPositionDefault: stations.Count,
                favoriteButtonShow: true,
                calls: 0,
                repeatMode: 0,
                isPlaying: false
            ));
        }

        return stations;
    }

    private static string? ParseExtInfAttribute(string line, string attribute)
    {
        string pattern = $"{attribute}=\"([^\"]*)\"";
        var match = Regex.Match(line, pattern);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string ParseChannelName(string line)
    {
        int commaIndex = line.LastIndexOf(',');
        return commaIndex >= 0 && commaIndex < line.Length - 1
            ? line[(commaIndex + 1)..].Trim()
            : "";
    }

    private static string CleanChannelName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return "";

        // Remove unicode markers like Ⓖ Ⓨ Ⓓ
        name = UnicodeMarkerRegex().Replace(name, "").Trim();
        return name;
    }

    [GeneratedRegex(@"[\u24B6-\u24E9\u2460-\u24FF]")]
    private static partial Regex UnicodeMarkerRegex();

    /// <summary>
    /// Tries to match a channel name to a local drawable resource name.
    /// Returns the drawable suffix (e.g. "zdf") or empty string if no match.
    /// </summary>
    private static string MatchDrawable(string channelName)
    {
        if (string.IsNullOrEmpty(channelName)) return "";

        foreach (var entry in DrawableLogoMap)
        {
            if (channelName.Contains(entry.Key, StringComparison.OrdinalIgnoreCase))
            {
                return entry.Value;
            }
        }

        return "";
    }

    private static int GenerateStableId(string input)
    {
        if (string.IsNullOrEmpty(input)) return 0;
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in input)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return (int)(hash % 1_000_000);
        }
    }

    /// <summary>
    /// Checks whether the given URL is a YouTube URL.
    /// </summary>
    private static bool IsYouTubeUrl(string url)
    {
        if (string.IsNullOrEmpty(url)) return false;
        return url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
               url.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);
    }

    #region File Operations

    private static async Task SaveStationsCache(List<MediaStation> stations)
    {
        try
        {
            string filePath = GetFilePath(StationsCacheFileName);
            string json = JsonSerializer.Serialize(stations, _jsonOptions);
            await File.WriteAllTextAsync(filePath, json);
        }
        catch (Exception ex) { LogError("SaveStationsCache", ex); }
    }

    private static async Task<List<MediaStation>> LoadStationsCache()
    {
        try
        {
            string filePath = GetFilePath(StationsCacheFileName);
            if (!File.Exists(filePath)) return [];

            string json = await File.ReadAllTextAsync(filePath);
            return JsonSerializer.Deserialize<List<MediaStation>>(json, _jsonOptions) ?? [];
        }
        catch (Exception ex)
        {
            LogError("LoadStationsCache", ex);
            return [];
        }
    }

    /// <summary>
    /// Syncs the favorite state from the persisted _favoriteIds onto _cachedStations.
    /// </summary>
    private static void ApplyFavoritesToCache()
    {
        if (_favoriteIds.Count == 0) return;

        foreach (var station in _cachedStations)
        {
            station.Favorite = _favoriteIds.Contains(station.ID);
        }
    }

    /// <summary>
    /// Marks a TV station as favorite and persists the change.
    /// </summary>
    public static async Task SetFavorite(int stationId, bool isFavorite)
    {
        try
        {
            var station = _cachedStations.Find(s => s.ID == stationId);
            if (station is not null)
            {
                station.Favorite = isFavorite;
            }

            if (isFavorite)
            {
                _favoriteIds.Add(stationId);
            }
            else
            {
                _favoriteIds.Remove(stationId);
            }

            await SaveFavorites();
        }
        catch (Exception ex)
        {
            LogError("SetFavorite", ex);
        }
    }

    /// <summary>
    /// Clears all TV favorites from the cache and persisted file.
    /// </summary>
    public static async Task ClearAllFavorites()
    {
        try
        {
            foreach (var station in _cachedStations)
            {
                station.Favorite = false;
            }

            _favoriteIds.Clear();
            await SaveFavorites();
        }
        catch (Exception ex)
        {
            LogError("ClearAllFavorites", ex);
        }
    }

    private const string SeedKey = "DefaultFavoritesSeeded";

    private static readonly string[] GermanDefaultFavorites =
    [
        "Das Erste", "ZDF", "WDR", "NDR", "BR", "SWR", "hr", "MDR", "rbb",
        "arte", "3sat", "phoenix", "tagesschau24", "KiKA"
    ];

    /// <summary>
    /// Seeds default TV favorites once per country. Germany: public broadcasters,
    /// other countries: the first 16 channels of the playlist.
    /// </summary>
    private static async Task SeedDefaultFavoritesAsync(string countryCode)
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            string key = $"{SeedKey}_{countryCode.ToUpperInvariant()}";
            if (storage.Get(key, false)) return;

            List<MediaStation> defaults;
            if (countryCode.Equals("DE", StringComparison.OrdinalIgnoreCase))
            {
                defaults = [];
                foreach (var name in GermanDefaultFavorites)
                {
                    var match = _cachedStations.Find(s => s.Label.Equals(name, StringComparison.OrdinalIgnoreCase))
                        ?? _cachedStations.Find(s => s.Label.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase));
                    if (match is not null && !defaults.Contains(match))
                        defaults.Add(match);
                }
            }
            else
            {
                defaults = [.. _cachedStations.Take(16)];
            }

            if (defaults.Count == 0) return;

            foreach (var station in defaults)
            {
                station.Favorite = true;
                _favoriteIds.Add(station.ID);
            }

            await SaveFavorites();
            storage.Put(key, true);
        }
        catch (Exception ex)
        {
            LogError("SeedDefaultFavoritesAsync", ex);
        }
    }

    /// <summary>
    /// Clears all TV favorites and re-seeds the default favorites of the selected country.
    /// </summary>
    public static async Task<bool> ResetFavoritesToDefault()
    {
        await ClearAllFavorites();
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put($"{SeedKey}_{GetSelectedCountryCode().ToUpperInvariant()}", false);
        }
        catch (Exception ex) { LogError("ResetFavoritesToDefault", ex); }
        return await RefreshStations();
    }

    private static async Task SaveFavorites()
    {
        try
        {
            string filePath = GetFilePath(FavoritesFileName);
            string json = JsonSerializer.Serialize(_favoriteIds.ToList(), _jsonOptions);
            await File.WriteAllTextAsync(filePath, json);
        }
        catch (Exception ex) { LogError("SaveFavorites", ex); }
    }

    private static async Task LoadFavorites()
    {
        try
        {
            string filePath = GetFilePath(FavoritesFileName);
            if (!File.Exists(filePath))
            {
                _favoriteIds = [];
                return;
            }

            string json = await File.ReadAllTextAsync(filePath);
            var ids = JsonSerializer.Deserialize<List<int>>(json, _jsonOptions) ?? [];
            _favoriteIds = [.. ids];
        }
        catch (Exception ex)
        {
            LogError("LoadFavorites", ex);
            _favoriteIds = [];
        }
    }

    private static string GetFilePath(string fileName)
        => IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), fileName);

    #endregion

    /// <summary>
    /// Preloads channel logos into the bitmap pool.
    /// </summary>
    public static async Task PreloadLogos(List<MediaStation> stations, CancellationToken cancellationToken = default)
    {
        try
        {
            var stationsToLoad = stations
                .Where(s => !string.IsNullOrEmpty(s.IconLink) && s.IconLink.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                .Where(s =>
                {
                    string imageName = GraphicFunctions.GetSaveFileName($"{s.Label}{s.Description}");
                    return !GraphicFunctions.BitmapPoolContains(imageName);
                })
                .ToList();

            if (stationsToLoad.Count == 0) return;

            using var semaphore = new SemaphoreSlim(10);
            var tasks = stationsToLoad.Select(async s =>
            {
                await semaphore.WaitAsync(cancellationToken);
                try
                {
                    string imageName = GraphicFunctions.GetSaveFileName($"{s.Label}{s.Description}");
                    await GraphicFunctions.GetBitmapFromUrlAsync(s.IconLink, imageName, doStore: true, cancellationToken);
                }
                finally
                {
                    semaphore.Release();
                }
            });

            await Task.WhenAll(tasks);
        }
        catch (Exception ex)
        {
            LogError("PreloadLogos", ex);
        }
    }

    private static void LogError(string methodName, Exception ex)
    {
    }

    #endregion
}
