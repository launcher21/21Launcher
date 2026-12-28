using Android.Animation;
using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using Android.Views.InputMethods;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.FloatingActionButton;
using Launcher21.Models.Apps;
using System.Drawing;

namespace Launcher21;

public class ApplicationApps(
    ModuleParentPageInfo parentPage,
    bool favoritesPrefered = false,
    bool showGroups = true,
    bool showMenu = true,
    AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single) : AndroidX.Fragment.App.Fragment
{
    /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation after process restore.</summary>
    public ApplicationApps() : this(new ModuleParentPageInfo(0, 0, 0, 0)) { }

    private const int DataRefreshIntervalSeconds = 30;
    private const int InitTimeoutSeconds = 15; // Safety timeout for stuck _isInitializing
    private const int FabMenuAnimationMs = 150;

    public event EventHandler<string>? AppStart;
    public event EventHandler<double>? DisableViewPager;

    private readonly ModuleParentPageInfo _parentPage = parentPage;
    private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle = frameStyle;
    private readonly bool _favoritesPrefered = favoritesPrefered;
    private readonly bool _menuAllowed = showMenu;
    private readonly bool _viewShowGroupsAllowed = showGroups;

    public SimpleStorage? MySettings { get; set; }

    private View? _view;
    private Size _viewSize;
    private bool _viewIsDrawn;
    private bool _viewShowGroups = true;

    private AppsAlbumAdapter? _dataAdapter;
    private AppCategoryAlbumAdapter? _appGroupsAdapter;
    private ButtomSheetBehaviorCallback? _bottomSheetCallback;

    private DateTime _updateLastTime = DateTime.MinValue;
    private DateTime _updateLastTry = DateTime.MinValue;
    private DateTime _lastNotificationCheck = DateTime.MinValue;

    private bool _menuEditVisible;
    private bool _visibleToUser;
    private bool _isInitializing;
    private bool _isInitialized;
    private bool _appGroupsInitialized;
    private bool _isDisposed;
    private bool _resetSearchOnAppStart = true;
    private Handler? _mainHandler;  // cached — avoids a new Handler allocation on every PostDelayed call

    private string? _openFolderKey;
    private bool _folderMenuOpen;
    private string _folderReturnSearchText = string.Empty;
    private bool _folderClosing;
    private string _folderReturnQuery = string.Empty;
    private string _folderReturnCategory = string.Empty;
    private string _folderReturnNotificationCategory = string.Empty;  // cached — avoids a new Handler allocation on every PostDelayed call

    public override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        _viewIsDrawn = false;
        _updateLastTime = DateTime.MinValue;
        _viewShowGroups = true;
        _lastNotificationCheck = DateTime.MinValue;
        _menuEditVisible = false;
        _isInitialized = false;
        _isInitializing = false;
        _appGroupsInitialized = false;
    }

    public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
    {
        _view = inflater.Inflate(Resource.Layout.ApplicationApps, null);

        // Cache a single Handler for the main looper — avoids a new JNI wrapper per PostDelayed call
        if (Looper.MainLooper is { } mainLooper)
            _mainHandler = new Handler(mainLooper);

        if (_view?.ViewTreeObserver is { } observer)
        {
            _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
            _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
        }

        Init();
        ShowLoadingView();
        return _view;
    }

    private void ShowLoadingView()
    {
        try
        {
            if (_view is null) return;

            var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingApps);
            if (loadingView is { })
            {
                loadingView.Visibility = ViewStates.Visible;
            }

            var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewApps);
            if (recyclerView is { })
            {
                recyclerView.Visibility = ViewStates.Invisible;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        
        if (!AppLayout.VideoShowingFullScreen)
        {
            _viewSize = new Size(0, 0); // force reload in ViewTreeObserver_GlobalLayout
        }
    }

    public override void OnDestroyView()
    {
        if (_view?.ViewTreeObserver is { } observer)
        {
            _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
        }

        UnsubscribeEvents();

        // Detach adapters from their RecyclerViews BEFORE the view tree is torn down.
        // Leaving an adapter attached while the View is destroyed lets HWUI's render
        // worker threads (hwuiTask1/2) keep referencing ViewHolder bitmaps that are
        // about to be freed, which produces:
        //   FORTIFY: pthread_mutex_lock called on a destroyed mutex ... in hwuiTask1
        // and forces the process to be killed shortly afterwards.
        try
        {
            if (_view is { })
            {
                var appsRecycler = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewApps);
                if (appsRecycler is { })
                {
                    appsRecycler.StopScroll();
                    appsRecycler.SetAdapter(null);
                    appsRecycler.SetLayerType(LayerType.None, null);
                }

                var groupsRecycler = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewAppsGroups);
                if (groupsRecycler is { })
                {
                    groupsRecycler.StopScroll();
                    groupsRecycler.SetAdapter(null);
                    groupsRecycler.SetLayerType(LayerType.None, null);
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        // Dispose the groups adapter here (it lives only as long as the view).
        if (_appGroupsAdapter is { })
        {
            try
            {
                _appGroupsAdapter.ItemClick -= AppGroupsOnItemClick;
                _appGroupsAdapter.DataSet -= GroupsDataSet;
                _appGroupsAdapter.Dispose();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            _appGroupsAdapter = null;
            _appGroupsInitialized = false;
        }

        _view = null;
        _viewIsDrawn = false;

        base.OnDestroyView();
    }

    public override void OnDestroy()
    {
        _isDisposed = true;

        if (_dataAdapter is { })
        {
            _dataAdapter.Dispose();
            _dataAdapter = null;
        }

        base.OnDestroy();
    }

    private void UnsubscribeEvents()
    {
        try
        {
            if (_view is null) return;

            var bottomSheetContainer = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerApps);
            if (bottomSheetContainer is { })
            {
                bottomSheetContainer.Touch -= BottomViewTouchEvent;
            }

            var searchView = _view.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps);
            if (searchView is { })
            {
                searchView.Touch -= BottomViewTouchEvent;
                searchView.QueryTextFocusChange -= SearchFocusChangeEvent;
                searchView.QueryTextChange -= SearchEvent;

                if (searchView.Context?.Resources is { } resources)
                {
                    int idSearchText = resources.GetIdentifier("android:id/search_src_text", null, null);
                    if (searchView.FindViewById(idSearchText) is EditText editText)
                    {
                        editText.Click -= SearchTextClickEvent;
                    }

                    int idCloseBtn = resources.GetIdentifier("android:id/search_close_btn", null, null);
                    if (searchView.FindViewById(idCloseBtn) is ImageView closeIcon)
                    {
                        closeIcon.Click -= SearchResetClick;
                    }
                }
            }

            if (_menuAllowed)
            {
                var favButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFavorites);
                if (favButton is { }) favButton.Click -= FavoritesSwitch;

                var menuButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsMenu);
                if (menuButton is { }) menuButton.Click -= ButtonMenuClick;

                var groupButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsGroup);
                if (groupButton is { }) groupButton.Click -= ShowCategorySelection;

                var infoButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsInfo);
                if (infoButton is { }) infoButton.Click -= ShowAppSetting;
            }

            SubscribeFolderButtons(false);

            DataPoolApps.InitFinished -= DataPoolUpdated;
            AppGroups.Changed -= AppGroupsChanged;
            AppFolders.Changed -= AppFoldersChanged;
            CustomAppCategories.Changed -= CustomAppCategoriesChanged;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
    {
        if (_view is null || _view.Handle == IntPtr.Zero) return;

        if (!_viewIsDrawn)
        {
            _viewIsDrawn = true;
            _viewSize = new Size(_view.Width, _view.Height);
            SetLayout();
            
            // Check if DataPool is already initialized and we haven't loaded data yet
            bool dataPoolIsInitialized = DataPoolApps.IsInitialized;
            
            if (!_isInitialized && dataPoolIsInitialized)
            {
                InitData();
            }
        }
        else if (_viewSize.Width != _view.Width || _viewSize.Height != _view.Height)
        {
            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(_view.Width, _view.Height);
                SetLayout();
            }
        }
    }

    private void Init()
    {
        try
        {
            if (_view is null) return;

            MySettings ??= new SimpleStorage("SettingsApplications" + _parentPage.ModuleID);

            _viewShowGroups = _viewShowGroupsAllowed && MySettings.Get("ApplicationAppsShowCategories", true);
            _resetSearchOnAppStart = MySettings.Get("ApplicationAppsResetSearchOnAppStart", true);

            var bottomSheetContainer = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerApps);
            if (bottomSheetContainer is { })
            {
                bottomSheetContainer.Touch -= BottomViewTouchEvent;
                bottomSheetContainer.Touch += BottomViewTouchEvent;
            }

            var searchView = _view.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps);
            if (searchView is { })
            {
                searchView.Touch -= BottomViewTouchEvent;
                searchView.Touch += BottomViewTouchEvent;
            }

            if (_bottomSheetCallback is null && bottomSheetContainer is not null)
            {
                var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheetContainer);
                _bottomSheetCallback = new ButtomSheetBehaviorCallback();
                _bottomSheetCallback.Sliding += BottomViewSlidingEvent;
                _bottomSheetCallback.StateChange += BottomSheetStateChanged;
                bottomSheetBehavior.AddBottomSheetCallback(_bottomSheetCallback);
            }

            if (searchView is { } && searchView.Context?.Resources is { } resources)
            {
                searchView.QueryTextFocusChange -= SearchFocusChangeEvent;
                searchView.QueryTextFocusChange += SearchFocusChangeEvent;

                int idSearchText = resources.GetIdentifier("android:id/search_src_text", null, null);
                if (searchView.FindViewById(idSearchText) is EditText editText)
                {
                    editText.Click -= SearchTextClickEvent;
                    editText.Click += SearchTextClickEvent;
                }

                SetSearchViewSearchEvent(true);

                int idCloseBtn = resources.GetIdentifier("android:id/search_close_btn", null, null);
                if (searchView.FindViewById(idCloseBtn) is ImageView closeIcon)
                {
                    closeIcon.Click -= SearchResetClick;
                    closeIcon.Click += SearchResetClick;
                }
            }

            if (_menuAllowed)
            {
                var favButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFavorites);
                if (favButton is { })
                {
                    favButton.Click -= FavoritesSwitch;
                    favButton.Click += FavoritesSwitch;
                }

                var menuButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsMenu);
                if (menuButton is { })
                {
                    menuButton.Click -= ButtonMenuClick;
                    menuButton.Click += ButtonMenuClick;
                }

                var groupButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsGroup);
                if (groupButton is { })
                {
                    groupButton.Click -= ShowCategorySelection;
                    groupButton.Click += ShowCategorySelection;
                }

                var infoButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsInfo);
                if (infoButton is { })
                {
                    infoButton.Click -= ShowAppSetting;
                    infoButton.Click += ShowAppSetting;
                }
            }
            else
            {
                var favButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFavorites);
                if (favButton is { })
                {
                    favButton.Visibility = ViewStates.Gone;
                }
            }

            SubscribeFolderButtons(true);

            DataPoolApps.InitFinished -= DataPoolUpdated;
            DataPoolApps.InitFinished += DataPoolUpdated;
            AppGroups.Changed -= AppGroupsChanged;
            AppGroups.Changed += AppGroupsChanged;
            AppFolders.Changed -= AppFoldersChanged;
            AppFolders.Changed += AppFoldersChanged;
            CustomAppCategories.Changed -= CustomAppCategoriesChanged;
            CustomAppCategories.Changed += CustomAppCategoriesChanged;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void SearchTextClickEvent(object? sender, EventArgs e)
    {
        SearchTextReset(true);
        KeyboardShowHide(true);
        BottomSheetCollapse(false);
    }

    private void DataPoolUpdated(object? sender, DataPoolInitEventArgs args)
    {
        if (!args.Success || !args.DataChanged) return;

        if (_isInitializing)
        {
            // Update arrived during active initialization — mark stale so
            // SetVisibleToUser or the next DataPoolUpdated will trigger a reload.
            _isInitialized = false;
            return;
        }

        if (_isInitialized)
        {
            _isInitialized = false;
            if (_visibleToUser)
            {
                InitData();
            }
        }
        else
        {
            // First-time initialization: DataPool just finished its initial
            // categorization. Trigger data load so the homescreen shows apps
            // as soon as possible (and the loading view stays visible until then).
            if (_view is not null && _viewIsDrawn)
            {
                InitData();
            }
        }
    }

    private void SetSearchViewSearchEvent(bool switchOn)
    {
        if (_view?.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps) is not { } searchView)
            return;

        searchView.QueryTextChange -= SearchEvent;
        if (switchOn)
        {
            searchView.QueryTextChange += SearchEvent;
        }
    }

    private void SearchResetClick(object? sender, EventArgs e)
    {
        DisableViewPager?.Invoke(this, 1);
        SearchReset(true);
    }

    private bool SearchReset(bool _resetData = true)
    {
        if (_view?.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps) is not { } searchView)
            return false;

        bool result = SearchTextReset(true);
        searchView.ClearFocus();
        searchView.SetFocusable(ViewFocusability.NotFocusable);
        KeyboardShowHide(false);
        return result;
    }

    private bool SearchTextReset(bool withDataUpdate = true)
    {
        if (_view?.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps) is not { } searchView)
            return false;

        if (searchView.Query == "")
            return false;

        if (!withDataUpdate)
        {
            SetSearchViewSearchEvent(false);
        }

        searchView.SetQuery("", false);

        if (!withDataUpdate)
        {
            SetSearchViewSearchEvent(true);
        }

        return true;
    }

    private void SearchEvent(object? sender, SearchView.QueryTextChangeEventArgs args)
    {
        if (_dataAdapter is null || _appGroupsAdapter is null)
            return;

        if (!string.IsNullOrWhiteSpace(args.NewText))
        {
            BottomSheetCollapse(false);
            SetFavoritesMode(false);

            if (_appGroupsAdapter.GetSelected() != "all")
            {
                _appGroupsAdapter.SetSelected("all");
            }

            _dataAdapter.DataLoad(false, true, args.NewText.Trim());
        }
        else
        {
            if (_appGroupsAdapter.GetSelected() != "all")
            {
                _appGroupsAdapter.SetSelected("all");
            }
            
            BottomSheetCollapse(true);
            _dataAdapter.DataLoad(false);
        }
    }

    private void KeyboardShowHide(bool show)
    {
        try
        {
            if (_mainHandler is null) return;

            _mainHandler.PostDelayed(() =>
            {
                try
                {
                    var inputMethodManager = (InputMethodManager?)Android.App.Application.Context?.GetSystemService(Context.InputMethodService);
                    if (inputMethodManager is null || Activity is null)
                        return;

                    if (show)
                    {
                        if (_view?.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps) is { } searchView)
                        {
                            inputMethodManager.ShowSoftInput(searchView, ShowFlags.Forced);
                        }
                    }
                    else
                    {
                        if (Activity.CurrentFocus is { } currentFocus)
                        {
                            inputMethodManager.HideSoftInputFromWindow(currentFocus.WindowToken, HideSoftInputFlags.None);
                        }
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, 50);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void SearchFocusChangeEvent(object? sender, View.FocusChangeEventArgs args)
    {
        DisableViewPager?.Invoke(this, 1);

        if (args.HasFocus)
        {
            SearchTextReset(true);
            BottomSheetCollapse(false);
        }
    }

    /// <summary>
    /// A focused search field keeps its cursor blinking (and the IME/Autofill session alive) even
    /// when the page is scrolled offscreen, forcing continuous redraws. Drop the focus while hidden.
    /// </summary>
    private void ClearSearchFocus()
    {
        try
        {
            if (_view?.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps) is not { } searchView
                || !searchView.HasFocus)
                return;

            // Losing focus must not trigger the 1 s ViewPager lock meant for user interaction
            searchView.QueryTextFocusChange -= SearchFocusChangeEvent;
            try
            {
                searchView.ClearFocus();
                if (Activity?.GetSystemService(Context.InputMethodService) is InputMethodManager imm)
                    imm.HideSoftInputFromWindow(searchView.WindowToken, HideSoftInputFlags.None);
            }
            finally
            {
                searchView.QueryTextFocusChange += SearchFocusChangeEvent;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void BottomViewSwitchImageTouchhEvent(object? sender, View.TouchEventArgs args)
    {
        if (_view?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerApps) is not { } bottomSheet)
            return;

        var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
        bool isCollapsed = bottomSheetBehavior.State == BottomSheetBehavior.StateCollapsed;
        BottomSheetCollapse(isCollapsed);
    }

    private void BottomViewTouchEvent(object? sender, View.TouchEventArgs args)
    {
        if (args.Event?.Action is MotionEventActions.Down or MotionEventActions.Move)
        {
            DisableViewPager?.Invoke(this, 1);
        }
    }

    private void BottomViewSlidingEvent(object? sender, EventArgs args)
    {
        DisableViewPager?.Invoke(this, 1);
    }

    private void BottomSheetStateChanged(object? sender, int state)
    {
        try
        {
            DisableViewPager?.Invoke(this, 1);

            if (PrimaryFab() is not { } fabFavorites)
                return;

            if (state == BottomSheetBehavior.StateExpanded)
            {
                if (_folderMenuOpen) FolderFabMenuShow(false, false);
                fabFavorites.Animate()
                    ?.Alpha(0f)
                    ?.SetDuration(500)
                    ?.WithEndAction(new Java.Lang.Runnable(() => fabFavorites.Visibility = ViewStates.Gone))
                    ?.Start();
            }
            else if (state == BottomSheetBehavior.StateCollapsed)
            {
                KeyboardShowHide(false);
                fabFavorites.Animate()
                    ?.Alpha(1f)
                    ?.SetDuration(500)
                    ?.WithStartAction(new Java.Lang.Runnable(() => fabFavorites.Visibility = ViewStates.Visible))
                    ?.Start();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void BottomSheetCollapse(bool collapse)
    {
        Activity?.RunOnUiThread(() =>
        {
            if (_view?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerApps) is not { } bottomSheet)
                return;

            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
            bottomSheetBehavior.State = collapse 
                ? BottomSheetBehavior.StateCollapsed 
                : BottomSheetBehavior.StateExpanded;
        });
    }

    private void SetLayout()
    {
        if (_view is null) return;

        var myModuleLayout = new ModuleLayout();
        var myViewInnerMargin = myModuleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);
        var mainView = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutAppsMain);

        if (!_viewShowGroups)
        {
            var coordinatorLayout = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerApps);
            if (coordinatorLayout is { })
            {
                coordinatorLayout.Visibility = ViewStates.Gone;
            }
            
            SetViewTag(_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsInfo), "");
            SetViewTag(_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsGroup), "");
            SetViewTag(_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFavorites), "");
            SetViewTag(_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsMenu), "");
            foreach (int id in FolderFabIds)
                SetViewTag(_view.FindViewById<FloatingActionButton>(id), "");
        }
        else
        {
            var bottomSheetContainer = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerApps);
            if (bottomSheetContainer is { })
            {
                AppLayout.SetBottomSheetStyle(bottomSheetContainer);

                var coordinatorLayout = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerApps);
                if (coordinatorLayout is { })
                {
                    coordinatorLayout.Visibility = ViewStates.Visible;
                }

                myModuleLayout.SetModuleLayout(_view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerApps)!, 
                    _viewFrameStyle, myViewInnerMargin);

                if (mainView is { })
                {
                    bottomSheetContainer.LayoutParameters!.Height = (int)(mainView.Height * 0.5);
                }

                var bottomSheetDragApps = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintlayoutBottomSheetAppsHeader);
                if (bottomSheetDragApps is { })
                {
                    bottomSheetDragApps.LayoutParameters!.Height = AppLayout.AppStyle!.BottomSheetPeekHeight;
                    bottomSheetDragApps.SetPadding(AppLayout.AppSize!.LayoutBaseSize, 0, AppLayout.AppSize!.LayoutBaseSize, 0);
                }

                myViewInnerMargin.Bottom = (int)(myViewInnerMargin.Bottom * 1.5) + AppLayout.AppStyle!.BottomSheetPeekHeight;
            }

            SetViewTag(_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsInfo), "bottomsheet");
            SetViewTag(_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsGroup), "bottomsheet");
            SetViewTag(_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFavorites), "bottomsheet");
            SetViewTag(_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsMenu), "bottomsheet");
            foreach (int id in FolderFabIds)
                SetViewTag(_view.FindViewById<FloatingActionButton>(id), "bottomsheet");
        }

        myModuleLayout.SetModuleLayout(_view.FindViewById<RecyclerView>(Resource.Id.recyclerViewApps)!, 
            _viewFrameStyle, myViewInnerMargin);
        UpdateFabScrollSpace();

        if (mainView is { })
        {
            AppLayout.AppLayoutApply(mainView);
        }
        AlignEmbeddedCloseButton();
    }

    /// <summary>Embedded (HomeStart) variant: the close FAB sits on the tiles' right/bottom edge instead of the standard FAB margin.</summary>
    private void AlignEmbeddedCloseButton()
    {
        if (!_favoritesPrefered || _view is null) return;
        if (_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFolderClose) is not { } closeButton) return;
        if (closeButton.LayoutParameters is not ConstraintLayout.LayoutParams closeParams) return;
        // The list already carries the module margin, so anchoring to it puts the FAB on the tiles' edge.
        closeParams.TopToTop = ConstraintLayout.LayoutParams.Unset;
        closeParams.BottomToBottom = Resource.Id.recyclerViewApps;
        closeParams.EndToEnd = Resource.Id.recyclerViewApps;
        closeParams.RightMargin = 0;
        closeParams.BottomMargin = 0;
        closeButton.LayoutParameters = closeParams;
    }

    private static void SetViewTag(View? view, string tag)
    {
        if (view is { })
        {
            view.Tag = tag;
        }
    }

    private void InitData(bool forceReload = false, bool userInteraction = false)
    {
        if (Activity is null || _view is null)
            return;

        // Safety net: reset _isInitializing if stuck for too long
        if (_isInitializing && _updateLastTry.AddSeconds(InitTimeoutSeconds) < DateTime.Now)
        {
            _isInitializing = false;
        }

        if (_isInitializing)
            return;

        _isInitializing = true;
        _updateLastTry = DateTime.Now;
        _appGroupsInitialized = false;
        DataBind(forceReload, userInteraction);
    }

    private void DataBind(bool forceReload = false, bool userInteraction = false)
    {
        if (Activity is null || _view is null || _isDisposed)
        {
            _isInitializing = false;
            return;
        }

        try
        {
            Activity.RunOnUiThread(() =>
            {
                var loadingView = _view?.FindViewById<LinearLayout>(Resource.Id.viewLoadingApps);
                if (loadingView is { })
                {
                    loadingView.Visibility = ViewStates.Visible;
                }
            });

            if (_dataAdapter is null && !_isDisposed)
            {
                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewApps);
                if (recyclerView is { })
                {
                    _dataAdapter = new AppsAlbumAdapter(Activity, recyclerView, MySettings!, _favoritesPrefered);
                    _dataAdapter.ItemClick += AppsOnItemClick;
                    _dataAdapter.ItemLongClick += AppsOnItemLongClick;
                    _dataAdapter.ItemsSelectionChanged += AppsOnItemSelectionChange;
                    _dataAdapter.DataSet += DataSet;

                    Activity.RunOnUiThread(() =>
                    {
                        if (recyclerView is { } && _dataAdapter is { })
                        {
                            recyclerView.Visibility = ViewStates.Visible;
                            recyclerView.HasFixedSize = true;
                            recyclerView.SetItemViewCacheSize(50);
                        }
                    });
                }
            }

            if (_dataAdapter is not null)
            {
                _dataAdapter.DataLoad(forceReload, userInteraction);
            }
            else
            {
                // Adapter could not be created — reset state and hide loading
                _isInitializing = false;
                Activity.RunOnUiThread(() =>
                {
                    var loadingView = _view?.FindViewById<LinearLayout>(Resource.Id.viewLoadingApps);
                    if (loadingView is { })
                    {
                        loadingView.Visibility = ViewStates.Gone;
                    }
                });
            }
        }
        catch (Exception)
        {
            _isInitializing = false;
        }
    }

    private void DataSet(object? sender, bool success)
    {

        _isInitializing = false;
        
        if (success)
        {
            _isInitialized = true;
            var dataPoolLastUpdate = DataPoolApps.UpdateLastTime;
            _updateLastTime = dataPoolLastUpdate != DateTime.MinValue ? dataPoolLastUpdate : DateTime.Now;
            AppsCheckNotifications(true);
            
            if (_viewShowGroups)
            {
                GroupsDataBind();
            }
            
            SetFavoritesButtonStyle(GetFavoritesMode());
        }
        else
        {
            _updateLastTime = DateTime.MinValue;
            _updateLastTry = DateTime.MinValue;
            if (_dataAdapter is not null && AppGroups.IsGroup(_dataAdapter.GetCurrentFilterCategory()) && Activity is { } activity)
                _ = new Dialogs(activity).MessageBox(activity.GetString(Resource.String.AppGroupsManage),
                    activity.GetString(Resource.String.AppGroupsError), activity.GetString(Resource.String.OK));
        }

        Activity?.RunOnUiThread(() =>
        {
            var loadingView = _view?.FindViewById<LinearLayout>(Resource.Id.viewLoadingApps);
            if (loadingView is { })
            {
                loadingView.Visibility = ViewStates.Gone;
            }

            var recyclerView = _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewApps);
            if (recyclerView is { })
            {
                recyclerView.Visibility = ViewStates.Visible;
            }

            // Any other load (search, category, reset on app start, ...) leaves the folder.
            if (_openFolderKey is { } folderKey &&
                !string.Equals(_dataAdapter?.GetCurrentFilterCategory(), folderKey, StringComparison.OrdinalIgnoreCase))
            {
                ExitFolderState();
                if (_folderClosing)
                    SetSearchText(_folderReturnSearchText);
            }
            _folderClosing = false;
        });

        MenuEditShow(false);
    }

    public void SetVisibleToUser(bool visible)
    {
        bool wasVisible = _visibleToUser;
        // Stored before the guard: the host may set it before the view exists.
        _visibleToUser = visible;

        if (Activity is null || _view is null)
            return;

        if (!visible)
            ClearSearchFocus();

        bool dataPoolHasNewerData = DataPoolApps.UpdateLastTime > _updateLastTime;
        bool refreshIntervalElapsed = _updateLastTry.AddSeconds(DataRefreshIntervalSeconds) < DateTime.Now;
        bool dataPoolIsInitialized = DataPoolApps.IsInitialized;
        

        bool shouldInitialize = !_isInitialized || (refreshIntervalElapsed && dataPoolHasNewerData);

        if (_visibleToUser)
            SetLayout();

        if (_visibleToUser && shouldInitialize)
        {
            InitData();
        }
        else if (_visibleToUser && _isInitialized)
        {
            AppsCheckNotifications(true);
            
            // ? FIX: Sicherstellen dass RecyclerView sichtbar ist wenn bereits Daten geladen sind
            if (!wasVisible)
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_view is null) return;

                    var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingApps);
                    if (loadingView is { })
                    {
                        loadingView.Visibility = ViewStates.Gone;
                    }

                    var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewApps);
                    if (recyclerView is { })
                    {
                        recyclerView.Visibility = ViewStates.Visible;
                    }

                    _dataAdapter?.EnsureItemsVisible();
                });
            }
        }
    }

    private void ScrollToPosition(int position)
    {
        if (_view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewApps) is { } recyclerView && position >= 0)
        {
            recyclerView.ScrollToPosition(position);
        }
    }

    private void GroupsDataBind()
    {
        if (_appGroupsInitialized || Activity is null || _view is null)
            return;

        _appGroupsInitialized = true;
        
        Activity.RunOnUiThread(() =>
        {
            if (_appGroupsAdapter is null && _view is { })
            {
                var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewAppsGroups);
                if (recyclerView is { })
                {
                    _appGroupsAdapter = new AppCategoryAlbumAdapter(Activity, _parentPage.ModuleID, recyclerView);
                    _appGroupsAdapter.ItemClick += AppGroupsOnItemClick;
                    _appGroupsAdapter.DataSet += GroupsDataSet;
                }
            }
            
            _appGroupsAdapter?.DataLoad();
        });
    }

    private void GroupsDataSet(object? sender, bool success)
    {
        if (!success && Activity is { } activity)
            _ = new Dialogs(activity).MessageBox(activity.GetString(Resource.String.AppGroupsManage),
                activity.GetString(Resource.String.AppGroupsError), activity.GetString(Resource.String.OK));
    }

    public void AppsCheckNotifications(bool immediately = false)
    {
        if (_dataAdapter is null)
            return;

        if (immediately)
        {
            _dataAdapter.CheckNotificationCountChanged();
            _lastNotificationCheck = DateTime.Now;
        }
        else
        {
            var storageApps = new SimpleStorage("AppNotifications");
            if (storageApps.Get("lastChange", DateTime.MinValue) >= _lastNotificationCheck)
            {
                _dataAdapter.CheckNotificationCountChanged();
                _lastNotificationCheck = DateTime.Now;
            }
        }
    }

    public void ShowAppsWithNotificationsFilter(string notificationCategory)
    {
        try
        {
            if (_view is null || _dataAdapter is null)
                return;

            string noteCategory = notificationCategory switch
            {
                "notes" => Resources?.GetString(Resource.String.NotificationsNotes) ?? "",
                "call" => Resources?.GetString(Resource.String.NotificationsCalls) ?? "",
                "alarm" => Resources?.GetString(Resource.String.NotificationsAlarms) ?? "",
                "message" => Resources?.GetString(Resource.String.NotificationsMessages) ?? "",
                "socialmedia" => Resources?.GetString(Resource.String.NotificationsSocial) ?? "",
                "email" => Resources?.GetString(Resource.String.NotificationsEmail) ?? "",
                _ => ""
            };

            SetSearchViewSearchEvent(false);
            var searchView = _view.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps);
            var notificationString = Resources?.GetString(Resource.String.Notifications) ?? "Notifications";
            searchView?.SetQuery($"<{noteCategory} {notificationString}>", false);
            SetSearchViewSearchEvent(true);

            _appGroupsAdapter?.SetSelected("all");
            SetFavoritesMode(false);

            int delay = _isInitializing ? 500 : 0;
            _mainHandler?.PostDelayed(() =>
            {
                try
                {
                    _dataAdapter?.DataLoad(false, false, "", "", notificationCategory);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, delay);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void AppGroupsOnItemClick(object? sender, AppCategory curItem)
    {
        if (curItem is null || _view is null || _dataAdapter is null)
            return;

        SetSearchViewSearchEvent(false);

        var searchView = _view.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps);
        string query = curItem.Type == "all" ? "" : $"<{curItem.Description}>";
        searchView?.SetQuery(query, false);
        
        SetSearchViewSearchEvent(true);

        SetFavoritesMode(false);
        _dataAdapter.DataLoad(false, true, "", curItem.Type);
        BottomSheetCollapse(true);
    }

    private async Task ManageAppGroupsAsync()
    {
        if (Activity is not { } activity) return;
        try
        {
            await new AppGroupManagement(activity).ShowAsync();
        }
        catch (Exception ex)
        {
            AppLog.Swallowed(ex);
            await new Dialogs(activity).MessageBox(activity.GetString(Resource.String.AppGroupsManage),
                activity.GetString(Resource.String.AppGroupsError), activity.GetString(Resource.String.OK));
        }
    }

    private void AppFoldersChanged(object? sender, EventArgs args)
    {
        _view?.Post(() =>
        {
            if (_openFolderKey is { } key)
            {
                var folder = LoadFolder(key);
                if (folder is null)
                {
                    CloseFolder();
                    return;
                }
                SetSearchText($"<{folder.Name}>");
            }
            _dataAdapter?.RefreshFolders();
        });
    }

    private void CustomAppCategoriesChanged(object? sender, EventArgs args)
    {
        _view?.Post(() =>
        {
            if (_appGroupsAdapter is { } adapter)
                adapter.DataLoad(adapter.GetSelected());
        });
    }

    private void AppGroupsChanged(object? sender, EventArgs args)
    {
        _view?.Post(() =>
        {
            if (_view is null || _appGroupsAdapter is null || _dataAdapter is null) return;
            try
            {
                string selected = _appGroupsAdapter.GetSelected();
                bool groupIsActive = AppGroups.IsGroup(selected) && _dataAdapter.GetCurrentFilterCategory() == selected;
                var group = AppGroups.IsGroup(selected) ? AppGroups.Load().FirstOrDefault(g => g.Key == selected) : null;
                if (AppGroups.IsGroup(selected) && group is null) selected = "all";
                _appGroupsAdapter.DataLoad(selected);
                if (groupIsActive)
                {
                    SetSearchViewSearchEvent(false);
                    _view.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps)?
                        .SetQuery(group is null ? "" : $"<{group.Name}>", false);
                    SetSearchViewSearchEvent(true);
                    _dataAdapter.DataLoad(false, true, "", selected);
                }
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
                if (Activity is { } activity)
                    _ = new Dialogs(activity).MessageBox(activity.GetString(Resource.String.AppGroupsManage),
                        activity.GetString(Resource.String.AppGroupsError), activity.GetString(Resource.String.OK));
            }
        });
    }

    public void Reload()
    {
        if (Activity is null || _view is null || !_visibleToUser)
            return;

        _isInitialized = false;
        _isInitializing = false; // Force reset — explicit reload overrides any stuck state
        _lastNotificationCheck = DateTime.MinValue;

        if (!SearchReset(true))
        {
            InitData();
        }
    }

    public void Redraw(bool settingsChange = false)
    {
        if (Activity is null || _view is null)
            return;

        if (settingsChange)
        {
            _isInitialized = false;
            _isInitializing = false; // Force reset — settings change requires fresh load
            _lastNotificationCheck = DateTime.MinValue;
        }

        if (!SearchReset(true) && settingsChange)
        {
            InitData();
        }

        SetLayout();
    }

    public bool BackButtonHandle()
    {
        if (_folderMenuOpen)
        {
            FolderFabMenuShow(false);
            return true;
        }
        if (_openFolderKey is not null)
        {
            CloseFolder();
            return true;
        }
        return false;
    }

    public bool SwitchTick(bool _reverse = false) => false;

    private void AppsOnItemClick(object? sender, AppItem curItem)
    {
        if (curItem.IsFolder)
            OpenFolder(curItem);
        else
            StartApp(curItem);
    }

    private void AppsOnItemLongClick(object? sender, AppItem curItem) => MenuEditShow(true);

    private void AppsOnItemSelectionChange(object? sender, int selectedItems)
    {
        if (selectedItems == 0)
        {
            MenuEditShow(false);
        }
    }

    private void StartApp(AppItem appItem)
    {
        try
        {
            AppStart?.Invoke(this, appItem.PackageName);
            
            if (_resetSearchOnAppStart)
            {
                SearchReset(true);
            }

            _mainHandler?.PostDelayed(() =>
            {
                try
                {
                    AppsCheckNotifications(true);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, 1000);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void ShowCategorySelection(object? sender, EventArgs args)
    {
        try
        {
            if (_dataAdapter is null || Activity is null || Resources is null)
                return;

            var myItems = DataPoolApps.GetCategorySelectionBoxList(false);
            myItems.Insert(0, new SimpleSelectionBoxItem(int.MinValue,
                Resources.GetString(Resource.String.AppCategoryCreate), CustomAppCategories.NewKey,
                image: Activity.GetDrawable(Resource.Drawable.FABPlus)));
            if (_dataAdapter.ItemCountSelected() == 1)
            {
                var selectedItem = _dataAdapter.GetFirstSelectedAppItem();
                if (selectedItem is not null)
                {
                    foreach (var item in myItems.Where(item => item.Key == selectedItem.Category))
                    {
                        item.Selected = true;
                        break;
                    }
                }
            }

            var selectionBox = new SimpleSelectionBox(
                Activity, 
                Resources.GetString(Resource.String.AppGroupAssign), 
                myItems, 
                AppLayout.AppModeCurrent, 
                true);
            
            selectionBox.ItemSelected += SetCategoryForSelectedApps;
        }
        catch (Exception ex)
        {
            AppLog.Swallowed(ex);
            if (Activity is { } activity)
                _ = new Dialogs(activity).MessageBox(activity.GetString(Resource.String.AppGroupsManage),
                    activity.GetString(Resource.String.AppGroupsError), activity.GetString(Resource.String.OK));
        }
    }

    private void SetCategoryForSelectedApps(object? sender, SimpleSelectionBoxItem newCategory)
    {
        if (_dataAdapter is null) return;
        if (newCategory.Key == CustomAppCategories.NewKey)
        {
            _ = CreateAppCategoryAsync();
            return;
        }
        if (_dataAdapter.SetCategoryForSelectedApps(newCategory.Key))
        {
            _dataAdapter.DeselectAllItems();
            MenuEditShow(false);
            _appGroupsAdapter?.DataLoad(newCategory.Key);
            SetSearchViewSearchEvent(false);
            _view?.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps)?.SetQuery($"<{newCategory.Title}>", false);
            SetSearchViewSearchEvent(true);
            SetFavoritesMode(false);
            _dataAdapter.DataLoad(false, true, "", newCategory.Key);
        }
    }

    private async Task CreateAppCategoryAsync()
    {
        if (Activity is not { } activity || _dataAdapter is null) return;
        try
        {
            var dialogs = new Dialogs(activity);
            while (true)
            {
                string? input = await dialogs.InputBox(activity.GetString(Resource.String.AppCategoryCreate),
                    activity.GetString(Resource.String.AppCategoryName), "", activity.GetString(Resource.String.Save),
                    activity.GetString(Resource.String.Cancel));
                if (string.IsNullOrWhiteSpace(input)) return;
                string name = input.Trim();
                if (DataPoolApps.GetCategorySelectionBoxList().Any(item =>
                    string.Equals(item.Title.Trim(), name, StringComparison.OrdinalIgnoreCase)))
                {
                    await dialogs.MessageBox(activity.GetString(Resource.String.AppCategoryCreate),
                        activity.GetString(Resource.String.AppCategoryDuplicate), activity.GetString(Resource.String.OK));
                    continue;
                }
                var category = CustomAppCategories.Add(name);
                if (_dataAdapter.SetCategoryForSelectedApps(category.Key))
                {
                    _dataAdapter.DeselectAllItems();
                    MenuEditShow(false);
                    _appGroupsAdapter?.DataLoad(category.Key);
                    SetSearchViewSearchEvent(false);
                    _view?.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps)?.SetQuery($"<{category.Name}>", false);
                    SetSearchViewSearchEvent(true);
                    SetFavoritesMode(false);
                    _dataAdapter.DataLoad(false, true, "", category.Key);
                }
                return;
            }
        }
        catch (Exception ex)
        {
            AppLog.Swallowed(ex);
            await new Dialogs(activity).MessageBox(activity.GetString(Resource.String.AppCategoryCreate),
                activity.GetString(Resource.String.AppCategoryError), activity.GetString(Resource.String.OK));
        }
    }

    private void ShowAppSetting(object? sender, EventArgs args)
    {
        if (_dataAdapter is null)
            return;

        string packageName = _dataAdapter.GetFirstSelectedItemPackageName();
        if (!string.IsNullOrEmpty(packageName))
        {
            // NewTask: otherwise the settings page lands in the launcher's task and Home brings it back instead of the launcher.
            var intent = new Intent(
                Android.Provider.Settings.ActionApplicationDetailsSettings,
                Android.Net.Uri.Parse($"package:{packageName}"));
            intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);
            StartActivity(intent);
        }

        MenuEditShow(false);
        _dataAdapter.DeselectAllItems();
    }

    private void FavoritesSwitch(object? sender, EventArgs e)
    {
        if (_dataAdapter is null)
            return;

        bool newMode = !GetFavoritesMode();
        SetFavoritesMode(newMode);
        _dataAdapter.DataLoad(
            false, 
            true, 
            _dataAdapter.GetCurrentSearchQuery(), 
            _dataAdapter.GetCurrentFilterCategory(), 
            _dataAdapter.GetCurrentFilterNotificationCategory());
    }

    private void SetFavoritesMode(bool mode)
    {
        MySettings?.Put("ApplicationAppsFavoritesMode", mode);
        SetFavoritesButtonStyle(mode);
    }

    private bool GetFavoritesMode()
    {
        bool mode = _favoritesPrefered || (MySettings?.Get("ApplicationAppsFavoritesMode", false) ?? false);
        SetFavoritesButtonStyle(mode);
        return mode;
    }

    private void SetFavoritesButtonStyle(bool favoritesMode)
    {
        Activity?.RunOnUiThread(() =>
        {
            if (_view?.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFavorites) is not { } favButton)
                return;

            if (favoritesMode)
            {
                favButton.SetImageResource(Resource.Drawable.FavoriteOn);
                favButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorAccent);
            }
            else
            {
                favButton.SetImageResource(Resource.Drawable.FavoriteOff);
                favButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorText);
            }
        });
    }

    public bool SwitchRequest(bool _reverse = false) => false;

    public void TimerSwitchTick()
    {
        // Intentionally empty - for future use
    }

    private void MenuButtonShowHide()
    {
        if (Activity is null || _view is null || !_visibleToUser)
            return;

        Activity.RunOnUiThread(() =>
        {
            if (_view?.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsMenu) is not { } menuButton)
                return;

            bool shouldFadeOut = menuButton.Alpha == 1f && AppLayout.UserLastAction.AddMinutes(1) < DateTime.Now;
            bool shouldFadeIn = menuButton.Alpha == 0f && AppLayout.UserLastAction.AddMinutes(1) > DateTime.Now;

            if (shouldFadeOut)
            {
                using var a = ObjectAnimator.OfFloat(menuButton, "alpha", 0f);
                a?.SetDuration(1000).Start();
            }
            else if (shouldFadeIn)
            {
                using var a = ObjectAnimator.OfFloat(menuButton, "alpha", 1f);
                a?.SetDuration(1000).Start();
            }
        });
    }

    #region Menu

    private void ButtonMenuClick(object? sender, EventArgs args)
    {
        if (_menuEditVisible)
        {
            MenuEditShow(false);
            _dataAdapter?.DeselectAllItems();
        }
    }

    private void MenuEditShow(bool show)
    {
        try
        {
            if (!_menuAllowed || _view is null)
                return;

            Activity?.RunOnUiThread(() =>
            {
                try
                {
                    if (_view is null)
                        return;

                    if (show && (_dataAdapter?.ItemCountSelected() ?? 0) > 0)
                    {
                        var infoButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsInfo);
                        var groupButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsGroup);
                        var menuButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsMenu);
                        var favButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFavorites);

                        if (_folderMenuOpen) FolderFabMenuShow(false, false);
                        if (infoButton is { }) infoButton.Visibility = ViewStates.Visible;
                        if (groupButton is { }) groupButton.Visibility = ViewStates.Visible;
                        if (menuButton is { }) menuButton.Visibility = ViewStates.Visible;

                        float moveDistance = AppLayout.AppStyle!.FAButtonSize * 1.25f;
                        infoButton?.Animate()?.TranslationY(moveDistance * -2);
                        groupButton?.Animate()?.TranslationY(moveDistance * -1);
                        Launcher21.Controls.FabMenuLabels.Show(infoButton, Context?.GetString(Resource.String.FabLabelAppSettings), moveDistance * -2);
                        Launcher21.Controls.FabMenuLabels.Show(groupButton, Context?.GetString(Resource.String.FabLabelAppGroup), moveDistance * -1);

                        if (_openFolderKey is not null &&
                            _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFolderRemove) is { } removeButton)
                        {
                            removeButton.Alpha = 1f;
                            removeButton.Visibility = ViewStates.Visible;
                            removeButton.BringToFront();
                            removeButton.Animate()?.TranslationY(moveDistance * -3);
                            Launcher21.Controls.FabMenuLabels.Show(removeButton, Context?.GetString(Resource.String.AppFolderRemoveApp), moveDistance * -3);
                        }

                        if (favButton is { }) favButton.Visibility = ViewStates.Gone;
                        if (_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFolderMenu) is { } folderButton)
                            folderButton.Visibility = ViewStates.Gone;
                        _menuEditVisible = true;
                    }
                    else if (_menuEditVisible)
                    {
                        var infoButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsInfo);
                        var groupButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsGroup);
                        var menuButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsMenu);
                        var removeButton = _folderMenuOpen ? null : _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFolderRemove);

                        infoButton?.Animate()?.TranslationY(0);
                        groupButton?.Animate()?.TranslationY(0);
                        menuButton?.Animate()?.TranslationY(0);
                        removeButton?.Animate()?.TranslationY(0);
                        Launcher21.Controls.FabMenuLabels.Hide(infoButton);
                        Launcher21.Controls.FabMenuLabels.Hide(groupButton);
                        Launcher21.Controls.FabMenuLabels.Hide(removeButton);

                        _mainHandler?.PostDelayed(() =>
                        {
                            try
                            {
                                if (infoButton is { }) infoButton.Visibility = ViewStates.Gone;
                                if (groupButton is { }) groupButton.Visibility = ViewStates.Gone;
                                if (menuButton is { }) menuButton.Visibility = ViewStates.Gone;
                                if (removeButton is { } && !_menuEditVisible && !_folderMenuOpen) removeButton.Visibility = ViewStates.Gone;
                                if (!_menuEditVisible && PrimaryFab() is { } primaryButton)
                                {
                                    primaryButton.Alpha = 1f;
                                    primaryButton.Visibility = ViewStates.Visible;
                                }
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }, 500);

                        _menuEditVisible = false;
                        _dataAdapter?.DeselectAllItems();
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    #endregion

    #region Folder

    private static readonly int[] FolderFabIds =
    [
        Resource.Id.fabActionAppsFolderFavorites,
        Resource.Id.fabActionAppsFolderRename,
        Resource.Id.fabActionAppsFolderRemove,
        Resource.Id.fabActionAppsFolderDissolve,
        Resource.Id.fabActionAppsFolderMenu,
    ];

    /// <summary>Bottom-right FAB shown while no edit menu is open: folder menu inside a folder, otherwise favorites.</summary>
    private FloatingActionButton? PrimaryFab()
    {
        if (_view is null) return null;
        if (_openFolderKey is not null)
            return _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFolderMenu);
        return _menuAllowed ? _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFavorites) : null;
    }

    private void SubscribeFolderButtons(bool subscribe)
    {
        if (_view is null) return;
        (int Id, EventHandler Handler)[] buttons =
        [
            (Resource.Id.fabActionAppsFolderMenu, FolderMenuClick),
            (Resource.Id.fabActionAppsFolderClose, FolderCloseClick),
            (Resource.Id.fabActionAppsFolderFavorites, FolderFavoritesClick),
            (Resource.Id.fabActionAppsFolderRename, FolderRenameClick),
            (Resource.Id.fabActionAppsFolderRemove, FolderRemoveClick),
            (Resource.Id.fabActionAppsFolderDissolve, FolderDissolveClick),
        ];
        foreach (var (id, handler) in buttons)
        {
            if (_view.FindViewById<FloatingActionButton>(id) is not { } button) continue;
            button.Click -= handler;
            if (subscribe) button.Click += handler;
        }
    }

    private void SetSearchText(string text)
    {
        SetSearchViewSearchEvent(false);
        _view?.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps)?.SetQuery(text, false);
        SetSearchViewSearchEvent(true);
    }

    private static AppFolder? LoadFolder(string key)
    {
        try
        {
            return AppFolders.Load().FirstOrDefault(f => f.Key == key);
        }
        catch (Exception ex)
        {
            AppLog.Swallowed(ex);
            return null;
        }
    }

    private void OpenFolder(AppItem folder)
    {
        if (_view is null || _dataAdapter is null) return;

        MenuEditShow(false);
        if (_openFolderKey is null)
        {
            _folderReturnSearchText = _view.FindViewById<SearchView>(Resource.Id.searchViewBottomSheetApps)?.Query ?? string.Empty;
            _folderReturnQuery = _dataAdapter.GetCurrentSearchQuery();
            _folderReturnCategory = _dataAdapter.GetCurrentFilterCategory();
            _folderReturnNotificationCategory = _dataAdapter.GetCurrentFilterNotificationCategory();
        }

        _openFolderKey = folder.FolderKey;
        SetSearchText($"<{folder.Label}>");
        _dataAdapter.DataLoad(false, true, "", folder.FolderKey, swapWithoutDiff: true);
        ShowFolderFab(true);
    }

    private void CloseFolder()
    {
        if (_openFolderKey is null) return;

        // The folder UI (FAB, search text, padding) is reset in DataSet together with the new list, so it switches in one step.
        _folderClosing = true;
        _dataAdapter?.DataLoad(false, true, _folderReturnQuery, _folderReturnCategory, _folderReturnNotificationCategory, swapWithoutDiff: true);
    }

    /// <summary>Leaves the folder UI without reloading the list.</summary>
    private void ExitFolderState()
    {
        if (_openFolderKey is null) return;
        _openFolderKey = null;
        ShowFolderFab(false);
    }

    /// <summary>Lets the last tile row scroll above the bottom-right FAB (same space as the devices list).</summary>
    private void UpdateFabScrollSpace()
    {
        if (_view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewApps) is not { } recyclerView) return;
        bool fabAtBottom = _menuAllowed || (_openFolderKey is not null && _favoritesPrefered);
        int bottomPad = fabAtBottom ? (int)(88 * recyclerView.Resources!.DisplayMetrics!.Density) : 0;
        recyclerView.SetClipToPadding(false);
        if (recyclerView.PaddingBottom == bottomPad) return;
        recyclerView.SetPadding(recyclerView.PaddingLeft, recyclerView.PaddingTop, recyclerView.PaddingRight, bottomPad);
    }

    private void ShowFolderFab(bool show)
    {
        if (_view is null) return;
        FolderFabMenuShow(false, false);
        UpdateFabScrollSpace();

        if (_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFolderMenu) is { } folderButton)
        {
            folderButton.TranslationY = 0;
            folderButton.Alpha = 1f;
            folderButton.Visibility = show && !_menuEditVisible && !_favoritesPrefered ? ViewStates.Visible : ViewStates.Gone;
            folderButton.BringToFront();
        }

        if (_view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFolderClose) is { } closeButton)
        {
            // Without a management menu (HomeStart) the close button takes the bottom-right slot, away from the tiles' top edge.
            if (closeButton.LayoutParameters is ConstraintLayout.LayoutParams closeParams)
            {
                bool bottom = _favoritesPrefered;
                closeParams.TopToTop = bottom ? ConstraintLayout.LayoutParams.Unset : ConstraintLayout.LayoutParams.ParentId;
                closeParams.BottomToBottom = bottom ? ConstraintLayout.LayoutParams.ParentId : ConstraintLayout.LayoutParams.Unset;
                closeButton.LayoutParameters = closeParams;
            }
            AlignEmbeddedCloseButton();
            closeButton.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
            closeButton.BringToFront();
        }

        if (_menuAllowed && _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFavorites) is { } favButton)
        {
            favButton.Alpha = 1f;
            favButton.Visibility = !show && !_menuEditVisible ? ViewStates.Visible : ViewStates.Gone;
        }
    }

    private void FolderFabMenuShow(bool show, bool animate = true)
    {
        try
        {
            if (_view is null || AppLayout.AppStyle is null) return;
            _folderMenuOpen = show;

            bool favoritesMode = GetFavoritesMode();
            bool folderIsFavorite = _openFolderKey is { } openKey && LoadFolder(openKey)?.Favorite == true;
            if (show && _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFolderFavorites) is { } favoritesButton)
            {
                favoritesButton.SetImageResource(favoritesMode ? Resource.Drawable.FavoriteOn : Resource.Drawable.FavoriteOff);
                favoritesButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(
                    favoritesMode ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText);
            }

            // Order bottom to top; a fixed favorites view cannot be switched.
            (int Id, int TextId, bool Visible)[] items =
            [
                (Resource.Id.fabActionAppsFolderFavorites,
                    favoritesMode ? Resource.String.AppFolderShowAll : Resource.String.AppFolderFavoritesOnly, !_favoritesPrefered && !folderIsFavorite),
                (Resource.Id.fabActionAppsFolderRename, Resource.String.AppFolderRename, true),
                (Resource.Id.fabActionAppsFolderRemove, Resource.String.AppFolderRemoveApp, true),
                (Resource.Id.fabActionAppsFolderDissolve, Resource.String.AppFolderDissolve, true),
            ];

            float move = AppLayout.AppStyle.FAButtonSize * 1.25f;
            int slot = 0;
            foreach (var (id, textId, visible) in items)
            {
                if (_view.FindViewById<FloatingActionButton>(id) is not { } fab) continue;
                if (show && visible)
                {
                    slot++;
                    float y = -move * slot;
                    fab.Visibility = ViewStates.Visible;
                    fab.BringToFront();
                    if (animate) fab.Animate()?.TranslationY(y)?.Alpha(1f)?.SetDuration(FabMenuAnimationMs)?.Start();
                    else { fab.TranslationY = y; fab.Alpha = 1f; }
                    Launcher21.Controls.FabMenuLabels.Show(fab, Context?.GetString(textId), y, animate);
                }
                else if (animate && fab.Visibility == ViewStates.Visible)
                {
                    Launcher21.Controls.FabMenuLabels.Hide(fab);
                    var target = fab;
                    fab.Animate()?.TranslationY(0)?.Alpha(0f)?.SetDuration(FabMenuAnimationMs)
                        ?.WithEndAction(new Java.Lang.Runnable(() => { if (!_folderMenuOpen) target.Visibility = ViewStates.Gone; }))?.Start();
                }
                else
                {
                    Launcher21.Controls.FabMenuLabels.Hide(fab, false);
                    fab.TranslationY = 0;
                    fab.Visibility = ViewStates.Gone;
                }
            }
            _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionAppsFolderMenu)?.BringToFront();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void RunAfterFolderMenuClose(Action action)
    {
        FolderFabMenuShow(false);
        _view?.PostDelayed(() =>
        {
            try { action(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }, FabMenuAnimationMs + 50);
    }

    private void RunFolderAction(Func<AppFolderActions, AppFolder, Task> action)
    {
        if (Activity is not { } activity || _openFolderKey is not { } key) return;
        if (LoadFolder(key) is not { } folder)
        {
            CloseFolder();
            return;
        }
        _ = action(new AppFolderActions(activity), folder);
    }

    private void FolderMenuClick(object? sender, EventArgs args)
    {
        DisableViewPager?.Invoke(this, 1);
        FolderFabMenuShow(!_folderMenuOpen);
    }

    private void FolderCloseClick(object? sender, EventArgs args)
    {
        DisableViewPager?.Invoke(this, 1);
        CloseFolder();
    }

    private void FolderFavoritesClick(object? sender, EventArgs args) =>
        RunAfterFolderMenuClose(() => FavoritesSwitch(sender, args));

    private void FolderRenameClick(object? sender, EventArgs args) =>
        RunAfterFolderMenuClose(() => RunFolderAction((actions, folder) => actions.RenameAsync(folder)));

    private void FolderRemoveClick(object? sender, EventArgs args)
    {
        if (_menuEditVisible)
            RemoveSelectedFromFolder();
        else
            RunAfterFolderMenuClose(() => RunFolderAction((actions, folder) => actions.RemoveAppAsync(folder)));
    }

    private void RemoveSelectedFromFolder()
    {
        if (_dataAdapter is null || _openFolderKey is not { } key) return;
        var packages = _dataAdapter.GetSelectedPackages();
        MenuEditShow(false);
        if (packages.Count == 0) return;
        try
        {
            AppFolders.Remove(key, packages);
        }
        catch (Exception ex)
        {
            AppLog.Swallowed(ex);
            if (Activity is { } activity)
                _ = new Dialogs(activity).MessageBox(activity.GetString(Resource.String.AppFolderDefault),
                    activity.GetString(Resource.String.AppFolderError), activity.GetString(Resource.String.OK));
        }
    }

    private void FolderDissolveClick(object? sender, EventArgs args) =>
        RunAfterFolderMenuClose(() => RunFolderAction((actions, folder) => actions.DissolveAsync(folder)));

    #endregion
}
