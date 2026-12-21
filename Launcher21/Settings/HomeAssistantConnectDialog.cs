using Android.Content;
using Android.Widget;
using Launcher21.Controls;
using Launcher21.Models.Devices;

namespace Launcher21.Settings
{
    /// <summary>
    /// Connects a Home Assistant instance: mDNS suggestion or manual URL, login via browser or long-lived token,
    /// then imports the entities and offers the location assignment like the device search.
    /// </summary>
    public sealed class HomeAssistantConnectDialog
    {
        public event EventHandler? DevicesFound;

        private readonly Context _context;

        public HomeAssistantConnectDialog(Context context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        private string Str(int resId) => _context.Resources?.GetString(resId) ?? string.Empty;

        private string Str(int resId, params object[] args)
        {
            string text = Str(resId);
            var javaArgs = args.Select(a => (Java.Lang.Object)new Java.Lang.String(Convert.ToString(a, System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty)).ToArray();
            return Java.Lang.String.Format(text, javaArgs) ?? text;
        }

        /// <summary>Instance name plus home WLAN (if known) or address to distinguish equally named instances.</summary>
        private static string DisplayName(string name, string? baseUrl, string? wlan = null)
        {
            if (!string.IsNullOrEmpty(wlan)) return $"{name} ({wlan})";
            if (string.IsNullOrEmpty(baseUrl) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)) return name;
            string address = uri.Authority + uri.AbsolutePath.TrimEnd('/');
            return string.Equals(name, address, StringComparison.OrdinalIgnoreCase) || string.Equals(name, baseUrl, StringComparison.OrdinalIgnoreCase)
                ? name : $"{name} ({address})";
        }

        private void ShowToast(string text) =>
            Toast.MakeText(_context, text, ToastLength.Long)?.Show();

        public async Task ShowAsync(List<HomeAssistantInstance>? found = null, bool newConnectionOnly = false)
        {
            try
            {
                var dialogs = new Dialogs(_context);

                // 0. Already connected instance: offer adding new devices without login
                var connections = new List<(string Id, string Name)>();
                foreach (var id in newConnectionOnly ? [] : DataPoolDevices.GetHomeAssistantConnections())
                {
                    if (DataPoolDevices.GetHomeAssistantBaseUrl(id) is null) continue;
                    string? name = await Task.Run(() => DataPoolDevices.GetHomeAssistantNameAsync(id));
                    connections.Add((id, DisplayName(name ?? id, DataPoolDevices.GetHomeAssistantBaseUrl(id), DataPoolDevices.GetHomeAssistantHomeWlan(id))));
                }
                string? suggestion = null;
                bool instanceChosen = false;
                if (connections.Count > 0)
                {
                    // Newly found instances (not connected yet) are offered directly in the same list
                    var knownUrls = connections
                        .Select(c => HomeAssistantClient.NormalizeBaseUrl(DataPoolDevices.GetHomeAssistantBaseUrl(c.Id) ?? string.Empty))
                        .Where(u => u is not null)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var newFound = (found ?? [])
                        .Where(f => HomeAssistantClient.NormalizeBaseUrl(f.BaseUrl) is not { } u || !knownUrls.Contains(u))
                        .ToList();

                    var options = connections.Select(c => Str(Resource.String.HaAddDevicesFrom, c.Name))
                        .Concat(newFound.Select(f => DisplayName(f.Name, f.BaseUrl)))
                        .Append(Str(Resource.String.HaConnectAnother)).ToArray();
                    string? choice = await dialogs.SelectionBox(Str(Resource.String.HaConnectTitle), Str(Resource.String.Cancel), options);
                    if (choice is null) return;
                    int index = Array.IndexOf(options, choice);
                    if (index >= 0 && index < connections.Count)
                    {
                        await ImportAsync(dialogs, connections[index].Id);
                        return;
                    }
                    if (index >= connections.Count && index < connections.Count + newFound.Count)
                    {
                        suggestion = newFound[index - connections.Count].BaseUrl;
                        instanceChosen = true;
                    }
                    else if (found is not null)
                        instanceChosen = true;
                }

                // 1. Instance: mDNS suggestion + manual input
                if (found is null && !instanceChosen)
                {
                    found = [];
                    try
                    {
                        using (dialogs.BusyBox(Str(Resource.String.HaConnectTitle), Str(Resource.String.HaSearching)))
                            found = await HomeAssistantClient.DiscoverAsync(TimeSpan.FromSeconds(4), CancellationToken.None);
                    }
                    catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
                }

                if (!instanceChosen && found is { Count: > 0 })
                {
                    var options = found.Select(f => DisplayName(f.Name, f.BaseUrl)).Append(Str(Resource.String.HaManualEntry)).ToArray();
                    string? choice = await dialogs.SelectionBox(Str(Resource.String.HaConnectTitle), Str(Resource.String.Cancel), options);
                    if (choice is null) return;
                    int index = Array.IndexOf(options, choice);
                    if (index >= 0 && index < found.Count)
                        suggestion = found[index].BaseUrl;
                }

                // 2. Authentication: browser login or long-lived token
                string browser = Str(Resource.String.HaLoginBrowser);
                string tokenOption = Str(Resource.String.HaLoginToken);
                string? method = await dialogs.QuestionBox(Str(Resource.String.HaConnectTitle), Str(Resource.String.HaLoginMessage), browser, tokenOption);
                if (method is null) return;

                var fields = new List<Dialogs.InputField>
                {
                    new(Str(Resource.String.HaUrlMessage), Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationUri,
                        suggestion ?? "http://homeassistant.local:8123", "http://192.168.1.10:8123")
                };
                if (method != browser)
                    fields.Add(new(Str(Resource.String.HaTokenMessage), Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword));
                var values = await dialogs.MultiInputBox(Str(Resource.String.HaConnectTitle), fields.ToArray(),
                    Str(Resource.String.OK), Str(Resource.String.Cancel), modal: true);
                if (values is null || string.IsNullOrWhiteSpace(values[0])) return;

                string? baseUrl = HomeAssistantClient.NormalizeBaseUrl(values[0]);
                if (baseUrl is null)
                {
                    ShowToast(Str(Resource.String.HaInvalidUrl));
                    return;
                }

                string? token;
                if (method == browser)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                    token = await Task.Run(() => HomeAssistantClient.LoginInBrowserAsync(_context, baseUrl, cts.Token));
                }
                else
                {
                    token = values[1].Trim();
                }
                if (string.IsNullOrEmpty(token))
                {
                    ShowToast(Str(Resource.String.HaConnectFailed));
                    return;
                }

                // 3. Validate + store
                if (!await HomeAssistantClient.ValidateAsync(baseUrl, token, CancellationToken.None))
                {
                    await dialogs.MessageBox(Str(Resource.String.HaConnectTitle), Str(Resource.String.HaConnectFailed), Str(Resource.String.OK));
                    return;
                }
                string connectionId = DataPoolDevices.SaveHomeAssistantConnection(baseUrl, token);

                // 3b. Optional external URL for remote access (only for local instances)
                if (DataPoolDevices.HasHomeAssistantHomeWlan(connectionId))
                {
                    string? external = await dialogs.InputBox(Str(Resource.String.HaConnectTitle), Str(Resource.String.HaExternalUrlMessage),
                        DataPoolDevices.GetHomeAssistantExternalUrl(connectionId) ?? string.Empty, Str(Resource.String.OK), Str(Resource.String.Cancel),
                        "https://xxxx.ui.nabu.casa", Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationUri, modal: true);
                    string? externalUrl = string.IsNullOrWhiteSpace(external) ? null : HomeAssistantClient.NormalizeBaseUrl(external);
                    if (!string.IsNullOrWhiteSpace(external) && externalUrl is null)
                        ShowToast(Str(Resource.String.HaInvalidUrl));
                    DataPoolDevices.SetHomeAssistantExternalUrl(connectionId, externalUrl);
                }

                await ImportAsync(dialogs, connectionId);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        /// <summary>Imports the entities of an existing connection. Returns false if the connection failed.</summary>
        public Task<bool> ImportAsync(string connectionId) => ImportAsync(new Dialogs(_context), connectionId);

        private async Task<bool> ImportAsync(Dialogs dialogs, string connectionId)
        {
            try
            {
                // 4. Duplicate preference (only asked once), then import
                var chosen = new TaskCompletionSource();
                DuplicatePreferenceDialog.EnsureAsked(_context, () => chosen.TrySetResult());
                await chosen.Task;

                DataPoolDevices.BeginDiscoverySession();
                int count;
                using (dialogs.BusyBox(Str(Resource.String.HaConnectTitle), Str(Resource.String.ConnectionRefreshing)))
                    count = await Task.Run(() => DataPoolDevices.ImportHomeAssistantEntitiesAsync(connectionId, CancellationToken.None));
                var candidates = DataPoolDevices.EndDiscoverySession();

                if (count < 0)
                {
                    await dialogs.MessageBox(Str(Resource.String.HaConnectTitle), Str(Resource.String.HaConnectFailed), Str(Resource.String.OK));
                    return false;
                }

                DevicesFound?.Invoke(this, EventArgs.Empty);
                if (candidates.Count == 0)
                    await dialogs.MessageBox(Str(Resource.String.HaConnectTitle), Str(Resource.String.HaNoNewDevices), Str(Resource.String.OK));
                else
                    await DiscoveryLocationAssignment.ShowAsync(_context, candidates);
                return true;
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); return false; }
        }
    }
}
