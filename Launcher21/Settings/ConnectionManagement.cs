using Android.Content;
using Android.Widget;
using Launcher21.Controls;
using Launcher21.Helpers;
using Launcher21.Models.Devices;

namespace Launcher21.Settings
{
	/// <summary>
	/// Management of the global (location independent) connections: Home Assistant instances and Shelly Cloud accounts.
	/// List with status, test / edit / delete per entry and adding new connections.
	/// </summary>
	internal sealed class ConnectionManagement
	{
		private readonly Context _context;
		private readonly Dialogs _dialogs;
		private readonly Dictionary<string, bool?> _testResults = new(StringComparer.OrdinalIgnoreCase);

		private ConnectionManagement(Context context)
		{
			_context = context;
			_dialogs = new Dialogs(context);
		}

		public static void Show(Context context)
		{
			var management = new ConnectionManagement(context);
			new ManageListDialog(context, context.GetString(Resource.String.LocationConfigEditConnections),
				management.BuildSectionsAsync, management.AddAsync).Show();
		}

		private string S(int resId) => _context.GetString(resId);

		private string S(int resId, params object[] args)
		{
			string text = S(resId);
			var javaArgs = args.Select(a => a is int i ? (Java.Lang.Object)Java.Lang.Integer.ValueOf(i) : new Java.Lang.String(Convert.ToString(a) ?? string.Empty)).ToArray();
			return Java.Lang.String.Format(text, javaArgs) ?? text;
		}

		private void Toast(string text) => Android.Widget.Toast.MakeText(_context, text, ToastLength.Short)?.Show();

		private List<DeviceInfo> _savedDevices = [];

		private int DeviceCount(string connectionId) =>
			_savedDevices.Select(d => (d.Identifier, d.SourceConnectionId))
				.Concat(DataPoolDevices.Devices.Select(d => (d.Identifier, d.SourceConnectionId)))
				.Where(d => string.Equals(d.SourceConnectionId, connectionId, StringComparison.OrdinalIgnoreCase))
				.Select(d => d.Identifier).Distinct().Count();

		private string? TestState(string id) => _testResults.TryGetValue(id, out var ok) && ok.HasValue
			? S(ok.Value ? Resource.String.ConnectionTestOk : Resource.String.ConnectionTestFailed) : null;

		// ---------- List ----------

