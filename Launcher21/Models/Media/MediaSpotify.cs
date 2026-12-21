using Android.Content;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Networking;
using Newtonsoft.Json;
using SpotifyAPI.Web;
using SpotifyAPI.Web.Auth;
using System.Text;
using System.Text.Json;
using static SpotifyAPI.Web.Scopes;
using IOPath = System.IO.Path;

namespace Launcher21
{
    public static class SpotifyPlayer
    {
        private const int SpotifyStartTime = 5; // Seconds for spotify to start
        private const int PlaylistIDOffset = 1000000;
        private const int SpotifyStatusCheckOnAction = 2; // Checking after X seconds when command is sent to Spotify
        private const int SpotifyStatusCheckPlaying = 10; // Checking every X seconds while Spotify is playing
        private const int SpotifyStatusCheckNotPlaying = 60; // Checking every X seconds while Spotify is not playing
        private const int SpotifyStatusIgnoreAfterUserAction = 4; // Ignore Spotify polling for X seconds after user pressed Play/Pause/Shuffle

        private static DateTime _ignoreStatusUntil = DateTime.MinValue;

        private static void IgnoreStatusAfterUserAction()
        {
            _ignoreStatusUntil = DateTime.Now.AddSeconds(SpotifyStatusIgnoreAfterUserAction);
            new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
            {
                try { CheckStatus(); }
                catch (Exception ex) { LogError("CheckStatus delayed", ex); }
            }, SpotifyStatusIgnoreAfterUserAction * 1000 + 500);
        }
        private const string CredentialsFileName = "spotifycredentials.json";
        private const string FavoritesFileName = "spotifyfavorites.json";

        public static event EventHandler<MPlayerStatus>? StatusChanged;
        /// <summary>Wird nach erfolgreicher Neu-Authentifizierung ausgelöst (UI-Thread).</summary>
        public static event EventHandler? Authenticated;
        
        public static MediaPlayerStatus PlayerCurrentStatus { get; private set; } = MediaPlayerStatus.stopped;
        public static int PlayingStationID { get; private set; } = 0;
        public static bool SpotifyConnected { get; private set; } = false;
        public static bool ShuffleMode => _spotifyShuffleMode;

        private static SpotifyClient? _spotify;
        private static readonly SimpleStorage _spotifyKeyStorage = new("SpotifyClientId");

        /// <summary>
        /// Returns the Spotify Client-ID: user-supplied key from storage takes priority,
        /// falls back to the bundled resource key.
        /// </summary>
        public static string GetSpotifyClientId()
        {
            var userKey = _spotifyKeyStorage.Get("UserSpotifyClientId", "");
            if (!string.IsNullOrEmpty(userKey)) return userKey;
            try { return Android.App.Application.Context.Resources?.GetString(Resource.String.spotify_client_id) ?? ""; }
            catch { return ""; }
        }

        public static bool HasSpotifyClientId() => GetSpotifyClientId().Length > 0;

        /// <summary>Returns true if a real Spotify Client-ID is bundled via secrets (not a placeholder).</summary>
        public static bool HasBundledSpotifyClientId()
        {
            try
            {
                var key = Android.App.Application.Context.Resources?.GetString(Resource.String.spotify_client_id) ?? "";
                return key.Length > 0 && !key.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>Saves a user-supplied Spotify Client-ID. Pass empty string to clear.</summary>
        public static void SetSpotifyClientId(string clientId) =>
            _spotifyKeyStorage.Put("UserSpotifyClientId", clientId.Trim());

        // IMPORTANT: do NOT initialize EmbedIOAuthServer in the static field
        // initializer. Constructing the server binds TCP port 8888 and spins up
        // worker threads, and the static type-initializer runs synchronously on
        // the first thread that touches *any* SpotifyPlayer member -- including
        // a harmless "SpotifyPlayer.StatusChanged += ..." subscription from
        // MediaRadio.OnCreateView on the UI thread. That blocks the UI thread
        // long enough to cause an ANR the first time the user opens the Media
        // tab. We therefore lazy-create the server on first actual use (which
        // only happens during the auth flow on a background task).
        private static EmbedIOAuthServer? _callbackServer;
        private static readonly object _callbackServerLock = new();

        private static EmbedIOAuthServer CallbackServer
        {
            get
            {
                if (_callbackServer is not null) return _callbackServer;
                lock (_callbackServerLock)
                {
                    _callbackServer ??= new EmbedIOAuthServer(new Uri("http://127.0.0.1:8888/callback"), 8888);
                }
                return _callbackServer;
            }
        }

        private static string _spotifyDeviceID = "";
        private static string _spotifyCurrentTrackID = "";
        private static bool _spotifyShuffleMode = false;
        private static bool _spotifyShuffleModeLastSent = false;
        private static System.Timers.Timer? _timerStatus;
        private static bool _doMonitoring = false;
        private static bool _isDisposed = false;
        private static readonly object _lockObject = new();
        private static HashSet<string> _favoriteUris = [];

        public static async Task<bool> Init(bool reConnect = false)
        {
            if (_isDisposed)
            {
                LogError("Init", new ObjectDisposedException(nameof(SpotifyPlayer)));
                return false;
            }

            try
            {
                bool retVal = false;
                if (Connectivity.NetworkAccess == NetworkAccess.Internet)
                {
                    if (!string.IsNullOrEmpty(GetSpotifyClientId()))
                    {
                        if (!reConnect && IsCredentialsFilePresent())
                        {
                            await StartConnection();
                        }
                        else
                        {
                            await StartAuthentication();
                        }
                        InitMPlayerEvent();
                        retVal = SpotifyConnected;
                    }
                    else
                    {
                        LogError("Init", new InvalidOperationException("SpotifyClientId is null or empty"));
                    }
                }
                return retVal;
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
                return false;
            }
        }

        public static async Task<bool> Disconnect(bool reConnect = false)
        {
            try
            {
                lock (_lockObject)
                {
                    _spotify = null;
                    SpotifyConnected = false;
                }

                if (IsCredentialsFilePresent())
                {
                    // Delete credential file
                    string filePath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), CredentialsFileName);
                    if (System.IO.File.Exists(filePath))
                    {
                        System.IO.File.Delete(filePath);
                    }
                }

                SimpleStorage storageUserSettings = new SimpleStorage("UserSettings");
                storageUserSettings.Put("MediaSpotifyConnected", false);
                await DataPoolMedia.Init(true);
                return true;
            }
            catch (Exception ex)
            {
                LogError("Disconnect", ex);
                return false;
            }
        }

