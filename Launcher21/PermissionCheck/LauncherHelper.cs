using Android.App;
using Android.Content;
using Android.Content.PM;

namespace Launcher21.PermissionCheck
{
    public static class LauncherHelper
    {
        public static bool IsDefaultLauncher(Context context)
        {
            Intent intent = new Intent(Intent.ActionMain);
            intent.AddCategory(Intent.CategoryHome);

            ResolveInfo? resolveInfo = context.PackageManager?.ResolveActivity(
                intent,
                PackageInfoFlags.MatchDefaultOnly
            );

            return resolveInfo?.ActivityInfo?.PackageName == context.PackageName;
        }

        /// <summary>
        /// Asks for the home role. Android 10+ shows a dialog on top of the app that closes itself after
        /// the choice; older versions (or devices without the role) open the system settings page.
        /// Returns false if nothing could be opened.
        /// </summary>
        public static bool RequestSetAsLauncher(Activity activity, int requestCode)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                try
                {
                    var roleManager = (Android.App.Roles.RoleManager?)activity.GetSystemService(Context.RoleService);
                    if (roleManager?.IsRoleAvailable(Android.App.Roles.RoleManager.RoleHome) == true)
                    {
                        // Must be started for a result: the system rejects role requests without a calling package
                        activity.StartActivityForResult(
                            roleManager.CreateRequestRoleIntent(Android.App.Roles.RoleManager.RoleHome), requestCode);
                        return true;
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            try
            {
                activity.StartActivityForResult(new Intent(Android.Provider.Settings.ActionHomeSettings), requestCode);
                return true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
        }

        /// <summary>
        /// Intent that brings the app to the front. As default launcher the app lives in the system's home task,
        /// which only the implicit HOME intent reaches; an explicit intent would create a second MainActivity.
        /// </summary>
        public static Intent CreateShowAppIntent(Context context)
        {
            Intent intent = IsDefaultLauncher(context)
                ? new Intent(Intent.ActionMain).AddCategory(Intent.CategoryHome)!
                : context.PackageManager?.GetLaunchIntentForPackage(context.PackageName ?? string.Empty)
                    ?? new Intent(context, typeof(MainActivity));
            intent.AddFlags(ActivityFlags.NewTask);
            return intent;
        }
    }
}
