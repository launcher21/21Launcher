using Android.Content;
using Android.Widget;
using Launcher21.Controls;
using Launcher21.Models.Devices;

namespace Launcher21.Settings
{
    /// <summary>
    /// Connects an account based cloud (Govee, SwitchBot, tado°), imports the devices
    /// and offers the location assignment like the device search.
    /// </summary>
    public sealed class CloudConnectDialog
    {
        public event EventHandler? DevicesFound;

        private readonly Context _context;
        private readonly Dialogs _dialogs;

        public CloudConnectDialog(Context context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _dialogs = new Dialogs(context);
        }

        internal static int GetTitleRes(DeviceSourceType source) => source switch
        {
            DeviceSourceType.GoveeCloud => Resource.String.ConnectionAddGovee,
            DeviceSourceType.SwitchBot => Resource.String.ConnectionAddSwitchBot,
            _ => Resource.String.ConnectionAddTado
        };

        internal static Dialogs.CompanionApp? GetCompanionApp(Context context, DeviceSourceType source) => source switch
        {
            DeviceSourceType.GoveeCloud => new(context.Resources?.GetString(Resource.String.OpenGoveeApp) ?? string.Empty, "com.govee.home"),
            DeviceSourceType.SwitchBot => new(context.Resources?.GetString(Resource.String.OpenSwitchBotApp) ?? string.Empty, "com.theswitchbot.switchbot"),
            _ => null
        };

        private string Str(int resId) => _context.Resources?.GetString(resId) ?? string.Empty;

        /// <summary>Selects an existing connection or creates a new one, then imports its devices.</summary>
        public async Task ShowAsync(DeviceSourceType source)
        {
            try
            {
                string title = Str(GetTitleRes(source));
                var connections = DataPoolDevices.GetCloudConnections(source);
                if (connections.Count > 0)
                {
                    var options = connections.Select(DataPoolDevices.GetCloudConnectionName)
                        .Append(Str(Resource.String.CloudConnectAnother)).ToArray();
                    string? choice = await _dialogs.SelectionBox(title, Str(Resource.String.Cancel), options);
                    if (choice is null) return;
                    int index = Array.IndexOf(options, choice);
                    if (index >= 0 && index < connections.Count)
                    {
                        await ImportAsync(source, connections[index]);
                        return;
                    }
                }
                await ConnectAsync(source);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        /// <summary>Creates a new connection and imports its devices.</summary>
        public async Task ConnectAsync(DeviceSourceType source)
        {
            try
            {
                string title = Str(GetTitleRes(source));
                string? id = null;
                if (source == DeviceSourceType.GoveeCloud)
                {
                    var values = await _dialogs.MultiInputBox(title,
                        [new(Str(Resource.String.GoveeApiKeyMessage), Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword)],
                        Str(Resource.String.OK), Str(Resource.String.Cancel), modal: true, companionApp: GetCompanionApp(_context, source));
                    var key = values?[0].Trim();
                    if (string.IsNullOrEmpty(key)) return;
                    id = await Task.Run(() => DataPoolDevices.ConnectGoveeCloudAsync(key, CancellationToken.None));
                }
                else if (source == DeviceSourceType.SwitchBot)
                {
                    var secretType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword;
                    var values = await _dialogs.MultiInputBox(title,
                        [new(Str(Resource.String.SwitchBotTokenMessage), secretType), new(Str(Resource.String.SwitchBotSecretMessage), secretType)],
                        Str(Resource.String.OK), Str(Resource.String.Cancel), modal: true, companionApp: GetCompanionApp(_context, source));
                    if (values is null) return;
                    string token = values[0].Trim(), secret = values[1].Trim();
                    if (token.Length == 0 || secret.Length == 0) return;
                    id = await Task.Run(() => DataPoolDevices.ConnectSwitchBotAsync(token, secret, CancellationToken.None));
                }
                else if (source == DeviceSourceType.Tado)
                {
                    var login = await Task.Run(() => DataPoolDevices.StartTadoLoginAsync(CancellationToken.None));
                    if (login is not null)
                    {
                        var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(login.VerificationUrl));
                        intent.AddFlags(ActivityFlags.NewTask);
                        _context.StartActivity(intent);
                        string message = Java.Lang.String.Format(Str(Resource.String.TadoLoginMessage), new Java.Lang.String(login.UserCode));
                        Toast.MakeText(_context, message, ToastLength.Long)?.Show();
                        id = await Task.Run(() => DataPoolDevices.CompleteTadoLoginAsync(login, CancellationToken.None));
                    }
                }

                if (id is null)
                {
                    await _dialogs.MessageBox(title, Str(Resource.String.CloudConnectFailed), Str(Resource.String.OK));
                    return;
                }
                await ImportAsync(source, id);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        /// <summary>Imports the devices of a connection. Returns false if the connection failed.</summary>
        public async Task<bool> ImportAsync(DeviceSourceType source, string connectionId)
        {
            try
            {
                string title = DataPoolDevices.GetCloudConnectionName(connectionId);
                DataPoolDevices.BeginDiscoverySession();
                int count;
                using (_dialogs.BusyBox(title, Str(Resource.String.ConnectionRefreshing)))
                    count = await Task.Run(() => DataPoolDevices.ImportCloudDevicesAsync(source, connectionId, CancellationToken.None));
                var candidates = DataPoolDevices.EndDiscoverySession();
                if (count < 0)
                {
                    await _dialogs.MessageBox(title, Str(Resource.String.CloudConnectFailed), Str(Resource.String.OK));
                    return false;
                }
                DevicesFound?.Invoke(this, EventArgs.Empty);
                if (candidates.Count == 0)
                    await _dialogs.MessageBox(title, Str(Resource.String.HaNoNewDevices), Str(Resource.String.OK));
                else
                    await DiscoveryLocationAssignment.ShowAsync(_context, candidates);
                return true;
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); return false; }
        }
    }
}
