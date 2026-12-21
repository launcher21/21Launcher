using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Ermittelt lesbare Gerätenamen per SSDP/UPnP und einfacher HTTP-Abfrage (nur lokales Netz).</summary>
    public static class MatterDeviceIdentifier
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };

        private static readonly Regex LocationRegex = new(@"^LOCATION:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex TitleRegex = new(@"<title[^>]*>\s*(.*?)\s*</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        /// <summary>Sendet M-SEARCH und liefert Namen (friendlyName/Hersteller/Modell) je Absender-IP.</summary>
        public static async Task<Dictionary<string, string>> ScanSsdpAsync(TimeSpan duration, CancellationToken ct)
        {
            var locations = new Dictionary<string, string>();
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
                var request = Encoding.ASCII.GetBytes(
                    "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: ssdp:all\r\n\r\n");
                var target = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
                await udp.SendAsync(request, request.Length, target).ConfigureAwait(false);
                await udp.SendAsync(request, request.Length, target).ConfigureAwait(false);

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(duration);
                try
                {
                    while (true)
                    {
                        var r = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                        var m = LocationRegex.Match(Encoding.ASCII.GetString(r.Buffer));
                        if (!m.Success)
                            continue;
                        string ip = r.RemoteEndPoint.Address.ToString();
                        string loc = m.Groups[1].Value;
                        if (!locations.ContainsKey(loc))
                            locations[loc] = ip;
                    }
                }
                catch (OperationCanceledException) { }
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
            }

            var names = new Dictionary<string, string>();
            var tasks = locations.Select(async kv => (Ip: kv.Value, Name: await FetchDescriptionNameAsync(kv.Key, ct).ConfigureAwait(false))).ToList();
            foreach (var (ip, name) in await Task.WhenAll(tasks).ConfigureAwait(false))
            {
                if (!string.IsNullOrWhiteSpace(name) && !names.ContainsKey(ip))
                    names[ip] = name;
            }
            return names;
        }

        private static async Task<string?> FetchDescriptionNameAsync(string url, CancellationToken ct)
        {
            try
            {
                string xml = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
                var doc = XDocument.Parse(xml);
                string? Get(string n) => doc.Descendants().FirstOrDefault(e => e.Name.LocalName == n)?.Value.Trim();
                string? friendly = Get("friendlyName");
                string? maker = Get("manufacturer");
                string? model = Get("modelName");

                string extra = string.Join(' ', new[] { maker, model }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (string.IsNullOrWhiteSpace(friendly))
                    return string.IsNullOrWhiteSpace(extra) ? null : extra;
                if (string.IsNullOrWhiteSpace(extra) || friendly.Contains(extra, StringComparison.OrdinalIgnoreCase))
                    return friendly;
                return $"{friendly} ({extra})";
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return null;
            }
        }

        /// <summary>Govee-LAN-Scan (UDP 4001/4002): liefert "Govee {SKU}" je Absender-IP.</summary>
        public static async Task<Dictionary<string, string>> ScanGoveeAsync(TimeSpan duration, CancellationToken ct)
        {
            var names = new Dictionary<string, string>();
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, 4002));
                var request = Encoding.UTF8.GetBytes("{\"msg\":{\"cmd\":\"scan\",\"data\":{\"account_topic\":\"reserve\"}}}");
                await udp.SendAsync(request, request.Length, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 4001)).ConfigureAwait(false);

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(duration);
                try
                {
                    while (true)
                    {
                        var r = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                        var m = SkuRegex.Match(Encoding.UTF8.GetString(r.Buffer));
                        if (m.Success)
                            names[r.RemoteEndPoint.Address.ToString()] = $"Govee {m.Groups[1].Value}";
                    }
                }
                catch (OperationCanceledException) { }
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
            }
            return names;
        }

        /// <summary>Löst den mDNS-Hostnamen (z. B. "ABC.local") per A-Record-Abfrage zu einer IPv4-Adresse auf.</summary>
        public static async Task<IPAddress?> ResolveIpv4ByMdnsAsync(string hostname, CancellationToken ct)
        {
            try
            {
                string host = hostname.TrimEnd('.');
                if (string.IsNullOrEmpty(host))
                    return null;
                if (!host.Contains('.'))
                    host += ".local";

                var query = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
                foreach (var label in host.Split('.'))
                {
                    var bytes = Encoding.UTF8.GetBytes(label);
                    query.Add((byte)bytes.Length);
                    query.AddRange(bytes);
                }
                query.AddRange([0, 0, 1, 0x80, 1]);
                var data = query.ToArray();

                using var udp = new UdpClient(AddressFamily.InterNetwork);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(1.5));
                var target = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);
                await udp.SendAsync(data, data.Length, target).ConfigureAwait(false);
                try
                {
                    while (true)
                    {
                        var r = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                        var ip = ParseARecord(r.Buffer, host);
                        if (ip != null)
                            return ip;
                    }
                }
                catch (OperationCanceledException) { }
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
            }
            return null;
        }

        private static IPAddress? ParseARecord(byte[] b, string host)
        {
            if (b.Length < 12)
                return null;
            int qd = (b[4] << 8) | b[5];
            int records = ((b[6] << 8) | b[7]) + ((b[8] << 8) | b[9]) + ((b[10] << 8) | b[11]);
            int pos = 12;
            for (int i = 0; i < qd; i++)
            {
                ReadDnsName(b, ref pos);
                pos += 4;
            }
            for (int i = 0; i < records && pos + 10 <= b.Length; i++)
            {
                string name = ReadDnsName(b, ref pos);
                if (pos + 10 > b.Length)
                    break;
                int type = (b[pos] << 8) | b[pos + 1];
                int rdLen = (b[pos + 8] << 8) | b[pos + 9];
                pos += 10;
                if (pos + rdLen > b.Length)
                    break;
                if (type == 1 && rdLen == 4 && name.Equals(host, StringComparison.OrdinalIgnoreCase))
                    return new IPAddress(b[pos..(pos + 4)]);
                pos += rdLen;
            }
            return null;
        }

        private static string ReadDnsName(byte[] b, ref int pos)
        {
            var sb = new StringBuilder();
            int p = pos;
            bool jumped = false;
            int guard = 0;
            while (p < b.Length && guard++ < 64)
            {
                int len = b[p];
                if (len == 0)
                {
                    if (!jumped) pos = p + 1;
                    return sb.ToString().TrimEnd('.');
                }
                if ((len & 0xC0) == 0xC0)
                {
                    if (p + 1 >= b.Length) break;
                    int target = ((len & 0x3F) << 8) | b[p + 1];
                    if (!jumped) pos = p + 2;
                    jumped = true;
                    p = target;
                    continue;
                }
                if (p + 1 + len > b.Length) break;
                sb.Append(Encoding.UTF8.GetString(b, p + 1, len)).Append('.');
                p += len + 1;
            }
            if (!jumped) pos = b.Length;
            return sb.ToString().TrimEnd('.');
        }

        private static readonly Regex SkuRegex = new("\"sku\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Amazon-Echo-Signatur: Spotify-Connect-Port 4070 und Port 55443 gleichzeitig offen.</summary>
        public static async Task<bool> IsAmazonEchoAsync(IPAddress ip, CancellationToken ct)
        {
            var results = await Task.WhenAll(IsPortOpenAsync(ip, 4070, ct), IsPortOpenAsync(ip, 55443, ct)).ConfigureAwait(false);
            return results[0] && results[1];
        }

        private static async Task<bool> IsPortOpenAsync(IPAddress ip, int port, CancellationToken ct)
        {
            try
            {
                using var client = new TcpClient(ip.AddressFamily);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromMilliseconds(600));
                await client.ConnectAsync(ip, port, cts.Token).ConfigureAwait(false);
                return client.Connected;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Fragt gängige lokale Geräte-APIs ab (Shelly, WLED, Hue, Tasmota) und liefert Name/Modell.</summary>
        public static async Task<string?> ProbeDeviceApiAsync(IPAddress ip, CancellationToken ct)
        {
            string host = ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();
            string[] paths = ["/shelly", "/json/info", "/api/config", "/cm?cmnd=DeviceName"];
            foreach (var path in paths)
            {
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromSeconds(1.2));
                    string json = await Http.GetStringAsync($"http://{host}{path}", cts.Token).ConfigureAwait(false);
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
                        continue;
                    string? Get(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;

                    string? name = path switch
                    {
                        "/shelly" => Join("Shelly", Get("name"), Get("model") ?? Get("type") ?? Get("app")),
                        "/json/info" => Join(Get("brand") ?? "WLED", Get("name"), null),
                        "/api/config" => Join("Hue", Get("name"), Get("modelid")),
                        _ => root.TryGetProperty("DeviceName", out var dn) && dn.ValueKind == System.Text.Json.JsonValueKind.String
                            ? Join("Tasmota", dn.GetString(), null) : null
                    };
                    if (!string.IsNullOrWhiteSpace(name))
                        return name;
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
            return null;

            static string? Join(string brand, string? name, string? model)
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(name) && !name.Equals(brand, StringComparison.OrdinalIgnoreCase)) parts.Add(name);
                if (!string.IsNullOrWhiteSpace(model)) parts.Add(model);
                string extra = string.Join(' ', parts);
                if (extra.Length == 0) return null;
                return extra.Contains(brand, StringComparison.OrdinalIgnoreCase) ? extra : $"{brand} {extra}";
            }
        }

        /// <summary>Ruft http://IP/ ab und liest den HTML-Titel bzw. den Server-Header.</summary>
        public static async Task<string?> ProbeHttpAsync(IPAddress ip, CancellationToken ct)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(1.5));
                string host = ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();
                using var resp = await Http.GetAsync($"http://{host}/", HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);

                string body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
                if (body.Length > 32768)
                    body = body[..32768];
                var m = TitleRegex.Match(body);
                if (m.Success)
                {
                    string title = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
                    if (title.Length > 0 && title.Length <= 80 && !title.Equals("index", StringComparison.OrdinalIgnoreCase))
                        return title;
                }
                if (resp.Headers.Server.Count > 0)
                {
                    string server = resp.Headers.Server.ToString().Trim();
                    if (server.Length > 0)
                        return server.Length > 60 ? server[..60] : server;
                }
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
            }
            return null;
        }
    }
}
