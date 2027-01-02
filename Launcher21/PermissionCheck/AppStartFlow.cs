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
    /// 2. Notification-Access (mit Hinweis und Zustimmung)
    /// 3. Exakte Alarme, Land, SmartHome-Frage
    /// 4. Launcher-Check (zuletzt, weil Android die App danach als Startbildschirm neu starten kann)
    /// 5. Start der Launcher-UI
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

        /// <summary>True if the setup asked for the permissions since the process was started.</summary>
        internal static bool PermissionsRequestedInSession { get; private set; }

        private const int LauncherRequestCode = 1011;
        private const int NotificationAccessRequestCode = 1012;
        private const int HomeSwitchDelayMs = 700;
        private const int ReturnFallbackDelayMs = 1000;
        private const int PageOpenTimeoutMs = 2500;

        private enum SystemPage { None, Launcher, NotificationAccess, ExactAlarm }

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

            PermissionsRequestedInSession = true;
            _permissionManager.RequestAllPermissions(allGranted =>
            {
                storage.Put("PermissionsRequested", true);
                _permissionsHandled = true;
                ContinueAfterPermissions(storage);
            });
        }

        private void ContinueAfterPermissions(SimpleStorage storage)
        {
            // Prompt once - user can decline or simply come back without granting it
            if (!NotificationAccessHelper.HasNotificationAccess(_activity) && !storage.Get("NotificationPromptShown", false))
            {
                _dialogOpen = true;
                NotificationAccessHelper.ShowDisclosure(_activity,
                    () =>
                    {
                        _dialogOpen = false;
                        storage.Put("NotificationPromptShown", true);
                        MarkPageOpened(SystemPage.NotificationAccess);
                        NLService.ListenerConnected -= OnNotificationAccessGranted;
                        NLService.ListenerConnected += OnNotificationAccessGranted;
                        if (NotificationAccessHelper.RequestNotificationAccess(_activity, NotificationAccessRequestCode))
                            return;
                        NLService.ListenerConnected -= OnNotificationAccessGranted;
                        _openPage = SystemPage.None;
                        ContinueAfterPermissions(storage);
                    },
                    () =>
                    {
                        _dialogOpen = false;
                        storage.Put("NotificationPromptShown", true);
                        ContinueAfterPermissions(storage);
                    });
                return;
            }

            // Only relevant for configured alarms or screen times (e.g. after an update removed the automatic permission)
            if (!PermissionManager.HasExactAlarmPermission() && UsesScheduledAlarms() && !storage.Get("ExactAlarmPromptShown", false))
            {
                storage.Put("ExactAlarmPromptShown", true);
                _dialogOpen = true;
                ShowExactAlarmQuestion(allow =>
                {
                    _dialogOpen = false;
                    if (allow)
                    {
                        MarkPageOpened(SystemPage.ExactAlarm);
                        if (PermissionManager.OpenExactAlarmSettings(_activity))
                            return;
                        _openPage = SystemPage.None;
                    }
                    ContinueAfterPermissions(storage);
                });
                return;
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

        private static bool UsesScheduledAlarms()
        {
            var settings = new SimpleStorage("UserSettings");
            for (int alarmNum = 1; alarmNum <= 3; alarmNum++)
            {
                if (settings.Get($"TimeAlarmOn{alarmNum}", false))
                    return true;
            }

            return settings.Get("KeepScreenOn", false)
                && (settings.Get("KeepScreenOnFrom", 0) != 0 || settings.Get("KeepScreenOnTo", 0) != 0);
        }

        private void ShowExactAlarmQuestion(Action<bool> onComplete)
        {
            _activity.RunOnUiThread(() =>
            {
                try
                {
                    PermissionStyleDialog.Show(_activity, Resource.Drawable.FABAlarm,
                        _activity.GetString(Resource.String.Alarmclock),
                        _activity.GetString(Resource.String.ExactAlarmPromptMessage),
                        _activity.GetString(Resource.String.Yes), () => onComplete(true),
                        _activity.GetString(Resource.String.No), () => onComplete(false));
                }
                catch (Exception exSwallowed)
                {
                    global::Launcher21.AppLog.Swallowed(exSwallowed);
                    onComplete(false);
                }
            });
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
            if (!storage.Get("MapProviderPromptShown", false) && ShouldAskMapProvider())
            {
                _dialogOpen = true;
                ShowMapProviderQuestion(() =>
                {
                    _dialogOpen = false;
                    storage.Put("MapProviderPromptShown", true);
                    ContinueAfterCountry(storage);
                });
                return;
            }

            if (!storage.Get("SmartHomePromptShown", false))
            {
                _dialogOpen = true;
                ShowSmartHomeQuestion(() =>
                {
                    _dialogOpen = false;
                    storage.Put("SmartHomePromptShown", true);
                    ContinueToLauncherPrompt(storage);
                });
                return;
            }

            ContinueToLauncherPrompt(storage);
        }

        private bool ShouldAskMapProvider() =>
            new SimpleStorage("UserSettings").Get("NavigationServiceTier", "").Length == 0
            && NavigationSettingsDialog.IsGoogleMapAvailable(_activity);

        private void ShowMapProviderQuestion(Action onComplete)
        {
            void Choose(string tier)
            {
                new SimpleStorage("UserSettings").Put("NavigationServiceTier", tier);
                onComplete();
            }

            _activity.RunOnUiThread(() =>
            {
                try
                {
                    PermissionStyleDialog.Show(_activity, Resource.Drawable.FABMap,
                        _activity.GetString(Resource.String.MapProviderPromptTitle),
                        _activity.GetString(Resource.String.MapProviderPromptMessage),
                        "OpenStreetMap", () => Choose("Free"),
                        "Google Maps", () => Choose("Premium"),
                        details: _activity.GetString(Resource.String.MapProviderPromptDetails),
                        notice: _activity.GetString(Resource.String.MapProviderPromptNotice),
                        infoText: _activity.GetString(Resource.String.MapProviderPromptInfoButton),
                        onInfo: () => PermissionStyleDialog.ShowInfo(_activity, Resource.Drawable.FABMap,
                            "Google Maps API Key",
                            _activity.GetString(Resource.String.SettingsNavGoogleInfoText),
                            _activity.GetString(Android.Resource.String.Ok)));
                }
                catch (Exception exSwallowed)
                {
                    global::Launcher21.AppLog.Swallowed(exSwallowed);
                    onComplete();
                }
            });
        }

        private void ContinueToLauncherPrompt(SimpleStorage storage)
        {
            // Prompt once - user can skip by simply coming back without setting it
            if (!LauncherHelper.IsDefaultLauncher(_activity) && !storage.Get("LauncherPromptShown", false))
            {
                storage.Put("LauncherPromptShown", true);
                MarkPageOpened(SystemPage.Launcher);
                if (LauncherHelper.RequestSetAsLauncher(_activity, LauncherRequestCode))
                    return;
                _openPage = SystemPage.None;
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
                    // Cancel falls back to Germany (default of DetectFromLocale)
                    PermissionStyleDialog.ShowList(_activity, Resource.Drawable.FABMap,
                        _activity.Resources?.GetString(Resource.String.CountrySelectionTitle) ?? "Land / Country",
                        displayNames,
                        index =>
                        {
                            CountryService.SetUserCountry(countries[index].Code);
                            onComplete();
                        },
                        onComplete);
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

                    // First paragraph is the question itself, the rest is explanation
                    var parts = message.Split("\n\n", 2);
                    PermissionStyleDialog.Show(_activity, Resource.Drawable.AppHome, title, parts[0],
                        yes, () =>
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
                        },
                        no, () =>
                        {
                            // SmartHome disabled - hide Devices page
                            try
                            {
                                var pageSettings = new SimpleStorage("SettingsPage600");
                                pageSettings.Put("Visibility", false);
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            onComplete();
                        },
                        details: parts.Length > 1 ? parts[1] : null,
                        notice: _activity.GetString(Resource.String.SafetyNoticeText));
                }
                catch
                {
                    onComplete();
                }
            });
        }
    }
}
