using Android.Content;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Asks for confirmation before switching a device with "ConfirmSwitching" enabled.
    /// </summary>
    public static class PowerConfirm
    {
        public static async Task<bool> ConfirmAsync(Context? context, DeviceItem device, bool targetOn)
        {
            if (!device.ConfirmSwitching) return true;
            if (context is null) return false;
            try
            {
                string yes = context.GetString(Resource.String.Yes);
                string message = context.GetString(targetOn ? Resource.String.ConfirmSwitchOnQuestion : Resource.String.ConfirmSwitchOffQuestion, device.Label);
                return await new Dialogs(context).QuestionBox(device.Label, message, yes, context.GetString(Resource.String.No)) == yes;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return false;
            }
        }

        /// <summary>Runs the action directly or after confirmation.</summary>
        public static void Run(Context? context, DeviceItem device, bool targetOn, Action action)
        {
            if (!device.ConfirmSwitching) { action(); return; }
            _ = RunAsync(context, device, targetOn, action);
        }

        private static async Task RunAsync(Context? context, DeviceItem device, bool targetOn, Action action)
        {
            if (await ConfirmAsync(context, device, targetOn)) action();
        }
    }
}
