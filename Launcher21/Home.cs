using Android.Content.Res;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Tabs;
using Launcher21.Helpers;

namespace Launcher21;

public sealed class Home : AndroidX.Fragment.App.Fragment
{
    public event EventHandler<string>? AppStart;
    public event EventHandler<int>? JumpToWeather;
    public event EventHandler<DateTime>? JumpToCalendar;
        public event EventHandler<string>? JumpToAppsWithNotifications;
    public event EventHandler<double>? DisableViewPager;

    private ModuleParentPageInfo _parentPage = default!;
    private SimpleStorage _settings = default!;
    private FragmentLifecycleHelper _lifecycleHelper = default!;
    private readonly ChildFragmentVisibilityManager _visibilityManager = new();
    private readonly object _reloadLock = new();
    
    private View? _view;
    private bool _viewShowTabs = true;
    private bool _visibleToUser;
    private bool _isSquare;
    private bool _isInitialized;
    private bool _tabRecalled;
    private bool _isReloading;
    private DateTime _lastReloadTime = DateTime.MinValue;
   
    private HomeStart? _homeStart;
    private HomeStartSquare? _homeStartSquare;

    private const string ArgPageID        = "Home_PageID";
    private const string ArgModuleID      = "Home_ModuleID";
    private const string ArgPageStyle     = "Home_PageStyle";
    private const string ArgPageModuleNum = "Home_PageModuleNum";

    // Parameterloser Konstruktor - wird von Android für Fragment-Wiederherstellung benötigt
    public Home() { }

    public static Home NewInstance(ModuleParentPageInfo parentPage)
    {
        var fragment = new Home();

        var args = new Bundle();
        args.PutInt(ArgPageID,        parentPage.PageID);
        args.PutInt(ArgModuleID,      parentPage.ModuleID);
        args.PutInt(ArgPageStyle,     parentPage.PageStyle);
        args.PutInt(ArgPageModuleNum, parentPage.PageModuleNum);
        fragment.Arguments = args;

        return fragment;
    }

    public override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Argumente aus Bundle wiederherstellen (z. B. nach Android-Fragment-Wiederherstellung)
        var args = Arguments;
        if (args is not null)
        {
            _parentPage = new ModuleParentPageInfo(
                args.GetInt(ArgPageID),
                args.GetInt(ArgModuleID),
                args.GetInt(ArgPageStyle),
                args.GetInt(ArgPageModuleNum)
            );
            _settings = new SimpleStorage($"SettingsHome{_parentPage.ModuleID}");
        }

        _lifecycleHelper ??= new FragmentLifecycleHelper(this, "Home");

