using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using AndroidX.SwipeRefreshLayout.Widget;
using Google.Android.Material.FloatingActionButton;
using Launcher21.Models;
using System.Drawing;
using TouchImageViewer;

namespace Launcher21
{
    public class MediaPhotos : AndroidX.Fragment.App.Fragment
    {
        private const int DataRefreshIntervalSeconds = 30;
        private const int MenuAnimationDelayMs = 500;
        private const int SwipeRefreshDebounceMilliseconds = 1000;
        private const int ActionButtonFadeDelay = 5000;
        
        public SimpleStorage? MySettings { get; set; }

        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private readonly bool _singlePhotoPrefered;
        private readonly bool _favoritesPrefered;
        private readonly bool _internetImagesEnabledDefault;

        private View? _view;
        private Size _viewSize;
        private PhotoAlbumAdapter? _dataAdapter;
        internal List<Photo>? _photosToDelete;
        private Handler? _mainHandler;
        private AndroidX.Activity.Result.ActivityResultLauncher? _deletePhotosLauncher;
        private int _touchImageRequestId;
        private static readonly System.Net.Http.HttpClient _sharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

        private DateTime _updateLastTime = DateTime.MinValue;
        private DateTime _updateLastTry = DateTime.MinValue;
        private DateTime _lastSwipeRefreshTime = DateTime.MinValue;

        private bool _viewIsDrawn;
        private bool _menuIsVisible;
        private bool _singleMenuOpen;
        private bool _singlePhotoMode;
        private bool _fullScreenMode;
        private bool _visibleToUser;
        private bool _isInitializing;
        private bool _isInitialized;
        private bool _isDisposed;
        private bool _isSwipeRefreshing = false; // Debounce flag to prevent parallel DataLoad calls
        private bool _silentLoad;
        private bool _crossfadeLoad;
        private const int CrossfadeDurationMs = 150;
        private const int CrossfadeInDurationMs = 500;
        private const float CrossfadeMinAlpha = 0f;
        private bool _fabIsVisible;
        private int _zoomPhotoPosition = -1;
        private Handler? _fabHideHandler;
        private Java.Lang.Runnable? _fabHideRunnable;
        private RecyclerView.OnScrollListener? _scrollStateListener;
        private PinchToZoomListener? _pinchListener;

        public bool FavoriteButtonVisible { get; private set; } = true;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public MediaPhotos() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.single; }

