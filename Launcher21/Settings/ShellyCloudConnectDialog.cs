using Android.Content;
using Android.Widget;
using Launcher21.Controls;
using Launcher21.Models.Devices;

namespace Launcher21.Settings
{
    /// <summary>
    /// Connects a Shelly Cloud account (server + auth key from the Shelly app), imports the devices
    /// and offers the location assignment like the device search.
    /// </summary>
    public sealed class ShellyCloudConnectDialog
    {
        public event EventHandler? DevicesFound;

        private readonly Context _context;

        public ShellyCloudConnectDialog(Context context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        private string Str(int resId) => _context.Resources?.GetString(resId) ?? string.Empty;

        public async Task ShowAsync()
        {
            try
            {
                var dialogs = new Dialogs(_context);
                string title = Str(Resource.String.ScConnectTitle);

                var connections = DataPoolDevices.GetShellyCloudConnections()
                    .Select(id => (Id: id, Server: DataPoolDevices.GetShellyCloudServer(id))).Where(c => c.Server is not null).ToList();
                if (connections.Count > 0)
                {
                    var options = connections.Select(c => DataPoolDevices.GetShellyCloudDisplayName(c.Id))
                        .Append(Str(Resource.String.ScConnectAnother)).ToArray();
                    string? choice = await dialogs.SelectionBox(title, Str(Resource.String.Cancel), options);
                    if (choice is null) return;
                    int index = Array.IndexOf(options, choice);
                    if (index >= 0 && index < connections.Count)
                    {
                        await ImportAsync(dialogs, connections[index].Id);
                        return;
                    }
                }

                string defaultName = DataPoolDevices.GetNextShellyCloudDefaultName();
                var values = await dialogs.MultiInputBox(title,
                [
                    new(Str(Resource.String.ScServerMessage), Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationUri, null, "shelly-49-eu.shelly.cloud"),
                    new(Str(Resource.String.ScAuthKeyMessage), Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword),
                    new(Str(Resource.String.ScNameMessage), Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagCapSentences, defaultName)
                ], Str(Resource.String.OK), Str(Resource.String.Cancel), modal: true,
                    companionApp: new(Str(Resource.String.OpenShellyApp), "cloud.shelly.smartcontrol", "allterco.bg.shelly"));
                if (values is null || string.IsNullOrWhiteSpace(values[0])) return;
                string? server = DataPoolDevices.NormalizeShellyCloudServer(values[0]);
                if (server is null)
                {
                    Toast.MakeText(_context, Str(Resource.String.ScConnectFailed), ToastLength.Long)?.Show();
                    return;
                }

                string authKey = values[1].Trim();
                if (string.IsNullOrEmpty(authKey)) return;

                if (!await Task.Run(() => DataPoolDevices.ValidateShellyCloudAsync(server, authKey, CancellationToken.None)))
                {
                    await dialogs.MessageBox(title, Str(Resource.String.ScConnectFailed), Str(Resource.String.OK));
                    return;
                }

                string connectionId = DataPoolDevices.SaveShellyCloudConnection(server, authKey);
                DataPoolDevices.SetShellyCloudName(connectionId, string.IsNullOrWhiteSpace(values[2]) ? defaultName : values[2]);
                await ImportAsync(dialogs, connectionId);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        /// <summary>Imports the devices of an existing connection. Returns false if the connection failed.</summary>
        public Task<bool> ImportAsync(string connectionId) => ImportAsync(new Dialogs(_context), connectionId);

        private async Task<bool> ImportAsync(Dialogs dialogs, string connectionId)
        {
            try
            {
                string title = Str(Resource.String.ScConnectTitle);
                DataPoolDevices.BeginDiscoverySession();
                int count;
                using (dialogs.BusyBox(title, Str(Resource.String.ConnectionRefreshing)))
                    count = await Task.Run(() => DataPoolDevices.ImportShellyCloudDevicesAsync(connectionId, CancellationToken.None));
                var candidates = DataPoolDevices.EndDiscoverySession();

                if (count < 0)
                {
                    await dialogs.MessageBox(title, Str(Resource.String.ScConnectFailed), Str(Resource.String.OK));
                    return false;
                }

                DevicesFound?.Invoke(this, EventArgs.Empty);
                if (candidates.Count == 0)
                    await dialogs.MessageBox(title, Str(Resource.String.HaNoNewDevices), Str(Resource.String.OK));
                else
                    await DiscoveryLocationAssignment.ShowAsync(_context, candidates);
                return true;
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); return false; }
        }
    }
}
