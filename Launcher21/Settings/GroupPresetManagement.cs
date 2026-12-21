using Android.Content;
using Launcher21.Controls;
using Launcher21.Models.Devices;

namespace Launcher21.Settings
{
    /// <summary>
    /// Management of custom groups: list with edit (rename + members) / delete per entry.
    /// </summary>
    internal static class GroupManagement
    {
        public static void Show(Context context)
        {
            var dialogs = new Dialogs(context);
            new ManageListDialog(context, context.GetString(Resource.String.ManageGroups),
                () => Task.FromResult(BuildSections(context, dialogs)),
                () => AddAsync(context, dialogs),
                DeleteAllAsync).Show();
        }

        private static async Task DeleteAllAsync()
        {
            foreach (var g in DataPoolDevices.CustomGroups.ToList())
            {
                DataPoolDevices.SetCustomGroupMembers(g, Array.Empty<string>());
                DataPoolDevices.RemoveCustomGroup(g);
            }
            await DataPoolDevices.ForceSave();
            DataPoolDevices.NotifyItemsBulkUpdated();
        }

        private static IReadOnlyList<ManageListSection> BuildSections(Context context, Dialogs dialogs)
        {
            var devices = DataPoolDevices.Devices;
            var groups = DataPoolDevices.CustomGroups.ToList();
            var entries = groups.Select((g, i) =>
            {
                int count = devices.Count(d => string.Equals(d.CustomGroupName, g, StringComparison.OrdinalIgnoreCase));
                var actions = new List<ManageListAction>();
                bool hidden = DataPoolDevices.IsCustomGroupHidden(g);
                actions.Add(new(hidden ? Resource.Drawable.devicevisibleoff : Resource.Drawable.devicevisible, () =>
                {
                    DataPoolDevices.SetCustomGroupHidden(g, !hidden);
                    return Task.CompletedTask;
                }));
                actions.Add(new(Resource.Drawable.FABEdit, () => EditAsync(context, dialogs, g)));
                actions.Add(new(Resource.Drawable.FABDelete, () => DeleteAsync(context, dialogs, g)));
                return new ManageListEntry(g, context.GetString(Resource.String.ManageDeviceCount, count), actions, hidden);
            }).ToList();
            return [new ManageListSection(null, entries, (from, to) => MoveToAsync(groups[from], to - from))];
        }

        private static Task MoveToAsync(string group, int delta)
        {
            int direction = Math.Sign(delta);
            for (int i = 0; i < Math.Abs(delta); i++)
                DataPoolDevices.MoveCustomGroup(group, direction);
            return Task.CompletedTask;
        }

        private static async Task AddAsync(Context context, Dialogs dialogs)
        {
            string? name = await dialogs.InputBox(
                context.GetString(Resource.String.AddGroupTitle),
                context.GetString(Resource.String.AddGroupHint), "",
                context.GetString(Resource.String.OK), context.GetString(Resource.String.Cancel));
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!DataPoolDevices.AddCustomGroup(name))
            {
                Toast.MakeText(context, Resource.String.CustomGroupExists, ToastLength.Short)?.Show();
                return;
            }
            await EditMembersAsync(context, dialogs, name.Trim());
        }

        internal static async Task EditAsync(Context context, Dialogs dialogs, string group)
        {
            var devices = DataPoolDevices.Devices.OrderBy(d => d.Label).ToList();
            var members = devices.Where(d => string.Equals(d.CustomGroupName, group, StringComparison.OrdinalIgnoreCase))
                .Select(d => d.ID).ToHashSet();
            string? sensorId = DataPoolDevices.GetGroupTemperatureSensor(group);
            string none = context.GetString(Resource.String.GroupTemperatureSensorNone);

            List<DeviceItem> Sensors() => devices.Where(d => members.Contains(d.ID) && DataPoolDevices.HasTemperature(d)).ToList();

            async Task EditMembers()
            {
                var selection = await dialogs.MultiSelectBox(
                    context.GetString(Resource.String.GroupMembersTitle, group),
                    context.GetString(Resource.String.OK),
                    devices.Select(d => d.Label ?? d.ID).ToArray(),
                    devices.Select(d => members.Contains(d.ID)).ToArray(),
                    devices.Select(d => d.GroupDisplayName).ToArray());
                if (selection is null) return;
                members = devices.Where((_, i) => selection[i]).Select(d => d.ID).ToHashSet();
                if (sensorId is not null && !members.Contains(sensorId))
                    sensorId = null;
            }

            Task EditSensor()
            {
                var sensors = Sensors();
                var items = new List<SimpleSelectionBoxItem> { new(0, none, selected: sensorId is null) };
                items.AddRange(sensors.Select((d, i) => new SimpleSelectionBoxItem(i + 1, d.Label ?? d.ID, selected: d.ID == sensorId)));
                var tcs = new TaskCompletionSource();
                var box = new SimpleSelectionBox(context, context.GetString(Resource.String.GroupTemperatureSensor), items);
                box.ItemSelected += (_, item) =>
                {
                    if (item is not null)
                        sensorId = item.ID > 0 ? sensors[item.ID - 1].ID : null;
                    tcs.TrySetResult();
                };
                box.Cancelled += (_, _) => tcs.TrySetResult();
                return tcs.Task;
            }

            int? defaultTemp = DataPoolDevices.GetGroupDefaultTemperatureOverride(group);
            int globalTemp = new SimpleStorage("SettingsDevices").Get("TRVDefaultTemperature", 21);
            static string FormatTemp(int c) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Round(Convert.ToDouble(UnitsService.ToDisplayTemp(c)), MidpointRounding.AwayFromZero):0} {UnitsService.GetTempUnit()}");
            string DefaultTempText() => defaultTemp is { } t ? FormatTemp(t) : context.GetString(Resource.String.GroupDefaultTemperatureGlobal, FormatTemp(globalTemp));

