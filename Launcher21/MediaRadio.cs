using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.Media;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Android.Widget;
using Google.Android.Material.FloatingActionButton;
using Microsoft.Maui.ApplicationModel;
using System.Drawing;
using System.Net;

namespace Launcher21
{
    public class MediaRadio : AndroidX.Fragment.App.Fragment
    {
        private const int DataRefreshIntervalSeconds = 30;
        private const int FadeDurationMs = 500;
        private const int StationSwitchDebounceMs = 300;
        private const int InitTimeoutSeconds = 15; // Safety timeout for stuck _isInitializing
        private const int StreamConnectionTimeoutMs = 15000; // Safety timeout for stuck/geo-blocked streams

        private readonly ModuleParentPageInfo _parentPage;
        private readonly bool _favoritesPrefered;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private readonly object _initLock = new();

        private SimpleStorage? _settings;
        private View? _view;
        private Size _viewSize;
        private bool _viewIsDrawn;
        private MediaAlbumAdapter? _dataAdapter;
        private bool _isPlaying;
        private Handler? _mainHandler;

        private DateTime _updateLastTime = DateTime.MinValue;
        private DateTime _updateLastTry = DateTime.MinValue;
        private DateTime _lastStationSwitchTime = DateTime.MinValue;

        private bool _visibleToUser;
        private bool _isInitializing;
        private bool _isInitialized;
        protected bool _isPlaylistSet;
        private bool _isDisposed;

        private Java.Lang.Runnable? _pendingPlayerRunnable;
        private Java.Lang.Runnable? _pendingConnectionTimeoutRunnable;
        private volatile int _playerOperationSequence;

        private VolumeChangeBroadcastReceiver? _volumeReceiver;

        public event EventHandler<double>? DisableViewPager;

        protected View? RootView => _view;
        protected MediaAlbumAdapter? DataAdapter => _dataAdapter;
        protected SimpleStorage? Settings => _settings;
        protected bool IsPlaying => _isPlaying;

        /// <summary>Media source handled by this page.</summary>
        protected virtual MediaCategory PageSource => MediaCategory.Radio;

        /// <summary>Storage key (in "Radio" storage) of the last playing station of this page.</summary>
        protected virtual string PlayingStationStorageKey => "PlayingStationID";

        /// <summary>View type used for adapter settings (sort, card size).</summary>
        protected virtual MediaView ViewType => MediaView.Radio;

        protected virtual List<MediaCategory> GetSourceList()
        {
            List<MediaCategory> sourceList = [];
            if (_settings is not null && (_settings.Get("MediaRadioShowLiveRadio", true) || RadioBrowserService.IsArdEnabled()))
            {
                sourceList.Add(MediaCategory.Radio);
            }
            return sourceList;
        }

        /// <summary>Station ID of the active (playing/paused/loading) station of this page's source, otherwise -1.</summary>
        protected virtual int GetActiveStationID() =>
            MPlayer.PlayingSource == MediaCategory.Radio && MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped
                ? MPlayer.PlayingStationID
                : -1;

        protected virtual bool IsSourcePlaying() =>
            MPlayer.PlayingSource == MediaCategory.Radio && MPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing;

        protected virtual bool IsStationPlaying(int stationID) =>
            MPlayer.PlayingSource == MediaCategory.Radio &&
            MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped &&
            MPlayer.PlayingStationID == stationID;

        /// <summary>Toggles pause/resume of the active source. Returns the new "playing" state or null if nothing is active.</summary>
        protected virtual bool? PauseResume()
        {
            if (MPlayer.PlayingSource == MediaCategory.Radio && MPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing)
            {
                MPlayer.Pause();
                return false;
            }
            if (MPlayer.PlayingSource == MediaCategory.Radio && MPlayer.PlayerCurrentStatus == MediaPlayerStatus.paused)
            {
                MPlayer.Play();
                return true;
            }
            return null;
        }

        protected virtual bool IgnoreStoppedEvent(MPlayerStatus state) => false;
        protected virtual bool IgnorePausedEvent(MPlayerStatus state) => false;
        protected virtual bool IgnoreForeignPlayingEvent(MPlayerStatus state) => false;
        protected virtual void OnSourcePlayingConfirmed() { }

        /// <summary>Called after data was loaded. Return true if the data load was restarted.</summary>
        protected virtual bool ReloadAfterDataSet() => false;

        protected virtual void ShowTrackInformation(MPlayerStatus state)
        {
            // Radio: keep the station name as title and show the ICY radiotext
            // as subtitle (where the static description would otherwise appear).
            if (_dataAdapter is not null && state.StationID != _dataAdapter.GetPlayingStationID())
            {
                _dataAdapter.SetPlayingStation(state.StationID);
                SetPlayingStation(_dataAdapter.GetStationByID(state.StationID));
            }
            SetPlayingRadiotext(state.TrackArtist, state.TrackLabel);
        }

        protected virtual void OnStopButtonPressed() => MediaPlayerStop();

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public MediaRadio() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.single; }

