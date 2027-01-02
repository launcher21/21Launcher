using Microsoft.Maui.Storage;

namespace Launcher21
{
    public record SettingResult(int ID, bool Changed, bool ResetRequired = false, bool NeedsLayoutRefresh = false, bool NeedsPageInit = false, bool NeedsModuleRefresh = false);

    public class SettingFunctions
    {
        public void DeleteAllSettings()
        {
            // Preserve all AppFlow flags so the permission/setup dialogs don't re-appear after reset
            var appFlowStorage = new SimpleStorage("AppFlow");
            bool welcomeShown = appFlowStorage.Get("WelcomeShown", false);
            bool permissionsRequested = appFlowStorage.Get("PermissionsRequested", false);
            bool launcherPromptShown = appFlowStorage.Get("LauncherPromptShown", false);
            bool notificationPromptShown = appFlowStorage.Get("NotificationPromptShown", false);
            bool batteryPromptShown = appFlowStorage.Get("BatteryPromptShown", false);
            bool countrySelected = appFlowStorage.Get("CountrySelected", false);
            bool smartHomePromptShown = appFlowStorage.Get("SmartHomePromptShown", false);
            var remindersShown = Enum.GetValues<PermissionCheck.ReminderPermission>()
                .Select(PermissionCheck.PermissionReminder.GetStorageKey)
                .Where(key => appFlowStorage.Get(key, false))
                .ToList();

            ClearPreferencesExcept("DeviceConnections|", "PhilipsHueBridges|", "DeviceLocations|", "DevicesOverview_");

            // Restore AppFlow flags
            appFlowStorage.Put("WelcomeShown", welcomeShown);
            appFlowStorage.Put("PermissionsRequested", permissionsRequested);
            appFlowStorage.Put("LauncherPromptShown", launcherPromptShown);
            appFlowStorage.Put("NotificationPromptShown", notificationPromptShown);
            appFlowStorage.Put("BatteryPromptShown", batteryPromptShown);
            appFlowStorage.Put("CountrySelected", countrySelected);
            appFlowStorage.Put("SmartHomePromptShown", smartHomePromptShown);
            foreach (var key in remindersShown)
                appFlowStorage.Put(key, true);
        }

        /// <summary>
        /// Clears all preferences except device related data (credentials, certificates, locations, overviews).
        /// </summary>
        private static void ClearPreferencesExcept(params string[] keepPrefixes)
        {
            try
            {
                var prefs = Android.App.Application.Context.GetSharedPreferences(
                    $"{Android.App.Application.Context.PackageName}_preferences", Android.Content.FileCreationMode.Private);
                if (prefs?.All is not { } all)
                {
                    Preferences.Clear();
                    return;
                }
                using var editor = prefs.Edit()!;
                foreach (var key in all.Keys)
                {
                    if (!keepPrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal)))
                        editor.Remove(key);
                }
                editor.Commit();
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                Preferences.Clear();
            }
        }
    }
}