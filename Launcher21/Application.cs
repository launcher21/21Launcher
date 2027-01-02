using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Tabs;
using Launcher21.Helpers;
using Launcher21.Models.Apps;
using System.Drawing;

namespace Launcher21;

public sealed class Application : AndroidX.Fragment.App.Fragment
{
    private const string ApplicationWebSitesPrefix = "ApplicationWebSites";

    public event EventHandler<string>? AppStart;
    public event EventHandler<double>? DisableViewPager;
    
    public int AppsTab { get; private set; } = -1;

    private ModuleParentPageInfo _parentPage;
    private bool _favoritesPrefered;
    private SimpleStorage _settings;
    private readonly FragmentLifecycleHelper _lifecycleHelper;
    private readonly ChildFragmentVisibilityManager _visibilityManager = new();

    private View? _view;
    private bool _viewShowTabs = true;
    private bool _visibleToUser;
    private bool _tabRecalled;

    private ApplicationApps? _apps;
    private ApplicationWeb? _webSearch;
    private readonly List<ApplicationWeb> _webFragments = [];

    /// <summary>
    /// Parameterloser Konstruktor – wird von Android bei der Fragment-Wiederherstellung benötigt.
    /// Nicht direkt verwenden; stattdessen <see cref="NewInstance"/> nutzen.
    /// </summary>
    public Application()
    {
        _parentPage = null!;
        _settings = null!;
        _lifecycleHelper = new FragmentLifecycleHelper(this, "Application");
    }

    /// <summary>
    /// Factory-Methode zur Erstellung einer <see cref="Application"/>-Instanz.
    /// </summary>
    public static Application NewInstance(ModuleParentPageInfo parentPage, bool favoritesPrefered = false)
    {
        ArgumentNullException.ThrowIfNull(parentPage);
        var fragment = new Application();
        var args = new Bundle();
        args.PutInt("PageID", parentPage.PageID);
        args.PutInt("ModuleID", parentPage.ModuleID);
        args.PutInt("PageStyle", parentPage.PageStyle);
        args.PutInt("PageModuleNum", parentPage.PageModuleNum);
        args.PutBoolean("FavoritesPrefered", favoritesPrefered);
        fragment.Arguments = args;
        return fragment;
    }

    [Obsolete("Use Application.NewInstance(parentPage) instead.")]
    public Application(ModuleParentPageInfo parentPage, bool favoritesPrefered = false)
    {
        _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
        _favoritesPrefered = favoritesPrefered;
        _settings = new SimpleStorage($"SettingsApplications{_parentPage.ModuleID}");
        _settings.Delete("LastSelectedTab");
        _lifecycleHelper = new FragmentLifecycleHelper(this, "Application");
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
            _favoritesPrefered = Arguments.GetBoolean("FavoritesPrefered", false);
            _settings = new SimpleStorage($"SettingsApplications{_parentPage.ModuleID}");
            _settings.Delete("LastSelectedTab");
        }
        else if (_parentPage is null || _settings is null)
        {
            // Fallback: Fragment was recreated by Android without a valid Arguments bundle.
            // Use safe defaults to prevent NullReferenceException on first access.
            _parentPage ??= new ModuleParentPageInfo(0, 0, 0, 0);
            _settings ??= new SimpleStorage($"SettingsApplications{_parentPage.ModuleID}");
        }

