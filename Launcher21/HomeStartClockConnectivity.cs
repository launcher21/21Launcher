using Android.Content;
using Android.Content.Res;
using Android.Net.Wifi;
using Android.OS;
using Android.Views;
using AndroidX.Core.App;
using Launcher21.Helpers;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Networking;
using System.Drawing;

namespace Launcher21
{
    public class HomeStartClockConnectivity : AndroidX.Fragment.App.Fragment
    {
        private View myView = null!;
        private Size myViewSize;
        private bool myViewIsDrawn = false;

        private bool VisibleToUser = false;

        // Cached view references — avoids repeated JNI wrapper creation on every data refresh
        private Android.Widget.TextView?    _tvBatteryValue;
        private Android.Widget.TextView?    _tvBatteryStatus;
        private Android.Widget.ImageView?   _ivBattery;
        private Android.Widget.TextView?    _tvWifiValue;
        private Android.Widget.TextView?    _tvWifiStatus;
        private Android.Widget.ImageView?   _ivWifi;
        private Android.Widget.TextView?    _tvSignalValue;
        private Android.Widget.TextView?    _tvSignalStatus;
        private Android.Widget.ImageView?   _ivSignal;
        private NeoRectView? _cvBattery;
        private NeoRectView? _cvSignal;
        private NeoRectView? _cvWifi;
        private Android.Widget.LinearLayout? _llMain;
        private Android.Widget.LinearLayout? _llLoading;
        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                //base.OnCreateView(inflater, container, savedInstanceState);

                myView = inflater.Inflate(Resource.Layout.HomeStartClockConnectivity, null)!;
                try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                Init();