            Task EditDefaultTemp()
            {
                var items = new List<SimpleSelectionBoxItem> { new(0, context.GetString(Resource.String.GroupDefaultTemperatureGlobal, FormatTemp(globalTemp)), selected: defaultTemp is null) };
                for (int c = 15; c <= 30; c++)
                    items.Add(new SimpleSelectionBoxItem(c, FormatTemp(c), selected: defaultTemp == c));
                var tcs = new TaskCompletionSource();
                var box = new SimpleSelectionBox(context, context.GetString(Resource.String.GroupDefaultTemperature), items);
                box.ItemSelected += (_, item) =>
                {
                    if (item is not null)
                        defaultTemp = item.ID > 0 ? item.ID : null;
                    tcs.TrySetResult();
                };
                box.Cancelled += (_, _) => tcs.TrySetResult();
                return tcs.Task;
            }

            var rows = new List<(string, Func<string>, Func<Task>)>
            {
                (context.GetString(Resource.String.GroupMembers),
                    () => context.GetString(Resource.String.ManageDeviceCount, members.Count), EditMembers),
                (context.GetString(Resource.String.GroupTemperatureSensor),
                    () => devices.Find(d => d.ID == sensorId)?.Label ?? none, EditSensor),
                (context.GetString(Resource.String.GroupDefaultTemperature), DefaultTempText, EditDefaultTemp)
            };

            bool membersExpanded = false;
            Android.Views.View MemberList() => ExpandableEditList.Create(context,
                context.GetString(Resource.String.ManageDeviceCount, members.Count),
                devices.Where(d => members.Contains(d.ID))
                    .Select(d => new ExpandableEditItem(d.Label ?? d.ID, () => ExpandableEditList.EditDeviceAsync(context, d)))
                    .ToList(),
                membersExpanded, e => membersExpanded = e, showCount: false);

            var result = await dialogs.GroupEditBox(
                context.GetString(Resource.String.Edit),
                context.GetString(Resource.String.AddGroupHint), group,
                rows, context.GetString(Resource.String.Save), (0, (Func<Android.Views.View>)MemberList));
            if (string.IsNullOrWhiteSpace(result)) return;

