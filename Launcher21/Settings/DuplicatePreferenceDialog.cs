using Android.Content;
using Launcher21.Models.Devices;

namespace Launcher21;

/// <summary>
/// Asks the user which source wins when a device is reachable both directly and via Home Assistant.
/// Call <see cref="EnsureAsked"/> from the Home Assistant setup; it only shows the dialog once.
/// </summary>
public static class DuplicatePreferenceDialog
{
    public static void EnsureAsked(Context context, Action? onChosen = null)
    {
        if (DataPoolDevices.HomeAssistantDuplicatePreference.HasValue)
        {
            onChosen?.Invoke();
            return;
        }
        Show(context, onChosen);
    }

    public static async void Show(Context context, Action? onChosen = null)
    {
        try
        {
            var res = context.Resources;
            string direct = res?.GetString(Resource.String.HaDuplicatePreferDirect) ?? "Direct";
            string ha = res?.GetString(Resource.String.HaDuplicatePreferHomeAssistant) ?? "Home Assistant";
            string? choice = await new Dialogs(context).QuestionBox(
                res?.GetString(Resource.String.HaDuplicateTitle) ?? "",
                res?.GetString(Resource.String.HaDuplicateMessage) ?? "",
                direct, ha);
            Apply(choice == ha
                ? DataPoolDevices.DuplicatePreference.PreferHomeAssistant
                : DataPoolDevices.DuplicatePreference.PreferDirect, onChosen);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private static void Apply(DataPoolDevices.DuplicatePreference preference, Action? onChosen)
    {
        DataPoolDevices.HomeAssistantDuplicatePreference = preference;
        onChosen?.Invoke();
    }
}
