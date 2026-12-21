using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Launcher21.Models.Devices;

namespace Launcher21
{
    public partial class DevicesList
    {
        private void InitData(bool forceReload = false, bool userInteraction = false)
        {
            try
            {
                if (Activity != null && myView != null && !isInitilizing)
                {
                    isInitilizing = true;
                    UpdateLastTry = DateTime.Now;

                    // Safety: reset flags if DataSet never fires within 5 seconds
                    var safetyTry = UpdateLastTry;
                    _mainHandler.PostDelayed(() =>
                    {
                        if (isInitilizing && UpdateLastTry == safetyTry)
                        {
                            isInitilizing = false;
                            _isReloading = false;
                            _pendingReloadShow = false;
                            // Root wird nie versteckt (MediaTV-Pattern), nur Loading-View ausblenden
                            var root = myView?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutDeviceList);
                            if (root != null && root.Visibility != ViewStates.Visible)
                            {
                                root.Visibility = ViewStates.Visible;
                            }
                            var lv = myView?.FindViewById<LinearLayout>(Resource.Id.viewLoadingDevicesList);
                            if (lv != null) lv.Visibility = ViewStates.Gone;
                        }
                    }, 5000);

                    if (forceReload)
                    {
                        _isReloading = true;
                        _pendingReloadShow = true;
                        HideRecyclerViews();
                    }
                    else if (myDataAdapter == null)
                    {
                        _pendingReloadShow = true;
                    }
                     var loadingView = myView?.FindViewById<LinearLayout>(Resource.Id.viewLoadingDevicesList);
                    if (loadingView != null)
                    {
                        if (loadingView.Visibility == ViewStates.Visible && loadingView.Alpha >= 1f)
                        {
                            // Already shown by HideRecyclerViews — skip fade-in to avoid flicker
                            DataBind(forceReload);
                        }
                        else
                        {
                            loadingView.Animate()?.Alpha(1f).SetDuration(300)?.WithEndAction(new Java.Lang.Runnable(() =>
                            {
                                DataBind(forceReload);
                            }))?.WithStartAction(new Java.Lang.Runnable(() =>
                            {
                                loadingView.Visibility = ViewStates.Visible;
                                loadingView.Alpha = 0f;
                            }))?.Start();
                        }
                    }
                    else
                    {
                        DataBind(forceReload);
                    }
                    }
            }
            catch (Exception)
            {
                isInitilizing = false;
                _isReloading = false;
                _pendingReloadShow = false;
            }
        }