        private static async Task StartConnection()
        {
            try
            {
                var token = ReadCredentials();
                if (token is null)
                {
                    LogError("StartConnection", new InvalidOperationException("Failed to read credentials"));
                    return;
                }

                if (string.IsNullOrEmpty(token.RefreshToken))
                {
                    // Token without refresh token cannot be renewed - require new login
                    LogError("StartConnection", new InvalidOperationException("Refresh token missing - reconnect required"));
                    SpotifyConnected = false;
                    new SimpleStorage("UserSettings").Put("MediaSpotifyConnected", false);
                    return;
                }

                string refreshToken = token.RefreshToken;
                var authenticator = new PKCEAuthenticator(GetSpotifyClientId(), token);
                authenticator.TokenRefreshed += (sender, refreshed) =>
                {
                    if (string.IsNullOrEmpty(refreshed.RefreshToken))
                        refreshed.RefreshToken = refreshToken;
                    else
                        refreshToken = refreshed.RefreshToken;
                    SaveCredentials(refreshed).ConfigureAwait(false);
                };

                var config = SpotifyClientConfig.CreateDefault()
                    .WithAuthenticator(authenticator)
                    .WithRetryHandler(new SimpleRetryHandler() { RetryAfter = TimeSpan.FromSeconds(1) });
                
                _spotify = new SpotifyClient(config);

                SimpleStorage storageUserSettings = new("UserSettings");

                lock (_lockObject)
                {
                    if (_spotify is not null)
                    {
                        SpotifyConnected = true;
                        storageUserSettings.Put("MediaSpotifyConnected", true);
                    }
                    else
                    {
                        SpotifyConnected = false;
                        storageUserSettings.Put("MediaSpotifyConnected", false);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("StartConnection", ex);
                SpotifyConnected = false;
            }
        }

        private static async Task StartAuthentication()
        {
            try
            {
                var (verifier, challenge) = PKCEUtil.GenerateCodes();

                var callbackServer = CallbackServer;
                await callbackServer.Start().ConfigureAwait(false);
                callbackServer.AuthorizationCodeReceived += async (sender, response) =>
                {
                    try
                    {
                        await callbackServer.Stop().ConfigureAwait(false);
                        var token = await new OAuthClient().RequestToken(
                            new PKCETokenRequest(GetSpotifyClientId(), response.Code, callbackServer.BaseUri, verifier))
                            .ConfigureAwait(false);

                        await SaveCredentials(token).ConfigureAwait(false);
                        await StartConnection().ConfigureAwait(false);
                        if (SpotifyConnected)
                        {
                            new Android.OS.Handler(Android.OS.Looper.MainLooper!).Post(() =>
                            {
                                try { Authenticated?.Invoke(null, EventArgs.Empty); }
                                catch (Exception ex) { LogError("Authenticated", ex); }
                            });
                        }
                        await DataPoolMedia.Init(forceInit: true).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        LogError("AuthorizationCodeReceived", ex);
                    }
                };

                // Check if server is stopped latest after 5 minutes
                new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                {
                    try
                    {
                        _callbackServer?.Stop().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        LogError("CallbackServer timeout", ex);
                    }
                }, 300000);

                // Prepare Authorization request
                IList<string> scopeList = 
                [
                    UserReadPlaybackState, 
                    UserModifyPlaybackState, 
                    UserReadCurrentlyPlaying, 
                    Streaming, 
                    AppRemoteControl, 
                    PlaylistReadPrivate, 
                    UserReadPlaybackPosition
                ];
                if (PodcastsEnabled) scopeList.Add(UserLibraryRead);

                var request = new LoginRequest(callbackServer.BaseUri, GetSpotifyClientId(), LoginRequest.ResponseType.Code)
                {
                    CodeChallenge = challenge,
                    CodeChallengeMethod = "S256",
                    Scope = scopeList
                };

                var uri = request.ToUri();
                var myUri = Android.Net.Uri.Parse(uri.ToString());
                Intent launchIntent = new(Intent.ActionView, myUri);
                launchIntent.AddFlags(ActivityFlags.NewTask);
                Android.App.Application.Context.StartActivity(launchIntent);
            }
            catch (Exception ex)
            {
                LogError("StartAuthentication", ex);
            }
        }

        public static bool PodcastsEnabled => new SimpleStorage("UserSettings").Get("MediaSpotifyPodcasts", false);

        public static bool HasPodcastScope()
        {
            var token = ReadCredentials();
            if (token is null) return false;
            var scopes = (token.Scope ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return scopes.Contains(UserLibraryRead);
        }

        public static bool IsCredentialsFilePresent()
        {
            try
            {
                string path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), CredentialsFileName);
                return System.IO.File.Exists(path);
            }
            catch (Exception ex)
            {
                LogError("IsCredentialsFilePresent", ex);
                return false;
            }
        }

