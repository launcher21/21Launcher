using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Tabs;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Main navigation fragment container managing Map, Route, and Tools sub-modules.
    /// </summary>
    public sealed class Navigation : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<double>? DisableViewPager;

        private ModuleParentPageInfo _parentPage;
        private SimpleStorage _settings;

        private View? _view;
        private Size _viewSize;
        private Handler? _mainHandler;

        private NavigationMap? _map;
        private NavigationRoute? _route;
        private NavigationTools? _location;

        private bool _viewIsDrawn;
        private bool _viewShowTabs = true;
        private bool _visibleToUser;
        private bool _tabRecalled;
        private bool _isDisposed;
        private PoiServiceTier _lastPoiTier = PoiServiceTier.Free;

        private ViewPagerPageChangeCallBack? _pageChangeCallback;
        private TabLayoutMediator? _tabLayoutMediator;

        public int NavigationRouteTab { get; private set; } = -1;

        /// <summary>
        /// Parameterloser Konstruktor – wird von Android bei der Fragment-Wiederherstellung benötigt.
        /// Nicht direkt verwenden; stattdessen <see cref="NewInstance"/> nutzen.
        /// </summary>
        public Navigation()
        {
            _parentPage = null!;
            _settings = null!;
        }

        /// <summary>
        /// Factory-Methode zur Erstellung einer <see cref="Navigation"/>-Instanz.
        /// </summary>
        public static Navigation NewInstance(ModuleParentPageInfo parentPage)
        {
            ArgumentNullException.ThrowIfNull(parentPage);
            var fragment = new Navigation();
            var args = new Bundle();
            args.PutInt("PageID", parentPage.PageID);
            args.PutInt("ModuleID", parentPage.ModuleID);
            args.PutInt("PageStyle", parentPage.PageStyle);
            args.PutInt("PageModuleNum", parentPage.PageModuleNum);
            fragment.Arguments = args;
            return fragment;
        }

        [Obsolete("Use Navigation.NewInstance(parentPage) instead.")]
        public Navigation(ModuleParentPageInfo parentPage)
        {
            _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
            _settings = new SimpleStorage($"SettingsNavigation{_parentPage.ModuleID}");
            _settings.Delete("LastSelectedTab");
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);

            // Restore parameters from Arguments bundle (e.g. after system-kill / rotation)
            if (Arguments is not null)
            {
                _parentPage = new ModuleParentPageInfo(
                    Arguments.GetInt("PageID"),
                    Arguments.GetInt("ModuleID"),
                    Arguments.GetInt("PageStyle"),
                    Arguments.GetInt("PageModuleNum")
                );
                _settings = new SimpleStorage($"SettingsNavigation{_parentPage.ModuleID}");
                _settings.Delete("LastSelectedTab");
            }
            else if (_parentPage is null || _settings is null)
            {
                // Fallback: Fragment was recreated by Android without a valid Arguments bundle.
                // Use safe defaults to prevent NullReferenceException on first _settings/_parentPage access.
                _parentPage ??= new ModuleParentPageInfo(0, 0, 0, 0);
                _settings ??= new SimpleStorage($"SettingsNavigation{_parentPage.ModuleID}");
            }

            ResetState();
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                _view = inflater.Inflate(Resource.Layout.Navigation, null);
                
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                InitializeMainHandler();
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
            base.OnConfigurationChanged(newConfig);
            
            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(0, 0); // Force reload
            }
        }

        public override void OnDestroy()
        {
            try
            {
                _isDisposed = true;
                // Note: CleanupResources now called in OnDestroyView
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

        // ? FIX: Add OnDestroyView to clean up ViewTreeObserver listener earlier
        public override void OnDestroyView()
        {
            try
            {
                CleanupResources();
            }
            catch (Exception ex)
            {
                LogError("OnDestroyView", ex);
            }
            base.OnDestroyView();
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
            _viewIsDrawn = false;
            _visibleToUser = false;
            _viewShowTabs = true;
            _tabRecalled = false;
            _isDisposed = false;
        }

        private void CleanupResources()
        {
            try
            {
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                if (_map is not null)
                {
                    _map.DisableViewPager -= DisableViewPagerEvent;
                }

                if (_route is not null)
                {
                    _route.NavigationMapShowRoute -= ShowRoute;
                }

                if (_pageChangeCallback is not null)
                {
                    var viewPager = _view?.FindViewById<AndroidX.ViewPager2.Widget.ViewPager2>(Resource.Id.viewpagerNavigation);
                    viewPager?.UnregisterOnPageChangeCallback(_pageChangeCallback);
                    _pageChangeCallback.PageSelected -= ViewPagerPageSelected;
                    _pageChangeCallback = null;
                }

                _tabLayoutMediator?.Detach();
                _tabLayoutMediator = null;

                _map = null;
                _route = null;
                _location = null;
                _mainHandler = null;
                _view = null;
                _viewIsDrawn = false;
                _tabRecalled = false;
            }
            catch (Exception ex)
            {
                LogError("CleanupResources", ex);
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
                    Init();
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

        private void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var mainLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMainNavigation);
                if (mainLayout is not null)
                {
                    AppLayout.AppLayoutApply(mainLayout);
                }
            }
            catch (Exception ex)
            {
                LogError("SetLayout", ex);
            }
        }

        private void InitTabPosition()
        {
            if (!_visibleToUser || !_viewShowTabs || _view is null || _tabRecalled || _isDisposed) return;

            try
            {
                var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutNavigationNavigation);
                if (tabLayout is null) return;

                _tabRecalled = true;
                int jumpPosition = _settings.Get("LastSelectedTab", 0);

                if (jumpPosition > tabLayout.TabCount - 1)
                {
                    jumpPosition = 0;
                }

                if (tabLayout.TabCount > 0)
                {
                    tabLayout.GetTabAt(jumpPosition)?.Select();
                }
            }
            catch (Exception ex)
            {
                LogError("InitTabPosition", ex);
            }
        }

        private void Init()
        {
            if (_view is null || Activity is null || _isDisposed) return;

            try
            {
                // Load persisted service tier before any navigation service is created.
                // If no tier has been saved yet, default to Standard when a HERE key is available.
                string defaultTier = NavigationSettingsDialog.GetHereApiKey().Length > 0 ? "Standard" : "Free";
                var tierValue = AppLayout.storageUserSettings?.Get("NavigationServiceTier", defaultTier) ?? defaultTier;
                // Fall back to Free if the required key is no longer available
                if (tierValue == "Standard" && NavigationSettingsDialog.GetHereApiKey().Length == 0)   tierValue = "Free";
                if (tierValue == "Premium"  && !NavigationSettingsDialog.IsGoogleMapAvailable(Activity)) tierValue = "Free";
                OverpassNearbyService.SetNominatimBaseUrl(AppLayout.storageUserSettings?.Get("NavigationNominatimUrl", "") ?? "");
                OverpassNearbyService.PreferNominatim = AppLayout.storageUserSettings?.Get("NavigationPoiPreferNominatim", false) ?? false;
                NavigationServiceFactory.PoiTier = tierValue switch
                {
                    "Standard" => PoiServiceTier.Standard,
                    "Premium" => PoiServiceTier.Premium,
                    _ => PoiServiceTier.Free
                };
                NavigationServiceFactory.DataChoice = NavigationSettingsDialog.GetDataServiceChoice();

                // When the provider tier changes, reset the saved map style to 1 (Standard)
                // so the new provider's map starts with a valid style instead of a value
                // that was meaningful only for the previous provider.
                if (NavigationServiceFactory.PoiTier != _lastPoiTier)
                {
                    _settings.Put("NavigationMapTypeDark", 1);
                    _settings.Put("NavigationMapTypeLight", 1);
                    _lastPoiTier = NavigationServiceFactory.PoiTier;
                }

                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigation);
                if (viewPager is null) return;

                viewPager.OffscreenPageLimit = Helpers.DevicePerformance.RecommendedOffscreenPageLimit;
                viewPager.NestedScrollingEnabled = false;

                _tabLayoutMediator?.Detach();
                _tabLayoutMediator?.Dispose();
                _tabLayoutMediator = null;

                if (viewPager.Adapter is ViewPagerPageAdapter existingAdapter)
                {
                    existingAdapter.RemoveAllFragments();
                    viewPager.Adapter = null;
                    existingAdapter.Dispose();
                }

                var adapter = new ViewPagerPageAdapter(this);
                var tabItems = new List<TabLayoutItem>();

                bool hasMap = false;
                int viewCount = 0;

                var functionsOrder = _settings.Get("FunctionsOrder", "1,2,3").Split(',');
                
                foreach (string function in functionsOrder)
                {
                    switch (function)
                    {
                        case "1" when _settings.Get("NavigationMap", true):
                            AddMapModule(adapter, tabItems);
                            hasMap = true;
                            viewCount++;
                            break;
                        case "2" when _settings.Get("NavigationRoute", true):
                            AddRouteModule(adapter, tabItems, hasMap);
                            viewCount++;
                            break;
                        case "3" when _settings.Get("NavigationTools", true):
                            AddToolsModule(adapter, tabItems);
                            viewCount++;
                            break;
                    }
                }

                viewPager.Adapter = adapter;
                Helpers.ViewPagerTouchGuard.Attach(viewPager);

                ConfigureTabLayout(viewPager, tabItems);
                RegisterPageChangeCallback(viewPager, viewCount);

                // Delayed layout application
                _mainHandler?.PostDelayed(() =>
                {
                    if (!_isDisposed)
                    {
                        SetLayout();
                    }
                }, 500);
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
            }
        }

        private void AddMapModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _map = new NavigationMap(_parentPage);
            _map.DisableViewPager -= DisableViewPagerEvent;
            _map.DisableViewPager += DisableViewPagerEvent;
            adapter.AddFragment(_map, "NavigationMap");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Map) ?? "Map", "NavigationMap"));
        }

        private void AddRouteModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems, bool hasMap)
        {
            _route = new NavigationRoute(_parentPage, hasMap);
            _route.NavigationMapShowRoute -= ShowRoute;
            _route.NavigationMapShowRoute += ShowRoute;
            adapter.AddFragment(_route, "NavigationRoute");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Route) ?? "Route", "NavigationRoute"));
            NavigationRouteTab = tabItems.Count - 1;
        }

        private void AddToolsModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _location = new NavigationTools(_parentPage);
            adapter.AddFragment(_location, "NavigationTools");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.LocationTools) ?? "Tools", "NavigationTools"));
        }

        private void ConfigureTabLayout(ViewPager2 viewPager, List<TabLayoutItem> tabItems)
        {
            if (_view is null) return;

            var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutNavigationNavigation);
            if (tabLayout is null) return;

            if (TabSettings.ShowTabs(tabItems.Count))
            {
                _viewShowTabs = true;
                _tabLayoutMediator = new TabLayoutMediator(tabLayout, viewPager, true, true,
                    new TabLayoutConfigurationStrategy(tabItems));
                _tabLayoutMediator.Attach();
                tabLayout.Visibility = ViewStates.Visible;
            }
            else
            {
                _viewShowTabs = false;
                tabLayout.Visibility = ViewStates.Gone;
            }

            TabHint.Attach(viewPager, tabItems);
        }

        private void RegisterPageChangeCallback(ViewPager2 viewPager, int pageCount)
        {
            // Deregister any previously registered callback before creating a new one
            // to prevent double-firing on subsequent Init() calls (e.g. settings redraw).
            if (_pageChangeCallback is not null)
            {
                viewPager.UnregisterOnPageChangeCallback(_pageChangeCallback);
                _pageChangeCallback.PageSelected -= ViewPagerPageSelected;
                _pageChangeCallback = null;
            }

            _pageChangeCallback = new ViewPagerPageChangeCallBack(pageCount);
            _pageChangeCallback.PageSelected += ViewPagerPageSelected;
            viewPager.RegisterOnPageChangeCallback(_pageChangeCallback);
        }

        private void ViewPagerPageSelected(object? sender, int position)
        {
            if (_isDisposed) return;

            try
            {
                if (_visibleToUser)
                {
                    SetVisibleToUserForChilds(GetVisibleFragment());
                    _settings.Put("LastSelectedTab", position);
                }
                else
                {
                    SetVisibleToUserForChilds(string.Empty);
                }
            }
            catch (Exception ex)
            {
                LogError("ViewPagerPageSelected", ex);
            }
        }

        public string GetVisibleFragment()
        {
            if (_view is null || !_visibleToUser || _isDisposed) return string.Empty;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigation);
                if (viewPager?.Adapter is not ViewPagerPageAdapter adapter)
                {
                    return string.Empty;
                }

                int index = viewPager.CurrentItem;
                if (index < 0 || index >= adapter.AdapterFragments.Count) return string.Empty;
                return adapter.AdapterFragments[index].Name;
            }
            catch (Exception ex)
            {
                LogError("GetVisibleFragment", ex);
                return string.Empty;
            }
        }

        private void SetVisibleToUserForChilds(string visibleFragment)
        {
            if (_isDisposed) return;

            try
            {
                bool isMap = visibleFragment == "NavigationMap";
                bool isRoute = visibleFragment == "NavigationRoute";
                bool isTools = visibleFragment == "NavigationTools";

                _map?.SetVisibleToUser(isMap);
                _route?.SetVisibleToUser(isRoute);
                _location?.SetVisibleToUser(isTools);
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUserForChilds", ex);
            }
        }

        public void SetVisibleFragment(int fragmentId)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigation);
                if (viewPager is not null && viewPager.CurrentItem != fragmentId)
                {
                    viewPager.SetCurrentItem(fragmentId, false);
                    SetVisibleToUser(true);
                }
            }
            catch (Exception ex)
            {
                LogError("SetVisibleFragment", ex);
            }
        }

        public void SetVisibleToUser(bool visible)
        {
            if (Activity is null || _view is null || _isDisposed) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed) return;

                    _visibleToUser = visible;

                    if (_visibleToUser)
                    {
                        CheckPermissionReminder();
                        SetVisibleToUserForChilds(GetVisibleFragment());
                        InitTabPosition();
                    }
                    else
                    {
                        SetVisibleToUserForChilds(string.Empty);
                        _tabRecalled = false;
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUser", ex);
            }
        }

        private void CheckPermissionReminder()
        {
            PermissionCheck.PermissionReminder.Check(Activity, PermissionCheck.ReminderPermission.Location,
                () => _visibleToUser && !_isDisposed,
                () =>
                {
                    DataPoolWeather.Invalidate();
                    _ = DataPoolWeather.Init(forceInit: true);

                    _map?.LocationPermissionGranted();
                    _route?.LocationPermissionGranted();
                    _location?.Reload();
                });
        }

        public void NavigationJumpToRoute(MapRouteInformations destination)
        {
            if (_route is null || _isDisposed) return;

            try
            {
                _route.SetRouteAndSearch(destination);
            }
            catch (Exception ex)
            {
                LogError("NavigationJumpToRoute", ex);
            }
        }

        private void ShowRoute(object? sender, MapRouteInformations routeInfo)
        {
            if (_view is null || _map is null || _isDisposed) return;

            try
            {
                _map.ShowRoute(routeInfo);
                
                var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutNavigationNavigation);
                tabLayout?.GetTabAt(0)?.Select();
            }
            catch (Exception ex)
            {
                LogError("ShowRoute", ex);
            }
        }

        public bool BackButtonHandle()
        {
            if (_view is null || _isDisposed) return false;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigation);
                if (viewPager?.Adapter is not ViewPagerPageAdapter adapter)
                {
                    return false;
                }

                string visibleFragment = GetVisibleFragment();
                bool result = visibleFragment switch
                {
                    "NavigationMap" => _map?.BackButtonHandle() ?? false,
                    "NavigationRoute" => _route?.BackButtonHandle() ?? false,
                    "NavigationTools" => _location?.BackButtonHandle() ?? false,
                    _ => false
                };

                if (!result && viewPager.CurrentItem > 0)
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                    result = true;
                }

                return result;
            }
            catch (Exception ex)
            {
                LogError("BackButtonHandle", ex);
                return false;
            }
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                SetLayout();
                
                if (settingsChange)
                {
                    // Init() must run first. _visibleToUser is reset AFTER InitTabPosition()
                    // because InitTabPosition() guards on _visibleToUser and would bail out early
                    // if the flag were cleared before it runs.
                    Init();
                    _tabRecalled = false;
                    InitTabPosition();
                    _visibleToUser = false;
                }
                else
                {
                    _map?.Redraw(settingsChange);
                    _route?.Redraw(settingsChange);
                    _location?.Redraw(settingsChange);
                }
            }
            catch (Exception ex)
            {
                LogError("Redraw", ex);
            }
        }

        public void Reload()
        {
            if (_isDisposed) return;

            try
            {
                _map?.Reload();
                _route?.Reload();
                _location?.Reload();
            }
            catch (Exception ex)
            {
                LogError("Reload", ex);
            }
        }

        public void SwitchToFirstModule()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigation);
                if (viewPager is not null && viewPager.CurrentItem > 0)
                {
                    viewPager.SetCurrentItem(0, true);
                }
            }
            catch (Exception ex)
            {
                LogError("SwitchToFirstModule", ex);
            }
        }

        public bool SwitchModule(bool reverse = false)
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return false;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigation);
                if (viewPager?.Adapter is not ViewPagerPageAdapter adapter || adapter.ItemCount <= 1)
                    return false;

                if (!reverse && viewPager.CurrentItem < adapter.ItemCount - 1)
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem + 1, true);
                    return true;
                }
                else if (reverse && viewPager.CurrentItem > 0)
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                LogError("SwitchModule", ex);
                return false;
            }
        }

        public bool SwitchRequest(bool reverse = false)
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return false;

            try
            {
                string visibleFragment = GetVisibleFragment();
                return visibleFragment switch
                {
                    "NavigationMap"   => _map?.SwitchRequest(reverse) ?? false,
                    "NavigationRoute" => _route?.SwitchRequest(reverse) ?? false,
                    "NavigationTools" => _location?.SwitchRequest(reverse) ?? false,
                    _ => false
                };
            }
            catch (Exception ex)
            {
                LogError("SwitchRequest", ex);
                return false;
            }
        }

        public void TimerSwitchTick()
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed) return;

                try
                {
                    string visibleFragment = GetVisibleFragment();
                    switch (visibleFragment)
                    {
                        case "NavigationMap": _map?.TimerSwitchTick(); break;
                        case "NavigationRoute": _route?.TimerSwitchTick(); break;
                        case "NavigationTools": _location?.TimerSwitchTick(); break;
                    }
                }
                catch (Exception ex)
                {
                    LogError("TimerSwitchTick", ex);
                }
            });
        }

        private void DisableViewPagerEvent(object? sender, double forSeconds)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                DisableViewPager?.Invoke(this, forSeconds);

                bool enable = forSeconds == 0;
                
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigation);
                if (viewPager is not null)
                {
                    viewPager.UserInputEnabled = enable;
                }

                if (forSeconds > 0 && _mainHandler is not null)
                {
                    _mainHandler.PostDelayed(() =>
                    {
                        if (!_isDisposed && _view is not null)
                        {
                            var vp = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigation);
                            if (vp is not null)
                            {
                                vp.UserInputEnabled = true;
                            }
                        }
                    }, (int)(forSeconds * 1000));
                }
            }
            catch (Exception ex)
            {
                LogError("DisableViewPagerEvent", ex);
            }
        }

        private void LogError(string methodName, Exception ex)
        {
        }
    }
}
