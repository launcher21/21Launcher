using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Launcher21.Helpers;

namespace Launcher21.Models.Devices
{
    internal static class DeviceControlPopup
    {
        private static string FormatTemp(float celsius) =>
            $"{UnitsService.ToDisplayTemp((int)Math.Round(celsius))}{UnitsService.GetTempUnit()}";

        public static void Show(Context context, View anchor, string deviceId, bool showPowerButton = false)
        {
            try
            {
                var device = DataPoolDevices.GetDevice(deviceId);
                if (device is null || !device.IsOnline)
                    return;
                if ((DataPoolDevices.GetDeviceFunction(device) is DeviceFunction.Fan or DeviceFunction.Humidifier
                        || (DataPoolDevices.GetDeviceFunction(device) == DeviceFunction.Generic && !device.SupportsBrightness && device.Type != DeviceType.Cover))
                    && DataPoolDevices.GetDeviceLevel(deviceId) is { } lvl)
                {
                    ShowCore(context, anchor, [deviceId], false, lvl.Value, true, showPowerButton,
                        valueMin: lvl.Min, valueMax: lvl.Max, setter: v => DataPoolDevices.SetDeviceLevel(deviceId, v));
                    return;
                }
                if (DataPoolDevices.GetDeviceVolume(deviceId) is { } volume)
                {
                    ShowCore(context, anchor, [deviceId], false, volume, true, showPowerButton,
                        setter: v => DataPoolDevices.SetDeviceVolume(deviceId, v));
                    return;
                }
                if (DataPoolDevices.SupportsValvePosition(device))
                {
                    ShowCore(context, anchor, [deviceId], false, DataPoolDevices.GetValvePosition(device), true, showPowerButton,
                        setter: v => DataPoolDevices.SetValvePosition(deviceId, v));
                    return;
                }
                if (device.Type == DeviceType.Cover)
                {
                    ShowCore(context, anchor, [deviceId], false, device.CoverPosition, true, showPowerButton,
                        stopAction: DataPoolDevices.CanStopCover(device) ? () => DataPoolDevices.StopCover(deviceId) : null);
                    return;
                }
                if (device.Type is DeviceType.Climate or DeviceType.WaterHeater)
                {
                    var range = DataPoolDevices.GetTargetTemperatureRange(device);
                    ShowCore(context, anchor, [deviceId], true, device.TargetTemperature, showPowerButton: showPowerButton,
                        tempMax: (int)Math.Round(range.Max), valueMin: (int)Math.Round(range.Min));
                    return;
                }
                if (!device.SupportsBrightness || device.HideBrightnessSlider)
                    return;

                bool trv = device.Type == DeviceType.TRV;
                int tMax = trv ? (int)Math.Round(DataPoolDevices.GetTargetTemperatureRange(device).Max) : 30;
                ShowCore(context, anchor, [deviceId], trv, trv ? device.TargetTemperature : device.LightBrightness, tempMax: tMax);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Device popup for the overview map: offers the same controls as the device tile.
        /// Returns false when the device has no popup controls (caller simply toggles it).
        /// </summary>
        public static bool ShowForOverview(Context context, View anchor, string deviceId)
        {
            var device = DataPoolDevices.GetDevice(deviceId);
            if (device is null || !device.IsOnline) return false;
            void Toggle() { if (DataPoolDevices.GetDevice(deviceId) is { } cur) PowerConfirm.Run(context, cur, !cur.On, () => DataPoolDevices.SetPower(deviceId, !cur.On)); }
            var actions = new List<(int Icon, Action Action)>();
            switch (DataPoolDevices.GetDeviceFunction(device))
            {
                case DeviceFunction.Scene:
                case DeviceFunction.Script:
                    actions.Add((Resource.Drawable.MediaPlay, () => DataPoolDevices.SetPower(deviceId, true)));
                    ShowCore(context, anchor, [deviceId], false, 0, actions: actions, showSlider: false);
                    return true;
                case DeviceFunction.PushButton:
                    actions.Add((Resource.Drawable.devicetap, () => DataPoolDevices.SetPower(deviceId, true)));
                    ShowCore(context, anchor, [deviceId], false, 0, actions: actions, showSlider: false);
                    return true;
                case DeviceFunction.Vacuum:
                case DeviceFunction.LawnMower:
                    actions.Add((device.On ? Resource.Drawable.MediaPause : Resource.Drawable.MediaPlay, Toggle));
                    if (DataPoolDevices.SupportsAction(device, DeviceAction.VacuumStop))
                        actions.Add((Resource.Drawable.MediaStop, () => DataPoolDevices.RunDeviceAction(deviceId, DeviceAction.VacuumStop)));
                    if (DataPoolDevices.SupportsAction(device, DeviceAction.VacuumReturnToBase))
                        actions.Add((Resource.Drawable.FABHome, () => DataPoolDevices.RunDeviceAction(deviceId, DeviceAction.VacuumReturnToBase)));
                    ShowCore(context, anchor, [deviceId], false, 0, actions: actions, showSlider: false);
                    return true;
                case DeviceFunction.MediaPlayer:
                    if (DataPoolDevices.SupportsAction(device, DeviceAction.MediaPrevious))
                        actions.Add((Resource.Drawable.MediaPrevious, () => DataPoolDevices.RunDeviceAction(deviceId, DeviceAction.MediaPrevious)));
                    actions.Add((device.On ? Resource.Drawable.MediaPause : Resource.Drawable.MediaPlay, Toggle));
                    if (DataPoolDevices.SupportsAction(device, DeviceAction.MediaNext))
                        actions.Add((Resource.Drawable.MediaNext, () => DataPoolDevices.RunDeviceAction(deviceId, DeviceAction.MediaNext)));
                    if (DataPoolDevices.GetDeviceVolume(deviceId) is { } volume)
                        ShowCore(context, anchor, [deviceId], false, volume, true, actions: actions,
                            setter: v => DataPoolDevices.SetDeviceVolume(deviceId, v));
                    else
                        ShowCore(context, anchor, [deviceId], false, 0, actions: actions, showSlider: false);
                    return true;
                case DeviceFunction.Fan:
                case DeviceFunction.Humidifier:
                    if (DataPoolDevices.GetDeviceLevel(deviceId) is null) return false;
                    break;
                case DeviceFunction.Valve:
                    if (!DataPoolDevices.SupportsValvePosition(device)) return false;
                    break;
                case DeviceFunction.Climate:
                case DeviceFunction.WaterHeater:
                    break;
                default:
                    if (!device.HasTargetTemperature && device.Type != DeviceType.Cover) return false;
                    break;
            }
            Show(context, anchor, deviceId, showPowerButton: device.Type != DeviceType.TRV);
            return true;
        }

        public static void ShowForGroup(Context context, View anchor, IReadOnlyList<string> deviceIds, bool isTrv, float initialValue)
        {
            if (deviceIds.Count == 0) return;
            int tMax = isTrv
                ? deviceIds.Select(DataPoolDevices.GetDevice).Where(d => d is not null)
                    .Select(d => (int)Math.Round(DataPoolDevices.GetTargetTemperatureRange(d!).Max)).DefaultIfEmpty(30).Max()
                : 30;
            ShowCore(context, anchor, deviceIds, isTrv, initialValue, tempMax: tMax);
        }

        private static void ShowCore(Context context, View anchor, IReadOnlyList<string> deviceIds, bool isTrv, float initialValue,
                    bool isCover = false, bool showPowerButton = false, int tempMax = 30,
                    int valueMin = 0, int valueMax = 100, Action<int>? setter = null, Action? stopAction = null,
                    IReadOnlyList<(int Icon, Action Action)>? actions = null, bool showSlider = true)
        {
            try
            {

                int sliderHeight = showSlider ? AppLayout.DpToPixel(160) : 0;
                int sliderWidth = AppLayout.DpToPixel(40);
                int popupWidth = AppLayout.DpToPixel(52);
                int padding = AppLayout.DpToPixel(6);
                int powerBtnSize = showPowerButton ? AppLayout.DpToPixel(32) : 0;
                int powerBtnMargin = showPowerButton ? AppLayout.DpToPixel(6) : 0;
                int stopBtnSize = stopAction is not null ? AppLayout.DpToPixel(32) : 0;
                int stopBtnMargin = stopAction is not null ? AppLayout.DpToPixel(6) : 0;
                int actionCount = actions?.Count ?? 0;
                int actionsHeight = actionCount * (AppLayout.DpToPixel(32) + AppLayout.DpToPixel(6));
                if (stopAction is not null) stopBtnMargin += actionsHeight;
                PopupWindow? popup = null;

                var layout = new LinearLayout(context)
                {
                    Orientation = Orientation.Vertical
                };
                layout.SetGravity(GravityFlags.CenterHorizontal);
                layout.SetPadding(padding, padding, padding, padding);

                if (showPowerButton)
                {
                    var powerBtn = new ImageView(context);
                    powerBtn.SetImageResource(Resource.Drawable.FABPower);
                    powerBtn.SetColorFilter(PopupStyle.Text);
                    powerBtn.LayoutParameters = new LinearLayout.LayoutParams(powerBtnSize, powerBtnSize)
                    {
                        Gravity = GravityFlags.CenterHorizontal,
                        BottomMargin = powerBtnMargin
                    };
                    powerBtn.Click += (_, _) =>
                    {
                        try { popup?.Dismiss(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        foreach (var id in deviceIds)
                        {
                            var cur = DataPoolDevices.GetDevice(id);
                            if (cur != null)
                            {
                                bool target = !cur.On;
                                PowerConfirm.Run(context, cur, target, () => DataPoolDevices.SetPower(id, target));
                            }
                        }
                    };
                    layout.AddView(powerBtn);
                }

                if (stopAction is not null)
                {
                    var stopBtn = new ImageView(context);
                    stopBtn.SetImageResource(Resource.Drawable.MediaStop);
                    stopBtn.SetColorFilter(PopupStyle.Text);
                    stopBtn.LayoutParameters = new LinearLayout.LayoutParams(stopBtnSize, stopBtnSize)
                    {
                        Gravity = GravityFlags.CenterHorizontal,
                        BottomMargin = stopBtnMargin
                    };
                    stopBtn.Click += (_, _) => stopAction();
                    layout.AddView(stopBtn);
                }

                if (actions is not null)
                {
                    foreach (var (icon, action) in actions)
                    {
                        var actionBtn = new ImageView(context);
                        actionBtn.SetImageResource(icon);
                        actionBtn.SetColorFilter(PopupStyle.Text);
                        actionBtn.LayoutParameters = new LinearLayout.LayoutParams(AppLayout.DpToPixel(32), AppLayout.DpToPixel(32))
                        {
                            Gravity = GravityFlags.CenterHorizontal,
                            BottomMargin = AppLayout.DpToPixel(6)
                        };
                        actionBtn.Click += (_, _) =>
                        {
                            try { popup?.Dismiss(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            action();
                        };
                        layout.AddView(actionBtn);
                    }
                }

                int labelHeight = showSlider ? AppLayout.DpToPixel(24) : 0;
                if (stopAction is null) stopBtnMargin += actionsHeight;
                TextView? valueLabel = null;
                static string FormatPercent(int v) => $"{Math.Max(1, (v * 100 + 127) / 254)}%";
                {
                    valueLabel = new TextView(context)
                    {
                        Gravity = GravityFlags.Center,
                        TextSize = 14f,
                        LayoutParameters = new LinearLayout.LayoutParams(
                            ViewGroup.LayoutParams.MatchParent, labelHeight)
                    };
                    valueLabel.SetTextColor(PopupStyle.Text);
                    valueLabel.Text = isTrv ? FormatTemp(initialValue)
                        : isCover ? $"{Math.Clamp((int)initialValue, valueMin, valueMax)}%"
                        : FormatPercent(Math.Clamp((int)initialValue, 1, 254));
                    valueLabel.Tag = "nostyle";
                    if (showSlider) layout.AddView(valueLabel);
                }

                var frame = new FrameLayout(context)
                {
                    LayoutParameters = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, sliderHeight)
                };
                var seekBar = new SeekBar(context)
                {
                    Max = isTrv ? tempMax : isCover ? valueMax : 254,
                    Progress = isTrv
                        ? Math.Clamp((int)Math.Round(initialValue), valueMin, tempMax)
                        : isCover ? Math.Clamp((int)initialValue, valueMin, valueMax)
                        : Math.Clamp((int)initialValue, 1, 254),
                    Rotation = 270f
                };
                seekBar.LayoutParameters = new FrameLayout.LayoutParams(
                    sliderHeight, sliderWidth, GravityFlags.Center);

                // Same look as the sliders in the device list controller (just vertical)
                seekBar.Background = null;
                seekBar.SplitTrack = false;
                seekBar.SetPadding(0, 0, 0, 0);
                seekBar.Tag = "nostyle";
                if (!isCover)
                    seekBar.ProgressDrawable = AndroidX.Core.Content.ContextCompat.GetDrawable(
                        context, isTrv ? Resource.Drawable.seekbar_trv_progress : Resource.Drawable.seekbar_brightness_progress);
                if (!isTrv && !isCover) seekBar.Min = 1;
                if (isCover || isTrv) seekBar.Min = valueMin;
                if (isCover && AppLayout.AppStyle is not null)
                {
                    var accent = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                    seekBar.ProgressTintList = accent;
                    seekBar.ThumbTintList = accent;
                    seekBar.ProgressBackgroundTintList = accent;
                }
                if (isCover)
                {
                    // Standard thumb overhangs the track ends; keep it clear of the +/- buttons
                    int thumbPad = (seekBar.Thumb?.IntrinsicWidth ?? AppLayout.DpToPixel(20)) / 2;
                    seekBar.SetPadding(thumbPad, 0, thumbPad, 0);
                }

                bool recalculating = false;
                void ApplyThumb(int progress)
                {
                    if (isCover) return;
                    var thumb = isTrv
                        ? DevicesList.CreateTemperatureThumb(context, DevicesList.GetTemperatureColor(progress * 30 / Math.Max(1, tempMax), 0, 30))
                        : DevicesList.CreateBrightnessThumb(context, DevicesList.GetBrightnessColor(progress, 1, 254));
                    if (thumb is null) return;
                    recalculating = true;
                    try
                    {
                        seekBar.SetThumb(thumb);
                        seekBar.ThumbTintList = null;
                        seekBar.ThumbOffset = 0;
                        // Force thumb bounds to be recalculated with ThumbOffset = 0
                        seekBar.Progress = progress > seekBar.Min ? progress - 1 : progress + 1;
                        seekBar.Progress = progress;
                    }
                    finally { recalculating = false; }
                }
                ApplyThumb(seekBar.Progress);
                frame.AddView(seekBar);
                int stepBtnSize = showSlider ? AppLayout.DpToPixel(28) : 0;
                int? pendingTemp = null;
                Action? commitStep = null;
                void OnStep(int value)
                {
                    pendingTemp = value;
                    if (valueLabel is not null)
                        valueLabel.Text = isTrv ? FormatTemp(value) : isCover ? $"{value}%" : FormatPercent(value);
                    commitStep?.Invoke();
                }
                int step = isTrv ? 1 : SeekBarStepper.FivePercent;
                if (showSlider)
                {
                    var plusBtn = SeekBarStepper.CreateButton(context, seekBar, true, step, OnStep, stepBtnSize);
                    plusBtn.LayoutParameters = new LinearLayout.LayoutParams(stepBtnSize, stepBtnSize) { Gravity = GravityFlags.CenterHorizontal };
                    var minusBtn = SeekBarStepper.CreateButton(context, seekBar, false, step, OnStep, stepBtnSize);
                    minusBtn.LayoutParameters = new LinearLayout.LayoutParams(stepBtnSize, stepBtnSize) { Gravity = GravityFlags.CenterHorizontal };
                    layout.AddView(plusBtn);
                    layout.AddView(frame);
                    layout.AddView(minusBtn);
                }
                labelHeight += stepBtnSize * 2;

                popup = new PopupWindow(layout,
                    popupWidth,
                    sliderHeight + labelHeight + padding * 2 + powerBtnSize + powerBtnMargin + stopBtnSize + stopBtnMargin,
                    true)
                {
                    OutsideTouchable = true
                };
                PopupStyle.Apply(popup);

                var debounceHandler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);

                seekBar.ProgressChanged += (_, args) =>
                {
                    if (recalculating) return;
                    ApplyThumb(args.Progress);
                    if (!args.FromUser) return;
                    if (isCover)
                    {
                        pendingTemp = args.Progress;
                        if (valueLabel is not null) valueLabel.Text = $"{args.Progress}%";
                    }
                    else if (isTrv)
                    {
                        pendingTemp = args.Progress;
                        if (valueLabel is not null) valueLabel.Text = FormatTemp(args.Progress);
                    }
                    else
                    {
                        pendingTemp = args.Progress;
                        if (valueLabel is not null) valueLabel.Text = FormatPercent(args.Progress);
                        // Lamp: send only after a short pause in movement
                        debounceHandler.RemoveCallbacksAndMessages(null);
                        debounceHandler.PostDelayed(SendPending, 250);
                    }
                };

                void SendPending()
                {
                    debounceHandler.RemoveCallbacksAndMessages(null);
                    if (!pendingTemp.HasValue) return;
                    int value = pendingTemp.Value;
                    pendingTemp = null;
                    foreach (var id in deviceIds)
                    {
                        if (setter is not null) setter(value);
                        else if (isCover) DataPoolDevices.SetCoverPosition(id, value);
                        else if (isTrv) DataPoolDevices.SetTargetTemperature(id, value);
                        else DataPoolDevices.SetBrightness(id, (byte)Math.Max(1, value));
                    }
                }

                // Auto-close shortly after the last interaction
                var autoCloseHandler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);
                void AutoClose()
                {
                    try { if (popup.IsShowing) popup.Dismiss(); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                void ScheduleAutoClose()
                {
                    autoCloseHandler.RemoveCallbacksAndMessages(null);
                    autoCloseHandler.PostDelayed(AutoClose, 3000);
                }

                seekBar.StartTrackingTouch += (_, _) => autoCloseHandler.RemoveCallbacksAndMessages(null);
                commitStep = () => { SendPending(); ScheduleAutoClose(); };

                // Cover/TRV: send value when the finger is released (no flood of intermediate values)
                seekBar.StopTrackingTouch += (_, _) =>
                {
                    SendPending();
                    ScheduleAutoClose();
                };

                popup.DismissEvent += (_, _) =>
                {
                    autoCloseHandler.RemoveCallbacksAndMessages(null);
                    SendPending();
                };

                int popupHeight = sliderHeight + labelHeight + padding * 2 + powerBtnSize + powerBtnMargin + stopBtnSize + stopBtnMargin;
                int[] loc = new int[2];
                anchor.GetLocationOnScreen(loc);
                bool showAbove = loc[1] - popupHeight >= 0;
                int xOff = (anchor.Width - popupWidth) / 2;
                int yOff = showAbove ? -(anchor.Height + popupHeight) : 0;
                popup.ShowAsDropDown(anchor, xOff, yOff);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
