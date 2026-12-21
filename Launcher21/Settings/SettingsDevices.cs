using Android.Content;
using Launcher21.Models.Devices;
using Android.OS;
using Android.Transitions;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using static Launcher21.AppDimension;

namespace Launcher21
{
    public class DevicesSettingsDialog
    {
        public event EventHandler<SettingResult>? Closed;
        public event EventHandler<int>? RemoveRequest;

        private SimpleStorage mySettings = null!;
        private int myModuleID;
        private Android.App.Dialog popupDialog = null!;
        private bool isDirty = false;
        private bool _isDiscoveryDialogOpen = false;
        private Context myContext = null!;


        public DevicesSettingsDialog(Context context, int moduleID)
        {
            try
            {
                myContext = context;
                myModuleID = moduleID;
                mySettings = new SimpleStorage("SettingsDevices" + myModuleID);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public void ShowDialog()
        {
            try
            {
                // ? NEW: Pause polling while dialog is open
                global::Launcher21.Models.Devices.DataPoolDevices.PausePolling();
                
                popupDialog = new Android.App.Dialog(myContext);
                popupDialog.SetContentView(Resource.Layout.SettingsDevices);
                AppLayout.SetPopUpLayout(popupDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
                popupDialog.DismissEvent += delegate 
                { 
                    // ? NEW: Resume polling when dialog is closed
                    global::Launcher21.Models.Devices.DataPoolDevices.ResumePolling();
                    Closed?.Invoke(this, new SettingResult(myModuleID, isDirty)); 
                };
                popupDialog.Show();

                AppLayout.AppLayoutApply(popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainSettingsDevices)!);

                popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsDevicesHeader)?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);



                if (popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsDevicesClose) is { } closeBtn) closeBtn.Click += delegate { popupDialog.Dismiss(); };
                if (popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsDevicesRemove) is { } removeBtn) removeBtn.Click += RemoveClick;

