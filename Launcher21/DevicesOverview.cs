using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.FloatingActionButton;
using Launcher21.Helpers;
using Launcher21.Models.Devices;
using Microsoft.Maui.Networking;
using System.Text.Json;
using Color = Android.Graphics.Color;
using DeviceGroup = Launcher21.Models.Devices.DeviceGroup;
using Fragment = AndroidX.Fragment.App.Fragment;

namespace Launcher21
{
public sealed partial class DevicesOverview : Fragment
{
    private View? _view;
    private RecyclerView? _recyclerView;
    private LockableLinearLayoutManager? _layoutManager;
    private FloorPlanAdapter? _adapter;
    private TextView? _statusText;
    private FloatingActionButton? _fabAdd;
    private FloatingActionButton? _fabMenu;
    private FloatingActionButton? _fabAddDevice;
    private FloatingActionButton? _fabLocation;
    private FloatingActionButton? _fabConfig;
    private bool _fabMenuOpen;
    private const int FabMenuAnimationMs = 150;
    private bool _isDialogOpen;
    private SimpleStorage? _storage;
    private bool _addMode;
    private List<DeviceMapPoint> _points = new();
    private List<FloorPlanConfig> _floorPlans = new();
    private bool _isVisible;
    // Set by the visibility manager; pulse animations only run while the page is actually shown.
    private bool _visibleToUser;
    private static bool _floorPlansDirty;
    // True until the first successful poll cycle completes after app start.
    // Used to show safe defaults (closed/no motion) for Door/Window/Motion sensors
    // before real device states have been fetched.
    internal static bool IsFirstAppLoad = true;
    private AppLayout.AppModeValue? _layoutBuiltForMode;
    private string? _currentSSID;
    private string? _effectiveSSID;
    private DateTime _lastSSIDCheck = DateTime.MinValue;
    private const int SSIDRetryDelayMs = 500;
    private const int SSIDRetryCount = 3;
    
    // Periodic polling timer
    private System.Timers.Timer? _refreshTimer;
    private const int RefreshIntervalMs = 5000;

    private void ApplyPointOptions()
    {
        Settings.LocationOverviewOptions.Current = Settings.LocationOverviewOptions.Load(_storage);
        if (_refreshTimer != null) _refreshTimer.Interval = Settings.LocationOverviewOptions.Current.RefreshMs;
    }
    
    // Throttle for individual ItemUpdated events (avoids 20 UI updates per poll cycle)
    private DateTime _lastColorUpdate = DateTime.MinValue;
    private const int MinColorUpdateIntervalMs = 500;

    private readonly ModuleParentPageInfo? _parentPage;
    private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;

    internal ModuleParentPageInfo? ParentPage => _parentPage;
        
    public DevicesOverview() { }
        
