using Android.Bluetooth;
using Android.Bluetooth.LE;
using Android.Content;
using Microsoft.Maui.ApplicationModel;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Experimental Govee BLE client (unofficial protocol, 20 byte packets, XOR checksum).
    /// </summary>
    internal static class GoveeBle
    {
        private static readonly Java.Util.UUID ServiceUuid = Java.Util.UUID.FromString("00010203-0405-0607-0809-0a0b0c0d1910")!;
        private static readonly Java.Util.UUID WriteUuid = Java.Util.UUID.FromString("00010203-0405-0607-0809-0a0b0c0d2b11")!;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _deviceSendLocks = new();
        private static readonly SemaphoreSlim _connectLock = new(1, 1);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, GattSession> _sessions = new();

        internal sealed record Found(string Address, string Name, string Sku);

        private sealed class ScanCb : ScanCallback
        {
            public readonly Dictionary<string, Found> Results = new();

            public override void OnScanResult(ScanCallbackType callbackType, ScanResult? result)
            {
                var device = result?.Device;
                if (device is null || device.Address is null)
                    return;

                string name = result?.ScanRecord?.DeviceName ?? device.Name ?? string.Empty;
                if (!(name.StartsWith("ihoment_", StringComparison.OrdinalIgnoreCase) ||
                      name.StartsWith("Govee_", StringComparison.OrdinalIgnoreCase) ||
                      name.StartsWith("GBK_", StringComparison.OrdinalIgnoreCase)))
                    return;

                string sku = name.Split('_').FirstOrDefault(p => p.Length >= 5 && p[0] == 'H' && char.IsDigit(p[1])) ?? string.Empty;
                lock (Results)
                    Results[device.Address] = new Found(device.Address, name, sku);
            }
        }

        private sealed class GattSession : BluetoothGattCallback
        {
            public BluetoothGatt? Gatt;
            public BluetoothGattCharacteristic? Characteristic;
            public TaskCompletionSource<bool> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public volatile bool Disconnected;

            public override void OnConnectionStateChange(BluetoothGatt? gatt, GattStatus status, ProfileState newState)
            {
                if (newState == ProfileState.Connected)
                {
                    gatt?.DiscoverServices();
                }
                else if (newState == ProfileState.Disconnected)
                {
                    Disconnected = true;
                    Ready.TrySetResult(false);
                    // Free the Android GATT client slot immediately instead of waiting for the next command
                    try { gatt?.Close(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }

            public override void OnServicesDiscovered(BluetoothGatt? gatt, GattStatus status)
            {
                Characteristic = gatt?.GetService(ServiceUuid)?.GetCharacteristic(WriteUuid);
                Ready.TrySetResult(Characteristic is not null);
            }
        }

        private static BluetoothAdapter? GetAdapter()
        {
            var manager = Android.App.Application.Context.GetSystemService(Context.BluetoothService) as BluetoothManager;
            var adapter = manager?.Adapter;
            return adapter is { IsEnabled: true } ? adapter : null;
        }

        private static async Task<bool> EnsurePermissionAsync()
        {
            try
            {
                return await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    var status = await Permissions.CheckStatusAsync<Permissions.Bluetooth>();
                    if (status != PermissionStatus.Granted)
                        status = await Permissions.RequestAsync<Permissions.Bluetooth>();
                    return status == PermissionStatus.Granted;
                }).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static async Task<List<Found>> ScanAsync(TimeSpan duration, CancellationToken token)
        {
            if (!await EnsurePermissionAsync().ConfigureAwait(false))
                return new List<Found>();

            var scanner = GetAdapter()?.BluetoothLeScanner;
            if (scanner is null)
                return new List<Found>();

            var cb = new ScanCb();
            try
            {
                scanner.StartScan(cb);
                await Task.Delay(duration, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            finally
            {
                try { scanner.StopScan(cb); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            lock (cb.Results)
                return cb.Results.Values.ToList();
        }

        private static async Task<GattSession?> GetSessionAsync(string address)
        {
            if (_sessions.TryGetValue(address, out var existing) && !existing.Disconnected && existing.Characteristic is not null)
                return existing;

            CloseSession(address);

            if (!await EnsurePermissionAsync().ConfigureAwait(false))
                return null;

            var adapter = GetAdapter();
            if (adapter is null)
                return null;

            await _connectLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_sessions.TryGetValue(address, out var again) && !again.Disconnected && again.Characteristic is not null)
                    return again;

                var session = new GattSession();
                var device = adapter.GetRemoteDevice(address);
                session.Gatt = device?.ConnectGatt(Android.App.Application.Context, false, session, BluetoothTransports.Le);
                if (session.Gatt is null)
                    return null;

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                using var reg = cts.Token.Register(() => session.Ready.TrySetResult(false));
                bool ok = await session.Ready.Task.ConfigureAwait(false);
                if (!ok)
                {
                    try { session.Gatt.Close(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    return null;
                }

                _sessions[address] = session;
                return session;
            }
            finally
            {
                _connectLock.Release();
            }
        }

        private static void CloseSession(string address)
        {
            if (_sessions.TryRemove(address, out var s))
            {
                try { s.Gatt?.Disconnect(); s.Gatt?.Close(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private static byte[] BuildPacket(byte command, params byte[] data)
        {
            var packet = new byte[20];
            packet[0] = 0x33;
            packet[1] = command;
            for (int i = 0; i < data.Length && i < 17; i++)
                packet[2 + i] = data[i];
            byte x = 0;
            for (int i = 0; i < 19; i++)
                x ^= packet[i];
            packet[19] = x;
            return packet;
        }

        public static byte[] PowerPacket(bool on) => BuildPacket(0x01, (byte)(on ? 1 : 0));
        public static byte[] BrightnessPacket(byte value) => BuildPacket(0x04, value);
        public static byte[] MusicPacket(bool on) => BuildPacket(0x05, 0x13, (byte)(on ? 1 : 0), 0x64);
        public static byte[] MusicH6125Packet(byte effect = 0x11, byte sensitivity = 0x64) => BuildPacket(0x05, 0x11, effect, sensitivity, 0x00, 0x00);
        public static byte[] MusicMicPacket(byte effect = 0, byte sensitivity = 0x64) => BuildPacket(0x05, 0x06, effect, sensitivity);        public static byte[] MusicRgbicPacket(byte effect = 0, byte sensitivity = 0x64) => BuildPacket(0x05, 0x13, effect, sensitivity, 0x00, 0xFF, 0xFF, 0xFF);
        public static byte[] ColorPacket(byte r, byte g, byte b) => BuildPacket(0x05, 0x02, r, g, b);
        public static byte[] ColorSegmentPacket(byte r, byte g, byte b) => BuildPacket(0x05, 0x0D, r, g, b);
        public static byte[] ColorRgbicPacket(byte r, byte g, byte b) => BuildPacket(0x05, 0x15, 0x01, r, g, b, 0, 0, 0, 0, 0, 0xFF, 0x7F);
        public static byte[] SegmentRgbicPacket(byte r, byte g, byte b, int segmentIndex) =>
            BuildPacket(0x05, 0x15, 0x01, r, g, b, 0, 0, 0, 0, 0, (byte)((1 << segmentIndex) & 0xFF), (byte)(((1 << segmentIndex) >> 8) & 0xFF));

        public static bool ProbablySegmented(string model) =>
            model.StartsWith("H61", StringComparison.OrdinalIgnoreCase);

        private static string? ExtractModel(string? text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(text, @"H\d{4}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? m.Value : null;
        }

        public static int GetSegmentCount(DeviceItem device)
        {
            if (device.SegmentCount > 0)
                return Math.Min(device.SegmentCount, 16);
            var model = ExtractModel(device.NetworkName) ?? ExtractModel(device.Label);
            return model is not null && ProbablySegmented(model) ? 15 : 1;
        }

        public static async Task<bool> SendAsync(string address, params byte[][] packets)
        {
            var deviceLock = _deviceSendLocks.GetOrAdd(address, _ => new SemaphoreSlim(1, 1));
            await deviceLock.WaitAsync().ConfigureAwait(false);
            try
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    var session = await GetSessionAsync(address).ConfigureAwait(false);
                    if (session?.Gatt is null || session.Characteristic is null)
                        continue;

                    bool allOk = true;
                    foreach (var packet in packets)
                    {
#pragma warning disable CA1422, CS0618
                        session.Characteristic.WriteType = GattWriteType.NoResponse;
                        session.Characteristic.SetValue(packet);
                        allOk &= session.Gatt.WriteCharacteristic(session.Characteristic);
#pragma warning restore CA1422, CS0618
                        await Task.Delay(80).ConfigureAwait(false);
                    }

                    if (allOk)
                        return true;

                    CloseSession(address);
                }
                return false;
            }
            catch (Exception)
            {
                CloseSession(address);
                return false;
            }
            finally
            {
                deviceLock.Release();
            }
        }
    }

    public static partial class DataPoolDevices
    {
        private static async Task DiscoverGoveeBleDevices()
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var found = await GoveeBle.ScanAsync(TimeSpan.FromSeconds(6), cts.Token).ConfigureAwait(false);
                bool added = false;

                foreach (var g in found)
                {
                    lock (_lockObject)
                    {
                        if (_devices.Exists(x => x.Identifier == g.Address))
                            continue;
                    }

                    var savedInfo = _devicesInfo.Find(x => x.Identifier == g.Address);
                    string suffix = g.Address.Replace(":", "");
                    suffix = suffix.Length > 4 ? suffix[^4..] : suffix;
                    string label = savedInfo is { IsNameCustomized: true } && !string.IsNullOrEmpty(savedInfo.Label)
                        ? savedInfo.Label
                        : $"Govee {g.Sku} {suffix}".Replace("  ", " ").Trim();

                    var newDevice = new DeviceItem(g.Address, g.Sku, g.Address, g.Address, label, "light",
                        savedInfo?.SortPosition ?? _devices.Count + 1, savedInfo?.Favorite ?? false,
                        savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                        true, savedInfo?.Calls ?? 0, savedInfo?.Hide ?? false, true, false,
                        Android.Graphics.Color.White, 254)
                    {
                        SourceType = DeviceSourceType.GoveeBle,
                        WifiSSID = GetCurrentSSID(),
                        Type = DeviceType.LightRGB,
                        IsOnline = true,
                        IsNameCustomized = savedInfo?.IsNameCustomized ?? false,
                        SegmentCount = savedInfo?.SegmentCount ?? 0
                    };

                    AddDeviceItem(newDevice);
                    _saveRequired = true;
                    added = true;
                }

                if (added)
                    NotifyItemsBulkUpdated();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void PollGoveeBleDevice(DeviceItem device)
        {
            // BLE has no status read-back; keep last known state and just mark as online.
            lock (_lockObject)
            {
                MarkDeviceOnlineInternal(device);
            }
        }

        private static async Task SetGoveeBleDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(device.NetworkAddress))
                    return;

                var packets = new List<byte[]> { GoveeBle.PowerPacket(device.On) };
                if (device.On)
                {
                    if (changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                        packets.Add(GoveeBle.BrightnessPacket(device.LightBrightness));
                    if (changeFlags.HasFlag(DeviceChangeFlags.Effect))
                    {
                        if (device.LightEffect != 0)
                        {
                            packets.Add(GoveeBle.MusicH6125Packet((byte)(0x0F + device.LightEffect)));
                        }
                        else
                        {
                            packets.Add(GoveeBle.ColorRgbicPacket(device.LightColor.R, device.LightColor.G, device.LightColor.B));
                            packets.Add(GoveeBle.ColorSegmentPacket(device.LightColor.R, device.LightColor.G, device.LightColor.B));
                            packets.Add(GoveeBle.ColorPacket(device.LightColor.R, device.LightColor.G, device.LightColor.B));
                        }
                    }
                    if (changeFlags.HasFlag(DeviceChangeFlags.Color))
                    {
                        packets.Add(GoveeBle.ColorRgbicPacket(device.LightColor.R, device.LightColor.G, device.LightColor.B));
                        packets.Add(GoveeBle.ColorSegmentPacket(device.LightColor.R, device.LightColor.G, device.LightColor.B));
                        packets.Add(GoveeBle.ColorPacket(device.LightColor.R, device.LightColor.G, device.LightColor.B));
                    }
                }

                bool sent = await GoveeBle.SendAsync(device.NetworkAddress, packets.ToArray()).ConfigureAwait(false);
                if (!sent)
                    MarkDeviceOffline(device, "BLE send failed");
            }
            catch (Exception)
            {
                MarkDeviceOffline(device, "BLE send failed");
            }
        }
    }
}
