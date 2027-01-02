using Android;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Widget;
using AndroidX.Core.App;
using Microsoft.Maui.Devices.Sensors;

namespace Launcher21.PermissionCheck
{
    internal enum ReminderPermission { Calendar, Location, Photos, NotificationAccess }

    /// <summary>
    /// Asks once more for a permission that was denied during setup, as soon as the user opens a page that needs it.
    /// Each permission is asked for only once and never in the session in which the setup requested it.
    /// </summary>
    internal static class PermissionReminder
    {
        private const int RequestCode = 1021;
        private const int NotificationAccessRequestCode = 1022;
        private const int ShowDelayMs = 1200;
        private const int MaxIdleSeconds = 15;
        private const int MinSecondsBetweenReminders = 30;
        private const int AutoDeniedMaxMs = 2000;
        private const int OpenSettingsDelayMs = 500;
        private const int ReloadDelayMs = 700;
        private const int ReturnFallbackDelayMs = 1000;
        private const int LocationFixTimeoutSeconds = 8;

        private static readonly Handler _handler = new(Looper.MainLooper!);
        private static readonly SimpleStorage _storage = new("AppFlow");

        private static int _checkId;
        private static ReminderPermission? _scheduled;
        private static ReminderPermission? _active;
        private static Action? _onGranted;
        private static bool _waitingForSettings;
        private static bool _rationaleBefore;
        private static long _requestStarted;
        private static DateTime _lastShown = DateTime.MinValue;

        public static string GetStorageKey(ReminderPermission permission) => $"PermissionReminderShown{permission}";

