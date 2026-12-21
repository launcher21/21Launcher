using Android.App.Admin;
using Android.Content;

namespace Launcher21;

/// <summary>
/// Device Admin Receiver for Launcher21.
/// Required to use DevicePolicyManager.LockNow() for automatic screen-off.
///
/// The user must activate Launcher21 as a device administrator once:
/// Settings → Security → Device Admin Apps → Launcher21
/// </summary>
[BroadcastReceiver(
    Exported = true,
    Name = "de.launcher21.launcher21.Launcher21AdminReceiver",
    Permission = "android.permission.BIND_DEVICE_ADMIN")]
[IntentFilter(["android.app.action.DEVICE_ADMIN_ENABLED"])]
[MetaData("android.app.device_admin", Resource = "@xml/device_admin")]
public class Launcher21AdminReceiver : DeviceAdminReceiver
{
    public override void OnEnabled(Context? context, Intent? intent)
    {
        // Device admin activated – no action needed
    }

    public override void OnDisabled(Context? context, Intent? intent)
    {
        // Device admin deactivated – no action needed
    }
}