        _lifecycleHelper.ResetState();
        _visibleToUser = false;
        _isInitialized = false;
        _viewShowTabs = true;
        _tabRecalled = false;
        _isSquare = false;
    }

    public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
    {
        _view = inflater.Inflate(Resource.Layout.Home, null);
        
        if (_view is not null)
        {
            _lifecycleHelper.AttachViewTreeObserver(
                _view,
                onFirstLayout: size => 
                {
                    SetLayout();
                    if (!_isInitialized)
                    {
                        _isInitialized = true;
                        Init();
                    }
                },
                onLayoutChanged: size => SetLayout()
            );
        }

        return _view;
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        
        if (!AppLayout.VideoShowingFullScreen)
        {
            _lifecycleHelper.ResetState();
        }
    }

    // ? FIX: Add OnDestroyView to clean up resources
    public override void OnDestroyView()
    {
        try
        {
            // Unsubscribe from child fragment events
            if (_homeStart is not null)
            {
                _homeStart.JumpToWeather -= OnJumpToWeather;
                _homeStart.JumpToCalendar -= OnJumpToCalendar;
                _homeStart.JumpToAppsWithNotifications -= OnJumpToAppsWithNotifications;
                _homeStart.AppStart -= OnAppStart;
            }

            if (_homeStartSquare is not null)
            {
                _homeStartSquare.JumpToWeather -= OnJumpToWeather;
                _homeStartSquare.JumpToAppsWithNotifications -= OnJumpToAppsWithNotifications;
                _homeStartSquare.AppStart -= OnAppStart;
            }
            
            _visibilityManager.Clear();

            _homeStart = null;
            _homeStartSquare = null;
            _view = null;
            _isInitialized = false;
            _tabRecalled = false;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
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
    
    private void SetLayout()
    {
        var mainLayout = _view?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutHomeMain);
        if (mainLayout is not null)
        {
            AppLayout.AppLayoutApply(mainLayout);
        }
    }

    private void InitTabPosition()
    {
        if (!_visibleToUser || !_viewShowTabs || _view is null) return;

        var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutHomeNavigation);
        if (tabLayout is not null && !_tabRecalled)
        {
            _tabRecalled = true;
            _lifecycleHelper.RestoreTabPosition(tabLayout, _settings);
        }
    }
    
    private void Init()
    {
        if (_view is null || Activity is null) return;

        _isSquare = AppLayout.IsViewNearlySquare(_view.Width, _view.Height) || AppLayout.AppStyle!.ModuleFixedSquareFormat;

        var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerHome);
        if (viewPager is null) return;

        viewPager.OffscreenPageLimit = 1;
        viewPager.NestedScrollingEnabled = false;

        if (viewPager.Adapter is ViewPagerPageAdapter existingAdapter)
        {
            existingAdapter.RemoveAllFragments();
            viewPager.Adapter = null;
            existingAdapter.Dispose();
        }

        // The manager skips repeated names, so rebuilt children would never be told they are visible
        _visibilityManager.Clear();

        var adapter = new ViewPagerPageAdapter(this);
        var tabItems = new List<TabLayoutItem>();
        var viewCount = 0;

        var functionsList = _settings.Get("FunctionsOrder", "1,2").Split(',').ToList();
        
        foreach (var myVal in functionsList)
        {
            if (myVal != "1") continue;

            viewCount++;
            
            if (!_isSquare)
            {
                _homeStart = new HomeStart(_parentPage);
                adapter.AddFragment(_homeStart, "HomeStart");
                tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Start) ?? "Start", "HomeStart"));
                SubscribeHomeStartEvents();
                _visibilityManager.RegisterFragment("HomeStart", visible => _homeStart?.SetVisibleToUser(visible));
            }
            else
            {
                _homeStartSquare = new HomeStartSquare(_parentPage);
                adapter.AddFragment(_homeStartSquare, "HomeStartSquare");
                tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Slideshow) ?? "Slideshow", "HomeStartSquare"));
                SubscribeHomeStartSquareEvents();
                _visibilityManager.RegisterFragment("HomeStartSquare", visible => _homeStartSquare?.SetVisibleToUser(visible));
            }
        }

        var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutHomeNavigation);
        if (tabLayout is not null)
        {
            _viewShowTabs = TabSettings.ShowTabs(viewCount);
            
            _lifecycleHelper.SetupViewPagerWithTabs(
                viewPager,
                tabLayout,
                adapter,
                tabItems,
                _viewShowTabs,
                onPageSelected: position =>
                {
                    if (_visibleToUser)
                    {
                        _visibilityManager.SetVisibleFragment(GetVisibleFragment());
                        _settings.Put("LastSelectedTab", position);
                    }
                    else
                    {
                        _visibilityManager.HideAll();
                    }
                }
            );
        }

        if (_visibleToUser) _visibilityManager.SetVisibleFragment(GetVisibleFragment());
    }

    private void SubscribeHomeStartEvents()
    {
        if (_homeStart is null) return;

        _homeStart.JumpToWeather -= OnJumpToWeather;
        _homeStart.JumpToCalendar -= OnJumpToCalendar;
        _homeStart.JumpToAppsWithNotifications -= OnJumpToAppsWithNotifications;
        _homeStart.AppStart -= OnAppStart;

        _homeStart.JumpToWeather += OnJumpToWeather;
        _homeStart.JumpToCalendar += OnJumpToCalendar;
        _homeStart.JumpToAppsWithNotifications += OnJumpToAppsWithNotifications;
        _homeStart.AppStart += OnAppStart;
    }

    private void SubscribeHomeStartSquareEvents()
    {
        if (_homeStartSquare is null) return;

        _homeStartSquare.AppStart -= OnAppStart;
        _homeStartSquare.JumpToWeather -= OnJumpToWeather;
        _homeStartSquare.JumpToAppsWithNotifications -= OnJumpToAppsWithNotifications;

        _homeStartSquare.AppStart += OnAppStart;
        _homeStartSquare.JumpToWeather += OnJumpToWeather;
        _homeStartSquare.JumpToAppsWithNotifications += OnJumpToAppsWithNotifications;
    }

    public string GetVisibleFragment()
    {
        if (_view is null || !_visibleToUser) return string.Empty;

        var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerHome);
        var adapter = viewPager?.Adapter as ViewPagerPageAdapter;
        
        if (adapter is null) return string.Empty;
        int idx = viewPager!.CurrentItem;
        return idx >= 0 && idx < adapter.AdapterFragments.Count
            ? adapter.AdapterFragments[idx].Name
            : string.Empty;
    }

    public void SetVisibleToUser(bool visible)
    {
        _visibleToUser = visible;
        if (Activity is null || _view is null) return;

        Activity.RunOnUiThread(() =>
        {
            if (_visibleToUser)
            {
                _visibilityManager.SetVisibleFragment(GetVisibleFragment());
                InitTabPosition();
            }
            else
            {
                _visibilityManager.HideAll();
                _tabRecalled = false;
            }
        });
    }
    
    private void OnJumpToWeather(object? sender, int itemId) 
        => JumpToWeather?.Invoke(this, itemId);

    private void OnJumpToCalendar(object? sender, DateTime jumpDate) 
        => JumpToCalendar?.Invoke(this, jumpDate);

    private void OnJumpToAppsWithNotifications(object? sender, string noteCategory) 
        => JumpToAppsWithNotifications?.Invoke(this, noteCategory);

    private void OnAppStart(object? sender, string appInfo) 
        => AppStart?.Invoke(this, appInfo);

    public void Redraw(bool settingsChange = false)
    {
        if (_view is null) return;

        SetLayout();
        
        if (settingsChange) 
        { 
            Init();
            _tabRecalled = false;
            InitTabPosition();
        }
        else
        {
            _homeStart?.Redraw(settingsChange);
            _homeStartSquare?.Redraw(settingsChange);
        }
    }

    public async Task Reload()
    {
        lock (_reloadLock)
        {
            // ? FIX: Throttling - min 2 Sekunden zwischen Reloads
            if (_lastReloadTime.AddSeconds(2) > DateTime.Now)
            {
                return;
            }
            
            // ? FIX: Prüfen ob bereits Reload läuft
            if (_isReloading)
            {
                return;
            }
            
            _isReloading = true;
            _lastReloadTime = DateTime.Now;
        }

        try
        {
            
            // ? FIX: Run reloads in parallel with proper await (changed from 8s to 5s timeout)
            var tasks = new List<Task>();
            
            if (_homeStart is not null)
            {
                tasks.Add(_homeStart.Reload());
            }
            
            if (_homeStartSquare is not null)
            {
                tasks.Add(_homeStartSquare.Reload());
            }
            
            // Wait for all reloads to complete (with 2 second timeout)
            if (tasks.Count > 0)
            {
                var timeoutTask = Task.Delay(2000); 
                var completedTask = await Task.WhenAny(Task.WhenAll(tasks), timeoutTask);
                
                if (completedTask == timeoutTask)
                {
                }
            }
            
            SwitchToFirstModule();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        finally
        {
            // ? FIX: Verzögerte Freigabe - gib DataPools Zeit zum Abschluss
            await Task.Delay(200); // ? 200ms cooldown (reduced from 300ms)
            
            lock (_reloadLock)
            {
                _isReloading = false;
            }
        }
    }

    public bool BackButtonHandle()
    {
        if (_view is null) return false;

        var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerHome);
        var adapter = viewPager?.Adapter as ViewPagerPageAdapter;
        if (adapter is null) return false;

        var result = adapter.AdapterFragments[viewPager!.CurrentItem].Name switch
        {
            "HomeStart" => _homeStart?.BackButtonHandle() ?? false,
            "HomeStartSquare" => _homeStartSquare?.BackButtonHandle() ?? false,
            _ => false
        };

        if (!result && viewPager.CurrentItem > 0)
        {
            viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
            result = true;
        }

        return result;
    }

    public void SwitchToFirstModule()
    {
        var viewPager = _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerHome);
        if (viewPager?.CurrentItem > 0)
        {
            viewPager.SetCurrentItem(0, true);
        }
        _homeStart?.SwitchToFirstModule();
        _homeStartSquare?.SwitchToFirstModule();
    }

    public bool IsClockVisible()
    {
        if (_homeStart is null || _view is null) return false;

        var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerHome);
        var adapter = viewPager?.Adapter as ViewPagerPageAdapter;
        if (adapter is null) return false;

        return adapter.AdapterFragments[viewPager!.CurrentItem].Name switch
        {
            "HomeStart" => _homeStart.IsClockVisible(),
            "HomeStartSquare" => _homeStartSquare?.IsClockVisible() ?? false,
            _ => false
        };
    }

    public void AppsCheckNotifications()
    {
        _homeStart?.AppsCheckNotifications();
    }

    public bool SwitchModule(bool reverse = false)
    {
        if (Activity is null || _view is null || !_visibleToUser) return false;

        var isHandled = false;
        Activity.RunOnUiThread(() =>
        {
            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerHome);
            var adapter = viewPager?.Adapter as ViewPagerPageAdapter;
            if (adapter is null || adapter.ItemCount <= 1) return;

            if (!reverse)
            {
                if (viewPager?.CurrentItem < adapter.ItemCount - 1)
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem + 1, true);
                    isHandled = true;
                }
            }
            else
            {
                if (viewPager?.CurrentItem > 0)
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                    isHandled = true;
                }
            }
        });
        return isHandled;
    }

    public bool SwitchRequest(bool reverse = false)
    {
        if (Activity is null || _view is null || !_visibleToUser) return false;

        var retVal = false;
        Activity.RunOnUiThread(() =>
        {
            var visibleFragment = GetVisibleFragment();
            retVal = visibleFragment switch
            {
                "HomeStart" => _homeStart?.SwitchRequest(reverse) ?? false,
                "HomeStartSquare" => _homeStartSquare?.SwitchRequest(reverse) ?? false,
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
            var visibleFragment = GetVisibleFragment();
            switch (visibleFragment)
            {
                case "HomeStart":
                    _homeStart?.TimerSwitchTick();
                    break;
                case "HomeStartSquare":
                    _homeStartSquare?.TimerSwitchTick();
                    break;
            }
        });
    }

    private void DisableViewPagerEvent(object? sender, double forSeconds)
    {
        if (_view is null) return;

        DisableViewPager?.Invoke(this, forSeconds);

        var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerHome);
        if (viewPager is not null)
        {
            _lifecycleHelper.DisableViewPagerTemporarily(viewPager, forSeconds);
        }
    }
}