        _lifecycleHelper.ResetState();
        _visibleToUser = false;
        _viewShowTabs = true;
        _tabRecalled = false;
    }

    public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
    {
        try
        {
            _view = inflater.Inflate(Resource.Layout.Application, null);
            _tabRecalled = false;
            
            if (_view is not null)
            {
                _lifecycleHelper.AttachViewTreeObserver(
                    _view,
                    onFirstLayout: size => { SetLayout(); Init(); },
                    onLayoutChanged: size => SetLayout()
                );
            }

            return _view;
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("OnCreateView", ex);
            return null;
        }
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        
        if (!AppLayout.VideoShowingFullScreen)
        {
            _lifecycleHelper.ResetState();
        }
    }

    private void SetLayout()
    {
        if (_view?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMainApplication) is { } mainLayout)
        {
            AppLayout.AppLayoutApply(mainLayout);
        }
    }

    private void InitTabPosition()
    {
        if (!_visibleToUser || !_viewShowTabs || _view is null || _tabRecalled) return;

        var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutApplicationNavigation);
        if (tabLayout is not null)
        {
            _tabRecalled = true;
            _lifecycleHelper.RestoreTabPosition(tabLayout, _settings);
        }
    }

    private void Init()
    {
        if (_view is null || Activity is null) return;

        var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerApplication);
        if (viewPager is null) return;

        viewPager.OffscreenPageLimit = Helpers.DevicePerformance.RecommendedOffscreenPageLimit;
        viewPager.NestedScrollingEnabled = false;

        if (viewPager.Adapter is ViewPagerPageAdapter existingAdapter)
        {
            existingAdapter.RemoveAllFragments();
            viewPager.Adapter = null;
            existingAdapter.Dispose();
        }

        var adapter = new ViewPagerPageAdapter(this);
        var tabItems = new List<TabLayoutItem>();

        InitializeFragments(adapter, tabItems);

        var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutApplicationNavigation);
        if (tabLayout is not null)
        {
            _viewShowTabs = TabSettings.ShowTabs(tabItems.Count);
            
            _lifecycleHelper.SetupViewPagerWithTabs(
                viewPager,
                tabLayout,
                adapter,
                tabItems,
                _viewShowTabs,
                onPageSelected: position =>
                {
                    string fragmentName = _visibleToUser ? GetVisibleFragment() : string.Empty;
                    _visibilityManager.SetVisibleFragment(fragmentName);
                    
                    if (_visibleToUser)
                    {
                        _settings.Put("LastSelectedTab", position);
                        CheckPermissionReminder();
                    }
                }
            );
        }
    }

    private void InitializeFragments(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
    {
        var functionsList = _settings.Get("FunctionsOrder", "1,2,3").Split(',');
        
        foreach (string functionId in functionsList)
        {
            switch (functionId)
            {
                case "1" when _settings.Get("ApplicationApps", true):
                    AddAppsFragment(adapter, tabItems);
                    break;
                case "2" when _settings.Get("ApplicationWebSearch", true):
                    AddWebSearchFragment(adapter, tabItems);
                    break;
                case "3" when _settings.Get("ApplicationWebSites", true):
                    AddWebSiteFragments(adapter, tabItems);
                    break;
            }
        }
    }

    private void AddAppsFragment(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
    {
        _apps = new ApplicationApps(_parentPage, _favoritesPrefered);
        _apps.AppStart -= AppStart;
        _apps.AppStart += AppStart;
        _apps.DisableViewPager -= DisableViewPagerEvent;
        _apps.DisableViewPager += DisableViewPagerEvent;
        
        adapter.AddFragment(_apps, "ApplicationApps");
        tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Apps) ?? "Apps", "ApplicationApps"));
        AppsTab = tabItems.Count - 1;

        _visibilityManager.RegisterFragment("ApplicationApps", visible => _apps?.SetVisibleToUser(visible));
    }

    private void AddWebSearchFragment(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
    {
        string searchEngine = _settings.Get("ApplicationWebSearchEngine", "duckduck") switch
        {
            "bing" => "https://bing.com/",
            "duckduck" => "https://duckduckgo.com/",
            _ => "https://www.google.com"
        };

        _webSearch = ApplicationWeb.NewInstance(_parentPage, searchEngine, true);
        _webSearch.WebSitesReloadRequired -= ApplicationWebReloadRequired;
        _webSearch.WebSitesReloadRequired += ApplicationWebReloadRequired;
        
        adapter.AddFragment(_webSearch, "ApplicationSearch");
        tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Search) ?? "Search", "ApplicationSearch"));

        _visibilityManager.RegisterFragment("ApplicationSearch", visible => _webSearch?.SetVisibleToUser(visible));
    }

    private void AddWebSiteFragments(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
    {
        var webSites = new WebAlbum(_parentPage.ModuleID);
        _webFragments.Clear();

        for (int i = 0; i < webSites.ItemsCount; i++)
        {
            var webSite = webSites[i];
            if (webSite is null)
                continue;

            var webFragment = ApplicationWeb.NewInstance(_parentPage, webSite.PageURL, false);
            webFragment.FragmentName = $"{ApplicationWebSitesPrefix}{i}";

            webFragment.WebSitesReloadRequired -= ApplicationWebReloadRequired;
            webFragment.WebSitesReloadRequired += ApplicationWebReloadRequired;

            adapter.AddFragment(webFragment, $"{ApplicationWebSitesPrefix}{i}");
            tabItems.Add(new TabLayoutItem(tabItems.Count, webSite.Title, $"{ApplicationWebSitesPrefix}{i}"));
            _webFragments.Add(webFragment);

            string fragmentName = webFragment.FragmentName;
            _visibilityManager.RegisterFragment(fragmentName, visible => 
            {
                foreach (var frag in _webFragments)
                {
                    if (frag.FragmentName == fragmentName)
                    {
                        frag.SetVisibleToUser(visible);
                        break;
                    }
                }
            });
        }
    }

    public void SetVisibleFragment(int fragmentId)
    {
        var viewPager = _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerApplication);
        if (viewPager?.CurrentItem != fragmentId)
        {
            viewPager?.SetCurrentItem(fragmentId, false);
        }
        SetVisibleToUser(true);
    }

    public string GetVisibleFragment()
    {
        if (_view is null || !_visibleToUser) return string.Empty;

        var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerApplication);
        if (viewPager?.Adapter is not ViewPagerPageAdapter adapter) return string.Empty;
        int idx = viewPager.CurrentItem;
        return idx >= 0 && idx < adapter.AdapterFragments.Count
            ? adapter.AdapterFragments[idx].Name
            : string.Empty;
    }

    public void SetVisibleToUser(bool visible)
    {
        if (Activity is null || _view is null) return;

        Activity.RunOnUiThread(() =>
        {
            _visibleToUser = visible;
            
            if (_visibleToUser)
            {
                _visibilityManager.SetVisibleFragment(GetVisibleFragment());
                InitTabPosition();
                CheckPermissionReminder();
            }
            else
            {
                _visibilityManager.HideAll();
                _tabRecalled = false;
            }
        });
    }

    private void CheckPermissionReminder()
    {
        if (GetVisibleFragment() != "ApplicationApps") return;

        var activity = Activity as MainActivity;
        PermissionCheck.PermissionReminder.Check(activity, PermissionCheck.ReminderPermission.NotificationAccess,
            () => GetVisibleFragment() == "ApplicationApps",
            () => activity?.ReloadAfterNotificationAccessGranted());
    }

    private void ApplicationWebReloadRequired(object? sender, string newTabText)
    {
        if (_view is null) return;

        Init();
        _tabRecalled = false;
        
        if (string.IsNullOrEmpty(newTabText)) return;

        var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutApplicationNavigation);
        if (tabLayout is null) return;

        for (int i = 0; i < tabLayout.TabCount; i++)
        {
            if (tabLayout.GetTabAt(i)?.Text == newTabText)
            {
                tabLayout.SelectTab(tabLayout.GetTabAt(i));
                break;
            }
        }
    }

    public void Redraw(bool settingsChange = false)
    {
        if (_view is null) return;

        if (settingsChange)
        {
            _visibleToUser = false;
            Init();
            _tabRecalled = false;
            InitTabPosition();
            _lifecycleHelper.ResetState();
        }
        else
        {
            _apps?.Redraw(settingsChange);
            _webSearch?.Redraw(settingsChange);

            foreach (var webFragment in _webFragments)
            {
                webFragment.Redraw(settingsChange);
            }
        }
    }

    public void Reload()
    {
        _apps?.Reload();
        _webSearch?.Reload();

        foreach (var webFragment in _webFragments)
        {
            webFragment.Reload();
        }
        
        SwitchToFirstModule();
    }

    public void SwitchToFirstModule()
    {
        var viewPager = _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerApplication);
        if (viewPager?.CurrentItem > 0)
        {
            viewPager.SetCurrentItem(0, true);
        }
    }

    public bool BackButtonHandle()
    {
        if (_view is null) return false;

        var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerApplication);
        if (viewPager?.Adapter is not ViewPagerPageAdapter adapter)
            return false;

        int idx = viewPager.CurrentItem;
        if (idx < 0 || idx >= adapter.AdapterFragments.Count) return false;
        string currentFragment = adapter.AdapterFragments[idx].Name;
        bool handled = currentFragment switch
        {
            "ApplicationApps" => _apps?.BackButtonHandle() ?? false,
            "ApplicationSearch" => _webSearch?.BackButtonHandle() ?? false,
            _ when currentFragment.StartsWith(ApplicationWebSitesPrefix) => HandleWebSiteBackButton(currentFragment),
            _ => false
        };

        if (!handled && viewPager.CurrentItem > 0)
        {
            viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
            return true;
        }

        return handled;
    }

    private bool HandleWebSiteBackButton(string fragmentName)
    {
        ReadOnlySpan<char> webViewNumSpan = fragmentName.AsSpan(ApplicationWebSitesPrefix.Length);
        
        if (int.TryParse(webViewNumSpan, out int index) && index >= 0 && index < _webFragments.Count)
        {
            return _webFragments[index].BackButtonHandle();
        }

        return false;
    }

    public void AppsCheckNotifications() => _apps?.AppsCheckNotifications(true);

    public void AppsJumpToNotifications(string notificationCategory) =>
        _apps?.ShowAppsWithNotificationsFilter(notificationCategory);

    public bool SwitchModule(bool reverse = false)
    {
        if (Activity is null || _view is null || !_visibleToUser) return false;

        bool isHandled = false;
        
        Activity.RunOnUiThread(() =>
        {
            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerApplication);
            if (viewPager?.Adapter is not ViewPagerPageAdapter adapter || adapter.ItemCount <= 1)
                return;

            int currentItem = viewPager.CurrentItem;
            int newItem = reverse 
                ? (currentItem > 0 ? currentItem - 1 : -1)
                : (currentItem < adapter.ItemCount - 1 ? currentItem + 1 : -1);

            if (newItem >= 0)
            {
                viewPager.SetCurrentItem(newItem, true);
                isHandled = true;
            }
        });

        return isHandled;
    }

    public bool SwitchRequest(bool reverse = false)
    {
        if (Activity is null || _view is null || !_visibleToUser) return false;

        bool retVal = false;
        
        Activity.RunOnUiThread(() =>
        {
            string visibleFragment = GetVisibleFragment();
            retVal = visibleFragment switch
            {
                "ApplicationApps" => _apps?.SwitchRequest(reverse) ?? false,
                "ApplicationSearch" => _webSearch?.SwitchRequest(reverse) ?? false,
                _ => false
            };
        });

        return retVal;
    }

    public void TimerSwitchTick()
    {
        if (Activity is null || _view is null || !_visibleToUser) return;

        Activity.RunOnUiThread(() =>
        {
            string visibleFragment = GetVisibleFragment();
            
            switch (visibleFragment)
            {
                case "ApplicationApps":
                    _apps?.TimerSwitchTick();
                    break;
                case "ApplicationSearch":
                    _webSearch?.TimerSwitchTick();
                    break;
                default:
                    foreach (var webFragment in _webFragments)
                    {
                        if (webFragment.FragmentName == visibleFragment)
                        {
                            webFragment.TimerSwitchTick();
                            break;
                        }
                    }
                    break;
            }
        });
    }

    private void DisableViewPagerEvent(object? sender, double forSeconds)
    {
        if (_view is null) return;

        DisableViewPager?.Invoke(this, forSeconds);

        var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerApplication);
        if (viewPager is not null)
        {
            _lifecycleHelper.DisableViewPagerTemporarily(viewPager, forSeconds);
        }
    }

    // ? FIX: Add OnDestroyView to clean up resources
    public override void OnDestroyView()
    {
        try
        {
            // Unsubscribe from child fragment events
            if (_apps is not null)
            {
                _apps.AppStart -= AppStart;
                _apps.DisableViewPager -= DisableViewPagerEvent;
            }

            if (_webSearch is not null)
            {
                _webSearch.WebSitesReloadRequired -= ApplicationWebReloadRequired;
            }

            foreach (var webFragment in _webFragments)
            {
                webFragment.WebSitesReloadRequired -= ApplicationWebReloadRequired;
            }
            _webFragments.Clear();

            _visibilityManager.Clear();

            _apps = null;
            _webSearch = null;
            _view = null;
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("OnDestroyView", ex);
        }
        base.OnDestroyView();
    }

    // ? FIX: Add OnDestroy to dispose lifecycle helper
    public override void OnDestroy()
    {
        try
        {
            _lifecycleHelper.Dispose();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        base.OnDestroy();
    }
}