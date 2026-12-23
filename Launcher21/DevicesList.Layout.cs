using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.FloatingActionButton;
using Launcher21.Models.Devices;

namespace Launcher21
{
    public partial class DevicesList
    {
        private bool _fabMenuOpen;
        private const int FabMenuAnimationMs = 150;

        private void SetFabChildrenTag(string tag)
        {
            if (myView == null) return;
            var add = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListAdd);
            var fav = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListFavorites);
            var grp = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListGroups);
            if (add != null) add.Tag = tag;
            if (fav != null) fav.Tag = tag;
            if (grp != null) grp.Tag = tag;
            if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListLocation) is { } loc) loc.Tag = tag;
        }

        private bool GetShowGroups() => mySettings != null && DevicesGroupingSettings.Get(mySettings, _viewType, _groupFilter);

        private void UpdateGroupsFabStyle()
        {
            var grp = myView?.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListGroups);
            if (grp == null || mySettings == null || AppLayout.AppStyle == null) return;
            bool on = GetShowGroups();
            grp.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(on ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText);
        }

        private void FabGroupsClick(object? sender, EventArgs e)
        {
            try
            {
                FabMenuShow(false, true);
                if (mySettings == null || myDataAdapter == null) return;
                _mainHandler.PostDelayed(() =>
                {
                    try
                    {
                        if (mySettings == null || myDataAdapter == null) return;
                        DevicesGroupingSettings.Set(mySettings, _viewType, _groupFilter, !GetShowGroups());
                        UpdateGroupsFabStyle();
                        myDataAdapter.DataLoad(false, false);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }, FabMenuAnimationMs + 50);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private bool HasGroups()
        {
            try
            {
                var items = myDataAdapter?.GetDevices();
                return items != null && items.Any(x => x.Group != DeviceGroup.None || !string.IsNullOrEmpty(x.CustomGroupName));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
        }

        private void FabMenuClick(object? sender, EventArgs e)
        {
            if (FavoritesFabOnly)
            {
                SwitchFavorites(sender, e);
                return;
            }
            FabMenuShow(!_fabMenuOpen, true);
        }

        private void FabFavoritesClick(object? sender, EventArgs e)
        {
            FabMenuShow(false, true);
            _mainHandler.PostDelayed(() => SwitchFavorites(sender, e), FabMenuAnimationMs + 50);
        }

        private void FabAddClick(object? sender, EventArgs e)
        {
            FabMenuShow(false, true);
            _mainHandler.PostDelayed(() => ButtonAddDevicesClick(sender, e), FabMenuAnimationMs + 50);
        }

        private void FabLocationClick(object? sender, EventArgs e)
        {
            FabMenuShow(false, true);
            _mainHandler.PostDelayed(async () =>
            {
                try
                {
                    if (Context is not { } ctx) return;
                    var id = await Launcher21.Settings.DiscoveryLocationAssignment.SelectLocationAsync(ctx, ctx.GetString(Resource.String.LocationSelect));
                    if (id is not null)
                        DeviceLocations.SetActive(id);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, FabMenuAnimationMs + 50);
        }

        private void FabMenuShow(bool show, bool animate)
        {
            try
            {
                if (myView == null) return;
                var add = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListAdd);
                var fav = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListFavorites);
                var grp = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListGroups);
                var loc = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListLocation);
                if (add == null || fav == null || grp == null) return;
                _fabMenuOpen = show;
                if (show) UpdateGroupsFabStyle();

                float move = AppLayout.AppStyle!.FAButtonSize * 1.25f;
                bool hasLocations = DeviceLocations.GetAll().Count > 1;
                if (loc != null)
                {
                    if (show && hasLocations)
                    {
                        float locY = -move * (HasGroups() ? 3 : 2);
                        loc.Visibility = ViewStates.Visible;
                        if (animate) loc.Animate()?.TranslationY(locY)?.Alpha(1f)?.SetDuration(150)?.Start();
                        else { loc.TranslationY = locY; loc.Alpha = 1f; }
                        Launcher21.Controls.FabMenuLabels.Show(loc, loc.Context?.GetString(Resource.String.LocationSelect), locY, animate);
                    }
                    else if (animate && loc.Visibility == ViewStates.Visible)
                    {
                        Launcher21.Controls.FabMenuLabels.Hide(loc);
                        loc.Animate()?.TranslationY(0)?.Alpha(0f)?.SetDuration(150)?.WithEndAction(new Java.Lang.Runnable(() => { if (!_fabMenuOpen) loc.Visibility = ViewStates.Gone; }))?.Start();
                    }
                    else { Launcher21.Controls.FabMenuLabels.Hide(loc, false); loc.TranslationY = 0; loc.Visibility = ViewStates.Gone; }
                }
                if (show)
                {
                    bool hasGroups = HasGroups();
                    float addY = -move * ((hasGroups ? 3 : 2) + (hasLocations ? 1 : 0));
                    add.Visibility = ViewStates.Visible;
                    fav.Visibility = ViewStates.Visible;
                    grp.Visibility = hasGroups ? ViewStates.Visible : ViewStates.Gone;
                    if (animate)
                    {
                        if (hasGroups) grp.Animate()?.TranslationY(-move * 2)?.Alpha(1f)?.SetDuration(150)?.Start();
                        add.Animate()?.TranslationY(addY)?.Alpha(1f)?.SetDuration(150)?.Start();
                        fav.Animate()?.TranslationY(-move)?.Alpha(1f)?.SetDuration(150)?.Start();
                    }
                    else
                    {
                        if (hasGroups) { grp.TranslationY = -move * 2; grp.Alpha = 1f; }
                        add.TranslationY = addY; add.Alpha = 1f;
                        fav.TranslationY = -move; fav.Alpha = 1f;
                    }
                    var ctx = add.Context;
                    Launcher21.Controls.FabMenuLabels.Show(add, ctx?.GetString(Resource.String.FabLabelAddNewDevices), addY, animate);
                    Launcher21.Controls.FabMenuLabels.Show(fav, ctx?.GetString(Resource.String.PageIconFavorites), -move, animate);
                    if (hasGroups) Launcher21.Controls.FabMenuLabels.Show(grp, ctx?.GetString(Resource.String.PageIconGroup), -move * 2, animate);
                    else Launcher21.Controls.FabMenuLabels.Hide(grp, false);
                }
                else if (animate)
                {
                    Launcher21.Controls.FabMenuLabels.Hide(grp);
                    Launcher21.Controls.FabMenuLabels.Hide(add);
                    Launcher21.Controls.FabMenuLabels.Hide(fav);
                    grp.Animate()?.TranslationY(0)?.Alpha(0f)?.SetDuration(150)?.WithEndAction(new Java.Lang.Runnable(() => { if (!_fabMenuOpen) grp.Visibility = ViewStates.Gone; }))?.Start();
                    add.Animate()?.TranslationY(0)?.Alpha(0f)?.SetDuration(150)?.WithEndAction(new Java.Lang.Runnable(() => { if (!_fabMenuOpen) add.Visibility = ViewStates.Gone; }))?.Start();
                    fav.Animate()?.TranslationY(0)?.Alpha(0f)?.SetDuration(150)?.WithEndAction(new Java.Lang.Runnable(() => { if (!_fabMenuOpen) fav.Visibility = ViewStates.Gone; }))?.Start();
                }
                else
                {
                    Launcher21.Controls.FabMenuLabels.Hide(grp, false);
                    Launcher21.Controls.FabMenuLabels.Hide(add, false);
                    Launcher21.Controls.FabMenuLabels.Hide(fav, false);
                    grp.TranslationY = 0; grp.Visibility = ViewStates.Gone;
                    add.TranslationY = 0; add.Visibility = ViewStates.Gone;
                    fav.TranslationY = 0; fav.Visibility = ViewStates.Gone;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Init()
        {
            if (myView == null) return;

            try
            {
                // Handle null myParentPage (parameterless constructor case)
                string settingsKey = myParentPage is not null 
                    ? "SettingsDevices" + myParentPage.ModuleID 
                    : "SettingsDevicesDefault";
                mySettings = new SimpleStorage(settingsKey);

                if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListFavorites) is { } favBtn1) try { favBtn1.Click -= FabFavoritesClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListFavorites) is { } favBtn2) favBtn2.Click += FabFavoritesClick;

                if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListGroups) is { } fabGrp1) try { fabGrp1.Click -= FabGroupsClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListGroups) is { } fabGrp2) fabGrp2.Click += FabGroupsClick;
                if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListLocation) is { } fabLoc) { fabLoc.Click -= FabLocationClick; fabLoc.Click += FabLocationClick; }
                if (myView.FindViewById<AndroidX.SwipeRefreshLayout.Widget.SwipeRefreshLayout>(Resource.Id.swipeContainerDeviceList) is { } swipe)
                {
                    global::Launcher21.AppLayout.SetSwipeColor(swipe);
                    swipe.Refresh -= RefreshSwipeEvent;
                    swipe.Refresh += RefreshSwipeEvent;
                }

                if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListAdd) is { } fabAdd1)
                if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceListAdd) is { } fabAdd2) fabAdd2.Click += FabAddClick;

                if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceList) is { } fabMenu1) try { fabMenu1.Click -= FabMenuClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                if (myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceList) is { } fabMenu2) fabMenu2.Click += FabMenuClick;

                if (myView.FindViewById<FloatingActionButton>(Resource.Id.buttonDevicesListAdd) is { } addBtn1) try { addBtn1.Click -= ButtonAddDevicesClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                if (myView.FindViewById<FloatingActionButton>(Resource.Id.buttonDevicesListAdd) is { } addBtn2) addBtn2.Click += ButtonAddDevicesClick;

                InitDeviceControl();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private bool _showTrvSlider;

        /// <summary>
        /// Toggle button size: slider row height (minus the neumorphic shadow margin), capped to the controller button size.
        /// Returns 0 while the row is not yet measured.
        /// </summary>
        private int GetSliderToggleSize()
        {
            int rowHeight = myView?.FindViewById<View>(Resource.Id.linearLayoutDeviceControllerControlContent)?.Height ?? 0;
            if (rowHeight <= 0) return 0;

            int size = (int)(rowHeight * 0.9f);
            int maxSize = AppLayout.AppStyle?.ControllerButtonMaxSize ?? 0;
            return maxSize > 0 ? Math.Min(size, maxSize) : size;
        }

        private void SliderToggleClick(object? sender, EventArgs e)
        {
            _showTrvSlider = !_showTrvSlider;
            SetLayout();
        }

        private void UpdateEffectButtonState()
        {
            try
            {
                if (myView?.FindViewById<View>(Resource.Id.rectButtonDeviceControllerEffect) is not NeoShapeView effectShape || myDataAdapter == null) return;
                bool effectActive = myDataAdapter.GetPageDevices().Any(d => d.IsSelected && LightEffectEngine.IsAnyEffectActive(d));
                effectShape.Inset = effectActive;
                if (effectShape.ChildCount > 0 && effectShape.GetChildAt(0) is { } icon)
                {
                    icon.ScaleX = effectActive ? 0.9f : 1f;
                    icon.ScaleY = effectActive ? 0.9f : 1f;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetLayout()
        {
            if (myView == null) return;

            try
            {
                ConstraintLayout? myLightsControl = myView.FindViewById<ConstraintLayout>(Resource.Id.viewDeviceListController);
                var rvDeviceList = myView.FindViewById<View>(Resource.Id.swipeContainerDeviceList);
                ConstraintLayout.LayoutParams? lp2 = rvDeviceList?.LayoutParameters as ConstraintLayout.LayoutParams;

                // Dynamic visibility based on content
                bool showControls = false;
                bool hasColor = false;
                bool hasBrightness = false;
                bool hasDevices = false;
                bool hasTRV = false;
                bool hasNonTRV = false;
                List<DeviceItem> devicesToCheck = [];


                if (myDataAdapter != null)
                {
                    var allDevices = myDataAdapter.GetDevices();
                    var visibleDevices = myDataAdapter.GetPageDevices();

                    // Use visible devices if available, otherwise fall back to all devices
                    devicesToCheck = visibleDevices.Count > 0 ? visibleDevices : allDevices;

                    // When GroupFilter is active, filter the devices list manually if GetVisibleDevices is empty
                    if (!string.IsNullOrEmpty(GroupFilter) && visibleDevices.Count == 0 && allDevices.Count > 0)
                    {
                        devicesToCheck = allDevices.Where(d => string.Equals(d.CustomGroupName, GroupFilter, StringComparison.OrdinalIgnoreCase)).ToList();
                    }

                    hasDevices = devicesToCheck.Count > 0;

                    // Narrow to selected devices for controller capabilities;
                    // fall back to all candidates when nothing is selected
                    var selectedDevices = devicesToCheck.Where(d => d.IsSelected).ToList();
                    if (selectedDevices.Count > 0)
                        devicesToCheck = selectedDevices;

                    if (hasDevices)
                    {
                        // Check if device is switchable (not sensor/climate, but target-temperature devices are allowed)
                        if (devicesToCheck.Any(d => DataPoolDevices.IsControllerSelectable(d) &&
                            (d.Category != "climate" || d.HasTargetTemperature)))
                        {
                            showControls = true;
                        }

                        hasColor = devicesToCheck.Any(d => d.SupportsColor);
                        hasBrightness = devicesToCheck.Any(d => d.SupportsBrightness && !d.HideBrightnessSlider);
                        hasTRV = devicesToCheck.Any(d => d.HasTargetTemperature);
                        // Only devices that actually need the brightness slider count; plain switches do not
                        hasNonTRV = devicesToCheck.Any(d => !d.HasTargetTemperature && d.SupportsBrightness && !d.HideBrightnessSlider);
                    }
                }

                // Update individual buttons visibility
                var btnEffect = myView.FindViewById<View>(Resource.Id.rectButtonDeviceControllerEffect);
                var btnPresets = myView.FindViewById<View>(Resource.Id.rectButtonDeviceControllerPresets);
                var btnColor = myView.FindViewById<View>(Resource.Id.rectButtonDeviceControllerColor);
                var layoutBrightness = myView.FindViewById<View>(Resource.Id.linearLayoutDevicesControllerBrightness);
                var layoutTRV = myView.FindViewById<View>(Resource.Id.linearLayoutDeviceControllerTRV);
                var layoutLights = myView.FindViewById<View>(Resource.Id.linearLayoutDeviceControllerLights);

                if (btnEffect != null) btnEffect.Visibility = hasColor ? ViewStates.Visible : ViewStates.Gone;
                UpdateEffectButtonState();
                if (btnPresets != null) btnPresets.Visibility = hasColor ? ViewStates.Visible : ViewStates.Gone;
                if (btnColor != null) btnColor.Visibility = hasColor ? ViewStates.Visible : ViewStates.Gone;

                // Toggle between Brightness slider and TRV slider (mutually exclusive)
                if (layoutBrightness != null && layoutTRV != null)
                {
                    bool isTabletToggle = AppLayout.AppSize?.IsTablet ?? false;
                    var circleToggle = myView.FindViewById<View>(Resource.Id.circleButtonDeviceControllerSliderToggle);
                    var iconToggle = myView.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceControllerSliderToggleIcon);
                    // Tablet: neumorphic circle button; phone: plain icon button
                    var toggle = isTabletToggle ? circleToggle : iconToggle;
                    var inactiveToggle = isTabletToggle ? (View?)iconToggle : circleToggle;
                    if (inactiveToggle != null) inactiveToggle.Visibility = ViewStates.Gone;
                    bool needBoth = hasTRV && hasNonTRV;
                    if (toggle != null)
                    {
                        toggle.Visibility = needBoth ? ViewStates.Visible : ViewStates.Gone;
                        int toggleIcon = _showTrvSlider ? Resource.Drawable.FABBrightness : Resource.Drawable.devicethermometer;
                        if (isTabletToggle)
                            myView.FindViewById<ImageView>(Resource.Id.imageViewDeviceControllerSliderToggle)?.SetImageResource(toggleIcon);
                        else
                            iconToggle?.SetImageResource(toggleIcon);
                        toggle.Click -= SliderToggleClick;
                        toggle.Click += SliderToggleClick;
                    }

                    // Size the toggle to the slider row and keep the sliders clear of it
                    int toggleSize = needBoth ? GetSliderToggleSize() : 0;
                    int sliderEndMargin = needBoth ? toggleSize + (int)(4 * Resources!.DisplayMetrics!.Density) : 0;
                    if (toggle != null && needBoth && toggleSize > 0 && toggle.LayoutParameters is { } toggleLp
                        && (toggleLp.Width != toggleSize || toggleLp.Height != toggleSize))
                    {
                        toggleLp.Width = toggleSize;
                        toggleLp.Height = toggleSize;
                        toggle.LayoutParameters = toggleLp;
                    }
                    if (needBoth && toggleSize == 0)
                    {
                        // Row not measured yet: re-run once the layout is available
                        myView.FindViewById<View>(Resource.Id.linearLayoutDeviceControllerControlContent)?.Post(SetLayout);
                    }
                    foreach (var sliderLayout in new[] { layoutBrightness, layoutTRV })
                    {
                        if (sliderLayout.LayoutParameters is ViewGroup.MarginLayoutParams mlp && mlp.RightMargin != sliderEndMargin)
                        {
                            mlp.RightMargin = sliderEndMargin;
                            sliderLayout.LayoutParameters = mlp;
                        }
                    }

                    if (hasTRV && (!hasNonTRV || (needBoth && _showTrvSlider)))
                    {
                        // Only TRVs selected: Show TRV temperature slider, hide brightness
                        layoutTRV.Visibility = ViewStates.Visible;
                        layoutBrightness.Visibility = ViewStates.Gone;

                        // Set average temperature of selected TRVs
                        var selectedTRVs = devicesToCheck.Where(d => d.HasTargetTemperature).ToList();
                        if (selectedTRVs.Count > 0)
                        {
                            int avgTemp = (int)Math.Round(selectedTRVs.Average(d => d.TargetTemperature));
                            var seekBar = myView.FindViewById<SeekBar>(Resource.Id.seekBarDeviceControllerTRV);
                            var textView = myView.FindViewById<TextView>(Resource.Id.textViewDeviceControllerTRVTemp);
                            int trvMax = DataPoolDevices.GetTargetTemperatureMax(selectedTRVs);
                            if (seekBar != null) { seekBar.Max = trvMax; seekBar.Progress = Math.Clamp(avgTemp, 0, trvMax); }
                            if (textView != null)
                                textView.Text = $"{UnitsService.ToDisplayTemp(avgTemp)}{UnitsService.GetTempUnit()}";
                        }
                    }
                    else if (hasBrightness)
                    {
                        // Lights with brightness: Show brightness slider, hide TRV
                        layoutTRV.Visibility = ViewStates.Gone;
                        layoutBrightness.Visibility = ViewStates.Visible;

                        if (!_isDraggingBrightness)
                        {
                            var brightnessDevices = devicesToCheck.Where(d => d.SupportsBrightness && d.IsOnline).ToList();
                            if (brightnessDevices.Count > 0)
                            {
                                int avgBrightness = (int)Math.Round(brightnessDevices.Average(d => d.LightBrightness));
                                var brightSeekBar = myView.FindViewById<SeekBar>(Resource.Id.seekBarDevicesControllerBrightness);
                                if (brightSeekBar != null) brightSeekBar.Progress = avgBrightness;
                            }
                        }
                    }
                    else
                    {
                        // No brightness support (e.g., simple switches): Hide both sliders
                        layoutTRV.Visibility = ViewStates.Gone;
                        layoutBrightness.Visibility = ViewStates.Gone;
                    }
                }
                
                bool isLandscape = AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape;
                bool hasNonSensorDevices = devicesToCheck.Any(d => d.Category != "sensor");
                var layoutSwitchPresets = myView.FindViewById<View>(Resource.Id.linearLayoutDeviceControllerSwitchPresets);
                if (layoutLights != null && layoutSwitchPresets != null)
                {
                    bool showLightControls;
                    bool showDevicePresets;

                    if (isLandscape)
                    {
                        // Landscape: show both containers simultaneously when applicable
                        showLightControls = hasColor;
                        showDevicePresets = hasNonSensorDevices;
                    }
                    else
                    {
                        // Portrait: mutually exclusive. Device presets are the fallback whenever
                        // the lights bar is not shown.
                        showLightControls = hasColor;
                        showDevicePresets = hasNonSensorDevices && !showLightControls;
                    }

                    layoutLights.Visibility = showLightControls ? ViewStates.Visible : ViewStates.Gone;
                    layoutSwitchPresets.Visibility = showDevicePresets ? ViewStates.Visible : ViewStates.Gone;

                    // The PresetsSwitch button duplicates the Preset button from the lights bar.
                    // Hide it whenever the lights bar is visible (hasColor) to avoid showing Preset twice.
                    var btnPresetsSwitch = myView.FindViewById<View>(Resource.Id.rectButtonDeviceControllerPresetsSwitch);
                    if (btnPresetsSwitch != null)
                        btnPresetsSwitch.Visibility = showDevicePresets && !showLightControls ? ViewStates.Visible : ViewStates.Gone;

                    if (showDevicePresets)
                    {
                        UpdateSwitchPresetButtonLabels();
                    }
                }
                else
                {
                    if (layoutLights != null)
                        layoutLights.Visibility = hasColor ? ViewStates.Visible : ViewStates.Gone;
                    if (layoutSwitchPresets != null)
                    {
                        bool showSwitchPresets = hasNonSensorDevices && !hasColor;
                        layoutSwitchPresets.Visibility = showSwitchPresets ? ViewStates.Visible : ViewStates.Gone;

                        var btnPresetsSwitch = myView.FindViewById<View>(Resource.Id.rectButtonDeviceControllerPresetsSwitch);
                        if (btnPresetsSwitch != null)
                            btnPresetsSwitch.Visibility = showSwitchPresets ? ViewStates.Visible : ViewStates.Gone;
                        if (showSwitchPresets) UpdateSwitchPresetButtonLabels();
                    }
                }

                var fab = myView.FindViewById<FloatingActionButton>(Resource.Id.fabActionDeviceList);
                if (fab != null)
                {
                    fab.Visibility = (hasDevices && ShowFavoritesFab) ? ViewStates.Visible : ViewStates.Gone;
                    if (fab.Visibility != ViewStates.Visible) FabMenuShow(false, false);
                }

                if (myView.FindViewById<RecyclerView>(Resource.Id.recyclerViewDeviceList) is { } rvList)
                {
                    int bottomPad = fab?.Visibility == ViewStates.Visible
                        ? (int)(88 * rvList.Resources!.DisplayMetrics!.Density)
                        : 0;
                    rvList.SetClipToPadding(false);
                    rvList.SetPadding(rvList.PaddingLeft, rvList.PaddingTop, rvList.PaddingRight, bottomPad);
                }

                if (!showControls)
                {
                    if (myLightsControl != null) myLightsControl.Visibility = ViewStates.Gone;
                    if (lp2 != null) lp2.BottomToBottom = ConstraintLayout.LayoutParams.ParentId;
                    if (lp2 != null) lp2.BottomToTop = ConstraintLayout.LayoutParams.Unset;
                    if (fab != null) fab.Tag = "";
                    SetFabChildrenTag("");
                }
                else
                {
                    if (myLightsControl != null) myLightsControl.Visibility = ViewStates.Visible;
                    ConstraintLayout.LayoutParams? lp1 = myLightsControl?.LayoutParameters as ConstraintLayout.LayoutParams;
                    if (lp1 != null) lp1.BottomToBottom = ConstraintLayout.LayoutParams.ParentId;
                    if (lp1 != null) lp1.LeftToLeft = ConstraintLayout.LayoutParams.ParentId;
                    if (lp1 != null) lp1.RightToRight = ConstraintLayout.LayoutParams.ParentId;

                    if (lp1 != null) lp1.Height = CompactMode
                        ? AppLayout.AppStyle!.ButtomControlCompactHeight 
                        : AppLayout.AppStyle!.ButtomControlHeight;

                    if (myLightsControl != null) myLightsControl.LayoutParameters = lp1;

                    if (lp2 != null && myLightsControl != null) lp2.BottomToTop = myLightsControl.Id;
                    if (lp2 != null) lp2.BottomToBottom = ConstraintLayout.LayoutParams.Unset;
                    if (fab != null) fab.Tag = CompactMode ? "bottomcontrolcompact" : "bottomcontrol";
                    SetFabChildrenTag(CompactMode ? "bottomcontrolcompact" : "bottomcontrol");
                }
                
                if (lp2 != null) lp2.TopToTop = ConstraintLayout.LayoutParams.ParentId;
                if (rvDeviceList != null && lp2 != null) rvDeviceList.LayoutParameters = lp2;

                // Orientation-dependent select/power button placement. Skipped during reload to prevent jittering.
                if (!_isReloading)
                {

                    var selectBtn = myView?.FindViewById<View>(Resource.Id.circleButtonDeviceControllerSelect);
                    var powerBtn = myView?.FindViewById<View>(Resource.Id.circleButtonDeviceControllerPower);
                    var spaceLeft = myView?.FindViewById<View>(Resource.Id.spaceDeviceControllerLeft);
                    var spaceRight = myView?.FindViewById<View>(Resource.Id.spaceDeviceControllerRight);

                    if (isLandscape)
                    {
                        // Landscape: Select on right, Power on left, Spaces visible
                        if (selectBtn?.LayoutParameters is Android.Widget.FrameLayout.LayoutParams selLp)
                        {
                            selLp.Gravity = Android.Views.GravityFlags.Bottom | Android.Views.GravityFlags.End;
                            selectBtn.LayoutParameters = selLp;
                        }
                        if (powerBtn?.LayoutParameters is Android.Widget.FrameLayout.LayoutParams pwrLp)
                        {
                            pwrLp.Gravity = Android.Views.GravityFlags.Bottom | Android.Views.GravityFlags.Start;
                            powerBtn.LayoutParameters = pwrLp;
                        }
                        if (spaceLeft != null) spaceLeft.Visibility = ViewStates.Visible;
                        if (spaceRight != null) spaceRight.Visibility = ViewStates.Visible;
                    }
                    else
                    {
                        // Portrait: Select on left, Power on right, Spaces hidden
                        if (selectBtn?.LayoutParameters is Android.Widget.FrameLayout.LayoutParams selLp)
                        {
                            selLp.Gravity = Android.Views.GravityFlags.Bottom | Android.Views.GravityFlags.Start;
                            selectBtn.LayoutParameters = selLp;
                        }
                        if (powerBtn?.LayoutParameters is Android.Widget.FrameLayout.LayoutParams pwrLp)
                        {
                            pwrLp.Gravity = Android.Views.GravityFlags.Bottom | Android.Views.GravityFlags.End;
                            powerBtn.LayoutParameters = pwrLp;
                        }
                        if (spaceLeft != null) spaceLeft.Visibility = ViewStates.Gone;
                        if (spaceRight != null) spaceRight.Visibility = ViewStates.Gone;
                    }
                    UpdateControllerButtonSizes();
                }

                if (fab != null)
                {
                    AppLayout.SetFABStyle(fab);
                    if (FavoritesFabOnly) ApplyFavoritesFabIcon(fab, myDataAdapter?.GetFavoritesMode() ?? false);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Module margins in separate try-catch to ensure they are always applied
            try
            {
                // Skip module margins in CompactMode (for dialogs) or when myParentPage is null (parameterless constructor)
                if (!CompactMode && myParentPage is not null)
                {
                    ModuleLayout myModuleLayout = new ModuleLayout();
                    ModuleMargin myViewInnerMargin = myModuleLayout.GetModuleMargins(myParentPage.PageStyle, myParentPage.PageModuleNum);
                    myModuleLayout.SetModuleLayout(myView!.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutDeviceListContent)!, myViewFrameStyle, myViewInnerMargin);
                }

                AppLayout.AppLayoutApply(myView!.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutDeviceList)!);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
