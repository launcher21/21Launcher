using Android.Content;
using Android.Views;
using Android.Widget;
using Launcher21.Helpers;
using Launcher21.Models.Devices;
using static Launcher21.AppDimension;

namespace Launcher21.Settings
{
    /// <summary>
    /// Per-location overview options (points, refresh) stored in the location's overview storage.
    /// </summary>
    public sealed class LocationOverviewOptions
    {
        public const string KeyStatusColors = "PointStatusColors";
        public const string KeyRefreshMs = "PointRefreshMs";
        public const string KeyPointSize = "PointSize";
        public const string KeyLabelMode = "PointLabelMode";
        public const string KeyShowConfigButton = "StatusTileShowConfigButton";

        public static readonly int[] RefreshValuesMs = [2000, 5000, 10000, 30000, 60000];
        public static readonly float[] SizeScales = [0.75f, 1f, 1.35f];

        public bool StatusColors { get; set; } = true;
        public int RefreshMs { get; set; } = 5000;
        /// <summary>0 = small, 1 = medium, 2 = large</summary>
        public int PointSize { get; set; } = 1;
        /// <summary>0 = per point, 1 = all, 2 = none</summary>
        public int LabelMode { get; set; }
        public bool ShowConfigButton { get; set; } = true;

        public float SizeScale => SizeScales[Math.Clamp(PointSize, 0, SizeScales.Length - 1)];

        /// <summary>Options of the location currently shown in the overview.</summary>
        public static LocationOverviewOptions Current { get; set; } = new();

        public static int? ScaledBaseSize()
        {
            var b = AppLayout.AppSize?.LayoutBaseSize;
            return b.HasValue ? (int)Math.Round(b.Value * Current.SizeScale) : null;
        }

        public static bool ShouldShowLabel(DeviceMapPoint p) => Current.LabelMode switch
        {
            1 => true,
            2 => false,
            _ => p.ShowLabel
        };

        public static LocationOverviewOptions Load(SimpleStorage? storage)
        {
            var o = new LocationOverviewOptions();
            if (storage is null) return o;
            o.StatusColors = storage.Get(KeyStatusColors, true);
            o.RefreshMs = storage.Get(KeyRefreshMs, 5000);
            o.PointSize = Math.Clamp(storage.Get(KeyPointSize, 1), 0, 2);
            o.LabelMode = Math.Clamp(storage.Get(KeyLabelMode, 0), 0, 2);
            o.ShowConfigButton = storage.Get(KeyShowConfigButton, true);
            return o;
        }

        public void Save(SimpleStorage storage)
        {
            storage.Put(KeyStatusColors, StatusColors);
            storage.Put(KeyRefreshMs, RefreshMs);
            storage.Put(KeyPointSize, PointSize);
            storage.Put(KeyLabelMode, LabelMode);
            storage.Put(KeyShowConfigButton, ShowConfigButton);
        }
    }

    /// <summary>
    /// Configuration dialog for the active location: general, floor plans, points, devices, deletion.
    /// </summary>
    public sealed class LocationConfigDialog
    {
        private const int RequestCodeBase = 9101;

        /// <summary>Raised whenever something changed that requires the overview to reload.</summary>
        public event EventHandler? Changed;
        public event EventHandler? Closed;

        /// <summary>Removes orphaned points of the active location and returns the number removed.</summary>
        public Func<int>? CleanupOrphanedPoints { get; set; }

        private readonly Context _context;
        private readonly Dialogs _dialogs;
        private Android.App.Dialog? _dialog;
        private string _locationId;
        private SimpleStorage _storage;
        private List<FloorPlanConfig> _floorPlans = new();
        private LocationOverviewOptions _options = new();
        private bool _isDirty;
        private bool _statusTileEnabled;
        private StatusTilePosition _statusTilePosition;
        private bool _initializing;
        private bool _groupsExpanded;
        private bool _devicesExpanded;

        private static event EventHandler<(int requestCode, Android.App.Result resultCode, Intent? data)>? ActivityResultReceived;

