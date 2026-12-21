using Android.Content.Res;
using Android.Views;
using Launcher21.Layout;
using Launcher21.Models.Devices;

namespace Launcher21
{
    public partial class DevicesList
    {
        private void NeoButtonTouchEvent(object? sender, View.TouchEventArgs args)
        {
            try
            {
                switch (args.Event!.Action)
                {
                    case MotionEventActions.Down:
                        if (sender is NeoShapeView pressedShape)
                        {
                            pressedShape.Inset = true;
                            pressedShape.GetChildAt(0)!.ScaleX = 0.9f;
                            pressedShape.GetChildAt(0)!.ScaleY = 0.9f;
                        }
                        break;
                    case MotionEventActions.Up:
                    case MotionEventActions.Cancel:
                        if (sender is NeoShapeView releasedShape)
                        {
                            releasedShape.Inset = false;
                            releasedShape.GetChildAt(0)!.ScaleX = 1f;
                            releasedShape.GetChildAt(0)!.ScaleY = 1f;
                        }
                        break;
                }
                // Allow Click/LongClick events to be processed
                args.Handled = false;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ShowSelectDeviceHint() =>
            Android.Widget.Toast.MakeText(Activity,
                Resources?.GetString(Resource.String.PleaseSelectDevice) ?? "Please select a device",
                Android.Widget.ToastLength.Short)?.Show();

        private void ButtonSelectAllClick(object? sender, View.TouchEventArgs args)
        {
            try
            {
                if (args.Event!.Action == MotionEventActions.Down)
                {
                    if (myDataAdapter == null) return;

                    var visibleDevices = myDataAdapter.GetPageDevices();
                    // Offline devices can never be selected, so exclude them from the toggle check.
                    // Otherwise hasUnselected is always true and "Deselect All" is never reached.
                    var selectableDevices = visibleDevices.Where(x => x.IsOnline && DataPoolDevices.IsControllerSelectable(x)).ToList();

                    bool hasUnselected = selectableDevices.Count == 0 || selectableDevices.Exists(x => !x.IsSelected);

                    myDataAdapter.SetSelectedAll(hasUnselected, myDataAdapter.GetFavoritesMode());
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonEffectsClick(object? sender, View.TouchEventArgs args)
        {
            try
            {
                if (args.Event!.Action == MotionEventActions.Down)
                {
                    if (myDataAdapter == null) return;

                    var selectedDevices = myDataAdapter.GetPageDevices().Where(d => d.IsSelected).ToList();
                    if (selectedDevices.Count == 0)
                    {
                        if (!string.IsNullOrEmpty(GroupFilter))
                            ShowSelectDeviceHint();
                        return;
                    }

                    var activeDevices = selectedDevices.Where(LightEffectEngine.IsAnyEffectActive).ToList();
                    if (activeDevices.Count > 0)
                    {
                        LightEffectEngine.StopAllEffects(activeDevices);
                        return;
                    }

                    DeviceEffectPicker.Show(Activity, selectedDevices);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonColorClick(object sender, View.TouchEventArgs args)
        {
            try
            {
                if (args.Event!.Action == MotionEventActions.Down)
                {
                    if (myDataAdapter == null) return;

                    AppSettingValues myColors = new AppSettingValues();
                    List<SimpleSelectionBoxItem> myItems = myColors.GetLEDColorSelectionBoxList();

                    SimpleSelectionBoxColor mySelBox = new SimpleSelectionBoxColor(
                        Activity!, 
                        Resources!.GetString(Resource.String.MsgSelectColor),
                        myItems, 
                        LastSetColor, 
                        Android.Graphics.Color.Transparent, 
                        AppLayout.AppModeValue.light, 
                        false, 
                        false, 
                        myDataAdapter.GetSelectedIncludesRGBW(myDataAdapter.GetFavoritesMode()), 
                        myDataAdapter.GetWhiteIntensityAverageForSelected(myDataAdapter.GetFavoritesMode()), 
                        showForeBackSelection: false,
                        minBrightness: 0.35f,
                        maxBrightness: 1f,
                        showBrightness: true,
                        brightness: myDataAdapter.GetBrightnessAverageForSelected(myDataAdapter.GetFavoritesMode())
                    );
                    mySelBox.ColorSelected += ColorPickerColorSelected;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonColorOrCTClick(object? sender, View.TouchEventArgs args)
        {
            if (args.Event!.Action != MotionEventActions.Down) return;
            if (myDataAdapter == null) return;

            var visible = myDataAdapter.GetPageDevices();
            var devices = visible.Where(d => d.IsSelected).ToList();

            bool isFiltered = !string.IsNullOrEmpty(GroupFilter);
            if (devices.Count == 0)
            {
                if (isFiltered)
                {
                    ShowSelectDeviceHint();
                    return;
                }
                devices = visible;
            }

            bool hasRGB = devices.Any(d => d.SupportsColor);
            if (hasRGB)
                ButtonColorClick(sender!, args);
            else
                ButtonWhiteToneClick(sender!, args);
        }

        private void ButtonWhiteToneClick(object sender, View.TouchEventArgs args)
        {
            try
            {
                if (args.Event?.Action != MotionEventActions.Down) return;
                if (myDataAdapter == null) return;

                // Color temperature presets: (mireds, display name, background hex color)
                var presets = new (int Mireds, string Name, string Bg)[]
                {
                    (153, "", "#FFFFFF"),
                    (200, "", "#FFF4E5"),
                    (250, "", "#FFE8CC"),
                    (333, "", "#FFD1A0"),
                    (370, "", "#FFBE7A"),
                    (454, "", "#FFA852"),
                };

                // Pre-select the preset closest to the current CT of a selected CT light
                int currentCT = myDataAdapter.GetPageDevices()
                    .Where(d => d.Type is DeviceType.LightCT or DeviceType.LightRGBCT)
                    .Select(d => d.LightColorTemperature)
                    .FirstOrDefault(ct => ct > 0);

                var items = presets.Select((p, i) => new SimpleSelectionBoxItem(
                    id:              i,
                    title:           p.Name,
                    key:             p.Mireds.ToString(),
                    selected:        currentCT > 0 && presets.MinBy(x => Math.Abs(x.Mireds - currentCT)).Mireds == p.Mireds,
                    image:           null,
                    subTitle:        "",
                    colorBackground: p.Bg,
                    colorGradient:   p.Bg
                )).ToList();

                if (Activity is null) return;
                var selBox = new SimpleSelectionBox(
                    Activity,
                    Resources.GetString(Resource.String.MsgSelectWhiteTone),
                    items,
                    AppLayout.AppModeValue.light,
                    smallItems: false,
                    largeItems: false
                );

                selBox.ItemSelected += (_, item) =>
                {
                    if (item != null && int.TryParse(item.Key, out int mireds))
                        myDataAdapter.SetColorTemperatureForSelected(mireds, myDataAdapter.GetFavoritesMode());
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void ButtonPresetsClick(object? sender, View.TouchEventArgs args)
        {
            try
            {
                if (args.Event?.Action == MotionEventActions.Down)
                {
                    if (myDataAdapter == null || Activity is null) return;

                    var visible = myDataAdapter.GetPageDevices();
                    bool isFiltered = !string.IsNullOrEmpty(GroupFilter);

                    if (isFiltered && !visible.Exists(x => x.IsSelected))
                    {
                        ShowSelectDeviceHint();
                        return;
                    }

                    var selectedDevices = visible.Where(d => d.IsSelected).ToList();
                    var ownListDevices = selectedDevices.Where(DataPoolDevices.HasOwnPresetList).ToList();
                    string namedPresetTab = string.Join(" / ", selectedDevices
                        .Where(d => !DataPoolDevices.HasOwnPresetList(d))
                        .Select(DataPoolDevices.GetPresetSourceName)
                        .Distinct());

                    // For the preset editor: pre-select all devices of the current group view (when filtered),
                    // not just the individually selected ones
                    var preselectedIds = isFiltered && visible.Count > 0
                        ? visible.Select(d => d.ID).ToList()
                        : null;

                    // Show dialog immediately with generic preset slots 1-9
                    // Slots 1-3 mirror the landscape preset buttons: use saved name if defined
                    var presetItems = Enumerable.Range(1, SwitchPresetContainer.MaxPresets).Select(i =>
                    {
                        var saved = _switchPresetContainer?.GetPreset(i);
                        string label = saved?.IsDefined == true ? saved.Name : i.ToString();
                        string subTitle = saved?.IsDefined == true ? "" : Resources!.GetString(Resource.String.PresetNotDefined)!;
                        return new SimpleSelectionBoxItem(i, label, i.ToString(), subTitle: subTitle, category: "internal");
                    }).ToList<SimpleSelectionBoxItem>();

                    IList<(string Key, string Label)>? filterCategories =
                        [("internal", Resources!.GetString(Resource.String.FilterInternal)!)];
                    string? defaultFilterKey = "internal";

                    var presetDialog = new SimpleSelectionBox(
                        Activity,
                        Resources.GetString(Resource.String.MsgSelectPreset),
                        presetItems,
                        filterCategories: filterCategories,
                        defaultFilterKey: defaultFilterKey,
                        hint: Resources.GetString(Resource.String.SwitchPresetHint),
                        hintFilterKey: "internal",
                        dialogSize: AppDimension.PopUpDialogSize.Medium,
                        fitAllItems: true
                    );
                    var selectedIds = selectedDevices.Count > 0
                        ? selectedDevices.Select(d => d.ID).ToList()
                        : preselectedIds;
                    presetDialog.ItemSelected += (_, item) =>
                    {
                        try
                        {
                            if (item is null) return;

                            // Slots 1-9: if undefined open editor on click, otherwise apply
                            // Pass the group-popup selected device IDs so they are pre-selected in the editor
                            if (item.ID >= 1 && item.ID <= SwitchPresetContainer.MaxPresets)
                            {
                                var preset = _switchPresetContainer?.GetPreset(item.ID);
                                if (preset?.IsDefined != true)
                                {
                                    OpenSwitchPresetEditor(item.ID, selectedIds);
                                    return;
                                }
                                ApplySwitchPreset(preset);
                                return;
                            }

                            // Named internal presets (Hue scenes etc.) or WLED presets
                            if (myDataAdapter != null)
                            {
                                if (!string.IsNullOrEmpty(item.Key))
                                    myDataAdapter.SetPresetByNameForSelected(item.Key, false);
                                else if (item.ID > 0)
                                    myDataAdapter.SetPresetForSelected(item.ID, myDataAdapter.GetFavoritesMode());
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    };
                    presetDialog.ItemLongSelected += (_, item) =>
                    {
                        // Only slots 1-9 (internal preset slots) support long-press to open editor
                        // Pass the devices selected in the group popup as the pre-selection
                        if (item.ID >= 1 && item.ID <= SwitchPresetContainer.MaxPresets)
                            OpenSwitchPresetEditor(item.ID, selectedIds);
                    };

                    // Load named presets (Hue scenes) in the background and append to internal tab
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var groupedPresets = await myDataAdapter.GetPresetsForSelectedGrouped(false);
                            if (groupedPresets.Count == 0) return;

                            int idx = 10;
                            var namedItems = new List<SimpleSelectionBoxItem>();
                            foreach (var entry in groupedPresets)
                            {
                                string subTitle = entry.GroupLabels.Count > 0
                                    ? $"({string.Join(", ", entry.GroupLabels)})"
                                    : "";
                                namedItems.Add(new SimpleSelectionBoxItem(
                                    idx++,
                                    entry.Name,
                                    entry.Name,
                                    false,
                                    null,
                                    subTitle,
                                    category: "scenes"
                                ));
                            }

                            Activity?.RunOnUiThread(() =>
                                presetDialog.AddFilterTab("scenes", namedPresetTab, namedItems));
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });

                    // Sources with their own preset list get one tab per source
                    int ownIdOffset = 0;
                    foreach (var sourceGroup in ownListDevices.GroupBy(DataPoolDevices.GetPresetSourceName))
                    {
                        var sourceDevices = sourceGroup.ToList();
                        string tabKey = "src:" + sourceGroup.Key;
                        string tabLabel = sourceGroup.Key;
                        int idBase = ownIdOffset;
                        ownIdOffset += 1000;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var nameToDevice = new Dictionary<string, DeviceItem>(StringComparer.OrdinalIgnoreCase);
                                foreach (var device in sourceDevices)
                                {
                                    var devicePresets = await DataPoolDevices.GetDevicePresets(device.ID, forceRefresh: true);
                                    foreach (var p in devicePresets)
                                    {
                                        if (!nameToDevice.ContainsKey(p.Name))
                                            nameToDevice[p.Name] = device;
                                    }
                                }

                                var sourceItems = nameToDevice
                                    .OrderBy(kvp => kvp.Key)
                                    .Select((kvp, i) => new SimpleSelectionBoxItem(
                                        -(idBase + i + 1),
                                        kvp.Key,
                                        kvp.Key,
                                        category: tabKey
                                    ))
                                    .ToList<SimpleSelectionBoxItem>();

                                if (sourceItems.Count == 0) return;

                                Activity?.RunOnUiThread(() =>
                                    presetDialog.AddFilterTab(tabKey, tabLabel, sourceItems));
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        });
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void PresetSelected(object? sender, SimpleSelectionBoxItem item)
        {
            try
            {
                if (item is null) return;

                // Slots 1-9: if undefined open editor on click, otherwise apply
                if (item.ID >= 1 && item.ID <= SwitchPresetContainer.MaxPresets)
                {
                    var preset = _switchPresetContainer?.GetPreset(item.ID);
                    if (preset?.IsDefined != true)
                    {
                        OpenSwitchPresetEditor(item.ID);
                        return;
                    }
                    ApplySwitchPreset(preset);
                    return;
                }

                // Named internal presets (Hue scenes etc.) or WLED presets
                if (myDataAdapter != null)
                {
                    if (!string.IsNullOrEmpty(item.Key))
                        myDataAdapter.SetPresetByNameForSelected(item.Key, false);
                    else if (item.ID > 0)
                        myDataAdapter.SetPresetForSelected(item.ID, myDataAdapter.GetFavoritesMode());
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ColorPickerColorSelected(object? sender, ColorRGBW colorValues)
        {
            try
            {
                LastSetColor = colorValues.RGB;
                LastSetWhiteIntensity = colorValues.WhiteIntensity;
                var colorImage = myView.FindViewById<ImageView>(Resource.Id.imageViewDeviceControllerColor);
                if (colorImage is not null)
                {
                    colorImage.ImageTintList = ColorStateList.ValueOf(LastSetColor);
                    colorImage.SetColorFilter(LastSetColor);
                }

                if (myDataAdapter == null) return;

                // Set WLED effect to Solid (0) when a color is selected
                myDataAdapter.SetEffectForSelected(0, myDataAdapter.GetFavoritesMode());
                myDataAdapter.SetColorForSelected(colorValues, myDataAdapter.GetFavoritesMode());

                // Apply brightness if set via the brightness slider
                if (colorValues.Brightness >= 0)
                    myDataAdapter.SetBrightnessForSelected((byte)colorValues.Brightness, myDataAdapter.GetFavoritesMode());

                // If the chosen color is one of the 6 white tones, also apply the matching
                // color temperature to any selected CT lights in the current view.
                int mireds = GetMiredsForColor(colorValues.RGB);
                if (mireds > 0)
                    myDataAdapter.SetColorTemperatureForSelected(mireds, myDataAdapter.GetFavoritesMode());
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ButtonPowerClick(object? sender, View.TouchEventArgs args)
        {
            try
            {
                if (args.Event?.Action == MotionEventActions.Down)
                {
                    if (myDataAdapter == null) return;
                    
                    myDataAdapter.SwitchPowerForSelected(myDataAdapter.GetFavoritesMode());
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
