using Android.Content;
using Android.Content.Res;
using Android.Views;
using Android.Widget;
using AndroidX.ConstraintLayout.Widget;
using Launcher21.Layout;
using Launcher21.Models;
using Launcher21.Models.Devices;
using System;
using System.Collections.Generic;
using System.Linq;
using static Launcher21.AppDimension;

namespace Launcher21.Settings
{
    /// <summary>
    /// Dialog for creating and editing switch presets.
    /// Allows users to define device states that can be applied with a single button press.
    /// </summary>
    public class SwitchPresetDialog
    {
        public event EventHandler<SwitchPreset>? PresetSaved;
        public event EventHandler<int>? PresetDeleted;
        public event EventHandler? Closed;
        
        private readonly Context _context;
        private readonly int _slotNumber;
        private readonly SwitchPreset _preset;
        private readonly List<DeviceItem> _devices;
        private readonly bool _isNewPreset;
        private readonly HashSet<string> _selectedDeviceIds = [];

        private Android.App.Dialog? _dialog;
        private EditText? _nameEditText;
        private LinearLayout? _devicesListLayout;
        
        private bool _isDirty;
        private bool _isSaving;
        private bool _isClosingConfirmed;
        
        private readonly List<DeviceRowControls> _deviceRows = [];
        
        /// <summary>
        /// Holds UI controls for a single device row
        /// </summary>
        private sealed class DeviceRowControls
        {
            public DeviceItem Device { get; set; } = null!;
            public CheckBox? IncludeCheckBox { get; set; }
            public Switch? PowerSwitch { get; set; }
            public ImageView? BrightnessIcon { get; set; }
            public SeekBar? BrightnessSeekBar { get; set; }
            public TextView? BrightnessValue { get; set; }
            public ImageView? TemperatureIcon { get; set; }
            public SeekBar? TemperatureSeekBar { get; set; }
            public TextView? TemperatureValue { get; set; }
            public ImageView? ColorIndicator { get; set; }
            public Android.Graphics.Color CurrentColor { get; set; } = Android.Graphics.Color.White;
        }
        
        /// <summary>
        /// Listener for dialog cancel events (back button)
        /// </summary>
        private sealed class DialogCancelListener : Java.Lang.Object, IDialogInterfaceOnCancelListener
        {
            private readonly SwitchPresetDialog _parent;
            
            public DialogCancelListener(SwitchPresetDialog parent)
            {
                _parent = parent;
            }
            
            public void OnCancel(IDialogInterface? dialog)
            {
                _ = _parent.TryCloseDialogAsync();
            }
        }
        
        /// <summary>
        /// Listener for touch events outside the dialog content
        /// </summary>
        private sealed class OutsideTouchListener : Java.Lang.Object, View.IOnTouchListener
        {
            private readonly SwitchPresetDialog _parent;
            private readonly Android.App.Dialog _dialog;
            
            public OutsideTouchListener(SwitchPresetDialog parent, Android.App.Dialog dialog)
            {
                _parent = parent;
                _dialog = dialog;
            }
            
