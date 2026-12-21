using Android.Content.Res;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Tabs;
using Launcher21.Helpers;
using Launcher21.Models.Devices;

namespace Launcher21;

public sealed class Devices : AndroidX.Fragment.App.Fragment
{
    public event EventHandler<double>? DisableViewPager;

    private ModuleParentPageInfo _parentPage;
    private bool _favoritesPrefered;
    private SimpleStorage _settings;
    private readonly FragmentLifecycleHelper _lifecycleHelper;
    private readonly ChildFragmentVisibilityManager _visibilityManager = new();

    private View? _view;
    private bool _viewShowTabs = true;
    private bool _visibleToUser;
    private bool _tabRecalled;
    private bool _isDisposed;
    private volatile bool _isReloading;

    private DevicesList? _devicesLights;
    private DevicesList? _devicesSwitches; // ? CHANGED: Type
    private DevicesList? _devicesSensors; // ? CHANGED: Type
    private DevicesList? _devicesClimate; // ? NEW: Climate
    private DevicesOverview? _devicesOverview;
    private TabLayoutItem? _overviewTabItem;
    private readonly Dictionary<string, DevicesList> _devicesRooms = [];

    private const string RoomFragmentPrefix = "DevicesRoom_";
    private string _roomSignature = string.Empty;
    private bool _roomRebuildPending;

    private bool IsRoomTabMode => _settings?.Get("DevicesTabMode", 0) == 1;

    private static List<string> GetUsedRooms()
    {
        var usedRooms = DataPoolDevices.GetDevices()
            .Where(d => !string.IsNullOrEmpty(d.CustomGroupName))
            .Select(d => d.CustomGroupName!)
            .ToHashSet(StringComparer.Ordinal);
        var rooms = DataPoolDevices.CustomGroups.Where(g => usedRooms.Contains(g) && !DataPoolDevices.IsCustomGroupHidden(g)).ToList();
        if (DataPoolDevices.GetDevices().Any(d => string.IsNullOrWhiteSpace(d.CustomGroupName)))
            rooms.Add(DeviceAlbumAdapter.UnassignedRoomFilter);
        return rooms;
    }

    private void OnDevicesStructureChanged(object? sender, EventArgs e) => CheckRoomTabsChanged();
    private void OnDeviceStructureChanged(object? sender, string e) => CheckRoomTabsChanged();
    private void OnDevicesInitFinished(object? sender, DataPoolInitEventArgs e) => CheckRoomTabsChanged();

    private void CheckRoomTabsChanged()
    {
        try
        {
            if (_isDisposed || _view is null || Activity is null || !IsRoomTabMode || _roomRebuildPending) return;
            if (string.Join("\n", GetUsedRooms()) == _roomSignature) return;

            _roomRebuildPending = true;
            Activity.RunOnUiThread(() =>
            {
                _roomRebuildPending = false;
                if (_isDisposed || _view is null || !IsRoomTabMode) return;
                if (string.Join("\n", GetUsedRooms()) == _roomSignature) return;
                bool wasVisible = _visibleToUser;
                Redraw(true);
                if (!wasVisible)
                {
                    _visibleToUser = false;
                    _visibilityManager.HideAll();
                }
            });
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("CheckRoomTabsChanged", ex);
        }
    }

    /// <summary>
    /// Parameterloser Konstruktor - wird von Android bei der Fragment-Wiederherstellung benötigt.
    /// Nicht direkt verwenden; stattdessen <see cref="NewInstance"/> nutzen.
    /// </summary>
    public Devices()
    {
        _parentPage = new ModuleParentPageInfo(0, 0, 0, 0);
        _settings = new SimpleStorage("SettingsDevices0");
        _lifecycleHelper = new FragmentLifecycleHelper(this, "Devices");
    }

    /// <summary>
    /// Factory-Methode zum Erstellen eines <see cref="Devices"/>-Fragments mit den erforderlichen Parametern.
    /// </summary>
    public static Devices NewInstance(ModuleParentPageInfo parentPage, bool favoritesPrefered = false)
    {
        ArgumentNullException.ThrowIfNull(parentPage);
        var fragment = new Devices();
        var args = new Bundle();
        args.PutInt("PageID", parentPage.PageID);
        args.PutInt("ModuleID", parentPage.ModuleID);
        args.PutInt("PageStyle", parentPage.PageStyle);
        args.PutInt("PageModuleNum", parentPage.PageModuleNum);
        args.PutBoolean("FavoritesPrefered", favoritesPrefered);
        fragment.Arguments = args;
        return fragment;
    }

