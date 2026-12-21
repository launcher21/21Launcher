namespace Launcher21.Models.Devices
{
    public static partial class LightEffectEngine
    {
        // Devices running a native effect/scene started via the effect picker (WLED effect, Hue scene, WiZ scene)
        private static readonly HashSet<string> _nativeEffectDevices = [];

        /// <summary>Marks devices as running (or no longer running) a native device effect.</summary>
        public static void MarkNativeEffect(IEnumerable<DeviceItem> devices, bool active)
        {
            bool changed = false;
            lock (_lock)
            {
                foreach (var d in devices)
                {
                    changed |= active ? _nativeEffectDevices.Add(d.ID) : _nativeEffectDevices.Remove(d.ID);
                }
            }
            if (changed) DataPoolDevices.NotifyItemsBulkUpdated();
        }

        /// <summary>True if a software effect or a native effect started from the app runs on the device.</summary>
        public static bool IsAnyEffectActive(DeviceItem device)
        {
            if (IsEffectActiveFor(device)) return true;
            lock (_lock) { return _nativeEffectDevices.Contains(device.ID); }
        }

        /// <summary>Stops software and native effects on the given devices.</summary>
        public static void StopAllEffects(IEnumerable<DeviceItem> devices)
        {
            var list = devices.ToList();
            if (list.Count == 0) return;

            List<DeviceItem> native;
            lock (_lock) { native = list.Where(d => _nativeEffectDevices.Contains(d.ID)).ToList(); }

            StopEffect(list);
            foreach (var d in native)
                DataPoolDevices.StopNativeEffect(d);
            MarkNativeEffect(list, false);
        }
    }
}
