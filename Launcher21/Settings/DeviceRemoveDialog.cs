using Android.Content;
using Android.Views;
using Android.Widget;
using AndroidX.ConstraintLayout.Widget;
using Launcher21.Helpers;
using Launcher21.Models;
using Launcher21.Models.Devices;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static Launcher21.AppDimension;

namespace Launcher21.Settings
{
    /// <summary>
    /// Dialog for removing devices with WiFi-based filtering options.
    /// Matches the visual style of DeviceDiscoveryDialog for consistency.
    /// </summary>
    public class DeviceRemoveDialog
    {
        public event EventHandler? Closed;
        public event EventHandler<int>? DevicesRemoved;

        private readonly Context _context;
        private Android.App.Dialog? _dialog;

        public DeviceRemoveDialog(Context context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public void ShowDialog()
        {
            try
            {
                // Pause polling while dialog is open
                DataPoolDevices.PausePolling();
                DataPoolDevices.StopDiscovery();
                
                _dialog = new Android.App.Dialog(_context);
                _dialog.SetContentView(Resource.Layout.DevicesRemoveDialog);
                AppLayout.SetPopUpLayout(_dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.SmallSquare : PopUpDialogSize.Small);
                _dialog.DismissEvent += OnDialogDismiss;
                _dialog.Show();

                InitializeControls();
                WireUpEvents();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitializeControls()
        {
            if (_dialog is null) return;

            try
            {
                // Apply AppLayout styling
                var layout = _dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainDeviceRemove);
                if (layout is not null)
                    AppLayout.AppLayoutApply(layout);

                // Set header background color
                var header = _dialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutDeviceRemoveHeader);
                if (header is not null && AppLayout.AppStyle is not null)
                    header.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void WireUpEvents()
        {
            if (_dialog is null) return;

            try
            {
                // Close button
                var closeButton = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceRemoveClose);
                if (closeButton is not null)
                {
                    closeButton.Click += (s, e) => _dialog?.Dismiss();
                }

                // Remove buttons
                var btnAllInWifi = _dialog.FindViewById<Button>(Resource.Id.buttonRemoveAllInWifi);
                var btnAllOutsideWifi = _dialog.FindViewById<Button>(Resource.Id.buttonRemoveAllOutsideWifi);
                var btnAll = _dialog.FindViewById<Button>(Resource.Id.buttonRemoveAll);

                if (btnAllInWifi is not null)
                {
                    btnAllInWifi.Click += async (s, e) => await RemoveDevicesAsync(RemoveOption.AllInCurrentWifi);
                }

                if (btnAllOutsideWifi is not null)
                {
                    btnAllOutsideWifi.Click += async (s, e) => await RemoveDevicesAsync(RemoveOption.AllOutsideCurrentWifi);
                }

                if (btnAll is not null)
                {
                    btnAll.Click += async (s, e) => await RemoveDevicesAsync(RemoveOption.All);
                }
                
                // ? NEW: Remove devices with invalid/unknown SSID from persistence
                var btnInvalidSSID = _dialog.FindViewById<Button>(Resource.Id.buttonRemoveInvalidSSID);
                if (btnInvalidSSID is not null)
                {
                    btnInvalidSSID.Click += async (s, e) => await RemoveDevicesWithInvalidSSIDAsync();

                    // Load count asynchronously and update button text
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var allSaved = await DataPoolDevices.GetAllSavedDevicesAsync();
                            int count = allSaved.Count(d => string.IsNullOrEmpty(d.WifiSSID) || d.WifiSSID == "<unknown ssid>");
                            if (_context is Android.App.Activity activity)
                            {
                                activity.RunOnUiThread(() =>
                                {
                                    var btn = _dialog?.FindViewById<Button>(Resource.Id.buttonRemoveInvalidSSID);
                                    if (btn is not null)
                                        btn.Text = $"{btn.Text} ({count})";
                                });
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private enum RemoveOption
        {
            AllInCurrentWifi,
            AllOutsideCurrentWifi,
            All
        }
        
        /// <summary>
        /// Removes devices with invalid/missing SSID directly from persistence.
        /// These devices are not loaded into memory because they don't match any valid SSID.
        /// </summary>
        private async Task RemoveDevicesWithInvalidSSIDAsync()
        {
            try
            {
                // Load all saved devices from persistence
                var allSavedDevices = await DataPoolDevices.GetAllSavedDevicesAsync();
                
                // Find devices with invalid SSID (null, empty, or "<unknown ssid>")
                var invalidDevices = allSavedDevices
                    .Where(d => string.IsNullOrEmpty(d.WifiSSID) || d.WifiSSID == "<unknown ssid>")
                    .ToList();

                if (invalidDevices.Count == 0)
                {
                    ShowToast(Str(Resource.String.RemoveNoDevicesWithoutSsid));
                    return;
                }

                // Build device list for confirmation (max 10 entries)
                var deviceLines = invalidDevices
                    .Take(10)
                    .Select(d => $"• {(string.IsNullOrEmpty(d.Label) ? d.Identifier : d.Label)}  {d.NetworkAddress}")
                    .ToList();
                if (invalidDevices.Count > 10)
                    deviceLines.Add(Str(Resource.String.RemoveMoreDevices, invalidDevices.Count - 10));

                // Confirm deletion
                var dialogs = new Dialogs(_context);
                string title = _context.Resources?.GetString(Resource.String.DeviceRemove) ?? "Geräte entfernen";
                string message = Str(Resource.String.RemoveConfirmInvalidSsid, invalidDevices.Count, string.Join("\n", deviceLines));
                string yes = _context.Resources?.GetString(Resource.String.Yes) ?? "Ja";
                string no = _context.Resources?.GetString(Resource.String.No) ?? "Nein";

                string? response = await dialogs.QuestionBox(title, message, yes, no);

                if (response is null || !response.Equals(yes, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                
                // ? FIX: Allow dialog to close before starting deletion
                await Task.Delay(100);
                
                
                // ? FIX: Use batch delete
                ShowToast(Str(Resource.String.RemoveInProgress));
                
                int removedCount = await Task.Run(() =>
                {
                    var deviceIds = invalidDevices.Select(d => d.Identifier).ToList();
                    return DataPoolDevices.RemoveDevicesBatch(deviceIds);
                });
                
                
                // Force save with timeout
                try
                {
                    var saveTask = DataPoolDevices.ForceSave();
                    if (await Task.WhenAny(saveTask, Task.Delay(5000)) == saveTask)
                    {
                        await saveTask;
                    }
                    else
                    {
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                
                // Show result
                ShowToast(Str(Resource.String.RemoveInvalidSsidDone, removedCount));
                
                // Raise event and close dialog on UI thread
                DevicesRemoved?.Invoke(this, removedCount);
                if (_context is Android.App.Activity activity)
                {
                    activity.RunOnUiThread(() => 
                    {
                        _dialog?.Dismiss();
                    });
                }
                else
                {
                    _dialog?.Dismiss();
                }
            }
            catch (Exception)
            {
                ShowToast(_context.Resources?.GetString(Resource.String.ErrorOccurred) ?? Str(Resource.String.RemoveError));
            }
        }

        private async Task RemoveDevicesAsync(RemoveOption option)
        {
            try
            {
                string? currentSSID = GetCurrentSSID();
                List<DeviceItem> devicesToRemove;

                // ? FIX: Use GetDevices() instead of locking the property (which returns a copy)
                var allDevices = DataPoolDevices.GetDevices();

                switch (option)
                {
                    case RemoveOption.AllInCurrentWifi:
                        if (string.IsNullOrEmpty(currentSSID))
                        {
                            ShowToast(Str(Resource.String.RemoveNoWifiConnection));
                            return;
                        }
                        devicesToRemove = allDevices
                            .Where(d => string.Equals(d.WifiSSID, currentSSID, StringComparison.OrdinalIgnoreCase))
                            .ToList();
                        break;

                    case RemoveOption.AllOutsideCurrentWifi:
                        if (string.IsNullOrEmpty(currentSSID))
                        {
                            ShowToast(Str(Resource.String.RemoveNoWifiConnection));
                            return;
                        }
                        devicesToRemove = allDevices
                            .Where(d => !string.Equals(d.WifiSSID, currentSSID, StringComparison.OrdinalIgnoreCase))
                            .ToList();
                        break;

                    case RemoveOption.All:
                    default:
                        devicesToRemove = allDevices.ToList();
                        break;
                }

                if (devicesToRemove.Count == 0)
                {
                    ShowToast(_context.Resources?.GetString(Resource.String.NoDevicesToRemove) ?? "Keine Geräte zum Entfernen gefunden");
                    return;
                }

                // ? NEW: Ask for confirmation before deleting
                var dialogs = new Dialogs(_context);
                string title = _context.Resources?.GetString(Resource.String.DeviceRemove) ?? "Geräte entfernen";
                string message = option switch
                {
                    RemoveOption.AllInCurrentWifi => Str(Resource.String.RemoveConfirmInWifi, devicesToRemove.Count, currentSSID ?? string.Empty),
                    RemoveOption.AllOutsideCurrentWifi => Str(Resource.String.RemoveConfirmOutsideWifi, devicesToRemove.Count),
                    RemoveOption.All => Str(Resource.String.RemoveConfirmAll, devicesToRemove.Count),
                    _ => Str(Resource.String.RemoveConfirmGeneric, devicesToRemove.Count)
                };
                string yes = _context.Resources?.GetString(Resource.String.Yes) ?? "Ja";
                string no = _context.Resources?.GetString(Resource.String.No) ?? "Nein";

                string? response = await dialogs.QuestionBox(title, message, yes, no);

                if (response is null || !response.Equals(yes, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                // ? FIX: Allow dialog to close before starting deletion
                await Task.Delay(100); // Give dialog time to dismiss
                
                
                // ? FIX: Use batch delete for efficiency - no event storm
                ShowToast(Str(Resource.String.RemoveInProgress));
                
                // Run deletion on background thread using new batch method
                int actualRemoved = 0;
                try
                {
                    actualRemoved = await Task.Run(() =>
                    {
                        var deviceIds = devicesToRemove.Select(d => d.ID).ToList();
                        return DataPoolDevices.RemoveDevicesBatch(deviceIds);
                    });
                    
                }
                catch (Exception)
                {
                    throw;
                }

                // Force save with timeout to prevent hanging
                try
                {
                    var saveTask = DataPoolDevices.ForceSave();
                    if (await Task.WhenAny(saveTask, Task.Delay(5000)) == saveTask)
                    {
                        // Save completed within timeout
                        await saveTask; // Propagate any exceptions
                    }
                    else
                    {
                        // Timeout - but don't block the UI
                    }
                }
                catch (Exception)
                {
                    // Don't throw - show dialog anyway
                }

                // Show result on UI thread
                ShowToast(Str(Resource.String.RemoveDone, actualRemoved));
                
                // Raise event and close dialog on UI thread
                DevicesRemoved?.Invoke(this, actualRemoved);
                
                // ? FIX: Ensure dialog is dismissed on UI thread
                if (_context is Android.App.Activity activity)
                {
                    activity.RunOnUiThread(() => 
                    {
                        _dialog?.Dismiss();
                    });
                }
                else
                {
                    _dialog?.Dismiss();
                }
            }
            catch (Exception)
            {
                ShowToast(_context.Resources?.GetString(Resource.String.ErrorOccurred) ?? Str(Resource.String.RemoveError));
            }
        }

        private static string? GetCurrentSSID() => WifiHelper.GetCurrentSSID();

        private void ShowToast(string message)
        {
            Toast.MakeText(_context, message, ToastLength.Short)?.Show();
        }

        private string Str(int resId, params object[] args)
        {
            string text = _context.Resources?.GetString(resId) ?? string.Empty;
            return args.Length > 0 ? string.Format(text, args) : text;
        }

        private void OnDialogDismiss(object? sender, EventArgs e)
        {
            try
            {
                // Resume polling when dialog closes
                DataPoolDevices.ResumePolling();
                Closed?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
