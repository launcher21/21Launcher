using Android.Content;
using Android.OS;
using AndroidAudioUsage = Android.Media.AudioUsageKind;
using AndroidAudioContent = Android.Media.AudioContentType;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.Session;
using Google.Common.Util.Concurrent;
using Microsoft.Maui.ApplicationModel;

namespace Launcher21
{
    public enum MediaPlayerStatus { stopped, loading, playing, paused }

    public sealed class MPlayerStatus(
        int stationID, 
        MediaCategory source, 
        MediaPlayerStatus status, 
        bool shuffleOn = false, 
        string trackArtist = "", 
        string trackLabel = "", 
        string trackImageLink = "")
    {
        public int StationID { get; init; } = stationID;
        public MediaCategory Source { get; init; } = source;
        public MediaPlayerStatus Status { get; init; } = status;
        public bool ShuffleOn { get; init; } = shuffleOn;
        public string TrackArtist { get; init; } = trackArtist;
        public string TrackLabel { get; init; } = trackLabel;
        public string TrackImageLink { get; init; } = trackImageLink;
    }

    public static class MPlayer
    {
        public static event EventHandler<MPlayerStatus>? StatusChanged;
        /// <summary>Raised on the main thread when a (new) controller is ready, before a waiting start is executed.</summary>
        public static event EventHandler? ControllerConnected;

        public static MediaPlayerStatus PlayerCurrentStatus { get; private set; } = MediaPlayerStatus.stopped;
        public static AndroidX.Media3.Session.MediaController? PlayerController { get; private set; }
        public static MediaCategory PlayingSource { get; private set; }
        public static int PlayingStationID { get; private set; } = -1;
        public static bool PlaylistIsSet { get; private set; }
        /// <summary>Relax videos play muted (Spotify continues) unless the user chose video audio.</summary>
        public static bool RelaxVideoMuted { get; set; } = true;

        private static IListenableFuture? _controllerFuture;
        private static System.Timers.Timer? _timerCheckController;
        private static System.Timers.Timer? _timerStatus;
        private static bool _doMonitoring;
        private static bool _isDisposed;
        private static bool _isInitialized;
        private static readonly object _lockObject = new();
        private static Handler? _mainHandler;
        private static CancellationTokenSource? _statusCheckCancellation;
        private static Context? _context;
        private static PlayerEventListener? _playerListener;
        private static volatile PlaybackException? _lastStalePlayerError;
        // Start request that waits for the controller to be (re)connected.
        private static Action? _pendingStart;
        private static DateTime _pendingStartDeadline;
        private static DateTime _controllerRetryAt = DateTime.MinValue;

        // Current ICY radiotext ("StreamTitle") of the playing radio station, if any.
        private static string _currentRadiotext = string.Empty;

        // Reusable Runnable - created once and posted via RemoveCallbacks+Post so that
        // the JNI global-reference table is never flooded with short-lived Java peer objects.
        // (Every Handler.Post(Action) call would otherwise allocate a new Java.Lang.Runnable
        // peer at 500 ms intervals, potentially exhausting the ~51 200-entry GR table.)
        private static Java.Lang.Runnable? _checkStatusRunnable;

        // Automatic recovery from recoverable player errors (live window lost, network hiccup).
        private static int _recoverAttempts;
        private static int _recoverStationID = -1;
        private static volatile bool _recoveryPending;

        private const int TimerInterval = 500; // Reduced from 1000 for faster updates
        private const int StatusCheckDelay = 200; // Reduced from 500 for faster response
        private const int InitRetryDelay = 100;
        private const int ControllerRetrySeconds = 3;
        private const int PendingStartTimeoutSeconds = 12;
        private const int StateIdle = 1;
        private const int MaxRecoverAttempts = 2;
        private const int RecoverDelayMs = 1500;
        private const int FailureReportDelayMs = 500;

        public static void Init(Context context)
        {
            if (context == null)
            {
                return;
            }

            lock (_lockObject)
            {
                try
                {
                    if (_isInitialized && !_isDisposed)
                    {
                        return;
                    }

                    // The controller must not be bound to an Activity: when the Activity is replaced,
                    // Android drops its service binding and the static controller would stay dead.
                    context = context.ApplicationContext ?? context;
                    _context = context;
                    _isDisposed = false;

                    // Sicherstellen, dass Looper verfügbar ist
                    var mainLooper = Looper.MainLooper;
                    if (mainLooper == null)
                    {

                        // Retry after delay using System.Timers.Timer (thread-safe)
                        var retryTimer = new System.Timers.Timer(InitRetryDelay);
                        retryTimer.Elapsed += (sender, args) =>
                        {
                            retryTimer?.Dispose();
                            Init(context);
                        };
                        retryTimer.AutoReset = false;
                        retryTimer.Start();
                        return;
                    }

                    _mainHandler = new Handler(mainLooper);

                    // Initialise the reusable status-check Runnable tied to this Handler.
                    // Creating it here (not as a static initialiser) ensures it is
                    // recreated whenever Init() is called after a Dispose().
                    _checkStatusRunnable = new Java.Lang.Runnable(CheckAndUpdateStatus);

                    InitializeMediaController(context);
                    InitializeTimers();
                    InitSpotifyPlayerEvent();

                    _isInitialized = true;
                }
                catch (Exception)
                {
                    _isInitialized = false;
                }
            }
        }

