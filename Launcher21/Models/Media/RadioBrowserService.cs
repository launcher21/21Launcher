using System.Text.Json;
using System.Text.Json.Serialization;
using IOPath = System.IO.Path;

namespace Launcher21;

/// <summary>
/// Service for fetching and caching radio stations from the radio-browser.info API.
/// Manages local caching with weekly auto-refresh and cross-country favorites persistence.
/// </summary>
public static class RadioBrowserService
{
    private const string ApiDiscoveryHost = "all.api.radio-browser.info";
    private const string StationsCacheFileName = "RadioBrowserStations.json";
    private const string FavoritesFileName = "RadioBrowserFavorites.json";
    private const string ArdIdsFileName = "RadioBrowserArdIds.json";
    private const string SettingsStorageGroup = "RadioBrowser";
    private const int ApiStationIdBase = 10000;
    private const int ArdStationIdBase = 20000;
    private const int PrivateStationIdBase = 30000;

    /// <summary>
    /// Increment this whenever stream URLs or logos in GetHardcodedPrivateGermanStations()
    /// are changed. On next app start the private stations are re-synced automatically.
    /// </summary>
    private const int PrivateStationsVersion = 2;

    /// <summary>
    /// Maps synonymous radio tags to a canonical form to avoid redundant descriptions like "80er und 80s".
    /// </summary>
    private static readonly Dictionary<string, string> TagSynonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        // Decades
        ["50s"] = "50er", ["fifties"] = "50er", ["50er jahre"] = "50er",
        ["60s"] = "60er", ["sixties"] = "60er", ["60er jahre"] = "60er",
        ["70s"] = "70er", ["seventies"] = "70er", ["70er jahre"] = "70er",
        ["80s"] = "80er", ["eighties"] = "80er", ["80er jahre"] = "80er",
        ["90s"] = "90er", ["nineties"] = "90er", ["90er jahre"] = "90er",
        ["00s"] = "2000er", ["2000s"] = "2000er",
        // Genres
        ["classic rock"] = "rock", ["rock music"] = "rock",
        ["popular"] = "pop", ["pop music"] = "pop",
        ["hiphop"] = "hip-hop", ["hip hop"] = "hip-hop", ["rap"] = "hip-hop",
        ["rnb"] = "r&b", ["r'n'b"] = "r&b",
        ["electronic"] = "electro", ["edm"] = "electro", ["electronic music"] = "electro",
        ["klassik"] = "classic", ["classical"] = "classic", ["classical music"] = "classic",
        ["schlager musik"] = "schlager", ["german schlager"] = "schlager",
        ["oldies"] = "oldie", ["golden oldies"] = "oldie",
        ["news"] = "nachrichten", ["information"] = "nachrichten", ["info"] = "nachrichten",
        ["chillout"] = "lounge", ["chill"] = "lounge", ["easy listening"] = "lounge", ["chill-out"] = "lounge",
        ["deutsch"] = "german", ["deutsche musik"] = "german",
        ["country music"] = "country",
        ["dance music"] = "dance",
        ["world music"] = "world", ["weltmusik"] = "world",
        ["hits"] = "top 40", ["charts"] = "top 40", ["top40"] = "top 40", ["charthits"] = "top 40",
    };
    private const int RefreshIntervalDays = 1;
    private const int HttpTimeoutSeconds = 30;
    private const int DefaultMaxStationsPerCountry = 150;

    private static readonly SemaphoreSlim _loadLock = new(1, 1);
    private static readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(HttpTimeoutSeconds),
        DefaultRequestHeaders = { { "User-Agent", GraphicFunctions.ImageUserAgent } }
    };
    private static string? _apiServer;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static List<MediaStation> _cachedStations = [];
    private static List<RadioBrowserFavorite> _favorites = [];
    private static HashSet<int> _ardStationIds = [];
    private static HashSet<int> _privateStationIds = [];
    private static bool _isInitialized;
    private static bool _suppressAutoRefresh;

    /// <summary>
    /// Indicates whether the service has been initialized (data loaded from cache or API).
    /// </summary>
    public static bool IsInitialized => _isInitialized;

    /// <summary>
    /// Initializes the service and loads cached data. Called from DataPoolMedia.
    /// </summary>
    public static async Task Init(bool forceRefresh = false)
    {
        await _loadLock.WaitAsync();
        try
        {
            bool radioBrowserEnabled = IsEnabled();
            bool ardEnabled = IsArdEnabled();

            // If neither source is active, clear and return
            if (!radioBrowserEnabled && !ardEnabled)
            {
                _cachedStations.Clear();
                _isInitialized = true;
                return;
            }

            await LoadFavorites();
            await LoadArdIds();

            string countryCode = GetSelectedCountryCode();
            // Persistent suppression: after ClearAllStations, do NOT auto-refresh on the next
            // Init() call (even after app restart). Only an explicit RefreshStations()
            // (forceRefresh=true) clears it.
            if (forceRefresh)
            {
                ClearSuppressAutoRefresh();
            }
            bool needsRefresh = forceRefresh || (!IsAutoRefreshSuppressed() && IsRefreshNeeded()) || IsEnabledSourceMissing(radioBrowserEnabled, ardEnabled);

            if (needsRefresh)
            {
                bool isGermany = countryCode.Equals("DE", StringComparison.OrdinalIgnoreCase);
                List<MediaStation> ardStations = [];
                List<RadioBrowserApiStation> apiStations = [];

                // Germany: ARD Audiothek is the preferred/primary source, fetched first
                if (isGermany && ardEnabled)
                {
                    ardStations = await ArdAudiothekService.FetchStations();
                }

                // Germany: always append hardcoded private stations if the source is enabled
                List<MediaStation> privateStations = [];
                if (isGermany && IsPrivateStationsEnabled())
                {
                    privateStations = GetHardcodedPrivateGermanStations();
                    ardStations.AddRange(privateStations);
                }

                if (radioBrowserEnabled)
                {
                    apiStations = await FetchStationsFromApi(countryCode);
                }

                if (apiStations.Count > 0 || ardStations.Count > 0)
                {
                    _privateStationIds = [.. privateStations.Select(s => s.ID)];
                    _ardStationIds = [.. ardStations.Select(s => s.ID).Except(_privateStationIds)];
                    var previousStations = _cachedStations.Count > 0 ? _cachedStations : await LoadStationsCache();
                    _cachedStations = MergeStationSources(apiStations, countryCode, ardStations);
                    DataPoolMedia.CarryOverStationCalls(previousStations, _cachedStations);
                    await SaveStationsCache(_cachedStations);
                    await SaveArdIds();
                    UpdateLastRefreshTime();
                    _lastRefreshSucceeded = true;

                    // Seed default favorites once on first run
                    await SeedDefaultFavoritesAsync(countryCode, apiStations);
                }
                else if (!_isInitialized)
                {
                    // First init and fetch failed — try loading from cache file
                    _cachedStations = await LoadStationsCache();
                    RebuildPrivateStationIds();
                    ApplyFavoritesToCache();
                }
                // else: fetch failed but we already have stations in memory — keep them
            }
            else if (!_isInitialized)
            {
                _cachedStations = await LoadStationsCache();
                RebuildPrivateStationIds();
                ApplyFavoritesToCache();
            }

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

    /// <summary>
    /// Seeds default favorites on the very first run for a given country.
    /// Runs only once per installation; a SimpleStorage flag prevents repetition.
    /// Existing favorites are never modified.
    /// <para>
    /// Germany (DE): ARD public-radio stations (hardcoded, matched against ARD Audiothek
    /// by stable coreId). All other countries: the first 16 stations from radio-browser.info
    /// (sorted by votes descending) are seeded as favorites.
    /// </para>
    /// </summary>
    private static async Task SeedDefaultFavoritesAsync(string countryCode, List<RadioBrowserApiStation> apiStations)
    {
        const string SeedKey = "DefaultFavoritesSeeded";
        const string PrivateVersionKey = "PrivateStationsVersion";
        const int SeedCount = 16;
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            bool anySeeded = false;
            bool isGermany = countryCode.Equals("DE", StringComparison.OrdinalIgnoreCase);
            int ardMatched = 0;
            int privateMatched = 0;

            // --- Update hardcoded private stations when version has increased ---
            if (isGermany)
            {
                int savedVersion = storage.Get(PrivateVersionKey, 0);
                if (savedVersion < PrivateStationsVersion)
                {
                    foreach (var priv in GetHardcodedPrivateGermanStations())
                    {
                        // Replace station in cache with updated URLs/logo
                        int idx = _cachedStations.FindIndex(s => s.ID == priv.ID);
                        if (idx >= 0)
                        {
                            var old = _cachedStations[idx];
                            // The bitmap pool is keyed by name, so a cached old logo would otherwise stay
                            GraphicFunctions.RemoveBitmapFromPool(GraphicFunctions.GetSaveFileName($"{old.Label}{old.Description}"));
                            _cachedStations[idx] = new MediaStation(
                                old.ID, old.Label, old.Description, old.Category,
                                old.Icon, priv.IconLink, priv.StreamLink, priv.StreamLink,
                                old.MediaLinkLastCheck, old.SortPosition, old.SortPositionDefault,
                                old.Favorite, old.FavoriteDefault, old.FavoriteSortPosition,
                                old.FavoriteSortPositionDefault, old.FavoriteButtonShow,
                                old.Calls, old.RepeatMode, false);
                        }

                        // Update stream URL and logo in favorites list
                        var fav = _favorites.Find(f => f.StationId == priv.ID);
                        if (fav is not null)
                        {
                            fav.StreamLink = priv.StreamLink;
                            fav.IconLink   = priv.IconLink;
                            anySeeded = true;
                        }
                    }
                    storage.Put(PrivateVersionKey, PrivateStationsVersion);
                }
            }

            // --- First-time seeding (runs only once per install) ---
            string seedKey = $"{SeedKey}_{countryCode.ToUpperInvariant()}";
            if (storage.Get(seedKey, false))
            {
                if (anySeeded)
                {
                    await SaveFavorites();
                    await SaveStationsCache(_cachedStations);
                }
                return;
            }

            if (isGermany)
            {
                // Pass 1: ARD public-radio stations matched by stable ARD coreId.
                // coreId → same FNV-1a hash as ArdAudiothekService.GenerateStationId()
                // Each entry: (coreId, display label for comment only)
                (string CoreId, string Label)[] ardDefaults =
                [
                    ("urn:ard:permanent-livestream:52ab46cdf0baac57",  "1LIVE"),
                    ("urn:ard:permanent-livestream:8b939df5fa39be0b",  "WDR 2"),
                    ("urn:ard:permanent-livestream:0fa94ef0c09df1df",  "WDR 5"),
                    ("urn:ard:permanent-livestream:f54ba081d852129a",  "WDR 4 Rheinland"),
                    ("urn:ard:permanent-livestream:8354f410521b7ea8",  "Bayern 1"),
                    ("urn:ard:permanent-livestream:e868c2d1ca1a735d",  "Bayern 3"),
                    ("urn:ard:permanent-livestream:fcd7ffb2396f6fbd",  "SWR3"),
                    ("urn:ard:permanent-livestream:c2656164ae0f6745",  "SWR1 BW"),
                    ("urn:ard:permanent-livestream:46e18472bad358fe",  "NDR 2"),
                    ("urn:ard:permanent-livestream:e98adaf7509fbeb7",  "NDR 1 Welle Nord"),
                    ("urn:ard:permanent-livestream:1e32c42a0fb482b5",  "hr3"),
                    ("urn:ard:permanent-livestream:02c8711701430a34",  "hr1"),
                    ("urn:ard:permanent-livestream:4ce6861c20c7af36",  "MDR JUMP"),
                    ("urn:ard:permanent-livestream:b10db8e5de2aab87",  "radioeins"),
                    ("urn:ard:permanent-livestream:a081291373972e5a",  "Bremen Vier"),
                    ("urn:ard:permanent-livestream:0eb08467930ac916",  "Deutschlandfunk"),
                    ("urn:ard:permanent-livestream:852d5b4d3a03126f",  "Deutschlandfunk Nova"),
                    ("urn:ard:permanent-livestream:f342bfa63207cc0b",  "NDR Kultur"),
                ];

                foreach (var (coreId, _) in ardDefaults)
                {
                    int id = GenerateArdStationId(coreId);
                    var station = _cachedStations.Find(s => s.ID == id);
                    if (station is not null) ardMatched++;

                    if (station is null || station.Favorite)
                        continue;

                    station.Favorite = true;
                    if (!_favorites.Exists(f => f.StationId == station.ID))
                    {
                        _favorites.Add(new RadioBrowserFavorite
                        {
                            StationId = station.ID,
                            Label = station.Label,
                            Description = station.Description,
                            IconLink = station.IconLink,
                            StreamLink = station.StreamLink,
                            CountryCode = countryCode
                        });
                        anySeeded = true;
                    }
                }

                // Pass 2: hardcoded private German stations (always seeded for DE)
                foreach (var priv in GetHardcodedPrivateGermanStations())
                {
                    var station = _cachedStations.Find(s => s.ID == priv.ID);
                    if (station is not null) privateMatched++;
                    if (station is null || station.Favorite)
                        continue;

                    station.Favorite = true;
                    if (!_favorites.Exists(f => f.StationId == station.ID))
                    {
                        _favorites.Add(new RadioBrowserFavorite
                        {
                            StationId = station.ID,
                            Label = station.Label,
                            Description = station.Description,
                            IconLink = station.IconLink,
                            StreamLink = station.StreamLink,
                            CountryCode = countryCode
                        });
                        anySeeded = true;
                    }
                }
            }
            else
            {
                // Other countries: top 16 by votes from radio-browser.info
                int seeded = 0;
                foreach (var apiStation in apiStations)
                {
                    if (seeded >= SeedCount)
                        break;

                    int id = GenerateStationId(apiStation.StationUuid);
                    var station = _cachedStations.Find(s => s.ID == id);

                    if (station is null || station.Favorite)
                        continue;

                    station.Favorite = true;
                    if (!_favorites.Exists(f => f.StationId == station.ID))
                    {
                        _favorites.Add(new RadioBrowserFavorite
                        {
                            StationId = station.ID,
                            Label = station.Label,
                            Description = station.Description,
                            IconLink = station.IconLink,
                            StreamLink = station.StreamLink,
                            CountryCode = countryCode
                        });
                        anySeeded = true;
                        seeded++;
                    }
                }
            }

            if (anySeeded)
                await SaveFavorites();

            // Only mark as done when every enabled source actually delivered its default
            // stations; otherwise retry on the next refresh (existing favorites stay untouched).
            bool complete = isGermany
                ? (!IsArdEnabled() || ardMatched > 0) && (!IsPrivateStationsEnabled() || privateMatched > 0)
                : apiStations.Count > 0;
            if (complete)
                storage.Put(seedKey, true);
        }
        catch (Exception ex)
        {
            LogError("SeedDefaultFavoritesAsync", ex);
        }
    }

    /// <summary>
    /// Syncs the favorite state from the persisted _favorites list onto _cachedStations.
    /// Required after loading from cache because the cache may have been saved before
    /// favorites were toggled.
    /// </summary>
    private static void ApplyFavoritesToCache()
    {
        if (_favorites.Count == 0) return;

        var favoriteIds = new HashSet<int>(_favorites.Select(f => f.StationId));
        foreach (var station in _cachedStations)
        {
            station.Favorite = favoriteIds.Contains(station.ID);
        }
    }

    /// <summary>
    /// Computes the station ID for an ARD coreId using the same FNV-1a hash as
    /// ArdAudiothekService.GenerateStationId(), so IDs match the cached stations.
    /// </summary>
    private static int GenerateArdStationId(string coreId)
    {
        if (string.IsNullOrEmpty(coreId)) return ArdStationIdBase;
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in coreId)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return ArdStationIdBase + (int)(hash % 1_000_000);
        }
    }

    /// <summary>
    /// Tries to find a cached station by matching a search name against the raw API station
    /// names (before CleanStationName is applied). Used for private-station seeding where
    /// the radio-browser label may differ from the display name (e.g. "ANTENNE BAYERN").
    /// </summary>
    private static MediaStation? FindStationByApiName(string name, string normalizedSearch, List<RadioBrowserApiStation> apiStations)
    {
        foreach (var api in apiStations)
        {
            string apiName = api.Name?.Trim() ?? "";
            if (string.IsNullOrEmpty(apiName)) continue;

            bool match =
                string.Equals(apiName, name, StringComparison.OrdinalIgnoreCase) ||
                apiName.StartsWith(name, StringComparison.OrdinalIgnoreCase) ||
                NormalizeName(apiName) == normalizedSearch;

            if (!match) continue;

            int id = GenerateStationId(api.StationUuid);
            return _cachedStations.Find(s => s.ID == id);
        }
        return null;
    }

    /// <summary>
    /// Returns a stable ID for a hardcoded private German station key (e.g. station name).
    /// Uses PrivateStationIdBase to avoid collisions with ARD and radio-browser IDs.
    /// </summary>
    private static int GeneratePrivateStationId(string key)
    {
        if (string.IsNullOrEmpty(key)) return PrivateStationIdBase;
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in key)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return PrivateStationIdBase + (int)(hash % 1_000_000);
        }
    }

    /// <summary>
    /// Returns the hardcoded list of private German radio stations that are always
    /// added for Germany (DE), independent of radio-browser.info availability.
    /// </summary>
    private static List<MediaStation> GetHardcodedPrivateGermanStations()
    {
        var today = DateTime.Now.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        (string Name, string Stream, string Logo)[] entries =
        [
            ("Antenne Bayern", "https://stream.antenne.de/antenne/stream/mp3", "https://www.antenne.de/logos/station-antenne-bayern/apple-touch-icon.png"),
            ("Antenne NRW", "https://stream.antenne.de/antenne-nrw/stream/mp3", "https://upload.wikimedia.org/wikipedia/commons/thumb/8/82/Antenne_NRW_Logo_2025.svg/960px-Antenne_NRW_Logo_2025.svg.png"),
            ("Radio Hamburg", "https://frontend.streamonkey.net/rhh-1036?aggregator=linkradiohamburgde", "https://www.radiohamburg.de/assets/icons/apple-touch-icon.png"),
            ("RPR1 Pfalz", "https://streams.rpr1.de/rpr-kaiserslautern-128-mp3", "https://image.atsw.de/atsw/production/2025-10/1200x1200pxl_cover.jpg?width=360&height=360"),
            ("Energy Bremen", "https://stream.ffn.de/energybremen/mp3-192/livestream.mp3", "https://www.energy.de/themes/nrj_energy/assets/images/app-icon-image.webp"),
            ("bigFM",  "https://stream.bigfm.de/deutschland/mp3-128/radio-browser", "https://image.atsw.de/atsw/production/2024-12/600x600_px.jpg"),
            ("Radio Berg", "https://stream.lokalradio.nrw/444z6tb", "https://upload.wikimedia.org/wikipedia/commons/thumb/9/94/Radio_Berg_Logo_2023.svg/960px-Radio_Berg_Logo_2023.svg.png"),
            ("Radio Bonn/Rhein-Sieg", "https://rbrs-live.cast.addradio.de/rbrs/live/mp3/high", "https://upload.wikimedia.org/wikipedia/commons/thumb/2/2f/Radio_Bonn_Rhein-Sieg_Logo.svg/960px-Radio_Bonn_Rhein-Sieg_Logo.svg.png"),
            ("Radio Erft", "https://radioerft--di--nacs-ais-lgc--04--cdn.cast.addradio.de/radioerft/live/mp3/high", "https://upload.wikimedia.org/wikipedia/commons/thumb/6/66/Radio_Erft_Logo.svg/960px-Radio_Erft_Logo.svg.png"),
            ("Radio Euskirchen", "https://radioeuskirchen--di--nacs-ais-lgc--04--cdn.cast.addradio.de/radioeuskirchen/live/mp3/high", "https://upload.wikimedia.org/wikipedia/commons/thumb/3/33/Radio_Euskirchen_Logo.svg/960px-Radio_Euskirchen_Logo.svg.png"),
            ("Radio Köln", "https://radiokoeln--di--nacs-ais-lgc--07--cdn.cast.addradio.de/radiokoeln/live/mp3/high", "https://upload.wikimedia.org/wikipedia/commons/thumb/c/c1/Radio_K%C3%B6ln_Logo_2023.svg/960px-Radio_K%C3%B6ln_Logo_2023.svg.png"),
            ("Radio Leverkusen", "https://radioleverkusen--di--nacs-ais-lgc--04--cdn.cast.addradio.de/radioleverkusen/live/mp3/high", "https://upload.wikimedia.org/wikipedia/commons/thumb/7/72/Radio_Leverkusen_Logo.svg/960px-Radio_Leverkusen_Logo.svg.png"),
            ("Radio Rur", "https://stream.lokalradio.nrw/444z7wm", "https://upload.wikimedia.org/wikipedia/commons/thumb/4/4f/Radio_Rur_Logo.svg/960px-Radio_Rur_Logo.svg.png"),
            ("Südtirol 1", "https://stream.suedtirol1.it/live/aac-64/app/", "https://www.suedtirol1.it/favicon.ico"),
        ];

        var stations = new List<MediaStation>(entries.Length);
        int pos = 0;
        foreach (var (name, stream, logo) in entries)
        {
            int id = GeneratePrivateStationId(name);
            stations.Add(new MediaStation(
                id, name, "", "radio", "", logo, stream, stream,
                today, pos, pos, false, false, pos, pos, true, 0, 0, false));
            pos++;
        }
        return stations;
    }

    /// <summary>
    /// Gets all radio-browser stations (current country + favorites from other countries).
    /// Filters out stations whose source (RadioBrowser / ARD) is currently disabled,
    /// so toggling a source off hides its stations immediately without a refresh.
    /// </summary>
    public static List<MediaStation> GetStations()
    {
        try
        {
            bool radioBrowserEnabled = IsEnabled();
            bool ardEnabled = IsArdEnabled();

            return [.. _cachedStations.Where(s => IsStationFromEnabledSource(s, radioBrowserEnabled, ardEnabled))];
        }
        catch (Exception ex)
        {
            LogError("GetStations", ex);
            return [];
        }
    }

    /// <summary>
    /// Persists the current usage counters (Calls) of the cached radio stations to the
    /// stations cache file so the "frequently played" list survives app/data reloads.
    /// The in-memory MediaStation instances are shared with DataPoolMedia, so their Calls
    /// values are already up to date; this only writes them back to disk.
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

    /// <summary>
    /// Clears all favorites from the cache and persisted file.
    /// </summary>
    public static async Task ClearAllFavorites()
    {
        try
        {
            foreach (var station in _cachedStations)
            {
                station.Favorite = false;
            }

            _favorites.Clear();
            await SaveFavorites();
        }
        catch (Exception ex)
        {
            LogError("ClearAllFavorites", ex);
        }
    }

    /// <summary>
    /// Clears all favorites and re-seeds the default favorites of the selected country.
    /// </summary>
    public static async Task<bool> ResetFavoritesToDefault()
    {
        await ClearAllFavorites();
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put($"DefaultFavoritesSeeded_{GetSelectedCountryCode().ToUpperInvariant()}", false);
        }
        catch (Exception ex) { LogError("ResetFavoritesToDefault", ex); }
        return await RefreshStations();
    }

    /// <summary>
    /// Returns true if favorites from countries other than the given one exist.
    /// </summary>
    public static bool HasForeignFavorites(string countryCode)
        => _favorites.Exists(f => !string.Equals(f.CountryCode, countryCode, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Removes all favorites that do not belong to the given country.
    /// </summary>
    public static async Task RemoveForeignFavorites(string countryCode)
    {
        try
        {
            var removedCountries = _favorites
                .Where(f => !string.Equals(f.CountryCode, countryCode, StringComparison.OrdinalIgnoreCase))
                .Select(f => f.CountryCode)
                .Where(c => !string.IsNullOrEmpty(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            _favorites.RemoveAll(f => !string.Equals(f.CountryCode, countryCode, StringComparison.OrdinalIgnoreCase));
            var keptIds = _favorites.Select(f => f.StationId).ToHashSet();
            _cachedStations = [.. _cachedStations.Where(s => !s.Favorite || keptIds.Contains(s.ID))];
            await SaveFavorites();

            // Allow default favorites to be seeded again when returning to a removed country
            var storage = new SimpleStorage(SettingsStorageGroup);
            foreach (var removed in removedCountries)
                storage.Put($"DefaultFavoritesSeeded_{removed!.ToUpperInvariant()}", false);
        }
        catch (Exception ex)
        {
            LogError("RemoveForeignFavorites", ex);
        }
    }

    /// <summary>
    /// Marks a station as favorite. Favorites persist across country changes.
    /// </summary>
    public static async Task SetFavorite(int stationId, bool isFavorite)
    {
        try
        {
            var station = _cachedStations.Find(s => s.ID == stationId);
            if (station is null) return;

            station.Favorite = isFavorite;

            if (isFavorite)
            {
                if (!_favorites.Exists(f => f.StationId == stationId))
                {
                    _favorites.Add(new RadioBrowserFavorite
                    {
                        StationId = stationId,
                        Label = station.Label,
                        Description = station.Description,
                        IconLink = station.IconLink,
                        StreamLink = station.StreamLink,
                        CountryCode = GetStationCountryCode(stationId)
                    });
                }
            }
            else
            {
                _favorites.RemoveAll(f => f.StationId == stationId);
            }

            await SaveFavorites();
        }
        catch (Exception ex)
        {
            LogError("SetFavorite", ex);
        }
    }

    /// <summary>
    /// Gets the list of available countries from the API.
    /// </summary>
    public static async Task<List<RadioBrowserCountry>> GetCountries()
    {
        try
        {
            string json = await GetApiJsonAsync("countries");
            var countries = JsonSerializer.Deserialize<List<RadioBrowserCountry>>(json, _jsonOptions);
            return countries?
                .Where(c => !string.IsNullOrEmpty(c.Name) && c.StationCount > 0)
                .OrderBy(c => c.Name)
                .ToList() ?? [];
        }
        catch (Exception ex)
        {
            LogError("GetCountries", ex);
            return [];
        }
    }

    /// <summary>
    /// Gets or sets whether the radio-browser source is enabled.
    /// Default: false for Germany (DE, ARD + private stations are preferred), true otherwise.
    /// </summary>
    public static bool IsEnabled()
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            bool isGermany = GetSelectedCountryCode().Equals("DE", StringComparison.OrdinalIgnoreCase);
            return storage.Get("Enabled", !isGermany);
        }
        catch { return false; }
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

    /// <summary>
    /// Gets whether the ARD Audiothek source is enabled.
    /// Only available when Germany (DE) is the selected country. Default: true for DE.
    /// </summary>
    public static bool IsArdEnabled()
    {
        try
        {
            if (!GetSelectedCountryCode().Equals("DE", StringComparison.OrdinalIgnoreCase))
                return false;

            var storage = new SimpleStorage(SettingsStorageGroup);
            return storage.Get("ArdEnabled", true);
        }
        catch { return false; }
    }

    public static void SetArdEnabled(bool enabled)
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put("ArdEnabled", enabled);
        }
        catch (Exception ex) { LogError("SetArdEnabled", ex); }
    }

    /// <summary>
    /// Gets whether the hardcoded private German top stations are enabled.
    /// Only available when Germany (DE) is the selected country. Default: true for DE.
    /// </summary>
    public static bool IsPrivateStationsEnabled()
    {
        try
        {
            if (!GetSelectedCountryCode().Equals("DE", StringComparison.OrdinalIgnoreCase))
                return false;

            var storage = new SimpleStorage(SettingsStorageGroup);
            return storage.Get("PrivateStationsEnabled", true);
        }
        catch { return false; }
    }

    public static void SetPrivateStationsEnabled(bool enabled)
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put("PrivateStationsEnabled", enabled);
        }
        catch (Exception ex) { LogError("SetPrivateStationsEnabled", ex); }
    }


    /// <summary>
    /// Gets the selected country code from user settings.
    /// </summary>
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
                // Drop the old country's stations immediately (favorites stay) so the UI
                // does not show the previous list while the new one is being loaded.
                _cachedStations = [.. _cachedStations.Where(s => s.Favorite)];
                _ = DataPoolMedia.Init(forceInit: true);
            }
        }
        catch (Exception ex) { LogError("SetSelectedCountryCode", ex); }
    }

    /// <summary>
    /// Gets the maximum number of stations to fetch per country.
    /// </summary>
    public static int GetMaxStations()
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            return storage.Get("MaxStations", DefaultMaxStationsPerCountry);
        }
        catch { return DefaultMaxStationsPerCountry; }
    }

    public static void SetMaxStations(int maxStations)
    {
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put("MaxStations", Math.Clamp(maxStations, 10, 1000));
        }
        catch (Exception ex) { LogError("SetMaxStations", ex); }
    }

    /// <summary>
    /// Forces a refresh of stations for the current country. Returns false when no station
    /// source delivered data (the previous list is kept). On success the media pool is
    /// reloaded so open media pages show the new stations immediately.
    /// </summary>
    public static async Task<bool> RefreshStations()
    {
        _lastRefreshSucceeded = false;
        await Init(forceRefresh: true);
        if (_lastRefreshSucceeded)
            _ = DataPoolMedia.Init(forceInit: true);
        return _lastRefreshSucceeded;
    }

    private static bool _lastRefreshSucceeded;

    /// <summary>
    /// Searches radio-browser.info for stations matching a query (country-independent).
    /// Returns up to 50 results sorted by votes.
    /// </summary>
    public static async Task<List<RadioBrowserApiStation>> SearchStations(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];

        try
        {
            string encoded = Uri.EscapeDataString(query.Trim());
            string json = await GetApiJsonAsync($"stations/byname/{encoded}?order=votes&reverse=true&limit=50&hidebroken=true");
            return JsonSerializer.Deserialize<List<RadioBrowserApiStation>>(json, _jsonOptions) ?? [];
        }
        catch (Exception ex)
        {
            LogError("SearchStations", ex);
            return [];
        }
    }

    /// <summary>
    /// Adds a radio-browser.info station to the cached stations as a favorite and persists it.
    /// </summary>
    public static async Task AddStationAsFavorite(RadioBrowserApiStation apiStation)
    {
        await _loadLock.WaitAsync();
        try
        {
            int id = GenerateStationId(apiStation.StationUuid);

            // Skip if already present
            if (_cachedStations.Exists(s => s.ID == id))
            {
                // Just mark as favorite if not already
                var existing = _cachedStations.Find(s => s.ID == id);
                if (existing is not null && !existing.Favorite)
                {
                    existing.Favorite = true;
                }
            }
            else
            {
                var station = ConvertToMediaStation(apiStation, id, isFavorite: true);
                _cachedStations.Insert(0, station);
            }

            // Persist as favorite
            if (!_favorites.Exists(f => f.StationId == id))
            {
                string streamUrl = !string.IsNullOrEmpty(apiStation.UrlResolved) ? apiStation.UrlResolved : apiStation.Url;
                string favicon = apiStation.Favicon ?? "";
                if (favicon.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ||
                    favicon.Contains(".svg?", StringComparison.OrdinalIgnoreCase))
                {
                    favicon = "";
                }

                _favorites.Add(new RadioBrowserFavorite
                {
                    StationId = id,
                    Label = CleanStationName(apiStation.Name),
                    Description = BuildTagDescription(apiStation.Tags),
                    IconLink = favicon,
                    StreamLink = streamUrl,
                    CountryCode = apiStation.CountryCode ?? ""
                });
            }

            await SaveFavorites();
            await SaveStationsCache(_cachedStations);
        }
        catch (Exception ex)
        {
            LogError("AddStationAsFavorite", ex);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    /// <summary>
    /// Applies enabled-source filters: ensures hardcoded private stations are always in the
    /// cache (GetStations() handles visibility filtering live), and prunes live-radio/ARD
    /// stations from the cache when those sources are disabled.
    /// </summary>
    public static async Task ApplyEnabledSourceFilters()
    {
        await _loadLock.WaitAsync();
        try
        {
            bool radioBrowserEnabled = IsEnabled();
            bool ardEnabled = IsArdEnabled();

            // Always keep hardcoded private stations in the cache for Germany —
            // GetStations() filters them based on IsPrivateStationsEnabled().
            if (GetSelectedCountryCode().Equals("DE", StringComparison.OrdinalIgnoreCase))
            {
                var hardcoded = GetHardcodedPrivateGermanStations();
                var existingIds = new HashSet<int>(_cachedStations.Select(s => s.ID));
                bool added = false;
                foreach (var station in hardcoded)
                {
                    if (!existingIds.Contains(station.ID))
                    {
                        _cachedStations.Add(station);
                        _privateStationIds.Add(station.ID);
                        added = true;
                    }
                }
                if (added)
                {
                    ApplyFavoritesToCache();
                    await SaveStationsCache(_cachedStations);
                }
            }

            // Prune only non-private stations whose source is now disabled
            int before = _cachedStations.Count;
            _cachedStations = [.. _cachedStations.Where(s =>
                _privateStationIds.Contains(s.ID) ||
                IsStationFromEnabledSource(s, radioBrowserEnabled, ardEnabled))];

            if (_cachedStations.Count != before)
            {
                await SaveStationsCache(_cachedStations);
            }
        }
        catch (Exception ex)
        {
            LogError("ApplyEnabledSourceFilters", ex);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    /// <summary>
    /// Clears all cached stations, favorites, and resets the last refresh time.
    /// Keeps _isInitialized = true so that the next Init() call does not
    /// automatically re-fetch — the user can change settings (e.g. country)
    /// first and then manually trigger a refresh.
    /// </summary>
    public static async Task ClearAllStations()
    {
        await _loadLock.WaitAsync();
        try
        {
            _cachedStations.Clear();
            _favorites.Clear();
            _ardStationIds.Clear();
            _privateStationIds.Clear();
            _suppressAutoRefresh = true;

            string stationsPath = GetFilePath(StationsCacheFileName);
            if (File.Exists(stationsPath))
                File.Delete(stationsPath);

            string favoritesPath = GetFilePath(FavoritesFileName);
            if (File.Exists(favoritesPath))
                File.Delete(favoritesPath);

            string ardIdsPath = GetFilePath(ArdIdsFileName);
            if (File.Exists(ardIdsPath))
                File.Delete(ardIdsPath);

            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put("LastRefresh", DateTime.MinValue);
            storage.Put("SuppressAutoRefresh", true);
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

    private static bool IsAutoRefreshSuppressed()
    {
        if (_suppressAutoRefresh) return true;
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            bool persisted = storage.Get("SuppressAutoRefresh", false);
            if (persisted) _suppressAutoRefresh = true;
            return persisted;
        }
        catch { return false; }
    }

    private static void ClearSuppressAutoRefresh()
    {
        _suppressAutoRefresh = false;
        try
        {
            var storage = new SimpleStorage(SettingsStorageGroup);
            storage.Put("SuppressAutoRefresh", false);
        }
        catch (Exception ex) { LogError("ClearSuppressAutoRefresh", ex); }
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

    private static async Task<List<RadioBrowserApiStation>> FetchStationsFromApi(string countryCode)
    {
        try
        {
            string json = await GetApiJsonAsync($"stations/bycountrycodeexact/{countryCode}?order=votes&reverse=true&limit={GetMaxStations()}&hidebroken=true");
            return JsonSerializer.Deserialize<List<RadioBrowserApiStation>>(json, _jsonOptions) ?? [];
        }
        catch (Exception ex)
        {
            LogError("FetchStationsFromApi", ex);
            return [];
        }
    }

    private static async Task<string> GetApiJsonAsync(string path)
    {
        string server = _apiServer ??= await PickApiServerAsync();
        try
        {
            return await _httpClient.GetStringAsync($"https://{server}/json/{path}");
        }
        catch
        {
            _apiServer = null; // pick again on the next request
            throw;
        }
    }

    // radio-browser asks clients not to hardcode a server but to pick a random one
    private static async Task<string> PickApiServerAsync()
    {
        try
        {
            string json = await _httpClient.GetStringAsync($"https://{ApiDiscoveryHost}/json/servers");
            using var doc = JsonDocument.Parse(json);
            string[] servers = [.. doc.RootElement.EnumerateArray()
                .Select(e => e.GetProperty("name").GetString() ?? "")
                .Where(n => n.Length > 0)
                .Distinct()];
            if (servers.Length > 0)
                return servers[Random.Shared.Next(servers.Length)];
        }
        catch (Exception ex)
        {
            LogError("PickApiServerAsync", ex);
        }
        return ApiDiscoveryHost;
    }

    /// <summary>
    /// Normalizes a station name for duplicate comparison by removing whitespace,
    /// hyphens, dots and converting to lowercase. E.g. "NDR 2" and "NDR2" both become "ndr2".
    /// </summary>
    private static string NormalizeName(string name)
        => name.Replace(" ", "", StringComparison.Ordinal)
               .Replace("-", "", StringComparison.Ordinal)
               .Replace(".", "", StringComparison.Ordinal)
               .ToLowerInvariant();

    /// <summary>
    /// Checks whether a radio-browser station name matches any already-added ARD station.
    /// Handles exact match, normalized match ("NDR2" = "NDR 2"), and prefix match
    /// for regional variants ("WDR 2 Rheinland" matches ARD "WDR 2").
    /// </summary>
    private static bool IsDuplicateName(string cleanedName, HashSet<string> addedNames, HashSet<string> addedNormalized)
    {
        if (string.IsNullOrEmpty(cleanedName))
            return false;

        // Exact case-insensitive match
        if (addedNames.Contains(cleanedName))
            return true;

        // Normalized match: "NDR2" matches "NDR 2", "radioeins" matches "Radio Eins"
        string normalized = NormalizeName(cleanedName);
        if (addedNormalized.Contains(normalized))
            return true;

        // Prefix match: radio-browser "WDR 2 Rheinland" starts with ARD "WDR 2"
        // Only match if the ARD name is a word boundary (next char is space, digit transition, or end)
        foreach (var existing in addedNames)
        {
            if (existing.Length < 3) continue;

            if (cleanedName.StartsWith(existing, StringComparison.OrdinalIgnoreCase) &&
                cleanedName.Length > existing.Length &&
                cleanedName[existing.Length] == ' ')
                return true;
        }

        return false;
    }

    /// <summary>
    /// Merges stations from ARD Audiothek, radio-browser.info API, and cross-country favorites
    /// into a single deduplicated list. ARD stations take priority, duplicates from radio-browser
    /// are skipped by normalized name match, prefix match, or stream URL match.
    /// </summary>
    private static List<MediaStation> MergeStationSources(List<RadioBrowserApiStation> apiStations, string currentCountryCode, List<MediaStation> ardStations = null!)
    {
        ardStations ??= [];
        var result = new List<MediaStation>();
        var addedIds = new HashSet<int>();
        var addedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var addedNormalized = new HashSet<string>(StringComparer.Ordinal);
        var addedStreamUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Add ARD Audiothek stations first (high-quality, verified streams with logos)
        foreach (var station in ardStations)
        {
            if (addedIds.Add(station.ID))
            {
                string name = station.Label?.Trim() ?? "";
                if (!string.IsNullOrEmpty(name))
                {
                    addedNames.Add(name);
                    addedNormalized.Add(NormalizeName(name));
                }
                string description = station.Description?.Trim() ?? "";
                if (!string.IsNullOrEmpty(description) && !string.Equals(name, description, StringComparison.OrdinalIgnoreCase))
                {
                    addedNames.Add(description);
                    addedNormalized.Add(NormalizeName(description));

                    // Also add full "Label Description" combined form for regional variants
                    // e.g. ARD "NDR 1 Welle Nord" + description "Kiel" → normalized "ndr1wellenordkiel"
                    // and "NDR 1 Welle Nord Kiel" from radio-browser
                    string combined = $"{name} {description}";
                    addedNames.Add(combined);
                    addedNormalized.Add(NormalizeName(combined));
                }
                if (!string.IsNullOrEmpty(station.StreamLink))
                {
                    addedStreamUrls.Add(station.StreamLink);
                }
                bool isFavorite = _favorites.Exists(f => f.StationId == station.ID);
                if (isFavorite && !station.Favorite)
                {
                    result.Add(new MediaStation(
                        station.ID, station.Label ?? string.Empty, station.Description ?? "", station.Category,
                        station.Icon, station.IconLink, station.StreamLink, station.MediaLink,
                        station.MediaLinkLastCheck, station.SortPosition, station.SortPositionDefault,
                        true, station.FavoriteDefault, station.FavoriteSortPosition,
                        station.FavoriteSortPositionDefault, station.FavoriteButtonShow,
                        station.Calls, station.RepeatMode, false));
                }
                else
                {
                    result.Add(station);
                }
            }
        }

        // Add cross-country favorites right after ARD stations so they appear at the top
        foreach (var fav in _favorites)
        {
            if (addedIds.Contains(fav.StationId))
                continue;

            // Skip if same stream URL already present (e.g. ARD replaced a radio-browser favorite)
            if (!string.IsNullOrEmpty(fav.StreamLink) && addedStreamUrls.Contains(fav.StreamLink))
                continue;

            // Skip if same name already present (exact, normalized, or prefix)
            string favName = fav.Label?.Trim() ?? "";
            if (IsDuplicateName(favName, addedNames, addedNormalized))
                continue;

            // Only add here if it's from a different country (current-country favorites
            // will be added below from the apiStations list with full metadata)
            if (string.Equals(fav.CountryCode, currentCountryCode, StringComparison.OrdinalIgnoreCase))
                continue;

            addedIds.Add(fav.StationId);
            if (!string.IsNullOrEmpty(fav.StreamLink))
                addedStreamUrls.Add(fav.StreamLink);
            if (!string.IsNullOrEmpty(favName))
            {
                addedNames.Add(favName);
                addedNormalized.Add(NormalizeName(favName));
            }

            result.Add(new MediaStation(
                fav.StationId,
                fav.Label ?? "",
                fav.Description ?? "",
                "radio",
                "",
                fav.IconLink,
                fav.StreamLink,
                fav.StreamLink,
                DateTime.Now.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                result.Count,
                result.Count,
                true,
                false,
                result.Count,
                result.Count,
                true,
                0,
                0,
                false
            ));
        }

        // Add current country stations from radio-browser (already sorted by votes descending - keep first per name)
        foreach (var apiStation in apiStations)
        {
            int id = GenerateStationId(apiStation.StationUuid);
            string cleanedName = CleanStationName(apiStation.Name);
            string streamUrl = !string.IsNullOrEmpty(apiStation.UrlResolved) ? apiStation.UrlResolved : apiStation.Url;

            // Skip if stream URL already known (same stream from ARD or earlier radio-browser entry)
            if (!string.IsNullOrEmpty(streamUrl) && !addedStreamUrls.Add(streamUrl))
                continue;

            // Skip if name matches an existing station (exact, normalized, or prefix)
            if (IsDuplicateName(cleanedName, addedNames, addedNormalized))
                continue;

            if (addedIds.Add(id))
            {
                if (!string.IsNullOrEmpty(cleanedName))
                {
                    addedNames.Add(cleanedName);
                    addedNormalized.Add(NormalizeName(cleanedName));
                }
                bool isFavorite = _favorites.Exists(f => f.StationId == id);
                result.Add(ConvertToMediaStation(apiStation, id, isFavorite));
            }
        }

        // Add remaining favorites whose source station was deduplicated (same country, but removed by name/URL match)
        foreach (var fav in _favorites)
        {
            if (addedIds.Contains(fav.StationId))
                continue;

            if (!string.IsNullOrEmpty(fav.StreamLink) && addedStreamUrls.Contains(fav.StreamLink))
                continue;

            string favName = fav.Label?.Trim() ?? "";
            if (IsDuplicateName(favName, addedNames, addedNormalized))
                continue;

            addedIds.Add(fav.StationId);
            if (!string.IsNullOrEmpty(fav.StreamLink))
                addedStreamUrls.Add(fav.StreamLink);
            if (!string.IsNullOrEmpty(favName))
            {
                addedNames.Add(favName);
                addedNormalized.Add(NormalizeName(favName));
            }

            result.Add(new MediaStation(
                fav.StationId,
                fav.Label ?? "",
                fav.Description ?? "",
                "radio",
                "",
                fav.IconLink,
                fav.StreamLink,
                fav.StreamLink,
                DateTime.Now.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                result.Count,
                result.Count,
                true,
                false,
                result.Count,
                result.Count,
                true,
                0,
                0,
                false
            ));
        }

        // Assign incrementing sort positions based on insertion order:
        // ARD stations (added first for DE) get lower positions than RadioBrowser stations
        for (int i = 0; i < result.Count; i++)
        {
            result[i].SortPosition = i;
            result[i].FavoriteSortPosition = i;
        }

        return result;
    }

    /// <summary>
    /// Builds a clean description from radio-browser tags, normalizing synonyms
    /// to avoid redundancies like "80er und 80s".
    /// </summary>
    private static string BuildTagDescription(string? tags)
    {
        if (string.IsNullOrEmpty(tags))
            return "";

        var uniqueTags = new List<string>();
        var seenCanonical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in tags.Split(','))
        {
            var tag = raw.Trim();
            if (tag.Length == 0)
                continue;

            string canonical = TagSynonyms.TryGetValue(tag, out var mapped) ? mapped : tag;

            if (seenCanonical.Add(canonical))
            {
                // Use the canonical (nicer) form for known synonyms, original otherwise
                uniqueTags.Add(TagSynonyms.ContainsKey(tag) ? canonical : tag);
            }

            if (uniqueTags.Count >= 2)
                break;
        }

        return uniqueTags.Count switch
        {
            2 => $"{uniqueTags[0]} & {uniqueTags[1]}",
            1 => uniqueTags[0],
            _ => ""
        };
    }

    /// <summary>
    /// Cleans up radio-browser station names by removing common noise:
    /// leading '#', text after '|', and text in parentheses (often bitrate/codec info).
    /// </summary>
    private static string CleanStationName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "";

        var clean = name.TrimStart('#').Trim();

        // Cut at pipe: "Radio XY | 128kbps" -> "Radio XY"
        int pipeIndex = clean.IndexOf('|');
        if (pipeIndex > 0)
            clean = clean[..pipeIndex].Trim();

        // Remove all parenthesized segments: "Radio XY (128kbps) (DE)" -> "Radio XY"
        while (clean.IndexOf('(') is int open && open >= 0 && clean.IndexOf(')', open) is int close && close > open)
        {
            clean = string.Concat(clean.AsSpan(0, open), clean.AsSpan(close + 1)).Trim();
        }

        return clean;
    }

    private static MediaStation ConvertToMediaStation(RadioBrowserApiStation apiStation, int id, bool isFavorite)
    {
        string streamUrl = !string.IsNullOrEmpty(apiStation.UrlResolved) ? apiStation.UrlResolved : apiStation.Url;
        string description = BuildTagDescription(apiStation.Tags);
        string stationName = CleanStationName(apiStation.Name);

        // Filter out SVG favicons - not supported by Android BitmapFactory
        string favicon = apiStation.Favicon ?? "";
        if (favicon.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ||
            favicon.Contains(".svg?", StringComparison.OrdinalIgnoreCase))
        {
            favicon = "";
        }

        return new MediaStation(
            id,
            stationName,
            description,
            "radio",
            "",
            favicon,
            streamUrl ?? "",
            streamUrl ?? "",
            DateTime.Now.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture),
            0,
            0,
            isFavorite,
            false,
            0,
            0,
            true,
            0,
            0,
            false
        );
    }

    /// <summary>
    /// Generates a stable int ID from a station UUID, within the API station range.
    /// Uses FNV-1a hash because string.GetHashCode() is randomized per process in .NET 5+.
    /// </summary>
    private static int GenerateStationId(string? stationUuid)
    {
        if (string.IsNullOrEmpty(stationUuid)) return ApiStationIdBase;
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in stationUuid)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return ApiStationIdBase + (int)(hash % 1_000_000);
        }
    }

    private static string GetStationCountryCode(int stationId)
    {
        try
        {
            return GetSelectedCountryCode();
        }
        catch { return ""; }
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

    private static async Task SaveFavorites()
    {
        try
        {
            string filePath = GetFilePath(FavoritesFileName);
            string json = JsonSerializer.Serialize(_favorites, _jsonOptions);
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
                _favorites = [];
                return;
            }

            string json = await File.ReadAllTextAsync(filePath);
            _favorites = JsonSerializer.Deserialize<List<RadioBrowserFavorite>>(json, _jsonOptions) ?? [];
        }
        catch (Exception ex)
        {
            LogError("LoadFavorites", ex);
            _favorites = [];
        }
    }

    private static async Task SaveArdIds()
    {
        try
        {
            string filePath = GetFilePath(ArdIdsFileName);
            string json = JsonSerializer.Serialize(_ardStationIds.ToArray(), _jsonOptions);
            await File.WriteAllTextAsync(filePath, json);
        }
        catch (Exception ex) { LogError("SaveArdIds", ex); }
    }

    private static async Task LoadArdIds()
    {
        try
        {
            string filePath = GetFilePath(ArdIdsFileName);
            if (!File.Exists(filePath))
            {
                _ardStationIds = [];
                return;
            }

            string json = await File.ReadAllTextAsync(filePath);
            var ids = JsonSerializer.Deserialize<int[]>(json, _jsonOptions) ?? [];
            _ardStationIds = [.. ids];
        }
        catch (Exception ex)
        {
            LogError("LoadArdIds", ex);
            _ardStationIds = [];
        }
    }

    /// <summary>
    /// Determines whether a cached station belongs to a currently enabled source.
    /// ARD stations are tracked by ID set (populated during refresh and persisted),
    /// everything else is treated as RadioBrowser.
    /// </summary>
    private static bool IsStationFromEnabledSource(MediaStation station, bool radioBrowserEnabled, bool ardEnabled)
    {
        bool isArd = _ardStationIds.Contains(station.ID);
        if (isArd) return ardEnabled;
        bool isPrivate = _privateStationIds.Contains(station.ID);
        if (isPrivate) return IsPrivateStationsEnabled();
        return radioBrowserEnabled;
    }

    private static bool IsEnabledSourceMissing(bool radioBrowserEnabled, bool ardEnabled)
    {
        if (!_isInitialized) return false;
        bool hasApi = _cachedStations.Any(s => !_ardStationIds.Contains(s.ID) && !_privateStationIds.Contains(s.ID));
        bool hasArd = _cachedStations.Any(s => _ardStationIds.Contains(s.ID));
        bool isGermany = GetSelectedCountryCode().Equals("DE", StringComparison.OrdinalIgnoreCase);
        return (radioBrowserEnabled && !hasApi) || (isGermany && ardEnabled && !hasArd);
    }

    private static void RebuildPrivateStationIds()
    {
        var knownPrivateIds = new HashSet<int>(GetHardcodedPrivateGermanStations().Select(s => s.ID));
        _privateStationIds = [.. _cachedStations.Select(s => s.ID).Where(id => knownPrivateIds.Contains(id))];
        _ardStationIds = [.. _ardStationIds.Except(_privateStationIds)];
    }

    private static string GetFilePath(string fileName)
        => IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), fileName);

    #endregion

    #endregion

    /// <summary>
    /// Preloads favicon images for visible stations into the bitmap pool.
    /// Uses limited concurrency to avoid overwhelming network/servers.
    /// </summary>
    public static async Task PreloadFavicons(List<MediaStation> stations, CancellationToken cancellationToken = default)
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
            LogError("PreloadFavicons", ex);
        }
    }

    private static void LogError(string methodName, Exception ex)
    {
    }
}

