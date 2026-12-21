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

        public static void RequestSetAsLauncher(Activity activity)
        {
            // Vollqualifizierter Namespace verhindert Konflikte
            Intent intent = new Intent(Android.Provider.Settings.ActionHomeSettings);
            activity.StartActivity(intent);
        }
    }
}
