using Android.Content;
using Launcher21.Controls;
using Launcher21.Models.Devices;

namespace Launcher21.Settings
{
    /// <summary>
    /// After a discovery: lets the user choose which found devices to take over and to which Standort.
    /// </summary>
    internal static class DiscoveryLocationAssignment
    {
        public static async Task ShowAsync(Context context, IReadOnlyList<DiscoveryCandidate> candidates)
        {
            try
            {
                var dialogs = new Dialogs(context);
                string newLabel = context.GetString(Resource.String.LocationDeviceNew);

                var labels = candidates.Select(c => c.Label).ToArray();
                var subLabels = candidates.Select(c => c.IsNew
                    ? newLabel
                    : context.GetString(Resource.String.LocationDeviceCurrent, DeviceLocations.GetName(c.LocationId))).ToArray();
                var initial = candidates.Select(c => c.IsNew).ToArray();

                var selection = await dialogs.MultiSelectBox(
                    context.GetString(Resource.String.LocationAssignDevicesTitle),
                    context.GetString(Android.Resource.String.Ok),
                    labels, initial, subLabels,
                    candidates.Count > 1 ? context.GetString(Resource.String.SelectAllNone) : null);
                var rejectAll = candidates.Where(c => c.IsNew).Select(c => c.Identifier).ToList();
                if (selection is null)
                {
                    await DataPoolDevices.ApplyDiscoverySelection(new Dictionary<string, string>(), rejectAll);
                    return;
                }

                var rejected = candidates.Where((c, i) => c.IsNew && !selection[i]).Select(c => c.Identifier).ToList();
                var chosen = candidates.Where((c, i) => selection[i]).ToList();

                var assignment = new Dictionary<string, string>();
                if (chosen.Count > 0)
                {
                    var target = await SelectLocationAsync(context,
                        context.GetString(Resource.String.LocationAssignTargetTitle, chosen.Count));
                    if (target is null)
                    {
                        await DataPoolDevices.ApplyDiscoverySelection(new Dictionary<string, string>(), rejectAll);
                        return;
                    }
                    foreach (var c in chosen)
                        assignment[c.Identifier] = target;

                    // First devices of this location: the current WLAN becomes the WLAN of the location
                    var chosenIds = chosen.Select(c => c.Identifier).ToHashSet();
                    if (!DevicesPersistence.LoadDeviceInfo().Any(d => !chosenIds.Contains(d.Identifier)
                            && DeviceLocations.NormalizeId(d.LocationId) == DeviceLocations.NormalizeId(target)))
                        DeviceLocations.AssignSsidIfUnset(target, Helpers.WifiHelper.GetCurrentSSID());
                }

                bool newSensors = chosen.Any(c => c.IsNew
                    && DataPoolDevices.GetDevice(c.Identifier) is { } d
                    && DeviceCategoryNames.IsBatteryPowered(d));

                using (dialogs.BusyBox(context.GetString(Resource.String.LocationAssignDevicesTitle), context.GetString(Resource.String.DevicesApplying)))
                {
                    await Task.Run(() => DataPoolDevices.ApplyDiscoverySelection(assignment, rejected));
                }

                if (newSensors)
                    await dialogs.MessageBox(
                        context.GetString(Resource.String.NewSensorsHintTitle),
                        context.GetString(Resource.String.NewSensorsHintMessage),
                        context.GetString(Android.Resource.String.Ok));

                // Switch to the target location so the newly added devices are visible right away
                if (assignment.Count > 0 && assignment.Values.First() is { } targetId && targetId != DeviceLocations.ActiveLocationId)
                    new Android.OS.Handler(Android.OS.Looper.MainLooper!).Post(() => DeviceLocations.SetActive(targetId));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Shows all Standorte plus "new Standort"; returns the selected location id or null.</summary>
        public static async Task<string?> SelectLocationAsync(Context context, string title)
        {
            var dialogs = new Dialogs(context);
            var locations = DeviceLocations.GetAll();
            var options = locations.Select(l => l.Name)
                .Append(context.GetString(Resource.String.LocationNew))
                .ToArray();

            var choice = await dialogs.SelectionBox(title, context.GetString(Android.Resource.String.Cancel), options);
            if (choice is null)
                return null;

            int index = Array.IndexOf(options, choice);
            if (index >= 0 && index < locations.Count)
                return locations[index].Id;

            return await CreateLocationAsync(context);
        }

        /// <summary>Asks for a name and creates a new Standort; returns its id or null.</summary>
        public static async Task<string?> CreateLocationAsync(Context context)
        {
            var dialogs = new Dialogs(context);
            var name = await dialogs.InputBox(
                context.GetString(Resource.String.LocationNewTitle),
                context.GetString(Resource.String.LocationNameMessage),
                null,
                context.GetString(Android.Resource.String.Ok));
            if (string.IsNullOrWhiteSpace(name))
                return null;
            return DeviceLocations.Add(name.Trim()).Id;
        }
    }
}
