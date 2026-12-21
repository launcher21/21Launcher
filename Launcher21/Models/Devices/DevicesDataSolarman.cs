using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Minimal client for Solarman WiFi data loggers (Solarman V5 protocol, TCP port 8899).
    /// The V5 frame wraps a plain Modbus RTU request and carries the logger serial number.
    /// Discovery: UDP broadcast on port 48899 ("WIFIKIT-214028-READ" / "HF-A11ASSISTHREAD"),
    /// with a TCP scan of the local /24 subnet on port 8899 as fallback (many loggers do not answer the broadcast).
    /// A request with serial 0 is rejected, but the reply header contains the real logger serial.
    /// </summary>
    internal static class SolarmanLan
    {
        private const int Port = 8899;
        private const int DiscoveryPort = 48899;
        private const ushort ControlRequest = 0x4510;
        private const ushort ControlResponse = 0x1510;
        private const int HeaderLength = 11;
        private const int PayloadPrefixLength = 14;

        internal sealed record SolarmanFoundLogger(string Ip, uint Serial, string? Mac);

        private static int _sequence;
        private static readonly SemaphoreSlim _gate = new(1, 1);

        private static ushort NextSequence() => (ushort)(Interlocked.Increment(ref _sequence) & 0xFFFF);

        private static ushort Crc16(ReadOnlySpan<byte> data)
        {
            ushort crc = 0xFFFF;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++)
                    crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
            }
            return crc;
        }

        private static byte[] BuildReadFrame(uint serial, int start, int count)
        {
            var modbus = new byte[8];
            modbus[0] = 1;
            modbus[1] = 3;
            modbus[2] = (byte)(start >> 8);
            modbus[3] = (byte)start;
            modbus[4] = (byte)(count >> 8);
            modbus[5] = (byte)count;
            ushort crc = Crc16(modbus.AsSpan(0, 6));
            modbus[6] = (byte)crc;
            modbus[7] = (byte)(crc >> 8);

            int payloadLength = 15 + modbus.Length;
            var frame = new byte[HeaderLength + payloadLength + 2];
            frame[0] = 0xA5;
            BitConverter.TryWriteBytes(frame.AsSpan(1, 2), (ushort)payloadLength);
            BitConverter.TryWriteBytes(frame.AsSpan(3, 2), ControlRequest);
            BitConverter.TryWriteBytes(frame.AsSpan(5, 2), NextSequence());
            BitConverter.TryWriteBytes(frame.AsSpan(7, 4), serial);
            frame[HeaderLength] = 0x02; // frame type: solar inverter
            // sensor type (2), total working time (4), power on time (4), offset time (4) stay 0
            modbus.CopyTo(frame, HeaderLength + 15);

            int sum = 0;
            for (int i = 1; i < frame.Length - 2; i++) sum += frame[i];
            frame[^2] = (byte)sum;
            frame[^1] = 0x15;
            return frame;
        }

        private static async Task<byte[]?> ReadFrameAsync(NetworkStream stream, CancellationToken ct)
        {
            var header = new byte[HeaderLength];
            await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
            if (header[0] != 0xA5) return null;
            int payloadLength = BitConverter.ToUInt16(header, 1);
            var rest = new byte[payloadLength + 2];
            await stream.ReadExactlyAsync(rest, ct).ConfigureAwait(false);
            var frame = new byte[HeaderLength + rest.Length];
            header.CopyTo(frame, 0);
            rest.CopyTo(frame, HeaderLength);
            return frame;
        }

        /// <summary>
        /// Sends a Modbus "read holding registers" request via the logger.
        /// Returns the logger serial from the reply header and the registers (null if the logger
        /// answered without Modbus data, e.g. wrong serial or inverter asleep at night).
        /// Throws if the logger is not reachable.
        /// </summary>
        public static async Task<(uint LoggerSerial, ushort[]? Registers)> ReadHoldingAsync(string ip, uint serial, int start, int count, CancellationToken ct, int timeoutMs = 5000)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeoutMs);
                using var client = new TcpClient(AddressFamily.InterNetwork);
                await client.ConnectAsync(IPAddress.Parse(ip), Port, timeoutCts.Token).ConfigureAwait(false);
                var stream = client.GetStream();
                var request = BuildReadFrame(serial, start, count);
                await stream.WriteAsync(request, timeoutCts.Token).ConfigureAwait(false);

                // Loggers may interleave own frames (e.g. heartbeats); only accept the data response
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    var frame = await ReadFrameAsync(stream, timeoutCts.Token).ConfigureAwait(false)
                        ?? throw new InvalidDataException("Invalid Solarman frame");
                    if (BitConverter.ToUInt16(frame, 3) != ControlResponse) continue;
                    uint loggerSerial = BitConverter.ToUInt32(frame, 7);
                    return (loggerSerial, ParseRegisters(frame, count));
                }
                return (0, null);
            }
            finally
            {
                _gate.Release();
            }
        }

        private static ushort[]? ParseRegisters(byte[] frame, int count)
        {
            int mb = HeaderLength + PayloadPrefixLength;
            // Modbus part: slave, function, byte count, data..., crc(2); followed by checksum + end byte
            if (frame.Length < mb + 5 + 2) return null;
            if ((frame[mb + 1] & 0x80) != 0 || frame[mb + 1] != 3) return null;
            int byteCount = frame[mb + 2];
            if (byteCount != count * 2 || frame.Length < mb + 3 + byteCount + 2 + 2) return null;
            var result = new ushort[count];
            for (int i = 0; i < count; i++)
                result[i] = (ushort)((frame[mb + 3 + i * 2] << 8) | frame[mb + 4 + i * 2]);
            return result;
        }

        /// <summary>Determines the logger serial by sending a request with serial 0 (the reply carries the real serial).</summary>
        public static async Task<uint?> ProbeSerialAsync(string ip, CancellationToken ct)
        {
            try
            {
                var (serial, _) = await ReadHoldingAsync(ip, 0, 0, 1, ct, 3000).ConfigureAwait(false);
                return serial != 0 ? serial : null;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static async Task<List<SolarmanFoundLogger>> ScanAsync(TimeSpan duration, CancellationToken ct)
        {
            var result = new ConcurrentDictionary<uint, SolarmanFoundLogger>();
            var udpTask = ScanBroadcastAsync(duration, result, ct);
            var tcpTask = ScanSubnetAsync(result, ct);
            await Task.WhenAll(udpTask, tcpTask).ConfigureAwait(false);
            return [.. result.Values];
        }

        private static async Task ScanBroadcastAsync(TimeSpan duration, ConcurrentDictionary<uint, SolarmanFoundLogger> result, CancellationToken ct)
        {
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
                var target = new IPEndPoint(IPAddress.Broadcast, DiscoveryPort);
                foreach (var text in new[] { "WIFIKIT-214028-READ", "HF-A11ASSISTHREAD" })
                {
                    var bytes = Encoding.ASCII.GetBytes(text);
                    await udp.SendAsync(bytes, bytes.Length, target).ConfigureAwait(false);
                }

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(duration);
                while (!timeoutCts.IsCancellationRequested)
                {
                    var received = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                    // Reply: "ip,mac,serial"
                    var parts = Encoding.ASCII.GetString(received.Buffer).Trim().Split(',');
                    if (parts.Length >= 3 && IPAddress.TryParse(parts[0], out _) && uint.TryParse(parts[2], out uint serial) && serial != 0)
                        result[serial] = new SolarmanFoundLogger(parts[0], serial, parts[1]);
                }
            }
            catch (OperationCanceledException)
            {
                // Scan window elapsed
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static async Task ScanSubnetAsync(ConcurrentDictionary<uint, SolarmanFoundLogger> result, CancellationToken ct)
        {
            string? localIp = global::Launcher21.Helpers.DataTransfer.GetLocalIpAddress();
            if (string.IsNullOrEmpty(localIp)) return;
            int lastDot = localIp.LastIndexOf('.');
            if (lastDot < 0) return;
            string prefix = localIp[..(lastDot + 1)];

            var open = new ConcurrentBag<string>();
            var probes = Enumerable.Range(1, 254)
                .Select(i => prefix + i)
                .Where(ip => ip != localIp)
                .Select(async ip =>
                {
                    try
                    {
                        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        timeoutCts.CancelAfter(1500);
                        using var client = new TcpClient(AddressFamily.InterNetwork);
                        await client.ConnectAsync(IPAddress.Parse(ip), Port, timeoutCts.Token).ConfigureAwait(false);
                        open.Add(ip);
                    }
                    catch (Exception)
                    {
                        // Port closed or host not reachable
                    }
                });
            await Task.WhenAll(probes).ConfigureAwait(false);

            foreach (var ip in open)
            {
                if (result.Values.Any(l => l.Ip == ip)) continue;
                if (await ProbeSerialAsync(ip, ct).ConfigureAwait(false) is uint serial)
                    result.TryAdd(serial, new SolarmanFoundLogger(ip, serial, null));
            }
        }
    }

    /// <summary>
    /// Register layout of an inverter family. New inverter families only need a new profile entry.
    /// Values are read as one register block; multi-word values are stored low word first.
    /// </summary>
    internal sealed record SolarmanValue(string SensorType, int Address, int Words, double Scale, double Offset, string Format, int SensorId = 0);

    internal sealed record SolarmanProfile(
        string Id,
        string Manufacturer,
        string Model,
        int DeviceTypeRegister,
        int DeviceTypeValue,
        int BlockStart,
        int BlockCount,
        SolarmanValue Power,
        SolarmanValue[] Values);

    public static partial class DataPoolDevices
    {
        private const string SolarmanProfileKey = "solarman.profile";
        private const int SolarmanEnergyTodayId = 1;
        private static readonly TimeSpan SolarmanPollInterval = TimeSpan.FromSeconds(15);
        private static readonly ConcurrentDictionary<string, DateTime> _solarmanLastPoll = new();

        internal static readonly SolarmanProfile[] SolarmanProfiles =
        [
            // Deye SUN-M / SUN600-2000G3 micro inverters (also sold as Bosswerk, Sunket, ...)
            new("deye_micro", "Deye", "Micro Inverter", DeviceTypeRegister: 0, DeviceTypeValue: 4, BlockStart: 59, BlockCount: 32,
                Power: new(SensorTypes.Power, 86, 2, 0.1, 0, "F1"),
                Values:
                [
                    new(SensorTypes.Energy, 63, 2, 0.1, 0, "F1"),
                    new(SensorTypes.Energy, 60, 1, 0.1, 0, "F1", SolarmanEnergyTodayId),
                    new(SensorTypes.Voltage, 73, 1, 0.1, 0, "F1"),
                    new(SensorTypes.Temperature, 90, 1, 0.01, -1000, "F1")
                ])
        ];

        private static SolarmanProfile? GetSolarmanProfile(DeviceItem device) =>
            device.SourceMetadata.GetValue(SolarmanProfileKey) is { } id ? Array.Find(SolarmanProfiles, p => p.Id == id) : null;

        private static double? ReadSolarmanValue(ushort[] registers, SolarmanProfile profile, SolarmanValue value)
        {
            int index = value.Address - profile.BlockStart;
            if (index < 0 || index + value.Words > registers.Length) return null;
            long raw = registers[index];
            if (value.Words == 2) raw |= (long)registers[index + 1] << 16;
            return (raw + value.Offset) * value.Scale;
        }

        private static SensorItem CreateSolarmanSensor(SolarmanValue value, double reading)
        {
            string unit = value.SensorType switch
            {
                SensorTypes.Energy => " kWh",
                SensorTypes.Voltage => " V",
                SensorTypes.Power => " W",
                SensorTypes.Temperature => UnitsService.GetTempUnit(),
                _ => string.Empty
            };
            if (value.SensorType == SensorTypes.Temperature && UnitsService.IsImperial)
                reading = reading * 9 / 5 + 32;

            var ctx = Android.App.Application.Context;
            string? name = value.SensorType == SensorTypes.Energy
                ? ctx.GetString(value.SensorId == SolarmanEnergyTodayId ? Resource.String.SolarmanEnergyToday : Resource.String.SolarmanEnergyTotal)
                : null;
            string text = reading.ToString(value.Format, System.Globalization.CultureInfo.InvariantCulture);
            var sensor = new SensorItem
            {
                Id = value.SensorId,
                Type = value.SensorType,
                Value = text,
                Unit = unit,
                UserName = name
            };
            ApplySolarSensorDefaults(sensor);
            return sensor;
        }

        /// <summary>Solar producer defaults (all sources): power is the main value, energy counters as badges, rest hidden.</summary>
        internal static void ApplySolarSensorDefaults(SensorItem sensor)
        {
            sensor.IsDefaultSensor = sensor.Type == SensorTypes.Power;
            sensor.ShowOnDeviceTile = sensor.Type == SensorTypes.Energy;
            // Generic thresholds (35 °C, 2500 W/kWh) don't fit inverters: no warnings by default
            sensor.WarningMinValue = null;
            sensor.WarningMaxValue = null;
        }

        internal static void ApplySolarSensorDefaults(List<SensorItem> sensors)
        {
            bool hasDefault = false;
            foreach (var s in sensors)
            {
                ApplySolarSensorDefaults(s);
                if (s.IsDefaultSensor && hasDefault) s.IsDefaultSensor = false;
                hasDefault |= s.IsDefaultSensor;
            }
        }

        private static List<SensorItem> GetSolarmanSensors(SolarmanProfile profile, ushort[] registers)
        {
            var sensors = new List<SensorItem>();
            // Current power as sensor too, so tiles/badges reading the sensor list stay up to date
            if (ReadSolarmanValue(registers, profile, profile.Power) is { } power)
                sensors.Add(CreateSolarmanSensor(profile.Power, power));
            foreach (var value in profile.Values)
                if (ReadSolarmanValue(registers, profile, value) is { } reading)
                    sensors.Add(CreateSolarmanSensor(value, reading));
            return sensors;
        }

        private static async Task DiscoverSolarmanDevices()
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var loggers = await SolarmanLan.ScanAsync(TimeSpan.FromSeconds(4), cts.Token).ConfigureAwait(false);
                bool added = false;

                foreach (var logger in loggers)
                {
                    string sourceId = logger.Serial.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string id = DeviceIdentifiers.Build(DeviceSourceType.Solarman, sourceId);

                    // Inverter family via device type register; an asleep inverter (night) falls back to the first profile
                    SolarmanProfile? profile = SolarmanProfiles[0];
                    ushort[]? block = null;
                    try
                    {
                        var (_, typeRegs) = await SolarmanLan.ReadHoldingAsync(logger.Ip, logger.Serial, 0, 1, cts.Token).ConfigureAwait(false);
                        if (typeRegs is { Length: > 0 })
                        {
                            profile = Array.Find(SolarmanProfiles, p => p.DeviceTypeRegister == 0 && p.DeviceTypeValue == typeRegs[0]);
                            if (profile is not null)
                                (_, block) = await SolarmanLan.ReadHoldingAsync(logger.Ip, logger.Serial, profile.BlockStart, profile.BlockCount, cts.Token).ConfigureAwait(false);
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    if (profile is null)
                    {
                        global::Launcher21.AppLog.Swallowed(new NotSupportedException($"Solarman logger {sourceId}: unknown inverter type"));
                        continue;
                    }

                    DeviceItem item;
                    lock (_lockObject)
                    {
                        var savedInfo = _devicesInfo.Find(x => x.Identifier == id);
                        string label = savedInfo is { IsNameCustomized: true } && !string.IsNullOrEmpty(savedInfo.Label)
                            ? savedInfo.Label
                            : $"{profile.Manufacturer} {profile.Model}";
                        item = new DeviceItem(id, sourceId, logger.Ip, logger.Mac ?? id, label,
                            DevicesPersistence.MapDeviceTypeToCategory(DeviceType.PowerMeter),
                            savedInfo?.SortPosition ?? _devices.Count + 1, savedInfo?.Favorite ?? false,
                            savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                            true, savedInfo?.Calls ?? 0, savedInfo?.Hide ?? false, true, false,
                            Android.Graphics.Color.White, 254)
                        {
                            SourceType = DeviceSourceType.Solarman,
                            SourceId = sourceId,
                            WifiSSID = GetCurrentSSID(),
                            Type = DeviceType.PowerMeter,
                            Group = DeviceGroup.Solar,
                            IsOnline = true,
                            IsNameCustomized = savedInfo?.IsNameCustomized ?? false,
                            IsSolarProducer = savedInfo?.IsSolarProducer ?? true,
                            SolarPeakPower = savedInfo?.SolarPeakPower ?? 0,
                            Manufacturer = profile.Manufacturer
                        };
                        item.SourceMetadata[SolarmanProfileKey] = profile.Id;

                        var sensors = block is null ? [] : GetSolarmanSensors(profile, block);
                        MergeSensorConfigs(sensors, savedInfo?.Sensors, DeviceType.PowerMeter);
                        item.Sensors = sensors;
                        if (block is not null && ReadSolarmanValue(block, profile, profile.Power) is { } power)
                            item.SetSensorReading(power, SensorTypes.GetCanonicalUnit(SensorTypes.Power));
                    }

                    AddDeviceItem(item);
                    _saveRequired = true;
                    added = true;
                }

                if (added)
                    NotifyItemsBulkUpdated();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static async Task PollSolarmanDevice(DeviceItem device, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(device.NetworkAddress) || !uint.TryParse(device.SourceId, out uint serial))
                return;
            if (GetSolarmanProfile(device) is not { } profile)
                return;

            var now = DateTime.UtcNow;
            if (device.IsOnline && _solarmanLastPoll.TryGetValue(device.ID, out var last) && now - last < SolarmanPollInterval)
                return;
            _solarmanLastPoll[device.ID] = now;

            ushort[]? registers;
            try
            {
                (_, registers) = await SolarmanLan.ReadHoldingAsync(device.NetworkAddress, serial, profile.BlockStart, profile.BlockCount, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("Solarman logger did not answer");
            }
            catch (SocketException ex)
            {
                throw new TimeoutException("Solarman logger not reachable", ex);
            }

            bool changed;
            lock (_lockObject)
            {
                changed = MarkDeviceOnlineInternal(device);
                if (registers is null)
                {
                    // Logger reachable but inverter asleep (no PV power): no output
                    changed |= device.SetSensorReading(0, SensorTypes.GetCanonicalUnit(SensorTypes.Power));
                    changed |= UpdateShellyCloudSensors(device, [CreateSolarmanSensor(profile.Power, 0)]);
                }
                else
                {
                    if (ReadSolarmanValue(registers, profile, profile.Power) is { } power)
                        changed |= device.SetSensorReading(power, SensorTypes.GetCanonicalUnit(SensorTypes.Power));
                    changed |= UpdateShellyCloudSensors(device, GetSolarmanSensors(profile, registers));
                }
            }
            if (changed) NotifyItemUpdated(device.ID);
        }

        private sealed class SolarmanProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.Solarman;
            public int Priority => PriorityDirect;

            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollSolarmanDevice(device, token);

            // Inverters are read-only
            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                Task.CompletedTask;
        }
    }
}