            string name = result.Trim();
            if (!name.Equals(group, StringComparison.Ordinal) && !DataPoolDevices.RenameCustomGroup(group, name))
            {
                Toast.MakeText(context, Resource.String.CustomGroupExists, ToastLength.Short)?.Show();
                return;
            }
            DataPoolDevices.SetCustomGroupMembers(name, members);
            DataPoolDevices.SetGroupTemperatureSensor(name, sensorId);
            DataPoolDevices.SetGroupDefaultTemperature(name, defaultTemp);
            await DataPoolDevices.ForceSave();
            DataPoolDevices.NotifyItemsBulkUpdated();
        }

        private static async Task EditMembersAsync(Context context, Dialogs dialogs, string group)
        {
            var devices = DataPoolDevices.Devices.OrderBy(d => d.Label).ToList();
            if (devices.Count > 0)
            {
                var selection = await dialogs.MultiSelectBox(
                    context.GetString(Resource.String.GroupMembersTitle, group),
                    context.GetString(Resource.String.OK),
                    devices.Select(d => d.Label ?? d.ID).ToArray(),
                    devices.Select(d => string.Equals(d.CustomGroupName, group, StringComparison.OrdinalIgnoreCase)).ToArray(),
                    devices.Select(d => d.GroupDisplayName).ToArray());
                if (selection is not null)
                    DataPoolDevices.SetCustomGroupMembers(group, devices.Where((_, i) => selection[i]).Select(d => d.ID).ToHashSet());

            }
            await DataPoolDevices.ForceSave();
            DataPoolDevices.NotifyItemsBulkUpdated();
        }

        private static async Task DeleteAsync(Context context, Dialogs dialogs, string group)
        {
            string yes = context.GetString(Resource.String.Yes);
            string no = context.GetString(Resource.String.No);
            var answer = await dialogs.QuestionBox(context.GetString(Resource.String.DeleteCustomGroupsTitle), group + "?", yes, no);
            if (answer != yes) return;

            DataPoolDevices.SetCustomGroupMembers(group, Array.Empty<string>());
            if (DataPoolDevices.RemoveCustomGroup(group))
                Toast.MakeText(context, string.Format(context.GetString(Resource.String.CustomGroupDeleted), group), ToastLength.Short)?.Show();
            await DataPoolDevices.ForceSave();
            DataPoolDevices.NotifyItemsBulkUpdated();
        }
    }

    /// <summary>
    /// Management of switch presets of the active Standort: list with edit / delete per entry.
    /// </summary>
    internal static class PresetManagement
    {
        public static void Show(Context context)
        {
            var dialogs = new Dialogs(context);
            ManageListDialog? dialog = null;
            dialog = new ManageListDialog(context, context.GetString(Resource.String.ManagePresets),
                () => Task.FromResult(BuildSections(context, dialogs, () => dialog)),
                null,
                () =>
                {
                    var container = Container;
                    foreach (var p in container.Presets.Where(p => p.IsDefined))
                    {
                        p.Name = string.Empty;
                        p.DeviceStates.Clear();
                    }
                    SwitchPresetStorage.Save(container);
                    DataPoolDevices.NotifyItemsBulkUpdated();
                    return Task.CompletedTask;
                });
            dialog.Show();
        }

        private static SwitchPresetContainer Container =>
            SwitchPresetStorage.Load(DeviceLocations.ActiveLocationId, DevicesView.Switches, string.Empty)
            ?? new SwitchPresetContainer();

        private static IReadOnlyList<ManageListSection> BuildSections(Context context, Dialogs dialogs, Func<ManageListDialog?> owner)
        {
            var entries = Container.Presets.Select(p => p.IsDefined
                ? new ManageListEntry(p.Name, context.GetString(Resource.String.ManageDeviceCount, p.DeviceStates.Count(s => s.IsIncluded)),
                [
                    new(Resource.Drawable.FABEdit, () => { OpenEditor(context, p.SlotNumber, owner); return Task.CompletedTask; }),
                    new(Resource.Drawable.FABDelete, () => DeleteAsync(context, dialogs, p))
                ])
                : new ManageListEntry(context.GetString(Resource.String.PresetSlot, p.SlotNumber) + " " + context.GetString(Resource.String.PresetFree), null,
                [
                    new(Resource.Drawable.FABEdit, () => { OpenEditor(context, p.SlotNumber, owner); return Task.CompletedTask; })
                ], Dimmed: true)).ToList();
            return [new ManageListSection(null, entries)];
        }

        private static void OpenEditor(Context context, int slot, Func<ManageListDialog?> owner)
        {
            var devices = DataPoolDevices.Devices
                .Where(d => d.Category != "sensor")
                .OrderBy(d => d.Group).ThenBy(d => d.Label)
                .ToList();
            if (devices.Count == 0)
            {
                Toast.MakeText(context, Resource.String.SwitchPresetNoDevices, ToastLength.Short)?.Show();
                return;
            }

            var container = Container;
            var editor = new SwitchPresetDialog(context, slot, container.GetPreset(slot), devices);
            editor.PresetSaved += (_, saved) =>
            {
                container.SetPreset(slot, saved);
                SwitchPresetStorage.Save(container);
                DataPoolDevices.NotifyItemsBulkUpdated();
            };
            editor.PresetDeleted += (_, s) =>
            {
                SwitchPresetStorage.DeletePreset(container, s);
                DataPoolDevices.NotifyItemsBulkUpdated();
            };
            editor.Closed += (_, _) => _ = owner()?.RefreshAsync();
            editor.ShowDialog();
        }

        private static async Task DeleteAsync(Context context, Dialogs dialogs, SwitchPreset preset)
        {
            string yes = context.GetString(Resource.String.Yes);
            string no = context.GetString(Resource.String.No);
            var answer = await dialogs.QuestionBox(preset.Name, context.GetString(Resource.String.SwitchPresetDeleteQuestion), yes, no);
            if (answer != yes) return;
            SwitchPresetStorage.DeletePreset(Container, preset.SlotNumber);
            DataPoolDevices.NotifyItemsBulkUpdated();
        }
    }
}
