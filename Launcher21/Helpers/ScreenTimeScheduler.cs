using Android.App;
using Android.App.Admin;
using Android.Content;
using Android.OS;

namespace Launcher21.Helpers;

/// <summary>
/// Schedules exact AlarmManager alarms to reliably turn the screen on at the
/// "Von" hour and off at the "Bis" hour of the "Bildschirm nie abdunkeln"
/// setting, independent of whether MainActivity's own periodic timer is
/// currently running (it is stopped in OnPause/OnStop, which is exactly when
/// the device is likely asleep and the scheduled transition needs to fire).
/// </summary>
public static class ScreenTimeScheduler
{
    private const int AlarmIdScreenOn       = 3001;
    private const int AlarmIdScreenOff      = 3002;
    private const int AlarmIdScreenOffRetry = 3003;

    private const string ActionScreenOn  = "de.launcher21.launcher21.SCREEN_ON";
    private const string ActionScreenOff = "de.launcher21.launcher21.SCREEN_OFF";

    /// <summary>
    /// (Re)computes and sets the next screen-on / screen-off alarms based on the
    /// current KeepScreenOn / KeepScreenOnFrom / KeepScreenOnTo settings.
    /// Cancels any pending alarms when the feature is disabled or configured as
    /// "always on" (From == To == 0, no window boundaries to schedule).
    /// </summary>
    public static void Reschedule(Context context)
    {
        try
        {
            var settings = AppLayout.storageUserSettings ?? new SimpleStorage("UserSettings");
            bool keepScreenOn = settings?.Get("KeepScreenOn", false) ?? false;
            int from = settings?.Get("KeepScreenOnFrom", 0) ?? 0;
            int to = settings?.Get("KeepScreenOnTo", 0) ?? 0;

            if (!keepScreenOn || (from == 0 && to == 0))
            {
                CancelAlarm(context, AlarmIdScreenOn);
                CancelAlarm(context, AlarmIdScreenOff);
                CancelRetryAlarm(context);
                return;
            }

            ScheduleAlarm(context, AlarmIdScreenOn, ActionScreenOn, from);
            ScheduleAlarm(context, AlarmIdScreenOff, ActionScreenOff, to);
            CancelRetryAlarm(context);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// True if the power situation allows keeping the screen on permanently:
    /// device is charging / on external power, or (when "nur am Netzteil" is off)
    /// the battery level is at or above the configured threshold.
    /// </summary>
    public static bool IsPowerConditionMet(Context context)
    {
        try
        {
            var settings = AppLayout.storageUserSettings ?? new SimpleStorage("UserSettings");
            bool onlyWhenPlugged = settings?.Get("KeepScreenOnOnlyPlugged", true) ?? true;
            int minPercent = settings?.Get("KeepScreenOnMinBattery", 30) ?? 30;

            using var filter = new IntentFilter(Intent.ActionBatteryChanged);
            var battery = context.RegisterReceiver(null, filter);
            if (battery is null)
                return true;

            bool plugged = battery.GetIntExtra(BatteryManager.ExtraPlugged, 0) != 0;
            if (plugged)
                return true;
            if (onlyWhenPlugged)
                return false;

            int level = battery.GetIntExtra(BatteryManager.ExtraLevel, -1);
            int scale = battery.GetIntExtra(BatteryManager.ExtraScale, 100);
            if (level < 0 || scale <= 0)
                return true;

            return level * 100 / scale >= minPercent;
        }
        catch (Exception exSwallowed)
        {
            global::Launcher21.AppLog.Swallowed(exSwallowed);
            return true;
        }
    }

    public static void CancelAll(Context context)
    {
        try
        {
            CancelAlarm(context, AlarmIdScreenOn);
            CancelAlarm(context, AlarmIdScreenOff);
            CancelRetryAlarm(context);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void CancelRetryAlarm(Context context)
    {
        var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        if (alarmManager is null)
            return;

        var intent = new Intent(context, typeof(ScreenTimeAlarmReceiver));
        intent.SetAction(ActionScreenOff);

        var pendingIntent = PendingIntent.GetBroadcast(
            context, AlarmIdScreenOffRetry, intent,
            PendingIntentFlags.NoCreate | PendingIntentFlags.Immutable);

        if (pendingIntent is not null)
        {
            pendingIntent.Cancel();
            alarmManager.Cancel(pendingIntent);
        }
    }

    private static void ScheduleAlarm(Context context, int alarmId, string action, int hour)
    {
        var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        if (alarmManager is null)
            return;

        var intent = new Intent(context, typeof(ScreenTimeAlarmReceiver));
        intent.SetAction(action);

        var pendingIntent = PendingIntent.GetBroadcast(
            context, alarmId, intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        if (pendingIntent is null)
            return;

        var triggerAt = NextOccurrence(hour);

        alarmManager.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAt, pendingIntent);
    }

    private static long NextOccurrence(int hour)
    {
        var now = DateTime.Now;
        var today = now.Date.AddHours(hour);
        var next = now < today ? today : today.AddDays(1);

        var epoch = new DateTimeOffset(next.ToUniversalTime()).ToUnixTimeMilliseconds();
        return epoch;
    }

    private static void CancelAlarm(Context context, int alarmId)
    {
        var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        if (alarmManager is null)
            return;

        var intentOn = new Intent(context, typeof(ScreenTimeAlarmReceiver));
        intentOn.SetAction(alarmId == AlarmIdScreenOn ? ActionScreenOn : ActionScreenOff);

        var pendingIntent = PendingIntent.GetBroadcast(
            context, alarmId, intentOn,
            PendingIntentFlags.NoCreate | PendingIntentFlags.Immutable);

        if (pendingIntent is not null)
        {
            pendingIntent.Cancel();
            alarmManager.Cancel(pendingIntent);
        }
    }

    [BroadcastReceiver(Enabled = true, Exported = true,
        Name = "de.launcher21.launcher21.ScreenTimeAlarmReceiver")]
    [IntentFilter(new[] { ActionScreenOnStatic, ActionScreenOffStatic })]
    public class ScreenTimeAlarmReceiver : BroadcastReceiver
    {
        // IntentFilter attribute requires compile-time constants — duplicated here.
        private const string ActionScreenOnStatic = "de.launcher21.launcher21.SCREEN_ON";
        private const string ActionScreenOffStatic = "de.launcher21.launcher21.SCREEN_OFF";

        public override void OnReceive(Context? context, Intent? intent)
        {
            if (context is null || intent is null)
                return;

            try
            {
                switch (intent.Action)
                {
                    case ActionScreenOnStatic:
                        Reschedule(context);
                        HandleScreenOn(context);
                        break;

                    case ActionScreenOffStatic:
                        // Reschedule first: it cancels the retry alarm, which
                        // HandleScreenOff may need to set again.
                        Reschedule(context);
                        HandleScreenOff(context);
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void HandleScreenOn(Context context)
        {
            try
            {
                var powerManager = (PowerManager?)context.GetSystemService(Context.PowerService);
                if (powerManager is null)
                    return;

                // If the screen is already on (user is actively using the device,
                // e.g. woke it manually or is in another app), there is nothing to
                // wake up — skip the WakeLock and, importantly, do NOT yank the
                // user into Launcher21 via ReorderToFront while they're using
                // something else. MainActivity's own CheckKeepScreenOn (triggered
                // on its next resume/tick) will still apply the KeepScreenOn flag
                // once the launcher is visible again.
                if (powerManager.IsInteractive)
                    return;

                if (!IsPowerConditionMet(context))
                    return;

#pragma warning disable CS0618 // FullWakeLock/AcquireCausesWakeup are deprecated but required
                                // to turn the screen on from a BroadcastReceiver without an
                                // already-visible Activity (e.g. device deep asleep).
                var wakeLock = powerManager.NewWakeLock(
                    WakeLockFlags.Full | WakeLockFlags.AcquireCausesWakeup | WakeLockFlags.OnAfterRelease,
                    "Launcher21::ScreenTimeWakeUp");
#pragma warning restore CS0618
                wakeLock.Acquire(10_000);
                new Handler(Looper.MainLooper!).PostDelayed(() =>
                {
                    try
                    {
                        if (wakeLock.IsHeld)
                            wakeLock.Release();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }, 3000);

                // Ensure the launcher (home) activity is brought to the front so
                // MainActivity's own scheduling logic (CheckScheduledScreenStateOnStartup)
                // re-validates and keeps the screen on for the remainder of the window.
                var launchIntent = new Intent(context, typeof(MainActivity));
                launchIntent.SetFlags(ActivityFlags.NewTask | ActivityFlags.ReorderToFront);
                context.StartActivity(launchIntent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Minimum idle time required before the scheduled screen-off is allowed
        // to lock the device — mirrors CheckScheduledScreenOff's in-app check so
        // an active user is never interrupted just because the "Bis" hour hit.
        private const int MinIdleSecondsBeforeLock = 60;

        // How soon to re-check when the user was still active at the "Bis" hour.
        private const int RetryDelayMinutes = 5;

        private static void HandleScreenOff(Context context)
        {
            try
            {
                if ((DateTime.Now - AppLayout.UserLastAction).TotalSeconds < MinIdleSecondsBeforeLock)
                {
                    // User is still active — don't lock now, just check back shortly.
                    ScheduleRetry(context);
                    return;
                }

                var devicePolicyManager =
                    (DevicePolicyManager?)context.GetSystemService(Context.DevicePolicyService);
                if (devicePolicyManager is null)
                    return;

                var adminComponent = new ComponentName(context,
                    Java.Lang.Class.FromType(typeof(Launcher21AdminReceiver)));

                if (devicePolicyManager.IsAdminActive(adminComponent))
                {
                    devicePolicyManager.LockNow();
                }
                // Device Admin not active — nothing more we can do from here;
                // the system's own screen timeout will eventually apply.
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ScheduleRetry(Context context)
        {
            try
            {
                var alarmManager = (AlarmManager?)context.GetSystemService(Context.AlarmService);
                if (alarmManager is null)
                    return;

                var intent = new Intent(context, typeof(ScreenTimeAlarmReceiver));
                intent.SetAction(ActionScreenOffStatic);

                var pendingIntent = PendingIntent.GetBroadcast(
                    context, AlarmIdScreenOffRetry, intent,
                    PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
                if (pendingIntent is null)
                    return;

                var triggerAt = DateTimeOffset.UtcNow.AddMinutes(RetryDelayMinutes).ToUnixTimeMilliseconds();

                alarmManager.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAt, pendingIntent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
