using Android.Content;
using Android.OS;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.Session;
using Google.Common.Util.Concurrent;

namespace Launcher21.AndroidAuto;

/// <summary>
/// MediaLibraryService (Media3) for Android Auto browsing.
/// Connects to PlaybackService via MediaController so AA shows the correct
/// "now playing" state automatically, without manual state mirroring.
/// </summary>
[Service(Exported = true, Name = "de.launcher21.launcher21.RadioBrowserServiceAA", Label = "@string/aa_app_name",
    ForegroundServiceType = Android.Content.PM.ForegroundService.TypeMediaPlayback)]
[Android.App.MetaData("androidx.car.app.minCarApiLevel", Value = "1")]
[IntentFilter(["android.media.browse.MediaBrowserService"])]
[IntentFilter(["androidx.media3.session.MediaLibraryService"])]
[IntentFilter(["android.intent.action.MEDIA_BUTTON"])]
public class RadioBrowserServiceAA : MediaLibraryService
{
    private const string RootId           = "__ROOT__";
    private const string RecentRootId     = "__RECENT_ROOT__";
    private const string FavoritesId      = "__FAVORITES__";
    private const string AllStationsId    = "__ALL__";
    private const string StartId          = "__START__";
    private const string StationPrefix    = "station_";       // Alle Sender
    private const string FavStationPrefix = "favstation_";    // Favoriten
    private const string StartStationPrefix = "startstation_"; // Start (Kacheln)
    private const string ConnectingHintExtra = "de.launcher21.launcher21.CONNECTING_HINT";

    // Number of most-played stations considered when building the "Start" tiles.
    private const int    FrequentMaxCount  = 20;

    // Minimum number of tiles shown on the "Start" screen. If the frequently played
    // list has fewer entries, it is topped up from favorites and then all stations.
    private const int    StartMinCount     = 6;

    // Square logo size (px) used for browse/search station artwork.
    private const int    StationLogoSizePx = 512;

    private const string PrefsName         = "aa_prefs";
    private const string PrefLastStationId = "last_station_id";
    private const string PrefLastMediaLink = "last_media_link";

    // Custom command used to toggle the favorite state of the currently
    // playing station from the Android Auto transport bar (custom layout button).
    internal const string ToggleFavoriteAction = "de.launcher21.launcher21.TOGGLE_FAVORITE";

    // Caches the resolved (directly playable) stream URL per station ID. Radio
    // StreamLink/MediaLink values are sometimes playlist files (.m3u/.pls) which
    // ExoPlayer reads to EOF immediately (STATE_ENDED). Once resolved to the real
    // audio URL we keep it here so BuildPlayableItem can use it without re-fetching.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> ResolvedUrlCache = new();

    // Deduplicates concurrent resolutions of the same station so a burst of
    // browse/prewarm/click callbacks doesn't fire N parallel HTTP requests for
    // the same playlist file (a source of delays and flakiness).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Task<string>> ResolvingTasks = new();

    // Throttles background prewarming so opening the app (which triggers OnGetChildren
    // for every browse node) doesn't blast dozens of parallel HTTP requests at once.
    // That burst competes with the on-demand resolution of the station the user is
    // skipping to, which is what makes Prev/Next feel sluggish right after entering
    // the app. On-demand (click/skip) resolutions bypass this gate and stay fast.
    private static readonly SemaphoreSlim PrewarmGate = new(4, 4);

    // Guards against an endless recover-loop (see PlayerListener.TryRecoverWithResolvedUrl):
    // a station is only retried a limited number of times. Reset once the station
    // actually plays or the user explicitly selects it again.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, int> RecoverAttempts = new();
    private const int MaxRecoverAttempts = 2;

