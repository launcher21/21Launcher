using Android.Animation;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using Android.Webkit;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.RecyclerView.Widget;
using AndroidX.SwipeRefreshLayout.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.FloatingActionButton;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Fragment displaying news items with optional category groups and bottom sheet support.
    /// </summary>
    public class InfoNews : AndroidX.Fragment.App.Fragment
    {
        private const int DataRefreshIntervalSeconds = 30;
        private const int ActionButtonFadeDelay = 5000;
        
        public event EventHandler? SwitchEndReached;
        public event EventHandler<double>? DisableViewPager;

        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private readonly bool _justImageHeader;
        private readonly bool _singleItemMode;
        private readonly object _initLock = new();
        
        private SimpleStorage? _settings;
        private View? _view;
        private Size _viewSize;
        private NewsAlbumAdapter? _dataAdapter;
        private NewsGroupsAlbumAdapter? _groupsAdapter;
        private List<string> _newsCategories = new();
        private ButtomSheetBehaviorCallback? _bottomSheetCallback;
        
        private DateTime _updateLastTime = DateTime.MinValue;
        private DateTime _updateLastTry = DateTime.MinValue;
        
        #pragma warning disable CS0414
                private int _curLastItem = -1;
        #pragma warning restore CS0414

                private bool _viewIsDrawn;
        private bool _viewGroupsShow;
        private bool _visibleToUser;
        private bool _fabIsVisible;
        private Handler? _fabHideHandler;
        private Java.Lang.Runnable? _fabHideRunnable;
        private RecyclerView.OnScrollListener? _scrollStateListener;
        private bool _groupsButtonInitialized;
        private bool _isInitializing;
        private bool _isInitialized;
        private bool _isDisposed;
        private bool _silentLoad;
        private bool _crossfadeLoad;
        private const int CrossfadeDurationMs = 150;
        private const int CrossfadeInDurationMs = 500;
        private const float CrossfadeMinAlpha = 0f;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public InfoNews() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.single; _viewGroupsShow = true; }

        public InfoNews(ModuleParentPageInfo parentPage, List<string>? filterCategories = null, 
            AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single, 
            bool justImageHeader = false, bool singleItemMode = false)
        {
            _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
            _viewFrameStyle = frameStyle;
            _justImageHeader = justImageHeader;
            _singleItemMode = singleItemMode;
            
            if (filterCategories is not null)
            {
                _newsCategories.AddRange(filterCategories);
                _viewGroupsShow = false;
            }
            else
            {
                _viewGroupsShow = true;
            }
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            ResetState();
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            _view = inflater.Inflate(Resource.Layout.InfoNews, null);
            
            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            // Early safe initialization (without data loading)
            if (_view is not null)
            {
                _settings = new SimpleStorage($"SettingsInfo{_parentPage.ModuleID}");

                DataPoolNews.InitFinished -= DataPoolUpdated;
                DataPoolNews.InitFinished += DataPoolUpdated;
            }

            // Init is deferred to ViewTreeObserver_GlobalLayout when the view is laid out
            return _view;
        }

        public override void OnDestroy()
        {
            _isDisposed = true;
            try
            {
                CleanupResources();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                base.OnDestroy();
            }
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            
            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(0, 0); // Force reload
            }
        }

        private void ResetState()
        {
            _viewIsDrawn = false;
            _visibleToUser = false;
            _isInitialized = false;
            _isInitializing = false;
            _updateLastTime = DateTime.MinValue;
            _curLastItem = -1;
            _fabIsVisible = false;
            CancelFabHide();
            _isDisposed = false;
        }

        private void CleanupResources()
        {
            // Unsubscribe from view observer
            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            // Cleanup recycler view events
            var recyclerView = _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
            if (_scrollStateListener is not null)
            {
                recyclerView?.RemoveOnScrollListener(_scrollStateListener);
                _scrollStateListener = null;
            }

            // Cleanup button events
            var topButton = _view?.FindViewById<FloatingActionButton>(Resource.Id.fabActionNewsTop);
            topButton?.Click -= ButtonJumpTop;

            // Cleanup swipe refresh
            var swipeContainer = _view?.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerNews);
            swipeContainer?.Refresh -= RefreshSwipeEvent;

            // Cleanup bottom sheet
            CleanupBottomSheet();

            // Cleanup adapters
            if (_dataAdapter is not null)
            {
                _dataAdapter.ItemClick -= OnItemClick;
                _dataAdapter.DataSet -= DataSet;
                _dataAdapter.Dispose();
                _dataAdapter = null;
            }

            if (_groupsAdapter is not null)
            {
                _groupsAdapter.SelectionChange -= GroupsSelected;
                _groupsAdapter.DataSet -= GroupsDataSet;
                _groupsAdapter.Dispose();
                _groupsAdapter = null;
            }

            // Cleanup FAB hide handler
            CancelFabHide();
            _fabHideHandler = null;

            // Unsubscribe from data pool
            DataPoolNews.InitFinished -= DataPoolUpdated;

            // Clear references
            _view = null;
            _settings = null;
        }

        private void CleanupBottomSheet()
        {
            var bottomSheetContainer = _view?.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerNews);
            
            if (bottomSheetContainer is null) return;

            bottomSheetContainer.Touch -= DragHandleTouch;

            if (_bottomSheetCallback is not null)
            {
                _bottomSheetCallback.Sliding -= BottomViewSlidingEvent;
                _bottomSheetCallback.StateChange -= BottomSheetStateChanged;
                
                var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheetContainer);
                bottomSheetBehavior.RemoveBottomSheetCallback(_bottomSheetCallback);
                _bottomSheetCallback = null;
            }
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null || _isDisposed) return;

            var currentSize = new Size(_view.Width, _view.Height);

            if (!_viewIsDrawn)
            {
                _viewIsDrawn = true;
                _viewSize = currentSize;
                SetLayout();
                Init();
                
                // ? FIX: Start loading data automatically on first draw if not already initialized
                lock (_initLock)
                {
                    if (!_isInitialized && !_isInitializing)
                    {
                        InitData();
                    }
                }
            }
            else if (ShouldUpdateLayout(currentSize))
            {
                _viewSize = currentSize;
                SetLayout();
            }
        }

        private bool ShouldUpdateLayout(Size newSize) =>
            !AppLayout.VideoShowingFullScreen && 
            (newSize.Width != _viewSize.Width || newSize.Height != _viewSize.Height);

        private void Init()
        {
            if (_view is null || _isDisposed) return;

            var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
            if (recyclerView is not null)
            {
                if (_scrollStateListener is not null)
                {
                    recyclerView.RemoveOnScrollListener(_scrollStateListener);
                }
                _scrollStateListener = new ViewScrollListener(this);
                recyclerView.AddOnScrollListener(_scrollStateListener);
            }

            var topButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionNewsTop);
            if (topButton is not null)
            {
                topButton.Click -= ButtonJumpTop;
                topButton.Click += ButtonJumpTop;
            }

            var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerNews);
            if (swipeContainer is not null)
            {
                swipeContainer.Refresh -= RefreshSwipeEvent;
                swipeContainer.Refresh += RefreshSwipeEvent;
            }

            InitializeBottomSheet();

            DataPoolNews.InitFinished -= DataPoolUpdated;
            DataPoolNews.InitFinished += DataPoolUpdated;
        }

        private void InitializeBottomSheet()
        {
            if (_view is null || _bottomSheetCallback is not null) return;

            var bottomSheetContainer = _view.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerNews);
            
            if (bottomSheetContainer is null) return;

            bottomSheetContainer.Touch -= DragHandleTouch;
            bottomSheetContainer.Touch += DragHandleTouch;

            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheetContainer);
            _bottomSheetCallback = new ButtomSheetBehaviorCallback();
            _bottomSheetCallback.Sliding -= BottomViewSlidingEvent;
            _bottomSheetCallback.Sliding += BottomViewSlidingEvent;
            _bottomSheetCallback.StateChange -= BottomSheetStateChanged;
            _bottomSheetCallback.StateChange += BottomSheetStateChanged;
            bottomSheetBehavior.AddBottomSheetCallback(_bottomSheetCallback);
        }

        private void DataPoolUpdated(object? sender, DataPoolInitEventArgs args)
        {
            if (_isDisposed || !args.Success) return;

            try
            {
                bool hasNewerData = args.DataChanged || args.LastUpdate > _updateLastTime;
                if (!hasNewerData) return;

                if (_isInitializing)
                {
                    // Update arrived during active initialization - mark stale so
                    // SetVisibleToUser or the next DataPoolUpdated will trigger a reload.
                    lock (_initLock)
                    {
                        _isInitialized = false;
                    }
                    return;
                }

                lock (_initLock)
                {
                    _isInitialized = false;
                }

                if (_visibleToUser)
                {
                    InitDataCrossfade();
                }
                else if (_viewIsDrawn)
                {
                    _silentLoad = true;
                    InitData();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitDataCrossfade()
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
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

        private void ButtonJumpTop(object? sender, EventArgs e) => SwitchTo("top");

        private void RefreshSwipeEvent(object? sender, EventArgs e)
        {
            if (_isDisposed || _view is null) return;

            try
            {
                // ? FIX: SwipeRefresh NICHT sofort zurücksetzen
                // Wird erst in DataSet-Event nach erfolgreichem Load auf false gesetzt

                // Daten im Hintergrund laden - SwipeRefresh-Indikator reicht als UI-Feedback
                lock (_initLock)
                {
                    _isInitialized = false;
                }
                
                InitData(forceReload: true);
            }
            catch (Exception)
            {

                // ? Bei Fehler: SwipeRefresh zurücksetzen
                Activity?.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;
                    
                    var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerNews);
                    if (swipeContainer is not null)
                    {
                        swipeContainer.Refreshing = false;
                    }
                });
            }
        }

        private void BottomViewSlidingEvent(object? sender, EventArgs e)
        {
            DisableViewPager?.Invoke(this, 1);
        }

        private void DragHandleTouch(object? sender, View.TouchEventArgs args)
        {
            if (_view is null || _isDisposed) return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerNews);
            
            if (bottomSheet is null) return;

            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);

            if (args.Event?.Action == MotionEventActions.Down)
            {
                bool shouldCollapse = bottomSheetBehavior.State == BottomSheetBehavior.StateExpanded;
                BottomSheetCollapse(shouldCollapse);
            }
            else if (args.Event?.Action == MotionEventActions.Up)
            {
                ActionButtonJumpTopHide();
            }
        }

        private void BottomSheetStateChanged(object? sender, int state)
        {
            if (_view is null || _isDisposed) return;

            DisableViewPager?.Invoke(this, 1);
            
            var switchView = _view.FindViewById<ImageView>(Resource.Id.imageViewBottomSheetSwitchNews);
            if (switchView is not null)
            {
                float rotation = state == BottomSheetBehavior.StateExpanded ? 180f : 0f;
                switchView.Animate()!.Rotation(rotation).SetDuration(500).Start();
            }

            if (state == BottomSheetBehavior.StateExpanded)
            {
                GroupsDataInit();
            }
        }

        private static readonly (string Key, string Type)[] CategorySettings =
        [
            ("InfoNewsTop", "topnews"),
            ("InfoNewsSport", "sport"),
            ("InfoNewsPolitics", "politics"),
            ("InfoNewsEconomy", "economy"),
            ("InfoNewsTechnology", "technology"),
            ("InfoNewsPanorama", "panorama"),
            ("InfoNewsCulture", "culture")
        ];

        /// <summary>
        /// Reads the default news categories from settings, respecting both
        /// enabled categories (settings checkboxes) and the saved bottom sheet selection.
        /// Used when the groups adapter hasn't loaded yet.
        /// </summary>
        private List<string> GetDefaultNewsCategories()
        {
            if (_settings is null) return [];

            string savedList = _settings.Get("NewsGroupsSelected",
                "topnews,panorama,sport,politics,economy,technology,culture");
            var savedSelection = savedList.Split(',', StringSplitOptions.RemoveEmptyEntries);

            return CategorySettings
                .Where(c => _settings.Get(c.Key, true) && savedSelection.Contains(c.Type))
                .Select(c => c.Type)
                .ToList();
        }

        private void BottomSheetCollapse(bool collapse)
        {
            if (_view is null || _isDisposed) return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerNews);
            
            if (bottomSheet is null) return;

            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
            
            if (collapse)
            {
                bottomSheetBehavior.State = BottomSheetBehavior.StateCollapsed;
                bottomSheetBehavior.SetPeekHeight(AppLayout.AppStyle!.BottomSheetPeekHeight, false);
            }
            else
            {
                bottomSheetBehavior.State = BottomSheetBehavior.StateExpanded;
            }
        }

        private void SetLayout(bool collapseBottomSheet = true)
        {
            if (_view is null || _isDisposed) return;

            var moduleLayout = new ModuleLayout();
            var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

            var mainView = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutInfoNews);
            var topButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionNewsTop);

            if (mainView is null || topButton is null) return;

            if (!_viewGroupsShow)
            {
                topButton.Tag = "";
                var coordinator = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerNews);
                if (coordinator is not null)
                {
                    coordinator.Visibility = ViewStates.Gone;
                }
            }
            else
            {
                topButton.Tag = "bottomsheet";

                var bottomSheetDrag = _view.FindViewById<ConstraintLayout>(
                    Resource.Id.constraintlayoutBottomSheetNewsHeader);
                var bottomSheet = _view.FindViewById<ConstraintLayout>(
                    Resource.Id.constraintLayoutBottomSheetContainerNews);
                var coordinator = _view.FindViewById<CoordinatorLayout>(
                    Resource.Id.coordinatorLayoutBottomSheetContainerNews);

                if (bottomSheetDrag is not null && bottomSheet is not null && coordinator is not null)
                {
                    bottomSheetDrag.LayoutParameters!.Height = AppLayout.AppStyle!.BottomSheetPeekHeight;
                    bottomSheetDrag.SetPadding(AppLayout.AppSize!.LayoutBaseSize, 0, 
                        AppLayout.AppSize.LayoutBaseSize, 0);
                    if (AppLayout.AppSize.Orientation == Android.Content.Res.Orientation.Landscape)
                    {
                        AppLayout.SetBottomSheetStyle(bottomSheet, (int)(mainView.Height * 0.5));
                    }
                    else
                    {
                        AppLayout.SetBottomSheetStyle(bottomSheet, (int)(mainView.Height * 0.25));
                    }
                    coordinator.Visibility = ViewStates.Visible;

                    moduleLayout.SetModuleLayout(coordinator, _viewFrameStyle, viewInnerMargin);
                    viewInnerMargin.Bottom += AppLayout.AppStyle.BottomSheetPeekHeight;

                    if (collapseBottomSheet)
                    {
                        BottomSheetCollapse(true);
                    }
                }
            }

            var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerNews);
            if (swipeContainer is not null)
            {
                moduleLayout.SetModuleLayout(swipeContainer, _viewFrameStyle, viewInnerMargin);
            }

            AppLayout.AppLayoutApply(mainView);
            ActionButtonJumpTopHide();
        }

        private void ShowActionButton()
        {
            if (_view is null || _isDisposed || Activity is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                _fabIsVisible = true;

                var actionButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionNewsTop);
                if (actionButton is null) return;

                using var fadeInAnimation = ObjectAnimator.OfFloat(actionButton, "alpha", 1.0f);
                fadeInAnimation?.SetDuration(500);
                fadeInAnimation?.Start();
            });
        }

        private void ActionButtonJumpTopHide()
        {
            if (_view is null || _isDisposed || Activity is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                _fabIsVisible = false;

                var actionButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionNewsTop);
                if (actionButton is null) return;

                using var fadeOutAnimation = ObjectAnimator.OfFloat(actionButton, "alpha", 0f);
                fadeOutAnimation?.SetDuration(500);
                fadeOutAnimation?.Start();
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

        private void GroupsDataInit(bool doLoad = true)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            // ? FIX: Prüfe _groupsButtonInitialized nur für Adapter-Erstellung, nicht für Daten-Laden
            bool needsAdapterCreation = _groupsAdapter is null;

            if (needsAdapterCreation)
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingNewsGroups);
                    if (loadingView is not null)
                    {
                        loadingView.Visibility = ViewStates.Visible;
                    }
                });

                if (_settings is not null)
                {
                    var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNewsGroups);
                    if (recyclerView is null) return;

                    _groupsAdapter = new NewsGroupsAlbumAdapter(Activity, _settings, recyclerView);
                    _groupsAdapter.SelectionChange -= GroupsSelected;
                    _groupsAdapter.SelectionChange += GroupsSelected;
                    _groupsAdapter.DataSet -= GroupsDataSet;
                    _groupsAdapter.DataSet += GroupsDataSet;
                }
            }

            // ? FIX: Daten laden wenn gewünscht UND noch nicht initialisiert
            if (doLoad && !_groupsButtonInitialized)
            {
                _groupsButtonInitialized = true;
                _groupsAdapter?.DataLoad();
            }
        }

        private void GroupsDataSet(object? sender, bool success)
        {
            if (_view is null || _isDisposed) return;

            var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingNewsGroups);
            if (loadingView is not null)
            {
                loadingView.Visibility = ViewStates.Invisible;
            }
        }

        private void InitData(bool forceReload = false)
        {
            lock (_initLock)
            {
                if (_isDisposed || _isInitializing || Activity is null || _view is null) return;

                _isInitializing = true;
                _updateLastTry = DateTime.Now;
                // ? FIX: Do NOT set _updateLastTime here - wait for successful data load in DataSet
                DataBind(forceReload);
            }
        }

        private void DataBind(bool forceReload = false)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerNews);
                if (swipeContainer is not null && !swipeContainer.Refreshing && !_silentLoad)
                {
                    var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingNews);
                    if (loadingView is not null)
                    {
                        loadingView.Visibility = ViewStates.Visible;
                    }
                }
            });

            if (_dataAdapter is null && _settings is not null)
            {
                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
                if (recyclerView is null) return;

                _dataAdapter = new NewsAlbumAdapter(Activity, recyclerView, _settings, 
                    _justImageHeader, _singleItemMode);
                _dataAdapter.ItemClick -= OnItemClick;
                _dataAdapter.ItemClick += OnItemClick;
                _dataAdapter.DataSet -= DataSet;
                _dataAdapter.DataSet += DataSet;
            }

            if (_viewGroupsShow)
            {
                if (_groupsAdapter is null)
                {
                    // Adapter initialisieren, aber Daten NICHT laden (false)
                    // Daten werden erst geladen, wenn User das BottomSheet Öffnet (in BottomSheetStateChanged)
                    GroupsDataInit(false);
                }

                if (_groupsButtonInitialized)
                {
                    // Groups loaded - use actual bottom sheet selection
                    _newsCategories = _groupsAdapter?.GetSelected() ?? [];
                }
                else
                {
                    // Groups not loaded yet - use defaults from settings
                    _newsCategories = GetDefaultNewsCategories();
                }
            }

            _dataAdapter?.DataLoad(forceReload, GetNewsFilter());
        }

        private void DataSet(object? sender, bool success)
        {
            if (_isDisposed) return;

            lock (_initLock)
            {
                _isInitializing = false;
                _isInitialized = success;

                // Set _updateLastTime ONLY after successful data load
                if (success)
                {
                    var dataPoolLastUpdate = DataPoolNews.UpdateLastTime;
                    _updateLastTime = dataPoolLastUpdate != DateTime.MinValue ? dataPoolLastUpdate : DateTime.Now;
                }
            }

            if (!success)
            {
                _updateLastTry = DateTime.MinValue;
            }

            // All view operations must run on the UI thread
            Activity?.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingNews);
                    if (loadingView is not null)
                    {
                        loadingView.Visibility = ViewStates.Gone;
                    }

                    // Reset SwipeRefresh AFTER DataLoad
                    var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerNews);
                    if (swipeContainer is not null)
                    {
                        swipeContainer.Refreshing = false;
                    }

                    SetLayout(collapseBottomSheet: false);
                    _dataAdapter?.EnsureItemsVisible();

                    _silentLoad = false;
                    var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
                    if (recyclerView is not null && (_crossfadeLoad || recyclerView.Alpha < 1f))
                    {
                        recyclerView.Animate()?.Cancel();
                        recyclerView.Animate()?.Alpha(1f).SetDuration(CrossfadeInDurationMs)?.Start();
                    }
                    _crossfadeLoad = false;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        /// <summary>
        /// Returns the category filter for the news adapter. With the groups bottom sheet an empty
        /// selection means "no news"; a fixed empty filter (no bottom sheet) means "all news".
        /// </summary>
        private List<string>? GetNewsFilter()
            => _viewGroupsShow || _newsCategories.Count > 0 ? _newsCategories : null;

        private void GroupsSelected(object? sender, List<string> selectedGroups)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                _newsCategories = selectedGroups ?? new List<string>();
                
                var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingNews);
                if (loadingView is not null)
                {
                    loadingView.Visibility = ViewStates.Visible;
                    loadingView.RequestLayout();
                }

                if (Looper.MainLooper is not null)
                {
                    _fabHideHandler ??= new Handler(Looper.MainLooper!);
                    _fabHideHandler.PostDelayed(() =>
                    {
                        if (!_isDisposed)
                        {
                            InitData(false);
                        }
                    }, 100);
                }
            });
        }

        private void OnItemClick(object? sender, News curItem)
        {
            if (curItem?.Link is not null)
            {
                ShowNews(curItem.Link);
            }
        }

        public void Reload()
        {
            if (_view is null || _isDisposed || !_visibleToUser) return;

            lock (_initLock)
            {
                _isInitialized = false;
                _groupsButtonInitialized = false;
            }
            InitData();
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null || _isDisposed) return;

            if (settingsChange)
            {
                lock (_initLock)
                {
                    _isInitialized = false;
                    _groupsButtonInitialized = false;
                }
                _dataAdapter?.DataLoad();
            }
            
            SetLayout();
        }

        public void SetVisibleToUser(bool visible)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            bool wasVisible = _visibleToUser;
            _visibleToUser = visible;

            if (_visibleToUser)
            {
                //SetLayout(collapseBottomSheet: false);

                // ? FIX: Explicitly check if DataPool has newer data
                bool dataPoolHasNewerData = DataPoolNews.UpdateLastTime > _updateLastTime;
                bool refreshIntervalElapsed = _updateLastTry.AddSeconds(DataRefreshIntervalSeconds) < DateTime.Now;

                bool shouldInitialize = !_isInitialized || (refreshIntervalElapsed && dataPoolHasNewerData);

                if (shouldInitialize)
                {
                    if (_dataAdapter is not null && !_isInitializing)
                        InitDataCrossfade();
                    else
                        InitData();
                    // InitData() ist ein No-Op wenn bereits off-screen geladen wird (_isInitializing=true).
                    // Loading-View explizit sichtbar machen, damit der User den Spinner sieht.
                    if (_isInitializing && !_isInitialized)
                    {
                        if (_silentLoad && _dataAdapter is not null)
                        {
                            // Hintergrund-Vorladen läuft noch: alten Inhalt abblenden statt Spinner
                            _crossfadeLoad = true;
                            var recyclerView = _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
                            recyclerView?.Animate()?.Alpha(CrossfadeMinAlpha).SetDuration(CrossfadeDurationMs)?.Start();
                        }
                        else
                        {
                            var loadingView = _view?.FindViewById<LinearLayout>(Resource.Id.viewLoadingNews);
                            if (loadingView is not null)
                                loadingView.Visibility = ViewStates.Visible;
                        }
                    }
                }
                if (!wasVisible && _isInitialized && _dataAdapter != null)
                {
                    _dataAdapter.EnsureItemsVisible();
                }
            }
        }

        public bool BackButtonHandle()
        {
            if (_view is null || _isDisposed) return false;

            var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
            if (recyclerView?.GetLayoutManager() is not LinearLayoutManager layoutManager) 
                return false;

            if (layoutManager.FindFirstVisibleItemPosition() > 0)
            {
                recyclerView.ScrollToPosition(0);
                return true;
            }

            return false;
        }

        public bool SwitchTick(bool reverse = false)
        {
            if (_view is null || _isDisposed) return false;

            var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
            if (recyclerView?.GetAdapter() is not NewsAlbumAdapter adapter) return false;

            if (adapter.myDataAlbum is null) return false;

            if (reverse)
            {
                SwitchToPrevious();
            }
            else
            {
                SwitchToNext();
            }
            

            return true;
        }

        private void SwitchToNext(bool sendEndReachedEvent = true)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    int currentFirst = 0;
                    int currentLast = 0;
                    bool doScroll = false;
                    var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
                    if (recyclerView?.GetLayoutManager() is GridLayoutManager gridManager)
                    {
                        currentFirst = gridManager.FindFirstVisibleItemPosition();
                        currentLast = gridManager.FindLastVisibleItemPosition();
                        doScroll = true;
                    }
                    else if (recyclerView?.GetLayoutManager() is LinearLayoutManager linearManager)
                    {
                        currentFirst = linearManager.FindFirstVisibleItemPosition();
                        currentLast = linearManager.FindLastVisibleItemPosition();
                        doScroll = true;
                    }

                    if (!doScroll || recyclerView is null) return;
                    if (recyclerView.GetAdapter() is not NewsAlbumAdapter adapter) return;

                    if (currentLast >= adapter.ItemCount - 1)
                    {
                        // Reload fresh data instead of scrolling back - this fetches
                        // updated news and resets the scroll position to 0 naturally
                        // via the DataSet ? SetData flow.
                        _dataAdapter?.DataLoad(true, GetNewsFilter());

                        if (sendEndReachedEvent)
                        {
                            SwitchEndReached?.Invoke(this, EventArgs.Empty);
                        }
                    }
                    else
                    {
                        int newPos = currentLast + (currentLast - currentFirst) + 1;
                        if (newPos > adapter.ItemCount - 1)
                        {
                            newPos = adapter.ItemCount - 1;
                        }
                        recyclerView.SmoothScrollToPosition(newPos);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void SwitchToPrevious()
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    int currentFirst = 0;
                    int currentLast = 0;
                    bool doScroll = false;
                    var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
                    if (recyclerView?.GetLayoutManager() is GridLayoutManager gridManager)
                    {
                        currentFirst = gridManager.FindFirstVisibleItemPosition();
                        currentLast = gridManager.FindLastVisibleItemPosition();
                        doScroll = true;
                    }
                    else if (recyclerView?.GetLayoutManager() is LinearLayoutManager linearManager)
                    {
                        currentFirst = linearManager.FindFirstVisibleItemPosition();
                        currentLast = linearManager.FindLastVisibleItemPosition();
                        doScroll = true;
                    }

                    if (!doScroll || recyclerView is null) return;
                    if (recyclerView.GetAdapter() is not NewsAlbumAdapter adapter) return;

                    if (currentFirst <= 0)
                    {
                        recyclerView.SmoothScrollToPosition(adapter.ItemCount - 1);
                    }
                    else
                    {
                        int newPos = currentFirst - (currentLast - currentFirst) - 1;
                        if (newPos < 0)
                        {
                            newPos = 0;
                        }
                        recyclerView.SmoothScrollToPosition(newPos);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        public void SwitchTo(string switchTo)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNews);
                if (recyclerView?.GetLayoutManager() is not LinearLayoutManager layoutManager) return;

                switch (switchTo.ToLowerInvariant())
                {
                    case "top":
                        recyclerView.ScrollToPosition(0);
                        break;
                    case "end":
                        recyclerView.ScrollToPosition(layoutManager.ItemCount - 1);
                        break;
                }
            });
        }

        private void ShowNews(string pageUrl)
        {
            if (_view is null || _isDisposed || Activity is null) return;

            pageUrl = (pageUrl ?? string.Empty).Trim();
            if (pageUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                pageUrl = "https://" + pageUrl.Substring(7);

            if (IsExternalNewsHost(pageUrl))
            {
                OpenNewsExternal(pageUrl);
                return;
            }

            var dialog = new Android.App.Dialog(_view.Context!);
            var inflater = LayoutInflater.FromContext(_view.Context!);
            var dialogLayout = inflater?.Inflate(Resource.Layout.InfoNewsWebViewHost, null);

            if (dialogLayout is null) return;

            dialog.SetContentView(dialogLayout);

            var webHost = dialogLayout.FindViewById<FrameLayout>(Resource.Id.webViewNewsHost);
            var webView = webHost is null ? null : SharedPopupWebView.Acquire(_view.Context!, webHost);
            if (webView is not null)
            {
                webView.Settings.JavaScriptEnabled = true;
                webView.Settings.DomStorageEnabled = true;
                webView.Settings.DatabaseEnabled = true;
                webView.Settings.MixedContentMode = MixedContentHandling.CompatibilityMode;
                CookieManager.Instance?.SetAcceptCookie(true);
                CookieManager.Instance?.SetAcceptThirdPartyCookies(webView, true);
                webView.Settings.LoadsImagesAutomatically = true;
                webView.Settings.UserAgentString = webView.Settings.UserAgentString?
                    .Replace("; wv", string.Empty)
                    .Replace("Version/4.0 ", string.Empty);
                webView.ScrollBarStyle = ScrollbarStyles.InsideInset;
                webView.Settings.LoadWithOverviewMode = true;
                webView.Settings.UseWideViewPort = true;
                webView.Settings.SetSupportZoom(true);

                var webViewClient = new NewsWebViewClient(() =>
                {
                    if (_isDisposed) return;
                    RememberExternalNewsHost(pageUrl);
                    try { dialog.Dismiss(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    AppLayout.PopUpShowing = false;
                    OpenNewsExternal(pageUrl);
                });
                webView.SetWebViewClient(webViewClient);
                webView.LoadUrl(pageUrl);
            }

            var actionButton = dialogLayout.FindViewById<FloatingActionButton>(Resource.Id.fabActionNewsWeb);
            if (actionButton is not null)
            {
                actionButton.Click += (s, e) => dialog.Dismiss();
                AppLayout.SetFABStyle(actionButton);
            }

            if (dialog.Window is not null)
            {
                var size = AppLayout.AppSize!.PopUpWindowGetSize();
                dialog.Window.SetLayout(size.Width, size.Height);
                dialog.Window.SetGravity(AppDimension.PopUpWindowGetGravity());
            }

            // Tear the WebView down in the safe Chromium order BEFORE the Dialog
            // is finalized. Without this the WebView's native renderer keeps
            // drawing in the background (visible in logcat as endless
            //   setRequestedFrameRate frameRate=-4.0, this=android.webkit.WebView{...}
            //   ... WebViewChromium.onDraw:19
            // spam from one and the same WebView instance), and when its native
            // peer is finally collected while frame callbacks are still in flight
            // the process dies with:
            //   Scudo ERROR: invalid chunk state when deallocating address ...
            //   FORTIFY: pthread_mutex_lock called on a destroyed mutex (...)
            void TeardownWebView()
            {
                SharedPopupWebView.Release(webView);
            }

            EventHandler? dismissHandler = null;
            dismissHandler = (s, e) =>
            {
                TeardownWebView();
                if (dismissHandler is not null) dialog.DismissEvent -= dismissHandler;
            };
            dialog.DismissEvent += dismissHandler;

            dialog.CancelEvent += DialogClosed;

            AppLayout.PopUpShowing = true;
            dialog.Show();
        }

        private void DialogClosed(object? sender, EventArgs e)
        {
            AppLayout.PopUpShowing = false;
        }

        private const string ExternalNewsHostsKey = "news_external_hosts_v2";

        private static string GetHost(string url)
            => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : string.Empty;

        private static HashSet<string> LoadExternalNewsHosts()
        {
            string stored = Microsoft.Maui.Storage.Preferences.Get(ExternalNewsHostsKey, string.Empty);
            return new HashSet<string>(stored.Split(';', StringSplitOptions.RemoveEmptyEntries));
        }

        private static bool IsExternalNewsHost(string url)
        {
            string host = GetHost(url);
            return host.Length > 0 && LoadExternalNewsHosts().Contains(host);
        }

        private static void RememberExternalNewsHost(string url)
        {
            string host = GetHost(url);
            if (host.Length == 0) return;
            var hosts = LoadExternalNewsHosts();
            if (hosts.Add(host))
                Microsoft.Maui.Storage.Preferences.Set(ExternalNewsHostsKey, string.Join(';', hosts));
        }

        private void OpenNewsExternal(string url)
        {
            try
            {
                var intent = new Android.Content.Intent(Android.Content.Intent.ActionView, Android.Net.Uri.Parse(url));
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                (Activity ?? _view?.Context)?.StartActivity(intent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Detects pages that refuse to render inside a WebView (bot protection / ad-blocker walls).
        /// </summary>
        private sealed class NewsWebViewClient(Action onBlocked) : WebViewClient
        {
            private static readonly string[] BlockMarkers =
            [
                "please enable js and disable any ad blocker", "captcha-delivery"
            ];

            private bool _blocked;

            private void Block()
            {
                if (_blocked) return;
                _blocked = true;
                onBlocked();
            }

            public override void OnReceivedHttpError(WebView? view, IWebResourceRequest? request, WebResourceResponse? errorResponse)
            {
                base.OnReceivedHttpError(view, request, errorResponse);
                if (request?.IsForMainFrame == true && errorResponse?.StatusCode is 401 or 403 or 429)
                    Block();
            }

            public override void OnPageFinished(WebView? view, string? url)
            {
                base.OnPageFinished(view, url);
                if (_blocked || view is null) return;
                try
                {
                    view.EvaluateJavascript(
                        "(function(){var t=(document.body&&document.body.innerText)||'';var h=document.documentElement.innerHTML;return (t.length<1500?t:'')+(h.indexOf('captcha-delivery')>=0?' captcha-delivery':'');})()",
                        new JsResultCallback(result =>
                        {
                            string text = (result ?? string.Empty).ToLowerInvariant();
                            if (BlockMarkers.Any(text.Contains))
                                Block();
                        }));
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private sealed class JsResultCallback(Action<string?> callback) : Java.Lang.Object, IValueCallback
        {
            public void OnReceiveValue(Java.Lang.Object? value) => callback(value?.ToString());
        }

        public bool SwitchRequest(bool reverse = false)
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) 
                return false;

            bool result = false;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed) return;

                if (reverse)
                {
                    SwitchToPrevious();
                }
                else
                {
                    SwitchToNext(false);
                }

                result = true;
            });

            return result;
        }

        public void TimerSwitchTick()
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed) return;
                SwitchToNext();
            });
        }

        private class ViewScrollListener(InfoNews parent) : RecyclerView.OnScrollListener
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
}