                // ? NEW: Wire up manage devices button (replaces old "show all saved devices")
                if (popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsManageDevices) is { } manageBtn) manageBtn.Click += ButtonShowAllSavedDevicesClick;
                if (popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsManageLocations) is { } locBtn) locBtn.Click += (_, _) => _ = Launcher21.Settings.LocationManagement.ShowAsync(myContext);

                if (popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsManagePresets) is { } presetsBtn) presetsBtn.Click += (_, _) => { Launcher21.Settings.PresetManagement.Show(myContext); isDirty = true; };
                if (popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsManageConnections) is { } connsBtn) connsBtn.Click += (_, _) => Launcher21.Settings.ConnectionManagement.Show(myContext);

                if (popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsManageGroups) is { } groupsBtn) groupsBtn.Click += (_, _) => { Launcher21.Settings.GroupManagement.Show(myContext); isDirty = true; };



                InitTabOrder();
                InitTabMode();
                InitSharedDisplaySettings();
                InitGrouping();
                InitTRVTemperatureSettings();
                popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsDialogFooterClose)?.Click += (_, _) => popupDialog.Dismiss();
                popupDialog.FindViewById<Button>(Resource.Id.buttonDevicesRestoreDefaults)?.Click += DevicesRestoreDefaultsClick;
                popupDialog.FindViewById<Button>(Resource.Id.buttonDevicesRestoreDefaults)?.Click += SettingsFeedback.DefaultsRestored;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OpenLink(string url)
        {
            try
            {
                var uri = Android.Net.Uri.Parse(url);
                var intent = new Intent(Intent.ActionView, uri);
                myContext.StartActivity(intent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void RemoveClick(object? sender, EventArgs args)
        {
            try
            {
                Dialogs myDialogs = new Dialogs(myContext);
                string? myResponse = await myDialogs.QuestionBox(myContext.Resources?.GetString(Resource.String.SettingsModule) ?? "", myContext.Resources?.GetString(Resource.String.ModuleRemoveQuestion) ?? "", myContext.Resources?.GetString(Resource.String.Yes) ?? "", myContext.Resources?.GetString(Resource.String.No) ?? "");

                if (myResponse?.Equals(Android.App.Application.Context.Resources?.GetString(Resource.String.Yes), StringComparison.OrdinalIgnoreCase) == true)
                {
                    RemoveRequest?.Invoke(this, myModuleID);
                    popupDialog.Dismiss();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Toggles a collapsible settings section and rotates its collapse button
        /// </summary>
        private void ToggleSection(int expandableId, int collapseButtonId)
        {
            try
            {
                LinearLayout collapseView = popupDialog.FindViewById<LinearLayout>(expandableId)!;
                bool collapse = collapseView.Visibility == ViewStates.Visible;
                TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                collapseView.Visibility = collapse ? ViewStates.Gone : ViewStates.Visible;
                popupDialog.FindViewById<ImageButton>(collapseButtonId)?.Animate()?.Rotation(collapse ? 180f : 0f)?.SetDuration(500)?.Start();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitTabMode()
        {
            if (popupDialog.FindViewById<RadioGroup>(Resource.Id.radioGroupDevicesTabMode) is not { } group) return;
            group.Check(mySettings.Get("DevicesTabMode", 0) == 1 ? Resource.Id.radioDevicesTabModeRooms : Resource.Id.radioDevicesTabModeCategories);
            group.CheckedChange -= TabModeChanged;
            group.CheckedChange += TabModeChanged;
            UpdateTabModeSections(mySettings.Get("DevicesTabMode", 0) == 1);
        }

        private void InitGrouping()
        {
            if (popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxDevicesShowGroups) is not { } check) return;
            check.CheckedChange -= ShowGroupsChanged;
            check.Checked = DevicesGroupingSettings.GetAll(mySettings);
            check.CheckedChange += ShowGroupsChanged;
        }

        private void ShowGroupsChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            DevicesGroupingSettings.SetAll(mySettings, e.IsChecked);
            isDirty = true;
        }

        // Sort and card size are set once for all sections; values are still stored per section
        // (Devices{Key}Sort / Devices{Key}CardsItemSize) so they can be separated again later.
        private static readonly string[] SharedDisplayKeys = { "Lights", "Switches", "Sensors", "Climate", "Rooms" };

        private void InitSharedDisplaySettings()
        {
            try
            {
                if (popupDialog.FindViewById<RadioGroup>(Resource.Id.radioGroupDevicesSort) is { } sortGroup)
                {
                    sortGroup.CheckedChange -= SharedSortChanged;
                    sortGroup.Check(mySettings.Get("DevicesLightsSort", 0) == 0 ? Resource.Id.radioDevicesSortAlphabetical : Resource.Id.radioDevicesSortUser);
                    sortGroup.CheckedChange += SharedSortChanged;
                }

                int size = Math.Clamp(mySettings.Get("DevicesLightsCardsItemSize", 5), 4, 6);
                if (popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarDevicesItems) is { } seekBar)
                {
                    seekBar.ProgressChanged -= SharedItemSizeChanged;
                    seekBar.Progress = size;
                    seekBar.ProgressChanged += SharedItemSizeChanged;
                }
                if (popupDialog.FindViewById<TextView>(Resource.Id.textViewDevicesItems) is { } sizeText) sizeText.Text = GetSizeLabel(size);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SharedSortChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
        {
            int sort = e.CheckedId == Resource.Id.radioDevicesSortAlphabetical ? 0 : 2; // 2 = user defined
            foreach (string key in SharedDisplayKeys)
                mySettings.Put($"Devices{key}Sort", sort);
            isDirty = true;
        }

        private void SharedItemSizeChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
        {
            foreach (string key in SharedDisplayKeys)
                mySettings.Put($"Devices{key}CardsItemSize", e.Progress);
            if (popupDialog.FindViewById<TextView>(Resource.Id.textViewDevicesItems) is { } sizeText) sizeText.Text = GetSizeLabel(e.Progress);
            isDirty = true;
        }

        private void TabModeChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
        {
            bool rooms = e.CheckedId == Resource.Id.radioDevicesTabModeRooms;
            mySettings.Put("DevicesTabMode", rooms ? 1 : 0);
            UpdateTabModeSections(rooms);
            isDirty = true;
        }

        private void UpdateTabModeSections(bool rooms)
        {
            if (popupDialog.FindViewById<TextView>(Resource.Id.textViewDevicesTabOrderHeader) is { } header)
                header.SetText(rooms ? Resource.String.SettingsDevicesCategoryOrder : Resource.String.SettingsTabsAndOrder);
        }

        private void InitTabOrder()
        {
            if (popupDialog.FindViewById<RecyclerView>(Resource.Id.recyclerViewDevicesTabOrder) is not { } list) return;
            var adapter = new DevicesTabOrderAdapter(mySettings, () => isDirty = true);
            list.SetLayoutManager(new LinearLayoutManager(myContext));
            list.SetAdapter(adapter);
            adapter.Attach(list);
        }

        private async void ButtonDeleteHueSceneClick(object? sender, EventArgs e)
        {
            try
            {
                var scenes = await global::Launcher21.Models.Devices.DataPoolDevices.GetHueScenesGroupedAsync();

                if (scenes.Count == 0)
                {
                    Android.Widget.Toast.MakeText(
                        myContext,
                        myContext.Resources?.GetString(Resource.String.HueNoScenes) ?? "No Hue scenes found.",
                        Android.Widget.ToastLength.Short)?.Show();
                    return;
                }

                var items = new List<SimpleSelectionBoxItem>();
                int idx = 1;
                foreach (var (name, groupLabels) in scenes)
                {
                    string subTitle = groupLabels.Count > 0
                        ? $"({string.Join(", ", groupLabels)})"
                        : "";
                    items.Add(new SimpleSelectionBoxItem(idx++, name, name, false, null, subTitle));
                }

                var selectionBox = new SimpleSelectionBox(
                    myContext,
                    myContext.Resources?.GetString(Resource.String.HueDeleteSceneTitle) ?? "Delete scene",
                    items);

                selectionBox.ItemSelected += async (_, item) =>
                {
                    if (string.IsNullOrEmpty(item.Key)) return;
                    await global::Launcher21.Models.Devices.DataPoolDevices.DeleteHueSceneByNameAsync(item.Key);
                    string msg = string.Format(
                        myContext.Resources?.GetString(Resource.String.HueDeleteSceneSuccess) ?? "Scene \"{0}\" deleted.",
                        item.Key);
                    Android.Widget.Toast.MakeText(myContext, msg, Android.Widget.ToastLength.Short)?.Show();
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        
        /// <summary>
        /// Shows a dialog with all saved devices, sorted by SSID, Name, IP
        /// </summary>
        private async void ButtonShowAllSavedDevicesClick(object? sender, EventArgs e)
        {
            try
            {
                // Load all saved devices
                var savedDevices = await global::Launcher21.Models.Devices.DataPoolDevices.GetAllSavedDevicesAsync();

                // Sort by Standort
                savedDevices = savedDevices
                    .OrderBy(d => DeviceLocations.NormalizeId(d.LocationId) == DeviceLocations.HomeId ? 0 : 1)
                    .ThenBy(d => DeviceLocations.GetName(d.LocationId))
                    .ThenBy(d => d.Label ?? "")
                    .ThenBy(d => d.NetworkAddress ?? "")
                    .ToList();
                
                // Show dialog with device list
                ShowSavedDevicesDialog(savedDevices);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Shows a scrollable dialog with all saved devices
        /// </summary>
        private void ShowSavedDevicesDialog(List<Launcher21.Models.Devices.DeviceInfo> devices)
        {
            try
            {
                var dialog = new Android.App.Dialog(myContext);
                dialog.SetContentView(Resource.Layout.DevicesSavedDialog);
                AppLayout.SetPopUpLayout(dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
                
                // Apply AppLayout styling
                var mainLayout = dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainDevicesSaved);
                if (mainLayout != null)
                {
                    AppLayout.AppLayoutApply(mainLayout);
                }

                // Set header background color
                var headerLayout = dialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutDevicesSavedHeader);
                if (headerLayout is not null && AppLayout.AppStyle is not null)
                    headerLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
                
                // Close button in header
                var closeButton = dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDevicesSavedClose);
                if (closeButton != null)
                {
                    closeButton.Click += (s, e) => dialog.Dismiss();
                }
                
                // Device count info
                var countText = dialog.FindViewById<TextView>(Resource.Id.textViewDevicesSavedCount);
                if (countText != null)
                {
                    // Count devices per SSID
                    var ssidGroups = devices.GroupBy(d => DeviceLocations.NormalizeId(d.LocationId)).ToList();
                    countText.Text = string.Format(myContext.Resources?.GetString(Resource.String.DeviceCountInNetworks) ?? "{0} device(s) in {1} location(s)", devices.Count, ssidGroups.Count);
                }
                
                // Get device list container (needed for delete all button)
                var deviceListLayout = dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutDevicesList);

                if (dialog.FindViewById<Button>(Resource.Id.buttonDevicesSavedAdd) is { } addButton)
                {
                    addButton.Visibility = ViewStates.Visible;
                    addButton.Click += (s, e) =>
                    {
                        dialog.Dismiss();
                        ButtonDevicesSearchClick(s, e);
                    };
                }
                
                // Delete all button in header
                if (dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDevicesSavedRefresh) is { } refreshButton)
                {
                    refreshButton.Visibility = ViewStates.Visible;
                    refreshButton.Click += async (s, e) =>
                    {
                        refreshButton.Enabled = false;
                        dialog.Dismiss();
                        try
                        {
                            var res = myContext.Resources;
                            IReadOnlyList<global::Launcher21.Models.Devices.DiscoveryCandidate> candidates = [];
                            using (new Dialogs(myContext).BusyBox(res?.GetString(Resource.String.SavedDevicesTitle) ?? "", res?.GetString(Resource.String.DevicesRefreshing) ?? ""))
                            {
                                global::Launcher21.Models.Devices.DataPoolDevices.BeginDiscoverySession();
                                try { await Task.Run(() => global::Launcher21.Models.Devices.DataPoolDevices.RefreshAllSourcesAsync(CancellationToken.None)); }
                                finally
                                {
                                    candidates = global::Launcher21.Models.Devices.DataPoolDevices.EndDiscoverySession();
                                }
                            }
                            int missing = global::Launcher21.Models.Devices.DataPoolDevices.GetMissingAtSourceCount();
                            Android.Widget.Toast.MakeText(myContext,
                                missing > 0 ? string.Format(res?.GetString(Resource.String.DevicesRefreshMissing) ?? "{0}", missing) : res?.GetString(Resource.String.DevicesRefreshDone) ?? "",
                                Android.Widget.ToastLength.Long)?.Show();
                            isDirty = true;
                            if (candidates.Count > 0)
                                await global::Launcher21.Settings.DiscoveryLocationAssignment.ShowAsync(myContext, candidates);
                            ButtonShowAllSavedDevicesClick(null, EventArgs.Empty);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        finally { refreshButton.Enabled = true; }
                    };
                }

                var deleteAllButton = dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDevicesSavedDeleteAll);
                if (deleteAllButton != null)
                {
                    deleteAllButton.Click += async (s, e) =>
                    {
                        await DeleteAllSavedDevices(devices, dialog, deviceListLayout, countText);
                    };
                }
                
                // Populate device list
                if (deviceListLayout != null)
                {
                    PopulateDeviceList(deviceListLayout, devices, dialog, countText);
                }
                
                dialog.Show();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Deletes all saved devices after confirmation
        /// </summary>
        private async Task DeleteAllSavedDevices(List<Launcher21.Models.Devices.DeviceInfo> devices, 
            Android.App.Dialog dialog, LinearLayout? deviceListLayout, TextView? countText)
        {
            try
            {
                if (devices.Count == 0)
                {
                    Android.Widget.Toast.MakeText(myContext, myContext.Resources?.GetString(Resource.String.NoDevicesAvailable) ?? "No devices available", Android.Widget.ToastLength.Short)?.Show();
                    return;
                }
                
                var dialogs = new Dialogs(myContext);
                string title = myContext.Resources?.GetString(Resource.String.DeviceRemove) ?? "Remove devices";
                string message = string.Format(myContext.Resources?.GetString(Resource.String.ConfirmDeleteAllDevices) ?? "Really delete all {0} saved devices?", devices.Count);
                string yes = myContext.Resources?.GetString(Resource.String.Yes) ?? "Yes";
                string no = myContext.Resources?.GetString(Resource.String.No) ?? "No";

                string? response = await dialogs.QuestionBox(title, message, yes, no);

                if (response is null || !response.Equals(yes, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                // Delete all devices using batch operation to avoid per-device file I/O
                var deviceIds = devices.Select(d => d.Identifier).ToList();
                int removedCount = await Task.Run(() => global::Launcher21.Models.Devices.DataPoolDevices.RemoveDevicesBatch(deviceIds));

                // Force save
                await global::Launcher21.Models.Devices.DataPoolDevices.ForceSave();
                
                // Clear the local list
                devices.Clear();
                
                // Clear UI
                deviceListLayout?.RemoveAllViews();
                
                // Update count text
                if (countText != null)
                {
                    countText.Text = string.Format(myContext.Resources?.GetString(Resource.String.DeviceCountInNetworks) ?? "{0} device(s) in {1} network(s)", 0, 0);
                }

                // Show confirmation
                Android.Widget.Toast.MakeText(myContext, 
                    string.Format(myContext.Resources?.GetString(Resource.String.DevicesDeletedCount) ?? "{0} device(s) deleted", removedCount),
                    Android.Widget.ToastLength.Short)?.Show();

                isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Populates the device list in the saved devices dialog
        /// </summary>
        private void PopulateDeviceList(LinearLayout deviceListLayout, List<Launcher21.Models.Devices.DeviceInfo> devices, 
            Android.App.Dialog dialog, TextView? countText)
        {
            bool firstGroup = true;
            string? currentSSID = null;
            LinearLayout? currentSSIDContainer = null;
            List<View> currentSSIDDeviceRows = new();


            foreach (var device in devices)
            {
                // Add SSID header when the SSID changes (or for the very first device)
                if (firstGroup || DeviceLocations.GetName(device.LocationId) != currentSSID)
                {
                    firstGroup = false;
                    currentSSID = DeviceLocations.GetName(device.LocationId);
                    currentSSIDDeviceRows = new();
                    
                    // Create SSID header row with delete button
                    var ssidHeaderRow = new LinearLayout(myContext)
                    {
                        Orientation = Orientation.Horizontal,
                        LayoutParameters = new LinearLayout.LayoutParams(
                            ViewGroup.LayoutParams.MatchParent,
                            ViewGroup.LayoutParams.WrapContent)
                        {
                            TopMargin = AppLayout.DpToPixel(15)
                        }
                    };
                    ssidHeaderRow.SetGravity(GravityFlags.CenterVertical);
                    
                    // SSID text
                    var ssidHeader = new TextView(myContext)
                    {
                        Tag = "nostyle",
                        TextSize = 18,
                            LayoutParameters = new LinearLayout.LayoutParams(
                                0, ViewGroup.LayoutParams.WrapContent, 1f)
                        };
                        if (AppLayout.AppStyle is not null)
                            ssidHeader.SetTextColor(AppLayout.AppStyle.ColorAccent);
                        ssidHeader.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
                        ssidHeaderRow.AddView(ssidHeader);
                    
                    // Delete all devices in this SSID button
                    var deleteSSIDButton = new ImageButton(myContext)
                    {
                        LayoutParameters = new LinearLayout.LayoutParams(
                            AppLayout.DpToPixel(36), AppLayout.DpToPixel(36))
                    };
                    deleteSSIDButton.SetImageResource(Resource.Drawable.FABDelete);
                    deleteSSIDButton.SetBackgroundColor(Android.Graphics.Color.Transparent);
                    if (AppLayout.AppStyle is not null)
                    {
                        deleteSSIDButton.SetColorFilter(AppLayout.AppStyle.ColorAccent);
                    }
                    deleteSSIDButton.SetPadding(AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6));
                    
                    // Store SSID for click handler
                    var ssidToDelete = currentSSID;
                    var headerRowRef = ssidHeaderRow;
                    var deviceRowsRef = currentSSIDDeviceRows;
                    
                    deleteSSIDButton.Click += async (s, args) =>
                    {
                        await DeleteAllDevicesInSSID(ssidToDelete, devices, dialog, deviceListLayout, headerRowRef, deviceRowsRef, countText);
                    };
                    
                    ssidHeaderRow.AddView(deleteSSIDButton);
                    deviceListLayout.AddView(ssidHeaderRow);
                    
                    // Create container for devices in this SSID
                    currentSSIDContainer = new LinearLayout(myContext)
                    {
                        Orientation = Orientation.Vertical,
                        LayoutParameters = new LinearLayout.LayoutParams(
                            ViewGroup.LayoutParams.MatchParent,
                            ViewGroup.LayoutParams.WrapContent)
                    };
                    deviceListLayout.AddView(currentSSIDContainer);
                    
                    // Separator line
                    var separator = new View(myContext)
                    {
                        LayoutParameters = new LinearLayout.LayoutParams(
                            ViewGroup.LayoutParams.MatchParent, AppLayout.DpToPixel(1))
                    };
                    if (AppLayout.AppStyle is not null)
                    {
                    separator.SetBackgroundColor(AppLayout.AppStyle.ColorAccent);
                    }
                    currentSSIDContainer.AddView(separator);

                    var locationContainer = currentSSIDContainer;
                    var headerText = ssidHeader;
                    var locationName = currentSSID ?? "Unknown";
                    bool expanded = true;
                    void UpdateExpanded()
                    {
                        headerText.Text = $"{(expanded ? "\u25BE" : "\u25B8")} {locationName}";
                        locationContainer.Visibility = expanded ? ViewStates.Visible : ViewStates.Gone;
                    }
                    ssidHeader.Click += (_, _) => { expanded = !expanded; UpdateExpanded(); };
                    UpdateExpanded();
                }
                
                // Device row
                var rowLayout = new LinearLayout(myContext)
                {
                    Orientation = Orientation.Horizontal,
                    LayoutParameters = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent,
                        ViewGroup.LayoutParams.WrapContent)
                    {
                        TopMargin = AppLayout.DpToPixel(6),
                        BottomMargin = AppLayout.DpToPixel(6)
                    }
                };
                rowLayout.SetGravity(GravityFlags.CenterVertical);
                rowLayout.SetPadding(AppLayout.DpToPixel(10), 0, 0, 0);
                
                // Device info text (name + IP on two lines)
                var deviceInfoLayout = new LinearLayout(myContext)
                {
                    Orientation = Orientation.Vertical,
                    LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
                };
                var deviceText = new TextView(myContext)
                {
                    Text = device.Label,
                    LayoutParameters = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                };
                if (AppLayout.AppStyle is not null)
                    deviceText.SetTextColor(device.Hide ? AppLayout.AppStyle.ColorSubText : AppLayout.AppStyle.ColorText);
                deviceText.SetMaxLines(1);
                deviceText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                deviceText.TextSize = 13;
                var deviceIpText = new TextView(myContext)
                {
                    Text = device.NetworkAddress,
                    LayoutParameters = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                };
                if (AppLayout.AppStyle is not null)
                {
                    var ipColor = new Android.Graphics.Color(AppLayout.AppStyle.ColorText) { A = 160 };
                    deviceIpText.SetTextColor(ipColor);
                }
                deviceIpText.SetMaxLines(1);
                deviceIpText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                deviceIpText.TextSize = 11;
                deviceInfoLayout.AddView(deviceText);
                deviceInfoLayout.AddView(deviceIpText);
                rowLayout.AddView(deviceInfoLayout);
                
                // Visibility toggle button
                var visibilityButton = new ImageButton(myContext)
                {
                    LayoutParameters = new LinearLayout.LayoutParams(
                        AppLayout.DpToPixel(36), AppLayout.DpToPixel(36))
                };
                visibilityButton.SetImageResource(device.Hide ? Resource.Drawable.devicevisibleoff : Resource.Drawable.devicevisible);
                visibilityButton.SetBackgroundColor(Android.Graphics.Color.Transparent);
                if (AppLayout.AppStyle is not null)
                {
                    visibilityButton.SetColorFilter(device.Hide ? AppLayout.AppStyle.ColorSubText : AppLayout.AppStyle.ColorText);
                }
                visibilityButton.SetPadding(AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6));
                
                // Store device info for visibility toggle
                var deviceIdForVisibility = device.Identifier;
                var deviceTextRef = deviceText;
                var deviceIpTextRef = deviceIpText;
                var visibilityButtonRef = visibilityButton;
                var deviceInfoRef = device;

                visibilityButton.Click += (s, args) =>
                {
                    // Toggle visibility
                    deviceInfoRef.Hide = !deviceInfoRef.Hide;

                    if (AppLayout.AppStyle is not null)
                    {
                    // Update button icon and color
                    visibilityButtonRef.SetImageResource(deviceInfoRef.Hide ? Resource.Drawable.devicevisibleoff : Resource.Drawable.devicevisible);
                    visibilityButtonRef.SetColorFilter(deviceInfoRef.Hide ? AppLayout.AppStyle.ColorSubText : AppLayout.AppStyle.ColorText);

                    // Update text color
                    deviceTextRef.SetTextColor(deviceInfoRef.Hide ? AppLayout.AppStyle.ColorSubText : AppLayout.AppStyle.ColorText);
                    var ipColor = new Android.Graphics.Color(AppLayout.AppStyle.ColorText) { A = 160 };
                    deviceIpTextRef.SetTextColor(ipColor);
                    }
                    
                    // Update in data pool
                    global::Launcher21.Models.Devices.DataPoolDevices.SetDeviceHidden(deviceIdForVisibility, deviceInfoRef.Hide);
                    
                    isDirty = true;
                };
                
                rowLayout.AddView(visibilityButton);

                // Edit button (devices not loaded into memory are edited detached and saved directly to persistence)
                var liveDevice = global::Launcher21.Models.Devices.DataPoolDevices.Devices
                    .FirstOrDefault(d => d.Identifier == device.Identifier);
                bool isDetached = liveDevice is null;
                if (isDetached)
                {
                    try { liveDevice = global::Launcher21.Models.Devices.DevicesPersistence.CreateDetachedDevice(device); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                if (liveDevice is not null)
                {
                    var editButton = new ImageButton(myContext)
                    {
                        LayoutParameters = new LinearLayout.LayoutParams(
                            AppLayout.DpToPixel(36), AppLayout.DpToPixel(36))
                    };
                    editButton.SetImageResource(Resource.Drawable.FABEdit);
                    editButton.SetBackgroundColor(Android.Graphics.Color.Transparent);
                    if (AppLayout.AppStyle is not null)
                        editButton.SetColorFilter(AppLayout.AppStyle.ColorText);
                    editButton.SetPadding(AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6));
                    var deviceTextForEdit = deviceText;
                    var editDevice = liveDevice;
                    editButton.Click += (s, args) =>
                    {
                        var settingsDialog = new Launcher21.Settings.DeviceSettingsDialog(myContext, editDevice, isDetached);
                        settingsDialog.Closed += (_, _) => deviceTextForEdit.Text = editDevice.Label;
                        settingsDialog.ShowDialog();
                        isDirty = true;
                    };
                    rowLayout.AddView(editButton);
                    deviceInfoLayout.Click += (_, _) => editButton.PerformClick();
                }

                // Delete button for single device
                var deleteButton = new ImageButton(myContext)
                {
                    LayoutParameters = new LinearLayout.LayoutParams(
                        AppLayout.DpToPixel(36), AppLayout.DpToPixel(36))
                };
                deleteButton.SetImageResource(Resource.Drawable.FABDelete);
                deleteButton.SetBackgroundColor(Android.Graphics.Color.Transparent);
                if (AppLayout.AppStyle is not null)
                {
                deleteButton.SetColorFilter(AppLayout.AppStyle.ColorText);
                }
                deleteButton.SetPadding(AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6));
                
                // Store device info for click handler
                // ? FIX: Capture the container reference at this point in the loop
                var deviceId = device.Identifier;
                var deviceLabel = device.Label;
                var rowRef = rowLayout;
                var containerRef = currentSSIDContainer ?? deviceListLayout;
                
                deleteButton.Click += async (s, args) =>
                {
                    await DeleteSavedDevice(deviceId, deviceLabel, dialog, rowRef, containerRef, countText, devices);
                };
                
                rowLayout.AddView(deleteButton);
                currentSSIDContainer?.AddView(rowLayout);
                currentSSIDDeviceRows.Add(rowLayout);
            }
        }
        
        /// <summary>
        /// Deletes all devices in a specific SSID
        /// </summary>
        private async Task DeleteAllDevicesInSSID(string? ssid, List<Launcher21.Models.Devices.DeviceInfo> allDevices,
            Android.App.Dialog dialog, LinearLayout deviceListLayout, View ssidHeaderRow, 
            List<View> deviceRows, TextView? countText)
        {
            try
            {
                // Find devices in this SSID
                var devicesInSSID = allDevices
                    .Where(d => DeviceLocations.GetName(d.LocationId) == ssid)
                    .ToList();
                
                if (devicesInSSID.Count == 0) return;
                
                // Confirm deletion
                var dialogs = new Dialogs(myContext);
                string ssidDisplay = ssid ?? "Unknown SSID";
                string title = myContext.Resources?.GetString(Resource.String.DeviceRemove) ?? "Remove devices";
                string message = string.Format(myContext.Resources?.GetString(Resource.String.ConfirmDeleteDevicesInWifi) ?? "Delete all {0} device(s) from \"{1}\"?", devicesInSSID.Count, ssidDisplay);
                string yes = myContext.Resources?.GetString(Resource.String.Yes) ?? "Yes";
                string no = myContext.Resources?.GetString(Resource.String.No) ?? "No";

                string? response = await dialogs.QuestionBox(title, message, yes, no);

                if (response is null || !response.Equals(yes, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                // ? FIX: Use batch delete for efficiency
                await Task.Delay(100); // Allow dialog to close
                
                
                // Use batch delete method
                var deviceIds = devicesInSSID.Select(d => d.Identifier).ToList();
                int removedCount = await Task.Run(() => global::Launcher21.Models.Devices.DataPoolDevices.RemoveDevicesBatch(deviceIds));
                
                
                // Update local list
                foreach (var device in devicesInSSID)
                {
                    allDevices.Remove(device);
                }
                
                if (removedCount > 0)
                {
                    // Remove the (now empty) location as well; Home cannot be deleted
                    var locationId = DeviceLocations.NormalizeId(devicesInSSID[0].LocationId);
                    if (locationId != DeviceLocations.HomeId)
                        DeviceLocations.Delete(locationId);

                    // Find the index of the header row BEFORE removing anything
                    int headerIndex = -1;
                    for (int i = 0; i < deviceListLayout.ChildCount; i++)
                    {
                        if (deviceListLayout.GetChildAt(i) == ssidHeaderRow)
                        {
                            headerIndex = i;
                            break;
                        }
                    }
                    
                    // Remove both the header and the container that follows it
                    if (headerIndex >= 0)
                    {
                        // First remove the container (at headerIndex + 1)
                        if (headerIndex + 1 < deviceListLayout.ChildCount)
                        {
                            deviceListLayout.RemoveViewAt(headerIndex + 1);
                        }
                        // Then remove the header
                        deviceListLayout.RemoveViewAt(headerIndex);
                    }
                    
                    // Update count text
                    if (countText != null)
                    {
                        var ssidGroups = allDevices.GroupBy(d => DeviceLocations.NormalizeId(d.LocationId)).ToList();
                        countText.Text = string.Format(myContext.Resources?.GetString(Resource.String.DeviceCountInNetworks) ?? "{0} device(s) in {1} network(s)", allDevices.Count, ssidGroups.Count);
                    }

                    // Show confirmation
                    Android.Widget.Toast.MakeText(myContext, 
                        string.Format(myContext.Resources?.GetString(Resource.String.DevicesDeletedCount) ?? "{0} device(s) deleted", removedCount),
                        Android.Widget.ToastLength.Short)?.Show();

                    isDirty = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Deletes a saved device after confirmation
        /// </summary>
        private async Task DeleteSavedDevice(string deviceId, string? deviceLabel, 
            Android.App.Dialog parentDialog, View rowLayout, LinearLayout deviceListLayout,
            TextView? countText, List<Launcher21.Models.Devices.DeviceInfo> allDevices)
        {
            try
            {
                var dialogs = new Dialogs(myContext);
                string title = myContext.Resources?.GetString(Resource.String.DeleteDevice) ?? "Delete Device";
                string message = string.Format(
                    myContext.Resources?.GetString(Resource.String.ConfirmDeleteDevice) ?? "Really delete \"{0}\"?",
                        deviceLabel ?? deviceId);
                    string yes = myContext.Resources?.GetString(Resource.String.Yes) ?? "Yes";
                    string no = myContext.Resources?.GetString(Resource.String.No) ?? "No";

                    string? response = await dialogs.QuestionBox(title, message, yes, no);

                    if (response is not null && response.Equals(yes, StringComparison.OrdinalIgnoreCase))
                    {
                        // Remove from data pool
                        bool removed = global::Launcher21.Models.Devices.DataPoolDevices.RemoveDevice(deviceId);
                    
                    
                    if (removed)
                    {
                        // Remove from local list
                        var deviceToRemove = allDevices.FirstOrDefault(d => d.Identifier == deviceId);
                        if (deviceToRemove != null)
                        {
                            allDevices.Remove(deviceToRemove);
                        }
                        
                        // Remove row from UI
                        deviceListLayout.RemoveView(rowLayout);
                        
                        // Update count text
                        if (countText != null)
                        {
                            var ssidGroups = allDevices.GroupBy(d => DeviceLocations.NormalizeId(d.LocationId)).ToList();
                            countText.Text = string.Format(myContext.Resources?.GetString(Resource.String.DeviceCountInNetworks) ?? "{0} device(s) in {1} network(s)", allDevices.Count, ssidGroups.Count);
                        }
                        
                        // Show confirmation
                        string successMsg = string.Format(
                            myContext.Resources?.GetString(Resource.String.DeviceDeletedSuccess) ?? "Device \"{0}\" deleted",
                            deviceLabel ?? deviceId);
                        Android.Widget.Toast.MakeText(myContext, successMsg, Android.Widget.ToastLength.Short)?.Show();
                        
                        // Force save
                        await global::Launcher21.Models.Devices.DataPoolDevices.ForceSave();
                        
                        isDirty = true;
                    }
                    else
                    {
                        Android.Widget.Toast.MakeText(myContext, myContext.Resources?.GetString(Resource.String.DeviceNotDeleted) ?? "Device could not be deleted", Android.Widget.ToastLength.Short)?.Show();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Delete all device group points from all floor plans
        /// </summary>



        

        private void DevicesRestoreDefaultsClick(object? sender, EventArgs e)
        {
            try
            {
                foreach (string key in SharedDisplayKeys)
                {
                    mySettings.Put($"Devices{key}Sort", 0);
                    mySettings.Put($"Devices{key}CardsItemSize", 5);
                }
                DevicesGroupingSettings.SetAll(mySettings, true);
                mySettings.Put("FunctionsOrder", "1,2,3,4,5");
                foreach (string key in new[] { "Overview", "Lights", "Switches", "Climate", "Sensors" })
                    mySettings.Put($"Devices{key}", true);
                mySettings.Put("TRVDefaultTemperature", 21);
                mySettings.Put("TRVMinTemperature", 5);

                InitTabOrder();
                InitTabMode();
                InitSharedDisplaySettings();
                InitGrouping();
                if (popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarTRVDefaultTemp) is { } sbDefault)
                    sbDefault.Progress = UnitsService.ToDisplayTemp(21);
                if (popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarTRVMinTemp) is { } sbMin)
                    sbMin.Progress = UnitsService.ToDisplayTemp(5);
                isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Get localized size label for card size value.
        /// Stored values 4/5/6 are displayed to the user as Small/Medium/Large.
        /// </summary>
        private string GetSizeLabel(int size)
        {
            return size switch
            {
                4 => myContext.Resources!.GetString(Resource.String.Small),
                5 => myContext.Resources!.GetString(Resource.String.Medium),
                6 => myContext.Resources!.GetString(Resource.String.Large),
                _ => myContext.Resources!.GetString(Resource.String.Small)
            };
        }
        
        /// <summary>
        /// Initialize TRV temperature sliders and labels.
        /// Values are stored in Celsius; display adapts to the user's unit system (°C / °F).
        /// </summary>
        private void InitTRVTemperatureSettings()
        {
            try
            {
                string tempUnit = UnitsService.GetTempUnit();

                // Default Temperature – stored range 15-28 °C (default 21 °C)
                const int defaultMinC = 15, defaultMaxC = 28, defaultDefC = 21;
                var seekBarDefault = popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarTRVDefaultTemp);
                var textDefault = popupDialog.FindViewById<TextView>(Resource.Id.textViewTRVDefaultTemp);

                if (seekBarDefault != null && textDefault != null)
                {
                    int storedC = mySettings.Get("TRVDefaultTemperature", defaultDefC);
                    int displayMin = UnitsService.ToDisplayTemp(defaultMinC);
                    int displayMax = UnitsService.ToDisplayTemp(defaultMaxC);
                    int displayVal = UnitsService.ToDisplayTemp(storedC);

                    seekBarDefault.Min = displayMin;
                    seekBarDefault.Max = displayMax;
                    seekBarDefault.Progress = displayVal;
                    textDefault.Text = $"{displayVal}{tempUnit}";

                    seekBarDefault.ProgressChanged += (s, e) =>
                    {
                        textDefault.Text = $"{e.Progress}{tempUnit}";
                        if (e.FromUser)
                        {
                            mySettings.Put("TRVDefaultTemperature",
                                UnitsService.FromDisplayTemp(e.Progress));
                            isDirty = true;
                        }
                    };
                }

                // Minimum Temperature – stored range 4-10 °C (default 5 °C)
                const int minMinC = 4, minMaxC = 10, minDefC = 5;
                var seekBarMin = popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarTRVMinTemp);
                var textMin = popupDialog.FindViewById<TextView>(Resource.Id.textViewTRVMinTemp);

                if (seekBarMin != null && textMin != null)
                {
                    int storedC = mySettings.Get("TRVMinTemperature", minDefC);
                    int displayMin = UnitsService.ToDisplayTemp(minMinC);
                    int displayMax = UnitsService.ToDisplayTemp(minMaxC);
                    int displayVal = UnitsService.ToDisplayTemp(storedC);

                    seekBarMin.Min = displayMin;
                    seekBarMin.Max = displayMax;
                    seekBarMin.Progress = displayVal;
                    textMin.Text = $"{displayVal}{tempUnit}";

                    seekBarMin.ProgressChanged += (s, e) =>
                    {
                        textMin.Text = $"{e.Progress}{tempUnit}";
                        if (e.FromUser)
                        {
                            mySettings.Put("TRVMinTemperature",
                                UnitsService.FromDisplayTemp(e.Progress));
                            isDirty = true;
                        }
                    };
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Removed legacy ButtonDevicesLightsAddClick handler

        // Removed legacy ButtonDevicesSwitchesAddClick handler

        // Removed legacy ButtonDevicesSensorsAddClick handler

        // ? NEW: Open DeviceDiscoveryDialog for unified device search
        private void ButtonDevicesSearchClick(object? sender, EventArgs args)
        {
            try
            {
                if (_isDiscoveryDialogOpen) return;
                _isDiscoveryDialogOpen = true;

                var discoveryDialog = new Launcher21.Settings.DeviceDiscoveryDialog(myContext);
                discoveryDialog.Closed += (s, e) => _isDiscoveryDialogOpen = false;
                discoveryDialog.DevicesFound += (s, e) =>
                {
                    isDirty = true;
                };
                discoveryDialog.ShowDialog();
            }
            catch (Exception) { _isDiscoveryDialogOpen = false; }
        }
    }
}
