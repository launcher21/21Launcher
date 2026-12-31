using Android.Content;
using Android.Views;
using Android.Widget;
using Android.Webkit; // ADDED
using AndroidX.ConstraintLayout.Widget;
using Google.Android.Material.FloatingActionButton; // ADDED
using Launcher21.Helpers;
using Launcher21.Models;
using Launcher21.Models.Devices;
using System;
using System.Collections.Generic;
using System.Linq;
using static Launcher21.AppDimension;

namespace Launcher21.Settings
{
    public class DeviceSettingsDialog
    {
        private const int MaxSensorBadges = 6;
        
        public event EventHandler? Closed;
        public event EventHandler<string>? DeviceDeleted;

        private readonly Context _context;
        private readonly DeviceItem _device;
        private Android.App.Dialog? _dialog;
        private bool _isDirty;
        private bool _isSaving; // Prevents showing save confirmation when already saving
        private bool _isClosingConfirmed; // Prevents multiple close confirmations

        private EditText? _nameEditText;
        private TextView? _categoryTextView;
        private ImageButton? _categoryButton;
        private TextView? _groupTextView;
        private ImageButton? _groupButton;
        private ImageButton? _groupAddButton;
        private CheckBox? _visibleCheckBox;
        private CheckBox? _favoriteCheckBox;
        private CheckBox? _excludeFromStatusTileCheckBox;
        private CheckBox? _ignoreConnectionCheckBox;
        private CheckBox? _hideBrightnessSliderCheckBox;
        private CheckBox? _includeInSelectionCheckBox;
        private CheckBox? _includeInAllPowerCheckBox;
        private CheckBox? _includeInAllCoverCheckBox;
        private CheckBox? _includeInAllTemperatureCheckBox;
        private CheckBox? _invertGroupSwitchingCheckBox;
        private CheckBox? _solarProducerCheckBox;
        private EditText? _solarPeakPowerEditText;
        private bool _solarCapable;
        private bool _selectedSolar;
        private CheckBox? _confirmSwitchingCheckBox;
        private EditText? _ipEditText;
        private TextView? _wifiSsidTextView;
        private ImageButton? _openWebButton;
        private LinearLayout? _sensorsListLayout;
        private TextView? _sensorsTitle;
        private TextView? _deviceTypeInfo;
        
        // Current selections
        private int _selectedCategoryIndex;
        private DeviceType _selectedLightType;
        private DeviceUsage _selectedUsage;
        private TextView? _usageTextView;
        private ImageButton? _usageIconButton;
        private string _selectedIcon = string.Empty;
        private TextView? _lightTypeTextView;
        private TextView? _segmentCountTextView;
        private SeekBar? _segmentCountSeekBar;
        private DeviceGroup _selectedGroup;
        private string? _selectedCustomGroup;
        private string _selectedLocationId = DeviceLocations.HomeId;
        private TextView? _locationTextView;
        
        // ? NEW: Extended sensor control structure for expanded settings
        private readonly List<SensorControlEntry> _sensorControls = new();
        private readonly List<(DeviceFunctionItem Function, EditText Name, CheckBox Tile, RadioButton? Main, Dictionary<DeviceFunctionSlot, RadioButton> Slots)> _functionControls = new();
        private RadioButton? _currentMainRadio;
        
        /// <summary>
        /// Holds all UI controls for a single sensor's settings
        /// </summary>
        private sealed class SensorControlEntry
        {
            public SensorItem Sensor { get; set; } = null!;
            public RadioButton? DefaultRadio { get; set; }
            public CheckBox? DefaultCheckBox { get; set; }
            public CheckBox? TileCheckBox { get; set; }
            public CheckBox? BadgeCheckBox { get; set; }
            public string? NewUserName { get; set; }
            public bool NameChanged { get; set; }
            public LinearLayout? ExpandedContent { get; set; }
            public TextView? ExpandIndicator { get; set; }
            public bool IsExpanded { get; set; }

            // Warning controls for numeric sensors
            public EditText? WarningMinEdit { get; set; }
            public EditText? WarningMaxEdit { get; set; }
            
            // Warning controls for binary sensors  
            public CheckBox? WarningState0CheckBox { get; set; }
            public CheckBox? WarningState1CheckBox { get; set; }

            // Warning level selection (None / Warning / Alert)
            public RadioButton? WarningLevelNoneRadio { get; set; }
            public RadioButton? WarningLevelWarningRadio { get; set; }
            public RadioButton? WarningLevelAlertRadio { get; set; }

            // Container for warning section (so it can be rebuilt when AnalogType changes)
            public LinearLayout? WarningContainer { get; set; }

            // Container for threshold controls (min/max or binary checkboxes) - hidden when level is None
            public LinearLayout? WarningThresholdContainer { get; set; }

            // Analog type spinner (only for InputAnalog/Voltage/Voltmeter)
            public Spinner? AnalogTypeSpinner { get; set; }
            // ? NEW: Maps spinner index to AnalogInputType (filtered list for Voltage sensors)
            public List<AnalogInputType>? AnalogTypeMapping { get; set; }
        }

        // Device is not loaded into DataPoolDevices (e.g. other location): changes are written directly to persistence
        private readonly bool _isDetached;

        public DeviceSettingsDialog(Context context, DeviceItem device, bool isDetached = false)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _isDetached = isDetached;
        }

