using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Launcher21.Models.Devices;
using Launcher21.Models.Devices.Matter;
using static Launcher21.AppDimension;

namespace Launcher21.Settings
{
    /// <summary>Spezieller Matter-Dialog: Geräteliste (LAN), Auswahl, Verbinden mit Setup-Code/QR.</summary>
    public class MatterDevicesDialog
    {
        public event EventHandler? Closed;
        public event EventHandler? DevicesFound;

        private readonly Context _context;
        private Android.App.Dialog? _dialog;
        private ProgressBar? _spinner;
        private TextView? _infoText;
        private RadioGroup? _radioGroup;
        private Button? _connectButton;
        private Button? _searchButton;
        private Button? _scanButton;
        private IReadOnlyList<DataPoolDevices.MatterListEntry> _entries = [];
        private CancellationTokenSource? _cts;

        public MatterDevicesDialog(Context context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        private string Str(int resId, params object[] args)
        {
            string text = _context.Resources?.GetString(resId) ?? string.Empty;
            if (args.Length == 0)
                return text;
            var javaArgs = args.Select(a => (Java.Lang.Object)new Java.Lang.String(Convert.ToString(a, System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty)).ToArray();
            return Java.Lang.String.Format(text, javaArgs) ?? text;
        }

        private int Dp(int value) => (int)(value * (_context.Resources?.DisplayMetrics?.Density ?? 1f));

        public void ShowDialog()
        {
            try
            {
                DataPoolDevices.PausePolling();

                _dialog = new Android.App.Dialog(_context);
                _dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
                _dialog.SetCancelable(false);

                var root = new LinearLayout(_context) { Orientation = Orientation.Vertical };

                var title = new TextView(_context) { Text = Str(Resource.String.MatterListTitle), Gravity = GravityFlags.CenterVertical };
                title.SetPadding(Dp(15), Dp(12), Dp(15), Dp(12));
                title.SetTextColor(Color.White);
                if (AppLayout.AppStyle is not null)
                    title.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
                root.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

                var body = new LinearLayout(_context) { Orientation = Orientation.Vertical };
                body.SetPadding(Dp(15), Dp(10), Dp(15), Dp(10));

                _spinner = new ProgressBar(_context) { Indeterminate = true, Visibility = ViewStates.Gone };
                body.AddView(_spinner, new LinearLayout.LayoutParams(Dp(50), Dp(50)) { Gravity = GravityFlags.CenterHorizontal });

                _infoText = new TextView(_context) { Gravity = GravityFlags.Center, Text = Str(Resource.String.MatterStartHint) };
                body.AddView(_infoText, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

                _radioGroup = new RadioGroup(_context) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
                var scroll = new ScrollView(_context);
                scroll.AddView(_radioGroup);
                body.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

                _scanButton = new Google.Android.Material.Button.MaterialButton(_context) { Text = Str(Resource.String.MatterScanQr) };
                _scanButton.Click += OnQuickScanClick;
                body.AddView(_scanButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

                var buttons = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
                var cancel = new Google.Android.Material.Button.MaterialButton(_context) { Text = Str(Resource.String.Cancel) };
                cancel.Click += (_, _) => _dialog?.Dismiss();
                _searchButton = new Google.Android.Material.Button.MaterialButton(_context) { Text = Str(Resource.String.MatterSearchStart) };
                _searchButton.Click += (_, _) => _ = LoadAsync();
                _connectButton = new Google.Android.Material.Button.MaterialButton(_context) { Text = Str(Resource.String.MatterConnect), Enabled = false, Visibility = ViewStates.Gone };
                _connectButton.Click += OnConnectClick;
                buttons.AddView(cancel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                buttons.AddView(_searchButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                buttons.AddView(_connectButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                body.AddView(buttons, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

                root.AddView(body, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

                _dialog.SetContentView(root);
                DialogMinimizer.Attach(_dialog, title);
                AppLayout.SetPopUpLayout(_dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.SmallSquare : PopUpDialogSize.Small);
                _dialog.DismissEvent += OnDismiss;
                _dialog.Show();
                AppLayout.AppLayoutApply(root);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        private void RunOnUi(Action action)
        {
            if (_context is Android.App.Activity activity)
                activity.RunOnUiThread(() => { try { action(); } catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); } });
        }

        private async Task LoadAsync()
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            RunOnUi(() =>
            {
                if (_spinner is not null) _spinner.Visibility = ViewStates.Visible;
                if (_radioGroup is not null) _radioGroup.Visibility = ViewStates.Gone;
                if (_infoText is not null) { _infoText.Text = Str(Resource.String.MatterSearching); _infoText.Visibility = ViewStates.Visible; }
                if (_connectButton is not null) { _connectButton.Enabled = false; _connectButton.Visibility = ViewStates.Gone; }
                if (_searchButton is not null) _searchButton.Visibility = ViewStates.Gone;
                if (_scanButton is not null) _scanButton.Visibility = ViewStates.Gone;
            });

            IReadOnlyList<DataPoolDevices.MatterListEntry> entries = [];
            try
            {
                entries = await DataPoolDevices.DiscoverMatterListAsync(TimeSpan.FromSeconds(6), token, new Progress<int>(p => RunOnUi(() =>
                {
                    _infoText.Text = Str(Resource.String.MatterSearchingProgress, Str(Resource.String.MatterSearching), p);
                }))).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }

            _entries = entries;
            RunOnUi(() => ShowEntries(entries));
        }

        private void ShowEntries(IReadOnlyList<DataPoolDevices.MatterListEntry> entries)
        {
            if (_spinner is not null) _spinner.Visibility = ViewStates.Gone;
            if (_radioGroup is null || _infoText is null || _connectButton is null) return;

            _radioGroup.RemoveAllViews();
            if (entries.Count == 0)
            {
                _infoText.Text = Str(Resource.String.MatterNoDevices);
                _infoText.Visibility = ViewStates.Visible;
                _radioGroup.Visibility = ViewStates.Gone;
                if (_searchButton is not null) _searchButton.Visibility = ViewStates.Visible;
                if (_scanButton is not null) _scanButton.Visibility = ViewStates.Visible;
                return;
            }

            _infoText.Text = Str(Resource.String.MatterDevicesFound);
            _radioGroup.Visibility = ViewStates.Visible;

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                string status = e.Kind switch
                {
                    DataPoolDevices.MatterListKind.Pairing => Str(Resource.String.MatterStatusPairing),
                    DataPoolDevices.MatterListKind.Ble => Str(Resource.String.MatterStatusBle),
                    DataPoolDevices.MatterListKind.Integrated => Str(Resource.String.MatterStatusIntegrated),
                    DataPoolDevices.MatterListKind.DirectConnected => string.IsNullOrEmpty(e.Vendor) ? Str(Resource.String.MatterStatusPaired) : Str(Resource.String.MatterStatusDirect, e.Vendor),
                    _ => string.IsNullOrEmpty(e.Vendor) ? Str(Resource.String.MatterStatusPaired) : Str(Resource.String.MatterStatusPairedOther, e.Vendor)
                };
                var rb = new RadioButton(_context) { Id = 1000 + i, Text = $"{e.Title}\n{status}" };
                if (AppLayout.AppStyle is not null)
                {
                    rb.ButtonTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                    rb.SetTextColor(AppLayout.AppStyle.ColorText);
                }
                rb.SetPadding(rb.PaddingLeft, Dp(8), rb.PaddingRight, Dp(8));
                _radioGroup.AddView(rb);

                var line = new View(_context);
                line.SetBackgroundColor(AppLayout.AppStyle is not null ? AppLayout.AppStyle.ColorText : Color.Argb(60, 128, 128, 128));
                _radioGroup.AddView(line, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(1))));
            }

            int first = entries.ToList().FindIndex(x => x.Kind is DataPoolDevices.MatterListKind.Pairing or DataPoolDevices.MatterListKind.Ble);
            if (first < 0) first = 0;
            _radioGroup.Check(1000 + first);
            _connectButton.Visibility = ViewStates.Visible;
            _connectButton.Visibility = ViewStates.Visible;
            _connectButton.Enabled = true;
        }

        private async void OnConnectClick(object? sender, EventArgs e)
        {
            try
            {
                int checkedId = _radioGroup?.CheckedRadioButtonId ?? -1;
                int index = checkedId - 1000;
                if (index < 0 || index >= _entries.Count) return;
                var entry = _entries[index];

                if (entry.Kind == DataPoolDevices.MatterListKind.Integrated || entry.Kind == DataPoolDevices.MatterListKind.DirectConnected)
                {
                    Toast.MakeText(_context, Str(Resource.String.MatterStatusIntegrated), ToastLength.Short)?.Show();
                    return;
                }

                string? code = await AskCodeAsync(entry);
                if (string.IsNullOrWhiteSpace(code)) return;

                await CommissionWithCodeAsync(code.Trim(), entry.Kind == DataPoolDevices.MatterListKind.Ble ? entry : null);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                if (_spinner is not null) _spinner.Visibility = ViewStates.Gone;
                if (_connectButton is not null) _connectButton.Enabled = true;
            }
        }

        /// <summary>Scannt sofort einen QR-Code ohne vorherige Auswahl; ein passendes BLE-Gerät aus der Liste wird per BLE verbunden, sonst per LAN.</summary>
        private async void OnQuickScanClick(object? sender, EventArgs e)
        {
            try
            {
                string? scanned = await ScanQrAsync();
                if (string.IsNullOrWhiteSpace(scanned))
                    return;

                string code = scanned.Trim();
                if (!MatterSetupPayload.TryParse(code, out var payload) || payload is null)
                {
                    Toast.MakeText(_context, Str(Resource.String.MatterInvalidCode), ToastLength.Long)?.Show();
                    return;
                }

                var bleEntry = _entries.FirstOrDefault(x => x.Kind == DataPoolDevices.MatterListKind.Ble && x.BleAddress is not null
                    && x.HasDiscriminator && payload.MatchesDiscriminator(x.Discriminator));
                await CommissionWithCodeAsync(code, bleEntry);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        private async Task CommissionWithCodeAsync(string code, DataPoolDevices.MatterListEntry? bleEntry)
        {
            try
            {
                if (!MatterSetupPayload.TryParse(code, out _))
                {
                    Toast.MakeText(_context, Str(Resource.String.MatterInvalidCode), ToastLength.Long)?.Show();
                    return;
                }

                if (bleEntry is not null && !await EnsureWifiCredentialsAsync())
                    return;

                if (_connectButton is not null) _connectButton.Enabled = false;
                if (_spinner is not null) _spinner.Visibility = ViewStates.Visible;
                if (_infoText is not null) { _infoText.Text = Str(Resource.String.MatterConnecting); _infoText.Visibility = ViewStates.Visible; }

                var device = bleEntry?.BleAddress is not null
                    ? await DataPoolDevices.CommissionMatterBleDeviceAsync(code, bleEntry.BleAddress)
                    : await DataPoolDevices.CommissionMatterDeviceAsync(code);

                if (_spinner is not null) _spinner.Visibility = ViewStates.Gone;
                var dialogs = new Dialogs(_context);
                if (device is null)
                {
                    await dialogs.MessageBox(Str(Resource.String.MatterCommissionFailed), DataPoolDevices.LastMatterCommissionError, Str(Resource.String.OK));
                    if (_connectButton is not null) _connectButton.Enabled = true;
                    _infoText.Text = Str(Resource.String.MatterDevicesFound);
                }
                else
                {
                    DevicesFound?.Invoke(this, EventArgs.Empty);
                    await dialogs.MessageBox(Str(Resource.String.MatterListTitle), Str(Resource.String.MatterCommissionOk, device.Label), Str(Resource.String.OK));
                    _dialog?.Dismiss();
                }
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                if (_spinner is not null) _spinner.Visibility = ViewStates.Gone;
                if (_connectButton is not null) _connectButton.Enabled = true;
            }
        }

        /// <summary>Liefert das Passwort des aktuellen WLANs aus dem SecureStorage oder fragt es einmalig ab und speichert es verschlüsselt.</summary>
        private async Task<bool> EnsureWifiCredentialsAsync()
        {
            string? ssid = global::Launcher21.Helpers.WifiHelper.GetCurrentSSID();
            if (string.IsNullOrEmpty(ssid))
            {
                Toast.MakeText(_context, Str(Resource.String.MatterNoWifi), ToastLength.Long)?.Show();
                return false;
            }

            var saved = DataPoolDevices.SessionWifiCredentials;
            if (saved is not null && string.Equals(saved.Ssid, ssid, StringComparison.Ordinal))
                return true;

            var stored = await DataPoolDevices.LoadMatterWifiCredentialsAsync(ssid);
            if (stored is not null)
            {
                DataPoolDevices.SessionWifiCredentials = stored;
                return true;
            }

            string? password = await new Dialogs(_context).InputBox(Str(Resource.String.MatterWifiTitle), Str(Resource.String.MatterWifiMessage, ssid), string.Empty, Str(Resource.String.OK), Str(Resource.String.Cancel), Str(Resource.String.MatterWifiPassword), modal: true);
            if (string.IsNullOrEmpty(password))
                return false;

            bool validLength = password.Length is >= 8 and <= 63 || password.Length == 64 && password.All(Uri.IsHexDigit);
            if (!validLength)
            {
                Toast.MakeText(_context, Str(Resource.String.MatterWifiInvalid), ToastLength.Long)?.Show();
                return false;
            }

            DataPoolDevices.SessionWifiCredentials = new MatterWifiCredentials(ssid, password);
            await DataPoolDevices.SaveMatterWifiCredentialsAsync(DataPoolDevices.SessionWifiCredentials);
            return true;
        }

        /// <summary>Zeigt den Code-Dialog (mit Hinweis, ob Gerät schon bei einer anderen App angemeldet ist, und QR-Scan).</summary>
        private Task<string?> AskCodeAsync(DataPoolDevices.MatterListEntry entry)
        {
            var tcs = new TaskCompletionSource<string?>();

            var codeDialog = new Android.App.Dialog(_context);
            codeDialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
            codeDialog.SetCancelable(false);

            var root = new LinearLayout(_context) { Orientation = Orientation.Vertical };
            var titleView = new TextView(_context) { Text = Str(Resource.String.MatterEnterCodeTitle), Gravity = GravityFlags.CenterVertical };
            titleView.SetPadding(Dp(15), Dp(12), Dp(15), Dp(12));
            titleView.SetTextColor(Color.White);
            if (AppLayout.AppStyle is not null)
                titleView.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
            root.AddView(titleView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var layout = new LinearLayout(_context) { Orientation = Orientation.Vertical };
            layout.SetPadding(Dp(15), Dp(10), Dp(15), Dp(10));
            root.AddView(layout, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            string hint = entry.Kind == DataPoolDevices.MatterListKind.PairedOther
                ? Str(Resource.String.MatterOtherAppHint) + "\n\n" + Str(Resource.String.MatterNewDeviceHint)
                : Str(Resource.String.MatterNewDeviceHint);
            layout.AddView(new TextView(_context) { Text = hint });

            var input = new EditText(_context) { Hint = "MT:… / 1234-567-8901", InputType = Android.Text.InputTypes.ClassText };
            layout.AddView(input, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var scan = new Google.Android.Material.Button.MaterialButton(_context) { Text = Str(Resource.String.MatterScanQr) };
            scan.Click += async (_, _) =>
            {
                string? scanned = await ScanQrAsync();
                if (!string.IsNullOrEmpty(scanned))
                    input.Text = scanned;
            };
            layout.AddView(scan, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var buttons = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
            var cancelButton = new Google.Android.Material.Button.MaterialButton(_context) { Text = Str(Resource.String.Cancel) };
            cancelButton.Click += (_, _) => { tcs.TrySetResult(null); codeDialog.Dismiss(); };
            var okButton = new Google.Android.Material.Button.MaterialButton(_context) { Text = Str(Resource.String.MatterConnect) };
            okButton.Click += (_, _) => { tcs.TrySetResult(input.Text); codeDialog.Dismiss(); };
            buttons.AddView(cancelButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            buttons.AddView(okButton, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            layout.AddView(buttons, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            codeDialog.SetContentView(root);
            DialogMinimizer.Attach(codeDialog, titleView);
            AppLayout.SetPopUpLayout(codeDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.SmallSquare : PopUpDialogSize.Small);
            codeDialog.CancelEvent += (_, _) => tcs.TrySetResult(null);
            codeDialog.DismissEvent += (_, _) => tcs.TrySetResult(null);
            codeDialog.Show();
            AppLayout.AppLayoutApply(root);
            return tcs.Task;
        }

        private sealed class CancelListener : Java.Lang.Object, IDialogInterfaceOnCancelListener
        {
            private readonly Action _onCancel;
            public CancelListener(Action onCancel) => _onCancel = onCancel;
            public void OnCancel(IDialogInterface? dialog) => _onCancel();
        }

        private async Task<string?> ScanQrAsync()
        {
            try
            {
                return await Helpers.QrScanDialog.ScanAsync(_context, Str(Resource.String.MatterScanQr), Str(Resource.String.Cancel));
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
            }
            Toast.MakeText(_context, Str(Resource.String.MatterScanUnavailable), ToastLength.Long)?.Show();
            return null;
        }

        private void OnDismiss(object? sender, EventArgs e)
        {
            try
            {
                _cts?.Cancel();
                _cts?.Dispose();
                _cts = null;
                MatterBleTransport.ReleasePrepared();
                DataPoolDevices.ResumePolling();
                Closed?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }
    }
}
