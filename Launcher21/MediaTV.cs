using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.Media3.UI;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.FloatingActionButton;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Request data for video fullscreen mode changes.
    /// </summary>
    public sealed record VideoFullScreenRequestData(bool FullScreen, bool RotateToLandscape);

    /// <summary>
    /// Fragment for TV and video playback with media player integration.
    /// </summary>
    public sealed class MediaTV : AndroidX.Fragment.App.Fragment
    {
        private const int DataRefreshIntervalSeconds = 30;
        private const int ActionButtonFadeDurationMs = 500;
        private const int PlayerResizeDelayMs = 1500;
        private const int FullScreenTransitionDelayMs = 500;
        private const int StationSwitchDebounceMs = 300; // Prevent rapid station switches
        private const int InitTimeoutSeconds = 15; // Safety timeout for stuck _isInitializing
        private const int StreamConnectionTimeoutMs = 15000; // Safety timeout for stuck/geo-blocked streams
        
        public event EventHandler<VideoFullScreenRequestData>? VideoFullScreenRequest;
        public event EventHandler<double>? DisableViewPager;

        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private readonly bool _favoritesPrefered;
        private readonly object _initLock = new();
        
        private View? _view;
        private Size _viewSize;
        private SimpleStorage? _settings;
        private MediaAlbumAdapter? _dataAdapter;
        private ButtomSheetBehaviorCallback? _bottomSheetCallback;
        private Handler? _mainHandler;
        
        private DateTime _updateLastTime = DateTime.MinValue;
        private DateTime _updateLastTry = DateTime.MinValue;
        private DateTime _lastStationSwitchTime = DateTime.MinValue;
        
        private bool _viewIsDrawn;
        private bool _isSquare;
        private bool _isPlaying;
        private bool _isPlayerFullScreen;
        private bool _isPlaylistSet;
        private bool _isVisibleToUser;
        private bool _isInitializing;
        private bool _isInitialized;
        private bool _isDisposed;
        private CancellationTokenSource? _videoDownload;

        private Java.Lang.Runnable? _pendingPlayerRunnable;
        private Java.Lang.Runnable? _pendingPlayerResizeRunnable;
        private Java.Lang.Runnable? _pendingConnectionTimeoutRunnable;
        private volatile int _playerOperationSequence;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public MediaTV() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.each; }

        public MediaTV(ModuleParentPageInfo parentPage, bool favoritesPrefered = false, 
            AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.each)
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
                _view = inflater.Inflate(Resource.Layout.MediaTV, null);
                ReleaseStaleAdapter();

                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                InitializeMainHandler();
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
        // RecyclerView. Drop it here (not in OnDestroyView, see comment there) so the next
        // InitData binds a new adapter to the new view using the loaded DataPoolMedia data.
        private void ReleaseStaleAdapter()
        {
            try
            {
                if (_dataAdapter is not null)
                {
                    _dataAdapter.ItemClick -= TVOnItemClick;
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
            // Detach the ExoPlayer PlayerView from the shared MPlayer.PlayerController
            // BEFORE the Fragment view (and its hardware surface) is torn down by
            // HWUI. Without this, the ExoPlayer render pipeline keeps writing into
            // a Surface that the HWUI worker thread is destroying, producing:
            //   F/libc: FORTIFY: pthread_mutex_lock called on a destroyed mutex
            //   ... in tid hwuiTask1
            //
            // Do NOT touch the RecyclerView adapter or call playerView.OnPause()
            // here -- both can deadlock the UI thread on Media3 1.9 when this
            // fragment is about to be re-shown by ViewPager2 (OffscreenPageLimit=3).
            try
            {
                if (_view is { } currentView)
                {
                    var playerView = currentView.FindViewById<AndroidX.Media3.UI.PlayerView>(Resource.Id.videoViewTV);
                    if (playerView is not null && playerView.Handle != IntPtr.Zero)
                    {
                        try { playerView.Player = null; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }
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
                _isVisibleToUser = false;
                _isInitialized = false;
                _isInitializing = false;
                _isDisposed = false;
                _updateLastTime = DateTime.MinValue;
                
                // Safely check MPlayer status
                try
                {
                    _isPlaying = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video && 
                                MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped;
                }
                catch (Exception)
                {
                    _isPlaying = false;
                }
                
                _isPlayerFullScreen = false;
                _isSquare = false;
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
                // Unsubscribe from view observer
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                // Unsubscribe from player events
                MPlayer.StatusChanged -= PlayerStatusChanged;

                // Unsubscribe from all button events
                UnsubscribeButtonEvents();

                // Cleanup bottom sheet
                CleanupBottomSheet();

                // Cancel pending player operations
                CancelPendingPlayerOperations();

                // Dispose adapter
                if (_dataAdapter is not null)
                {
                    _dataAdapter.ItemClick -= TVOnItemClick;
                    _dataAdapter.DataSet -= DataSet;
                    _dataAdapter.Dispose();
                    _dataAdapter = null;
                }

                _mainHandler = null;
                _view = null;
                _settings = null;
            }
            catch (Exception ex)
            {
                LogError("CleanupResources", ex);
            }
        }

        private void UnsubscribeButtonEvents()
        {
            if (_view is null) return;

            SafeUnsubscribe<FloatingActionButton>(Resource.Id.fabActionTV, SwitchFavorites);
            SafeUnsubscribe<NeoRectView>(Resource.Id.rectButtonMediaTVStop, MediaPlayerStopEvent);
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

        private void CleanupBottomSheet()
        {
            if (_view is null) return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerTV);
            if (bottomSheet is not null)
            {
                bottomSheet.Touch -= DragHandleTouch;

                if (_bottomSheetCallback is not null)
                {
                    _bottomSheetCallback.StateChange -= BottomSheetStateChanged;
                    var behavior = BottomSheetBehavior.From(bottomSheet);
                    behavior.RemoveBottomSheetCallback(_bottomSheetCallback);
                    _bottomSheetCallback = null;
                }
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
                    if (_isVisibleToUser && !_isInitialized) InitData();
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

                var playerView = _view.FindViewById<PlayerView>(Resource.Id.videoViewTV);
                if (playerView is not null)
                {
                    playerView.ResizeMode = AspectRatioFrameLayout.ResizeModeFit;
                    playerView.SetFullscreenButtonClickListener(new FullscreenClickListener(this));
                }

                // Ensure correct initial visibility: Player hidden, Placeholder visible
                EnsureInitialPlayerVisibility();

                SubscribeToEvents();
                InitializeBottomSheet();
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
            }
        }

        /// <summary>
        /// Ensures the player is initially hidden and placeholder is visible
        /// </summary>
        private void EnsureInitialPlayerVisibility()
        {
            try
            {
                // Hide player initially
                var playerLayout = _view?.FindViewById<View>(Resource.Id.videoViewTV);
                if (playerLayout is not null)
                {
                    playerLayout.Visibility = ViewStates.Invisible;
                }

                // Show placeholder initially
                var placeholderLayout = _view?.FindViewById<View>(Resource.Id.imageViewTVPlaceholder);
                if (placeholderLayout is not null)
                {
                    placeholderLayout.Visibility = ViewStates.Visible;
                }

                // Hide stop button initially
                var stopButton = _view?.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaTVStop);
                if (stopButton is not null)
                {
                    stopButton.Visibility = ViewStates.Invisible;
                }
            }
            catch (Exception ex)
            {
                LogError("EnsureInitialPlayerVisibility", ex);
            }
        }

        private void SubscribeToEvents()
        {
            MPlayer.StatusChanged -= PlayerStatusChanged;
            MPlayer.StatusChanged += PlayerStatusChanged;

            if (_view is null) return;

            SafeSubscribe<FloatingActionButton>(Resource.Id.fabActionTV, SwitchFavorites);
            SafeSubscribe<NeoRectView>(Resource.Id.rectButtonMediaTVStop, MediaPlayerStopEvent);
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

        private void InitializeBottomSheet()
        {
            if (_view is null) return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerTV);
            if (bottomSheet is null) return;

            if (_bottomSheetCallback is null)
            {
                var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                _bottomSheetCallback = new ButtomSheetBehaviorCallback();
                _bottomSheetCallback.StateChange += BottomSheetStateChanged;
                bottomSheetBehavior.AddBottomSheetCallback(_bottomSheetCallback);
            }
        }

        private void FABPreviousClickedEvent(object? sender, EventArgs args) => PlayPreviousStation();
        private void FABNextClickedEvent(object? sender, EventArgs args) => PlayNextStation();
        private void MediaPlayerStopEvent(object? sender, EventArgs args) => MediaPlayerStop();

        private void PlayerStatusChanged(object? sender, MPlayerStatus state)
        {
            if (_isDisposed) return;

            try
            {
                switch (state.Status)
                {
                    case MediaPlayerStatus.stopped:
                        HandlePlayerStopped();
                        break;
                    case MediaPlayerStatus.playing:
                        HandlePlayerPlaying(state);
                        break;
                }
            }
            catch (Exception ex)
            {
                LogError("PlayerStatusChanged", ex);
            }
        }

        private void HandlePlayerStopped()
        {
            CancelConnectionTimeout();

            if (_isPlaying)
            {
                _isPlaying = false;
                _dataAdapter?.SetPlayingStation(-1);
                SetPlayerVisible(false);
            }

            // Exit fullscreen mode when playback stops (e.g. no internet)
            if (_isPlayerFullScreen)
            {
                SwitchFullScreen(toNormalAnyway: true);
            }
        }

        private void HandlePlayerPlaying(MPlayerStatus state)
        {
            bool isMediaSource = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video;

            if (isMediaSource)
            {
                // Stream connected successfully - cancel timeout
                CancelConnectionTimeout();

                _isPlaying = true;
                SetPlayerVisible(true);
                
                if (_dataAdapter is not null && state.StationID != _dataAdapter.GetPlayingStationID())
                {
                    _dataAdapter.SetPlayingStation(state.StationID);
                    SetPlayingStation(_dataAdapter.GetStationByID(state.StationID));
                }
            }
            else if (_isPlaying)
            {
                _isPlaying = false;
                SetPlayerVisible(false);
                _dataAdapter?.SetPlayingStation(-1);
            }
        }

        private void SetPlayerVisible(bool visible)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var playerLayout = _view.FindViewById<View>(Resource.Id.videoViewTV);
                var placeholderLayout = _view.FindViewById<View>(Resource.Id.imageViewTVPlaceholder);
                var stopButton = _view.FindViewById<NeoRectView>(Resource.Id.rectButtonMediaTVStop);

                if (playerLayout is null) return;

                if (visible)
                {
                    // Show player
                    if (playerLayout.Visibility != ViewStates.Visible)
                    {
                        playerLayout.Visibility = ViewStates.Visible;
                        playerLayout.BringToFront();
                    }
                    
                    // Hide placeholder
                    if (placeholderLayout is not null && placeholderLayout.Visibility != ViewStates.Invisible)
                    {
                        placeholderLayout.Visibility = ViewStates.Invisible;
                    }
                    
                    // Show stop button
                    if (stopButton is not null && stopButton.Visibility != ViewStates.Visible)
                    {
                        stopButton.Visibility = ViewStates.Visible;
                    }
                }
                else
                {
                    // Hide player
                    if (playerLayout.Visibility != ViewStates.Invisible)
                    {
                        playerLayout.Visibility = ViewStates.Invisible;
                    }
                    
                    // Show placeholder
                    if (placeholderLayout is not null && placeholderLayout.Visibility != ViewStates.Visible)
                    {
                        placeholderLayout.Visibility = ViewStates.Visible;
                    }
                    
                    // Hide stop button
                    if (stopButton is not null && stopButton.Visibility != ViewStates.Invisible)
                    {
                        stopButton.Visibility = ViewStates.Invisible;
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("SetPlayerVisible", ex);
            }
        }

        private void SetViewVisibility<T>(int resourceId, ViewStates visibility) where T : View
        {
            var view = _view?.FindViewById<T>(resourceId);
            if (view is not null)
            {
                view.Visibility = visibility;
            }
        }

        private void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                if (_isPlayerFullScreen)
                {
                    SetLayoutForFullScreen();
                }
                else
                {
                    SetLayoutForNormalMode();
                }
            }
            catch (Exception ex)
            {
                LogError("SetLayout", ex);
            }
        }

        private void SetLayoutForNormalMode()
        {
            try
            {
                _isSquare = AppLayout.IsViewNearlySquare(_view!.Width, _view.Height) || 
                           AppLayout.AppStyle!.ModuleFixedSquareFormat;

                var moduleLayout = new ModuleLayout();
                var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

                var mainView = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMediaTV);
                if (mainView is not null)
                {
                    AppLayout.AppLayoutApply(mainView);
                }

                var bottomSheet = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerTV);
                var bottomSheetDrag = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintlayoutBottomSheetTVHeader);
                
                if (bottomSheet is null || bottomSheetDrag is null) return;

                var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);

                if (_isSquare)
                {
                    ConfigureSquareLayout(bottomSheet, bottomSheetDrag, bottomSheetBehavior, mainView, moduleLayout, viewInnerMargin);
                }
                else
                {
                    ConfigureNonSquareLayout(bottomSheet, bottomSheetDrag, bottomSheetBehavior, mainView, moduleLayout, viewInnerMargin);
                }

                UpdateFavoritesButtonVisibility();
                UpdatePlayerState();
            }
            catch (Exception ex)
            {
                LogError("SetLayoutForNormalMode", ex);
            }
        }

        private void ConfigureSquareLayout(ConstraintLayout bottomSheet, ConstraintLayout bottomSheetDrag,
            BottomSheetBehavior bottomSheetBehavior, ConstraintLayout? mainView, 
            ModuleLayout moduleLayout, ModuleMargin viewInnerMargin)
        {
            var fabFavorites = _view!.FindViewById<FloatingActionButton>(Resource.Id.fabActionTV);
            fabFavorites?.Animate()?.Alpha(0f)?.SetDuration(ActionButtonFadeDurationMs)?
                .WithEndAction(new Java.Lang.Runnable(() => { if (fabFavorites != null) fabFavorites.Visibility = ViewStates.Gone; }))?.Start();

            bottomSheetBehavior.Draggable = true;
            bottomSheetDrag.Visibility = ViewStates.Visible;
            bottomSheetDrag.LayoutParameters!.Height = AppLayout.AppStyle!.BottomSheetPeekHeight;
            bottomSheetDrag.SetPadding(AppLayout.AppSize!.LayoutBaseSize, 0, AppLayout.AppSize.LayoutBaseSize, 0);
            
            BottomSheetCollapse(true);

            var videoView = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutLayoutTVVideoView);
            var coordinator = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerTV);
            
            if (mainView is not null && videoView is not null && coordinator is not null)
            {
                moduleLayout.SetModuleLayout(mainView, videoView, coordinator, _viewFrameStyle, viewInnerMargin, _isSquare);
            }

            bottomSheet.LayoutParameters!.Height = (int)(mainView!.Height * 0.9);
            bottomSheet.Tag = "bottomsheet";
            AppLayout.SetBottomSheetStyle(bottomSheet);

            bottomSheet.Touch -= DragHandleTouch;
            bottomSheet.Touch += DragHandleTouch;
        }

        private void ConfigureNonSquareLayout(ConstraintLayout bottomSheet, ConstraintLayout bottomSheetDrag,
            BottomSheetBehavior bottomSheetBehavior, ConstraintLayout? mainView, 
            ModuleLayout moduleLayout, ModuleMargin viewInnerMargin)
        {
            bottomSheet.Tag = "bottomsheetoptional";
            AppLayout.SetBottomSheetStyle(bottomSheet);
            bottomSheetBehavior.Draggable = false;
            bottomSheetDrag.Visibility = ViewStates.Gone;
            bottomSheetDrag.Enabled = false;
            
            BottomSheetCollapse(false);

            var videoView = _view!.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutLayoutTVVideoView);
            var coordinator = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerTV);
            
            if (mainView is not null && videoView is not null && coordinator is not null)
            {
                moduleLayout.SetModuleLayout(mainView, videoView, coordinator, _viewFrameStyle, viewInnerMargin, _isSquare);
            }

            bottomSheet.Touch -= DragHandleTouch;
        }

        private void UpdateFavoritesButtonVisibility()
        {
            var fabAction = _view?.FindViewById<FloatingActionButton>(Resource.Id.fabActionTV);
            if (fabAction is not null)
            {
                fabAction.Visibility = (!_favoritesPrefered && !_isPlayerFullScreen) 
                    ? ViewStates.Visible 
                    : ViewStates.Gone;
            }
        }

        private void UpdatePlayerState()
        {
            if (_dataAdapter is null) 
            {
                // No adapter yet - ensure player is hidden
                SetPlayerVisible(false);
                return;
            }

            try
            {
                bool isMediaPlaying = false;
                
                try
                {
                    isMediaPlaying = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video &&
                                     MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped;
                }
                catch (Exception)
                {
                    // MPlayer might not be initialized yet
                    isMediaPlaying = false;
                }

                if (isMediaPlaying)
                {
                    SetPlayerVisible(true);
                    _dataAdapter.SetPlayingStation(MPlayer.PlayingStationID);
                }
                else
                {
                    SetPlayerVisible(false);
                    _dataAdapter.SetPlayingStation(-1);
                }
            }
            catch (Exception ex)
            {
                LogError("UpdatePlayerState", ex);
                // On error, ensure player is hidden
                SetPlayerVisible(false);
            }
        }

        private void SetLayoutForFullScreen()
        {
            if (_view is null || Activity is null || _isDisposed) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var mainView = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMediaTV);
                    var tvView = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutLayoutTVVideoView);
                    var stationView = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerTV);

                    if (mainView is null || tvView is null || stationView is null) return;

                    var layoutParams = new ConstraintLayout.LayoutParams(tvView.LayoutParameters!);

                    if (_isPlayerFullScreen)
                    {
                        ConfigureFullscreenMode(mainView, tvView, stationView, layoutParams);
                    }
                    else
                    {
                        ConfigureNormalMode(mainView, tvView, stationView, layoutParams);
                    }
                }
                catch (Exception ex)
                {
                    LogError("SetLayoutForFullScreen", ex);
                }
            });
        }

        private void ConfigureFullscreenMode(ConstraintLayout mainView, ConstraintLayout tvView,
            CoordinatorLayout stationView, ConstraintLayout.LayoutParams layoutParams)
        {
            AppLayout.VideoShowingFullScreen = true;

            stationView.Visibility = ViewStates.Gone;
            SetViewVisibility<FloatingActionButton>(Resource.Id.fabActionTV, ViewStates.Gone);

            var playerLayout = _view?.FindViewById<View>(Resource.Id.videoViewTV);
            if (playerLayout is not null)
            {
                playerLayout.SetBackgroundColor(Android.Graphics.Color.Black);
            }

            layoutParams.TopToTop = mainView.Id;
            layoutParams.LeftToLeft = mainView.Id;
            layoutParams.RightToRight = mainView.Id;
            layoutParams.BottomToBottom = mainView.Id;
            layoutParams.TopMargin = 0;
            layoutParams.BottomMargin = 0;
            layoutParams.LeftMargin = 0;
            layoutParams.RightMargin = 0;
            layoutParams.Height = ViewGroup.LayoutParams.MatchParent;
            layoutParams.Width = ViewGroup.LayoutParams.MatchParent;

            tvView.BringToFront();
            tvView.LayoutParameters = layoutParams;
            tvView.RequestLayout();

            bool rotateToLandscape = _settings?.Get("MediaTVRotateToLandscape", true) ?? true;
            VideoFullScreenRequest?.Invoke(this, new VideoFullScreenRequestData(true, rotateToLandscape));
        }

        private void ConfigureNormalMode(ConstraintLayout mainView, ConstraintLayout tvView,
            CoordinatorLayout stationView, ConstraintLayout.LayoutParams layoutParams)
        {
            bool rotateToLandscape = _settings?.Get("MediaTVRotateToLandscape", true) ?? true;
            VideoFullScreenRequest?.Invoke(this, new VideoFullScreenRequestData(false, rotateToLandscape));

            var moduleLayout = new ModuleLayout();
            var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

            stationView.Visibility = ViewStates.Visible;
            SetViewVisibility<FloatingActionButton>(Resource.Id.fabActionTV, ViewStates.Visible);

            var playerLayout = _view?.FindViewById<View>(Resource.Id.videoViewTV);
            if (playerLayout is not null)
            {
                playerLayout.SetBackgroundColor(Android.Graphics.Color.Transparent);
            }

            SetLayout();

            if (AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Landscape)
            {
                layoutParams.TopToTop = mainView.Id;
                layoutParams.LeftToLeft = mainView.Id;
                layoutParams.RightToRight = ConstraintLayout.LayoutParams.Unset;
                layoutParams.RightToLeft = stationView.Id;
                layoutParams.BottomToBottom = mainView.Id;
                layoutParams.TopMargin = viewInnerMargin.Top;
                layoutParams.BottomMargin = viewInnerMargin.Bottom;
                layoutParams.LeftMargin = viewInnerMargin.Left;
                layoutParams.RightMargin = viewInnerMargin.Right / 2;
                layoutParams.Height = 0;
                layoutParams.Width = 0;
            }
            else
            {
                layoutParams.TopToTop = mainView.Id;
                layoutParams.LeftToLeft = mainView.Id;
                layoutParams.RightToRight = mainView.Id;
                layoutParams.BottomToBottom = ConstraintLayout.LayoutParams.Unset;
                layoutParams.BottomToTop = stationView.Id;
                layoutParams.TopMargin = viewInnerMargin.Top;
                layoutParams.BottomMargin = viewInnerMargin.Bottom / 2;
                layoutParams.LeftMargin = viewInnerMargin.Left;
                layoutParams.RightMargin = viewInnerMargin.Right;
                layoutParams.Height = 0;
                layoutParams.Width = 0;
            }

            tvView.BringToFront();
            tvView.LayoutParameters = layoutParams;
            tvView.RequestLayout();

            _mainHandler?.PostDelayed(() =>
            {
                if (!_isDisposed)
                {
                    AppLayout.VideoShowingFullScreen = false;
                    SetLayout();
                }
            }, FullScreenTransitionDelayMs);
        }

        private void DragHandleTouch(object? sender, View.TouchEventArgs args)
        {
            if (_view is null || _isDisposed || args.Event?.Action != MotionEventActions.Down) return;

            try
            {
                var bottomSheet = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerTV);
                if (bottomSheet is null) return;

                var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                bool shouldCollapse = bottomSheetBehavior.State == BottomSheetBehavior.StateExpanded;
                BottomSheetCollapse(shouldCollapse);
            }
            catch (Exception ex)
            {
                LogError("DragHandleTouch", ex);
            }
        }

        private void BottomSheetStateChanged(object? sender, int state)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var imageView = _view.FindViewById<ImageView>(Resource.Id.imageViewBottomSheetSwitchTV);
                var fabFavorites = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionTV);

                if (state == BottomSheetBehavior.StateExpanded)
                {
                    imageView?.Animate()?.Rotation(180f)?.SetDuration(ActionButtonFadeDurationMs)?.Start();
                    FadeInView(fabFavorites);
                }
                else
                {
                    imageView?.Animate()?.Rotation(0f)?.SetDuration(ActionButtonFadeDurationMs)?.Start();
                    FadeOutView(fabFavorites);
                }
            }
            catch (Exception ex)
            {
                LogError("BottomSheetStateChanged", ex);
            }
        }

        private void FadeInView(View? view)
        {
            view?.Animate()?.Alpha(1f)?.SetDuration(ActionButtonFadeDurationMs)?
                .WithStartAction(new Java.Lang.Runnable(() => { if (view != null) view.Visibility = ViewStates.Visible; }))?.Start();
        }

        private void FadeOutView(View? view)
        {
            view?.Animate()?.Alpha(0f)?.SetDuration(ActionButtonFadeDurationMs)?
                .WithEndAction(new Java.Lang.Runnable(() => { if (view != null) view.Visibility = ViewStates.Gone; }))?.Start();
        }

        private void BottomSheetCollapse(bool collapse)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var bottomSheet = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerTV);
                if (bottomSheet is null) return;

                var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                bottomSheetBehavior.State = collapse 
                    ? BottomSheetBehavior.StateCollapsed 
                    : BottomSheetBehavior.StateExpanded;
            }
            catch (Exception ex)
            {
                LogError("BottomSheetCollapse", ex);
            }
        }

        public bool SwitchFullScreen(bool toNormalAnyway = false)
        {
            try
            {
                bool switched = false;

                if (toNormalAnyway)
                {
                    if (_isPlayerFullScreen) switched = true;
                    _isPlayerFullScreen = false;
                    DisableViewPager?.Invoke(this, 0);
                    SetLayoutForFullScreen();
                }
                else if (_isVisibleToUser)
                {
                    bool canGoFullscreen = !_isPlayerFullScreen && 
                                         MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video &&
                                         MPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing;

                    if (canGoFullscreen)
                    {
                        if (!_isPlayerFullScreen) switched = true;
                        _isPlayerFullScreen = true;
                        DisableViewPager?.Invoke(this, -1);
                        SetLayoutForFullScreen();
                    }
                    else
                    {
                        if (_isPlayerFullScreen) switched = true;
                        _isPlayerFullScreen = false;
                        DisableViewPager?.Invoke(this, 0);
                        SetLayoutForFullScreen();
                    }
                }

                return switched;
            }
            catch (Exception ex)
            {
                LogError("SwitchFullScreen", ex);
                return false;
            }
        }

        private void PlayPreviousStation()
        {
            if (_dataAdapter is null) return;

            try
            {
                int playingStation = GetPlayingStationID();
                var previousStation = playingStation >= 0 
                    ? _dataAdapter.GetPreviousStationByID(playingStation)
                    : _dataAdapter.GetStation(0);

                if (previousStation is not null)
                {
                    MediaPlayerStart(previousStation);
                }
            }
            catch (Exception ex)
            {
                LogError("PlayPreviousStation", ex);
            }
        }

        private void PlayNextStation()
        {
            if (_dataAdapter is null) return;

            try
            {
                int playingStation = GetPlayingStationID();
                var nextStation = playingStation >= 0 
                    ? _dataAdapter.GetNextStationByID(playingStation)
                    : _dataAdapter.GetStation(0);

                if (nextStation is not null)
                {
                    MediaPlayerStart(nextStation);
                }
            }
            catch (Exception ex)
            {
                LogError("PlayNextStation", ex);
            }
        }

        private void InitData()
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
                    DataBind();
                }
                catch (Exception ex)
                {
                    LogError("InitData", ex);
                    _isInitializing = false;
                }
            }
        }

        private void DataBind()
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
                        SetViewVisibility<LinearLayout>(Resource.Id.viewLoadingTV, ViewStates.Visible);
                    }
                    catch (Exception ex)
                    {
                        LogError("DataBind UI", ex);
                    }
                });

                if (_dataAdapter is null && _settings is not null)
                {
                    var sourceList = new List<MediaCategory>();
                    if (_settings.Get("MediaTVShowLiveTV", true)) sourceList.Add(MediaCategory.TV);
                    if (_settings.Get("MediaTVShowRelaxVideos", false)) sourceList.Add(MediaCategory.Video);

                    var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewTV);
                    if (recyclerView is not null)
                    {
                        _dataAdapter = new MediaAlbumAdapter(Activity, MediaView.TV, sourceList, _settings, recyclerView);
                        _dataAdapter.ItemClick -= TVOnItemClick;
                        _dataAdapter.ItemClick += TVOnItemClick;
                        _dataAdapter.DataSet -= DataSet;
                        _dataAdapter.DataSet += DataSet;
                    }
                }

                if (_dataAdapter is not null)
                {
                    _dataAdapter.DataLoad();
                }
                else
                {
                    // Adapter could not be created — reset state and hide loading
                    lock (_initLock) { _isInitializing = false; }
                    SetViewVisibility<LinearLayout>(Resource.Id.viewLoadingTV, ViewStates.Gone);
                }
            }
            catch (Exception ex)
            {
                LogError("DataBind", ex);
                lock (_initLock) { _isInitializing = false; }
                SetViewVisibility<LinearLayout>(Resource.Id.viewLoadingTV, ViewStates.Gone);
            }
        }

        private void DataSet(object? sender, bool success)
        {
            if (_isDisposed || _view is null) return;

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

                SetViewVisibility<LinearLayout>(Resource.Id.viewLoadingTV, ViewStates.Gone);
                SetFavoritesButtonStyle(_dataAdapter?.GetFavoritesMode() ?? false);
            }
            catch (Exception ex)
            {
                LogError("DataSet", ex);
            }
        }

        private void TVOnItemClick(object? sender, MediaStation curItem)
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
                bool isCurrentlyPlaying = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video &&
                                         MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped &&
                                         MPlayer.PlayingStationID == curItem.ID;

                if (isCurrentlyPlaying || curItem.IsPlaying)
                {
                    // Station is playing - stop it
                    _dataAdapter?.SetPlayingStation(-1);
                    MediaPlayerStop();
                }
                else
                {
                    // Station is not playing - start it
                    _dataAdapter?.SetPlayingStation(curItem.ID);
                    MediaPlayerStart(curItem);
                    if (_isSquare || (AppLayout.AppStyle is not null && AppLayout.AppStyle.ModuleFixedSquareFormat))
                    {
                        BottomSheetCollapse(true);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("TVOnItemClick", ex);
            }
        }

        public bool MediaPlayerStart(MediaStation? station = null)
        {
            if (_view is null || _isDisposed) return false;

            try
            {
                station ??= _dataAdapter?.GetStation(0);
                if (station is null) return false;

                if (DataPoolMedia.GetRelaxVideoName(station.StreamLink) is { } videoName &&
                    !DataPoolMedia.RelaxVideos.IsAvailable(videoName))
                {
                    _ = DownloadRelaxVideoAsync(station, videoName);
                    return false;
                }

                // Cancel any pending player operations from a previous start/stop
                CancelPendingPlayerOperations();

                _isPlaying = true;

                var playerView = _view.FindViewById<PlayerView>(Resource.Id.videoViewTV);
                if (playerView is null) return false;

                playerView.Player = MPlayer.PlayerController;
                playerView.ResizeMode = AspectRatioFrameLayout.ResizeModeFit;

                // Update UI immediately for responsive feedback
                _dataAdapter?.SetPlayingStation(station.ID);
                SetPlayingStation(station);
                SetPlayerVisible(true);

                // Gather data needed for deferred operation while still on UI thread
                bool useFavorites = GetFavoritesMode();
                bool smallPlaylist = (_dataAdapter?.ItemCount ?? 0) < 50;
                bool usePlaylist = (useFavorites || smallPlaylist) && _dataAdapter is not null;
                bool reuseExistingPlaylist = false;
                List<MediaStation>? playlist = null;

                if (usePlaylist)
                {
                    bool isMediaSource = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video;

                    if (isMediaSource && MPlayer.PlaylistIsSet && _isPlaylistSet)
                    {
                        reuseExistingPlaylist = true;
                    }
                    else
                    {
                        playlist = _dataAdapter?.GetPlaylist();
                        if (playlist is null) usePlaylist = false;
                    }
                }

                // Sequence counter: if another start/stop happens before this callback
                // executes, the callback will detect the mismatch and skip itself
                var expectedSequence = Interlocked.Increment(ref _playerOperationSequence);
                var capturedStation = station;
                var capturedPlayerView = playerView;

                // Defer MPlayer operations to the next main loop iteration
                // so the UI updates above render first, keeping the frontend responsive
                var startRunnable = new Java.Lang.Runnable(() =>
                {
                    if (_isDisposed || _playerOperationSequence != expectedSequence) return;

                    try
                    {
                        if (usePlaylist)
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
                            SetPlayerVisible(false);
                        }
                        LogError("MediaPlayerStart-Deferred", ex);
                    }
                });

                _pendingPlayerRunnable = startRunnable;

                bool isRelaxVideo = DataPoolMedia.GetMediaCategoryFromString(station.Category) == MediaCategory.Video;
                bool spotifyActive = SpotifyPlayer.SpotifyConnected && SpotifyPlayer.PlayingStationID > 0 &&
                                     SpotifyPlayer.PlayerCurrentStatus is MediaPlayerStatus.playing or MediaPlayerStatus.loading;

                if (isRelaxVideo && MPlayer.PlayingSource != MediaCategory.Video)
                {
                    MPlayer.RelaxVideoMuted = true;
                }

                if (isRelaxVideo && spotifyActive && MPlayer.PlayingSource != MediaCategory.Video)
                {
                    _ = StartVideoWithSpotifyQuestionAsync(startRunnable, expectedSequence);
                }
                else
                {
                    _mainHandler?.Post(startRunnable);
                }

                // Start connection timeout - if stream doesn't start playing within
                // the timeout (e.g. geo-blocked stream with no HTTP error, just hanging),
                // stop it automatically. Quick errors (403) are handled by MPlayer.OnPlayerError.
                StartConnectionTimeout(expectedSequence);

                var resizeRunnable = new Java.Lang.Runnable(() =>
                {
                    if (!_isDisposed && capturedPlayerView is not null)
                    {
                        capturedPlayerView.ResizeMode = AspectRatioFrameLayout.ResizeModeFit;
                    }
                });

                _pendingPlayerResizeRunnable = resizeRunnable;
                _mainHandler?.PostDelayed(resizeRunnable, PlayerResizeDelayMs);

                return true;
            }
            catch (Exception ex)
            {
                LogError("MediaPlayerStart", ex);
                _isPlaying = false;
                return false;
            }
        }

        private async Task DownloadRelaxVideoAsync(MediaStation station, string videoName)
        {
            // The tapped tile is already highlighted - show what is actually playing instead
            bool isMediaPlaying = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video &&
                                  MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped;
            _dataAdapter?.SetPlayingStation(isMediaPlaying ? MPlayer.PlayingStationID : -1);

            if (Activity is not { } activity || _videoDownload is not null) return;

            using var cancellation = new CancellationTokenSource();
            _videoDownload = cancellation;
            int sequence = _playerOperationSequence;
            var dialogs = new Dialogs(activity);
            string title = activity.GetString(Resource.String.RelaxVideo);

            try
            {
                var store = DataPoolMedia.RelaxVideos;
                if (store.Find(videoName) is null)
                {
                    await Task.Run(() => store.RefreshAsync(cancellation.Token));
                }
                var video = store.Find(videoName) ?? throw new InvalidOperationException($"Unknown video {videoName}");
                int megabytes = (int)Math.Ceiling(video.Size / 1048576.0);

                using (dialogs.BusyBox(title, activity.GetString(Resource.String.RelaxVideoDownloading, megabytes), cancellation.Cancel))
                {
                    await Task.Run(() => store.DownloadAsync(videoName, cancellation.Token)).WaitAsync(cancellation.Token);
                }

                if (_isDisposed || _playerOperationSequence != sequence) return;

                _isPlaylistSet = false;
                _dataAdapter?.SetPlayingStation(station.ID);
                MediaPlayerStart(station);
            }
            catch (Exception) when (cancellation.IsCancellationRequested)
            {
                // Cancelled by the user
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                if (!_isDisposed)
                {
                    await dialogs.MessageBox(title, activity.GetString(Resource.String.RelaxVideoDownloadFailed),
                        activity.GetString(Resource.String.OK));
                }
            }
            finally
            {
                _videoDownload = null;
            }
        }

        private async Task StartVideoWithSpotifyQuestionAsync(Java.Lang.Runnable startRunnable, int expectedSequence)
        {
            try
            {
                if (Activity is null) return;

                string title = Resources.GetString(Resource.String.Spotify) ?? "Spotify";
                string question = Resources.GetString(Resource.String.SpotifyContinueQuestion) ?? "Continue Spotify playback?";
                string yesText = Resources.GetString(Resource.String.Yes) ?? "Yes";
                string noText = Resources.GetString(Resource.String.No) ?? "No";

                string? answer = await new Dialogs(Activity).QuestionBox(title, question, yesText, noText);
                if (_isDisposed || _playerOperationSequence != expectedSequence) return;

                bool continueSpotify = answer == yesText;
                MPlayer.RelaxVideoMuted = continueSpotify;

                if (!continueSpotify)
                {
                    SpotifyPlayer.Stop();
                }

                _mainHandler?.Post(startRunnable);

                if (continueSpotify)
                {
                    _ = SpotifyPlayer.ResumeAfterVideoStart();
                }
            }
            catch (Exception ex)
            {
                LogError("StartVideoWithSpotifyQuestion", ex);
            }
        }

        private void MediaPlayerStop()
        {
            try
            {
                // Cancel any pending player start operations and timeout
                CancelPendingPlayerOperations();

                // Update UI immediately for responsive feedback
                _dataAdapter?.SetPlayingStation(-1);
                SetPlayerVisible(false);
                _isPlaying = false;

                // Sequence counter to skip stale callbacks
                var expectedSequence = Interlocked.Increment(ref _playerOperationSequence);

                // Defer MPlayer.Stop to the next main loop iteration
                // so the UI updates above render first
                var stopRunnable = new Java.Lang.Runnable(() =>
                {
                    if (_isDisposed || _playerOperationSequence != expectedSequence) return;

                    try
                    {
                        // Stopping a Relax video must not stop a coexisting Spotify playback
                        MPlayer.Stop(stopAnyway: MPlayer.PlayingSource != MediaCategory.Video);
                    }
                    catch (Exception ex)
                    {
                        LogError("MediaPlayerStop-Deferred", ex);
                    }
                });

                _pendingPlayerRunnable = stopRunnable;
                _mainHandler?.Post(stopRunnable);
            }
            catch (Exception ex)
            {
                LogError("MediaPlayerStop", ex);
            }
        }

        /// <summary>
        /// Removes any pending MPlayer start/stop/resize callbacks from the main handler queue.
        /// This prevents stale operations from stacking up during rapid station switches.
        /// </summary>
        private void CancelPendingPlayerOperations()
        {
            if (_mainHandler is null) return;

            if (_pendingPlayerRunnable is not null)
            {
                _mainHandler.RemoveCallbacks(_pendingPlayerRunnable);
                _pendingPlayerRunnable = null;
            }

            if (_pendingPlayerResizeRunnable is not null)
            {
                _mainHandler.RemoveCallbacks(_pendingPlayerResizeRunnable);
                _pendingPlayerResizeRunnable = null;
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

        /// <summary>
        /// Listener for the built-in fullscreen button in Media3 PlayerView.
        /// </summary>
        private sealed class FullscreenClickListener(MediaTV parent) : Java.Lang.Object, PlayerView.IFullscreenButtonClickListener
        {
            public void OnFullscreenButtonClick(bool isFullScreen)
            {
                try
                {
                    parent.SwitchFullScreen();
                }
                catch (Exception ex)
                {
                    parent.LogError("FullscreenClickListener", ex);
                }
            }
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

        private void SetFavoritesButtonStyle(bool favoritesMode)
        {
            if (_view is null || Activity is null || _isDisposed) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var favoritesButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionTV);
                    if (favoritesButton is null) return;

                    if (favoritesMode)
                    {
                        favoritesButton.SetImageResource(Resource.Drawable.FavoriteOn);
                        if (AppLayout.AppStyle is not null)
                            favoritesButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                    }
                    else
                    {
                        favoritesButton.SetImageResource(Resource.Drawable.FavoriteOff);
                        if (AppLayout.AppStyle is not null)
                            favoritesButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                    }
                }
                catch (Exception ex)
                {
                    LogError("SetFavoritesButtonStyle", ex);
                }
            });
        }

        private void SetPlayingStation(MediaStation? playingStation)
        {
            if (playingStation is null) return;

            try
            {
                var storage = new SimpleStorage("TV");
                storage.Put("PlayingStationID", playingStation.ID);
            }
            catch (Exception ex)
            {
                LogError("SetPlayingStation", ex);
            }
        }

        private int GetPlayingStationID()
        {
            try
            {
                var storage = new SimpleStorage("TV");
                return storage.Get("PlayingStationID", -1);
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private bool GetFavoritesMode()
        {
            try
            {
                return _settings?.Get("MediaTVFavoritesMode", true) ?? false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool BackButtonHandle()
        {
            try
            {
                if (_isPlayerFullScreen)
                {
                    SwitchFullScreen();
                    return true;
                }
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void ReattachPlayerView()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var playerView = _view.FindViewById<PlayerView>(Resource.Id.videoViewTV);
                if (playerView is null) return;

                playerView.ResizeMode = AspectRatioFrameLayout.ResizeModeFit;

                bool isMediaPlaying = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video &&
                                      MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped;

                if (isMediaPlaying && playerView.Player != MPlayer.PlayerController)
                {
                    playerView.Player = MPlayer.PlayerController;
                }

                _mainHandler?.PostDelayed(() =>
                {
                    if (!_isDisposed && playerView is not null)
                    {
                        playerView.ResizeMode = AspectRatioFrameLayout.ResizeModeFit;
                    }
                }, PlayerResizeDelayMs);
            }
            catch (Exception ex)
            {
                LogError("ReattachPlayerView", ex);
            }
        }

        public void Reload()
        {
            if (_view is null || _isDisposed || !_isVisibleToUser) return;

            try
            {
                // Re-initialize PlayerView ResizeMode to ensure Fit mode
                ReattachPlayerView();

                lock (_initLock)
                {
                    _isInitialized = false;
                    _isInitializing = false; // Force reset — explicit reload overrides any stuck state
                }
                InitData();
            }
            catch (Exception ex)
            {
                LogError("Reload", ex);
            }
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                if (settingsChange)
                {
                    lock (_initLock)
                    {
                        _isInitialized = false;
                        _isInitializing = false; // Force reset — settings change requires fresh load
                    }
                    InitData();
                }
                SetLayout();
            }
            catch (Exception ex)
            {
                LogError("Redraw", ex);
            }
        }

        public void SetVisibleToUser(bool visible)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            try
            {
                bool wasVisible = _isVisibleToUser;
                _isVisibleToUser = visible;

                if (_isVisibleToUser)
                {
                    SetLayout();

                    // ? Only init if not already initializing AND (not initialized OR needs refresh)
                    if (!_isInitializing)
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
                    
                    // ? Check if video is playing and show player if needed
                    Activity.RunOnUiThread(() =>
                    {
                        if (_isDisposed || _view is null) return;
                        
                        try
                        {
                            bool isMediaPlaying = false;
                            int playingStationID = -1;
                            
                            try
                            {
                                isMediaPlaying = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video &&
                                               MPlayer.PlayerCurrentStatus != MediaPlayerStatus.stopped;
                                playingStationID = MPlayer.PlayingStationID;
                            }
                            catch (Exception)
                            {
                                // MPlayer might not be initialized yet
                            }

                            if (isMediaPlaying)
                            {
                                
                                // Attach player view
                                var playerView = _view.FindViewById<PlayerView>(Resource.Id.videoViewTV);
                                if (playerView is not null && playerView.Player != MPlayer.PlayerController)
                                {
                                    playerView.Player = MPlayer.PlayerController;
                                    playerView.ResizeMode = AspectRatioFrameLayout.ResizeModeFit;
                                }
                                
                                // Show player
                                SetPlayerVisible(true);
                                
                                // Update adapter
                                if (_dataAdapter is not null && playingStationID >= 0)
                                {
                                    _dataAdapter.SetPlayingStation(playingStationID);
                                }
                            }
                            else
                            {
                            }
                        }
                        catch (Exception ex)
                        {
                            LogError("SetVisibleToUser - UpdatePlayerState", ex);
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUser", ex);
            }
        }

        public void SetSorting(int sorting)
        {
            if (_settings is null || sorting is < 0 or > 2) return;

            try
            {
                _settings.Put("MediaTVSort", sorting);
                Reload();
            }
            catch (Exception ex)
            {
                LogError("SetSorting", ex);
            }
        }

        public bool SkipNext(bool tryPlay = true)
        {
            try
            {
                bool isMediaPlaying = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video &&
                                     MPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing;

                if (isMediaPlaying)
                {
                    PlayNextStation();
                    return true;
                }
                
                if (tryPlay || MPlayer.PlayerCurrentStatus != MediaPlayerStatus.playing)
                {
                    return MediaPlayerStart();
                }

                return false;
            }
            catch (Exception ex)
            {
                LogError("SkipNext", ex);
                return false;
            }
        }

        public bool SkipPrevious(bool tryPlay = true)
        {
            try
            {
                bool isMediaPlaying = MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video &&
                                     MPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing;

                if (isMediaPlaying)
                {
                    PlayPreviousStation();
                    return true;
                }
                
                if (tryPlay || MPlayer.PlayerCurrentStatus != MediaPlayerStatus.playing)
                {
                    return MediaPlayerStart();
                }
                
                return false;
            }
            catch (Exception ex)
            {
                LogError("SkipPrevious", ex);
                return false;
            }
        }

        public bool MediaSwitchFullscreen() => SwitchFullScreen();

        public bool TVTryPlay() => MediaPlayerStart();

        public void TimerSwitchTick()
        {
            // Reserved for future timer-based functionality
        }

        public bool SwitchTick() => false;

        private void LogError(string methodName, Exception ex)
        {
        }
    }
}
