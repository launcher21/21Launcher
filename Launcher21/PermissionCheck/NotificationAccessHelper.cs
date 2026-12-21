using Android.App;
using Android.Content;

namespace Launcher21.PermissionCheck
{
    public static class NotificationAccessHelper
    {
        public static bool HasNotificationAccess(Context context)
        {
            string? enabledListeners =
                Android.Provider.Settings.Secure.GetString(
                    context.ContentResolver,
                    "enabled_notification_listeners"
                );

            return enabledListeners != null &&
                   enabledListeners.Contains(context.PackageName ?? "");
        }

        public static void RequestNotificationAccess(Activity activity)
        {
            Intent intent = new Intent(
                Android.Provider.Settings.ActionNotificationListenerSettings
            );

            activity.StartActivity(intent);
        }
    }
}
