using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Launcher21.Helpers;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Action popup for media players (transport + volume) and vacuums (start/pause/stop/dock/locate/spot).
    /// </summary>
    internal static class DeviceActionPopup
    {
        /// <summary>Executes a fixed tile action (set by the device adapter).</summary>
        internal static Action<DeviceItem, DeviceFunctionItem>? RunBuiltin;

        // Auto close of the popup: untouched / after a value change / after a one-shot command
        private const int AutoCloseIdleMs = 5000;
        private const int AutoCloseAfterChangeMs = 2500;
        private const int AutoCloseAfterCommandMs = 500;

        private static string LocalizeWaterHeaterMode(Context context, string mode) => mode switch
        {
            "off" => context.GetString(Resource.String.Off),
            "eco" => context.GetString(Resource.String.WaterHeaterEco),
            "electric" => context.GetString(Resource.String.WaterHeaterElectric),
            "gas" => context.GetString(Resource.String.WaterHeaterGas),
            "heat_pump" => context.GetString(Resource.String.WaterHeaterHeatPump),
            "high_demand" or "performance" => context.GetString(Resource.String.WaterHeaterPerformance),
            "away" => context.GetString(Resource.String.WaterHeaterAway),
            "heat" => context.GetString(Resource.String.ClimateHeat),
            "cool" => context.GetString(Resource.String.ClimateCool),
            "heat_cool" or "auto" => context.GetString(Resource.String.ClimateAuto),
            "dry" => context.GetString(Resource.String.ClimateDry),
            "fan_only" => context.GetString(Resource.String.ClimateFanOnly),
            "manual" => context.GetString(Resource.String.ClimateManual),
            "home" => context.GetString(Resource.String.GeofenceHome),
            _ => mode
        };

        /// <summary>Executes a device action, asking for the PIN first if the source requires one.</summary>
        internal static void RunAlarmAction(Context context, string deviceId, DeviceAction action)
        {
            if (!DataPoolDevices.ActionRequiresCode(deviceId, action))
            {
                DataPoolDevices.RunDeviceAction(deviceId, action);
                return;
            }
            var input = new EditText(context)
            {
                InputType = Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberVariationPassword
            };
            new AlertDialog.Builder(context)
                .SetTitle(Resource.String.AlarmCode)!
                .SetView(input)!
                .SetPositiveButton(Android.Resource.String.Ok, (_, _) =>
                {
                    string code = input.Text ?? string.Empty;
                    if (code.Length > 0)
                        DataPoolDevices.RunDeviceAction(deviceId, action, code);
                })!
                .SetNegativeButton(Android.Resource.String.Cancel, (_, _) => { })!
                .Show();
        }

        private static Android.Content.Res.ColorStateList AccentTint() => PopupStyle.CheckTint();

        /// <summary>Adds controls for the additional device functions (optionally limited to <paramref name="only"/>).</summary>
        private static void AddFunctions(Context context, LinearLayout layout, DeviceItem device, Action keepOpen, Action closeAfterCommand, Action holdOpen, Func<string, Action, Button> makeButton, List<DeviceFunctionItem>? only = null)
        {
            var functions = only ?? DataPoolDevices.GetPopupFunctions(device);
            if (functions.Count == 0) return;
            if (layout.ChildCount > 0)
            {
                var divider = new View(context) { LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 1) };
                divider.SetBackgroundColor(PopupStyle.Divider);
                layout.AddView(divider);
            }
            TextView Label(string text)
            {
                var tv = new TextView(context) { Text = text, Tag = "nostyle", TextSize = 13f };
                tv.SetTextColor(PopupStyle.Text);
                tv.SetPadding(AppLayout.DpToPixel(4), AppLayout.DpToPixel(4), AppLayout.DpToPixel(4), 0);
                return tv;
            }
            // Classic media controls as icon rows (transport / volume)
            View MediaControl(DeviceFunctionItem fn)
            {
                int size = AppLayout.DpToPixel(44);
                View view;
                if (fn.Builtin is "volumedown" or "volumeup")
                {
                    var tv = new TextView(context) { Text = fn.Builtin == "volumedown" ? "\u2212" : "+", Tag = "nostyle", TextSize = 26f, Gravity = GravityFlags.Center, Clickable = true };
                    tv.SetTextColor(PopupStyle.Text);
                    tv.Click += (_, _) => { RunBuiltin?.Invoke(device, fn); keepOpen(); };
                    view = tv;
                }
                else
                {
                    var iv = new ImageView(context) { Tag = "nostyle", Clickable = true };
                    iv.SetImageResource(fn.Builtin switch
                    {
                        "previous" => Resource.Drawable.MediaPrevious,
                        "next" => Resource.Drawable.MediaNext,
                        "mute" => DataPoolDevices.IsMuted(device) == true ? Resource.Drawable.MediaVolumeOff : Resource.Drawable.MediaVolume,
                        _ => device.On ? Resource.Drawable.MediaPause : Resource.Drawable.MediaPlay
                    });
                    iv.SetColorFilter(PopupStyle.Text);
                    int p = AppLayout.DpToPixel(6);
                    iv.SetPadding(p, p, p, p);
                    iv.Click += (_, _) => { RunBuiltin?.Invoke(device, fn); keepOpen(); };
                    view = iv;
                }
                view.ContentDescription = fn.DisplayName;
                view.LayoutParameters = new LinearLayout.LayoutParams(size, size) { LeftMargin = AppLayout.DpToPixel(4), RightMargin = AppLayout.DpToPixel(4) };
                return view;
            }
            void MediaRow(params string[] actions)
            {
                var items = functions.Where(f => f.Builtin is { } b && actions.Contains(b)).ToList();
                if (items.Count == 0) return;
                var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.Center);
                foreach (var fn in items) row.AddView(MediaControl(fn));
                layout.AddView(row);
            }
            string[] mediaActions = ["previous", "playpause", "next", "mute", "volumedown", "volumeup"];
            MediaRow("previous", "playpause", "next");
            MediaRow("mute", "volumedown", "volumeup");
            foreach (var fn in functions)
            {
                if (fn.Builtin is { } mb && mediaActions.Contains(mb)) continue;
                if (fn.Builtin is not null)
                {
                    var builtinRow = new LinearLayout(context) { Orientation = Orientation.Horizontal };
                    var builtinButton = makeButton(fn.DisplayName, () => RunBuiltin?.Invoke(device, fn));
                    // Subscribed after makeButton's handler, so it replaces the normal auto close
                    builtinButton.Click += (_, _) => closeAfterCommand();
                    builtinRow.AddView(builtinButton);
                    layout.AddView(builtinRow);
                    continue;
                }
                switch (fn.Kind)
                {
                    case DeviceFunctionKind.Switch:
                        var cb = new CheckBox(context) { Text = fn.DisplayName, Tag = "nostyle", Checked = fn.IsOn };
                        cb.ButtonTintList = AccentTint();
                        cb.SetTextColor(PopupStyle.Text);
                        cb.CheckedChange += (_, e) => { DataPoolDevices.SetDeviceFunctionValue(device, fn, e.IsChecked ? "on" : "off"); keepOpen(); };
                        layout.AddView(cb);
                        break;
                    case DeviceFunctionKind.Button:
                        var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
                        var commandButton = makeButton(fn.DisplayName, () => DataPoolDevices.SetDeviceFunctionValue(device, fn, string.Empty));
                        commandButton.Click += (_, _) => closeAfterCommand();
                        row.AddView(commandButton);
                        layout.AddView(row);
                        break;
                    case DeviceFunctionKind.Number:
                        double min = fn.Min, max = fn.Max > fn.Min ? fn.Max : fn.Min + 100, step = fn.Step > 0 ? fn.Step : 1;
                        double.TryParse(fn.State, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double current);
                        string Format(double v) => $"{fn.DisplayName}: {v.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture)} {fn.Unit}".TrimEnd();
                        var label = Label(Format(current));
                        layout.AddView(label);
                        var seek = new SeekBar(context) { Tag = "nostyle", Max = (int)Math.Max(1, Math.Round((max - min) / step)) };
                        seek.ProgressTintList = seek.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                        seek.Progress = (int)Math.Round((Math.Clamp(current, min, max) - min) / step);
                        seek.ProgressChanged += (_, e) => label.Text = Format(min + e.Progress * step);
                        seek.StartTrackingTouch += (_, _) => holdOpen();
                        seek.StopTrackingTouch += (_, _) =>
                        {
                            DataPoolDevices.SetDeviceFunctionValue(device, fn, (min + seek.Progress * step).ToString(System.Globalization.CultureInfo.InvariantCulture));
                            keepOpen();
                        };
                        layout.AddView(seek);
                        break;
                    case DeviceFunctionKind.Select:
                        layout.AddView(Label(fn.DisplayName));
                        var group = new RadioGroup(context) { Orientation = Orientation.Vertical };
                        foreach (var option in fn.Options)
                        {
                            var rb = new RadioButton(context) { Id = View.GenerateViewId(), Text = option, Tag = "nostyle" };
                            rb.ButtonTintList = AccentTint();
                            rb.SetTextColor(PopupStyle.Text);
                            rb.Click += (_, _) => { DataPoolDevices.SetDeviceFunctionValue(device, fn, option); keepOpen(); };
                            group.AddView(rb);
                            if (option == fn.State) group.Check(rb.Id);
                        }
                        layout.AddView(group);
                        break;
                    default:
                        layout.AddView(Label($"{fn.DisplayName}: {fn.State}"));
                        break;
                }
            }
        }

        /// <summary>Shows only the control of one function (number/select placed on a tile button).</summary>
        public static void ShowFunction(Context context, View anchor, string deviceId, DeviceFunctionItem function) =>
            Show(context, anchor, deviceId, [function]);

        /// <summary>Shows the functions sharing one tile button.</summary>
        /// <param name="footer">Optional fixed entry below the functions (e.g. settings); closes the popup.</param>
        public static void ShowFunctions(Context context, View anchor, string deviceId, List<DeviceFunctionItem> functions, (string Label, Action Action)? footer = null) =>
            Show(context, anchor, deviceId, functions, footer);

        public static void Show(Context context, View anchor, string deviceId) => Show(context, anchor, deviceId, null);

        private static void Show(Context context, View anchor, string deviceId, List<DeviceFunctionItem>? only, (string Label, Action Action)? footer = null)
        {
            try
            {
                var device = DataPoolDevices.GetDevice(deviceId);
                if (device is null || !device.IsOnline) return;

                int padding = AppLayout.DpToPixel(8);
                int popupWidth = AppLayout.DpToPixel(220);
                PopupWindow? popup = null;

                var layout = new LinearLayout(context) { Orientation = Orientation.Vertical };
                layout.SetPadding(padding, padding, padding, padding);

                var autoCloseHandler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);
                void CloseAfter(int delayMs)
                {
                    autoCloseHandler.RemoveCallbacksAndMessages(null);
                    autoCloseHandler.PostDelayed(() =>
                    {
                        try { if (popup?.IsShowing == true) popup.Dismiss(); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }, delayMs);
                }
                // Value changed (switch, slider, selection, volume ...): close a little later
                void ScheduleAutoClose() => CloseAfter(AutoCloseAfterChangeMs);
                // One-shot command chosen: close shortly after the press animation
                void CloseAfterCommand() => CloseAfter(AutoCloseAfterCommandMs);
                // Slider is being dragged: stay open until it is released
                void HoldOpen() => autoCloseHandler.RemoveCallbacksAndMessages(null);

                Button MakeButton(string text, Action action)
                {
                    var btn = new Button(context) { Text = text, Tag = "nostyle", TextSize = 13f };
                    btn.SetAllCaps(false);
                    btn.SetTextColor(PopupStyle.Text);
                    btn.SetBackgroundColor(Color.Transparent);
                    btn.SetMinWidth(0);
                    btn.SetMinimumWidth(0);
                    btn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                    btn.Click += (_, _) => { AppLayout.AnimateClickedView(btn); action(); ScheduleAutoClose(); };
                    return btn;
                }

                LinearLayout Row(params View[] views)
                {
                    var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
                    foreach (var v in views) row.AddView(v);
                    layout.AddView(row);
                    return row;
                }

                void Act(DeviceAction action) => DataPoolDevices.RunDeviceAction(deviceId, action);
                bool Has(DeviceAction action) => DataPoolDevices.SupportsAction(device, action);

                void AddModes()
                {
                    if (DataPoolDevices.GetDeviceModes(deviceId) is not { } modes) return;
                    var group = new RadioGroup(context) { Orientation = Orientation.Vertical };
                    bool hidePowerModes = DataPoolDevices.GetDeviceFunction(device) is DeviceFunction.Climate or DeviceFunction.WaterHeater;
                    foreach (var mode in modes.Modes)
                    {
                        if (hidePowerModes && string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase)) continue;
                        var rb = new RadioButton(context) { Id = View.GenerateViewId(), Text = LocalizeWaterHeaterMode(context, mode), Tag = "nostyle" };
                        rb.SetTextColor(PopupStyle.Text);
                        rb.ButtonTintList = AccentTint();
                        rb.Click += (_, _) => { DataPoolDevices.SetDeviceMode(deviceId, mode); ScheduleAutoClose(); };
                        group.AddView(rb);
                        if (mode == modes.Current) group.Check(rb.Id);
                    }
                    layout.AddView(group);
                }

                var function = only is null ? DataPoolDevices.GetDeviceFunction(device) : DeviceFunction.Generic;

                if (function is DeviceFunction.Fan or DeviceFunction.Humidifier)
                {
                    if (DataPoolDevices.GetDeviceOscillating(deviceId) is { } osc)
                    {
                        var cb = new CheckBox(context) { Text = context.GetString(Resource.String.FanOscillate), Tag = "nostyle", Checked = osc };
                        cb.ButtonTintList = AccentTint();
                        cb.SetTextColor(PopupStyle.Text);
                        cb.CheckedChange += (_, e) => { DataPoolDevices.SetDeviceOscillating(deviceId, e.IsChecked); ScheduleAutoClose(); };
                        layout.AddView(cb);
                    }
                    AddModes();
                }
                else if (function == DeviceFunction.AlarmPanel)
                {
                    var a1 = new List<View>();
                    if (Has(DeviceAction.AlarmArmHome)) a1.Add(MakeButton(context.GetString(Resource.String.AlarmArmedHome), () => RunAlarmAction(context, deviceId, DeviceAction.AlarmArmHome)));
                    if (Has(DeviceAction.AlarmArmAway)) a1.Add(MakeButton(context.GetString(Resource.String.AlarmArmedAway), () => RunAlarmAction(context, deviceId, DeviceAction.AlarmArmAway)));
                    if (Has(DeviceAction.AlarmArmNight)) a1.Add(MakeButton(context.GetString(Resource.String.AlarmArmedNight), () => RunAlarmAction(context, deviceId, DeviceAction.AlarmArmNight)));
                    if (a1.Count > 0) Row([.. a1]);
                }
                else if (function is DeviceFunction.Climate or DeviceFunction.WaterHeater or DeviceFunction.Geofence)
                {
                    AddModes();
                }
                else if (function == DeviceFunction.MediaPlayer)
                {
                    var mediaButtons = new List<View>();
                    int iconSize = AppLayout.DpToPixel(44);
                    View MakeIcon(int res, DeviceAction action)
                    {
                        var iv = new ImageView(context) { Tag = "nostyle" };
                        iv.SetImageResource(res);
                        iv.SetColorFilter(PopupStyle.Text);
                        iv.SetPadding(AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6));
                        iv.LayoutParameters = new LinearLayout.LayoutParams(iconSize, iconSize);
                        iv.Click += (_, _) => { Act(action); ScheduleAutoClose(); };
                        return iv;
                    }
                    if (Has(DeviceAction.MediaPrevious)) mediaButtons.Add(MakeIcon(Resource.Drawable.MediaPrevious, DeviceAction.MediaPrevious));
                    if (Has(DeviceAction.MediaPlayPause)) mediaButtons.Add(MakeIcon(device.On ? Resource.Drawable.MediaPause : Resource.Drawable.MediaPlay, DeviceAction.MediaPlayPause));
                    if (Has(DeviceAction.MediaNext)) mediaButtons.Add(MakeIcon(Resource.Drawable.MediaNext, DeviceAction.MediaNext));
                    if (mediaButtons.Count > 0) Row([.. mediaButtons]);
                    var volumeButtons = new List<View>();
                    if (Has(DeviceAction.MediaMute))
                        volumeButtons.Add(MakeIcon(DataPoolDevices.IsMuted(device) == true ? Resource.Drawable.MediaVolumeOff : Resource.Drawable.MediaVolume, DeviceAction.MediaMute));
                    if (Has(DeviceAction.MediaVolumeDown)) volumeButtons.Add(MakeButton("−", () => Act(DeviceAction.MediaVolumeDown)));
                    if (Has(DeviceAction.MediaVolumeUp)) volumeButtons.Add(MakeButton("+", () => Act(DeviceAction.MediaVolumeUp)));
                    if (volumeButtons.Count > 0) Row([.. volumeButtons]);
                    popupWidth = Math.Max(AppLayout.DpToPixel(180), iconSize * Math.Max(mediaButtons.Count, volumeButtons.Count) + padding * 2);
                    AddModes();
                }
                else if (DataPoolDevices.IsRobot(function))
                {
                    var row1 = new List<View>();
                    if (Has(DeviceAction.VacuumStart)) row1.Add(MakeButton(context.GetString(Resource.String.VacuumStart), () => Act(DeviceAction.VacuumStart)));
                    if (Has(DeviceAction.VacuumPause)) row1.Add(MakeButton(context.GetString(Resource.String.VacuumPause), () => Act(DeviceAction.VacuumPause)));
                    if (Has(DeviceAction.VacuumStop)) row1.Add(MakeButton(context.GetString(Resource.String.VacuumStop), () => Act(DeviceAction.VacuumStop)));
                    if (row1.Count > 0) Row([.. row1]);
                    var row2 = new List<View>();
                    if (Has(DeviceAction.VacuumReturnToBase)) row2.Add(MakeButton(context.GetString(Resource.String.VacuumReturnToBase), () => Act(DeviceAction.VacuumReturnToBase)));
                    if (Has(DeviceAction.VacuumLocate)) row2.Add(MakeButton(context.GetString(Resource.String.VacuumLocate), () => Act(DeviceAction.VacuumLocate)));
                    if (Has(DeviceAction.VacuumSpot)) row2.Add(MakeButton(context.GetString(Resource.String.VacuumSpot), () => Act(DeviceAction.VacuumSpot)));
                    if (row2.Count > 0) Row([.. row2]);
                }

                AddFunctions(context, layout, device, ScheduleAutoClose, CloseAfterCommand, HoldOpen, MakeButton, only);
                if (footer is { } entry)
                {
                    if (layout.ChildCount > 0)
                    {
                        var divider = new View(context) { LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 1) };
                        divider.SetBackgroundColor(PopupStyle.Divider);
                        layout.AddView(divider);
                    }
                    Row(MakeButton(entry.Label, () => { popup?.Dismiss(); entry.Action(); }));
                }
                if (layout.ChildCount == 0) return;
                if (function != DeviceFunction.MediaPlayer
                    && (only ?? DataPoolDevices.GetPopupFunctions(device)).Exists(f => f.Builtin is "previous" or "playpause" or "next" or "mute" or "volumedown" or "volumeup"))
                    popupWidth = AppLayout.DpToPixel(180);

                layout.Measure(View.MeasureSpec.MakeMeasureSpec(popupWidth, MeasureSpecMode.Exactly),
                    View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
                int popupHeight = layout.MeasuredHeight;

                popup = new PopupWindow(layout, popupWidth, popupHeight, true) { OutsideTouchable = true };
                PopupStyle.Apply(popup);
                popup.DismissEvent += (_, _) => autoCloseHandler.RemoveCallbacksAndMessages(null);

                int[] loc = new int[2];
                anchor.GetLocationOnScreen(loc);
                bool showAbove = loc[1] - popupHeight >= 0;
                int xOff = (anchor.Width - popupWidth) / 2;
                int yOff = showAbove ? -(anchor.Height + popupHeight) : 0;
                popup.ShowAsDropDown(anchor, xOff, yOff);
                CloseAfter(AutoCloseIdleMs);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
