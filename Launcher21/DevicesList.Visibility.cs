using Android.Content.Res;
using System.Runtime.CompilerServices;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.FloatingActionButton;
using Launcher21.Helpers;
using Launcher21.Layout;
using Launcher21.Models.Devices;
using DevicesPool = Launcher21.Models.Devices.DataPoolDevices;

namespace Launcher21
{
    public partial class DevicesList
    {
        private void DeviceOnItemClick(object? sender, DeviceItem curItem)
        {
            try
            {
                var device = myDataAdapter.GetDeviceByID(curItem.ID);
                if (Activity is null || device is null) return;
                DeviceColorPicker.Show(Activity, new List<DeviceItem> { device }, colorValues =>
                {
                    LastSetColor = colorValues.RGB;
                    LastSetWhiteIntensity = colorValues.WhiteIntensity;

                    var colorImage = myView?.FindViewById<ImageView>(Resource.Id.imageViewDeviceControllerColor);
                    if (colorImage is not null)
                    {
                        colorImage.ImageTintList = ColorStateList.ValueOf(LastSetColor);
                        colorImage.SetColorFilter(LastSetColor);
                    }
                }, autoClose: true);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public bool BackButtonHandle() => false;

        public bool SwitchTick() => false;

        private void SwitchFavorites(object? sender, EventArgs eventArgs)
        {
            try
            {
                if (myDataAdapter == null) return;

                bool newFavoritesMode = !myDataAdapter.GetFavoritesMode();

                myDataAdapter.SetFavoritesMode(newFavoritesMode);
                myDataAdapter.DataLoad(false, true);

                EnsureDeviceRecyclerRenderedAfterToggle();
                
                // Button style is updated AFTER DataLoad in the DataSet event,
                // where we have the correct information about whether FavoritesMode stayed active
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void EnsureDeviceRecyclerRenderedAfterToggle(int attempt = 0)
        {
            try
            {
                if (myView == null || myDataAdapter == null) return;

                var recyclerView = myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewDeviceList);
                if (recyclerView == null) return;

                int adapterCount = myDataAdapter.ItemCount;
                int childCount = recyclerView.ChildCount;

                if (adapterCount <= 0 || childCount > 0)
                {
                    return;
                }

                myDataAdapter.EnsureItemsVisible();
                recyclerView.ScrollToPosition(0);
                recyclerView.RequestLayout();
                recyclerView.Invalidate();

                if (attempt < 6)
                {
                    _mainHandler.PostDelayed(() => EnsureDeviceRecyclerRenderedAfterToggle(attempt + 1), 120);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void ButtonAddDevicesClick(object? sender, EventArgs eventArgs)
        {
            try
            {
                if (!string.IsNullOrEmpty(GroupFilter))
                {
                    await HandleGroupAddDevicesAsync();
                    return;
                }

                if (_isDialogOpen) return;

                // Standard behavior: Open device discovery dialog
                _isDialogOpen = true;
                var discoveryDialog = new Launcher21.Settings.DeviceDiscoveryDialog(Activity!);
                discoveryDialog.Closed += (s, e) => _isDialogOpen = false;
                discoveryDialog.DevicesFound += (s, e) =>
                {
                    if (Handle == IntPtr.Zero) return;
                    Activity?.RunOnUiThread(() =>
                    {
                        if (Handle == IntPtr.Zero) return;
                        InitData(forceReload: true);
                    });
                };
                discoveryDialog.ShowDialog();
            }
            catch (Exception) { _isDialogOpen = false; }
        }
        
        /// <summary>
        /// Smart "Add Devices" handler for group context:
        /// - If no devices exist globally: Start search and assign found devices to group
        /// - If devices exist: Ask user whether to use existing devices or start new search
        /// </summary>
        private async Task HandleGroupAddDevicesAsync()
        {
            try
            {
                // Check if there are ANY devices globally (not hidden)
                var allDevices = DataPoolDevices.GetDevices();
                bool hasAnyDevices = allDevices.Count > 0;
                
                if (!hasAnyDevices)
                {
                    // No devices at all - start discovery and assign to this group
                    StartDiscoveryForGroup();
                }
                else
                {
                    // Devices exist - ask user what to do
                    var dialogs = new Dialogs(Activity!);
                    
                    string existingText = Resources?.GetString(Resource.String.FromExistingDevices) ?? "...existing devices";
                    string newSearchText = Resources?.GetString(Resource.String.FromNewSearch) ?? "...new search";
                    
                    string? response = await dialogs.QuestionBox(
                        Resources?.GetString(Resource.String.SelectDevicesForGroup) ?? "Select devices for this group",
                        Resources?.GetString(Resource.String.AddDevicesFrom) ?? "Add devices from...",
                        existingText,
                        newSearchText,
                        Resources?.GetString(Resource.String.Cancel) ?? "Cancel");

                    if (response == existingText)
                    {
                        // Show device selection dialog
                        ShowExistingDevicesSelection();
                    }
                    else if (response == newSearchText)
                    {
                        // Start new device discovery
                        StartDiscoveryForGroup();
                    }
                    // Cancel: do nothing
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Start device discovery and assign found devices to current group
        /// </summary>
        private void StartDiscoveryForGroup()
        {
            var discoveryDialog = new Launcher21.Settings.DeviceDiscoveryDialog(Activity!);
            discoveryDialog.DevicesFound += (s, e) =>
            {
                if (Handle == IntPtr.Zero) return;
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        if (Handle == IntPtr.Zero) return;
                        // Get devices that were just added (devices without a group)
                        var newDevices = DataPoolDevices.GetDevices()
                            .Where(d => string.IsNullOrEmpty(d.CustomGroupName))
                            .ToList();

                        int assignedCount = 0;
                        foreach (var device in newDevices)
                        {
                            AssignToCurrentRoom(device);
                            assignedCount++;
                        }
                        
                        if (assignedCount > 0)
                        {
                            _ = DataPoolDevices.ForceSave();
                            DataPoolDevices.NotifyItemsBulkUpdated();
                            
                            string message = $"{assignedCount} Gerät(e) zur Gruppe hinzugefügt";
                            Toast.MakeText(Activity, message, ToastLength.Short)?.Show();
                        }
                        
                        InitData(forceReload: true);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            };
            discoveryDialog.ShowDialog();
        }
        
        /// <summary>Assigns a device to the room of this list; the "unassigned" list removes the room.</summary>
        private void AssignToCurrentRoom(DeviceItem device)
        {
            if (GroupFilter == DeviceAlbumAdapter.UnassignedRoomFilter)
            {
                device.CustomGroupName = null;
                device.Group = DeviceGroup.None;
            }
            else
            {
                device.CustomGroupName = GroupFilter;
                device.Group = DeviceGroup.Other;
            }
        }

        /// <summary>
        /// Show selection dialog with existing devices (not in this group) to add to current group
        /// </summary>
        private void ShowExistingDevicesSelection()
        {
            try
            {
                // Get devices NOT in this group
                var availableDevices = DataPoolDevices.GetDevices()
                    .Where(d => !string.Equals(d.CustomGroupName, GroupFilter, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(d => d.CustomGroupName ?? "\uffff") // Sort by group first
                    .ThenBy(d => d.Label)  // Then by name
                    .ToList();
                
                if (availableDevices.Count == 0)
                {
                    Toast.MakeText(Activity, Resources?.GetString(Resource.String.AllDevicesAlreadyInGroup) ?? "All devices are already in this group", ToastLength.Short)?.Show();
                    return;
                }
                
                // Build selection list with readable names (same as device cards)
                var items = new List<SimpleSelectionBoxItem>();
                int id = 0;
                foreach (var device in availableDevices)
                {
                    // Use device.Label directly (same as shown on cards)
                    // Add group info if device is already in another group
                    string groupInfo = !string.IsNullOrEmpty(device.CustomGroupName) 
                        ? $" ({device.CustomGroupName})" 
                        : "";
                    
                    string displayName = $"{device.Label}{groupInfo}";
                    // Constructor: (id, title, key, selected)
                    // title = displayName (shown to user), key = device.ID (for lookup)
                    items.Add(new SimpleSelectionBoxItem(id++, displayName, device.ID, false));
                }
                
                var selectionBox = new SimpleSelectionBox(
                    Activity!,
                    Resources?.GetString(Resource.String.SelectDevicesForThisGroup) ?? "Select devices for this group:",
                    items,
                    AppLayout.AppModeValue.dark,
                    true);
                
                selectionBox.ItemSelected += (_, item) =>
                {
                    try
                    {
                        // item.Key contains device.ID
                        var device = availableDevices.FirstOrDefault(d => d.ID == item.Key);
                        if (device != null)
                        {
                            AssignToCurrentRoom(device);
                            _ = DataPoolDevices.ForceSave();
                            DataPoolDevices.NotifyItemsBulkUpdated();

                            Toast.MakeText(Activity, string.Format(Resources?.GetString(Resource.String.DeviceAddedToGroup) ?? "{0} added to group", device.Label), ToastLength.Short)?.Show();
                            InitData(forceReload: true);
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void UpdateDiscoveryButtonVisibility()
        {
            try
            {
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        var addButton = myView.FindViewById<FloatingActionButton>(Resource.Id.buttonDevicesListAdd);
                        var recyclerView = myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewDeviceList);
                        var controller = myView.FindViewById<ConstraintLayout>(Resource.Id.viewDeviceListController);
                        
                        if (addButton is not null && recyclerView is not null && controller is not null)
                        {
                            bool hasDevices = myDataAdapter?.ItemCount > 0;

                            // Only show (unhide) if we are fully initialized and result is 0 devices.
                            // If loading (not initialized), keep it hidden.
                            // Also skip hiding during an active force-reload: ItemCount can be
                            // transiently 0 even when devices exist (e.g. when the 3-second safety
                            // timeout fires before the real data arrives), which would set the
                            // RecyclerView to Gone and block RecyclerViewDataManager.SetData forever.
                            if (isInitilized && !hasDevices && !_pendingReloadShow)
                            {
                                addButton.Visibility = ViewStates.Visible;
                                myView.FindViewById<TextView>(Resource.Id.textViewDevicesListEmpty)!.Visibility = ViewStates.Visible;
                                recyclerView.Visibility = ViewStates.Gone;

                                var fab = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceList);
                                if (fab is not null)
                                {
                                    fab.Visibility = ViewStates.Gone;
                                }
                            }
                            else
                            {
                                addButton.Visibility = ViewStates.Gone;
                                myView.FindViewById<TextView>(Resource.Id.textViewDevicesListEmpty)!.Visibility = ViewStates.Gone;
                                // Only manage RV visibility when no reload is pending;
                                // during a reload, ShowRecyclerViews handles it once data is ready.
                                if (!_pendingReloadShow)
                                {
                                    recyclerView.Visibility = hasDevices ? ViewStates.Visible : ViewStates.Gone;
                                }
                                // Controller visibility is managed by SetLayout

                                var fab = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceList);
                                if (fab is not null && hasDevices && ShowFavoritesFab)
                                {
                                    fab.Visibility = ViewStates.Visible;
                                }
                            }
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void HideRecyclerViews()
        {
            try
            {
                Activity!.RunOnUiThread(() =>
                {
                    try
                    {
                        // MediaTV-Pattern: Root-View bleibt immer sichtbar.
                        // Der Loading-Overlay (FrameLayout-Sibling) verdeckt den Inhalt visuell.
                        var loadingView = myView?.FindViewById<LinearLayout>(Resource.Id.viewLoadingDevicesList);
                        if (loadingView != null)
                        {
                            loadingView.Alpha = 1f;
                            loadingView.Visibility = ViewStates.Visible;
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ShowRecyclerViews()
        {
            try
            {
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        var itemsRV = myView?.FindViewById<RecyclerView>(Resource.Id.recyclerViewDeviceList);
                        var root = myView?.FindViewById<AndroidX.ConstraintLayout.Widget.ConstraintLayout>(Resource.Id.constraintLayoutDeviceList);

                        bool doReloadActions = _pendingReloadShow;
                        _pendingReloadShow = false;

                        if (itemsRV != null && myDataAdapter != null && itemsRV.GetAdapter() == null)
                        {
                            itemsRV.SetAdapter(myDataAdapter);
                        }

                        if (doReloadActions)
                        {
                            itemsRV?.ScrollToPosition(0);
                        }

                        if (itemsRV != null && itemsRV.Visibility == ViewStates.Gone && (myDataAdapter?.ItemCount ?? 0) > 0)
                            itemsRV.Visibility = ViewStates.Visible;

                        if (doReloadActions) UpdateDiscoveryButtonVisibility();
                        myDataAdapter?.EnsureItemsVisible();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetFavoritesButtonStyle(bool favoritesMode)
        {
            try
            {
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        if (myView is null) return;
                        ApplyFavoritesFabIcon(myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListFavorites), favoritesMode);
                        if (FavoritesFabOnly)
                            ApplyFavoritesFabIcon(myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceList), favoritesMode);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ApplyFavoritesFabIcon(FloatingActionButton? button, bool favoritesMode)
        {
            if (button is null || AppLayout.AppStyle is null) return;
            button.SetImageResource(favoritesMode ? Resource.Drawable.FavoriteOn : Resource.Drawable.FavoriteOff);
            button.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(favoritesMode ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText);
        }
        
        public void SetVisibleToUser(bool visible)
        {
            bool wasVisible = VisibleToUser;
            VisibleToUser = visible;
            myDataAdapter?.SetAnimationsPaused(!visible);
            if (!visible) ReportVisibleDevices();

            if (visible)
            {
                // Load presets if not yet loaded (e.g. SSID was unavailable at startup)
                if (_switchPresetContainer == null)
                    LoadSwitchPresets();

                SetLayout();

                var dataPoolLastUpdate = DataPoolDevices.UpdateLastTime;
                bool dataPoolHasNewerData = dataPoolLastUpdate != DateTime.MinValue && dataPoolLastUpdate > UpdateLastTime;
                bool refreshIntervalElapsed = UpdateLastTry.AddSeconds(DataRefreshIntervalSeconds) < DateTime.Now;
                bool shouldReload = _needsReload || !isInitilized || (refreshIntervalElapsed && dataPoolHasNewerData);

                if (shouldReload && !isInitilizing)
                {
                    _needsReload = false;
                    InitData(forceReload: true);
                }

                CheckDevicesStatus();

                // Wenn der View wieder sichtbar wird und Daten bereits geladen sind,
                // RecyclerView-Refresh erzwingen um sicherzustellen dass Items gerendert werden.
                // Ohne diesen Refresh bleiben Kacheln nach Tab-Wechsel manchmal unsichtbar
                // bis der User leicht scrollt.
                if (!wasVisible && isInitilized && myDataAdapter != null)
                {
                    Activity?.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (myView == null) return;

                            // Loading View ausblenden
                            var loadingView = myView.FindViewById<LinearLayout>(Resource.Id.viewLoadingDevicesList);
                            if (loadingView != null)
                            {
                                loadingView.Visibility = ViewStates.Gone;
                            }

                            // Sicherstellen dass Root-Container sichtbar ist
                            var root = myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutDeviceList);
                            if (root != null)
                            {
                                root.Visibility = ViewStates.Visible;
                            }

                            // RecyclerView-Items sichtbar machen
                            myDataAdapter.EnsureItemsVisible();

                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }

            UpdateDiscoveryButtonVisibility();
        }

        private void ReportVisibleDevices()
        {
            try
            {
                var ids = new List<string>();
                if (VisibleToUser && myDataAdapter != null && myView?.FindViewById<RecyclerView>(Resource.Id.recyclerViewDeviceList) is { } recyclerView)
                    for (int i = 0; i < recyclerView.ChildCount; i++)
                    {
                        var child = recyclerView.GetChildAt(i);
                        if (child is null || !child.IsShown) continue;
                        int position = recyclerView.GetChildAdapterPosition(child);
                        if (position >= 0 && myDataAdapter.GetDevice(position) is { } device) ids.Add(device.ID);
                    }
                DataPoolDevices.SetVisibleDevices($"DevicesList_{RuntimeHelpers.GetHashCode(this)}", ids);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CheckDevicesStatus()
        {
            Activity?.RunOnUiThread(ReportVisibleDevices);
            try
            {
                if (VisibleToUser && myDataAdapter != null)
                {
                    lock (_pollSync)
                    {
                        if (_pollInProgress)
                        {
                            return;
                        }

                        if (_lastPollStarted != DateTime.MinValue && (DateTime.Now - _lastPollStarted) < PollMinInterval)
                        {
                            return;
                        }

                        _pollInProgress = true;
                        _lastPollStarted = DateTime.Now;
                    }

                    TaskTracker.RunAsync(async () =>
                    {
                        try
                        {
                            await DataPoolDevices.PollAllDevices();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        finally
                        {
                            lock (_pollSync)
                            {
                                _pollInProgress = false;
                            }
                        }
                    }, "DevicesLights.CheckDeviceStatus");
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Reload()
        {
            try
            {
                if (VisibleToUser)
                {
                    InitData(forceReload: true);
                }
                else
                {
                    _needsReload = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Redraw(bool settingsChange)
        {
            if (settingsChange)
            {
                // Run disposal on UI thread to prevent race conditions
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        // Full reload: detach adapter from RecyclerView first
                        RecyclerView? recyclerView = myView?.FindViewById<RecyclerView>(Resource.Id.recyclerViewDeviceList);
                        if (recyclerView is not null)
                        {
                            recyclerView.SetAdapter(null);
                        }
                        
                        // Now safely dispose old adapter
                        if (myDataAdapter != null)
                        {
                            myDataAdapter.Dispose();
                            myDataAdapter = null!;
                        }

                        // Re-initialize data which will create new adapter with fresh settings
                        isInitilized = false;
                        isInitilizing = false;
                        InitData(forceReload: true);

                        SetLayout();
                        myDataAdapter?.RefreshCardSize();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }

        public void TimerSwitchTick()
        {
            // Placeholder if needed
        }

        public bool SwitchRequest(bool reverse)
        {
            return false;
        }

        private void DisableParentViewPager(object? sender, double e)
        {
             DisableViewPager?.Invoke(this, e);
        }
    }
}
