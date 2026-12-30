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

        /// <summary>
        /// Explains which data notification access reads and asks for consent before the system page opens
        /// (prominent disclosure required by Google Play).
        /// </summary>
        public static void ShowDisclosure(Activity activity, Action onAgree, Action onDecline)
        {
            activity.RunOnUiThread(() =>
            {
                try
                {
                    PermissionStyleDialog.Show(activity, Resource.Drawable.FABNotes,
                        activity.GetString(Resource.String.NotificationAccessDisclosureTitle),
                        activity.GetString(Resource.String.NotificationAccessDisclosureMessage),
                        activity.GetString(Resource.String.NotificationAccessAgree), onAgree,
                        activity.GetString(Resource.String.NotificationAccessDecline), onDecline);
                }
                catch (Exception exSwallowed)
                {
                    global::Launcher21.AppLog.Swallowed(exSwallowed);
                    onDecline();
                }
            });
        }

        /// <summary>
        /// Opens the notification access page. Started for a result so that it can be closed again with
        /// Activity.FinishActivity(requestCode) once access is granted. Returns false if nothing could be opened.
        /// </summary>
        public static bool RequestNotificationAccess(Activity activity, int requestCode)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                try
                {
                    // Page with only this app's switch instead of the list of all apps
                    var listener = new ComponentName(activity, Java.Lang.Class.FromType(typeof(NLService)));
                    var detailIntent = new Intent(Android.Provider.Settings.ActionNotificationListenerDetailSettings);
                    detailIntent.PutExtra(
                        Android.Provider.Settings.ExtraNotificationListenerComponentName, listener.FlattenToString());
                    activity.StartActivityForResult(detailIntent, requestCode);
                    return true;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            try
            {
                activity.StartActivityForResult(
                    new Intent(Android.Provider.Settings.ActionNotificationListenerSettings), requestCode);
                return true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
        }
    }
}