        public MediaPhotos(ModuleParentPageInfo parentPage, bool favoritesPrefered = false, 
            bool singlePhotoPrefered = false, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single, 
            bool hideFavoriteButton = false, bool internetImagesEnabledDefault = false)
        {
            _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
            _viewFrameStyle = frameStyle;
            _favoritesPrefered = favoritesPrefered;
            _singlePhotoPrefered = singlePhotoPrefered;
            FavoriteButtonVisible = !hideFavoriteButton;
            _internetImagesEnabledDefault = internetImagesEnabledDefault;
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            try
            {
                base.OnCreate(savedInstanceState);

                // Register activity result launcher for photo deletion
                _deletePhotosLauncher = RegisterForActivityResult(
                    new StartIntentSenderForResultContract(),
                    new DeletePhotosCallback(this));

                ResetState();
            }
            catch (Exception ex)
            {
                LogError("OnCreate", ex);
            }
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                _view = inflater.Inflate(Resource.Layout.MediaPhoto, null);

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

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            try
            {
                base.OnConfigurationChanged(newConfig);
                
                if (!AppLayout.VideoShowingFullScreen)
                {
                    _viewSize = new Size(0, 0); // Force reload
                }
            }
            catch (Exception ex)
            {
                LogError("OnConfigurationChanged", ex);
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
                _menuIsVisible = false;
                _singlePhotoMode = false;
                _fullScreenMode = false;
                _fabIsVisible = false;
                _zoomPhotoPosition = -1;
                CancelFabHide();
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

                var recyclerView = _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                if (_scrollStateListener is not null)
                {
                    recyclerView?.RemoveOnScrollListener(_scrollStateListener);
                    _scrollStateListener = null;
                }
                if (_pinchListener is not null)
                {
                    recyclerView?.RemoveOnItemTouchListener(_pinchListener);
                    _pinchListener = null;
                }

                var topButton = _view?.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosTop);
                if (topButton is not null)
                {
                    topButton.Click -= ButtonJumpTop;
                }

                CancelFabHide();
                _fabHideHandler = null;

                if (_dataAdapter is not null)
                {
                    _dataAdapter.ItemClick -= PhotoOnItemClick;
                    _dataAdapter.ItemLongClick -= PhotoOnItemLongClick;
                    _dataAdapter.DataSet -= DataSet;
                    _dataAdapter.Dispose();
                    _dataAdapter = null;
                }

                _mainHandler = null;
                _view = null;
            }
            catch (Exception ex)
            {
                LogError("CleanupResources", ex);
            }
        }

        private void UnsubscribeFromEvents()
        {
            if (_view is null) return;

            SafeUnsubscribeClick<FloatingActionButton>(Resource.Id.fabActionPhotosFavorites, SwitchFavorites);
            SafeUnsubscribeClick<FloatingActionButton>(Resource.Id.fabActionPhotosMenu, FABMenuClick);
            SafeUnsubscribeClick<FloatingActionButton>(Resource.Id.fabActionPhotosWallpaper, SetPhotoAsBackground);
            SafeUnsubscribeClick<FloatingActionButton>(Resource.Id.fabActionPhotosShare, SharePhotos);
            SafeUnsubscribeClick<FloatingActionButton>(Resource.Id.fabActionPhotosDelete, DeletePhotos);
            SafeUnsubscribeClick<FloatingActionButton>(Resource.Id.fabActionPhotosInfo, InfoPhoto);
            SafeUnsubscribeRefresh(Resource.Id.swipeContainerPhotos, RefreshSwipeEvent);
            SafeUnsubscribeTouch(Resource.Id.touchImageViewMediaPhotoZoom, TouchImageViewTouchEvent);
            SafeUnsubscribeLongClick(Resource.Id.touchImageViewMediaPhotoZoom, TouchImageViewLongTouchEvent);
            SafeUnsubscribeClick<TouchImageView>(Resource.Id.touchImageViewMediaPhotoZoom, TouchImageViewTapEvent);

            DataPoolPhoto.InitFinished -= DataPoolUpdated;
        }

        private void SafeUnsubscribeClick<T>(int resourceId, EventHandler handler) where T : View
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
                LogError($"SafeUnsubscribeClick<{typeof(T).Name}>", ex);
            }
        }

        private void SafeUnsubscribeRefresh(int resourceId, EventHandler handler)
        {
            try
            {
                var view = _view?.FindViewById<SwipeRefreshLayout>(resourceId);
                if (view is not null)
                {
                    view.Refresh -= handler;
                }
            }
            catch (Exception ex)
            {
                LogError("SafeUnsubscribeRefresh", ex);
            }
        }

        private void SafeUnsubscribeTouch(int resourceId, EventHandler<TouchImageView.TouchEventArgs> handler)
        {
            try
            {
                var view = _view?.FindViewById<TouchImageView>(resourceId);
                if (view is not null)
                {
                    view.Touch -= handler;
                }
            }
            catch (Exception ex)
            {
                LogError("SafeUnsubscribeTouch", ex);
            }
        }

        private void SafeUnsubscribeLongClick(int resourceId, EventHandler<TouchImageView.LongClickEventArgs> handler)
        {
            try
            {
                var view = _view?.FindViewById<TouchImageView>(resourceId);
                if (view is not null)
                {
                    view.LongClick -= handler;
                }
            }
            catch (Exception ex)
            {
                LogError("SafeUnsubscribeLongClick", ex);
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
                    // ? FIX: InitData aufrufen, damit LoadingView ausgeblendet wird
                    InitData();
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

        public void Init()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                MySettings ??= new SimpleStorage($"SettingsMedia{_parentPage.ModuleID}");
                _singlePhotoMode = GetSinglePhotoMode();
                _singleMenuOpen = _singlePhotoMode;

                ShowEditMenu(false);
                SubscribeToEvents();
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
            }
        }

        private void SubscribeToEvents()
        {
            if (_view is null) return;

            SafeSubscribe<FloatingActionButton>(Resource.Id.fabActionPhotosFavorites, SwitchFavorites);
            SafeSubscribe<FloatingActionButton>(Resource.Id.fabActionPhotosMenu, FABMenuClick);
            SafeSubscribe<FloatingActionButton>(Resource.Id.fabActionPhotosWallpaper, SetPhotoAsBackground);
            SafeSubscribe<FloatingActionButton>(Resource.Id.fabActionPhotosShare, SharePhotos);
            SafeSubscribe<FloatingActionButton>(Resource.Id.fabActionPhotosDelete, DeletePhotos);
            SafeSubscribe<FloatingActionButton>(Resource.Id.fabActionPhotosInfo, InfoPhoto);
            SafeSubscribeRefresh(Resource.Id.swipeContainerPhotos, RefreshSwipeEvent);

            var recyclerView = _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
            if (recyclerView is not null)
            {
                if (_scrollStateListener is not null)
                {
                    recyclerView.RemoveOnScrollListener(_scrollStateListener);
                }
                _scrollStateListener = new PhotosScrollListener(this);
                recyclerView.AddOnScrollListener(_scrollStateListener);

                if (_pinchListener is not null)
                {
                    recyclerView.RemoveOnItemTouchListener(_pinchListener);
                }
                _pinchListener = new PinchToZoomListener(this, recyclerView.Context!);
                recyclerView.AddOnItemTouchListener(_pinchListener);
            }

            var topButton = _view?.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosTop);
            if (topButton is not null)
            {
                topButton.Click -= ButtonJumpTop;
                topButton.Click += ButtonJumpTop;
            }
            SafeSubscribeTouch(Resource.Id.touchImageViewMediaPhotoZoom, TouchImageViewTouchEvent);
            SafeSubscribeLongClick(Resource.Id.touchImageViewMediaPhotoZoom, TouchImageViewLongTouchEvent);
            SafeSubscribe<TouchImageView>(Resource.Id.touchImageViewMediaPhotoZoom, TouchImageViewTapEvent);

            DataPoolPhoto.InitFinished -= DataPoolUpdated;
            DataPoolPhoto.InitFinished += DataPoolUpdated;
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

        private void SafeSubscribeRefresh(int resourceId, EventHandler handler)
        {
            try
            {
                var view = _view?.FindViewById<SwipeRefreshLayout>(resourceId);
                if (view is not null)
                {
                    view.Refresh -= handler;
                    view.Refresh += handler;
                }
            }
            catch (Exception ex)
            {
                LogError("SafeSubscribeRefresh", ex);
            }
        }

        private void SafeSubscribeTouch(int resourceId, EventHandler<TouchImageView.TouchEventArgs> handler)
        {
            try
            {
                var view = _view?.FindViewById<TouchImageView>(resourceId);
                if (view is not null)
                {
                    view.Touch -= handler;
                    view.Touch += handler;
                }
            }
            catch (Exception ex)
            {
                LogError("SafeSubscribeTouch", ex);
            }
        }

        private void SafeSubscribeLongClick(int resourceId, EventHandler<TouchImageView.LongClickEventArgs> handler)
        {
            try
            {
                var view = _view?.FindViewById<TouchImageView>(resourceId);
                if (view is not null)
                {
                    view.LongClick -= handler;
                    view.LongClick += handler;
                }
            }
            catch (Exception ex)
            {
                LogError("SafeSubscribeLongClick", ex);
            }
        }
        private void DataPoolUpdated(object? sender, DataPoolInitEventArgs args)
        {
            try
            {
                if (!args.Success || !args.DataChanged) return;

                if (_isInitializing)
                {
                    // Update arrived during active initialization - mark stale so
                    // SetVisibleToUser or the next DataPoolUpdated will trigger a reload.
                    _isInitialized = false;
                    return;
                }

                if (_isInitialized)
                {
                    _isInitialized = false;
                    if (_visibleToUser) { InitDataCrossfade(); }
                    else if (_viewIsDrawn) { _silentLoad = true; InitData(); }
                }
            }
            catch (Exception ex) { LogError("DataPoolUpdated", ex); }
        }

        private void InitDataCrossfade()
        {
            if (Activity is null || _view is null || _isDisposed) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                if (recyclerView is null)
                {
                    InitData();
                    return;
                }

                _crossfadeLoad = true;
                _silentLoad = true;
                recyclerView.Animate()?.Cancel();
                recyclerView.Animate()?.Alpha(CrossfadeMinAlpha).SetDuration(CrossfadeDurationMs)
                    .WithEndAction(new Java.Lang.Runnable(() => InitData()))?.Start();
            });
        }
        private void RefreshSwipeEvent(object? sender, EventArgs args)
        {
            if (_isDisposed || _view is null) return;

            try
            {
                // Debouncing-Check für SwipeRefresh
                var timeSinceLastRefresh = DateTime.Now - _lastSwipeRefreshTime;
                if (_isSwipeRefreshing || timeSinceLastRefresh.TotalMilliseconds < SwipeRefreshDebounceMilliseconds)
                {
                    Activity?.RunOnUiThread(() =>
                    {
                        if (_isDisposed || _view is null) return;
                        var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingPhotos);
                        if (loadingView is not null) loadingView.Visibility = ViewStates.Gone;
                        var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerPhotos);
                        if (swipeContainer is not null) swipeContainer.Refreshing = false;
                    });
                    return;
                }

                if (_isInitializing)
                {
                    Activity?.RunOnUiThread(() =>
                    {
                        if (_isDisposed || _view is null) return;
                        var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingPhotos);
                        if (loadingView is not null) loadingView.Visibility = ViewStates.Gone;
                        var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerPhotos);
                        if (swipeContainer is not null) swipeContainer.Refreshing = false;
                    });
                    return;
                }

                _lastSwipeRefreshTime = DateTime.Now;
                _isSwipeRefreshing = true;

                _isInitialized = false;
                InitData(forceReload: true, userInteraction: true);
            }
            catch (Exception ex)
            {
                LogError("RefreshSwipeEvent", ex);
                Activity?.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;
                    var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerPhotos);
                    if (swipeContainer is not null) swipeContainer.Refreshing = false;
                    var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingPhotos);
                    if (loadingView is not null) loadingView.Visibility = ViewStates.Gone;
                    _isSwipeRefreshing = false;
                });
            }
        }

        private void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                // Configure favorites button visibility
                var fabFavorites = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosFavorites);
                if (fabFavorites is not null)
                {
                    fabFavorites.Visibility = (_fullScreenMode || !FavoriteButtonVisible) 
                        ? ViewStates.Gone 
                        : (SinglePermanentMenu && !_singleMenuOpen ? ViewStates.Invisible : ViewStates.Visible);
                }

                if (SinglePermanentMenu) ApplySingleMenu();

                // Apply module layout
                ModuleLayout moduleLayout = new();
                ModuleMargin viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);
                
                var mainContent = _view.FindViewById<LinearLayout>(Resource.Id.linearLayoutPhotosMainContent);
                if (mainContent is not null)
                {
                    moduleLayout.SetModuleLayout(mainContent, _viewFrameStyle, viewInnerMargin);
                }

                var frameLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMediaPhotos);
                if (frameLayout is not null)
                {
                    AppLayout.AppLayoutApply(frameLayout);
                }

                // Configure touch image view
                var touchImageView = _view.FindViewById<TouchImageView>(Resource.Id.touchImageViewMediaPhotoZoom);
                if (touchImageView is not null)
                {
                    LinearLayout.LayoutParams imageLayoutParameter = new(
                        LinearLayout.LayoutParams.MatchParent, 
                        LinearLayout.LayoutParams.MatchParent);

                    if (_viewFrameStyle == AppLayout.AppModuleFrameStyle.none)
                    {
                        imageLayoutParameter.TopMargin = AppLayout.AppStyle!.CardMargin;
                        imageLayoutParameter.BottomMargin = AppLayout.AppStyle.CardMargin;
                        // FIX: Changed from App.Style to AppStyle
                        imageLayoutParameter.LeftMargin = AppLayout.AppStyle.CardMargin;
                        imageLayoutParameter.RightMargin = AppLayout.AppStyle.CardMargin;
                    }
                    else
                    {
                        imageLayoutParameter.TopMargin = viewInnerMargin.Top + AppLayout.AppStyle!.CardMargin;
                        imageLayoutParameter.BottomMargin = viewInnerMargin.Bottom + AppLayout.AppStyle.CardMargin;
                        imageLayoutParameter.LeftMargin = viewInnerMargin.Left + AppLayout.AppStyle.CardMargin;
                        imageLayoutParameter.RightMargin = viewInnerMargin.Right + AppLayout.AppStyle.CardMargin;
                    }

                    touchImageView.LayoutParameters = imageLayoutParameter;
                    touchImageView.SetScaleType(TouchImageView.ScaleType.FitCenter);
                }

                SetTouchImage(-1);
                TouchImageViewShowHide(false);
                ActionButtonJumpTopHide();
            }
            catch (Exception ex)
            {
                LogError("SetLayout", ex);
            }
        }

        private void ButtonJumpTop(object? sender, EventArgs e)
        {
            if (_isDisposed || _view is null) return;

            try
            {
                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                recyclerView?.ScrollToPosition(0);
            }
            catch (Exception ex)
            {
                LogError("ButtonJumpTop", ex);
            }
        }

        private void ShowActionButton()
        {
            if (_view is null || _isDisposed || Activity is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                _fabIsVisible = true;

                var actionButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosTop);
                if (actionButton is null) return;

                var fadeInAnimation = Android.Animation.ObjectAnimator.OfFloat(actionButton, "alpha", 1.0f);
                if (fadeInAnimation is not null)
                {
                    fadeInAnimation.SetDuration(500);
                    fadeInAnimation.AnimationEnd += (s, e) => fadeInAnimation.Dispose();
                    fadeInAnimation.Start();
                }
            });
        }

        private void ActionButtonJumpTopHide()
        {
            if (_view is null || _isDisposed || Activity is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                _fabIsVisible = false;

                var actionButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosTop);
                if (actionButton is null) return;

                var fadeOutAnimation = Android.Animation.ObjectAnimator.OfFloat(actionButton, "alpha", 0f);
                if (fadeOutAnimation is not null)
                {
                    fadeOutAnimation.SetDuration(500);
                    fadeOutAnimation.AnimationEnd += (s, e) => fadeOutAnimation.Dispose();
                    fadeOutAnimation.Start();
                }
            });
        }

        private void ScheduleFabHide()
        {
            CancelFabHide();
            _fabHideHandler ??= new Handler(Looper.MainLooper!);
            _fabHideRunnable = new Java.Lang.Runnable(() => ActionButtonJumpTopHide());
            _fabHideHandler.PostDelayed(_fabHideRunnable, ActionButtonFadeDelay);
        }

        private void CancelFabHide()
        {
            if (_fabHideHandler is not null && _fabHideRunnable is not null)
            {
                _fabHideHandler.RemoveCallbacks(_fabHideRunnable);
                _fabHideRunnable = null;
            }
        }

        private void InitData(bool forceReload = false, bool userInteraction = false)
        {
            if (Activity is null || _view is null || _isInitializing || _isDisposed) return;

            try
            {
                _isInitializing = true;
                _updateLastTry = DateTime.Now;
                // ? FIX: Do NOT set _updateLastTime here - wait for successful data load in DataSet

                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed) return;

                    try
                    {
                        DataBind(forceReload, userInteraction);
                    }
                    catch (Exception ex)
                    {
                        LogError("InitData UI", ex);
                        _isInitializing = false;
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("InitData", ex);
                _isInitializing = false;
            }
        }

        private void DataBind(bool forceReload = false, bool userInteraction = false)
        {
            if (Activity is null || _view is null || _isDisposed) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    try
                    {
                        var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerPhotos);
                        var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingPhotos);

                        if (swipeContainer is not null && !swipeContainer.Refreshing && loadingView is not null && !_silentLoad)
                        {
                            loadingView.Visibility = ViewStates.Visible;
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("DataBind loading visibility", ex);
                    }
                });

                // ? FIX: Use _view.FindViewById instead of Activity.FindViewById
                if (_dataAdapter is null && MySettings is not null)
                {
                    var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                    if (recyclerView is not null)
                    {
                        
                        _dataAdapter = new PhotoAlbumAdapter(
                            Activity, 
                            recyclerView, 
                            MySettings, 
                            !FavoriteButtonVisible && _favoritesPrefered, 
                            _internetImagesEnabledDefault,
                            FavoriteButtonVisible);

                        _dataAdapter.ItemClick -= PhotoOnItemClick;
                        _dataAdapter.ItemClick += PhotoOnItemClick;
                        _dataAdapter.ItemLongClick -= PhotoOnItemLongClick;
                        _dataAdapter.ItemLongClick += PhotoOnItemLongClick;
                        _dataAdapter.DataSet -= DataSet;
                        _dataAdapter.DataSet += DataSet;
                    }
                    else
                    {
                    }
                }

                if (_dataAdapter is not null)
                {
                    _dataAdapter.SinglePhoto = _singlePhotoMode;
                    _dataAdapter.FullScreen = _fullScreenMode;
                    _dataAdapter.FavoriteButtonAllowed = FavoriteButtonVisible;
                    _dataAdapter.DataLoad(forceReload, userInteraction);
                }
                else
                {
                }
            }
            catch (Exception ex)
            {
                LogError("DataBind", ex);
            }
        }

        private void DataSet(object? sender, bool success)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                _isInitializing = false;
                _isSwipeRefreshing = false;
                _isInitialized = success;

                // ? FIX: Set _updateLastTime ONLY after successful data load
                if (success)
                {
                    var dataPoolLastUpdate = DataPoolPhoto.UpdateLastTime;
                    var newUpdateTime = dataPoolLastUpdate != DateTime.MinValue ? dataPoolLastUpdate : DateTime.Now;
                    bool dataChanged = newUpdateTime != _updateLastTime;
                    _updateLastTime = newUpdateTime;

                    if (dataChanged)
                    {
                        _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos)?.ScrollToPosition(0);
                    }
                }
                else
                {
                    _updateLastTry = DateTime.MinValue;
                }

                var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingPhotos);
                if (loadingView is not null) loadingView.Visibility = ViewStates.Gone;

                var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerPhotos);
                if (swipeContainer is not null)
                {
                    swipeContainer.Refreshing = false;
                }

                // RecyclerView nach DataSet immer vollständig refreshen
                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                recyclerView?.RequestLayout();
                recyclerView?.Invalidate();

                _silentLoad = false;
                if (recyclerView is not null && (_crossfadeLoad || recyclerView.Alpha < 1f))
                {
                    recyclerView.Animate()?.Cancel();
                    recyclerView.Animate()?.Alpha(1f).SetDuration(CrossfadeInDurationMs)?.Start();
                }
                _crossfadeLoad = false;

                SetFavoritesButtonStyle(GetFavoritesMode());
            }
            catch (Exception ex)
            {
                LogError("DataSet", ex);
                
                // ? Fallback: Bei Fehler auch SwipeRefresh zurücksetzen
                try
                {
                    var swipeContainer = _view?.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerPhotos);
                    if (swipeContainer is not null) swipeContainer.Refreshing = false;
                    var loadingView = _view?.FindViewById<LinearLayout>(Resource.Id.viewLoadingPhotos);
                    if (loadingView is not null) loadingView.Visibility = ViewStates.Gone;
                    _isSwipeRefreshing = false;
                    _silentLoad = false;
                    _crossfadeLoad = false;
                    var rv = _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                    if (rv is not null) rv.Alpha = 1f;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private void ScrollToPosition(int position)
        {
            if (_view is null || position < 0) return;

            try
            {
                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                recyclerView?.ScrollToPosition(position);
            }
            catch (Exception ex)
            {
                LogError("ScrollToPosition", ex);
            }
        }

        private void PhotoOnItemClick(object? sender, int position)
        {
            try
            {
                SwitchSinglePhoto(position);
                ShowTouchImageView(false);
            }
            catch (Exception ex)
            {
                LogError("PhotoOnItemClick", ex);
            }
        }

        private void SwitchSinglePhoto(int forPosition, bool singlePhotoAnyway = false)
        {
            if (_dataAdapter is null) return;

            try
            {
                _singlePhotoMode = singlePhotoAnyway || !_singlePhotoMode;
                SetSinglePhotoMode(_singlePhotoMode);
                _dataAdapter.SinglePhoto = _singlePhotoMode;
                _dataAdapter.RecyclerViewReload(true, forPosition);
                _singleMenuOpen = false;
                ShowEditMenu(SinglePermanentMenu);
            }
            catch (Exception ex)
            {
                LogError("SwitchSinglePhoto", ex);
            }
        }

        private bool SwitchToNext()
        {
            if (Activity is null || _view is null || _dataAdapter is null) return false;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    try
                    {
                        int currentFirst = 0;
                        int currentLast = 0;
                        bool doScroll = false;
                        var recycler = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                        if (recycler?.GetLayoutManager() is GridLayoutManager myGridManager)
                        {
                            currentFirst = myGridManager.FindFirstVisibleItemPosition();
                            currentLast = myGridManager.FindLastVisibleItemPosition();
                            doScroll = true;
                        }
                        else if (recycler?.GetLayoutManager() is LinearLayoutManager myLinearManager)
                        {
                            currentFirst = myLinearManager.FindFirstVisibleItemPosition();
                            currentLast = myLinearManager.FindLastVisibleItemPosition();
                            doScroll = true;
                        }
                        if (doScroll)
                        {
                            if (currentLast >= _dataAdapter.ItemCount - 1)
                            {
                                recycler?.ScrollToPosition(0);
                            }
                            else
                            {
                                int newPos = currentLast + (currentLast - currentFirst) + 1;
                                if (newPos > _dataAdapter.ItemCount - 1)
                                {
                                    newPos = _dataAdapter.ItemCount - 1;
                                }
                                recycler?.SmoothScrollToPosition(newPos);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("SwitchToNext UI", ex);
                    }
                });
                
                return true;
            }
            catch (Exception ex)
            {
                LogError("SwitchToNext", ex);
                return false;
            }
        }

        private bool SwitchToPrevious()
        {
            if (Activity is null || _view is null || _dataAdapter is null) return false;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    try
                    {
                        int currentFirst = 0;
                        int currentLast = 0;
                        bool doScroll = false;
                        var recycler = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                        if (recycler?.GetLayoutManager() is GridLayoutManager myGridManager)
                        {
                            currentFirst = myGridManager.FindFirstVisibleItemPosition();
                            currentLast = myGridManager.FindLastVisibleItemPosition();
                            doScroll = true;
                        }
                        else if (recycler?.GetLayoutManager() is LinearLayoutManager myLinearManager)
                        {
                            currentFirst = myLinearManager.FindFirstVisibleItemPosition();
                            currentLast = myLinearManager.FindLastVisibleItemPosition();
                            doScroll = true;
                        }
                        if (doScroll)
                        {
                            if (currentFirst <= 0)
                            {
                                recycler?.ScrollToPosition(_dataAdapter.ItemCount - 1);
                            }
                            else
                            {
                                int newPos = currentFirst - (currentLast - currentFirst) - 1;
                                if (newPos < 0)
                                {
                                    newPos = 0;
                                }
                                recycler?.SmoothScrollToPosition(newPos);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("SwitchToPrevious UI", ex);
                    }
                });

                return true;
            }
            catch (Exception ex)
            {
                LogError("SwitchToPrevious", ex);
                return false;
            }
        }
        public void Reload()
        {
            if (_view is null || _isDisposed || !_visibleToUser) return;

            try
            {
                _isInitialized = false;
                ShowTouchImageView(false);
                InitData(true);
            }
            catch (Exception ex)
            {
                LogError("Reload", ex);
            }
        }
        public void Redraw(bool SettingsChange = false)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                ShowTouchImageView(false);
                
                if (SettingsChange)
                {
                    _isInitialized = false;
                    _dataAdapter?.DataLoad();
                }
                
                SetLayout();
                
                // ? FIX: Force RecyclerView layout update after fullscreen toggle
                // Without this, images only appear after user scrolling
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        var recyclerView = _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                        if (recyclerView is not null)
                        {
                            // Request layout to force RecyclerView to recalculate item positions
                            recyclerView.RequestLayout();
                            
                            // Also notify adapter that layout changed
                            _dataAdapter?.NotifyItemRangeChanged(0, _dataAdapter.ItemCount);
                            
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("Redraw RecyclerView update", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("Redraw", ex);
            }
        }
        public void SetVisibleToUser(bool visible)
        {
            if (Activity is null || _view is null || _isDisposed) return;

            try
            {
                bool wasVisible = _visibleToUser;
                _visibleToUser = visible;

                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed) return;

                    try
                    {
                        //if (_visibleToUser){ SetLayout();}

                        if (_visibleToUser && _isInitializing && _silentLoad && !wasVisible)
                        {
                            // Hintergrund-Vorladen läuft noch: alten Inhalt abblenden
                            _crossfadeLoad = true;
                            _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos)?
                                .Animate()?.Alpha(CrossfadeMinAlpha).SetDuration(CrossfadeDurationMs)?.Start();
                        }

                        if (_visibleToUser && !_isInitializing)
                        {
                            bool dataPoolHasNewerData = DataPoolPhoto.UpdateLastTime > _updateLastTime;
                            bool refreshIntervalElapsed = _updateLastTry.AddSeconds(DataRefreshIntervalSeconds) < DateTime.Now;
                            bool needsInit = !_isInitialized || (refreshIntervalElapsed && dataPoolHasNewerData);

                            if (needsInit)
                            {
                                if (_dataAdapter is not null) InitDataCrossfade();
                                else InitData();
                            }
                            else if (!wasVisible && _isInitialized && _dataAdapter != null)
                            {
                                _dataAdapter.EnsureItemsVisible();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("SetVisibleToUser UI", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUser", ex);
            }
        }

        public void SetSorting(int sorting) // 0=date, 1=Random
        {
            if (MySettings is null) return;

            try
            {
                switch (sorting)
                {
                    case 0:
                        MySettings.Put("MediaPhotoOrderRandom", false);
                        Reload();
                        break;
                    case 1:
                        MySettings.Put("MediaPhotoOrderRandom", true);
                        Reload();
                        break;
                }
            }
            catch (Exception ex)
            {
                LogError("SetSorting", ex);
            }
        }

        public bool BackButtonHandle()
        {
            try
            {
                if (_singlePhotoMode)
                {
                    var recyclerView = _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                    if (recyclerView?.GetLayoutManager() is LinearLayoutManager layoutManager)
                    {
                        SwitchSinglePhoto(layoutManager.FindFirstVisibleItemPosition());
                        return true;
                    }
                }
                
                return false;
            }
            catch (Exception ex)
            {
                LogError("BackButtonHandle", ex);
                return false;
            }
        }

        public bool SwitchTick(bool reverse = false)
        {
            if (_view is null || _isDisposed) return false;

            try
            {
                ShowTouchImageView(false);

                if (_dataAdapter is not null)
                {
                    bool result = reverse ? SwitchToPrevious() : SwitchToNext();
                    
                    return result;
                }

                return false;
            }
            catch (Exception ex)
            {
                LogError("SwitchTick", ex);
                return false;
            }
        }

        public bool SkipNext()
        {
            try
            {
                return SwitchToNext();
            }
            catch (Exception ex)
            {
                LogError("SkipNext", ex);
                return false;
            }
        }

        public bool SkipPrevious()
        {
            try
            {
                return SwitchToPrevious();
            }
            catch (Exception ex)
            {
                LogError("SkipPrevious", ex);
                return false;
            }
        }

        private void SwitchFavorites(object? sender, EventArgs eventArgs)
        {
            try
            {
                if (_menuIsVisible && _dataAdapter is not null)
                {
                    _dataAdapter.ToggleFavorites(SelectedPhotos());
                    GetFavoritesMode();
                    return;
                }

                SetFavoritesMode(!GetFavoritesMode());
                InitData(false, true);
            }
            catch (Exception ex)
            {
                LogError("SwitchFavorites", ex);
            }
        }

        private void SetFavoritesMode(bool mode)
        {
            try
            {
                MySettings?.Put("MediaPhotoFavoritesMode", mode);
                SetFavoritesButtonStyle(mode);
            }
            catch (Exception ex)
            {
                LogError("SetFavoritesMode", ex);
            }
        }

        private bool GetFavoritesMode()
        {
            try
            {
                bool retVal = MySettings?.Get("MediaPhotoFavoritesMode", false) ?? false;
                SetFavoritesButtonStyle(retVal);
                return retVal;
            }
            catch (Exception ex)
            {
                LogError("GetFavoritesMode", ex);
                return false;
            }
        }

        private void SetFavoritesButtonStyle(bool favoritesMode)
        {
            if (Activity is null || _view is null || _isDisposed) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    try
                    {
                        var favoritesButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosFavorites);
                        if (favoritesButton is null) return;

                        bool menuMode = _menuIsVisible && (!SinglePermanentMenu || _singleMenuOpen);
                        if (menuMode)
                        {
                            var selected = SelectedPhotos();
                            bool allFavorite = selected.Count > 0 && selected.All(p => p.Favorite);
                            favoritesButton.SetImageResource(allFavorite ? Resource.Drawable.FavoriteRemove : Resource.Drawable.FavoriteAdd);
                            favoritesButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorText);
                            return;
                        }

                        if (favoritesMode)
                        {
                            favoritesButton.SetImageResource(Resource.Drawable.FavoriteOn);
                            favoritesButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorAccent);
                        }
                        else
                        {
                            favoritesButton.SetImageResource(Resource.Drawable.FavoriteOff);
                            favoritesButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorText);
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

        private void SetSinglePhotoMode(bool mode)
        {
            try
            {
                MySettings?.Put("MediaPhotoSinglePhotoMode", mode);
            }
            catch (Exception ex)
            {
                LogError("SetSinglePhotoMode", ex);
            }
        }

        private bool GetSinglePhotoMode()
        {
            try
            {
                return MySettings?.Get("MediaPhotoSinglePhotoMode", _singlePhotoPrefered) ?? false;
            }
            catch (Exception ex)
            {
                LogError("GetSinglePhotoMode", ex);
                return false;
            }
        }

        private void PhotoOnItemLongClick(object? sender, int curItem)
        {
            if (Activity is null || _dataAdapter is null) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed) return;

                    try
                    {
                        if (_singlePhotoMode)
                        {
                            ShowTouchImageView(true, curItem);
                        }
                        else
                        {
                            ShowTouchImageView(false, -1, false);
                            bool hasSelection = _dataAdapter.ItemCountSelected() > 0;
                            ShowEditMenu(hasSelection);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("PhotoOnItemLongClick UI", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("PhotoOnItemLongClick", ex);
            }
        }

        private void TouchImageViewShowHide(bool show)
        {
            if (Activity is null || _view is null || _isDisposed) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    try
                    {
                        var mainLayout = _view.FindViewById<LinearLayout>(Resource.Id.linearLayoutPhotosMainContent);
                        var zoomLayout = _view.FindViewById<LinearLayout>(Resource.Id.viewImageViewZoom);
                        var imageView = _view.FindViewById<TouchImageView>(Resource.Id.touchImageViewMediaPhotoZoom);
                        var buttonsFrame = _view.FindViewById<FrameLayout>(Resource.Id.frameLayoutPhotoViewButtons);

                        if (mainLayout is null || zoomLayout is null || imageView is null) return;

                        if (!show)
                        {
                            ReleaseTouchImage(imageView, Resource.Drawable.ic_clear_black_24);
                            zoomLayout.Visibility = ViewStates.Invisible;
                            mainLayout.Visibility = ViewStates.Visible;
                            mainLayout.BringToFront();
                        }
                        else
                        {
                            mainLayout.Visibility = ViewStates.Invisible;
                            zoomLayout.Visibility = ViewStates.Visible;
                            zoomLayout.BringToFront();
                        }

                        buttonsFrame?.BringToFront();
                    }
                    catch (Exception ex)
                    {
                        LogError("TouchImageViewShowHide UI", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("TouchImageViewShowHide", ex);
            }
        }

        private void ShowTouchImageView(bool show, int photoNum = -1, bool includeMenu = true)
        {
            if (Activity is null || _view is null || _isDisposed) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    try
                    {
                        var mainLayout = _view.FindViewById<LinearLayout>(Resource.Id.linearLayoutPhotosMainContent);
                        var zoomLayout = _view.FindViewById<LinearLayout>(Resource.Id.viewImageViewZoom);
                        var imageView = _view.FindViewById<TouchImageView>(Resource.Id.touchImageViewMediaPhotoZoom);
                        var buttonsFrame = _view.FindViewById<FrameLayout>(Resource.Id.frameLayoutPhotoViewButtons);

                        if (mainLayout is null || zoomLayout is null || imageView is null) return;

                        if (!show || photoNum < 0)
                        {
                            bool wasZoomed = _zoomPhotoPosition >= 0;
                            _zoomPhotoPosition = -1;
                            ReleaseTouchImage(imageView, Resource.Drawable.ic_clear_black_24);
                            zoomLayout.Visibility = ViewStates.Invisible;
                            mainLayout.Visibility = ViewStates.Visible;
                            mainLayout.BringToFront();
                            if (wasZoomed)
                                GC.Collect(1, GCCollectionMode.Optimized, false);
                        }
                        else
                        {
                            _zoomPhotoPosition = photoNum;
                            // Invisible instead of Gone: avoids a full relayout/rebind of the photo grid on return
                            mainLayout.Visibility = ViewStates.Invisible;
                            zoomLayout.Visibility = ViewStates.Visible;
                            zoomLayout.BringToFront();
                            SetTouchImage(photoNum);
                        }

                        buttonsFrame?.BringToFront();

                        if (includeMenu)
                        {
                            ShowEditMenu(show);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("ShowTouchImageView UI", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("ShowTouchImageView", ex);
            }
        }

        /// <summary>
        /// Replaces the zoom image and immediately frees the previously shown, self-decoded bitmap.
        /// </summary>
        private Bitmap? _touchBitmap;

        private void ReleaseTouchImage(ImageView imageView, int? placeholderRes = null, Bitmap? replacement = null)
        {
            // Only bitmaps decoded by SetTouchImage are recycled, never shared resource drawables
            Bitmap? old = _touchBitmap;
            _touchBitmap = replacement;

            if (replacement is not null)
                imageView.SetImageBitmap(replacement);
            else if (placeholderRes is not null)
                imageView.SetImageResource(placeholderRes.Value);
            else
                imageView.SetImageDrawable(null);

            if (old is not null && !old.IsRecycled && (replacement is null || old.Handle != replacement.Handle))
            {
                try
                {
                    old.Recycle();
                    old.Dispose();
                }
                catch { /* best effort */ }
            }
        }

        private void SetTouchImage(int imageNum)
        {
            if (Activity is null || _view is null || _isDisposed) return;

            int requestId = ++_touchImageRequestId;

            try
            {
                Activity.RunOnUiThread(async () =>
                {
                    if (_isDisposed || _view is null || _dataAdapter is null) return;

                    try
                    {
                        var imageView = _view.FindViewById<TouchImageView>(Resource.Id.touchImageViewMediaPhotoZoom);
                        if (imageView is null) return;

                        imageView.ViewOrgWidth = Math.Max(_viewSize.Width, 250);
                        imageView.ViewOrgHeight = Math.Max(_viewSize.Height, 250);
                        imageView.ResetZoom();

                        if (imageNum < 0)
                        {
                            ReleaseTouchImage(imageView, Resource.Drawable.ic_clear_black_24);
                            return;
                        }

                        Photo? photo = _dataAdapter.GetPhoto(imageNum);
                        if (photo is null) return;

                        if (!photo.SourceInternet)
                        {
                            ReleaseTouchImage(imageView);
                            var resolver = Context?.ContentResolver;
                            var fileUri = photo.FileUri;
                            int maxDimLocal = Math.Max(_viewSize.Width, _viewSize.Height);
                            if (maxDimLocal <= 0) maxDimLocal = 2048;

                            Bitmap? localBitmap = resolver is null ? null : await Task.Run(() =>
                            {
                                try
                                {
                                    var o = new BitmapFactory.Options { InJustDecodeBounds = true };
                                    using (var s = resolver.OpenInputStream(fileUri))
                                        BitmapFactory.DecodeStream(s, null, o);
                                    o.InJustDecodeBounds = false;
                                    o.InSampleSize = CalculateInSampleSize(o.OutWidth, o.OutHeight, maxDimLocal, maxDimLocal);
                                    Bitmap? decoded;
                                    using (var s2 = resolver.OpenInputStream(fileUri))
                                        decoded = BitmapFactory.DecodeStream(s2, null, o);
                                    return GraphicFunctions.ApplyExifOrientation(decoded, fileUri);
                                }
                                catch (Exception ex) { LogError("SetTouchImage decode", ex); return null; }
                            });

                            if (requestId != _touchImageRequestId || _isDisposed)
                            {
                                localBitmap?.Recycle();
                                return;
                            }

                            if (localBitmap is not null)
                                ReleaseTouchImage(imageView, replacement: localBitmap);
                            else
                                imageView.SetImageURI(fileUri);
                        }
                        else
                        {
                            ReleaseTouchImage(imageView);

                            string uri = photo.FileUri.ToString()!;
                            byte[] data = await _sharedHttpClient.GetByteArrayAsync(uri);

                            if (requestId != _touchImageRequestId || _isDisposed) return;

                            var opts = new BitmapFactory.Options { InJustDecodeBounds = true };
                            BitmapFactory.DecodeByteArray(data, 0, data.Length, opts);

                            int maxDim = Math.Max(_viewSize.Width, _viewSize.Height);
                            if (maxDim <= 0) maxDim = 2048;

                            opts.InJustDecodeBounds = false;
                            opts.InSampleSize = CalculateInSampleSize(opts.OutWidth, opts.OutHeight, maxDim, maxDim);

                            Bitmap? bitmap = BitmapFactory.DecodeByteArray(data, 0, data.Length, opts);

                            if (requestId != _touchImageRequestId || _isDisposed)
                            {
                                bitmap?.Recycle();
                                return;
                            }

                            if (bitmap is not null)
                            {
                                ReleaseTouchImage(imageView, replacement: bitmap);
                            }
                            else
                            {
                                ReleaseTouchImage(imageView, Resource.Drawable.ic_clear_black_24);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("SetTouchImage UI", ex);
                        try
                        {
                            if (!_isDisposed && _view is not null)
                            {
                                var iv = _view.FindViewById<TouchImageView>(Resource.Id.touchImageViewMediaPhotoZoom);
                                iv?.SetImageDrawable(Context?.GetDrawable(Resource.Drawable.ic_clear_black_24));
                            }
                        }
                        catch { /* best effort */ }
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("SetTouchImage", ex);
            }
        }

        private static int CalculateInSampleSize(int rawWidth, int rawHeight, int reqWidth, int reqHeight)
        {
            int inSampleSize = 1;
            if (rawHeight > reqHeight || rawWidth > reqWidth)
            {
                int halfHeight = rawHeight / 2;
                int halfWidth = rawWidth / 2;
                while (halfHeight / inSampleSize >= reqHeight && halfWidth / inSampleSize >= reqWidth)
                {
                    inSampleSize *= 2;
                }
            }
            return inSampleSize;
        }

        private void TouchImageViewTouchEvent(object? sender, TouchImageView.TouchEventArgs args)
        {
            try
            {
                if (sender is not TouchImageView image) return;

                bool isZoomedOrMultiTouch = image.IsZoomed() && 
                    (args.Event?.PointerCount >= 2 || 
                     image.CanScrollHorizontally(1) || 
                     image.CanScrollHorizontally(-1) || 
                     image.CanScrollVertically(1) || 
                     image.CanScrollVertically(-1));

                bool inZoomMode = _zoomPhotoPosition >= 0;

                if (inZoomMode || isZoomedOrMultiTouch)
                {
                    if (args.Event?.Action is MotionEventActions.Down or MotionEventActions.Move)
                    {
                        image.Parent?.RequestDisallowInterceptTouchEvent(true);
                    }
                    else if (args.Event?.Action == MotionEventActions.Up)
                    {
                        image.Parent?.RequestDisallowInterceptTouchEvent(false);
                    }
                }
                else
                {
                    image.Parent?.RequestDisallowInterceptTouchEvent(false);
                }
            }
            catch (Exception ex)
            {
                LogError("TouchImageViewTouchEvent", ex);
            }
        }

        private void TouchImageViewLongTouchEvent(object? sender, TouchImageView.LongClickEventArgs e)
        {
            try
            {
                ShowTouchImageView(false);
            }
            catch (Exception ex)
            {
                LogError("TouchImageViewLongTouchEvent", ex);
            }
        }

        /// <summary>
        /// Single tap on the zoomed photo closes zoom mode. TouchImageView only raises Click for a confirmed
        /// single tap (after the double-tap timeout), so double-tap zoom and pinch are not affected.
        /// </summary>
        private void TouchImageViewTapEvent(object? sender, EventArgs e)
        {
            try
            {
                if (_zoomPhotoPosition < 0) return;
                ShowTouchImageView(false);
            }
            catch (Exception ex)
            {
                LogError("TouchImageViewTapEvent", ex);
            }
        }

        private void FABMenuClick(object? sender, EventArgs args)
        {
            try
            {
                if (SinglePermanentMenu)
                {
                    _singleMenuOpen = !_singleMenuOpen;
                    ShowEditMenu(true);
                    return;
                }

                _dataAdapter?.DeselectAllItems();
                ShowEditMenu(false);
                _dataAdapter?.EnsureItemsVisible();
            }
            catch (Exception ex)
            {
                LogError("FABMenuClick", ex);
            }
        }

        private bool SinglePermanentMenu => _singlePhotoMode && FavoriteButtonVisible;

        private void ApplySingleMenu()
        {
            if (Activity is null || _view is null || _isDisposed) return;

            _menuIsVisible = true;
            bool open = _singleMenuOpen;
            GetFavoritesMode();

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var fabFavorites = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosFavorites);
                    var fabMenu = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosMenu);
                    var fabShare = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosShare);
                    var fabDelete = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosDelete);
                    var fabInfo = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosInfo);
                    var fabWallpaper = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosWallpaper);

                    fabMenu?.SetVisibility(ViewStates.Visible);
                    fabMenu?.BringToFront();

                    if (open)
                    {
                        bool hideDelete = SelectedPhotos().Any(p => p.SourceInternet);
                        fabFavorites?.SetVisibility(hideDelete ? ViewStates.Gone : ViewStates.Visible);
                        fabShare?.SetVisibility(ViewStates.Visible);
                        fabDelete?.SetVisibility(hideDelete ? ViewStates.Gone : ViewStates.Visible);
                        fabInfo?.SetVisibility(ViewStates.Visible);
                        fabWallpaper?.SetVisibility(ViewStates.Visible);

                        if (AppLayout.AppStyle is not null)
                        {
                            float moveDistance = AppLayout.AppStyle.FAButtonSize * 1.15f;
                            int level = 1;
                            if (!hideDelete)
                                fabFavorites?.Animate()?.TranslationY(moveDistance * -level++);
                            if (!hideDelete)
                                fabDelete?.Animate()?.TranslationY(moveDistance * -level++);
                            fabWallpaper?.Animate()?.TranslationY(moveDistance * -level++);
                            fabShare?.Animate()?.TranslationY(moveDistance * -level++);
                            fabInfo?.Animate()?.TranslationY(moveDistance * -level);
                            ShowPhotoFabLabels(hideDelete, moveDistance, fabFavorites, fabDelete, fabWallpaper, fabShare, fabInfo);
                        }
                    }
                    else
                    {
                        fabFavorites?.Animate()?.TranslationY(0);
                        HidePhotoFabLabels(fabFavorites, fabDelete, fabWallpaper, fabShare, fabInfo);
                        fabShare?.Animate()?.TranslationY(0);
                        fabDelete?.Animate()?.TranslationY(0);
                        fabInfo?.Animate()?.TranslationY(0);
                        fabWallpaper?.Animate()?.TranslationY(0);

                        if (Looper.MainLooper is not null)
                        {
                            new Handler(Looper.MainLooper).PostDelayed(() =>
                            {
                                try
                                {
                                    if (_singleMenuOpen) return;
                                    fabFavorites?.SetVisibility(ViewStates.Invisible);
                                    fabShare?.SetVisibility(ViewStates.Invisible);
                                    fabDelete?.SetVisibility(ViewStates.Invisible);
                                    fabInfo?.SetVisibility(ViewStates.Invisible);
                                    fabWallpaper?.SetVisibility(ViewStates.Invisible);
                                }
                                catch (Exception ex)
                                {
                                    LogError("ApplySingleMenu delayed", ex);
                                }
                            }, MenuAnimationDelayMs);
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogError("ApplySingleMenu UI", ex);
                }
            });
        }

        private void ShowPhotoFabLabels(bool hideDelete, float moveDistance, params View?[] fabs)
        {
            var ctx = Context;
            int[] texts = [Resource.String.FabLabelFavorite, Resource.String.Delete, Resource.String.FabLabelWallpaper, Resource.String.FabLabelShare, Resource.String.InfoTitle];
            int level = 1;
            for (int i = 0; i < fabs.Length; i++)
            {
                if (hideDelete && i < 2) { Launcher21.Controls.FabMenuLabels.Hide(fabs[i], false); continue; }
                Launcher21.Controls.FabMenuLabels.Show(fabs[i], ctx?.GetString(texts[i]), moveDistance * -level++);
            }
        }

        private static void HidePhotoFabLabels(params View?[] fabs)
        {
            foreach (var fab in fabs) Launcher21.Controls.FabMenuLabels.Hide(fab);
        }

        private void ShowEditMenu(bool show)
        {
            if (SinglePermanentMenu)
            {
                ApplySingleMenu();
                return;
            }

            if ((!show && !_menuIsVisible) || Activity is null || _view is null || _isDisposed) return;

            try
            {
                _menuIsVisible = show;
                GetFavoritesMode();

                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    try
                    {
                        var fabFavorites = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosFavorites);
                        var fabMenu = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosMenu);
                        var fabShare = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosShare);
                        var fabDelete = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosDelete);
                        var fabInfo = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosInfo);
                        var fabWallpaper = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionPhotosWallpaper);

                        if (show)
                        {
                            fabFavorites?.SetVisibility(ViewStates.Visible);
                            fabMenu?.SetVisibility(ViewStates.Visible);
                            fabShare?.SetVisibility(ViewStates.Visible);
                            bool hideDelete = SelectedPhotos().Any(p => p.SourceInternet);
                            if (hideDelete) fabFavorites?.SetVisibility(ViewStates.Gone);
                            fabDelete?.SetVisibility(hideDelete ? ViewStates.Gone : ViewStates.Visible);
                                fabInfo?.SetVisibility(ViewStates.Visible);
                                fabWallpaper?.SetVisibility(ViewStates.Visible);

                                if (AppLayout.AppStyle is not null)
                                {
                                    float moveDistance = AppLayout.AppStyle.FAButtonSize * 1.15f;
                                    int level = 1;
                                    if (!hideDelete)
                                        fabFavorites?.Animate()?.TranslationY(moveDistance * -level++);
                                    if (!hideDelete)
                                        fabDelete?.Animate()?.TranslationY(moveDistance * -level++);
                                    fabWallpaper?.Animate()?.TranslationY(moveDistance * -level++);
                                    fabShare?.Animate()?.TranslationY(moveDistance * -level++);
                                    fabInfo?.Animate()?.TranslationY(moveDistance * -level);
                                    ShowPhotoFabLabels(hideDelete, moveDistance, fabFavorites, fabDelete, fabWallpaper, fabShare, fabInfo);
                                }
                            }
                            else
                            {
                                fabShare?.Animate()?.TranslationY(0);
                                fabDelete?.Animate()?.TranslationY(0);
                                fabInfo?.Animate()?.TranslationY(0);
                                fabWallpaper?.Animate()?.TranslationY(0);
                                fabFavorites?.Animate()?.TranslationY(0);
                                HidePhotoFabLabels(fabFavorites, fabDelete, fabWallpaper, fabShare, fabInfo);

                            if (Looper.MainLooper is not null)
                            {
                                new Handler(Looper.MainLooper).PostDelayed(() =>
                                {
                                    try
                                    {
                                        fabFavorites?.SetVisibility(FavoriteButtonVisible ? ViewStates.Visible : ViewStates.Invisible);
                                        fabMenu?.SetVisibility(ViewStates.Invisible);
                                        fabShare?.SetVisibility(ViewStates.Invisible);
                                        fabDelete?.SetVisibility(ViewStates.Invisible);
                                        fabInfo?.SetVisibility(ViewStates.Invisible);
                                        fabWallpaper?.SetVisibility(ViewStates.Invisible);
                                    }
                                    catch (Exception ex)
                                    {
                                        LogError("ShowEditMenu delayed", ex);
                                    }
                                }, MenuAnimationDelayMs);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("ShowEditMenu UI", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("ShowEditMenu", ex);
            }
        }

        private void SharePhotos(object? sender, EventArgs args)
        {
            try
            {
                List<Photo> selectedList = SelectedPhotos();
                if (selectedList.Count == 0) return;

                if (selectedList.Count == 1)
                {
                    Intent intent = new(Intent.ActionSend);
                    Photo photo = selectedList[0];

                    if (photo.Source == "pexels")
                    {
                        intent.SetType("text/plain");
                        intent.PutExtra(Intent.ExtraText, photo.FileUri);
                    }
                    else
                    {
                        intent.SetType("image/*");
                        intent.PutExtra(Intent.ExtraStream, photo.FileUri);
                    }

                    var chooser = Intent.CreateChooser(intent, "Share Image");
                    if (chooser is not null)
                        StartActivity(chooser);
                }
                else
                {
                    bool pexelsWarningShown = false;
                    Intent intent = new(Intent.ActionSendMultiple);
                    intent.SetType("image/*");
                    List<Android.Net.Uri> attachments = [];

                    foreach (Photo photo in selectedList)
                    {
                        if (photo.Source == "pexels")
                        {
                            if (!pexelsWarningShown)
                            {
                                Toast.MakeText(Activity, Resources?.GetText(Resource.String.PexelsShareWarning), ToastLength.Short)?.Show();
                                pexelsWarningShown = true;
                            }
                        }
                        else
                        {
                            attachments.Add(photo.FileUri);
                        }
                    }

                    IntentExtensions.AddAttachments(intent, attachments);
                    var chooser = Intent.CreateChooser(intent, "Share Image");
                    if (chooser is not null)
                        StartActivity(chooser);
                }
            }
            catch (Exception ex)
            {
                LogError("SharePhotos", ex);
            }
        }

        private void SetPhotoAsBackground(object? sender, EventArgs args)
        {
            try
            {
                List<Photo> selected = SelectedPhotos();
                if (selected.Count != 1)
                {
                    Toast.MakeText(Activity, Resource.String.BackgroundPhotoSetSelectOne, ToastLength.Short)?.Show();
                    return;
                }

                var context = Activity;
                var uri = selected[0].FileUri;
                if (context is null) return;

                Task.Run(async () =>
                {
                    string? path = await BackgroundPhoto.CopyFromUriAsync(context, uri);
                    context.RunOnUiThread(() =>
                    {
                        var storage = AppLayout.storageUserSettings;
                        if (path is null || storage is null)
                        {
                            Toast.MakeText(context, Resource.String.BackgroundPhotoSetFailed, ToastLength.Short)?.Show();
                            return;
                        }
                        string suffix = AppLayout.AppModeCurrent == AppLayout.AppModeValue.light ? "Light" : "Dark";
                        storage.Put(BackgroundPhoto.KeyPath + suffix, path);
                        BackgroundPhoto.CleanupOrphans(context, storage);
                        (context as MainActivity)?.ApplyBackgroundPhoto();
                        Toast.MakeText(context, Resource.String.BackgroundPhotoSet, ToastLength.Short)?.Show();
                    });
                });
            }
            catch (Exception ex)
            {
                LogError("SetPhotoAsBackground", ex);
            }
        }

        private List<Photo> SelectedPhotos()
        {
            try
            {
                if (_view is null || _dataAdapter is null) return [];

                // Zoom mode: RecyclerView is hidden, use tracked position
                if (_zoomPhotoPosition >= 0)
                {
                    Photo? zoomPhoto = _dataAdapter.GetPhoto(_zoomPhotoPosition);
                    return zoomPhoto is not null ? [zoomPhoto] : [];
                }

                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewPhotos);
                if (recyclerView?.GetLayoutManager() is not LinearLayoutManager layoutManager) return [];

                int firstVisible = layoutManager.FindFirstVisibleItemPosition();
                int lastVisible = layoutManager.FindLastVisibleItemPosition();

                if (firstVisible == lastVisible)
                {
                    Photo? photo = _dataAdapter.GetPhoto(firstVisible);
                    return photo is not null ? [photo] : [];
                }

                return _dataAdapter.GetSelectedPhotos();
            }
            catch (Exception ex)
            {
                LogError("SelectedPhotos", ex);
                return [];
            }
        }

        private async void InfoPhoto(object? sender, EventArgs args)
        {
            try
            {
                List<Photo> selectedList = SelectedPhotos();
                if (selectedList.Count == 0) return;

                Photo photo = selectedList[0];

                if (photo.Source == "pexels")
                {
                    string info = photo.Caption;
                    if (_view is not null && !string.IsNullOrEmpty(info))
                    {
                        var snackbar = Google.Android.Material.Snackbar.Snackbar.Make(_view, info, 5000);
                        snackbar.SetAction("OK", _ => snackbar.Dismiss());
                        var textView = snackbar.View.FindViewById<Android.Widget.TextView>(Resource.Id.snackbar_text);
                        if (textView is not null) textView.SetMaxLines(5);
                        snackbar.Show();
                    }
                }
                else
                {
                    string info = photo.CreationDate != DateTime.MinValue
                        ? photo.CreationDate.ToLongDateString()
                        : photo.Caption;

                    if (photo.CreationDate != DateTime.MinValue && photo.DateIsEstimated)
                    {
                        info += $"\n{Context?.Resources?.GetString(Resource.String.PhotoDateEstimated) ?? "Aufnahmedatum unbekannt - nur Dateidatum"}";
                    }

                    string? location = await GetPhotoLocationAsync(photo);
                    if (!string.IsNullOrEmpty(location))
                    {
                        info += $"\n{location}";
                    }

                    if (_view is not null && !string.IsNullOrEmpty(info))
                    {
                        var snackbar = Google.Android.Material.Snackbar.Snackbar.Make(_view, info, 5000);
                        snackbar.SetAction("OK", _ => snackbar.Dismiss());
                        var textView = snackbar.View.FindViewById<Android.Widget.TextView>(Resource.Id.snackbar_text);
                        if (textView is not null) textView.SetMaxLines(5);
                        snackbar.Show();
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("InfoPhoto", ex);
            }
        }

        private static async Task<string?> GetPhotoLocationAsync(Photo photo)
        {
            try
            {
                if (photo.SourceInternet) return null;

                return await Task.Run(() =>
                {
                    try
                    {
                        var context = Android.App.Application.Context;
                        var contentResolver = context.ContentResolver;
                        if (contentResolver is null) return null;

                        var uri = photo.FileUri;
                        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                        {
                            try { uri = MediaStore.SetRequireOriginal(uri); }
                            catch { /* ACCESS_MEDIA_LOCATION not granted */ }
                        }

                        using var stream = contentResolver.OpenInputStream(uri);
                        if (stream is null) return null;

                        var exif = new Android.Media.ExifInterface(stream);
                        float[] latLong = new float[2];
                        if (!exif.GetLatLong(latLong)) return null;
                        if (latLong[0] == 0 && latLong[1] == 0) return null;

                        var geocoder = new Android.Locations.Geocoder(context);
                        var addresses = geocoder.GetFromLocation(latLong[0], latLong[1], 1);
                        if (addresses is null || addresses.Count == 0) return null;

                        var address = addresses[0];
                        var parts = new List<string>();
                        if (!string.IsNullOrEmpty(address.Locality))
                            parts.Add(address.Locality);
                        else if (!string.IsNullOrEmpty(address.SubAdminArea))
                            parts.Add(address.SubAdminArea);
                        if (!string.IsNullOrEmpty(address.CountryName))
                            parts.Add(address.CountryName);

                        return parts.Count > 0 ? string.Join(", ", parts) : null;
                    }
                    catch { return null; }
                });
            }
            catch { return null; }
        }

        private async void DeletePhotos(object? sender, EventArgs args)
        {
            try
            {
                bool pexelsWarningShown = false;
                _photosToDelete = SelectedPhotos();

                if (_photosToDelete.Count == 0) return;

                if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.R)
                {
                    List<Android.Net.Uri> uris = [];

                    foreach (Photo photo in _photosToDelete)
                    {
                        if (photo.Source == "pexels")
                        {
                            if (!pexelsWarningShown)
                            {
                                Toast.MakeText(Activity, Resources?.GetText(Resource.String.PexelsDeleteWarning), ToastLength.Short)?.Show();
                                pexelsWarningShown = true;
                            }
                        }
                        else
                        {
                            uris.Add(photo.FileUri);
                        }
                    }

                    if (uris.Count > 0)
                    {
                        ICollection<Android.Net.Uri> uriList = uris;
                        ContentResolver? contentResolver = Android.App.Application.Context.ContentResolver;
                        if (contentResolver is not null)
                        {
                            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                            {
                                // With all-files access Android deletes without its own confirmation
                                if (Android.OS.Environment.IsExternalStorageManager && Context is not null)
                                {
                                    string delete = Context.GetString(Resource.String.Delete);
                                    string question = uris.Count == 1
                                        ? Context.GetString(Resource.String.PhotoDeleteQuestionOne)
                                        : Context.GetString(Resource.String.PhotoDeleteQuestionMany).Replace("#1", uris.Count.ToString());
                                    string? answer = await new Dialogs(Context).QuestionBox(delete, question, delete, Context.GetString(Resource.String.Cancel));
                                    if (answer != delete) return;
                                }

                                Android.App.PendingIntent? pi = MediaStore.CreateDeleteRequest(contentResolver, uriList);
                                if (pi?.IntentSender is not null)
                                {
                                    try
                                    {
                                        var request = new AndroidX.Activity.Result.IntentSenderRequest.Builder(pi.IntentSender).Build();
                                        MainActivity.SuppressHomeToHomeOnce = true;
                                        _deletePhotosLauncher?.Launch(request);
                                    }
                                    catch (Exception ex)
                                    {
                                        LogError("DeletePhotos StartIntentSender", ex);
                                    }
                                }
                            }
                            else
                            {
                                // Android < 30: Direct deletion not supported via MediaStore API
                                Toast.MakeText(Context, 
                                    Context?.Resources?.GetString(Resource.String.PhotoDeleteRequiresAndroid11) ?? "Löschen erfordert Android 11+", 
                                    ToastLength.Short)?.Show();
                            }
                        }
                    }
                }
                else
                {
                    foreach (Photo photo in _photosToDelete)
                    {
                        if (photo.Source == "pexels")
                        {
                            if (!pexelsWarningShown)
                            {
                                Toast.MakeText(Activity, Resources?.GetText(Resource.String.PexelsDeleteWarning), ToastLength.Short)?.Show();
                                pexelsWarningShown = true;
                            }
                        }
                        else if (photo.FileUri.Path is not null && DeleteFile(photo.FileUri.Path))
                        {
                            _dataAdapter?.RemoveItem(photo.PhotoID);
                        }
                    }

                    DataPoolPhoto.RemovePhotos(_photosToDelete);
                    _photosToDelete = null;
                    _dataAdapter?.DeselectAllItems();
                }
            }
            catch (Exception ex)
            {
                LogError("DeletePhotos", ex);
            }
        }

        [Obsolete]
        public override void OnActivityResult(int requestCode, int resultCode, Intent? data)
        {
            try
            {
                base.OnActivityResult(requestCode, resultCode, data);
                
                if (requestCode == 1 && resultCode == -1 && _photosToDelete is not null)
                {
                    foreach (Photo photo in _photosToDelete)
                    {
                        _dataAdapter?.RemoveItem(photo.PhotoID);
                    }
                }

                if (_photosToDelete is not null)
                {
                    DataPoolPhoto.RemovePhotos(_photosToDelete);
                    _photosToDelete = null;
                }

                _dataAdapter?.DeselectAllItems();
                
                if (_singlePhotoMode)
                {
                    ShowTouchImageView(false);
                }
            }
            catch (Exception ex)
            {
                LogError("OnActivityResult", ex);
            }
        }

        private bool DeleteFile(string filePath)
        {
            try
            {
                Context? context = Android.App.Application.Context;
                if (context is null) return false;

                Java.IO.File file = new(filePath);
                if (!file.Exists()) return false;

                string where = MediaStore.IMediaColumns.Data + "=?";
                string[] selectionArgs = [file.AbsolutePath!];
                ContentResolver? contentResolver = context.ContentResolver;
                Android.Net.Uri? filesUri = MediaStore.Files.GetContentUri("external");

                if (contentResolver is not null && filesUri is not null)
                {
                    contentResolver.Delete(filesUri, where, selectionArgs);
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                LogError("DeleteFile", ex);
                return false;
            }
        }

        public void TimerSwitchTick()
        {
            if (Activity is null || _view is null || !_visibleToUser || _isDisposed) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed) return;

                    try
                    {
                        SwitchToNext();
                    }
                    catch (Exception ex)
                    {
                        LogError("TimerSwitchTick UI", ex);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("TimerSwitchTick", ex);
            }
        }

        internal void HandlePhotosDeleted(bool success)
        {
            if (_isDisposed) return;

            try
            {
                if (success && _photosToDelete is not null)
                {
                    foreach (Photo photo in _photosToDelete)
                    {
                        _dataAdapter?.RemoveItem(photo.PhotoID);
                    }
                }

                if (_photosToDelete is not null)
                {
                    DataPoolPhoto.RemovePhotos(_photosToDelete);
                    _photosToDelete = null;
                }

                _dataAdapter?.DeselectAllItems();

                if (_singlePhotoMode)
                {
                    ShowTouchImageView(false);
                }
            }
            catch (Exception ex)
            {
                LogError("HandlePhotosDeleted", ex);
            }
        }

        private void LogError(string methodName, Exception ex)
        {
        }

        /// <summary>
        /// Two-finger pinch on the photo list opens the photo under the fingers in zoom mode.
        /// </summary>
        private class PinchToZoomListener : Java.Lang.Object, RecyclerView.IOnItemTouchListener
        {
            private const float TriggerScaleDelta = 0.05f;
            private readonly MediaPhotos _parent;
            private readonly ScaleGestureDetector _detector;
            private float _accumulatedScale = 1f;
            private float _focusX;
            private float _focusY;
            private bool _triggered;
            private RecyclerView? _recyclerView;

            public PinchToZoomListener(MediaPhotos parent, Context context)
            {
                _parent = parent;
                _detector = new ScaleGestureDetector(context, new ScaleListener(this));
            }

            public bool OnInterceptTouchEvent(RecyclerView rv, MotionEvent e)
            {
                try
                {
                    _recyclerView = rv;
                    if (e.ActionMasked == MotionEventActions.Down)
                    {
                        _accumulatedScale = 1f;
                        _triggered = false;
                    }
                    _detector.OnTouchEvent(e);
                    // Swallow the rest of the gesture once zoom mode was opened
                    return _triggered;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
            }

            public void OnTouchEvent(RecyclerView rv, MotionEvent e) { }

            public void OnRequestDisallowInterceptTouchEvent(bool disallowIntercept) { }

            private void OnScale(float factor, float focusX, float focusY)
            {
                if (_triggered || _parent._isDisposed) return;

                _accumulatedScale *= factor;
                _focusX = focusX;
                _focusY = focusY;
                if (Math.Abs(_accumulatedScale - 1f) < TriggerScaleDelta) return;

                var child = _recyclerView?.FindChildViewUnder(_focusX, _focusY);
                int position = child is null ? RecyclerView.NoPosition : _recyclerView!.GetChildAdapterPosition(child);
                if (position == RecyclerView.NoPosition) return;

                _triggered = true;
                _recyclerView?.StopScroll();
                _parent.ShowTouchImageView(true, position);
            }

            private class ScaleListener(PinchToZoomListener owner) : ScaleGestureDetector.SimpleOnScaleGestureListener
            {
                public override bool OnScale(ScaleGestureDetector detector)
                {
                    owner.OnScale(detector.ScaleFactor, detector.FocusX, detector.FocusY);
                    return true;
                }
            }
        }

        private class PhotosScrollListener(MediaPhotos parent) : RecyclerView.OnScrollListener
        {
            public override void OnScrolled(RecyclerView recyclerView, int dx, int dy)
            {
                if (parent._isDisposed) return;

                // Only show FAB when the user recently interacted (not during auto-scroll)
                if ((DateTime.Now - AppLayout.UserLastAction).TotalSeconds > 5)
                    return;

                if (recyclerView.GetLayoutManager() is not LinearLayoutManager layoutManager) return;

                if (layoutManager.FindFirstVisibleItemPosition() > 0)
                {
                    if (dy != 0)
                    {
                        parent.CancelFabHide();
                        if (!parent._fabIsVisible)
                        {
                            parent.ShowActionButton();
                        }
                        parent.ScheduleFabHide();
                    }
                }
                else
                {
                    parent.CancelFabHide();
                    parent.ActionButtonJumpTopHide();
                }
            }
        }
    }

    internal sealed class DeletePhotosCallback : Java.Lang.Object, AndroidX.Activity.Result.IActivityResultCallback
    {
        private readonly WeakReference<MediaPhotos> _fragmentRef;

        public DeletePhotosCallback(MediaPhotos fragment)
        {
            _fragmentRef = new WeakReference<MediaPhotos>(fragment);
        }

        public void OnActivityResult(Java.Lang.Object? result)
        {
            try
            {
                if (!_fragmentRef.TryGetTarget(out var fragment))
                    return;

                bool success = result is AndroidX.Activity.Result.ActivityResult activityResult &&
                    activityResult.ResultCode == (int)Android.App.Result.Ok;

                fragment.Activity?.RunOnUiThread(() => fragment.HandlePhotosDeleted(success));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    public static class IntentExtensions
    {
        public static void AddAttachments(this Intent intent, List<Android.Net.Uri> attachments)
        {
            try
            {
                var uris = new List<IParcelable>();
                foreach (Android.Net.Uri file in attachments)
                {
                    uris.Add(file);
                }
                intent.PutParcelableArrayListExtra(Intent.ExtraStream, new List<IParcelable>(uris));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
