namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Grouping ("Gruppieren") is stored per category and per room (toggled via the FAB on the page).
    /// The global checkbox in SettingsDevices overrides all of them: it stores its value and bumps a stamp,
    /// so every per-category/per-room value saved before the change falls back to the global value.
    /// </summary>
    public static class DevicesGroupingSettings
    {
        private const string AllKey = "DevicesShowGroupsAll";
        private const string StampKey = "DevicesShowGroupsStamp";

        public static bool GetAll(SimpleStorage settings) => settings.Get(AllKey, true);

        public static void SetAll(SimpleStorage settings, bool value)
        {
            settings.Put(AllKey, value);
            settings.Put(StampKey, settings.Get(StampKey, 0) + 1);
        }

        public static bool Get(SimpleStorage settings, DevicesView view, string? room)
        {
            string stored = settings.Get(GetKey(view, room), string.Empty);
            string prefix = settings.Get(StampKey, 0) + "|";
            if (stored.StartsWith(prefix, StringComparison.Ordinal) && bool.TryParse(stored[prefix.Length..], out bool value))
                return value;
            return GetAll(settings);
        }

        public static void Set(SimpleStorage settings, DevicesView view, string? room, bool value)
            => settings.Put(GetKey(view, room), $"{settings.Get(StampKey, 0)}|{value}");

        private static string GetKey(DevicesView view, string? room) => !string.IsNullOrEmpty(room)
            ? $"DevicesRoomShowGroups_{room}"
            : $"DevicesShowGroups_{(view == DevicesView.Overview ? DevicesView.Lights : view)}";
    }
}
