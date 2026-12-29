using Android.App;
using Android.Content;
using Android.OS;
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

        private const int LauncherRequestCode = 1011;
        private const int NotificationAccessRequestCode = 1012;
        private const int HomeSwitchDelayMs = 700;
        private const int ReturnFallbackDelayMs = 1000;
        private const int PageOpenTimeoutMs = 2500;

        private enum SystemPage { None, Launcher, NotificationAccess, Battery }

        private readonly Handler _handler = new(Looper.MainLooper!);
        private SystemPage _openPage;
        private bool _pausedSincePageOpened;
        private bool _isPaused;
        private bool _dialogOpen;
        private bool _completed;

        public PermissionManager PermissionManager => _permissionManager;

        public AppStartFlow(Activity activity, Action onReady)
        {
            _activity = activity;
            _onReady = onReady;
            _permissionManager = new PermissionManager(activity);
        }

        /// <summary>Must be called from Activity.OnPause.</summary>
        public void OnActivityPaused()
        {
            _isPaused = true;
            if (_openPage != SystemPage.None)
                _pausedSincePageOpened = true;
        }

        /// <summary>Must be called from Activity.OnDestroy.</summary>
        public void Dispose()
        {
            _completed = true;
            NLService.ListenerConnected -= OnNotificationAccessGranted;
            _handler.RemoveCallbacksAndMessages(null);
        }

        /// <summary>
        /// Startet den gesamten Initialisierungsprozess bzw. setzt ihn fort. Aufruf bei jedem OnResume.
        /// </summary>
        public void Start()
        {
            _isPaused = false;
            if (_completed || _dialogOpen || _activity.IsFinishing)
                return;

            if (_openPage != SystemPage.None)
            {
                // The permission result is delivered right before OnResume. A page opened from that callback is
                // not visible yet, so this resume is no return from it - continuing would stack the next page on top.
                if (!_pausedSincePageOpened)
                {
                    // Still in front after a while: the page did not open, carry on without it
                    _handler.PostDelayed(() =>
                    {
                        if (_isPaused || _pausedSincePageOpened || _openPage == SystemPage.None) return;
                        _pausedSincePageOpened = true;
                        Start();
                    }, PageOpenTimeoutMs);
                    return;
                }

                var returnedFrom = _openPage;
                _openPage = SystemPage.None;
                NLService.ListenerConnected -= OnNotificationAccessGranted;

                if (returnedFrom == SystemPage.Launcher && LauncherHelper.IsDefaultLauncher(_activity))
                {
                    // After the choice Android may start the app again as home screen; that instance then continues
                    // the flow and removes this one. Wait briefly so that not both open the next page.
                    _handler.PostDelayed(() =>
                    {
                        if (!_isPaused) Start();
                    }, HomeSwitchDelayMs);
                    return;
                }
            }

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
                    MarkPageOpened(SystemPage.Launcher);
                    if (LauncherHelper.RequestSetAsLauncher(_activity, LauncherRequestCode))
                        return;
                    _openPage = SystemPage.None;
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
                    MarkPageOpened(SystemPage.NotificationAccess);
                    NLService.ListenerConnected -= OnNotificationAccessGranted;
                    NLService.ListenerConnected += OnNotificationAccessGranted;
                    if (NotificationAccessHelper.RequestNotificationAccess(_activity, NotificationAccessRequestCode))
                        return;
                    NLService.ListenerConnected -= OnNotificationAccessGranted;
                    _openPage = SystemPage.None;
                }
                // User already saw the prompt and chose not to grant it - continue
            }

            if (!PermissionManager.IsIgnoringBatteryOptimizations())
            {
                bool batteryPromptShown = storage.Get("BatteryPromptShown", false);
                if (!batteryPromptShown)
                {
                    storage.Put("BatteryPromptShown", true);
                    MarkPageOpened(SystemPage.Battery);
                    if (PermissionManager.RequestBatteryOptimization(_activity))
                        return;
                    _openPage = SystemPage.None;
                }
            }

            // Country selection - only show when locale is unreliable and not yet selected
            if (!CountryService.IsLocaleReliable() && !storage.Get("CountrySelected", false))
            {
                _dialogOpen = true;
                ShowCountrySelectionDialog(() =>
                {
                    _dialogOpen = false;
                    storage.Put("CountrySelected", true);
                    ContinueAfterCountry(storage);
                });
                return;
            }

            ContinueAfterCountry(storage);
        }

        private void MarkPageOpened(SystemPage page)
        {
            _openPage = page;
            _pausedSincePageOpened = false;
        }

        /// <summary>
        /// Closes the notification access page as soon as access was granted, so the user does not have to
        /// navigate back. OnResume then continues the flow.
        /// </summary>
        private void OnNotificationAccessGranted()
        {
            NLService.ListenerConnected -= OnNotificationAccessGranted;
            _handler.Post(() =>
            {
                if (_openPage != SystemPage.NotificationAccess || _activity.IsFinishing) return;
                _activity.FinishActivity(NotificationAccessRequestCode);

                // Some devices show the page in a separate task, which FinishActivity cannot close
                _handler.PostDelayed(() =>
                {
                    if (_openPage != SystemPage.NotificationAccess || _activity.IsFinishing) return;
                    try
                    {
                        Intent intent;
                        if (_activity is MainActivity)
                        {
                            intent = LauncherHelper.CreateShowAppIntent(_activity);
                        }
                        else
                        {
                            intent = new Intent(_activity, _activity.GetType());
                            intent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
                        }
                        _activity.StartActivity(intent);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }, ReturnFallbackDelayMs);
            });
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
                _dialogOpen = true;
                ShowSmartHomeQuestion(() =>
                {
                    _dialogOpen = false;
                    storage.Put("SmartHomePromptShown", true);
                    StartApplication();
                });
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
            if (_completed) return;
            _completed = true;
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
                    builder.SetMessage($"{message}\n\n{_activity.GetString(Resource.String.SafetyNoticeText)}");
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