        private static void InitializeMediaController(Context context)
        {
            try
            {
                var sessionToken = new SessionToken(context, new ComponentName(context, "launcher21.PlaybackService"));
                _controllerFuture = new AndroidX.Media3.Session.MediaController.Builder(context, sessionToken).BuildAsync();
                
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void InitializeTimers()
        {
            try
            {
                // Initialize controller check timer
                if (_timerCheckController != null)
                {
                    _timerCheckController.Stop();
                    _timerCheckController.Elapsed -= TimerCheckMediaController;
                    _timerCheckController.Dispose();
                }
                
                _timerCheckController = new System.Timers.Timer(TimerInterval);
                _timerCheckController.Elapsed += TimerCheckMediaController;
                _timerCheckController.AutoReset = true;
                _timerCheckController.Start();

                // Initialize status timer
                if (_timerStatus != null)
                {
                    _timerStatus.Stop();
                    _timerStatus.Elapsed -= TimerStatusTick;
                    _timerStatus.Dispose();
                }
                
                _timerStatus = new System.Timers.Timer(TimerInterval);
                _timerStatus.Elapsed += TimerStatusTick;
                _timerStatus.AutoReset = true;
                
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void TimerCheckMediaController(object? sender, System.Timers.ElapsedEventArgs e)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                if (PlayerController == null)
                {
                    // MediaController must only be accessed from the main looper thread.
                    _mainHandler?.Post(ControllerCheckInitialized);
                }
                else
                {
                    _timerCheckController?.Stop();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ControllerCheckInitialized()
        {
            if (_isDisposed || !_isInitialized || PlayerController != null) return;

            try
            {
                if (_pendingStart != null && DateTime.Now > _pendingStartDeadline)
                {
                    ReleaseControllerFuture();
                    Stop();
                }

                if (_controllerFuture == null)
                {
                    if (_context != null && DateTime.Now >= _controllerRetryAt)
                    {
                        _controllerRetryAt = DateTime.Now.AddSeconds(ControllerRetrySeconds);
                        InitializeMediaController(_context);
                    }
                    return;
                }

                if (_controllerFuture.IsDone)
                {
                    lock (_lockObject)
                    {
                        if (PlayerController == null && !_isDisposed)
                        {
                            Java.Lang.Object? controller;
                            try
                            {
                                controller = _controllerFuture.Get();
                            }
                            catch (Exception exSwallowed)
                            {
                                // A failed future never recovers - drop it so that a new one is built.
                                global::Launcher21.AppLog.Swallowed(exSwallowed);
                                _controllerFuture = null;
                                _controllerRetryAt = DateTime.Now.AddSeconds(ControllerRetrySeconds);
                                return;
                            }

                            if (controller is AndroidX.Media3.Session.MediaController mediaController)
                            {
                                PlayerController = mediaController;
                                
                                // Disable subtitles in the controller as well
                                try
                                {
                                    var trackSelectionParams = PlayerController.TrackSelectionParameters;
                                    if (trackSelectionParams is not null)
                                    {
                                        var trackParamsBuilder = trackSelectionParams.BuildUpon();
                                        if (trackParamsBuilder is not null)
                                        {
                                            trackParamsBuilder.SetPreferredTextLanguage(null);
                                            trackParamsBuilder.SetSelectUndeterminedTextLanguage(false);
                                            trackParamsBuilder.SetIgnoredTextSelectionFlags(C.SelectionFlagDefault);
                                            var trackParams = trackParamsBuilder.Build();
                                            if (trackParams is not null)
                                            {
                                                PlayerController.TrackSelectionParameters = trackParams;
                                            }
                                        }
                                    }
                                }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                
                                AttachPlayerListener();
                            }
                        }
                    }

                    if (PlayerController != null)
                    {
                        var pendingStart = _pendingStart;
                        _pendingStart = null;
                        try { ControllerConnected?.Invoke(null, EventArgs.Empty); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        pendingStart?.Invoke();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Returns true if the controller is usable. Otherwise a new connection is established and
        /// <paramref name="start"/> is executed as soon as it is ready.
        /// </summary>
        private static bool EnsureController(int stationID, MediaCategory category, Action start)
        {
            if (PlayerController is { IsConnected: true })
            {
                _pendingStart = null;
                return true;
            }

            if (PlayerController != null)
            {
                ReleaseController();
                ReleaseControllerFuture();
                _controllerRetryAt = DateTime.MinValue;
            }

            _timerStatus?.Stop();
            _statusCheckCancellation?.Cancel();

            _pendingStart = start;
            _pendingStartDeadline = DateTime.Now.AddSeconds(PendingStartTimeoutSeconds);
            PlaylistIsSet = false;
            PlayingSource = category;
            PlayingStationID = stationID;
            _currentRadiotext = string.Empty;
            UpdateStatus(MediaPlayerStatus.loading);

            _timerCheckController?.Start();
            _mainHandler?.Post(ControllerCheckInitialized);
            return false;
        }

        private static void ReleaseController()
        {
            var controller = PlayerController;
            var listener = _playerListener;
            PlayerController = null;
            _playerListener = null;

            try
            {
                if (listener != null)
                {
                    listener.PlaybackStateChanged -= OnPlaybackStateChanged;
                    listener.IsPlayingChanged -= OnIsPlayingChanged;
                    listener.MediaItemTransition -= OnMediaItemTransition;
                    listener.PlayWhenReadyChanged -= OnPlayWhenReadyChanged;
                    listener.PlayerError -= OnPlayerError;
                    listener.MediaMetadataChanged -= OnMediaMetadataChanged;
                    controller?.RemoveListener(listener);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            try { controller?.Release(); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ReleaseControllerFuture()
        {
            var future = _controllerFuture;
            _controllerFuture = null;
            if (future == null) return;

            try { AndroidX.Media3.Session.MediaController.ReleaseFuture(future); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>After an error or stop the player is idle and ignores Play() until it is prepared again.</summary>
        private static void PrepareIfIdle()
        {
            if (PlayerController is { PlaybackState: StateIdle, MediaItemCount: > 0 } controller)
            {
                _lastStalePlayerError = controller.PlayerError;
                controller.Prepare();
            }
        }

        /// <summary>
        /// Stops the player before another playlist entry is started; the playlist itself is kept. Without this,
        /// ExoPlayer keeps every live stream visited so far open and reloads its HLS playlist every few seconds.
        /// The player is idle afterwards and has to be prepared again.
        /// </summary>
        private static void ReleaseLoadedStreams()
        {
            if (PlayerController is not { } controller || controller.PlaybackState == StateIdle) return;

            _lastStalePlayerError = controller.PlayerError;
            controller.Stop();
        }

        internal static void OnServiceDestroyed()
        {
            // A waiting start belongs to the next connection and must survive the end of the old service.
            if (_pendingStart == null) Stop();
        }

        private static void AttachPlayerListener()
        {
            try
            {
                if (PlayerController == null) return;

                _playerListener = new PlayerEventListener();
                _playerListener.PlaybackStateChanged += OnPlaybackStateChanged;
                _playerListener.IsPlayingChanged += OnIsPlayingChanged;
                _playerListener.MediaItemTransition += OnMediaItemTransition;
                _playerListener.PlayWhenReadyChanged += OnPlayWhenReadyChanged;
                _playerListener.PlayerError += OnPlayerError;
                _playerListener.MediaMetadataChanged += OnMediaMetadataChanged;

                PlayerController.AddListener(_playerListener);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void OnPlaybackStateChanged(object? sender, int playbackState)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                CheckAndUpdateStatus();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void OnIsPlayingChanged(object? sender, bool isPlaying)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                if (isPlaying) _recoverAttempts = 0;
                CheckAndUpdateStatus();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void OnMediaItemTransition(object? sender, MediaItem? mediaItem)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                
                if (mediaItem?.MediaId != null && int.TryParse(mediaItem.MediaId, out int stationID))
                {
                    lock (_lockObject)
                    {
                        PlayingStationID = stationID;
                        PlayingSource = DataPoolMedia.GetStationSourceType(stationID);
                        // New station -> drop the previous station's radiotext until a fresh
                        // ICY metadata update arrives, so no stale subtitle is shown.
                        _currentRadiotext = string.Empty;
                        if (PlayerController != null)
                        {
                            PlayerController.RepeatMode = DataPoolMedia.GetStationRepeatMode(stationID);
                        }
                    }
                }
                
                CheckAndUpdateStatus();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void OnPlayWhenReadyChanged(object? sender, bool playWhenReady)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                CheckAndUpdateStatus();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void OnPlayerError(object? sender, PlaybackException error)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                // If this is a new error (not the stale one we marked during PlayStation),
                // clear the stale marker so DeterminePlayerStatus detects it as fresh.
                if (!ReferenceEquals(error, _lastStalePlayerError))
                {
                    _lastStalePlayerError = null;
                }

                // Recoverable errors are retried a few times before the playback counts as stopped.
                if (TryScheduleRecovery(error))
                {
                    _lastStalePlayerError = error;
                }
                else
                {
                    ReportPlaybackFailure();
                }

                // Don't aggressively stop the player or clear media items here.
                // Calling Stop()/ClearMediaItems() can race with a new PlayStation() call
                // that was posted after this error callback was queued (IPC timing).
                // Instead, let DeterminePlayerStatus() detect the error state via
                // PlayerController.PlayerError and the status timer will notify naturally.
                CheckAndUpdateStatus();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Tells the user that the current station failed. The check is delayed because the error may still belong
        /// to the previous station while a new one is already being started.
        /// </summary>
        private static void ReportPlaybackFailure()
        {
            int stationID = PlayingStationID;
            if (stationID < 0) return;

            _mainHandler?.PostDelayed(() =>
            {
                try
                {
                    if (_isDisposed || _recoveryPending || PlayingStationID != stationID) return;
                    if (PlayerController is not { PlaybackState: StateIdle, PlayerError: not null }) return;

                    ShowStationUnreachable();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, FailureReportDelayMs);
        }

        /// <summary>Shows why the current TV or radio station does not play. Must be called on the main thread.</summary>
        public static void ShowStationUnreachable()
        {
            if (_context is not { } context || PlayingSource is not (MediaCategory.TV or MediaCategory.Radio)) return;

            try
            {
                bool isOnline = Microsoft.Maui.Networking.Connectivity.NetworkAccess == Microsoft.Maui.Networking.NetworkAccess.Internet;
                Android.Widget.Toast.MakeText(context,
                    isOnline ? Resource.String.StationUnreachable : Resource.String.NoInternetConnection,
                    Android.Widget.ToastLength.Long)?.Show();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Re-prepares the player after a recoverable error: a live stream that fell behind its live window
        /// is resumed at the live edge, a lost network connection is retried after a short delay.
        /// Returns false when the error is not recoverable or the attempts for this station are used up.
        /// </summary>
        private static bool TryScheduleRecovery(PlaybackException error)
        {
            var controller = PlayerController;
            var handler = _mainHandler;
            int stationID = PlayingStationID;
            if (controller == null || handler == null || stationID < 0 || _recoveryPending) return false;

            int code = error.ErrorCode;
            bool behindLiveWindow = code == PlaybackException.ErrorCodeBehindLiveWindow;
            bool transientNetwork = code is PlaybackException.ErrorCodeIoUnspecified
                or PlaybackException.ErrorCodeIoNetworkConnectionFailed
                or PlaybackException.ErrorCodeIoNetworkConnectionTimeout;
            if (!behindLiveWindow && !transientNetwork) return false;

            if (_recoverStationID != stationID)
            {
                _recoverStationID = stationID;
                _recoverAttempts = 0;
            }
            if (_recoverAttempts >= MaxRecoverAttempts) return false;
            _recoverAttempts++;
            _recoveryPending = true;

            handler.PostDelayed(() =>
            {
                _recoveryPending = false;
                try
                {
                    lock (_lockObject)
                    {
                        // The user may have switched or stopped in the meantime.
                        if (_isDisposed || PlayingStationID != stationID || PlayerController is not { } current) return;
                        if (current.PlaybackState != StateIdle || current.MediaItemCount == 0) return;

                        _lastStalePlayerError = current.PlayerError;
                        if (behindLiveWindow) current.SeekToDefaultPosition();
                        current.Prepare();
                        current.PlayWhenReady = true;
                        ScheduleTimerStart();
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, behindLiveWindow ? 0 : RecoverDelayMs);

            return true;
        }

        // ICY radiotext ("StreamTitle") arrives via the stream's dynamic metadata.
        // For radio we intentionally leave the static MediaItem title unset, so this
        // callback delivers the current radiotext, which we surface as the track label.
        private static void OnMediaMetadataChanged(object? sender, MediaMetadata? mediaMetadata)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                // Only radio streams carry ICY radiotext; TV keeps its static title.
                if (PlayingSource != MediaCategory.Radio)
                {
                    if (_currentRadiotext.Length > 0)
                    {
                        _currentRadiotext = string.Empty;
                        NotifyStatusChanged();
                    }
                    return;
                }

                string title = mediaMetadata?.Title?.ToString()?.Trim() ?? string.Empty;

                if (title != _currentRadiotext)
                {
                    _currentRadiotext = title;
                    NotifyStatusChanged();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void CheckAndUpdateStatus()
        {
            try
            {
                var newStatus = DeterminePlayerStatus();
                
                if (newStatus != PlayerCurrentStatus)
                {
                    lock (_lockObject)
                    {
                        PlayerCurrentStatus = newStatus;
                        NotifyStatusChanged();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void InitSpotifyPlayerEvent()
        {
            try
            {
                SpotifyPlayer.StatusChanged -= SpotifyPlayerStatusChanged;
                SpotifyPlayer.StatusChanged += SpotifyPlayerStatusChanged;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SpotifyPlayerStatusChanged(object? sender, MPlayerStatus? state)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                if (state != null &&
                    state.Status is MediaPlayerStatus.playing or MediaPlayerStatus.loading)
                {
                    // RelaxVideo and Spotify coexist - don't stop Video
                    if (PlayingSource == MediaCategory.Video)
                        return;

                    if (PlayerCurrentStatus is not MediaPlayerStatus.stopped)
                    {
                        Stop(sendEvent: true);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void StatusMonitoringEnDisable(bool enable)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                lock (_lockObject)
                {
                    _doMonitoring = enable && (PlayerController != null || _pendingStart != null) && PlayingStationID >= 0;
                    
                    if (_timerStatus == null) return;
                    
                    if (_doMonitoring)
                    {
                        _timerStatus.Start();
                    }
                    else
                    {
                        _timerStatus.Stop();
                        _statusCheckCancellation?.Cancel();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void PlayStation(MediaStation station)
        {
            if (_isDisposed || !_isInitialized || station == null) return;

            try
            {
                lock (_lockObject)
                {
                    if (!EnsureController(station.ID, DataPoolMedia.GetMediaCategoryFromString(station.Category),
                            () => PlayStation(station)) || PlayerController == null)
                    {
                        return;
                    }

                    // Stop timers and cancel ongoing operations
                    _timerStatus?.Stop();
                    _statusCheckCancellation?.Cancel();

                    // Mark any existing PlayerError as stale so DeterminePlayerStatus
                    // won't falsely return 'stopped' during the Stop?Prepare transition
                    _lastStalePlayerError = PlayerController.PlayerError;

                    // Stop current playback explicitly before changing
                    if (PlayerController.IsPlaying || PlayerController.PlaybackState != 1) // Not IDLE
                    {
                        PlayerController.Stop();
                    }

                    PlaylistIsSet = false;
                    PlayingSource = DataPoolMedia.GetMediaCategoryFromString(station.Category);
                    PlayingStationID = station.ID;
                    UpdateStatus(MediaPlayerStatus.loading);

                    PlayerController.ClearMediaItems();
                    AddMediaItem(station, true);
                    PlayerController.RepeatMode = station.RepeatMode;
                    
                    // Prepare and play - LiveConfiguration will handle starting at live edge for live streams
                    PlayerController.Prepare();
                    PlayerController.PlayWhenReady = true;

                    ScheduleTimerStart();
                }
            }
            catch (Exception)
            {
                UpdateStatus(MediaPlayerStatus.stopped);
            }
        }

        public static void SetPlayingStation(int stationID)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                if (PlayingStationID == stationID) return;
                
                lock (_lockObject)
                {
                    PlayingStationID = stationID;
                    NotifyStatusChanged();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void PlayListSet(List<MediaStation> playlist, int playID = -1)
        {
            if (_isDisposed || !_isInitialized || playlist == null || playlist.Count == 0) return;

            try
            {
                lock (_lockObject)
                {
                    var startStation = playlist.Find(s => s.ID == playID) ?? playlist[0];
                    if (!EnsureController(playID, DataPoolMedia.GetMediaCategoryFromString(startStation.Category),
                            () => PlayListSet(playlist, playID)) || PlayerController == null)
                    {
                        return;
                    }

                    int jumpPosition = -1;
                    int repeatMode = 0;
                    bool isLiveStream = false;
                    
                    // Stop timers and cancel ongoing operations
                    _timerStatus?.Stop();
                    _statusCheckCancellation?.Cancel();

                    // Mark any existing PlayerError as stale
                    _lastStalePlayerError = PlayerController.PlayerError;

                    // Stop current playback explicitly before changing playlist
                    if (PlayerController.IsPlaying || PlayerController.PlaybackState != 1) // Not IDLE
                    {
                        PlayerController.Stop();
                    }

                    PlayingSource = DataPoolMedia.GetMediaCategoryFromString(playlist[0].Category);
                    PlayerController.ClearMediaItems();
                    
                    for (int i = 0; i < playlist.Count; i++)
                    {
                        var station = playlist[i];
                        AddMediaItem(station);
                        
                        if (station.ID == playID)
                            {
                                jumpPosition = PlayerController.MediaItemCount - 1;
                                repeatMode = station.RepeatMode;
                                PlayingSource = DataPoolMedia.GetMediaCategoryFromString(station.Category);

                                // Check if this is a live stream
                                isLiveStream = station.MediaLink.Contains(".m3u8") || 
                                              station.MediaLink.Contains("/live/") ||
                                              PlayingSource == MediaCategory.TV;
                            }
                    }

                    PlayingStationID = playID;
                    UpdateStatus(MediaPlayerStatus.loading);

                    PlayerController.Prepare();
                    PlayerController.PlayWhenReady = true;
                    PlaylistIsSet = true;
                    
                    if (jumpPosition >= 0)
                    {
                        PlayerController.RepeatMode = repeatMode;
                        PlayerController.SeekToDefaultPosition(jumpPosition);
                    }
                    
                    ScheduleTimerStart();
                }
            }
            catch (Exception)
            {
                UpdateStatus(MediaPlayerStatus.stopped);
            }
        }

        private static void AddMediaItem(MediaStation station, bool singleStation = false)
        {
            if (station == null || string.IsNullOrEmpty(station.MediaLink)) return;

            // Relax videos that are not downloaded yet must not end up in the playlist
            if (DataPoolMedia.GetRelaxVideoName(station.StreamLink) is { } videoName &&
                !DataPoolMedia.RelaxVideos.IsAvailable(videoName)) return;

            try
            {
                if (PlayerController == null) return;

                var uri = Android.Net.Uri.Parse(station.MediaLink);
                if (uri == null)
                {
                    return;
                }

                // Check if it's a live stream (HLS or DASH)
                bool isLiveStream = station.MediaLink.Contains(".m3u8") || 
                                   station.MediaLink.Contains("/live/") ||
                                   DataPoolMedia.GetMediaCategoryFromString(station.Category) == MediaCategory.TV;

                // Build MediaItem with LiveConfiguration for live streams
                var mediaItemBuilder = new MediaItem.Builder();
                if (mediaItemBuilder is null) return;

                mediaItemBuilder
                    .SetUri(uri)?
                    .SetMediaId(station.ID.ToString());

                // Configure live streams to start at live edge (simple approach)
                if (isLiveStream)
                {
                    try
                    {
                        // Configure for live streaming - start at live edge
                        // targetOffsetMs should be a small negative value (e.g., -5000 for 5 seconds behind live)
                        var liveConfig = new MediaItem.LiveConfiguration.Builder();
                        if (liveConfig is not null)
                        {
                            liveConfig
                                .SetTargetOffsetMs(5000)? // 5 seconds target latency
                                .SetMaxPlaybackSpeed(1.02f)?  // Slightly faster for catching up
                                .SetMinPlaybackSpeed(0.98f);  // Slightly slower to prevent overrun
                            var builtLiveConfig = liveConfig.Build();

                            if (builtLiveConfig is not null)
                            {
                                mediaItemBuilder.SetLiveConfiguration(builtLiveConfig);
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Continue without live configuration
                    }
                }

                var mediaItem = mediaItemBuilder?.Build();
                if (mediaItem == null)
                {
                    return;
                }

                var category = DataPoolMedia.GetMediaCategoryFromString(station.Category);
                var metadataBuilder = new MediaMetadata.Builder();
                if (metadataBuilder is null) return;

                // Add artwork if available
                try
                {
                    var artworkData = DataPoolMedia.GetStationLogoAsJPGStream(station.ID);
                    if (artworkData != null && metadataBuilder is not null)
                    {
                        // Save to temp file and use URI instead of deprecated SetArtworkData
                        try
                        {
                            var cacheDir = Android.App.Application.Context.CacheDir;
                            if (cacheDir is not null)
                            {
                                var artworkFile = new Java.IO.File(cacheDir, $"artwork_{station.ID}.jpg");
                                using var fos = new Java.IO.FileOutputStream(artworkFile);
                                fos.Write(artworkData);
                                fos.Close();
                                metadataBuilder.SetArtworkUri(Android.Net.Uri.FromFile(artworkFile));
                            }
                        }
                        catch
                        {
                            // Fallback: Skip artwork if temp file fails
                        }
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                if (category == MediaCategory.TV)
                {
                    metadataBuilder?
                        .SetTitle(StringToCharSequence(station.Label))?
                        .SetArtist(StringToCharSequence(Android.App.Application.Context.Resources?.GetString(Resource.String.TVLive) ?? "Live"));
                }
                else
                {
                    // Radio: deliberately do NOT set a static Title so the dynamic ICY
                    // stream metadata ("StreamTitle" / radiotext) can populate the title.
                    // The station name is kept as Artist so it stays available.
                    metadataBuilder?
                        .SetArtist(StringToCharSequence(station.Label));
                }

                var builtMetadata = metadataBuilder?.Build();
                if (mediaItem is not null && builtMetadata is not null)
                {
                    mediaItem.MediaMetadata = builtMetadata;
                }

                if (singleStation)
                    PlayerController.SetMediaItem(mediaItem);
                else
                    PlayerController.AddMediaItem(mediaItem);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void Play()
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                lock (_lockObject)
                {
                    if (PlayerController == null) return;

                    PrepareIfIdle();
                    PlayerController.Play();
                    // Don't update status immediately, let event listener handle it
                    ScheduleTimerStart();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void PlaylistPlayStation(int stationID)
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                lock (_lockObject)
                {
                    int jumpPosition = PlayerController is { IsConnected: true } ? FindMediaItemPosition(stationID) : -1;
                    if (jumpPosition < 0 || PlayerController == null)
                    {
                        // Playlist is gone or outdated - start the station on its own
                        var station = DataPoolMedia.Stations.Find(s => s.ID == stationID);
                        if (station is not null) PlayStation(station);
                        return;
                    }

                    // Stop timers and cancel ongoing operations
                    _timerStatus?.Stop();
                    _statusCheckCancellation?.Cancel();

                    // Mark any existing PlayerError as stale
                    _lastStalePlayerError = PlayerController.PlayerError;

                    ReleaseLoadedStreams();

                    // Seek to new position - SeekToDefaultPosition starts live streams at the live edge
                    PlayerController.SeekToDefaultPosition(jumpPosition);
                    
                    PlayingStationID = stationID;
                    PlayingSource = DataPoolMedia.GetStationSourceType(stationID);
                    PlayerController.RepeatMode = DataPoolMedia.GetStationRepeatMode(stationID);

                    UpdateStatus(MediaPlayerStatus.loading);
                    
                    // Resume playback
                    PrepareIfIdle();
                    PlayerController.Play();
                    
                    ScheduleTimerStart();
                }
            }
            catch (Exception)
            {
                UpdateStatus(MediaPlayerStatus.stopped);
            }
        }

        public static void PlaylistPlayNext()
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                lock (_lockObject)
                {
                    if (PlayerController == null) return;

                    _timerStatus?.Stop();
                    _statusCheckCancellation?.Cancel();

                    if (!PlayerController.HasNextMediaItem)
                    {
                        return;
                    }

                    ReleaseLoadedStreams();
                    PlayerController.SeekToNextMediaItem();
                    PrepareIfIdle();
                    ScheduleTimerStart();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void PlaylistPlayPrevious()
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                lock (_lockObject)
                {
                    if (PlayerController == null) return;

                    _timerStatus?.Stop();
                    _statusCheckCancellation?.Cancel();

                    if (!PlayerController.HasPreviousMediaItem)
                    {
                        return;
                    }

                    ReleaseLoadedStreams();
                    PlayerController.SeekToPreviousMediaItem();
                    PrepareIfIdle();
                    ScheduleTimerStart();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void Stop(bool sendEvent = true, bool stopAnyway = false)
        {
            try
            {
                lock (_lockObject)
                {
                    _timerStatus?.Stop();
                    _statusCheckCancellation?.Cancel();

                    _pendingStart = null;
                    _lastStalePlayerError = null;
                    _recoveryPending = false;
                    _recoverStationID = -1;
                    PlayingStationID = -1;
                    _currentRadiotext = string.Empty;

                    if (PlayerController != null)
                    {
                        try
                        {
                            PlayerController.Volume = 1f;
                            PlayerController.Stop();
                            PlayerController.ClearMediaItems();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }

                    PlayerCurrentStatus = MediaPlayerStatus.stopped;
                    PlayingSource = MediaCategory.None;
                    PlaylistIsSet = false;

                    if (sendEvent)
                        NotifyStatusChanged();
                }

                // Explicit user stop: also stop Spotify (overrides RelaxVideo coexistence)
                if (stopAnyway)
                {
                    try { SpotifyPlayer.Stop(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void Pause()
        {
            if (_isDisposed || !_isInitialized) return;

            try
            {
                lock (_lockObject)
                {
                    if (PlayerController == null) return;

                    PlayerController.Pause();
                    _timerStatus?.Stop();
                    _statusCheckCancellation?.Cancel();
                    // Let event listener handle status update
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void TimerStatusTick(object? sender, System.Timers.ElapsedEventArgs e)
        {
            if (_isDisposed || !_isInitialized || !_doMonitoring) return;

            try
            {
                if (PlayerController == null || _mainHandler == null || _checkStatusRunnable == null) return;

                // MediaController must only be accessed from the main looper thread.
                // RemoveCallbacks ensures that if the previous tick's post has not yet
                // been processed we don't stack up multiple redundant checks, and
                // reusing the same Runnable object avoids allocating a new Java peer
                // (and therefore a new JNI global reference) on every 500 ms tick.
                _mainHandler.RemoveCallbacks(_checkStatusRunnable);
                _mainHandler.Post(_checkStatusRunnable);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static MediaPlayerStatus DeterminePlayerStatus()
        {
            try
            {
                if (PlayerController == null)
                    return _pendingStart != null ? MediaPlayerStatus.loading : MediaPlayerStatus.stopped;

                // Check PlaybackState for more accurate status
                int playbackState = PlayerController.PlaybackState;
                bool isPlaying = PlayerController.IsPlaying;
                bool playWhenReady = PlayerController.PlayWhenReady;
                
                // STATE_IDLE = 1, STATE_BUFFERING = 2, STATE_READY = 3, STATE_ENDED = 4
                switch (playbackState)
                {
                    case 1: // STATE_IDLE
                        // A scheduled recovery re-prepares the player shortly - not stopped yet.
                        if (_recoveryPending && PlayingStationID >= 0)
                            return MediaPlayerStatus.loading;
                        // Check for player error - but only if it's a FRESH error
                        // (not a stale one from a previous stream still lingering
                        // during the Stop?Prepare IPC transition)
                        var currentError = PlayerController.PlayerError;
                        if (currentError != null && !ReferenceEquals(currentError, _lastStalePlayerError))
                            return MediaPlayerStatus.stopped;
                        // Only return stopped if we're not trying to play
                        if (!playWhenReady && PlayingStationID < 0)
                            return MediaPlayerStatus.stopped;
                        return MediaPlayerStatus.loading;
                    
                    case 2: // STATE_BUFFERING
                        return MediaPlayerStatus.loading;
                    
                    case 3: // STATE_READY
                        if (isPlaying)
                            return MediaPlayerStatus.playing;
                        else if (playWhenReady)
                            return MediaPlayerStatus.loading;
                        else
                            return MediaPlayerStatus.paused;
                    
                    case 4: // STATE_ENDED
                        // For live streams or repeat mode, don't immediately stop
                        if (playWhenReady && PlayingStationID >= 0)
                        {
                            // Check if we have repeat mode or it's a playlist
                            if (PlayerController.RepeatMode != 0 || PlaylistIsSet)
                                return MediaPlayerStatus.loading;
                        }
                        return MediaPlayerStatus.stopped;
                }

                // Fallback logic
                if (isPlaying)
                    return MediaPlayerStatus.playing;

                if (!isPlaying && playWhenReady && PlayingStationID >= 0)
                    return MediaPlayerStatus.loading;

                if (!isPlaying && 
                    PlayerController.CurrentPosition > 1 && 
                    PlayerController.CurrentMediaItem?.MediaId == PlayingStationID.ToString())
                    return MediaPlayerStatus.paused;

                if (PlayerController.IsLoading)
                    return MediaPlayerStatus.loading;

                return PlayerCurrentStatus; // Keep current status instead of defaulting to stopped
            }
            catch (Exception)
            {
                return PlayerCurrentStatus; // Return current status on error
            }
        }

        public static void Dispose()
        {
            lock (_lockObject)
            {
                if (_isDisposed) return;
                
                try
                {
                    _isDisposed = true;
                    _isInitialized = false;
                    
                    Stop(false);
                    
                    _statusCheckCancellation?.Cancel();
                    _statusCheckCancellation?.Dispose();
                    _statusCheckCancellation = null;

                    if (_timerCheckController != null)
                    {
                        _timerCheckController.Stop();
                        _timerCheckController.Elapsed -= TimerCheckMediaController;
                        _timerCheckController.Dispose();
                        _timerCheckController = null;
                    }

                    if (_timerStatus != null)
                    {
                        _timerStatus.Stop();
                        _timerStatus.Elapsed -= TimerStatusTick;
                        _timerStatus.Dispose();
                        _timerStatus = null;
                    }

                    // Remove any pending callbacks and release the cached Runnable peer
                    // so its JNI global reference is freed before the Handler is abandoned.
                    if (_mainHandler != null && _checkStatusRunnable != null)
                        _mainHandler.RemoveCallbacks(_checkStatusRunnable);
                    _checkStatusRunnable = null;
                    _mainHandler = null;

                    try
                    {
                        SpotifyPlayer.StatusChanged -= SpotifyPlayerStatusChanged;
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    ReleaseController();
                    ReleaseControllerFuture();
                    _controllerRetryAt = DateTime.MinValue;
                    _mainHandler = null;
                    _context = null;

                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        // Helper methods
        private static void UpdateStatus(MediaPlayerStatus status)
        {
            lock (_lockObject)
            {
                PlayerCurrentStatus = status;
                NotifyStatusChanged();
            }
        }

        private static void NotifyStatusChanged()
        {
            try
            {
                string trackLabel = string.Empty;
                string trackArtist = string.Empty;
                string trackImageLink = string.Empty;

                // For radio, surface the ICY radiotext as the track label so the UI shows
                // it as the "now playing" title, with the station name as sub-label.
                // If there is no radiotext, we leave the fields empty so the UI falls
                // back to the static station information (name + description).
                if (PlayingSource == MediaCategory.Radio && _currentRadiotext.Length > 0)
                {
                    var station = DataPoolMedia.Stations.Find(s => s.ID == PlayingStationID);
                    if (station is not null)
                    {
                        trackLabel = _currentRadiotext;
                        trackArtist = station.Label;
                        trackImageLink = station.IconLink;
                    }
                }

                StatusChanged?.Invoke(null, new MPlayerStatus(
                    PlayingStationID, PlayingSource, PlayerCurrentStatus,
                    trackArtist: trackArtist, trackLabel: trackLabel, trackImageLink: trackImageLink));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ScheduleTimerStart()
        {
            try
            {
                if (_mainHandler == null || _isDisposed) return;

                _statusCheckCancellation?.Cancel();
                _statusCheckCancellation = new CancellationTokenSource();
                var token = _statusCheckCancellation.Token;

                _mainHandler.PostDelayed(() =>
                {
                    if (!token.IsCancellationRequested && !_isDisposed && _isInitialized)
                    {
                        try
                        {
                            _timerStatus?.Start();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
                }, StatusCheckDelay);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void UpdateCurrentPlayingStation()
        {
            try
            {
                if (PlayerController?.CurrentMediaItem?.MediaId == null) return;

                if (int.TryParse(PlayerController.CurrentMediaItem.MediaId, out int stationID))
                {
                    PlayingStationID = stationID;
                    PlayerController.RepeatMode = DataPoolMedia.GetStationRepeatMode(stationID);
                    UpdateStatus(MediaPlayerStatus.playing);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static int FindMediaItemPosition(int stationID)
        {
            try
            {
                if (PlayerController == null) return -1;

                string targetId = stationID.ToString();
                int count = PlayerController.MediaItemCount;
                
                for (int i = 0; i < count; i++)
                {
                    var mediaItem = PlayerController.GetMediaItemAt(i);
                    if (mediaItem?.MediaId == targetId)
                        return i;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            
            return -1;
        }

        private static Java.Lang.ICharSequence? StringToCharSequence(string? text) =>
            text == null ? null : new Java.Lang.String(text);

        // Player Event Listener Class
        internal class PlayerEventListener : Java.Lang.Object, IPlayerListener
        {
            public event EventHandler<int>? PlaybackStateChanged;
            public event EventHandler<bool>? IsPlayingChanged;
            public event EventHandler<MediaItem?>? MediaItemTransition;
            public event EventHandler<bool>? PlayWhenReadyChanged;
            public event EventHandler<PlaybackException>? PlayerError;
            public event EventHandler<MediaMetadata?>? MediaMetadataChanged;

            public void OnPlaybackStateChanged(int playbackState)
            {
                PlaybackStateChanged?.Invoke(this, playbackState);
            }

            public void OnIsPlayingChanged(bool isPlaying)
            {
                IsPlayingChanged?.Invoke(this, isPlaying);
            }

            public void OnMediaItemTransition(MediaItem? mediaItem, int reason)
            {
                MediaItemTransition?.Invoke(this, mediaItem);
            }

            public void OnPlayWhenReadyChanged(bool playWhenReady, int reason)
            {
                PlayWhenReadyChanged?.Invoke(this, playWhenReady);
            }

            public void OnPlayerError(PlaybackException? error)
            {
                if (error is null) return;
                PlayerError?.Invoke(this, error);
            }

            public void OnMediaMetadataChanged(MediaMetadata? mediaMetadata)
            {
                MediaMetadataChanged?.Invoke(this, mediaMetadata);
            }
        }
    }

    [Service(Exported = true, Name = "launcher21.PlaybackService", Label = "@string/aa_app_name",
        ForegroundServiceType = Android.Content.PM.ForegroundService.TypeMediaPlayback)]
    [IntentFilter(["androidx.media3.session.MediaSessionService"])]
    public class PlaybackService : MediaSessionService
    {
        private MediaSession? _mediaSession;
        private IExoPlayer? _mediaPlayer;
        private bool _isServiceDestroyed;
        private bool _isRelaxVideo = true;
        private MPlayer.PlayerEventListener? _relaxListener;

        private static AndroidX.Media3.Common.AudioAttributes BuildAudioAttributes() =>
            new AndroidX.Media3.Common.AudioAttributes.Builder()
                .SetUsage((int)AndroidAudioUsage.Media)!
                .SetContentType((int)AndroidAudioContent.Music)!
                .Build()!;

        /// <summary>
        /// Relax videos (app-internal resources) are muted and must not take audio focus,
        /// so they can coexist with Spotify. Runs on the player thread before playback starts.
        /// </summary>
        private void ApplyRelaxVideoMode(MediaItem? mediaItem)
        {
            try
            {
                var player = _mediaPlayer;
                if (player is null || _isServiceDestroyed) return;

                bool isRelaxVideo = mediaItem?.MediaId is { } mediaId &&
                                    int.TryParse(mediaId, out int stationID) &&
                                    DataPoolMedia.Stations.Find(s => s.ID == stationID)?.Category == "video";

                bool muted = isRelaxVideo && MPlayer.RelaxVideoMuted;
                player.Volume = muted ? 0f : 1f;
                if (muted == _isRelaxVideo) return;

                _isRelaxVideo = muted;
                player.SetAudioAttributes(BuildAudioAttributes(), !muted);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnCreate()
        {
            try
            {
                base.OnCreate();

                var exoPlayerBuilder = Media3Defaults.CreatePlayerBuilder(this);

                var audioAttributes = BuildAudioAttributes();

                _mediaPlayer = exoPlayerBuilder
                    .SetAudioAttributes(audioAttributes, false)
                    ?.SetHandleAudioBecomingNoisy(true)
                    ?.Build();

                if (_mediaPlayer is not null)
                {
                    _relaxListener = new MPlayer.PlayerEventListener();
                    _relaxListener.MediaItemTransition += (_, item) => ApplyRelaxVideoMode(item);
                    _mediaPlayer.AddListener(_relaxListener);
                }

                if (_mediaPlayer == null)
                {
                    return;
                }

                // Disable subtitles/text tracks completely
                try
                {
                    var trackSelectionParams = _mediaPlayer.TrackSelectionParameters;
                    if (trackSelectionParams is not null)
                    {
                        var trackParamsBuilder = trackSelectionParams.BuildUpon();
                        if (trackParamsBuilder is not null)
                        {
                            trackParamsBuilder.SetPreferredTextLanguage(null);
                            trackParamsBuilder.SetSelectUndeterminedTextLanguage(false);
                            trackParamsBuilder.SetIgnoredTextSelectionFlags(C.SelectionFlagDefault);
                            var trackSelectionParameters = trackParamsBuilder.Build();
                            if (trackSelectionParameters is not null)
                            {
                                _mediaPlayer.TrackSelectionParameters = trackSelectionParameters;
                            }
                        }
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                #pragma warning disable CS0618 // CommandButton.Builder is deprecated
                var likeButtonBuilder = new CommandButton.Builder();
                likeButtonBuilder.SetDisplayName("Like");
                var resources = Resources;
                if (resources is not null)
                {
                    likeButtonBuilder.SetIconResId(Resource.Drawable.AppSport);
                }
                likeButtonBuilder.SetSessionCommand(new SessionCommand(SessionCommand.CommandCodeSessionSetRating));
                var likeButton = likeButtonBuilder.Build();
                #pragma warning restore CS0618

                IList<CommandButton>? commands = likeButton is not null ? [likeButton] : null;
                if (commands is not null && _mediaPlayer is not null)
                {
                    var sessionBuilder = new MediaSession.Builder(this, _mediaPlayer);
                    _mediaSession = sessionBuilder
                        ?.SetId("PlaybackService")   // Eindeutige Session-ID: verhindert "Session ID must be unique"
                        ?.SetCustomLayout(commands)
                        ?.Build();
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnTaskRemoved(Intent? rootIntent)
        {
            try
            {
                var player = _mediaSession?.Player;
                if (player == null || !player.PlayWhenReady || player.MediaItemCount == 0)
                {
                    MPlayer.Stop();
                    StopSelf();
                }
            }
            catch (Exception)
            {
                try { StopSelf(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        public override void OnDestroy()
        {
            try
            {
                _isServiceDestroyed = true;

                // Notify MPlayer that playback has stopped before releasing resources
                try { MPlayer.OnServiceDestroyed(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                if (_mediaSession != null)
                {
                    try
                    {
                        _mediaSession.Player?.Release();
                        _mediaSession.Release();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    _mediaSession = null;
                }

                if (_mediaPlayer != null)
                {
                    try
                    {
                        _mediaPlayer.Release();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    _mediaPlayer = null;
                }

                base.OnDestroy();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override MediaSession? OnGetSession(MediaSession.ControllerInfo? controllerInfo) => _mediaSession;

        // Verhindert, dass Android den Service nach einem Low-Memory-Prozess-Kill
        // automatisch (START_STICKY) in einem teil-initialisierten Prozess reaktiviert,
        // in dem die Media3.ExoPlayer-Assembly nicht aufgelöst werden kann
        // (System.NotSupportedException: "Could not activate JNI Handle ... PlaybackService").
        public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
        {
            base.OnStartCommand(intent, flags, startId);

            // intent == null bedeutet: das OS hat den Service nach einem Prozess-Kill
            // selbst neu gestartet (kein Nutzer-/App-getriggerter Start).
            if (intent == null)
            {
                try { StopSelf(startId); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                return StartCommandResult.NotSticky;
            }

            return StartCommandResult.NotSticky;
        }

        public override void OnUpdateNotification(MediaSession? session, bool startInForegroundRequired)
        {
            if (_isServiceDestroyed) return;

            try
            {
                base.OnUpdateNotification(session, startInForegroundRequired);

                if (session?.Player?.CurrentMediaItem?.MediaId == null) return;

                var mediaId = session.Player.CurrentMediaItem.MediaId;
                if (int.TryParse(mediaId, out int stationID) && 
                    stationID >= 0 && 
                    MPlayer.PlayerController != null)
                {
                    MPlayer.SetPlayingStation(stationID);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}