		private async Task<IReadOnlyList<ManageListSection>> BuildSectionsAsync()
		{
			var sections = new List<ManageListSection>();
			_savedDevices = await DataPoolDevices.GetAllSavedDevicesAsync();

			var ha = new List<ManageListEntry>();
			foreach (var id in DataPoolDevices.GetHomeAssistantConnections())
			{
				if (DataPoolDevices.GetHomeAssistantBaseUrl(id) is not { } url) continue;
				string name = await Task.Run(() => DataPoolDevices.GetHomeAssistantNameAsync(id)) ?? id;
				var sub = new List<string> { HostOf(url) };
				if (DataPoolDevices.GetHomeAssistantExternalUrl(id) is { } ext)
					sub.Add(S(DataPoolDevices.IsHomeAssistantUsingExternal(id) ? Resource.String.ConnectionRemoteActive : Resource.String.ConnectionLocalActive) + $" ({HostOf(ext)})");
				else if (DataPoolDevices.IsHomeAssistantLocalOnly(id))
					sub.Add(S(Resource.String.ConnectionLocalOnly));
				sub.Add(S(Resource.String.ConnectionDevices, DeviceCount(id)));
				if (TestState(id) is { } state) sub.Add(state);

				ha.Add(new ManageListEntry(name, string.Join(" · ", sub),
				[
					new(Resource.Drawable.FABRefresh, () => ImportHomeAssistantAsync(id), _testResults.GetValueOrDefault(id) == true),
					new(Resource.Drawable.FABEdit, () => EditHomeAssistantAsync(id, name)),
					new(Resource.Drawable.FABDelete, () => DeleteAsync(id, name, () => DataPoolDevices.RemoveHomeAssistantConnection(id)))
				], _testResults.GetValueOrDefault(id) == false));
			}
			if (ha.Count > 0) sections.Add(new ManageListSection(S(Resource.String.ConnectionAddHa), ha));

			var sc = new List<ManageListEntry>();
			foreach (var id in DataPoolDevices.GetShellyCloudConnections())
			{
				if (DataPoolDevices.GetShellyCloudServer(id) is null) continue;
				string name = DataPoolDevices.GetShellyCloudDisplayName(id);
				var sub = new List<string> { S(Resource.String.ConnectionCloud), S(Resource.String.ConnectionDevices, DeviceCount(id)) };
				if (TestState(id) is { } state) sub.Add(state);

				sc.Add(new ManageListEntry(name, string.Join(" · ", sub),
				[
					new(Resource.Drawable.FABRefresh, () => ImportShellyCloudAsync(id), _testResults.GetValueOrDefault(id) == true),
					new(Resource.Drawable.FABEdit, () => EditShellyCloudAsync(id, name)),
					new(Resource.Drawable.FABDelete, () => DeleteAsync(id, name, () => DataPoolDevices.RemoveShellyCloudConnection(id)))
				], _testResults.GetValueOrDefault(id) == false));
			}
			if (sc.Count > 0) sections.Add(new ManageListSection(S(Resource.String.ConnectionAddShelly), sc));

			var hue = new List<ManageListEntry>();
			foreach (var id in DevicesDataHueCloud.GetConnections())
			{
				string name = DevicesDataHueCloud.GetDisplayName(id);
				hue.Add(new ManageListEntry(name, S(Resource.String.HueCloudFallbackInfo),
				[
					new(Resource.Drawable.FABRefresh, async () => { _testResults[id] = await ImportHueCloudAsync(_context, id); }, _testResults.GetValueOrDefault(id) == true),
					new(Resource.Drawable.FABDelete, async () =>
					{
						string delete = S(Resource.String.ConnectionDeleteFull);
						if (await _dialogs.QuestionBox(name, S(Resource.String.HueCloudDeleteConfirm), delete, S(Resource.String.Cancel)) != delete) return;
						DevicesDataHueCloud.RemoveConnection(id);
						Toast(S(Resource.String.ConnectionDeleted));
					})
				]));
			}
			if (hue.Count > 0) sections.Add(new ManageListSection(S(Resource.String.ConnectionAddHueCloud), hue));

			foreach (var (source, titleRes) in CloudSources)
			{
				var entries = new List<ManageListEntry>();
				foreach (var id in DataPoolDevices.GetCloudConnections(source))
				{
					string name = DataPoolDevices.GetCloudConnectionName(id);
					var sub = new List<string> { S(Resource.String.ConnectionCloud), S(Resource.String.ConnectionDevices, DeviceCount(id)) };
					var issue = source == DeviceSourceType.Tado ? DataPoolDevices.GetTadoIssue(id) : DataPoolDevices.TadoIssue.None;
					if (issue == DataPoolDevices.TadoIssue.LoginExpired) sub.Add(S(Resource.String.TadoLoginExpired));
					else if (issue == DataPoolDevices.TadoIssue.RateLimited) sub.Add(S(Resource.String.TadoRateLimited));
					else if (TestState(id) is { } state) sub.Add(state);
					entries.Add(new ManageListEntry(name, string.Join(" · ", sub),
					[
						new(Resource.Drawable.FABRefresh, () => CloudImportAsync(source, id), _testResults.GetValueOrDefault(id) == true),
						new(Resource.Drawable.FABEdit, () => EditCloudAsync(source, id, name)),
						new(Resource.Drawable.FABDelete, () => DeleteAsync(id, name, () => DataPoolDevices.RemoveCloudConnection(source, id)))
					], _testResults.GetValueOrDefault(id) == false || issue == DataPoolDevices.TadoIssue.LoginExpired));
				}
				if (entries.Count > 0) sections.Add(new ManageListSection(S(titleRes), entries));
			}

			if (BuildLocalEntries() is { Count: > 0 } local)
				sections.Add(new ManageListSection(S(Resource.String.ConnectionLocalFound), local));

			return sections;
		}