    // Single shared HttpClient with a short timeout. Creating a new HttpClient per
    // call leaks sockets and – without a timeout – can hang for a very long time on
    // slow/unreachable playlist hosts, which is what makes resolution feel delayed
    // and unreliable.
    private static readonly System.Net.Http.HttpClient ResolveHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(8),
    };

    // Station lists used for browsing and playback playlists. Frequent is not a
    // browse node of its own; it is the usage ranking the "Start" tiles are built from.
    internal enum StationListSource { Favorites, All, Frequent, Start }

    // Diagnostic logging tag (visible via: adb logcat -s AA_RBS)
    private const string LogTag = "AA_RBS";
    internal static void Log(string message)
    {
        try { Android.Util.Log.Info(LogTag, message); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
    internal static void LogError(string message, System.Exception ex)
    {
        try { Android.Util.Log.Error(LogTag, message + " :: " + ex); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private MediaLibrarySession? _librarySession;
    private IExoPlayer?          _exoPlayer;
    internal MediaStation?       _lastStation;

    // Delayed usage counting: only count a station as "played" once it has been
    // listened to for at least this long, so fast next/previous skipping is ignored.
    private const long           CountAfterMs = 10_000;
    private Handler?             _countHandler;
    private Java.Lang.IRunnable? _pendingCountRunnable;
    private int                  _pendingCountStationId = -1;

    // Station already counted in the current listening session, so a rebuffer or
    // pause/resume of the same station is not counted again. Reset whenever the
    // user explicitly selects/starts a station.
    private int                  _countedStationId = -1;

    // ── SharedPreferences helpers ────────────────────────────────────────────

    private void SaveLastStation(int stationId)
    {
        try
        {
            var prefs = GetSharedPreferences(PrefsName, FileCreationMode.Private);
            prefs?.Edit()
                ?.PutInt(PrefLastStationId, stationId)
                ?.Apply();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private MediaStation? LoadLastStation()
    {
        try
        {
            var prefs = GetSharedPreferences(PrefsName, FileCreationMode.Private);
            if (prefs == null) return null;
            int id = prefs.GetInt(PrefLastStationId, -1);
            if (id < 0) return null;
            return DataPoolMedia.Stations.Find(s => s.ID == id);
        }
        catch (Exception) { return null; }
    }

    // Determines which station to offer on the Android Auto home-screen resume
    // chip / mini-player. Preference order:
    //   1. the last played station (if any),
    //   2. the first favorite,
    //   3. the first "Start" tile,
    //   4. the first of all stations.
    // This guarantees the user is always offered a station to play directly –
    // even on a fresh install where nothing has been played yet – instead of
    // seeing "Zum Öffnen tippen".
    internal MediaStation? GetResumeStation()
    {
        return LoadLastStation()
            ?? GetSortedStations(StationListSource.Favorites).FirstOrDefault()
            ?? GetSortedStations(StationListSource.Start).FirstOrDefault()
            ?? GetSortedStations(StationListSource.All).FirstOrDefault();
    }

    // Marks an explicit station selection (tap, voice command, playback resumption):
    // remembers the station, starts a new usage-count session, re-enables URL
    // recovery for it and resolves its stream URL in the background if needed.
    // Returns whether the URL was already resolved. Must run on the main thread.
    internal bool BeginStationSelection(MediaStation station)
    {
        _lastStation = station;
        SaveLastStation(station.ID);
        ResetStationCountSession();
        RecoverAttempts.TryRemove(station.ID, out _);
        UpdateFavoriteCustomLayout();

        bool cached = ResolvedUrlCache.ContainsKey(station.ID);
        if (!cached)
            _ = Task.Run(() => ResolvePlayableUrlAsync(station));
        return cached;
    }

    // Playlist for the AA mini-player (resume, voice, preload): the "Start" tiles
    // with the given station as start index (inserted at the front if it is not a
    // tile), so Prev/Next cycle through the start tiles. With hintUnresolved,
    // stations whose stream URL is not resolved yet show the "Wird geladen…" hint.
    internal static (List<MediaItem> Items, int StartIndex) BuildStartPlaylist(MediaStation station, bool hintUnresolved)
    {
        var stations = GetSortedStations(StationListSource.Start);
        if (stations.All(s => s.ID != station.ID))
            stations.Insert(0, station);

        var items = new List<MediaItem>();
        int startIndex = 0;
        foreach (var s in stations)
        {
            bool hint = hintUnresolved && !ResolvedUrlCache.ContainsKey(s.ID);
            var mi = LibrarySessionCallback.BuildPlayableItem(s, connectingHint: hint);
            if (mi == null) continue;
            if (s.ID == station.ID) startIndex = items.Count;
            items.Add(mi);
        }
        return (items, startIndex);
    }

    private static Android.Runtime.JavaList<MediaItem> ToJavaList(IEnumerable<MediaItem> items)
    {
        var list = new Android.Runtime.JavaList<MediaItem>();
        foreach (var item in items)
            list.Add(item);
        return list;
    }

    // Persists the last-played station's directly-playable (resolved) stream URL,
    // so the AA home-screen resume item works across process/device restarts even
    // if the daily MediaLink resolution hasn't run or returned a raw playlist URL.
    private void SaveLastStationUrl(int stationId, string? url)
    {
        try
        {
            if (string.IsNullOrEmpty(url)) return;
            var prefs = GetSharedPreferences(PrefsName, FileCreationMode.Private);
            prefs?.Edit()
                ?.PutInt(PrefLastStationId, stationId)
                ?.PutString(PrefLastMediaLink, url)
                ?.Apply();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // Seeds the in-memory resolved-URL cache from persisted storage on startup.
    internal void SeedResolvedUrlCacheFromPrefs()
    {
        try
        {
            var prefs = GetSharedPreferences(PrefsName, FileCreationMode.Private);
            if (prefs == null) return;
            int id = prefs.GetInt(PrefLastStationId, -1);
            var url = prefs.GetString(PrefLastMediaLink, null);
            // A playlist file (.m3u/.pls) is not a resolved stream; seeding it would
            // make the station unplayable (resolution would return it from the cache).
            if (id >= 0 && !string.IsNullOrEmpty(url) && GetPlaylistType(url) == null)
                ResolvedUrlCache[id] = url!;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // Resolves a station's playlist link (.m3u/.pls/.wpl/.zpl) to the real audio
    // stream URL and caches it. For non-playlist links the value is cached as-is.
    // Reuses DataPoolMedia.ParseFirstPlaylistUrl so behavior matches the in-app player.
    internal async Task<string> ResolvePlayableUrlAsync(MediaStation station)
    {
        // Already resolved? Return immediately.
        if (ResolvedUrlCache.TryGetValue(station.ID, out var already) && !string.IsNullOrEmpty(already))
            return already;

        var raw = !string.IsNullOrEmpty(station.MediaLink) ? station.MediaLink : station.StreamLink;
        if (string.IsNullOrEmpty(raw) || raw.Length < 4) return raw ?? string.Empty;

        string? type = GetPlaylistType(raw);
        if (type == null)
        {
            ResolvedUrlCache[station.ID] = raw;
            return raw;
        }

        // Deduplicate concurrent resolutions: if another caller is already resolving
        // this station, await the same task instead of firing another HTTP request.
        var task = ResolvingTasks.GetOrAdd(station.ID, _ => ResolvePlaylistAsync(station, raw, type));
        try
        {
            return await task;
        }
        finally
        {
            ResolvingTasks.TryRemove(station.ID, out _);
        }
    }

    // Returns the playlist type for playlist-file links (.m3u/.pls/.wpl/.zpl), else null.
    private static string? GetPlaylistType(string? url)
    {
        if (string.IsNullOrEmpty(url) || url.Length < 4) return null;
        return url[^4..].ToLowerInvariant() switch
        {
            ".m3u" => "m3u",
            ".pls" => "pls",
            ".wpl" => "wpl",
            ".zpl" => "zpl",
            _ => null
        };
    }

    private static async Task<string> ResolvePlaylistAsync(MediaStation station, string raw, string type)
    {
        try
        {
            using var stream = await ResolveHttpClient.GetStreamAsync(raw);
            string first = DataPoolMedia.ParseFirstPlaylistUrl(stream, type);
            string result = string.IsNullOrEmpty(first) ? raw : first;
            ResolvedUrlCache[station.ID] = result;
            return result;
        }
        catch (Exception ex)
        {
            LogError($"ResolvePlayableUrlAsync failed for {station.Label}", ex);
            // Do NOT cache the raw playlist URL as "resolved": caching it would make
            // BuildPlayableItem hand ExoPlayer the .m3u/.pls file again (STATE_ENDED).
            // Leaving the cache empty lets a later attempt retry the resolution.
            return raw;
        }
    }


    // Persists the URL that is currently playing successfully in the player,
    // tying it to the last station. Called once playback actually starts.
    internal void PersistCurrentPlayingUrl()
    {
        try
        {
            var station = _lastStation;
            if (station == null) return;
            if (ResolvedUrlCache.TryGetValue(station.ID, out var url) && !string.IsNullOrEmpty(url))
                SaveLastStationUrl(station.ID, url);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // Schedules a usage count for the given station after CountAfterMs. It is only
    // started while the player is actually playing (see PlayerListener) and only
    // counted if that station is still playing when the timer fires, so skipping,
    // pausing, failing streams or the paused resume preload are not counted.
    internal void ScheduleStationCount(int stationId)
    {
        try
        {
            if (stationId == _countedStationId) return;
            if (_pendingCountRunnable != null && _pendingCountStationId == stationId) return;

            var looper = Looper.MainLooper ?? Looper.MyLooper();
            if (looper == null) return;

            _countHandler ??= new Handler(looper);
            CancelPendingStationCount();

            _pendingCountStationId = stationId;
            _pendingCountRunnable = new Java.Lang.Runnable(() =>
            {
                _pendingCountRunnable = null;
                _pendingCountStationId = -1;
                if (!IsStationPlaying(stationId)) return;
                _countedStationId = stationId;
                IncrementStationCalls(stationId);
            });
            _countHandler.PostDelayed(_pendingCountRunnable, CountAfterMs);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // Starts the usage timer for the station of the player's current item.
    internal void ScheduleStationCountForCurrentItem()
    {
        try
        {
            var mediaId = _exoPlayer?.CurrentMediaItem?.MediaId;
            if (string.IsNullOrEmpty(mediaId) || !mediaId.StartsWith(StationPrefix, StringComparison.Ordinal)) return;
            if (int.TryParse(mediaId[StationPrefix.Length..], out int stationId))
                ScheduleStationCount(stationId);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // Marks the start of a new listening session (explicit station selection), so
    // the selected station can be counted again even if it was counted before.
    internal void ResetStationCountSession()
    {
        _countedStationId = -1;
    }

    private bool IsStationPlaying(int stationId)
    {
        try
        {
            var player = _exoPlayer;
            if (player == null || !player.IsPlaying) return false;
            return player.CurrentMediaItem?.MediaId == StationPrefix + stationId;
        }
        catch (Exception) { return false; }
    }

    // Cancels a pending (scheduled but not yet counted) station usage count.
    internal void CancelPendingStationCount()
    {
        try
        {
            if (_pendingCountRunnable != null)
            {
                _countHandler?.RemoveCallbacks(_pendingCountRunnable);
                _pendingCountRunnable = null;
            }
            _pendingCountStationId = -1;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // Increments the per-station usage counter (shared with the in-app player)
    // and persists the change in the background. The "Start" tiles are derived
    // from this call count, so notify the browse tree afterwards to refresh them
    // live (the ranking/membership may have changed).
    internal void IncrementStationCalls(int stationId)
    {
        try
        {
            bool changed = false;
            DataPoolMedia.CallsIncrement(MediaCategory.Radio, stationId, false, ref changed);
            _ = DataPoolMedia.CheckToSave();
            try { _librarySession?.NotifyChildrenChanged(StartId, 0, null); }
            catch (Exception ex) { LogError("NotifyChildrenChanged(StartId) failed", ex); }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // Preloads the resume station (paused) with the "Start" tiles as playlist, so
    // Android Auto's mini-player shows it directly (instead of "Zum Öffnen tippen")
    // and Prev/Next work before the app is opened. Must be called on the main thread.
    private void PreloadLastStation(MediaStation? station)
    {
        try
        {
            var player = _exoPlayer;
            if (player == null || station == null) return;

            // The user may already have started a station (tap/voice/resume) while the
            // init task was still loading data or resolving URLs – never replace or
            // pause that playback.
            if (player.MediaItemCount > 0 || player.PlayWhenReady) return;

            var (items, startIndex) = BuildStartPlaylist(station, hintUnresolved: true);
            if (items.Count == 0) return;

            // WICHTIG: SetMediaItems(IList<MediaItem>, ...) marshalled aus dem
            // Media3-Binding heraus als LEERE java.util.List (playerItemCount==0
            // trotz gefüllter Liste). Daher die Items EINZELN via AddMediaItem
            // hinzufügen – das nutzt die Overload mit einem einzelnen MediaItem
            // und funktioniert zuverlässig.
            player.PlayWhenReady = false;
            foreach (var mi in items)
                player.AddMediaItem(mi);
            if (startIndex > 0 && startIndex < player.MediaItemCount)
                player.SeekTo(startIndex, 0L);
            player.Prepare();
        }
        catch (Exception ex) { LogError("PreloadLastStation failed", ex); }
    }

    // Returns radio stations for the given list source (shared ordering for browse + skip nav).
    private static List<MediaStation> GetSortedStations(StationListSource source)
    {
        var radio = DataPoolMedia.Stations
            .Where(s => string.Equals(s.Category, "radio", StringComparison.OrdinalIgnoreCase));

        return source switch
        {
            StationListSource.Favorites => radio
                .Where(s => s.Favorite)
                .OrderBy(s => s.Label, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            StationListSource.Frequent => radio
                .Where(s => s.Calls > 0)
                .OrderByDescending(s => s.Calls)
                .ThenBy(s => s.Label, StringComparer.CurrentCultureIgnoreCase)
                .Take(FrequentMaxCount)
                .ToList(),
            StationListSource.Start => GetStartStations(),
            _ => radio
                .OrderBy(s => s.Label, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
        };
    }

    // Builds the "Start" station list: frequently played stations, topped up to
    // StartMinCount from favorites and then all stations (no duplicates). Shared
    // by the browse grid and the playback playlist so Prev/Next stay consistent.
    private static List<MediaStation> GetStartStations()
    {
        var seen = new HashSet<int>();
        var start = new List<MediaStation>();

        void AddFrom(IEnumerable<MediaStation> src)
        {
            foreach (var station in src)
            {
                if (start.Count >= StartMinCount) break;
                if (seen.Add(station.ID))
                    start.Add(station);
            }
        }

        AddFrom(GetSortedStations(StationListSource.Frequent));
        if (start.Count < StartMinCount)
            AddFrom(GetDayShuffled(GetSortedStations(StationListSource.Favorites)));
        if (start.Count < StartMinCount)
            AddFrom(GetDayShuffled(GetSortedStations(StationListSource.All)));

        return start;
    }

    // Returns the given stations in a random but day-stable order. Using a seed
    // derived from the current date keeps the "Start" fill-up stations constant
    // throughout the day (no flicker on repeated browsing, consistent Prev/Next),
    // while still rotating the selection daily for variety.
    private static List<MediaStation> GetDayShuffled(List<MediaStation> stations)
    {
        var shuffled = new List<MediaStation>(stations);
        int seed = DateTime.Now.Year * 10000 + DateTime.Now.Month * 100 + DateTime.Now.Day;
        var rng = new Random(seed);

        // Fisher-Yates shuffle for an unbiased, deterministic order.
        for (int i = shuffled.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
        }

        return shuffled;
    }

    // ── Lifecycle ────────────────────────────────────────────────────────────

    // Builds a LoadControl tuned for a fast first playback / station switch. The
    // default ExoPlayer LoadControl waits for ~2.5s of audio (bufferForPlaybackMs)
    // before it starts playing, which is the main reason the first station change
    // after entering the app feels sluggish – the URL is already resolved, but the
    // player still buffers before it emits sound. Lowering bufferForPlaybackMs to
    // ~1s (and the after-rebuffer value likewise) starts audio noticeably sooner
    // while keeping enough total buffer (min/max) to stay robust against dropouts.
    private static ILoadControl BuildFastStartLoadControl()
    {
        return new DefaultLoadControl.Builder()
            .SetBufferDurationsMs(
                DefaultLoadControl.DefaultMinBufferMs,
                DefaultLoadControl.DefaultMaxBufferMs,
                /* bufferForPlaybackMs */ 1000,
                /* bufferForPlaybackAfterRebufferMs */ 1000)!
            .Build();
    }

    public override void OnCreate()
    {
        base.OnCreate();

        try
        {
            // Build a dedicated ExoPlayer
            var audioAttrs = new AndroidX.Media3.Common.AudioAttributes.Builder()
                .SetUsage((int)Android.Media.AudioUsageKind.Media)!
                .SetContentType((int)Android.Media.AudioContentType.Music)!
                .Build();

            _exoPlayer = new ExoPlayerBuilder(this)
                .SetAudioAttributes(audioAttrs, true)!
                .SetHandleAudioBecomingNoisy(true)!
                .SetLoadControl(BuildFastStartLoadControl())!
                .Build();

            // Repeat the whole list so Previous on the first item wraps to the last
            // (and Next on the last wraps to the first). This also keeps the Previous
            // button visible on the first entry in Android Auto.
            // REPEAT_MODE_OFF = 0, REPEAT_MODE_ONE = 1, REPEAT_MODE_ALL = 2
            if (_exoPlayer != null)
                _exoPlayer.RepeatMode = 2;

            // NOTE on preloading the next station: the explicit ExoPlayer
            // PreloadConfiguration API is not exposed by the Media3 1.10 Xamarin
            // binding. ExoPlayer already pre-buffers the *next* playlist item on its
            // own once the current item is loaded, so the reduced-start-buffer
            // LoadControl above (BuildFastStartLoadControl) is what actually shortens
            // the first station switch; the next Prev/Next then benefits from the
            // built-in look-ahead buffering automatically.

            // Keep _lastStation in sync when the user skips to next/previous natively.
            _exoPlayer?.AddListener(new PlayerListener(this));

            // Build session once – never replace it.
            _librarySession = new MediaLibrarySession
                .Builder(this, (IPlayer)_exoPlayer!, new LibrarySessionCallback(this))
                .SetId("RadioBrowserServiceAA")   // Eindeutige Session-ID: verhindert "Session ID must be unique"
                .Build();

            // Initial custom layout (favorite star) reflecting the not-yet-loaded state.
            UpdateFavoriteCustomLayout();
        }
        catch (Exception ex)
        {
            // Ein Fehler beim Aufbau von ExoPlayer/MediaLibrarySession (z. B. eine
            // bereits registrierte Session-ID nach einem schnellen Neustart) darf den
            // Service-Prozess nicht crashen – ohne Player/Session bleibt der Service
            // zwar funktionslos, stürzt aber nicht ab.
            LogError("OnCreate failed", ex);
            return;
        }

        // Load media data and notify AA when ready.
        _ = Task.Run(async () =>
        {
            try
            {
                if (!DataPoolMedia.IsInitialized)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    try { await DataPoolMedia.Init().WaitAsync(cts.Token); }
                    catch (System.OperationCanceledException) { }
                }

                // Restore a previously persisted playable URL so the resume item works
                // immediately, even before we (re)resolve the link below.
                SeedResolvedUrlCacheFromPrefs();

                var station = GetResumeStation();
                // Don't override a station the user already selected meanwhile.
                _lastStation ??= station;

                // Resolve the resume station's playlist link (.m3u/.pls) to the real
                // audio URL on this background thread BEFORE preloading, so the player
                // reaches READY (paused) instead of STATE_ENDED. Only a successfully
                // resolved URL is persisted: on failure (e.g. no network when the car
                // starts) the raw playlist link must not be stored as "resolved".
                if (station != null)
                {
                    await ResolvePlayableUrlAsync(station);
                    if (_lastStation?.ID == station.ID
                        && ResolvedUrlCache.TryGetValue(station.ID, out var resolvedUrl))
                        SaveLastStationUrl(station.ID, resolvedUrl);
                }

                // Prewarm the resolved-URL cache for the "Start" tiles AND all favorites
                // in the background. This covers the two lists the user most likely picks
                // from right after opening the app in AA, so the first tap on any of them
                // starts playback instantly instead of stalling on playlist/redirect
                // resolution.
                // IMPORTANT: resolve in parallel – a sequential foreach+await would
                // only finish the first entries in time and leave later taps stalling
                // on the on-demand resolution ("first tap is slow, later fast").
                _ = Task.Run(async () =>
                {
                    try
                    {
                        // PRIORITY: the "Start" tiles are exactly the playlist that is
                        // preloaded into the mini-player, so the user's first Prev/Next
                        // (and first tap) hits one of these. Resolve them FIRST and
                        // ungated so the very first station change is instant. The
                        // broader favorites prewarm follows afterwards through the gate.
                        var startTiles = GetSortedStations(StationListSource.Start);
                        var priorityTasks = new List<Task>();
                        foreach (var s in startTiles)
                        {
                            if (ResolvedUrlCache.ContainsKey(s.ID)) continue;
                            var st = s;
                            priorityTasks.Add(Task.Run(async () =>
                            {
                                try { await ResolvePlayableUrlAsync(st); }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }));
                        }
                        if (priorityTasks.Count > 0)
                        {
                            await Task.WhenAll(priorityTasks);
                            Log($"Prewarm: resolved {priorityTasks.Count} Start tiles (priority)");
                        }

                        var toPrewarm = new List<MediaStation>();
                        var seen = new HashSet<int>();
                        foreach (var s in startTiles)
                            seen.Add(s.ID);
                        foreach (var s in GetSortedStations(StationListSource.Favorites))
                            if (seen.Add(s.ID)) toPrewarm.Add(s);

                        var tasks = new List<Task>(toPrewarm.Count);
                        foreach (var s in toPrewarm)
                        {
                            if (ResolvedUrlCache.ContainsKey(s.ID)) continue;
                            var station = s;
                            tasks.Add(Task.Run(async () =>
                            {
                                // Gate the burst so a station the user selects right after
                                // opening the app isn't stuck behind dozens of prewarms.
                                await PrewarmGate.WaitAsync();
                                try
                                {
                                    if (ResolvedUrlCache.ContainsKey(station.ID)) return;
                                    await ResolvePlayableUrlAsync(station);
                                }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                finally { PrewarmGate.Release(); }
                            }));
                        }
                        if (tasks.Count > 0)
                        {
                            await Task.WhenAll(tasks);
                            Log($"Prewarm: resolved {tasks.Count} favorite tiles");
                        }
                    }
                    catch (Exception ex) { LogError("Prewarm Start+Favorites failed", ex); }
                });

                var session = _librarySession;
                new Handler(Looper.MainLooper!).Post(() =>
                {
                    try
                    {
                        session?.NotifyChildrenChanged(RootId,        int.MaxValue, null);
                        session?.NotifyChildrenChanged(FavoritesId,   int.MaxValue, null);
                        session?.NotifyChildrenChanged(AllStationsId, int.MaxValue, null);
                        session?.NotifyChildrenChanged(StartId,       int.MaxValue, null);

                        // Preload the last station into the player (paused/ready) so the
                        // MediaLibrarySession publishes its metadata (title + artwork) and
                        // Android Auto shows the station on the start screen mini-player
                        // instead of "Zum Öffnen tippen". OnPlaybackResumption remains the
                        // fallback for the case where AA connects with an empty player.
                        PreloadLastStation(station);
                        UpdateFavoriteCustomLayout();
                    }
                    catch (Exception ex) { LogError("Init-Task: NotifyChildrenChanged failed", ex); }
                });
            }
            catch (Exception ex) { LogError("Init-Task failed", ex); }
        });
    }

    // Foreground-Service-Absicherung: Wenn der Service via startForegroundService()
    // gestartet wird (z. B. durch das System/Android Auto oder com.android.shell),
    // MUSS innerhalb von ~5 s startForeground() aufgerufen werden – sonst wirft das
    // System eine ForegroundServiceDidNotStartInTimeException. Media3 promotet den
    // Service jedoch nur bei aktiver Wiedergabe. Deshalb setzen wir hier sofort eine
    // minimale Notification; Media3 ersetzt sie später durch seine MediaStyle-Notification.
    private const string ForegroundChannelId = "aa_playback";
    private const int    ForegroundNotificationId = 4711;
    private bool         _isForeground;

    private void EnsureForegroundServiceStarted()
    {
        try
        {
            if (_isForeground) return;

            var mgr = (Android.App.NotificationManager?)GetSystemService(NotificationService);
            if (mgr != null)
            {
                string channelName = GetString(Resource.String.RadioAutoPlaybackChannel);
                var channel = mgr.GetNotificationChannel(ForegroundChannelId)
                    ?? new Android.App.NotificationChannel(ForegroundChannelId, channelName, Android.App.NotificationImportance.Low);
                channel.Name = channelName;
                mgr.CreateNotificationChannel(channel);
            }

            Android.App.Notification notification = new Android.App.Notification.Builder(this, ForegroundChannelId)
                .SetContentTitle("Launcher21")!
                .SetSmallIcon(Resource.Drawable.FABMedia)!
                .SetOngoing(true)!
                .Build();

            if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            {
                StartForeground(
                    ForegroundNotificationId,
                    notification,
                    Android.Content.PM.ForegroundService.TypeMediaPlayback);
            }
            else
            {
                StartForeground(ForegroundNotificationId, notification);
            }

            _isForeground = true;
        }
        catch (Exception ex) { LogError("EnsureForegroundServiceStarted failed", ex); }
    }

    // Entfernt die Platzhalter-Notification, sobald Media3 die Wiedergabe (und damit
    // seine eigene MediaStyle-Foreground-Notification) übernommen hat. Es wird nur
    // die Platzhalter-Notification gelöscht (Media3 hält den Service weiterhin im
    // Vordergrund), damit nicht kurzzeitig zwei Notifications erscheinen.
    internal void RemovePlaceholderForegroundNotification()
    {
        try
        {
            if (!_isForeground) return;
            _isForeground = false;

            var mgr = (Android.App.NotificationManager?)GetSystemService(NotificationService);
            mgr?.Cancel(ForegroundNotificationId);
        }
        catch (Exception ex) { LogError("RemovePlaceholderForegroundNotification failed", ex); }
    }

    // Return START_STICKY so Android restarts the service after a crash.
    public override StartCommandResult OnStartCommand(Android.Content.Intent? intent, StartCommandFlags flags, int startId)
    {
        // Zuerst den Foreground-Vertrag erfüllen, bevor irgendetwas anderes passiert.
        EnsureForegroundServiceStarted();

        // Externer Trigger für den Voice-Resolver (nur per expliziter Komponente,
        // z. B. via adb; Sprachbefehle aus Android Auto kommen über OnSetMediaItems):
        //   adb shell am start-foreground-service \
        //     -a android.media.action.MEDIA_PLAY_FROM_SEARCH \
        //     --es query "Bayern 3" \
        //     -n de.launcher21.launcher21/de.launcher21.launcher21.RadioBrowserServiceAA
        try
        {
            if (intent?.Action == "android.media.action.MEDIA_PLAY_FROM_SEARCH")
            {
                var q = intent.GetStringExtra("query");
                Log($"OnStartCommand: MEDIA_PLAY_FROM_SEARCH query='{q}'");
                var station = LibrarySessionCallback.ResolveVoiceStation(q);
                var player = _exoPlayer;
                if (station != null && player != null)
                {
                    Log($"Voice: resolved to station id={station.ID} label='{station.Label}'");
                    BeginStationSelection(station);

                    var (items, start) = BuildStartPlaylist(station, hintUnresolved: true);
                    if (items.Count > 0)
                    {
                        new Handler(Looper.MainLooper!).Post(() =>
                        {
                            try
                            {
                                // SetMediaItems(IList<MediaItem>, ...) marshalled aus dem
                                // Media3-Binding als leere java.util.List – daher Items
                                // einzeln via AddMediaItem hinzufügen und dann seeken.
                                player.ClearMediaItems();
                                foreach (var mi in items)
                                    player.AddMediaItem(mi);
                                if (start > 0 && start < player.MediaItemCount)
                                    player.SeekTo(start, 0L);
                                player.Prepare();
                                player.Play();
                            }
                            catch (Exception ex) { LogError("Voice: Play failed", ex); }
                        });
                    }
                }
                else
                {
                    Log($"Voice: no station matched for '{q}'");
                }
            }
        }
        catch (Exception ex) { LogError("OnStartCommand voice handling failed", ex); }

        base.OnStartCommand(intent, flags, startId);
#if DEBUG
        // Im Debug NICHT sticky: verhindert, dass Android den Service (und damit einen
        // residenten App-Prozess) nach dem Deploy-Kill neu startet und dem Debugger die
        // frisch gestartete Instanz "wegnimmt" (VS meldet sonst "exited with code 0").
        return StartCommandResult.NotSticky;
#else
        return StartCommandResult.Sticky;
#endif
    }

    public override MediaLibrarySession? OnGetSession(MediaSession.ControllerInfo? controllerInfo)
    {
        return _librarySession;
    }

    // Required by MediaLibraryService binding (second abstract member alongside OnGetSession)
    public override MediaLibrarySession? OnGetSessionFromMediaLibraryService(MediaSession.ControllerInfo? controllerInfo)
    {
        return _librarySession;
    }

    public override void OnDestroy()
    {
        try
        {
            CancelPendingStationCount();
            _librarySession?.Release();
        }
        catch (Exception ex) { LogError("OnDestroy: releasing librarySession failed", ex); }
        finally { _librarySession = null; }

        try
        {
            _exoPlayer?.Release();
        }
        catch (Exception ex) { LogError("OnDestroy: releasing exoPlayer failed", ex); }
        finally { _exoPlayer = null; }

        base.OnDestroy();
    }

    // ── Browse helpers ───────────────────────────────────────────────────────

    // Content-style extras keys/values understood by Android Auto to render a
    // browsable node's children as a grid (tiles) instead of a list.
    private const string ContentStyleBrowsableHint = "android.media.browse.CONTENT_STYLE_BROWSABLE_HINT";
    private const string ContentStylePlayableHint  = "android.media.browse.CONTENT_STYLE_PLAYABLE_HINT";
    private const int    ContentStyleGridItem      = 2;

    private static MediaItem? BuildBrowsableItem(string mediaId, string title, bool gridChildren = false)
    {
        var metaBuilder = new MediaMetadata.Builder()
            .SetTitle(title)!
            .SetIsBrowsable(Java.Lang.Boolean.True)!
            .SetIsPlayable(Java.Lang.Boolean.False)!;

        if (gridChildren)
        {
            var extras = new Bundle();
            extras.PutInt(ContentStylePlayableHint, ContentStyleGridItem);
            extras.PutInt(ContentStyleBrowsableHint, ContentStyleGridItem);
            metaBuilder.SetExtras(extras);
        }

        var metadata = metaBuilder.Build();
        if (metadata == null) return null;
        return new MediaItem.Builder()
            .SetMediaId(mediaId)?
            .SetMediaMetadata(metadata)?
            .Build();
    }

    private static void AddStationItems(List<MediaItem> items, StationListSource source)
    {
        var stations = GetSortedStations(source);
        string prefix = source == StationListSource.Favorites ? FavStationPrefix : StationPrefix;

        foreach (var station in stations)
        {
            var item = BuildBrowseStationItem(station, prefix);
            if (item != null)
                items.Add(item);
        }
    }

    // Builds the "Start" screen tiles from the shared Start station list.
    private static void AddStartItems(List<MediaItem> items)
    {
        foreach (var station in GetStartStations())
        {
            var item = BuildBrowseStationItem(station, StartStationPrefix);
            if (item != null)
                items.Add(item);
        }
    }

    private static MediaItem? BuildBrowseStationItem(MediaStation station, string prefix)
    {
        var metaBuilder = new MediaMetadata.Builder()
            .SetTitle(station.Label)!
            .SetArtist(station.Description)!
            .SetIsBrowsable(Java.Lang.Boolean.False)!
            .SetIsPlayable(Java.Lang.Boolean.True)!;

        var bitmap = DataPoolMedia.GetStationLogoSquareBitmap(station.ID, StationLogoSizePx);
        if (bitmap != null)
        {
            var artBytes = BitmapToBytes(bitmap);
            if (artBytes != null)
                metaBuilder.SetArtworkData(artBytes, Java.Lang.Integer.ValueOf(MediaMetadata.PictureTypeMedia));
        }
        else if (!string.IsNullOrEmpty(station.IconLink))
        {
            metaBuilder.SetArtworkUri(Android.Net.Uri.Parse(station.IconLink));
        }

        var meta = metaBuilder.Build();
        if (meta == null) return null;
        return new MediaItem.Builder()
            .SetMediaId(prefix + station.ID)?
            .SetMediaMetadata(meta)?
            .Build();
    }

    private static byte[]? BitmapToBytes(Android.Graphics.Bitmap bitmap)
    {
        try
        {
            using var ms = new System.IO.MemoryStream();
            bitmap.Compress(Android.Graphics.Bitmap.CompressFormat.Png!, 90, ms);
            return ms.ToArray();
        }
        catch { return null; }
    }

    // ── Favorite toggle button (Android Auto custom layout) ─────────────────

    // Builds the single-button custom layout showing the current favorite state
    // (filled/empty star) for _lastStation. Called on connect and whenever the
    // favorite state or the currently playing station changes.
    internal IList<CommandButton> BuildFavoriteCustomLayout()
    {
        bool isFavorite = _lastStation?.Favorite == true;
        int icon = isFavorite ? Resource.Drawable.FavoriteOn : Resource.Drawable.FavoriteOff;
        string label = GetString(isFavorite ? Resource.String.RemoveFavorite : Resource.String.AddFavorite);

        // CommandButton.Builder(int) takes a semantic "icon constant", not a drawable
        // resource id — IconResId must be set explicitly via SetIconResId, otherwise
        // it stays 0 and MediaSessionLegacyStub crashes with
        // "You must specify an icon resource id to build a CustomAction".
        var button = new CommandButton.Builder()
            .SetIconResId(icon)?
            .SetDisplayName(label)?
            .SetSessionCommand(new SessionCommand(ToggleFavoriteAction, new Bundle()))?
            .SetEnabled(_lastStation != null)?
            .SetSlots(CommandButton.SlotForwardSecondary)?
            .Build();

        return button != null ? new List<CommandButton> { button } : new List<CommandButton>();
    }

    // Pushes the current favorite-state button to the connected controller(s).
    internal void UpdateFavoriteCustomLayout()
    {
        try
        {
            _librarySession?.SetCustomLayout(BuildFavoriteCustomLayout());
        }
        catch (Exception ex) { LogError("UpdateFavoriteCustomLayout failed", ex); }
    }

    // Toggles the favorite flag of the currently playing station and refreshes
    // both the custom layout button and the "Favoriten" browse list.
    internal void ToggleFavoriteForCurrentStation(MediaSession? session)
    {
        try
        {
            var station = _lastStation;
            if (station == null) return;

            bool newState = !station.Favorite;
            DataPoolMedia.FavoriteSet(MediaCategory.Radio, station.ID, newState);

            UpdateFavoriteCustomLayout();

            // "Start" is topped up from favorites, so it may change as well.
            try
            {
                _librarySession?.NotifyChildrenChanged(FavoritesId, 0, null);
                _librarySession?.NotifyChildrenChanged(StartId, 0, null);
            }
            catch (Exception ex) { LogError("NotifyChildrenChanged(Favorites/Start) failed", ex); }
        }
        catch (Exception ex) { LogError("ToggleFavoriteForCurrentStation failed", ex); }
    }

    // ── Session callback ─────────────────────────────────────────────────────

    private sealed class LibrarySessionCallback : Java.Lang.Object, MediaLibrarySession.ICallback
    {
        private readonly RadioBrowserServiceAA _service;
        public LibrarySessionCallback(RadioBrowserServiceAA service) => _service = service;

        // --- Connection ---

        public MediaSession.ConnectionResult OnConnect(
            MediaSession? session, MediaSession.ControllerInfo? controller)
        {
            // Keep the default session/library commands (GET_LIBRARY_ROOT / GET_CHILDREN /
            // SEARCH) so Android Auto (Gearhead) still renders its native 5-button
            // transport bar (previous · seek-back · play/pause · seek-forward · next),
            // and additionally register the custom "toggle favorite" command so the
            // favorite star button can be shown in the custom layout.
            var toggleFavoriteCommand = new SessionCommand(ToggleFavoriteAction, new Bundle());
            var defaultCommands = MediaSession.ConnectionResult.DefaultSessionAndLibraryCommands;
            var availableCommands = defaultCommands?.BuildUpon()?
                .Add(toggleFavoriteCommand)?
                .Build();

            var builder = new MediaSession.ConnectionResult.AcceptedResultBuilder(session!);
            if (availableCommands != null)
                builder = builder.SetAvailableSessionCommands(availableCommands);
            builder = builder!.SetCustomLayout(_service.BuildFavoriteCustomLayout());
            return builder!.Build()!;
        }

        // Handles the custom "toggle favorite" command sent when the user taps the
        // favorite star button in Android Auto's custom layout.
        public IListenableFuture? OnCustomCommand(
            MediaSession? session, MediaSession.ControllerInfo? controller,
            SessionCommand? customCommand, Bundle? args)
        {
            if (customCommand?.CustomAction == ToggleFavoriteAction)
            {
                _service.ToggleFavoriteForCurrentStation(session);
                return ToFuture(new SessionResult(SessionResult.ResultSuccess));
            }
            return ToFuture(new SessionResult(SessionResult.ResultErrorNotSupported));
        }

        // --- Immediate future

        private sealed class ImmediateFuture : Java.Lang.Object, IListenableFuture
        {
            private readonly Java.Lang.Object? _result;
            public ImmediateFuture(Java.Lang.Object? result) => _result = result;
            public void AddListener(Java.Lang.IRunnable? runnable, Java.Util.Concurrent.IExecutor? executor)
            {
                try { executor?.Execute(runnable); }
                catch { try { runnable?.Run(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } }
            }
            public bool Cancel(bool p0) => false;
            public bool IsCancelled => false;
            public bool IsDone => true;
            public Java.Lang.Object? Get() => _result;
            public Java.Lang.Object? Get(long p0, Java.Util.Concurrent.TimeUnit? p1) => _result;
        }

        private static IListenableFuture ToFuture(Java.Lang.Object? value) => new ImmediateFuture(value);

        // Blocks briefly until DataPoolMedia is initialized. Used only for the
        // resume-root query, which AA may issue at boot before the media data has
        // finished loading. Capped below the ~5s ForegroundService/ANR budget.
        private static void EnsureDataReady(int timeoutMs = 4000)
        {
            if (DataPoolMedia.IsInitialized) return;
            try { Task.Run(() => DataPoolMedia.Init()).Wait(timeoutMs); }
            catch (Exception ex) { LogError("EnsureDataReady failed", ex); }
        }

        // --- Browse tree ---

        public IListenableFuture? OnGetLibraryRoot(
            MediaLibrarySession? session,
            MediaSession.ControllerInfo? browser,
            LibraryParams? @params)
        {
            // Media resumption: when the system boots
            // IsRecent == true to build the resume chip on the home screen. We must
            // return a dedicated recent root whose single child is the last played
            // station (playable), otherwise AA shows "Zum Öffnen tippen".
            if (@params?.IsRecent == true)
            {
                var recentMeta = new MediaMetadata.Builder()
                    .SetIsBrowsable(Java.Lang.Boolean.True)!
                    .SetIsPlayable(Java.Lang.Boolean.False)!
                    .Build();
                var recentRoot = recentMeta == null ? null : new MediaItem.Builder()
                    .SetMediaId(RecentRootId)?
                    .SetMediaMetadata(recentMeta)?
                    .Build();
                if (recentRoot == null) return ToFuture(null);
                return ToFuture(LibraryResult.OfItem(recentRoot, @params));
            }

            var rootExtras = new Bundle();
            rootExtras.PutInt(ContentStylePlayableHint, ContentStyleGridItem);
            rootExtras.PutInt(ContentStyleBrowsableHint, ContentStyleGridItem);
            var rootMeta = new MediaMetadata.Builder()
                .SetIsBrowsable(Java.Lang.Boolean.True)!
                .SetIsPlayable(Java.Lang.Boolean.False)!
                .SetExtras(rootExtras)!
                .Build();
            var root = rootMeta == null ? null : new MediaItem.Builder()
                .SetMediaId(RootId)?
                .SetMediaMetadata(rootMeta)?
                .Build();
            if (root == null) return ToFuture(null);
            return ToFuture(LibraryResult.OfItem(root, @params));
        }

        public IListenableFuture? OnGetChildren(
            MediaLibrarySession? session,
            MediaSession.ControllerInfo? browser,
            string? parentId, int page, int pageSize,
            LibraryParams? @params)
        {
            var items = new List<MediaItem>();
            try
            {
                switch (parentId)
                {
                    case RecentRootId:
                        // Single playable item = last played station for the resume chip.
                        // At boot AA queries this before DataPoolMedia finished loading.
                        // Returning an empty list makes AA mark the app as "not resumable"
                        // (shows "Zum Öffnen tippen"), so we briefly wait for the data.
                        EnsureDataReady();
                        var recentStation = _service.GetResumeStation();
                        if (recentStation != null)
                        {
                            var recentItem = BuildPlayableItem(recentStation);
                            if (recentItem != null) items.Add(recentItem);
                        }
                        break;
                    case RootId:
                        var fri = BuildBrowsableItem(StartId, _service.GetString(Resource.String.Start), gridChildren: true);
                        var fi = BuildBrowsableItem(FavoritesId, _service.GetString(Resource.String.LayoutFavorites));
                        var ai = BuildBrowsableItem(AllStationsId, _service.GetString(Resource.String.RadioAllStations));
                        // "Start" is a browsable container; its children load separately via
                        // AddStartItems once data is ready. Always show it so it doesn't
                        // disappear when the root is queried before DataPoolMedia finished
                        // initializing (e.g. right after the app process restarts).
                        if (fri != null) items.Add(fri);
                        if (fi != null) items.Add(fi);
                        if (ai != null) items.Add(ai);
                        break;
                    case FavoritesId:
                        AddStationItems(items, StationListSource.Favorites);
                        PrewarmStationUrls(GetSortedStations(StationListSource.Favorites));
                        break;
                    case AllStationsId:
                        AddStationItems(items, StationListSource.All);
                        // "Alle Sender" kann sehr lang sein – nur die ersten
                        // sichtbaren Einträge prewarmen, damit wir nicht hunderte
                        // Requests parallel absetzen.
                        PrewarmStationUrls(GetSortedStations(StationListSource.All).Take(30));
                        break;
                    case StartId:
                        AddStartItems(items);
                        PrewarmStationUrls(GetSortedStations(StationListSource.Start));
                        break;
                }
            }
            catch (Exception ex) { LogError($"OnGetChildren failed for parentId = {parentId}", ex); }
            return ToFuture(LibraryResult.OfItemList(items, @params));
        }

        public IListenableFuture? OnSearch(
            MediaLibrarySession? session,
            MediaSession.ControllerInfo? browser,
            string? query,
            LibraryParams? @params)
        {
            // Count matching results and notify AA immediately so it calls OnGetSearchResult.
            int count = 0;
            try
            {
                if (!string.IsNullOrWhiteSpace(query) && DataPoolMedia.IsInitialized)
                {
                    var q = query!.Trim();
                    count = DataPoolMedia.Stations.Count(s =>
                        string.Equals(s.Category, "radio", StringComparison.OrdinalIgnoreCase)
                        && (s.Label.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || s.Description.Contains(q, StringComparison.OrdinalIgnoreCase)));
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            try { session?.NotifySearchResultChanged(browser!, query, count, @params); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return ToFuture(LibraryResult.OfVoid());
        }

        public IListenableFuture? OnGetSearchResult(
            MediaLibrarySession? session,
            MediaSession.ControllerInfo? browser,
            string? query,
            int page, int pageSize,
            LibraryParams? @params)
        {
            var items = new List<MediaItem>();
            try
            {
                if (!string.IsNullOrWhiteSpace(query) && DataPoolMedia.IsInitialized)
                {
                    var q = query.Trim();
                    var matches = DataPoolMedia.Stations
                        .Where(s => string.Equals(s.Category, "radio", StringComparison.OrdinalIgnoreCase)
                                 && (s.Label.Contains(q, StringComparison.OrdinalIgnoreCase)
                                  || s.Description.Contains(q, StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(s => s.Label, StringComparer.CurrentCultureIgnoreCase)
                        .ToList();

                    foreach (var station in matches)
                    {
                        var metaBuilder = new MediaMetadata.Builder()
                            .SetTitle(station.Label)!
                            .SetArtist(station.Description)!
                            .SetIsBrowsable(Java.Lang.Boolean.False)!
                            .SetIsPlayable(Java.Lang.Boolean.True)!;

                        var bitmap = DataPoolMedia.GetStationLogoSquareBitmap(station.ID, StationLogoSizePx);
                        if (bitmap != null)
                        {
                            var artBytes = BitmapToBytes(bitmap);
                            if (artBytes != null)
                                metaBuilder.SetArtworkData(artBytes, Java.Lang.Integer.ValueOf(MediaMetadata.PictureTypeMedia));
                        }
                        else if (!string.IsNullOrEmpty(station.IconLink))
                        {
                            metaBuilder.SetArtworkUri(Android.Net.Uri.Parse(station.IconLink));
                        }

                        var meta = metaBuilder.Build();
                        var item = meta == null ? null : new MediaItem.Builder()
                            .SetMediaId(StationPrefix + station.ID)?
                            .SetMediaMetadata(meta)?
                            .Build();
                        if (item != null)
                            items.Add(item);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return ToFuture(LibraryResult.OfItemList(items, @params));
        }

        // --- Playback ---

        // Called when AA wants to play a specific mediaId (user taps a station).
        public IListenableFuture? OnAddMediaItems(
            MediaSession? mediaSession,
            MediaSession.ControllerInfo? controller,
            IList<MediaItem>? mediaItems)
        {
            var resolved = new Android.Runtime.JavaList<MediaItem>();
            try
            {
                if (mediaItems != null)
                foreach (var item in mediaItems)
                {
                    var mid = item.MediaId;

                    // Google Assistant / Gemini schickt Sprachbefehle ("Spiele
                    // Sender X in Launcher21") mit leerer MediaId, aber gefüllter
                    // RequestMetadata.SearchQuery. Diese hier zu einer Station
                    // auflösen, sonst kann das Voice-Assist nichts abspielen.
                    if (string.IsNullOrEmpty(mid))
                    {
                        var voiceQuery = TryGetSearchQuery(item);
                        var voiceStation = ResolveVoiceStation(voiceQuery);
                        if (voiceStation != null)
                        {
                            bool voiceCached = _service.BeginStationSelection(voiceStation);
                            var voicePlayable = BuildPlayableItem(voiceStation, connectingHint: !voiceCached);
                            if (voicePlayable != null)
                            {
                                resolved.Add(voicePlayable);
                                continue;
                            }
                        }
                    }

                    var station = ResolveStation(mid);
                    if (station != null)
                    {
                        // Remember selection; usage is counted once playback actually runs.
                        // The URL is resolved in the background (not blocking); the
                        // PlayerListener swaps in the resolved stream on failure.
                        bool wasCached = _service.BeginStationSelection(station);
                        var playable = BuildPlayableItem(station, connectingHint: !wasCached);
                        if (playable != null)
                        {
                            resolved.Add(playable);
                            continue;
                        }
                    }
                    // Fallback: keep original item so the framework doesn't drop the request.
                    resolved.Add(item);
                }
            }
            catch (Exception ex) { LogError("OnAddMediaItems failed", ex); }
            return ToFuture(resolved);
        }

        // Called when a station is selected in Android Auto (tap on a browse item or
        // search result, and also voice commands: Media3 routes the legacy
        // playFromMediaId/playFromSearch requests here). We return a full playlist
        // (Start / Favoriten / Alle Sender) with the clicked station as start index,
        // so Android Auto shows native Previous/Next buttons and skipping stays
        // within the selected list.
        public IListenableFuture? OnSetMediaItems(
            MediaSession? mediaSession,
            MediaSession.ControllerInfo? controller,
            IList<MediaItem>? mediaItems,
            int startIndex,
            long startPositionMs)
        {
            try
            {
                // Determine the clicked station
                string? clickedId = null;
                if (mediaItems != null && mediaItems.Count > 0)
                {
                    int idx = startIndex >= 0 && startIndex < mediaItems.Count ? startIndex : 0;
                    clickedId = mediaItems[idx]?.MediaId ?? mediaItems[0]?.MediaId;
                }

                // Voice command (Assistant/Gemini): empty MediaId, query in RequestMetadata.
                if (string.IsNullOrEmpty(clickedId) && mediaItems != null && mediaItems.Count > 0 && mediaItems[0] != null)
                    return ToFuture(BuildVoicePlaylist(mediaItems[0], startPositionMs));

                var clickedStation = ResolveStation(clickedId);
                if (clickedStation != null && clickedId != null)
                {
                    var source = SourceFromMediaId(clickedId);
                    _service.BeginStationSelection(clickedStation);

                    // Build the whole list as a playlist so Prev/Next work natively.
                    var stations = GetSortedStations(source);
                    if (stations.Count == 0) stations = new List<MediaStation> { clickedStation };

                    var playlist = new Android.Runtime.JavaList<MediaItem>();
                    int newStartIndex = 0;
                    // Always mark the clicked station with the "Wird geladen…" title so
                    // the user sees textual feedback in addition to the spinner. The
                    // hint is cleared by PlayerListener.OnIsPlayingChanged once
                    // playback actually starts.
                    foreach (var s in stations)
                    {
                        bool isClicked = s.ID == clickedStation.ID;
                        var playable = BuildPlayableItem(s, connectingHint: isClicked);
                        if (playable == null) continue;
                        if (isClicked) newStartIndex = playlist.Count;
                        playlist.Add(playable);
                    }

                    if (playlist.Count == 0)
                    {
                        var single = BuildPlayableItem(clickedStation);
                        if (single != null) playlist.Add(single);
                        newStartIndex = 0;
                    }

                    return ToFuture(
                        new MediaSession.MediaItemsWithStartPosition(playlist, newStartIndex, startPositionMs));
                }

                // Fallback: resolve provided items individually. Unknown items are
                // dropped – an item without stream URI would break the player.
                var resolved = new Android.Runtime.JavaList<MediaItem>();
                if (mediaItems != null)
                foreach (var item in mediaItems)
                {
                    var st = ResolveStation(item?.MediaId);
                    var playable = st != null ? BuildPlayableItem(st) : null;
                    if (playable != null) resolved.Add(playable);
                    else Log($"OnSetMediaItems: unknown media id '{item?.MediaId}' ignored");
                }
                return ToFuture(
                    new MediaSession.MediaItemsWithStartPosition(
                        resolved, startIndex < 0 || startIndex >= resolved.Count ? 0 : startIndex, startPositionMs));
            }
            catch (Exception ex)
            {
                LogError("OnSetMediaItems failed", ex);
                return ToFuture(
                    new MediaSession.MediaItemsWithStartPosition(new Android.Runtime.JavaList<MediaItem>(), 0, 0));
            }
        }

        // Builds the playlist for a voice command ("Spiele <Sender> in Launcher21").
        // Without a station name ("Spiele Launcher21") the resume station is played.
        // Unknown station names yield an empty playlist instead of playing a random one.
        private MediaSession.MediaItemsWithStartPosition BuildVoicePlaylist(MediaItem item, long startPositionMs)
        {
            var query = TryGetSearchQuery(item);
            bool hasStationName = !string.IsNullOrWhiteSpace(query)
                                  && !string.IsNullOrWhiteSpace(StripAppNameHints(query!));
            MediaStation? station;
            if (hasStationName)
            {
                station = ResolveVoiceStation(query);
            }
            else
            {
                EnsureDataReady();
                station = _service.GetResumeStation();
            }
            Log($"Voice (OnSetMediaItems): query='{query}' -> {(station == null ? "no match" : $"id={station.ID} '{station.Label}'")}");

            if (station == null)
                return new MediaSession.MediaItemsWithStartPosition(new Android.Runtime.JavaList<MediaItem>(), 0, 0);

            _service.BeginStationSelection(station);
            var (items, start) = BuildStartPlaylist(station, hintUnresolved: true);
            return new MediaSession.MediaItemsWithStartPosition(ToJavaList(items), start, startPositionMs);
        }

        // Sobald AA die Kinder einer Liste anfragt (Start / Favoriten / Alle),
        // lösen wir deren Stream-URLs im Hintergrund auf. So ist der Cache
        // wahrscheinlich schon gefüllt, bevor der User einen Sender antippt.
        private void PrewarmStationUrls(IEnumerable<MediaStation> stations)
        {
            try
            {
                foreach (var s in stations)
                {
                    if (ResolvedUrlCache.ContainsKey(s.ID)) continue;
                    // Already being resolved (e.g. by a click/skip) – don't queue again.
                    if (ResolvingTasks.ContainsKey(s.ID)) continue;
                    var station = s;
                    _ = System.Threading.Tasks.Task.Run(async () =>
                    {
                        // Gate the prewarm burst so on-demand resolutions keep priority.
                        await PrewarmGate.WaitAsync();
                        try
                        {
                            if (ResolvedUrlCache.ContainsKey(station.ID)) return;
                            await _service.ResolvePlayableUrlAsync(station);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        finally { PrewarmGate.Release(); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Liest MediaItem.requestMetadata.searchQuery per JNI aus. Die Xamarin-
        // Bindings generieren für das Instanzfeld keinen Getter (Namenskonflikt
        // mit dem gleichnamigen inneren Typ RequestMetadata).
        private static string? TryGetSearchQuery(MediaItem item)
        {
            IntPtr cls = IntPtr.Zero, reqCls = IntPtr.Zero, reqHandle = IntPtr.Zero, strHandle = IntPtr.Zero;
            try
            {
                cls = Android.Runtime.JNIEnv.FindClass("androidx/media3/common/MediaItem");
                if (cls == IntPtr.Zero) return null;
                var fieldId = Android.Runtime.JNIEnv.GetFieldID(cls,
                    "requestMetadata", "Landroidx/media3/common/MediaItem$RequestMetadata;");
                if (fieldId == IntPtr.Zero) return null;

                reqHandle = Android.Runtime.JNIEnv.GetObjectField(item.Handle, fieldId);
                if (reqHandle == IntPtr.Zero) return null;

                reqCls = Android.Runtime.JNIEnv.FindClass("androidx/media3/common/MediaItem$RequestMetadata");
                if (reqCls == IntPtr.Zero) return null;
                var qField = Android.Runtime.JNIEnv.GetFieldID(reqCls,
                    "searchQuery", "Ljava/lang/String;");
                if (qField == IntPtr.Zero) return null;

                strHandle = Android.Runtime.JNIEnv.GetObjectField(reqHandle, qField);
                if (strHandle == IntPtr.Zero) return null;
                return Android.Runtime.JNIEnv.GetString(strHandle, Android.Runtime.JniHandleOwnership.DoNotTransfer);
            }
            catch (Exception ex) { LogError("TryGetSearchQuery failed", ex); return null; }
            finally
            {
                if (strHandle  != IntPtr.Zero) Android.Runtime.JNIEnv.DeleteLocalRef(strHandle);
                if (reqHandle  != IntPtr.Zero) Android.Runtime.JNIEnv.DeleteLocalRef(reqHandle);
                if (reqCls     != IntPtr.Zero) Android.Runtime.JNIEnv.DeleteLocalRef(reqCls);
                if (cls        != IntPtr.Zero) Android.Runtime.JNIEnv.DeleteLocalRef(cls);
            }
        }

        // Entfernt App-Namen-Erwähnungen ("21Radio", "21 Radio", "in Launcher21" usw.)
        // aus einer Sprachanfrage, damit nur der Sendername übrig bleibt.
        internal static string StripAppNameHints(string query)
        {
            var q = " " + query + " ";
            string[] hints =
            {
                "21radio", "21 radio", "twenty one radio",
                "launcher21", "launcher 21"
            };
            foreach (var h in hints)
            {
                int idx;
                while ((idx = q.IndexOf(h, StringComparison.OrdinalIgnoreCase)) >= 0)
                    q = q.Remove(idx, h.Length);
            }
            // Generisches Füllwort "Radio" entfernen (z. B. "Spiel WDR5 auf Radio",
            // "Spiel Radio WDR5"), bevor die Präpositionen behandelt werden – sonst
            // bleibt "Radio" als letztes Wort stehen und die anschließende
            // Präpositions-Entfernung ("auf ... $") greift nicht mehr.
            q = System.Text.RegularExpressions.Regex.Replace(
                q, @"\bradio\b", " ",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            // Präpositionen am Rand entfernen ("in ", "auf ", "on ", "über ", "via ")
            q = System.Text.RegularExpressions.Regex.Replace(
                q, @"\s+(in|auf|on|über|ueber|via|bei|mit)\s*$", " ",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            q = System.Text.RegularExpressions.Regex.Replace(
                q, @"^\s*(spiele|spiel|spielen|play|höre|hoere|starte|start)\s+",
                " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return System.Text.RegularExpressions.Regex.Replace(q, @"\s+", " ").Trim();
        }

        // Löst eine Sprachanfrage (Google Assistant / Gemini) auf einen Radiosender
        // auf. Strategie: erst exakter Label-Treffer, dann Substring auf Label und
        // Beschreibung. Nur Kategorie "radio" wird berücksichtigt.
        internal static MediaStation? ResolveVoiceStation(string? query)
        {
            if (string.IsNullOrWhiteSpace(query)) return null;
            try
            {
                if (!DataPoolMedia.IsInitialized) EnsureDataReady();
                var q = StripAppNameHints(query!).Trim();
                if (string.IsNullOrWhiteSpace(q)) return null;

                var radio = DataPoolMedia.Stations
                    .Where(s => string.Equals(s.Category, "radio", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var exact = radio.FirstOrDefault(s =>
                    string.Equals(s.Label, q, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return exact;

                var contains = radio.FirstOrDefault(s =>
                    s.Label.Contains(q, StringComparison.OrdinalIgnoreCase));
                if (contains != null) return contains;

                return radio.FirstOrDefault(s =>
                    s.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) { LogError("ResolveVoiceStation failed", ex); return null; }
        }

        // Resolve a browse mediaId (station_/favstation_/startstation_ prefix) to a station.
        private static MediaStation? ResolveStation(string? mediaId)
        {
            if (string.IsNullOrEmpty(mediaId)) return null;
            int stationId;
            if (mediaId!.StartsWith(FavStationPrefix, StringComparison.Ordinal))
            {
                if (!int.TryParse(mediaId[FavStationPrefix.Length..], out stationId)) return null;
            }
            else if (mediaId.StartsWith(StartStationPrefix, StringComparison.Ordinal))
            {
                if (!int.TryParse(mediaId[StartStationPrefix.Length..], out stationId)) return null;
            }
            else if (mediaId.StartsWith(StationPrefix, StringComparison.Ordinal))
            {
                if (!int.TryParse(mediaId[StationPrefix.Length..], out stationId)) return null;
            }
            else return null;

            return DataPoolMedia.Stations.Find(s => s.ID == stationId);
        }

        private static StationListSource SourceFromMediaId(string mediaId)
        {
            if (mediaId.StartsWith(FavStationPrefix, StringComparison.Ordinal))   return StationListSource.Favorites;
            if (mediaId.StartsWith(StartStationPrefix, StringComparison.Ordinal)) return StationListSource.Start;
            return StationListSource.All;
        }

        // Playback resumption: restore last station when AA reconnects after app was closed.
        public IListenableFuture? OnPlaybackResumption(
            MediaSession? mediaSession,
            MediaSession.ControllerInfo? controller)
        {
            try
            {
                var station = _service.GetResumeStation();
                if (station != null)
                {
                    _service.BeginStationSelection(station);

                    // Für den AA-Mini-Player auf der Startseite (noch bevor die App
                    // geöffnet wurde) als Playlist die Start-Kacheln verwenden – dann
                    // funktionieren Prev/Next und wechseln durch diese ~6 Sender. Der
                    // zuletzt gespielte Sender wird als Start-Index gesetzt und ggf.
                    // vorne eingefügt, falls er nicht in den Start-Kacheln steht.
                    var (items, startIndex) = BuildStartPlaylist(station, hintUnresolved: false);
                    if (items.Count > 0)
                        return ToFuture(
                            new MediaSession.MediaItemsWithStartPosition(ToJavaList(items), startIndex, 0));
                }
            }
            catch (Exception ex) { LogError("OnPlaybackResumption failed", ex); }
            return ToFuture(
                new MediaSession.MediaItemsWithStartPosition(new Android.Runtime.JavaList<MediaItem>(), 0, 0));
        }

        // --- Skip next / previous ---
        // Handled natively by ExoPlayer since the playlist is loaded via
        // OnSetMediaItems / OnAddMediaItems. No manual override needed; AA shows
        // the buttons automatically.

        // --- Helpers ---

        // Builds a playable MediaItem for a station. Uses artwork URI (lightweight)
        // so building a full playlist doesn't decode many bitmaps at once.
        //
        // IMPORTANT: We deliberately do NOT set a Title here. ExoPlayer merges the
        // dynamic stream metadata (ICY "StreamTitle" / radiotext) first and then
        // overlays the static MediaItem metadata on top. A static Title would
        // therefore permanently hide the radiotext. By leaving Title unset, the
        // ICY radiotext populates the title, while the station name stays visible
        // as artist/station (subtitle).
        internal static MediaItem? BuildPlayableItem(MediaStation station, bool connectingHint = false)
        {
            // Prefer a previously resolved (directly playable) URL. Falls back to the
            // resolved MediaLink, then the raw StreamLink. Using the raw playlist link
            // (.m3u/.pls) would send the player straight into STATE_ENDED.
            string uri;
            if (ResolvedUrlCache.TryGetValue(station.ID, out var cached) && !string.IsNullOrEmpty(cached))
                uri = cached;
            else
                uri = !string.IsNullOrEmpty(station.MediaLink) ? station.MediaLink : station.StreamLink;
            if (string.IsNullOrEmpty(uri)) return null;

            // WICHTIG für Radiotext: Title NICHT statisch setzen – sonst
            // überschreibt Media3 den ICY-StreamTitle mit dem Sendernamen.
            // Gearhead prüft nur "kein Title UND kein Subtitle" – der Subtitle
            // reicht also, um "Invalid metadata" zu vermeiden. Der Sendername
            // steht zusätzlich in Artist/Station und im Subtitle.
            var metaBuilder = new MediaMetadata.Builder()
                .SetArtist(station.Label)!
                .SetStation(station.Label)!
                .SetIsBrowsable(Java.Lang.Boolean.False)!
                .SetIsPlayable(Java.Lang.Boolean.True)!;

            // Während des Ladens zeigen wir den Ladehinweis als Title. Sobald der
            // Stream läuft, liefert ICY den echten Titel und überschreibt ihn.
            if (connectingHint)
            {
                metaBuilder.SetTitle(new Java.Lang.String(Android.App.Application.Context.GetString(Resource.String.LayoutLoading)));
                var extras = new Bundle();
                extras.PutBoolean(ConnectingHintExtra, true);
                metaBuilder.SetExtras(extras);
            }

            metaBuilder.SetSubtitle(new Java.Lang.String(station.Label));

            if (!string.IsNullOrEmpty(station.IconLink))
                metaBuilder.SetArtworkUri(Android.Net.Uri.Parse(station.IconLink));

            var itemBuilder = new MediaItem.Builder()
                .SetUri(uri)?
                .SetMediaId(StationPrefix + station.ID)?
                .SetMediaMetadata(metaBuilder.Build());

            // Mirror the in-app player's live-stream handling so HLS/live URLs start at
            // the live edge instead of being treated as finite media.
            // IMPORTANT: LiveConfiguration is only meaningful for adaptive streams
            // (HLS/DASH). Applying it to a progressive Icecast MP3 stream (e.g.
            // ".../live/mp3/128/stream.mp3") has no live window/timeline, so a plain
            // Prepare() (PlayWhenReady=false, as used by PreloadLastStation) makes
            // ExoPlayer fall straight into STATE_ENDED. We therefore only set the live
            // configuration for true adaptive streams (.m3u8 / .mpd).
            bool isAdaptiveLive = uri.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ||
                                  uri.Contains(".mpd", StringComparison.OrdinalIgnoreCase);
            if (isAdaptiveLive)
            {
                try
                {
                    var liveConfig = new MediaItem.LiveConfiguration.Builder()
                        .SetTargetOffsetMs(5000)?
                        .SetMaxPlaybackSpeed(1.02f)?
                        .SetMinPlaybackSpeed(0.98f)?
                        .Build();
                    if (liveConfig != null)
                        itemBuilder?.SetLiveConfiguration(liveConfig);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            return itemBuilder?.Build();
        }
    }

    // Updates _lastStation whenever playback moves to another item (native skip),
    // so playback resumption restores the correct station next time.
    private sealed class PlayerListener : Java.Lang.Object, IPlayerListener
    {
        private readonly RadioBrowserServiceAA _service;
        public PlayerListener(RadioBrowserServiceAA service) => _service = service;

        public void OnMediaItemTransition(MediaItem? mediaItem, int reason)
        {
            try
            {
                var mediaId = mediaItem?.MediaId;
                if (string.IsNullOrEmpty(mediaId)) return;
                if (!mediaId!.StartsWith(StationPrefix, StringComparison.Ordinal)) return;
                if (!int.TryParse(mediaId[StationPrefix.Length..], out int stationId)) return;

                var station = DataPoolMedia.Stations.Find(s => s.ID == stationId);
                if (station == null) return;

                _service._lastStation = station;
                _service.SaveLastStation(station.ID);
                // Seamless skip while playing starts the timer here; otherwise
                // OnIsPlayingChanged(true) starts it once playback really runs.
                if (_service._exoPlayer?.IsPlaying == true)
                    _service.ScheduleStationCount(station.ID);
                else
                    _service.CancelPendingStationCount();
                _service.UpdateFavoriteCustomLayout();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Sobald tatsächlich abgespielt wird, hat Media3 seine eigene Foreground-
        // Notification gepostet – dann kann die Platzhalter-Notification entfernt werden.
        public void OnIsPlayingChanged(bool isPlaying)
        {
            if (isPlaying)
                _service.ScheduleStationCountForCurrentItem();
            else
                _service.CancelPendingStationCount();

            if (isPlaying)
            {
                _service.RemovePlaceholderForegroundNotification();
                // Playback works -> reset the recover-attempt counter for this station.
                var playingId = _service._lastStation?.ID;
                if (playingId.HasValue) RecoverAttempts.TryRemove(playingId.Value, out _);
                // Playback is actually running -> the current URI is known-good.
                // Persist it so it can be reused as the resume item next time.
                _service.PersistCurrentPlayingUrl();
                // Ladehinweis-MediaItem gegen die "normale" Variante (ohne statischen
                // Title) tauschen, damit der eingehende ICY-StreamTitle den Titel
                // füllen kann. Sonst bleibt "Wird geladen…" dauerhaft sichtbar.
                ClearConnectingHintIfNeeded();
            }
        }

        private void ClearConnectingHintIfNeeded()
        {
            try
            {
                var station = _service._lastStation;
                var player  = _service._exoPlayer;
                if (station == null || player == null) return;

                new Handler(Looper.MainLooper!).Post(() =>
                {
                    try
                    {
                        var currentItem = player.CurrentMediaItem;
                        if (!player.IsPlaying || currentItem?.MediaId != StationPrefix + station.ID ||
                            currentItem.MediaMetadata?.Extras?.GetBoolean(ConnectingHintExtra) != true) return;

                        var item = LibrarySessionCallback.BuildPlayableItem(station, connectingHint: false);
                        if (item == null) return;

                        player.ReplaceMediaItem(player.CurrentMediaItemIndex, item);
                    }
                    catch (Exception ex) { LogError("ClearConnectingHint failed", ex); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void OnPlayerError(PlaybackException? error)
        {
            Log($"PlayerListener: OnPlayerError = {error?.Message} (code {error?.ErrorCode})");
            TryRecoverWithResolvedUrl();
        }

        // ExoPlayer signalisiert STATE_ENDED (=4) sofort, wenn die geladene URL in
        // Wahrheit eine Playlist-Datei (.m3u/.pls) ist, die zu EOF gelesen wurde.
        // In diesem Fall die URL im Hintergrund aufl\u00f6sen und das MediaItem gegen
        // den direkten Audio-Stream austauschen, damit der Sender doch noch spielt.
        public void OnPlaybackStateChanged(int playbackState)
        {
            if (playbackState == 4 /* STATE_ENDED */)
                TryRecoverWithResolvedUrl();
        }

        private void TryRecoverWithResolvedUrl()
        {
            try
            {
                var station = _service._lastStation;
                var player  = _service._exoPlayer;
                if (station == null || player == null) return;

                int attempts = RecoverAttempts.AddOrUpdate(station.ID, 1, (_, n) => n + 1);
                if (attempts > MaxRecoverAttempts)
                {
                    Log($"Recover: giving up on '{station.Label}' after {attempts - 1} attempts");
                    return;
                }

                // Capture the item index/station so a native skip during resolution
                // doesn't make us overwrite the wrong (newly selected) station.
                int targetIndex = player.CurrentMediaItemIndex;
                int targetStationId = station.ID;

                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    try
                    {
                        var url = await _service.ResolvePlayableUrlAsync(station);
                        if (string.IsNullOrEmpty(url)) return;

                        new Handler(Looper.MainLooper!).Post(() =>
                        {
                            try
                            {
                                // Abort if the user skipped to another station meanwhile.
                                if (_service._lastStation?.ID != targetStationId) return;
                                if (targetIndex < 0 || targetIndex >= player.MediaItemCount) return;

                                var item = LibrarySessionCallback.BuildPlayableItem(station);
                                if (item == null) return;

                                // Replace ONLY the affected item so the surrounding
                                // playlist (and Prev/Next) stays intact instead of
                                // collapsing to a single item via SetMediaItem.
                                player.ReplaceMediaItem(targetIndex, item);
                                player.SeekTo(targetIndex, 0L);
                                player.Prepare();
                                player.Play();
                            }
                            catch (Exception ex) { LogError("Recover: ReplaceMediaItem failed", ex); }
                        });
                    }
                    catch (Exception ex) { LogError("Recover: Resolve failed", ex); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
