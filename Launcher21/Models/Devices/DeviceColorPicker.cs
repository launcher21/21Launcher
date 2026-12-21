using Android.Content;
using Android.Graphics;
using Launcher21.Layout;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Shared color / white tone picker for one or many devices (tiles, overview, list, groups).
    /// </summary>
    public static class DeviceColorPicker
    {
        public static void Show(Context context, string deviceId, Action<Color>? onColorChanged = null)
        {
            var device = DataPoolDevices.GetDevice(deviceId);
            if (device == null) return;
            Show(context, new List<DeviceItem> { device }, onColorChanged is null ? null : c => onColorChanged(c.RGB));
        }

        public static void Show(Context context, IReadOnlyList<DeviceItem> targets, Action<ColorRGBW>? onSelected = null, bool autoClose = false, Action<DeviceItem>? beforeApply = null)
        {
            try
            {
                var device = targets.FirstOrDefault();
                if (device == null) return;
                if (!device.IsColorOrCtLight) return;

                bool isCt = targets.All(d => d.Type == DeviceType.LightCT);
                var currentColor = device.LightColor.A == 0 ? Color.White : device.LightColor;
                var colorList = new AppSettingValues().GetLEDColorSelectionBoxList();
                if (isCt)
                    colorList = colorList.Where(i => i.ID >= 1 && i.ID <= 6).ToList();

                var rgbw = targets.Where(d => d.Type == DeviceType.LightRGBW).ToList();
                var dimmable = targets.Where(d => d.SupportsBrightness && !d.HideBrightnessSlider).ToList();

                var picker = new SimpleSelectionBoxColor(
                    context,
                    context.GetString(isCt ? Resource.String.MsgSelectWhiteTone : Resource.String.SelectColor),
                    colorList,
                    currentColor,
                    Color.Transparent,
                    AppLayout.AppModeValue.light,
                    smallItems: false,
                    showTitle: false,
                    showWhiteIntensity: rgbw.Count > 0,
                    whiteIntensity: rgbw.Count > 0 ? rgbw[0].LightWhiteIntensity : 0,
                    showForeBackSelection: false,
                    autoCloseOnSelection: autoClose,
                    minBrightness: 0.35f,
                    maxBrightness: 1f,
                    showBrightness: dimmable.Count > 0,
                    brightness: dimmable.Count > 0 ? (int)Math.Round(dimmable.Average(d => (double)d.LightBrightness)) : device.LightBrightness,
                    showColorWheel: !isCt);

                if (targets.Count == 1)
                    AddDevicePresetsTab(context, picker, device);
                picker.ColorSelected += (sender, colorValues) =>
                {
                    foreach (var d in targets)
                    {
                        beforeApply?.Invoke(d);
                        DataPoolDevices.SetColor(d.ID, colorValues);
                        if (colorValues.Brightness >= 0 && d.SupportsBrightness && !d.HideBrightnessSlider)
                            DataPoolDevices.SetBrightness(d.ID, (byte)Math.Max(1, colorValues.Brightness));
                    }
                    onSelected?.Invoke(colorValues);
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        internal static void AddDevicePresetsTab(Context context, SimpleSelectionBoxColor picker, DeviceItem device)
        {
            if (DataPoolDevices.SupportsColorPresets(device) && context is Android.App.Activity hostActivity)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var all = await DataPoolDevices.GetDevicePresets(device.ID);
                        var names = all
                            .Where(p => !p.IsDynamic && DataPoolDevices.IsPresetForDevice(device, p))
                            .Select(p => p.Name)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .OrderBy(n => n)
                            .ToList();
                        if (names.Count == 0) return;
                        hostActivity.RunOnUiThread(() =>
                            picker.AddPresetsTab(context.GetString(Resource.String.SelectColor), context.GetString(Resource.String.TabPresets), names, name =>
                            {
                                var preset = device.Presets.FirstOrDefault(p => !p.IsDynamic &&
                                    string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) &&
                                    DataPoolDevices.IsPresetForDevice(device, p));
                                if (preset != null) DataPoolDevices.SetPreset(device.ID, preset.Id);
                            }));
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }
    }
}
