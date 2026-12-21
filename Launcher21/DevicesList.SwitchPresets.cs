using Android.OS;
using Android.Views;
using Launcher21.Models.Devices;
using Launcher21.Settings;
using Microsoft.Maui.Networking;

namespace Launcher21
{
    public partial class DevicesList
    {
        // Touch handlers for the 3 preset buttons with immediate long-press feedback
        private int _switchPresetTouchSlot;
        private bool _switchPresetLongPressTriggered;
        private Java.Lang.Runnable? _switchPresetLongPressRunnable;
        private const int LongClickThresholdMs = 500;

        /// <summary>
        /// Initializes the switch preset buttons with click and long-click handlers
        /// </summary>
        private void InitSwitchPresetButtons()
        {
            try
            {
                LoadSwitchPresets();
                
                // Bind touch handlers for visual feedback
                BindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset1, NeoButtonTouchEvent);
                BindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset2, NeoButtonTouchEvent);
                BindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset3, NeoButtonTouchEvent);
                
                // Bind touch handlers for click/longclick detection
                BindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset1, SwitchPreset1Touch);
                BindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset2, SwitchPreset2Touch);
                BindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset3, SwitchPreset3Touch);

                UpdateSwitchPresetButtonLabels();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        
        /// <summary>
        /// Detaches switch preset button handlers
        /// </summary>
        private void DetachSwitchPresetHandlers()
        {
            try
            {
                // Cancel any pending long press callback
                CancelSwitchPresetLongPress();
                
                // Unbind touch handlers
                UnbindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset1, SwitchPreset1Touch);
                UnbindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset2, SwitchPreset2Touch);
                UnbindTouch(Resource.Id.rectButtonDeviceControllerSwitchPreset3, SwitchPreset3Touch);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Loads switch presets from persistent storage
        /// </summary>
        private void LoadSwitchPresets()
        {
            try
            {
                string? wifiSSID = GetCurrentWifiSSID()
                    ?? Launcher21.Helpers.WifiHelper.GetCurrentSSID();

                // Fallback: use the last known SSID persisted by the polling engine.
                if (string.IsNullOrEmpty(wifiSSID))
                {
                    try { wifiSSID = new SimpleStorage("UserSettings").Get("LastOverviewSSID", string.Empty); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    if (string.IsNullOrEmpty(wifiSSID)) wifiSSID = null;
                }

                // Still nothing — cannot load without an SSID key.
                if (string.IsNullOrEmpty(wifiSSID)) return;

                string moduleId = myParentPage != null ? myParentPage.ModuleID.ToString() : "default";

                _switchPresetContainer = SwitchPresetStorage.Load(wifiSSID, _viewType, moduleId);

                // Clean up orphaned devices only when the device pool is already populated.
                // If called before devices are loaded, all states would be wrongly removed.
                if (_switchPresetContainer != null && DataPoolDevices.Devices.Count > 0)
                {
                    var validDeviceIds = DataPoolDevices.Devices.Select(d => d.ID);
                    SwitchPresetStorage.CleanupOrphanedDevices(_switchPresetContainer, validDeviceIds);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Gets the current WiFi SSID
        /// </summary>
        private string? GetCurrentWifiSSID()
        {
            try
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
                {
                    var connectivityManager = (Android.Net.ConnectivityManager?)Activity?.GetSystemService(Android.Content.Context.ConnectivityService);
                    var networkCapabilities = connectivityManager?.GetNetworkCapabilities(connectivityManager.ActiveNetwork);
                    var wifiInfo = (Android.Net.Wifi.WifiInfo?)networkCapabilities?.TransportInfo;
                    var ssid = wifiInfo?.SSID?.Replace("\"", "")?.Trim();
                    return !string.IsNullOrEmpty(ssid) && ssid != "<unknown ssid>" ? ssid : null;
                }
                else
                {
#pragma warning disable CA1422
                    var wifiManager = (Android.Net.Wifi.WifiManager?)Activity?.GetSystemService(Android.Content.Context.WifiService);
                    var ssid = wifiManager?.ConnectionInfo?.SSID?.Replace("\"", "")?.Trim();
                    return !string.IsNullOrEmpty(ssid) && ssid != "<unknown ssid>" ? ssid : null;
#pragma warning restore CA1422
                }
            }
            catch { return null; }
        }
        
        /// <summary>
        /// Handler for Connectivity.ConnectivityChanged event.
        /// Triggers a status check when network state changes.
        /// </summary>
        private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
        {
            if (!VisibleToUser) return;

            Task.Run(async () =>
            {
                await Task.Delay(1500); // Wait for connection to stabilize
                if (VisibleToUser)
                {
                    CheckDevicesStatus();
                }
            });
        }
        
        /// <summary>
        /// Handler for DataPoolDevices.NetworkChanged event.
        /// Triggers a full data reload when SSID changes.
        /// </summary>
        private void OnNetworkChanged(object? sender, string? newSSID)
        {
            // Always reload presets on SSID change, even if not visible,
            // so they are ready when the fragment becomes visible.
            if (!string.IsNullOrEmpty(newSSID))
            {
                SwitchPresetStorage.ClearCache();
                Activity?.RunOnUiThread(() =>
                {
                    try { LoadSwitchPresets(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }

            if (!VisibleToUser) return;

            Activity?.RunOnUiThread(() =>
            {
                try
                {
                    // Full data reload for new network context (uses DiffUtil internally)
                    InitData(forceReload: true);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        
        /// <summary>
        /// Handler for DeviceLocations.ActiveLocationChanged.
        /// Presets are stored per location, so the container must be reloaded.
        /// </summary>
        private void OnActiveLocationChanged(object? sender, string locationId)
        {
            _switchPresetContainer = null;
            Activity?.RunOnUiThread(() =>
            {
                try
                {
                    LoadSwitchPresets();
                    UpdateSwitchPresetButtonLabels();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        /// <summary>
        /// Updates the button labels based on preset names
        /// </summary>
        private void UpdateSwitchPresetButtonLabels()
        {
            try
            {
                if (_switchPresetContainer == null) return;
                
                UpdatePresetButtonLabel(Resource.Id.textViewDeviceControllerSwitchPreset1, 1);
                UpdatePresetButtonLabel(Resource.Id.textViewDeviceControllerSwitchPreset2, 2);
                UpdatePresetButtonLabel(Resource.Id.textViewDeviceControllerSwitchPreset3, 3);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void UpdatePresetButtonLabel(int textViewId, int slotNumber)
        {
            var textView = myView?.FindViewById<TextView>(textViewId);
            if (textView == null) return;
            
            var preset = _switchPresetContainer?.GetPreset(slotNumber);
            textView.Text = preset?.IsDefined == true ? preset.Name : slotNumber.ToString();
        }
        
        private void SwitchPreset1Touch(object? sender, View.TouchEventArgs e) => HandleSwitchPresetTouch(1, e);
        private void SwitchPreset2Touch(object? sender, View.TouchEventArgs e) => HandleSwitchPresetTouch(2, e);
        private void SwitchPreset3Touch(object? sender, View.TouchEventArgs e) => HandleSwitchPresetTouch(3, e);
        
        private void HandleSwitchPresetTouch(int slotNumber, View.TouchEventArgs args)
        {
            try
            {
                switch (args.Event?.Action)
                {
                    case MotionEventActions.Down:
                        _switchPresetTouchSlot = slotNumber;
                        _switchPresetLongPressTriggered = false;
                        
                        // Cancel any pending long press
                        CancelSwitchPresetLongPress();
                        
                        // Schedule long press callback - fires WHILE user is still pressing
                        _switchPresetLongPressRunnable = new Java.Lang.Runnable(() =>
                        {
                            if (_switchPresetTouchSlot == slotNumber && !_switchPresetLongPressTriggered)
                            {
                                _switchPresetLongPressTriggered = true;
                                
                                // Haptic feedback
                                Activity?.Window?.DecorView?.PerformHapticFeedback(Android.Views.FeedbackConstants.LongPress);
                                
                                HandleSwitchPresetLongClick(slotNumber);
                            }
                        });
                        _mainHandler?.PostDelayed(_switchPresetLongPressRunnable, LongClickThresholdMs);
                        
                        args.Handled = false; // Allow NeoButtonTouchEvent to handle visual feedback
                        break;
                        
                    case MotionEventActions.Up:
                        CancelSwitchPresetLongPress();
                        
                        if (_switchPresetTouchSlot == slotNumber && !_switchPresetLongPressTriggered)
                        {
                            // Normal click - apply or open editor if not defined
                            HandleSwitchPresetClick(slotNumber);
                        }
                        
                        _switchPresetTouchSlot = 0;
                        args.Handled = true;
                        break;
                        
                    case MotionEventActions.Cancel:
                    case MotionEventActions.Outside:
                        CancelSwitchPresetLongPress();
                        _switchPresetTouchSlot = 0;
                        args.Handled = false;
                        break;
                        
                    case MotionEventActions.Move:
                        // Check if finger moved too far (optional: cancel long press)
                        args.Handled = false;
                        break;
                        
                    default:
                        args.Handled = false;
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void CancelSwitchPresetLongPress()
        {
            if (_switchPresetLongPressRunnable != null)
            {
                _mainHandler?.RemoveCallbacks(_switchPresetLongPressRunnable);
                _switchPresetLongPressRunnable = null;
            }
        }
        
        /// <summary>
        /// Handles click on a preset button - applies preset or opens editor if not defined
        /// </summary>
        private void HandleSwitchPresetClick(int slotNumber)
        {
            try
            {
                var preset = _switchPresetContainer?.GetPreset(slotNumber);

                if (preset?.IsDefined != true)
                {
                    // Preset not defined - open editor
                    // If a group filter is active, pre-select all devices of that group
                    OpenSwitchPresetEditor(slotNumber, GetGroupPreselectedIds());
                }
                else
                {
                    // Apply preset
                    ApplySwitchPreset(preset);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Handles long-click on a preset button - opens editor
        /// </summary>
        private void HandleSwitchPresetLongClick(int slotNumber)
        {
            try
            {
                // If a group filter is active, pre-select all devices of that group
                OpenSwitchPresetEditor(slotNumber, GetGroupPreselectedIds());
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Returns IDs of all visible devices when a group filter is active, otherwise null.
        /// </summary>
        private List<string>? GetGroupPreselectedIds()
        {
            if (string.IsNullOrEmpty(GroupFilter))
                return null;
            var ids = myDataAdapter?.GetPageDevices()
                .Select(d => d.ID)
                .ToList();
            return ids is { Count: > 0 } ? ids : null;
        }
        
        /// <summary>
        /// Opens the switch preset editor dialog
        /// </summary>
        private void OpenSwitchPresetEditor(int slotNumber, IEnumerable<string>? preselectedIds = null)
        {
            try
            {
                if (Activity == null) return;
                if (_isDialogOpen) return;

                // Get ALL switchable devices across all groups/lists
                var devices = DataPoolDevices.Devices
                    .Where(d => d.Category != "sensor")
                    .OrderBy(d => d.Group)
                    .ThenBy(d => d.Label)
                    .ToList();

                if (devices.Count == 0)
                {
                    Toast.MakeText(Activity, Resource.String.SwitchPresetNoDevices, ToastLength.Short)?.Show();
                    return;
                }

                var preset = _switchPresetContainer?.GetPreset(slotNumber);
                // Use explicitly passed IDs (e.g. from group popup selection),
                // fall back to currently selected devices in the active list view.
                // Treat empty collections as null so the dialog defaults to "select all".
                var selectedIds = preselectedIds?.ToList() is { Count: > 0 } ids
                    ? ids
                    : myDataAdapter?.GetDevices()
                        .Where(d => d.IsSelected)
                        .Select(d => d.ID)
                        .ToList() is { Count: > 0 } fallback ? fallback : null;
                var dialog = new SwitchPresetDialog(Activity, slotNumber, preset, devices, selectedIds);

                _isDialogOpen = true;
                dialog.Closed += (s, e) => _isDialogOpen = false;

                dialog.PresetSaved += (s, savedPreset) =>
                {
                    try
                    {
                        if (_switchPresetContainer != null)
                        {
                            _switchPresetContainer.SetPreset(slotNumber, savedPreset);
                            SwitchPresetStorage.Save(_switchPresetContainer);
                            UpdateSwitchPresetButtonLabels();
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                };

                dialog.PresetDeleted += (s, slot) =>
                {
                    try
                    {
                        if (_switchPresetContainer != null)
                        {
                            SwitchPresetStorage.DeletePreset(_switchPresetContainer, slot);
                            UpdateSwitchPresetButtonLabels();
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                };

                dialog.ShowDialog();
            }
            catch (Exception) { _isDialogOpen = false; }
        }
        
        /// <summary>
        /// Applies a switch preset - sends commands to all configured devices
        /// </summary>
        private void ApplySwitchPreset(SwitchPreset preset)
        {
            try
            {
                if (preset?.DeviceStates == null || preset.DeviceStates.Count == 0) return;
                
                int appliedCount = 0;

                // Use the global device pool so presets work across all views/groups
                var allDevices = DataPoolDevices.Devices;

                foreach (var deviceState in preset.DeviceStates.Where(ds => ds.IsIncluded))
                {
                    var device = allDevices.FirstOrDefault(d => d.ID == deviceState.DeviceId);
                    if (device == null) continue;

                    // Apply power state
                    if (deviceState.PowerOn != device.On)
                    {
                        DataPoolDevices.SetPower(device.ID, deviceState.PowerOn);
                    }

                    // Only apply brightness/color/temperature when the device should be on
                    if (deviceState.PowerOn)
                    {
                        // Apply brightness (for lights)
                        if (deviceState.Brightness.HasValue && device.SupportsBrightness && device.Category == "light")
                        {
                            DataPoolDevices.SetBrightness(device.ID, deviceState.Brightness.Value);
                        }

                        // Apply temperature (for TRVs)
                        if (deviceState.TargetTemperature.HasValue && device.Type == DeviceType.TRV)
                        {
                            DataPoolDevices.SetTargetTemperature(device.ID, deviceState.TargetTemperature.Value);
                        }

                        // Apply color (for RGB lights)
                        if (deviceState.Color.HasValue && device.IsColorLight)
                        {
                            var colorRGBW = new ColorRGBW(deviceState.Color.Value, 0, null, -1);
                            DataPoolDevices.SetColor(device.ID, colorRGBW);
                        }
                    }

                    appliedCount++;
                }
                
                if (appliedCount > 0)
                {
                    Toast.MakeText(Activity, Resource.String.SwitchPresetApplied, ToastLength.Short)?.Show();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
