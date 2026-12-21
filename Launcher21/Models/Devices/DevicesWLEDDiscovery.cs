using System.Collections.Concurrent;
using System.Net;
using Android.Content;
using Android.Net.Wifi;
using Android.OS;
using Kevsoft.WLED;
using Launcher21.Helpers;
using Tmds.MDns;

namespace Launcher21.Models.Devices
{
    public sealed class DevicesWLEDDiscovery : IDisposable
    {
        private static DevicesWLEDDiscovery? _instance;
        private static readonly Lock _instanceLock = new();

        private ServiceBrowser? _serviceBrowser;
        private ServiceBrowser? _httpServiceBrowser;
        private readonly HttpClient _httpClient;
        private readonly ConcurrentDictionary<string, WLedClient> _wledClientCache = new();
        private bool _disposed;
        private bool _isDiscovering;
        private CancellationTokenSource? _discoveryCts;
        private readonly SemaphoreSlim _discoverySemaphore = new(3);
        private WifiManager.MulticastLock? _multicastLock;

        private const int DeviceCheckTimeoutMs = 4000;
        private const int DetailsFetchTimeoutMs = 5000;
        private const int AnnouncementCheckTimeoutMs = 5000;

        private WLedClient GetClient(string baseAddress) =>
            _wledClientCache.GetOrAdd(baseAddress, WledClientFactory.Create);

        public event EventHandler<DiscoveredDevice>? WLEDDeviceFound;
        public event EventHandler<DiscoveredDevice>? WLEDDeviceChanged;
        public event EventHandler<string>? ServiceRemoved;

