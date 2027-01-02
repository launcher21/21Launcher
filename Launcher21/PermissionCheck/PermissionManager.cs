using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Microsoft.Maui.ApplicationModel;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Launcher21.PermissionCheck
{
    public class PermissionManager
    {
        private readonly Activity _activity;
        private Action<bool>? _onResult;
        private bool _requestInFlight;

        private const int RequestCode = 1001;
        internal const string PartialPhotoPermission = "android.permission.READ_MEDIA_VISUAL_USER_SELECTED";

        public PermissionManager(Activity activity)
        {
            _activity = activity;
        }

        public void RequestAllPermissions(Action<bool> onResult)
        {
            // Prevent re-entry: OnResume fires again after the system permission dialog
            // closes, which would call Start() → RequestAllPermissions() a second time
            // before OnRequestPermissionsResult has been delivered.
            if (_requestInFlight)
                return;

            _onResult = onResult;

            var missing = GetMissingRuntimePermissions();

            if (missing.Length == 0)
            {
                onResult(true);
                return;
            }

            _requestInFlight = true;
            ActivityCompat.RequestPermissions(_activity, missing, RequestCode);
        }

        public void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
        {
            if (requestCode != RequestCode)
                return;

            _requestInFlight = false;

            bool allGranted = true;

            foreach (var result in grantResults)
            {
                if (result != Permission.Granted)
                {
                    allGranted = false;
                    break;
                }
            }

            _onResult?.Invoke(allGranted);
        }

        private string[] GetMissingRuntimePermissions()
        {
            var list = new List<string>();

            void AddIfMissing(string permission, int minSdk = 23)
            {
                if ((int)Build.VERSION.SdkInt >= minSdk &&
                    ContextCompat.CheckSelfPermission(_activity, permission) != Permission.Granted)
                {
                    list.Add(permission);
                }
            }

            // Standort
            AddIfMissing(Manifest.Permission.AccessFineLocation);
            AddIfMissing(Manifest.Permission.AccessCoarseLocation);

            // Kalender
            AddIfMissing(Manifest.Permission.ReadCalendar);
            AddIfMissing(Manifest.Permission.WriteCalendar);

            // Android 10+ (API 29)
            if ((int)Build.VERSION.SdkInt >= 29)
            {
                AddIfMissing(Manifest.Permission.AccessMediaLocation, 29);
            }

            // Fotos (bis Android 12 über die Speicher-Berechtigung)
            if ((int)Build.VERSION.SdkInt >= 33)
            {
                AddIfMissing(Manifest.Permission.ReadMediaImages, 33);
                AddIfMissing(Manifest.Permission.PostNotifications, 33);
            }
            else
            {
                AddIfMissing(Manifest.Permission.ReadExternalStorage);
            }

            // Android 14+ (API 34)
            if ((int)Build.VERSION.SdkInt >= 34)
            {
                AddIfMissing(PartialPhotoPermission, 34);
            }

            return list.ToArray();
        }

        // --- Runtime permission helpers ---

        /// <summary>
        /// Checks location permission status. Never shows a dialog.
        /// </summary>
        public static bool HasLocationPermission()
        {
            return ContextCompat.CheckSelfPermission(
                Android.App.Application.Context,
                Manifest.Permission.AccessFineLocation) == Permission.Granted
            || ContextCompat.CheckSelfPermission(
                Android.App.Application.Context,
                Manifest.Permission.AccessCoarseLocation) == Permission.Granted;
        }

        /// <summary>
        /// False if only approximate location access was granted. Check this before using the MAUI Geolocation API,
        /// which otherwise shows a permission dialog on every call.
        /// </summary>
        public static bool HasPreciseLocationPermission() => IsGranted(Manifest.Permission.AccessFineLocation);

        /// <summary>
        /// Checks photo/media permission status, including access to selected photos only (Android 14+). Never shows a dialog.
        /// </summary>
        public static bool HasPhotoPermission()
        {
            string permission = (int)Build.VERSION.SdkInt >= 33
                ? Manifest.Permission.ReadMediaImages
                : Manifest.Permission.ReadExternalStorage;
            return IsGranted(permission)
                || ((int)Build.VERSION.SdkInt >= 34 && IsGranted(PartialPhotoPermission));
        }

        private static bool IsGranted(string permission) =>
            ContextCompat.CheckSelfPermission(Android.App.Application.Context, permission) == Permission.Granted;

        /// <summary>
        /// Checks calendar permission status. Never shows a dialog.
        /// </summary>
        public static bool HasCalendarPermission()
        {
            return ContextCompat.CheckSelfPermission(
                Android.App.Application.Context,
                Manifest.Permission.ReadCalendar) == Permission.Granted;
        }

        public static bool HasCalendarWritePermission() => IsGranted(Manifest.Permission.WriteCalendar);

        /// <summary>
        /// Requests location permission. Only call from the startup flow, never from fragments.
        /// </summary>
        public static async Task<PermissionStatus> RequestLocationAsync()
        {
            var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (status == PermissionStatus.Granted) return status;
            return await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
        }

        public static async Task<PermissionStatus> RequestCalendarAsync()
        {
            var status = await Permissions.CheckStatusAsync<Permissions.CalendarRead>();
            if (status == PermissionStatus.Granted) return status;
            return await Permissions.RequestAsync<Permissions.CalendarRead>();
        }

        public static async Task<PermissionStatus> RequestNotificationCreateAsync()
        {
            var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
            if (status == PermissionStatus.Granted) return status;
            return await Permissions.RequestAsync<Permissions.PostNotifications>();
        }

        public static bool IsIgnoringBatteryOptimizations()
        {
            try
            {
                var context = Android.App.Application.Context;
                var powerManager = (PowerManager?)context.GetSystemService(Context.PowerService);
                string? packageName = context.PackageName;
                if (powerManager is null || string.IsNullOrEmpty(packageName))
                    return true;

                return powerManager.IsIgnoringBatteryOptimizations(packageName);
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>
        /// Opens the app's settings page, where the battery usage can be set to unrestricted.
        /// (The direct exemption dialog is restricted by Google Play to few app categories.)
        /// </summary>
        public static void RequestBatteryOptimization(Activity activity)
        {
            try
            {
                var uri = Android.Net.Uri.Parse($"package:{activity.PackageName}");
                try
                {
                    var detailsIntent = new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings, uri);
                    detailsIntent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);
                    activity.StartActivity(detailsIntent);
                }
                catch (ActivityNotFoundException)
                {
                    activity.StartActivity(new Intent(Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings));
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>"Alarms &amp; reminders" special access (Android 12+), needed for exact alarms.</summary>
        public static bool HasExactAlarmPermission()
        {
            try
            {
                if (!OperatingSystem.IsAndroidVersionAtLeast(31))
                    return true;

                var alarmManager = (AlarmManager?)Android.App.Application.Context.GetSystemService(Context.AlarmService);
                return alarmManager?.CanScheduleExactAlarms() ?? true;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return true;
            }
        }

        /// <summary>Returns false if the settings page could not be opened.</summary>
        public static bool OpenExactAlarmSettings(Activity activity)
        {
            try
            {
                if (!OperatingSystem.IsAndroidVersionAtLeast(31))
                    return false;

                var uri = Android.Net.Uri.Parse($"package:{activity.PackageName}");
                activity.StartActivity(new Intent(Android.Provider.Settings.ActionRequestScheduleExactAlarm, uri));
                return true;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return false;
            }
        }

        public static Task<PermissionStatus> RequestAlarmAsync()
        {
            if (HasExactAlarmPermission())
                return Task.FromResult(PermissionStatus.Granted);

            var activity = Platform.CurrentActivity;
            if (activity is null)
                return Task.FromResult(PermissionStatus.Unknown);

            OpenExactAlarmSettings(activity);
            return Task.FromResult(PermissionStatus.Denied);
        }

        /// <summary>
        /// Android 14+: full-screen intents (alarm screen on the lock screen) need a special app access
        /// that is not granted automatically on all devices. Opens the settings page if it is missing.
        /// </summary>
        public static void RequestFullScreenIntent()
        {
            try
            {
                if (!OperatingSystem.IsAndroidVersionAtLeast(34))
                    return;

                var activity = Platform.CurrentActivity;
                if (activity is null)
                    return;

                var notificationManager = (NotificationManager?)activity.GetSystemService(Context.NotificationService);
                if (notificationManager is null || notificationManager.CanUseFullScreenIntent())
                    return;

                var uri = Android.Net.Uri.Parse($"package:{activity.PackageName}");
                activity.StartActivity(new Intent(Android.Provider.Settings.ActionManageAppUseFullScreenIntent, uri));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