		// ---------- Local ----------

		private static readonly DeviceSourceType[] LocalSources =
		[
			DeviceSourceType.Shelly, DeviceSourceType.ShellyBluetooth, DeviceSourceType.PhilipsHue, DeviceSourceType.Matter,
			DeviceSourceType.WLED, DeviceSourceType.Wiz, DeviceSourceType.Govee, DeviceSourceType.GoveeBle, DeviceSourceType.Solarman
		];

		private static string LocalSourceName(DeviceSourceType source) => source switch
		{
			DeviceSourceType.ShellyBluetooth => "Shelly Bluetooth",
			DeviceSourceType.PhilipsHue => "Philips Hue Bridge",
			DeviceSourceType.Govee => "Govee LAN",
			DeviceSourceType.GoveeBle => "Govee Bluetooth",
			DeviceSourceType.Wiz => "WiZ",
			_ => source.ToString()
		};

		private sealed record LocalDevice(string Identifier, string Id, string Name, string Address, bool? Online, string? ConnectionId);

		private List<LocalDevice> GetLocalDevices(DeviceSourceType source)
		{
			var devices = DataPoolDevices.Devices.Where(d => d.SourceType == source)
				.Select(d => new LocalDevice(d.Identifier, d.ID, string.IsNullOrEmpty(d.Label) ? d.NetworkName : d.Label, d.NetworkAddress, d.IsOnline, d.SourceConnectionId))
				.ToList();
			var known = devices.Select(d => d.Identifier).ToHashSet(StringComparer.OrdinalIgnoreCase);
			devices.AddRange(_savedDevices.Where(d => d.SourceType == source && !known.Contains(d.Identifier))
				.Select(d => new LocalDevice(d.Identifier, d.Identifier, string.IsNullOrEmpty(d.Label) ? d.NetworkName : d.Label, d.NetworkAddress, null, d.SourceConnectionId)));
			return devices.GroupBy(d => d.Identifier, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
		}

		private List<ManageListEntry> BuildLocalEntries()
		{
			var entries = new List<ManageListEntry>();
			foreach (var source in LocalSources)
			{
				var devices = GetLocalDevices(source);
				if (devices.Count == 0) continue;

				// Hue: one entry per bridge, all other sources: one entry per source
				List<List<LocalDevice>> groups = source == DeviceSourceType.PhilipsHue
					? devices.GroupBy(d => d.ConnectionId ?? d.Address, StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()).ToList()
					: [devices];

				foreach (var group in groups)
				{
					string title = LocalSourceName(source);
					var sub = new List<string>();
					if (source == DeviceSourceType.PhilipsHue && group.Select(d => d.Address).FirstOrDefault(a => !string.IsNullOrEmpty(a)) is { } bridge)
						sub.Add(bridge);
					else
						sub.Add(S(Resource.String.ConnectionLocal));
					sub.Add(S(Resource.String.ConnectionDevices, group.Count));
					if (group.Any(d => d.Online.HasValue)) sub.Add(S(Resource.String.ConnectionOnline, group.Count(d => d.Online == true)));

					Task Details() => ShowLocalDetailsAsync(title, group);
					entries.Add(new ManageListEntry(title, string.Join(" · ", sub),
						[
							new(Resource.Drawable.FABInfo, Details),
							new(Resource.Drawable.FABSearch, SearchLocalAsync),
							new(Resource.Drawable.FABDelete, () => DeleteLocalAsync(source, title, group))
						],
						group.All(d => d.Online == false), Details));
				}
			}
			return entries;
		}

		private async Task ShowLocalDetailsAsync(string title, List<LocalDevice> devices)
		{
			var lines = devices.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).Select(d =>
			{
				string state = d.Online switch { true => "●", false => "○", null => "–" };
				return string.IsNullOrEmpty(d.Address) ? $"{state} {d.Name}" : $"{state} {d.Name} ({d.Address})";
			});
			await _dialogs.MessageBox(title, string.Join("\n", lines), S(Resource.String.OK));
		}