        private static readonly (string name, int resId)[] PresetImages =
        [
            ("deviceoverviewhouse01", Resource.String.PresetHouse1),
            ("deviceoverviewhouse02", Resource.String.PresetHouse2),
            ("deviceoverviewhouse03", Resource.String.PresetHouse3),
            ("deviceoverviewhouse04", Resource.String.PresetHouse4),
            ("deviceoverviewhouse05", Resource.String.PresetHouse5),
            ("deviceoverviewhouse06", Resource.String.PresetHouse6),
            ("deviceoverviewhouse07", Resource.String.PresetHouse7),
            ("deviceoverviewhouse08", Resource.String.PresetHouse8),
            ("deviceoverviewhouse09", Resource.String.PresetHouse9),
            ("deviceoverviewhouse10", Resource.String.PresetHouse10),
            ("deviceoverviewhouse11", Resource.String.PresetHouse11),
            ("deviceoverviewflat01", Resource.String.PresetFlat1),
            ("deviceoverviewflat02", Resource.String.PresetFlat2),
            ("deviceoverviewflat03", Resource.String.PresetFlat3),
            ("deviceoverviewflat04", Resource.String.PresetFlat4),
            ("deviceoverviewflat05", Resource.String.PresetFlat5),
            ("deviceoverviewflat06", Resource.String.PresetFlat6),
            ("deviceoverviewflat07", Resource.String.PresetFlat7),
            ("deviceoverviewflat08", Resource.String.PresetFlat8),
            ("deviceoverviewflat09", Resource.String.PresetFlat9),
            ("deviceoverviewflat10", Resource.String.PresetFlat10),
            ("deviceoverviewflat11", Resource.String.PresetFlat11),
            ("deviceoverviewflat12", Resource.String.PresetFlat12),
            ("deviceoverviewflat13", Resource.String.PresetFlat13),
            ("deviceoverviewfloor01", Resource.String.PresetFloor1),
            ("deviceoverviewfloor02", Resource.String.PresetFloor2),
            ("deviceoverviewfloor03", Resource.String.PresetFloor3),
            ("deviceoverviewfloor04", Resource.String.PresetFloor4),
            ("deviceoverviewfloor05", Resource.String.PresetFloor5),
            ("deviceoverviewfloor06", Resource.String.PresetFloor6),
            ("deviceoverviewfloor07", Resource.String.PresetFloor7),
            ("deviceoverviewcamper01", Resource.String.PresetCamper1),
            ("deviceoverviewcamper02", Resource.String.PresetCamper2),
            ("deviceoverviewcamper03", Resource.String.PresetCamper3),
            ("deviceoverviewcamper04", Resource.String.PresetCamper4),
            ("deviceoverviewcamper05", Resource.String.PresetCamper5),
            ("deviceoverviewcamper06", Resource.String.PresetCamper6),
            ("deviceoverviewcamper07", Resource.String.PresetCamper7),
            ("deviceoverviewcamper08", Resource.String.PresetCamper8),
            ("deviceoverviewcamper09", Resource.String.PresetCamper9)
        ];

        private static readonly int[] FloorPlanButtonIds =
            [Resource.Id.buttonLocationConfigFloorPlan1, Resource.Id.buttonLocationConfigFloorPlan2, Resource.Id.buttonLocationConfigFloorPlan3];
        private static readonly int[] FloorPlanRotateIds =
            [Resource.Id.imageButtonLocationConfigFloorPlan1Rotate, Resource.Id.imageButtonLocationConfigFloorPlan2Rotate, Resource.Id.imageButtonLocationConfigFloorPlan3Rotate];
        private static readonly int[] FloorPlanClearIds =
            [Resource.Id.imageButtonLocationConfigFloorPlan1Clear, Resource.Id.imageButtonLocationConfigFloorPlan2Clear, Resource.Id.imageButtonLocationConfigFloorPlan3Clear];
        private static readonly int[] FloorPlanRotationTextIds =
            [Resource.Id.textViewLocationConfigFloorPlan1Rotation, Resource.Id.textViewLocationConfigFloorPlan2Rotation, Resource.Id.textViewLocationConfigFloorPlan3Rotation];

        public LocationConfigDialog(Context context, string? locationId = null)
        {
            _context = context;
            _dialogs = new Dialogs(context);
            _locationId = locationId ?? DeviceLocations.ActiveLocationId;
            _storage = new SimpleStorage(DeviceLocations.GetOverviewStorageName(_locationId));
        }

        /// <summary>Forwarded from MainActivity.OnActivityResult.</summary>
        public static void HandleActivityResult(int requestCode, Android.App.Result resultCode, Intent? data)
        {
            if (requestCode >= RequestCodeBase && requestCode < RequestCodeBase + 3)
                ActivityResultReceived?.Invoke(null, (requestCode, resultCode, data));
        }

