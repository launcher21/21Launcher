using Android.Content;
using Android.Net;
using Android.Net.Wifi;

namespace Launcher21.Helpers
{
    /// <summary>
    /// Centralized WiFi SSID helper using a single registered NetworkCallback.
    /// RegisterNetworkCallback + OnCapabilitiesChanged reliably delivers SSID on Android 12+
    /// with ACCESS_FINE_LOCATION, unlike a direct GetNetworkCapabilities() one-shot call.
    /// </summary>
    internal static class WifiHelper
    {
        private static string? _cachedSSID;
        private static WifiNetworkCallback? _networkCallback;
        private static readonly object _lock = new();

        /// <summary>Raised (on a background thread) when the WiFi SSID changes or the WiFi is lost.</summary>
        public static event Action<string?>? SsidChanged;

        public static void EnsureRegistered() => EnsureCallbackRegistered();

        /// <summary>
        /// Returns the current WiFi SSID, or null if not available.
        /// On first call the NetworkCallback is registered automatically.
        /// Falls back to WifiManager if the callback cache is empty.
        /// </summary>
        public static string? GetCurrentSSID()
        {
            EnsureCallbackRegistered();

            if (!string.IsNullOrEmpty(_cachedSSID))
                return _cachedSSID;

            // Fallback: WifiManager.getConnectionInfo() — deprecated since API 31 but works
            // reliably for foreground apps with ACCESS_FINE_LOCATION granted.
            try
            {
#pragma warning disable CA1422
                var wifiManager = (WifiManager?)Android.App.Application.Context.GetSystemService(Context.WifiService);
                var ssid = wifiManager?.ConnectionInfo?.SSID?.Replace("\"", "").Trim();
                return !string.IsNullOrEmpty(ssid) && ssid != "<unknown ssid>" ? ssid : null;
#pragma warning restore CA1422
            }
            catch { return null; }
        }

        private static void EnsureCallbackRegistered()
        {
            if (_networkCallback != null) return;
            lock (_lock)
            {
                if (_networkCallback != null) return;
                try
                {
                    var connectivityManager = (ConnectivityManager?)Android.App.Application.Context
                        .GetSystemService(Context.ConnectivityService);
                    if (connectivityManager is null) return;

                    _networkCallback = new WifiNetworkCallback();

                    var request = new NetworkRequest.Builder()!
                        .AddTransportType(TransportType.Wifi)!
                        .Build()!;

                    connectivityManager.RegisterNetworkCallback(request, _networkCallback);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private sealed class WifiNetworkCallback : ConnectivityManager.NetworkCallback
        {
            public override void OnCapabilitiesChanged(Network network, NetworkCapabilities networkCapabilities)
            {
                try
                {
                    var wifiInfo = networkCapabilities.TransportInfo as WifiInfo;
                    var ssid = wifiInfo?.SSID?.Replace("\"", "").Trim();
                    var newSsid = !string.IsNullOrEmpty(ssid) && ssid != "<unknown ssid>" ? ssid : null;
                    var old = _cachedSSID;
                    _cachedSSID = newSsid;
                    if (newSsid != null && !string.Equals(old, newSsid, StringComparison.OrdinalIgnoreCase))
                        SsidChanged?.Invoke(newSsid);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            public override void OnLost(Network network)
            {
                _cachedSSID = null;
                try { SsidChanged?.Invoke(null); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }
    }
}