        public void ShowDialog()
        {
            try
            {
                // ? NEW: Pause polling while dialog is open
                DataPoolDevices.PausePolling();
                
                _dialog = new Android.App.Dialog(_context);
                _dialog.SetContentView(Resource.Layout.DevicesSettings);
                AppLayout.SetPopUpLayout(_dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
                _dialog.DismissEvent += OnDialogDismiss;
                
                // Handle outside touch - intercept and show save confirmation if needed
                _dialog.SetCanceledOnTouchOutside(false); // We handle this manually
                _dialog.SetOnCancelListener(new DialogCancelListener(this));
                
                _dialog.Show();

                InitializeControls();
                InitializeValues();
                WireUpEvents();

                // Handler feuern beim Aufbau (Radio/Checkbox/Text/Spinner); das sind keine Nutzeränderungen
                _isDirty = false;
                _dialog.Window?.DecorView.Post(() => _isDirty = false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Listener for dialog cancel events (back button when cancelable)
        /// </summary>
        private sealed class DialogCancelListener : Java.Lang.Object, IDialogInterfaceOnCancelListener
        {
            private readonly DeviceSettingsDialog _parent;
            
            public DialogCancelListener(DeviceSettingsDialog parent)
            {
                _parent = parent;
            }
            
            public void OnCancel(IDialogInterface? dialog)
            {
                // Don't actually cancel - show confirmation instead
                _ = _parent.TryCloseDialogAsync();
            }
        }

        private void InitializeControls()
        {
            if (_dialog is null) return;

            try
            {
                var headerLayout = _dialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutDeviceSettingsHeader);
                if (headerLayout is not null && AppLayout.AppStyle is not null)
                    headerLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);

                _nameEditText = _dialog.FindViewById<EditText>(Resource.Id.editTextDeviceName);
                _categoryTextView = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceCategory);
                _categoryButton = _dialog.FindViewById<ImageButton>(Resource.Id.buttonDeviceCategory);
                _groupTextView = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceGroup);
                _groupButton = _dialog.FindViewById<ImageButton>(Resource.Id.buttonDeviceGroup);
                _visibleCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxDeviceVisible);
                _favoriteCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxDeviceFavorite);
                _excludeFromStatusTileCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxExcludeFromStatusTile);
                _ignoreConnectionCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxIgnoreConnectionStatus);
                _hideBrightnessSliderCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxHideBrightnessSlider);
                _includeInSelectionCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxIncludeInSelection);
                _includeInAllPowerCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxIncludeInAllPower);
                _includeInAllCoverCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxIncludeInAllCover);
                _includeInAllTemperatureCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxIncludeInAllTemperature);
                _invertGroupSwitchingCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxInvertGroupSwitching);
                _solarProducerCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxSolarProducer);
                _solarPeakPowerEditText = _dialog.FindViewById<EditText>(Resource.Id.editTextSolarPeakPower);
                _confirmSwitchingCheckBox = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxConfirmSwitching);
                _ipEditText = _dialog.FindViewById<EditText>(Resource.Id.editTextDeviceIP);
                _wifiSsidTextView = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceWifiSSID);
                _openWebButton = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceSettingsOpenWeb);
                _sensorsListLayout = _dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutDeviceSensorsList);
                _sensorsTitle = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceSensorsTitle); // Still reference TextView, but we'll control parent visibility
                _deviceTypeInfo = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceTypeInfo);
                _groupAddButton = _dialog.FindViewById<ImageButton>(Resource.Id.buttonDeviceGroupAdd);
                _lightTypeTextView = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceLightType);

                var infoHeader = _dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutDeviceInfoHeader);
                var infoContent = _dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutDeviceInfoContent);
                var infoArrow = _dialog.FindViewById<ImageButton>(Resource.Id.textViewDeviceInfoArrow);
                if (infoHeader is not null && infoContent is not null)
                {
                    infoHeader.Click += (_, _) =>
                    {
                        bool expand = infoContent.Visibility != ViewStates.Visible;
                        infoContent.Visibility = expand ? ViewStates.Visible : ViewStates.Gone;
                        infoArrow?.Animate()?.Rotation(expand ? 0f : 180f)?.SetDuration(500)?.Start();
                    };
                }

                if (_dialog.FindViewById<ImageButton>(Resource.Id.buttonDeviceLightType) is { } lightTypeButton)
                {
                    lightTypeButton.Click += OnLightTypeButtonClick;
                    if (AppLayout.AppStyle is not null)
                        lightTypeButton.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                }
                if (_lightTypeTextView is not null) _lightTypeTextView.Click += OnLightTypeButtonClick;

                _usageTextView = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceUsage);
                if (_usageTextView is not null) _usageTextView.Click += OnUsageButtonClick;
                _usageIconButton = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceUsageIcon);

                if (_dialog.FindViewById<ImageButton>(Resource.Id.buttonDeviceUsage) is { } usageButton)
                {
                    usageButton.Click += OnUsageButtonClick;
                    if (AppLayout.AppStyle is not null)
                        usageButton.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                }

                _segmentCountTextView = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceSegmentCount);
                _segmentCountSeekBar = _dialog.FindViewById<SeekBar>(Resource.Id.seekBarDeviceSegmentCount);
                if (_segmentCountSeekBar is not null)
                    _segmentCountSeekBar.ProgressChanged += (s, e) => UpdateSegmentCountText(e.Progress);

                // Style category/group buttons with accent color background
                if (AppLayout.AppStyle is not null)
                {
                    var colorStateList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                    foreach (var btn in new[] { _categoryButton, _groupButton, _groupAddButton })
                    {
                        if (btn is not null)
                            btn.BackgroundTintList = colorStateList;
                    }
                }

                // Setup Category Button
                if (_categoryButton is not null)
                {
                    _categoryButton.Click += OnCategoryButtonClick;
                }
                
                // ? NEW: Also allow clicking on category label and value to open selection
                var categoryLabel = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceCategoryLabel);
                if (categoryLabel is not null)
                {
                    categoryLabel.Click += OnCategoryButtonClick;
                }
                if (_categoryTextView is not null)
                {
                    _categoryTextView.Click += OnCategoryButtonClick;
                }

                // Setup Group Button
                if (_groupButton is not null)
                {
                    _groupButton.Click += OnGroupButtonClick;
                }
                
                // ? NEW: Also allow clicking on group label and value to open selection
                var groupLabel = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceGroupLabel);
                if (groupLabel is not null)
                {
                    groupLabel.Click += OnGroupButtonClick;
                }
                if (_groupTextView is not null)
                {
                    _groupTextView.Click += OnGroupButtonClick;
                }

                // Setup Group Add Button
                if (_groupAddButton is not null)
                {
                    _groupAddButton.Click += OnGroupAddButtonClick;
                }

                // Location selection
                _locationTextView = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceLocation);
                if (_locationTextView is not null) _locationTextView.Click += OnLocationButtonClick;
                if (_dialog.FindViewById<TextView>(Resource.Id.textViewDeviceLocationLabel) is { } locationLabel)
                    locationLabel.Click += OnLocationButtonClick;
                if (_dialog.FindViewById<ImageButton>(Resource.Id.buttonDeviceLocation) is { } locationButton)
                {
                    locationButton.Click += OnLocationButtonClick;
                    if (AppLayout.AppStyle is not null)
                        locationButton.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                }
                if (_dialog.FindViewById<ImageButton>(Resource.Id.buttonDeviceLocationAdd) is { } locationAddButton)
                {
                    locationAddButton.Click += OnLocationAddButtonClick;
                    if (AppLayout.AppStyle is not null)
                        locationAddButton.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnLocationAddButtonClick(object? sender, EventArgs e)
        {
            try
            {
                var id = await DiscoveryLocationAssignment.CreateLocationAsync(_context);
                if (id is null || id == _selectedLocationId) return;
                _selectedLocationId = id;
                if (_locationTextView is not null) _locationTextView.Text = DeviceLocations.GetName(id);
                _isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnLocationButtonClick(object? sender, EventArgs e)
        {
            try
            {
                var id = await DiscoveryLocationAssignment.SelectLocationAsync(_context, _context.GetString(Resource.String.LocationSelect));
                if (id is null || id == _selectedLocationId) return;
                _selectedLocationId = id;
                if (_locationTextView is not null) _locationTextView.Text = DeviceLocations.GetName(id);
                _isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private string GetLightTypeName(DeviceType type) => type switch
        {
            DeviceType.LightWhite => _context.Resources?.GetString(Resource.String.DeviceTypeLightWhite) ?? "White",
            DeviceType.LightCT => _context.Resources?.GetString(Resource.String.DeviceTypeLightCT) ?? "CT",
            _ => _context.Resources?.GetString(Resource.String.DeviceTypeLightRGB) ?? "RGB"
        };

        private void UpdateSegmentCountText(int progress)
        {
            if (_segmentCountTextView is null) return;
            var ctx = Android.App.Application.Context;
            string value = progress switch
            {
                0 => ctx.GetString(Resource.String.DeviceSegmentCountAuto) ?? "Auto",
                1 => ctx.GetString(Resource.String.DeviceSegmentCountOff) ?? "1",
                _ => progress.ToString()
            };
            _segmentCountTextView.Text = value;
        }

        private void OnLightTypeButtonClick(object? sender, EventArgs e)
        {
            var types = new List<SimpleSelectionBoxItem>
            {
                new(0, GetLightTypeName(DeviceType.LightRGB), "rgb", _selectedLightType == DeviceType.LightRGB),
                new(1, GetLightTypeName(DeviceType.LightCT), "ct", _selectedLightType == DeviceType.LightCT),
                new(2, GetLightTypeName(DeviceType.LightWhite), "white", _selectedLightType == DeviceType.LightWhite)
            };

            var selectionBox = new SimpleSelectionBox(_context,
                _context.Resources?.GetString(Resource.String.DeviceLightType) ?? "Light type",
                types,
                AppLayout.AppModeValue.dark,
                true);

            selectionBox.ItemSelected += (_, item) =>
            {
                _selectedLightType = item.ID switch { 1 => DeviceType.LightCT, 2 => DeviceType.LightWhite, _ => DeviceType.LightRGB };
                if (_lightTypeTextView is not null) _lightTypeTextView.Text = GetLightTypeName(_selectedLightType);
                _isDirty = true;
            };
        }

        private string GetUsageName(DeviceUsage usage) => usage switch
        {
            DeviceUsage.Fan => _context.Resources?.GetString(Resource.String.DeviceTypeFan) ?? "Fan",
            DeviceUsage.Heater => _context.Resources?.GetString(Resource.String.DeviceUsageHeater) ?? "Heater",
            DeviceUsage.Pump => _context.Resources?.GetString(Resource.String.DeviceUsagePump) ?? "Pump",
            _ => _context.Resources?.GetString(Resource.String.DeviceTypeLight) ?? "Light"
        };

        private void UpdateUsageIcon()
        {
            if (_usageIconButton is null) return;
            bool custom = DataPoolDevices.SupportsCustomIcon(_device);
            _usageIconButton.Visibility = custom ? ViewStates.Visible : ViewStates.Gone;
            _usageIconButton.Click -= OnIconButtonClick;
            if (!custom) return;
            _usageIconButton.Click += OnIconButtonClick;
            int icon = DataPoolDevices.GetDrawableId(string.IsNullOrEmpty(_selectedIcon) ? DataPoolDevices.GetDefaultIconName(_device) : _selectedIcon);
            if (icon != 0) _usageIconButton.SetImageResource(icon);
        }

        private void OnIconButtonClick(object? sender, EventArgs e)
        {
            var items = new List<SimpleSelectionBoxItem>
            {
                new(0, _context.Resources?.GetString(Resource.String.DeviceIconAutomatic) ?? "Automatic", string.Empty, string.IsNullOrEmpty(_selectedIcon))
            };
            int id = 1;
            foreach (var name in DataPoolDevices.SelectableIcons)
            {
                int res = DataPoolDevices.GetDrawableId(name);
                if (res == 0) continue;
                items.Add(new SimpleSelectionBoxItem(id++, string.Empty, name, name == _selectedIcon,
                    image: AndroidX.Core.Content.ContextCompat.GetDrawable(_context, res)));
            }
            var box = new SimpleSelectionBox(_context,
                _context.Resources?.GetString(Resource.String.DeviceIcon) ?? "Icon",
                items, AppLayout.AppModeValue.dark, true);
            box.ItemSelected += (_, item) =>
            {
                _selectedIcon = item.Key;
                UpdateUsageIcon();
                _isDirty = true;
            };
        }

        private string GetSolarUsageName(bool solar) => solar
            ? _context.Resources?.GetString(Resource.String.DeviceUsageSolar) ?? "Solar"
            : _context.Resources?.GetString(Resource.String.DeviceUsageConsumer) ?? "Consumer";

        private void OnUsageButtonClick(object? sender, EventArgs e)
        {
            if (_solarCapable)
            {
                var solarItems = new List<SimpleSelectionBoxItem>
                {
                    new(0, GetSolarUsageName(false), "Sensor", !_selectedSolar),
                    new(1, GetSolarUsageName(true), "Solar", _selectedSolar)
                };
                var solarBox = new SimpleSelectionBox(_context,
                    _context.Resources?.GetString(Resource.String.DeviceUsage) ?? "Usage",
                    solarItems, AppLayout.AppModeValue.dark, true);
                solarBox.ItemSelected += (_, item) =>
                {
                    _selectedSolar = item.ID == 1;
                    if (_usageTextView is not null) _usageTextView.Text = GetSolarUsageName(_selectedSolar);
                    UpdateSolarPeakEnabled();
                    _isDirty = true;
                };
                return;
            }
            var usages = new[] { DeviceUsage.Light, DeviceUsage.Fan, DeviceUsage.Heater, DeviceUsage.Pump };
            var items = usages.Select((u, i) => new SimpleSelectionBoxItem(i, GetUsageName(u), u.ToString(), _selectedUsage == u)).ToList();
            var selectionBox = new SimpleSelectionBox(_context,
                _context.Resources?.GetString(Resource.String.DeviceUsage) ?? "Usage",
                items, AppLayout.AppModeValue.dark, true);
            selectionBox.ItemSelected += (_, item) =>
            {
                var previous = _selectedUsage;
                _selectedUsage = usages[item.ID];
                if (_usageTextView is not null) _usageTextView.Text = GetUsageName(_selectedUsage);
                UpdateUsageIcon();
                // Non-light loads
                if (_includeInAllPowerCheckBox is not null && (previous == DeviceUsage.Light) != (_selectedUsage == DeviceUsage.Light))
                    _includeInAllPowerCheckBox.Checked = _selectedUsage == DeviceUsage.Light;
                _isDirty = true;
            };
        }

        private void OnCategoryButtonClick(object? sender, EventArgs e)
        {
            var categories = new List<SimpleSelectionBoxItem>
            {
                new(0, _context.Resources?.GetString(Resource.String.DeviceTypeLight) ?? "Light", "light", _selectedCategoryIndex == 0),
                new(1, _context.Resources?.GetString(Resource.String.DeviceTypeSwitch) ?? "Switch", "switch", _selectedCategoryIndex == 1),
                new(2, _context.Resources?.GetString(Resource.String.DeviceTypeSensor) ?? "Sensor", "sensor", _selectedCategoryIndex == 2),
                new(3, _context.Resources?.GetString(Resource.String.DeviceTypeClimate) ?? "Climate", "climate", _selectedCategoryIndex == 3)
            };

            var selectionBox = new SimpleSelectionBox(_context, 
                _context.Resources?.GetString(Resource.String.DeviceCategory) ?? "Category", 
                categories, 
                AppLayout.AppModeValue.dark, 
                true);
            
            selectionBox.ItemSelected += (_, item) =>
            {
                _selectedCategoryIndex = item.ID;
                UpdateCategoryButtonText();
                _isDirty = true;
            };
        }

        private void OnGroupButtonClick(object? sender, EventArgs e)
        {
            var groups = new List<SimpleSelectionBoxItem>();
            int id = 0;

            // Determine which rooms are already in use by any device
            var usedCustomGroups = DataPoolDevices.Devices
                .Where(d => !string.IsNullOrEmpty(d.CustomGroupName))
                .Select(d => d.CustomGroupName!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            string inUseLabel = _context.Resources?.GetString(Resource.String.DeviceGroupInUse) ?? "in use";

            // 'No assignment' always first
            groups.Add(new SimpleSelectionBoxItem(
                id++,
                GetGroupDisplayName(DeviceGroup.None),
                "none",
                string.IsNullOrEmpty(_selectedCustomGroup)
            ));

            // Used rooms first, then the rest (each in list order)
            foreach (var customGroup in DataPoolDevices.CustomGroups.OrderByDescending(g => usedCustomGroups.Contains(g)))
            {
                bool isSelected = string.Equals(_selectedCustomGroup, customGroup, StringComparison.OrdinalIgnoreCase);
                bool used = usedCustomGroups.Contains(customGroup);
                groups.Add(new SimpleSelectionBoxItem(
                    id++,
                    customGroup,
                    $"custom:{customGroup}",
                    isSelected,
                    subTitle: used ? inUseLabel : null
                ));
            }

            var selectionBox = new SimpleSelectionBox(_context, 
                _context.Resources?.GetString(Resource.String.DeviceGroup) ?? "Group", 
                groups, 
                AppLayout.AppModeValue.dark, 
                true);

            selectionBox.ItemSelected += (_, item) =>
            {
                if (item.Key == "none")
                {
                    _selectedGroup = DeviceGroup.None;
                    _selectedCustomGroup = null;
                }
                else if (item.Key.StartsWith("custom:"))
                {
                    _selectedCustomGroup = item.Key[7..];
                    _selectedGroup = DeviceGroup.Other; // Fallback for persistence
                }
                UpdateGroupButtonText();
                _isDirty = true;
            };
        }

        private async void OnGroupAddButtonClick(object? sender, EventArgs e)
        {
            try
            {
                var dialogs = new Dialogs(_context);
                string? newGroupName = await dialogs.InputBox(
                    _context.Resources?.GetString(Resource.String.AddGroupTitle) ?? "New Group",
                    _context.Resources?.GetString(Resource.String.AddGroupHint) ?? "Enter group name",
                    "",
                    _context.Resources?.GetString(Resource.String.OK) ?? "OK",
                    _context.Resources?.GetString(Resource.String.Cancel) ?? "Cancel");

                if (!string.IsNullOrWhiteSpace(newGroupName))
                {
                    if (DataPoolDevices.AddCustomGroup(newGroupName))
                    {
                        _selectedCustomGroup = newGroupName.Trim();
                        _selectedGroup = DeviceGroup.Other;
                        UpdateGroupButtonText();
                        _isDirty = true;
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }


        private void UpdateCategoryButtonText()
        {
            if (_categoryTextView is null) return;
            
            _categoryTextView.Text = _selectedCategoryIndex switch
            {
                0 => _context.Resources?.GetString(Resource.String.DeviceTypeLight) ?? "Light",
                1 => _context.Resources?.GetString(Resource.String.DeviceTypeSwitch) ?? "Switch",
                2 => _context.Resources?.GetString(Resource.String.DeviceTypeSensor) ?? "Sensor",
                3 => _context.Resources?.GetString(Resource.String.DeviceTypeClimate) ?? "Climate",
                _ => "Unknown"
            };
        }

        private void UpdateGroupButtonText()
        {
            if (_groupTextView is null) return;
            
            // Show custom group name if selected, otherwise show enum display name
            if (!string.IsNullOrEmpty(_selectedCustomGroup))
            {
                _groupTextView.Text = _selectedCustomGroup;
            }
            else
            {
                _groupTextView.Text = GetGroupDisplayName(DeviceGroup.None);
            }
        }

        /// <summary>
        /// ? NEW: Get localized group name from enum
        /// </summary>
        private string GetGroupDisplayName(DeviceGroup group)
        {
            return group switch
            {
                DeviceGroup.None => _context.Resources?.GetString(Resource.String.DeviceGroupNone) ?? "- no assignment -",
                DeviceGroup.LivingRoom => _context.Resources?.GetString(Resource.String.DeviceGroupLivingRoom) ?? "Living Room",
                DeviceGroup.Kitchen => _context.Resources?.GetString(Resource.String.DeviceGroupKitchen) ?? "Kitchen",
                DeviceGroup.DiningRoom => _context.Resources?.GetString(Resource.String.DeviceGroupDiningRoom) ?? "Dining Room",
                DeviceGroup.Bedroom => _context.Resources?.GetString(Resource.String.DeviceGroupBedroom) ?? "Bedroom",
                DeviceGroup.Bathroom => _context.Resources?.GetString(Resource.String.DeviceGroupBathroom) ?? "Bathroom",
                DeviceGroup.Bath => _context.Resources?.GetString(Resource.String.DeviceGroupBath) ?? "Bath",
                DeviceGroup.Toilet => _context.Resources?.GetString(Resource.String.DeviceGroupToilet) ?? "Toilet",
                DeviceGroup.Hallway => _context.Resources?.GetString(Resource.String.DeviceGroupHallway) ?? "Hallway",
                DeviceGroup.Stairway => _context.Resources?.GetString(Resource.String.DeviceGroupStairway) ?? "Stairway",
                DeviceGroup.Office => _context.Resources?.GetString(Resource.String.DeviceGroupOffice) ?? "Office",
                DeviceGroup.Workroom => _context.Resources?.GetString(Resource.String.DeviceGroupWorkroom) ?? "Workroom",
                DeviceGroup.Childroom => _context.Resources?.GetString(Resource.String.DeviceGroupChildroom) ?? "Children's Room",
                DeviceGroup.Guestroom => _context.Resources?.GetString(Resource.String.DeviceGroupGuestroom) ?? "Guest Room",
                DeviceGroup.Basement => _context.Resources?.GetString(Resource.String.DeviceGroupBasement) ?? "Basement",
                DeviceGroup.Laundry => _context.Resources?.GetString(Resource.String.DeviceGroupLaundry) ?? "Laundry",
                DeviceGroup.Heating => _context.Resources?.GetString(Resource.String.DeviceGroupHeating) ?? "Heating",
                DeviceGroup.Storage => _context.Resources?.GetString(Resource.String.DeviceGroupStorage) ?? "Storage",
                DeviceGroup.Workshop => _context.Resources?.GetString(Resource.String.DeviceGroupWorkshop) ?? "Workshop",
                DeviceGroup.Outdoor => _context.Resources?.GetString(Resource.String.DeviceGroupOutdoor) ?? "Outdoor",
                DeviceGroup.Terrace => _context.Resources?.GetString(Resource.String.DeviceGroupTerrace) ?? "Terrace",
                DeviceGroup.Garden => _context.Resources?.GetString(Resource.String.DeviceGroupGarden) ?? "Garden",
                DeviceGroup.Conservatory => _context.Resources?.GetString(Resource.String.DeviceGroupConservatory) ?? "Conservatory",
                DeviceGroup.Garage => _context.Resources?.GetString(Resource.String.DeviceGroupGarage) ?? "Garage",
                DeviceGroup.Carport => _context.Resources?.GetString(Resource.String.DeviceGroupCarport) ?? "Carport",
                DeviceGroup.GardenHouse => _context.Resources?.GetString(Resource.String.DeviceGroupGardenHouse) ?? "Garden House",
                DeviceGroup.Car => _context.Resources?.GetString(Resource.String.DeviceGroupCar) ?? "Car",
                DeviceGroup.Van => _context.Resources?.GetString(Resource.String.DeviceGroupVan) ?? "Van",
                DeviceGroup.Camper => _context.Resources?.GetString(Resource.String.DeviceGroupCamper) ?? "Camper",
                DeviceGroup.RV => _context.Resources?.GetString(Resource.String.DeviceGroupRV) ?? "RV",
                DeviceGroup.Caravan => _context.Resources?.GetString(Resource.String.DeviceGroupCaravan) ?? "Caravan",
                DeviceGroup.Vehicle => _context.Resources?.GetString(Resource.String.DeviceGroupVehicle) ?? "Vehicle",
                DeviceGroup.System => _context.Resources?.GetString(Resource.String.DeviceGroupSystem) ?? "System",
                DeviceGroup.Technology => _context.Resources?.GetString(Resource.String.DeviceGroupTechnology) ?? "Technology",
                DeviceGroup.Security => _context.Resources?.GetString(Resource.String.DeviceGroupSecurity) ?? "Security",
                DeviceGroup.Climate => _context.Resources?.GetString(Resource.String.DeviceGroupClimate) ?? "Climate",
                DeviceGroup.Water => _context.Resources?.GetString(Resource.String.DeviceGroupWater) ?? "Water",
                DeviceGroup.Gas => _context.Resources?.GetString(Resource.String.DeviceGroupGas) ?? "Gas",
                DeviceGroup.Electricity => _context.Resources?.GetString(Resource.String.DeviceGroupElectricity) ?? "Electricity",
                DeviceGroup.Battery => _context.Resources?.GetString(Resource.String.DeviceGroupBattery) ?? "Battery",
                DeviceGroup.Solar => _context.Resources?.GetString(Resource.String.DeviceGroupSolar) ?? "Solar",
                DeviceGroup.Light => _context.Resources?.GetString(Resource.String.DeviceGroupLight) ?? "Light",
                DeviceGroup.Indoor => _context.Resources?.GetString(Resource.String.DeviceGroupIndoor) ?? "Indoor",
                DeviceGroup.Outside => _context.Resources?.GetString(Resource.String.DeviceGroupOutside) ?? "Outside",
                DeviceGroup.Other => _context.Resources?.GetString(Resource.String.DeviceGroupOther) ?? "Other",
                _ => _context.Resources?.GetString(Resource.String.DeviceGroupNone) ?? "- no assignment -"
            };
        }

        private void InitializeValues()
        {
            try
            {
                if (_nameEditText is not null)
                {
                    _nameEditText.Text = _device.Label;
                    _nameEditText.TextChanged += (s, e) => _isDirty = true;
                }

                // Initialize category selection
                _selectedCategoryIndex = _device.DisplayCategory.ToLower() switch
                {
                    "light" => 0,
                    "switch" => 1,
                    "sensor" => 2,
                    "climate" => 3,
                    _ => 0
                };
                UpdateCategoryButtonText();

                // Light type selection (Govee only: capabilities cannot be detected via LAN API)
                _selectedLightType = _device.Type;
                if (_dialog?.FindViewById<View>(Resource.Id.linearLayoutDeviceLightType) is { } lightTypeLayout)
                {
                    lightTypeLayout.Visibility = DataPoolDevices.SupportsLightTypeSelection(_device) ? ViewStates.Visible : ViewStates.Gone;
                    if (_lightTypeTextView is not null) _lightTypeTextView.Text = GetLightTypeName(_selectedLightType);
                }
                _selectedUsage = _device.Usage;
                _selectedIcon = _device.CustomIcon;
                if (_dialog?.FindViewById<View>(Resource.Id.linearLayoutDeviceUsage) is { } usageLayout)
                {
                    usageLayout.Visibility = _device.SupportsUsageSelection ? ViewStates.Visible : ViewStates.Gone;
                    if (_usageTextView is not null) _usageTextView.Text = GetUsageName(_selectedUsage);
                }
                UpdateUsageIcon();
                _selectedGroup = _device.Group;
                _selectedCustomGroup = _device.CustomGroupName;
                UpdateGroupButtonText();

                _selectedLocationId = DeviceLocations.NormalizeId(_device.LocationId);
                if (_locationTextView is not null) _locationTextView.Text = DeviceLocations.GetName(_selectedLocationId);

                // Segment count (Govee and WLED)
                if (_dialog?.FindViewById<View>(Resource.Id.linearLayoutDeviceSegmentCount) is { } segmentLayout)
                {
                    bool supportsSegments = DataPoolDevices.SupportsSegments(_device);
                    segmentLayout.Visibility = supportsSegments ? ViewStates.Visible : ViewStates.Gone;
                    if (_segmentCountSeekBar is not null) _segmentCountSeekBar.Progress = Math.Clamp(_device.SegmentCount, 0, 20);
                    UpdateSegmentCountText(Math.Clamp(_device.SegmentCount, 0, 20));
                }

                if (_dialog?.FindViewById<TextView>(Resource.Id.textViewDeviceConnectedVia) is { } connectedVia)
                {
                    string via = DataPoolDevices.GetSourceDisplayName(_device);
                    if (_device.SourceMetadata.GetValueOrDefault(SourceMetadataKeys.AlsoConnectedVia) is { Length: > 0 } also)
                        via += ", " + also.Replace(";", ", ");
                    connectedVia.Text = via;
                }

                if (_deviceTypeInfo is not null)
                {
                    _deviceTypeInfo.Text = DeviceTypeNames.Get(_context, _device.Type);
                }

                FillDeviceInfoExtra();

                if (_visibleCheckBox is not null)
                {
                    _visibleCheckBox.Checked = !_device.Hide;
                    _visibleCheckBox.CheckedChange += (s, e) => _isDirty = true;
                }

                if (_favoriteCheckBox is not null)
                {
                    _favoriteCheckBox.Checked = _device.Favorite;
                    _favoriteCheckBox.CheckedChange += (s, e) => _isDirty = true;
                }

                if (_excludeFromStatusTileCheckBox is not null)
                {
                    _excludeFromStatusTileCheckBox.Checked = !_device.ExcludeFromStatusTile;
                    _excludeFromStatusTileCheckBox.CheckedChange += (s, e) => _isDirty = true;
                }

                if (_ignoreConnectionCheckBox is not null)
                {
                    _ignoreConnectionCheckBox.Checked = _device.IgnoreConnectionStatus;
                    _ignoreConnectionCheckBox.CheckedChange += (s, e) => _isDirty = true;
                }

                // Show "Nur Ein/Aus Schalter" only for brightness-capable devices (excluding TRV)
                bool showHideBrightness = _device.SupportsBrightness && _device.Type != DeviceType.TRV;
                if (_hideBrightnessSliderCheckBox is not null)
                {
                    _hideBrightnessSliderCheckBox.Visibility = showHideBrightness ? ViewStates.Visible : ViewStates.Gone;
                    _hideBrightnessSliderCheckBox.Checked = _device.HideBrightnessSlider;
                    _hideBrightnessSliderCheckBox.CheckedChange += (s, e) => _isDirty = true;
                }

                InitGroupControlFlags();

                if (_visibleCheckBox is not null)
                {
                    UpdateVisibleDependents(_visibleCheckBox.Checked);
                    _visibleCheckBox.CheckedChange += (s, e) => UpdateVisibleDependents(e.IsChecked);
                }

                if (_ipEditText is not null)
                {
                    _ipEditText.Text = _device.NetworkAddress;
                }

                if (_wifiSsidTextView is not null)
                {
                    string? ssid = _device.WifiSSID?.Trim('"');
                    bool hasSsid = !string.IsNullOrEmpty(ssid) && !ssid.Contains("unknown", StringComparison.OrdinalIgnoreCase);
                    _wifiSsidTextView.Text = hasSsid ? _context.GetString(Resource.String.DeviceWifiSsid, ssid) : string.Empty;
                    _wifiSsidTextView.Visibility = hasSsid ? ViewStates.Visible : ViewStates.Gone;
                }

                if (_openWebButton is not null)
                {
                    _openWebButton.Enabled = _device.IsOnline;
                    
                    if (!_device.IsOnline)
                    {
                        _openWebButton.Alpha = 0.5f;
                    }
                }

                // Populate Sensors with expandable entries
                // ? NEW: Include the main device sensor for sensor-type devices
                var sensorsToShow = GetSensorsIncludingMainSensor();
                
                if (_sensorsListLayout is not null && sensorsToShow.Count > 0)
                {
                    foreach (var s in sensorsToShow)
                    {
                    }
                    
                    _sensorsListLayout.Visibility = ViewStates.Visible;
                    
                    // ? NEW: Show the header container (LinearLayout) instead of just the TextView
                    var sensorsHeader = _dialog?.FindViewById<LinearLayout>(Resource.Id.linearLayoutDeviceSensorsHeader);
                    if (sensorsHeader is not null) 
                    {
                        sensorsHeader.Visibility = ViewStates.Visible;
                    }
                    
                    // Update the title text
                    if (_sensorsTitle is not null) 
                    {
                        _sensorsTitle.Text = $"{_context.Resources?.GetString(Resource.String.Sensors) ?? "Sensors"} ({sensorsToShow.Count})";
                    }
                    
                    // ? NEW: Show "Hauptsensor" label for sensor/climate/switch/light devices
                    var primarySensorLabel = _dialog?.FindViewById<TextView>(Resource.Id.textViewDeviceSensorsPrimaryLabel);
                    if (primarySensorLabel is not null)
                    {
                        _showPrimarySensorLabel = _device.Category == "sensor" || _device.Category == "climate" || _device.Category == "switch" || _device.Category == "light";
                        // Only visible while the sensors section is expanded
                        primarySensorLabel.Visibility = ViewStates.Gone;
                        
                    }
                    
                    _sensorsListLayout.RemoveAllViews();
                    _sensorControls.Clear();
                    _sensorBoxes.Clear();

                    foreach (var sensor in sensorsToShow)
                    {
                        CreateSensorSettingsEntry(sensor);
                    }
                }

                CreateFunctionSection();
                MakeSectionsCollapsible();

                var mainLayout = _dialog?.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainDeviceSettings);
                if (mainLayout is not null)
                {
                AppLayout.AppLayoutApply(mainLayout);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Gets the list of sensors to display, including the main device sensor if applicable.
        /// For sensor-type devices (Motion, Door, Temperature, etc.), the main sensor is often
        /// not in the Sensors list but stored as SensorValue directly. This method ensures
        /// that sensor is also configurable.
        /// Sensors are sorted so the expected primary sensor (based on DeviceType) appears first.
        /// </summary>
        private List<SensorItem> GetSensorsIncludingMainSensor()
        {
            var result = new List<SensorItem>();
            _device.Sensors ??= new List<SensorItem>();

            // Get the main sensor type name from the device type
            string? mainSensorType = GetMainSensorTypeFromDeviceType(_device.Type);
            
            // Check if main sensor already exists in the sensors list
            var existingMainSensorByType = mainSensorType != null 
                ? _device.Sensors.FirstOrDefault(s => s.Type == mainSensorType)
                : null;
            
            // If this is a sensor device and the main sensor is not in the list, create a virtual entry
            if (mainSensorType != null && existingMainSensorByType == null)
            {
                _device.Sensors ??= new List<SensorItem>();
                // Check if we already have this sensor persisted (by looking for ID 0 with matching type)
                var existingMainSensor = _device.Sensors.FirstOrDefault(s => s.Id == 0 && s.Type == mainSensorType);
                
                if (existingMainSensor == null)
                {
                    // ? FIX: Check if any sensor already has IsDefaultSensor = true
                    bool anyDefaultExists = _device.Sensors.Any(s => s.IsDefaultSensor);
                    
                    // Create a virtual SensorItem for the main device sensor
                    var mainSensor = new SensorItem
                    {
                        Id = 0,  // ID 0 indicates the main/primary sensor
                        Type = mainSensorType,
                        Value = ExtractNumericValue(_device.SensorValue ?? string.Empty) ?? _device.SensorValue ?? string.Empty,
                        Unit = GetUnitForSensorType(mainSensorType),
                        IsDefaultSensor = !_device.IsLight && !anyDefaultExists,  // Only set as default if no other default exists (never for lights)
                        ShowOnDeviceTile = _device.IsLight || anyDefaultExists,
                        ShowAsTile = false
                    };
                    
                    // Apply default warning values
                    SensorWarningDefaults.ApplyDefaults(mainSensor, SensorWarningDefaults.IsSwitchingModel(_device.ShellyModelType) || SensorWarningDefaults.IsTechnicalDeviceType(_device.Type));
                    
                    // Add to device's sensors list for persistence
                    _device.Sensors.Insert(0, mainSensor);

                    // Persist immediately so the main sensor survives closing the dialog without changes
                    TaskTracker.RunAsync(DataPoolDevices.ForceSave, "DeviceSettingsDialog.PersistMainSensor");

                    result.Add(mainSensor);
                }
                else
                {
                    result.Add(existingMainSensor);
                }
            }
            
            // ? FIX: Ensure only one sensor has IsDefaultSensor = true
            EnsureSingleDefaultSensor();
            
            // Add all other sensors (excluding types we want to skip)
            foreach (var sensor in _device.Sensors)
            {
                // Skip if already added as main sensor
                if (result.Contains(sensor)) continue;
                
                // Skip redundant additional Flood entries (only one Flood main sensor is shown)
                if (sensor.Type == global::Launcher21.Models.Devices.SensorTypes.Flood && _device.Type == DeviceType.FloodSensor && result.Any(s => s.Type == global::Launcher21.Models.Devices.SensorTypes.Flood)) continue;
                
                result.Add(sensor);
            }
            
            // Sensors keep the user-defined order (also used for the tile badges)
            return result;
        }

        /// <summary>
        /// Ensures only one sensor has IsDefaultSensor = true.
        /// If multiple sensors have it set, only the first one (by priority) keeps it.
        /// If no sensor has it set, sets the first sensor as default (only for sensor/climate devices).
        /// Switches and lights don't need a default sensor - their sensors are optional badges.
        /// </summary>
        private void EnsureSingleDefaultSensor()
        {
            if (_device.Sensors == null || _device.Sensors.Count == 0) return;
            
            // Switches and lights don't need a default sensor
            bool needsDefaultSensor = _device.Category == "sensor" || _device.Category == "climate";
            
            var defaultSensors = _device.Sensors.Where(s => s.IsDefaultSensor).ToList();
            
            if (defaultSensors.Count > 1)
            {
                // Multiple defaults found - keep only the first, unset the rest
                bool firstKept = false;
                foreach (var sensor in _device.Sensors)
                {
                    if (sensor.IsDefaultSensor)
                    {
                        if (!firstKept)
                        {
                            firstKept = true;
                        }
                        else
                        {
                            sensor.IsDefaultSensor = false;
                        }
                    }
                }
            }
            else if (defaultSensors.Count == 0 && needsDefaultSensor)
            {
                // No default set - set the first sensor as default (only for sensor/climate devices)
                var sensorToSetAsDefault = SensorTypes.ResolveMainSensor(_device.Sensors, _device.Type) ?? _device.Sensors.First();
                sensorToSetAsDefault.IsDefaultSensor = true;
            }
        }

        /// <summary>
        /// Sorts sensors so the expected primary sensor appears first.
        /// Priority order: 1) Main sensor type, 2) Other important sensors, 3) Battery last
        /// </summary>
        private static List<SensorItem> SortSensorsByPriority(List<SensorItem> sensors, string? mainSensorType)
        {
            return sensors.OrderBy(s => GetSensorSortPriority(s.Type, mainSensorType))
                          .ThenBy(s => s.Id)
                          .ToList();
        }

        /// <summary>
        /// Gets the sort priority for a sensor type.
        /// Lower number = higher priority (appears first).
        /// </summary>
        private static int GetSensorSortPriority(string sensorType, string? mainSensorType)
        {
            // Main sensor type always comes first
            if (mainSensorType != null && sensorType == mainSensorType)
                return 0;

            return SensorTypes.GetSortPriority(sensorType);
        }

        /// <summary>
        /// Maps DeviceType to the corresponding sensor type string
        /// </summary>
        private LinearLayout? _functionSection;
        private bool _sectionsCollapsible;

        /// <summary>Turns the settings sections into collapsible sections (same look as SettingsGeneral).</summary>
        private bool _showPrimarySensorLabel;

        private void MakeSectionsCollapsible()
        {
            if (_sectionsCollapsible || _dialog is null) return;
            var displayHeader = _dialog.FindViewById<TextView>(Resource.Id.textViewDeviceDisplayHeader);
            if (displayHeader?.Parent is not LinearLayout container) return;
            _sectionsCollapsible = true;

            if (_dialog.FindViewById<View>(Resource.Id.linearLayoutDeviceUsage) is { } usage && usage.Parent == container
                && _dialog.FindViewById<View>(Resource.Id.textViewDevicePropertiesHeader) is { } propsHeader && propsHeader.Parent == container)
            {
                container.RemoveView(usage);
                container.AddView(usage, container.IndexOfChild(propsHeader) + 1);
                if (usage.Visibility == ViewStates.Visible) propsHeader.Visibility = ViewStates.Visible;
            }

            if (_ignoreConnectionCheckBox?.Parent is ViewGroup ignoreParent
                && _dialog.FindViewById<View>(Resource.Id.textViewDevicePropertiesHeader) is { } propsHeader2 && propsHeader2.Parent == container)
            {
                ignoreParent.RemoveView(_ignoreConnectionCheckBox);
                // Last entry of the properties group (before the group control header)
                int insertAt = _dialog.FindViewById<View>(Resource.Id.textViewDeviceGroupControlHeader) is { } groupHeader && groupHeader.Parent == container
                    ? container.IndexOfChild(groupHeader)
                    : container.IndexOfChild(propsHeader2) + 1;
                container.AddView(_ignoreConnectionCheckBox, insertAt);
                propsHeader2.Visibility = ViewStates.Visible;
            }

            View? assignmentHeader = null;
            if (_dialog.FindViewById<View>(Resource.Id.textViewDeviceCategoryLabel) is { } categoryLabel && categoryLabel.Parent == container)
            {
                var tv = new TextView(_context) { Text = _context.GetString(Resource.String.DeviceAssignment), Tag = "ColorText" };
                tv.SetTextAppearance(Android.Resource.Style.TextAppearanceMedium);
                tv.SetPadding(0, AppLayout.DpToPixel(16), 0, 0);
                container.AddView(tv, container.IndexOfChild(categoryLabel));
                assignmentHeader = tv;
            }

            var headers = new List<View?>
            {
                assignmentHeader,
                displayHeader,
                _dialog.FindViewById<View>(Resource.Id.textViewDevicePropertiesHeader),
                _dialog.FindViewById<View>(Resource.Id.textViewDeviceGroupControlHeader),
                _dialog.FindViewById<View>(Resource.Id.linearLayoutDeviceSensorsHeader),
            }.OfType<View>().ToList();
            var infoHeader = _dialog.FindViewById<View>(Resource.Id.linearLayoutDeviceInfoHeader);

            var groups = new List<(View Header, List<View> Content)>();
            List<View>? current = null;
            for (int i = 0; i < container.ChildCount; i++)
            {
                var child = container.GetChildAt(i)!;
                if (child == infoHeader) break;
                if (headers.Contains(child))
                {
                    current = [];
                    groups.Add((child, current));
                }
                else if (child == _functionSection)
                    current = null;
                else
                    current?.Add(child);
            }

            foreach (var (header, content) in groups)
                WrapCollapsible(container, header, content);

            if (_functionSection is { ChildCount: > 1 } fs)
            {
                var head = fs.GetChildAt(0)!;
                var rest = Enumerable.Range(1, fs.ChildCount - 1).Select(i => fs.GetChildAt(i)!).ToList();
                WrapCollapsible(fs, head, rest);
            }
        }

        private void WrapCollapsible(LinearLayout container, View header, List<View> content)
        {
            if (header.Visibility != ViewStates.Visible) return;
            int index = container.IndexOfChild(header);
            container.RemoveView(header);

            var row = new LinearLayout(_context) { Orientation = Orientation.Horizontal, Clickable = true, Focusable = true };
            row.SetGravity(GravityFlags.CenterVertical);
            var arrow = new ImageButton(_context) { Clickable = false, Focusable = false, Rotation = 180f, Tag = "ColorForeground" };
            arrow.SetImageResource(Resource.Drawable.FABUpCircle);
            arrow.SetBackgroundColor(Android.Graphics.Color.Transparent);
            int pad = AppLayout.DpToPixel(5);
            arrow.SetPadding(pad, pad, pad, pad);
            row.SetPadding(0, AppLayout.DpToPixel(16), 0, 0);
            row.SetMinimumHeight(AppLayout.DpToPixel(40));
            header.SetPadding(header.PaddingLeft, 0, header.PaddingRight, 0);
            if (header is TextView headerText) headerText.Gravity = GravityFlags.CenterVertical;
            var arrowLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = AppLayout.DpToPixel(4) };
            row.AddView(arrow, arrowLp);
            row.AddView(header, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { Gravity = GravityFlags.CenterVertical });
            container.AddView(row, index, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var body = new LinearLayout(_context) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
            foreach (var v in content)
            {
                container.RemoveView(v);
                body.AddView(v);
            }
            container.AddView(body, index + 1, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            void Toggle()
            {
                bool expand = body.Visibility != ViewStates.Visible;
                Android.Transitions.TransitionManager.BeginDelayedTransition(container, new Android.Transitions.AutoTransition());
                body.Visibility = expand ? ViewStates.Visible : ViewStates.Gone;
                arrow.Animate()?.Rotation(expand ? 0f : 180f)?.SetDuration(500)?.Start();
                if (_showPrimarySensorLabel && header.Id == Resource.Id.linearLayoutDeviceSensorsHeader
                    && header.FindViewById<TextView>(Resource.Id.textViewDeviceSensorsPrimaryLabel) is { } primaryLabel)
                    primaryLabel.Visibility = expand ? ViewStates.Visible : ViewStates.Gone;
            }
            row.Click += (_, _) => Toggle();
            if (header is TextView or LinearLayout)
            {
                header.Clickable = true;
                header.Click += (_, _) => Toggle();
            }
        }

        /// <summary>Additional device functions: show in popup, show as own tile, choose main function.</summary>
        private void CreateFunctionSection()
        {
            _functionControls.Clear();
            Launcher21.Models.Devices.DeviceAlbumAdapter.EnsureBuiltinFunctions(_device);
            if (_device.Functions is not { Count: > 0 } functions) return;
            var parent = (_sensorsListLayout?.Parent as LinearLayout) ?? _dialog?.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainDeviceSettings);
            if (parent is null) return;

            var section = new LinearLayout(_context) { Orientation = Orientation.Vertical };
            _functionSection = section;
            var titleRow = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
            titleRow.SetGravity(GravityFlags.CenterVertical);
            titleRow.SetPadding(0, 24, 0, 8);
            var title = new TextView(_context) { Text = $"{_context.GetString(Resource.String.DeviceFunctions)} ({functions.Count})", Tag = "ColorText" };
            title.SetTextAppearance(Android.Resource.Style.TextAppearanceMedium);
            title.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            titleRow.AddView(title);
            section.AddView(titleRow);

            var list = new LinearLayout(_context) { Orientation = Orientation.Vertical };
            list.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = AppLayout.DpToPixel(10) };

            string FormatState(DeviceFunctionItem f) => f.State switch
            {
                "on" => _context.GetString(Resource.String.On)!,
                "off" => _context.GetString(Resource.String.Off)!,
                _ => $"{f.State} {f.Unit}".TrimEnd()
            };

            LinearLayout NewBox()
            {
                var b = new LinearLayout(_context) { Orientation = Orientation.Vertical };
                b.SetBackgroundResource(Android.Resource.Drawable.EditBoxBackground);
                b.Background?.SetAlpha(30);
                b.SetPadding(24, 16, 24, 16);
                b.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = 24 };
                return b;
            }

            LinearLayout NewHeader(string name, string value, View? indicator, out LinearLayout row, string? state = null)
            {
                row = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
                row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                row.SetGravity(GravityFlags.CenterVertical);
                var ind = indicator ?? new TextView(_context) { Text = "\u25CF" };
                if (ind is TextView tvInd)
                {
                    tvInd.SetTextColor(AppLayout.AppStyle.ColorText);
                    tvInd.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
                    tvInd.SetPadding(0, 0, 24, 0);
                }
                row.AddView(ind);
                var nv = new LinearLayout(_context) { Orientation = Orientation.Vertical };
                nv.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                var n = new TextView(_context) { Text = name };
                if (!string.IsNullOrEmpty(state))
                {
                    var span = new Android.Text.SpannableString($"{name}  {state}");
                    int start = name.Length + 2;
                    span.SetSpan(new Android.Text.Style.RelativeSizeSpan(0.75f), start, span.Length(), Android.Text.SpanTypes.ExclusiveExclusive);
                    span.SetSpan(new Android.Text.Style.StyleSpan(Android.Graphics.TypefaceStyle.Normal), start, span.Length(), Android.Text.SpanTypes.ExclusiveExclusive);
                    span.SetSpan(new Android.Text.Style.ForegroundColorSpan(AppLayout.AppStyle.ColorSubText), start, span.Length(), Android.Text.SpanTypes.ExclusiveExclusive);
                    n.TextFormatted = span;
                }
                n.SetTextColor(AppLayout.AppStyle.ColorText);
                n.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
                n.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
                nv.AddView(n);
                if (!string.IsNullOrEmpty(value))
                {
                    var v = new TextView(_context) { Text = value };
                    v.SetTextColor(AppLayout.AppStyle.ColorSubText);
                    v.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
                    nv.AddView(v);
                }
                row.AddView(nv);
                return row;
            }

			bool cornerOnly = DataPoolDevices.HasCornerButtonOnly(_device);
			int SlotText(DeviceFunctionSlot s) => s switch
			{
				DeviceFunctionSlot.Main => Resource.String.DeviceFunctionSlotMain,
				DeviceFunctionSlot.Left => Resource.String.DeviceFunctionSlotLeft,
				DeviceFunctionSlot.Icon => Resource.String.DeviceFunctionSlotIcon,
				DeviceFunctionSlot.None => Resource.String.DeviceFunctionSlotNone,
				// Only one button on the tile: the choice is just show / hide
				_ when cornerOnly => Resource.String.DeviceFunctionSlotShow,
				_ => Resource.String.DeviceFunctionSlotRight
			};

			foreach (var fn in functions)
			{
				var box = NewBox();
				var expandIndicator = new TextView(_context) { Text = "\u25B6" };
				bool hasState = fn.Kind != DeviceFunctionKind.Button && !string.IsNullOrEmpty(fn.State) && fn.State is not ("unknown" or "unavailable");
				string SubText(DeviceFunctionSlot s) => _context.GetString(SlotText(s))!;
				NewHeader(fn.DisplayName, SubText(fn.Slot), expandIndicator, out var headerRow, hasState ? FormatState(fn) : null);
				headerRow.Clickable = true;
				headerRow.Focusable = true;
				var renameIcon = new ImageView(_context) { Clickable = true, Focusable = true };
				renameIcon.SetImageResource(Resource.Drawable.FABEdit);
				renameIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
				renameIcon.LayoutParameters = new LinearLayout.LayoutParams(72, 72) { Gravity = GravityFlags.CenterVertical };
				renameIcon.SetPadding(16, 16, 16, 16);
				renameIcon.ContentDescription = _context.GetString(Resource.String.DeviceFunctionRename);
				headerRow.AddView(renameIcon);
				var drag = new ImageView(_context);
				drag.SetImageResource(Resource.Drawable.draghandle);
				drag.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
				drag.SetPadding(24, 8, 0, 8);
				drag.Touch += (_, e) => OnFunctionDrag(list, box, e);
				headerRow.AddView(drag);
				box.Tag = fn.Key;
				box.AddView(headerRow);

				var expanded = new LinearLayout(_context) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
				expanded.SetPadding(48, 8, 0, 0);
				var slotLabel = new TextView(_context) { Text = _context.GetString(Resource.String.DeviceFunctionPlace) };
				slotLabel.SetTextColor(AppLayout.AppStyle.ColorSubText);
				slotLabel.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
				expanded.AddView(slotLabel);
				var slotGroup = new RadioGroup(_context) { Orientation = Orientation.Vertical };
				RadioButton AddSlotRadio(int text, bool isChecked)
				{
					var rb = new RadioButton(_context) { Id = View.GenerateViewId(), Text = _context.GetString(text) };
					slotGroup.AddView(rb);
					if (isChecked) slotGroup.Check(rb.Id);
					return rb;
				}
				RadioButton? main = null;
				var slots = new Dictionary<DeviceFunctionSlot, RadioButton>();
				foreach (var (slot, text) in new[]
				{
					(DeviceFunctionSlot.Main, Resource.String.DeviceFunctionSlotMain),
					(DeviceFunctionSlot.Left, Resource.String.DeviceFunctionSlotLeft),
					(DeviceFunctionSlot.Right, SlotText(DeviceFunctionSlot.Right)),
					(DeviceFunctionSlot.Icon, Resource.String.DeviceFunctionSlotIcon),
					(DeviceFunctionSlot.None, Resource.String.DeviceFunctionSlotNone)
				})
				{
					if (!DataPoolDevices.CanUseSlot(_device, fn, slot)) continue;
					slots[slot] = AddSlotRadio(text, fn.Slot == slot || (slot == DeviceFunctionSlot.Right && fn.Slot == DeviceFunctionSlot.Menu));
				}
				expanded.AddView(slotGroup);
				var subText = (headerRow.GetChildAt(1) as LinearLayout)?.GetChildAt(1) as TextView;
				foreach (var (slot, rb) in slots)
					rb.CheckedChange += (_, e) => { if (e.IsChecked && subText is not null) subText.Text = SubText(slot); };
				var rename = new EditText(_context) { Text = string.Equals(fn.UserName, fn.Name, StringComparison.Ordinal) ? string.Empty : fn.UserName ?? string.Empty, Visibility = ViewStates.Gone };
				rename.TextChanged += (_, _) => _isDirty = true;
				renameIcon.Click += async (_, _) =>
				{
					var result = await new Dialogs(_context).InputBox(
						_context.GetString(Resource.String.DeviceFunctionRename)!, fn.Name,
						string.IsNullOrEmpty(rename.Text) ? fn.DisplayName : rename.Text,
						_context.GetString(Resource.String.Save)!, hint: fn.Name);
					if (result is null) return;
					string defaultName = DeviceFunctionNames.Localize(fn.Name);
					string trimmed = result.Trim();
					rename.Text = string.Equals(trimmed, fn.Name, StringComparison.Ordinal) || string.Equals(trimmed, defaultName, StringComparison.Ordinal) ? string.Empty : trimmed;
					if ((headerRow.GetChildAt(1) as LinearLayout)?.GetChildAt(0) is TextView nameView)
						nameView.Text = string.IsNullOrEmpty(rename.Text) ? defaultName : rename.Text;
				};
				expanded.AddView(rename);
				var tile = new CheckBox(_context) { Text = _context.GetString(Resource.String.SensorShowAsTile), Checked = fn.ShowAsTile, Visibility = ViewStates.Visible };
				tile.CheckedChange += (_, _) => _isDirty = true;
				expanded.AddView(tile);
				var key = new TextView(_context) { Text = DataPoolDevices.GetHaEntityId(_device, fn) ?? fn.Key, Alpha = 0.6f };
				key.SetTextColor(AppLayout.AppStyle.ColorSubText);
				key.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
				expanded.AddView(key);
				box.AddView(expanded);

				headerRow.Click += (_, _) =>
				{
					bool open = expanded.Visibility != ViewStates.Visible;
					expanded.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
					expandIndicator.Text = open ? "\u25BC" : "\u25B6";
				};

				list.AddView(box);
				_functionControls.Add((fn, rename, tile, main, slots));
			}
			section.AddView(list);

			_functionList = list;
			foreach (var c in _functionControls)
				foreach (var (_, rb) in c.Slots)
					rb.CheckedChange += (_, e) => { if (e.IsChecked) _isDirty = true; };

            int index = _sensorsListLayout is not null && _sensorsListLayout.Parent == parent ? parent.IndexOfChild(_sensorsListLayout) + 1 : parent.ChildCount;
            parent.AddView(section, index);
        }

        /// <summary>Applies the function settings. Returns true if changed; reimport is requested when tiles/main changed.</summary>
        private bool ApplyFunctionSettings()
        {
            bool changed = false, structural = false;
            foreach (var (fn, rename, tile, main, slots) in _functionControls)
            {
                string? userName = string.IsNullOrWhiteSpace(rename.Text) ? null : rename.Text!.Trim();
                if (fn.UserName != userName) { fn.UserName = userName; changed = true; }
                foreach (var (slot, rb) in slots)
                    if (rb.Checked && fn.Slot != slot) { DataPoolDevices.AssignFunctionSlot(_device, fn, slot); changed = true; }
                if (fn.ShowAsTile != tile.Checked)
                {
                    fn.ShowAsTile = tile.Checked;
                    changed = structural = true;
                    if (!tile.Checked)
                        DataPoolDevices.RemoveFunctionTile(_device, fn.Key);
                }
                _ = main;
            }
            if (_functionList is { } fl && _device.Functions is { } all)
            {
                var order = Enumerable.Range(0, fl.ChildCount).Select(i => fl.GetChildAt(i)?.Tag?.ToString()).ToList();
                var sorted = all.OrderBy(f => order.IndexOf(f.Key) is var i && i < 0 ? int.MaxValue : i).ToList();
                if (!sorted.SequenceEqual(all)) { all.Clear(); all.AddRange(sorted); changed = true; }
            }
            DataPoolDevices.NormalizeFunctionSlots(_device);
            if (structural) DataPoolDevices.RefreshDeviceFunctions(_device);
            return changed;
        }

        private LinearLayout? _functionList;
        private readonly Dictionary<View, SensorItem> _sensorBoxes = new();

        /// <summary>Applies the dragged sensor order to the device (determines the badge order).</summary>
        private bool ApplySensorOrder()
        {
            if (_sensorsListLayout is null || _device.Sensors is not { } all) return false;
            var order = Enumerable.Range(0, _sensorsListLayout.ChildCount)
                .Select(i => _sensorsListLayout.GetChildAt(i) is { } v && _sensorBoxes.TryGetValue(v, out var s) ? s : null)
                .OfType<SensorItem>().ToList();
            var sorted = all.OrderBy(s => order.IndexOf(s) is var i && i < 0 ? int.MaxValue : i).ToList();
            if (sorted.SequenceEqual(all)) return false;
            all.Clear();
            all.AddRange(sorted);
            return true;
        }

        /// <summary>Moves a function box within the list while its drag handle is dragged.</summary>
        private void OnFunctionDrag(LinearLayout list, View box, View.TouchEventArgs e)
        {
            if (e.Event is not { } ev) return;
            switch (ev.Action)
            {
                case MotionEventActions.Down:
                    list.Parent?.RequestDisallowInterceptTouchEvent(true);
                    box.Alpha = 0.6f;
                    break;
                case MotionEventActions.Move:
                    int from = list.IndexOfChild(box);
                    int[] loc = new int[2];
                    list.GetLocationOnScreen(loc);
                    float listY = ev.RawY - loc[1];
                    int to = from;
                    for (int i = 0; i < list.ChildCount; i++)
                        if (list.GetChildAt(i) is { } c && listY >= c.Top && listY < c.Bottom) { to = i; break; }
                    if (to != from)
                    {
                        list.RemoveViewAt(from);
                        list.AddView(box, to);
                        _isDirty = true;
                    }
                    break;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    list.Parent?.RequestDisallowInterceptTouchEvent(false);
                    box.Alpha = 1f;
                    break;
            }
            e.Handled = true;
        }

        private static string? GetMainSensorTypeFromDeviceType(DeviceType deviceType) =>
            SensorTypes.FromDeviceType(deviceType);

        /// <summary>
        /// Extracts a numeric value from a formatted sensor string like "21.5°C" -> "21.5"
        /// </summary>
        private static string? ExtractNumericValue(string formattedValue)
        {
            if (string.IsNullOrEmpty(formattedValue)) return null;
            
            // Try to extract leading number
            var match = System.Text.RegularExpressions.Regex.Match(formattedValue, @"^-?[\d.,]+");
            if (match.Success)
            {
                // Normalize decimal separator
                return match.Value.Replace(',', '.');
            }
            
            // For binary values, return as-is (they'll be "0" or "1" or localized)
            return formattedValue;
        }

        /// <summary>
        /// Gets the unit string for a sensor type
        /// </summary>
        private static string GetUnitForSensorType(string sensorType) =>
            sensorType is SensorTypes.CO2 or SensorTypes.PM25 or SensorTypes.PM10 ? "" : SensorTypes.GetCanonicalUnit(sensorType);

        /// <summary>
        /// Creates an expandable sensor settings entry with all configuration options
        /// </summary>
        private void CreateSensorSettingsEntry(SensorItem sensor)
        {
            if (_sensorsListLayout is null) return;
            
            var entry = new SensorControlEntry { Sensor = sensor };
            
            // Main container with subtle border/background
            var sensorContainer = new LinearLayout(_context) 
            { 
                Orientation = Orientation.Vertical
            };
            sensorContainer.SetBackgroundResource(Android.Resource.Drawable.EditBoxBackground);
            sensorContainer.Background?.SetAlpha(30); // Very subtle background
            sensorContainer.SetPadding(24, 16, 24, 16);
            sensorContainer.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) 
            { 
                BottomMargin = 24 
            };
            
            // Header row (clickable to expand/collapse)
            var headerRow = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
            headerRow.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            headerRow.SetGravity(GravityFlags.CenterVertical);
            headerRow.Clickable = true;
            headerRow.Focusable = true;

    if (AppLayout.AppStyle is null)
        return;
            // Expand/Collapse indicator (arrow pointing right = collapsed, down = expanded)
            var expandIndicator = new TextView(_context) { Text = "\u25B6" }; // Right arrow (collapsed state) ?
            expandIndicator.SetTextColor(AppLayout.AppStyle.ColorText);
            expandIndicator.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
            expandIndicator.SetPadding(0, 0, 24, 0);
            headerRow.AddView(expandIndicator);
            entry.ExpandIndicator = expandIndicator;

            // Sensor name and current value
            var nameValueLayout = new LinearLayout(_context) { Orientation = Orientation.Vertical };
            nameValueLayout.LayoutParameters = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1f);
            
            var nameText = new TextView(_context) { Text = sensor.DisplayName };
            nameText.SetTextColor(AppLayout.AppStyle.ColorText);
            nameText.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
            nameText.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            nameValueLayout.AddView(nameText);

            var valueText = new TextView(_context) { Text = sensor.DisplayValue };
            valueText.SetTextColor(sensor.IsWarningActive 
                ? Android.Graphics.Color.ParseColor("#FF5252") // Material Red
                : AppLayout.AppStyle.ColorSubText);
            valueText.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
            nameValueLayout.AddView(valueText);
            
            headerRow.AddView(nameValueLayout);
            _sensorBoxes[sensorContainer] = sensor;
            var renameIcon = new ImageView(_context) { Clickable = true, Focusable = true };
            renameIcon.SetImageResource(Resource.Drawable.FABEdit);
            renameIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
            renameIcon.LayoutParameters = new LinearLayout.LayoutParams(72, 72) { Gravity = GravityFlags.CenterVertical };
            renameIcon.SetPadding(16, 16, 16, 16);
            renameIcon.ContentDescription = _context.GetString(Resource.String.DeviceFunctionRename);
            renameIcon.Click += async (_, _) =>
            {
                string original = DataPoolDevices.GetSensorDisplayName(new SensorItem { Type = sensor.Type, Id = sensor.Id, SourceName = sensor.SourceName, DefaultName = sensor.DefaultName });
                var result = await new Dialogs(_context).InputBox(
                    _context.GetString(Resource.String.DeviceFunctionRename)!, original,
                    nameText.Text ?? original, _context.GetString(Resource.String.Save)!, hint: original);
                if (result is null) return;
                string trimmed = result.Trim();
                entry.NewUserName = trimmed.Length == 0 || string.Equals(trimmed, original, StringComparison.Ordinal) ? null : trimmed;
                entry.NameChanged = true;
                _isDirty = true;
                nameText.Text = entry.NewUserName ?? original;
            };
            headerRow.AddView(renameIcon);
            var drag = new ImageView(_context);
            drag.SetImageResource(Resource.Drawable.draghandle);
            drag.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
            drag.SetPadding(24, 8, 0, 8);
            drag.Touch += (_, e) => OnFunctionDrag(_sensorsListLayout, sensorContainer, e);
            headerRow.AddView(drag);

            // Default sensor radio button
            // Switches can have sensors (like InputDigital) but they are optional badges, not main values
            if (_device.Category == "sensor" || _device.Category == "climate")
            {
                entry.DefaultRadio = new RadioButton(_context) 
                { 
                    Checked = sensor.IsDefaultSensor
                };
                entry.DefaultRadio.SetTextColor(AppLayout.AppStyle.ColorText);
                entry.DefaultRadio.CheckedChange += (s, e) =>
                {
                    if (e.IsChecked)
                    {
                        // Uncheck all other default radios
                        foreach (var ctrl in _sensorControls)
                        {
                            if (ctrl != entry && ctrl.DefaultRadio is not null)
                            {
                                ctrl.DefaultRadio.Checked = false;
                            }
                        }
                        _isDirty = true;
                        if (entry.BadgeCheckBox is not null) entry.BadgeCheckBox.Checked = false;
                    }
                    if (entry.BadgeCheckBox is not null) entry.BadgeCheckBox.Enabled = !e.IsChecked;
                };
                headerRow.AddView(entry.DefaultRadio);
            }
            else if (_device.Category == "switch" || _device.Category == "light")
            {
                // For switch/plug/light: CheckBox (optional, at most one selected)
                entry.DefaultCheckBox = new CheckBox(_context)
                {
                    Checked = sensor.IsDefaultSensor
                };
                entry.DefaultCheckBox.SetTextColor(AppLayout.AppStyle.ColorText);
                entry.DefaultCheckBox.CheckedChange += (s, e) =>
                {
                    if (e.IsChecked)
                    {
                        // Uncheck all other default checkboxes (at most one)
                        foreach (var ctrl in _sensorControls)
                        {
                            if (ctrl != entry && ctrl.DefaultCheckBox is not null)
                            {
                                ctrl.DefaultCheckBox.Checked = false;
                            }
                        }
                    }
                    _isDirty = true;
                    if (entry.BadgeCheckBox is not null)
                    {
                        if (e.IsChecked) entry.BadgeCheckBox.Checked = false;
                        entry.BadgeCheckBox.Enabled = !e.IsChecked;
                    }
                };
                headerRow.AddView(entry.DefaultCheckBox);
            }
            
            sensorContainer.AddView(headerRow);
            
            // Expandable content
            entry.ExpandedContent = new LinearLayout(_context) 
            { 
                Orientation = Orientation.Vertical,
                Visibility = ViewStates.Gone
            };
            entry.ExpandedContent.SetPadding(48, 24, 0, 0);
            
            // Checkboxes: Tile and Badge (stacked vertically)
            entry.TileCheckBox = new CheckBox(_context) 
            { 
                Text = _context.Resources?.GetString(Resource.String.SensorShowAsTile) ?? "As Tile",
                Checked = sensor.ShowAsTile
            };
            entry.TileCheckBox.SetTextColor(AppLayout.AppStyle.ColorText);
            entry.TileCheckBox.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            entry.TileCheckBox.CheckedChange += (s, e) => _isDirty = true;

            entry.BadgeCheckBox = new CheckBox(_context)
            { 
                Text = _context.Resources?.GetString(Resource.String.SensorShowAsBadge) ?? "As Badge",
                Checked = sensor.ShowOnDeviceTile && !sensor.IsDefaultSensor,
                Enabled = !sensor.IsDefaultSensor
            };
            entry.BadgeCheckBox.SetTextColor(AppLayout.AppStyle.ColorText);
            entry.BadgeCheckBox.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            entry.BadgeCheckBox.CheckedChange += (s, e) => 
            {
                if (e.IsChecked)
                {
                    // Count currently checked badges
                    int checkedCount = _sensorControls.Count(c => c.BadgeCheckBox?.Checked == true);
                    if (checkedCount > MaxSensorBadges)
                    {
                        // Revert check - max badges reached
                        entry.BadgeCheckBox.Checked = false;
                        Toast.MakeText(_context, 
                            string.Format(_context.Resources?.GetString(Resource.String.MaxBadgesReached) ?? "Max {0} badges allowed", MaxSensorBadges), 
                            ToastLength.Short)?.Show();
                        return;
                    }
                }
                _isDirty = true;
            };
            entry.ExpandedContent.AddView(entry.BadgeCheckBox);
            entry.ExpandedContent.AddView(entry.TileCheckBox);

            // Main sensor of a pure sensor device
            bool isActor = _device.Category is "switch" or "light";
            if (!isActor && (_device.Sensors?.Count ?? 0) <= 1 && sensor.Type == GetMainSensorTypeFromDeviceType(_device.Type))
            {
                entry.TileCheckBox.Visibility = ViewStates.Gone;
                entry.BadgeCheckBox.Visibility = ViewStates.Gone;
            }

            // Analog type spinner (for InputAnalog and Voltage/Voltmeter sensors) - placed before warning
            if (sensor.Type is "InputAnalog" or "Voltage" or "Voltmeter")
            {
                CreateAnalogTypeControls(sensor, entry);
            }

            // Warning section (in a container so it can be rebuilt when AnalogType changes)
            entry.WarningContainer = new LinearLayout(_context) { Orientation = Orientation.Vertical };
            entry.WarningContainer.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            entry.ExpandedContent.AddView(entry.WarningContainer);
            BuildWarningControls(sensor, entry);

            if (DataPoolDevices.GetHaEntityId(_device, sensor) is { } entityId)
            {
                var entityText = new TextView(_context) { Text = entityId, Alpha = 0.6f };
                entityText.SetTextColor(AppLayout.AppStyle.ColorSubText);
                entityText.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
                entry.ExpandedContent.AddView(entityText);
            }

            sensorContainer.AddView(entry.ExpandedContent);
            
            // Click handler for expand/collapse
            headerRow.Click += (s, e) =>
            {
                entry.IsExpanded = !entry.IsExpanded;
                expandIndicator.Text = entry.IsExpanded ? "\u25BC" : "\u25B6"; // Down arrow (?) when expanded, right arrow (?) when collapsed
                if (entry.ExpandedContent is not null)
                {
                    entry.ExpandedContent.Visibility = entry.IsExpanded ? ViewStates.Visible : ViewStates.Gone;
                }
            };
            
            _sensorsListLayout.AddView(sensorContainer);
            _sensorControls.Add(entry);
        }

        /// <summary>
        /// Builds (or rebuilds) the warning section header + controls inside WarningContainer.
        /// Called initially and again when AnalogType changes.
        /// </summary>
        private void BuildWarningControls(SensorItem sensor, SensorControlEntry entry)
        {
            if (entry.WarningContainer is null || AppLayout.AppStyle is null) return;

            entry.WarningContainer.RemoveAllViews();
            entry.WarningMinEdit = null;
            entry.WarningMaxEdit = null;
            entry.WarningState0CheckBox = null;
            entry.WarningState1CheckBox = null;
            entry.WarningLevelNoneRadio = null;
            entry.WarningLevelWarningRadio = null;
            entry.WarningLevelAlertRadio = null;

            // Warning level RadioGroup as section header (replaces plain text header)
            CreateWarningLevelControls(sensor, entry);

            // Container for threshold controls - hidden when WarningLevel is None
            entry.WarningThresholdContainer = new LinearLayout(_context) { Orientation = Orientation.Vertical };
            entry.WarningThresholdContainer.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            entry.WarningThresholdContainer.Visibility = sensor.WarningLevel == SensorWarningLevel.None
                ? ViewStates.Gone : ViewStates.Visible;
            entry.WarningContainer.AddView(entry.WarningThresholdContainer);

            var whenLabel = new TextView(_context)
            {
                Text = _context.Resources?.GetString(Resource.String.SensorWarningWhen) ?? "wenn ..."
            };
            whenLabel.SetTextColor(AppLayout.AppStyle.ColorText);
            whenLabel.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
            whenLabel.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            whenLabel.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = 4 };
            entry.WarningThresholdContainer.AddView(whenLabel);

            // Determine current effective AnalogType from spinner (if present)
            var effectiveAnalogType = sensor.AnalogType;
            if (entry.AnalogTypeSpinner is not null && entry.AnalogTypeMapping is not null)
            {
                int idx = entry.AnalogTypeSpinner.SelectedItemPosition;
                if (idx >= 0 && idx < entry.AnalogTypeMapping.Count)
                    effectiveAnalogType = entry.AnalogTypeMapping[idx];
            }

            // Special case: InputAnalog/Voltage with OnOff type behaves as binary sensor
            bool isBinaryOrAnalogOnOff = sensor.IsBinarySensor || 
                (sensor.Type is "InputAnalog" or "Voltage" or "Voltmeter" && effectiveAnalogType == AnalogInputType.OnOff);

            if (isBinaryOrAnalogOnOff)
            {
                CreateBinarySensorWarningControls(sensor, entry);
            }
            else
            {
                CreateNumericSensorWarningControls(sensor, entry);
            }
        }

        /// <summary>
        /// Creates warning controls for binary sensors (checkboxes for each state)
        /// </summary>
        private void CreateBinarySensorWarningControls(SensorItem sensor, SensorControlEntry entry)
        {
            var container = entry.WarningThresholdContainer ?? entry.WarningContainer;
            if (container is null) return;
            
            var warningRow = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
            warningRow.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            
            // Get localized state names based on sensor type
            var (state0Name, state1Name) = GetBinarySensorStateNames(sensor.Type);
            
            // State 0 checkbox (e.g., "No Motion", "Closed")
            entry.WarningState0CheckBox = new CheckBox(_context)
            {
                Text = state0Name,
                Checked = sensor.WarningOnState == "0"
            };
            if (AppLayout.AppStyle is not null)
            {
            entry.WarningState0CheckBox.SetTextColor(AppLayout.AppStyle.ColorText);
            }
            entry.WarningState0CheckBox.LayoutParameters = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1f);
            entry.WarningState0CheckBox.CheckedChange += (s, e) =>
            {
                if (e.IsChecked && entry.WarningState1CheckBox is not null)
                {
                    entry.WarningState1CheckBox.Checked = false;
                }
                _isDirty = true;
            };
            
            // State 1 checkbox (e.g., "Motion", "Open")
            entry.WarningState1CheckBox = new CheckBox(_context)
            {
                Text = state1Name,
                Checked = sensor.WarningOnState == "1"
            };
            if (AppLayout.AppStyle is not null)
            {
            entry.WarningState1CheckBox.SetTextColor(AppLayout.AppStyle.ColorText);
            }
            entry.WarningState1CheckBox.LayoutParameters = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1f);
            entry.WarningState1CheckBox.CheckedChange += (s, e) =>
            {
                if (e.IsChecked && entry.WarningState0CheckBox is not null)
                {
                    entry.WarningState0CheckBox.Checked = false;
                }
                _isDirty = true;
            };
            
            warningRow.AddView(entry.WarningState0CheckBox);
            warningRow.AddView(entry.WarningState1CheckBox);
            container.AddView(warningRow);
        }

        /// <summary>
        /// Creates warning level selection (None / Warning / Alert) below the warning threshold controls.
        /// </summary>
        private void CreateWarningLevelControls(SensorItem sensor, SensorControlEntry entry)
        {
            if (entry.WarningContainer is null || AppLayout.AppStyle is null) return;

            // Section label
            var levelLabel = new TextView(_context)
            {
                Text = _context.Resources?.GetString(Resource.String.SensorWarningLevel) ?? "Alarmstufe"
            };
            levelLabel.SetTextColor(AppLayout.AppStyle.ColorText);
            levelLabel.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
            levelLabel.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            levelLabel.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = 4,
                BottomMargin = 4
            };
            entry.WarningContainer.AddView(levelLabel);

            // RadioGroup - horizontal: Warnung - Alarm - Aus
            var radioGroup = new RadioGroup(_context) { Orientation = Orientation.Horizontal };
            radioGroup.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = 12
            };
            radioGroup.SetGravity(GravityFlags.CenterVertical);

            entry.WarningLevelWarningRadio = new RadioButton(_context)
            {
                Text = _context.Resources?.GetString(Resource.String.SensorWarningLevelWarning) ?? "Warnung",
            };
            entry.WarningLevelWarningRadio.SetTextColor(AppLayout.AppStyle.ColorText);
            entry.WarningLevelWarningRadio.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            entry.WarningLevelWarningRadio.CheckedChange += (s, e) =>
            {
                if (e.IsChecked) { _isDirty = true; UpdateThresholdVisibility(entry, visible: true); }
            };

            entry.WarningLevelAlertRadio = new RadioButton(_context)
            {
                Text = _context.Resources?.GetString(Resource.String.SensorWarningLevelAlert) ?? "Alarm",
                Checked = false
            };
            entry.WarningLevelAlertRadio.SetTextColor(AppLayout.AppStyle.ColorText);
            entry.WarningLevelAlertRadio.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            entry.WarningLevelAlertRadio.CheckedChange += (s, e) =>
            {
                if (e.IsChecked) { _isDirty = true; UpdateThresholdVisibility(entry, visible: true); }
            };

            entry.WarningLevelNoneRadio = new RadioButton(_context)
            {
                Text = _context.Resources?.GetString(Resource.String.SensorWarningLevelNone) ?? "Aus",
                Checked = false
            };
            entry.WarningLevelNoneRadio.SetTextColor(AppLayout.AppStyle.ColorText);
            entry.WarningLevelNoneRadio.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            entry.WarningLevelNoneRadio.CheckedChange += (s, e) =>
            {
                if (e.IsChecked) { _isDirty = true; UpdateThresholdVisibility(entry, visible: false); }
            };

            foreach (var rb in new[] { entry.WarningLevelNoneRadio, entry.WarningLevelWarningRadio, entry.WarningLevelAlertRadio })
            {
                rb.SetSingleLine(true);
                rb.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = 24 };
                radioGroup.AddView(rb);
            }
            entry.WarningContainer.AddView(radioGroup);

            // Set checked state AFTER adding to group so mutual exclusion works correctly
            switch (sensor.WarningLevel)
            {
                case SensorWarningLevel.Warning: radioGroup.Check(entry.WarningLevelWarningRadio.Id); break;
                case SensorWarningLevel.Alert:   radioGroup.Check(entry.WarningLevelAlertRadio.Id);   break;
                case SensorWarningLevel.None:    radioGroup.Check(entry.WarningLevelNoneRadio.Id);    break;
            }
        }

        private static void UpdateThresholdVisibility(SensorControlEntry entry, bool visible)
        {
            if (entry.WarningThresholdContainer is not null)
                entry.WarningThresholdContainer.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
        }

        /// <summary>
        /// Gets localized state names for binary sensor types
        /// </summary>
        private (string state0, string state1) GetBinarySensorStateNames(string sensorType)
        {
            return sensorType switch
            {
                "Motion" => (
                    _context.Resources?.GetString(Resource.String.SensorStateNoMotion) ?? "No Motion",
                    _context.Resources?.GetString(Resource.String.SensorStateMotion) ?? "Motion"
                ),
                "Presence" => (
                    _context.Resources?.GetString(Resource.String.SensorStateNoPresence) ?? "No Presence",
                    _context.Resources?.GetString(Resource.String.SensorStatePresence) ?? "Presence"
                ),
                "Opening" or "Door" or "Window" or "DoorWindow" => (
                    _context.Resources?.GetString(Resource.String.SensorStateClosed) ?? "Closed",
                    _context.Resources?.GetString(Resource.String.SensorStateOpen) ?? "Open"
                ),
                "Flood" => (
                    _context.Resources?.GetString(Resource.String.SensorStateNoFlood) ?? "Dry",
                    _context.Resources?.GetString(Resource.String.SensorStateFlood) ?? "Flood"
                ),
                "Smoke" => (
                    _context.Resources?.GetString(Resource.String.SensorStateNoSmoke) ?? "No Smoke",
                    _context.Resources?.GetString(Resource.String.SensorStateSmoke) ?? "Smoke"
                ),
                _ => (
                    _context.Resources?.GetString(Resource.String.SensorStateOff) ?? "Off",
                    _context.Resources?.GetString(Resource.String.SensorStateOn) ?? "On"
                )
            };
        }

        /// <summary>
        /// Creates warning controls for numeric sensors (min/max input fields)
        /// </summary>
        private void CreateNumericSensorWarningControls(SensorItem sensor, SensorControlEntry entry)
        {
            var container = entry.WarningThresholdContainer ?? entry.WarningContainer;
            if (container is null || _context.Resources is null || AppLayout.AppStyle is null || _context.Resources.DisplayMetrics is null) 
                return;

            // Determine current effective AnalogType from spinner (if present)
            var effectiveAnalogType = sensor.AnalogType;
            if (entry.AnalogTypeSpinner is not null && entry.AnalogTypeMapping is not null)
            {
                int idx = entry.AnalogTypeSpinner.SelectedItemPosition;
                if (idx >= 0 && idx < entry.AnalogTypeMapping.Count)
                    effectiveAnalogType = entry.AnalogTypeMapping[idx];
            }

            // Use AnalogType-specific defaults (battery presets) if available, otherwise fall back to sensor type defaults
            float? defaultMin = SensorWarningDefaults.GetDefaultMinValueForAnalogType(effectiveAnalogType)
                ?? SensorWarningDefaults.GetDefaultMinValue(sensor.Type);
            float? defaultMax = SensorWarningDefaults.GetDefaultMaxValueForAnalogType(effectiveAnalogType)
                ?? SensorWarningDefaults.GetDefaultMaxValue(sensor.Type);
            if (sensor.Type == global::Launcher21.Models.Devices.SensorTypes.Temperature && SensorWarningDefaults.IsSwitchingModel(_device.ShellyModelType))
                defaultMax = SensorWarningDefaults.SwitchingDeviceTempMax;

            // Temperature thresholds are stored in °C and edited in the selected display unit
            bool isTemperature = SensorThresholdUnits.IsTemperature(sensor.Type, sensor.Unit);
            bool fahrenheit = isTemperature && UnitsService.IsImperial;
            string FormatThreshold(float value) => SensorThresholdInput.Format(
                SensorThresholdUnits.ToDisplay(value, fahrenheit), System.Globalization.CultureInfo.CurrentCulture);

            int labelWidth = (int)(100 * _context.Resources.DisplayMetrics.Density);

            // Min value row
            var minRow = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
            minRow.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = 8
            };
            minRow.SetGravity(GravityFlags.CenterVertical);

            var minLabel = new TextView(_context)
            {
                Text = _context.Resources?.GetString(Resource.String.SensorWarningMin) ?? "Min"
            };
            if (AppLayout.AppStyle is not null)
            {
                minLabel.SetTextColor(AppLayout.AppStyle.ColorText);
            }
            minLabel.LayoutParameters = new LinearLayout.LayoutParams(labelWidth, ViewGroup.LayoutParams.WrapContent);

            entry.WarningMinEdit = new EditText(_context)
            {
                InputType = Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagDecimal | Android.Text.InputTypes.NumberFlagSigned,
                Hint = defaultMin.HasValue ? FormatThreshold(defaultMin.Value) : "-"
            };
            entry.WarningMinEdit.KeyListener = Android.Text.Method.DigitsKeyListener.GetInstance("0123456789-+.,Ee");
            entry.WarningMinEdit.SetRawInputType(Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagDecimal | Android.Text.InputTypes.NumberFlagSigned);
            if (AppLayout.AppStyle is not null)
            {
                entry.WarningMinEdit.SetTextColor(AppLayout.AppStyle.ColorText);
                entry.WarningMinEdit.SetHintTextColor(AppLayout.AppStyle.ColorSubText);
            }
            entry.WarningMinEdit.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            if (sensor.WarningMinValue.HasValue)
            {
                entry.WarningMinEdit.Text = FormatThreshold(sensor.WarningMinValue.Value);
            }
            entry.WarningMinEdit.TextChanged += (s, e) => _isDirty = true;

            // For InputAnalog sensors with voltage/battery types, show "V" instead of raw sensor unit ("%")
            string warningUnit = isTemperature ? UnitsService.GetTempUnit() : sensor.Unit;
            if (sensor.Type == global::Launcher21.Models.Devices.SensorTypes.InputAnalog && effectiveAnalogType is AnalogInputType.Voltage0to15V
                or AnalogInputType.Voltage0to30V or AnalogInputType.Battery12V or AnalogInputType.Battery24V)
            {
                warningUnit = " V";
            }

            var minUnit = new TextView(_context) { Text = warningUnit };
            if (AppLayout.AppStyle is not null)
            {
                minUnit.SetTextColor(AppLayout.AppStyle.ColorSubText);
            }
            minUnit.SetPadding(16, 0, 0, 0);
            
            minRow.AddView(minLabel);
            minRow.AddView(entry.WarningMinEdit);
            minRow.AddView(minUnit);
            container.AddView(minRow);

            // Max value row
            var maxRow = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
            maxRow.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            maxRow.SetGravity(GravityFlags.CenterVertical);

            var maxLabel = new TextView(_context)
            {
                Text = _context.Resources?.GetString(Resource.String.SensorWarningMax) ?? "Max"
            };
            maxLabel.SetTextColor(AppLayout.AppStyle!.ColorText);
            maxLabel.LayoutParameters = new LinearLayout.LayoutParams(labelWidth, ViewGroup.LayoutParams.WrapContent);

            entry.WarningMaxEdit = new EditText(_context)
            {
                InputType = Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagDecimal | Android.Text.InputTypes.NumberFlagSigned,
                Hint = defaultMax.HasValue ? FormatThreshold(defaultMax.Value) : "-"
            };
            entry.WarningMaxEdit.KeyListener = Android.Text.Method.DigitsKeyListener.GetInstance("0123456789-+.,Ee");
            entry.WarningMaxEdit.SetRawInputType(Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagDecimal | Android.Text.InputTypes.NumberFlagSigned);
            entry.WarningMaxEdit.SetTextColor(AppLayout.AppStyle.ColorText);
            entry.WarningMaxEdit.SetHintTextColor(AppLayout.AppStyle.ColorSubText);
            entry.WarningMaxEdit.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            if (sensor.WarningMaxValue.HasValue)
            {
                entry.WarningMaxEdit.Text = FormatThreshold(sensor.WarningMaxValue.Value);
            }
            entry.WarningMaxEdit.TextChanged += (s, e) => _isDirty = true;

            var maxUnit = new TextView(_context) { Text = warningUnit };
            maxUnit.SetTextColor(AppLayout.AppStyle.ColorSubText);
            maxUnit.SetPadding(16, 0, 0, 0);

            maxRow.AddView(maxLabel);
            maxRow.AddView(entry.WarningMaxEdit);
            maxRow.AddView(maxUnit);
            container.AddView(maxRow);
        }

        /// <summary>
        /// Creates analog type selection spinner for InputAnalog sensors
        /// </summary>
        private void CreateAnalogTypeControls(SensorItem sensor, SensorControlEntry entry)
        {
            if (entry.ExpandedContent is null || _context.Resources is null || AppLayout.AppStyle is null || _context.Resources.DisplayMetrics is null) 
                return;

            int labelWidth = (int)(100 * _context.Resources.DisplayMetrics.Density);

            var analogRow = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
            analogRow.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = 24
            };
            analogRow.SetGravity(GravityFlags.CenterVertical);
            
            var analogLabel = new TextView(_context)
            {
                Text = _context.Resources?.GetString(Resource.String.SensorAnalogType) ?? "Value Type"
            };
            analogLabel.SetTextColor(AppLayout.AppStyle.ColorText);
            analogLabel.LayoutParameters = new LinearLayout.LayoutParams(labelWidth, ViewGroup.LayoutParams.WrapContent);
            
            entry.AnalogTypeSpinner = new Spinner(_context);
            entry.AnalogTypeSpinner.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            
            // Determine hardware voltage range from current AnalogType (auto-detected from Shelly config)
            // Battery24V and 30V variants ? 30V range, everything else ? 15V range
            bool is30VRange = sensor.AnalogType is AnalogInputType.Voltage0to30V 
                or AnalogInputType.Voltage0to30VPercent 
                or AnalogInputType.Battery24V;

            var analogEntries = new List<(AnalogInputType Type, string Label)>
            {
                (is30VRange ? AnalogInputType.Voltage0to30V : AnalogInputType.Voltage0to15V, 
                    _context.Resources?.GetString(Resource.String.AnalogTypeVoltage) ?? "Volt"),
                (is30VRange ? AnalogInputType.Voltage0to30VPercent : AnalogInputType.Voltage0to15VPercent, 
                    _context.Resources?.GetString(Resource.String.AnalogTypePercent) ?? "Prozent"),
                (AnalogInputType.Battery12V, _context.Resources?.GetString(Resource.String.AnalogTypeBattery12V) ?? "12V Battery"),
                (AnalogInputType.Battery24V, _context.Resources?.GetString(Resource.String.AnalogTypeBattery24V) ?? "24V Battery"),
                (AnalogInputType.OnOff, _context.Resources?.GetString(Resource.String.AnalogTypeOnOff) ?? "On/Off")
            };

            var analogTypes = analogEntries.Select(e => e.Label).ToList();

            var adapter = new ArrayAdapter<string>(_context, Android.Resource.Layout.SimpleSpinnerItem, analogTypes);
            adapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
            entry.AnalogTypeSpinner.Adapter = adapter;

            // Map current AnalogType to simplified selection index
            // Both 15V and 30V voltage variants map to the same "Volt" / "Prozent" entry
            var currentType = sensor.AnalogType;
            int selectedIndex = currentType switch
            {
                AnalogInputType.Voltage0to5V or AnalogInputType.Voltage0to15V or AnalogInputType.Voltage0to30V => 0,
                AnalogInputType.Voltage0to5VPercent or AnalogInputType.Voltage0to15VPercent or AnalogInputType.Voltage0to30VPercent => 1,
                _ => analogEntries.FindIndex(e => e.Type == currentType)
            };
            entry.AnalogTypeSpinner.SetSelection(selectedIndex >= 0 ? selectedIndex : 0);

            // Store mapping for save logic
            entry.AnalogTypeMapping = analogEntries.Select(e => e.Type).ToList();

            // Track whether this is the initial selection (SetSelection fires ItemSelected)
            bool isInitialSelection = true;
            entry.AnalogTypeSpinner.ItemSelected += (s, e) =>
            {
                if (isInitialSelection)
                {
                    isInitialSelection = false;
                    return;
                }
                _isDirty = true;
                // Rebuild warning controls to match the new AnalogType (OnOff ? binary, voltage ? numeric)
                BuildWarningControls(sensor, entry);
            };
            
            analogRow.AddView(analogLabel);
            analogRow.AddView(entry.AnalogTypeSpinner);
            entry.ExpandedContent.AddView(analogRow);
        }

        private void WireUpEvents()
        {
            if (_dialog is null) return;

            try
            {
                var closeButton = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceSettingsClose);
                if (closeButton is not null)
                {
                    closeButton.Click += OnCloseClick;
                }

                var deleteButton = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceSettingsDelete);
                if (deleteButton is not null)
                {
                    deleteButton.Click += OnDeleteClick;
                }

                var logShowButton = _dialog.FindViewById<Button>(Resource.Id.buttonDeviceLogShow);
                var logEnableButton = _dialog.FindViewById<Button>(Resource.Id.buttonDeviceLogEnable);
                void UpdateLogButtons()
                {
                    if (logShowButton is not null)
                    {
                        logShowButton.Enabled = _device.HasSourceLog;
                        logShowButton.Alpha = _device.HasSourceLog ? 1f : 0.5f;
                    }
                    if (logEnableButton is not null)
                        logEnableButton.Text = _device.IsLogActive && _device.LogActiveUntil is { } until
                            ? _context.GetString(Resource.String.DeviceLogActive, until.ToShortTimeString())
                            : _context.GetString(Resource.String.DeviceLogEnable);
                }
                if (logEnableButton is not null)
                {
                    logEnableButton.Click += (s, e) =>
                    {
                        _device.EnableLog(TimeSpan.FromMinutes(5));
                        string state = _device.IsStateUnknown
                            ? _context.GetString(Resource.String.DeviceLogStateUnknown)!
                            : _context.GetString(Resource.String.DeviceLogValue, _device.SensorValue)!;
                        _device.Log(_context.GetString(Resource.String.DeviceLogStarted,
                            _device.SourceType.ToString(), _device.IsOnline ? "online" : "offline", state)!);
                        UpdateLogButtons();
                    };
                }
                if (logShowButton is not null)
                {
                    logShowButton.Click += async (s, e) =>
                    {
                        await new Dialogs(_context).MessageBox(
                            _context.GetString(Resource.String.DeviceSourceLog)!,
                            _device.GetSourceLogText(),
                            _context.GetString(Android.Resource.String.Ok)!);
                        UpdateLogButtons();
                    };
                }
                UpdateLogButtons();

                var saveButton = _dialog.FindViewById<Button>(Resource.Id.buttonDeviceSettingsSave);
                if (saveButton is not null)
                {
                    saveButton.Click += OnSaveClick;
                }

                if (_openWebButton is not null)
                {
                    _openWebButton.Click += OnOpenWebClick;
                }

                if (_dialog.FindViewById<Button>(Resource.Id.buttonDeviceMatterShare) is { } shareButton
                    && DataPoolDevices.CanShareDevice(_device))
                {
                    shareButton.Visibility = ViewStates.Visible;
                    shareButton.Click += OnMatterShareClick;
                }

                if (_dialog.FindViewById<Button>(Resource.Id.buttonDeviceCameraAccess) is { } cameraAccessButton
                    && DataPoolDevices.UsesCameraAccess(_device))
                {
                    cameraAccessButton.Visibility = ViewStates.Visible;
                    cameraAccessButton.Click += OnCameraAccessClick;
                    if (_dialog.FindViewById<TextView>(Resource.Id.textViewDeviceCameraAccessHint) is { } cameraAccessHint)
                        cameraAccessHint.Visibility = ViewStates.Visible;
                }
                
                // Handle back button - show save confirmation
                _dialog.SetOnKeyListener(new DialogKeyListener(this));
                
                // Handle outside touch - add touch listener to the window
                if (_dialog.Window is not null)
                {
                    _dialog.Window.DecorView.SetOnTouchListener(new DialogTouchListener(this, _dialog));
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Touch listener to handle touches outside the dialog content
        /// </summary>
        private sealed class DialogTouchListener : Java.Lang.Object, View.IOnTouchListener
        {
            private readonly DeviceSettingsDialog _parent;
            private readonly Android.App.Dialog _dialog;
            
            public DialogTouchListener(DeviceSettingsDialog parent, Android.App.Dialog dialog)
            {
                _parent = parent;
                _dialog = dialog;
            }
            
            public bool OnTouch(View? v, MotionEvent? e)
            {
                if (e?.Action == MotionEventActions.Down)
                {
                    // Check if touch is outside the dialog content
                    var contentView = _dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainDeviceSettings);
                    if (contentView is not null)
                    {
                        int[] location = new int[2];
                        contentView.GetLocationOnScreen(location);
                        
                        float x = e.RawX;
                        float y = e.RawY;
                        
                        bool isOutside = x < location[0] || 
                                        x > location[0] + contentView.Width ||
                                        y < location[1] || 
                                        y > location[1] + contentView.Height;
                        
                        if (isOutside)
                        {
                            _ = _parent.TryCloseDialogAsync();
                            return true; // Consume the event
                        }
                    }
                }
                return false;
            }
        }
        
        /// <summary>
        /// Handles close button click - shows save confirmation if changes were made
        /// </summary>
        private async void OnCloseClick(object? sender, EventArgs e)
        {
            await TryCloseDialogAsync();
        }
        
        /// <summary>
        /// Attempts to close the dialog, showing a save confirmation if there are unsaved changes
        /// </summary>
        private async Task TryCloseDialogAsync()
        {
            if (_isClosingConfirmed || _isSaving)
            {
                _dialog?.Dismiss();
                return;
            }

            
            if (_isDirty)
            {
                var dialogs = new Dialogs(_context);
                string? response = await dialogs.QuestionBox(
                    _context.Resources?.GetString(Resource.String.DeviceSettings) ?? "Device Settings",
                    _context.Resources?.GetString(Resource.String.SaveChangesQuestion) ?? "Save changes?",
                    _context.Resources?.GetString(Resource.String.Save) ?? "Save",
                    _context.Resources?.GetString(Resource.String.Discard) ?? "Discard",
                    _context.Resources?.GetString(Resource.String.Cancel) ?? "Cancel");
                
                string saveText = _context.Resources?.GetString(Resource.String.Save) ?? "Save";
                string discardText = _context.Resources?.GetString(Resource.String.Discard) ?? "Discard";
                
                if (response == saveText)
                {
                    // User chose to save
                    OnSaveClick(this, EventArgs.Empty);
                }
                else if (response == discardText)
                {
                    // User chose to discard changes
                    _isClosingConfirmed = true;
                    _dialog?.Dismiss();
                }
                // If Cancel or empty response, do nothing (stay in dialog)
            }
            else
            {
                // No changes, just close
                _dialog?.Dismiss();
            }
        }
        
        /// <summary>
        /// Key listener to handle back button press
        /// </summary>
        private sealed class DialogKeyListener : Java.Lang.Object, IDialogInterfaceOnKeyListener
        {
            private readonly DeviceSettingsDialog _parent;
            
            public DialogKeyListener(DeviceSettingsDialog parent)
            {
                _parent = parent;
            }
            
            public bool OnKey(IDialogInterface? dialog, Keycode keyCode, KeyEvent? e)
            {
                if (keyCode == Keycode.Back && e?.Action == KeyEventActions.Up)
                {
                    _ = _parent.TryCloseDialogAsync();
                    return true; // Consume the event
                }
                return false;
            }
        }

        private async void OnCameraAccessClick(object? sender, EventArgs e)
        {
            try
            {
                var current = DataPoolDevices.GetCameraAccess(_device);
                var values = await new Dialogs(_context).MultiInputBox(
                    _context.GetString(Resource.String.CameraAccessTitle),
                    [
                        new(_context.GetString(Resource.String.CameraAccessHost), Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationUri, current?.Host),
                        new(_context.GetString(Resource.String.CameraAccessUser), Android.Text.InputTypes.ClassText, current?.User),
                        new(_context.GetString(Resource.String.CameraAccessPassword), Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword, current?.Password)
                    ],
                    _context.GetString(Resource.String.OK), _context.GetString(Resource.String.Cancel), modal: true);
                if (values is not { Length: 3 }) return;

                string host = values[0].Trim();
                // Empty host removes the access
                DataPoolDevices.SetCameraAccess(_device, host.Length == 0
                    ? null
                    : new CameraAccess(host, values[1].Trim(), values[2], current?.SubStream ?? false));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnMatterShareClick(object? sender, EventArgs e)
        {
            Android.App.AlertDialog? waitDialog = null;
            try
            {
                waitDialog = new Android.App.AlertDialog.Builder(_context)
                    .SetTitle(Resource.String.MatterShare)!
                    .SetMessage(Resource.String.MatterSharePreparing)!
                    .SetCancelable(false)!
                    .Show();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                var payload = await DataPoolDevices.OpenMatterCommissioningWindowAsync(_device, 300, cts.Token);
                waitDialog.Dismiss();
                waitDialog = null;
                string manual = payload.ToManualCode();
                string qr = payload.ToQrString();
                new Android.App.AlertDialog.Builder(_context)
                    .SetTitle(Resource.String.MatterShareTitle)!
                    .SetMessage(string.Format(_context.GetString(Resource.String.MatterShareMessage)!, manual))!
                    .SetPositiveButton(Resource.String.MatterShareSend, (_, _) =>
                    {
                        var send = new Android.Content.Intent(Android.Content.Intent.ActionSend);
                        send.SetType("text/plain");
                        send.PutExtra(Android.Content.Intent.ExtraText, string.Format(_context.GetString(Resource.String.MatterShareText)!, manual, qr));
                        var chooser = Android.Content.Intent.CreateChooser(send, _context.GetString(Resource.String.MatterShare));
                        chooser?.AddFlags(Android.Content.ActivityFlags.NewTask);
                        _context.StartActivity(chooser);
                    })!
                    .SetNegativeButton(Resource.String.MatterShareClose, (_, _) => { })!
                    .Show();
            }
            catch (Exception ex)
            {
                waitDialog?.Dismiss();
                global::Launcher21.AppLog.Swallowed(ex);
                Toast.MakeText(_context, string.Format(_context.GetString(Resource.String.MatterShareFailed)!, ex.Message), ToastLength.Long)?.Show();
            }
        }

        private void OnOpenWebClick(object? sender, EventArgs e)
        {
            try
            {
                _dialog?.Dismiss();

                if (!_device.IsOnline || string.IsNullOrEmpty(_device.NetworkAddress))
                {
                    Toast.MakeText(_context, _context.Resources?.GetString(Resource.String.DeviceOfflineOrAddressMissing) ?? "Device offline or address missing", ToastLength.Short)?.Show();
                    return;
                }

                string url = _device.NetworkAddress;
                if (!url.StartsWith("http://") && !url.StartsWith("https://"))
                {
                    url = "http://" + url;
                }

                ShowDeviceWebInterface(url);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void InitGroupControlFlags()
        {
            bool selectable = DataPoolDevices.CanBeControllerSelectable(_device);
            bool power = DataPoolDevices.SupportsAllPower(_device);
            bool cover = DataPoolDevices.SupportsAllCover(_device);
            bool temperature = DataPoolDevices.SupportsAllTemperature(_device);
            bool invertible = power || cover;

            void Init(CheckBox? cb, bool visible, bool value)
            {
                if (cb is null) return;
                cb.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
                cb.Checked = value;
                cb.CheckedChange += (s, e) => { _isDirty = true; UpdateInvertEnabled(); };
            }

            Init(_includeInSelectionCheckBox, selectable, _device.IncludeInSelection);
            Init(_includeInAllPowerCheckBox, power, _device.IncludeInAllPower);
            Init(_includeInAllCoverCheckBox, cover, _device.IncludeInAllCover);
            Init(_includeInAllTemperatureCheckBox, temperature, _device.IncludeInAllTemperature);
            Init(_invertGroupSwitchingCheckBox, invertible, _device.InvertGroupSwitching);
            Init(_confirmSwitchingCheckBox, string.Equals(_device.Category, DeviceCategoryNames.Switch, StringComparison.OrdinalIgnoreCase)
                || string.Equals(_device.DisplayCategory, DeviceCategoryNames.Switch, StringComparison.OrdinalIgnoreCase), _device.ConfirmSwitching);

            if (_dialog?.FindViewById<TextView>(Resource.Id.textViewDeviceGroupControlHeader) is { } header)
                header.Visibility = selectable || power || cover || temperature ? ViewStates.Visible : ViewStates.Gone;
            UpdateInvertEnabled();
            InitSolarProducer();

            if (_dialog?.FindViewById<TextView>(Resource.Id.textViewDevicePropertiesHeader) is { } propertiesHeader)
                propertiesHeader.Visibility = _confirmSwitchingCheckBox?.Visibility == ViewStates.Visible || _solarCapable
                    || DataPoolDevices.UsesCameraAccess(_device)
                    ? ViewStates.Visible : ViewStates.Gone;
        }

        private void InitSolarProducer()
        {
            if (_solarProducerCheckBox is null || _device is null) return;
            bool hasPower = _device.IsSolarProducer || _device.Group == DeviceGroup.Solar
                || (_device.Sensors?.Any(s => s.Type == SensorTypes.Power) ?? false)
                || string.Equals(_device.SensorUnit?.Trim(), "W", StringComparison.OrdinalIgnoreCase);
            // Selected via 'Verwendet als' (Sensor / Solarerzeuger); light-type devices keep their own usage list
            // Only switches/plugs and energy meters can feed in; an existing solar marking always stays changeable
            bool solarType = _device.Type is DeviceType.Switch or DeviceType.Relay or DeviceType.Plug
                or DeviceType.EnergyMeter or DeviceType.PowerMeter;
            _solarCapable = _device.IsSolarProducer || (hasPower && solarType && !_device.SupportsUsageSelection);
            _selectedSolar = _solarCapable && _device.IsSolarProducer;
            _solarProducerCheckBox.Visibility = ViewStates.Gone;
            if (_solarCapable && _dialog?.FindViewById<View>(Resource.Id.linearLayoutDeviceUsage) is { } usageLayout)
            {
                usageLayout.Visibility = ViewStates.Visible;
                if (_usageTextView is not null) _usageTextView.Text = GetSolarUsageName(_selectedSolar);
            }
            if (_dialog?.FindViewById<LinearLayout>(Resource.Id.linearLayoutSolarPeakPower) is { } peakRow)
                peakRow.Visibility = _solarCapable ? ViewStates.Visible : ViewStates.Gone;
            if (_solarPeakPowerEditText is not null)
            {
                _solarPeakPowerEditText.Text = _device.SolarPeakPower > 0 ? _device.SolarPeakPower.ToString() : string.Empty;
                _solarPeakPowerEditText.TextChanged += (s, e) =>
                {
                    _isDirty = true;
                    string t = _solarPeakPowerEditText.Text ?? string.Empty;
                    _solarPeakPowerEditText.Error = t.Length == 0 || (int.TryParse(t, out var v) && v is >= 50 and <= 100000)
                        ? null : _context.GetString(Resource.String.SolarPeakPowerInvalid);
                };
            }
            if (_dialog?.FindViewById<ImageButton>(Resource.Id.imageButtonSolarPeakPowerReset) is { } resetButton)
                resetButton.Click += (s, e) => { if (_solarPeakPowerEditText is not null) _solarPeakPowerEditText.Text = string.Empty; };
            if (_dialog?.FindViewById<ImageButton>(Resource.Id.imageButtonSolarPeakPowerInfo) is { } infoButton)
                infoButton.Click += async (s, e) => await new Dialogs(_context).MessageBox(
                    _context.GetString(Resource.String.SolarPeakPower)!,
                    _context.GetString(Resource.String.SolarPeakPowerInfo)!,
                    _context.GetString(Android.Resource.String.Ok)!);
            UpdateSolarPeakEnabled();
        }

        private void UpdateSolarPeakEnabled()
        {
            if (_dialog?.FindViewById<LinearLayout>(Resource.Id.linearLayoutSolarPeakPower) is not { } peakRow) return;
            bool enabled = _selectedSolar;
            peakRow.Alpha = enabled ? 1f : 0.4f;
            if (_solarPeakPowerEditText is not null) _solarPeakPowerEditText.Enabled = enabled;
            if (_dialog?.FindViewById<ImageButton>(Resource.Id.imageButtonSolarPeakPowerReset) is { } reset) reset.Enabled = enabled;
        }

        private void UpdateInvertEnabled()
        {
            if (_invertGroupSwitchingCheckBox is null) return;
            bool enabled = (_includeInAllPowerCheckBox?.Visibility == ViewStates.Visible && _includeInAllPowerCheckBox.Checked)
                || (_includeInAllCoverCheckBox?.Visibility == ViewStates.Visible && _includeInAllCoverCheckBox.Checked);
            _invertGroupSwitchingCheckBox.Enabled = enabled;
            _invertGroupSwitchingCheckBox.Alpha = enabled ? 1f : 0.4f;
        }

        private void UpdateVisibleDependents(bool visible)
        {
            foreach (var cb in new CheckBox?[] { _favoriteCheckBox, _excludeFromStatusTileCheckBox, _hideBrightnessSliderCheckBox })
            {
                if (cb is null) continue;
                cb.Enabled = visible;
                cb.Alpha = visible ? 1f : 0.4f;
            }
        }

        private void FillDeviceInfoExtra()
        {
            if (_dialog?.FindViewById<LinearLayout>(Resource.Id.linearLayoutDeviceInfoExtra) is not { } container || _device is null)
                return;

            container.RemoveAllViews();

            void AddInfo(int labelRes, string? value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;

                var label = new TextView(_context)
                {
                    Text = _context.Resources?.GetString(labelRes) ?? string.Empty,
                    Alpha = 0.6f
                };
                label.SetPadding(0, (int)(8 * (_context.Resources?.DisplayMetrics?.Density ?? 1f)), 0, 0);
                label.SetTextSize(Android.Util.ComplexUnitType.Px, _context.Resources?.GetDimension(Resource.Dimension.fontSizeVerySmall) ?? 24f);
                label.SetTextColor(AppLayout.AppStyle.ColorText);
                container.AddView(label);

                var text = new TextView(_context) { Text = value };
                text.SetTextSize(Android.Util.ComplexUnitType.Px, _context.Resources?.GetDimension(Resource.Dimension.fontSizeSmall) ?? 32f);
                text.SetTextColor(AppLayout.AppStyle.ColorText);
                text.SetTextIsSelectable(true);
                container.AddView(text);
            }

            AddInfo(Resource.String.DeviceInfoManufacturer, _device.Manufacturer);
            AddInfo(Resource.String.DeviceInfoModel, _device.ShellyModelType);

            string? mac = !string.IsNullOrWhiteSpace(_device.MACAddress) ? _device.MACAddress : _device.MatterMac;
            AddInfo(Resource.String.DeviceInfoMac, mac);

            switch (_device.SourceType)
            {
                case DeviceSourceType.Matter:
                    AddInfo(Resource.String.DeviceInfoMatterNode, _device.MatterNodeId != 0 ? $"{_device.MatterNodeId:X16} / {_device.MatterEndpointId}" : null);
                    AddInfo(Resource.String.DeviceInfoMatterFabric, _device.MatterFabricId != 0 ? _device.MatterFabricId.ToString("X16") : null);
                    break;
                default:
                    AddInfo(Resource.String.DeviceInfoSourceId, _device.SourceId);
                    break;
            }

            var battery = _device.Sensors.FirstOrDefault(s => s.Type == SensorTypes.Battery);
            if (battery is not null)
                AddInfo(Resource.String.DeviceInfoBattery, $"{battery.Value}{battery.Unit}");

            AddInfo(Resource.String.DeviceInfoStatus, _context.Resources?.GetString(_device.IsOnline ? Resource.String.DeviceInfoOnline : Resource.String.DeviceInfoOffline));
        }

        // Replicated from InfoNews.ShowNews
        private void ShowDeviceWebInterface(string pageUrl)
        {
            try
            {
                var dialog = new Android.App.Dialog(_context);
                var inflater = LayoutInflater.FromContext(_context);
                var dialogLayout = inflater?.Inflate(Resource.Layout.InfoNewsWebViewHost, null);

                if (dialogLayout is null) return;

                dialog.SetContentView(dialogLayout);

                var webHost = dialogLayout.FindViewById<FrameLayout>(Resource.Id.webViewNewsHost);
                var webView = webHost is null ? null : Launcher21.SharedPopupWebView.Acquire(_context, webHost);
                if (webView is not null)
                {
                    webView.Settings.JavaScriptEnabled = true;
                    webView.Settings.LoadsImagesAutomatically = true;
                    webView.Settings.DomStorageEnabled = true; // ? ADDED: Required for WLED UI
                    webView.ScrollBarStyle = ScrollbarStyles.InsideInset;
                    webView.SetInitialScale(1);
                    webView.Settings.LoadWithOverviewMode = true;
                    webView.Settings.UseWideViewPort = true;
                    webView.Settings.SetSupportZoom(true);

                    // Reusing CustomWebViewClient if available in namespace, else fall back to standard
                    var webViewClient = new Launcher21.CustomWebViewClient(); 
                    webView.SetWebViewClient(webViewClient);
                    webView.LoadUrl(pageUrl);
                }

                var actionButton = dialogLayout.FindViewById<FloatingActionButton>(Resource.Id.fabActionNewsWeb);
                if (actionButton is not null)
                {
                    actionButton.Click += (s, e) => dialog.Dismiss();
                    AppLayout.SetFABStyle(actionButton);
                }

                if (dialog.Window is not null && AppLayout.AppSize is not null)
                {
                    var size = AppLayout.AppSize.PopUpWindowGetSize();
                    dialog.Window.SetLayout(size.Width, size.Height);
                    dialog.Window.SetGravity(AppDimension.PopUpWindowGetGravity());
                }

                AppLayout.PopUpShowing = true;
                dialog.DismissEvent += (s, e) =>
                {
                    AppLayout.PopUpShowing = false;
                    Launcher21.SharedPopupWebView.Release(webView);
                };
                
                dialog.Show();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnDeleteClick(object? sender, EventArgs e)
        {
            try
            {
                var dialogs = new Dialogs(_context);
                string yesString = _context.Resources?.GetString(Resource.String.Yes) ?? "Yes";
                string? response = await dialogs.QuestionBox(
                    _context.Resources?.GetString(Resource.String.DeviceSettings) ?? "Device Settings",
                    $"{_context.Resources?.GetString(Resource.String.Delete)} \"{_device.Label}\"?",
                    yesString,
                    _context.Resources?.GetString(Resource.String.No) ?? "No");

                if (response is not null && response.Equals(yesString, StringComparison.OrdinalIgnoreCase))
                {
                    // Real devices are removed directly; only if no real device matches, the ID is a virtual sensor tile
                    // (ID-pattern checks are unreliable: many real IDs contain '_', e.g. Home Assistant entity ids)
                    if (!DataPoolDevices.RemoveDevice(_device.ID))
                    {
                        DataPoolDevices.RemoveVirtualSensor(_device.ID);
                    }
                    DeviceDeleted?.Invoke(this, _device.ID);
                    _isClosingConfirmed = true; // Skip save confirmation on delete
                    _dialog?.Dismiss();
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_dialog is null) return;
            
            // Prevent re-entry and mark as saving to skip close confirmation
            if (_isSaving) return;
            _isSaving = true;

            try
            {
                var thresholds = new Dictionary<SensorControlEntry, (float? Min, float? Max)>();
                foreach (var entry in _sensorControls)
                {
                    if (entry.WarningMinEdit is null || entry.WarningMaxEdit is null) continue;
                    var culture = System.Globalization.CultureInfo.CurrentCulture;
                    bool minValid = SensorThresholdInput.TryParse(entry.WarningMinEdit.Text, culture, out var min);
                    bool maxValid = SensorThresholdInput.TryParse(entry.WarningMaxEdit.Text, culture, out var max);
                    if (!minValid || !maxValid)
                    {
                        string error = _context.GetString(Resource.String.SensorWarningInvalidNumber);
                        if (entry.ExpandedContent is not null) entry.ExpandedContent.Visibility = ViewStates.Visible;
                        entry.IsExpanded = true;
                        if (entry.ExpandIndicator is not null) entry.ExpandIndicator.Text = "\u25BC";
                        if (entry.WarningThresholdContainer is not null) entry.WarningThresholdContainer.Visibility = ViewStates.Visible;
                        var invalid = minValid ? entry.WarningMaxEdit : entry.WarningMinEdit;
                        invalid.Error = error;
                        invalid.RequestFocus();
                        Toast.MakeText(_context, error, ToastLength.Long)?.Show();
                        return;
                    }
                    bool fahrenheit = UnitsService.IsImperial && SensorThresholdUnits.IsTemperature(entry.Sensor.Type, entry.Sensor.Unit);
                    thresholds.Add(entry, (
                        SensorThresholdUnits.FromDisplay(min, entry.Sensor.WarningMinValue, fahrenheit),
                        SensorThresholdUnits.FromDisplay(max, entry.Sensor.WarningMaxValue, fahrenheit)));
                }

                bool changed = false;
                bool categoryChanged = false;

                // Update Name
                if (_nameEditText is not null && _nameEditText.Text != _device.Label)
                {
                    string? newName = _nameEditText.Text;
                    if (!string.IsNullOrEmpty(newName))
                    {
                        _device.Label = newName;
                        _device.IsNameCustomized = true; // ? NEW: Mark name as user-customized
                        changed = true;

                        // ? NEW: Check if this is a virtual sensor and update parent if so
                        if (_device.ID.Contains("_S_", StringComparison.Ordinal))
                        {
                            DataPoolDevices.SetVirtualSensorName(_device.ID, newName);
                        }
                    }
                }


                // Update DisplayCategory (which tab the device appears on)
                string newDisplayCategory = _selectedCategoryIndex switch
                {
                    0 => "light",
                    1 => "switch",
                    2 => "sensor",
                    3 => "climate",
                    _ => "light"
                };

                if (_device.DisplayCategory != newDisplayCategory)
                {
                    string oldDisplayCategory = _device.DisplayCategory;
                    _device.DisplayCategory = newDisplayCategory;
                    changed = true;
                    categoryChanged = true;
                    
                    
                    // Check if this is a virtual sensor and persist display category
                    // ? FIX: Use robust check for virtual sensors (handling both _S_ and MAC_Type_ID formats)
                    if (_device.ID.Contains("_S_", StringComparison.Ordinal) || _device.ID.Contains('_'))
                    {
                        DataPoolDevices.SetVirtualSensorDisplayCategory(_device.ID, newDisplayCategory);
                    }
                    
                }

                // Update light type (Govee only)
                if (DataPoolDevices.SupportsLightTypeSelection(_device) && _device.Type != _selectedLightType)
                {
                    _device.Type = _selectedLightType;
                    changed = true;
                    categoryChanged = true;
                }

                string oldDefaultIcon = DataPoolDevices.GetDefaultIconName(_device);

                // Update usage (fan/heater/pump driven by a dimmer)
                if (_device.SupportsUsageSelection && _device.Usage != _selectedUsage)
                {
                    _device.Usage = _selectedUsage;
                    changed = true;
                }

                // Update segment count
                if (_segmentCountSeekBar is not null && DataPoolDevices.SupportsSegments(_device)
                    && _device.SegmentCount != _segmentCountSeekBar.Progress)
                {
                    _device.SegmentCount = _segmentCountSeekBar.Progress;
                    changed = true;
                }

                // Update Group and CustomGroupName
                if (_device.Group != _selectedGroup || _device.CustomGroupName != _selectedCustomGroup)
                {
                    _device.Group = _selectedGroup;
                    _device.CustomGroupName = _selectedCustomGroup;
                    changed = true;
                    
                    // Check if this is a virtual sensor and persist group
                    if (_device.ID.Contains("_S_", StringComparison.Ordinal) || _device.ID.Contains('_'))
                    {
                        DataPoolDevices.SetVirtualSensorGroup(_device.ID, _selectedGroup, _selectedCustomGroup);
                    }
                    
                }

                // Update Visibility
                bool locationChanged = false;
                if (DeviceLocations.NormalizeId(_device.LocationId) != _selectedLocationId)
                {
                    _device.LocationId = _selectedLocationId;
                    locationChanged = true;
                    changed = true;
                }

                // Update Visibility
                if (_visibleCheckBox is not null)
                {
                    bool shouldBeVisible = _visibleCheckBox.Checked;
                    if (_device.Hide == shouldBeVisible)
                    {
                        _device.Hide = !shouldBeVisible;
                        changed = true;
                    }
                }

                // Update Favorite
                if (_favoriteCheckBox is not null)
                {
                    bool isFavorite = _favoriteCheckBox.Checked;
                    if (_device.Favorite != isFavorite)
                    {
                        _device.Favorite = isFavorite;
                        changed = true;
                    }
                }

                // Update ExcludeFromStatusTile
                if (_excludeFromStatusTileCheckBox is not null)
                {
                    bool excludeFromStatusTile = !_excludeFromStatusTileCheckBox.Checked;
                    if (_device.ExcludeFromStatusTile != excludeFromStatusTile)
                    {
                        if (_isDetached)
                            _device.ExcludeFromStatusTile = excludeFromStatusTile;
                        else
                            global::Launcher21.Models.Devices.DataPoolDevices.SetDeviceExcludeFromStatusTile(
                                _device.Identifier, excludeFromStatusTile);
                        changed = true;
                    }
                }

                // Update IgnoreConnectionStatus
                if (_ignoreConnectionCheckBox is not null)
                {
                    bool ignoreConnection = _ignoreConnectionCheckBox.Checked;
                    if (_device.IgnoreConnectionStatus != ignoreConnection)
                    {
                        _device.IgnoreConnectionStatus = ignoreConnection;
                        changed = true;

                        // Immediately mark the device online when the flag is enabled,
                        // so the UI reflects the change without waiting for the next poll.
                        if (ignoreConnection)
                            DataPoolDevices.ApplyIgnoreConnectionStatusImmediate(_device.ID);
                        else
                            DataPoolDevices.RevertIgnoreConnectionStatusImmediate(_device.ID);
                    }
                }

                // Update HideBrightnessSlider
                if (_hideBrightnessSliderCheckBox is not null && _hideBrightnessSliderCheckBox.Visibility == ViewStates.Visible)
                {
                    bool hideBrightness = _hideBrightnessSliderCheckBox.Checked;
                    if (_device.HideBrightnessSlider != hideBrightness)
                    {
                        _device.HideBrightnessSlider = hideBrightness;
                        changed = true;
                    }
                }

                // Icon still on the old default follows the new default (usage / on-off only changed)
                if (_selectedIcon == oldDefaultIcon)
                    _selectedIcon = DataPoolDevices.GetDefaultIconName(_device);
                if (_device.CustomIcon != _selectedIcon)
                {
                    _device.CustomIcon = _selectedIcon;
                    changed = true;
                }

                // Update group / multi-control flags
                bool ApplyFlag(CheckBox? cb, bool current, Action<bool> set)
                {
                    if (cb is null || cb.Visibility != ViewStates.Visible || cb.Checked == current) return false;
                    set(cb.Checked);
                    return true;
                }
                bool selectionChanged = ApplyFlag(_includeInSelectionCheckBox, _device.IncludeInSelection, v => _device.IncludeInSelection = v);
                if (selectionChanged && !_device.IncludeInSelection)
                    _device.IsSelected = false;
                changed |= selectionChanged;
                changed |= ApplyFlag(_includeInAllPowerCheckBox, _device.IncludeInAllPower, v => _device.IncludeInAllPower = v);
                changed |= ApplyFlag(_includeInAllCoverCheckBox, _device.IncludeInAllCover, v => _device.IncludeInAllCover = v);
                changed |= ApplyFlag(_includeInAllTemperatureCheckBox, _device.IncludeInAllTemperature, v => _device.IncludeInAllTemperature = v);
                changed |= ApplyFlag(_invertGroupSwitchingCheckBox, _device.InvertGroupSwitching, v => _device.InvertGroupSwitching = v);
                changed |= ApplyFlag(_confirmSwitchingCheckBox, _device.ConfirmSwitching, v => _device.ConfirmSwitching = v);
                if (_solarCapable && _selectedSolar != _device.IsSolarProducer) { _device.IsSolarProducer = _selectedSolar; changed = true; }
                if (_solarCapable && _solarPeakPowerEditText is not null)
                {
                    int peak = int.TryParse(_solarPeakPowerEditText.Text, out var pv) && pv is >= 50 and <= 100000 ? pv : 0;
                    if (peak != _device.SolarPeakPower) { _device.SolarPeakPower = peak; changed = true; }
                }

                changed |= ApplyFunctionSettings();
                changed |= ApplySensorOrder();

                // Update Sensors with extended settings
                foreach (var entry in _sensorControls)
                {
                    // ? FIX: Search by Type AND Id to correctly handle multiple sensors of the same type
                    // (e.g., two InputDigital sensors with Id=0 and Id=1 on a Shelly Uni)
                    var currentSensor = _device.Sensors?.FirstOrDefault(x => x.Type == entry.Sensor.Type && x.Id == entry.Sensor.Id);
                    
                    // Fallback: Also update entry.Sensor directly (it might be the actual object in the list)
                    var sensorToUpdate = currentSensor ?? entry.Sensor;
                    
                    if (sensorToUpdate != null)
                    {
                        bool sensorChanged = false;

                        if (entry.NameChanged && sensorToUpdate.UserName != entry.NewUserName)
                        {
                            sensorToUpdate.UserName = entry.NewUserName;
                            entry.Sensor.UserName = entry.NewUserName;
                            sensorChanged = true;
                        }
                        
                        // Update basic display settings
                        if (entry.TileCheckBox is not null && sensorToUpdate.ShowAsTile != entry.TileCheckBox.Checked)
                        {
                            bool wasShowAsTile = sensorToUpdate.ShowAsTile;
                            sensorToUpdate.ShowAsTile = entry.TileCheckBox.Checked;
                            if (currentSensor != null && currentSensor != entry.Sensor)
                                entry.Sensor.ShowAsTile = entry.TileCheckBox.Checked;
                            sensorChanged = true;
                            // If ShowAsTile was disabled, immediately remove the virtual device tile
                            if (wasShowAsTile && !entry.TileCheckBox.Checked)
                            {
                                string virtualId = $"{_device.MACAddress}_{entry.Sensor.Type}_{entry.Sensor.Id}";
                                DataPoolDevices.RemoveDevice(virtualId);
                            }
                        }
                        
                        if (entry.BadgeCheckBox is not null && sensorToUpdate.ShowOnDeviceTile != entry.BadgeCheckBox.Checked)
                        {
                            sensorToUpdate.ShowOnDeviceTile = entry.BadgeCheckBox.Checked;
                            if (currentSensor != null && currentSensor != entry.Sensor)
                                entry.Sensor.ShowOnDeviceTile = entry.BadgeCheckBox.Checked;
                            sensorChanged = true;
                        }
                        
                        // Update default sensor flag
                        if (entry.DefaultRadio is not null)
                        {
                            bool isDefault = entry.DefaultRadio.Checked;
                            if (sensorToUpdate.IsDefaultSensor != isDefault)
                            {
                                sensorToUpdate.IsDefaultSensor = isDefault;
                                if (currentSensor != null && currentSensor != entry.Sensor)
                                    entry.Sensor.IsDefaultSensor = isDefault;
                                sensorChanged = true;
                            }
                        }
                        else if (entry.DefaultCheckBox is not null)
                        {
                            bool isDefault = entry.DefaultCheckBox.Checked;
                            if (sensorToUpdate.IsDefaultSensor != isDefault)
                            {
                                sensorToUpdate.IsDefaultSensor = isDefault;
                                if (currentSensor != null && currentSensor != entry.Sensor)
                                    entry.Sensor.IsDefaultSensor = isDefault;
                                sensorChanged = true;
                            }
                        }
                        
                        // Update warning settings according to the currently displayed controls
                        bool isBinaryOrAnalogOnOff = entry.WarningState0CheckBox is not null || entry.WarningState1CheckBox is not null;

                        if (isBinaryOrAnalogOnOff)
                        {
                            string? newWarningState = null;
                            if (entry.WarningState0CheckBox?.Checked == true)
                                newWarningState = "0";
                            else if (entry.WarningState1CheckBox?.Checked == true)
                                newWarningState = "1";
                            
                            if (sensorToUpdate.WarningOnState != newWarningState)
                            {
                                sensorToUpdate.WarningOnState = newWarningState;
                                if (currentSensor != null && currentSensor != entry.Sensor)
                                    entry.Sensor.WarningOnState = newWarningState;
                                sensorChanged = true;
                            }
                        }
                        else if (thresholds.TryGetValue(entry, out var threshold))
                        {
                            // Update warning settings for numeric sensors
                            float? newMin = threshold.Min;
                            float? newMax = threshold.Max;

                            if (sensorToUpdate.WarningMinValue != newMin)
                            {
                                sensorToUpdate.WarningMinValue = newMin;
                                if (currentSensor != null && currentSensor != entry.Sensor)
                                    entry.Sensor.WarningMinValue = newMin;
                                sensorChanged = true;
                            }
                            
                            if (sensorToUpdate.WarningMaxValue != newMax)
                            {
                                sensorToUpdate.WarningMaxValue = newMax;
                                if (currentSensor != null && currentSensor != entry.Sensor)
                                    entry.Sensor.WarningMaxValue = newMax;
                                sensorChanged = true;
                            }
                        }

                        // Update warning level (None / Warning / Alert)
                        if (entry.WarningLevelNoneRadio is not null || entry.WarningLevelWarningRadio is not null || entry.WarningLevelAlertRadio is not null)
                        {
                            SensorWarningLevel newLevel =
                                entry.WarningLevelNoneRadio?.Checked == true    ? SensorWarningLevel.None :
                                entry.WarningLevelAlertRadio?.Checked == true   ? SensorWarningLevel.Alert :
                                SensorWarningLevel.Warning;
                            if (sensorToUpdate.WarningLevel != newLevel)
                            {
                                sensorToUpdate.WarningLevel = newLevel;
                                if (currentSensor != null && currentSensor != entry.Sensor)
                                    entry.Sensor.WarningLevel = newLevel;
                                sensorChanged = true;
                            }
                        }

                        // Update analog type for InputAnalog/Voltage/Voltmeter sensors
                        if (entry.AnalogTypeSpinner is not null && entry.Sensor.Type is "InputAnalog" or "Voltage" or "Voltmeter")
                        {
                            // ? FIX: Use mapping from filtered dropdown to get correct enum value
                            var newAnalogType = entry.AnalogTypeMapping is not null && entry.AnalogTypeSpinner.SelectedItemPosition < entry.AnalogTypeMapping.Count
                                ? entry.AnalogTypeMapping[entry.AnalogTypeSpinner.SelectedItemPosition]
                                : (AnalogInputType)entry.AnalogTypeSpinner.SelectedItemPosition;
                            if (sensorToUpdate.AnalogType != newAnalogType)
                            {
                                sensorToUpdate.AnalogType = newAnalogType;
                                if (currentSensor != null && currentSensor != entry.Sensor)
                                    entry.Sensor.AnalogType = newAnalogType;
                                sensorChanged = true;
                            }
                        }
                        
                        if (sensorChanged)
                            changed = true;
                    }
                    else
                    {
                        // Sensor might have been removed by background update, but we should try to add it back
                        if (entry.TileCheckBox is not null || entry.BadgeCheckBox is not null)
                        {
                            if (entry.TileCheckBox is not null)
                                entry.Sensor.ShowAsTile = entry.TileCheckBox.Checked;
                            if (entry.BadgeCheckBox is not null)
                                entry.Sensor.ShowOnDeviceTile = entry.BadgeCheckBox.Checked;
                            
                            changed = true;
                            
                            // Force add back to list if missing
                            _device.Sensors ??= new List<SensorItem>();
                            _device.Sensors.Add(entry.Sensor);
                        }
                    }
                }

                if (changed)
                {
                    _isDirty = true;
                    
                    // ? FIX: Update SensorValue immediately based on new DefaultSensor selection
                    // Switch/plug devices show the sensor value in the SymbolValue area on the tile,
                    // so SensorValue must remain empty to keep the power button visible.
                    if (_device.Category != "switch")
                    {
                        var defaultEntry = _sensorControls.FirstOrDefault(e => e.DefaultRadio?.Checked == true);
                        if (defaultEntry != null)
                        {
                            // Use the entry's sensor value directly (guaranteed to be correct)
                            _device.ApplyMainSensor(defaultEntry.Sensor);
                        }
                        else
                        {
                            // Fallback: Use IsDefaultSensor flag
                            var newDefaultSensor = _device.Sensors?.FirstOrDefault(s => s.IsDefaultSensor);
                            if (newDefaultSensor != null)
                            {
                                _device.ApplyMainSensor(newDefaultSensor);
                            }
                        }
                    }
                    
                    if (_isDetached)
                    {
                        await DevicesPersistence.UpdateDeviceInPersistenceAsync(_device);
                        if (locationChanged && _selectedLocationId == DeviceLocations.ActiveLocationId)
                            await DataPoolDevices.ReloadDevicesFromStorage();
                        Toast.MakeText(_context, _context.Resources?.GetString(Resource.String.Save) ?? "Saved", ToastLength.Short)?.Show();
                        _dialog?.Dismiss();
                        return;
                    }

                    // ? FIX: AWAIT ForceSave() to ensure settings are persisted BEFORE dialog closes!
                    await DataPoolDevices.ForceSave();

                    // Device moved to another location: persist and reload so it leaves the active location
                    if (locationChanged)
                    {
                        DevicesPersistence.SetDeviceLocations(new Dictionary<string, string> { [_device.Identifier] = _selectedLocationId });
                        if (_selectedLocationId != DeviceLocations.ActiveLocationId)
                            await DataPoolDevices.ReloadDevicesFromStorage();
                    }

                    // ? NEW: Trigger update after configuring sensors so badges/tiles sync immediately
                    DataPoolDevices.ScheduleDeviceUpdate(_device.ID);

                    // If category changed, fire special event so RecyclerViews can move the item
                    if (categoryChanged)
                    {
                        DataPoolDevices.NotifyItemCategoryChanged(_device.ID);
                    }
                    else
                    {
                        // ? FIX: Force UI refresh if settings changed (Group, Hide, Sensors, Label)
                        // Bulk Update is safer to handle structural changes like Re-Grouping or Tile addition/removal
                        DataPoolDevices.NotifyItemsBulkUpdated();
                    }
                    
                    Toast.MakeText(_context, 
                        _context.Resources?.GetString(Resource.String.Save) ?? "Saved", 
                        ToastLength.Short)?.Show();
                }

                _dialog?.Dismiss();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally { _isSaving = false; }
        }

        private void OnDialogDismiss(object? sender, EventArgs e)
        {
            try
            {
                // ? NEW: Resume polling when dialog is closed
                DataPoolDevices.ResumePolling();

                // ? NEW: Trigger immediate poll to refresh device status (e.g., after IgnoreConnectionStatus change)
                TaskTracker.RunAsync(DataPoolDevices.PollAllDevices, "DeviceSettingsDialog.PostClosePoll");

                Closed?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