        public MediaRadio(ModuleParentPageInfo parentPage, bool favoritesPrefered = false, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single)
        {
            _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
            _viewFrameStyle = frameStyle;
            _favoritesPrefered = favoritesPrefered;
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            ResetState();
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                _view = inflater.Inflate(Resource.Layout.MediaRadio, null);
                ReleaseStaleAdapter();

                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                InitializeMainHandler();
                RegisterVolumeReceiver();
                Init();

                return _view;
            }
            catch (Exception ex)
            {
                LogError("OnCreateView", ex);
                return null;
            }
        }

        public override void OnDestroy()
        {
            try
            {
                _isDisposed = true;
                CleanupResources();
            }
            catch (Exception ex)
            {
                LogError("OnDestroy", ex);
            }
            finally
            {
                base.OnDestroy();
            }
        }

        // After ViewPager2 re-created this page's view, the adapter is still bound to the old
        // RecyclerView. Drop it so the next InitData binds a new adapter to the new view using
        // the already loaded DataPoolMedia data instead of waiting for the refresh interval.
        private void ReleaseStaleAdapter()
        {
            try
            {
                if (_dataAdapter is not null)
                {
                    _dataAdapter.ItemClick -= RadioOnItemClick;
                    _dataAdapter.DataSet -= DataSet;
                    _dataAdapter.Dispose();
                    _dataAdapter = null;
                }
                lock (_initLock)
                {
                    _isInitialized = false;
                    _isInitializing = false;
                }
                _viewIsDrawn = false;
            }
            catch (Exception ex)
            {
                LogError("ReleaseStaleAdapter", ex);
            }
        }

        public override void OnDestroyView()
        {
            try
            {
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                }
            }
            catch (Exception ex)
            {
                LogError("OnDestroyView", ex);
            }
            base.OnDestroyView();
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            
            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(0, 0); // Force reload
            }
        }

        private void InitializeMainHandler()
        {
            if (Looper.MainLooper is not null)
            {
                _mainHandler = new Handler(Looper.MainLooper);
            }
        }

        private void ResetState()
        {
            try
            {
                _viewIsDrawn = false;
                _visibleToUser = false;
                _isInitialized = false;
                _isInitializing = false;
                _isDisposed = false;
                _updateLastTime = DateTime.MinValue;

                // Safely check player status
                try
                {
                    _isPlaying = GetActiveStationID() >= 0;
                }
                catch (Exception)
                {
                    _isPlaying = false;
                }
            }
            catch (Exception ex)
            {
                LogError("ResetState", ex);
            }
        }

        private void CleanupResources()
        {
            try
            {
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                UnsubscribeFromEvents();
                UnregisterVolumeReceiver();

                // Cancel pending player operations
                CancelPendingPlayerOperations();

                if (_dataAdapter is not null)
                {
                    _dataAdapter.ItemClick -= RadioOnItemClick;
                    _dataAdapter.DataSet -= DataSet;
                    _dataAdapter.Dispose();
                    _dataAdapter = null;
                }

                _mainHandler = null;
                _settings = null;
                _view = null;
            }
            catch (Exception ex)
            {
                LogError("CleanupResources", ex);
            }
        }

        protected virtual void UnsubscribeFromEvents()
        {
            try
            {
                SafeUnsubscribe<FloatingActionButton>(Resource.Id.fabActionRadio, SwitchFavorites);

                MPlayer.StatusChanged -= PlayerStatusChanged;

                UnsubscribeMediaControlEvents();
            }
            catch (Exception ex)
            {
                LogError("UnsubscribeFromEvents", ex);
            }
        }

        private void SafeUnsubscribe<T>(int resourceId, EventHandler handler) where T : View
        {
            try
            {
                var view = _view?.FindViewById<T>(resourceId);
                if (view is not null)
                {
                    view.Click -= handler;
                }
            }
            catch (Exception ex)
            {
                LogError($"SafeUnsubscribe<{typeof(T).Name}>", ex);
            }
        }

        private void UnsubscribeMediaControlEvents()
        {
            if (_view is null) return;

            try
            {
                var playButton = _view.FindViewById<NeoCircleView>(Resource.Id.circleButtonMediaControlPlay);
                var prevButton = _view.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaControlPrevious);
                var stopButton = _view.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaControlStop);
                var nextButton = _view.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaControlNext);
                var seekBar = _view.FindViewById<SeekBar>(Resource.Id.seekBarMediaControlVolume);

                if (playButton is not null)
                {
                    playButton.Touch -= ButtonPlayClick;
                    playButton.Touch -= NeoButtonTouchEvent;
                }
                if (prevButton is not null)
                {
                    prevButton.Touch -= ButtonPreviousClick;
                    prevButton.Touch -= NeoButtonTouchEvent;
                }
                if (stopButton is not null)
                {
                    stopButton.Touch -= ButtonStopClick;
                    stopButton.Touch -= NeoButtonTouchEvent;
                }
                if (nextButton is not null)
                {
                    nextButton.Touch -= ButtonNextClick;
                    nextButton.Touch -= NeoButtonTouchEvent;
                }
                if (seekBar is not null)
                {
                    seekBar.ProgressChanged -= VolumeChanged;
                }
            }
            catch (Exception ex)
            {
                LogError("UnsubscribeMediaControlEvents", ex);
            }
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var currentSize = new Size(_view.Width, _view.Height);

                if (!_viewIsDrawn)
                {
                    _viewIsDrawn = true;
                    _viewSize = currentSize;
                    SetLayout();
                    if (_visibleToUser && !_isInitialized) InitData();
                }
                else if (ShouldUpdateLayout(currentSize))
                {
                    _viewSize = currentSize;
                    SetLayout();
                }
            }
            catch (Exception ex)
            {
                LogError("ViewTreeObserver_GlobalLayout", ex);
            }
        }

        private bool ShouldUpdateLayout(Size newSize) =>
            !AppLayout.VideoShowingFullScreen &&
            (newSize.Width != _viewSize.Width || newSize.Height != _viewSize.Height);

        private void Init()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                _settings = new SimpleStorage($"SettingsMedia{_parentPage.ModuleID}");

                SubscribeToEvents();
                InitMediaControl();
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
            }
        }

        protected virtual void SubscribeToEvents()
        {
            try
            {
                SafeSubscribe<FloatingActionButton>(Resource.Id.fabActionRadio, SwitchFavorites);

                MPlayer.StatusChanged -= PlayerStatusChanged;
                MPlayer.StatusChanged += PlayerStatusChanged;
            }
            catch (Exception ex)
            {
                LogError("SubscribeToEvents", ex);
            }
        }

        private void SafeSubscribe<T>(int resourceId, EventHandler handler) where T : View
        {
            try
            {
                var view = _view?.FindViewById<T>(resourceId);
                if (view is not null)
                {
                    view.Click -= handler;
                    view.Click += handler;
                }
            }
            catch (Exception ex)
            {
                LogError($"SafeSubscribe<{typeof(T).Name}>", ex);
            }
        }

        protected void PlayerStatusChanged(object? sender, MPlayerStatus state)
        {
            if (_isDisposed || state is null) return;

            try
            {
                UpdateStopShuffleButton(state);
                UpdatePlayerStatus(state);
            }
            catch (Exception ex)
            {
                LogError("PlayerStatusChanged", ex);
            }
        }

        protected virtual void UpdateStopShuffleButton(MPlayerStatus state)
        {
            var stopShuffleButton = _view?.FindViewById<ImageView>(Resource.Id.imageViewMediaControlStop);
            if (stopShuffleButton is null) return;

            var stopButton = _view?.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaControlStop);

            stopShuffleButton.SetImageResource(Resource.Drawable.MediaStop);
            stopShuffleButton.Tag = "colorforeground";
            if (stopButton is not null)
            {
                stopButton.Inset = false;
                stopButton.Tag = "";
                stopButton.Pressed = false;
            }
            AppLayout.SetImageViewStyle(stopShuffleButton);
        }

        private void UpdatePlayerStatus(MPlayerStatus state)
        {
            switch (state.Status)
            {
                case MediaPlayerStatus.stopped:
                    HandlePlayerStopped(state);
                    break;

                case MediaPlayerStatus.playing:
                    HandlePlayerPlaying(state);
                    break;

                case MediaPlayerStatus.paused:
                    HandlePlayerPaused(state);
                    break;

                case MediaPlayerStatus.loading:
                    HandlePlayerLoading(state);
                    break;
            }
        }

        private void HandlePlayerStopped(MPlayerStatus state)
        {
            CancelConnectionTimeout();

            if (!_isPlaying) return;

            if (IgnoreStoppedEvent(state)) return;

            _isPlaying = false;
            _dataAdapter?.SetPlayingStation(-1);
            RunOnUiThread(() =>
            {
                SetPlayIcon(Resource.Drawable.MediaPlay);
                SetPlayButtonPressed(false);
                HideLoadingIndicator();
            });
        }

        private void HandlePlayerPlaying(MPlayerStatus state)
        {
            bool isMediaSource = state.Source == PageSource;

            if (isMediaSource)
            {
                // Stream connected successfully - cancel timeout
                CancelConnectionTimeout();

                OnSourcePlayingConfirmed();

                _isPlaying = true;
                RunOnUiThread(() =>
                {
                    SetPlayIcon(Resource.Drawable.MediaPause);
                    SetPlayButtonPressed(true);
                    HideLoadingIndicator();
                });

                if (string.IsNullOrEmpty(state.TrackLabel) && _dataAdapter is not null && state.StationID != _dataAdapter.GetPlayingStationID())
                {
                    _dataAdapter.SetPlayingStation(state.StationID);
                    SetPlayingStationInformation(_dataAdapter.GetStationByID(state.StationID));
                    SetPlayingStation(_dataAdapter.GetStationByID(state.StationID));
                }
                else if (!string.IsNullOrEmpty(state.TrackLabel))
                {
                    ShowTrackInformation(state);
                }
            }
            else if (_isPlaying)
            {
                if (IgnoreForeignPlayingEvent(state)) return;

                _isPlaying = false;
                RunOnUiThread(() =>
                {
                    SetPlayIcon(Resource.Drawable.MediaPlay);
                    SetPlayButtonPressed(false);
                    HideLoadingIndicator();
                });
                _dataAdapter?.SetPlayingStation(-1);
            }
        }

        private void HandlePlayerPaused(MPlayerStatus state)
        {
            if (IgnorePausedEvent(state)) return;

            if (state.Source == PageSource && _isPlaying)
            {
                RunOnUiThread(() =>
                {
                    SetPlayIcon(Resource.Drawable.MediaPlay);
                    SetPlayButtonPressed(false);
                    HideLoadingIndicator();
                });
            }
        }

        private void HandlePlayerLoading(MPlayerStatus state)
        {
            if (state.Source == PageSource && _isPlaying)
            {
                RunOnUiThread(() => ShowLoadingIndicator());
            }
        }

        protected void RunOnUiThread(Action action)
        {
            if (_isDisposed || Activity is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed) return;
                try { action(); }
                catch (Exception ex) { LogError("RunOnUiThread", ex); }
            });
        }

        protected void SetPlayIcon(int resourceId)
        {
            _view?.FindViewById<ImageView>(Resource.Id.imageViewButtonMediaControlPlay)
                ?.SetImageResource(resourceId);
        }

        protected void SetPlayButtonPressed(bool pressed)
        {
            var playButton = _view?.FindViewById<NeoCircleView>(Resource.Id.circleButtonMediaControlPlay);
            if (playButton is not null)
            {
                playButton.Inset = pressed;
                playButton.Tag = pressed ? "1" : "0";
            }
                
        }

        protected void ShowLoadingIndicator()
        {
            var progressBar = _view?.FindViewById<ProgressBar>(Resource.Id.progressBarMediaControlLoading);
            if (progressBar is not null)
            {
                progressBar.Visibility = ViewStates.Visible;
            }
        }

        protected void HideLoadingIndicator()
        {
            var progressBar = _view?.FindViewById<ProgressBar>(Resource.Id.progressBarMediaControlLoading);
            if (progressBar is not null)
            {
                progressBar.Visibility = ViewStates.Gone;
            }
        }

        /// <summary>
        /// Removes any pending MPlayer start/stop callbacks from the main handler queue.
        /// This prevents stale operations from stacking up during rapid station switches.
        /// </summary>
        protected void CancelPendingPlayerOperations()
        {
            if (_mainHandler is null) return;

            if (_pendingPlayerRunnable is not null)
            {
                _mainHandler.RemoveCallbacks(_pendingPlayerRunnable);
                _pendingPlayerRunnable = null;
            }

            CancelConnectionTimeout();
        }

        /// <summary>
        /// Starts a safety timeout for stream connection. If the stream doesn't reach
        /// 'playing' status within the timeout (e.g. geo-blocked stream hanging without
        /// an HTTP error), it is stopped automatically.
        /// </summary>
        private void StartConnectionTimeout(int expectedSequence)
        {
            CancelConnectionTimeout();

            var timeoutRunnable = new Java.Lang.Runnable(() =>
            {
                if (_isDisposed || _playerOperationSequence != expectedSequence) return;

                try
                {
                    bool isStillLoading = MPlayer.PlayerCurrentStatus is MediaPlayerStatus.loading
                                         && MPlayer.PlayingStationID >= 0;

                    if (isStillLoading)
                    {
                        MPlayer.ShowStationUnreachable();
                        MediaPlayerStop();
                    }
                }
                catch (Exception ex)
                {
                    LogError("ConnectionTimeout", ex);
                }
            });

            _pendingConnectionTimeoutRunnable = timeoutRunnable;
            _mainHandler?.PostDelayed(timeoutRunnable, StreamConnectionTimeoutMs);
        }

        private void CancelConnectionTimeout()
        {
            if (_pendingConnectionTimeoutRunnable is not null && _mainHandler is not null)
            {
                _mainHandler.RemoveCallbacks(_pendingConnectionTimeoutRunnable);
                _pendingConnectionTimeoutRunnable = null;
            }
        }

        private void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            try
            { 
            
                FloatingActionButton fab = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionRadio)!;
                if (_favoritesPrefered)
                {
                    fab.Visibility = ViewStates.Gone;
                }
                else
                {
                    fab.Visibility = ViewStates.Visible;
                    SetFavoritesButtonStyle(GetPersistedFavoritesMode());
                }

                ConstraintLayout myPlayerControl = _view.FindViewById<ConstraintLayout>(Resource.Id.viewMediaControlRadio)!;
                ConstraintLayout.LayoutParams lp1 = (ConstraintLayout.LayoutParams)myPlayerControl.LayoutParameters!;
                lp1.BottomToBottom = ConstraintLayout.LayoutParams.ParentId;
                lp1.LeftToLeft = ConstraintLayout.LayoutParams.ParentId;
                lp1.RightToRight = ConstraintLayout.LayoutParams.ParentId;
                lp1.Height = AppLayout.AppStyle!.ButtomControlHeight;
                myPlayerControl.LayoutParameters = lp1;

                RecyclerView recyclerViewRadio = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewRadio)!;
                ConstraintLayout.LayoutParams lp2 = (ConstraintLayout.LayoutParams)recyclerViewRadio.LayoutParameters!;
                lp2.TopToTop = ConstraintLayout.LayoutParams.ParentId;
                lp2.LeftToLeft = ConstraintLayout.LayoutParams.ParentId;
                lp2.RightToRight = ConstraintLayout.LayoutParams.ParentId;
                lp2.BottomToTop = myPlayerControl.Id;
                recyclerViewRadio.LayoutParameters = lp2;

                AppLayout.SetFABStyle(fab);

                ModuleLayout myModuleLayout = new ModuleLayout();
                ModuleMargin myViewInnerMargin = myModuleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);
                myModuleLayout.SetModuleLayout(_view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMediaRadioContent)!, _viewFrameStyle, myViewInnerMargin);
                AppLayout.AppLayoutApply(_view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMediaRadio)!);

                _dataAdapter?.SetPlayingStation(GetActiveStationID());
            }
            catch (Exception ex)
            {
                LogError("SetLayout", ex);
            }
        }


        protected virtual void InitMediaControl()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                if (IsSourcePlaying())
                {
                    _view.FindViewById<ImageView>(Resource.Id.imageViewButtonMediaControlPlay)!.SetImageResource(Resource.Drawable.MediaPause);
                }
                else
                {
                    _view.FindViewById<ImageView>(Resource.Id.imageViewButtonMediaControlPlay)!.SetImageResource(Resource.Drawable.MediaPlay);
                }

                //Subscribe to Events
                var playButton = _view.FindViewById<NeoCircleView>(Resource.Id.circleButtonMediaControlPlay);
                var prevButton = _view.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaControlPrevious);
                var stopButton = _view.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaControlStop);
                var nextButton = _view.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaControlNext);

                // Apply computed button size from AppStyle (replaces static @dimen/controllerButtonMaxSize)
                int maxSize = AppLayout.AppStyle?.ControllerButtonMaxSize ?? 0;
                if (maxSize > 0 && playButton?.LayoutParameters is { } playLp)
                {
                    playLp.Height = maxSize;
                    playButton.LayoutParameters = playLp;
                }

                if (playButton is not null)
                {
                    playButton.Touch -= ButtonPlayClick;
                    playButton.Touch += ButtonPlayClick;
                    playButton.Touch -= NeoButtonTouchEvent;
                    playButton.Touch += NeoButtonTouchEvent;
                }
                if (prevButton is not null)
                {
                    prevButton.Touch -= ButtonPreviousClick;
                    prevButton.Touch += ButtonPreviousClick;
                    prevButton.Touch -= NeoButtonTouchEvent;
                    prevButton.Touch += NeoButtonTouchEvent;
                }
                if (stopButton is not null)
                {
                    stopButton.Touch -= ButtonStopClick;
                    stopButton.Touch += ButtonStopClick;
                    stopButton.Touch -= NeoButtonTouchEvent;
                    stopButton.Touch += NeoButtonTouchEvent;
                }
                if (nextButton is not null)
                {
                    nextButton.Touch -= ButtonNextClick;
                    nextButton.Touch += ButtonNextClick;
                    nextButton.Touch -= NeoButtonTouchEvent;
                    nextButton.Touch += NeoButtonTouchEvent;
                }
                
                // ? Initialize Volume SeekBar with volume bars design
                SeekBar mySeekBar = _view.FindViewById<SeekBar>(Resource.Id.seekBarMediaControlVolume)!;
                if (mySeekBar != null)
                {
                    mySeekBar.ProgressChanged -= VolumeChanged;
                    mySeekBar.ProgressChanged += VolumeChanged;
                    
                    mySeekBar.Touch -= VolumeSeekBarTouch;
                    mySeekBar.Touch += VolumeSeekBarTouch;
                    
                    // Apply volume bars style to the SeekBar
                    if (mySeekBar.Context != null)
                    {
                        mySeekBar.ProgressDrawable = AndroidX.Core.Content.ContextCompat.GetDrawable(
                            mySeekBar.Context, Resource.Drawable.seekbar_volume_progress);
                        
                        // No thumb - only the bars show the volume level
                        mySeekBar.SetThumb(null);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("InitMediaControl", ex);
            }
        }
        
        private void VolumeSeekBarTouch(object? sender, View.TouchEventArgs args)
        {
            try
            {
                if (sender is not View view || args.Event is null) return;
                
                switch (args.Event.Action)
                {
                    case MotionEventActions.Down:
                        DisableViewPager?.Invoke(this, 1);
                        // Prevent parent views from intercepting touch events while dragging
                        view.Parent?.RequestDisallowInterceptTouchEvent(true);
                        args.Handled = false;
                        break;
                    case MotionEventActions.Up:
                        // Allow parent views to intercept touch events again
                        view.Parent?.RequestDisallowInterceptTouchEvent(false);
                        args.Handled = false;
                        break;
                    case MotionEventActions.Cancel:
                        // Allow parent views to intercept touch events again
                        view.Parent?.RequestDisallowInterceptTouchEvent(false);
                        args.Handled = false;
                        break;
                    case MotionEventActions.Move:
                        // Keep preventing parent interception during drag
                        view.Parent?.RequestDisallowInterceptTouchEvent(true);
                        args.Handled = false;
                        break;
                    default:
                        args.Handled = false;
                        break;
                }
            }
            catch (Exception ex)
            {
                LogError("VolumeSeekBarTouch", ex);
            }
        }

        private void VolumeChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
        {
            if (!e.FromUser) return;

            try
            {
                // Set system volume
                AudioManager? audioManager = Android.App.Application.Context.GetSystemService(Android.Content.Context.AudioService) as AudioManager;
                if (audioManager is not null)
                {
                    int maxVolume = audioManager.GetStreamMaxVolume(Android.Media.Stream.Music);
                    int volume = (int)(e.Progress * maxVolume / 100);
                    audioManager.SetStreamVolume(Android.Media.Stream.Music, volume, 0);
                }
            }
            catch (Exception ex)
            {
                LogError("VolumeChanged", ex);
            }
        }

        private void NeoButtonTouchEvent(object? sender, View.TouchEventArgs args)
        {
            try
            {
                switch (args.Event?.Action)
                {
                    case MotionEventActions.Down:
                        switch (sender)
                        {
                            case NeoShapeView neoShape:
                                neoShape.Inset = true;
                                neoShape.GetChildAt(0)!.ScaleX = 0.9f;
                                neoShape.GetChildAt(0)!.ScaleY = 0.9f;
                                break;
                        }
                        break;
                    case MotionEventActions.Up:
                    case MotionEventActions.Cancel:
                        if (sender is NeoShapeView releasedShape)
                        {
                            releasedShape.Inset = false;
                            releasedShape.GetChildAt(0)!.ScaleX = 1f;
                            releasedShape.GetChildAt(0)!.ScaleY = 1f;
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                LogError("NeoButtonTouchEvent", ex);
            }
        }

        private void ButtonPlayClick(object? sender, View.TouchEventArgs args)
        {
            if (args.Event?.Action != MotionEventActions.Down) return;

            try
            {
                var playButton = sender as NeoCircleView;
                bool willPlay;

                if (!_isPlaying)
                {
                    _view?.FindViewById<ImageView>(Resource.Id.imageViewButtonMediaControlPlay)?.SetImageResource(Resource.Drawable.MediaPause);
                    MediaPlayerStart(null);
                    willPlay = true;
                }
                else
                {
                    bool? pauseResumeResult = PauseResume();
                    if (pauseResumeResult.HasValue)
                    {
                        willPlay = pauseResumeResult.Value;
                    }
                    else
                    {
                        _view?.FindViewById<ImageView>(Resource.Id.imageViewButtonMediaControlPlay)?.SetImageResource(Resource.Drawable.MediaPause);
                        MediaPlayerStart(null);
                        willPlay = true;
                    }
                }

                // Set Neo style after touch-up cycle completes so NeoButtonTouchEvent doesn't reset it
                playButton?.PostDelayed(() => playButton.Inset = willPlay, 150);
            }
            catch (Exception ex)
            {
                LogError("ButtonPlayClick", ex);
            }
        }

        private void ButtonStopClick(object? sender, View.TouchEventArgs args)
        {
            if (args.Event?.Action != MotionEventActions.Down) return;

            try
            {
                OnStopButtonPressed();
            }
            catch (Exception ex)
            {
                LogError("ButtonStopClick", ex);
            }
        }

        private void ButtonPreviousClick(object? sender, View.TouchEventArgs args)
        {
            if (args.Event?.Action != MotionEventActions.Down) return;

            try
            {
                PlayPreviousStation();
            }
            catch (Exception ex)
            {
                LogError("ButtonPreviousClick", ex);
            }
        }

        private void ButtonNextClick(object? sender, View.TouchEventArgs args)
        {
            if (args.Event?.Action != MotionEventActions.Down) return;

            try
            {
                PlayNextStation();
            }
            catch (Exception ex)
            {
                LogError("ButtonNextClick", ex);
            }
        }

        protected virtual void PlayPreviousStation()
        {
            if (_dataAdapter is null) return;

            try
            {
                int myPlayingStation = GetPlayingStationID();
                MediaStation? myPreviousStation = myPlayingStation >= 0 
                    ? _dataAdapter.GetPreviousStationByID(myPlayingStation)
                    : _dataAdapter.GetStation(0);

                if (myPreviousStation is not null)
                {
                    RadioPlayStation(myPreviousStation);
                }
            }
            catch (Exception ex)
            {
                LogError("PlayPreviousStation", ex);
            }
        }

        protected virtual void PlayNextStation()
        {
            if (_dataAdapter is null) return;

            try
            {
                int myPlayingStation = GetPlayingStationID();
                MediaStation? myNextStation = myPlayingStation >= 0 
                    ? _dataAdapter.GetNextStationByID(myPlayingStation)
                    : _dataAdapter.GetStation(0);

                if (myNextStation is not null)
                {
                    RadioPlayStation(myNextStation);
                }
            }
            catch (Exception ex)
            {
                LogError("PlayNextStation", ex);
            }
        }

        private void InitData(bool forceReload = false, bool UserInteraction = false)
        {
            lock (_initLock)
            {
                if (_isDisposed || Activity is null || _view is null) return;

                // Safety net: reset _isInitializing if stuck for too long
                if (_isInitializing && _updateLastTry.AddSeconds(InitTimeoutSeconds) < DateTime.Now)
                {
                    _isInitializing = false;
                }

                if (_isInitializing) return;

                try
                {
                    _isInitializing = true;
                    _updateLastTry = DateTime.Now;
                    DataBind(forceReload, UserInteraction);
                }
                catch (Exception ex)
                {
                    LogError("InitData", ex);
                    _isInitializing = false;
                }
            }
        }

        private void DataBind(bool forceReload = false, bool UserInteraction = false)
        {
            if (Activity is null || _view is null || _isDisposed)
            {
                lock (_initLock) { _isInitializing = false; }
                return;
            }

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    try
                    {
                        _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingRadio)!.Visibility = ViewStates.Visible;

                        if (_dataAdapter is null && _settings is not null)
                        {
                            RecyclerView myRecyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewRadio)!;
                            List<MediaCategory> mySourceList = GetSourceList();

                            _dataAdapter = new MediaAlbumAdapter(Activity, ViewType, mySourceList, _settings, myRecyclerView);
                            _dataAdapter.ItemClick -= RadioOnItemClick;
                            _dataAdapter.ItemClick += RadioOnItemClick;
                            _dataAdapter.DataSet -= DataSet;
                            _dataAdapter.DataSet += DataSet;
                        }

                        if (_dataAdapter is not null)
                        {
                            _dataAdapter.DataLoad(forceReload, UserInteraction);
                        }
                        else
                        {
                            // Adapter could not be created — reset state and hide loading
                            lock (_initLock) { _isInitializing = false; }
                            _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingRadio)!.Visibility = ViewStates.Gone;
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("DataBind UI", ex);
                        lock (_initLock) { _isInitializing = false; }
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("DataBind", ex);
                lock (_initLock) { _isInitializing = false; }
            }
        }

        private void DataSet(object? sender, bool success)
        {
            try
            {
                lock (_initLock)
                {
                    _isInitialized = success;
                    _isInitializing = false;
                    
                    // ? FIX: Set _updateLastTime ONLY after successful data load
                    if (success)
                    {
                        var dataPoolLastUpdate = DataPoolMedia.UpdateLastTime;
                        _updateLastTime = dataPoolLastUpdate != DateTime.MinValue ? dataPoolLastUpdate : DateTime.Now;
                    }
                }

                if (!success) 
                { 
                    _updateLastTry = DateTime.MinValue; 
                }

                if (success && ReloadAfterDataSet())
                {
                    return;
                }

                var loadingView = _view?.FindViewById<LinearLayout>(Resource.Id.viewLoadingRadio);
                if (loadingView is not null)
                {
                    loadingView.Visibility = ViewStates.Gone;
                }

                SetFavoritesButtonStyle(_dataAdapter?.GetFavoritesMode() ?? false);
                SetLastPlayingStation();
            }
            catch (Exception ex)
            {
                LogError("DataSet", ex);
            }
        }

        private void ScrollToPosition(int position)
        {
            if (position < 0 || _view is null) return;

            try
            {
                RecyclerView? myRecyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewRadio);
                myRecyclerView?.ScrollToPosition(position);
            }
            catch (Exception ex)
            {
                LogError("ScrollToPosition", ex);
            }
        }

        private void SetLastPlayingStation()
        {
            try
            {
                int lastStationID = GetPlayingStationID();
                if (lastStationID >= 0 && _dataAdapter is not null)
                {
                    MediaStation? lastStation = _dataAdapter.GetStationByID(lastStationID);
                    if (lastStation is not null)
                    {
                        SetPlayingStationInformation(lastStation);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("SetLastPlayingStation", ex);
            }
        }

        private void RadioOnItemClick(object? sender, MediaStation curItem)
        {
            if (curItem is null) return;

            try
            {
                // Debounce: Prevent rapid clicks
                var now = DateTime.Now;
                if ((now - _lastStationSwitchTime).TotalMilliseconds < StationSwitchDebounceMs)
                {
                    return;
                }
                _lastStationSwitchTime = now;

                // Check actual player status instead of just curItem.IsPlaying
                bool isCurrentlyPlaying = IsStationPlaying(curItem.ID);

                if (isCurrentlyPlaying || curItem.IsPlaying)
                {
                    // Station is playing - stop it
                    MediaPlayerStop();
                }
                else
                {
                    // Station is not playing - start it
                    _dataAdapter?.SetPlayingStation(curItem.ID);
                    RadioPlayStation(curItem);
                }
            }
            catch (Exception ex)
            {
                LogError("RadioOnItemClick", ex);
            }
        }

        protected void RadioPlayStation(MediaStation StationToPlay)
        {
            if (Activity is null) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    try
                    {
                        var progressBar = _view?.FindViewById<ProgressBar>(Resource.Id.progressBarMediaControlLoading);
                        if (progressBar is not null)
                        {
                            progressBar.Visibility = ViewStates.Visible;
                        }
                        MediaPlayerStart(StationToPlay);
                    }
                    catch (Exception ex)
                    {
                        LogError("RadioPlayStation UI", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("RadioPlayStation", ex);
            }
        }

        public bool MediaPlayerStart(MediaStation? Station = null)
        {
            try
            {
                if (Station is null)
                {
                    int myPlayingStation = GetPlayingStationID();

                    if (_dataAdapter is not null)
                    {
                        Station = myPlayingStation >= 0 
                            ? _dataAdapter.GetStationByID(myPlayingStation)
                            : _dataAdapter.GetStation(0);
                    }
                }

                if (Station is null) 
                {
                    _dataAdapter?.SetPlayingStation(-1);
                    return false;
                }

                // Cancel any pending player operations from a previous start/stop
                CancelPendingPlayerOperations();

                _isPlaying = true;

                return StartStation(Station);
            }
            catch (Exception ex)
            {
                LogError("MediaPlayerStart", ex);
                _isPlaying = false;

                // ? Hide loading on error
                RunOnUiThread(() => HideLoadingIndicator());
                return false;
            }
        }

        /// <summary>Starts the given station with this page's player. Called with _isPlaying already set.</summary>
        protected virtual bool StartStation(MediaStation Station)
        {
            try
            {
                {
                    // Another source (e.g. Spotify page) may still be active — stop it without event
                    if (SpotifyPlayer.SpotifyConnected && SpotifyPlayer.PlayingStationID > 0)
                    {
                        SpotifyPlayer.Stop(sendEvent: false);
                    }

                    // Gather data needed for deferred operation while still on UI thread
                    bool useFavorites = _dataAdapter?.GetFavoritesMode() ?? false;
                    bool reuseExistingPlaylist = false;
                    List<MediaStation>? playlist = null;

                    if (useFavorites)
                    {
                        if (MPlayer.PlayingSource == MediaCategory.Radio && MPlayer.PlaylistIsSet && _isPlaylistSet)
                        {
                            reuseExistingPlaylist = true;
                        }
                        else if (_dataAdapter is not null)
                        {
                            List<MediaCategory> mySourceList = [MediaCategory.Radio];
                            playlist = _dataAdapter.GetPlaylist(mySourceList);
                        }

                        // If in favorites mode but no playlist available, bail
                        if (!reuseExistingPlaylist && playlist is null)
                        {
                            _isPlaying = false;
                            _dataAdapter?.SetPlayingStation(-1);
                            return false;
                        }
                    }

                    // Update UI immediately for responsive feedback
                    _dataAdapter?.SetPlayingStation(Station.ID);
                    SetPlayingStationInformation(Station);
                    SetPlayingStation(Station);
                    RunOnUiThread(() => ShowLoadingIndicator());

                    // Sequence counter: if another start/stop happens before this callback
                    // executes, the callback will detect the mismatch and skip itself
                    var expectedSequence = Interlocked.Increment(ref _playerOperationSequence);
                    var capturedStation = Station;

                    // Defer MPlayer operations to the next main loop iteration
                    // so the UI updates above render first, keeping the frontend responsive
                    var startRunnable = new Java.Lang.Runnable(() =>
                    {
                        if (_isDisposed || _playerOperationSequence != expectedSequence) return;

                        try
                        {
                            if (useFavorites)
                            {
                                if (reuseExistingPlaylist)
                                {
                                    MPlayer.PlaylistPlayStation(capturedStation.ID);
                                }
                                else if (playlist is not null)
                                {
                                    MPlayer.PlayListSet(playlist, capturedStation.ID);
                                    _isPlaylistSet = true;
                                }
                            }
                            else
                            {
                                MPlayer.PlayStation(capturedStation);
                            }
                        }
                        catch (Exception ex)
                        {
                            if (_playerOperationSequence == expectedSequence)
                            {
                                _isPlaying = false;
                                _dataAdapter?.SetPlayingStation(-1);
                                RunOnUiThread(() => HideLoadingIndicator());
                            }
                            LogError("MediaPlayerStart-Deferred", ex);
                        }
                    });

                    _pendingPlayerRunnable = startRunnable;
                    _mainHandler?.Post(startRunnable);

                    // Start connection timeout for stuck/geo-blocked streams
                    StartConnectionTimeout(expectedSequence);

                    return true;
                }
            }
            catch (Exception ex)
            {
                LogError("StartStation", ex);
                _isPlaying = false;

                // ? Hide loading on error
                RunOnUiThread(() => HideLoadingIndicator());
                return false;
            }
        }

        private async Task<string> GetStationPlayingLink(string stationLink)
        {
            try
            {
                string retLink = "";
                string strType = "";

                if (stationLink.Length < 4) return stationLink;

                if (stationLink[^4..] == ".m3u") { strType = "m3u"; }
                else if (stationLink[^4..] == ".pls") { strType = "pls"; }
                else if (stationLink[^4..] == ".wpl") { strType = "wpl"; }
                else if (stationLink[^4..] == ".zpl") { strType = "zpl"; }

                if (strType != "")
                {
                    try
                    {
                        using var httpClient = new System.Net.Http.HttpClient();
                        using var myStream = await httpClient.GetStreamAsync(stationLink);
                        string firstUrl = DataPoolMedia.ParseFirstPlaylistUrl(myStream, strType);
                        retLink = string.IsNullOrEmpty(firstUrl) ? stationLink : firstUrl;
                    }
                    catch
                    {
                        retLink = stationLink;
                    }
                }
                else
                {
                    retLink = stationLink;
                }
                return retLink;
            }
            catch (Exception) 
            { 
                return stationLink; 
            }
        }

        private Android.Graphics.Bitmap? GetStationLogoAsBitmap(string fileName)
        {
            try
            {
                ImageView myImageView = new ImageView(Android.App.Application.Context);

                string stationImagePath = "radio_light_";
                if (AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark) { stationImagePath = "radio_dark_"; }
                string imageName = stationImagePath + fileName;
                int myResID = Android.App.Application.Context.Resources!.GetIdentifier(stationImagePath + fileName, "drawable", AppInfo.PackageName);
                Drawable? drawable = Android.App.Application.Context.GetDrawable(myResID);
                if (drawable is null) return null;

                Android.Graphics.Bitmap? myBitmap = AppLayout.GetBitmapFromVectorDrawable(drawable);
                return myBitmap;
            }
            catch (Exception) 
            { 
                return null; 
            }
        }

        protected void MediaPlayerStop()
        {
            try
            {
                // Cancel any pending player start operations and timeout
                CancelPendingPlayerOperations();

                // Update UI immediately for responsive feedback
                _dataAdapter?.SetPlayingStation(-1);
                _isPlaying = false;

                // Reset play controls immediately — the deferred Stop will trigger
                // HandlePlayerStopped, but its _isPlaying guard will exit early since
                // we already set _isPlaying = false above.
                RunOnUiThread(() =>
                {
                    SetPlayIcon(Resource.Drawable.MediaPlay);
                    SetPlayButtonPressed(false);
                    HideLoadingIndicator();
                });

                StopPlayer();
            }
            catch (Exception ex)
            {
                LogError("MediaPlayerStop", ex);
            }
        }

        /// <summary>Stops this page's player. UI has already been reset by <see cref="MediaPlayerStop"/>.</summary>
        protected virtual void StopPlayer()
        {
            try
            {
                if (MPlayer.PlayingSource == MediaCategory.Radio && MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped)
                {
                    // Sequence counter to skip stale callbacks
                    var expectedSequence = Interlocked.Increment(ref _playerOperationSequence);

                    // Defer MPlayer.Stop to the next main loop iteration
                    // so the UI updates above render first
                    var stopRunnable = new Java.Lang.Runnable(() =>
                    {
                        if (_isDisposed || _playerOperationSequence != expectedSequence) return;

                        try
                        {
                            MPlayer.Stop(stopAnyway: true);
                        }
                        catch (Exception ex)
                        {
                            LogError("MediaPlayerStop-Deferred", ex);
                        }
                    });

                    _pendingPlayerRunnable = stopRunnable;
                    _mainHandler?.Post(stopRunnable);
                }
            }
            catch (Exception ex)
            {
                LogError("StopPlayer", ex);
            }
        }

        public bool BackButtonHandle()
        {
            try
            {
                return false;
            }
            catch (Exception) { return false; }
        }

        public bool SwitchTick()
        {
            try
            {
                return false;
            }
            catch (Exception) { return false; }
        }

        public bool SkipNext(bool TryPlay = true)
        {
            try
            {
                if (IsSourcePlaying())
                {
                    PlayNextStation();
                    return true;
                }
                else if (TryPlay || MPlayer.PlayerCurrentStatus != MediaPlayerStatus.playing)
                {
                    return MediaPlayerStart();
                }
                return false;
            }
            catch (Exception) { return false; }
        }

        public bool SkipPrevious(bool TryPlay = true)
        {
            try
            {
                if (IsSourcePlaying())
                {
                    PlayPreviousStation();
                    return true;
                }
                else if (TryPlay || MPlayer.PlayerCurrentStatus != MediaPlayerStatus.playing)
                {
                    return MediaPlayerStart();
                }
                return false;
            }
            catch (Exception) { return false; }
        }

        private void SwitchFavorites(object? sender, EventArgs eventArgs)
        {
            if (_dataAdapter is null) return;

            try
            {
                bool newFavoritesMode = !_dataAdapter.GetFavoritesMode();
                SetFavoritesButtonStyle(newFavoritesMode);
                _dataAdapter.SetFavoritesMode(newFavoritesMode);
                _isPlaylistSet = false;
                _dataAdapter.DataLoad(false, true);
            }
            catch (Exception ex)
            {
                LogError("SwitchFavorites", ex);
            }
        }

        private bool GetPersistedFavoritesMode()
        {
            try
            {
                return _settings?.Get(ViewType == MediaView.Spotify ? "MediaSpotifyFavoritesMode" : "MediaRadioFavoritesMode", false) ?? false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void SetFavoritesButtonStyle(bool favoritesMode)
        {
            if (_view is null || Activity is null || _isDisposed) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    try
                    {
                        FloatingActionButton? myFavoritesButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionRadio);
                        if (myFavoritesButton is not null && AppLayout.AppStyle is not null)
                        {
                            if (favoritesMode)
                            {
                                myFavoritesButton.SetImageResource(Resource.Drawable.FavoriteOn);
                                myFavoritesButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                            }
                            else
                            {
                                myFavoritesButton.SetImageResource(Resource.Drawable.FavoriteOff);
                                myFavoritesButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("SetFavoritesButtonStyle UI", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("SetFavoritesButtonStyle", ex);
            }
        }

        protected void SetPlayingStationInformation(MediaStation? playingStation)
        {
            if (playingStation is null || _view is null) return;

            try
            {
                var titleView = _view.FindViewById<TextView>(Resource.Id.textViewMediaControlPlayingItemTitle)!;
                var subTitleView = _view.FindViewById<TextView>(Resource.Id.textViewMediaControlPlayingItemSubTitle)!;

                // A new station was selected: reset any radiotext layout state so the station
                // name is shown again. Radiotext (if any) will re-apply via SetPlayingRadiotext.
                titleView.Visibility = ViewStates.Visible;
                subTitleView.Selected = false;
                if (subTitleView.LayoutParameters is ConstraintLayout.LayoutParams subLp)
                {
                    subLp.TopToBottom = Resource.Id.textViewMediaControlPlayingItemTitle;
                    subLp.MatchConstraintDefaultHeight = ConstraintLayout.LayoutParams.MatchConstraintPercent;
                    subLp.MatchConstraintPercentHeight = 0.1429f;
                    subTitleView.LayoutParameters = subLp;
                }

                if (playingStation.Label != playingStation.Description)
                {
                    titleView.SetMaxLines(2);
                    subTitleView.Visibility = ViewStates.Visible;
                    subTitleView.Text = playingStation.Description;
                }
                else
                {
                    subTitleView.Visibility = ViewStates.Gone;
                    titleView.SetMaxLines(3);
                }
                titleView.Text = playingStation.Label;

                if (playingStation.IconLink.Length > 4 && playingStation.IconLink[..4].ToLower() == "http")
                {
                    var icon = _view.FindViewById<ImageView>(Resource.Id.imageViewMediaControlPlayingItem)!;
                    Launcher21.Helpers.GlideImageLoader.LoadImage(icon, playingStation.IconLink,
                        icon.Width > 0 ? icon.Width : 256,
                        icon.Height > 0 ? icon.Height : 256,
                        AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark
                            ? Resource.Drawable.radio_dark_default
                            : Resource.Drawable.radio_light_default,
                        logoBackground: AppLayout.GetTileBackgroundColor());
                }
                else
                {
                    string stationImagePath = AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark ? "radio_dark_" : "radio_light_";
                    var iconView = _view.FindViewById<ImageView>(Resource.Id.imageViewMediaControlPlayingItem)!;
                    int resID = Android.App.Application.Context.Resources!.GetIdentifier(
                        stationImagePath + playingStation.Icon, "drawable", AppInfo.PackageName);
                    if (resID > 0)
                        iconView.SetImageResource(resID);
                    else
                        iconView.SetImageResource(AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark
                            ? Resource.Drawable.radio_dark_default
                            : Resource.Drawable.radio_light_default);
                }
                CheckSystemAudioVolume();
            }
            catch (Exception ex)
            {
                LogError("SetPlayingStationInformation", ex);
            }
        }

        // Radio: title stays the station name; the subtitle shows the live ICY radiotext.
        // stationName is the playing station's label, radiotext is the current ICY text.
        private void SetPlayingRadiotext(string stationName, string radiotext)
        {
            if (_view is null) return;

            try
            {
                var titleView = _view.FindViewById<TextView>(Resource.Id.textViewMediaControlPlayingItemTitle)!;
                var subTitleView = _view.FindViewById<TextView>(Resource.Id.textViewMediaControlPlayingItemSubTitle)!;

                if (!string.IsNullOrWhiteSpace(radiotext))
                {
                    // Radiotext available: hide the station name and let the marquee use the
                    // whole text area (from below the icon down to the bottom).
                    titleView.Visibility = ViewStates.Gone;

                    if (subTitleView.LayoutParameters is ConstraintLayout.LayoutParams subLp)
                    {
                        subLp.TopToBottom = Resource.Id.imageViewMediaControlPlayingItem;
                        // Use the combined height of the (now hidden) title row plus the subtitle
                        // row so the text is centered in the whole area below the icon. A spread
                        // (0dp) height would collapse to 0 inside the packed vertical chain.
                        subLp.MatchConstraintDefaultHeight = ConstraintLayout.LayoutParams.MatchConstraintPercent;
                        subLp.MatchConstraintPercentHeight = 0.2858f;
                        subTitleView.LayoutParameters = subLp;
                    }

                    subTitleView.Visibility = ViewStates.Visible;
                    subTitleView.Text = radiotext;
                    // Enable the marquee (scrolling text) so the full radiotext stays readable.
                    subTitleView.Selected = true;
                }
                else
                {
                    subTitleView.Selected = false;
                    subTitleView.Visibility = ViewStates.Gone;

                    // Restore the subtitle's top constraint and fixed height, and show the station name again.
                    if (subTitleView.LayoutParameters is ConstraintLayout.LayoutParams subLp)
                    {
                        subLp.TopToBottom = Resource.Id.textViewMediaControlPlayingItemTitle;
                        subLp.MatchConstraintDefaultHeight = ConstraintLayout.LayoutParams.MatchConstraintPercent;
                        subLp.MatchConstraintPercentHeight = 0.1429f;
                        subTitleView.LayoutParameters = subLp;
                    }

                    titleView.Visibility = ViewStates.Visible;
                    titleView.SetMaxLines(3);
                }

                if (!string.IsNullOrEmpty(stationName))
                    titleView.Text = stationName;

                CheckSystemAudioVolume();
            }
            catch (Exception ex)
            {
                LogError("SetPlayingRadiotext", ex);
            }
        }

        protected void CheckSystemAudioVolume()
        {
            try
            {
                AudioManager? audioManager = Android.App.Application.Context.GetSystemService(Android.Content.Context.AudioService) as AudioManager;
                if (audioManager is not null)
                {
                    int maxVolume = audioManager.GetStreamMaxVolume(Android.Media.Stream.Music);
                    int volume = audioManager.GetStreamVolume(Android.Media.Stream.Music);
                    _view?.FindViewById<SeekBar>(Resource.Id.seekBarMediaControlVolume)
                        ?.SetProgress((int)(volume * 100 / maxVolume), false);
                }
            }
            catch (Exception ex)
            {
                LogError("CheckSystemAudioVolume", ex);
            }
        }

        public void Reload()
        {
            try
            {
                if (_view is not null && !_isDisposed && _visibleToUser)
                {
                    lock (_initLock)
                    {
                        _isInitialized = false;
                        _isInitializing = false; // Force reset — explicit reload overrides any stuck state
                    }
                    InitData(true);
                }
            }
            catch (Exception ex)
            {
                LogError("Reload", ex);
            }
        }

        public void Redraw(bool SettingsChange = false)
        {
            try
            {
                if (_view is not null)
                {
                    if (SettingsChange)
                    {
                        lock (_initLock)
                        {
                            _isInitialized = false;
                            _isInitializing = false; // Force reset — settings change requires fresh load
                        }
                        // Only re-read from the data pool; a required data pool reload is
                        // triggered once by the settings dialog and reported via InitFinished.
                        InitData();
                    }
                    SetLayout();
                }
            }
            catch (Exception ex)
            {
                LogError("Redraw", ex);
            }
        }

        public void SetVisibleToUser(bool visible)
        {
            try
            {
                if (Activity is null || _view is null || _isDisposed) return;

                bool wasVisible = _visibleToUser;
                _visibleToUser = visible;

                if (_visibleToUser)
                {
                    SetLayout();
                }

                // ? Only init if not already initializing AND (not initialized OR needs refresh)
                if (_visibleToUser && !_isInitializing)
                {
                    bool dataPoolHasNewerData = DataPoolMedia.UpdateLastTime > _updateLastTime;
                    bool refreshIntervalElapsed = _updateLastTry.AddSeconds(DataRefreshIntervalSeconds) < DateTime.Now;
                    bool needsRefresh = refreshIntervalElapsed && dataPoolHasNewerData;

                    if (!_isInitialized || needsRefresh)
                    {
                        InitData();
                    }
                    else if (!wasVisible && _isInitialized && _dataAdapter != null)
                    {
                        _dataAdapter.EnsureItemsVisible();
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUser", ex);
            }
        }

        public void SetSorting(int sorting) //0=alphabelical, 1=Usage, 2=user defined
        {
            if (_settings is null || sorting is < 0 or > 2) return;

            try
            {
                _settings.Put(ViewType == MediaView.Spotify ? "MediaSpotifySort" : "MediaRadioSort", sorting);
                Reload();
            }
            catch (Exception ex)
            {
                LogError("SetSorting", ex);
            }
        }

        protected void SetPlayingStation(MediaStation? playingStation)
        {
            if (playingStation is null) return;

            try
            {
                SimpleStorage storageRadioSettings = new SimpleStorage("Radio");
                storageRadioSettings.Put(PlayingStationStorageKey, playingStation.ID);
            }
            catch (Exception ex)
            {
                LogError("SetPlayingStation", ex);
            }
        }

        protected int GetPlayingStationID()
        {
            try
            {
                SimpleStorage storageRadioSettings = new SimpleStorage("Radio");
                return storageRadioSettings.Get(PlayingStationStorageKey, -1);
            }
            catch (Exception) 
            { 
                return -1; 
            }
        }

        public void TimerSwitchTick()
        {
            // Reserved for future timer-based functionality
        }

        public bool RadioTryPlay()
        {
            try
            {
                return MediaPlayerStart();
            }
            catch (Exception) { return false; }
        }

        private void RegisterVolumeReceiver()
        {
            try
            {
                if (_volumeReceiver is not null || Activity is null) return;
                _volumeReceiver = new VolumeChangeBroadcastReceiver(this);
                var filter = new Android.Content.IntentFilter("android.media.VOLUME_CHANGED_ACTION");
                Activity.RegisterReceiver(_volumeReceiver, filter);
            }
            catch (Exception ex)
            {
                LogError("RegisterVolumeReceiver", ex);
            }
        }

        private void UnregisterVolumeReceiver()
        {
            try
            {
                if (_volumeReceiver is not null && Activity is not null)
                {
                    Activity.UnregisterReceiver(_volumeReceiver);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                _volumeReceiver?.Dispose();
                _volumeReceiver = null;
            }
        }

        private sealed class VolumeChangeBroadcastReceiver(MediaRadio owner) : Android.Content.BroadcastReceiver
        {
            public override void OnReceive(Android.Content.Context? context, Android.Content.Intent? intent)
            {
                if (intent?.Action == "android.media.VOLUME_CHANGED_ACTION")
                {
                    owner._mainHandler?.Post(owner.CheckSystemAudioVolume);
                }
            }
        }

        protected void LogError(string methodName, Exception ex)
        {
        }
    }
}