        public void ShowDialog()
        {
            try
            {
                _dialog = new Android.App.Dialog(_context);
                _dialog.SetContentView(Resource.Layout.LocationConfig);
                AppLayout.SetPopUpLayout(_dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
                _dialog.DismissEvent += (_, _) =>
                {
                    ActivityResultReceived -= OnActivityResult;
                    Closed?.Invoke(this, EventArgs.Empty);
                };
                DialogMinimizer.Attach(_dialog, Find<View>(Resource.Id.constraintLayoutLocationConfigHeader));
                _dialog.KeyPress += async (_, e) =>
                {
                    e.Handled = false;
                    if (e.KeyCode != Android.Views.Keycode.Back) return;
                    e.Handled = true;
                    if (e.Event?.Action == Android.Views.KeyEventActions.Up)
                        await TryCloseAsync();
                };
                _dialog.Show();

                if (Find<ImageButton>(Resource.Id.imageButtonLocationConfigClose) is { } close)
                    close.Click += async (_, _) => await TryCloseAsync();
                if (Find<Button>(Resource.Id.buttonLocationConfigSave) is { } save)
                    save.Click += (_, _) => { SaveAll(); _dialog?.Dismiss(); };

                WireUpEvents();
                LoadLocation(_locationId);

                if (Find<LinearLayout>(Resource.Id.linearLayoutMainLocationConfig) is { } main)
                    AppLayout.AppLayoutApply(main);
                Find<global::AndroidX.ConstraintLayout.Widget.ConstraintLayout>(Resource.Id.constraintLayoutLocationConfigHeader)?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);
                RefreshDelete();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private T? Find<T>(int id) where T : View => _dialog?.FindViewById<T>(id);

        private string S(int resId) => _context.GetString(resId);

        private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

        #region Load / refresh

        private void LoadLocation(string locationId)
        {
            _initializing = true;
            try
            {
                _locationId = locationId;
                _storage = new SimpleStorage(DeviceLocations.GetOverviewStorageName(_locationId));
                _floorPlans = LoadFloorPlans();
                _options = LocationOverviewOptions.Load(_storage);
                _isDirty = false;

                RefreshGeneral();
                RefreshFloorPlans();
                RefreshPoints();
                RefreshStatusTile();
                RefreshDevices();
                RefreshDelete();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally { _initializing = false; }
        }

        private void RefreshGeneral()
        {
            var location = DeviceLocations.Get(_locationId) ?? DeviceLocations.ActiveLocation;
            if (Find<TextView>(Resource.Id.textViewLocationConfigTitle) is { } title)
                title.Text = _context.GetString(Resource.String.LocationConfigTitleNamed, location.Name);
            if (Find<TextView>(Resource.Id.textViewLocationConfigName) is { } name)
                name.Text = location.Name;
            if (Find<TextView>(Resource.Id.textViewLocationConfigWlan) is { } wlan)
                wlan.Text = string.IsNullOrEmpty(location.Ssid) ? S(Resource.String.LocationConfigWlanNone) : location.Ssid;
            if (Find<CheckBox>(Resource.Id.checkBoxLocationConfigShowConfigButton) is { } cbCfg)
                cbCfg.Checked = _options.ShowConfigButton;
        }

        private void RefreshFloorPlans()
        {
            string selectText = S(Resource.String.SelectImage);
            for (int i = 0; i < 3; i++)
            {
                var config = _floorPlans.FirstOrDefault(f => f.PageIndex == i);
                if (Find<Button>(FloorPlanButtonIds[i]) is { } btn)
                    btn.Text = config != null ? GetShortImageName(config) : selectText;
                if (Find<TextView>(FloorPlanRotationTextIds[i]) is { } txt)
                    txt.Text = $"{config?.Rotation ?? 0}°";
                SetEnabled(Find<ImageButton>(FloorPlanRotateIds[i]), config != null);
                SetEnabled(Find<ImageButton>(FloorPlanClearIds[i]), config != null);
            }
        }

        private void RefreshPoints()
        {
            if (Find<CheckBox>(Resource.Id.checkBoxLocationConfigStatusColors) is { } cb)
                cb.Checked = _options.StatusColors;

            SetupSpinner(Resource.Id.spinnerLocationConfigRefresh,
                LocationOverviewOptions.RefreshValuesMs.Select(ms => $"{ms / 1000} s").ToArray(),
                Math.Max(0, Array.IndexOf(LocationOverviewOptions.RefreshValuesMs, _options.RefreshMs)));
            SetupSpinner(Resource.Id.spinnerLocationConfigPointSize,
                [S(Resource.String.LocationConfigSizeSmall), S(Resource.String.LocationConfigSizeMedium), S(Resource.String.LocationConfigSizeLarge)],
                _options.PointSize);
            SetupSpinner(Resource.Id.spinnerLocationConfigLabels,
                [S(Resource.String.LocationConfigLabelsPerPoint), S(Resource.String.LocationConfigLabelsAll), S(Resource.String.LocationConfigLabelsNone)],
                _options.LabelMode);
        }

        private void RefreshStatusTile()
        {
            var config = LoadStatusTileConfig();
            _statusTileEnabled = config.Enabled;
            _statusTilePosition = config.Position;
            if (Find<CheckBox>(Resource.Id.checkBoxStatusTileEnabled) is { } cb)
                cb.Checked = config.Enabled;
            UpdateStatusTileOptionsState(config.Enabled);
            if (_fields.TryGetValue(Resource.Id.spinnerStatusTilePosition, out var field))
                field.SetItems(
                    [S(Resource.String.StatusTilePositionTopLeft), S(Resource.String.StatusTilePositionTopRight),
                     S(Resource.String.StatusTilePositionBottomLeft), S(Resource.String.StatusTilePositionBottomRight)],
                    (int)config.Position);
        }

        private void UpdateStatusTileOptionsState(bool enabled)
        {
            if (Find<LinearLayout>(Resource.Id.linearLayoutStatusTileOptions) is not { } options) return;
            options.Alpha = enabled ? 1f : 0.4f;
            SetEnabledRecursive(options, enabled);
        }

        private static void SetEnabledRecursive(View view, bool enabled)
        {
            view.Enabled = enabled;
            if (view is ViewGroup group)
                for (int i = 0; i < group.ChildCount; i++)
                    if (group.GetChildAt(i) is { } child) SetEnabledRecursive(child, enabled);
        }

        private StatusTileConfig LoadStatusTileConfig()
        {
            var config = new StatusTileConfig();
            try
            {
                var json = _storage.Get("StatusTileConfig", "");
                if (!string.IsNullOrEmpty(json))
                    config = System.Text.Json.JsonSerializer.Deserialize<StatusTileConfig>(json,
                        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
                config.Enabled = _storage.Get("StatusTileEnabled", true);
                config.Position = (StatusTilePosition)_storage.Get("StatusTilePosition", (int)StatusTilePosition.TopLeft);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return config;
        }

        private void SaveStatusTileConfig(StatusTileConfig config)
        {
            try
            {
                _storage.Put("StatusTileConfig", System.Text.Json.JsonSerializer.Serialize(config));
                _storage.Put("StatusTileEnabled", config.Enabled);
                _storage.Put("StatusTilePosition", (int)config.Position);
                RaiseChanged();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void RefreshDevices()
        {
            var infos = DevicesPersistence.LoadDeviceInfo()
                .Where(d => DeviceLocations.NormalizeId(d.LocationId) == _locationId)
                .ToList();
            int devices = infos.Count;
            int points = CountPoints();
            if (Find<TextView>(Resource.Id.textViewLocationConfigDeviceCount) is { } tv)
                tv.Text = _context.GetString(Resource.String.LocationConfigDeviceCount, devices, points);
            SetEnabled(Find<Button>(Resource.Id.buttonLocationConfigMoveDevices), devices > 0 && DeviceLocations.GetAll().Count > 1);
            RefreshLists(infos, _context.GetString(Resource.String.LocationConfigDeviceCount, devices, points));
        }

        private void RefreshLists(List<DeviceInfo> infos, string devicesTitle)
        {
            if (Find<LinearLayout>(Resource.Id.linearLayoutLocationConfigLists) is not { } container) return;
            container.RemoveAllViews();

            Task Reload()
            {
                RefreshDevices();
                RaiseChanged();
                return Task.CompletedTask;
            }

            var groups = DataPoolDevices.CustomGroups
                .Where(g => infos.Any(d => string.Equals(d.CustomGroupName, g, StringComparison.OrdinalIgnoreCase)))
                .Select(g => new ExpandableEditItem(g, () => GroupManagement.EditAsync(_context, _dialogs, g)))
                .ToList();
            container.AddView(ExpandableEditList.Create(_context, S(Resource.String.LocationConfigGroupGroups), groups,
                _groupsExpanded, e => _groupsExpanded = e, Reload));

            var deviceItems = infos
                .OrderBy(d => d.Label ?? d.Identifier)
                .Select(d => new ExpandableEditItem(string.IsNullOrEmpty(d.Label) ? d.Identifier : d.Label, () => ExpandableEditList.EditDeviceAsync(_context, d)))
                .ToList();
            container.AddView(ExpandableEditList.Create(_context, devicesTitle, deviceItems,
                _devicesExpanded, e => _devicesExpanded = e, Reload, showCount: false));
        }

        private void RefreshDelete()
        {
            bool canDelete = _locationId != DeviceLocations.HomeId && DeviceLocations.GetAll().Count > 1;
            SetEnabled(Find<ImageButton>(Resource.Id.imageButtonLocationConfigDelete), canDelete);
        }

        private int CountPoints()
        {
            try
            {
                var json = _storage.Get("Points", "[]");
                if (string.IsNullOrEmpty(json) || json == "[]") return 0;
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0;
            }
            catch { return 0; }
        }

        private static void SetEnabled(View? view, bool enabled)
        {
            if (view is null) return;
            view.Enabled = enabled;
            view.Alpha = enabled ? 1f : 0.4f;
        }

        private readonly Dictionary<int, SelectionField> _fields = [];

        private void SetupSpinner(int id, string[] items, int selection)
        {
            if (_fields.TryGetValue(id, out var field)) field.SetItems(items, selection);
        }

        private void BindField(int id, int buttonId, int headerRes, Action<int> onSelected)
        {
            if (_dialog is null) return;
            _fields[id] = SelectionField.Bind(_context, _dialog, id, buttonId, S(headerRes), [], 0, i => { if (!_initializing) onSelected(i); });
        }

        #endregion

        #region Events

        private void WireUpEvents()
        {
            if (Find<ImageButton>(Resource.Id.imageButtonLocationConfigName) is { } name) name.Click += OnRenameClick;
            if (Find<ImageButton>(Resource.Id.imageButtonLocationConfigWlan) is { } wlan) wlan.Click += OnWlanClick;

            for (int i = 0; i < 3; i++)
            {
                int page = i;
                if (Find<Button>(FloorPlanButtonIds[i]) is { } b) b.Click += (_, _) => ShowFloorPlanSelection(page);
                if (Find<ImageButton>(FloorPlanRotateIds[i]) is { } r) r.Click += (_, _) => RotateFloorPlan(page);
                if (Find<ImageButton>(FloorPlanClearIds[i]) is { } c) c.Click += (_, _) => ClearFloorPlan(page);
            }
            if (Find<Button>(Resource.Id.buttonLocationConfigDeleteCustomFloorPlans) is { } delCustom) delCustom.Click += OnDeleteCustomFloorPlansClick;

            if (Find<CheckBox>(Resource.Id.checkBoxLocationConfigShowConfigButton) is { } cbCfg)
                cbCfg.CheckedChange += (_, e) => { if (_initializing) return; _options.ShowConfigButton = e.IsChecked; SaveOptions(); };
            if (Find<CheckBox>(Resource.Id.checkBoxLocationConfigStatusColors) is { } cb)
                cb.CheckedChange += (_, e) => { if (_initializing) return; _options.StatusColors = e.IsChecked; SaveOptions(); };
            BindField(Resource.Id.spinnerLocationConfigRefresh, Resource.Id.spinnerLocationConfigRefreshButton, Resource.String.LocationConfigRefresh, i =>
            {
                if (i < 0 || i >= LocationOverviewOptions.RefreshValuesMs.Length) return;
                _options.RefreshMs = LocationOverviewOptions.RefreshValuesMs[i];
                SaveOptions();
            });
            BindField(Resource.Id.spinnerLocationConfigPointSize, Resource.Id.spinnerLocationConfigPointSizeButton, Resource.String.LocationConfigPointSize, i => { _options.PointSize = i; SaveOptions(); });
            BindField(Resource.Id.spinnerLocationConfigLabels, Resource.Id.spinnerLocationConfigLabelsButton, Resource.String.LocationConfigLabels, i => { _options.LabelMode = i; SaveOptions(); });

            if (Find<CheckBox>(Resource.Id.checkBoxStatusTileEnabled) is { } stEnabled)
                stEnabled.CheckedChange += (_, e) =>
                {
                    if (_initializing) return;
                    _statusTileEnabled = e.IsChecked;
                    _isDirty = true;
                    UpdateStatusTileOptionsState(e.IsChecked);
                };
            BindField(Resource.Id.spinnerStatusTilePosition, Resource.Id.spinnerStatusTilePositionButton, Resource.String.StatusTilePosition, i =>
            {
                _statusTilePosition = (StatusTilePosition)i;
                _isDirty = true;
            });
            if (Find<Button>(Resource.Id.buttonStatusTileConfig) is { } stConfig)
                stConfig.Click += (_, _) =>
                {
                    var dialog = new DevicesStatusTileConfigDialog(_context, _storage);
                    dialog.ConfigChanged += (_, _) => RaiseChanged();
                    dialog.ShowDialog();
                };

            if (Find<Button>(Resource.Id.buttonLocationConfigCleanupPoints) is { } cleanup) cleanup.Click += OnCleanupClick;
            if (Find<Button>(Resource.Id.buttonLocationConfigDeleteAllPoints) is { } delPoints) delPoints.Click += OnDeleteAllPointsClick;
            if (Find<Button>(Resource.Id.buttonLocationConfigMoveDevices) is { } move) move.Click += OnMoveDevicesClick;
            if (Find<ImageButton>(Resource.Id.imageButtonLocationConfigDelete) is { } del) del.Click += OnDeleteLocationClick;
        }

        private void SaveOptions() => _isDirty = true;

        private void SaveAll()
        {
            try
            {
                if (!_isDirty) return;
                _options.Save(_storage);
                var config = LoadStatusTileConfig();
                config.Enabled = _statusTileEnabled;
                config.Position = _statusTilePosition;
                SaveStatusTileConfig(config);
                _isDirty = false;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task TryCloseAsync()
        {
            try
            {
                if (!_isDirty)
                {
                    _dialog?.Dismiss();
                    return;
                }
                string save = S(Resource.String.Save);
                string discard = S(Resource.String.Discard);
                string? response = await _dialogs.QuestionBox(S(Resource.String.Settings), S(Resource.String.SaveChangesQuestion), save, discard, S(Resource.String.Cancel));
                if (response == save)
                {
                    SaveAll();
                    _dialog?.Dismiss();
                }
                else if (response == discard)
                {
                    _isDirty = false;
                    _dialog?.Dismiss();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnRenameClick(object? sender, EventArgs e)
        {
            try
            {
                var location = DeviceLocations.Get(_locationId);
                if (location is null) return;
                var name = await _dialogs.InputBox(S(Resource.String.LocationRename), S(Resource.String.LocationNameMessage),
                    location.Name, S(Resource.String.OK));
                if (string.IsNullOrWhiteSpace(name)) return;
                DeviceLocations.Update(location.Id, name.Trim(), location.Ssid);
                RefreshGeneral();
                RaiseChanged();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnWlanClick(object? sender, EventArgs e)
        {
            try
            {
                var location = DeviceLocations.Get(_locationId);
                if (location is null) return;
                string? suggestion = location.Ssid ?? WifiHelper.GetCurrentSSID();
                // Empty result (neutral button) removes the binding, null = cancelled
                var ssid = await _dialogs.InputBox(S(Resource.String.LocationLinkSsid), S(Resource.String.LocationLinkSsidMessage),
                    suggestion, S(Resource.String.OK), S(Resource.String.LocationConfigWlanNone));
                if (ssid is null) return;
                DeviceLocations.Update(location.Id, location.Name, ssid);
                RefreshGeneral();
                RaiseChanged();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnCleanupClick(object? sender, EventArgs e)
        {
            try
            {
                int removed = CleanupOrphanedPoints?.Invoke() ?? 0;
                RefreshDevices();
                Toast.MakeText(_context, _context.GetString(Resource.String.LocationConfigCleanupDone, removed), ToastLength.Short)?.Show();
                if (removed > 0) RaiseChanged();
                await Task.CompletedTask;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnDeleteAllPointsClick(object? sender, EventArgs e)
        {
            try
            {
                string yes = S(Resource.String.Yes);
                var answer = await _dialogs.QuestionBox(S(Resource.String.DeleteAllPoints), S(Resource.String.DeleteAllPointsConfirm), yes, S(Resource.String.No));
                if (answer != yes) return;
                _storage.Delete("Points");
                Toast.MakeText(_context, S(Resource.String.AllPointsDeleted), ToastLength.Short)?.Show();
                RefreshDevices();
                RaiseChanged();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnMoveDevicesClick(object? sender, EventArgs e)
        {
            try
            {
                var devices = DevicesPersistence.LoadDeviceInfo()
                    .Where(d => DeviceLocations.NormalizeId(d.LocationId) == _locationId)
                    .OrderBy(d => d.Label, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                var targets = DeviceLocations.GetAll().Where(l => l.Id != _locationId).ToList();
                if (devices.Count == 0) return;
                if (targets.Count == 0)
                {
                    Toast.MakeText(_context, S(Resource.String.LocationConfigNoOtherLocation), ToastLength.Short)?.Show();
                    return;
                }

                var selected = await _dialogs.MultiSelectBox(S(Resource.String.LocationConfigMoveDevices), S(Resource.String.OK),
                    devices.Select(d => string.IsNullOrEmpty(d.Label) ? d.Identifier : d.Label).ToArray());
                if (selected is null || !selected.Any(b => b)) return;

                var targetName = await _dialogs.SelectionBox(S(Resource.String.LocationConfigMoveTarget), S(Resource.String.Cancel),
                    targets.Select(l => l.Name).ToArray());
                var target = targets.FirstOrDefault(l => l.Name == targetName);
                if (target is null) return;

                var map = new Dictionary<string, string>();
                for (int i = 0; i < devices.Count && i < selected.Length; i++)
                    if (selected[i]) map[devices[i].Identifier] = target.Id;

                await DataPoolDevices.ForceSave();
                DevicesPersistence.SetDeviceLocations(map);
                await DataPoolDevices.ReloadDevicesFromStorage();

                Toast.MakeText(_context, _context.GetString(Resource.String.LocationConfigMoveDone, map.Count), ToastLength.Short)?.Show();
                RefreshDevices();
                RaiseChanged();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnDeleteLocationClick(object? sender, EventArgs e)
        {
            try
            {
                var location = DeviceLocations.Get(_locationId);
                if (location is null || location.Id == DeviceLocations.HomeId) return;
                string move = S(Resource.String.LocationDeleteMoveDevices), deleteAll = S(Resource.String.LocationDeleteWithDevices);
                var answer = await _dialogs.QuestionBox(S(Resource.String.LocationDelete),
                    _context.GetString(Resource.String.LocationDeleteConfirm, location.Name), move, S(Resource.String.Cancel), deleteAll);
                if (answer != move && answer != deleteAll) return;

                _storage.Delete("Points");
                foreach (var key in new[] { LocationOverviewOptions.KeyStatusColors, LocationOverviewOptions.KeyRefreshMs, LocationOverviewOptions.KeyPointSize, LocationOverviewOptions.KeyLabelMode })
                    _storage.Delete(key);
                if (DeviceLocations.Delete(location.Id, answer == deleteAll))
                {
                    await DataPoolDevices.ReloadDevicesFromStorage();
                    RaiseChanged();
                    _dialog?.Dismiss();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        #endregion

        #region Floor plans

        private List<FloorPlanConfig> LoadFloorPlans()
        {
            try
            {
                var json = _storage.Get("FloorPlans", "[]");
                if (string.IsNullOrEmpty(json) || json == "[]") return new();
                var options = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                return System.Text.Json.JsonSerializer.Deserialize<List<FloorPlanConfig>>(json, options) ?? new();
            }
            catch { return new(); }
        }

        private void SaveFloorPlans()
        {
            try
            {
                _floorPlans = _floorPlans.OrderBy(f => f.PageIndex).ToList();
                _storage.Put("FloorPlans", System.Text.Json.JsonSerializer.Serialize(_floorPlans));
                DevicesOverview.MarkFloorPlansDirty();
                RefreshFloorPlans();
                RaiseChanged();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ShowFloorPlanSelection(int pageIndex)
        {
            try
            {
                var items = new List<SimpleSelectionBoxItem>();
                int id = 0;
                var galleryDrawable = AndroidX.Core.Content.ContextCompat.GetDrawable(_context, Resource.Drawable.FABImage);
                items.Add(new SimpleSelectionBoxItem(id++, S(Resource.String.SelectFromGallery), "gallery", false, galleryDrawable));
                foreach (var (name, resId) in PresetImages)
                {
                    var drawableId = _context.Resources?.GetIdentifier(name, "drawable", _context.PackageName) ?? 0;
                    if (drawableId <= 0) continue;
                    var drawable = AndroidX.Core.Content.ContextCompat.GetDrawable(_context, drawableId);
                    items.Add(new SimpleSelectionBoxItem(id++, S(resId), name, false, drawable));
                }

                var box = new SimpleSelectionBox(_context, S(Resource.String.SelectFloorPlan), items, AppLayout.AppModeValue.dark, smallItems: false, largeItems: true, noImageTint: true);
                box.ItemSelected += (_, item) =>
                {
                    if (item.Key == "gallery") OpenGalleryPicker(pageIndex);
                    else SetFloorPlan(pageIndex, item.Key, false);
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OpenGalleryPicker(int pageIndex)
        {
            try
            {
                if (_context is not Android.App.Activity activity) return;
                var intent = new Intent(Intent.ActionOpenDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType("image/*");
                intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
                ActivityResultReceived -= OnActivityResult;
                ActivityResultReceived += OnActivityResult;
                activity.StartActivityForResult(intent, RequestCodeBase + pageIndex);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnActivityResult(object? sender, (int requestCode, Android.App.Result resultCode, Intent? data) args)
        {
            try
            {
                ActivityResultReceived -= OnActivityResult;
                if (args.resultCode != Android.App.Result.Ok || args.data?.Data is not { } uri) return;
                int pageIndex = args.requestCode - RequestCodeBase;
                if (pageIndex < 0 || pageIndex > 2) return;
                var localPath = CopyImageToAppDirectory(uri, pageIndex);
                if (!string.IsNullOrEmpty(localPath))
                    SetFloorPlan(pageIndex, localPath, true);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetFloorPlan(int pageIndex, string imageSource, bool isCustomImage)
        {
            var config = _floorPlans.FirstOrDefault(f => f.PageIndex == pageIndex);
            if (config == null)
            {
                config = new FloorPlanConfig { PageIndex = pageIndex };
                _floorPlans.Add(config);
            }
            config.ImageSource = imageSource;
            config.IsCustomImage = isCustomImage;
            config.Rotation = 0;
            SaveFloorPlans();
        }

        private void RotateFloorPlan(int pageIndex)
        {
            var config = _floorPlans.FirstOrDefault(f => f.PageIndex == pageIndex);
            if (config == null) return;
            config.Rotation = (config.Rotation + 90) % 360;
            SaveFloorPlans();
        }

        private void ClearFloorPlan(int pageIndex)
        {
            var config = _floorPlans.FirstOrDefault(f => f.PageIndex == pageIndex);
            if (config == null) return;
            _floorPlans.Remove(config);
            SaveFloorPlans();
        }

        private async void OnDeleteCustomFloorPlansClick(object? sender, EventArgs e)
        {
            try
            {
                var custom = _floorPlans.Where(f => f.IsCustomImage).ToList();
                if (custom.Count == 0)
                {
                    Toast.MakeText(_context, S(Resource.String.NoCustomFloorPlans), ToastLength.Short)?.Show();
                    return;
                }
                string yes = S(Resource.String.Yes);
                var answer = await _dialogs.QuestionBox(S(Resource.String.DeleteCustomFloorPlans), S(Resource.String.DeleteCustomFloorPlansConfirm), yes, S(Resource.String.No));
                if (answer != yes) return;

                foreach (var f in custom)
                {
                    try { if (!string.IsNullOrEmpty(f.ImageSource) && File.Exists(f.ImageSource)) File.Delete(f.ImageSource); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                _floorPlans.RemoveAll(f => f.IsCustomImage);
                SaveFloorPlans();
                Toast.MakeText(_context, S(Resource.String.CustomFloorPlansDeleted), ToastLength.Short)?.Show();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private string GetShortImageName(FloorPlanConfig config)
        {
            if (config.IsCustomImage) return S(Resource.String.CustomImage);
            foreach (var (name, resId) in PresetImages)
                if (name == config.ImageSource) return S(resId);
            return config.ImageSource ?? "?";
        }

        private static string GetFloorPlansDirectory()
        {
            var dir = Path.Combine(Android.App.Application.Context.FilesDir!.AbsolutePath, "floorplans");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        private string? CopyImageToAppDirectory(Android.Net.Uri sourceUri, int pageIndex)
        {
            try
            {
                // Unique name so a cached bitmap of a previous image is never reused
                var destPath = Path.Combine(GetFloorPlansDirectory(), $"floorplan_{_locationId}_{pageIndex}_{DateTime.Now.Ticks}.png");
                using var input = _context.ContentResolver?.OpenInputStream(sourceUri);
                if (input == null) return null;
                using (var output = File.Create(destPath))
                    input.CopyTo(output);

                // Remove the previous custom image of this page
                var old = _floorPlans.FirstOrDefault(f => f.PageIndex == pageIndex && f.IsCustomImage)?.ImageSource;
                try { if (!string.IsNullOrEmpty(old) && old != destPath && File.Exists(old)) File.Delete(old); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                return destPath;
            }
            catch { return null; }
        }

        #endregion
    }
}
