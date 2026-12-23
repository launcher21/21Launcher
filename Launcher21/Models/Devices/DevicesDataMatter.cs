using System.Globalization;
using System.Net;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        private const ushort MatterDefaultEndpoint = 1;
        private static readonly TimeSpan MatterCommissionLookupTimeout = TimeSpan.FromSeconds(20);

        private static IPAddress? PickMatterAddress(IEnumerable<IPAddress> addresses)
        {
            static int Rank(IPAddress a)
            {
                if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
                    return a.IsIPv6LinkLocal ? 2 : 0;
                return 1;
            }
            return addresses.OrderBy(Rank).FirstOrDefault();
        }

        private static string MatterIdentifier(ulong fabricId, ulong nodeId, ushort endpoint) =>
            DeviceIdentifiers.Build(DeviceSourceType.Matter, $"{nodeId:X16}/{endpoint}", fabricId.ToString("X16"));

        private static IPEndPoint? MatterAddress(DeviceItem device) =>
            IPAddress.TryParse(device.NetworkAddress, out var ip) ? new IPEndPoint(ip, device.MatterPort > 0 ? device.MatterPort : MatterUdpTransport.DefaultPort) : null;

        public static string LastMatterDiscoveryDiagnostics { get; private set; } = string.Empty;

        /// <summary>Öffnet ein temporäres Commissioning-Fenster (Enhanced Commissioning Method) und liefert den Setup-Code für ein weiteres System.</summary>
        public static async Task<MatterSetupPayload> OpenMatterCommissioningWindowAsync(DeviceItem device, ushort timeoutSeconds = 300, CancellationToken ct = default)
        {
            var address = MatterAddress(device) ?? throw new InvalidOperationException(Android.App.Application.Context.GetString(Resource.String.MatterErrorMissingAddress));
            var payload = new MatterSetupPayload
            {
                Passcode = RandomPasscode(),
                Discriminator = (ushort)System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 0x1000),
                HasFullDiscriminator = true,
                RendezvousFlags = 0x04
            };
            const int iterations = 10000;
            var salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
            var (w0, w1) = MatterPase.DeriveW(payload.Passcode, salt, iterations);
            var verifier = new byte[97];
            var w0Bytes = w0.ToByteArray(isUnsigned: true, isBigEndian: true);
            w0Bytes.CopyTo(verifier, 32 - w0Bytes.Length);
            MatterPase.ComputeL(w1).Encode().CopyTo(verifier, 32);

            var client = await MatterService.Controller.GetClientAsync(device.MatterNodeId, address, null, ct).ConfigureAwait(false);
            await client.InvokeCheckedAsync(0, 0x3C, 0,
                w => w.StartStructure(1)
                    .PutUnsigned(0, timeoutSeconds)
                    .PutBytes(1, verifier)
                    .PutUnsigned(2, payload.Discriminator)
                    .PutUnsigned(3, iterations)
                    .PutBytes(4, salt)
                    .EndContainer(), ct, TimeSpan.FromSeconds(30), true).ConfigureAwait(false);
            return payload;
        }

        private static uint RandomPasscode()
        {
            while (true)
            {
                uint p = (uint)System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, 99999999);
                if (MatterSetupPayload.TryParse(new MatterSetupPayload { Passcode = p, Discriminator = 0, HasFullDiscriminator = true }.ToManualCode(), out _))
                    return p;
            }
        }

        /// <summary>Sendet Farbe (Hue 0-65535, Sättigung 0-254) und optional Helligkeit (1-254) für Lichteffekte an eine Matter-Lampe.</summary>
        internal static async Task SendMatterEffectColorAsync(DeviceItem device, int hue, byte saturation, int? brightness, int transitionTenths)
        {
            var address = MatterAddress(device);
            if (address is null)
                return;

            foreach (var epId in MatterEndpointIds(device))
            await MatterService.Controller.ExecuteAsync(device.MatterNodeId, address, epId, async ep =>
            {
                if (brightness is { } bri)
                    await ep.SetLevelAsync((byte)Math.Clamp(bri * 100 / 254, 1, 100), transitionTenths).ConfigureAwait(false);

                if (device.MatterColorCapabilities == 0)
                {
                    var read = await ep.ReadColorCapabilitiesAsync().ConfigureAwait(false);
                    if (read is { } rc && rc != 0)
                        device.MatterColorCapabilities = rc;
                }
                ushort? caps = device.MatterColorCapabilities != 0 ? device.MatterColorCapabilities : null;
                if (caps is null || (caps.Value & MatterDeviceMapper.ColorCapHueSaturation) != 0)
                {
                    await ep.SetHueSaturationAsync((byte)Math.Clamp(hue * 254 / 65535, 0, 254), (byte)Math.Clamp((int)saturation, 0, 254)).ConfigureAwait(false);
                }
                else
                {
                    var rgb = Android.Graphics.Color.HSVToColor([Math.Clamp(hue, 0, 65535) / 65535f * 360f, Math.Clamp((int)saturation, 0, 254) / 254f, 1f]);
                    var c = new Android.Graphics.Color(rgb);
                    var (cx, cy) = MatterEndpoint.RgbToXy(c.R, c.G, c.B);
                    await ep.SetColorXyAsync(cx, cy, transitionTenths).ConfigureAwait(false);
                }
                return true;
            }).ConfigureAwait(false);
        }

        /// <summary>Listeneintrag für die Matter-Geräteliste.</summary>
        public sealed class MatterListEntry
        {
            public string Title { get; init; } = string.Empty;
            public MatterListKind Kind { get; init; }
            public string? Vendor { get; init; }
            public ushort Discriminator { get; init; }
            public bool HasDiscriminator { get; init; }
            public string? BleAddress { get; init; }
        }

        public enum MatterListKind { Pairing, Ble, PairedOther, DirectConnected, Integrated }

        /// <summary>WLAN-Zugangsdaten für BLE-Commissioning (Arbeitskopie; persistent verschlüsselt im SecureStorage pro SSID).</summary>
        public static MatterWifiCredentials? SessionWifiCredentials { get; set; }

        private static string MatterWifiKey(string ssid) => "matter_wifi_" + Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(ssid));

        /// <summary>Liest gespeicherte WLAN-Zugangsdaten für die SSID aus dem SecureStorage (Android Keystore).</summary>
        public static async Task<MatterWifiCredentials?> LoadMatterWifiCredentialsAsync(string ssid)
        {
            try
            {
                string? password = await Microsoft.Maui.Storage.SecureStorage.Default.GetAsync(MatterWifiKey(ssid)).ConfigureAwait(false);
                return string.IsNullOrEmpty(password) ? null : new MatterWifiCredentials(ssid, password);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        public static async Task SaveMatterWifiCredentialsAsync(MatterWifiCredentials wifi)
        {
            try { await Microsoft.Maui.Storage.SecureStorage.Default.SetAsync(MatterWifiKey(wifi.Ssid), wifi.Password).ConfigureAwait(false); }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        public static void RemoveMatterWifiCredentials(string ssid)
        {
            try { Microsoft.Maui.Storage.SecureStorage.Default.Remove(MatterWifiKey(ssid)); }
            catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
        }

        /// <summary>Sucht per mDNS alle Matter-Geräte im LAN und liefert sie sortiert (Pairing zuerst).</summary>
        public static async Task<IReadOnlyList<MatterListEntry>> DiscoverMatterListAsync(TimeSpan duration, CancellationToken ct = default, IProgress<int>? progress = null)
        {
            using var discovery = new MatterDiscovery();
            discovery.Start();
            bool bleFound = false;
            var bleTask = MatterBle.ScanAsync(duration, ct, d => { bleFound = true; MatterBleTransport.PreConnect(d.Address); });
            List<MatterCommissionableInfo> commissionable;
            List<MatterOperationalInfo> operational;
            Dictionary<string, string> mdnsNames;
            try
            {
                const int steps = 12;
                for (int step = 1; step <= steps; step++)
                {
                    await Task.Delay(duration / steps, ct).ConfigureAwait(false);
                    progress?.Report(step * 50 / steps);
                    if (Volatile.Read(ref bleFound))
                    {
                        await Task.WhenAny(bleTask, Task.Delay(MatterBle.BleGracePeriod, ct)).ConfigureAwait(false);
                        break;
                    }
                }
                LastMatterDiscoveryDiagnostics = discovery.GetDiagnostics();
                commissionable = discovery.CommissionableDevices.Where(c => c.Addresses.Count > 0).ToList();
                operational = discovery.OperationalDevices.ToList();
                mdnsNames = new Dictionary<string, string>(discovery.NamesByIp);
            }
            finally
            {
                discovery.Stop();
            }

            ulong ownCompressed = 0;
            try { ownCompressed = MatterService.Controller.Fabric.CompressedFabricId; }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            var knownDevices = GetDevices().ToList();
            var knownIdentifiers = knownDevices.Select(d => d.Identifier).ToList();

            var result = new List<MatterListEntry>();
            var pairingHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var directByIp = new Dictionary<string, DeviceItem>(StringComparer.OrdinalIgnoreCase);
            var matterIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in knownDevices)
            {
                if (string.IsNullOrEmpty(d.NetworkAddress)) continue;
                if (d.SourceType == DeviceSourceType.Matter)
                    matterIps.Add(d.NetworkAddress);
                else
                    directByIp[d.NetworkAddress] = d;
            }
            Dictionary<string, string>? ssdpNames = null;
            Dictionary<string, string>? goveeNames = null;
            int total = Math.Max(1, commissionable.Count(c => c.CommissioningMode) + operational.Count);
            int done = 0;
            void Step() => progress?.Report(50 + Math.Min(50, ++done * 50 / total));

            foreach (var c in commissionable.Where(c => c.CommissioningMode))
            {
                Step();
                if (!string.IsNullOrEmpty(c.Hostname)) pairingHosts.Add(c.Hostname);
                var cIp = c.Addresses.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? c.Addresses.FirstOrDefault();
                if (cIp != null && matterIps.Contains(cIp.ToString()))
                    continue;
                if (cIp != null && directByIp.TryGetValue(cIp.ToString(), out var directPairing))
                {
                    result.Add(new MatterListEntry
                    {
                        Title = $"{directPairing.Label} ({cIp})",
                        Kind = MatterListKind.DirectConnected,
                        Vendor = DirectSourceName(directPairing)
                    });
                    continue;
                }

                string pairingTitle = await MatterTitleAsync(c, ct).ConfigureAwait(false);
                if (cIp != null && string.IsNullOrWhiteSpace(c.DeviceName))
                {
                    string? netName = null;
                    if (!mdnsNames.TryGetValue(cIp.ToString(), out netName))
                    {
                        goveeNames ??= await MatterDeviceIdentifier.ScanGoveeAsync(TimeSpan.FromSeconds(1.5), ct).ConfigureAwait(false);
                        if (!goveeNames.TryGetValue(cIp.ToString(), out netName))
                        {
                            netName = await MatterDeviceIdentifier.ProbeDeviceApiAsync(cIp, ct).ConfigureAwait(false);
                            if (netName == null)
                            {
                                ssdpNames ??= await MatterDeviceIdentifier.ScanSsdpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                                if (!ssdpNames.TryGetValue(cIp.ToString(), out netName))
                                    netName = await MatterDeviceIdentifier.ProbeHttpAsync(cIp, ct).ConfigureAwait(false);
                            }
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(netName))
                        pairingTitle = $"{netName} ({cIp})";
                }
                result.Add(new MatterListEntry
                {
                    Title = pairingTitle,
                    Kind = MatterListKind.Pairing,
                    Vendor = await MatterVendorNameAsync(c.VendorId, ct).ConfigureAwait(false),
                    Discriminator = c.Discriminator,
                    HasDiscriminator = true
                });
            }

            foreach (var o in operational)
            {
                Step();
                if (!string.IsNullOrEmpty(o.Hostname) && pairingHosts.Contains(o.Hostname))
                    continue;

                bool own = o.CompressedFabricId == ownCompressed;
                string nodeHex = o.NodeId.ToString("X16", CultureInfo.InvariantCulture);
                bool integrated = own && knownIdentifiers.Any(i => i.Contains(nodeHex, StringComparison.OrdinalIgnoreCase));
                if (own && !integrated)
                    continue;
                if (integrated)
                    continue;

                string host = string.IsNullOrEmpty(o.Hostname) ? o.Instance : o.Hostname.Split('.')[0];
                string? known = integrated
                    ? knownDevices.FirstOrDefault(d => d.Identifier.Contains(nodeHex, StringComparison.OrdinalIgnoreCase))?.Label
                    : null;
                string title;
                if (!string.IsNullOrEmpty(known))
                    title = known;
                else
                {
                    var ip = o.Addresses.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? o.Addresses.FirstOrDefault();
                    if ((ip == null || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) && !string.IsNullOrEmpty(o.Hostname))
                        ip = await MatterDeviceIdentifier.ResolveIpv4ByMdnsAsync(o.Hostname, ct).ConfigureAwait(false) ?? ip;
                    if (ip != null && matterIps.Contains(ip.ToString()))
                        continue;
                    if (ip != null && directByIp.TryGetValue(ip.ToString(), out var directOp))
                    {
                        result.Add(new MatterListEntry
                        {
                            Title = $"{directOp.Label} ({ip})",
                            Kind = MatterListKind.DirectConnected,
                            Vendor = DirectSourceName(directOp)
                        });
                        continue;
                    }
                    var sameIp = ip == null ? null : knownDevices.FirstOrDefault(d => string.Equals(d.NetworkAddress, ip.ToString(), StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(d.Label));
                    string? netName = null;
                    if (sameIp == null && ip != null && !mdnsNames.TryGetValue(ip.ToString(), out netName))
                    {
                        goveeNames ??= await MatterDeviceIdentifier.ScanGoveeAsync(TimeSpan.FromSeconds(1.5), ct).ConfigureAwait(false);
                        if (!goveeNames.TryGetValue(ip.ToString(), out netName))
                        {
                            netName = await MatterDeviceIdentifier.ProbeDeviceApiAsync(ip, ct).ConfigureAwait(false);
                            if (netName == null)
                            {
                                ssdpNames ??= await MatterDeviceIdentifier.ScanSsdpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                                if (!ssdpNames.TryGetValue(ip.ToString(), out netName))
                                    netName = await MatterDeviceIdentifier.ProbeHttpAsync(ip, ct).ConfigureAwait(false)
                                        ?? await ResolveNetworkNameAsync(ip, host, ct).ConfigureAwait(false);
                            }
                        }
                    }
                    if (!integrated && sameIp != null)
                        continue;
                    string? hostLabel = !string.IsNullOrEmpty(o.Hostname) && o.Hostname.Contains('-') ? o.Hostname : null;
                    string? knownName = sameIp?.Label ?? netName ?? hostLabel;
                    string label = knownName ?? global::Android.App.Application.Context.Resources?.GetString(Resource.String.MatterDeviceDefaultName) ?? "Matter";
                    if (!integrated && ip != null && (IsLikelyController(netName) || await MatterDeviceIdentifier.IsAmazonEchoAsync(ip, ct).ConfigureAwait(false)))
                        continue;
                    title = label;
                    if (ip != null)
                        title += $" ({ip.ToString().Split('%')[0]})";
                }
                result.Add(new MatterListEntry
                {
                    Title = title,
                    Kind = integrated ? MatterListKind.Integrated : MatterListKind.PairedOther
                });
            }

            try
            {
                foreach (var b in await bleTask.ConfigureAwait(false))
                {
                    if (commissionable.Any(c => c.Discriminator == b.Discriminator))
                        continue;
                    string bleName = !string.IsNullOrWhiteSpace(b.Name) ? b.Name : await MatterVendorNameAsync(b.VendorId, ct).ConfigureAwait(false) ?? "Matter";
                    result.Add(new MatterListEntry
                    {
                        Title = $"{bleName} (Bluetooth {b.Address[^5..]}, Disc. {b.Discriminator})",
                        Kind = MatterListKind.Ble,
                        Vendor = await MatterVendorNameAsync(b.VendorId, ct).ConfigureAwait(false),
                        Discriminator = b.Discriminator,
                        HasDiscriminator = true,
                        BleAddress = b.Address
                    });
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return result
                .OrderBy(e => e.Kind)
                .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static string DirectSourceName(DeviceItem d) => d.SourceType switch
        {
            DeviceSourceType.WLED => "WLED",
            DeviceSourceType.Shelly or DeviceSourceType.ShellyBluetooth => "Shelly",
            DeviceSourceType.PhilipsHue => "Hue",
            DeviceSourceType.Govee or DeviceSourceType.GoveeBle => "Govee",
            DeviceSourceType.Wiz => "WiZ",
            DeviceSourceType.Solarman => "Solarman",
            _ => string.Empty
        };

        private static bool IsLikelyController(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;
            string[] keywords = { "echo", "alexa", "fire tv", "firetv", "homepod", "apple tv", "appletv", "google home", "nest hub", "nest mini", "chromecast", "smartthings", "homekit" };
            return keywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));
        }

        private static async Task<string?> ResolveNetworkNameAsync(System.Net.IPAddress ip, string mdnsHost, CancellationToken ct)
        {
            try
            {
                var task = System.Net.Dns.GetHostEntryAsync(ip);
                if (await Task.WhenAny(task, Task.Delay(1500, ct)).ConfigureAwait(false) != task)
                    return null;
                string name = (await task.ConfigureAwait(false)).HostName.Split('.')[0];
                if (string.IsNullOrWhiteSpace(name)
                    || System.Net.IPAddress.TryParse(name, out _)
                    || name.Equals(mdnsHost, StringComparison.OrdinalIgnoreCase))
                    return null;
                return name;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return null;
            }
        }

        private static async Task<string?> MatterVendorNameAsync(ushort vendorId, CancellationToken ct)
        {
            if (vendorId == 0)
                return null;
            var name = await MatterDclClient.GetVendorNameAsync(vendorId, ct).ConfigureAwait(false);
            return name ?? MatterVendors.GetDisplayName(vendorId);
        }

        private static async Task<string> MatterTitleAsync(MatterCommissionableInfo c, CancellationToken ct)
        {
            string title = await MatterBaseTitleAsync(c, ct).ConfigureAwait(false);
            if (MatterDeviceTypes.TryGetName(c.DeviceType, out var typeName) && !title.Contains(typeName, StringComparison.OrdinalIgnoreCase))
                title += $" – {typeName}";
            return title;
        }

        private static async Task<string> MatterBaseTitleAsync(MatterCommissionableInfo c, CancellationToken ct)
        {
            if (!string.IsNullOrWhiteSpace(c.DeviceName))
                return c.DeviceName!;

            var product = await MatterDclClient.GetProductNameAsync(c.VendorId, c.ProductId, ct).ConfigureAwait(false);
            var vendor = await MatterVendorNameAsync(c.VendorId, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(product))
                return !string.IsNullOrWhiteSpace(vendor) && !product.Contains(vendor, StringComparison.OrdinalIgnoreCase) ? $"{vendor} {product}" : product;

            return MatterTitle(c);
        }

        private static string MatterTitle(MatterCommissionableInfo c)
        {
            if (!string.IsNullOrWhiteSpace(c.DeviceName))
                return c.DeviceName!;
            if (c.VendorId != 0 || c.ProductId != 0)
                return MatterVendors.TryGetName(c.VendorId, out var vendorName)
                    ? $"{vendorName} ({c.ProductId:X4})"
                    : string.Format(global::Android.App.Application.Context.Resources?.GetString(Resource.String.MatterTitleVendorProduct) ?? "{0}:{1}", $"{c.VendorId:X4}", $"{c.ProductId:X4}");
            return string.IsNullOrEmpty(c.Hostname) ? c.Instance : c.Hostname.Split('.')[0];
        }

        /// <summary>Sucht per mDNS commissionierbare Matter-Geräte (für die Auswahl in der UI).</summary>
        public static async Task<IReadOnlyList<MatterCommissionableInfo>> DiscoverMatterCommissionableAsync(TimeSpan duration, CancellationToken ct = default)
        {
            using var discovery = new MatterDiscovery();
            discovery.Start();
            try
            {
                await Task.Delay(duration, ct).ConfigureAwait(false);
                LastMatterDiscoveryDiagnostics = discovery.GetDiagnostics();
                return discovery.CommissionableDevices.ToList();
            }
            finally
            {
                discovery.Stop();
            }
        }

        public static string LastMatterCommissionError { get; private set; } = string.Empty;

        /// <summary>Commissioniert ein per BLE gefundenes Gerät und übergibt ihm das WLAN (SessionWifiCredentials).</summary>
        public static async Task<DeviceItem?> CommissionMatterBleDeviceAsync(string setupCode, string bleAddress, CancellationToken ct = default)
        {
            LastMatterCommissionError = string.Empty;
            var context = Android.App.Application.Context;
            string setupPhase = context.GetString(Resource.String.MatterPhaseSetupCode);
            string phase = setupPhase;
            try
            {
                if (!MatterSetupPayload.TryParse(setupCode, out var payload) || payload is null)
                {
                    LastMatterCommissionError = string.Format(context.GetString(Resource.String.MatterCommissionErrorInvalidCode), setupPhase);
                    return null;
                }
                var wifi = SessionWifiCredentials;
                if (wifi is null)
                {
                    LastMatterCommissionError = string.Format(context.GetString(Resource.String.MatterCommissionErrorNoWifi), context.GetString(Resource.String.MatterPhaseWifi));
                    return null;
                }

                phase = context.GetString(Resource.String.MatterPhaseBluetooth);
                var controller = MatterService.Controller;
                using var discovery = new MatterDiscovery();
                discovery.Start();
                using var ble = await MatterBleTransport.ConnectAsync(bleAddress, ct).ConfigureAwait(false);

                phase = context.GetString(Resource.String.MatterPhaseCommissioningBle);
                ulong nodeId = MatterController.AllocateNodeId();
                var result = await controller.CommissionOverBleAsync(payload, ble, MatterBleTransport.VirtualEndpoint, nodeId, wifi, async (cfid, nid, token) =>
                {
                    var info = await discovery.ResolveOperationalAsync(cfid, nid, TimeSpan.FromSeconds(60), token).ConfigureAwait(false);
                    var resolved = info is null ? null : PickMatterAddress(info.Addresses);
                    return info is not null && resolved is not null ? new IPEndPoint(resolved, info.Port) : null;
                }, ct).ConfigureAwait(false);

                phase = context.GetString(Resource.String.MatterPhaseDeviceQuery);
                return await FinishMatterCommissioningAsync(controller, result, null, null, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (ex is MatterWifiAuthException)
                {
                    if (SessionWifiCredentials is not null)
                        RemoveMatterWifiCredentials(SessionWifiCredentials.Ssid);
                    SessionWifiCredentials = null;
                    LastMatterCommissionError = string.Format(context.GetString(Resource.String.MatterCommissionErrorWrongWifi), context.GetString(Resource.String.MatterPhaseWifi));
                }
                else
                    LastMatterCommissionError = $"Phase: {phase}\n{ex.GetType().Name}: {ex.Message}";
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        /// <summary>Commissioniert ein Matter-Gerät per Setup-Code/QR-Text und legt es als DeviceItem an.</summary>
        public static async Task<DeviceItem?> CommissionMatterDeviceAsync(string setupCode, string? label = null, CancellationToken ct = default)
        {
            LastMatterCommissionError = string.Empty;
            var context = Android.App.Application.Context;
            string phase = context.GetString(Resource.String.MatterPhaseSetupCode);
            try
            {
                return await CommissionMatterDeviceCoreAsync(setupCode, label, p => phase = p, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LastMatterCommissionError = $"Phase: {phase}\n{ex.GetType().Name}: {ex.Message}";
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        private static async Task<DeviceItem?> CommissionMatterDeviceCoreAsync(string setupCode, string? label, Action<string> setPhase, CancellationToken ct)
        {
            var context = Android.App.Application.Context;
            if (!MatterSetupPayload.TryParse(setupCode, out var payload) || payload is null)
            {
                LastMatterCommissionError = string.Format(context.GetString(Resource.String.MatterCommissionErrorInvalidCode), context.GetString(Resource.String.MatterPhaseSetupCode));
                return null;
            }

            setPhase(context.GetString(Resource.String.MatterPhaseSearchMdns));
            var controller = MatterService.Controller;
            using var discovery = new MatterDiscovery();
            discovery.Start();

            var found = await discovery.FindCommissionableAsync(payload, MatterCommissionLookupTimeout, ct).ConfigureAwait(false);
            var address0 = found is null ? null : PickMatterAddress(found.Addresses);
            if (found is null || address0 is null)
            {
                LastMatterCommissionError = string.Format(context.GetString(Resource.String.MatterCommissionErrorNoMatchingDevice), context.GetString(Resource.String.MatterPhaseSearchMdns)) + "\n" + discovery.GetDiagnostics();
                return null;
            }

            var commissionable = new IPEndPoint(address0, found.Port);
            setPhase(string.Format(context.GetString(Resource.String.MatterPhaseCommissioningNetwork), commissionable));
            ulong nodeId = MatterController.AllocateNodeId();

            var result = await controller.CommissionAsync(payload, commissionable, nodeId, async (cfid, nid, token) =>
            {
                var info = await discovery.ResolveOperationalAsync(cfid, nid, MatterCommissionLookupTimeout, token).ConfigureAwait(false);
                var resolved = info is null ? null : PickMatterAddress(info.Addresses);
                return info is not null && resolved is not null ? new IPEndPoint(resolved, info.Port) : null;
            }, found.Mrp, ct).ConfigureAwait(false);

            setPhase(context.GetString(Resource.String.MatterPhaseDeviceQuery));
            return await FinishMatterCommissioningAsync(controller, result, found.Mrp, label, ct).ConfigureAwait(false);
        }

        private sealed record MatterEndpointInfo(ushort EndpointId, DeviceType Type, IReadOnlyList<uint> DeviceTypes, IReadOnlyList<uint> ServerClusters);

        private static async Task<MatterEndpointInfo> DetectMatterEndpointAsync(MatterEndpoint endpoint, CancellationToken ct)
        {
            var kind = await endpoint.DetectKindAsync(ct).ConfigureAwait(false);
            var serverList = await endpoint.ReadServerListAsync(ct).ConfigureAwait(false);
            ushort? colorCaps = null;
            if (serverList.Contains(MatterClusterId.ColorControl))
            {
                try { colorCaps = await endpoint.ReadColorCapabilitiesAsync(ct).ConfigureAwait(false); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            IReadOnlyList<uint> deviceTypes = [];
            try { deviceTypes = await endpoint.ReadDeviceTypeListAsync(ct).ConfigureAwait(false); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            var type = MatterDeviceMapper.ToDeviceType(kind, serverList.ToArray(), colorCaps, deviceTypes);
            return new MatterEndpointInfo(endpoint.EndpointId, type, deviceTypes, serverList);
        }

        /// <summary>Ermittelt alle Endpoints des Nodes (PartsList von Endpoint 0) mit abbildbarem Gerätetyp.</summary>
        private static async Task<List<MatterEndpointInfo>> DetectMatterEndpointsAsync(MatterController controller, MatterCommissioningResult result, MatterMrpParameters? mrp, CancellationToken ct)
        {
            IReadOnlyList<ushort> parts = [];
            try
            {
                var root = await controller.GetEndpointAsync(result.NodeId, result.OperationalEndpoint, 0, mrp, ct).ConfigureAwait(false);
                parts = await root.ReadPartsListAsync(ct).ConfigureAwait(false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            if (parts.Count == 0)
                parts = [MatterDefaultEndpoint];

            var found = new List<MatterEndpointInfo>();
            foreach (var epId in parts.Where(e => e != 0).Distinct().OrderBy(e => e))
            {
                try
                {
                    var ep = await controller.GetEndpointAsync(result.NodeId, result.OperationalEndpoint, epId, mrp, ct).ConfigureAwait(false);
                    var info = await DetectMatterEndpointAsync(ep, ct).ConfigureAwait(false);
                    if (info.Type != DeviceType.Unknown || info.ServerClusters.Any(MatterSensorClusters.Contains))
                        found.Add(info);
                }
                catch (Exception exSwallowed) when (!ct.IsCancellationRequested) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            if (found.Count == 0)
                found.Add(new MatterEndpointInfo(MatterDefaultEndpoint, DeviceType.Unknown, [], []));
            return found;
        }

        private static readonly uint[] MatterSensorClusters =
        [
            MatterClusterId.TemperatureMeasurement, MatterClusterId.RelativeHumidityMeasurement, MatterClusterId.PressureMeasurement,
            MatterClusterId.IlluminanceMeasurement, MatterClusterId.ElectricalPowerMeasurement, MatterClusterId.ElectricalEnergyMeasurement,
            MatterClusterId.PowerSource, MatterClusterId.OperationalState, MatterClusterId.OvenCavityOperationalState
        ];

        private static bool IsMatterFunctionalType(DeviceType type) =>
            type is DeviceType.Switch or DeviceType.Plug or DeviceType.Light or DeviceType.Dimmer or DeviceType.LightRGB
                or DeviceType.Cover or DeviceType.TRV or DeviceType.Lock or DeviceType.Valve or DeviceType.Fan;

        /// <summary>Endpoint ohne eigene Funktion, der nur Messwerte liefert (z. B. Electrical Sensor).</summary>
        private static bool IsMatterMeasurementOnly(MatterEndpointInfo ep) =>
            ep.ServerClusters.Contains(MatterClusterId.ElectricalPowerMeasurement)
            || ep.ServerClusters.Contains(MatterClusterId.ElectricalEnergyMeasurement)
            || ep.Type == DeviceType.Unknown;

        /// <summary>Hauptmesswert des Gerätetyps – wird nicht doppelt als Zusatzsensor angelegt.</summary>
        private static string? MatterMainSensorType(DeviceType type) => type switch
        {
            DeviceType.TemperatureSensor or DeviceType.HumiditySensor or DeviceType.PressureSensor or DeviceType.IlluminanceSensor
                or DeviceType.FloodSensor or DeviceType.SmokeSensor or DeviceType.DoorWindowSensor or DeviceType.OpeningSensor
                or DeviceType.MotionSensor => SensorTypes.FromDeviceType(type),
            _ => null
        };

        /// <summary>Erzeugt Zusatzsensoren aus den Mess-Clustern; Sensor.Id = Matter-Endpoint, von dem gelesen wird.</summary>
        private static List<SensorItem> BuildMatterSensors(IEnumerable<MatterEndpointInfo> sources, MatterEndpointInfo main)
        {
            var result = new List<SensorItem>();
            string? mainType = MatterMainSensorType(main.Type);
            void Add(MatterEndpointInfo src, string type, string unit)
            {
                if (src == main && type == mainType)
                    return;
                if (result.Any(s => s.Type == type && s.Id == src.EndpointId))
                    return;
                result.Add(new SensorItem { Id = src.EndpointId, Type = type, Value = string.Empty, Unit = unit, ShowOnDeviceTile = true });
            }
            foreach (var src in sources)
            {
                var c = src.ServerClusters;
                if (c.Contains(MatterClusterId.ElectricalPowerMeasurement))
                {
                    Add(src, "Power", " W");
                    Add(src, "Voltage", " V");
                    Add(src, "Current", " A");
                }
                if (c.Contains(MatterClusterId.ElectricalEnergyMeasurement)) Add(src, "Energy", " kWh");
                if (c.Contains(MatterClusterId.TemperatureMeasurement)) Add(src, "Temperature", "°C");
                if (c.Contains(MatterClusterId.RelativeHumidityMeasurement)) Add(src, "Humidity", "%");
                if (c.Contains(MatterClusterId.PressureMeasurement)) Add(src, "Pressure", " hPa");
                if (c.Contains(MatterClusterId.IlluminanceMeasurement)) Add(src, "Illuminance", " lx");
                if (c.Contains(MatterClusterId.PowerSource)) Add(src, "Battery", "%");
                if (c.Contains(MatterClusterId.OperationalState) || c.Contains(MatterClusterId.OvenCavityOperationalState)) Add(src, SensorTypes.Remaining, " min");
            }
            return result;
        }

        private static async Task<double?> ReadMatterSensorAsync(MatterEndpoint ep, string type, CancellationToken ct) => type switch
        {
            "Power" => await ep.ReadActivePowerWattAsync(ct).ConfigureAwait(false),
            "Voltage" => await ep.ReadVoltageAsync(ct).ConfigureAwait(false),
            "Current" => await ep.ReadCurrentAmpereAsync(ct).ConfigureAwait(false),
            "Energy" => await ep.ReadEnergyKwhAsync(ct).ConfigureAwait(false),
            "Temperature" => await ep.ReadTemperatureCelsiusAsync(ct).ConfigureAwait(false),
            "Humidity" => await ep.ReadHumidityPercentAsync(ct).ConfigureAwait(false),
            "Pressure" => await ep.ReadPressureHpaAsync(ct).ConfigureAwait(false),
            "Illuminance" => await ep.ReadIlluminanceLuxAsync(ct).ConfigureAwait(false),
            "Battery" => await ep.ReadBatteryPercentAsync(ct).ConfigureAwait(false),
            "Remaining" => await ep.ReadRemainingMinutesAsync(ct).ConfigureAwait(false),
            "Flood" => await ep.ReadBooleanStateAsync(ct).ConfigureAwait(false) ? 1 : 0,
            "DoorWindow" or "Opening" => await ep.ReadBooleanStateAsync(ct).ConfigureAwait(false) ? 0 : 1,
            "Smoke" => await ep.ReadSmokeAlarmAsync(ct).ConfigureAwait(false) ? 1 : 0,
            "Motion" => await ep.ReadOccupiedAsync(ct).ConfigureAwait(false) ? 1 : 0,
            _ => null
        };

        private static string FormatMatterSensorValue(string type, double value) => type switch
        {
            "Current" => value.ToString("F2", CultureInfo.InvariantCulture),
            "Energy" => value.ToString("F3", CultureInfo.InvariantCulture),
            "Battery" or "Remaining" or "Humidity" or "Illuminance" or "Pressure" or "Flood" or "DoorWindow" or "Opening" or "Smoke" or "Motion" => value.ToString("F0", CultureInfo.InvariantCulture),
            _ => value.ToString("F1", CultureInfo.InvariantCulture)
        };

        private static readonly HashSet<string> _matterSensorsProbed = new(StringComparer.OrdinalIgnoreCase);

        private static bool IsMatterMeasurementSensorType(DeviceType type) =>
            type is DeviceType.TemperatureSensor or DeviceType.HumiditySensor or DeviceType.PressureSensor
                or DeviceType.IlluminanceSensor or DeviceType.Unknown;

        /// <summary>
        /// Gruppiert die Endpoints eines Nodes wie bei Shelly: Hauptgeräte plus Zusatzsensor-Quellen.
        /// Mit schaltbarem Endpoint hängen reine Mess-Endpoints am ersten schaltbaren Endpoint;
        /// bei reinen Sensorgeräten wird der erste Messsensor (Temperatur bevorzugt) Hauptgerät, weitere Messwerte Zusatzsensoren.
        /// Batterie von Endpoint 0 (PowerSource) wird dem ersten Hauptgerät zugeordnet.
        /// </summary>
        private static (List<MatterEndpointInfo> Mains, Dictionary<ushort, List<MatterEndpointInfo>> Extras) GroupMatterEndpoints(
            IReadOnlyList<MatterEndpointInfo> all, MatterEndpointInfo? root)
        {
            var functional = all.Where(e => IsMatterFunctionalType(e.Type)).ToList();
            MatterEndpointInfo? host;
            List<MatterEndpointInfo> attached;
            if (functional.Count > 0)
            {
                host = functional[0];
                attached = all.Where(e => !IsMatterFunctionalType(e.Type) && IsMatterMeasurementOnly(e)).ToList();
            }
            else
            {
                var measurement = all.Where(e => IsMatterMeasurementSensorType(e.Type) && e.ServerClusters.Any(MatterSensorClusters.Contains)).ToList();
                host = measurement.FirstOrDefault(e => e.Type == DeviceType.TemperatureSensor)
                    ?? measurement.FirstOrDefault(e => e.Type != DeviceType.Unknown)
                    ?? all.FirstOrDefault(e => e.Type != DeviceType.Unknown);
                attached = measurement.Where(e => e != host).ToList();
            }

            var mains = all.Except(attached).Where(e => e.Type != DeviceType.Unknown || all.Count == 1).ToList();
            if (mains.Count == 0)
                mains = [all[0]];
            host ??= mains[0];
            if (!mains.Contains(host))
                host = mains[0];
            if (FindLinkedLight(all, host) is { } linkedLight)
                mains.Remove(linkedLight);

            var extras = new Dictionary<ushort, List<MatterEndpointInfo>> { [host.EndpointId] = attached };
            if (root is not null && root.ServerClusters.Contains(MatterClusterId.PowerSource))
                extras[host.EndpointId].Add(root);
            return (mains, extras);
        }

        /// <summary>Zweiter Lichtbereich eines Geräts (z. B. Govee-Lampen mit zwei Zonen): genau zwei Lichter gleichen Typs.</summary>
        private static MatterEndpointInfo? FindLinkedLight(IEnumerable<MatterEndpointInfo> all, MatterEndpointInfo host)
        {
            static bool IsLight(DeviceType t) => t is DeviceType.Light or DeviceType.Dimmer or DeviceType.LightRGB or DeviceType.LightCT or DeviceType.LightRGBCT;
            if (!IsLight(host.Type))
                return null;
            var lights = all.Where(e => IsLight(e.Type)).ToList();
            return lights.Count == 2 && lights.All(l => l.Type == host.Type) ? lights.FirstOrDefault(l => l.EndpointId != host.EndpointId) : null;
        }

        /// <summary>Haupt-Endpoint plus verknüpfte Lichtbereiche.</summary>
        internal static IEnumerable<ushort> MatterEndpointIds(DeviceItem device)
        {
            yield return device.MatterEndpointId;
            if (string.IsNullOrEmpty(device.MatterLinkedEndpoints))
                yield break;
            foreach (var part in device.MatterLinkedEndpoints.Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (ushort.TryParse(part, out var id) && id != device.MatterEndpointId)
                    yield return id;
        }

        private static async Task<MatterEndpointInfo?> ReadMatterRootInfoAsync(MatterEndpoint root, CancellationToken ct)
        {
            try
            {
                var servers = await root.ReadServerListAsync(ct).ConfigureAwait(false);
                return new MatterEndpointInfo(0, DeviceType.Unknown, [], servers);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        /// <summary>Einmalige Nacherkennung der Zusatzsensoren für bereits eingebundene Matter-Geräte ohne Sensorliste.
        /// Bereits separat angelegte Mess-Endpoints werden dabei in das Hauptgerät zusammengeführt.</summary>
        private static async Task EnsureMatterSensorsAsync(DeviceItem device, IPEndPoint address, CancellationToken token)
        {
            lock (_lockObject)
            {
                string? mainType = MatterMainSensorType(device.Type);
                if (device.Sensors.Any(s => s.Type != mainType) || !_matterSensorsProbed.Add(device.Identifier))
                    return;
            }
            try
            {
                var controller = MatterService.Controller;
                var parts = await controller.ExecuteAsync(device.MatterNodeId, address, 0, ep => ep.ReadPartsListAsync(token), null, token).ConfigureAwait(false);
                var root = await controller.ExecuteAsync(device.MatterNodeId, address, 0, ep => ReadMatterRootInfoAsync(ep, token), null, token).ConfigureAwait(false);
                if (root is null)
                {
                    lock (_lockObject)
                        _matterSensorsProbed.Remove(device.Identifier);
                    return;
                }

                var all = new List<MatterEndpointInfo>();
                var ids = parts.Where(e => e != 0).Append(device.MatterEndpointId).Distinct().OrderBy(e => e);
                foreach (var epId in ids)
                {
                    try
                    {
                        var info = await controller.ExecuteAsync(device.MatterNodeId, address, epId,
                            ep => DetectMatterEndpointAsync(ep, token), null, token).ConfigureAwait(false);
                        if (info.Type != DeviceType.Unknown || info.ServerClusters.Any(MatterSensorClusters.Contains))
                            all.Add(info);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); }
                }
                var main = all.FirstOrDefault(e => e.EndpointId == device.MatterEndpointId);
                if (main is null)
                    return;

                var (mains, extras) = GroupMatterEndpoints(all, root);
                if (!mains.Contains(main))
                    return; // wird vom Hauptgerät übernommen

                var sources = new List<MatterEndpointInfo> { main };
                if (extras.TryGetValue(main.EndpointId, out var more))
                    sources.AddRange(more);

                var sensors = BuildMatterSensors(sources, main);
                var merged = new List<string>();
                lock (_lockObject)
                {
                    foreach (var s in sensors)
                    {
                        SensorWarningDefaults.ApplyDefaults(s, SensorWarningDefaults.IsTechnicalDeviceType(device.Type));
                        device.Sensors.Add(s);
                    }
                    foreach (var extra in more ?? [])
                    {
                        if (extra.EndpointId == 0)
                            continue;
                        string extraId = MatterIdentifier(device.MatterFabricId, device.MatterNodeId, extra.EndpointId);
                        if (_devices.Any(d => d.Identifier == extraId))
                            merged.Add(extraId);
                    }
                    if (sensors.Count > 0)
                        _saveRequired = true;
                }
                foreach (var id in merged)
                    RemoveDevice(id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lock (_lockObject)
                    _matterSensorsProbed.Remove(device.Identifier);
                global::Launcher21.AppLog.Swallowed(ex);
            }
            catch (OperationCanceledException)
            {
                lock (_lockObject)
                    _matterSensorsProbed.Remove(device.Identifier);
                throw;
            }
        }

        /// <summary>
        /// Stellt sicher, dass reine Matter-Sensorgeräte ihren Hauptsensor als echtes SensorItem (Id = Endpoint) führen,
        /// damit Warn-/Default-Einstellungen dauerhaft erhalten bleiben und der Wert beim Polling gelesen wird.
        /// Ein vom Einstellungsdialog angelegter Platzhalter (Id 0) wird dabei übernommen.
        /// </summary>
        private static void EnsureMatterMainSensor(DeviceItem device)
        {
            string? mainType = MatterMainSensorType(device.Type);
            if (mainType is null)
                return;
            lock (_lockObject)
            {
                device.Sensors ??= new List<SensorItem>();
                int epId = device.MatterEndpointId;
                if (device.Sensors.Any(s => s.Type == mainType && s.Id == epId))
                    return;

                var placeholder = device.Sensors.FirstOrDefault(s => s.Type == mainType && s.Id == 0 && epId != 0);
                if (placeholder is not null)
                {
                    placeholder.Id = epId;
                }
                else
                {
                    var main = new SensorItem
                    {
                        Id = epId,
                        Type = mainType,
                        Value = string.Empty,
                        Unit = mainType switch { "Temperature" => "°C", "Humidity" => "%", "Pressure" => " hPa", "Illuminance" => " lx", _ => string.Empty },
                        ShowOnDeviceTile = true,
                        IsDefaultSensor = !device.IsLight && !device.Sensors.Any(s => s.IsDefaultSensor)
                    };
                    SensorWarningDefaults.ApplyDefaults(main, false);
                    device.Sensors.Insert(0, main);
                }
                _saveRequired = true;
            }
        }

        /// <summary>Liest alle Zusatzsensoren eines Matter-Geräts und erzeugt/entfernt virtuelle Sensorkacheln (ShowAsTile).</summary>
        private static async Task<bool> PollMatterSensorsAsync(DeviceItem device, IPEndPoint address, CancellationToken token)
        {
            await EnsureMatterSensorsAsync(device, address, token).ConfigureAwait(false);
            EnsureMatterMainSensor(device);
            var sensors = device.Sensors;
            if (sensors is null || sensors.Count == 0)
                return false;

            var values = new Dictionary<SensorItem, double>();
            foreach (var group in sensors.ToList().GroupBy(s => (ushort)s.Id))
            {
                try
                {
                    await MatterService.Controller.ExecuteAsync(device.MatterNodeId, address, group.Key, async ep =>
                    {
                        foreach (var sensor in group)
                        {
                            try
                            {
                                var v = await ReadMatterSensorAsync(ep, sensor.Type, token).ConfigureAwait(false);
                                if (v.HasValue)
                                    values[sensor] = v.Value;
                            }
                            catch (Exception ex) when (ex is not (TimeoutException or OperationCanceledException or ObjectDisposedException))
                            {
                                global::Launcher21.AppLog.Swallowed(ex);
                            }
                        }
                        return true;
                    }, null, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); }
            }

            bool changed = false;
            lock (_lockObject)
            {
                foreach (var (sensor, v) in values)
                {
                    string value = FormatMatterSensorValue(sensor.Type, v);
                    if (DeviceItem.ReportSensorValue(sensor, value))
                        changed = true;
                }
            }

            foreach (var sensor in sensors.ToList())
            {
                string virtualId = $"{device.MACAddress}_{sensor.Type}_{sensor.Id}";
                if (sensor.ShowAsTile && !string.IsNullOrEmpty(sensor.Value))
                    ProcessMatterSensorDevice(device, sensor, virtualId);
                else if (!sensor.ShowAsTile)
                    RemoveDevice(virtualId);
            }
            return changed;
        }

        private static DeviceType MatterSensorDeviceType(string sensorType) => SensorTypes.ToDeviceType(sensorType);

        /// <summary>Matter-Pendant zu ProcessSensorDevice: virtuelles Sensorgerät erzeugen bzw. aktualisieren.</summary>
        private static void ProcessMatterSensorDevice(DeviceItem parent, SensorItem sensor, string virtualId)
        {
            bool notify = false;
            string? updatedId = null;
            lock (_lockObject)
            {
                var deviceType = MatterSensorDeviceType(sensor.Type);
                string sensorValue = string.IsNullOrEmpty(sensor.Unit) ? sensor.Value : sensor.FullValue;
                var existing = _devices.Find(x => x.Identifier == virtualId);
                if (existing is null)
                {
                    var savedInfo = _devicesInfo.Find(x => x.Identifier == virtualId);
                    string category = sensor.DeviceCategory != "sensor"
                        ? sensor.DeviceCategory
                        : (!string.IsNullOrEmpty(savedInfo?.DeviceCategory) ? savedInfo.DeviceCategory : "sensor");

                    var item = new DeviceItem(
                        identifier: virtualId,
                        networkName: parent.NetworkName,
                        networkAddress: parent.NetworkAddress,
                        macAddress: virtualId,
                        label: GetSensorDisplayName(sensor),
                        category: category,
                        sortPosition: savedInfo?.SortPosition ?? _devices.Count + 1,
                        favorite: savedInfo?.Favorite ?? false,
                        favoriteSortPosition: savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                        favoriteButtonShow: true,
                        calls: savedInfo?.Calls ?? 0,
                        hide: savedInfo?.Hide ?? false,
                        isSelected: true,
                        on: false,
                        lightColor: Android.Graphics.Color.Transparent,
                        lightBrightness: 0,
                        wifiSSID: parent.WifiSSID)
                    {
                        SourceType = DeviceSourceType.Matter,
                        Type = deviceType,
                        IsOnline = true,
                        IsNameCustomized = savedInfo?.IsNameCustomized ?? false,
                        MatterNodeId = parent.MatterNodeId,
                        MatterFabricId = parent.MatterFabricId,
                        MatterPort = parent.MatterPort,
                        MatterEndpointId = (ushort)sensor.Id
                    };
                    item.ApplySensorState(sensor, sensorValue, isOnline: true);

                    if (sensor.DeviceGroup != DeviceGroup.None)
                        item.Group = sensor.DeviceGroup;
                    else if (!string.IsNullOrEmpty(savedInfo?.DeviceGroup))
                        item.Group = DevicesPersistence.ParseDeviceGroup(savedInfo.DeviceGroup);
                    if (!string.IsNullOrEmpty(savedInfo?.CustomGroupName))
                        item.CustomGroupName = savedInfo.CustomGroupName;

                    item.Sensors.Add(sensor);
                    AddDeviceItem(item);
                    _saveRequired = true;
                    notify = true;
                }
                else
                {
                    if (existing.ApplySensorState(sensor, sensorValue, parent.IsOnline))
                        updatedId = existing.ID;
                    if (existing.Sensors.Count == 0)
                        existing.Sensors.Add(sensor);
                    else if (existing.Sensors[0] != sensor && existing.Sensors[0].Value != sensor.Value)
                        existing.Sensors[0].Value = sensor.Value;
                }
            }

            if (notify)
                NotifyItemsBulkUpdated();
            else if (updatedId is not null)
            {
                _mainHandler.Post(() =>
                {
                    try { ItemUpdated?.Invoke(null, updatedId); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }

        private static async Task<DeviceItem?> FinishMatterCommissioningAsync(MatterController controller, MatterCommissioningResult result, MatterMrpParameters? mrp, string? label, CancellationToken ct)
        {
            var allEndpoints = await DetectMatterEndpointsAsync(controller, result, mrp, ct).ConfigureAwait(false);
            var root = await controller.GetEndpointAsync(result.NodeId, result.OperationalEndpoint, 0, mrp, ct).ConfigureAwait(false);

            // Reine Mess-Endpoints
            var rootInfo = await ReadMatterRootInfoAsync(root, ct).ConfigureAwait(false);
            var (endpoints, extras) = GroupMatterEndpoints(allEndpoints, rootInfo);

            string baseName = label ?? await root.ReadNodeLabelAsync(ct).ConfigureAwait(false) ?? await root.ReadProductNameAsync(ct).ConfigureAwait(false) ?? "Matter";
            string address = result.OperationalEndpoint.Address.ToString();
            string? mac = null;
            try { mac = string.Join(";", await root.ReadHardwareAddressesAsync(ct).ConfigureAwait(false)); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            string? vendor = null;
            try { vendor = await root.ReadVendorNameAsync(ct).ConfigureAwait(false); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            var created = new List<DeviceItem>();
            foreach (var ep in endpoints)
            {
                string name = baseName;
                if (endpoints.Count > 1)
                {
                    string suffix = ep.DeviceTypes.Select(t => MatterDeviceTypes.TryGetName(t, out var n) ? n : null).FirstOrDefault(n => n is not null)
                        ?? ep.Type.ToString();
                    if (endpoints.Count(e => e.Type == ep.Type) > 1)
                        suffix += " " + (endpoints.Where(e => e.Type == ep.Type).ToList().IndexOf(ep) + 1);
                    name = $"{baseName} {suffix}";
                }

                string id = MatterIdentifier(result.FabricId, result.NodeId, ep.EndpointId);
                string category = DevicesPersistence.MapDeviceTypeToCategory(ep.Type);

                DeviceItem newDevice;
                lock (_lockObject)
                {
                    var savedInfo = _devicesInfo.Find(x => x.Identifier == id);
                    newDevice = new DeviceItem(id, name, address, id, name, category,
                        savedInfo?.SortPosition ?? _devices.Count + 1, savedInfo?.Favorite ?? false,
                        savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                        true, savedInfo?.Calls ?? 0, savedInfo?.Hide ?? false, true, false,
                        Android.Graphics.Color.White, 254)
                    {
                        SourceType = DeviceSourceType.Matter,
                        Type = ep.Type,
                        WifiSSID = GetCurrentSSID(),
                        IsOnline = true,
                        MatterNodeId = result.NodeId,
                        MatterMac = string.IsNullOrEmpty(mac) ? null : mac,
                        MatterFabricId = result.FabricId,
                        MatterEndpointId = ep.EndpointId,
                        MatterPort = result.OperationalEndpoint.Port,
                        MatterLinkedEndpoints = FindLinkedLight(allEndpoints, ep) is { } linked ? linked.EndpointId.ToString() : null,
                        Manufacturer = vendor
                    };

                    var sensorSources = new List<MatterEndpointInfo> { ep };
                    if (extras.TryGetValue(ep.EndpointId, out var more))
                        sensorSources.AddRange(more);
                    var savedSensors = savedInfo?.Sensors;
                    foreach (var sensor in BuildMatterSensors(sensorSources, ep))
                    {
                        var saved = savedSensors?.FirstOrDefault(s => s.Id == sensor.Id && s.Type == sensor.Type);
                        if (saved is null)
                            SensorWarningDefaults.ApplyDefaults(sensor, SensorWarningDefaults.IsTechnicalDeviceType(ep.Type));
                        newDevice.Sensors.Add(saved ?? sensor);
                    }
                }

                AddDeviceItem(newDevice);
                created.Add(newDevice);
            }

            _saveRequired = true;
            NotifyItemsBulkUpdated();
            return created.FirstOrDefault();
        }

        private static async Task PollMatterDevice(DeviceItem device, CancellationToken token)
        {
            var address = MatterAddress(device);
            if (address is null)
                return;

            // Virtuelle Sensorkacheln ({Parent}_{Type}_{Id}) werden vom Elterngerät aktualisiert
            if (device.Identifier.Contains('_'))
                return;

            // Schlafende Sensoren: Werte kommen per Subscription; Polling würde die Session durch Timeouts zerstören
            if (MatterMainSensorType(device.Type) is not null)
            {
                EnsureMatterMainSensor(device);
                EnsureMatterSubscription(device, address);
                return;
            }

            // Schaltbare Geräte: Zustand per Subscription; Polling nur als Rückfall, solange kein Abo aktiv ist
            if (IsMatterFunctionalType(device.Type))
            {
                EnsureMatterSubscription(device, address);
                if (IsMatterSubscriptionActive(device.MatterNodeId))
                {
                    await EnsureMatterSensorsAsync(device, address, token).ConfigureAwait(false);
                    return;
                }
            }

            var controller = MatterService.Controller;
            string? sensorValue = null;
            (double Value, string Unit, string Format)? reading = null;
            bool on = device.On;
            byte? level = null;
            int? mireds = null;
            double? setpoint = null;
            bool modesChanged = false;

            await controller.ExecuteAsync(device.MatterNodeId, address, device.MatterEndpointId, async ep =>
            {
                switch (device.Type)
                {
                    case DeviceType.Fan:
                        if (await ep.ReadFanPercentAsync(token).ConfigureAwait(false) is int fp)
                        {
                            on = fp > 0;
                            if (fp > 0) _matterFanPercent[device.ID] = fp;
                        }
                        break;
                    case DeviceType.Switch:
                    case DeviceType.Plug:
                    case DeviceType.Light:
                        on = await ep.ReadIsOnAsync(token).ConfigureAwait(false);
                        break;
                    case DeviceType.Dimmer:
                    case DeviceType.LightRGB:
                    case DeviceType.LightCT:
                    case DeviceType.LightRGBCT:
                        on = await ep.ReadIsOnAsync(token).ConfigureAwait(false);
                        level = await ep.ReadLevelPercentAsync(token).ConfigureAwait(false);
                        if (device.Type is DeviceType.LightCT or DeviceType.LightRGBCT)
                        {
                            try { mireds = await ep.ReadColorTemperatureMiredsAsync(token).ConfigureAwait(false); }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }
                        break;
                    case DeviceType.Cover:
                        var closed = await ep.ReadCoverClosedPercentAsync(token).ConfigureAwait(false);
                        if (closed.HasValue)
                        {
                            on = closed.Value < 100;
                            reading = (100 - closed.Value, "%", "0");
                        }
                        break;
                    case DeviceType.Lock:
                        if (await ep.ReadLockedAsync(token).ConfigureAwait(false) is bool locked) on = locked;
                        break;
                    case DeviceType.Valve:
                        if (await ep.ReadValveOpenAsync(token).ConfigureAwait(false) is bool open) on = open;
                        break;
                    case DeviceType.TemperatureSensor:
                        var t = await ep.ReadTemperatureCelsiusAsync(token).ConfigureAwait(false);
                        if (t.HasValue) reading = (t.Value, SensorTypes.GetCanonicalUnit(SensorTypes.Temperature), "0.#");
                        break;
                    case DeviceType.HumiditySensor:
                        var h = await ep.ReadHumidityPercentAsync(token).ConfigureAwait(false);
                        if (h.HasValue) reading = (h.Value, "%", "0.#");
                        break;
                    case DeviceType.MotionSensor:
                        on = await ep.ReadOccupiedAsync(token).ConfigureAwait(false);
                        sensorValue = on ? "1" : "0";
                        break;
                    case DeviceType.IlluminanceSensor:
                        var lux = await ep.ReadIlluminanceLuxAsync(token).ConfigureAwait(false);
                        if (lux.HasValue) reading = (lux.Value, "lx", "0");
                        break;
                    case DeviceType.FloodSensor:
                        on = await ep.ReadBooleanStateAsync(token).ConfigureAwait(false);
                        sensorValue = GetLocalizedSensorValue(DeviceType.FloodSensor, on ? "1" : "0");
                        break;
                    case DeviceType.DoorWindowSensor:
                    case DeviceType.OpeningSensor:
                        on = !await ep.ReadBooleanStateAsync(token).ConfigureAwait(false);
                        sensorValue = GetLocalizedSensorValue(device.Type, on ? "1" : "0");
                        break;
                    case DeviceType.SmokeSensor:
                        on = await ep.ReadSmokeAlarmAsync(token).ConfigureAwait(false);
                        sensorValue = GetLocalizedSensorValue(DeviceType.SmokeSensor, on ? "1" : "0");
                        break;
                    case DeviceType.TRV:
                        var lt = await ep.ReadThermostatTemperatureAsync(token).ConfigureAwait(false);
                        if (lt.HasValue) reading = (lt.Value, SensorTypes.GetCanonicalUnit(SensorTypes.Temperature), "0.#");
                        try { setpoint = await ep.ReadHeatingSetpointAsync(token).ConfigureAwait(false); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        try { modesChanged = await UpdateMatterThermostatModesAsync(device, ep, token).ConfigureAwait(false); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        if (!_matterTempRange.ContainsKey(device.ID))
                        {
                            try
                            {
                                if (await ep.ReadHeatSetpointLimitsAsync(token).ConfigureAwait(false) is { } lim)
                                    _matterTempRange[device.ID] = ((float)lim.Min, (float)lim.Max);
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }
                        break;
                    case DeviceType.PressureSensor:
                        var p = await ep.ReadPressureHpaAsync(token).ConfigureAwait(false);
                        if (p.HasValue) reading = (Math.Round(p.Value), "hPa", "0");
                        break;
                    case DeviceType.Button:
                        on = await ep.ReadSwitchPressedAsync(token).ConfigureAwait(false);
                        break;
                }
                return true;
            }, null, token).ConfigureAwait(false);

            bool sensorsChanged = await PollMatterSensorsAsync(device, address, token).ConfigureAwait(false);

            if (IsDeviceUpdating(device.ID))
                return;

            bool changed;
            lock (_lockObject)
            {
                changed = MarkDeviceOnlineInternal(device) | sensorsChanged | modesChanged;
                if (device.On != on) { device.On = on; changed = true; }
                if (level.HasValue && device.LightBrightness != (byte)Math.Max(1, level.Value * 254 / 100))
                {
                    device.LightBrightness = (byte)Math.Max(1, level.Value * 254 / 100);
                    changed = true;
                }
                if (mireds.HasValue)
                    changed |= ApplyReportedColorTemperature(device, mireds.Value);
                if (reading is { } r)
                    changed |= device.SetSensorReading(r.Value, r.Unit, r.Format);
                else if (sensorValue is not null)
                    changed |= device.SetSensorText(sensorValue);
                device.RegisterReport(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogMatterPoll, device.SensorValue,
                    string.Join(", ", (device.Sensors ?? []).Select(s => $"{s.Type}={(s.IsUnknown ? "?" : s.Value)}"))));
                if (setpoint.HasValue && Math.Abs(device.TargetTemperature - (float)setpoint.Value) >= 0.01f)
                {
                    device.TargetTemperature = (float)setpoint.Value;
                    changed = true;
                }
            }

            if (changed)
            {
                var deviceId = device.ID;
                _mainHandler.Post(() =>
                {
                    try { ItemUpdated?.Invoke(null, deviceId); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (float Min, float Max)> _matterTempRange = new();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _matterFanPercent = new();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, uint> _matterThermostatFeatures = new();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Current, string[] Modes)> _matterModes = new();

        internal static bool IsMatterFan(DeviceItem device) =>
            device.SourceType == DeviceSourceType.Matter && device.Type == DeviceType.Fan;

        private static int GetMatterFanPercent(string deviceId) =>
            _matterFanPercent.TryGetValue(deviceId, out var p) && p > 0 ? p : 100;

        private static void SetMatterFanPercent(string deviceId, int percent)
        {
            var device = GetDevice(deviceId);
            if (device is null) return;
            percent = Math.Clamp(percent, 0, 100);
            if (percent > 0) _matterFanPercent[deviceId] = percent;
            if (percent == 0) { SetPower(deviceId, false); return; }
            device.On = true;
            RunMatterAction(device, ep => ep.WriteFanPercentAsync(percent));
        }

        private static readonly (byte Mode, string Name, uint Feature)[] MatterSystemModes =
            [(4, "heat", 0x01), (3, "cool", 0x02), (1, "auto", 0x20)];

        private static async Task<bool> UpdateMatterThermostatModesAsync(DeviceItem device, MatterEndpoint ep, CancellationToken token)
        {
            if (!_matterThermostatFeatures.TryGetValue(device.ID, out var features))
                _matterThermostatFeatures[device.ID] = features = await ep.ReadThermostatFeatureMapAsync(token).ConfigureAwait(false);
            var modes = MatterSystemModes.Where(m => (features & m.Feature) != 0).ToArray();
            if (modes.Length < 2) return false;
            byte current = await ep.ReadSystemModeAsync(token).ConfigureAwait(false);
            string name = MatterSystemModes.FirstOrDefault(m => m.Mode == current).Name ?? "off";
            var names = modes.Select(m => m.Name).ToArray();
            bool changed = !_matterModes.TryGetValue(device.ID, out var old) || old.Current != name || !old.Modes.SequenceEqual(names);
            _matterModes[device.ID] = (name, names);
            return changed;
        }

        /// <summary>Übernimmt einen gemeldeten SystemMode in den Modus-Cache.</summary>
        private static bool ApplyMatterSystemMode(string deviceId, byte mode)
        {
            if (!_matterModes.TryGetValue(deviceId, out var entry)) return false;
            string name = MatterSystemModes.FirstOrDefault(m => m.Mode == mode).Name ?? "off";
            if (entry.Current == name) return false;
            _matterModes[deviceId] = (name, entry.Modes);
            return true;
        }

        private static void SetMatterSystemMode(DeviceItem device, string mode)
        {
            var entry = MatterSystemModes.FirstOrDefault(m => m.Name == mode);
            if (entry.Name is null) return;
            RunMatterAction(device, ep => ep.WriteSystemModeAsync(entry.Mode));
        }

        private static void RunMatterAction(DeviceItem device, Func<MatterEndpoint, Task> action)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var address = MatterAddress(device);
                    if (address is null) return;
                    await MatterService.Controller.ExecuteAsync(device.MatterNodeId, address, device.MatterEndpointId, async ep =>
                    {
                        await action(ep).ConfigureAwait(false);
                        return true;
                    }).ConfigureAwait(false);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private static async Task SetMatterDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags)
        {
            try
            {
                var address = MatterAddress(device);
                if (address is null)
                    return;

                var controller = MatterService.Controller;
                bool on = device.On;
                byte percent = (byte)Math.Clamp(device.LightBrightness * 100 / 254, 1, 100);
                var color = device.LightColor;

                foreach (var epId in MatterEndpointIds(device))
                await controller.ExecuteAsync(device.MatterNodeId, address, epId, async ep =>
                {
                    if (device.Type == DeviceType.TRV)
                    {
                        if (changeFlags.HasFlag(DeviceChangeFlags.TargetTemperature))
                            await ep.WriteHeatingSetpointAsync(device.TargetTemperature).ConfigureAwait(false);
                        return true;
                    }

                    if (device.Type == DeviceType.Fan)
                    {
                        if (!on) await ep.WriteFanModeAsync(0).ConfigureAwait(false);
                        else await ep.WriteFanPercentAsync(GetMatterFanPercent(device.ID)).ConfigureAwait(false);
                        return true;
                    }

                    if (device.Type == DeviceType.Lock)
                    {
                        if (on) await ep.LockAsync().ConfigureAwait(false);
                        else await ep.UnlockAsync().ConfigureAwait(false);
                        return true;
                    }

                    if (device.Type == DeviceType.Valve)
                    {
                        if (on) await ep.OpenValveAsync().ConfigureAwait(false);
                        else await ep.CloseValveAsync().ConfigureAwait(false);
                        return true;
                    }

                    if (device.Type == DeviceType.Cover)
                    {
                        if (changeFlags.HasFlag(DeviceChangeFlags.CoverPosition))
                        {
                            await ep.SetCoverPositionAsync((byte)Math.Clamp(100 - device.CoverPosition, 0, 100)).ConfigureAwait(false);
                            return true;
                        }
                        if (on) await ep.OpenCoverAsync().ConfigureAwait(false);
                        else await ep.CloseCoverAsync().ConfigureAwait(false);
                        return true;
                    }

                    if (device.Type is not (DeviceType.Switch or DeviceType.Plug or DeviceType.Light or DeviceType.Dimmer
                        or DeviceType.LightRGB or DeviceType.LightCT or DeviceType.LightRGBCT or DeviceType.Unknown))
                        return true;

                    if (!on)
                    {
                        await ep.OffAsync().ConfigureAwait(false);
                        return true;
                    }

                    await ep.OnAsync().ConfigureAwait(false);
                    bool dimmable = device.Type is DeviceType.Dimmer or DeviceType.LightRGB or DeviceType.LightCT or DeviceType.LightRGBCT;
                    if (dimmable && changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                        await ep.SetLevelAsync(percent).ConfigureAwait(false);

                    if (device.Type is DeviceType.LightCT or DeviceType.LightRGBCT
                        && changeFlags.HasFlag(DeviceChangeFlags.ColorTemperature) && device.LightColorTemperature > 0)
                        await ep.SetColorTemperatureMiredsAsync(device.LightColorTemperature).ConfigureAwait(false);

                    if (device.Type is DeviceType.LightRGB or DeviceType.LightRGBCT && changeFlags.HasFlag(DeviceChangeFlags.Color))
                    {
                        var caps = await ep.ReadColorCapabilitiesAsync().ConfigureAwait(false);
                        if (caps is null || (caps.Value & MatterDeviceMapper.ColorCapHueSaturation) != 0)
                        {
                            var hsv = new float[3];
                            Android.Graphics.Color.ColorToHSV(color, hsv);
                            await ep.SetHueSaturationAsync((byte)Math.Clamp(hsv[0] / 360f * 254f, 0, 254), (byte)Math.Clamp(hsv[1] * 254f, 0, 254)).ConfigureAwait(false);
                        }
                        else
                        {
                            var (cx, cy) = MatterEndpoint.RgbToXy(color.R, color.G, color.B);
                            await ep.SetColorXyAsync(cx, cy).ConfigureAwait(false);
                        }
                    }
                    return true;
                }).ConfigureAwait(false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