        private static async Task SaveCredentials(PKCETokenResponse token)
        {
            try
            {
                // Spotify may omit the refresh token on refresh responses - keep the previous one
                if (string.IsNullOrEmpty(token.RefreshToken) && ReadCredentials() is { } previous && !string.IsNullOrEmpty(previous.RefreshToken))
                    token.RefreshToken = previous.RefreshToken;

                string data = JsonConvert.SerializeObject(token);
                string filePath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), CredentialsFileName);
                
                using StreamWriter writer = new StreamWriter(filePath);
                await writer.WriteAsync(data);
            }
            catch (Exception ex)
            {
                LogError("SaveCredentials", ex);
            }
        }

        private static PKCETokenResponse? ReadCredentials()
        {
            try
            {
                string filePath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), CredentialsFileName);
                
                using StreamReader reader = new StreamReader(filePath);
                StringBuilder stringBuilder = new StringBuilder();
                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    stringBuilder.AppendLine(line);
                }
                string response = stringBuilder.ToString();

                var token = JsonConvert.DeserializeObject<PKCETokenResponse>(response);
                return token;
            }
            catch (Exception ex)
            {
                LogError("ReadCredentials", ex);
                return null;
            }
        }

        public static void StatusMonitoringEnDisable(bool enable)
        {
            try
            {
                lock (_lockObject)
                {
                    if (_spotify is not null && SpotifyConnected && enable && 
                        (MPlayer.PlayerCurrentStatus == MediaPlayerStatus.stopped || MPlayer.PlayingSource == MediaCategory.Video))
                    {
                        _doMonitoring = true;
                        if (_timerStatus is null || !_timerStatus.Enabled) 
                        { 
                            TimerStatusStart(); 
                        }
                    }
                    else
                    {
                        _doMonitoring = false;
                        if (_timerStatus is not null && _timerStatus.Enabled) 
                        { 
                            TimerStatusStop(); 
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("StatusMonitoringEnDisable", ex);
            }
        }

        public static async void PlayPlayList(MediaStation playList)
        {
            if (playList is null)
            {
                LogError("PlayPlayList", new ArgumentNullException(nameof(playList)));
                return;
            }

            try
            {
                if (_spotify is null || !SpotifyConnected) return;

                // Set PlayingStationID immediately so ButtonPlayClick can detect
                // an active Spotify session before the async startup completes
                PlayingStationID = playList.ID;
                PlayerCurrentStatus = MediaPlayerStatus.loading;
                StatusChanged?.Invoke(null, new MPlayerStatus(PlayingStationID, MediaCategory.Spotify, PlayerCurrentStatus));

                switch (await CheckToStartSpotifyOnThisDevice(playList.MediaLink))
                {
                    case -1: // Error
                        PlayingStationID = 0;
                        TimerStatusStop();
                        break;

                    case 0: // Spotify not running but started
                        // Wait for Spotify to start
                        new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(async () =>
                        {
                            try
                            {
                                await StartPlaybackOnThisDevice(playList.MediaLink);
                                PlayingStationID = playList.ID;
                                
                                new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                                {
                                    try { CheckStatus(); }
                                    catch (Exception ex) { LogError("CheckStatus delayed", ex); }
                                }, SpotifyStatusCheckOnAction * 1000);
                            }
                            catch (Exception ex)
                            {
                                LogError("PlayPlayList delayed start", ex);
                            }
                        }, SpotifyStartTime * 1000);
                        break;

                    default: // Spotify running
                        await StartPlaybackOnThisDevice(playList.MediaLink);
                        PlayingStationID = playList.ID;
                        
                        new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                        {
                            try { CheckStatus(); }
                            catch (Exception ex) { LogError("CheckStatus delayed", ex); }
                        }, SpotifyStatusCheckOnAction * 1000);
                        break;
                }
            }
            catch (Exception ex)
            {
                LogError("PlayPlayList", ex);
            }
        }

        private static void InitMPlayerEvent()
        {
            try
            {
                MPlayer.StatusChanged -= MPlayerStatusChanged;
                MPlayer.StatusChanged += MPlayerStatusChanged;
            }
            catch (Exception ex)
            {
                LogError("InitMPlayerEvent", ex);
            }
        }

        private static void MPlayerStatusChanged(object? sender, MPlayerStatus state)
        {
            try
            {
                if (state is null) return;

                if (state.Status is MediaPlayerStatus.playing or MediaPlayerStatus.loading)
                {
                    // RelaxVideo and Spotify coexist — don't touch Spotify API
                    if (state.Source == MediaCategory.Video
                        || MPlayer.PlayingSource == MediaCategory.Video
                        || DataPoolMedia.GetStationSourceType(state.StationID) == MediaCategory.Video)
                        return;

                    // Other sources (Radio, TV): stop Spotify
                    Stop(false);
                    TimerStatusStop();
                }
                else if (state.Status == MediaPlayerStatus.stopped)
                {
                    if (_doMonitoring) 
                    { 
                        TimerStatusStart(); 
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("MPlayerStatusChanged", ex);
            }
        }

        public static async void PlayPause()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return;

                // Optimistic: switch state immediately and ignore polling for a moment
                bool pause = PlayerCurrentStatus is MediaPlayerStatus.playing or MediaPlayerStatus.loading;
                PlayerCurrentStatus = pause ? MediaPlayerStatus.paused : MediaPlayerStatus.playing;
                IgnoreStatusAfterUserAction();
                StatusChanged?.Invoke(null, new MPlayerStatus(PlayingStationID, MediaCategory.Spotify, PlayerCurrentStatus, _spotifyShuffleMode));

                if (pause)
                {
                    await _spotify.Player.PausePlayback();
                }
                else
                {
                    await _spotify.Player.ResumePlayback();
                }
            }
            catch (Exception ex)
            {
                LogError("PlayPause", ex);
            }
        }

        public static async void Stop(bool sendEvent = true)
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return;

                await _spotify.Player.PausePlayback();
                PlayingStationID = 0;
                
                if (sendEvent) 
                { 
                    StatusChanged?.Invoke(null, new MPlayerStatus(PlayingStationID, MediaCategory.Spotify, PlayerCurrentStatus)); 
                }
                
                new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                {
                    try { CheckStatus(); }
                    catch (Exception ex) { LogError("CheckStatus delayed", ex); }
                }, SpotifyStatusCheckOnAction * 1000);
            }
            catch (Exception ex)
            {
                LogError("Stop", ex);
            }
        }

        /// <summary>
        /// Resumes Spotify at its current position after a Relax video took over the audio output.
        /// </summary>
        public static async Task ResumeAfterVideoStart()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return;

                for (int attempt = 0; attempt < 3; attempt++)
                {
                    await Task.Delay(1500).ConfigureAwait(false);
                    if (await IsPlaying().ConfigureAwait(false)) break;

                    try { await _spotify.Player.ResumePlayback().ConfigureAwait(false); }
                    catch (Exception ex) { LogError("ResumeAfterVideoStart", ex); }
                }

                new Android.OS.Handler(Android.OS.Looper.MainLooper!).Post(() =>
                {
                    try { CheckStatus(); }
                    catch (Exception ex) { LogError("CheckStatus resume", ex); }
                });
            }
            catch (Exception ex)
            {
                LogError("ResumeAfterVideoStart", ex);
            }
        }

        public static async Task<bool> IsPlaying()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return false;

                var request = new PlayerCurrentPlaybackRequest { };
                var playback = await _spotify.Player.GetCurrentPlayback(request).ConfigureAwait(false);
                
                return playback?.IsPlaying ?? false;
            }
            catch (Exception ex)
            {
                LogError("IsPlaying", ex);
                return false;
            }
        }

        public static async void ShuffleSet(bool shuffle)
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return;

                var request = new PlayerShuffleRequest(shuffle);
                await _spotify.Player.SetShuffle(request);
                
                new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                {
                    try { CheckStatus(); }
                    catch (Exception ex) { LogError("CheckStatus delayed", ex); }
                }, SpotifyStatusCheckOnAction * 1000);
            }
            catch (Exception ex)
            {
                LogError("ShuffleSet", ex);
            }
        }

        public static void ShuffleToggle()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return;

                _spotifyShuffleMode = !_spotifyShuffleMode;
                _spotifyShuffleModeLastSent = _spotifyShuffleMode;
                IgnoreStatusAfterUserAction();
                var request = new PlayerShuffleRequest(_spotifyShuffleMode);
                _spotify.Player.SetShuffle(request);
            }
            catch (Exception ex)
            {
                LogError("ShuffleToggle", ex);
            }
        }

        public static async Task<bool> ShuffleGet()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return false;

                var request = new PlayerCurrentPlaybackRequest { };
                var playback = await _spotify.Player.GetCurrentPlayback(request).ConfigureAwait(false);
                
                return playback?.ShuffleState ?? false;
            }
            catch (Exception ex)
            {
                LogError("ShuffleGet", ex);
                return false;
            }
        }

        public static async Task<string> GetCurrentTrackName()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return "";

                var request = new PlayerCurrentlyPlayingRequest { };
                var playback = await _spotify.Player.GetCurrentlyPlaying(request);
                
                if (playback is null) return "";

                return playback.Item switch
                {
                    FullTrack track => track.Name,
                    FullEpisode episode => episode.Name,
                    FullShow show => show.Name,
                    _ => ""
                };
            }
            catch (Exception ex)
            {
                LogError("GetCurrentTrackName", ex);
                return "";
            }
        }

        public static async Task<string> GetCurrentTrackIconUrl()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return "";

                var request = new PlayerCurrentlyPlayingRequest { };
                var playback = await _spotify.Player.GetCurrentlyPlaying(request);
                
                if (playback is null) return "";

                return playback.Item switch
                {
                    FullTrack track when track.Album.Images is not null && track.Album.Images.Count > 0 
                        => track.Album.Images[^1].Url,
                    FullEpisode episode when episode.Images is not null && episode.Images.Count > 0 
                        => episode.Images[^1].Url,
                    FullShow show when show.Images is not null && show.Images.Count > 0 
                        => show.Images[^1].Url,
                    _ => ""
                };
            }
            catch (Exception ex)
            {
                LogError("GetCurrentTrackIconUrl", ex);
                return "";
            }
        }

        public static async void PlayNext()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return;

                await _spotify.Player.SkipNext();
                
                new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                {
                    try { CheckStatus(); }
                    catch (Exception ex) { LogError("CheckStatus delayed", ex); }
                }, SpotifyStatusCheckOnAction * 1000);
            }
            catch (Exception ex)
            {
                LogError("PlayNext", ex);
            }
        }

        public static async void PlayPrevious()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return;

                await _spotify.Player.SkipPrevious();
                
                new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                {
                    try { CheckStatus(); }
                    catch (Exception ex) { LogError("CheckStatus delayed", ex); }
                }, SpotifyStatusCheckOnAction * 1000);
            }
            catch (Exception ex)
            {
                LogError("PlayPrevious", ex);
            }
        }

        private static void BringLauncherToFront()
        {
            try
            {
                var packageManager = Android.App.Application.Context.PackageManager;
                if (packageManager is null) return;

                Intent? launchIntent = packageManager.GetLaunchIntentForPackage(Android.App.Application.Context.PackageName!);
                if (launchIntent is not null)
                {
                    launchIntent.SetFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);
                    Android.App.Application.Context.StartActivity(launchIntent);
                }
            }
            catch (Exception ex)
            {
                LogError("BringLauncherToFront", ex);
            }
        }

        /// <summary>True, if the Spotify app is installed on this device.</summary>
        public static bool IsSpotifyInstalled()
        {
            try
            {
                return Android.App.Application.Context.PackageManager?.GetLaunchIntentForPackage("com.spotify.music") is not null;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Starts the context on this device. Refreshes the device ID, transfers playback to it
        /// and verifies that playback really started; retries a few times otherwise.
        /// </summary>
        private static async Task<bool> StartPlaybackOnThisDevice(string contextUri)
        {
            const int maxAttempts = 3;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    if (_spotify is null || !SpotifyConnected) return false;

                    string deviceId = await GetCurrentDeviceID();
                    if (string.IsNullOrEmpty(deviceId))
                    {
                        await Task.Delay(2000);
                        continue;
                    }

                    try
                    {
                        await _spotify.Player.TransferPlayback(new PlayerTransferPlaybackRequest(new List<string> { deviceId }) { Play = false });
                        await Task.Delay(500);
                    }
                    catch (Exception ex) { LogError("StartPlaybackOnThisDevice transfer", ex); }

                    await _spotify.Player.ResumePlayback(new PlayerResumePlaybackRequest
                    {
                        ContextUri = contextUri,
                        DeviceId = deviceId
                    });

                    await Task.Delay(1500);
                    if (await IsPlaying()) return true;
                }
                catch (Exception ex)
                {
                    LogError("StartPlaybackOnThisDevice", ex);
                    await Task.Delay(1500);
                }
            }
            return false;
        }

        private static async Task<int> CheckToStartSpotifyOnThisDevice(string playUri = "")
        {
            try
            {
                if (await GetCurrentDeviceID() == "") // Spotify not running
                {
                    if (playUri == "")
                    {
                        var packageManager = Android.App.Application.Context.PackageManager;
                        if (packageManager is null) return -1;

                        Intent? spLaunchIntent = packageManager.GetLaunchIntentForPackage("com.spotify.music");
                        if (spLaunchIntent is not null)
                        {
                            spLaunchIntent.SetFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);
                            Android.App.Application.Context.StartActivity(spLaunchIntent);
                        }
                    }
                    else
                    {
                        playUri = playUri + ":play";
                        Intent launchIntent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(playUri));
                        launchIntent.AddFlags(ActivityFlags.NewTask);
                        Android.App.Application.Context.StartActivity(launchIntent);
                    }
                    
                    new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                    {
                        try { BringLauncherToFront(); }
                        catch (Exception ex) { LogError("BringLauncherToFront delayed", ex); }
                    }, SpotifyStartTime * 1000);
                    
                    return 0;
                }
                return 1; // ok
            }
            catch (Exception ex)
            {
                LogError("CheckToStartSpotifyOnThisDevice", ex);
                return -1;
            }
        }

        // Get the spotify device id of the current device
        public static async Task<string> GetCurrentDeviceID()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return "";

                string myDeviceName = Microsoft.Maui.Devices.DeviceInfo.Name;
                string myDeviceModel = Microsoft.Maui.Devices.DeviceInfo.Model;

                var devices = await _spotify.Player.GetAvailableDevices();
                if (devices.Devices.Count > 0)
                {
                    // Match by name/model; Spotify often reports Build.MODEL instead of the user device name
                    var device = devices.Devices.FirstOrDefault(d => string.Equals(d.Name, myDeviceName, StringComparison.OrdinalIgnoreCase))
                        ?? devices.Devices.FirstOrDefault(d => !string.IsNullOrEmpty(myDeviceModel) && string.Equals(d.Name, myDeviceModel, StringComparison.OrdinalIgnoreCase))
                        ?? devices.Devices.FirstOrDefault(d => d.Id == _spotifyDeviceID)
                        ?? devices.Devices.FirstOrDefault(d => d.Type is "Smartphone" or "Tablet");
                    if (device?.Id is not null)
                    {
                        _spotifyDeviceID = device.Id;
                        return device.Id;
                    }
                }
                return "";
            }
            catch (Exception ex)
            {
                LogError("GetCurrentDeviceID", ex);
                return "";
            }
        }

        public static async Task<List<MediaStation>?> GetPlaylists()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return null;

                IList<FullPlaylist> playlists = await _spotify.PaginateAll(await _spotify.Playlists.CurrentUsers().ConfigureAwait(false)).ConfigureAwait(false) ?? [];

                List<MediaStation> mediaItems = [];
                int nextID = PlaylistIDOffset;
                
                foreach (FullPlaylist playlist in playlists)
                {
                    MediaStation mediaItem;
                    // ? FIX: Use FIRST image (largest) instead of LAST (smallest)
                    // Spotify returns images sorted by size: largest first
                    string imageUrl = playlist.Images is not null && playlist.Images.Count > 0 
                        ? playlist.Images[0].Url  // ? Index 0 = largest image
                        : "";
                    
                    string dateString = $"{DateTime.Now.Month}/{DateTime.Now.Day}/{DateTime.Now.Year}";
                    
                    mediaItem = new MediaStation(
                        id: nextID, 
                        label: playlist.Name ?? "", 
                        description: "", 
                        category: "spotify", 
                        icon: "spotify", 
                        iconLink: imageUrl, 
                        streamLink: playlist.Uri!, 
                        mediaLink: playlist.Uri!, 
                        mediaLinkLastCheck: dateString,
                        sortPosition: nextID, 
                        sortPositionDefault: nextID, 
                        favorite: false, 
                        favoriteDefault: false, 
                        favoriteSortPosition: nextID, 
                        favoriteSortPositionDefault: nextID, 
                        favoriteButtonShow: true, 
                        calls: 0, 
                        repeatMode: 0, 
                        isPlaying: false);
                    
                    mediaItems.Add(mediaItem);
                    nextID += 1;
                }

                // Saved podcasts (requires scope user-library-read)
                if (PodcastsEnabled) try
                {
                    var shows = await _spotify.PaginateAll(await _spotify.Library.GetShows().ConfigureAwait(false)).ConfigureAwait(false);
                    string dateString = $"{DateTime.Now.Month}/{DateTime.Now.Day}/{DateTime.Now.Year}";
                    foreach (var saved in shows ?? [])
                    {
                        var show = saved.Show;
                        if (show?.Uri is null) continue;
                        string imageUrl = show.Images is not null && show.Images.Count > 0 ? show.Images[0].Url : "";
                        mediaItems.Add(new MediaStation(
                            id: nextID, label: show.Name ?? "", description: show.Publisher ?? "",
                            category: "spotify", icon: "spotify", iconLink: imageUrl,
                            streamLink: show.Uri, mediaLink: show.Uri, mediaLinkLastCheck: dateString,
                            sortPosition: nextID, sortPositionDefault: nextID,
                            favorite: false, favoriteDefault: false,
                            favoriteSortPosition: nextID, favoriteSortPositionDefault: nextID,
                            favoriteButtonShow: true, calls: 0, repeatMode: 0, isPlaying: false));
                        nextID += 1;
                    }
                }
                catch (Exception ex)
                {
                    LogError("GetPlaylists Shows", ex);
                }
                return mediaItems;
            }
            catch (Exception ex)
            {
                LogError("GetPlaylists", ex);
                return null;
            }
        }

        private static void TimerStatusStart()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected) return;

                lock (_lockObject)
                {
                    if (_timerStatus is null)
                    {
                        _timerStatus = new System.Timers.Timer(SpotifyStatusCheckPlaying * 1000);
                        _timerStatus.Elapsed -= TimerStatusTick;
                        _timerStatus.Elapsed += TimerStatusTick;
                    }
                    _timerStatus.Start();
                }
            }
            catch (Exception ex)
            {
                LogError("TimerStatusStart", ex);
            }
        }

        private static void TimerStatusStop()
        {
            try
            {
                lock (_lockObject)
                {
                    if (_timerStatus is not null)
                    {
                        _timerStatus.Stop();
                        // ? FIX: Removed disposal here - timer is reused, dispose only in Dispose()
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("TimerStatusStop", ex);
            }
        }

        private static void TimerStatusTick(object? sender, System.Timers.ElapsedEventArgs e)
        {
            try
            {
                CheckStatus();
            }
            catch (Exception ex)
            {
                LogError("TimerStatusTick", ex);
            }
        }

        private static async void CheckStatus()
        {
            try
            {
                if (_spotify is null || !SpotifyConnected || !_doMonitoring) return;

                // User just changed state: keep optimistic UI, poll again later
                if (DateTime.Now < _ignoreStatusUntil) return;

                TimerStatusStop();
                
                if (Platform.CurrentActivity is null) return;

                await Task.Run(async () =>
                {
                    try
                    {
                        bool myIsPlaying = false;
                        bool myIsShuffle = false;
                        string myTrackID = "";
                        string myTrackArtist = "";
                        string myTrackLabel = "";
                        string myTrackImageLink = "";

                        var request = new PlayerCurrentPlaybackRequest { };
                        CurrentlyPlayingContext? playback = await _spotify!.Player.GetCurrentPlayback(request).ConfigureAwait(false);

                        if (playback is not null)
                        {
                            myIsShuffle = playback.ShuffleState;
                            _spotifyShuffleMode = myIsShuffle;
                        }

                        if (playback is not null && playback.IsPlaying)
                        {
                            myIsPlaying = true;

                            switch (playback.Item)
                            {
                                case FullTrack track:
                                    myTrackID = track.Id;
                                    myTrackLabel = track.Name;
                                    if (track.Artists.Count > 0)
                                    {
                                        myTrackArtist = track.Artists[0].Name;
                                    }
                                    if (track.Album.Images.Count > 0) 
                                    { 
                                        myTrackImageLink = track.Album.Images[0].Url; 
                                    }
                                    break;
                                    
                                case FullEpisode episode:
                                    myTrackID = episode.Id;
                                    myTrackLabel = episode.Name;
                                    if (episode.Images.Count > 0) 
                                    { 
                                        myTrackImageLink = episode.Images[0].Url; 
                                    }
                                    break;
                                    
                                case FullShow show:
                                    myTrackID = show.Id;
                                    myTrackLabel = show.Name;
                                    if (show.Images.Count > 0) 
                                    { 
                                        myTrackImageLink = show.Images[0].Url; 
                                    }
                                    break;
                            }
                        }

                        if (_timerStatus is not null)
                        {
                            if (playback is null || !myIsPlaying)
                            {
                                // While still waiting for playback to confirm, retry quickly instead of backing off
                                _timerStatus.Interval = PlayerCurrentStatus == MediaPlayerStatus.loading
                                    ? SpotifyStatusCheckOnAction * 1000
                                    : SpotifyStatusCheckNotPlaying * 1000;
                            }
                            else
                            {
                                _timerStatus.Interval = SpotifyStatusCheckPlaying * 1000;
                            }
                        }

                        bool send = false;

                        if (myIsPlaying)
                        {
                            if (PlayerCurrentStatus != MediaPlayerStatus.playing)
                            {
                                PlayerCurrentStatus = MediaPlayerStatus.playing;
                                send = true;
                            }
                        }
                        else if (!myIsPlaying && PlayingStationID > 0)
                        {
                            // Only transition to 'paused' from 'playing' — never override 'loading',
                            // because the Spotify API may not yet reflect the play command.
                            if (PlayerCurrentStatus == MediaPlayerStatus.playing)
                            {
                                PlayerCurrentStatus = MediaPlayerStatus.paused;
                                send = true;
                            }
                        }
                        else
                        {
                            if (PlayerCurrentStatus != MediaPlayerStatus.stopped)
                            {
                                PlayerCurrentStatus = MediaPlayerStatus.stopped;
                                send = true;
                            }
                        }

                        if (myTrackID != _spotifyCurrentTrackID)
                        {
                            _spotifyCurrentTrackID = myTrackID;
                            send = true;
                        }

                        if (myIsShuffle != _spotifyShuffleModeLastSent)
                        {
                            _spotifyShuffleModeLastSent = myIsShuffle;
                            send = true;
                        }

                        // Post to UI thread for event
                        if (send)
                        {
                            Platform.CurrentActivity?.RunOnUiThread(() =>
                            {
                                try
                                {
                                    StatusChanged?.Invoke(null, new MPlayerStatus(PlayingStationID, MediaCategory.Spotify, 
                                        PlayerCurrentStatus, myIsShuffle, myTrackArtist, myTrackLabel, myTrackImageLink));
                                }
                                catch (Exception ex)
                                {
                                    LogError("CheckStatus Event", ex);
                                }
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("CheckStatus Task", ex);
                    }
                }).ConfigureAwait(false);
                
                TimerStatusStart(); // Restart timer
            }
            catch (Exception ex)
            {
                LogError("CheckStatus", ex);
            }
        }

        public static void Dispose()
        {
            try
            {
                lock (_lockObject)
                {
                    _isDisposed = true;
                    
                    TimerStatusStop();
                    
                    // ? FIX: Proper Timer disposal
                    if (_timerStatus is not null)
                    {
                        try
                        {
                            _timerStatus.Stop();
                            _timerStatus.Elapsed -= TimerStatusTick;
                            _timerStatus.Dispose();
                            _timerStatus = null;
                        }
                        catch (Exception ex)
                        {
                            LogError("Dispose Timer", ex);
                        }
                    }

                    MPlayer.StatusChanged -= MPlayerStatusChanged;
                    
                    _spotify = null;
                    SpotifyConnected = false;
                    
                    try
                    {
                        _callbackServer?.Dispose();
                    }
                    catch (Exception ex)
                    {
                        LogError("Dispose CallbackServer", ex);
                    }
                }
                
                GC.SuppressFinalize(typeof(SpotifyPlayer));
            }
            catch (Exception ex)
            {
                LogError("Dispose", ex);
            }
        }

        /// <summary>
        /// Marks a Spotify playlist as favorite and persists the change.
        /// </summary>
        public static async Task SetFavorite(string mediaLink, bool isFavorite)
        {
            try
            {
                if (string.IsNullOrEmpty(mediaLink)) return;

                if (isFavorite)
                {
                    _favoriteUris.Add(mediaLink);
                }
                else
                {
                    _favoriteUris.Remove(mediaLink);
                }

                await SaveFavorites();
            }
            catch (Exception ex)
            {
                LogError("SetFavorite", ex);
            }
        }

        /// <summary>
        /// Checks if a Spotify playlist URI is marked as favorite.
        /// </summary>
        public static bool IsFavorite(string mediaLink)
        {
            try
            {
                return !string.IsNullOrEmpty(mediaLink) && _favoriteUris.Contains(mediaLink);
            }
            catch (Exception ex)
            {
                LogError("IsFavorite", ex);
                return false;
            }
        }

        public static async Task LoadFavorites()
        {
            try
            {
                string filePath = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FavoritesFileName);
                if (!System.IO.File.Exists(filePath))
                {
                    _favoriteUris = [];
                    return;
                }

                string json = await System.IO.File.ReadAllTextAsync(filePath);
                _favoriteUris = System.Text.Json.JsonSerializer.Deserialize<HashSet<string>>(json) ?? [];
            }
            catch (Exception ex)
            {
                LogError("LoadFavorites", ex);
                _favoriteUris = [];
            }
        }

        private static async Task SaveFavorites()
        {
            try
            {
                string filePath = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FavoritesFileName);
                string json = System.Text.Json.JsonSerializer.Serialize(_favoriteUris);
                await System.IO.File.WriteAllTextAsync(filePath, json);
            }
            catch (Exception ex)
            {
                LogError("SaveFavorites", ex);
            }
        }

        private static void LogError(string methodName, Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SpotifyPlayer.{methodName}: {ex}");
        }
    }
}