            public bool OnTouch(View? v, MotionEvent? e)
            {
                if (e?.Action == MotionEventActions.Down)
                {
                    // Check if touch is outside the dialog content
                    var contentView = _dialog.FindViewById<View>(Resource.Id.linearLayoutMainSwitchPreset);
                    if (contentView != null)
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
                            return true;
                        }
                    }
                }
                return false;
            }
        }
        
        /// <summary>
        /// Creates a new SwitchPresetDialog
        /// </summary>
        /// <param name="context">Android context</param>
        /// <param name="slotNumber">Preset slot (1-3)</param>
        /// <param name="preset">Existing preset or null for new</param>
        /// <param name="devices">List of devices to include in the preset editor</param>
        public SwitchPresetDialog(Context context, int slotNumber, SwitchPreset? preset, List<DeviceItem> devices, IEnumerable<string>? selectedDeviceIds = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _slotNumber = slotNumber;
            _devices = devices.Where(d => d.Category != "sensor").ToList(); // Exclude pure sensors
            _isNewPreset = preset == null || !preset.IsDefined;
            if (selectedDeviceIds != null)
                _selectedDeviceIds = new HashSet<string>(selectedDeviceIds, StringComparer.OrdinalIgnoreCase);

            _preset = preset ?? new SwitchPreset { SlotNumber = slotNumber };
        }
        
        public void ShowDialog()
        {
            try
            {
                _dialog = new Android.App.Dialog(_context);
                _dialog.SetContentView(Resource.Layout.DevicesPresetDialog);
                AppLayout.SetPopUpLayout(_dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
                
                // Handle outside touch - show save confirmation if needed
                _dialog.SetCanceledOnTouchOutside(false);
                _dialog.SetOnCancelListener(new DialogCancelListener(this));

                // Handle touch outside dialog content
                _dialog.Window?.DecorView.SetOnTouchListener(new OutsideTouchListener(this, _dialog));

                // Fire Closed when the dialog is dismissed (any path: save, delete, back, outside touch)
                _dialog.DismissEvent += (s, e) => Closed?.Invoke(this, EventArgs.Empty);

                _dialog.Show();
                
                InitializeControls();
                InitializeValues();
                WireUpEvents();
                
                // Apply layout AFTER device list is built
                //AppLayout.appSetLayout(_dialog);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void InitializeControls()
        {
            if (_dialog is null) return;
            
            try
            {
                // Header styling
                _dialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSwitchPresetHeader)
                    ?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);
                
                _nameEditText = _dialog.FindViewById<EditText>(Resource.Id.editTextSwitchPresetName);
                _devicesListLayout = _dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutSwitchPresetDevicesList);
                
                // Hide delete button for new presets
                var deleteButton = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonSwitchPresetDelete);
                if (deleteButton != null)
                {
                    deleteButton.Visibility = _isNewPreset ? ViewStates.Gone : ViewStates.Visible;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void InitializeValues()
        {
            if (_dialog is null) return;
            
            try
            {
                // Set preset name
                if (_nameEditText != null && !string.IsNullOrEmpty(_preset.Name))
                {
                    _nameEditText.Text = _preset.Name;
                }
                
                // Build device rows
                BuildDeviceRows();

                AppLayout.AppLayoutApply(_dialog?.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainSwitchPreset)!);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void BuildDeviceRows()
        {
            if (_devicesListLayout == null) return;
            
            _devicesListLayout.RemoveAllViews();
            _deviceRows.Clear();
            
            var inflater = LayoutInflater.From(_context);
            
            foreach (var device in _devices)
            {
                var rowView = inflater?.Inflate(Resource.Layout.DevicesPresetDeviceRow, _devicesListLayout, false);
                if (rowView == null) continue;
                
                var controls = new DeviceRowControls
                {
                    Device = device,
                    IncludeCheckBox = rowView.FindViewById<CheckBox>(Resource.Id.checkBoxPresetDeviceInclude),
                    PowerSwitch = rowView.FindViewById<Switch>(Resource.Id.switchPresetDevicePower),
                    BrightnessIcon = rowView.FindViewById<ImageView>(Resource.Id.imageViewPresetDeviceBrightnessIcon),
                    BrightnessSeekBar = rowView.FindViewById<SeekBar>(Resource.Id.seekBarPresetDeviceBrightness),
                    BrightnessValue = rowView.FindViewById<TextView>(Resource.Id.textViewPresetDeviceBrightnessValue),
                    TemperatureIcon = rowView.FindViewById<ImageView>(Resource.Id.imageViewPresetDeviceTempIcon),
                    TemperatureSeekBar = rowView.FindViewById<SeekBar>(Resource.Id.seekBarPresetDeviceTemperature),
                    TemperatureValue = rowView.FindViewById<TextView>(Resource.Id.textViewPresetDeviceTempValue),
                    ColorIndicator = rowView.FindViewById<ImageView>(Resource.Id.imageViewPresetDeviceColor)
                };
                
                // Set device name
                var nameTextView = rowView.FindViewById<TextView>(Resource.Id.textViewPresetDeviceName);
                if (nameTextView != null)
                {
                    nameTextView.Text = device.Label;
                }
                
                
                // Check for existing preset state
                var existingState = _preset.DeviceStates.FirstOrDefault(ds => ds.DeviceId == device.ID);
                
                // Initialize values from existing state or current device state
                if (controls.IncludeCheckBox != null)
                {
                    bool defaultIncluded = existingState?.IsIncluded 
                        ?? (_isNewPreset
                            ? (_selectedDeviceIds.Count > 0 ? _selectedDeviceIds.Contains(device.ID) : true)
                            : false);
                    controls.IncludeCheckBox.Checked = defaultIncluded;
                    controls.IncludeCheckBox.CheckedChange += (s, e) => 
                    { 
                        OnIncludeChanged(controls, e.IsChecked);
                        _isDirty = true;
                    };
                }
                
                
                if (controls.PowerSwitch != null)
                {
                    // Determine initial power state
                    bool initialPowerState;
                    
                    if (existingState != null)
                    {
                        // Use existing preset state
                        initialPowerState = existingState.PowerOn;
                    }
                    else if (_isNewPreset && device.Type == DeviceType.TRV)
                    {
                        // For new presets: TRVs are "On" if current target temp > min temp setting
                        var settings = new SimpleStorage("SettingsDevices");
                        int minTemp = settings.Get("TRVMinTemperature", 5);
                        initialPowerState = device.TargetTemperature > minTemp;
                    }
                    else
                    {
                        // Use current device state
                        initialPowerState = device.On;
                    }
                    
                    controls.PowerSwitch.Checked = initialPowerState;
                    controls.PowerSwitch.CheckedChange += (s, e) => _isDirty = true;
                }
                
                // Configure controls based on device type and set initial visibility
                ConfigureExtendedControls(controls, device, existingState);
                
                // Update controls visibility based on checkbox state
                UpdateControlsVisibility(controls);
                
                _deviceRows.Add(controls);
                _devicesListLayout.AddView(rowView);
            }
        }
        
        private void ConfigureExtendedControls(DeviceRowControls controls, DeviceItem device, SwitchPresetDeviceState? existingState)
        {
            // TRV - Temperature control
            // Brightness elements are GONE, ColorIndicator is INVISIBLE to preserve the same total weight (7)
            if (device.Type == DeviceType.TRV)
            {
                if (controls.TemperatureIcon != null) controls.TemperatureIcon.Visibility = ViewStates.Visible;
                if (controls.TemperatureSeekBar != null) controls.TemperatureSeekBar.Visibility = ViewStates.Visible;
                if (controls.TemperatureValue != null) controls.TemperatureValue.Visibility = ViewStates.Visible;
                if (controls.BrightnessIcon != null) controls.BrightnessIcon.Visibility = ViewStates.Gone;
                if (controls.BrightnessSeekBar != null) controls.BrightnessSeekBar.Visibility = ViewStates.Gone;
                if (controls.BrightnessValue != null) controls.BrightnessValue.Visibility = ViewStates.Gone;
                if (controls.ColorIndicator != null) controls.ColorIndicator.Visibility = ViewStates.Invisible; // preserve weight
                
                if (controls.TemperatureSeekBar != null)
                {
                    int temp = (int)(existingState?.TargetTemperature ?? device.TargetTemperature);
                    int presetMax = DataPoolDevices.GetTargetTemperatureMax([device]);
                    controls.TemperatureSeekBar.Max = presetMax;
                    controls.TemperatureSeekBar.Progress = Math.Clamp(temp, 5, presetMax);
                    controls.TemperatureSeekBar.ProgressChanged += (s, e) =>
                    {
                        if (controls.TemperatureValue != null)
                        {
                            controls.TemperatureValue.Text = $"{UnitsService.ToDisplayTemp(e.Progress)}{UnitsService.GetTempUnit()}";
                        }
                        _isDirty = true;
                    };
                }
                
                if (controls.TemperatureValue != null)
                {
                    int progress = controls.TemperatureSeekBar?.Progress ?? 21;
                    controls.TemperatureValue.Text = $"{UnitsService.ToDisplayTemp(progress)}{UnitsService.GetTempUnit()}";
                }
            }
            // Lights - Brightness control
            // Temperature elements are GONE, ColorIndicator is INVISIBLE for non-RGB to preserve the same total weight (7)
            else if (device.SupportsBrightness && device.Category == "light")
            {
                if (controls.BrightnessIcon != null) controls.BrightnessIcon.Visibility = ViewStates.Visible;
                if (controls.BrightnessSeekBar != null) controls.BrightnessSeekBar.Visibility = ViewStates.Visible;
                if (controls.BrightnessValue != null) controls.BrightnessValue.Visibility = ViewStates.Visible;
                if (controls.TemperatureIcon != null) controls.TemperatureIcon.Visibility = ViewStates.Gone;
                if (controls.TemperatureSeekBar != null) controls.TemperatureSeekBar.Visibility = ViewStates.Gone;
                if (controls.TemperatureValue != null) controls.TemperatureValue.Visibility = ViewStates.Gone;
                
                if (controls.BrightnessSeekBar != null)
                {
                    // Convert 0-255 to 0-100%
                    int brightnessPercent = existingState?.Brightness != null
                        ? (int)(existingState.Brightness.Value / 2.55f)
                        : (int)(device.LightBrightness / 2.55f);
                    controls.BrightnessSeekBar.Progress = Math.Clamp(brightnessPercent, 1, 100);
                    controls.BrightnessSeekBar.ProgressChanged += (s, e) =>
                    {
                        if (controls.BrightnessValue != null)
                        {
                            controls.BrightnessValue.Text = $"{e.Progress}%";
                        }
                        _isDirty = true;
                    };
                }
                
                if (controls.BrightnessValue != null)
                {
                    controls.BrightnessValue.Text = $"{controls.BrightnessSeekBar?.Progress ?? 100}%";
                }
                
                // Color support
                if (device.Type is DeviceType.LightRGB or DeviceType.LightRGBW && controls.ColorIndicator != null)
                {
                    controls.ColorIndicator.Visibility = ViewStates.Visible;
                    controls.CurrentColor = existingState?.Color ?? device.LightColor;
                    controls.ColorIndicator.SetColorFilter(controls.CurrentColor);
                    controls.ColorIndicator.Click += (s, e) => ShowColorPicker(controls);
                }
                else if (controls.ColorIndicator != null)
                {
                    controls.ColorIndicator.Visibility = ViewStates.Invisible;
                }
            }
            else
            {
                // Simple switches: use Invisible for all 7 weight-slots to preserve row height
                // Brightness slot (weight 1+4+1): Invisible
                if (controls.BrightnessIcon != null) controls.BrightnessIcon.Visibility = ViewStates.Invisible;
                if (controls.BrightnessSeekBar != null) controls.BrightnessSeekBar.Visibility = ViewStates.Invisible;
                if (controls.BrightnessValue != null) controls.BrightnessValue.Visibility = ViewStates.Invisible;
                // Temperature slot (weight 1+4+1): Gone (same weight as brightness, covered by invisible above)
                if (controls.TemperatureIcon != null) controls.TemperatureIcon.Visibility = ViewStates.Gone;
                if (controls.TemperatureSeekBar != null) controls.TemperatureSeekBar.Visibility = ViewStates.Gone;
                if (controls.TemperatureValue != null) controls.TemperatureValue.Visibility = ViewStates.Gone;
                // Color slot (weight 1): Invisible
                if (controls.ColorIndicator != null) controls.ColorIndicator.Visibility = ViewStates.Invisible;
            }
        }
        
        private void OnIncludeChanged(DeviceRowControls controls, bool isIncluded)
        {
            UpdateControlsVisibility(controls);
        }
        
        /// <summary>
        /// Updates visibility of slider/color controls based on checkbox state
        /// </summary>
        private void UpdateControlsVisibility(DeviceRowControls controls)
        {
            bool showControls = controls.IncludeCheckBox?.Checked == true;
            var device = controls.Device;

            if (device.Type == DeviceType.TRV)
            {
                // TRV: temperature controls visible/invisible, ColorIndicator stays invisible as weight placeholder
                var visibility = showControls ? ViewStates.Visible : ViewStates.Invisible;
                if (controls.TemperatureIcon != null) controls.TemperatureIcon.Visibility = visibility;
                if (controls.TemperatureSeekBar != null) controls.TemperatureSeekBar.Visibility = visibility;
                if (controls.TemperatureValue != null) controls.TemperatureValue.Visibility = visibility;
                // ColorIndicator stays Invisible (set in ConfigureExtendedControls)
            }
            else if (device.SupportsBrightness && device.Category == "light")
            {
                // Light: brightness controls visible/invisible
                var visibility = showControls ? ViewStates.Visible : ViewStates.Invisible;
                if (controls.BrightnessIcon != null) controls.BrightnessIcon.Visibility = visibility;
                if (controls.BrightnessSeekBar != null) controls.BrightnessSeekBar.Visibility = visibility;
                if (controls.BrightnessValue != null) controls.BrightnessValue.Visibility = visibility;

                // Color indicator: RGB lights use Visible/Invisible, non-RGB stays Invisible
                if (device.Type is DeviceType.LightRGB or DeviceType.LightRGBW && controls.ColorIndicator != null)
                {
                    controls.ColorIndicator.Visibility = showControls ? ViewStates.Visible : ViewStates.Invisible;
                }
            }
            // Simple switches: all already set to Invisible in ConfigureExtendedControls - nothing to do
        }
        
        private void ShowColorPicker(DeviceRowControls controls)
        {
            try
            {
                var activity = _context as Android.App.Activity;
                if (activity is null)
                    return;

                var colorList = new AppSettingValues().GetLEDColorSelectionBoxList();
                var colorPicker = new SimpleSelectionBoxColor(
                    activity,
                    _context.GetString(Resource.String.SelectColor),
                    colorList,
                    controls.CurrentColor,
                    Android.Graphics.Color.Transparent,
                    AppLayout.AppModeValue.light,
                    smallItems: false,
                    showTitle: false,
                    showWhiteIntensity: false,
                    whiteIntensity: 0,
                    showForeBackSelection: false,
                    autoCloseOnSelection: true,
                    minBrightness: 0.35f,
                    maxBrightness: 1f
                );
                
                colorPicker.ColorSelected += (s, colorValues) =>
                {
                    controls.CurrentColor = colorValues.RGB;
                    controls.ColorIndicator?.SetColorFilter(controls.CurrentColor);
                    _isDirty = true;
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void WireUpEvents()
        {
            if (_dialog is null) return;
            
            try
            {
                // Close button - with save confirmation
                var closeButton = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonSwitchPresetClose);
                if (closeButton != null)
                {
                    closeButton.Click += OnCloseClick;
                }
                
                // Delete button
                var deleteButton = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonSwitchPresetDelete);
                if (deleteButton != null)
                {
                    deleteButton.Click += OnDeleteClick;
                }
                
                // Save button
                var saveButton = _dialog.FindViewById<Button>(Resource.Id.buttonSwitchPresetSave);
                if (saveButton != null)
                {
                    saveButton.Click += OnSaveClick;
                }
                
                // Track changes in name field
                if (_nameEditText != null)
                {
                    _nameEditText.TextChanged += (s, e) => _isDirty = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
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
                var activity = _context as Android.App.Activity;
                if (activity is null)
                    return;

                var dialogs = new Dialogs(activity);
                string? response = await dialogs.QuestionBox(
                    _context.Resources?.GetString(Resource.String.SwitchPresetTitle) ?? "Preset",
                    _context.Resources?.GetString(Resource.String.SaveChangesQuestion) ?? "Save changes?",
                    _context.Resources?.GetString(Resource.String.Save) ?? "Save",
                    _context.Resources?.GetString(Resource.String.Discard) ?? "Discard",
                    _context.Resources?.GetString(Resource.String.Cancel) ?? "Cancel");
                
                string saveText = _context.Resources?.GetString(Resource.String.Save) ?? "Save";
                string discardText = _context.Resources?.GetString(Resource.String.Discard) ?? "Discard";
                
                if (response == saveText)
                {
                    OnSaveClick(this, EventArgs.Empty);
                }
                else if (response == discardText)
                {
                    _isClosingConfirmed = true;
                    _dialog?.Dismiss();
                }
                // If Cancel or empty response, stay in dialog
            }
            else
            {
                _dialog?.Dismiss();
            }
        }
        
        private async void OnDeleteClick(object? sender, EventArgs e)
        {
            try
            {
                var activity = _context as Android.App.Activity;
                if (activity is null)
                    return;

                var dialogs = new Dialogs(activity);
                string? response = await dialogs.QuestionBox(
                    _context.GetString(Resource.String.Delete),
                    _context.GetString(Resource.String.SwitchPresetDeleteQuestion),
                    _context.GetString(Resource.String.Delete),
                    _context.GetString(Resource.String.Cancel));
                
                if (response == _context.GetString(Resource.String.Delete))
                {
                    PresetDeleted?.Invoke(this, _slotNumber);
                    _dialog?.Dismiss();
                    Toast.MakeText(_context, Resource.String.SwitchPresetDeleted, ToastLength.Short)?.Show();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void OnSaveClick(object? sender, EventArgs e)
        {
            try
            {
                _isSaving = true;
                
                // Validate name
                string name = _nameEditText?.Text?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(name))
                {
                    Toast.MakeText(_context, Resource.String.SwitchPresetNoName, ToastLength.Short)?.Show();
                    _isSaving = false;
                    return;
                }
                
                // Build device states
                var deviceStates = new List<SwitchPresetDeviceState>();
                foreach (var row in _deviceRows)
                {
                    if (row.IncludeCheckBox?.Checked != true) continue;
                    
                    var state = new SwitchPresetDeviceState
                    {
                        DeviceId = row.Device.ID,
                        IsIncluded = true,
                        PowerOn = row.PowerSwitch?.Checked ?? false
                    };
                    
                    // TRV temperature
                    if (row.Device.Type == DeviceType.TRV && row.TemperatureSeekBar != null)
                    {
                        state.TargetTemperature = row.TemperatureSeekBar.Progress;
                    }
                    
                    // Light brightness
                    if (row.Device.SupportsBrightness && row.Device.Category == "light" && row.BrightnessSeekBar != null)
                    {
                        // Convert 0-100% to 0-255
                        state.Brightness = (byte)(row.BrightnessSeekBar.Progress * 2.55f);
                    }
                    
                    // Light color
                    if (row.Device.Type is DeviceType.LightRGB or DeviceType.LightRGBW)
                    {
                        state.SetColor(row.CurrentColor);
                    }
                    
                    deviceStates.Add(state);
                }
                
                if (deviceStates.Count == 0)
                {
                    Toast.MakeText(_context, Resource.String.SwitchPresetNoDevices, ToastLength.Short)?.Show();
                    _isSaving = false;
                    return;
                }
                
                // Update preset
                _preset.Name = name;
                _preset.SlotNumber = _slotNumber;
                _preset.DeviceStates = deviceStates;
                
                PresetSaved?.Invoke(this, _preset);
                _isClosingConfirmed = true;
                _dialog?.Dismiss();
                    Toast.MakeText(_context, Resource.String.SwitchPresetSaved, ToastLength.Short)?.Show();
                }
                catch (Exception)
                {
                    _isSaving = false;
                }
        }
    }
}