		private Task SearchLocalAsync()
		{
			var closed = new TaskCompletionSource();
			var dialog = new DeviceDiscoveryDialog(_context);
			dialog.Closed += (_, _) => closed.TrySetResult();
			dialog.ShowDialog();
			return closed.Task;
		}

		private async Task DeleteLocalAsync(DeviceSourceType source, string title, List<LocalDevice> devices)
		{
			string delete = S(Resource.String.ConnectionDeleteFull);
			if (await _dialogs.QuestionBox(title, S(Resource.String.ConnectionLocalDeleteConfirm, title, devices.Count), delete, S(Resource.String.Cancel)) != delete) return;
			var deviceIds = devices.SelectMany(d => new[] { d.Id, d.Identifier }).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
			using (_dialogs.BusyBox(title, S(Resource.String.ConnectionDeleting, title)))
				if (deviceIds.Count > 0) await Task.Run(() => DataPoolDevices.RemoveDevicesBatch(deviceIds));
			// Hue: forget the pairing (API key is stored per bridge address)
			if (source == DeviceSourceType.PhilipsHue)
				foreach (var address in devices.Select(d => d.Address).Where(a => !string.IsNullOrEmpty(a)).Distinct())
					DeviceConnectionStore.RemoveSecret(address);
			Toast(S(Resource.String.ConnectionDeleted));
		}

		private static string HostOf(string url) =>
			Uri.TryCreate(url, UriKind.Absolute, out var uri) ? (uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}") : url;

		// ---------- Add ----------

		private static readonly (DeviceSourceType Source, int TitleRes)[] CloudSources =
		[
			(DeviceSourceType.GoveeCloud, Resource.String.ConnectionAddGovee),
			(DeviceSourceType.SwitchBot, Resource.String.ConnectionAddSwitchBot),
			(DeviceSourceType.Tado, Resource.String.ConnectionAddTado)
		];

		private async Task AddAsync()
		{
			string ha = S(Resource.String.ConnectionAddHa), shelly = S(Resource.String.ConnectionAddShelly);
			var options = new List<string> { ha, shelly };
			options.AddRange(CloudSources.Select(c => S(c.TitleRes)));
			string hueCloud = S(Resource.String.ConnectionAddHueCloud);
			if (DevicesDataHueCloud.IsConfigured) options.Add(hueCloud);
			string local = S(Resource.String.ConnectionAddLocal);
			options.Insert(0, local);
			string? choice = await _dialogs.SelectionBox(S(Resource.String.ConnectionAdd), S(Resource.String.Cancel), options.ToArray());
			if (choice == local) await SearchLocalAsync();
			else if (choice == hueCloud) { if (await ConnectHueCloudAsync(_context) is { } hueId) _testResults.Remove(hueId); }
			else if (choice == ha) await new HomeAssistantConnectDialog(_context).ShowAsync(newConnectionOnly: true);
			else if (choice == shelly) await new ShellyCloudConnectDialog(_context).ShowAsync();
			else if (CloudSources.FirstOrDefault(c => S(c.TitleRes) == choice) is { TitleRes: > 0 } cloud) await new CloudConnectDialog(_context).ConnectAsync(cloud.Source);
		}

		/// <summary>Hue Remote API login (browser) as fallback connection for the locally paired Hue bridges.</summary>
		internal static async Task<string?> ConnectHueCloudAsync(Context context)
		{
			var dialogs = new Dialogs(context);
			string title = context.GetString(Resource.String.ConnectionAddHueCloud);
			string? id = null;
			try
			{
				using (dialogs.BusyBox(title, context.GetString(Resource.String.HueCloudLoginMessage)))
					id = await DevicesDataHueCloud.ConnectAsync(context, CancellationToken.None);
			}
			catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
			if (id is null)
			{
				string message = context.GetString(Resource.String.CloudConnectFailed);
				if (DevicesDataHueCloud.LastError is { Length: > 0 } error) message += "\n\n" + error;
				await dialogs.MessageBox(title, message, context.GetString(Resource.String.OK));
			}
			else
			{
				Android.Widget.Toast.MakeText(context, context.GetString(Resource.String.ConnectionSaved), ToastLength.Short)?.Show();
				await ImportHueCloudAsync(context, id);
			}
			return id;
		}