        private DevicesWLEDDiscovery()
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromMilliseconds(DeviceCheckTimeoutMs)
            };
        }

        public static DevicesWLEDDiscovery? GetInstance()
        {
            if (_instance is null)
            {
                lock (_instanceLock)
                {
                    _instance ??= new DevicesWLEDDiscovery();
                }
            }
            return _instance;
        }

        public Task StartDiscovery()
        {
            try
            {
                if (_isDiscovering)
                {
                    return Task.CompletedTask;
                }

                // Create new cancellation token for this discovery session
                _discoveryCts?.Cancel();
                _discoveryCts?.Dispose();
                _discoveryCts = new CancellationTokenSource();

                _isDiscovering = true;

                // Acquire MulticastLock so Android forwards mDNS packets to the app
                try
                {
                    var wifiManager = (WifiManager?)Android.App.Application.Context.GetSystemService(Context.WifiService);
                    if (wifiManager != null)
                    {
                        _multicastLock = wifiManager.CreateMulticastLock("WLEDDiscoveryLock");
                        _multicastLock?.SetReferenceCounted(true);
                        _multicastLock?.Acquire();
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // ? FIX: Tmds.MDns ServiceBrowser instances cannot be reliably reused
                // after StopBrowse() - create a fresh instance for every discovery session,
                // otherwise subsequent searches silently find no devices.
                StopServiceBrowser(ref _serviceBrowser);
                StopServiceBrowser(ref _httpServiceBrowser);

                _serviceBrowser = CreateServiceBrowser();
                _httpServiceBrowser = CreateServiceBrowser();

                // Depending on the WLED firmware, the device is announced as
                // _wled._tcp or as the generic HTTP service _http._tcp.
                // Start both independently: an unsupported service type must
                // not prevent the other browser from finding devices.
                try
                {
                    _serviceBrowser.StartBrowse("_wled._tcp");
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                try
                {
                    _httpServiceBrowser.StartBrowse("_http._tcp");
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // Return a task that completes when discovery is actually running
                return Task.CompletedTask;
            }
            catch (Exception)
            {
                _isDiscovering = false;
                return Task.CompletedTask;
            }
        }

        public void StopDiscovery()
        {
            try
            {
                if (!_isDiscovering)
                {
                    return;
                }

                
                // Cancel all ongoing operations
                _discoveryCts?.Cancel();

                // Mark as not discovering to prevent new operations
                _isDiscovering = false;

                // Release MulticastLock
                try
                {
                    if (_multicastLock != null)
                    {
                        if (_multicastLock.IsHeld)
                            _multicastLock.Release();
                        _multicastLock = null;
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                StopServiceBrowser(ref _serviceBrowser);
                StopServiceBrowser(ref _httpServiceBrowser);

            }
            catch (Exception)
            {
                _isDiscovering = false;
            }
        }

        private ServiceBrowser CreateServiceBrowser()
        {
            var browser = new ServiceBrowser();
            browser.ServiceAdded += OnServiceAdded;
            browser.ServiceChanged += OnServiceChanged;
            browser.ServiceRemoved += OnServiceRemoved;
            return browser;
        }

        private static void StopServiceBrowser(ref ServiceBrowser? browser)
        {
            if (browser is null)
            {
                return;
            }

            try
            {
                browser.StopBrowse();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            browser = null;
        }

        private async void OnServiceAdded(object? sender, ServiceAnnouncementEventArgs e)
        {
            try
            {
                if (!_isDiscovering)
                {
                    return;
                }

                await _discoverySemaphore.WaitAsync();
                try
                {
                    await ProcessServiceAnnouncement(e, WLEDDeviceFound);
                }
                finally
                {
                    _discoverySemaphore.Release();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnServiceChanged(object? sender, ServiceAnnouncementEventArgs e)
        {
            try
            {
                if (!_isDiscovering)
                {
                    return;
                }
                
                await _discoverySemaphore.WaitAsync();
                try
                {
                    await ProcessServiceAnnouncement(e, WLEDDeviceChanged);
                }
                finally
                {
                    _discoverySemaphore.Release();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task ProcessServiceAnnouncement(ServiceAnnouncementEventArgs e, EventHandler<DiscoveredDevice>? handler)
        {
            if (handler is null) return;

            // Get cancellation token at start to ensure consistency
            var cts = _discoveryCts;
            if (cts == null || cts.IsCancellationRequested || _disposed)
            {
                return;
            }

            try
            {

                foreach (var addr in e.Announcement.Addresses)
                {
                    // Check cancellation before processing each address
                    if (cts.IsCancellationRequested || _disposed)
                    {
                        return;
                    }

                    try
                    {
                        // Skip IPv6 link-local addresses (fe80::) - they cause mutex errors
                        string addrStr = addr.ToString();
                        if (addrStr.StartsWith("fe80", StringComparison.OrdinalIgnoreCase) || 
                            addrStr.Contains('%'))  // IPv6 with zone identifier
                        {
                            continue;
                        }

                        // Use the announced address and port directly – reliable, no mDNS
                        // hostname resolution needed. WLED may use a custom HTTP port.
                        // cleartextTrafficPermitted="true" covers local HTTP.
                        string ipAddress = BuildDeviceAddress(addr, e.Announcement.Port);

                        if (!DataPoolDevices.IsLocalNetworkAvailable())
                        {
                            continue;
                        }

                        using var checkCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(AnnouncementCheckTimeoutMs));
                        // Create linked token to respect both timeout and global cancellation
                        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(checkCts.Token, cts.Token);

                        bool isWled = await IsWLEDDevice(ipAddress, linkedCts.Token);
                        
                        if (!isWled)
                        {
                            continue;
                        }

                        using var fetchCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(DetailsFetchTimeoutMs));
                        var client = GetClient(ipAddress);
                        var response = await client.Get().WaitAsync(fetchCts.Token);

                        string? ssid = WifiHelper.GetCurrentSSID();

                        handler.Invoke(this, new DiscoveredDevice(
                            networkName: e.Announcement.Hostname,
                            networkAddress: ipAddress,
                            macAddress: response.Information.MacAddress,
                            sourceType: DeviceSourceType.WLED,
                            deviceName: response.Information.Name ?? "WLED",
                            deviceType: string.Empty,
                            wifiSSID: ssid));
                    }
                    catch (System.OperationCanceledException) { }
                    catch (HttpRequestException) { }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnServiceRemoved(object? sender, ServiceAnnouncementEventArgs e)
        {
            try
            {
                foreach (var addr in e.Announcement.Addresses)
                {
                    ServiceRemoved?.Invoke(this, addr.ToString());
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static string BuildDeviceAddress(IPAddress address, ushort port)
        {
            string host = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                ? $"[{address}]"
                : address.ToString();

            return $"http://{host}:{port}/";
        }

        internal static async Task<bool> IsWLEDDevice(string ipAddress, CancellationToken token = default)
        {
            try
            {
                var instance = GetInstance();
                if (instance == null || instance._disposed || instance._httpClient == null)
                {
                    return false;
                }
                
                using var response = await instance._httpClient.GetAsync(new Uri(ipAddress + "json/info"), token);
                bool isWled = response.IsSuccessStatusCode;
                return isWled;
            }
            catch (TaskCanceledException)
            {
                return false;
            }
            catch (HttpRequestException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;

            try
            {
                
                // Mark as disposed first to prevent race conditions
                _disposed = true;
                
                // Stop discovery if running
                if (_isDiscovering)
                {
                    StopDiscovery();
                }

                // Dispose cancellation token
                _discoveryCts?.Cancel();
                _discoveryCts?.Dispose();
                _discoveryCts = null;

                // Unsubscribe from events
                if (_serviceBrowser != null)
                {
                    _serviceBrowser.ServiceAdded -= OnServiceAdded;
                    _serviceBrowser.ServiceChanged -= OnServiceChanged;
                    _serviceBrowser.ServiceRemoved -= OnServiceRemoved;
                }
                if (_httpServiceBrowser != null)
                {
                    _httpServiceBrowser.ServiceAdded -= OnServiceAdded;
                    _httpServiceBrowser.ServiceChanged -= OnServiceChanged;
                    _httpServiceBrowser.ServiceRemoved -= OnServiceRemoved;
                }
                
                // Dispose WLedClient cache
                _wledClientCache.Clear();
                
                // Dispose HttpClient
                _httpClient?.Dispose();

                _discoverySemaphore?.Dispose();

                lock (_instanceLock)
                {
                    if (ReferenceEquals(_instance, this))
                        _instance = null;
                }

                
                GC.SuppressFinalize(this);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