        /// <summary>
        /// Call whenever the page using the permission becomes visible. Pages are also switched automatically,
        /// so the question only appears after a recent user action and while the page is still shown.
        /// </summary>
        public static void Check(Activity? activity, ReminderPermission permission, Func<bool> isPageVisible, Action onGranted)
        {
            if (activity is not MainActivity main || _active is not null || _scheduled == permission
                || AppStartFlow.PermissionsRequestedInSession || !ShouldAsk(permission))
                return;

            _scheduled = permission;
            int checkId = ++_checkId;
            _handler.PostDelayed(() =>
            {
                if (checkId != _checkId) return;
                _scheduled = null;
                try
                {
                    bool userIsActive = (DateTime.Now - AppLayout.UserLastAction).TotalSeconds <= MaxIdleSeconds;
                    bool tooSoon = (DateTime.Now - _lastShown).TotalSeconds < MinSecondsBetweenReminders;
                    if (_active is null && userIsActive && !tooSoon && main.CanShowPermissionReminder
                        && isPageVisible() && ShouldAsk(permission))
                        Show(main, permission, onGranted);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, ShowDelayMs);
        }

        /// <summary>Must be called from MainActivity.OnRequestPermissionsResult.</summary>
        public static void OnRequestPermissionsResult(MainActivity activity, int requestCode, int resultCount)
        {
            if (requestCode != RequestCode || _active is not { } permission) return;

            if (!IsMissing(permission))
            {
                Complete();
                return;
            }

            // Android denies without showing its dialog once the user has refused permanently
            bool deniedWithoutDialog = resultCount > 0 && !_rationaleBefore && !ShouldShowRationale(activity, permission)
                && System.Environment.TickCount64 - _requestStarted < AutoDeniedMaxMs;
            if (!deniedWithoutDialog)
            {
                Finish();
                return;
            }

            // The result arrives before OnResume, which would otherwise be taken for the return from the settings
            _handler.PostDelayed(() => OpenAppSettings(activity), OpenSettingsDelayMs);
        }

        /// <summary>Must be called from MainActivity.OnResume.</summary>
        public static void OnActivityResumed()
        {
            if (!_waitingForSettings || _active is not { } permission) return;

            if (IsMissing(permission))
                Finish();
            else
                Complete();
        }

        private static bool ShouldAsk(ReminderPermission permission) =>
            !_storage.Get(GetStorageKey(permission), false) && IsMissing(permission);

        private static bool IsMissing(ReminderPermission permission) => permission switch
        {
            ReminderPermission.Calendar => !PermissionManager.HasCalendarPermission() || !PermissionManager.HasCalendarWritePermission(),
            ReminderPermission.Location => !PermissionManager.HasLocationPermission(),
            ReminderPermission.Photos => !PermissionManager.HasPhotoPermission(),
            _ => !NotificationAccessHelper.HasNotificationAccess(Android.App.Application.Context)
        };

        private static void Show(MainActivity activity, ReminderPermission permission, Action onGranted)
        {
            _active = permission;
            _onGranted = onGranted;
            _lastShown = DateTime.Now;
            _storage.Put(GetStorageKey(permission), true);

            if (permission == ReminderPermission.NotificationAccess)
            {
                NotificationAccessHelper.ShowDisclosure(activity, () => OpenNotificationAccess(activity), Finish);
                return;
            }

            var (icon, title, message) = permission switch
            {
                ReminderPermission.Calendar when PermissionManager.HasCalendarPermission() =>
                    (Resource.Drawable.FABCalendar, Resource.String.ReminderCalendarWriteTitle, Resource.String.ReminderCalendarWriteMessage),
                ReminderPermission.Calendar =>
                    (Resource.Drawable.FABCalendar, Resource.String.ReminderCalendarTitle, Resource.String.ReminderCalendarMessage),
                ReminderPermission.Location =>
                    (Resource.Drawable.FABMapPosition, Resource.String.ReminderLocationTitle, Resource.String.ReminderLocationMessage),
                _ => (Resource.Drawable.FABImage, Resource.String.ReminderPhotosTitle, Resource.String.ReminderPhotosMessage)
            };

            try
            {
                PermissionStyleDialog.Show(activity, icon, activity.GetString(title), activity.GetString(message),
                    activity.GetString(Resource.String.ReminderAllow), () => RequestPermission(activity, permission),
                    activity.GetString(Resource.String.NotificationAccessDecline), Finish);
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                Finish();
            }
        }

        private static void RequestPermission(MainActivity activity, ReminderPermission permission)
        {
            try
            {
                _rationaleBefore = ShouldShowRationale(activity, permission);
                _requestStarted = System.Environment.TickCount64;
                ActivityCompat.RequestPermissions(activity, GetPermissions(permission), RequestCode);
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                Finish();
            }
        }

        private static string[] GetPermissions(ReminderPermission permission)
        {
            switch (permission)
            {
                case ReminderPermission.Calendar:
                    return [Manifest.Permission.ReadCalendar, Manifest.Permission.WriteCalendar];
                case ReminderPermission.Location:
                    return [Manifest.Permission.AccessFineLocation, Manifest.Permission.AccessCoarseLocation];
                default:
                    var list = new List<string>
                    {
                        OperatingSystem.IsAndroidVersionAtLeast(33)
                            ? Manifest.Permission.ReadMediaImages
                            : Manifest.Permission.ReadExternalStorage
                    };
                    if (OperatingSystem.IsAndroidVersionAtLeast(29)) list.Add(Manifest.Permission.AccessMediaLocation);
                    if (OperatingSystem.IsAndroidVersionAtLeast(34)) list.Add(PermissionManager.PartialPhotoPermission);
                    return [.. list];
            }
        }

        private static bool ShouldShowRationale(Activity activity, ReminderPermission permission) =>
            GetPermissions(permission).Any(p => ActivityCompat.ShouldShowRequestPermissionRationale(activity, p));

        private static void OpenAppSettings(MainActivity activity)
        {
            try
            {
                MainActivity.SuppressHomeToHomeOnce = true;
                _waitingForSettings = true;
                activity.StartActivity(new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings,
                    Android.Net.Uri.Parse($"package:{activity.PackageName}")));
                Toast.MakeText(activity, Resource.String.ReminderSettingsHint, ToastLength.Long)?.Show();
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                MainActivity.SuppressHomeToHomeOnce = false;
                Finish();
            }
        }

        private static void OpenNotificationAccess(MainActivity activity)
        {
            MainActivity.SuppressHomeToHomeOnce = true;
            _waitingForSettings = true;

            // Close the page as soon as access is granted
            void OnListenerConnected()
            {
                NLService.ListenerConnected -= OnListenerConnected;
                _handler.Post(() =>
                {
                    if (!_waitingForSettings) return;
                    activity.FinishActivity(NotificationAccessRequestCode);

                    // Some devices show the page in a separate task, which FinishActivity cannot close
                    _handler.PostDelayed(() =>
                    {
                        if (!_waitingForSettings || activity.IsDestroyed) return;
                        try { activity.StartActivity(LauncherHelper.CreateShowAppIntent(activity)); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }, ReturnFallbackDelayMs);
                });
            }

            NLService.ListenerConnected += OnListenerConnected;
            if (NotificationAccessHelper.RequestNotificationAccess(activity, NotificationAccessRequestCode))
                return;

            NLService.ListenerConnected -= OnListenerConnected;
            MainActivity.SuppressHomeToHomeOnce = false;
            Finish();
        }

        private static async void Complete()
        {
            var permission = _active;
            var onGranted = _onGranted;
            Finish();

            try
            {
                // MainActivity navigates to the current page again shortly after OnResume
                await Task.Delay(ReloadDelayMs);

                // Without a first fix the device may not know any last position yet.
                // MAUI would ask again if only approximate access was granted.
                if (permission == ReminderPermission.Location && PermissionManager.HasPreciseLocationPermission())
                {
                    try
                    {
                        await Geolocation.GetLocationAsync(new GeolocationRequest(
                            GeolocationAccuracy.Medium, TimeSpan.FromSeconds(LocationFixTimeoutSeconds)));
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                onGranted?.Invoke();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void Finish()
        {
            _active = null;
            _onGranted = null;
            _waitingForSettings = false;
        }
    }
}
