using Android.Content;
using Android.OS;
using Android.Service.Notification;
using Launcher21.Models.Apps;

namespace Launcher21
{
    [Service(Label = "21Launcher NotesCount", Exported = true, Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE")]
    [IntentFilter(new[] { "android.service.notification.NotificationListenerService" })]
    public class NLService : NotificationListenerService
    {
        private readonly object _updateLock = new();
        private bool _updatePending;

        /// <summary>Currently connected listener instance (null if notification access is not granted/connected).</summary>
        public static NLService? Instance { get; private set; }

        /// <summary>Raised when the system has connected the listener, i.e. right after access was granted.</summary>
        public static event Action? ListenerConnected;

        public override void OnListenerConnected()
        {
            base.OnListenerConnected();
            Instance = this;
            try { ListenerConnected?.Invoke(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            // Sync stored counts with the real state (notifications may have changed while disconnected)
            try { CheckActualNotifications(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnListenerDisconnected()
        {
            if (Instance == this) Instance = null;
            base.OnListenerDisconnected();
        }

        /// <summary>Active notifications of the given category (group summaries excluded), newest first.</summary>
        public List<StatusBarNotification> GetNotifications(string category)
        {
            try
            {
                return (GetActiveNotifications() ?? [])
                    .Where(n => n.Notification is not null
                        && (n.Notification.Flags & NotificationFlags.GroupSummary) == 0
                        && DataPoolApps.AppIsVisible(n.PackageName ?? "")
                        && GetNoteCategory(n) == category)
                    .OrderByDescending(n => n.PostTime)
                    .ToList();
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return [];
            }
        }

        /// <summary>Live notification counts per app/category from the active notifications.</summary>
        public List<AppNotification> GetNotificationCounts()
        {
            try
            {
                return (GetActiveNotifications() ?? [])
                    .Where(n => IsCountable(n))
                    .Select(n => (App: n.PackageName!, Category: GetNoteCategory(n)))
                    .Where(x => x.Category != "")
                    .GroupBy(x => x)
                    .Select(g => new AppNotification(g.Key.App, g.Key.Category, g.Count()))
                    .ToList();
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return [];
            }
        }

        /// <summary>Dismisses a notification by key.</summary>
        public void Dismiss(string? key)
        {
            try
            {
                if (!string.IsNullOrEmpty(key))
                    CancelNotification(key);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnCreate()
        {
            base.OnCreate();
        }
        public override void OnDestroy()
        {
            base.OnDestroy();
        }
        public override IBinder? OnBind(Intent? intent)
        {
            return base.OnBind(intent);
        }
        public override bool OnUnbind(Intent? intent)
        {
            return base.OnUnbind(intent);
        }
        public override void OnNotificationPosted(StatusBarNotification? sbn)
        {
            try
            {
                CheckActualNotifications();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally { base.OnNotificationPosted(sbn); }
        }
        public override void OnNotificationRemoved(StatusBarNotification? sbn)
        {
            try
            {
                CheckActualNotifications();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally { base.OnNotificationRemoved(sbn); }
        }

        public bool CheckActualNotifications()
        {
            // A notification event arriving during a running update must not be lost:
            // mark it pending; the running update repeats until no event is pending.
            lock (_updateLock)
            {
                _updatePending = true;
                bool anyChanged = false;
                while (_updatePending)
                {
                    _updatePending = false;
                    try
                    {
                        var counts = (GetActiveNotifications() ?? [])
                            .Where(IsCountable)
                            .Select(n => (App: n.PackageName!, Category: GetNoteCategory(n)))
                            .Where(x => x.Category != "")
                            .GroupBy(x => x)
                            .OrderBy(g => g.Key.App, StringComparer.Ordinal)
                            .ThenBy(g => g.Key.Category, StringComparer.Ordinal)
                            .Select(g => new AppNotification(g.Key.App, g.Key.Category, g.Count()))
                            .ToList();

                        var storageApps = new SimpleStorage("AppNotifications");
                        string saveString = Newtonsoft.Json.JsonConvert.SerializeObject(counts);
                        if (storageApps.Get("Notifications", "") != saveString)
                        {
                            storageApps.Put("Notifications", saveString);
                            storageApps.Put("lastChange", DateTime.Now);
                            anyChanged = true;
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                if (anyChanged) SendBroadcast();
                return anyChanged;
            }
        }

        /// <summary>
        /// Only real user notifications count: no group summaries, no ongoing/foreground-service
        /// notifications (media player, navigation, downloads) and no notifications without a package.
        /// </summary>
        private static bool IsCountable(StatusBarNotification n)
        {
            var notification = n.Notification;
            if (notification is null || string.IsNullOrEmpty(n.PackageName)) return false;
            if ((notification.Flags & NotificationFlags.GroupSummary) != 0) return false;
            if (n.IsOngoing || (notification.Flags & NotificationFlags.ForegroundService) != 0) return false;
            return true;
        }

        private string GetNoteCategory(StatusBarNotification sbn)
        {
            try
            {
                string packageName = sbn.PackageName ?? "";
                string noteCategory = "notes";
                if (Notification.CategoryAlarm.Equals(sbn.Notification?.Category) || Notification.CategoryEvent.Equals(sbn.Notification?.Category) || Notification.CategoryReminder.Equals(sbn.Notification?.Category))
                {
                    noteCategory = "alarm";
                }
                else if (Notification.CategoryCall.Equals(sbn.Notification?.Category) || 
                         (Build.VERSION.SdkInt >= BuildVersionCodes.S && Notification.CategoryMissedCall.Equals(sbn.Notification?.Category)))
                {
                    noteCategory = "call";
                }
                else if (sbn.Notification is not null && Notification.CategoryEmail.Equals(sbn.Notification.Category))
                {
                    noteCategory = "email";
                }
                else if (sbn.Notification is not null && Notification.CategoryMessage.Equals(sbn.Notification.Category)
                    || packageName == "com.whatsapp"
                    || packageName == "com.artcom.hoccer"
                    || packageName == "ch.threema.app"
                    || packageName == "com.facebook.orca"
                    || packageName == "com.facebook.mlite"
                    || packageName == "org.thoughtcrime.securesms" //Signal
                    || packageName == "com.skype.raider"
                    || packageName == "com.wire"
                    || packageName == "org.telegram.messenger"
                    || packageName == "com.samsung.android.messaging"
                    || packageName == "com.google.android.apps.messaging")
                {
                    noteCategory = "message";
                }
                else if (sbn.Notification is not null && Notification.CategorySocial.Equals(sbn.Notification.Category))
                {
                    noteCategory = "socialmedia";
                }
                else if (sbn.Notification is not null && Notification.CategoryNavigation.Equals(sbn.Notification.Category))
                {
                    noteCategory = "navigation";
                }
                else if (sbn.Notification is not null && (Notification.CategoryError.Equals(sbn.Notification.Category) || 
                    (Build.VERSION.SdkInt >= BuildVersionCodes.S && Notification.CategoryLocationSharing.Equals(sbn.Notification.Category)) ||
                    Notification.CategoryProgress.Equals(sbn.Notification.Category) ||
                    Notification.CategoryPromo.Equals(sbn.Notification.Category) || Notification.CategoryRecommendation.Equals(sbn.Notification.Category) ||
                    Notification.CategoryService.Equals(sbn.Notification.Category) || Notification.CategoryStatus.Equals(sbn.Notification.Category) ||
                    (Build.VERSION.SdkInt >= BuildVersionCodes.S && Notification.CategoryStopwatch.Equals(sbn.Notification.Category)) || Notification.CategorySystem.Equals(sbn.Notification.Category) ||
                    Notification.CategoryTransport.Equals(sbn.Notification.Category) || 
                    (Build.VERSION.SdkInt >= BuildVersionCodes.S && Notification.CategoryWorkout.Equals(sbn.Notification.Category))))
                {
                    noteCategory = "";
                }
                return noteCategory;
            }
            catch (Exception) { return ""; }
        }

        private void SendBroadcast()
        {
            try
            {
                Intent BroadcastIntent = new Intent(this, typeof(BroadcastReceiverNotifications));
                BroadcastIntent.AddCategory(Intent.CategoryDefault);
                SendBroadcast(BroadcastIntent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}