        private void DataBind(bool forceReload = false)
        {
            try
            {
                if (Activity is not null && myView is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            var loadingView = myView.FindViewById<LinearLayout>(Resource.Id.viewLoadingDevicesList);

                            if (loadingView != null && loadingView.Visibility != ViewStates.Visible)
                            {
                                loadingView.Visibility = ViewStates.Visible;
                            }

                            if (myDataAdapter == null && myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewDeviceList) == null)
                            {
                                isInitilizing = false;
                                _isReloading = false;
                                return;
                            }

                            if (myDataAdapter is null)
                            {
                                RecyclerView myRecyclerView = myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewDeviceList)!;
                                List<DeviceCategory> mySourceList = new List<DeviceCategory>();

                                if (!string.IsNullOrEmpty(_groupFilter))
                                {
                                    mySourceList.Add(DeviceCategory.Light);
                                    mySourceList.Add(DeviceCategory.Switch);
                                    mySourceList.Add(DeviceCategory.Sensor);
                                    mySourceList.Add(DeviceCategory.Climate);
                                }
                                else
                                {
                                    switch (_viewType)
                                    {
                                        case DevicesView.Switches:
                                            mySourceList.Add(DeviceCategory.Switch);
                                            break;
                                        case DevicesView.Sensors:
                                            mySourceList.Add(DeviceCategory.Sensor);
                                            break;
                                        case DevicesView.Climate:
                                            mySourceList.Add(DeviceCategory.Climate);
                                            break;
                                        default:
                                            mySourceList.Add(DeviceCategory.Light);
                                            break;
                                    }
                                }

                                myDataAdapter = new DeviceAlbumAdapter(Activity, _viewType, mySourceList, mySettings, myRecyclerView);
                                if (CompactMode) myDataAdapter.ForcedCardSize = (AppLayout.AppSize?.IsTablet ?? false) ? 4 : 5;

                                if (!string.IsNullOrEmpty(_groupFilter))
                                {
                                    myDataAdapter.CustomGroupFilterName = _groupFilter;
                                }

                                try { myDataAdapter.ItemClick -= DeviceOnItemClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.ItemClick += DeviceOnItemClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.DataSet -= DataSet; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.DataSet += DataSet; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.DataUpdated -= DataUpdated; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.DataUpdated += DataUpdated; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.DisableViewPager -= DisableParentViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.DisableViewPager += DisableParentViewPager; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.ItemsChanged -= OnItemsChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.ItemsChanged += OnItemsChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                // Subscribe to SelectionChanged to update controller buttons when selection changes
                                try { myDataAdapter.SelectionChanged -= OnSelectionChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myDataAdapter.SelectionChanged += OnSelectionChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                }

                                myDataAdapter?.DataLoad(forceReload);
                        }
                        catch (Exception)
                        {
                            isInitilizing = false;
                            _isReloading = false;
                        }
                    });
                }
                else
                {
                    isInitilizing = false;
                    _isReloading = false;
                }
            }
            catch (Exception)
            {
                isInitilizing = false;
                _isReloading = false;
            }
        }

        private void DataUpdated(object? sender, bool e)
        {
            try
            {
                if (_isReloading) return;

                UpdateEffectButtonState();

                if (e && !_isDraggingBrightness)
                {
                    int avgBrightness = myDataAdapter.GetBrightnessAverageForSelected(myDataAdapter.GetFavoritesMode());
                    myView.FindViewById<SeekBar>(Resource.Id.seekBarDevicesControllerBrightness)!.Progress = avgBrightness;

                    UpdateTRVSeekBarFromDevices();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Updates the TRV SeekBar with the average temperature of selected TRVs.
        /// Only updates if user is not currently dragging the SeekBar.
        /// </summary>
        private void UpdateTRVSeekBarFromDevices()
        {
            try
            {
                if (_isDraggingTRVTemperature) return;
                
                var trvSeekBar = myView?.FindViewById<SeekBar>(Resource.Id.seekBarDeviceControllerTRV);
                var trvTempText = myView?.FindViewById<TextView>(Resource.Id.textViewDeviceControllerTRVTemp);
                
                if (trvSeekBar == null || trvTempText == null) return;
                
                // Only update if TRV controls are visible
                var trvLayout = myView?.FindViewById<View>(Resource.Id.linearLayoutDeviceControllerTRV);
                if (trvLayout?.Visibility != ViewStates.Visible) return;
                
                // Get visible/selected TRVs
                var visibleDevices = !string.IsNullOrEmpty(GroupFilter)
                    ? myDataAdapter.GetPageDevices()
                    : myDataAdapter.GetDevices(myDataAdapter.GetFavoritesMode());
                
                var selectedTRVs = visibleDevices
                    .Where(d => d.IsSelected && d.HasTargetTemperature)
                    .ToList();
                
                // If none selected, use all visible TRVs
                if (selectedTRVs.Count == 0)
                {
                    selectedTRVs = visibleDevices
                        .Where(d => d.HasTargetTemperature)
                        .ToList();
                }
                
                if (selectedTRVs.Count == 0) return;
                
                // Calculate average temperature
                int avgTemp = (int)Math.Round(selectedTRVs.Average(d => d.TargetTemperature));
                int trvMax = DataPoolDevices.GetTargetTemperatureMax(selectedTRVs);
                trvSeekBar.Max = trvMax;
                avgTemp = Math.Clamp(avgTemp, 0, trvMax);
                
                // Update SeekBar and text
                trvSeekBar.Progress = avgTemp;
                trvTempText.Text = $"{UnitsService.ToDisplayTemp(avgTemp)}{UnitsService.GetTempUnit()}";
                
                // Update thumb color
                if (trvSeekBar.Context != null)
                {
                    var thumbColor = GetTemperatureColor(avgTemp * 30 / Math.Max(1, trvMax), 0, 30);
                    var thumbDrawable = CreateTemperatureThumb(trvSeekBar.Context, thumbColor);
                    if (thumbDrawable != null)
                    {
                        trvSeekBar.SetThumb(thumbDrawable);
                        trvSeekBar.ThumbTintList = null;
                        trvSeekBar.ThumbOffset = 0;
                        ForceSeekBarThumbRecalculation(trvSeekBar, avgTemp);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnItemsChanged(object? sender, EventArgs e)
        {
            if (!_isReloading)
            {
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        if (myDataAdapter?.ItemCount > 0)
                        {
                            var addButton = myView?.FindViewById<Google.Android.Material.FloatingActionButton.FloatingActionButton>(Resource.Id.buttonDevicesListAdd);
                            if (addButton?.Visibility == ViewStates.Visible)
                            {
                                addButton.Visibility = ViewStates.Gone;
                                if (myView?.FindViewById<TextView>(Resource.Id.textViewDevicesListEmpty) is { } emptyText)
                                    emptyText.Visibility = ViewStates.Gone;
                            }
                        }

                        SetLayout();
                        myDataAdapter?.RefreshCardSize();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }

        private void OnSelectionChanged(object? sender, EventArgs e)
        {
            if (!_isReloading)
            {
                Activity?.RunOnUiThread(() =>
                {
                    SetLayout();
                });
            }
        }

        private void DataSet(object? sender, bool success)
        {
            try
            {
                isInitilized = success;
                isInitilizing = false;
                _isReloading = false;

                if (!success)
                {
                    UpdateLastTry = DateTime.MinValue;
                }
                else
                {
                    var dataPoolLastUpdate = DataPoolDevices.UpdateLastTime;
                    UpdateLastTime = dataPoolLastUpdate != DateTime.MinValue ? dataPoolLastUpdate : DateTime.Now;
                }

                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        // Layout must run first so margins and controller are always applied
                        SetLayout();

                        // Update Favorites Button Style
                        if (myDataAdapter != null)
                        {
                            SetFavoritesButtonStyle(myDataAdapter.GetFavoritesMode());
                            FavoritesModeChanged?.Invoke(this, myDataAdapter.GetFavoritesMode());
                        }

                        // Update discovery button visibility
                        UpdateDiscoveryButtonVisibility();

                        // Recalculate card sizes after SetLayout changed controller visibility.
                        myDataAdapter?.RefreshCardSize();

                        var loadingView = myView?.FindViewById<LinearLayout>(Resource.Id.viewLoadingDevicesList);
                        if (loadingView != null)
                        {
                            loadingView.Animate()?.Alpha(0f).SetDuration(300)?.WithEndAction(new Java.Lang.Runnable(() =>
                            {
                                loadingView.Visibility = ViewStates.Gone;
                                loadingView.Alpha = 1f;
                            }))?.Start();
                        }

                        // Re-attach adapters and make content visible after a short delay
                        ShowRecyclerViews();
                    }
                    catch (Exception)
                    {
                        _isReloading = false;
                    }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