    public override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Parameter aus dem Arguments-Bundle wiederherstellen (z. B. nach System-Kill)
        if (Arguments is not null)
        {
            _parentPage = new ModuleParentPageInfo(
                Arguments.GetInt("PageID"),
                Arguments.GetInt("ModuleID"),
                Arguments.GetInt("PageStyle"),
                Arguments.GetInt("PageModuleNum")
            );
            _favoritesPrefered = Arguments.GetBoolean("FavoritesPrefered", false);
            _settings = new SimpleStorage($"SettingsDevices{_parentPage.ModuleID}");
            _settings.Delete("LastSelectedTab");
        }

        _lifecycleHelper.ResetState();
        _visibleToUser = false;
        _tabRecalled = false;
        _isDisposed = false;
    }

    public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
    {
        try
        {
            _view = inflater.Inflate(Resource.Layout.Devices, null);

            if (_view is not null)
            {
                DataPoolDevices.PollCycleCompleted -= OnDevicesStructureChanged;
                DataPoolDevices.PollCycleCompleted += OnDevicesStructureChanged;
                DataPoolDevices.CustomGroupsChanged -= OnDevicesStructureChanged;
                DataPoolDevices.CustomGroupsChanged += OnDevicesStructureChanged;
                DataPoolDevices.ItemsBulkUpdated -= OnDevicesStructureChanged;
                DataPoolDevices.ItemsBulkUpdated += OnDevicesStructureChanged;
                DataPoolDevices.ItemAdded -= OnDeviceStructureChanged;
                DataPoolDevices.ItemAdded += OnDeviceStructureChanged;
                DataPoolDevices.ItemRemoved -= OnDeviceStructureChanged;
                DataPoolDevices.ItemRemoved += OnDeviceStructureChanged;
                DataPoolDevices.InitFinished -= OnDevicesInitFinished;
                DataPoolDevices.InitFinished += OnDevicesInitFinished;
                Models.Devices.DeviceLocations.ActiveLocationChanged -= OnActiveLocationChanged;
                Models.Devices.DeviceLocations.ActiveLocationChanged += OnActiveLocationChanged;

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

    public override void OnDestroy()
    {
        try
        {
            _isDisposed = true;
            // Note: CleanupResources now called in OnDestroyView
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("OnDestroy", ex);
        }
        finally
        {
            _lifecycleHelper.Dispose();
            base.OnDestroy();
        }
    }

    // ? FIX: Add OnDestroyView to clean up resources earlier
    public override void OnDestroyView()
    {
        try
        {
            CleanupResources();
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("OnDestroyView", ex);
        }
        base.OnDestroyView();
    }

    private void CleanupResources()
    {
        try
        {
            DataPoolDevices.PollCycleCompleted -= OnDevicesStructureChanged;
            DataPoolDevices.CustomGroupsChanged -= OnDevicesStructureChanged;
            DataPoolDevices.ItemsBulkUpdated -= OnDevicesStructureChanged;
            DataPoolDevices.ItemAdded -= OnDeviceStructureChanged;
            DataPoolDevices.ItemRemoved -= OnDeviceStructureChanged;
            DataPoolDevices.InitFinished -= OnDevicesInitFinished;
            Models.Devices.DeviceLocations.ActiveLocationChanged -= OnActiveLocationChanged;

            if (_devicesLights is not null)
            {
                _devicesLights.DisableViewPager -= DisableViewPagerEvent;
            }

            if (_devicesSwitches is not null)
            {
                _devicesSwitches.DisableViewPager -= DisableViewPagerEvent;
            }

            // ? NEW: Cleanup sensors
            if (_devicesSensors is not null)
            {
                _devicesSensors.DisableViewPager -= DisableViewPagerEvent;
            }

            if (_devicesOverview is not null)
            {
                // No events to unsubscribe yet
            }

            foreach (var room in _devicesRooms.Values)
            {
                room.DisableViewPager -= DisableViewPagerEvent;
            }
            _devicesRooms.Clear();

            _visibilityManager.Clear();

            _devicesLights = null;
            _devicesSwitches = null;
            _devicesSensors = null;
            _devicesClimate = null;
            _devicesOverview = null;
            _view = null;
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("CleanupResources", ex);
        }
    }

    private void SetLayout()
    {
        if (_view is null || _isDisposed) return;

        try
        {
            var mainLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMainDevices);
            if (mainLayout is not null)
            {
                AppLayout.AppLayoutApply(mainLayout);
            }
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("SetLayout", ex);
        }
    }

    private void InitTabPosition()
    {
        if (!_visibleToUser || !_viewShowTabs || _view is null || _tabRecalled || _isDisposed) return;

        try
        {
            var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutDevicesNavigation);
            if (tabLayout is not null)
            {
                _tabRecalled = true;
                _lifecycleHelper.RestoreTabPosition(tabLayout, _settings);
            }
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("InitTabPosition", ex);
        }
    }

    private void Init()
    {
        if (_view is null || Activity is null || _isDisposed) return;

        try
        {
            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerDevices);
            if (viewPager is null) return;

            viewPager.OffscreenPageLimit = 1;
            viewPager.NestedScrollingEnabled = false;

            if (viewPager.Adapter is ViewPagerPageAdapter existingAdapter)
            {
                existingAdapter.RemoveAllFragments();
                viewPager.Adapter = null;
                existingAdapter.Dispose();
            }

            var adapter = new ViewPagerPageAdapter(this);
            var tabItems = new List<TabLayoutItem>();
            // ? FIX: Updated default order
            var functionsList = _settings.Get("FunctionsOrder", "1,2,3,4,5").Split(',').ToList();
            if (!functionsList.Contains("1")) functionsList.Insert(0, "1");

            foreach (var room in _devicesRooms.Values)
            {
                room.DisableViewPager -= DisableViewPagerEvent;
            }
            _devicesRooms.Clear();
            _visibilityManager.Clear();
            _devicesLights = null;
            _devicesSwitches = null;
            _devicesSensors = null;
            _devicesClimate = null;
            _devicesOverview = null;

            if (_settings.Get("DevicesTabMode", 0) == 1)
            {
                if (_settings.Get("DevicesOverview", true))
                {
                    AddDevicesOverviewModule(adapter, tabItems);
                }
                var usedRooms = GetUsedRooms();
                _roomSignature = string.Join("\n", usedRooms);
                foreach (string room in usedRooms)
                {
                    AddDevicesRoomModule(adapter, tabItems, room);
                }
                functionsList.Clear();
            }

            foreach (string function in functionsList)
            {
                if (function == "1" && _settings.Get("DevicesOverview", true))
                {
                    AddDevicesOverviewModule(adapter, tabItems);
                }
                if (function == "2" && _settings.Get("DevicesLights", true))
                {
                    AddDevicesLightsModule(adapter, tabItems);
                }
                if (function == "3" && _settings.Get("DevicesSwitches", true))
                {
                    AddDevicesSwitchesModule(adapter, tabItems);
                }
                if (function == "4" && _settings.Get("DevicesClimate", true))
                {
                    AddDevicesClimateModule(adapter, tabItems);
                }
                if (function == "5" && _settings.Get("DevicesSensors", true))
                {
                    AddDevicesSensorsModule(adapter, tabItems);
                }
            }

            var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutDevicesNavigation);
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

            _lifecycleHelper.PostDelayed(SetLayout, 500);
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("Init", ex);
        }
    }

    private void AddDevicesLightsModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
    {
        _devicesLights = new DevicesList(_parentPage, DevicesView.Lights, _favoritesPrefered); // ? CHANGED: Constructor
        _devicesLights.DisableViewPager -= DisableViewPagerEvent;
        _devicesLights.DisableViewPager += DisableViewPagerEvent;
        
        adapter.AddFragment(_devicesLights, "DevicesLights");
        tabItems.Add(new TabLayoutItem(
            tabItems.Count, 
            Resources?.GetString(Resource.String.Lights) ?? "Lights", 
            "DevicesLights"
        ));

        _visibilityManager.RegisterFragment("DevicesLights", visible => _devicesLights?.SetVisibleToUser(visible));
    }

    private void AddDevicesSwitchesModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
    {
        _devicesSwitches = new DevicesList(_parentPage, DevicesView.Switches, _favoritesPrefered); // ? CHANGED: Constructor
        _devicesSwitches.DisableViewPager -= DisableViewPagerEvent;
        _devicesSwitches.DisableViewPager += DisableViewPagerEvent;
        
        adapter.AddFragment(_devicesSwitches, "DevicesSwitches");
        tabItems.Add(new TabLayoutItem(
            tabItems.Count, 
            Resources?.GetString(Resource.String.Switches) ?? "Switches", 
            "DevicesSwitches"
        ));

        _visibilityManager.RegisterFragment("DevicesSwitches", visible => _devicesSwitches?.SetVisibleToUser(visible));
    }

    // ? NEW: Add sensors module
    private void AddDevicesSensorsModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
    {
        _devicesSensors = new DevicesList(_parentPage, DevicesView.Sensors, _favoritesPrefered); // ? CHANGED: Constructor
        _devicesSensors.DisableViewPager -= DisableViewPagerEvent;
        _devicesSensors.DisableViewPager += DisableViewPagerEvent;
        
        adapter.AddFragment(_devicesSensors, "DevicesSensors");
        tabItems.Add(new TabLayoutItem(
            tabItems.Count, 
            Resources?.GetString(Resource.String.Sensors) ?? "Sensors", 
            "DevicesSensors"
        ));

        _visibilityManager.RegisterFragment("DevicesSensors", visible => _devicesSensors?.SetVisibleToUser(visible));
    }

    // ? NEW: Add climate module
    private void AddDevicesClimateModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
    {
        _devicesClimate = new DevicesList(_parentPage, DevicesView.Climate, _favoritesPrefered); 
        _devicesClimate.DisableViewPager -= DisableViewPagerEvent;
        _devicesClimate.DisableViewPager += DisableViewPagerEvent;
        
        adapter.AddFragment(_devicesClimate, "DevicesClimate");
        tabItems.Add(new TabLayoutItem(
            tabItems.Count, 
            Resources?.GetString(Resource.String.Climate) ?? "Climate", 
            "DevicesClimate"
        ));

        _visibilityManager.RegisterFragment("DevicesClimate", visible => _devicesClimate?.SetVisibleToUser(visible));
    }

    private void AddDevicesRoomModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems, string room)
    {
        string name = RoomFragmentPrefix + room;
        if (_devicesRooms.ContainsKey(name)) return;

        var roomList = new DevicesList(_parentPage, DevicesView.Lights, _favoritesPrefered)
        {
            GroupFilter = room
        };
        roomList.DisableViewPager += DisableViewPagerEvent;
        _devicesRooms[name] = roomList;

        adapter.AddFragment(roomList, name);
        string title = room == DeviceAlbumAdapter.UnassignedRoomFilter
            ? Resources?.GetString(Resource.String.DevicesUnassigned) ?? "Nicht zugeordnet"
            : room;
        tabItems.Add(new TabLayoutItem(tabItems.Count, title, name));

        _visibilityManager.RegisterFragment(name, visible => roomList.SetVisibleToUser(visible));
    }

    private void AddDevicesOverviewModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
    {
        _devicesOverview = new DevicesOverview(_parentPage);
        
        adapter.AddFragment(_devicesOverview, "DevicesOverview");
        _overviewTabItem = new TabLayoutItem(tabItems.Count, GetOverviewTabTitle(), "DevicesOverview");
        tabItems.Add(_overviewTabItem);

        _visibilityManager.RegisterFragment("DevicesOverview", visible =>
        {
            _devicesOverview?.SetVisibleToUser(visible);
            if (visible) UpdateOverviewTabTitle();
        });
    }

    private string GetOverviewTabTitle()
    {
        string name = Models.Devices.DeviceLocations.ActiveLocation.Name;
        return string.IsNullOrWhiteSpace(name)
            ? Resources?.GetString(Resource.String.Overview) ?? "Overview"
            : name;
    }

    private void OnActiveLocationChanged(object? sender, string locationId)
    {
        Activity?.RunOnUiThread(UpdateOverviewTabTitle);
    }

    private void UpdateOverviewTabTitle()
    {
        try
        {
            if (_view is null || _isDisposed || _overviewTabItem is null) return;

            _overviewTabItem.Title = GetOverviewTabTitle();
            var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutDevicesNavigation);
            tabLayout?.GetTabAt(_overviewTabItem.Position)?.SetText(_overviewTabItem.Title);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public string GetVisibleFragment()
    {
        if (_view is null || !_visibleToUser || _isDisposed) return string.Empty;

        try
        {
            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerDevices);
            if (viewPager?.Adapter is not ViewPagerPageAdapter adapter)
            {
                return string.Empty;
            }

            int idx = viewPager.CurrentItem;
            return idx >= 0 && idx < adapter.AdapterFragments.Count
                ? adapter.AdapterFragments[idx].Name
                : string.Empty;
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("GetVisibleFragment", ex);
            return string.Empty;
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
                
                // ? IMPROVED: Mehr Debug-Logs
                
                // ? Informiere DataPoolDevices Über Visibility-Änderung
                DataPoolDevices.SetDevicesPageVisible(visible);

                if (_visibleToUser)
                {
                    SetLayout();
                    _visibilityManager.SetVisibleFragment(GetVisibleFragment());
                    InitTabPosition();
                    CheckRoomTabsChanged();
                    
                    // ? IMPROVED: Only init if not already initialized, no automatic discovery
                    // Discovery is now only triggered manually via the search button
                    if (!DataPoolDevices.IsInitialized)
                    {
                        TaskTracker.RunAsync(() => DataPoolDevices.Init(forceInit: false), "DevicesPageVisible.Init");
                    }
                    else
                    {
                    }
                }
                else
                {
                    _visibilityManager.HideAll();
                    _tabRecalled = false;
                }
            });
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("SetVisibleToUser", ex);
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
                _visibleToUser = false;
                Init();
                _tabRecalled = false;

                // Restore visibility after re-initialization so child fragments
                // (e.g. DevicesOverview) receive SetVisibleToUser(true) and can
                // reload floor plans changed in settings.
                _visibleToUser = true;
                _visibilityManager.SetVisibleFragment(GetVisibleFragment());
                InitTabPosition();
            }
            else
            {
                _devicesOverview?.RequestStatusTileRefresh();
                _devicesLights?.Redraw(settingsChange);
                _devicesSwitches?.Redraw(settingsChange);
                _devicesSensors?.Redraw(settingsChange);
                _devicesClimate?.Redraw(settingsChange);
                foreach (var room in _devicesRooms.Values) room.Redraw(settingsChange);
            }
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("Redraw", ex);
        }
    }

    public void Reload()
    {
        if (_isDisposed) return;

        // ? FIX: Reentrancy guard - prevent overlapping fire-and-forget reload tasks
        // that flood the UI thread with adapter events and cause ANR/freeze
        if (_isReloading) return;
        _isReloading = true;

        try
        {
            // ? CRITICAL: Reload devices from storage ONCE before reloading tabs
            // This ensures all tabs work with the same device data after SSID changes
            TaskTracker.RunAsync(async () =>
            {
                try
                {
                    // Check current WLAN and reload devices from persistent storage
                    await DataPoolDevices.ReloadDevicesFromStorage();

                    // Trigger status polling to refresh device states
                    await DataPoolDevices.PollAllDevices(force: true);

                    // Now reload all tabs on UI thread
                    Activity?.RunOnUiThread(() =>
                    {
                        try
                        {
                            _devicesOverview?.Reload();
                            _devicesLights?.Reload();
                            _devicesSwitches?.Reload();
                            _devicesSensors?.Reload();
                            _devicesClimate?.Reload();
                            foreach (var room in _devicesRooms.Values) room.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
                catch (Exception)
                {
                    // Fallback: Still reload tabs even if storage reload fails
                    Activity?.RunOnUiThread(() =>
                    {
                        _devicesOverview?.Reload();
                        _devicesLights?.Reload();
                        _devicesSwitches?.Reload();
                        _devicesSensors?.Reload();
                        _devicesClimate?.Reload();
                        foreach (var room in _devicesRooms.Values) room.Reload();
                    });
                }
                finally
                {
                    _isReloading = false;
                }
            }, "Devices.Reload");
        }
        catch (Exception ex)
        {
            _isReloading = false;
            _lifecycleHelper.LogError("Reload", ex);
        }
    }

    public void SwitchToFirstModule()
    {
        if (_view is null || _isDisposed) return;

        try
        {
            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerDevices);
            if (viewPager is not null && viewPager.CurrentItem > 0)
            {
                viewPager.SetCurrentItem(0, true);
            }
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("SwitchToFirstModule", ex);
        }
    }

    public bool BackButtonHandle()
    {
        if (_view is null || _isDisposed) return false;

        try
        {
            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerDevices);
            if (viewPager?.Adapter is not ViewPagerPageAdapter adapter)
            {
                return false;
            }

            string currentFragment = GetVisibleFragment();
            bool result = (currentFragment == "DevicesLights" && (_devicesLights?.BackButtonHandle() ?? false)) ||
                          (currentFragment == "DevicesSwitches" && (_devicesSwitches?.BackButtonHandle() ?? false)) ||
                          (currentFragment == "DevicesSensors" && (_devicesSensors?.BackButtonHandle() ?? false)) || // ? NEW
                          (currentFragment == "DevicesClimate" && (_devicesClimate?.BackButtonHandle() ?? false)) || // ? NEW
                          (_devicesRooms.TryGetValue(currentFragment, out var roomList) && roomList.BackButtonHandle());

            if (!result && viewPager.CurrentItem > 0)
            {
                viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                result = true;
            }

            var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutDevicesNavigation);
            if (tabLayout is not null)
            {
                tabLayout.Visibility = ViewStates.Visible;
            }

            return result;
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("BackButtonHandle", ex);
            return false;
        }
    }

    public bool SwitchModule(bool reverse = false)
    {
        if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return false;

        bool isHandled = false;
        
        Activity.RunOnUiThread(() =>
        {
            if (_isDisposed || _view is null) return;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerDevices);
                if (viewPager?.Adapter is not ViewPagerPageAdapter adapter || adapter.ItemCount <= 1)
                {
                    return;
                }

                if (!reverse && viewPager.CurrentItem < adapter.ItemCount - 1)
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem + 1, true);
                    isHandled = true;
                }
                else if (reverse && viewPager.CurrentItem > 0)
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                    isHandled = true;
                }
            }
            catch (Exception ex)
            {
                _lifecycleHelper.LogError("SwitchModule", ex);
            }
        });

        return isHandled;
    }

    public bool SwitchRequest(bool reverse = false) => false;

    public void TimerSwitchTick()
    {
        if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return;

        Activity.RunOnUiThread(() =>
        {
            if (_isDisposed) return;

            try
            {
                string visibleFragment = GetVisibleFragment();
                if (visibleFragment == "DevicesLights")
                {
                    _devicesLights?.TimerSwitchTick();
                }
                // ? NEW: Add switches support
                else if (visibleFragment == "DevicesSwitches")
                {
                    _devicesSwitches?.TimerSwitchTick();
                }
                // ? NEW: Add sensors support
                else if (visibleFragment == "DevicesSensors")
                {
                    _devicesSensors?.TimerSwitchTick();
                }
                // ? NEW: Add climate support
                else if (visibleFragment == "DevicesClimate")
                {
                    _devicesClimate?.TimerSwitchTick();
                }
                else if (_devicesRooms.TryGetValue(visibleFragment, out var roomList))
                {
                    roomList.TimerSwitchTick();
                }
            }
            catch (Exception ex)
            {
                _lifecycleHelper.LogError("TimerSwitchTick", ex);
            }
        });
    }

    private void DisableViewPagerEvent(object? sender, double forSeconds)
    {
        if (_view is null || _isDisposed) return;

        try
        {
            DisableViewPager?.Invoke(this, forSeconds);

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerDevices);
            if (viewPager is not null)
            {
                _lifecycleHelper.DisableViewPagerTemporarily(viewPager, forSeconds);
            }
        }
        catch (Exception ex)
        {
            _lifecycleHelper.LogError("DisableViewPagerEvent", ex);
        }
    }
}
