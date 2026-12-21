using Android.Content;
using Launcher21.Controls;
using Launcher21.Helpers;
using Launcher21.Models.Devices;

namespace Launcher21.Settings
{
	/// <summary>
	/// Management of Standorte: list with activate / edit (name + WLAN) / delete per entry.
	/// </summary>
	internal static class LocationManagement
	{
		public static Task ShowAsync(Context context)
		{
			var dialogs = new Dialogs(context);
			var dialog = new ManageListDialog(context, context.GetString(Resource.String.LocationManage),
				() => Task.FromResult(BuildSections(context, dialogs)),
				() => AddAsync(context, dialogs),
				() =>
				{
					foreach (var l in DeviceLocations.GetAll().Where(l => l.Id != DeviceLocations.HomeId).ToList())
						DeviceLocations.Delete(l.Id);
					return Task.CompletedTask;
				});
			dialog.Show();
			return Task.CompletedTask;
		}

		private static IReadOnlyList<ManageListSection> BuildSections(Context context, Dialogs dialogs)
		{
			string activeId = DeviceLocations.ActiveLocationId;
			var entries = DeviceLocations.GetAll().Select(l =>
			{
				bool isActive = l.Id == activeId;
				var sub = new List<string>();
				if (isActive) sub.Add(context.GetString(Resource.String.LocationActive));
				if (!string.IsNullOrEmpty(l.Ssid)) sub.Add(context.GetString(Resource.String.LocationLinkedSsid, l.Ssid));

				var actions = new List<ManageListAction>
				{
					new(Resource.Drawable.FABHome, () => { DeviceLocations.SetActive(l.Id); return Task.CompletedTask; }, isActive),
					new(Resource.Drawable.FABEdit, () => EditAsync(context, l))
				};
				if (l.Id != DeviceLocations.HomeId)
					actions.Add(new(Resource.Drawable.FABDelete, () => DeleteAsync(context, dialogs, l)));

				return new ManageListEntry(l.Name, sub.Count > 0 ? string.Join("   ", sub) : null, actions);
			}).ToList();

			return [new ManageListSection(null, entries)];
		}

		private static async Task AddAsync(Context context, Dialogs dialogs)
		{
			var name = await dialogs.InputBox(
				context.GetString(Resource.String.LocationNewTitle),
				context.GetString(Resource.String.LocationNameMessage),
				null, context.GetString(Android.Resource.String.Ok));
			if (!string.IsNullOrWhiteSpace(name))
				DeviceLocations.Add(name.Trim());
		}

		private static Task EditAsync(Context context, DeviceLocation location)
		{
			var tcs = new TaskCompletionSource();
			var dialog = new LocationConfigDialog(context, location.Id)
			{
				CleanupOrphanedPoints = () => DevicesOverview.CleanupOrphanedPointsInStorage(location.Id)
			};
			dialog.Changed += (_, _) => DevicesOverview.NotifyLocationDataChanged(location.Id);
			dialog.Closed += (_, _) => tcs.TrySetResult();
			dialog.ShowDialog();
			return tcs.Task;
		}

		private static async Task DeleteAsync(Context context, Dialogs dialogs, DeviceLocation location)
		{
			string move = context.GetString(Resource.String.LocationDeleteMoveDevices);
			string deleteAll = context.GetString(Resource.String.LocationDeleteWithDevices);
			var answer = await dialogs.QuestionBox(context.GetString(Resource.String.LocationDelete),
				context.GetString(Resource.String.LocationDeleteConfirm, location.Name), move, context.GetString(Resource.String.Cancel), deleteAll);
			if (answer == move || answer == deleteAll)
			{
				using (dialogs.BusyBox(context.GetString(Resource.String.LocationDelete), context.GetString(Resource.String.LocationDeleting, location.Name)))
				{
					// Let the busy dialog render before the (UI-thread) deletion starts
					await Task.Delay(100);
					DeviceLocations.Delete(location.Id, answer == deleteAll);
				}
			}
		}
	}
}
