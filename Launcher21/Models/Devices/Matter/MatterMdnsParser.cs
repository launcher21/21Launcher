using System.Globalization;
using System.Net;

namespace Launcher21.Models.Devices.Matter
{
    public sealed class MatterCommissionableInfo
    {
        public string Instance { get; set; } = string.Empty;
        public string Hostname { get; set; } = string.Empty;
        public List<IPAddress> Addresses { get; set; } = new();
        public int Port { get; set; } = MatterUdpTransport.DefaultPort;
        public ushort Discriminator { get; set; }
        public ushort VendorId { get; set; }
        public ushort ProductId { get; set; }
        public bool CommissioningMode { get; set; }
        public uint DeviceType { get; set; }
        public string? DeviceName { get; set; }
        public MatterMrpParameters Mrp { get; set; } = MatterMrpParameters.Default;
    }

    public sealed class MatterOperationalInfo
    {
        public string Instance { get; set; } = string.Empty;
        public string Hostname { get; set; } = string.Empty;
        public ulong CompressedFabricId { get; set; }
        public ulong NodeId { get; set; }
        public List<IPAddress> Addresses { get; set; } = new();
        public int Port { get; set; } = MatterUdpTransport.DefaultPort;
        public MatterMrpParameters Mrp { get; set; } = MatterMrpParameters.Default;
    }

    /// <summary>Reine Parser-Logik für Matter-mDNS-Einträge (ohne Android-Abhängigkeit, daher testbar).</summary>
    public static class MatterMdnsParser
    {
        private const int MaxIntervalMs = 3_600_000;

        public static Dictionary<string, string> ParseTxt(IEnumerable<string>? txt)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (txt == null)
                return result;

            foreach (var entry in txt)
            {
                if (string.IsNullOrEmpty(entry))
                    continue;
                int eq = entry.IndexOf('=');
                if (eq <= 0)
                    result[entry] = string.Empty;
                else
                    result[entry[..eq]] = entry[(eq + 1)..];
            }
            return result;
        }

        public static bool TryParseOperationalInstance(string? instance, out ulong compressedFabricId, out ulong nodeId)
        {
            compressedFabricId = 0;
            nodeId = 0;
            if (string.IsNullOrEmpty(instance))
                return false;

            int dash = instance.IndexOf('-');
            if (dash != 16 || instance.Length != 33)
                return false;

            return ulong.TryParse(instance.AsSpan(0, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out compressedFabricId)
                && ulong.TryParse(instance.AsSpan(17, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out nodeId);
        }

        public static bool TryParseVendorProduct(string? vp, out ushort vendorId, out ushort productId)
        {
            vendorId = 0;
            productId = 0;
            if (string.IsNullOrEmpty(vp))
                return false;

            var parts = vp.Split('+');
            if (!ushort.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out vendorId))
                return false;
            if (parts.Length > 1)
                ushort.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out productId);
            return true;
        }

        public static MatterMrpParameters ParseMrp(IReadOnlyDictionary<string, string> txt)
        {
            int idle = ReadInterval(txt, "SII", MatterMrpParameters.Default.IdleIntervalMs);
            int active = ReadInterval(txt, "SAI", MatterMrpParameters.Default.ActiveIntervalMs);
            int threshold = ReadInterval(txt, "SAT", MatterMrpParameters.Default.ActiveThresholdMs);
            return new MatterMrpParameters { IdleIntervalMs = idle, ActiveIntervalMs = active, ActiveThresholdMs = threshold };
        }

        public static MatterCommissionableInfo ParseCommissionable(string instance, string hostname, int port, IEnumerable<IPAddress> addresses, IEnumerable<string>? txtEntries)
        {
            var txt = ParseTxt(txtEntries);
            var info = new MatterCommissionableInfo
            {
                Instance = instance,
                Hostname = hostname,
                Port = port,
                Addresses = addresses.ToList(),
                Mrp = ParseMrp(txt)
            };

            if (txt.TryGetValue("D", out var d) && ushort.TryParse(d, NumberStyles.Integer, CultureInfo.InvariantCulture, out var disc))
                info.Discriminator = disc;
            if (txt.TryGetValue("VP", out var vp) && TryParseVendorProduct(vp, out var vid, out var pid))
            {
                info.VendorId = vid;
                info.ProductId = pid;
            }
            if (txt.TryGetValue("CM", out var cm))
                info.CommissioningMode = cm != "0" && cm.Length > 0;
            if (txt.TryGetValue("DT", out var dt) && uint.TryParse(dt, NumberStyles.Integer, CultureInfo.InvariantCulture, out var deviceType))
                info.DeviceType = deviceType;
            if (txt.TryGetValue("DN", out var dn) && dn.Length > 0)
                info.DeviceName = dn;
            return info;
        }

        public static MatterOperationalInfo? ParseOperational(string instance, string hostname, int port, IEnumerable<IPAddress> addresses, IEnumerable<string>? txtEntries)
        {
            if (!TryParseOperationalInstance(instance, out var cfid, out var nodeId))
                return null;

            return new MatterOperationalInfo
            {
                Instance = instance,
                Hostname = hostname,
                Port = port,
                Addresses = addresses.ToList(),
                CompressedFabricId = cfid,
                NodeId = nodeId,
                Mrp = ParseMrp(ParseTxt(txtEntries))
            };
        }

        private static int ReadInterval(IReadOnlyDictionary<string, string> txt, string key, int fallback)
        {
            if (txt.TryGetValue(key, out var text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0)
                return Math.Min(value, MaxIntervalMs);
            return fallback;
        }
    }
}
