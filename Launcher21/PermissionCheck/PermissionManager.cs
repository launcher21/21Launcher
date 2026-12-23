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

            // Android 13+ (API 33)
            if ((int)Build.VERSION.SdkInt >= 33)
            {
                AddIfMissing(Manifest.Permission.NearbyWifiDevices, 33);
                AddIfMissing(Manifest.Permission.ReadMediaImages, 33);
                AddIfMissing(Manifest.Permission.ReadMediaVideo, 33);
                AddIfMissing(Manifest.Permission.PostNotifications, 33);
            }

            // Android 14+ (API 34)
            if ((int)Build.VERSION.SdkInt >= 34)
            {
                AddIfMissing("android.permission.READ_MEDIA_VISUAL_USER_SELECTED", 34);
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
        /// Checks photo/media permission status. Never shows a dialog.
        /// </summary>
        public static bool HasPhotoPermission()
        {
            if ((int)Build.VERSION.SdkInt >= 33)
                return ContextCompat.CheckSelfPermission(
                    Android.App.Application.Context,
                    Manifest.Permission.ReadMediaImages) == Permission.Granted;

            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                return Permissions.CheckStatusAsync<Permissions.Photos>().GetAwaiter().GetResult() == PermissionStatus.Granted;

            return ContextCompat.CheckSelfPermission(
                Android.App.Application.Context,
                Manifest.Permission.ReadExternalStorage) == Permission.Granted;
        }

        /// <summary>
        /// Checks calendar permission status. Never shows a dialog.
        /// </summary>
        public static bool HasCalendarPermission()
        {
            return ContextCompat.CheckSelfPermission(
                Android.App.Application.Context,
                Manifest.Permission.ReadCalendar) == Permission.Granted;
        }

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

        public static async Task<PermissionStatus> RequestPhotoAsync()
        {
            if (Build.VERSION.SdkInt < BuildVersionCodes.R)
                return PermissionStatus.Unknown;
            var status = await Permissions.CheckStatusAsync<Permissions.Photos>();
            if (status == PermissionStatus.Granted) return status;
            return await Permissions.RequestAsync<Permissions.Photos>();
        }

        public async Task RequestMediaPermissionsAsync()
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                var photoStatus = await Permissions.CheckStatusAsync<Permissions.Photos>();
                if (photoStatus != PermissionStatus.Granted)
                    await Permissions.RequestAsync<Permissions.Photos>();
            }

            if ((int)Build.VERSION.SdkInt >= 33)
            {
                bool imagesGranted = ContextCompat.CheckSelfPermission(_activity,
                    Manifest.Permission.ReadMediaImages) == Permission.Granted;
                bool videoGranted = ContextCompat.CheckSelfPermission(_activity,
                    Manifest.Permission.ReadMediaVideo) == Permission.Granted;

                var missing = new System.Collections.Generic.List<string>();
                if (!imagesGranted && ActivityCompat.ShouldShowRequestPermissionRationale(_activity, Manifest.Permission.ReadMediaImages)
                    || ContextCompat.CheckSelfPermission(_activity, Manifest.Permission.ReadMediaImages) == Permission.Denied)
                    missing.Add(Manifest.Permission.ReadMediaImages);
                if (!videoGranted && ActivityCompat.ShouldShowRequestPermissionRationale(_activity, Manifest.Permission.ReadMediaVideo)
                    || ContextCompat.CheckSelfPermission(_activity, Manifest.Permission.ReadMediaVideo) == Permission.Denied)
                    missing.Add(Manifest.Permission.ReadMediaVideo);

                if (missing.Count > 0)
                    ActivityCompat.RequestPermissions(_activity, missing.ToArray(), 1002);
            }
            else if (Build.VERSION.SdkInt < BuildVersionCodes.R)
            {
                bool storageGranted = ContextCompat.CheckSelfPermission(_activity,
                    Manifest.Permission.ReadExternalStorage) == Permission.Granted;
                if (!storageGranted)
                    ActivityCompat.RequestPermissions(_activity,
                        new[] { Manifest.Permission.ReadExternalStorage }, 1002);
            }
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

        /// <summary>Returns false if no page could be opened.</summary>
        public static bool RequestBatteryOptimization(Activity activity)
        {
            try
            {
                var uri = Android.Net.Uri.Parse($"package:{activity.PackageName}");
                if (IsIgnoringBatteryOptimizations())
                {
                    // Already exempt: the generic optimization list hides exempt apps on many devices (e.g. Samsung),
                    // so open the app's own settings page where the battery setting can be checked/changed.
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
                    return true;
                }

                var intent = new Intent(Android.Provider.Settings.ActionRequestIgnoreBatteryOptimizations, uri);
                try { activity.StartActivity(intent); }
                catch (ActivityNotFoundException)
                {
                    activity.StartActivity(new Intent(Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings));
                }
                return true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
        }

        public static Task<PermissionStatus> RequestAlarmAsync()
        {
            try
            {
                if (Build.VERSION.SdkInt < BuildVersionCodes.S)
                    return Task.FromResult(PermissionStatus.Granted);

                var activity = Platform.CurrentActivity;
                if (activity is null)
                    return Task.FromResult(PermissionStatus.Unknown);

                var alarmManager = (AlarmManager?)activity.GetSystemService(Context.AlarmService);
                if (alarmManager?.CanScheduleExactAlarms() == false)
                {
                    var uri = Android.Net.Uri.Parse($"package:{Android.App.Application.Context?.ApplicationInfo?.PackageName}");
                    var intent = new Intent(Android.Provider.Settings.ActionRequestScheduleExactAlarm, uri);
                    activity.StartActivity(intent);
                    return Task.FromResult(PermissionStatus.Denied);
                }

                return Task.FromResult(PermissionStatus.Granted);
            }
            catch (Exception)
            {
                return Task.FromResult(PermissionStatus.Unknown);
            }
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