		/// <summary>Imports the devices of the bridge behind a Hue cloud connection and offers the location assignment.</summary>
		internal static async Task<bool> ImportHueCloudAsync(Context context, string connectionId)
		{
			var dialogs = new Dialogs(context);
			string title = DevicesDataHueCloud.GetDisplayName(connectionId);
			try
			{
				DataPoolDevices.BeginDiscoverySession();
				int count;
				using (dialogs.BusyBox(title, context.GetString(Resource.String.ConnectionRefreshing)))
					count = await Task.Run(() => DataPoolDevices.ImportHueCloudDevicesAsync(connectionId));
				var candidates = DataPoolDevices.EndDiscoverySession();
				if (count < 0)
				{
					await dialogs.MessageBox(title, context.GetString(Resource.String.CloudConnectFailed), context.GetString(Resource.String.OK));
					return false;
				}
				if (candidates.Count == 0)
					await dialogs.MessageBox(title, context.GetString(Resource.String.HaNoNewDevices), context.GetString(Resource.String.OK));
				else
					await DiscoveryLocationAssignment.ShowAsync(context, candidates);
				return true;
			}
			catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); return false; }
		}

		private async Task CloudImportAsync(DeviceSourceType source, string id) =>
			_testResults[id] = await new CloudConnectDialog(_context).ImportAsync(source, id);

		private async Task EditCloudAsync(DeviceSourceType source, string id, string title)
		{
			if (source == DeviceSourceType.Tado)
			{
				string relogin = S(Resource.String.ConnectionRelogin);
				if (await _dialogs.SelectionBox(title, S(Resource.String.Cancel), [relogin]) != relogin) return;
				await new CloudConnectDialog(_context).ConnectAsync(source);
				_testResults.Remove(id);
				return;
			}

			var secretType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword;
			var stored = DeviceConnectionStore.GetSecret(id)?.Split('\n') ?? [];
			Dialogs.InputField[] fields = source == DeviceSourceType.SwitchBot
				? [new(S(Resource.String.SwitchBotTokenMessage), secretType, Hint: SecretMask), new(S(Resource.String.SwitchBotSecretMessage), secretType, Hint: SecretMask)]
				: [new(S(Resource.String.GoveeApiKeyMessage), secretType, Hint: SecretMask)];
			var values = await _dialogs.MultiInputBox(title, fields, S(Resource.String.OK), S(Resource.String.Cancel), modal: true,
				companionApp: CloudConnectDialog.GetCompanionApp(_context, source));
			if (values is null) return;
			string key = values[0].Trim() is { Length: > 0 } k ? k : stored.ElementAtOrDefault(0) ?? string.Empty;
			string? secret = values.Length > 1 ? (values[1].Trim() is { Length: > 0 } s ? s : stored.ElementAtOrDefault(1)) : null;
			if (values.All(v => string.IsNullOrWhiteSpace(v))) return;
			if (key.Length == 0 || (source == DeviceSourceType.SwitchBot && string.IsNullOrEmpty(secret))) return;

			if (!await Task.Run(() => DataPoolDevices.UpdateCloudCredentialsAsync(source, id, key, secret, CancellationToken.None)))
			{
				await _dialogs.MessageBox(title, S(Resource.String.CloudConnectFailed), S(Resource.String.OK));
				return;
			}
			Saved(id);
		}

		// ---------- Test ----------

		private async Task ImportHomeAssistantAsync(string id) =>
			_testResults[id] = await new HomeAssistantConnectDialog(_context).ImportAsync(id);

		private async Task ImportShellyCloudAsync(string id) =>
			_testResults[id] = await new ShellyCloudConnectDialog(_context).ImportAsync(id);

		// ---------- Delete ----------

		private async Task DeleteAsync(string id, string name, Action remove)
		{
			string full = S(Resource.String.ConnectionDeleteFull), devicesOnly = S(Resource.String.ConnectionDeleteDevicesOnly);
			string? answer = await _dialogs.QuestionBox(name, S(Resource.String.ConnectionDeleteConfirm, name, DeviceCount(id)),
				full, S(Resource.String.Cancel), devicesOnly);
			if (answer != full && answer != devicesOnly) return;
			using var busy = _dialogs.BusyBox(name, S(Resource.String.ConnectionDeleting, name));
			var deviceIds = DataPoolDevices.Devices
				.Where(d => string.Equals(d.SourceConnectionId, id, StringComparison.OrdinalIgnoreCase))
				.Select(d => d.ID).ToList();
			deviceIds.AddRange((await DataPoolDevices.GetAllSavedDevicesAsync())
				.Where(d => string.Equals(d.SourceConnectionId, id, StringComparison.OrdinalIgnoreCase))
				.Select(d => d.Identifier).Where(x => !string.IsNullOrEmpty(x)));
			deviceIds = deviceIds.Distinct().ToList();
			if (answer == full) remove();
			if (deviceIds.Count > 0) await Task.Run(() => DataPoolDevices.RemoveDevicesBatch(deviceIds));
			_testResults.Remove(id);
			busy.Dispose();
			Toast(S(answer == full ? Resource.String.ConnectionDeleted : Resource.String.ConnectionDevicesDeleted));
		}

		// ---------- Edit ----------

		private const string SecretMask = "••••••••";

		private Task<string?> InputAsync(string title, int labelRes, string? value, string? hint, bool password) =>
			_dialogs.InputBox(title, S(labelRes), password ? string.Empty : value ?? string.Empty, S(Resource.String.OK), S(Resource.String.Cancel), hint,
				Android.Text.InputTypes.ClassText | (password ? Android.Text.InputTypes.TextVariationPassword : Android.Text.InputTypes.TextVariationUri), modal: true);

		private void Saved(string id)
		{
			_testResults.Remove(id);
			Toast(S(Resource.String.ConnectionSaved));
		}

		private async Task EditHomeAssistantAsync(string id, string title)
		{
			string notSet = S(Resource.String.ConnectionNotSet);
			string local = S(Resource.String.ConnectionLocalUrl), external = S(Resource.String.ConnectionExternalUrl);
			string wlan = S(Resource.String.ConnectionHomeWlan), token = S(Resource.String.ConnectionToken);
			string? field = await _dialogs.SelectionBox(title, S(Resource.String.Cancel),
				[$"{local}: {DataPoolDevices.GetHomeAssistantBaseUrl(id)}",
				 $"{external}: {DataPoolDevices.GetHomeAssistantExternalUrl(id) ?? notSet}",
				 $"{wlan}: {DataPoolDevices.GetHomeAssistantHomeWlan(id) ?? notSet}",
				 token]);
			if (field is null) return;

			if (field.StartsWith(local))
			{
				var input = await InputAsync(title, Resource.String.ConnectionLocalUrl, DataPoolDevices.GetHomeAssistantBaseUrl(id), "http://192.168.1.10:8123", false);
				if (string.IsNullOrWhiteSpace(input)) return;
				if (HomeAssistantClient.NormalizeBaseUrl(input) is not { } url) { Toast(S(Resource.String.HaInvalidUrl)); return; }
				DataPoolDevices.SetHomeAssistantBaseUrl(id, url);
			}
			else if (field.StartsWith(external))
			{
				var input = await InputAsync(title, Resource.String.HaExternalUrlMessage, DataPoolDevices.GetHomeAssistantExternalUrl(id), "https://xxxx.ui.nabu.casa", false);
				if (input is null) return;
				string? url = string.IsNullOrWhiteSpace(input) ? null : HomeAssistantClient.NormalizeBaseUrl(input);
				if (!string.IsNullOrWhiteSpace(input) && url is null) { Toast(S(Resource.String.HaInvalidUrl)); return; }
				DataPoolDevices.SetHomeAssistantExternalUrl(id, url);
			}
			else if (field.StartsWith(wlan))
			{
				string? current = WifiHelper.GetCurrentSSID()?.Trim('"');
				var options = new List<string>();
				string? useCurrent = string.IsNullOrWhiteSpace(current) ? null : S(Resource.String.ConnectionUseCurrentWlan, current);
				if (useCurrent is not null) options.Add(useCurrent);
				string enter = S(Resource.String.ConnectionEnterWlan), clear = S(Resource.String.ConnectionClearWlan);
				options.Add(enter);
				options.Add(clear);
				string? choice = await _dialogs.SelectionBox(wlan, S(Resource.String.Cancel), options.ToArray());
				if (choice is null) return;
				if (choice == useCurrent) DataPoolDevices.SetHomeAssistantHomeWlan(id, current);
				else if (choice == clear) DataPoolDevices.SetHomeAssistantHomeWlan(id, null);
				else
				{
					var input = await InputAsync(title, Resource.String.ConnectionHomeWlan, DataPoolDevices.GetHomeAssistantHomeWlan(id), null, false);
					if (input is null) return;
					DataPoolDevices.SetHomeAssistantHomeWlan(id, input);
				}
			}
			else
			{
				var input = (await InputAsync(title, Resource.String.HaTokenMessage, null, SecretMask, true))?.Trim();
				if (string.IsNullOrEmpty(input)) return;
				string baseUrl = DataPoolDevices.GetHomeAssistantBaseUrl(id)!;
				bool valid = await Task.Run(() => HomeAssistantClient.ValidateAsync(baseUrl, input, CancellationToken.None));
				if (!valid && DataPoolDevices.GetHomeAssistantExternalUrl(id) is { } ext)
					valid = await Task.Run(() => HomeAssistantClient.ValidateAsync(ext, input, CancellationToken.None));
				if (!valid)
				{
					await _dialogs.MessageBox(title, S(Resource.String.HaConnectFailed), S(Resource.String.OK));
					return;
				}
				DataPoolDevices.SetHomeAssistantToken(id, input);
			}
			Saved(id);
		}

		private async Task EditShellyCloudAsync(string id, string title)
		{
			string server = S(Resource.String.ConnectionServer), key = S(Resource.String.ConnectionAuthKey);
			string currentServer = DataPoolDevices.GetShellyCloudServer(id) ?? string.Empty;
			string currentKey = DataPoolDevices.GetShellyCloudAuthKey(id) ?? string.Empty;
			string nameLabel = S(Resource.String.ConnectionName);
			string currentName = DataPoolDevices.GetShellyCloudName(id) ?? string.Empty;
			string? field = await _dialogs.SelectionBox(title, S(Resource.String.Cancel), [$"{nameLabel}: {currentName}", $"{server}: {HostOf(currentServer)}", key]);
			if (field is null) return;

			if (field.StartsWith(nameLabel))
			{
				var nameInput = await InputAsync(title, Resource.String.ScNameMessage, currentName, null, false);
				if (string.IsNullOrWhiteSpace(nameInput)) return;
				DataPoolDevices.SetShellyCloudName(id, nameInput);
				Saved(id);
				return;
			}

			string newServer = currentServer, newKey = currentKey;
			if (field.StartsWith(server))
			{
				var input = await InputAsync(title, Resource.String.ScServerMessage, HostOf(currentServer), "shelly-49-eu.shelly.cloud", false);
				if (DataPoolDevices.NormalizeShellyCloudServer(input) is not { } normalized) return;
				newServer = normalized;
			}
			else
			{
				var input = (await InputAsync(title, Resource.String.ScAuthKeyMessage, null, SecretMask, true))?.Trim();
				if (string.IsNullOrEmpty(input)) return;
				newKey = input;
			}

			if (!await Task.Run(() => DataPoolDevices.ValidateShellyCloudAsync(newServer, newKey, CancellationToken.None)))
			{
				await _dialogs.MessageBox(title, S(Resource.String.ScConnectFailed), S(Resource.String.OK));
				return;
			}
			DataPoolDevices.SetShellyCloudConnection(id, newServer, newKey);
			Saved(id);
		}
	}
}
