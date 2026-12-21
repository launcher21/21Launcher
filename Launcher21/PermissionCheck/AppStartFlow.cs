using Android.App;
using Android.Content;
using Android.Widget;
using Launcher21;

namespace Launcher21.PermissionCheck
{
    /// <summary>
    /// Orchestriert den kompletten Start-Flow:
    /// 1. Runtime Permissions
    /// 2. Notification-Access
    /// 3. Launcher-Check (optional)
    /// 4. Start der Launcher-UI
    /// </summary>
    public class AppStartFlow
    {
        private readonly Activity _activity;
        private readonly PermissionManager _permissionManager;
        private readonly Action _onReady;

        // Static so the flag survives across Activity instances within the same process.
        // WelcomeActivity and MainActivity each create their own AppStartFlow, but once
        // permissions have been handled in WelcomeActivity the flag stays true for the
        // rest of the process lifetime. It resets automatically on the next app start.
        private static bool _permissionsHandled;

        public PermissionManager PermissionManager => _permissionManager;

        public AppStartFlow(Activity activity, Action onReady)
        {
            _activity = activity;
            _onReady = onReady;
            _permissionManager = new PermissionManager(activity);
        }

        /// <summary>
        /// Startet den gesamten Initialisierungsprozess.
        /// </summary>
        public void Start()
        {
            var storage = new SimpleStorage("AppFlow");

            if (!storage.Get("WelcomeShown", false))
            {
                _activity.StartActivity(new Intent(_activity, typeof(WelcomeActivity)));
                return;
            }

            if (_permissionsHandled)
            {
                // Permissions were already handled in this flow instance (e.g. OnResume
                // fired after the permission dialog closed) - skip straight to the next step.
                ContinueAfterPermissions(storage);
                return;
            }

            // Only request permissions once (on first run). If the user denied them,
            // never ask again automatically on subsequent app starts.
            bool permissionsAlreadyRequested = storage.Get("PermissionsRequested", false);
            if (permissionsAlreadyRequested)
            {
                _permissionsHandled = true;
                ContinueAfterPermissions(storage);
                return;
            }

            _permissionManager.RequestAllPermissions(allGranted =>
            {
                storage.Put("PermissionsRequested", true);
                _permissionsHandled = true;
                ContinueAfterPermissions(storage);
            });
        }

        private void ContinueAfterPermissions(SimpleStorage storage)
        {
            if (!LauncherHelper.IsDefaultLauncher(_activity))
            {
                bool launcherPromptShown = storage.Get("LauncherPromptShown", false);
                if (!launcherPromptShown)
                {
                    // Prompt once - user can skip by simply coming back without setting it
                    storage.Put("LauncherPromptShown", true);
                    LauncherHelper.RequestSetAsLauncher(_activity);
                    return;
                }
                // User already saw the prompt and chose not to set this as default - continue
            }

            if (!NotificationAccessHelper.HasNotificationAccess(_activity))
            {
                bool notificationPromptShown = storage.Get("NotificationPromptShown", false);
                if (!notificationPromptShown)
                {
                    // Prompt once - user can skip by simply coming back without granting it
                    storage.Put("NotificationPromptShown", true);
                    NotificationAccessHelper.RequestNotificationAccess(_activity);
                    return;
                }
                // User already saw the prompt and chose not to grant it - continue
            }

            if (!PermissionManager.IsIgnoringBatteryOptimizations())
            {
                bool batteryPromptShown = storage.Get("BatteryPromptShown", false);
                if (!batteryPromptShown)
                {
                    storage.Put("BatteryPromptShown", true);
                    PermissionManager.RequestBatteryOptimization(_activity);
                    return;
                }
            }

            // Country selection - only show when locale is unreliable and not yet selected
            if (!CountryService.IsLocaleReliable() && !storage.Get("CountrySelected", false))
            {
                storage.Put("CountrySelected", true);
                ShowCountrySelectionDialog(() => ContinueAfterCountry(storage));
                return;
            }

            ContinueAfterCountry(storage);
        }