/// <summary>
/// Represents a radio station from the radio-browser.info API.
/// </summary>
public sealed class RadioBrowserApiStation
{
    [JsonPropertyName("stationuuid")]
    public string StationUuid { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("url")]
    public string Url { get; set; } = "";

    [JsonPropertyName("url_resolved")]
    public string UrlResolved { get; set; } = "";

    [JsonPropertyName("homepage")]
    public string Homepage { get; set; } = "";

    [JsonPropertyName("favicon")]
    public string Favicon { get; set; } = "";

    [JsonPropertyName("tags")]
    public string Tags { get; set; } = "";

    [JsonPropertyName("country")]
    public string Country { get; set; } = "";

    [JsonPropertyName("countrycode")]
    public string CountryCode { get; set; } = "";

    [JsonPropertyName("state")]
    public string State { get; set; } = "";

    [JsonPropertyName("language")]
    public string Language { get; set; } = "";

    [JsonPropertyName("codec")]
    public string Codec { get; set; } = "";

    [JsonPropertyName("bitrate")]
    public int Bitrate { get; set; }

    [JsonPropertyName("votes")]
    public int Votes { get; set; }
}

/// <summary>
/// Represents a country from the radio-browser.info API.
/// </summary>
public sealed class RadioBrowserCountry
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("iso_3166_1")]
    public string CountryCode { get; set; } = "";

    [JsonPropertyName("stationcount")]
    public int StationCount { get; set; }
}

/// <summary>
/// Represents a favorited radio-browser station for persistence across country changes.
/// </summary>
public sealed class RadioBrowserFavorite
{
    public int StationId { get; set; }
    public string Label { get; set; } = "";
    public string Description { get; set; } = "";
    public string IconLink { get; set; } = "";
    public string StreamLink { get; set; } = "";
    public string CountryCode { get; set; } = "";
}