                return myView;
            }
            catch (Exception) { return null; }
        }
        public override void OnCreate(Bundle? savedInstanceState)
        {
            try
            {
                base.OnCreate(savedInstanceState);

                myViewIsDrawn = false;
                VisibleToUser = false;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override void OnConfigurationChanged(Configuration newConfig)
        {
            try
            {
                base.OnConfigurationChanged(newConfig);
                if (!AppLayout.VideoShowingFullScreen) { myViewSize = new Size(0, 0); } //force reload in ViewTreeObserver_GlobalLayout
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnDestroyView()
        {
            try { myView?.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            // Static MAUI events root this fragment incl. its whole view tree until unsubscribed
            try { Battery.BatteryInfoChanged -= Battery_BatteryInfoChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try { Connectivity.ConnectivityChanged -= Connectivity_ConnectivityChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            base.OnDestroyView();
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            try
            {
                if (!myViewIsDrawn)
                {
                    myViewIsDrawn = true;
                    myViewSize = new Size(myView.Width, myView.Height);
                    SetLayout();
                    // ? FIX: InitData aufrufen, damit LoadingView ausgeblendet wird
                    InitData();
                }
                else if (myViewSize.Width != myView.Width || myViewSize.Height != myView.Height)
                {
                    if (!AppLayout.VideoShowingFullScreen)
                    {
                        myViewSize = new Size(myView.Width, myView.Height);
                        SetLayout();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CacheViews()
        {
            _tvBatteryValue  = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeConnectivityBatteryValue);
            _tvBatteryStatus = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeConnectivityBatteryStatus);
            _ivBattery       = myView.FindViewById<Android.Widget.ImageView>(Resource.Id.imageViewHomeConnectivityBattery);
            _tvWifiValue     = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeConnectivityWifiValue);
            _tvWifiStatus    = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeConnectivityWifiStatus);
            _ivWifi          = myView.FindViewById<Android.Widget.ImageView>(Resource.Id.imageViewHomeConnectivityWifi);
            _tvSignalValue   = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeConnectivitySignalValue);
            _tvSignalStatus  = myView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewHomeConnectivitySignalStatus);
            _ivSignal        = myView.FindViewById<Android.Widget.ImageView>(Resource.Id.imageViewHomeConnectivitySignal);
            _cvBattery       = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeConnectivityBattery);
            _cvSignal        = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeConnectivitySignal);
            _cvWifi          = myView.FindViewById<NeoRectView>(Resource.Id.cardViewHomeConnectivityWifi);
            _llMain          = myView.FindViewById<Android.Widget.LinearLayout>(Resource.Id.linearLayoutHomeConnectivityMain);
            _llLoading       = myView.FindViewById<Android.Widget.LinearLayout>(Resource.Id.viewLoadingHomeStartConnectivity);
        }

        private void SetLayout()
        {
            try
            {
                if (_llMain is not null)
                    AppLayout.AppLayoutApply(_llMain);
                else
                    AppLayout.AppLayoutApply(myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutHomeConnectivityMain)!);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Init()
        {
            try
            {
                CacheViews();

                InfoBatterySetValues();
                try { Battery.BatteryInfoChanged -= Battery_BatteryInfoChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { Battery.BatteryInfoChanged += Battery_BatteryInfoChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                InfoConnecivitySetValues();
                try { Connectivity.ConnectivityChanged -= Connectivity_ConnectivityChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { Connectivity.ConnectivityChanged += Connectivity_ConnectivityChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                if (_cvBattery is { } batteryCard)
                {
                    batteryCard.Click -= InfoBatteryClicked;
                    batteryCard.Click += InfoBatteryClicked;
                }

                if (_cvSignal is { } signalCard)
                {
                    signalCard.Click -= InfoSignalClicked;
                    signalCard.Click += InfoSignalClicked;
                }

                if (_cvWifi is { } wifiCard)
                {
                    wifiCard.Click -= InfoWifiClicked;
                    wifiCard.Click += InfoWifiClicked;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitData()
        {
            try
            {
                if (Activity is not null && myView is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            InfoBatterySetValues();
                            InfoConnecivitySetValues();
                            if (_llMain is not null) _llMain.Visibility = ViewStates.Visible;
                            if (_llLoading is not null) _llLoading.Visibility = ViewStates.Gone;
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Battery_BatteryInfoChanged(object? sender, BatteryInfoChangedEventArgs e)
        {
            try
            {
                InfoBatterySetValues();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Connectivity_ConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
        {
            try
            {
                InfoConnecivitySetValues();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InfoBatterySetValues()
        {
            try
            {
                if (Activity is not null && myView is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (_cvBattery is not null) AppLayout.SetNeoShapeStyle(_cvBattery, AppLayout.AppStyle!.CardColorBackground);
                            if (Battery.State != BatteryState.Unknown & Battery.State != BatteryState.NotPresent)
                            {
                                int myLevel = (int)(Battery.ChargeLevel * 100);
                                if (_tvBatteryValue  is not null) _tvBatteryValue.Text  = myLevel + "%";
                                if (_tvBatteryStatus is not null) switch (Battery.State)
                                {
                                    case BatteryState.Charging:    _tvBatteryStatus.Text = Resources.GetString(Resource.String.BatteryCharging);    break;
                                    case BatteryState.Discharging: _tvBatteryStatus.Text = Resources.GetString(Resource.String.BatteryDisCharging); break;
                                    case BatteryState.Full:        _tvBatteryStatus.Text = Resources.GetString(Resource.String.BatteryFull);        break;
                                    case BatteryState.NotCharging: _tvBatteryStatus.Text = Resources.GetString(Resource.String.BatteryNotCharging); break;
                                    case BatteryState.NotPresent:  _tvBatteryStatus.Text = Resources.GetString(Resource.String.BatteryNotPresent);  break;
                                }
                                _ivBattery?.SetImageResource(Resource.Drawable.FABBattery0);
                                switch ((int)(myLevel / 10))
                                {
                                    case 1:  _ivBattery?.SetImageResource(Resource.Drawable.FABBattery10);  break;
                                    case 2:  _ivBattery?.SetImageResource(Resource.Drawable.FABBattery20);  break;
                                    case 3:  _ivBattery?.SetImageResource(Resource.Drawable.FABBattery30);  break;
                                    case 4:  _ivBattery?.SetImageResource(Resource.Drawable.FABBattery40);  break;
                                    case 5:  _ivBattery?.SetImageResource(Resource.Drawable.FABBattery50);  break;
                                    case 6:  _ivBattery?.SetImageResource(Resource.Drawable.FABBattery60);  break;
                                    case 7:  _ivBattery?.SetImageResource(Resource.Drawable.FABBattery70);  break;
                                    case 8:  _ivBattery?.SetImageResource(Resource.Drawable.FABBattery80);  break;
                                    case 9:  _ivBattery?.SetImageResource(Resource.Drawable.FABBattery90);  break;
                                    case 10: _ivBattery?.SetImageResource(Resource.Drawable.FABBattery100); break;
                                    default: _ivBattery?.SetImageResource(Resource.Drawable.FABBattery0);   break;
                                }
                            }
                            else
                            {
                                if (_tvBatteryValue  is not null) _tvBatteryValue.Text  = Resources.GetString(Resource.String.BatteryNotPresent);
                                if (_tvBatteryStatus is not null) _tvBatteryStatus.Text = Resources.GetString(Resource.String.Battery);
                                _ivBattery?.SetImageResource(Resource.Drawable.FABBattery0);
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InfoConnecivitySetValues()
        {
            try
            {
                if (Activity is not null && myView is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            var conProfiles = Connectivity.ConnectionProfiles;

                            if (_cvSignal is not null) AppLayout.SetNeoShapeStyle(_cvSignal, AppLayout.AppStyle!.CardColorBackground);
                            if (_cvWifi   is not null) AppLayout.SetNeoShapeStyle(_cvWifi, AppLayout.AppStyle!.CardColorBackground);

                            if (conProfiles.Contains(ConnectionProfile.WiFi))
                            {
                                // Active Wi-Fi connection.
                                int signalLevel = 0;
                                string ssid = "";

                                if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
                                {
                                    // Modern API (Android 31+): use for signal level
                                    var connectivityManager = (Android.Net.ConnectivityManager?)Android.App.Application.Context.GetSystemService(Android.Content.Context.ConnectivityService);
                                    var networkCapabilities = connectivityManager?.GetNetworkCapabilities(connectivityManager.ActiveNetwork);
                                    var wifiInfo = (Android.Net.Wifi.WifiInfo?)networkCapabilities?.TransportInfo;

                                    if (wifiInfo is not null)
                                    {
                                        int rssi = wifiInfo.Rssi;

                                        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                                        {
                                            signalLevel = (int)((rssi + 100.0) * 100.0 / 100.0); // Convert to 0-100%
                                            signalLevel = Math.Max(0, Math.Min(100, signalLevel));
                                        }
                                        else
                                        {
#pragma warning disable CA1422
                                            signalLevel = Android.Net.Wifi.WifiManager.CalculateSignalLevel(rssi, 100);
#pragma warning restore CA1422
                                        }
                                    }
                                }
                                else
                                {
#pragma warning disable CA1422
                                    // Legacy API (Android < 31)
                                    WifiManager myWifiManager = (WifiManager)Android.App.Application.Context.GetSystemService(Android.Content.Context.WifiService)!;
                                    int rssi = myWifiManager.ConnectionInfo?.Rssi ?? 0;
                                    signalLevel = Android.Net.Wifi.WifiManager.CalculateSignalLevel(rssi, 100);
#pragma warning restore CA1422
                                }

                                // SSID via centralized NetworkCallback helper (reliable on Android 12+)
                                ssid = WifiHelper.GetCurrentSSID() ?? "";

                                if (_tvWifiValue  is not null) _tvWifiValue.Text  = signalLevel.ToString() + "%";
                                if (_tvWifiStatus is not null) _tvWifiStatus.Text =
                                    !string.IsNullOrEmpty(ssid) ? ssid : Resources!.GetString(Resource.String.WLANNet);

                                int levelIcon = signalLevel switch
                                {
                                    < 20 => 0,
                                    < 40 => 1,
                                    < 60 => 2,
                                    < 80 => 3,
                                    _ => 4
                                };

                                switch (levelIcon)
                                {
                                    case 0: _ivWifi?.SetImageResource(Resource.Drawable.FABWifi0); break;
                                    case 1: _ivWifi?.SetImageResource(Resource.Drawable.FABWifi1); break;
                                    case 2: _ivWifi?.SetImageResource(Resource.Drawable.FABWifi2); break;
                                    case 3: _ivWifi?.SetImageResource(Resource.Drawable.FABWifi3); break;
                                    case 4: _ivWifi?.SetImageResource(Resource.Drawable.FABWifi4); break;
                                }
                            }
                            else
                            {
                                if (_tvWifiValue  is not null) _tvWifiValue.Text  = Resources!.GetString(Resource.String.NoConnection);
                                if (_tvWifiStatus is not null) _tvWifiStatus.Text = Resources!.GetString(Resource.String.WLANNet);
                                _ivWifi?.SetImageResource(Resource.Drawable.FABWifi0);
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            try
            {
                if (Activity is not null && myView is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            Android.Telephony.TelephonyManager myTelManager = (Android.Telephony.TelephonyManager)Activity!.GetSystemService(Android.Content.Context.TelephonyService)!;
                            if (_tvSignalStatus is not null) _tvSignalStatus.Text = myTelManager.NetworkOperatorName;

                            var allCellInfo = myTelManager.AllCellInfo ?? [];

                            bool LTEfound = false;
                            decimal myAsuLevel = 0;
                            //first LTE?
                            foreach (var myCellInfo in allCellInfo)
                            {
                                if (myCellInfo is Android.Telephony.CellInfoLte cellInfoLte)
                                {
                                    Android.Telephony.CellSignalStrengthLte cellSignalStrengthLte = cellInfoLte.CellSignalStrength;
                                    if (cellSignalStrengthLte.AsuLevel > myAsuLevel)
                                    {
                                        myAsuLevel = cellSignalStrengthLte.AsuLevel; //LTE: AsuLevel 0-97 ; 99=unknown
                                    }
                                    LTEfound = true;
                                }
                            }
                            if (LTEfound == false)
                            {
                                //first GSM?
                                foreach (var myCellInfo in allCellInfo)
                                {
                                    if (myCellInfo is Android.Telephony.CellInfoGsm cellInfoGsm)
                                    {
                                        Android.Telephony.CellSignalStrengthGsm cellSignalStrengthGsm = cellInfoGsm.CellSignalStrength;
                                        if (cellSignalStrengthGsm.AsuLevel > myAsuLevel)
                                        {
                                            myAsuLevel = cellSignalStrengthGsm.AsuLevel; //GSM: AsuLevel 0-31 ; 99=unknown
                                        }
                                    }
                                }
                            }

                            if (LTEfound)//LTE: AsuLevel 0-97 ; GSM: AsuLevel 0-31 ; 99=unknown
                            {
                                myAsuLevel = Math.Round(((myAsuLevel / 97) * 10), 1);
                            }
                            else
                            {
                                myAsuLevel = Math.Round(((myAsuLevel / 31) * 10), 1);
                            }

                            decimal mySwitch = Math.Round((myAsuLevel / 2), 0);
                            switch ((int)(mySwitch))
                            {
                                case 0:  _ivSignal?.SetImageResource(Resource.Drawable.FABSignal0); break;
                                case 1:  _ivSignal?.SetImageResource(Resource.Drawable.FABSignal1); break;
                                case 2:  _ivSignal?.SetImageResource(Resource.Drawable.FABSignal2); break;
                                default: _ivSignal?.SetImageResource(Resource.Drawable.FABSignal3); break;
                            }
                            int myLevel = ((int)((myAsuLevel * 10)));

                            if (_tvSignalValue  is not null) _tvSignalValue.Text  = myLevel.ToString() + "%";
                            if (_tvSignalStatus is not null) _tvSignalStatus.Text = myTelManager.NetworkOperatorName;
                        }
                        catch (Exception)
                        {
                            if (_tvSignalValue  is not null) _tvSignalValue.Text  = Resources!.GetString(Resource.String.NoConnection);
                            if (_tvSignalStatus is not null) _tvSignalStatus.Text = Resources!.GetString(Resource.String.MobileNet);
                            _ivSignal?.SetImageResource(Resource.Drawable.FABSignal0);
                        }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InfoBatteryClicked(object? sender, EventArgs args)
        {
            try
            {
                Intent myIntent = new Intent(Android.Provider.Settings.ActionBatterySaverSettings);
                Activity!.StartActivity(myIntent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void InfoSignalClicked(object? sender, EventArgs args)
        {
            try
            {
                Intent myIntent = new Intent(Android.Provider.Settings.ActionNetworkOperatorSettings);
                Activity!.StartActivity(myIntent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void InfoWifiClicked(object? sender, EventArgs args)
        {
            try
            {
                Intent myIntent = new Intent(Android.Provider.Settings.ActionWifiSettings);
                Activity!.StartActivity(myIntent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public void Reload()
        {
            try
            {
                if (Activity is not null && myView != null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutHomeConnectivityMain)!.Visibility = ViewStates.Invisible;
                            myView.FindViewById<LinearLayout>(Resource.Id.viewLoadingHomeStartConnectivity)!.Visibility = ViewStates.Visible;
                            InitData();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public void Redraw(bool SettingsChange = false)
        {
            try
            {
                if (myView != null)
                {
                    if (SettingsChange) { Init(); }
                    SetLayout();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetVisibleToUser(bool visible)
        {
            try
            {
                if (Activity != null && myView != null)
                {
                    VisibleToUser = visible;
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (VisibleToUser) { SetLayout(); InitData(); }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void TimerSwitchTick()
        {
            try
            {
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}