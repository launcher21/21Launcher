using Android.Content;
using Android.Views;
using Android.Widget;
using AndroidX.ConstraintLayout.Widget;
using Launcher21.Helpers;
using Launcher21.Models;
using Launcher21.Models.Devices;
using Launcher21.Models.Devices.Matter;
using System;
using System.Threading;
using System.Threading.Tasks;
using static Launcher21.AppDimension;

namespace Launcher21.Settings
{
    public class DeviceDiscoveryDialog
    {
        public event EventHandler? Closed;
        public event EventHandler? DevicesFound;

        private readonly Context _context;
        private Android.App.Dialog? _dialog;
        private CancellationTokenSource? _discoveryCts;

        private CheckBox? _checkBoxWLED;
        private CheckBox? _checkBoxShelly;
        private CheckBox? _checkBoxPhilipsHue;
        private CheckBox? _checkBoxGovee;
        private CheckBox? _checkBoxWiz;
        private CheckBox? _checkBoxSolarman;
        private Button? _buttonMatter;
        private Button? _buttonHomeAssistant;
        private Google.Android.Material.Tabs.TabLayout? _tabLayout;
        private View? _localContent;
        private View? _cloudContent;
        private CheckBox? _checkBoxEndlessDiscovery;
        private Button? _buttonStartSearch;
        private Button? _buttonManualIP;
        private readonly HashSet<LinearLayout> _serviceInfoRows = new();
        private LinearLayout? _loadingView;
        private TextView? _statusText;
        private ProgressBar? _progressBarHorizontal;
        private ProgressBar? _progressBarSpinner;
        private bool _isSearching;
        private bool _isEndlessMode;
        private int _devicesFoundCount;

