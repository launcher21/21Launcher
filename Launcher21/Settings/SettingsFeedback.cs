using Android.Views;
using Android.Widget;

namespace Launcher21;

/// <summary>
/// Central visual feedback for reset / restore-defaults buttons in settings dialogs.
/// </summary>
public static class SettingsFeedback
{
    /// <summary>Click handler: animates the button and shows the "defaults restored" toast.</summary>
    public static void DefaultsRestored(object? sender, EventArgs e) => Show(sender, Resource.String.SettingsRestoreDefaultsMessage);

    /// <summary>Click handler: animates the button and shows the generic "reset done" toast.</summary>
    public static void ResetDone(object? sender, EventArgs e) => Show(sender, Resource.String.SettingsResetDoneMessage);

    public static void Show(object? sender, int messageId, bool animate = true)
    {
        try
        {
            if (animate && sender is View view)
                AppLayout.AnimateClickedView(view);
            var context = (sender as View)?.Context ?? Android.App.Application.Context;
            string? text = context.Resources?.GetString(messageId);
            if (!string.IsNullOrEmpty(text))
                Toast.MakeText(context, text, ToastLength.Short)?.Show();
        }
        catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
    }
}