        /// <summary>
        /// Zeigt eine Fehlermeldung als Toast an.
        /// </summary>
        private void ShowError(string message)
        {
            Toast.MakeText(_activity, message, ToastLength.Long)?.Show();
        }

        /// <summary>
        /// Continues the setup flow after country selection.
        /// Shows the SmartHome question if not yet answered.
        /// </summary>
        private void ContinueAfterCountry(SimpleStorage storage)
        {
            if (!storage.Get("SmartHomePromptShown", false))
            {
                storage.Put("SmartHomePromptShown", true);
                ShowSmartHomeQuestion(StartApplication);
                return;
            }

            StartApplication();
        }

        /// <summary>
        /// Wird aufgerufen, wenn alle Checks erfolgreich waren.
        /// Hier startest du deine Launcher-UI.
        /// </summary>
        private void StartApplication()
        {
            _onReady();
        }

        /// <summary>
        /// Shows a simple country picker dialog when the device locale cannot
        /// reliably determine the user's country.  On selection the choice is
        /// persisted via <see cref="CountryService.SetUserCountry"/>;
        /// on cancel the locale fallback (Germany) is kept.
        /// </summary>
        private void ShowCountrySelectionDialog(Action onComplete)
        {
            var countries = CountryService.All
                .OrderBy(c => c.NativeName, StringComparer.CurrentCulture)
                .ToArray();

            var displayNames = countries.Select(c => c.NativeName).ToArray();

            _activity.RunOnUiThread(() =>
            {
                try
                {
                    var builder = new AlertDialog.Builder(_activity);
                    builder.SetTitle(_activity.Resources?.GetString(Resource.String.CountrySelectionTitle) ?? "\U0001F30D  Land / Country");
                    builder.SetItems(displayNames, (_, args) =>
                    {
                        var selected = countries[args.Which];
                        CountryService.SetUserCountry(selected.Code);
                        onComplete();
                    });

                    // Allow cancel - fall back to Germany (default of DetectFromLocale)
                    builder.SetCancelable(true);
                    builder.SetOnCancelListener(new DialogCancelListener(onComplete));

                    builder.Show();
                }
                catch
                {
                    onComplete();
                }
            });
        }

        /// <summary>
        /// Shows a dialog asking the user whether they want to use SmartHome device control.
        /// If "No", the Devices page (Page 600) is hidden.
        /// </summary>
        private void ShowSmartHomeQuestion(Action onComplete)
        {
            _activity.RunOnUiThread(() =>
            {
                try
                {
                    var resources = _activity.Resources;
                    string title = resources?.GetString(Resource.String.SmartHomeQuestionTitle) ?? "Smart Home";
                    string message = resources?.GetString(Resource.String.SmartHomeQuestionMessage)
                        ?? "Möchtest du mit dieser App auch SmartHome-Geräte steuern?";
                    string yes = resources?.GetString(Resource.String.Yes) ?? "Ja";
                    string no = resources?.GetString(Resource.String.No) ?? "Nein";

                    var builder = new AlertDialog.Builder(_activity);
                    builder.SetTitle(title);
                    builder.SetMessage(message);
                    builder.SetPositiveButton(yes, (_, _) =>
                    {
                        // SmartHome enabled - Devices page stays visible (default), house status and device tiles are shown on the home page
                        try
                        {
                            var homeSettings = new SimpleStorage("SettingsHome110");
                            homeSettings.Put("HomeDisplayHouse", true);
                            homeSettings.Put("HomeDisplayDevices", true);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        onComplete();
                    });
                    builder.SetNegativeButton(no, (_, _) =>
                    {
                        // SmartHome disabled - hide Devices page
                        try
                        {
                            var pageSettings = new SimpleStorage("SettingsPage600");
                            pageSettings.Put("Visibility", false);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        onComplete();
                    });
                    builder.SetCancelable(false);
                    builder.Show();
                }
                catch
                {
                    onComplete();
                }
            });
        }

        private sealed class DialogCancelListener(Action onComplete) : Java.Lang.Object, IDialogInterfaceOnCancelListener
        {
            public void OnCancel(IDialogInterface? dialog) => onComplete();
        }
    }
}