        public DeviceDiscoveryDialog(Context context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public void ShowDialog()
        {
            try
            {
                // ? NEW: Pause polling while dialog is open
                DataPoolDevices.PausePolling();
                
                _dialog = new Android.App.Dialog(_context);
                _dialog.SetContentView(Resource.Layout.DevicesDiscoveryDialog);
                DialogMinimizer.Attach(_dialog, _dialog.FindViewById(Resource.Id.constraintLayoutDeviceDiscoveryHeader));
                AppLayout.SetPopUpLayout(_dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
                _dialog.DismissEvent += OnDialogDismiss;
                _dialog.Show();

                InitializeControls();
                WireUpEvents();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitializeControls()
        {
            if (_dialog is null) return;

            try
            {
                var layout = _dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainDeviceDiscovery);
                if (layout is not null)
                    AppLayout.AppLayoutApply(layout);

                var header = _dialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutDeviceDiscoveryHeader);
                if (header is not null && AppLayout.AppStyle is not null)
                    header.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);

                _checkBoxWLED = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxSearchWLED);
                _checkBoxShelly = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxSearchShelly);
                _checkBoxPhilipsHue = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxSearchPhilipsHue);
                _checkBoxGovee = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxSearchGovee);
                _checkBoxWiz = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxSearchWiz);
                _checkBoxSolarman = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxSearchSolarman);
                _buttonMatter = _dialog.FindViewById<Button>(Resource.Id.buttonMatterDevices);
                if (_buttonMatter is not null)
                {
                    if (_buttonMatter.LayoutParameters is ViewGroup.MarginLayoutParams matterParams)
                    {
                        matterParams.TopMargin = (int)(24 * _dialog.Context!.Resources!.DisplayMetrics!.Density);
                        _buttonMatter.LayoutParameters = matterParams;
                    }
                }
                _buttonHomeAssistant = _dialog.FindViewById<Button>(Resource.Id.buttonHomeAssistantConnect);
                InitializeTabs();
                _checkBoxEndlessDiscovery = _dialog.FindViewById<CheckBox>(Resource.Id.checkBoxEndlessDiscovery);
                _buttonStartSearch = _dialog.FindViewById<Button>(Resource.Id.buttonStartSearch);
                _buttonManualIP = _dialog.FindViewById<Button>(Resource.Id.buttonManualIP);
                _loadingView = _dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutDeviceDiscoveryLoading);
                _statusText = _dialog.FindViewById<TextView>(Resource.Id.textViewDiscoveryStatus);
                _progressBarHorizontal = _dialog.FindViewById<ProgressBar>(Resource.Id.progressBarDeviceDiscoveryHorizontal);
                _progressBarSpinner = _dialog.FindViewById<ProgressBar>(Resource.Id.progressBarDeviceDiscovery);

                // Set initial state
                if (_loadingView is not null)
                {
                    _loadingView.Visibility = ViewStates.Gone;
                }
                
                if (_statusText is not null)
                {
                    _statusText.Visibility = ViewStates.Gone;
                }
                
                if (_progressBarHorizontal is not null)
                {
                    _progressBarHorizontal.Visibility = ViewStates.Gone;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void WireUpEvents()
        {
            if (_dialog is null) return;

            try
            {
                var closeButton = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDeviceDiscoveryClose);
                if (closeButton is not null)
                {
                    closeButton.Click += (s, e) =>
                    {
                        if (_isSearching)
                        {
                            StopDiscovery();
                        }
                        _dialog?.Dismiss();
                    };
                }

                if (_buttonStartSearch is not null)
                {
                    _buttonStartSearch.Click += OnStartSearchClick;
                }

                if (_buttonMatter is not null)
                {
                    _buttonMatter.Click += OnMatterClick;
                }

                if (_buttonHomeAssistant is not null)
                {
                    _buttonHomeAssistant.Click += OnHomeAssistantClick;
                }

                var buttonShellyCloud = _dialog.FindViewById<Button>(Resource.Id.buttonShellyCloudConnect);
                if (buttonShellyCloud is not null)
                {
                    buttonShellyCloud.Click += OnShellyCloudClick;
                }

                var buttonHueCloud = _dialog.FindViewById<Button>(Resource.Id.buttonHueCloudConnect);
                if (buttonHueCloud is not null)
                {
                    buttonHueCloud.Visibility = DevicesDataHueCloud.IsConfigured ? ViewStates.Visible : ViewStates.Gone;
                    buttonHueCloud.Click += OnHueCloudClick;
                }

                var buttonHaCloud = _dialog.FindViewById<Button>(Resource.Id.buttonHomeAssistantCloudConnect);
                if (buttonHaCloud is not null)
                {
                    buttonHaCloud.Click += OnHomeAssistantCloudClick;
                }

                foreach (var (buttonId, source) in new[]
                {
                    (Resource.Id.buttonGoveeCloudConnect, DeviceSourceType.GoveeCloud),
                    (Resource.Id.buttonSwitchBotConnect, DeviceSourceType.SwitchBot),
                    (Resource.Id.buttonTadoConnect, DeviceSourceType.Tado)
                })
                {
                    var button = _dialog.FindViewById<Button>(buttonId);
                    if (button is not null) button.Click += (s, e) => OnCloudClick(source);
                }

                // Manual IP button
                var buttonManualIP = _dialog.FindViewById<Button>(Resource.Id.buttonManualIP);                if (buttonManualIP is not null)
                {
                    buttonManualIP.Click += OnManualIPClick;
                }

                // Wire up info buttons
                var infoEndless = _dialog.FindViewById<ImageButton>(Resource.Id.imageButtonInfoEndless);
                if (infoEndless is not null)
                {
                    infoEndless.Click += async (s, e) =>
                    {
                        try
                        {
                            await new Dialogs(_context).MessageBox(
                                _context.Resources?.GetString(Resource.String.DeviceDiscoveryEndlessInfoTitle) ?? "Endlos-Suche",
                                _context.Resources?.GetString(Resource.String.DeviceDiscoveryEndlessInfo) ?? string.Empty,
                                _context.Resources?.GetString(Resource.String.OK) ?? "OK");
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    };
                }

                foreach (var (infoId, titleRes, textRes, url) in new[]
                {
                    (Resource.Id.imageButtonInfoWLED, Resource.String.DeviceDiscoverySearchWLED, Resource.String.ServiceInfoWled, "https://kno.wled.ge/"),
                    (Resource.Id.imageButtonInfoShelly, Resource.String.DeviceDiscoverySearchShelly, Resource.String.ServiceInfoShelly, "https://www.shelly.com/"),
                    (Resource.Id.imageButtonInfoGovee, Resource.String.DeviceDiscoverySearchGovee, Resource.String.ServiceInfoGovee, "https://www.govee.com"),
                    (Resource.Id.imageButtonInfoWiz, Resource.String.DeviceDiscoverySearchWiz, Resource.String.ServiceInfoWiz, "https://www.wizconnected.com"),
                    (Resource.Id.imageButtonInfoSolarman, Resource.String.DeviceDiscoverySearchSolarman, Resource.String.ServiceInfoSolarman, "https://www.solarmanpv.com"),
                    (Resource.Id.imageButtonInfoPhilipsHue, Resource.String.DeviceDiscoverySearchPhilipsHue, Resource.String.ServiceInfoHue, "https://www.philips-hue.com")
                })
                {
                    var info = _dialog.FindViewById<ImageButton>(infoId);
                    if (info is not null) info.Click += (s, e) => ShowServiceInfo(titleRes, textRes, url);
                }

                foreach (var (buttonId, textRes, url) in new[]
                {
                    (Resource.Id.buttonManualIP, Resource.String.ServiceInfoManualIp, (string?)null),
                    (Resource.Id.buttonMatterDevices, Resource.String.ServiceInfoMatter, "https://csa-iot.org/all-solutions/matter/"),
                    (Resource.Id.buttonHomeAssistantConnect, Resource.String.ServiceInfoHomeAssistant, "https://www.home-assistant.io"),
                    (Resource.Id.buttonShellyCloudConnect, Resource.String.ServiceInfoShellyCloud, "https://control.shelly.cloud"),
                    (Resource.Id.buttonHueCloudConnect, Resource.String.ServiceInfoHueCloud, "https://account.meethue.com/apps"),
                    (Resource.Id.buttonHomeAssistantCloudConnect, Resource.String.ServiceInfoHomeAssistant, "https://www.nabucasa.com"),
                    (Resource.Id.buttonGoveeCloudConnect, Resource.String.ServiceInfoGoveeCloud, "https://developer.govee.com"),
                    (Resource.Id.buttonSwitchBotConnect, Resource.String.ServiceInfoSwitchBot, "https://www.switch-bot.com"),
                    (Resource.Id.buttonTadoConnect, Resource.String.ServiceInfoTado, "https://www.tado.com")
                })
                {
                    if (_dialog.FindViewById<Button>(buttonId) is { } button)
                        AddInfoButton(button, textRes, url);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Places an info icon to the right of a service button (same look as the checkbox rows).</summary>
        private void AddInfoButton(Button button, int textRes, string? url)
        {
            if (button.Parent is not ViewGroup parent) return;
            int index = parent.IndexOfChild(button);
            var buttonParams = button.LayoutParameters as ViewGroup.MarginLayoutParams;
            parent.RemoveView(button);

            var row = new LinearLayout(_context) { Orientation = Android.Widget.Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            var rowParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            if (buttonParams is not null)
                rowParams.SetMargins(buttonParams.LeftMargin, buttonParams.TopMargin, buttonParams.RightMargin, buttonParams.BottomMargin);
            parent.AddView(row, index, rowParams);
            _serviceInfoRows.Add(row);
            row.AddView(button, new LinearLayout.LayoutParams(0, buttonParams?.Height ?? ViewGroup.LayoutParams.WrapContent, 1f));

            float density = _context.Resources?.DisplayMetrics?.Density ?? 1f;
            int size = (int)(32 * density);
            var info = new ImageButton(_context) { ContentDescription = button.Text, Tag = "ColorForeground" };
            info.SetImageResource(Resource.Drawable.FABInfo);
            info.SetPadding((int)(4 * density), (int)(4 * density), (int)(4 * density), (int)(4 * density));
            info.SetScaleType(ImageView.ScaleType.FitCenter);
            info.SetBackgroundColor(Android.Graphics.Color.Transparent);
            if (AppLayout.AppStyle is not null)
                info.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
            var infoParams = new LinearLayout.LayoutParams(size, size) { LeftMargin = (int)(4 * density) };
            row.AddView(info, infoParams);

            string title = button.Text ?? string.Empty;
            info.Click += (s, e) => ShowServiceInfo(title, textRes, url);
        }

        private void ShowServiceInfo(int titleRes, int textRes, string? url) =>
            ShowServiceInfo(_context.Resources?.GetString(titleRes) ?? string.Empty, textRes, url);

        private async void ShowServiceInfo(string title, int textRes, string? url)
        {
            try
            {
                string ok = _context.Resources?.GetString(Resource.String.OK) ?? "OK";
                string linkLabel = _context.Resources?.GetString(Resource.String.ServiceInfoMoreLink) ?? string.Empty;
                string text = _context.Resources?.GetString(textRes) ?? string.Empty;
                if (url is not null) text += "\n\n" + url;
                string? result = await new Dialogs(_context).QuestionBox(title, text, ok, url is null ? null : linkLabel);
                if (url is not null && result == linkLabel) OpenLink(url);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OpenLink(string url)
        {
            try
            {
                var uri = Android.Net.Uri.Parse(url);
                var intent = new Intent(Intent.ActionView, uri);
                _context.StartActivity(intent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnStartSearchClick(object? sender, EventArgs e)
        {
            if (_isSearching)
            {
                StopDiscovery();
                return;
            }

            bool searchWLED = _checkBoxWLED?.Checked ?? false;
            bool searchShelly = _checkBoxShelly?.Checked ?? false;
            bool searchPhilipsHue = _checkBoxPhilipsHue?.Checked ?? false;
            _isEndlessMode = _checkBoxEndlessDiscovery?.Checked ?? false;

            if (!searchWLED && !searchShelly && !searchPhilipsHue && !(_checkBoxGovee?.Checked ?? false) && !(_checkBoxWiz?.Checked ?? false) && !(_checkBoxSolarman?.Checked ?? false))
            {
                Toast.MakeText(_context, _context.Resources?.GetString(Resource.String.SelectAtLeastOneDeviceType) ?? "Please select at least one device type", ToastLength.Short)?.Show();
                return;
            }

            bool searchGovee = _checkBoxGovee?.Checked ?? false;

            if (searchPhilipsHue || searchGovee)
            {
                var dialogs = new Dialogs(_context);
                var messages = new List<string>();
                if (searchPhilipsHue)
                    messages.Add(_context.Resources?.GetString(Resource.String.HueBridgeLinkHint)
                        ?? "Wenn die zu verbindende Hue Bridge noch nicht verbunden wurde, drücke bitte jetzt den Link-Button auf der Hue Bridge.");
                if (searchGovee)
                    messages.Add(_context.Resources?.GetString(Resource.String.GoveeLanHint)
                        ?? "Für Govee WLAN-Geräte muss am Gerät die LAN-Steuerung aktiviert sein.");

                string title = searchPhilipsHue && searchGovee ? "Philips Hue / Govee" : searchPhilipsHue ? "Philips Hue" : "Govee";
                string continueLabel = _context.Resources?.GetString(Resource.String.OK) ?? "OK";

                string? result = await dialogs.MessageBox(title, string.Join("\n\n", messages), continueLabel);
                if (result is null)
                    return;
            }

            StartDiscovery(searchWLED, searchShelly, searchPhilipsHue);
        }

        private void OnMatterClick(object? sender, EventArgs e)
        {
            try
            {
                var matterDialog = new MatterDevicesDialog(_context);
                matterDialog.DevicesFound += (s, a) => DevicesFound?.Invoke(this, EventArgs.Empty);
                _dialog?.Dismiss();
                matterDialog.ShowDialog();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitializeTabs()
        {
            if (_dialog is null) return;

            _tabLayout = _dialog.FindViewById<Google.Android.Material.Tabs.TabLayout>(Resource.Id.tabLayoutDeviceDiscovery);
            _localContent = _dialog.FindViewById(Resource.Id.linearLayoutDeviceDiscoveryLocal);
            _cloudContent = _dialog.FindViewById(Resource.Id.linearLayoutDeviceDiscoveryCloud);
            if (_tabLayout is null) return;

            if (AppLayout.AppStyle is not null)
                _tabLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);

            foreach (int titleRes in new[] { Resource.String.DeviceDiscoveryTabLocal, Resource.String.DeviceDiscoveryTabCloud })
            {
                var tab = _tabLayout.NewTab();
                tab.SetCustomView(Resource.Layout.TabItem);
                tab.SetText(_context.GetString(titleRes));
                if (tab.View is ViewGroup viewGroup)
                    AppLayout.SetTabItemsStyle(viewGroup);
                _tabLayout.AddTab(tab);
            }
            SettingsMain.ApplySettingsTabBorders(_tabLayout, _context);

            _tabLayout.TabSelected += (_, args) =>
            {
                if (args.Tab is null) return;
                bool local = args.Tab.Position == 0;
                if (_localContent is not null) _localContent.Visibility = local ? ViewStates.Visible : ViewStates.Gone;
                if (_cloudContent is not null) _cloudContent.Visibility = local ? ViewStates.Gone : ViewStates.Visible;
            };
        }

        private void OnShellyCloudClick(object? sender, EventArgs e)
        {
            try
            {
                if (_isSearching) return;
                var scDialog = new ShellyCloudConnectDialog(_context);
                scDialog.DevicesFound += (s, a) => DevicesFound?.Invoke(this, EventArgs.Empty);
                _dialog?.Dismiss();
                _ = scDialog.ShowAsync();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnHueCloudClick(object? sender, EventArgs e)
        {
            try
            {
                if (_isSearching) return;
                _dialog?.Dismiss();
                _ = HueCloudImportAsync();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Lets the user choose one of the linked Hue bridges (one cloud connection per bridge) or link another one.</summary>
        private async Task HueCloudImportAsync()
        {
            try
            {
                var connections = DevicesDataHueCloud.GetConnections();
                string? connectionId = null;
                if (connections.Count > 0)
                {
                    string addNew = _context.GetString(Resource.String.ConnectionAdd);
                    var names = connections.Select(DevicesDataHueCloud.GetDisplayName).Append(addNew).ToArray();
                    string? choice = await new Dialogs(_context).SelectionBox(_context.GetString(Resource.String.ConnectionAddHueCloud), _context.GetString(Resource.String.Cancel), names);
                    if (choice is null || choice == _context.GetString(Resource.String.Cancel)) return;
                    int index = Array.IndexOf(names, choice);
                    if (index >= 0 && index < connections.Count) connectionId = connections[index];
                }
                if (connectionId is null)
                {
                    // Login imports the devices of the newly linked bridge itself
                    if (await ConnectionManagement.ConnectHueCloudAsync(_context) is not null) DevicesFound?.Invoke(this, EventArgs.Empty);
                    return;
                }
                if (await ConnectionManagement.ImportHueCloudAsync(_context, connectionId)) DevicesFound?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnCloudClick(DeviceSourceType source)
        {
            try
            {
                if (_isSearching) return;
                var cloudDialog = new CloudConnectDialog(_context);
                cloudDialog.DevicesFound += (s, a) => DevicesFound?.Invoke(this, EventArgs.Empty);
                _dialog?.Dismiss();
                _ = cloudDialog.ShowAsync(source);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnHomeAssistantCloudClick(object? sender, EventArgs e)
        {
            try
            {
                if (_isSearching) return;
                var haDialog = new HomeAssistantConnectDialog(_context);
                haDialog.DevicesFound += (s, a) => DevicesFound?.Invoke(this, EventArgs.Empty);
                _dialog?.Dismiss();
                // No local mDNS search: external URL (e.g. Nabu Casa) is entered manually
                _ = haDialog.ShowAsync([]);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnHomeAssistantClick(object? sender, EventArgs e)
        {
            try
            {
                if (_isSearching) return;
                _isSearching = true;
                if (_buttonStartSearch is not null) _buttonStartSearch.Enabled = false;
                if (_buttonManualIP is not null) _buttonManualIP.Visibility = ViewStates.Gone;
                if (_buttonMatter is not null) _buttonMatter.Visibility = ViewStates.Gone;
                if (_buttonHomeAssistant is not null) _buttonHomeAssistant.Visibility = ViewStates.Gone;
                SetInfoButtonsVisibility(ViewStates.Gone);
                if (_loadingView is not null) _loadingView.Visibility = ViewStates.Visible;
                if (_statusText is not null)
                {
                    _statusText.Visibility = ViewStates.Visible;
                    _statusText.Text = _context.Resources?.GetString(Resource.String.HaSearching) ?? string.Empty;
                }
                if (_progressBarSpinner is not null) _progressBarSpinner.Visibility = ViewStates.Visible;
                if (_progressBarHorizontal is not null) _progressBarHorizontal.Visibility = ViewStates.Gone;

                List<HomeAssistantInstance> found = [];
                try
                {
                    found = await Task.Run(() => HomeAssistantClient.DiscoverAsync(TimeSpan.FromSeconds(4), CancellationToken.None));
                }
                catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }

                _isSearching = false;
                if (_dialog is null || !_dialog.IsOpen()) return;

                var haDialog = new HomeAssistantConnectDialog(_context);
                haDialog.DevicesFound += (s, a) => DevicesFound?.Invoke(this, EventArgs.Empty);
                _dialog.Dismiss();
                _ = haDialog.ShowAsync(found);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void StartDiscovery(bool searchWLED, bool searchShelly, bool searchPhilipsHue)
        {
            try
            {
                _isSearching = true;
                _devicesFoundCount = 0;

                // Update UI
                if (_buttonStartSearch is not null)
                {
                    _buttonStartSearch.Text = _context.Resources?.GetString(Resource.String.Stop) ?? "Stop";
                }

                if (_checkBoxWLED is not null)
                {
                    _checkBoxWLED.Enabled = false;
                }

                if (_checkBoxShelly is not null)
                {
                    _checkBoxShelly.Enabled = false;
                }
                
                if (_checkBoxPhilipsHue is not null)
                {
                    _checkBoxPhilipsHue.Enabled = false;
                }

                if (_checkBoxGovee is not null)
                {
                    _checkBoxGovee.Enabled = false;
                }

                if (_checkBoxWiz is not null)
                {
                    _checkBoxWiz.Enabled = false;
                }

                if (_checkBoxSolarman is not null)
                {
                    _checkBoxSolarman.Enabled = false;
                }
                
                if (_checkBoxEndlessDiscovery is not null)
                {
                    _checkBoxEndlessDiscovery.Enabled = false;
                }
                
                if (_buttonManualIP is not null)
                {
                    _buttonManualIP.Visibility = ViewStates.Gone;
                }

                if (_buttonMatter is not null)
                {
                    _buttonMatter.Visibility = ViewStates.Gone;
                }

                if (_buttonHomeAssistant is not null)
                {
                    _buttonHomeAssistant.Visibility = ViewStates.Gone;
                }

                SetInfoButtonsVisibility(ViewStates.Gone);

                if (_loadingView is not null)
                {
                    _loadingView.Visibility = ViewStates.Visible;
                }
                
                if (_statusText is not null)
                {
                    _statusText.Visibility = ViewStates.Visible;
                }
                
                // Show appropriate progress bar based on mode
                SetProgressBarMode(_isEndlessMode);

                // Start discovery in background
                DataPoolDevices.BeginDiscoverySession();
                UpdateSearchingStatus();
                _discoveryCts = new CancellationTokenSource();
                var token = _discoveryCts.Token;

                if (_isEndlessMode)
                {
                    StartEndlessDiscovery(searchWLED, searchShelly, searchPhilipsHue, token);
                }
                else
                {
                    StartNormalDiscovery(searchWLED, searchShelly, searchPhilipsHue, token);
                }
            }
            catch (Exception)
            {
                ResetUI();
            }
        }
        
        private void SetProgressBarMode(bool isEndlessMode)
        {
            if (_context is Android.App.Activity activity)
            {
                activity.RunOnUiThread(() =>
                {
                    if (isEndlessMode)
                    {
                        // Show spinner for endless mode
                        if (_progressBarSpinner is not null) _progressBarSpinner.Visibility = ViewStates.Visible;
                        if (_progressBarHorizontal is not null) _progressBarHorizontal.Visibility = ViewStates.Gone;
                    }
                    else
                    {
                        // Show horizontal progress bar for normal mode
                        if (_progressBarSpinner is not null) _progressBarSpinner.Visibility = ViewStates.Gone;
                        if (_progressBarHorizontal is not null)
                        {
                            _progressBarHorizontal.Visibility = ViewStates.Visible;
                            _progressBarHorizontal.Progress = 0;
                        }
                    }
                });
            }
        }
        
        private void StartEndlessDiscovery(bool searchWLED, bool searchShelly, bool searchPhilipsHue, CancellationToken token)
        {
            TaskTracker.RunAsync(async () =>
            {
                try
                {
                    DiscoveryTarget target = GetDiscoveryTarget(searchWLED, searchShelly, searchPhilipsHue);

                    // Status is refreshed every second (devices are recorded while the discovery is running)
                    _ = Task.Run(async () =>
                    {
                        while (!token.IsCancellationRequested)
                        {
                            UpdateSearchingStatus();
                            await Task.Delay(1000, token);
                        }
                    }, token);

                    while (!token.IsCancellationRequested)
                    {
                        await DataPoolDevices.DiscoverDevices(target);

                        int newCount = DataPoolDevices.GetDiscoverySessionCounts().New;
                        if (newCount > _devicesFoundCount)
                        {
                            _devicesFoundCount = newCount;
                            RaiseDevicesFound();
                        }

                        // Wait before next cycle
                        await Task.Delay(3000, token);
                    }
                }
                catch (OperationCanceledException)
                {
                    
                    string resultMessage = _devicesFoundCount > 0
                        ? string.Format(_context.Resources?.GetString(Resource.String.SearchEndedNewDevicesFound) ?? "Search ended. {0} new device(s) found.", _devicesFoundCount)
                        : _context.Resources?.GetString(Resource.String.SearchEndedNoNewDevices) ?? "Search ended. No new devices found.";
                    resultMessage += KnownDevicesSuffix();

                    UpdateStatus(resultMessage);
                }
                catch (Exception ex)
                {
                    UpdateStatus(Str(Resource.String.DiscoveryError, ex.Message));
                }
                finally
                {
                    ResetUI();
                    CloseIfDevicesFound();
                }
            }, "DeviceDiscoveryEndless");
        }
        
        private string KnownDevicesSuffix()
        {
            var (found, newCount) = DataPoolDevices.GetDiscoverySessionCounts();
            int known = Math.Max(0, found - newCount);
            return known > 0 ? "\n" + Str(Resource.String.DiscoveryKnownDevicesFound, known) : string.Empty;
        }

        private void StartNormalDiscovery(bool searchWLED, bool searchShelly, bool searchPhilipsHue, CancellationToken token)
        {
            TaskTracker.RunAsync(async () =>
            {
                try
                {
                    DiscoveryTarget target = GetDiscoveryTarget(searchWLED, searchShelly, searchPhilipsHue);

                    // Show progress message
                    UpdateSearchingStatus(0);

                    
                    const int totalDurationSeconds = 35;
                    
                    // Create separate CancellationTokenSource for progress updates
                    var progressCts = new CancellationTokenSource();
                    var progressToken = progressCts.Token;
                    
                    // Progress update task with percentage
                    var progressTask = Task.Run(async () =>
                    {
                        int elapsed = 0;
                        while (!progressToken.IsCancellationRequested && elapsed < totalDurationSeconds)
                        {
                            await Task.Delay(1000, progressToken);
                            elapsed++;
                            
                            int percentage = (int)((elapsed / (float)totalDurationSeconds) * 100);
                            percentage = Math.Min(percentage, 99); // Never show 100% during search
                            
                            UpdateSearchingStatus(percentage);
                            UpdateProgressBar(percentage);
                        }
                    }, progressToken);
                    
                    await DataPoolDevices.DiscoverDevices(target);
                    
                    // Stop progress task FIRST
                    progressCts.Cancel();
                    
                    // Wait a moment to ensure progress task stops
                    try
                    {
                        await Task.WhenAny(progressTask, Task.Delay(500));
                    }
                    catch { /* Ignore */ }
                    
                    // Set to 100%
                    UpdateProgressBar(100);
                    
                    int deviceCountAfter = DataPoolDevices.DeviceCount;
                    int newDevicesFound = DataPoolDevices.GetDiscoverySessionCounts().New;


                    if (!token.IsCancellationRequested)
                    {
                        
                        // Show result message - simple count only
                        string resultMessage;
                        if (newDevicesFound > 0)
                        {
                            resultMessage = string.Format(_context.Resources?.GetString(Resource.String.NewDevicesFound) ?? "{0} new devices found.", newDevicesFound);
                        }
                        else if (deviceCountAfter > 0)
                        {
                            resultMessage = string.Format(_context.Resources?.GetString(Resource.String.NoNewDevicesFoundExisting) ?? "No new devices found.\n({0} device(s) already configured)", deviceCountAfter);
                        }
                        else
                        {
                            resultMessage = _context.Resources?.GetString(Resource.String.NoDevicesInNetwork) ?? "No devices found in network.";
                        }
                        resultMessage += KnownDevicesSuffix();

                        UpdateStatus(resultMessage);
                        
                        // Notify that devices were found (if any)
                        if (newDevicesFound > 0)
                        {
                            RaiseDevicesFound();
                        }
                        
                        // Don't close dialog automatically - let user close it
                    }
                    
                    // Clean up progress CTS
                    progressCts.Dispose();
                }
                catch (OperationCanceledException)
                {
                    UpdateStatus(Str(Resource.String.DiscoveryCancelled));
                }
                catch (Exception ex)
                {
                    UpdateStatus(Str(Resource.String.DiscoveryError, ex.Message));
                }
                finally
                {
                    ResetUI();
                    CloseIfDevicesFound();
                }
            }, "DeviceDiscovery");
        }

        /// <summary>Closes the dialog after a search with results; OnDialogDismiss then shows the assignment list.</summary>
        private void CloseIfDevicesFound()
        {
            if (!DataPoolDevices.HasDiscoveryCandidates()) return;
            if (_context is Android.App.Activity activity)
            {
                activity.RunOnUiThread(() =>
                {
                    try { if (_dialog?.IsOpen() == true) _dialog.Dismiss(); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }
        
        private DiscoveryTarget GetDiscoveryTarget(bool searchWLED, bool searchShelly, bool searchPhilipsHue)
        {
            bool searchGovee = _checkBoxGovee?.Checked ?? false;
            bool searchWiz = _checkBoxWiz?.Checked ?? false;
            bool searchSolarman = _checkBoxSolarman?.Checked ?? false;
            bool othersSelected = searchWLED || searchShelly || searchPhilipsHue;
            if (searchSolarman && !searchGovee && !searchWiz && !othersSelected)
            {
                return DiscoveryTarget.Solarman;
            }
            if (searchSolarman)
            {
                return DiscoveryTarget.All;
            }
            if (searchGovee && !searchWiz && !othersSelected)
            {
                return DiscoveryTarget.Govee;
            }
            if (searchWiz && !searchGovee && !othersSelected)
            {
                return DiscoveryTarget.Wiz;
            }
            if (searchGovee || searchWiz)
            {
                return DiscoveryTarget.All;
            }
            if (searchWLED && !searchShelly && !searchPhilipsHue)
            {
                return DiscoveryTarget.WLED;
            }
            else if (searchShelly && !searchWLED && !searchPhilipsHue)
            {
                return DiscoveryTarget.Shelly;
            }
            else if (searchPhilipsHue && !searchWLED && !searchShelly)
            {
                return DiscoveryTarget.PhilipsHue;
            }
            return DiscoveryTarget.All;
        }
        
        private void RaiseDevicesFound()
        {
            try
            {
                DevicesFound?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private string Str(int resId, params object[] args)
        {
            string text = _context.Resources?.GetString(resId) ?? string.Empty;
            return args.Length > 0 ? string.Format(text, args) : text;
        }

        /// <summary>Shows "Suche läuft..." with the number of devices found in the running session.</summary>
        private void UpdateSearchingStatus(int? percentage = null)
        {
            try
            {
                int found = DataPoolDevices.GetDiscoverySessionCounts().New;
                string status = percentage is int p
                    ? Str(Resource.String.DiscoverySearchingProgress, p, found)
                    : Str(Resource.String.DeviceDiscoveryEndlessSearching, found);
                if (DataPoolDevices.IsBluPairingActive)
                    status += "\n\n" + Str(Resource.String.DiscoveryBluPairingHint);
                UpdateStatus(status);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void UpdateProgressBar(int percentage)
        {
            try
            {
                if (_progressBarHorizontal is null) return;

                if (_context is Android.App.Activity activity)
                {
                    activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (_progressBarHorizontal is not null)
                            {
                                _progressBarHorizontal.Progress = percentage;
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void StopDiscovery()
        {
            try
            {
                _discoveryCts?.Cancel();
                DataPoolDevices.StopDiscovery();
                UpdateStatus(Str(Resource.String.DiscoveryStopping));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void UpdateStatus(string status)
        {
            try
            {
                if (_statusText is null) return;

                if (_context is Android.App.Activity activity)
                {
                    activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (_statusText is not null)
                            {
                                _statusText.Text = status;
                                _statusText.Visibility = ViewStates.Visible;
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ResetUI()
        {
            try
            {
                _isSearching = false;
                _isEndlessMode = false;

                if (_context is Android.App.Activity activity)
                {
                    activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (_buttonStartSearch is not null)
                            {
                                _buttonStartSearch.Text = _context.Resources?.GetString(Resource.String.DeviceDiscoveryStartSearch) ?? "Start Search";
                            }

                            if (_checkBoxWLED is not null)
                            {
                                _checkBoxWLED.Enabled = true;
                            }

                            if (_checkBoxShelly is not null)
                            {
                                _checkBoxShelly.Enabled = true;
                            }
                            
                            if (_checkBoxPhilipsHue is not null)
                            {
                                _checkBoxPhilipsHue.Enabled = true;
                            }

                            if (_checkBoxGovee is not null)
                            {
                                _checkBoxGovee.Enabled = true;
                            }

                            if (_checkBoxWiz is not null)
                            {
                                _checkBoxWiz.Enabled = true;
                            }

                            if (_checkBoxSolarman is not null)
                            {
                                _checkBoxSolarman.Enabled = true;
                            }
                            
                            if (_checkBoxEndlessDiscovery is not null)
                            {
                                _checkBoxEndlessDiscovery.Enabled = true;
                            }

                            // Hide loading spinner but keep status text visible
                            if (_loadingView is not null)
                            {
                                _loadingView.Visibility = ViewStates.Gone;
                            }
                            
                            // Hide progress bar
                            if (_progressBarHorizontal is not null)
                            {
                                _progressBarHorizontal.Visibility = ViewStates.Gone;
                            }
                            
                            // Show manual IP button again
                            if (_buttonManualIP is not null)
                            {
                                _buttonManualIP.Visibility = ViewStates.Visible;
                            }

                            SetInfoButtonsVisibility(ViewStates.Visible);

                            // Status text stays visible to show result
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetInfoButtonsVisibility(ViewStates visibility)
        {
            foreach (var button in new[] { _buttonManualIP, _buttonMatter, _buttonHomeAssistant })
            {
                if (button?.Parent is LinearLayout row && _serviceInfoRows.Contains(row))
                    row.Visibility = button.Visibility;
            }
        }

        private async void OnManualIPClick(object? sender, EventArgs e)
        {
            try
            {
                // ? NEW: Use internal InputBox with hint support
                var dialogs = new Dialogs(_context);
                
                string title = _context.Resources?.GetString(Resource.String.DeviceDiscoveryManualIPTitle) ?? "Gerät manuell hinzufügen";
                string message = _context.Resources?.GetString(Resource.String.DeviceDiscoveryManualIP) ?? "Gerät manuell hinzufügen";
                string hint = _context.Resources?.GetString(Resource.String.DeviceDiscoveryManualIPHint) ?? "192.168.1.100 oder 10.10.0.*";
                string ok = _context.Resources?.GetString(Resource.String.OK) ?? "OK";
                string cancel = _context.Resources?.GetString(Resource.String.Cancel) ?? "Abbrechen";
                
                string? ipInput = await dialogs.InputBox(title, message, null, ok, cancel, hint, modal: true);
                
                if (string.IsNullOrWhiteSpace(ipInput)) return;
                
                ipInput = ipInput.Trim();
                
                // ? NEW: Check if it's an IP range/prefix pattern (contains *)
                if (ipInput.Contains('*'))
                {
                    await StartIPRangeDiscovery(ipInput);
                }
                else
                {
                    // Single IP address
                    string ipAddress = NormalizeIPAddress(ipInput);
                    await TryAddDeviceByIP(ipAddress);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Normalizes an IP address to http://.../ format
        /// </summary>
        private static string NormalizeIPAddress(string ip)
        {
            string ipAddress = ip.Trim();
            
            if (!ipAddress.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !ipAddress.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                ipAddress = "http://" + ipAddress;
            }
            
            if (!ipAddress.EndsWith("/"))
            {
                ipAddress += "/";
            }
            
            return ipAddress;
        }
        
        /// <summary>
        /// ? NEW: Start endless discovery for an IP range pattern like "192.168.1.*" or "10.10.0.*"
        /// </summary>
        private async Task StartIPRangeDiscovery(string ipPattern)
        {
            try
            {
                // Parse the pattern to get the base IP and range
                // Supports patterns like: 192.168.1.* or 10.10.0.*
                string basePattern = ipPattern.Replace("*", "");
                if (!basePattern.EndsWith("."))
                {
                    UpdateStatus(Str(Resource.String.DiscoveryInvalidIpPattern));
                    return;
                }
                
                string baseIP = basePattern.TrimEnd('.');
                
                
                // Start endless mode search
                _isSearching = true;
                _isEndlessMode = true;
                _devicesFoundCount = 0;
                
                // Update UI
                if (_context is Android.App.Activity activity)
                {
                    activity.RunOnUiThread(() =>
                    {
                        if (_buttonStartSearch is not null)
                        {
                            _buttonStartSearch.Text = _context.Resources?.GetString(Resource.String.Stop) ?? "Stop";
                        }
                        if (_buttonManualIP is not null) _buttonManualIP.Visibility = ViewStates.Gone;
                        if (_buttonMatter is not null) _buttonMatter.Visibility = ViewStates.Gone;
                        if (_buttonHomeAssistant is not null) _buttonHomeAssistant.Visibility = ViewStates.Gone;
                        SetInfoButtonsVisibility(ViewStates.Gone);
                        if (_loadingView is not null) _loadingView.Visibility = ViewStates.Visible;
                        if (_statusText is not null) _statusText.Visibility = ViewStates.Visible;
                        if (_progressBarSpinner is not null) _progressBarSpinner.Visibility = ViewStates.Visible;
                        if (_progressBarHorizontal is not null) _progressBarHorizontal.Visibility = ViewStates.Gone;
                        if (_checkBoxWLED is not null) _checkBoxWLED.Enabled = false;
                        if (_checkBoxShelly is not null) _checkBoxShelly.Enabled = false;
                        if (_checkBoxEndlessDiscovery is not null) _checkBoxEndlessDiscovery.Enabled = false;
                    });
                }
                
                _discoveryCts = new CancellationTokenSource();
                var token = _discoveryCts.Token;
                
                UpdateStatus(Str(Resource.String.DiscoveryScanRange, baseIP));
                
                await Task.Run(async () =>
                {
                    try
                    {
                        var knownDeviceIdentifiers = new HashSet<string>(DataPoolDevices.GetAllDeviceIdentifiers());
                        int cycleCount = 0;
                        
                        while (!token.IsCancellationRequested)
                        {
                            cycleCount++;
                            
                            // Scan all IPs in the range
                            var scanTasks = new List<Task<bool>>();
                            
                            for (int i = 1; i <= 254 && !token.IsCancellationRequested; i++)
                            {
                                string ipAddress = NormalizeIPAddress($"{baseIP}.{i}");
                                
                                
                                // Create scan task with timeout
                                var scanTask = Task.Run(async () =>
                                {
                                    try
                                    {
                                        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                                        cts.CancelAfter(TimeSpan.FromSeconds(5));
                                        
                                        // Try WLED first
                                        bool added = await DataPoolDevices.TryAddWLEDDeviceByIP(ipAddress, cts.Token);
                                        if (!added)
                                        {
                                            // Try Shelly
                                            added = await DataPoolDevices.TryAddShellyDeviceByIP(ipAddress, cts.Token);
                                        }
                                        return added;
                                    }
                                    catch
                                    {
                                        return false;
                                    }
                                }, token);
                                
                                scanTasks.Add(scanTask);
                                
                                // Batch processing: run max 20 concurrent connections
                                if (scanTasks.Count >= 20)
                                {
                                    await Task.WhenAll(scanTasks);
                                    scanTasks.Clear();
                                    
                                    // ? FIX: Check for new devices after each batch
                                    var currentIds = DataPoolDevices.GetAllDeviceIdentifiers();
                                    foreach (var id in currentIds)
                                    {
                                        if (!knownDeviceIdentifiers.Contains(id))
                                        {
                                            knownDeviceIdentifiers.Add(id);
                                            _devicesFoundCount++;
                                            DevicesFound?.Invoke(this, EventArgs.Empty);
                                        }
                                    }
                                    
                                    // Update status with progress and device count
                                    int progress = (int)((i / 254.0) * 100);
                                    UpdateStatus(_devicesFoundCount > 0
                                        ? Str(Resource.String.DiscoveryScanProgressWithDevices, baseIP, progress, _devicesFoundCount)
                                        : Str(Resource.String.DiscoveryScanProgress, baseIP, progress));
                                }
                            }
                            
                            // Wait for remaining tasks
                            if (scanTasks.Count > 0)
                            {
                                await Task.WhenAll(scanTasks);
                            }
                            
                            // Count new devices at end of cycle
                            var currentIdentifiers = DataPoolDevices.GetAllDeviceIdentifiers();
                            int newDevicesInThisCycle = 0;
                            
                            foreach (var id in currentIdentifiers)
                            {
                                if (!knownDeviceIdentifiers.Contains(id))
                                {
                                    knownDeviceIdentifiers.Add(id);
                                    newDevicesInThisCycle++;
                                    _devicesFoundCount++;
                                }
                            }
                            
                            if (newDevicesInThisCycle > 0)
                            {
                                DevicesFound?.Invoke(this, EventArgs.Empty);
                            }
                            
                            // ? FIX: Show device count in endless status
                            string endCycleStatus = _devicesFoundCount > 0
                                ? Str(Resource.String.DeviceDiscoveryEndlessSearching, _devicesFoundCount)
                                : Str(Resource.String.DiscoveryEndlessNextCycle);
                            UpdateStatus(endCycleStatus);
                            
                            // Wait before next cycle
                            await Task.Delay(5000, token);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        
                        string resultMessage = _devicesFoundCount > 0
                            ? Str(Resource.String.DiscoveryEndedFound, _devicesFoundCount)
                            : Str(Resource.String.DiscoveryEndedNone);
                        
                        UpdateStatus(resultMessage);
                    }
                    catch (Exception ex)
                    {
                        UpdateStatus(Str(Resource.String.DiscoveryError, ex.Message));
                    }
                    finally
                    {
                        ResetUI();
                    }
                }, token);
            }
            catch (Exception ex)
            {
                UpdateStatus(Str(Resource.String.DiscoveryError, ex.Message));
                ResetUI();
            }
        }

        private async Task TryAddDeviceByIP(string ipAddress)
        {
            try
            {
                UpdateStatus(Str(Resource.String.DiscoveryChecking, ipAddress));
                
                // Show loading
                if (_context is Android.App.Activity activity)
                {
                    activity.RunOnUiThread(() =>
                    {
                        if (_loadingView is not null) _loadingView.Visibility = ViewStates.Visible;
                        if (_statusText is not null) _statusText.Visibility = ViewStates.Visible;
                    });
                }
                
                // ? FIX: Increased timeout for sleeping devices (TRVs, battery sensors)
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                
                // Try WLED first
                bool added = await DataPoolDevices.TryAddWLEDDeviceByIP(ipAddress, cts.Token);
                
                if (!added)
                {
                    // Try Shelly
                    added = await DataPoolDevices.TryAddShellyDeviceByIP(ipAddress, cts.Token);
                }
                
                if (added)
                {
                    UpdateStatus(Str(Resource.String.DiscoveryDeviceAdded));
                    DevicesFound?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    // ? NEW: Offer to add sleeping device as offline placeholder
                    await TryAddSleepingDeviceAsync(ipAddress);
                }
                
                // Hide loading
                if (_context is Android.App.Activity activity2)
                {
                    activity2.RunOnUiThread(() =>
                    {
                        if (_loadingView is not null) _loadingView.Visibility = ViewStates.Gone;
                    });
                }
            }
            catch (Exception ex)
            {
                UpdateStatus(Str(Resource.String.DiscoveryError, ex.Message));
                
                if (_context is Android.App.Activity activity)
                {
                    activity.RunOnUiThread(() =>
                    {
                        if (_loadingView is not null) _loadingView.Visibility = ViewStates.Gone;
                    });
                }
            }
        }
        
        /// <summary>
        /// ? NEW: Ask user if they want to add a device that couldn't be reached (sleeping device)
        /// </summary>
        private async Task TryAddSleepingDeviceAsync(string ipAddress)
        {
            // Validate IP address format
            if (!System.Net.IPAddress.TryParse(ipAddress.Replace("http://", "").Replace("https://", "").TrimEnd('/'), out _))
            {
                string errorMsg = _context.Resources?.GetString(Resource.String.DeviceDiscoveryManualIPError) ?? "Invalid IP address";
                UpdateStatus(errorMsg);
                return;
            }
            
            var tcs = new TaskCompletionSource<bool>();
            
            if (_context is Android.App.Activity activity)
            {
                activity.RunOnUiThread(() =>
                {
                    try
                    {
                        var builder = new AndroidX.AppCompat.App.AlertDialog.Builder(_context);
                        builder.SetTitle(Str(Resource.String.DeviceUnreachableTitle));
                        builder.SetMessage(Str(Resource.String.DeviceUnreachableMessage, ipAddress));
                        builder.SetPositiveButton(Str(Resource.String.DeviceAddButton), (s, e) => tcs.TrySetResult(true));
                        builder.SetNegativeButton(_context.Resources?.GetString(Resource.String.Cancel) ?? "Cancel", (s, e) => tcs.TrySetResult(false));
                        builder.SetCancelable(true);
                        builder.SetOnCancelListener(new DialogCancelListener(() => tcs.TrySetResult(false)));
                        builder.Show();
                    }
                    catch (Exception)
                    {
                        tcs.TrySetResult(false);
                    }
                });
            }
            else
            {
                tcs.TrySetResult(false);
            }
            
            bool addAsSleeping = await tcs.Task;
            
            if (addAsSleeping)
            {
                bool added = await DataPoolDevices.TryAddSleepingShellyDeviceByIP(ipAddress);
                if (added)
                {
                    UpdateStatus(Str(Resource.String.DiscoverySleepingDeviceAdded));
                    DevicesFound?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    UpdateStatus(Str(Resource.String.DiscoveryAddFailed));
                }
            }
            else
            {
                string errorMsg = _context.Resources?.GetString(Resource.String.DeviceDiscoveryManualIPError) ?? "Device not found or unreachable";
                UpdateStatus(errorMsg);
            }
        }
        
        private class DialogCancelListener : Java.Lang.Object, Android.Content.IDialogInterfaceOnCancelListener
        {
            private readonly Action _onCancel;
            public DialogCancelListener(Action onCancel) => _onCancel = onCancel;
            public void OnCancel(Android.Content.IDialogInterface? dialog) => _onCancel();
        }

        private void OnDialogDismiss(object? sender, EventArgs e)
        {
            try
            {
                if (_isSearching)
                {
                    StopDiscovery();
                }

                _discoveryCts?.Dispose();
                _discoveryCts = null;
                
                // ? NEW: Resume polling when dialog is closed
                DataPoolDevices.ResumePolling();

                Closed?.Invoke(this, EventArgs.Empty);

                var candidates = DataPoolDevices.EndDiscoverySession();
                if (candidates.Count > 0)
                    _ = DiscoveryLocationAssignment.ShowAsync(_context, candidates);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Dispose()
        {
            try
            {
                if (_isSearching)
                {
                    StopDiscovery();
                }

                _discoveryCts?.Dispose();
                _discoveryCts = null;

                if (_dialog?.IsOpen() == true)
                {
                    _dialog?.Dismiss();
                }

                _dialog = null;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
