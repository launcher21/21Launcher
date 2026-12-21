using Android.App;
using Launcher21.Layout;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Single effect picker used by device tiles, the devices list and the overview.
    /// Works on one or many target devices.
    /// </summary>
    public static class DeviceEffectPicker
    {
        private const string NativeTabPrefix = "native:";

        private static bool IsEffectTarget(DeviceItem d) => DataPoolDevices.SupportsCustomEffects(d);

        public static void Show(Activity? activity, IReadOnlyList<DeviceItem> targets, bool scenesRefreshed = false)
        {
            try
            {
                if (activity is null || targets.Count == 0) return;

                if (targets.Count == 1 && !targets[0].IsOnline
                    && !DataPoolDevices.CanControlOffline(targets[0]))
                    return;

                if (!scenesRefreshed)
                {
                    var toRefresh = targets
                        .Where(d => d.IsOnline && DataPoolDevices.NeedsEffectRefresh(d))
                        .ToList();
                    if (toRefresh.Count > 0)
                    {
                        _ = Task.Run(async () =>
                        {
                            foreach (var d in toRefresh)
                            {
                                try { await DataPoolDevices.GetDevicePresets(d.ID, forceRefresh: true).ConfigureAwait(false); }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }
                            try { activity.RunOnUiThread(() => Show(activity, targets, scenesRefreshed: true)); }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        });
                        return;
                    }
                }

                bool anyCustom = targets.Any(IsEffectTarget);
                var settingValues = new AppSettingValues();
                var items = settingValues.GetCustomEffectSelectionBoxList()
                    .Where(i => i.ID >= 0 ? (i.Key == "stop" || anyCustom) : anyCustom && LightEffectEngine.IsEffectSupported((LightCustomEffect)i.ID, targets))
                    .ToList();
                foreach (var item in items) item.Category = "internal";

                var filters = new List<(string Key, string Label)>
                {
                    ("internal", activity.Resources!.GetString(Resource.String.FilterInternal)!)
                };

                foreach (var source in targets.GroupBy(DataPoolDevices.GetPresetSourceName))
                {
                    var native = source
                        .SelectMany(DataPoolDevices.GetNativeEffects)
                        .GroupBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First())
                        .ToList();
                    if (native.Count == 0) continue;
                    string tabKey = NativeTabPrefix + source.Key;
                    foreach (var item in native) item.Category = tabKey;
                    items.AddRange(native);
                    filters.Add((tabKey, source.Key));
                }

                if (!anyCustom) filters.RemoveAt(0);

                var dialog = filters.Count > 1
                    ? new SimpleSelectionBox(activity, activity.Resources!.GetString(Resource.String.MsgSelectEffect), items,
                        filterCategories: filters, defaultFilterKey: filters[0].Key)
                    : new SimpleSelectionBox(activity, activity.Resources!.GetString(Resource.String.MsgSelectEffect), items);
                dialog.AddEffectSpeedSlider();
                dialog.ItemSelected += (s, item) =>
                {
                    if (item == null) return;
                        try { Apply(targets, item); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void Apply(IReadOnlyList<DeviceItem> targets, SimpleSelectionBoxItem item)
        {
            var list = targets.ToList();

            if (item.Category.StartsWith(NativeTabPrefix, StringComparison.Ordinal))
            {
                string source = item.Category[NativeTabPrefix.Length..];
                LightEffectEngine.StopEffect(list);
                var running = new List<DeviceItem>();
                var stopped = new List<DeviceItem>();
                foreach (var d in list.Where(d => DataPoolDevices.GetPresetSourceName(d) == source))
                {
                    var effect = DataPoolDevices.GetNativeEffects(d)
                        .FirstOrDefault(e => string.Equals(e.Title, item.Title, StringComparison.OrdinalIgnoreCase));
                    if (effect is null) continue;
                    (DataPoolDevices.ApplyNativeEffect(d, effect) ? running : stopped).Add(d);
                }
                LightEffectEngine.MarkNativeEffect(running, true);
                if (stopped.Count > 0) LightEffectEngine.MarkNativeEffect(stopped, false);
            }
            else if (item.Key == "stop")
            {
                LightEffectEngine.StopAllEffects(list);
                foreach (var d in list.Where(DataPoolDevices.ResetNativeEffectOnStop))
                    DataPoolDevices.StopNativeEffect(d);
            }
            else if (item.ID < 0)
            {
                var effect = (LightCustomEffect)item.ID;
                var effectLights = list
                    .Where(IsEffectTarget)
                    .Where(d => LightEffectEngine.IsEffectSupported(effect, d))
                    .ToList();
                if (effectLights.Count > 0)
                    LightEffectEngine.StartEffect(effect, effectLights);
            }
        }
    }
}