    public DevicesOverview(ModuleParentPageInfo parentPage, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single)
        {
            _parentPage = parentPage;
            _viewFrameStyle = frameStyle;
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            try
            {
                // IMPORTANT: never block the UI thread with a SSID lookup here.
                // WifiHelper.GetCurrentSSID() registers a NetworkCallback on first
                // call which can take several seconds on a fresh install when the
                // ACCESS_FINE_LOCATION permission has not been granted yet, leading
                // to "App reagiert nicht" ANRs while the Devices module is being
                // built up by the outer ViewPager. Use the cached SSID immediately
                // (may be null on first call); the real SSID is picked up later by
                // CheckAndHandleSSIDChange in OnResume / NetworkChanged once the
                // background callback has fired.
                _currentSSID = null;
                var effectiveSSID = GetEffectiveSSID(_currentSSID);
                _effectiveSSID = effectiveSSID;
                _storage = new SimpleStorage(DeviceLocations.GetOverviewStorageName(effectiveSSID));
                LoadFloorPlans();
                LoadPoints();

                // Subscribe to connectivity changes
                Connectivity.ConnectivityChanged += OnConnectivityChanged;
                DataPoolDevices.NetworkChanged += OnNetworkChanged;
                DeviceLocations.ActiveLocationChanged += OnActiveLocationChanged;
                LocationDataChanged += OnLocationDataChanged;

                // Subscribe to poll cycle completion
                DataPoolDevices.PollCycleCompleted += OnPollCycleCompleted;
                DataPoolDevices.ItemUpdated += OnDeviceItemUpdated;
                DataPoolDevices.ItemsBulkUpdated += OnDevicesBulkUpdated;

                // Periodic polling timer - when Overview tab is visible, WE must poll
                // because DevicesList tabs are not visible and won't poll
                _refreshTimer = new System.Timers.Timer(RefreshIntervalMs);
                ApplyPointOptions();
                _refreshTimer.Elapsed += (s, e) =>
                {
                    if (!_isVisible) return;

                    PollAndUpdateColors();

                    // Also force a status tile refresh on every tick, independent of
                    // PollCycleCompleted. The poll cycle can be silently suppressed
                    // by DevicesData early-returns (UserIsInteracting auto-reset window,
                    // _pollingPaused, _pollingRunning, or "<30s since last poll"), in
                    // which case the tile never gets redrawn and appears blank after
                    // a few minutes. Refreshing from cached DataPoolDevices.GetDevices()
                    // keeps the tile visible even when polling is throttled.
                    try
                    {
                        void doRefresh()
                        {
                            try { if (_isVisible) RequestStatusTileRefresh(); }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }

                        if (Activity is { } act)
                        {
                            act.RunOnUiThread(doRefresh);
                        }
                        else
                        {
                            // Activity can become null while the fragment is still alive
                            // (e.g. after brief screen-off or memory pressure detaches the
                            // fragment from its host). Fall back to the MainLooper handler
                            // which is owned by the fragment and stays valid independently.
                            _statusTileRefreshHandler ??= new Android.OS.Handler(Android.OS.Looper.MainLooper!);
                            _statusTileRefreshHandler.Post(doRefresh);
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                };
                _refreshTimer.AutoReset = true;

                // Resolve the real SSID off the UI thread; if it differs from the
                // (null) value we used above, CheckAndHandleSSIDChange will swap
                // storage and reload data. This keeps fragment OnCreate fast.
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        var ssid = GetCurrentSSID();
                        if (!string.IsNullOrEmpty(ssid) && Activity is { } act)
                        {
                            act.RunOnUiThread(() =>
                            {
                                try { CheckAndHandleSSIDChange(); }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            });
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        public override void OnResume()
        {
            base.OnResume();
            _isVisible = true;
            UpdateAnimationState();

            // Check if SSID changed (with retry for wake-up scenarios)
            CheckAndHandleSSIDChange();

            // Trigger poll + update on resume
            PollAndUpdateColors();

            // Start refresh timer when visible
            if (_refreshTimer != null && !_refreshTimer.Enabled)
            {
                _refreshTimer.Start();
            }
        }

        public override void OnPause()
        {
            base.OnPause();
            _isVisible = false;
            UpdateAnimationState();

            // Stop refresh timer when not visible
            if (_refreshTimer != null && _refreshTimer.Enabled)
            {
                _refreshTimer.Stop();
            }
        }

        public override void OnHiddenChanged(bool hidden)
        {
            base.OnHiddenChanged(hidden);
            if (!hidden)
            {
                _isVisible = true;
                if (_refreshTimer != null && !_refreshTimer.Enabled)
                    _refreshTimer.Start();
                RequestStatusTileRefresh();
            }
            else
            {
                _isVisible = false;
                if (_refreshTimer != null && _refreshTimer.Enabled)
                    _refreshTimer.Stop();
            }
            UpdateAnimationState();
        }

        /// <summary>
        /// Pulse/radar animators call into managed code on every frame; keep them running only
        /// while this page is resumed and actually shown (ViewPager2 keeps offscreen pages alive).
        /// </summary>
        private void UpdateAnimationState()
        {
            try { _adapter?.SetAnimationsPaused(!_visibleToUser || !IsResumed || IsHidden); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        public override void OnDestroy()
        {
            try
            {
                // Unsubscribe from connectivity changes
                Connectivity.ConnectivityChanged -= OnConnectivityChanged;
                DataPoolDevices.NetworkChanged -= OnNetworkChanged;
                DeviceLocations.ActiveLocationChanged -= OnActiveLocationChanged;
                LocationDataChanged -= OnLocationDataChanged;

                // Unsubscribe from poll cycle events
                DataPoolDevices.PollCycleCompleted -= OnPollCycleCompleted;
                DataPoolDevices.ItemUpdated -= OnDeviceItemUpdated;
                DataPoolDevices.ItemsBulkUpdated -= OnDevicesBulkUpdated;
                
                // ? FIX: Stop and dispose refresh timer
                if (_refreshTimer != null)
                {
                    _refreshTimer.Stop();
                    _refreshTimer.Dispose();
                    _refreshTimer = null;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            base.OnDestroy();
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                _view = inflater.Inflate(Resource.Layout.DevicesOverview, container, false);
                
                if (_view is not null && Context != null)
                {
                    // Apply AppLayout styling
                    if (_view is ViewGroup viewGroup)
                    {
                        AppLayout.AppLayoutApply(viewGroup);
                    }
                    
                    // Set transparent background
                    _view.SetBackgroundColor(Color.Transparent);
                    
                    _recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewDevicesOverview);
                    _statusText = _view.FindViewById<TextView>(Resource.Id.textViewDevicesOverviewStatus);
                    _fabAdd = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceOverviewAdd);
                    _fabMenu = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceOverviewMenu);
                    _fabAddDevice = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceOverviewAddDevice);
                    _fabLocation = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceOverviewLocation);
                    _fabConfig = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceOverviewConfig);

                    if (_recyclerView != null)
                    {
                        // Set transparent background on RecyclerView
                        _recyclerView.SetBackgroundColor(Color.Transparent);
                        
                        // Setup RecyclerView with custom LayoutManager that can disable scrolling
                        _layoutManager = new LockableLinearLayoutManager(Context, LinearLayoutManager.Vertical, false);
                        _recyclerView.SetLayoutManager(_layoutManager);
                        
                        var snapHelper = new PagerSnapHelper();
                        snapHelper.AttachToRecyclerView(_recyclerView);
                        
                        // Wait for layout to be complete before setting up adapter
                        _recyclerView.AddGlobalLayout(OnRecyclerViewGlobalLayout);
                    }

                    if (_statusText != null)
                    {
                        _statusText.Visibility = ViewStates.Gone;
                    }

                    if (_fabAdd != null) _fabAdd.Click += OnFabAddClick;
                    if (_fabAddDevice != null) _fabAddDevice.Click += OnFabAddDeviceClick;
                    if (_fabLocation != null) _fabLocation.Click += OnFabLocationClick;
                    if (_fabConfig != null) _fabConfig.Click += OnFabConfigClick;
                    if (_fabMenu != null)
                    {
                        _fabMenu.Click += OnFabMenuClick;
                        _fabMenu.Visibility = ViewStates.Visible;
                        _fabMenu.BringToFront();
                    }

                    // Create status tile overlay
                    CreateStatusTile();
                }

                return _view;
            }
            catch (Exception ex)
            {
                var tv = new TextView(Context);
                tv.Text = $"Error loading Layout: {ex.Message}\n{ex.StackTrace}";
                tv.Gravity = GravityFlags.Center;
                tv.SetTextColor(Color.Red);
                return tv;
            }
        }
        
        private bool _adapterInitialized;
        
        private void OnRecyclerViewGlobalLayout(object? sender, EventArgs e)
        {
            try
            {
                if (_recyclerView == null || Context == null || _adapterInitialized) return;
                
                // Only initialize once we have valid dimensions
                if (_recyclerView.Width <= 0 || _recyclerView.Height <= 0) return;
                
                _adapterInitialized = true;
                
                // Unsubscribe to avoid multiple calls
                _recyclerView.RemoveGlobalLayout(OnRecyclerViewGlobalLayout);
                
                // Apply module margins (like DevicesList does)
                ApplyModuleMargins();
                
                
                // Ensure we have at least one floor plan
                if (_floorPlans.Count == 0)
                {
                    _floorPlans.Add(new FloorPlanConfig { PageIndex = 0, ImageSource = "deviceoverviewhouse01" });
                }
                
                _adapter = new FloorPlanAdapter(Context, _floorPlans, _points, ChildFragmentManager);
                _adapter.SetAnimationsPaused(!_visibleToUser);
                _adapter.PointClicked += OnAdapterPointClicked;
                _adapter.PointRemoved += OnPointRemoved;
                _adapter.PointMoved += OnPointMoved;
                _adapter.DragStateChanged = (dragging) =>
                    Activity?.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (dragging) FabMenuShow(false, false);
                            if (_fabMenu != null) _fabMenu.Visibility = dragging ? ViewStates.Gone : ViewStates.Visible;
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                _recyclerView.SetAdapter(_adapter);
                if (_recyclerView.GetItemAnimator() is DefaultItemAnimator overviewAnimator)
                    overviewAnimator.SupportsChangeAnimations = false;
                UpdateEmptyHint();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void ApplyModuleMargins()
        {
            try
            {
                if (_view == null || _parentPage == null) return;

                var moduleLayout = new ModuleLayout();
                var innerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

                // Apply margins to the content (RecyclerView), not the root,
                // so the FAB positioning is not affected by module margins.
                var contentView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewDevicesOverview);
                if (contentView is not null)
                {
                    moduleLayout.SetModuleLayout(contentView, _viewFrameStyle, innerMargin);
                }

                // Apply tile shadow to root
                AppLayout.SetTileShadow(_view, _viewFrameStyle);

                // Apply AppLayout styling
                if (_view is ViewGroup viewGroup)
                {
                    AppLayout.AppLayoutApply(viewGroup);
                }

                // Apply FAB style
                foreach (var fab in new[] { _fabMenu, _fabAdd, _fabAddDevice, _fabLocation, _fabConfig })
                {
                    if (fab != null) AppLayout.SetFABStyle(fab);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnFabMenuClick(object? sender, EventArgs e)
        {
            if (_addMode)
            {
                // In add mode the main FAB acts as cancel button
                SetAddMode(false);
                return;
            }
            FabMenuShow(!_fabMenuOpen, true);
        }

        private void FabMenuShow(bool show, bool animate)
        {
            try
            {
                if (AppLayout.AppStyle == null) return;
                _fabMenuOpen = show;

                bool hasLocations = DeviceLocations.GetAll().Count > 1;
                // Order bottom to top: configuration, location, add device, add point
                var ctx = Context;
                var items = new List<(View? Fab, bool Visible, int TextId)>
                {
                    (_fabConfig, true, Resource.String.LocationConfigTitle),
                    (_fabLocation, hasLocations, Resource.String.LocationSelect),
                    (_fabAddDevice, true, Resource.String.FabLabelAddNewDevices),
                    (_fabAdd, true, Resource.String.FabLabelAddPoint),
                };

                float move = AppLayout.AppStyle.FAButtonSize * 1.25f;
                int slot = 0;
                foreach (var (fab, visible, textId) in items)
                {
                    if (fab == null) continue;
                    if (show && visible)
                    {
                        slot++;
                        float y = -move * slot;
                        fab.Visibility = ViewStates.Visible;
                        fab.BringToFront();
                        if (animate) fab.Animate()?.TranslationY(y)?.Alpha(1f)?.SetDuration(FabMenuAnimationMs)?.Start();
                        else { fab.TranslationY = y; fab.Alpha = 1f; }
                        Launcher21.Controls.FabMenuLabels.Show(fab, ctx?.GetString(textId), y, animate);
                    }
                    else if (animate && fab.Visibility == ViewStates.Visible)
                    {
                        Launcher21.Controls.FabMenuLabels.Hide(fab);
                        var target = fab;
                        fab.Animate()?.TranslationY(0)?.Alpha(0f)?.SetDuration(FabMenuAnimationMs)
                            ?.WithEndAction(new Java.Lang.Runnable(() => { if (!_fabMenuOpen) target.Visibility = ViewStates.Gone; }))?.Start();
                    }
                    else
                    {
                        Launcher21.Controls.FabMenuLabels.Hide(fab, false);
                        fab.TranslationY = 0;
                        fab.Visibility = ViewStates.Gone;
                    }
                }
                _fabMenu?.BringToFront();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void RunAfterMenuClose(Action action)
        {
            FabMenuShow(false, true);
            _view?.PostDelayed(() =>
            {
                try { action(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, FabMenuAnimationMs + 50);
        }

        private void OnFabAddDeviceClick(object? sender, EventArgs e)
        {
            RunAfterMenuClose(() =>
            {
                if (_isDialogOpen || Activity == null) return;
                _isDialogOpen = true;
                var discoveryDialog = new Launcher21.Settings.DeviceDiscoveryDialog(Activity);
                discoveryDialog.Closed += (s, a) => _isDialogOpen = false;
                discoveryDialog.DevicesFound += (s, a) =>
                {
                    if (Handle == IntPtr.Zero) return;
                    Activity?.RunOnUiThread(() =>
                    {
                        if (Handle == IntPtr.Zero) return;
                        PollAndUpdateColors();
                    });
                };
                discoveryDialog.ShowDialog();
            });
        }

        private void OnFabLocationClick(object? sender, EventArgs e)
        {
            RunAfterMenuClose(async () =>
            {
                try
                {
                    if (Context is not { } ctx) return;
                    var id = await Launcher21.Settings.DiscoveryLocationAssignment.SelectLocationAsync(ctx, ctx.GetString(Resource.String.LocationSelect));
                    if (id is not null)
                        DeviceLocations.SetActive(id);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void OnFabConfigClick(object? sender, EventArgs e)
        {
            RunAfterMenuClose(() =>
            {
                if (Context is not { } ctx) return;
                var dialog = new Settings.LocationConfigDialog(ctx)
                {
                    CleanupOrphanedPoints = CleanupOrphanedPoints
                };
                dialog.Changed += (_, _) => Activity?.RunOnUiThread(ReloadAfterLocationConfig);
                dialog.ShowDialog();
            });
        }

        private void OnFabAddClick(object? sender, EventArgs e)
        {
            FabMenuShow(false, true);
            SetAddMode(true);
        }

        private void SetAddMode(bool addMode)
        {
            _addMode = addMode;
            _adapter?.SetAddMode(_addMode);
            UpdateFabState();

            // Disable RecyclerView scrolling in add mode so touch events reach TouchImageView
            if (_layoutManager != null)
            {
                _layoutManager.IsScrollEnabled = !_addMode;
            }

            // NOTE: SetAddMode already propagates the new mode to all bound ViewHolders.
            // Calling NotifyDataSetChanged here would force a full re-bind of every page
            // (recreating all point views and infinite ObjectAnimators), which causes
            // visible frame drops ("Skipped frames" / Choreographer warnings).
        }

        private void UpdateFabState()
        {
            if (_fabMenu == null || Context == null) return;

            if (_addMode)
            {
                _fabMenu.SetImageResource(Resource.Drawable.FABClose);
                _fabMenu.SetColorFilter(Color.Red);

                if (_statusText != null)
                {
                    _statusText.Text = Context.Resources?.GetString(Resource.String.TapOnMapToAddGroup) 
                        ?? "Tippen Sie auf die Karte, um eine Gerätegruppe hinzuzufügen";

                    var bg = new GradientDrawable();
                    bg.SetCornerRadius(24 * Context.Resources!.DisplayMetrics!.Density);
                    bg.SetColor(AppLayout.AppStyle!.ColorAccent);
                    _statusText.Background = bg;
                    _statusText.SetTextColor(AppLayout.AppStyle.ColorAccentText);

                    _statusText.Visibility = ViewStates.Visible;
                    _statusText.BringToFront();
                }
            }
            else
            {
                _fabMenu.SetImageResource(Resource.Drawable.FABDotsVertical);
                _fabMenu.ClearColorFilter();
                
                if (_statusText != null)
                {
                    _statusText.Visibility = ViewStates.Gone;
                    _statusText.Background = null;
                }
            }

            var emptyText = _view?.FindViewById<TextView>(Resource.Id.textViewDevicesOverviewEmpty);
            if (emptyText != null)
            {
                emptyText.Visibility = !_addMode && _points.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
                PositionEmptyHint(emptyText);
            }
        }

        private void PositionEmptyHint(TextView emptyText)
        {
            if (emptyText.LayoutParameters is not AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams lp)
                return;

            const int unset = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.Unset;
            const int parentId = AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
            bool belowTile = _statusTileCardView is { Visibility: ViewStates.Visible } tile
                && tile.Id != View.NoId
                && _statusTileConfig?.Position is StatusTilePosition.TopLeft or StatusTilePosition.TopRight;

            if (belowTile)
            {
                lp.TopToBottom = _statusTileCardView!.Id;
                lp.BottomToBottom = unset;
                lp.TopMargin = AppLayout.DpToPixel(12);
                lp.BottomMargin = 0;
            }
            else
            {
                lp.TopToBottom = unset;
                lp.BottomToBottom = parentId;
                lp.TopMargin = 0;
                lp.BottomMargin = AppLayout.DpToPixel(72);
            }
            emptyText.LayoutParameters = lp;
        }

        private void UpdateEmptyHint()
        {
            try
            {
                _view?.Post(() =>
                {
                    try { UpdateFabState(); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnAdapterPointClicked(object? sender, (PointF point, int pageIndex) args)
        {
            if (_addMode && Context != null)
            {
                ShowPointTypeSelection(args.point, args.pageIndex);
            }
        }
        
        private void OnPointRemoved(object? sender, DeviceMapPoint point)
        {
            _points.Remove(point);
            SavePoints();
            _adapter?.UpdateData(_floorPlans, _points);
        }
        
        private void OnPointMoved(object? sender, DeviceMapPoint point)
        {
            // The point's X and Y have already been updated in the ViewHolder
            // Just save the updated positions
            SavePoints();
        }
        
        private void ShowPointTypeSelection(PointF point, int pageIndex)
        {
            if (Context == null) return;

            var entries = BuildCombinedSelectionEntries();
            if (entries.Count == 0) return;

            var items = entries
                .Select((e, i) => new SimpleSelectionBoxItem(
                    i, e.Title, i.ToString(),
                    subTitle: e.SubTitle,
                    category: e.Category,
                    image: ResolveSelectionEntryDrawable(e)))
                .ToList();

            string dialogTitle = Context.Resources?.GetString(Resource.String.SelectPointTitle) ?? "Element auswählen";
            string filterAll = Context.Resources?.GetString(Resource.String.FilterAll) ?? "Alle";
            string filterGroups = Context.Resources?.GetString(Resource.String.FilterGroups) ?? "Gruppen";
            string filterDevices = Context.Resources?.GetString(Resource.String.FilterDevices) ?? "Geräte";
            string filterSensors = Context.Resources?.GetString(Resource.String.FilterSensors) ?? "Sensoren";

            var filters = new List<(string Key, string Label)>
            {
                ("", filterAll),
                ("device", filterDevices),
                ("sensor", filterSensors),
                ("group", filterGroups),
            };

            var box = new SimpleSelectionBox(Context, dialogTitle, items,
                filterCategories: filters, defaultFilterKey: "");

            void ExitAddMode()
            {
                _addMode = false;
                _adapter?.SetAddMode(false);
                if (_layoutManager != null) _layoutManager.IsScrollEnabled = true;
                UpdateFabState();
            }

            box.ItemSelected += (s, item) =>
            {
                if (!int.TryParse(item.Key, out var idx) || idx < 0 || idx >= entries.Count) return;
                var entry = entries[idx];

                void AddWithLabel(bool showLabel, bool isPowerButton)
                {
                    if (entry.Category == "group")
                    {
                        if (!string.IsNullOrEmpty(entry.CustomGroupName))
                            AddPoint(point, DeviceGroup.Other, pageIndex, showLabel, isPowerButton, entry.CustomGroupName);
                        else if (entry.Group is { } grp)
                            AddPoint(point, grp, pageIndex, showLabel, isPowerButton);
                    }
                    else if (entry.DeviceId is { } devId && entry.PointType is { } pType)
                    {
                        AddDevicePoint(point, devId, pType, entry.SensorId ?? -1, entry.SensorType, pageIndex, showLabel);
                    }
                    ExitAddMode();
                }

                bool isGroupEntry = entry.Category == "group";
                AskShowLabel(AddWithLabel, isGroupEntry);
            };

            box.Cancelled += (s, e) => Activity?.RunOnUiThread(ExitAddMode);
        }

        private void AskShowLabel(Action<bool, bool> onAnswered, bool isGroup = false)
        {
            if (Context == null) { onAnswered(false, false); return; }

            // Global label mode "all"/"none" overrides the per-point choice, so don't ask for it
            bool askLabel = Settings.LocationOverviewOptions.Current.LabelMode == 0;
            if (!askLabel && !isGroup) { onAnswered(false, false); return; }

            if (isGroup)
            {
                // Custom dialog with two checkboxes: ShowLabel + IsPowerButton
                try
                {
                    bool showLabel = false;
                    bool isPowerButton = false;

                    string titleStr = Context.Resources?.GetString(Resource.String.ShowLabelTitle) ?? "Anzeigeoptionen";
                    string labelStr = Context.Resources?.GetString(Resource.String.ShowLabelMessage) ?? "Label anzeigen";
                    string powerStr = Context.Resources?.GetString(Resource.String.ShowAsPowerButton) ?? "Als Power-Button anzeigen";
                    string ok = Context.Resources?.GetString(Resource.String.OK) ?? "OK";
                    string cancel = Context.Resources?.GetString(Resource.String.Cancel) ?? "Abbrechen";

                    var layout = new LinearLayout(Context) { Orientation = Orientation.Vertical };
                    int pad = AppLayout.DpToPixel(16);
                    layout.SetPadding(pad, pad / 2, pad, pad / 2);

                    var cbLabel = new CheckBox(Context) { Text = labelStr };
                    cbLabel.CheckedChange += (s, e) => showLabel = e.IsChecked;
                    if (askLabel) layout.AddView(cbLabel);

                    var cbPower = new CheckBox(Context) { Text = powerStr };
                    layout.AddView(cbPower);

                    string hintStr = Context.Resources?.GetString(Resource.String.PowerButtonDoubleTapHint)
                        ?? "\U0001F446 Double-tap opens the group popup";
                    var hintView = new TextView(Context) { Text = hintStr, Visibility = ViewStates.Gone };
                    hintView.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
                    hintView.SetTextColor(Color.ParseColor("#888888"));
                    int hintPad = AppLayout.DpToPixel(4);
                    hintView.SetPadding(AppLayout.DpToPixel(32), 0, 0, hintPad);
                    layout.AddView(hintView);

                    cbPower.CheckedChange += (s, e) =>
                    {
                        isPowerButton = e.IsChecked;
                        hintView.Visibility = e.IsChecked ? ViewStates.Visible : ViewStates.Gone;
                    };

                    var builder = new Dialogs(Context).CreateStyledDialog(titleStr, out var closeButton);
                    builder.SetView(layout);
                    builder.SetPositiveButton(ok, (s, e) => onAnswered(showLabel, isPowerButton));
                    builder.SetNegativeButton(cancel, (s, e) => onAnswered(false, false));
                    builder.SetOnCancelListener(new SimpleCancelListener(() => onAnswered(false, false)));
                    var dialog = builder.Create();
                    closeButton.Click += (_, _) => dialog.Cancel();
                    dialog.Show();
                    AppLayout.SetPopUpLayout(dialog, AppDimension.PopUpDialogSize.NoSize);
                    cbLabel.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
                    cbPower.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
                }
                catch
                {
                    onAnswered(false, false);
                }
                return;
            }

            string title = Context.Resources?.GetString(Resource.String.ShowLabelTitle) ?? "Label anzeigen?";
            string message = Context.Resources?.GetString(Resource.String.ShowLabelMessage) ?? "Soll neben dem Punkt ein kleines Label mit dem Namen angezeigt werden?";
            string yes = Context.Resources?.GetString(Resource.String.Yes) ?? "Ja";
            string no = Context.Resources?.GetString(Resource.String.No) ?? "Nein";

            try
            {
                var builder = new Dialogs(Context).CreateStyledDialog(title, out var closeButton);
                builder.SetMessage(message);
                builder.SetPositiveButton(yes, (s, e) => onAnswered(true, false));
                builder.SetNegativeButton(no, (s, e) => onAnswered(false, false));
                builder.SetOnCancelListener(new SimpleCancelListener(() => onAnswered(false, false)));
                var dialog = builder.Create();
                closeButton.Click += (_, _) => dialog.Cancel();
                dialog.Show();
                AppLayout.SetPopUpLayout(dialog, AppDimension.PopUpDialogSize.NoSize);
            }
            catch
            {
                onAnswered(false, false);
            }
        }

        private sealed class SimpleCancelListener : Java.Lang.Object, Android.Content.IDialogInterfaceOnCancelListener
        {
            private readonly Action _onCancel;
            public SimpleCancelListener(Action onCancel) { _onCancel = onCancel; }
            public void OnCancel(IDialogInterface? dialog) => _onCancel();
        }

        private List<CombinedSelectionEntry> BuildCombinedSelectionEntries()
        {
            var deviceEntries = new List<CombinedSelectionEntry>();
            var sensorEntries = new List<CombinedSelectionEntry>();
            var groupEntries = new List<CombinedSelectionEntry>();

            // Devices and sensors
            var devices = DataPoolDevices.GetDevices()
                .Where(d => !d.Hide)
                .ToList();

            foreach (var d in devices)
            {
                bool isSensorCategory = string.Equals(d.Category, "sensor", StringComparison.OrdinalIgnoreCase);
                if (!isSensorCategory)
                {
                    deviceEntries.Add(new CombinedSelectionEntry
                    {
                        Category = "device",
                        Title = d.Label,
                        SubTitle = GetDeviceTypeSubTitle(d),
                        DeviceId = d.ID,
                        PointType = MapPointType.Device,
                        SensorId = -1,
                        IconRes = ResolveDeviceIconResource(d),
                    });
                }

                if (d.Type == DeviceType.Geofence)
                {
                    sensorEntries.Add(new CombinedSelectionEntry
                    {
                        Category = "sensor",
                        Title = d.Label,
                        SubTitle = GetDeviceTypeSubTitle(d),
                        DeviceId = d.ID,
                        PointType = MapPointType.Geofence,
                        SensorId = -1,
                        IconRes = Resource.Drawable.devicegeofence,
                    });
                }

                if (d.Sensors == null || d.Sensors.Count == 0) continue;

                var baseTypeCounts = d.Sensors
                    .GroupBy(s => System.Text.RegularExpressions.Regex.Replace(s.Type ?? string.Empty, @"\s*\d+\s*$", "").Trim())
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

                foreach (var sensor in d.Sensors)
                {
                    string sensorName = DataPoolDevices.GetSensorDisplayName(sensor);
                    string baseType = System.Text.RegularExpressions.Regex.Replace(sensor.Type ?? string.Empty, @"\s*\d+\s*$", "").Trim();
                    if (string.IsNullOrEmpty(sensor.UserName)
                        && baseTypeCounts.TryGetValue(baseType, out var cnt) && cnt > 1
                        && !sensorName.EndsWith($" {sensor.Id}", StringComparison.Ordinal))
                    {
                        sensorName = $"{sensorName} {sensor.Id}";
                    }
                    sensorEntries.Add(new CombinedSelectionEntry
                    {
                        Category = "sensor",
                        Title = d.Label,
                        SubTitle = sensorName,
                        DeviceId = d.ID,
                        PointType = MapPointType.Sensor,
                        SensorId = sensor.Id,
                        SensorType = sensor.Type,
                        IconRes = sensor.Type == SensorTypes.Temperature
                            ? DeviceAlbumAdapter.GetTemperatureSensorIcon(sensor, sensor.Value)
                            : DeviceAlbumAdapter.GetDynamicSensorIcon(sensor.Type ?? string.Empty, sensor.Value),
                    });
                }
            }

            // Rooms/groups last
            var customGroupCounts = DataPoolDevices.Devices
                .Where(d => !string.IsNullOrEmpty(d.CustomGroupName))
                .GroupBy(d => d.CustomGroupName!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            foreach (var customGroup in DataPoolDevices.CustomGroups)
            {
                int count = customGroupCounts.GetValueOrDefault(customGroup, 0);
                string subTitle = count > 0 ? $"{count} {(count == 1 ? "Gerät" : "Geräte")}" : "";
                groupEntries.Add(new CombinedSelectionEntry
                {
                    Category = "group",
                    Title = customGroup,
                    SubTitle = subTitle,
                    CustomGroupName = customGroup,
                    Group = DeviceGroup.Other,
                    IconRes = Resource.Drawable.FABSmartHome,
                });
            }

            var cmp = StringComparer.CurrentCultureIgnoreCase;
            var entries = new List<CombinedSelectionEntry>(deviceEntries.Count + sensorEntries.Count + groupEntries.Count);
            entries.AddRange(deviceEntries.OrderBy(e => e.Title, cmp).ThenBy(e => e.SubTitle, cmp));
            entries.AddRange(sensorEntries.OrderBy(e => e.Title, cmp).ThenBy(e => e.SubTitle, cmp));
            // Rooms: first those with devices, then the rest - each block in list order
            entries.AddRange(groupEntries.OrderByDescending(e => customGroupCounts.ContainsKey(e.CustomGroupName ?? string.Empty)));
            return entries;
        }

        internal static string GetPointRoomName(DeviceMapPoint p) =>
            !string.IsNullOrEmpty(p.CustomGroupName) ? p.CustomGroupName! : DeviceGroupMapper.GetLocalizedName(p.Group);

        internal static bool IsInRoom(DeviceItem d, string room) =>
            string.Equals(d.CustomGroupName, room, StringComparison.OrdinalIgnoreCase);

        private sealed class CombinedSelectionEntry
        {
            public string Category { get; init; } = string.Empty;
            public string Title { get; init; } = string.Empty;
            public string SubTitle { get; init; } = string.Empty;
            public DeviceGroup? Group { get; init; }
            public string? CustomGroupName { get; init; }
            public string? DeviceId { get; init; }
            public MapPointType? PointType { get; init; }
            public int? SensorId { get; init; }
            public string? SensorType { get; init; }
            public int IconRes { get; init; }
            public string? SensorValue { get; init; }
        }

        private Android.Graphics.Drawables.Drawable? ResolveSelectionEntryDrawable(CombinedSelectionEntry entry)
        {
            if (Context == null) return null;
            int resId = entry.IconRes;
            if (resId == 0)
            {
                resId = entry.Category switch
                {
                    "group" => Resource.Drawable.FABSmartHome,
                    "device" => Resource.Drawable.device,
                    "sensor" => Resource.Drawable.devicegauge,
                    _ => 0,
                };
            }
            if (resId == 0) return null;
            try { return Context.GetDrawable(resId); }
            catch { return null; }
        }

        internal static int ResolveDeviceIconResource(DeviceItem d)
        {
            if (d.Type == DeviceType.Cover) return Resource.Drawable.devicecover;
            switch (d.Type)
            {
                case DeviceType.Lock: return d.On ? Resource.Drawable.devicelocklocked : Resource.Drawable.devicelockunlocked;
                case DeviceType.MediaPlayer: return Resource.Drawable.devicemediaplayer;
                case DeviceType.TV: return Resource.Drawable.FABTV;
                case DeviceType.Speaker: return Resource.Drawable.devicemediaplayer;
                case DeviceType.Geofence: return Resource.Drawable.devicegeofence;
                case DeviceType.EnergyFlow: return Resource.Drawable.deviceenergy;
                case DeviceType.EnergyConsumption: return Resource.Drawable.deviceconsumption;
                case DeviceType.Vacuum: return Resource.Drawable.devicevacuum;
                case DeviceType.LawnMower: return Resource.Drawable.devicelawnmower;
                case DeviceType.Camera: return Resource.Drawable.FABCamera;
                case DeviceType.Router: return Resource.Drawable.devicerouter;
                case DeviceType.MobileDevice: return Resource.Drawable.devicemobile;
                case DeviceType.Wallbox: return Resource.Drawable.AppCar;
                case DeviceType.SolarInverter: return Resource.Drawable.devicesolarpanel;
                case DeviceType.BatteryStorage: return Resource.Drawable.FABBattery50;
                case DeviceType.Appliance:
                case DeviceType.RemainingSensor: return Resource.Drawable.timetimer;
                case DeviceType.Valve: return Resource.Drawable.devicevalve;
                case DeviceType.WaterHeater: return Resource.Drawable.devicewaterheater;
                case DeviceType.TRV:
                case DeviceType.Climate: return Resource.Drawable.deviceradiator;
            }
            switch (DataPoolDevices.GetDeviceFunction(d))
            {
                case DeviceFunction.Fan: return Resource.Drawable.devicefan;
                case DeviceFunction.Humidifier: return Resource.Drawable.devicehumidity;
                case DeviceFunction.Scene: return Resource.Drawable.devicescene;
                case DeviceFunction.Script: return Resource.Drawable.devicescript;
                case DeviceFunction.PushButton: return Resource.Drawable.devicepushbutton;
            }
            if (d.HideBrightnessSlider && !d.HasTargetTemperature)
                return d.On ? Resource.Drawable.deviceswitchon : Resource.Drawable.deviceswitchoff;
            string cat = (d.DisplayCategory ?? d.Category ?? string.Empty).ToLowerInvariant();
            return cat switch
            {
                "light" => d.On ? Resource.Drawable.devicelighton : Resource.Drawable.devicelightoff,
                "switch" => d.On ? Resource.Drawable.deviceswitchon : Resource.Drawable.deviceswitchoff,
                "climate" => Resource.Drawable.devicethermometer,
                _ => Resource.Drawable.device,
            };
        }

        private void ShowDeviceSelection(PointF point, int pageIndex)
        {
            if (Context == null) return;
            var devices = DataPoolDevices.GetDevices()
                .Where(d => !d.Hide)
                .OrderBy(d => string.IsNullOrEmpty(d.CustomGroupName) ? 1 : 0)
                .ThenBy(d => d.CustomGroupName)
                .ThenBy(d => d.Label)
                .ToList();
            if (devices.Count == 0) return;

            // Flat list of entries: a device is added as a control tile (if not pure sensor)
            // and every sensor of any device is added as its own tile, so the user can pick
            // exactly which value should appear on the map.
            var entries = new List<(string DeviceId, int SensorId, string? SensorType, MapPointType PointType, string Title, string SubTitle)>();
            foreach (var d in devices)
            {
                bool isSensorCategory = string.Equals(d.Category, "sensor", StringComparison.OrdinalIgnoreCase);
                if (!isSensorCategory)
                {
                    entries.Add((d.ID, -1, null, MapPointType.Device, d.Label, GetDeviceTypeSubTitle(d)));
                }

                if (d.Sensors == null || d.Sensors.Count == 0) continue;

                // Disambiguate sensors that share the same base type within this device.
                var baseTypeCounts = d.Sensors
                    .GroupBy(s => System.Text.RegularExpressions.Regex.Replace(s.Type ?? string.Empty, @"\s*\d+\s*$", "").Trim())
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

                foreach (var sensor in d.Sensors)
                {
                    string sensorName = DataPoolDevices.GetSensorDisplayName(sensor);
                    string baseType = System.Text.RegularExpressions.Regex.Replace(sensor.Type ?? string.Empty, @"\s*\d+\s*$", "").Trim();
                    if (string.IsNullOrEmpty(sensor.UserName)
                        && baseTypeCounts.TryGetValue(baseType, out var cnt) && cnt > 1
                        && !sensorName.EndsWith($" {sensor.Id}", StringComparison.Ordinal))
                    {
                        sensorName = $"{sensorName} {sensor.Id}";
                    }
                    entries.Add((d.ID, sensor.Id, sensor.Type, MapPointType.Sensor, d.Label, sensorName));
                }
            }
            if (entries.Count == 0) return;

            var items = entries
                .Select((e, i) => new SimpleSelectionBoxItem(i, e.Title, i.ToString(), subTitle: e.SubTitle))
                .ToList();
            string dialogTitle = Context.Resources?.GetString(Resource.String.SelectDevice) ?? "Gerät auswählen";
            var box = new SimpleSelectionBox(Context, dialogTitle, items);
            box.ItemSelected += (s, item) =>
            {
                if (!int.TryParse(item.Key, out var idx) || idx < 0 || idx >= entries.Count) return;
                var entry = entries[idx];
                AddDevicePoint(point, entry.DeviceId, entry.PointType, entry.SensorId, entry.SensorType, pageIndex);
                _addMode = false;
                _adapter?.SetAddMode(false);
                if (_layoutManager != null) _layoutManager.IsScrollEnabled = true;
                UpdateFabState();
            };
        }

        private void ShowGroupSelection(PointF point, int pageIndex)
        {
            if (Context == null) return;

            var deviceCounts = DataPoolDevices.Devices
                .Where(d => !string.IsNullOrEmpty(d.CustomGroupName))
                .GroupBy(d => d.CustomGroupName!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            int itemId = 0;
            var groups = DataPoolDevices.CustomGroups
                .OrderByDescending(g => deviceCounts.ContainsKey(g) ? 1 : 0)
                .ThenByDescending(g => deviceCounts.GetValueOrDefault(g, 0))
                .Select(g =>
                {
                    int count = deviceCounts.GetValueOrDefault(g, 0);
                    string subTitle = count > 0 ? $"{count} {(count == 1 ? "Gerät" : "Geräte")}" : "";
                    return new SimpleSelectionBoxItem(itemId++, g, g, subTitle: subTitle);
                })
                .ToList();

            string dialogTitle = Context.Resources?.GetString(Resource.String.SelectDeviceGroup) ?? "Gruppe auswählen";
            var box = new SimpleSelectionBox(Context, dialogTitle, groups);
            box.ItemSelected += (s, item) => {
                if (!string.IsNullOrEmpty(item.Key))
                {
                    AddPoint(point, DeviceGroup.Other, pageIndex, customGroupName: item.Key);

                    // Exit add mode and re-enable scrolling
                    _addMode = false;
                    _adapter?.SetAddMode(false);
                    if (_layoutManager != null)
                    {
                        _layoutManager.IsScrollEnabled = true;
                    }
                    UpdateFabState();
                }
            };
        }

        private void AddPoint(PointF point, DeviceGroup group, int pageIndex, bool showLabel = false, bool isPowerButton = false, string? customGroupName = null)
        {
            var p = new DeviceMapPoint { X = point.X, Y = point.Y, Group = group, CustomGroupName = customGroupName, PageIndex = pageIndex, ShowLabel = showLabel, IsPowerButton = isPowerButton };
            _points.Add(p);
            SavePoints();
            _adapter?.UpdateData(_floorPlans, _points);
        }

        private void AddDevicePoint(PointF point, string deviceId, MapPointType pointType, int sensorId, string? sensorType, int pageIndex, bool showLabel = false)
        {
            var p = new DeviceMapPoint
            {
                X = point.X, Y = point.Y, PageIndex = pageIndex,
                PointType = pointType, DeviceId = deviceId, SensorId = sensorId, SensorType = sensorType,
                Group = DeviceGroup.None,
                ShowLabel = showLabel
            };
            _points.Add(p);
            SavePoints();
            _adapter?.UpdateData(_floorPlans, _points);
        }

        private void LoadFloorPlans()
        {
            try
            {
                if (_storage == null) return;
                var json = _storage.Get("FloorPlans", "[]");
                
                if (!string.IsNullOrEmpty(json) && json != "[]")
                {
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    _floorPlans = JsonSerializer.Deserialize<List<FloorPlanConfig>>(json, options) ?? new();
                }
                else
                {
                    _floorPlans = new();
                }
                
            }
            catch (Exception)
            {
                _floorPlans = new();
            }
        }

        private void LoadPoints()
        {
            try
            {
                if (_storage == null) return;
                var json = _storage.Get("Points", "[]");
                
                if (!string.IsNullOrEmpty(json) && json != "[]")
                {
                    var options = new JsonSerializerOptions 
                    { 
                        PropertyNameCaseInsensitive = true,
                        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
                    };
                    
                    try
                    {
                        _points = JsonSerializer.Deserialize<List<DeviceMapPoint>>(json, options) ?? new();
                    }
                    catch (JsonException)
                    {
                        _points = new();
                    }
                }
                else
                {
                    _points = new();
                }
            }
            catch (Exception)
            {
                _points = new(); 
            }
            UpdateEmptyHint();
        }

        private void SavePoints()
        {
            if (_storage == null) return;
            
            
            var options = new JsonSerializerOptions
            {
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
            };
            var json = JsonSerializer.Serialize(_points, options);
            _storage.Put("Points", json);
            UpdateLastSSIDWithDataIfNeeded();
            UpdateEmptyHint();
        }
        
        
        public void SaveFloorPlans()
        {
            if (_storage == null) return;
            
            var json = JsonSerializer.Serialize(_floorPlans);
            _storage.Put("FloorPlans", json);
            UpdateLastSSIDWithDataIfNeeded();
        }
        
        public void UpdateFloorPlans(List<FloorPlanConfig> floorPlans)
        {
            _floorPlans = floorPlans;
            SaveFloorPlans();
            _adapter?.UpdateData(_floorPlans, _points);
        }

        /// <summary>
        /// Marks floor plan data as dirty so it will be reloaded next time the overview becomes visible.
        /// Called by SettingsDevices after saving floor plan changes.
        /// </summary>
        public static void MarkFloorPlansDirty() => _floorPlansDirty = true;

        /// <summary>
        /// Reloads floor plans and points from storage and updates the adapter.
        /// Called when the overview becomes visible so that changes made in
        /// SettingsDevices (e.g. selecting a different floor plan image) are
        /// reflected even when no devices have been added yet.
        /// </summary>
        private void ReloadFloorPlansFromStorage()
        {
            try
            {
                if (_storage == null) return;

                LoadFloorPlans();
                LoadPoints();

                // Ensure at least one floor plan exists (same default as OnRecyclerViewGlobalLayout)
                if (_floorPlans.Count == 0)
                {
                    _floorPlans.Add(new FloorPlanConfig { PageIndex = 0, ImageSource = "deviceoverviewhouse01" });
                }

                _adapter?.UpdateData(_floorPlans, _points);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Gets current SSID with retry logic for wake-up scenarios where Android 
        /// may temporarily return "unknown ssid".
        /// </summary>
        private string? GetCurrentSSIDWithRetry()
        {
            // Single-shot wrapper kept for callers in OnResume / NetworkChanged.
            // The original implementation slept up to (SSIDRetryCount-1) * SSIDRetryDelayMs
            // milliseconds on the calling thread waiting for the SSID to become
            // available. That was acceptable on a background thread but caused
            // multi-second UI thread stalls when invoked from fragment lifecycle
            // callbacks on the main thread. We now return immediately.
            return GetCurrentSSID();
        }
        
        private static string? GetCurrentSSID() => WifiHelper.GetCurrentSSID();

        private const string LastOverviewSSIDKey = "LastOverviewSSID";
        private const string LastOverviewSSIDWithDataKey = "LastOverviewSSIDWithData";

        /// <summary>
        /// Returns true if the DevicesOverview storage for the given SSID contains
        /// at least one floor plan or one device point.
        /// </summary>
        private static bool SSIDHasFloorPlanData(string ssid)
        {
            try
            {
                var s = new SimpleStorage($"DevicesOverview_{ssid}");
                var fp = s.Get("FloorPlans", "[]");
                var pts = s.Get("Points", "[]");
                return (fp != "[]" && !string.IsNullOrEmpty(fp))
                    || (pts != "[]" && !string.IsNullOrEmpty(pts));
            }
            catch { return false; }
        }

        /// <summary>
        /// Returns the SSID to use for floor plan storage.
        /// Mirrors the DevicesList fallback logic: if the current SSID has no floor plan
        /// data, the last SSID that did have data is used instead - so the overview
        /// keeps showing a useful floor plan even on unfamiliar networks.
        /// </summary>
        internal static string GetEffectiveSSID(string? currentSSID) => DeviceLocations.ActiveLocationId;

        private static string GetEffectiveSSIDLegacy(string? currentSSID)
        {
            var userSettings = new SimpleStorage("UserSettings");

            if (!string.IsNullOrEmpty(currentSSID))
            {
                // Connected to a specific network: always use exactly that SSID.
                // Never fall back to another network's floor plans while connected.
                userSettings.Put(LastOverviewSSIDKey, currentSSID);
                if (SSIDHasFloorPlanData(currentSSID))
                    userSettings.Put(LastOverviewSSIDWithDataKey, currentSSID);
                return currentSSID;
            }

            // Not connected: prefer last SSID with data, then any last-known SSID.
            var fallback = userSettings.Get(LastOverviewSSIDWithDataKey, string.Empty);
            if (!string.IsNullOrEmpty(fallback))
                return fallback;

            var bootstrappedFallback = FindSSIDWithFloorPlanDataFromDevices();
            if (!string.IsNullOrEmpty(bootstrappedFallback))
            {
                userSettings.Put(LastOverviewSSIDWithDataKey, bootstrappedFallback);
                return bootstrappedFallback;
            }

            return userSettings.Get(LastOverviewSSIDKey, string.Empty) is { Length: > 0 } v ? v : "default";
        }

        /// <summary>
        /// Scans all saved device SSIDs (via DevicesPersistence) and returns the first
        /// one that has floor plan data in DevicesOverview storage. Used as a one-time
        /// bootstrap to populate LastOverviewSSIDWithData from legacy data.
        /// </summary>
        private static string? FindSSIDWithFloorPlanDataFromDevices()
        {
            try
            {
                var deviceInfos = DevicesPersistence.LoadDeviceInfo();
                var ssids = deviceInfos
                    .Select(d => d.WifiSSID)
                    .Where(s => !string.IsNullOrEmpty(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase);

                foreach (var ssid in ssids)
                {
                    if (SSIDHasFloorPlanData(ssid!))
                        return ssid;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return null;
        }

        /// <summary>
        /// Persists the current effective SSID as the last SSID with floor plan data
        /// whenever non-empty floor plan or point data is saved. This keeps
        /// LastOverviewSSIDWithData up-to-date even when data is first created
        /// (before GetEffectiveSSID has a chance to detect it).
        /// </summary>
        private void UpdateLastSSIDWithDataIfNeeded()
        {
            if (string.IsNullOrEmpty(_effectiveSSID)) return;
            if (_floorPlans.Count > 0 || _points.Count > 0)
            {
                try { new SimpleStorage("UserSettings").Put(LastOverviewSSIDWithDataKey, _effectiveSSID); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        /// <summary>
        /// Checks for SSID change and reloads data if necessary.
        /// </summary>
        private void OnActiveLocationChanged(object? sender, string locationId)
        {
            Activity?.RunOnUiThread(() =>
            {
                _lastSSIDCheck = DateTime.MinValue;
                CheckAndHandleSSIDChange();
            });
        }

        private void CheckAndHandleSSIDChange()
        {
            try
            {
                // Throttle checks to avoid excessive calls
                if ((DateTime.Now - _lastSSIDCheck).TotalMilliseconds < 1000)
                {
                    return;
                }
                _lastSSIDCheck = DateTime.Now;
                
                _currentSSID = GetCurrentSSIDWithRetry();
                var effectiveSSID = GetEffectiveSSID(_currentSSID);
                if (_storage is not null && string.Equals(effectiveSSID, _effectiveSSID, StringComparison.Ordinal))
                {
                    return;
                }
                _effectiveSSID = effectiveSSID;
                _storage = new SimpleStorage(DeviceLocations.GetOverviewStorageName(effectiveSSID));
                LoadFloorPlans();
                LoadPoints();
                ApplyPointOptions();
                _floorPlansDirty = false;

                // Update UI on main thread
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        _adapter?.UpdateData(_floorPlans, _points);
                        RebuildStatusTile();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Handler for Connectivity.ConnectivityChanged event.
        /// </summary>
        private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
        {
            if (!_isVisible) return;
            
            
            // Check for SSID change after a short delay (to allow Android to settle)
            Task.Run(async () =>
            {
                await Task.Delay(1000); // Wait for connection to stabilize
                if (_isVisible)
                {
                    CheckAndHandleSSIDChange();
                }
            });
        }
        
        /// <summary>
        /// Handler for DataPoolDevices.NetworkChanged event.
        /// </summary>
        private void OnNetworkChanged(object? sender, string? newSSID)
        {
            if (!_isVisible) return;
            
            CheckAndHandleSSIDChange();
        }
        
        /// <summary>
        /// Reloads the DevicesOverview data and refreshes the UI.
        /// Called when user taps the Devices navigation button a second time.
        /// </summary>
        public void Reload()
        {
            try
            {
                
                // ? IMPROVED: After Devices.Reload() has reloaded storage, ensure consistency
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        // Force SSID check and data reload
                        _lastSSIDCheck = DateTime.MinValue;
                        CheckAndHandleSSIDChange();
                        
                        // ? NEW: Reload points and floor plans from storage
                        // This ensures consistency after SSID changes or device deletions
                        LoadPoints();
                        LoadFloorPlans();
                        
                        // ? NEW: Clean up orphaned points (devices that no longer exist)
                        CleanupOrphanedPoints();
                        
                        // Force adapter refresh with updated data
                        _adapter?.UpdateData(_floorPlans, _points);
                        
                        // Trigger poll to refresh device states and point colors
                        PollAndUpdateColors();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// ? NEW: Removes points that reference devices that no longer exist
        /// </summary>
        private void ReloadAfterLocationConfig()
        {
            try
            {
                _lastSSIDCheck = DateTime.MinValue;
                var effective = GetEffectiveSSID(_currentSSID);
                _effectiveSSID = effective;
                _storage = new SimpleStorage(DeviceLocations.GetOverviewStorageName(effective));
                _floorPlansDirty = false;
                ApplyPointOptions();
                ReloadFloorPlansFromStorage();
                UpdateAllPointColors();
                RebuildStatusTile();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Raised when location data was changed outside of the overview (e.g. from location management).</summary>
        internal static event EventHandler<string>? LocationDataChanged;

        internal static void NotifyLocationDataChanged(string locationId)
        {
            _floorPlansDirty = true;
            LocationDataChanged?.Invoke(null, locationId);
        }

        private void OnLocationDataChanged(object? sender, string locationId)
        {
            if (locationId != DeviceLocations.ActiveLocationId) return;
            Activity?.RunOnUiThread(ReloadAfterLocationConfig);
        }

        /// <summary>Removes device/sensor points of deleted devices in all locations.</summary>
        internal static void RemovePointsForDevices(IReadOnlyCollection<string> deviceIds)
        {
            if (deviceIds.Count == 0) return;
            try
            {
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
                };
                var ids = new HashSet<string>(deviceIds);
                foreach (var location in DeviceLocations.GetAll())
                {
                    var storage = new SimpleStorage(DeviceLocations.GetOverviewStorageName(location.Id));
                    var json = storage.Get("Points", "[]");
                    if (string.IsNullOrEmpty(json) || json == "[]") continue;
                    var points = JsonSerializer.Deserialize<List<DeviceMapPoint>>(json, options) ?? new();
                    int removed = points.RemoveAll(p => p.PointType != MapPointType.Group
                        && !string.IsNullOrEmpty(p.DeviceId) && ids.Contains(p.DeviceId!));
                    if (removed == 0) continue;
                    storage.Put("Points", JsonSerializer.Serialize(points, options));
                    NotifyLocationDataChanged(DeviceLocations.NormalizeId(location.Id));
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Removes orphaned points directly in the storage of the given location.</summary>
        internal static int CleanupOrphanedPointsInStorage(string locationId)
        {
            try
            {
                var storage = new SimpleStorage(DeviceLocations.GetOverviewStorageName(locationId));
                var json = storage.Get("Points", "[]");
                if (string.IsNullOrEmpty(json) || json == "[]") return 0;

                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
                };
                var points = JsonSerializer.Deserialize<List<DeviceMapPoint>>(json, options) ?? new();

                var devices = DataPoolDevices.GetDevices();
                var groups = devices.Where(d => !string.IsNullOrEmpty(d.CustomGroupName))
                    .Select(d => d.CustomGroupName!).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var ids = devices.Select(d => d.ID).ToHashSet();

                int removed = points.RemoveAll(p =>
                    (p.PointType == MapPointType.Group && !groups.Contains(GetPointRoomName(p))) ||
                    (p.PointType != MapPointType.Group && !string.IsNullOrEmpty(p.DeviceId) && !ids.Contains(p.DeviceId!)));
                if (removed > 0)
                    storage.Put("Points", JsonSerializer.Serialize(points, options));
                return removed;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return 0;
        }

        private int CleanupOrphanedPoints()
        {
            int before = _points.Count;
            try
            {
                if (_points.Count == 0) return 0;
                
                // Get all current device groups
                var currentDeviceGroups = DataPoolDevices.GetDevices()
                    .Where(d => !string.IsNullOrEmpty(d.CustomGroupName))
                    .Select(d => d.CustomGroupName!)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                // Find points that reference groups that no longer have devices
                var orphanedPoints = _points
                    .Where(p => p.PointType == MapPointType.Group && !currentDeviceGroups.Contains(GetPointRoomName(p)))
                    .ToList();

                if (orphanedPoints.Count > 0)
                {
                    foreach (var point in orphanedPoints)
                        _points.Remove(point);
                    SavePoints();
                }

                // Remove device/sensor points whose device no longer exists
                var currentDeviceIds = DataPoolDevices.GetDevices().Select(d => d.ID).ToHashSet();
                var orphanedDevicePoints = _points
                    .Where(p => p.PointType != MapPointType.Group && !string.IsNullOrEmpty(p.DeviceId) && !currentDeviceIds.Contains(p.DeviceId!))
                    .ToList();
                if (orphanedDevicePoints.Count > 0)
                {
                    foreach (var pt in orphanedDevicePoints)
                        _points.Remove(pt);
                    SavePoints();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return before - _points.Count;
        }
        
        /// <summary>
        /// Throttled handler for individual device updates.
        /// Provides immediate feedback for user-initiated changes (e.g. toggling a switch)
        /// while avoiding 20+ redundant UI updates during a single poll cycle.
        /// </summary>
        private void OnDeviceItemUpdated(object? sender, string deviceId)
        {
            if (!_isVisible) return;
            if ((DateTime.Now - _lastColorUpdate).TotalMilliseconds < MinColorUpdateIntervalMs) return;
            _lastColorUpdate = DateTime.Now;
            UpdateAllPointColors();
        }

        /// <summary>
        /// Called once after a complete polling cycle finishes.
        /// All device states are now up-to-date ? refresh point colors.
        /// </summary>
        private void OnPollCycleCompleted(object? sender, EventArgs e)
        {
            if (!_isVisible) return;
            // After the first real poll cycle the actual device states are available;
            // clear the first-load flag so Motion/Door/Window sensors show live values.
            IsFirstAppLoad = false;
            // Throttle: PollCycleCompleted, ItemsBulkUpdated and individual ItemUpdated
            // events can fire in quick succession on the same tick. Without throttling
            // we run UpdateAllPointColors 3+ times back-to-back on the UI thread, which
            // contributes to "Skipped frames" warnings.
            if ((DateTime.Now - _lastColorUpdate).TotalMilliseconds < MinColorUpdateIntervalMs) return;
            _lastColorUpdate = DateTime.Now;
            UpdateAllPointColors();
        }

        /// <summary>
        /// Handler for bulk device updates - refresh point colors
        /// </summary>
        private void OnDevicesBulkUpdated(object? sender, EventArgs e)
        {
            if (!_isVisible) return;
            if ((DateTime.Now - _lastColorUpdate).TotalMilliseconds < MinColorUpdateIntervalMs) return;
            _lastColorUpdate = DateTime.Now;
            UpdateAllPointColors();
        }
        
        /// <summary>
        /// Triggers a network poll of all devices and then updates point colors.
        /// This is the primary refresh mechanism when the Overview tab is active,
        /// because DevicesList tabs are not visible and won't poll on their own.
        /// </summary>
        private void PollAndUpdateColors()
        {
            TaskTracker.RunAsync(async () =>
            {
                try
                {
                    await DataPoolDevices.PollAllDevices();
                    // PollCycleCompleted event will fire ? OnPollCycleCompleted ? UpdateAllPointColors
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, "DevicesOverview.PollAndUpdateColors");
        }
        
        /// <summary>
        /// Update point colors on all visible floor plans
        /// </summary>
        private void SetLayout()
        {
            if (_view is null) return;

            try
            {
                if (_parentPage is not null)
                {
                    var moduleLayout = new ModuleLayout();
                    var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);
                }

                if (_view is ViewGroup viewGroup)
                {
                    AppLayout.AppLayoutApply(viewGroup);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void UpdateAllPointColors()
        {
            Activity?.RunOnUiThread(() =>
            {
                try
                {
                    _adapter?.UpdatePointColors(_effectiveSSID);
                    RequestStatusTileRefresh();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void EnsureFloorPlanRendered()
        {
            try
            {
                _recyclerView?.Post(() =>
                {
                    try
                    {
                        if (_recyclerView == null || !_isVisible) return;
                        if (!_adapterInitialized)
                        {
                            OnRecyclerViewGlobalLayout(this, EventArgs.Empty);
                            return;
                        }
                        bool emptyChild = _recyclerView.ChildCount == 0
                            || _recyclerView.GetChildAt(0) is { } c && (c.Width <= 0 || c.Height <= 0);
                        if (emptyChild && _adapter != null)
                        {
                            _recyclerView.SetAdapter(null);
                            _recyclerView.SetAdapter(_adapter);
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetVisibleToUser(bool visible)
        {
            _isVisible = visible;
            _visibleToUser = visible;
            DataPoolDevices.SetDevicesPageVisible(visible);
            UpdateAnimationState();

            if (visible)
            {
                // Always ensure the SSID (and therefore _storage) is up to date before
                // loading floor plans. Reset the throttle so the check is not skipped
                // when the tab becomes visible after a WLAN switch.
                _lastSSIDCheck = DateTime.MinValue;
                CheckAndHandleSSIDChange();

                // Reload floor plans and points from storage only when something
                // has changed (e.g. a different floor plan image was selected in settings).
                // Avoids unnecessary storage reads on every tab switch.
                if (_floorPlansDirty)
                {
                    ReloadFloorPlansFromStorage();
                    _floorPlansDirty = false;
                }

                EnsureFloorPlanRendered();

                // Apply layout styling only on first show or when light/dark mode changed.
                // AppLayoutApply traverses the entire view hierarchy recursively and can
                // block the UI thread for 2+ seconds if called on every tab switch.
                bool layoutModeChanged = _layoutBuiltForMode.HasValue
                    && _layoutBuiltForMode.Value != AppLayout.AppModeCurrent;
                if (_layoutBuiltForMode == null || layoutModeChanged)
                {
                    SetLayout();
                    _layoutBuiltForMode = AppLayout.AppModeCurrent;
                }

                // Create the status tile on first show; on subsequent tab switches just refresh data.
                // RebuildStatusTile() on every switch would destroy and recreate the tile, leaving
                // it blank until the next poll completes - config changes are handled by the tile's
                // own settings button which calls RebuildStatusTile() when the dialog closes.
                //
                // Exception: if the AppMode (light/dark) was switched while this page was hidden,
                // the tile still carries the colors of the previous mode (it is tagged "noautostyle"
                // so AppLayoutApply skips it). Detect that case and force a rebuild so the tile
                // matches the current AppStyle again.
                bool modeChanged = _statusTileBuiltForMode.HasValue
                    && _statusTileBuiltForMode.Value != AppLayout.AppModeCurrent;
                if (_statusTileCardView == null || modeChanged)
                    RebuildStatusTile();
                else
                    RequestStatusTileRefresh();

                // Fallback refresh: if the synchronous fill in RebuildStatusTile produced no rows
                // (DataPoolDevices not yet polled after rebuild), retry after a short delay so the
                // tile doesn't stay blank until the next poll cycle completes.
                new Android.OS.Handler(Android.OS.Looper.MainLooper!).PostDelayed(() =>
                {
                    if (_isVisible) RequestStatusTileRefresh();
                }, 1500);

                // Trigger immediate poll + color update
                PollAndUpdateColors();

                // Start periodic polling timer
                if (_refreshTimer != null && !_refreshTimer.Enabled)
                {
                    _refreshTimer.Start();
                }
            }
            else
            {
                // Stop polling when not visible
                if (_refreshTimer != null && _refreshTimer.Enabled)
                {
                    _refreshTimer.Stop();
                }
            }
        }

        /// <summary>
        /// Returns the subtitle shown in the device selection box: device type
        /// (or sensor type for sensor devices). Falls back to category if no
        /// specific type is known. All values are localized to the user's language.
        /// </summary>
        private string GetDeviceTypeSubTitle(DeviceItem device)
        {
            try
            {
                if (string.Equals(device.Category, "sensor", StringComparison.OrdinalIgnoreCase) && device.Sensors != null)
                {
                    var sensor = SensorTypes.ResolveMainSensor(device.Sensors, device.Type);
                    if (sensor != null && !string.IsNullOrWhiteSpace(sensor.Type))
                        return DataPoolDevices.GetSensorDisplayName(sensor);
                }

                if (device.Type != DeviceType.Unknown)
                    return GetLocalizedDeviceType(device.Type);

                return GetLocalizedCategory(device.Category);
            }
            catch
            {
                return string.Empty;
            }
        }

        private string GetLocalizedDeviceType(DeviceType type)
        {
            if (Context == null) return type.ToString();
            int resId = type switch
            {
                DeviceType.Light => Resource.String.DeviceTypeLight,
                DeviceType.LightWhite => Resource.String.DeviceTypeLightWhite,
                DeviceType.LightCT => Resource.String.DeviceTypeLightCT,
                DeviceType.LightRGB => Resource.String.DeviceTypeLightRGB,
                DeviceType.LightRGBW => Resource.String.DeviceTypeLightRGBW,
                DeviceType.LightRGBCT => Resource.String.DeviceTypeLightRGBCT,
                DeviceType.Dimmer => Resource.String.DeviceTypeDimmer,
                DeviceType.Bulb => Resource.String.DeviceTypeBulb,
                DeviceType.Switch => Resource.String.DeviceTypeSwitch,
                DeviceType.Relay => Resource.String.DeviceTypeRelay,
                DeviceType.Plug => Resource.String.DeviceTypePlug,
                DeviceType.EnergyMeter => Resource.String.DeviceTypeEnergyMeter,
                DeviceType.PowerMeter => Resource.String.DeviceTypePowerMeter,
                DeviceType.VoltageSensor => Resource.String.DeviceTypeVoltageSensor,
                DeviceType.BatterySensor => Resource.String.DeviceTypeBatterySensor,
                DeviceType.TemperatureSensor => Resource.String.DeviceTypeTemperatureSensor,
                DeviceType.HumiditySensor => Resource.String.DeviceTypeHumiditySensor,
                DeviceType.PressureSensor => Resource.String.DeviceTypePressureSensor,
                DeviceType.TRV => Resource.String.DeviceTypeTRV,
                DeviceType.Climate => Resource.String.DeviceTypeClimate,
                DeviceType.WaterHeater => Resource.String.DeviceTypeWaterHeater,
                DeviceType.Fan => Resource.String.DeviceTypeFan,
                DeviceType.ValveSensor => Resource.String.DeviceTypeValveSensor,
                DeviceType.MotionSensor => Resource.String.DeviceTypeMotionSensor,
                DeviceType.PresenceSensor => Resource.String.DeviceTypePresenceSensor,
                DeviceType.DoorWindowSensor => Resource.String.DeviceTypeDoorWindowSensor,
                DeviceType.OpeningSensor => Resource.String.DeviceTypeOpeningSensor,
                DeviceType.FloodSensor => Resource.String.DeviceTypeFloodSensor,
                DeviceType.SmokeSensor => Resource.String.DeviceTypeSmokeSensor,
                DeviceType.TamperSensor => Resource.String.DeviceTypeTamperSensor,
                DeviceType.IlluminanceSensor => Resource.String.DeviceTypeIlluminanceSensor,
                DeviceType.Button => Resource.String.DeviceTypeButton,
                DeviceType.InputDigital => Resource.String.DeviceTypeInputDigital,
                DeviceType.InputAnalog => Resource.String.DeviceTypeInputAnalog,
                DeviceType.DistanceSensor => Resource.String.DeviceTypeDistanceSensor,
                DeviceType.Universal => Resource.String.DeviceTypeUniversal,
                DeviceType.Gateway => Resource.String.DeviceTypeGateway,
                DeviceType.GenericSensor => Resource.String.DeviceTypeGenericSensor,
                DeviceType.CO2Sensor => Resource.String.DevicesCO2,
                DeviceType.PM25Sensor => Resource.String.DevicesPM25,
                DeviceType.PM10Sensor => Resource.String.DevicesPM10,
                DeviceType.VOCSensor => Resource.String.DevicesVOC,
                DeviceType.ProblemSensor => Resource.String.DevicesProblem,
                DeviceType.Lock => Resource.String.DeviceTypeLock,
                DeviceType.Valve => Resource.String.DeviceTypeValve,
                DeviceType.MediaPlayer => Resource.String.DeviceTypeMediaPlayer,
                DeviceType.TV => Resource.String.DeviceTypeTV,
                DeviceType.Speaker => Resource.String.DeviceTypeSpeaker,
                DeviceType.Vacuum => Resource.String.DeviceTypeVacuum,
                DeviceType.LawnMower => Resource.String.DeviceTypeLawnMower,
                DeviceType.Camera => Resource.String.DeviceTypeCamera,
                DeviceType.Geofence => Resource.String.DeviceTypeGeofence,
                DeviceType.EnergyFlow => Resource.String.DeviceTypeEnergyFlow,
                DeviceType.EnergyConsumption => Resource.String.DeviceTypeEnergyConsumption,
                DeviceType.Router => Resource.String.DeviceTypeRouter,
                DeviceType.MobileDevice => Resource.String.DeviceTypeMobile,
                DeviceType.Wallbox => Resource.String.DeviceTypeWallbox,
                DeviceType.SolarInverter => Resource.String.DeviceTypeSolarInverter,
                DeviceType.BatteryStorage => Resource.String.DeviceTypeBatteryStorage,
                DeviceType.Appliance => Resource.String.DeviceTypeAppliance,
                DeviceType.RemainingSensor => Resource.String.DevicesRemaining,
                _ => Resource.String.DeviceTypeUnknown
            };
            return Context.Resources?.GetString(resId) ?? type.ToString();
        }

        private string GetLocalizedCategory(string? category)
        {
            if (Context == null || string.IsNullOrEmpty(category)) return category ?? string.Empty;
            return category.ToLowerInvariant() switch
            {
                "light" => Context.Resources?.GetString(Resource.String.DeviceTypeLight) ?? category,
                "switch" => Context.Resources?.GetString(Resource.String.DeviceTypeSwitch) ?? category,
                "sensor" => Context.Resources?.GetString(Resource.String.DeviceTypeSensor) ?? category,
                "climate" => Context.Resources?.GetString(Resource.String.DeviceTypeClimate) ?? category,
                _ => category
            };
        }

        private string GetLocalizedGroupName(DeviceGroup group)
        {
            if (Context == null) return group.ToString();
            
            return group switch
            {
                DeviceGroup.None => Context.Resources?.GetString(Resource.String.DeviceGroupNone) ?? "-",
                DeviceGroup.LivingRoom => Context.Resources?.GetString(Resource.String.DeviceGroupLivingRoom) ?? "Wohnzimmer",
                DeviceGroup.Kitchen => Context.Resources?.GetString(Resource.String.DeviceGroupKitchen) ?? "Küche",
                DeviceGroup.DiningRoom => Context.Resources?.GetString(Resource.String.DeviceGroupDiningRoom) ?? "Esszimmer",
                DeviceGroup.Bedroom => Context.Resources?.GetString(Resource.String.DeviceGroupBedroom) ?? "Schlafzimmer",
                DeviceGroup.Bathroom => Context.Resources?.GetString(Resource.String.DeviceGroupBathroom) ?? "Badezimmer",
                DeviceGroup.Bath => Context.Resources?.GetString(Resource.String.DeviceGroupBath) ?? "Bad",
                DeviceGroup.Toilet => Context.Resources?.GetString(Resource.String.DeviceGroupToilet) ?? "WC",
                DeviceGroup.Hallway => Context.Resources?.GetString(Resource.String.DeviceGroupHallway) ?? "Flur",
                DeviceGroup.Stairway => Context.Resources?.GetString(Resource.String.DeviceGroupStairway) ?? "Treppenhaus",
                DeviceGroup.Office => Context.Resources?.GetString(Resource.String.DeviceGroupOffice) ?? "Büro",
                DeviceGroup.Workroom => Context.Resources?.GetString(Resource.String.DeviceGroupWorkroom) ?? "Arbeitszimmer",
                DeviceGroup.Childroom => Context.Resources?.GetString(Resource.String.DeviceGroupChildroom) ?? "Kinderzimmer",
                DeviceGroup.Guestroom => Context.Resources?.GetString(Resource.String.DeviceGroupGuestroom) ?? "Gästezimmer",
                DeviceGroup.Basement => Context.Resources?.GetString(Resource.String.DeviceGroupBasement) ?? "Keller",
                DeviceGroup.Laundry => Context.Resources?.GetString(Resource.String.DeviceGroupLaundry) ?? "Waschküche",
                DeviceGroup.Heating => Context.Resources?.GetString(Resource.String.DeviceGroupHeating) ?? "Heizung",
                DeviceGroup.Storage => Context.Resources?.GetString(Resource.String.DeviceGroupStorage) ?? "Vorratsraum",
                DeviceGroup.Workshop => Context.Resources?.GetString(Resource.String.DeviceGroupWorkshop) ?? "Werkstatt",
                DeviceGroup.Outdoor => Context.Resources?.GetString(Resource.String.DeviceGroupOutdoor) ?? "Außenbereich",
                DeviceGroup.Terrace => Context.Resources?.GetString(Resource.String.DeviceGroupTerrace) ?? "Terrasse",
                DeviceGroup.Garden => Context.Resources?.GetString(Resource.String.DeviceGroupGarden) ?? "Garten",
                DeviceGroup.Conservatory => Context.Resources?.GetString(Resource.String.DeviceGroupConservatory) ?? "Wintergarten",
                DeviceGroup.Garage => Context.Resources?.GetString(Resource.String.DeviceGroupGarage) ?? "Garage",
                DeviceGroup.Carport => Context.Resources?.GetString(Resource.String.DeviceGroupCarport) ?? "Carport",
                DeviceGroup.GardenHouse => Context.Resources?.GetString(Resource.String.DeviceGroupGardenHouse) ?? "Gartenhaus",
                DeviceGroup.Car => Context.Resources?.GetString(Resource.String.DeviceGroupCar) ?? "Auto",
                DeviceGroup.Van => Context.Resources?.GetString(Resource.String.DeviceGroupVan) ?? "Van",
                DeviceGroup.Camper => Context.Resources?.GetString(Resource.String.DeviceGroupCamper) ?? "Camper",
                DeviceGroup.RV => Context.Resources?.GetString(Resource.String.DeviceGroupRV) ?? "Wohnmobil",
                DeviceGroup.Caravan => Context.Resources?.GetString(Resource.String.DeviceGroupCaravan) ?? "Wohnwagen",
                DeviceGroup.Vehicle => Context.Resources?.GetString(Resource.String.DeviceGroupVehicle) ?? "Fahrzeug",
                DeviceGroup.System => Context.Resources?.GetString(Resource.String.DeviceGroupSystem) ?? "System",
                DeviceGroup.Technology => Context.Resources?.GetString(Resource.String.DeviceGroupTechnology) ?? "Technik",
                DeviceGroup.Security => Context.Resources?.GetString(Resource.String.DeviceGroupSecurity) ?? "Sicherheit",
                DeviceGroup.Climate => Context.Resources?.GetString(Resource.String.DeviceGroupClimate) ?? "Klima",
                DeviceGroup.Water => Context.Resources?.GetString(Resource.String.DeviceGroupWater) ?? "Wasser",
                DeviceGroup.Gas => Context.Resources?.GetString(Resource.String.DeviceGroupGas) ?? "Gas",
                DeviceGroup.Electricity => Context.Resources?.GetString(Resource.String.DeviceGroupElectricity) ?? "Strom",
                DeviceGroup.Battery => Context.Resources?.GetString(Resource.String.DeviceGroupBattery) ?? "Batterie",
                DeviceGroup.Solar => Context.Resources?.GetString(Resource.String.DeviceGroupSolar) ?? "Solar",
                DeviceGroup.Light => Context.Resources?.GetString(Resource.String.DeviceGroupLight) ?? "Licht",
                DeviceGroup.Indoor => Context.Resources?.GetString(Resource.String.DeviceGroupIndoor) ?? "Innen",
                DeviceGroup.Outside => Context.Resources?.GetString(Resource.String.DeviceGroupOutside) ?? "Außen",
                DeviceGroup.Other => Context.Resources?.GetString(Resource.String.DeviceGroupOther) ?? "Sonstiges",
                _ => group.ToString()
            };
        }
    }
    
    /// <summary>
    /// Adapter for floor plan pages in RecyclerView
    /// </summary>
    public sealed class FloorPlanAdapter : RecyclerView.Adapter
    {
        public event EventHandler<(PointF point, int pageIndex)>? PointClicked;
        public event EventHandler<DeviceMapPoint>? PointRemoved;
        public event EventHandler<DeviceMapPoint>? PointMoved;
        
        private readonly Context _context;
        private readonly AndroidX.Fragment.App.FragmentManager _fragmentManager;
        private List<FloorPlanConfig> _floorPlans;
        private List<DeviceMapPoint> _points;
        private bool _addMode;
        
        // Track bound ViewHolders for live updates
        private readonly List<WeakReference<FloorPlanViewHolder>> _boundViewHolders = new();
        private bool _animationsPaused;

        public Action<bool>? DragStateChanged { get; set; }

        public override int ItemCount => Math.Max(_floorPlans.Count, 1);

        public FloorPlanAdapter(Context context, List<FloorPlanConfig> floorPlans, List<DeviceMapPoint> points, 
            AndroidX.Fragment.App.FragmentManager fragmentManager)
        {
            _context = context;
            _floorPlans = floorPlans;
            _points = points;
            _fragmentManager = fragmentManager;
        }

        /// <summary>Pauses or resumes the per-frame point animations on all bound pages.</summary>
        public void SetAnimationsPaused(bool paused)
        {
            _animationsPaused = paused;
            for (int i = _boundViewHolders.Count - 1; i >= 0; i--)
            {
                if (_boundViewHolders[i].TryGetTarget(out var vh))
                    vh.SetAnimationsPaused(paused);
                else
                    _boundViewHolders.RemoveAt(i);
            }
        }

        public void SetAddMode(bool addMode)
        {
            _addMode = addMode;
            
            // ? FIX: Update all bound ViewHolders with new addMode
            for (int i = _boundViewHolders.Count - 1; i >= 0; i--)
            {
                if (_boundViewHolders[i].TryGetTarget(out var vh))
                {
                    vh.SetAddMode(addMode);
                }
                else
                {
                    _boundViewHolders.RemoveAt(i);
                }
            }
        }
        
        private RecyclerView? _adapterRecyclerView;

        public override void OnAttachedToRecyclerView(RecyclerView recyclerView)
        {
            base.OnAttachedToRecyclerView(recyclerView);
            _adapterRecyclerView = recyclerView;
        }

        public override void OnDetachedFromRecyclerView(RecyclerView recyclerView)
        {
            base.OnDetachedFromRecyclerView(recyclerView);
            _adapterRecyclerView = null;
        }

        public void UpdateData(List<FloorPlanConfig> floorPlans, List<DeviceMapPoint> points)
        {
            _floorPlans = floorPlans;
            _points = points;
            if (_adapterRecyclerView is not null)
                _adapterRecyclerView.Post(() => NotifyDataSetChanged());
            else
                NotifyDataSetChanged();
        }
        
        /// <summary>
        /// Update point colors on all bound ViewHolders
        /// </summary>
        public void UpdatePointColors(string? effectiveSSID = null)
        {
            // Clean up dead references and update live ones
            for (int i = _boundViewHolders.Count - 1; i >= 0; i--)
            {
                if (_boundViewHolders[i].TryGetTarget(out var vh))
                {
                    vh.UpdatePointColors(effectiveSSID);
                }
                else
                {
                    _boundViewHolders.RemoveAt(i);
                }
            }
        }
        
        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var view = LayoutInflater.From(_context)!.Inflate(Resource.Layout.DevicesOverviewPage, parent, false);
            
            // RecyclerView ignores MatchParent for height - use parent's actual height
            int height = parent.Height > 0 ? parent.Height : parent.MeasuredHeight;
            int width = parent.Width > 0 ? parent.Width : parent.MeasuredWidth;
            
            // DEBUG
            
            view!.LayoutParameters = new RecyclerView.LayoutParams(
                width > 0 ? width : ViewGroup.LayoutParams.MatchParent,
                height > 0 ? height : ViewGroup.LayoutParams.MatchParent);
            
            return new FloorPlanViewHolder(view);
        }
        
        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not FloorPlanViewHolder vh) return;
            
            // Track this ViewHolder for live updates
            _boundViewHolders.Add(new WeakReference<FloorPlanViewHolder>(vh));
            vh.SetAnimationsPaused(_animationsPaused);

            var config = position < _floorPlans.Count 
                ? _floorPlans[position] 
                : new FloorPlanConfig { PageIndex = position, ImageSource = "deviceoverviewhouse01" };
            
            var pagePoints = _points.Where(p => p.PageIndex == position).ToList();
            
            vh.Bind(_context, config, pagePoints, _addMode, _fragmentManager,
                (point) => PointClicked?.Invoke(this, (point, position)),
                (mapPoint) => PointRemoved?.Invoke(this, mapPoint),
                (mapPoint) => PointMoved?.Invoke(this, mapPoint),
                DragStateChanged);
        }
    }
    
    public sealed class FloorPlanViewHolder : RecyclerView.ViewHolder
    {
        private readonly FrameLayout _mapContainer;
        private readonly FrameLayout _pointsContainer;
        private ImageView? _mapView;  // Changed from TouchImageView to ImageView
        private readonly List<View> _pointViews = new();
        private readonly List<TextView?> _pointLabelViews = new();
        private readonly List<(View container, ImageView circle, DeviceMapPoint point)> _pointData = new();
        private readonly List<(View container, ImageView statusCircle, ImageView icon, DeviceMapPoint point)> _devicePointData = new();
        private readonly List<(View container, ImageView sensorIcon, TextView sensorValue, DeviceMapPoint point)> _sensorPointData = new();
        private readonly List<(GeofenceRadarView radar, DeviceMapPoint point)> _geofencePointData = new();
        // Infinite pulse animators of all points on this page; paused while the page is not shown.
        private readonly List<ValueAnimator> _pulseAnimators = new();
        private bool _animationsPaused;

        /// <summary>
        /// Pauses/resumes all pulse animators and radar sweeps. Each animator invokes a managed
        /// Update handler per frame, so running them on hidden pages costs UI-thread time for nothing.
        /// </summary>
        public void SetAnimationsPaused(bool paused)
        {
            _animationsPaused = paused;
            foreach (var animator in _pulseAnimators)
            {
                try
                {
                    if (paused) { if (animator.IsStarted && !animator.IsPaused) animator.Pause(); }
                    else if (animator.IsPaused) animator.Resume();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            foreach (var (radar, _) in _geofencePointData)
            {
                try { radar.SetPaused(paused); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private void StartPulse(ValueAnimator pulse, View anchor)
        {
            _pulseAnimators.Add(pulse);
            anchor.ViewDetachedFromWindow += (s, e) =>
            {
                try { _pulseAnimators.Remove(pulse); pulse.RemoveAllUpdateListeners(); pulse.Cancel(); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            };
            pulse.Start();
            if (_animationsPaused) pulse.Pause();
        }

        private void StopAllPulses()
        {
            foreach (var animator in _pulseAnimators)
            {
                try { animator.RemoveAllUpdateListeners(); animator.Cancel(); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            _pulseAnimators.Clear();
        }

        // Per-view cache: each status circle gets its own slot so multiple group tiles
        // bound to the same DeviceGroup are all refreshed (not just the first one).
        private readonly Dictionary<ImageView, PointStatus> _previousStatus = new();
        // Per-view cache: each status circle gets its own slot so multiple device tiles
        // bound to the same DeviceId are all refreshed (not just the first one).
        private readonly Dictionary<ImageView, string> _previousDeviceState = new();
        // Per-view cache: each TextView gets its own slot so multiple tiles bound
        // to the same sensor are all refreshed (not just the first one).
        private readonly Dictionary<TextView, string> _previousSensorValue = new();
        
        private FloorPlanConfig? _currentConfig;
        private Action<PointF>? _onPointClicked;
        private Action<DeviceMapPoint>? _onPointMoved;
        private bool _addMode;
        
        // Drag state
        private View? _draggedView;
        private DeviceMapPoint? _draggedPoint;
        private bool _isDragging;
        private View? _trashZoneView;
        private bool _isOverTrash;
        private Action<bool>? _onDragStateChanged;
        
        public FloorPlanViewHolder(View itemView) : base(itemView)
        {
            _mapContainer = itemView.FindViewById<FrameLayout>(Resource.Id.frameLayoutFloorPlanMapContainer)!;
            _pointsContainer = itemView.FindViewById<FrameLayout>(Resource.Id.frameLayoutFloorPlanPoints)!;
        }
        
        /// <summary>
        /// Update colors of all points based on current device status
        /// </summary>
        public void UpdatePointColors(string? effectiveSSID = null)
        {
            try
            {
                foreach (var (container, circle, point) in _pointData)
                {
                    if (circle != null && !_isDragging)
                    {
                        var currentStatus = GetGroupStatus(GetPointRoomName(point), effectiveSSID, point.IsPowerButton);

                        // Always update group point backgrounds unconditionally.
                        // When the same group is placed on the map more than once (e.g. once
                        // as a normal point and once as a power-button point) the per-view
                        // cache could keep stale entries and prevent one of the circles from
                        // reflecting the current status.  Group points are few in number so
                        // the performance cost of skipping the cache is negligible.
                        var newDrawable = GetCircleDrawable(currentStatus);
                        circle.Background = newDrawable;
                        circle.Invalidate();
                        _previousStatus[circle] = currentStatus;
                    }
                }

                var devicePool = DataPoolDevices.GetDevices();

                foreach (var (container, statusCircle, icon, point) in _devicePointData)
                {
                    if (statusCircle != null && !_isDragging && !string.IsNullOrEmpty(point.DeviceId))
                    {
                        var device = devicePool.FirstOrDefault(d => d.ID == point.DeviceId);
                        if (device != null)
                        {
                            Color? tint = device.IsColorLight && device.On && !DeviceAlbumAdapter.IsUnknownLightColor(device.LightColor)
                                ? device.LightColor
                                : (Color?)null;
                            bool devHasAlert = device.IsOnline && device.Sensors != null &&
                                device.Sensors.Any(s => s.IsWarningActive && s.WarningLevel == SensorWarningLevel.Alert);
                            bool devHasWarning = !devHasAlert && device.IsOnline && device.HasActiveWarning;
                            string stateKey = $"{device.On}_{device.IsOnline}_{devHasAlert}_{devHasWarning}_{(tint.HasValue ? tint.Value.ToArgb() : 0)}";
                            if (!_previousDeviceState.TryGetValue(statusCircle, out var prev) || prev != stateKey)
                            {
                                statusCircle.Background = GetDeviceCircleDrawable(device.On, device.IsOnline, tint, devHasAlert, devHasWarning);
                                statusCircle.Invalidate();
                                if (icon != null)
                                    icon.SetImageResource(device.IsOnline ? Resource.Drawable.FABPower : Resource.Drawable.FABOffline);
                                _previousDeviceState[statusCircle] = stateKey;
                            }
                        }
                    }
                }

                foreach (var (container, sensorIcon, sensorValue, point) in _sensorPointData)
                {
                    if (!string.IsNullOrEmpty(point.DeviceId))
                    {
                        var device = devicePool.FirstOrDefault(d => d.ID == point.DeviceId);
                        if (device?.Sensors != null)
                        {
                            var sensor = ResolveSensor(device, point);
                            if (sensor != null)
                            {
                                string val = device.IsOnline
                                    ? (string.IsNullOrEmpty(sensor.Value) ? "\u2014" : sensor.FullValue)
                                    : "\u2014";
                                string stateKey = $"{val}_{device.IsOnline}";
                                if (!_previousSensorValue.TryGetValue(sensorValue, out var prevVal) || prevVal != stateKey)
                                {
                                    sensorValue.Text = val;
                                    // Re-apply auto-size config in case AppLayoutApply or another traversal cleared it
                                    // (defensive: ensures the new value is always autosized to fit the tile width).
                                    int autoMaxPx = sensorValue.Context?.Resources?.GetDimensionPixelSize(Resource.Dimension.fontSizeSmall) ?? AppLayout.DpToPixel(14);
                                    AndroidX.Core.Widget.TextViewCompat.SetAutoSizeTextTypeUniformWithConfiguration(
                                        sensorValue, 1, autoMaxPx, 1, (int)Android.Util.ComplexUnitType.Px);
                                    sensorValue.RequestLayout();
                                    int iconRes = device.IsOnline
                                        ? (sensor.Type == SensorTypes.Temperature
                                            ? DeviceAlbumAdapter.GetTemperatureSensorIcon(sensor, sensor.Value)
                                            : DeviceAlbumAdapter.GetDynamicSensorIcon(sensor.Type, sensor.Value))
                                        : Resource.Drawable.FABOffline;
                                    sensorIcon.SetImageResource(iconRes);
                                    if (container?.Background is GradientDrawable gd)
                                        ApplySensorStatusBackground(gd, device.IsOnline ? sensor : null);
                                    _previousSensorValue[sensorValue] = stateKey;
                                }
                            }
                        }
                    }
                }

                foreach (var (radar, point) in _geofencePointData)
                {
                    var device = devicePool.FirstOrDefault(d => d.ID == point.DeviceId);
                    if (device != null)
                        radar.SetData(DataPoolDevices.GetGeofenceBlips(device.ID), device.On, device.IsOnline);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        public void SetAddMode(bool addMode)
        {
            _addMode = addMode;
        }

        /// <summary>
        /// Resolve the sensor referenced by a map point. Uses SensorType + SensorId together
        /// because a single device can expose several sensors that share the same Id
        /// (e.g. Shelly Motion 2 has Motion/Temperature/Humidity all with Id = 0).
        /// Falls back to Id-only matching for legacy points without a stored SensorType.
        /// </summary>
        private static SensorItem? ResolveSensor(DeviceItem? device, DeviceMapPoint point)
        {
            if (device?.Sensors == null || device.Sensors.Count == 0) return null;
            if (point.SensorId < 0)
                return SensorTypes.ResolveMainSensor(device.Sensors, device.Type);

            if (!string.IsNullOrEmpty(point.SensorType))
            {
                var match = device.Sensors.FirstOrDefault(s =>
                    s.Id == point.SensorId &&
                    string.Equals(s.Type, point.SensorType, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
                // Type changed but Id still exists - fall through to Id-only match.
            }
            return device.Sensors.FirstOrDefault(s => s.Id == point.SensorId);
        }

        public void Bind(Context context, FloorPlanConfig config, List<DeviceMapPoint> points, bool addMode,
            AndroidX.Fragment.App.FragmentManager fragmentManager,
            Action<PointF> onPointClicked, Action<DeviceMapPoint> onPointRemoved, Action<DeviceMapPoint> onPointMoved,
            Action<bool>? onDragStateChanged = null)
        {
            // Clean up old touch handlers before removing
            if (_mapView != null)
            {
                _mapView.Touch -= OnMapViewTouch;
            }
            _pointsContainer.Touch -= OnPointsContainerTouch;
            
            _mapContainer.RemoveAllViews();
            _pointsContainer.RemoveAllViews();
            StopAllPulses();
            _trashZoneView = null;
            _isOverTrash = false;
            _pointViews.Clear();
            _pointLabelViews.Clear();
            _pointData.Clear();
            _devicePointData.Clear();
            _sensorPointData.Clear();
            _geofencePointData.Clear();
            _currentConfig = config;
            _onPointClicked = onPointClicked;
            _onPointMoved = onPointMoved;
            _onDragStateChanged = onDragStateChanged;
            _addMode = addMode;
            _isDragging = false;
            _draggedView = null;
            _draggedPoint = null;
            
            try
            {
                // Create standard ImageView instead of TouchImageView (for testing)
                _mapView = new ImageView(context);
                _mapView.LayoutParameters = new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent,
                    ViewGroup.LayoutParams.MatchParent);
                _mapView.SetScaleType(ImageView.ScaleType.FitCenter);
                _mapView.SetBackgroundColor(Color.Transparent);
                
                // Load image with rotation
                if (config.IsCustomImage && !string.IsNullOrEmpty(config.ImageSource))
                {
                    try
                    {
                        int tw = _mapContainer.Width > 0 ? _mapContainer.Width : _mapContainer.MeasuredWidth;
                        int th = _mapContainer.Height > 0 ? _mapContainer.Height : _mapContainer.MeasuredHeight;
                        // Check if it's a local file path (copied to app directory) or a content URI
                        if (System.IO.File.Exists(config.ImageSource))
                        {
                            var fileUri = Android.Net.Uri.FromFile(new Java.IO.File(config.ImageSource));
                            LoadAndRotateImage(context, fileUri!, config.Rotation, tw, th,
                                () => _mapView?.Post(() => RedrawPoints(context, points, fragmentManager, onPointRemoved)));
                        }
                        else
                        {
                            var uri = Android.Net.Uri.Parse(config.ImageSource);
                            LoadAndRotateImage(context, uri!, config.Rotation, tw, th,
                                () => _mapView?.Post(() => RedrawPoints(context, points, fragmentManager, onPointRemoved)));
                        }
                    }
                    catch
                    {
                        _mapView.SetImageResource(Resource.Drawable.deviceoverviewhouse01);
                        _mapView?.Post(() => RedrawPoints(context, points, fragmentManager, onPointRemoved));
                    }
                }
                else
                {
                    int tw = _mapContainer.Width > 0 ? _mapContainer.Width : _mapContainer.MeasuredWidth;
                    int th = _mapContainer.Height > 0 ? _mapContainer.Height : _mapContainer.MeasuredHeight;
                    var resourceId = GetDrawableResourceId(context, config.ImageSource ?? "deviceoverviewhouse01");
                    LoadAndRotateDrawable(context, resourceId, config.Rotation, tw, th,
                        () => _mapView?.Post(() => RedrawPoints(context, points, fragmentManager, onPointRemoved)));
                }

                _mapContainer.AddView(_mapView);

                // Store points for later use
                _currentPoints = points;

                // Use Touch event for ImageView click detection
                if (_mapView is not null)
                    _mapView.Touch += OnMapViewTouch;

                // ? FIX: Also handle touch on pointsContainer (which is on top of mapView)
                _pointsContainer.Touch -= OnPointsContainerTouch;
                _pointsContainer.Touch += OnPointsContainerTouch;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Handle touch events on the points container overlay
        /// In add mode, this processes new point placement
        /// </summary>
        private void OnPointsContainerTouch(object? sender, View.TouchEventArgs e)
        {
            if (e.Event == null) return;
            
            // Only handle in add mode - otherwise let it pass through
            if (!_addMode)
            {
                e.Handled = false;
                return;
            }
            
            
            switch (e.Event.Action)
            {
                case MotionEventActions.Down:
                    e.Handled = true;
                    break;
                    
                case MotionEventActions.Up:
                    // Convert touch to normalized coordinates
                    var normalizedPoint = TouchToNormalizedCoord(e.Event.GetX(), e.Event.GetY());
                    if (normalizedPoint != null)
                    {
                        _onPointClicked?.Invoke(normalizedPoint);
                    }
                    e.Handled = true;
                    break;
                    
                default:
                    e.Handled = true;
                    break;
            }
        }
        
        private List<DeviceMapPoint>? _currentPoints;
        
        /// <summary>
        /// Handle touch events on ImageView to detect clicks
        /// </summary>
        private void OnMapViewTouch(object? sender, View.TouchEventArgs e)
        {
            if (e.Event == null) return;
            
            
            switch (e.Event.Action)
            {
                case MotionEventActions.Down:
                    // Mark as handled in add mode to receive UP event
                    e.Handled = _addMode;
                    break;
                    
                case MotionEventActions.Up:
                    if (_addMode)
                    {
                        // Convert touch to normalized coordinates
                        var normalizedPoint = TouchToNormalizedCoord(e.Event.GetX(), e.Event.GetY());
                        if (normalizedPoint != null)
                        {
                            _onPointClicked?.Invoke(normalizedPoint);
                        }
                    }
                    e.Handled = _addMode;
                    break;
                    
                default:
                    e.Handled = false;
                    break;
            }
        }
        
        /// <summary>
        /// Convert touch coordinates to normalized (0-1) image coordinates
        /// Uses FitCenter scaling calculation
        /// </summary>
        private PointF? TouchToNormalizedCoord(float touchX, float touchY)
        {
            if (_mapView?.Drawable == null) return null;
            
            int viewWidth = _mapView.Width;
            int viewHeight = _mapView.Height;
            int imageWidth = _mapView.Drawable.IntrinsicWidth;
            int imageHeight = _mapView.Drawable.IntrinsicHeight;
            
            if (viewWidth <= 0 || viewHeight <= 0 || imageWidth <= 0 || imageHeight <= 0) return null;
            
            // For FitCenter, use the smaller scale to fit the entire image
            float scale = Math.Min((float)viewWidth / imageWidth, (float)viewHeight / imageHeight);
            float scaledWidth = imageWidth * scale;
            float scaledHeight = imageHeight * scale;
            
            // Image is centered, so calculate offset
            float offsetX = (viewWidth - scaledWidth) / 2f;
            float offsetY = (viewHeight - scaledHeight) / 2f;
            
            // Convert touch to image coordinates
            float imageX = (touchX - offsetX) / scale;
            float imageY = (touchY - offsetY) / scale;
            
            // Normalize to 0-1 range. Values outside [0,1] are intentionally allowed so that
            // points can be placed in the area surrounding the floor plan image (FitCenter
            // leaves empty bands when image and view aspect ratios differ).
            float normalizedX = imageX / imageWidth;
            float normalizedY = imageY / imageHeight;

            return new PointF(normalizedX, normalizedY);
        }
        
        /// <summary>
        /// Convert normalized (0-1) image coordinates to screen coordinates
        /// Uses FitCenter scaling calculation
        /// </summary>
        private PointF? NormalizedToScreenCoord(float normalizedX, float normalizedY)
        {
            if (_mapView?.Drawable == null) return null;
            
            int viewWidth = _mapView.Width;
            int viewHeight = _mapView.Height;
            int imageWidth = _mapView.Drawable.IntrinsicWidth;
            int imageHeight = _mapView.Drawable.IntrinsicHeight;
            
            if (viewWidth <= 0 || viewHeight <= 0 || imageWidth <= 0 || imageHeight <= 0) return null;
            
            // For FitCenter, use the smaller scale to fit the entire image
            float scale = Math.Min((float)viewWidth / imageWidth, (float)viewHeight / imageHeight);
            float scaledWidth = imageWidth * scale;
            float scaledHeight = imageHeight * scale;
            
            // Image is centered, so calculate offset
            float offsetX = (viewWidth - scaledWidth) / 2f;
            float offsetY = (viewHeight - scaledHeight) / 2f;
            
            // Convert normalized to image coordinates, then to screen
            float imageX = normalizedX * imageWidth;
            float imageY = normalizedY * imageHeight;
            
            float screenX = imageX * scale + offsetX;
            float screenY = imageY * scale + offsetY;
            
            return new PointF(screenX, screenY);
        }
        
        /// <summary>
        /// Calculates the largest inSampleSize that still keeps the decoded bitmap
        /// at least as large as the requested dimensions (standard Android recipe).
        /// </summary>
        private static int CalculateInSampleSize(
            Android.Graphics.BitmapFactory.Options options, int reqWidth, int reqHeight)
        {
            int srcH = options.OutHeight;
            int srcW = options.OutWidth;
            int sampleSize = 1;
            if (srcH > reqHeight || srcW > reqWidth)
            {
                int halfH = srcH / 2;
                int halfW = srcW / 2;
                while (halfH / sampleSize >= reqHeight && halfW / sampleSize >= reqWidth)
                    sampleSize *= 2;
            }
            return sampleSize;
        }

        /// <summary>
        /// Loads a drawable resource into _mapView on a background thread, downsampled
        /// to targetW x targetH so only the pixels actually needed are kept in RAM.
        /// Rotation (if any) is applied after decoding. Falls back to SetImageResource
        /// for no-rotation + unknown size (Android's own caching handles those cheaply).
        /// </summary>
        private void LoadAndRotateDrawable(Context context, int resourceId, float rotation, int targetW = 0, int targetH = 0, Action? onLoaded = null)
        {
            // Fast path: no rotation and no explicit target ? let Android handle it (uses
            // its own BitmapPool / drawable cache, zero extra allocations).
            if (rotation == 0 && (targetW <= 0 || targetH <= 0))
            {
                _mapView?.SetImageResource(resourceId);
                onLoaded?.Invoke();
                return;
            }

            // Capture _mapView so a recycled ViewHolder can't corrupt a later bind.
            var targetView = _mapView;
            var handler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);

            System.Threading.Tasks.Task.Run(() =>
            {
                Android.Graphics.Bitmap? original = null;
                Android.Graphics.Bitmap? final = null;
                try
                {
                    int sampleSize = 1;
                    if (targetW > 0 && targetH > 0)
                    {
                        var boundsOpts = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
                        Android.Graphics.BitmapFactory.DecodeResource(context.Resources, resourceId, boundsOpts);
                        sampleSize = CalculateInSampleSize(boundsOpts, targetW, targetH);
                    }

                    var decodeOpts = new Android.Graphics.BitmapFactory.Options
                    {
                        InSampleSize  = sampleSize,
                        InMutable     = rotation != 0,
                    };
                    original = Android.Graphics.BitmapFactory.DecodeResource(context.Resources, resourceId, decodeOpts);
                    final    = (rotation != 0 && original != null) ? RotateBitmap(original, rotation) : original;

                    var bmp = final;
                    handler.Post(() => { try { if (ReferenceEquals(_mapView, targetView)) { targetView?.SetImageBitmap(bmp); onLoaded?.Invoke(); } } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });
                }
                catch
                {
                    handler.Post(() => { try { if (ReferenceEquals(_mapView, targetView)) { targetView?.SetImageResource(resourceId); onLoaded?.Invoke(); } } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });
                    if (final != null && !ReferenceEquals(final, original)) final.Dispose();
                    original?.Dispose();
                }
                finally
                {
                    if (final != null && !ReferenceEquals(final, original)) original?.Dispose();
                }
            });
        }

        /// <summary>
        /// Loads a URI image (user-selected floor plan photo) on a background thread,
        /// downsampled to targetW x targetH. Photos can easily be 8-20 MB at full resolution;
        /// decoding only the pixels visible on screen keeps RAM usage low.
        /// </summary>
        private void LoadAndRotateImage(Context context, Android.Net.Uri uri, float rotation, int targetW = 0, int targetH = 0, Action? onLoaded = null)
        {
            var targetView = _mapView;
            var handler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);

            System.Threading.Tasks.Task.Run(() =>
            {
                Android.Graphics.Bitmap? original = null;
                Android.Graphics.Bitmap? final = null;
                try
                {
                    int sampleSize = 1;
                    if (targetW > 0 && targetH > 0)
                    {
                        using var boundsStream = context.ContentResolver?.OpenInputStream(uri);
                        if (boundsStream != null)
                        {
                            var boundsOpts = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
                            Android.Graphics.BitmapFactory.DecodeStream(boundsStream, null, boundsOpts);
                            sampleSize = CalculateInSampleSize(boundsOpts, targetW, targetH);
                        }
                    }

                    using var imgStream = context.ContentResolver?.OpenInputStream(uri);
                    if (imgStream != null)
                    {
                        var decodeOpts = new Android.Graphics.BitmapFactory.Options { InSampleSize = sampleSize };
                        original = Android.Graphics.BitmapFactory.DecodeStream(imgStream, null, decodeOpts);
                    }

                    final = (rotation != 0 && original != null) ? RotateBitmap(original, rotation) : original;

                    var bmp = final;
                    handler.Post(() => { try { if (ReferenceEquals(_mapView, targetView)) { targetView?.SetImageBitmap(bmp); onLoaded?.Invoke(); } } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });
                }
                catch
                {
                    handler.Post(() => { try { if (ReferenceEquals(_mapView, targetView)) { targetView?.SetImageURI(uri); onLoaded?.Invoke(); } } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });
                    if (final != null && !ReferenceEquals(final, original)) final.Dispose();
                    original?.Dispose();
                }
                finally
                {
                    if (final != null && !ReferenceEquals(final, original)) original?.Dispose();
                }
            });
        }

        /// <summary>
        /// Rotate a bitmap by the given degrees
        /// </summary>
        private static Android.Graphics.Bitmap RotateBitmap(Android.Graphics.Bitmap source, float degrees)
        {
            if (degrees == 0) return source;
            
            var matrix = new Android.Graphics.Matrix();
            matrix.PostRotate(degrees);
            
            var rotated = Android.Graphics.Bitmap.CreateBitmap(
                source, 0, 0, source.Width, source.Height, matrix, true);
            
            return rotated ?? source;
        }
        
        
        private void RedrawPoints(Context context, List<DeviceMapPoint> points, 
            AndroidX.Fragment.App.FragmentManager fragmentManager, Action<DeviceMapPoint> onPointRemoved)
        {
            _pointsContainer.RemoveAllViews();
            StopAllPulses();
            _pointViews.Clear();
            _pointLabelViews.Clear();
            _pointData.Clear();
            _devicePointData.Clear();
            _sensorPointData.Clear();
            _geofencePointData.Clear();
            // Allow point labels
            _pointsContainer.SetClipChildren(false);
            _pointsContainer.SetClipToPadding(false);
            // Reset cached previous states so freshly created views are populated
            // on the next polling tick (otherwise the cache still holds the value
            // from the previous view instance and the update is skipped).
            _previousStatus.Clear();
            _previousDeviceState.Clear();
            _previousSensorValue.Clear();

            foreach (var point in points)
            {
                View? container;
                if (point.PointType == MapPointType.Device)
                {
                    var result = CreateDevicePointView(context, point, onPointRemoved);
                    container = result.container;
                    if (container != null && result.statusCircle != null)
                        _devicePointData.Add((container, result.statusCircle, result.icon!, point));
                }
                else if (point.PointType == MapPointType.Sensor)
                {
                    var result = CreateSensorPointView(context, point, onPointRemoved);
                    container = result.container;
                    if (container != null && result.icon != null && result.valueText != null)
                        _sensorPointData.Add((container, result.icon, result.valueText, point));
                }
                else if (point.PointType == MapPointType.Geofence)
                {
                    var result = CreateGeofencePointView(context, point, onPointRemoved);
                    container = result.container;
                    if (container != null && result.radar != null)
                    {
                        _geofencePointData.Add((result.radar, point));
                        result.radar.SetPaused(_animationsPaused);
                    }
                }
                else
                {
                    var result = CreateGroupPointView(context, point, fragmentManager, onPointRemoved);
                    container = result.container;
                    if (container != null && result.circle != null)
                        _pointData.Add((container, result.circle, point));
                }

                if (container != null)
                {
                    // Attach the optional label as a child of the container itself, so that
                    // drag/translate operations move icon and label as a single unit.
                    TextView? label = null;
                    if (Settings.LocationOverviewOptions.ShouldShowLabel(point) && container is FrameLayout fl)
                    {
                        label = AttachPointLabel(context, fl, point);
                    }

                    // Hide the container until UpdatePointsPosition has placed it. Otherwise the
                    // user briefly sees the freshly added point at the parent's layout default
                    // position (top-left) before the post-layout reposition kicks in, which looks
                    // like the point "jumping" once.
                    container.Visibility = ViewStates.Invisible;

                    // After the very first layout pass we re-run the positioning for this single
                    // point. A label child can trigger an extra measure/layout cycle that is not
                    // covered by the initial _pointsContainer.Post(...) below.
                    var capturedPoint = point;
                    var capturedView = container;
                    void OnFirstLayout(object? s, View.LayoutChangeEventArgs ev)
                    {
                        capturedView.LayoutChange -= OnFirstLayout;
                        RepositionSinglePoint(capturedView, capturedPoint);
                    }
                    container.LayoutChange += OnFirstLayout;

                    _pointsContainer.AddView(container);
                    _pointViews.Add(container);
                    _pointLabelViews.Add(label);
                }
            }

            _pointsContainer.Post(() => UpdatePointsPosition(points));
        }

        private void RepositionSinglePoint(View view, DeviceMapPoint point)
        {
            try
            {
                if (_mapView?.Drawable == null) return;
                if (_mapView.Width == 0 || _mapView.Height == 0) return;

                var screenP = NormalizedToScreenCoord(point.X, point.Y);
                if (screenP == null) return;
                if (float.IsNaN(screenP.X) || float.IsNaN(screenP.Y) ||
                    float.IsInfinity(screenP.X) || float.IsInfinity(screenP.Y)) return;

                float viewWidth;
                float viewHeight;
                var lp = view.LayoutParameters;
                if (lp != null && lp.Width > 0 && lp.Height > 0)
                {
                    viewWidth = lp.Width;
                    viewHeight = lp.Height;
                }
                else
                {
                    viewWidth = view.Width > 0 ? view.Width : view.MeasuredWidth;
                    viewHeight = view.Height > 0 ? view.Height : view.MeasuredHeight;
                }

                view.TranslationX = screenP.X - viewWidth / 2f;
                view.TranslationY = screenP.Y - viewHeight / 2f;
                if (view.Visibility != ViewStates.Visible)
                {
                    view.Visibility = ViewStates.Visible;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static TextView? AttachPointLabel(Context context, FrameLayout container, DeviceMapPoint p)
        {
            try
            {
                string text = ResolvePointLabelText(context, p);
                if (string.IsNullOrWhiteSpace(text)) return null;

                var baseSize = AppLayout.AppSize?.LayoutBaseSize ?? AppLayout.DpToPixel(16);
                int labelW = baseSize * 5;
                int labelH = (int)(baseSize * 1.4);
                int padH = Math.Max(baseSize / 4, AppLayout.DpToPixel(3));
                int padV = Math.Max(baseSize / 8, AppLayout.DpToPixel(1));

                var tv = new TextView(context);
                tv.Text = text;
                tv.SetTextColor(Color.White);
                tv.Gravity = GravityFlags.Center;
                tv.SetMaxLines(1);
                tv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                tv.SetPadding(padH, padV, padH, padV);

                // android:autoSizeTextType="uniform" with min 1sp and max @dimen/fontSizeSmall.
                int autoMinPx = 1;
                int autoMaxPx = context.Resources!.GetDimensionPixelSize(Resource.Dimension.fontSizeSmall);
                int autoStepPx = 1;
                AndroidX.Core.Widget.TextViewCompat.SetAutoSizeTextTypeUniformWithConfiguration(
                    tv, autoMinPx, autoMaxPx, autoStepPx, (int)Android.Util.ComplexUnitType.Px);
                // Skip AppLayoutApply restyling so colors/typeface remain consistent across tab switches.
                tv.Tag = "nostyle";

                var bg = new GradientDrawable();
                bg.SetShape(ShapeType.Rectangle);
                bg.SetCornerRadius(AppLayout.DpToPixel(4));
                bg.SetColor(Color.Argb(90, 30, 30, 30));
                bg.SetStroke(1, Color.Argb(70, 255, 255, 255));
                tv.Background = bg;

                var lp = new FrameLayout.LayoutParams(labelW, labelH)
                {
                    Gravity = GravityFlags.CenterHorizontal | GravityFlags.Bottom
                };
                tv.LayoutParameters = lp;
                // Per-type vertical offset: the visible inner element has different heights inside
                // the container, so we shift the label closer/further accordingly so it always sits
                // just below the visible icon/circle/sensor frame.
                // Sensor: label top must align with container bottom (= zero gap, no overlap).
                // Group/Device: visual element is smaller than the touch container, so centering
                // on the container bottom (labelH / 2f) with a small per-type nudge looks correct.
                float translationY = p.PointType is MapPointType.Sensor or MapPointType.Geofence
                    ? labelH
                    : labelH / 2f + AppLayout.DpToPixel(p.PointType == MapPointType.Group ? -2f : 1f);
                tv.TranslationY = translationY;

                // Ensure the label can be drawn outside the container's bounds.
                container.SetClipChildren(false);
                container.SetClipToPadding(false);

                container.AddView(tv);
                return tv;
            }
            catch { return null; }
        }

        private static string ResolvePointLabelText(Context context, DeviceMapPoint p)
        {
            if (p.PointType == MapPointType.Group)
                return GetPointRoomName(p);
            var device = DataPoolDevices.GetDevice(p.DeviceId);
            if (device == null) return string.Empty;
            if (p.PointType == MapPointType.Sensor)
            {
                return device.Label;
            }
            return device.Label;
        }

        /// <summary>
        /// Returns true for sensor types that should display a safe default state
        /// (closed / no motion) on first app load instead of the last persisted value.
        /// </summary>
        private static bool IsSafeDefaultSensorType(string? sensorType) =>
            sensorType is "Motion" or "Presence" or "Door" or "Window" or "Opening" or "DoorWindow";

        /// <summary>
        /// Room name a group point refers to (older points may still carry a built-in group).
        /// </summary>
        private static string GetPointRoomName(DeviceMapPoint p) => DevicesOverview.GetPointRoomName(p);

        private static bool IsInRoom(DeviceItem d, string room) => DevicesOverview.IsInRoom(d, room);

        private static string GetLocalizedGroupNameStatic(Context? context, DeviceGroup group)
        {
            var res = context?.Resources;
            if (res == null) return group.ToString();
            int id = res.GetIdentifier($"DeviceGroup{group}", "string", context!.PackageName);
            if (id != 0)
            {
                var s = res.GetString(id);
                if (!string.IsNullOrEmpty(s)) return s;
            }
            return group.ToString();
        }


        private (View? container, ImageView? circle) CreateGroupPointView(Context context, DeviceMapPoint p, 
            AndroidX.Fragment.App.FragmentManager fragmentManager, Action<DeviceMapPoint> onPointRemoved)
        {
            try
            {
                // Sizes scale with AppLayout.AppSize.LayoutBaseSize so points adapt to screen.
                var baseSize = Settings.LocationOverviewOptions.ScaledBaseSize();
                var touchSize = baseSize.HasValue ? baseSize.Value * 4 : AppLayout.DpToPixel(44);
                var visibleSize = baseSize.HasValue ? baseSize.Value * 2 : AppLayout.DpToPixel(20);
                
                var container = new FrameLayout(context);
                container.LayoutParameters = new FrameLayout.LayoutParams(touchSize, touchSize);
                
                // Get initial status color based on group state
                var initialStatus = GetGroupStatus(GetPointRoomName(p), isPowerButton: p.IsPowerButton);
                
                // Create the visible circle inside the container, centered
                var img = new ImageView(context);
                img.Background = GetCircleDrawable(initialStatus);
                var imgParams = new FrameLayout.LayoutParams(visibleSize, visibleSize, GravityFlags.Center);
                img.LayoutParameters = imgParams;
                container.AddView(img);
                
                // Store reference for status updates
                img.Tag = p.Group.ToString();
                
                // Pulsing animation on the visible circle.
                // Animate scaleX/scaleY together via a single ValueAnimator (instead of two
                // ObjectAnimators in an AnimatorSet) and use a HardwareLayer so the View is
                // rasterized once and only the GPU scales it each frame. This drastically
                // reduces UI-thread cost when many points are present (was a major cause of
                // "Choreographer Skipped frames" warnings).
                img.SetLayerType(LayerType.Hardware, null);
                AnimatorSet? pulseSetPoint = null;
                var pulse = ValueAnimator.OfFloat(0.9f, 1.1f);
                if (pulse is not null)
                {
                    pulse.RepeatCount = ValueAnimator.Infinite;
                    pulse.RepeatMode = ValueAnimatorRepeatMode.Reverse;
                    pulse.SetDuration(1600);
                    pulse.Update += (s, ev) =>
                {
                    var v = (float)ev.Animation!.AnimatedValue!;
                    img.ScaleX = v;
                    img.ScaleY = v;
                };
                    StartPulse(pulse, img);
                }

                // Keep the existing AnimatorSet symbol
                var set = new AnimatorSet();
                set.PlayTogether(pulse);
                
                // Short click: if IsPowerButton → open power/brightness popup; otherwise open group dialog.
                if (p.IsPowerButton)
                {
                    // Add power icon on top of the circle
                    var baseSize2 = Settings.LocationOverviewOptions.ScaledBaseSize();
                    int iconSize2 = baseSize2.HasValue ? (int)(baseSize2.Value * 1.5) : AppLayout.DpToPixel(14);
                    var powerIcon = new ImageView(context);
                    powerIcon.SetImageResource(Resource.Drawable.FABPower);
                    powerIcon.SetColorFilter(Color.White);
                    powerIcon.LayoutParameters = new FrameLayout.LayoutParams(iconSize2, iconSize2, GravityFlags.Center);
                    container.AddView(powerIcon);

                    var gestureListener = new DevicePointGestureListener(
                        onSingleTapConfirmed: () =>
                            {
                                if (_isDragging) return;
                                string room = GetPointRoomName(p);
                                // Tap only opens the popup; power is switched via the popup's power button
                                ShowBrightnessOverlayForGroup(context, container, room,
                                    onPowerOff: () =>
                                    {
                                        var devs = DataPoolDevices.Devices.Where(x => IsInRoom(x, room)).ToList();
                                        bool on = devs.Any(x => x.On);
                                        foreach (var d in devs)
                                            DataPoolDevices.SetPower(d.ID, !on);
                                    },
                                    onOpenGroup: () => ShowDevicePopup(context, p, fragmentManager, onPointRemoved));
                            },
                        onDoubleTap: null,
                        onLongPress: () =>
                        {
                            if (_isDragging) return;
                            _isDragging = true;
                            _draggedView = container;
                            _draggedPoint = p;
                            container.Parent?.RequestDisallowInterceptTouchEvent(true);
                            _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(true);
                            img.ScaleX = 1.5f;
                            img.ScaleY = 1.5f;
                            img.Background = GetDragCircleDrawable();
                            set.Cancel();
                            ShowTrashZone(context);
                        });

                    var gestureDetector = new GestureDetector(context, gestureListener);
                    gestureDetector.IsLongpressEnabled = true;

                    container.Touch += (s, e) =>
                    {
                        if (e.Event == null) return;

                        if (_addMode && !_isDragging)
                        {
                            switch (e.Event.Action)
                            {
                                case MotionEventActions.Down: e.Handled = true; break;
                                case MotionEventActions.Up:
                                    float ax = e.Event.RawX; float ay = e.Event.RawY;
                                    int[] al = new int[2]; _mapView?.GetLocationOnScreen(al);
                                    var an = TouchToNormalizedCoord(ax - al[0], ay - al[1]);
                                    if (an != null) _onPointClicked?.Invoke(an);
                                    e.Handled = true; break;
                                default: e.Handled = true; break;
                            }
                            return;
                        }

                        if (_isDragging && _draggedView == container && _draggedPoint == p)
                        {
                            container.Parent?.RequestDisallowInterceptTouchEvent(true);
                            switch (e.Event.Action)
                            {
                                case MotionEventActions.Move:
                                    int[] cl = new int[2]; _pointsContainer.GetLocationOnScreen(cl);
                                    float lx = e.Event.RawX - cl[0]; float ly = e.Event.RawY - cl[1];
                                    float vw = container.Width > 0 ? container.Width : container.MeasuredWidth;
                                    float vh = container.Height > 0 ? container.Height : container.MeasuredHeight;
                                    container.TranslationX = lx - vw / 2f; container.TranslationY = ly - vh / 2f;
                                    CheckAndUpdateTrashHover(e.Event.RawX, e.Event.RawY);
                                    e.Handled = true; break;
                                case MotionEventActions.Up:
                                case MotionEventActions.Cancel:
                                    container.Parent?.RequestDisallowInterceptTouchEvent(false);
                                    _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(false);
                                    if (_isDragging)
                                    {
                                        bool droppedOnTrash = _isOverTrash;
                                        HideTrashZone();
                                        if (droppedOnTrash)
                                        {
                                            onPointRemoved?.Invoke(p);
                                        }
                                        else
                                        {
                                            int[] ml = new int[2]; _mapView?.GetLocationOnScreen(ml);
                                            var np = TouchToNormalizedCoord(e.Event.RawX - ml[0], e.Event.RawY - ml[1]);
                                            if (np != null) { p.X = np.X; p.Y = np.Y; _onPointMoved?.Invoke(p); }
                                            img.ScaleX = 1.0f; img.ScaleY = 1.0f;
                                            img.Background = GetCircleDrawable(GetGroupStatus(GetPointRoomName(p), isPowerButton: p.IsPowerButton));
                                            set.Start();
                                        }
                                        _isDragging = false; _draggedView = null; _draggedPoint = null;
                                    }
                                    e.Handled = true; break;
                                default: e.Handled = false; break;
                            }
                        }
                        else
                        {
                            gestureDetector.OnTouchEvent(e.Event);
                            e.Handled = true;
                        }
                    };
                }
                else
                {
                // Short click opens popup - on container for larger touch area
                container.Click += (s, e) => 
                {
                    if (!_isDragging)
                    {
                        ShowDevicePopup(context, p, fragmentManager, onPointRemoved);
                    }
                };

                // Long click starts drag mode - on container for larger touch area
                container.LongClick += (s, e) =>
                {
                    _isDragging = true;
                    _draggedView = container;
                    _draggedPoint = p;

                    // IMPORTANT: Tell parent views (RecyclerView, ScrollView) to NOT intercept touch events
                    // This allows the point to be dragged without the parent scrolling
                    container.Parent?.RequestDisallowInterceptTouchEvent(true);
                    _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(true);

                    // Visual feedback - scale up and change color
                    img.ScaleX = 1.5f;
                    img.ScaleY = 1.5f;
                    img.Background = GetDragCircleDrawable();

                    // Stop pulsing animation
                    set.Cancel();
                    ShowTrashZone(context);
                };
                
                // Handle touch for dragging - on container
                container.Touch += (s, e) =>
                {
                    if (e.Event == null) return;

                    // In add mode (not dragging): forward touch to add-point logic
                    // Without this, the clickable container consumes the event and
                    // OnPointsContainerTouch never fires, preventing new point placement.
                    if (_addMode && !_isDragging)
                    {
                        switch (e.Event.Action)
                        {
                            case MotionEventActions.Down:
                                e.Handled = true;
                                break;
                            case MotionEventActions.Up:
                                float addTouchX = e.Event.RawX;
                                float addTouchY = e.Event.RawY;
                                int[] addMapLoc = new int[2];
                                _mapView?.GetLocationOnScreen(addMapLoc);
                                var addNormalized = TouchToNormalizedCoord(
                                    addTouchX - addMapLoc[0], addTouchY - addMapLoc[1]);
                                if (addNormalized != null)
                                {
                                    _onPointClicked?.Invoke(addNormalized);
                                }
                                e.Handled = true;
                                break;
                            default:
                                e.Handled = true;
                                break;
                        }
                        return;
                    }

                    if (_isDragging && _draggedView == container && _draggedPoint == p)
                    {
                        // Keep telling parents not to intercept while dragging
                        container.Parent?.RequestDisallowInterceptTouchEvent(true);

                        switch (e.Event.Action)
                        {
                            case MotionEventActions.Move:
                                // Get touch position relative to points container
                                float touchX = e.Event.RawX;
                                float touchY = e.Event.RawY;

                                // Convert to container coordinates
                                int[] containerLocation = new int[2];
                                _pointsContainer.GetLocationOnScreen(containerLocation);

                                float localX = touchX - containerLocation[0];
                                float localY = touchY - containerLocation[1];

                                // Update view position (center the container on touch)
                                float viewWidth = container.Width > 0 ? container.Width : container.MeasuredWidth;
                                float viewHeight = container.Height > 0 ? container.Height : container.MeasuredHeight;

                                container.TranslationX = localX - viewWidth / 2f;
                                container.TranslationY = localY - viewHeight / 2f;
                                CheckAndUpdateTrashHover(touchX, touchY);
                                e.Handled = true;
                                break;

                            case MotionEventActions.Up:
                            case MotionEventActions.Cancel:
                                // Re-enable parent touch interception
                                container.Parent?.RequestDisallowInterceptTouchEvent(false);
                                _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(false);

                                if (_isDragging)
                                {
                                    bool droppedOnTrash = _isOverTrash;
                                    HideTrashZone();

                                    if (!droppedOnTrash)
                                    {
                                        // Calculate final normalized position
                                        float finalTouchX = e.Event.RawX;
                                        float finalTouchY = e.Event.RawY;

                                        int[] mapLocation = new int[2];
                                        _mapView?.GetLocationOnScreen(mapLocation);

                                        float mapLocalX = finalTouchX - mapLocation[0];
                                        float mapLocalY = finalTouchY - mapLocation[1];

                                        var normalizedPos = TouchToNormalizedCoord(mapLocalX, mapLocalY);

                                        if (normalizedPos != null)
                                        {
                                            // Update point position
                                            p.X = normalizedPos.X;
                                            p.Y = normalizedPos.Y;

                                            // Notify that point was moved
                                            _onPointMoved?.Invoke(p);
                                        }
                                    }

                                    // Reset visual state with current group status color
                                    img.ScaleX = 1.0f;
                                    img.ScaleY = 1.0f;
                                    img.Background = GetCircleDrawable(GetGroupStatus(GetPointRoomName(p), isPowerButton: p.IsPowerButton));

                                    // Restart pulsing animation
                                    set.Start();

                                    _isDragging = false;
                                    _draggedView = null;
                                    _draggedPoint = null;

                                    if (droppedOnTrash)
                                        onPointRemoved?.Invoke(p);
                                }
                                e.Handled = true;
                                break;

                            default:
                                e.Handled = false;
                                break;
                        }
                    }
                    else
                    {
                        e.Handled = false;
                    }
                };
                } // end else (not IsPowerButton)

                return (container, img);
            }
            catch (Exception)
            {
                return (null, null);
            }
        }
        
        private void ShowTrashZone(Context context)
        {
            try
            {
                if (_trashZoneView != null) return;
                int qcSize = (AppLayout.AppSize?.LayoutBaseSize ?? AppLayout.DpToPixel(8)) * 7;
                int iconSize = AppLayout.DpToPixel(22);

                var trash = new FrameLayout(context);
                trash.Background = CreateQuarterCircleBackground(qcSize,
                    Color.Argb(180, 180, 30, 30), Color.White, 2);

                var icon = new ImageView(context);
                icon.SetImageResource(Android.Resource.Drawable.IcMenuDelete);
                icon.SetColorFilter(Color.White);
                var iconLp = new FrameLayout.LayoutParams(iconSize, iconSize);
                iconLp.Gravity = GravityFlags.Bottom | GravityFlags.End;
                iconLp.BottomMargin = AppLayout.DpToPixel(14);
                iconLp.RightMargin = AppLayout.DpToPixel(12);
                icon.LayoutParameters = iconLp;
                trash.AddView(icon);

                var lp = new FrameLayout.LayoutParams(qcSize, qcSize);
                lp.Gravity = GravityFlags.Bottom | GravityFlags.End;
                trash.LayoutParameters = lp;

                _trashZoneView = trash;
                _pointsContainer.AddView(_trashZoneView);
                _onDragStateChanged?.Invoke(true);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void HideTrashZone()
        {
            try
            {
                if (_trashZoneView != null)
                {
                    _pointsContainer.RemoveView(_trashZoneView);
                    _trashZoneView = null;
                }
                _isOverTrash = false;
                _onDragStateChanged?.Invoke(false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private bool CheckAndUpdateTrashHover(float rawX, float rawY)
        {
            try
            {
                if (_trashZoneView == null) return false;

                // Hit test: distance from bottom-right corner of _pointsContainer
                int[] containerLoc = new int[2];
                _pointsContainer.GetLocationOnScreen(containerLoc);
                float cornerX = containerLoc[0] + _pointsContainer.Width;
                float cornerY = containerLoc[1] + _pointsContainer.Height;
                float dx = rawX - cornerX;
                float dy = rawY - cornerY;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                int radius = _trashZoneView.Height > 0 ? _trashZoneView.Height : (AppLayout.AppSize?.LayoutBaseSize ?? AppLayout.DpToPixel(8)) * 7;

                bool isOver = dist <= radius;
                if (isOver != _isOverTrash)
                {
                    _isOverTrash = isOver;
                    _trashZoneView.Background = CreateQuarterCircleBackground(
                        radius,
                        isOver ? Color.Argb(220, 220, 50, 50) : Color.Argb(180, 180, 30, 30),
                        Color.White, isOver ? 3 : 2);
                }
                return isOver;
            }
            catch (Exception) { return false; }
        }

        private static Drawable CreateQuarterCircleBackground(int sizePx, Color fill, Color stroke, int strokeWidth)
        {
            try
            {
                var bmp = Android.Graphics.Bitmap.CreateBitmap(sizePx, sizePx,
                    Android.Graphics.Bitmap.Config.Argb8888!);
                var canvas = new Android.Graphics.Canvas(bmp);

                using var fillPaint = new Android.Graphics.Paint(Android.Graphics.PaintFlags.AntiAlias);
                fillPaint.Color = fill;
                fillPaint.SetStyle(Android.Graphics.Paint.Style.Fill);

                using var strokePaint = new Android.Graphics.Paint(Android.Graphics.PaintFlags.AntiAlias);
                strokePaint.Color = stroke;
                strokePaint.SetStyle(Android.Graphics.Paint.Style.Stroke);
                strokePaint.StrokeWidth = strokeWidth;

                // Quarter circle: center at bottom-right corner (sizePx, sizePx)
                // Arc from top (sizePx,0) sweeping 90 counter-clockwise to left (0, sizePx)
                var path = new Android.Graphics.Path();
                path.MoveTo(sizePx, sizePx);
                path.LineTo(sizePx, 0);
                path.ArcTo(new Android.Graphics.RectF(0, 0, 2 * sizePx, 2 * sizePx), -90, -90);
                path.Close();

                canvas.DrawPath(path, fillPaint);
                canvas.DrawPath(path, strokePaint);

                return new Android.Graphics.Drawables.BitmapDrawable(null, bmp);
            }
            catch
            {
                var fallback = new GradientDrawable();
                fallback.SetShape(ShapeType.Oval);
                fallback.SetColor(fill);
                return fallback;
            }
        }

        /// <summary>
        /// Get a highlighted circle drawable for dragging state
        /// </summary>
        private static Drawable GetDragCircleDrawable()
        {
            var shape = new GradientDrawable();
            shape.SetShape(ShapeType.Oval);
            shape.SetColor(Color.ParseColor("#FF4444FF")); // Blue for dragging
            shape.SetStroke(3, Color.White);
            return shape;
        }

        /// <summary>
        /// Creates a device map point: colored circle + power icon, click toggles power,
        /// long-click shows brightness slider (if supported) or starts drag.
        /// </summary>
        private (View? container, ImageView? statusCircle, ImageView? icon) CreateDevicePointView(
            Context context, DeviceMapPoint p, Action<DeviceMapPoint> onPointRemoved)
        {
            try
            {
                // Sizes scale with AppLayout.AppSize.LayoutBaseSize so points adapt to screen.
                var baseSize = Settings.LocationOverviewOptions.ScaledBaseSize();
                var touchSize = baseSize.HasValue ? baseSize.Value * 4 : AppLayout.DpToPixel(44);
                var circleSize = baseSize.HasValue ? baseSize.Value * 2 : AppLayout.DpToPixel(20);
                var iconSize = baseSize.HasValue ? (int)(baseSize.Value * 1.5) : AppLayout.DpToPixel(14);

                var device = DataPoolDevices.GetDevice(p.DeviceId);
                bool isOn = device?.On ?? false;
                bool isOnline = device?.IsOnline ?? false;

                var container = new FrameLayout(context);
                container.LayoutParameters = new FrameLayout.LayoutParams(touchSize, touchSize);

                var circle = new ImageView(context);
                Color? initialTint = (device != null && device.IsColorLight && isOn && !DeviceAlbumAdapter.IsUnknownLightColor(device.LightColor))
                    ? device.LightColor
                    : (Color?)null;
                circle.Background = GetDeviceCircleDrawable(isOn, isOnline, initialTint);
                circle.LayoutParameters = new FrameLayout.LayoutParams(circleSize, circleSize, GravityFlags.Center);
                container.AddView(circle);

                var icon = new ImageView(context);
                icon.SetImageResource(Resource.Drawable.FABPower);
                icon.SetColorFilter(Color.White);
                icon.LayoutParameters = new FrameLayout.LayoutParams(iconSize, iconSize, GravityFlags.Center);
                container.AddView(icon);

                // Pulsing animation: animate the whole container once per frame instead of
                // running 4 separate ObjectAnimators on circle + icon. Hardware layer keeps
                // the rasterized view cached so only the GPU performs the scale.
                AnimatorSet? pulseSet = null;
                var pulse = ValueAnimator.OfFloat(0.9f, 1.1f);
                if (pulse is not null)
                {
                    pulse.RepeatCount = ValueAnimator.Infinite;
                    pulse.RepeatMode = ValueAnimatorRepeatMode.Reverse;
                    pulse.SetDuration(1600);
                    pulse.Update += (s, ev) =>
                    {
                        var v = (float)ev.Animation!.AnimatedValue!;
                        circle.ScaleX = v;
                        circle.ScaleY = v;
                        icon.ScaleX = v;
                        icon.ScaleY = v;
                    };
                    StartPulse(pulse, circle);

                    pulseSet = new AnimatorSet();
                    pulseSet.PlayTogether(pulse);
                }

                // Gesture detection: single-tap = power toggle (+ brightness popup),
                // double-tap = color picker (RGB/RGBW), long-press = start drag.
                void StartDrag()
                {
                    if (_isDragging) return;
                    _isDragging = true;
                    _draggedView = container;
                    _draggedPoint = p;
                    container.Parent?.RequestDisallowInterceptTouchEvent(true);
                    _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(true);
                    container.ScaleX = 1.3f;
                    container.ScaleY = 1.3f;
                    try { pulseSet?.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    circle.ScaleX = 1f; circle.ScaleY = 1f;
                    icon.ScaleX = 1f; icon.ScaleY = 1f;
                    ShowTrashZone(context);
                }

                var gestureListener = new DevicePointGestureListener(
                    onSingleTapConfirmed: () =>
                    {
                        if (_isDragging) return;
                        HandleDeviceTap(context, container, p.DeviceId!);
                    },
                    onDoubleTap: null,
                    onLongPress: StartDrag);

                var gestureDetector = new GestureDetector(context, gestureListener);
                gestureDetector.IsLongpressEnabled = true;

                container.Touch += (s, e) =>
                {
                    if (e.Event == null) return;

                    if (_addMode && !_isDragging)
                    {
                        switch (e.Event.Action)
                        {
                            case MotionEventActions.Down: e.Handled = true; break;
                            case MotionEventActions.Up:
                                float ax = e.Event.RawX; float ay = e.Event.RawY;
                                int[] al = new int[2]; _mapView?.GetLocationOnScreen(al);
                                var an = TouchToNormalizedCoord(ax - al[0], ay - al[1]);
                                if (an != null) _onPointClicked?.Invoke(an);
                                e.Handled = true; break;
                            default: e.Handled = true; break;
                        }
                        return;
                    }

                    if (!_isDragging)
                    {
                        gestureDetector.OnTouchEvent(e.Event);
                        e.Handled = true;
                        return;
                    }

                    if (_isDragging && _draggedView == container && _draggedPoint == p)
                    {
                        container.Parent?.RequestDisallowInterceptTouchEvent(true);
                        switch (e.Event.Action)
                        {
                            case MotionEventActions.Move:
                                int[] cl = new int[2]; _pointsContainer.GetLocationOnScreen(cl);
                                float lx = e.Event.RawX - cl[0]; float ly = e.Event.RawY - cl[1];
                                float vw = container.Width > 0 ? container.Width : container.MeasuredWidth;
                                float vh = container.Height > 0 ? container.Height : container.MeasuredHeight;
                                container.TranslationX = lx - vw / 2f; container.TranslationY = ly - vh / 2f;
                                CheckAndUpdateTrashHover(e.Event.RawX, e.Event.RawY);
                                e.Handled = true; break;
                            case MotionEventActions.Up:
                            case MotionEventActions.Cancel:
                                container.Parent?.RequestDisallowInterceptTouchEvent(false);
                                _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(false);
                                if (_isDragging)
                                {
                                    bool droppedOnTrash = _isOverTrash;
                                    HideTrashZone();
                                    container.ScaleX = 1.0f; container.ScaleY = 1.0f;
                                    if (droppedOnTrash)
                                    {
                                        onPointRemoved?.Invoke(p);
                                    }
                                    else
                                    {
                                        int[] ml = new int[2]; _mapView?.GetLocationOnScreen(ml);
                                        var np = TouchToNormalizedCoord(e.Event.RawX - ml[0], e.Event.RawY - ml[1]);
                                        if (np != null) { p.X = np.X; p.Y = np.Y; _onPointMoved?.Invoke(p); }
                                        try { pulseSet?.Start(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                    }
                                    _isDragging = false; _draggedView = null; _draggedPoint = null;
                                }
                                e.Handled = true; break;
                            default: e.Handled = false; break;
                        }
                    }
                    else { e.Handled = false; }
                };

                return (container, circle, icon);
            }
            catch (Exception) { return (null, null, null); }
        }

        private const float GeofenceMinSize = 0.15f;
        private const float GeofenceMaxSize = 1f;

        private int GeofenceReferenceSize()
        {
            int w = _mapView?.Width ?? 0, h = _mapView?.Height ?? 0;
            if (w <= 0 || h <= 0) { w = _pointsContainer.Width; h = _pointsContainer.Height; }
            int min = Math.Min(w, h);
            return min > 0 ? min : AppLayout.DpToPixel(300);
        }

        /// <summary>
        /// Creates a geofence radar map point. Long-press moves it, the corner handle resizes it
        /// (from a small corner radar up to the full floor plan area).
        /// </summary>
        private (View? container, GeofenceRadarView? radar) CreateGeofencePointView(
            Context context, DeviceMapPoint p, Action<DeviceMapPoint> onPointRemoved)
        {
            try
            {
                int refSize = GeofenceReferenceSize();
                p.Size = Math.Clamp(p.Size, GeofenceMinSize, GeofenceMaxSize);
                int size = (int)(refSize * p.Size);

                var container = new FrameLayout(context);
                container.LayoutParameters = new FrameLayout.LayoutParams(size, size);

                var radar = new GeofenceRadarView(context);
                radar.LayoutParameters = new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
                var device = DataPoolDevices.GetDevice(p.DeviceId);
                if (device != null)
                    radar.SetData(DataPoolDevices.GetGeofenceBlips(device.ID), device.On, device.IsOnline);
                container.AddView(radar);

                // Resize handle (bottom-right corner)
                int handleTouch = AppLayout.DpToPixel(32);
                int handleVisible = AppLayout.DpToPixel(14);
                var handle = new FrameLayout(context);
                handle.LayoutParameters = new FrameLayout.LayoutParams(handleTouch, handleTouch, GravityFlags.Bottom | GravityFlags.End);
                var handleDot = new View(context);
                var handleBg = new GradientDrawable();
                handleBg.SetShape(ShapeType.Oval);
                handleBg.SetColor(Color.Argb(140, 30, 30, 30));
                handleBg.SetStroke(AppLayout.DpToPixel(2), Color.Argb(200, 255, 255, 255));
                handleDot.Background = handleBg;
                handleDot.LayoutParameters = new FrameLayout.LayoutParams(handleVisible, handleVisible, GravityFlags.Center);
                handle.AddView(handleDot);
                handle.Visibility = ViewStates.Gone;
                container.AddView(handle);

                // Handle appears after long-press and hides again after a few seconds without use
                void HideHandle() => handle.Visibility = ViewStates.Gone;
                void ScheduleHideHandle()
                {
                    handle.RemoveCallbacks(HideHandle);
                    handle.PostDelayed(HideHandle, 4000);
                }

                float resizeStartRawX = 0, resizeStartRawY = 0;
                int resizeStartSize = size;
                handle.Touch += (s, e) =>
                {
                    if (e.Event == null || _addMode || _isDragging) { e.Handled = false; return; }
                    switch (e.Event.Action)
                    {
                        case MotionEventActions.Down:
                            resizeStartRawX = e.Event.RawX;
                            resizeStartRawY = e.Event.RawY;
                            resizeStartSize = container.LayoutParameters?.Width ?? size;
                            handle.RemoveCallbacks(HideHandle);
                            container.Parent?.RequestDisallowInterceptTouchEvent(true);
                            _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(true);
                            _onDragStateChanged?.Invoke(true);
                            e.Handled = true; break;
                        case MotionEventActions.Move:
                        {
                            // Radar stays centered on its point, so a corner shift counts twice
                            float delta = ((e.Event.RawX - resizeStartRawX) + (e.Event.RawY - resizeStartRawY));
                            int reference = GeofenceReferenceSize();
                            int newSize = (int)Math.Clamp(resizeStartSize + delta,
                                reference * GeofenceMinSize, reference * GeofenceMaxSize);
                            if (container.LayoutParameters is FrameLayout.LayoutParams lp && lp.Width != newSize)
                            {
                                lp.Width = newSize; lp.Height = newSize;
                                container.LayoutParameters = lp;
                                RepositionSinglePoint(container, p);
                            }
                            e.Handled = true; break;
                        }
                        case MotionEventActions.Up:
                        case MotionEventActions.Cancel:
                            container.Parent?.RequestDisallowInterceptTouchEvent(false);
                            _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(false);
                            _onDragStateChanged?.Invoke(false);
                            int finalSize = container.LayoutParameters?.Width ?? size;
                            p.Size = Math.Clamp((float)finalSize / GeofenceReferenceSize(), GeofenceMinSize, GeofenceMaxSize);
                            _onPointMoved?.Invoke(p);
                            ScheduleHideHandle();
                            e.Handled = true; break;
                        default: e.Handled = true; break;
                    }
                };

                void StartDrag()
                {
                    if (_isDragging) return;
                    _isDragging = true;
                    _draggedView = container;
                    _draggedPoint = p;
                    container.Parent?.RequestDisallowInterceptTouchEvent(true);
                    _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(true);
                    container.Alpha = 0.7f;
                    handle.RemoveCallbacks(HideHandle);
                    handle.Visibility = ViewStates.Visible;
                    ShowTrashZone(context);
                }

                var gestureListener = new DevicePointGestureListener(
                    onSingleTapConfirmed: () => { },
                    onDoubleTap: null,
                    onLongPress: StartDrag);
                var gestureDetector = new GestureDetector(context, gestureListener);
                gestureDetector.IsLongpressEnabled = true;

                container.Touch += (s, e) =>
                {
                    if (e.Event == null) return;

                    if (_addMode && !_isDragging)
                    {
                        switch (e.Event.Action)
                        {
                            case MotionEventActions.Down: e.Handled = true; break;
                            case MotionEventActions.Up:
                                float ax = e.Event.RawX; float ay = e.Event.RawY;
                                int[] al = new int[2]; _mapView?.GetLocationOnScreen(al);
                                var an = TouchToNormalizedCoord(ax - al[0], ay - al[1]);
                                if (an != null) _onPointClicked?.Invoke(an);
                                e.Handled = true; break;
                            default: e.Handled = true; break;
                        }
                        return;
                    }

                    if (!_isDragging)
                    {
                        gestureDetector.OnTouchEvent(e.Event);
                        e.Handled = true;
                        return;
                    }

                    if (_draggedView == container && _draggedPoint == p)
                    {
                        container.Parent?.RequestDisallowInterceptTouchEvent(true);
                        switch (e.Event.Action)
                        {
                            case MotionEventActions.Move:
                                int[] cl = new int[2]; _pointsContainer.GetLocationOnScreen(cl);
                                float lx = e.Event.RawX - cl[0]; float ly = e.Event.RawY - cl[1];
                                float vw = container.LayoutParameters?.Width ?? container.Width;
                                float vh = container.LayoutParameters?.Height ?? container.Height;
                                container.TranslationX = lx - vw / 2f; container.TranslationY = ly - vh / 2f;
                                CheckAndUpdateTrashHover(e.Event.RawX, e.Event.RawY);
                                e.Handled = true; break;
                            case MotionEventActions.Up:
                            case MotionEventActions.Cancel:
                                container.Parent?.RequestDisallowInterceptTouchEvent(false);
                                _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(false);
                                bool droppedOnTrash = _isOverTrash;
                                HideTrashZone();
                                container.Alpha = 1f;
                                ScheduleHideHandle();
                                if (droppedOnTrash)
                                {
                                    onPointRemoved?.Invoke(p);
                                }
                                else
                                {
                                    int[] ml = new int[2]; _mapView?.GetLocationOnScreen(ml);
                                    var np = TouchToNormalizedCoord(e.Event.RawX - ml[0], e.Event.RawY - ml[1]);
                                    if (np != null) { p.X = np.X; p.Y = np.Y; _onPointMoved?.Invoke(p); }
                                }
                                _isDragging = false; _draggedView = null; _draggedPoint = null;
                                e.Handled = true; break;
                            default: e.Handled = false; break;
                        }
                    }
                    else { e.Handled = false; }
                };

                return (container, radar);
            }
            catch (Exception) { return (null, null); }
        }

        /// <summary>
        /// Creates a sensor map point: icon + value text stacked, long-click to drag.
        /// </summary>
        private (View? container, ImageView? icon, TextView? valueText) CreateSensorPointView(
            Context context, DeviceMapPoint p, Action<DeviceMapPoint> onPointRemoved)
        {
            try
            {
                var device = DataPoolDevices.GetDevice(p.DeviceId);
                var sensor = ResolveSensor(device, p);

                // Sizes scale with AppLayout.AppSize.LayoutBaseSize so sensor points adapt to screen.
                var baseSize = Settings.LocationOverviewOptions.ScaledBaseSize();
                int iconSize = baseSize.HasValue ? (int)(baseSize.Value * 0.9) : AppLayout.DpToPixel(18);
                int containerW = baseSize.HasValue ? (int)(baseSize.Value * 2.5) : AppLayout.DpToPixel(52);
                int containerH = baseSize.HasValue ? baseSize.Value * 3 : AppLayout.DpToPixel(60);
                int padding = baseSize.HasValue ? (int)(baseSize.Value * 0.2) : AppLayout.DpToPixel(4);

                var container = new FrameLayout(context);
                container.LayoutParameters = new FrameLayout.LayoutParams(containerW, containerH);

                var bg = new GradientDrawable();
                bg.SetShape(ShapeType.Rectangle);
                bg.SetCornerRadius(AppLayout.DpToPixel(6));
                container.Background = bg;
                ApplySensorStatusBackground(bg, sensor);

                var stack = new LinearLayout(context) { Orientation = Orientation.Vertical };
                stack.LayoutParameters = new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent,
                    ViewGroup.LayoutParams.MatchParent);
                stack.SetGravity(GravityFlags.Center);
                stack.SetPadding(padding, padding, padding, padding);
                container.AddView(stack);

                var imgView = new ImageView(context);
                // On first app load show the safe default state for motion/door/window sensors
                // (no motion / closed) instead of a potentially stale persisted value.
                string? initialSensorValue = (DevicesOverview.IsFirstAppLoad && IsSafeDefaultSensorType(sensor?.Type))
                    ? null
                    : sensor?.Value;
                int iconRes = sensor != null
                    ? (sensor.Type == SensorTypes.Temperature && initialSensorValue is not null
                        ? DeviceAlbumAdapter.GetTemperatureSensorIcon(sensor, initialSensorValue)
                        : DeviceAlbumAdapter.GetDynamicSensorIcon(sensor.Type, initialSensorValue))
                    : Resource.Drawable.devicegauge;
                imgView.SetImageResource(iconRes);
                imgView.SetColorFilter(Color.White);
                var imgParams = new LinearLayout.LayoutParams(iconSize, iconSize);
                imgParams.Gravity = GravityFlags.CenterHorizontal;
                imgView.LayoutParameters = imgParams;
                stack.AddView(imgView);

                var tv = new TextView(context);
                string? initialDisplayValue = (DevicesOverview.IsFirstAppLoad && IsSafeDefaultSensorType(sensor?.Type))
                    ? null
                    : sensor?.Value;
                tv.Text = sensor != null && !string.IsNullOrEmpty(initialDisplayValue) ? sensor.FullValue : "\u2014";
                tv.SetTextColor(Color.White);
                tv.SetMaxLines(1);
                tv.Gravity = GravityFlags.Center;
                // Skip AppLayoutApply restyling: it would reset Typeface and break the auto-size
                // configuration when the user switches tabs and returns to the overview.
                tv.Tag = "nostyle";
                int autoMaxPx = context.Resources?.GetDimensionPixelSize(Resource.Dimension.fontSizeSmall) ?? AppLayout.DpToPixel(14);
                AndroidX.Core.Widget.TextViewCompat.SetAutoSizeTextTypeUniformWithConfiguration(
                    tv, 1, autoMaxPx, 1, (int)Android.Util.ComplexUnitType.Px);
                var tvParams = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent,
                    ViewGroup.LayoutParams.WrapContent);
                tvParams.TopMargin = AppLayout.DpToPixel(2);
                tv.LayoutParameters = tvParams;
                stack.AddView(tv);

                container.LongClick += (s, e) =>
                {
                    _isDragging = true;
                    _draggedView = container;
                    _draggedPoint = p;
                    container.Parent?.RequestDisallowInterceptTouchEvent(true);
                    _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(true);
                    container.Alpha = 0.6f;
                    ShowTrashZone(context);
                };

                container.Touch += (s, e) =>
                {
                    if (e.Event == null) return;

                    if (_addMode && !_isDragging)
                    {
                        switch (e.Event.Action)
                        {
                            case MotionEventActions.Down: e.Handled = true; break;
                            case MotionEventActions.Up:
                                float ax = e.Event.RawX; float ay = e.Event.RawY;
                                int[] al = new int[2]; _mapView?.GetLocationOnScreen(al);
                                var an = TouchToNormalizedCoord(ax - al[0], ay - al[1]);
                                if (an != null) _onPointClicked?.Invoke(an);
                                e.Handled = true; break;
                            default: e.Handled = true; break;
                        }
                        return;
                    }

                    if (_isDragging && _draggedView == container && _draggedPoint == p)
                    {
                        container.Parent?.RequestDisallowInterceptTouchEvent(true);
                        switch (e.Event.Action)
                        {
                            case MotionEventActions.Move:
                                int[] cl = new int[2]; _pointsContainer.GetLocationOnScreen(cl);
                                float lx = e.Event.RawX - cl[0]; float ly = e.Event.RawY - cl[1];
                                float vw = container.Width > 0 ? container.Width : container.MeasuredWidth;
                                float vh = container.Height > 0 ? container.Height : container.MeasuredHeight;
                                container.TranslationX = lx - vw / 2f; container.TranslationY = ly - vh / 2f;
                                CheckAndUpdateTrashHover(e.Event.RawX, e.Event.RawY);
                                e.Handled = true; break;
                            case MotionEventActions.Up:
                            case MotionEventActions.Cancel:
                                container.Parent?.RequestDisallowInterceptTouchEvent(false);
                                _pointsContainer.Parent?.RequestDisallowInterceptTouchEvent(false);
                                if (_isDragging)
                                {
                                    bool droppedOnTrash = _isOverTrash;
                                    HideTrashZone();
                                    container.Alpha = 1.0f;
                                    if (droppedOnTrash)
                                    {
                                        onPointRemoved?.Invoke(p);
                                    }
                                    else
                                    {
                                        int[] ml = new int[2]; _mapView?.GetLocationOnScreen(ml);
                                        var np = TouchToNormalizedCoord(e.Event.RawX - ml[0], e.Event.RawY - ml[1]);
                                        if (np != null) { p.X = np.X; p.Y = np.Y; _onPointMoved?.Invoke(p); }
                                    }
                                    _isDragging = false; _draggedView = null; _draggedPoint = null;
                                }
                                e.Handled = true; break;
                            default: e.Handled = false; break;
                        }
                    }
                    else { e.Handled = false; }
                };

                return (container, imgView, tv);
            }
            catch (Exception) { return (null, null, null); }
        }

        /// <summary>
        /// Shows a vertical brightness slider as a PopupWindow near the given anchor view.
        /// When onPowerOff is provided, a power-off button appears at the top of the popup.
        /// </summary>
        public static void ShowBrightnessOverlay(Context context, View anchor, string deviceId, Action? onPowerOff = null)
        {
            try
            {
                var device = DataPoolDevices.GetDevice(deviceId);
                if (device == null) return;

                ShowBrightnessOverlayInternal(context, anchor,
                    initialBrightness: device.LightBrightness,
                    onBrightnessChanged: brightness => DataPoolDevices.SetBrightness(deviceId, brightness),
                    onPowerOff: onPowerOff,
                    device: device,
                    showSlider: device.SupportsBrightness && !device.HideBrightnessSlider);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Tap on a device: its control popup, or switching plus the brightness/color popup (same as on the floor plan).
        /// Locks are locked directly and asked for confirmation before unlocking.
        /// With switchBeforePopup=false, devices with a popup (slider, color, effects) are not switched by the tap, only the popup opens.
        /// </summary>
        internal static void HandleDeviceTap(Context context, View anchor, string deviceId, bool switchBeforePopup = true)
        {
            try
            {
                var d = DataPoolDevices.GetDevice(deviceId);
                if (d == null) return;
                if (d.Type == DeviceType.Lock)
                {
                    if (!d.On) { DataPoolDevices.SetPower(deviceId, true); return; }
                    string yes = context.GetString(Resource.String.Yes);
                    new Dialogs(context).QuestionBox(d.NetworkName, context.GetString(Resource.String.UnlockQuestion), yes, context.GetString(Resource.String.No))
                        .ContinueWith(t => { if (t.Result == yes) DataPoolDevices.SetPower(deviceId, false); });
                    return;
                }
                // Device-specific controls (same as on the device tile); TRV keeps its slider without power button
                if (DeviceControlPopup.ShowForOverview(context, anchor, deviceId))
                    return;
                bool dimmable = d.SupportsBrightness && !d.HideBrightnessSlider;
                // Pure on/off device (no slider, color or effect): toggling is enough
                bool hasPopup = !(d.HideBrightnessSlider || (!dimmable && !d.IsColorOrCtLight && !(d.IsOnline && d.SupportsEffects)));
                // Switch as before (dimmable+on keeps state), then always show the popup
                if ((!d.On || !dimmable) && (switchBeforePopup || !hasPopup))
                {
                    if (d.ConfirmSwitching)
                    {
                        PowerConfirm.Run(context, d, !d.On, () => DataPoolDevices.SetPower(deviceId, !d.On));
                        return;
                    }
                    DataPoolDevices.SetPower(deviceId, !d.On);
                }
                if (!hasPopup)
                    return;
                ShowBrightnessOverlay(context, anchor, deviceId,
                    onPowerOff: () =>
                    {
                        var cur = DataPoolDevices.GetDevice(deviceId);
                        if (cur != null) PowerConfirm.Run(context, cur, !cur.On, () => DataPoolDevices.SetPower(deviceId, !cur.On));
                    });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Shows a vertical brightness slider for all brightness-capable devices in a group.
        /// When onPowerOff is provided, a power-off button appears at the top of the popup.
        /// </summary>
        internal static void ShowBrightnessOverlayForGroup(Context context, View anchor, string room, Action? onPowerOff = null, Action? onOpenGroup = null)
        {
            try
            {
                var brightnessDevices = DataPoolDevices.GetDevices()
                    .Where(d => IsInRoom(d, room) && !d.HasTargetTemperature && d.SupportsBrightness && !d.HideBrightnessSlider)
                    .ToList();

                var trvDevices = DataPoolDevices.GetDevices()
                    .Where(d => IsInRoom(d, room) && d.HasTargetTemperature)
                    .ToList();

                var colorDevices = DataPoolDevices.GetDevices()
                    .Where(d => IsInRoom(d, room) && (d.IsOnline || d.IgnoreConnectionStatus) && d.IsColorLight)
                    .ToList();

                int initialBrightness = brightnessDevices.FirstOrDefault()?.LightBrightness ?? 254;
                ShowBrightnessOverlayInternal(context, anchor,
                    colorTargets: colorDevices,
                    initialBrightness: initialBrightness,
                    onBrightnessChanged: brightness =>
                    {
                        foreach (var d in DataPoolDevices.GetDevices()
                            .Where(x => IsInRoom(x, room) && !x.HasTargetTemperature && x.SupportsBrightness && !x.HideBrightnessSlider))
                        {
                            DataPoolDevices.SetBrightness(d.ID, brightness);
                        }
                    },
                    onPowerOff: onPowerOff,
                    onOpenGroup: onOpenGroup,
                    showSlider: brightnessDevices.Count > 0,
                    showTemperature: trvDevices.Count > 0,
                    initialTemperature: trvDevices.FirstOrDefault()?.TargetTemperature ?? 20f,
                    onTemperatureChanged: temperature =>
                    {
                        foreach (var d in DataPoolDevices.GetDevices().Where(x => IsInRoom(x, room) && x.HasTargetTemperature))
                            DataPoolDevices.SetTargetTemperature(d.ID, temperature);
                    });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Core implementation of the brightness slider popup.
        /// When onPowerOff is provided, a power-off button is rendered above the slider.
        /// </summary>
        private static void ShowBrightnessOverlayInternal(Context context, View anchor, int initialBrightness, Action<byte> onBrightnessChanged, Action? onPowerOff = null, DeviceItem? device = null, Action? onOpenGroup = null, bool showSlider = true, bool showTemperature = false, float initialTemperature = 20f, Action<float>? onTemperatureChanged = null, IReadOnlyList<DeviceItem>? colorTargets = null)
        {
            try
            {
                bool anySlider = showSlider || showTemperature;
                int sliderH = anySlider ? AppLayout.DpToPixel(160) : 0;
                int sliderW = AppLayout.DpToPixel(40);
                int columnW = AppLayout.DpToPixel(40);
                int popupW = AppLayout.DpToPixel(12) + columnW * ((showSlider && showTemperature) ? 2 : 1);
                int powerBtnSize = onPowerOff != null ? AppLayout.DpToPixel(32) : 0;
                int powerBtnMargin = onPowerOff != null ? AppLayout.DpToPixel(6) : 0;
                // Single device: its own color; room/group: all color lights of the group
                var pickerTargets = device != null
                    ? (device.IsColorOrCtLight ? new List<DeviceItem> { device } : new List<DeviceItem>())
                    : colorTargets?.ToList() ?? new List<DeviceItem>();
                bool showColor = pickerTargets.Count > 0;
                bool showEffect = device != null && device.IsOnline && device.SupportsEffects;
                int extraBtnSize = AppLayout.DpToPixel(32);
                int extraBtnMargin = AppLayout.DpToPixel(6);
                int extraH = (showColor ? extraBtnSize + extraBtnMargin : 0) + (showEffect ? extraBtnSize + extraBtnMargin : 0)
                    + (onOpenGroup != null ? extraBtnSize + extraBtnMargin : 0);
                int stepBtnSize = anySlider ? AppLayout.DpToPixel(28) : 0;
                int popupH = (anySlider ? AppLayout.DpToPixel(172) + stepBtnSize * 2 : AppLayout.DpToPixel(12)) + powerBtnSize + powerBtnMargin + extraH;
                Action<int>? brightnessStep = null;
                Action<int>? temperatureStep = null;

                var outerLayout = new LinearLayout(context) { Orientation = Orientation.Vertical };
                outerLayout.SetGravity(GravityFlags.CenterHorizontal);
                outerLayout.SetClipChildren(false);
                outerLayout.SetClipToPadding(false);
                outerLayout.SetPadding(AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6));

                PopupWindow? popup = null;

                if (onPowerOff != null)
                {
                    var powerBtn = new ImageView(context);
                    powerBtn.SetImageResource(Resource.Drawable.FABPower);
                    powerBtn.SetColorFilter(PopupStyle.Text);
                    var pbLp = new LinearLayout.LayoutParams(powerBtnSize, powerBtnSize);
                    pbLp.Gravity = GravityFlags.CenterHorizontal;
                    pbLp.BottomMargin = powerBtnMargin;
                    powerBtn.LayoutParameters = pbLp;
                    powerBtn.Click += (s, e) =>
                    {
                        try { popup?.Dismiss(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        onPowerOff();
                    };
                    outerLayout.AddView(powerBtn);
                }

                var sliderFrame = new FrameLayout(context);
                sliderFrame.SetClipChildren(false);
                sliderFrame.SetClipToPadding(false);
                sliderFrame.LayoutParameters = new LinearLayout.LayoutParams(columnW, sliderH);

                var seekBar = new SeekBar(context);
                var brightnessLabel = new TextView(context) { Tag = "nostyle", Gravity = GravityFlags.Center };
                brightnessLabel.SetTextColor(PopupStyle.Text);
                brightnessLabel.SetTextSize(Android.Util.ComplexUnitType.Sp, 10);
                brightnessLabel.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal);
                seekBar.Max = 254;
                seekBar.Min = 1;
                seekBar.Progress = Math.Clamp(initialBrightness, 1, 254);
                seekBar.Rotation = 270f;
                seekBar.Tag = "nostyle";
                // Same look as the brightness slider of the device tiles
                seekBar.Background = null;
                seekBar.SplitTrack = false;
                seekBar.SetPadding(0, 0, 0, 0);
                seekBar.ProgressDrawable = AndroidX.Core.Content.ContextCompat.GetDrawable(context, Resource.Drawable.seekbar_brightness_progress);
                bool recalculating = false;
                void ApplyThumb(int progress)
                {
                    brightnessLabel.Text = $"{(int)Math.Round(progress / 254.0 * 100)}%";
                    var thumb = DevicesList.CreateBrightnessThumb(context, DevicesList.GetBrightnessColor(progress, 1, 254));
                    if (thumb is null) return;
                    recalculating = true;
                    try
                    {
                        seekBar.SetThumb(thumb);
                        seekBar.ThumbTintList = null;
                        seekBar.ThumbOffset = 0;
                        seekBar.Progress = progress > seekBar.Min ? progress - 1 : progress + 1;
                        seekBar.Progress = progress;
                    }
                    finally { recalculating = false; }
                }
                ApplyThumb(seekBar.Progress);
                seekBar.ProgressChanged += (_, args) =>
                {
                    if (!recalculating) ApplyThumb(args.Progress);
                };
                seekBar.LayoutParameters = new FrameLayout.LayoutParams(sliderH, sliderW, GravityFlags.Center);
                sliderFrame.AddView(seekBar);
                sliderFrame.AddView(brightnessLabel);

                SeekBar? tempSeekBar = null;
                FrameLayout? tempFrame = null;
                if (showTemperature)
                {
                    tempFrame = new FrameLayout(context);
                    tempFrame.SetClipChildren(false);
                    tempFrame.SetClipToPadding(false);
                    tempFrame.LayoutParameters = new LinearLayout.LayoutParams(columnW, sliderH);

                    var tempLabel = new TextView(context) { Tag = "nostyle", Gravity = GravityFlags.Center };
                    tempLabel.SetTextColor(PopupStyle.Text);
                    tempLabel.SetTextSize(Android.Util.ComplexUnitType.Sp, 10);
                    tempLabel.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal);

                    int roomTempMax = DataPoolDevices.GetTargetTemperatureMax(DataPoolDevices.GetDevices().Where(d => d.HasTargetTemperature && (device == null || d.ID == device.ID)));
                    tempSeekBar = new SeekBar(context);
                    tempSeekBar.Max = roomTempMax;
                    tempSeekBar.Min = 5;
                    tempSeekBar.Progress = (int)Math.Clamp(Math.Round(initialTemperature), 5, roomTempMax);
                    tempSeekBar.Rotation = 270f;
                    tempSeekBar.Tag = "nostyle";
                    tempSeekBar.Background = null;
                    tempSeekBar.SplitTrack = false;
                    tempSeekBar.SetPadding(0, 0, 0, 0);
                    tempSeekBar.ProgressDrawable = AndroidX.Core.Content.ContextCompat.GetDrawable(context, Resource.Drawable.seekbar_trv_progress);
                    var tsb = tempSeekBar;
                    bool tempRecalculating = false;
                    void ApplyTempThumb(int progress)
                    {
                        tempLabel.Text = $"{UnitsService.ToDisplayTemp(progress)}{UnitsService.GetTempUnit()}";
                        var thumb = DevicesList.CreateTemperatureThumb(context, DevicesList.GetTemperatureColor(progress * 30 / Math.Max(1, roomTempMax), 0, 30));
                        if (thumb is null) return;
                        tempRecalculating = true;
                        try
                        {
                            tsb.SetThumb(thumb);
                            tsb.ThumbTintList = null;
                            tsb.ThumbOffset = 0;
                            tsb.Progress = progress > tsb.Min ? progress - 1 : progress + 1;
                            tsb.Progress = progress;
                        }
                        finally { tempRecalculating = false; }
                    }
                    ApplyTempThumb(tsb.Progress);
                    tsb.ProgressChanged += (_, args) =>
                    {
                        if (!tempRecalculating) ApplyTempThumb(args.Progress);
                    };
                    tsb.LayoutParameters = new FrameLayout.LayoutParams(sliderH, sliderW, GravityFlags.Center);
                    tempFrame.AddView(tsb);
                    tempFrame.AddView(tempLabel);
                }

                if (anySlider)
                {
                    var sliderRow = new LinearLayout(context) { Orientation = Orientation.Horizontal };
                    sliderRow.SetGravity(GravityFlags.CenterHorizontal);
                    sliderRow.SetClipChildren(false);
                    sliderRow.SetClipToPadding(false);
                    sliderRow.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, sliderH + stepBtnSize * 2) { Gravity = GravityFlags.CenterHorizontal };
                    LinearLayout StepColumn(FrameLayout frame, SeekBar sb, int step, Action<int> commit)
                    {
                        var col = new LinearLayout(context) { Orientation = Orientation.Vertical };
                        col.SetGravity(GravityFlags.CenterHorizontal);
                        col.SetClipChildren(false);
                        col.SetClipToPadding(false);
                        col.LayoutParameters = new LinearLayout.LayoutParams(columnW, sliderH + stepBtnSize * 2);
                        var plus = SeekBarStepper.CreateButton(context, sb, true, step, commit, stepBtnSize);
                        plus.LayoutParameters = new LinearLayout.LayoutParams(stepBtnSize, stepBtnSize) { Gravity = GravityFlags.CenterHorizontal };
                        var minus = SeekBarStepper.CreateButton(context, sb, false, step, commit, stepBtnSize);
                        minus.LayoutParameters = new LinearLayout.LayoutParams(stepBtnSize, stepBtnSize) { Gravity = GravityFlags.CenterHorizontal };
                        col.AddView(plus);
                        col.AddView(frame);
                        col.AddView(minus);
                        return col;
                    }
                    if (showSlider) sliderRow.AddView(StepColumn(sliderFrame, seekBar, SeekBarStepper.FivePercent, v => brightnessStep?.Invoke(v)));
                    if (tempFrame != null && tempSeekBar != null) sliderRow.AddView(StepColumn(tempFrame, tempSeekBar, SeekBarStepper.FivePercent, v => temperatureStep?.Invoke(v)));
                    outerLayout.AddView(sliderRow);
                }

                if (showColor)
                {
                    var colorBtn = new ImageView(context);
                    var colorShape = new GradientDrawable();
                    colorShape.SetShape(ShapeType.Oval);
                    var shownColor = pickerTargets[0].LightColor;
                    colorShape.SetColor(shownColor.A == 0 ? Color.White : shownColor);
                    colorShape.SetStroke(2, PopupStyle.Text);
                    colorBtn.Background = colorShape;
                    var cLp = new LinearLayout.LayoutParams(extraBtnSize - AppLayout.DpToPixel(8), extraBtnSize - AppLayout.DpToPixel(8));
                    cLp.Gravity = GravityFlags.CenterHorizontal;
                    cLp.TopMargin = extraBtnMargin + AppLayout.DpToPixel(4);
                    cLp.BottomMargin = AppLayout.DpToPixel(4);
                    colorBtn.LayoutParameters = cLp;
                    bool isGroupPicker = device == null;
                    colorBtn.Click += (s, e) =>
                    {
                        try { popup?.Dismiss(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        if (isGroupPicker)
                            DeviceColorPicker.Show(context, pickerTargets, beforeApply: d => DataPoolDevices.SetEffect(d.ID, 0));
                        else
                            DeviceColorPicker.Show(context, pickerTargets[0].ID);
                    };
                    outerLayout.AddView(colorBtn);
                }

                if (showEffect && device != null)
                {
                    var effectBtn = new ImageView(context);
                    effectBtn.SetImageResource(Resource.Drawable.FABLightEffect);
                    effectBtn.SetColorFilter(PopupStyle.Text);
                    var eLp = new LinearLayout.LayoutParams(extraBtnSize, extraBtnSize);
                    eLp.Gravity = GravityFlags.CenterHorizontal;
                    eLp.TopMargin = extraBtnMargin;
                    effectBtn.LayoutParameters = eLp;
                    var effectDevice = device;
                    if (LightEffectEngine.IsAnyEffectActive(device))
                    {
                        var activeShape = new GradientDrawable();
                        activeShape.SetShape(ShapeType.Oval);
                        activeShape.SetColor(PopupStyle.WithAlpha(PopupStyle.Text, 70));
                        effectBtn.Background = activeShape;
                        int pad = AppLayout.DpToPixel(4);
                        effectBtn.SetPadding(pad, pad, pad, pad);
                    }
                    effectBtn.Click += (s, e) =>
                    {
                        try { popup?.Dismiss(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        if (LightEffectEngine.IsAnyEffectActive(effectDevice))
                        {
                            LightEffectEngine.StopAllEffects(new[] { effectDevice });
                            return;
                        }
                        DeviceEffectPicker.Show(context as Android.App.Activity, new List<DeviceItem> { effectDevice });
                    };
                    outerLayout.AddView(effectBtn);
                }

                if (onOpenGroup != null)
                {
                    var groupBtn = new ImageView(context);
                    groupBtn.SetImageResource(Resource.Drawable.FABDotsVertical);
                    groupBtn.SetColorFilter(PopupStyle.Text);
                    var gLp = new LinearLayout.LayoutParams(extraBtnSize, extraBtnSize);
                    gLp.Gravity = GravityFlags.CenterHorizontal;
                    gLp.TopMargin = extraBtnMargin;
                    groupBtn.LayoutParameters = gLp;
                    groupBtn.Click += (s, e) =>
                    {
                        try { popup?.Dismiss(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        onOpenGroup();
                    };
                    outerLayout.AddView(groupBtn);
                }

                popup = new PopupWindow(outerLayout, popupW, popupH, true);
                popup.OutsideTouchable = true;
                PopupStyle.Apply(popup);

                var cts = new System.Threading.CancellationTokenSource();
                void ScheduleDismiss()
                {
                    cts.Cancel();
                    cts.Dispose();
                    cts = new System.Threading.CancellationTokenSource();
                    var token = cts.Token;
                    Task.Delay(3000, token).ContinueWith(t =>
                    {
                        if (!t.IsCanceled)
                            ((Android.App.Activity)context).RunOnUiThread(() => { try { popup.Dismiss(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });
                    }, TaskContinuationOptions.None);
                }
                ScheduleDismiss();
                brightnessStep = v => { onBrightnessChanged((byte)Math.Max(1, v)); ScheduleDismiss(); };
                temperatureStep = v => { onTemperatureChanged?.Invoke(v); ScheduleDismiss(); };

                seekBar.ProgressChanged += (s, e) =>
                {
                    if (e.FromUser)
                    {
                        onBrightnessChanged((byte)Math.Max(1, e.Progress));
                        ScheduleDismiss();
                    }
                };

                if (tempSeekBar != null)
                {
                    tempSeekBar.ProgressChanged += (s, e) =>
                    {
                        if (e.FromUser) ScheduleDismiss();
                    };
                    tempSeekBar.StopTrackingTouch += (s, e) =>
                    {
                        if (s is SeekBar sb) onTemperatureChanged?.Invoke(sb.Progress);
                        ScheduleDismiss();
                    };
                }

                int[] loc = new int[2];
                anchor.GetLocationOnScreen(loc);
                popup.ShowAtLocation(anchor, GravityFlags.NoGravity,
                    loc[0] - popupW / 2 + anchor.Width / 2,
                    loc[1] - popupH - AppLayout.DpToPixel(4));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Circle drawable colored by device on/offline state
        /// </summary>
        private static void ApplySensorStatusBackground(GradientDrawable bg, SensorItem? sensor)
        {
            var style = AppLayout.AppStyle;
            const int fillAlpha = 90;       // ~35% - default translucent look (matches group dot / power buttons)
            const int alertAlpha = 150;     // ~59% - warnings/alerts noticeably more opaque so they stand out clearly
            Color color;
            if (sensor == null || style == null)
                color = Color.Argb(fillAlpha, 30, 30, 30);
            else if (sensor.IsWarningActive || sensor.IsToCheckActive)
            {
                bool isAlert = sensor.WarningLevel == SensorWarningLevel.Alert;
                color = isAlert
                    ? Color.Argb(alertAlpha, style.ColorAlert.R, style.ColorAlert.G, style.ColorAlert.B)
                    : Color.Argb(alertAlpha, style.ColorWarning.R, style.ColorWarning.G, style.ColorWarning.B);
            }
            else
                color = Color.Argb(fillAlpha, 30, 30, 30);
            bg.SetColor(color);
        }

        private static Drawable GetDeviceCircleDrawable(bool isOn, bool isOnline, Color? tintColor = null, bool hasAlert = false, bool hasWarning = false)
        {
            var shape = new GradientDrawable();
            shape.SetShape(ShapeType.Oval);
            var style = AppLayout.AppStyle;
            const int fillAlpha = 90; // ~35% - matches the translucent look of the group dot
            Color color;
            if (!Settings.LocationOverviewOptions.Current.StatusColors)
            {
                color = Color.Argb(fillAlpha, 0xFF, 0xFF, 0xFF);
            }
            else if (!isOnline)
            {
                color = Color.Argb(fillAlpha, 0x55, 0x55, 0x55);
            }
            else if (hasAlert)
            {
                color = style != null
                    ? Color.Argb(fillAlpha, style.ColorAlert.R, style.ColorAlert.G, style.ColorAlert.B)
                    : Color.Argb(fillAlpha, 0xC0, 0x00, 0x00);
            }
            else if (hasWarning)
            {
                color = style != null
                    ? Color.Argb(fillAlpha, style.ColorWarning.R, style.ColorWarning.G, style.ColorWarning.B)
                    : Color.Argb(fillAlpha, 0xFF, 0x80, 0x00);
            }
            else if (isOn)
            {
                if (tintColor.HasValue && tintColor.Value.A != 0)
                {
                    var t = tintColor.Value;
                    color = Color.Argb(fillAlpha, t.R, t.G, t.B);
                }
                else
                {
                    color = style != null
                        ? Color.Argb(fillAlpha, style.ColorOk.R, style.ColorOk.G, style.ColorOk.B)
                        : Color.Argb(fillAlpha, 0x00, 0xB0, 0x50);
                }
            }
            else
            {
                color = Color.Argb(fillAlpha, 0x88, 0x88, 0x88);
            }
            shape.SetColor(color);
            shape.SetStroke(2, Color.Argb(180, 0xFF, 0xFF, 0xFF));
            return shape;
        }
        
        private void ShowDevicePopup(Context context, DeviceMapPoint point, 
            AndroidX.Fragment.App.FragmentManager fragmentManager, Action<DeviceMapPoint> onPointRemoved)
        {
            try
            {
                var dialogFragment = new DeviceGroupDialogFragment(point, (p) =>
                {
                    var confirm = new Dialogs(context);
                    string title = context.Resources?.GetString(Resource.String.RemovePoint) ?? "Punkt entfernen";
                    string message = context.Resources?.GetString(Resource.String.RemovePointQuestion) ?? "Diesen Punkt von der Karte entfernen?";
                    string yes = context.Resources?.GetString(Resource.String.Yes) ?? "Ja";
                    string no = context.Resources?.GetString(Resource.String.No) ?? "Nein";
                    
                    confirm.QuestionBox(title, message, yes, no).ContinueWith(task => 
                    {
                        if (task.Result == yes)
                        {
                            ((Android.App.Activity)context).RunOnUiThread(() =>
                            {
                                onPointRemoved?.Invoke(p);
                            });
                        }
                    });
                });
                
                dialogFragment.Show(fragmentManager, "DeviceGroupPopup");
            }
            catch (Exception)
            {
                string errorMsg = context.Resources?.GetString(Resource.String.ErrorOpeningGroupDetails) ?? "Fehler beim Öffnen der Gruppendetails";
                Toast.MakeText(context, errorMsg, ToastLength.Short)?.Show();
            }
        }
        
        private static Drawable GetCircleDrawable()
        {
            return GetCircleDrawable(PointStatus.Inactive);
        }
        
        /// <summary>
        /// Point status for color coding
        /// </summary>
        private enum PointStatus
        {
            Inactive,   // White: No device on, no warnings
            Active,     // Green: At least one device on, no warnings
            Warning,    // Orange: At least one warning-level sensor active
            Alert,      // Red: At least one alert-level sensor active
            Offline     // Grey: All devices offline
        }
        
        /// <summary>
        /// Get circle drawable with color based on status
        /// </summary>
        private static Drawable GetCircleDrawable(PointStatus status)
        {
            var shape = new GradientDrawable();
            shape.SetShape(ShapeType.Oval);

            var style = AppLayout.AppStyle;
            const int fillAlpha = 90; // ~35% - matches the translucent look of device power buttons
            if (!Settings.LocationOverviewOptions.Current.StatusColors) status = PointStatus.Inactive;
            var color = status switch
            {
                PointStatus.Alert => style != null
                    ? Color.Argb(fillAlpha, style.ColorAlert.R, style.ColorAlert.G, style.ColorAlert.B)
                    : Color.Argb(fillAlpha, 0xC0, 0x00, 0x00),
                PointStatus.Warning => style != null
                    ? Color.Argb(fillAlpha, style.ColorWarning.R, style.ColorWarning.G, style.ColorWarning.B)
                    : Color.Argb(fillAlpha, 0xFF, 0x80, 0x00),
                PointStatus.Active => style != null
                    ? Color.Argb(fillAlpha, style.ColorOk.R, style.ColorOk.G, style.ColorOk.B)
                    : Color.Argb(fillAlpha, 0x00, 0xB0, 0x50),
                PointStatus.Offline => Color.Argb(fillAlpha, 0x88, 0x88, 0x88),
                _ => Color.Argb(fillAlpha, 0xFF, 0xFF, 0xFF)
            };

            shape.SetColor(color);
            shape.SetStroke(2, Color.Argb(180, 0xFF, 0xFF, 0xFF));
            return shape;
        }
        
        
        /// <summary>
        /// Get the status of a device group for color coding
        /// </summary>
        private static PointStatus GetGroupStatus(string room, string? effectiveSSID = null, bool isPowerButton = false)
        {
            try
            {
                // Get all devices in this group, filtered by SSID when available
                var devices = DataPoolDevices.GetDevices();
                var groupDevices = devices.Where(d => IsInRoom(d, room) && !d.Hide).ToList();


                if (groupDevices.Count == 0)
                    return PointStatus.Inactive;

                // Check for alerts/warnings (highest priority)
                bool hasAlert = groupDevices.Any(d => d.IsOnline && d.Sensors != null &&
                    d.Sensors.Any(s => s.IsWarningActive && s.WarningLevel == SensorWarningLevel.Alert));
                if (hasAlert)
                    return PointStatus.Alert;

                // Same rule as the device list group row: warnings, pre-warnings and offline sensors -> orange
                bool hasWarning = groupDevices.Any(d => (d.IsOnline && (d.HasActiveWarning || d.HasActiveToCheck))
                    || (!d.IsOnline && d.Category == "sensor"));
                if (hasWarning)
                    return PointStatus.Warning;

                // Check if any device is on ? green (regardless of online state)
                bool anyOn = groupDevices.Any(d => d.On);
                if (anyOn)
                    return PointStatus.Active;

                // All offline ? grey
                if (groupDevices.All(d => !d.IsOnline))
                    return PointStatus.Offline;

                // For power button groups: show grey when all devices are off (like device power buttons)
                if (isPowerButton)
                    return PointStatus.Offline;

                return PointStatus.Inactive;
            }
            catch (Exception)
            {
                return PointStatus.Inactive;
            }
        }

        private void UpdatePointsPosition(List<DeviceMapPoint> points)
        {
            try
            {
                if (_mapView?.Drawable == null) return;
                if (_mapView.Width == 0 || _mapView.Height == 0) return;
                
                int intrinsicWidth = _mapView.Drawable.IntrinsicWidth;
                int intrinsicHeight = _mapView.Drawable.IntrinsicHeight;
                
                if (intrinsicWidth <= 0 || intrinsicHeight <= 0) return;


                for (int i = 0; i < points.Count; i++)
                {
                    if (i >= _pointViews.Count) break;
                    var view = _pointViews[i];
                    var point = points[i];
                    
                    // Use NormalizedToScreenCoord for standard ImageView (no zoom/pan)
                    var screenP = NormalizedToScreenCoord(point.X, point.Y);

                    if (screenP == null)
                    {
                        continue;
                    }

                    if (float.IsNaN(screenP.X) || float.IsNaN(screenP.Y) ||
                        float.IsInfinity(screenP.X) || float.IsInfinity(screenP.Y))
                    {
                        continue;
                    }

                    // Prefer the explicit container size from LayoutParameters; falling back to a
                    // freshly measured size can return the bounding box of an oversized child
                    // (e.g. the optional label that intentionally extends below the touch area),
                    // which would shift the point off-center until the next real layout pass.
                    float viewWidth;
                    float viewHeight;
                    var lp = view.LayoutParameters;
                    if (lp != null && lp.Width > 0 && lp.Height > 0)
                    {
                        viewWidth = lp.Width;
                        viewHeight = lp.Height;
                    }
                    else
                    {
                        if (view.Width == 0 || view.Height == 0)
                        {
                            view.Measure(
                                View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified),
                                View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
                        }
                        viewWidth = view.Width > 0 ? view.Width : view.MeasuredWidth;
                        viewHeight = view.Height > 0 ? view.Height : view.MeasuredHeight;
                    }

                    view.TranslationX = screenP.X - viewWidth / 2f;
                    view.TranslationY = screenP.Y - viewHeight / 2f;

                    if (view.Visibility != ViewStates.Visible)
                    {
                        view.Visibility = ViewStates.Visible;
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private static int GetDrawableResourceId(Context context, string drawableName)
        {
            try
            {
                var resourceId = context.Resources?.GetIdentifier(drawableName.ToLowerInvariant(), "drawable", context.PackageName);
                return resourceId > 0 ? resourceId.Value : Resource.Drawable.deviceoverviewhouse01;
            }
            catch
            {
                return Resource.Drawable.deviceoverviewhouse01;
            }
        }
    }
    
    public enum MapPointType { Group, Device, Sensor, Geofence }

    public class DeviceMapPoint
    {
        public float X { get; set; }
        public float Y { get; set; }
        public DeviceGroup Group { get; set; }
        public string? CustomGroupName { get; set; }
        public int PageIndex { get; set; } = 0;
        public MapPointType PointType { get; set; } = MapPointType.Group;
        public string? DeviceId { get; set; }
        public int SensorId { get; set; } = -1;
        // Sensor type (e.g. "Motion", "Temperature"). Needed to disambiguate sensors
        // that share the same Id within one device (Shelly Motion 2 has Motion/Temperature/Humidity all with Id 0).
        public string? SensorType { get; set; }
        // When true a small label with the point's name is rendered next to the icon/dot.
        public bool ShowLabel { get; set; }
        // When true (groups only) the group is rendered as a power button (like a device).
        // Single-tap toggles the group, double-tap opens the group popup.
        public bool IsPowerButton { get; set; }
        // Geofence radar only: diameter as fraction of the smaller floor plan view dimension (1 = full area).
        public float Size { get; set; } = 0.35f;
    }
    
    /// <summary>
    /// Configuration for a single floor plan page
    /// </summary>
    public class FloorPlanConfig
    {
        public int PageIndex { get; set; }
        public string? ImageSource { get; set; } // Drawable name or URI
        public bool IsCustomImage { get; set; } = false;
        public int Rotation { get; set; } = 0; // 0, 90, 180, 270
    }
    
    /// <summary>
    /// SSID-specific floor plan configuration
    /// </summary>
    public class FloorPlanSettings
    {
        public string? SSID { get; set; }
        public List<FloorPlanConfig> FloorPlans { get; set; } = new();
    }
    
    /// <summary>
    /// Custom LinearLayoutManager that can disable scrolling
    /// Used to prevent RecyclerView from intercepting touch events in add mode
    /// </summary>
    public class LockableLinearLayoutManager : LinearLayoutManager
    {
        public bool IsScrollEnabled { get; set; } = true;
        
        public LockableLinearLayoutManager(Context? context, int orientation, bool reverseLayout) 
            : base(context, orientation, reverseLayout)
        {
        }
        
        public override bool CanScrollVertically()
        {
            return IsScrollEnabled && base.CanScrollVertically();
        }
        
        public override bool CanScrollHorizontally()
        {
            return IsScrollEnabled && base.CanScrollHorizontally();
        }
    }

    /// <summary>
    /// GestureDetector listener for device map points: single-tap, double-tap and long-press.
    /// </summary>
    internal sealed class DevicePointGestureListener : GestureDetector.SimpleOnGestureListener
    {
        private readonly Action _onSingleTapConfirmed;
        private readonly Action? _onDoubleTap;
        private readonly Action _onLongPress;

        public DevicePointGestureListener(
            Action onSingleTapConfirmed,
            Action? onDoubleTap,
            Action onLongPress)
        {
            _onSingleTapConfirmed = onSingleTapConfirmed;
            _onDoubleTap = onDoubleTap;
            _onLongPress = onLongPress;
        }

        public override bool OnDown(MotionEvent e) => true;

        // Without double-tap handling, react immediately on tap-up (no double-tap timeout delay)
        public override bool OnSingleTapUp(MotionEvent e)
        {
            if (_onDoubleTap != null) return false;
            _onSingleTapConfirmed();
            return true;
        }

        public override bool OnSingleTapConfirmed(MotionEvent e)
        {
            if (_onDoubleTap == null) return false;
            _onSingleTapConfirmed();
            return true;
        }

        public override bool OnDoubleTap(MotionEvent e)
        {
            if (_onDoubleTap == null) return false;
            _onDoubleTap();
            return true;
        }

        public override void OnLongPress(MotionEvent e) => _onLongPress();
    }
}
