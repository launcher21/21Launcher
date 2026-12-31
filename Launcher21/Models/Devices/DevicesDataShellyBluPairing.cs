using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        private const int BluPairingScanSeconds = 25;

        private static int _activeBluScans;

        /// <summary>True while at least one Shelly gateway is scanning for BLU devices.</summary>
        public static bool IsBluPairingActive => Volatile.Read(ref _activeBluScans) > 0;

        /// <summary>
        /// Lets a Shelly gateway scan for nearby Shelly BLU devices (BTHome.StartDeviceDiscovery),
        /// adds newly found devices and their sensors to the gateway and afterwards
        /// imports them via ScanGatewayForNewBluetoothDevicesAsync.
        /// </summary>
        private static async Task PairNewBluDevicesAsync(DeviceItem gateway, CancellationToken token)
        {
            try
            {
                var discovered = await ListenForBluDevicesAsync(gateway.NetworkAddress, token);
                if (discovered.Count > 0)
                {
                    // Pairing must not be aborted when the discovery window ends
                    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                    foreach (var addr in discovered)
                    {
                        int? id = await AddBluDeviceAsync(client, gateway.NetworkAddress, addr, CancellationToken.None);
                        if (id is not null)
                            await AddBluDeviceSensorsAsync(client, gateway.NetworkAddress, addr, id.Value, CancellationToken.None);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            await ScanGatewayForNewBluetoothDevicesAsync(gateway);
        }

        private static async Task<HashSet<string>> ListenForBluDevicesAsync(string networkAddress, CancellationToken token)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Interlocked.Increment(ref _activeBluScans);
            try
            {
                await ListenForBluDevicesCoreAsync(networkAddress, result, token);
            }
            finally
            {
                Interlocked.Decrement(ref _activeBluScans);
            }
            return result;
        }

        private static async Task ListenForBluDevicesCoreAsync(string networkAddress, HashSet<string> result, CancellationToken token)
        {
            string addr = networkAddress.TrimEnd('/');
            addr = addr.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                ? "ws://" + addr["http://".Length..]
                : "ws://" + addr;

            using var scanCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            scanCts.CancelAfter(TimeSpan.FromSeconds(BluPairingScanSeconds + 5));

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(addr + "/rpc"), scanCts.Token);

            string request = JsonSerializer.Serialize(new
            {
                id = 1,
                src = "launcher21-blu",
                method = "BTHome.StartDeviceDiscovery",
                @params = new { duration = BluPairingScanSeconds }
            });
            await ws.SendAsync(Encoding.UTF8.GetBytes(request), WebSocketMessageType.Text, true, scanCts.Token);

            var buffer = new byte[8192];
            try
            {
                while (ws.State == WebSocketState.Open && !scanCts.IsCancellationRequested)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult received;
                    do
                    {
                        received = await ws.ReceiveAsync(buffer, scanCts.Token);
                        if (received.MessageType == WebSocketMessageType.Close) return;
                        ms.Write(buffer, 0, received.Count);
                    } while (!received.EndOfMessage);

                    if (ParseBluDiscoveryMessage(Encoding.UTF8.GetString(ms.ToArray()), result))
                        break; // discovery_done
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

            try
            {
                if (ws.State == WebSocketState.Open)
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Collects Shelly BLU device addresses from a discovery notification; true if the message was a discovery result.</summary>
        private static bool ParseBluDiscoveryMessage(string json, HashSet<string> result)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("method", out var method) || method.GetString() != "NotifyEvent")
                    return false;
                if (!root.TryGetProperty("params", out var prms) || !prms.TryGetProperty("events", out var events))
                    return false;

                bool done = false;
                foreach (var ev in events.EnumerateArray())
                {
                    string? evName = ev.TryGetProperty("event", out var e) ? e.GetString() : null;
                    if (evName == "discovery_done")
                    {
                        done = true;
                        continue;
                    }
                    if (evName != "device_discovered")
                        continue;

                    var device = ev.TryGetProperty("device", out var d) ? d : ev;
                    string? btAddr = device.TryGetProperty("addr", out var a) ? a.GetString() : null;
                    string? localName = device.TryGetProperty("local_name", out var n) ? n.GetString() : null;

                    // Only Shelly BLU devices (local names start with "SB", e.g. "SBDW-002C")
                    if (!string.IsNullOrEmpty(btAddr)
                        && localName?.StartsWith("SB", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        result.Add(btAddr);
                    }
                }
                return done;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return false;
            }
        }

        private static async Task<JsonDocument?> ShellyRpcPostAsync(HttpClient client, string networkAddress, string method, object prms, CancellationToken token)
        {
            string body = JsonSerializer.Serialize(new { id = 1, method, @params = prms });
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(new Uri(networkAddress.TrimEnd('/') + "/rpc"), content, token);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(token);
            return JsonDocument.Parse(json);
        }

        /// <summary>Adds a BLU device to the gateway. Returns the bthomedevice id or null (e.g. already added).</summary>
        private static async Task<int?> AddBluDeviceAsync(HttpClient client, string networkAddress, string btAddr, CancellationToken token)
        {
            try
            {
                using var doc = await ShellyRpcPostAsync(client, networkAddress, "BTHome.AddDevice",
                    new { config = new { addr = btAddr } }, token);
                if (doc is null || !doc.RootElement.TryGetProperty("result", out var res)) return null;
                string? key = res.TryGetProperty("key", out var k) ? k.GetString() : null;
                var parts = key?.Split(':');
                return parts is { Length: 2 } && int.TryParse(parts[1], out int id) ? id : null;
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                return null;
            }
        }

        /// <summary>
        /// Creates bthomesensor components for all objects the device has reported so far.
        /// Objects are only known after the device has sent data, so this polls for a short time.
        /// With <paramref name="completeOnly"/> it asks once and leaves devices alone that already have sensors.
        /// </summary>
        private static async Task AddBluDeviceSensorsAsync(HttpClient client, string networkAddress, string btAddr, int deviceId, CancellationToken token,
            bool completeOnly = false)
        {
            int attempts = completeOnly ? 1 : 10;
            for (int attempt = 0; attempt < attempts && !token.IsCancellationRequested; attempt++)
            {
                try
                {
                    using var doc = await ShellyRpcPostAsync(client, networkAddress, "BTHomeDevice.GetKnownObjects",
                        new { id = deviceId }, token);
                    if (doc is not null
                        && doc.RootElement.TryGetProperty("result", out var res)
                        && res.TryGetProperty("objects", out var objects)
                        && objects.GetArrayLength() > 0)
                    {
                        if (completeOnly && objects.EnumerateArray().Any(o =>
                            o.TryGetProperty("component", out var c) && c.ValueKind == JsonValueKind.String))
                            return;

                        foreach (var obj in objects.EnumerateArray())
                        {
                            bool assigned = obj.TryGetProperty("component", out var comp) && comp.ValueKind == JsonValueKind.String;
                            if (assigned) continue;
                            if (!obj.TryGetProperty("obj_id", out var objId) || !objId.TryGetInt32(out int objIdVal)) continue;
                            int idx = obj.TryGetProperty("idx", out var idxEl) && idxEl.TryGetInt32(out int i) ? i : 0;

                            using var _ = await ShellyRpcPostAsync(client, networkAddress, "BTHome.AddSensor",
                                new { config = new { addr = btAddr, obj_id = objIdVal, idx } }, token);
                        }
                        return;
                    }
                }
                catch (OperationCanceledException) { return; }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                if (attempt < attempts - 1)
                    await Task.Delay(3000, token);
            }
        }
    }
}
