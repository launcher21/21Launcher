using Android.Content;
using Android.Net.Wifi;
using Tmds.MDns;
using System.Collections.Concurrent;
using System.Net;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>mDNS-Suche nach Matter-Geräten: _matterc._udp (commissionable) und _matter._tcp (operational).</summary>
    public sealed class MatterDiscovery : IDisposable
    {
        public const string CommissionableServiceType = "_matterc._udp";
        public const string OperationalServiceType = "_matter._tcp";

        private readonly ConcurrentDictionary<string, MatterCommissionableInfo> _commissionable = new();
        private readonly ConcurrentDictionary<(ulong, ulong), MatterOperationalInfo> _operational = new();
        private readonly Lock _lock = new();

        private ServiceBrowser? _commissionableBrowser;
        private ServiceBrowser? _operationalBrowser;
        private readonly List<ServiceBrowser> _nameBrowsers = new();
        private readonly ConcurrentDictionary<string, string> _namesByIp = new();

        private static readonly string[] NameServiceTypes =
        {
            "_googlecast._tcp", "_hap._tcp", "_airplay._tcp", "_spotify-connect._tcp",
            "_hue._tcp", "_esphomelib._tcp", "_shelly._tcp", "_http._tcp", "_companion-link._tcp",
            "_ihsp._tcp", "_smartthings._tcp", "_ewelink._tcp", "_aqara._tcp", "_lumi._tcp", "_miio._udp",
            "_nanoleafapi._tcp", "_nanoleaf._tcp", "_switchbot._tcp", "_kizboxdev._tcp", "_wled._tcp"
        };

        /// <summary>Lesbare Namen anderer mDNS-Dienste, nach IP-Adresse (IPv4/IPv6 als Text).</summary>
        public IReadOnlyDictionary<string, string> NamesByIp => _namesByIp;
        private WifiManager.MulticastLock? _multicastLock;
        private bool _running;
        private bool _disposed;

        public event EventHandler<MatterCommissionableInfo>? CommissionableFound;
        public event EventHandler<MatterOperationalInfo>? OperationalFound;

        public bool IsRunning => _running;

        private int _commissionableAnnouncements;
        private int _operationalAnnouncements;
        private string? _lastError;

        /// <summary>Kurzer Diagnosetext für die UI, wenn keine Geräte gefunden werden.</summary>
        public string GetDiagnostics()
        {
            var context = Android.App.Application.Context;
            string yes = context.GetString(Resource.String.Yes);
            string no = context.GetString(Resource.String.No);
            string started = context.GetString(Resource.String.MatterDiagnosticStarted);
            string notStarted = context.GetString(Resource.String.MatterDiagnosticNotStarted);

            return
                $"{context.GetString(Resource.String.MatterDiagnosticMulticastLock)} {(_multicastLock?.IsHeld == true ? yes : no)}\n" +
                $"Browser _matterc._udp: {(_commissionableBrowser != null ? started : notStarted)}\n" +
                $"Browser _matter._tcp: {(_operationalBrowser != null ? started : notStarted)}\n" +
                $"{context.GetString(Resource.String.MatterDiagnosticCommissionableResponses)} {Volatile.Read(ref _commissionableAnnouncements)}\n" +
                $"{context.GetString(Resource.String.MatterDiagnosticOperationalResponses)} {Volatile.Read(ref _operationalAnnouncements)}" +
                (_lastError is null ? string.Empty : $"\n{context.GetString(Resource.String.MatterDiagnosticLastError)} {_lastError}");
        }

        public IReadOnlyCollection<MatterCommissionableInfo> CommissionableDevices => _commissionable.Values.ToList();

        public IReadOnlyCollection<MatterOperationalInfo> OperationalDevices => _operational.Values.ToList();

        public void Start()
        {
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_running)
                    return;
                _running = true;

                AcquireMulticastLock();

                _commissionableBrowser = CreateBrowser(CommissionableServiceType, isOperational: false);
                _operationalBrowser = CreateBrowser(OperationalServiceType, isOperational: true);
                foreach (var type in NameServiceTypes)
                {
                    var nb = CreateNameBrowser(type);
                    if (nb != null)
                        _nameBrowsers.Add(nb);
                }
            }
        }

        public void Stop()
        {
            lock (_lock)
            {
                if (!_running)
                    return;
                _running = false;

                StopBrowser(ref _commissionableBrowser);
                StopBrowser(ref _operationalBrowser);
                foreach (var nb in _nameBrowsers)
                {
                    try { nb.StopBrowse(); }
                    catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
                }
                _nameBrowsers.Clear();
                ReleaseMulticastLock();
            }
        }

        /// <summary>Sucht ein Gerät im Commissioning-Modus, das zum Setup-Code passt.</summary>
        public async Task<MatterCommissionableInfo?> FindCommissionableAsync(MatterSetupPayload payload, TimeSpan timeout, CancellationToken ct = default)
        {
            var tcs = new TaskCompletionSource<MatterCommissionableInfo>(TaskCreationOptions.RunContinuationsAsynchronously);

            void Handler(object? s, MatterCommissionableInfo info)
            {
                if (Matches(payload, info))
                    tcs.TrySetResult(info);
            }

            CommissionableFound += Handler;
            bool startedHere = !_running;
            try
            {
                Start();
                var cached = _commissionable.Values.FirstOrDefault(i => Matches(payload, i));
                if (cached != null)
                    return cached;

                return await WaitAsync(tcs.Task, timeout, ct).ConfigureAwait(false);
            }
            finally
            {
                CommissionableFound -= Handler;
                if (startedHere)
                    Stop();
            }
        }

        /// <summary>Löst die Adresse eines Nodes in einer Fabric auf (operational).</summary>
        public async Task<MatterOperationalInfo?> ResolveOperationalAsync(ulong compressedFabricId, ulong nodeId, TimeSpan timeout, CancellationToken ct = default)
        {
            if (_operational.TryGetValue((compressedFabricId, nodeId), out var known) && known.Addresses.Count > 0)
                return known;

            var tcs = new TaskCompletionSource<MatterOperationalInfo>(TaskCreationOptions.RunContinuationsAsynchronously);

            void Handler(object? s, MatterOperationalInfo info)
            {
                if (info.CompressedFabricId == compressedFabricId && info.NodeId == nodeId && info.Addresses.Count > 0)
                    tcs.TrySetResult(info);
            }

            OperationalFound += Handler;
            bool startedHere = !_running;
            try
            {
                Start();
                return await WaitAsync(tcs.Task, timeout, ct).ConfigureAwait(false);
            }
            finally
            {
                OperationalFound -= Handler;
                if (startedHere)
                    Stop();
            }
        }

        private static bool Matches(MatterSetupPayload payload, MatterCommissionableInfo info) =>
            info.Addresses.Count > 0 && info.CommissioningMode && payload.MatchesDiscriminator(info.Discriminator);

        private static async Task<T?> WaitAsync<T>(Task<T> task, TimeSpan timeout, CancellationToken ct) where T : class
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var delay = Task.Delay(timeout, cts.Token);
            var completed = await Task.WhenAny(task, delay).ConfigureAwait(false);
            if (completed == task)
            {
                cts.Cancel();
                return await task.ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            return null;
        }

        private ServiceBrowser? CreateBrowser(string serviceType, bool isOperational)
        {
            try
            {
                var browser = new ServiceBrowser();
                browser.ServiceAdded += (s, e) => OnAnnouncement(e, isOperational);
                browser.ServiceChanged += (s, e) => OnAnnouncement(e, isOperational);
                browser.StartBrowse(serviceType);
                return browser;
            }
            catch (Exception ex)
            {
                _lastError = $"{serviceType}: {ex.GetType().Name}: {ex.Message}";
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        private ServiceBrowser? CreateNameBrowser(string serviceType)
        {
            try
            {
                var browser = new ServiceBrowser();
                browser.ServiceAdded += (s, e) => OnNameAnnouncement(e, serviceType);
                browser.ServiceChanged += (s, e) => OnNameAnnouncement(e, serviceType);
                browser.StartBrowse(serviceType);
                return browser;
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        private void OnNameAnnouncement(ServiceAnnouncementEventArgs e, string serviceType)
        {
            try
            {
                var a = e.Announcement;
                string? name = a.Txt?.FirstOrDefault(t => t.StartsWith("fn=", StringComparison.OrdinalIgnoreCase))?.Substring(3);
                if (string.IsNullOrWhiteSpace(name))
                    name = a.Instance;
                if (string.IsNullOrWhiteSpace(name) || a.Addresses == null)
                    return;
                name = name.Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(name, "^[0-9A-Fa-f:-]{12,}$"))
                    return;
                if (serviceType == "_spotify-connect._tcp" && name.StartsWith("SpotifyConnect", StringComparison.OrdinalIgnoreCase))
                    name = Android.App.Application.Context.GetString(Resource.String.MatterAmazonEchoAlexa);
                foreach (var ip in a.Addresses)
                    _namesByIp.TryAdd(ip.ToString(), name);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
            }
        }

        private static void StopBrowser(ref ServiceBrowser? browser)
        {
            if (browser == null)
                return;
            try { browser.StopBrowse(); }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            browser = null;
        }

        private static List<IPAddress> MergeAddresses(List<IPAddress> current, List<IPAddress> previous)
        {
            var merged = new List<IPAddress>(current);
            foreach (var p in previous)
                if (!merged.Contains(p))
                    merged.Add(p);
            return merged;
        }

        private void OnAnnouncement(ServiceAnnouncementEventArgs e, bool isOperational)
        {
            try
            {
                var a = e.Announcement;
                var addresses = a.Addresses?.ToList() ?? new List<IPAddress>();

                if (isOperational)
                {
                    Interlocked.Increment(ref _operationalAnnouncements);
                    var info = MatterMdnsParser.ParseOperational(a.Instance, a.Hostname, a.Port, addresses, a.Txt);
                    if (info == null)
                        return;
                    if (_operational.TryGetValue((info.CompressedFabricId, info.NodeId), out var oldOp))
                        info.Addresses = MergeAddresses(info.Addresses, oldOp.Addresses);
                    _operational[(info.CompressedFabricId, info.NodeId)] = info;
                    OperationalFound?.Invoke(this, info);
                }
                else
                {
                    Interlocked.Increment(ref _commissionableAnnouncements);
                    var info = MatterMdnsParser.ParseCommissionable(a.Instance, a.Hostname, a.Port, addresses, a.Txt);
                    if (_commissionable.TryGetValue(info.Instance, out var oldCom))
                        info.Addresses = MergeAddresses(info.Addresses, oldCom.Addresses);
                    _commissionable[info.Instance] = info;
                    CommissionableFound?.Invoke(this, info);
                }
            }
            catch (Exception ex)
            {
                _lastError = $"{ex.GetType().Name}: {ex.Message}";
                global::Launcher21.AppLog.Swallowed(ex);
            }
        }

        private void AcquireMulticastLock()
        {
            try
            {
                var wifiManager = (WifiManager?)Android.App.Application.Context.GetSystemService(Context.WifiService);
                if (wifiManager != null)
                {
                    _multicastLock = wifiManager.CreateMulticastLock("MatterDiscoveryLock");
                    _multicastLock?.SetReferenceCounted(true);
                    _multicastLock?.Acquire();
                }
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        private void ReleaseMulticastLock()
        {
            if (_multicastLock == null)
                return;
            try
            {
                if (_multicastLock.IsHeld)
                    _multicastLock.Release();
            }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            _multicastLock = null;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            Stop();
            _disposed = true;
        }
    }
}
