namespace Launcher21.Models.Devices.Matter
{
    public static class MatterClusterId
    {
        public const uint Descriptor = 0x1D;
        public const uint BasicInformation = 0x28;
        public const uint GeneralDiagnostics = 0x33;
        public const uint OnOff = 0x06;
        public const uint LevelControl = 0x08;
        public const uint ColorControl = 0x300;
        public const uint WindowCovering = 0x102;
        public const uint IlluminanceMeasurement = 0x400;
        public const uint TemperatureMeasurement = 0x402;
        public const uint RelativeHumidityMeasurement = 0x405;
        public const uint OccupancySensing = 0x406;
        public const uint BooleanState = 0x45;
        public const uint Switch = 0x3B;
        public const uint SmokeCoAlarm = 0x5C;
        public const uint Thermostat = 0x201;
        public const uint PressureMeasurement = 0x403;
        public const uint PowerSource = 0x2F;
        public const uint ElectricalPowerMeasurement = 0x90;
        public const uint ElectricalEnergyMeasurement = 0x91;
        public const uint DoorLock = 0x101;
        public const uint FanControl = 0x202;
        public const uint ValveConfigurationAndControl = 0x81;
        public const uint OperationalState = 0x60;
        public const uint OvenCavityOperationalState = 0x48;
    }

    public static class MatterDeviceTypeId
    {
        public const uint GenericSwitch = 0x000F;
        public const uint ContactSensor = 0x0015;
        public const uint WaterLeakDetector = 0x0043;
        public const uint SmokeCoAlarm = 0x0076;
        public const uint OnOffPlug = 0x010A;
        public const uint DimmablePlug = 0x010B;
        public const uint Thermostat = 0x0301;
        public const uint PressureSensor = 0x0305;
        public const uint SolarPower = 0x0017;
        public const uint BatteryStorage = 0x0018;
        public const uint LaundryWasher = 0x0073;
        public const uint Dishwasher = 0x0075;
        public const uint LaundryDryer = 0x007C;
        public const uint Cooktop = 0x0078;
        public const uint Microwave = 0x0079;
        public const uint Oven = 0x007B;
        public const uint Evse = 0x050C;
    }

    public enum MatterDeviceKind
    {
        Unknown,
        Switch,
        Light,
        Cover,
        Sensor,
        Lock,
        Valve,
        Fan
    }

    /// <summary>Gerätesicht auf einen Endpoint: Cluster-Zugriffe als einfache Methoden.</summary>
    public sealed class MatterEndpoint
    {
        private readonly MatterInteractionClient _client;

        public MatterEndpoint(MatterInteractionClient client, ushort endpointId)
        {
            _client = client;
            EndpointId = endpointId;
        }

        public ushort EndpointId { get; }

        // On/Off
        public Task OffAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.OnOff, 0, null, ct);
        public Task OnAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.OnOff, 1, null, ct);
        public Task ToggleAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.OnOff, 2, null, ct);

        public async Task<bool> ReadIsOnAsync(CancellationToken ct = default) =>
            (await _client.ReadAttributeAsync(EndpointId, MatterClusterId.OnOff, 0, ct).ConfigureAwait(false)).BoolValue;

        // Level (0-254), Helligkeit in Prozent 0-100
        public Task SetLevelAsync(byte percent, int transitionTenths = 0, CancellationToken ct = default)
        {
            byte level = PercentToLevel(percent);
            return _client.InvokeCheckedAsync(EndpointId, MatterClusterId.LevelControl, 4,
                w => w.StartStructure(1).PutUnsigned(0, level).PutUnsigned(1, (ulong)transitionTenths).PutUnsigned(2, 0).PutUnsigned(3, 0).EndContainer(), ct);
        }

        public async Task<byte?> ReadLevelPercentAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.LevelControl, 0, ct).ConfigureAwait(false);
            return node.Type == TlvType.Null ? null : LevelToPercent((byte)node.UnsignedValue);
        }

        public static byte PercentToLevel(byte percent) => (byte)Math.Clamp((int)Math.Round(Math.Min(percent, (byte)100) * 254 / 100.0), 0, 254);

        public static byte LevelToPercent(byte level) => (byte)Math.Clamp((int)Math.Round(Math.Min(level, (byte)254) * 100 / 254.0), 0, 100);

        // Farbtemperatur in Kelvin (Mireds = 1.000.000 / K)
        public Task SetColorTemperatureAsync(int kelvin, int transitionTenths = 0, CancellationToken ct = default)
        {
            ushort mireds = (ushort)Math.Clamp(1_000_000 / Math.Max(kelvin, 1), 1, 0xFEFF);
            return _client.InvokeCheckedAsync(EndpointId, MatterClusterId.ColorControl, 0x0A,
                w => w.StartStructure(1).PutUnsigned(0, mireds).PutUnsigned(1, (ulong)transitionTenths).PutUnsigned(2, 0).PutUnsigned(3, 0).EndContainer(), ct);
        }

        // Farbtemperatur direkt in Mireds (wie in Launcher21 LightColorTemperature)
        public Task SetColorTemperatureMiredsAsync(int mireds, int transitionTenths = 0, CancellationToken ct = default) =>
            _client.InvokeCheckedAsync(EndpointId, MatterClusterId.ColorControl, 0x0A,
                w => w.StartStructure(1).PutUnsigned(0, (ulong)Math.Clamp(mireds, 1, 0xFEFF)).PutUnsigned(1, (ulong)transitionTenths).PutUnsigned(2, 0).PutUnsigned(3, 0).EndContainer(), ct);

        public async Task<int?> ReadColorTemperatureMiredsAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.ColorControl, 0x07, ct).ConfigureAwait(false);
            return node.Type == TlvType.Null ? null : (int)node.UnsignedValue;
        }

        /// <summary>ColorCapabilities-Bitmap: Bit 0 = Hue/Saturation, Bit 4 = Farbtemperatur.</summary>
        public async Task<ushort?> ReadColorCapabilitiesAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.ColorControl, 0x400A, ct).ConfigureAwait(false);
            return node.Type == TlvType.Null ? null : (ushort)node.UnsignedValue;
        }

        public async Task<IReadOnlyList<uint>> ReadServerListAsync(CancellationToken ct = default)
        {
            var list = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.Descriptor, 1, ct).ConfigureAwait(false);
            return list.Children.Select(c => (uint)c.UnsignedValue).ToList();
        }

        // Farbe als CIE-XY (0..1), für Geräte ohne Hue/Saturation
        public Task SetColorXyAsync(double x, double y, int transitionTenths = 0, CancellationToken ct = default)
        {
            ushort cx = (ushort)Math.Clamp((int)Math.Round(x * 65536), 0, 0xFEFF);
            ushort cy = (ushort)Math.Clamp((int)Math.Round(y * 65536), 0, 0xFEFF);
            return _client.InvokeCheckedAsync(EndpointId, MatterClusterId.ColorControl, 0x07,
                w => w.StartStructure(1).PutUnsigned(0, cx).PutUnsigned(1, cy).PutUnsigned(2, (ulong)transitionTenths).PutUnsigned(3, 0).PutUnsigned(4, 0).EndContainer(), ct);
        }

        /// <summary>Wandelt sRGB (0-255) in CIE-XY um (Wide-Gamut-D65-Matrix).</summary>
        public static (double X, double Y) RgbToXy(byte r, byte g, byte b)
        {
            static double Lin(byte v) { double c = v / 255.0; return c > 0.04045 ? Math.Pow((c + 0.055) / 1.055, 2.4) : c / 12.92; }
            double lr = Lin(r), lg = Lin(g), lb = Lin(b);
            double X = lr * 0.4124 + lg * 0.3576 + lb * 0.1805;
            double Y = lr * 0.2126 + lg * 0.7152 + lb * 0.0722;
            double Z = lr * 0.0193 + lg * 0.1192 + lb * 0.9505;
            double sum = X + Y + Z;
            return sum <= 0 ? (0.3127, 0.3290) : (X / sum, Y / sum);
        }

        // Farbe als Hue/Saturation (je 0-254)
        public Task SetHueSaturationAsync(byte hue, byte saturation, int transitionTenths = 0, CancellationToken ct = default) =>
            _client.InvokeCheckedAsync(EndpointId, MatterClusterId.ColorControl, 0x06,
                w => w.StartStructure(1).PutUnsigned(0, Math.Min(hue, (byte)254)).PutUnsigned(1, Math.Min(saturation, (byte)254)).PutUnsigned(2, (ulong)transitionTenths).PutUnsigned(3, 0).PutUnsigned(4, 0).EndContainer(), ct);

        // Rollladen: 0 = offen, 100 = geschlossen
        public Task OpenCoverAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.WindowCovering, 0, null, ct);
        public Task CloseCoverAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.WindowCovering, 1, null, ct);
        public Task StopCoverAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.WindowCovering, 2, null, ct);

        public Task SetCoverPositionAsync(byte closedPercent, CancellationToken ct = default) =>
            _client.InvokeCheckedAsync(EndpointId, MatterClusterId.WindowCovering, 5,
                w => w.StartStructure(1).PutUnsigned(0, (ulong)Math.Min(closedPercent, (byte)100) * 100).EndContainer(), ct);

        public async Task<byte?> ReadCoverClosedPercentAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.WindowCovering, 0x0E, ct).ConfigureAwait(false);
            return node.Type == TlvType.Null ? null : (byte)Math.Min(node.UnsignedValue / 100, 100);
        }

        // Sensoren
        public async Task<double?> ReadTemperatureCelsiusAsync(CancellationToken ct = default) =>
            await ReadScaledAsync(MatterClusterId.TemperatureMeasurement, 100.0, ct).ConfigureAwait(false);

        public async Task<double?> ReadHumidityPercentAsync(CancellationToken ct = default) =>
            await ReadScaledAsync(MatterClusterId.RelativeHumidityMeasurement, 100.0, ct).ConfigureAwait(false);

        public async Task<bool> ReadOccupiedAsync(CancellationToken ct = default) =>
            ((await _client.ReadAttributeAsync(EndpointId, MatterClusterId.OccupancySensing, 0, ct).ConfigureAwait(false)).UnsignedValue & 1) != 0;

        /// <summary>Thermostat.LocalTemperature in °C.</summary>
        public async Task<double?> ReadThermostatTemperatureAsync(CancellationToken ct = default) =>
            await ReadScaledAsync(MatterClusterId.Thermostat, 100.0, ct).ConfigureAwait(false);

        /// <summary>Thermostat.OccupiedHeatingSetpoint in °C.</summary>
        public Task<double?> ReadHeatingSetpointAsync(CancellationToken ct = default) =>
            ReadScaledAttributeAsync(MatterClusterId.Thermostat, 0x12, 100.0, ct);

        /// <summary>Thermostat.Min-/MaxHeatSetpointLimit in °C.</summary>
        public async Task<(double Min, double Max)?> ReadHeatSetpointLimitsAsync(CancellationToken ct = default)
        {
            var min = await ReadScaledAttributeAsync(MatterClusterId.Thermostat, 0x15, 100.0, ct).ConfigureAwait(false);
            var max = await ReadScaledAttributeAsync(MatterClusterId.Thermostat, 0x16, 100.0, ct).ConfigureAwait(false);
            return min.HasValue && max.HasValue && max > min ? (min.Value, max.Value) : null;
        }

        public Task WriteHeatingSetpointAsync(double celsius, CancellationToken ct = default) =>
            _client.WriteAttributeAsync(EndpointId, MatterClusterId.Thermostat, 0x12,
                w => w.PutSigned(2, (long)Math.Round(celsius * 100)), ct);

        /// <summary>DoorLock.LockState (1 = verriegelt), null wenn unbekannt.</summary>
        public async Task<bool?> ReadLockedAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.DoorLock, 0, ct).ConfigureAwait(false);
            return node.Type == TlvType.Null ? null : node.UnsignedValue == 1;
        }

        public Task LockAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.DoorLock, 0, null, ct);
        public Task UnlockAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.DoorLock, 1, null, ct);

        /// <summary>FanControl.PercentCurrent (0-100), null wenn unbekannt.</summary>
        public async Task<int?> ReadFanPercentAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.FanControl, 3, ct).ConfigureAwait(false);
            return node.Type == TlvType.Null ? null : (int)Math.Min(node.UnsignedValue, 100);
        }

        public Task WriteFanPercentAsync(int percent, CancellationToken ct = default) =>
            _client.WriteAttributeAsync(EndpointId, MatterClusterId.FanControl, 2, w => w.PutUnsigned(2, (ulong)Math.Clamp(percent, 0, 100)), ct);

        /// <summary>FanControl.FanMode (0 = Off, 4 = On).</summary>
        public Task WriteFanModeAsync(byte mode, CancellationToken ct = default) =>
            _client.WriteAttributeAsync(EndpointId, MatterClusterId.FanControl, 0, w => w.PutUnsigned(2, mode), ct);

        /// <summary>Thermostat.FeatureMap (Bit 0 Heizen, Bit 1 Kühlen, Bit 5 Auto).</summary>
        public async Task<uint> ReadThermostatFeatureMapAsync(CancellationToken ct = default) =>
            (uint)(await _client.ReadAttributeAsync(EndpointId, MatterClusterId.Thermostat, 0xFFFC, ct).ConfigureAwait(false)).UnsignedValue;

        /// <summary>Thermostat.SystemMode (0 Aus, 1 Auto, 3 Kühlen, 4 Heizen, ...).</summary>
        public async Task<byte> ReadSystemModeAsync(CancellationToken ct = default) =>
            (byte)(await _client.ReadAttributeAsync(EndpointId, MatterClusterId.Thermostat, 0x1C, ct).ConfigureAwait(false)).UnsignedValue;

        public Task WriteSystemModeAsync(byte mode, CancellationToken ct = default) =>
            _client.WriteAttributeAsync(EndpointId, MatterClusterId.Thermostat, 0x1C, w => w.PutUnsigned(2, mode), ct);

        /// <summary>ValveConfigurationAndControl.CurrentState (1 = offen), null wenn unbekannt.</summary>
        public async Task<bool?> ReadValveOpenAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.ValveConfigurationAndControl, 4, ct).ConfigureAwait(false);
            return node.Type == TlvType.Null ? null : node.UnsignedValue == 1;
        }

        public Task OpenValveAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.ValveConfigurationAndControl, 0, null, ct);
        public Task CloseValveAsync(CancellationToken ct = default) => _client.InvokeCheckedAsync(EndpointId, MatterClusterId.ValveConfigurationAndControl, 1, null, ct);

        /// <summary>PressureMeasurement.MeasuredValue (kPa x 10) in hPa.</summary>
        public async Task<double?> ReadPressureHpaAsync(CancellationToken ct = default) =>
            await ReadScaledAsync(MatterClusterId.PressureMeasurement, 1.0, ct).ConfigureAwait(false);

        /// <summary>SmokeCoAlarm.SmokeState: 0 = normal, 1 = Warnung, 2 = kritisch.</summary>
        public async Task<bool> ReadSmokeAlarmAsync(CancellationToken ct = default) =>
            (await _client.ReadAttributeAsync(EndpointId, MatterClusterId.SmokeCoAlarm, 1, ct).ConfigureAwait(false)).UnsignedValue != 0;

        /// <summary>Switch.CurrentPosition (Taster: 0 = losgelassen).</summary>
        public async Task<bool> ReadSwitchPressedAsync(CancellationToken ct = default) =>
            (await _client.ReadAttributeAsync(EndpointId, MatterClusterId.Switch, 1, ct).ConfigureAwait(false)).UnsignedValue != 0;

        /// <summary>BooleanState.StateValue</summary>
        public async Task<bool> ReadBooleanStateAsync(CancellationToken ct = default) =>
            (await _client.ReadAttributeAsync(EndpointId, MatterClusterId.BooleanState, 0, ct).ConfigureAwait(false)).BoolValue;

        /// <summary>Descriptor.PartsList: alle Endpoints unterhalb dieses Endpoints (auf Endpoint 0: alle Endpoints des Nodes).</summary>
        public async Task<IReadOnlyList<ushort>> ReadPartsListAsync(CancellationToken ct = default)
        {
            var list = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.Descriptor, 3, ct).ConfigureAwait(false);
            return list.Children.Select(c => (ushort)c.UnsignedValue).ToList();
        }

        /// <summary>Descriptor.DeviceTypeList: Matter-Device-Type-IDs des Endpoints.</summary>
        public async Task<IReadOnlyList<uint>> ReadDeviceTypeListAsync(CancellationToken ct = default)
        {
            var list = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.Descriptor, 0, ct).ConfigureAwait(false);
            var result = new List<uint>();
            foreach (var entry in list.Children)
            {
                var type = entry.Find(0);
                if (type is not null)
                    result.Add((uint)type.UnsignedValue);
            }
            return result;
        }

        /// <summary>Lux aus MeasuredValue: 10^((v-1)/10000).</summary>
        public async Task<double?> ReadIlluminanceLuxAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.IlluminanceMeasurement, 0, ct).ConfigureAwait(false);
            if (node.Type == TlvType.Null || node.UnsignedValue == 0)
                return null;
            return Math.Pow(10, (node.UnsignedValue - 1) / 10000.0);
        }

        /// <summary>ElectricalPowerMeasurement.ActivePower (mW) in W.</summary>
        public Task<double?> ReadActivePowerWattAsync(CancellationToken ct = default) =>
            ReadScaledAttributeAsync(MatterClusterId.ElectricalPowerMeasurement, 0x08, 1000.0, ct);

        /// <summary>ElectricalPowerMeasurement.Voltage (mV) in V.</summary>
        public Task<double?> ReadVoltageAsync(CancellationToken ct = default) =>
            ReadScaledAttributeAsync(MatterClusterId.ElectricalPowerMeasurement, 0x04, 1000.0, ct);

        /// <summary>ElectricalPowerMeasurement.ActiveCurrent (mA) in A.</summary>
        public Task<double?> ReadCurrentAmpereAsync(CancellationToken ct = default) =>
            ReadScaledAttributeAsync(MatterClusterId.ElectricalPowerMeasurement, 0x05, 1000.0, ct);

        /// <summary>ElectricalEnergyMeasurement.CumulativeEnergyImported (EnergyMeasurementStruct, Energy in mWh) in kWh.</summary>
        public async Task<double?> ReadEnergyKwhAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.ElectricalEnergyMeasurement, 0x01, ct).ConfigureAwait(false);
            var energy = node.Type == TlvType.Null ? null : node.Find(0);
            if (energy is null || energy.Type == TlvType.Null)
                return null;
            double mWh = energy.Type == TlvType.SignedInt ? energy.SignedValue : energy.UnsignedValue;
            return mWh / 1_000_000.0;
        }

        /// <summary>PowerSource.BatPercentRemaining (0-200, halbe Prozent) in %.</summary>
        public Task<double?> ReadBatteryPercentAsync(CancellationToken ct = default) =>
            ReadScaledAttributeAsync(MatterClusterId.PowerSource, 0x0C, 2.0, ct);

        /// <summary>OperationalState.CountdownTime (s, nullable) in Minuten.</summary>
        public async Task<double?> ReadRemainingMinutesAsync(CancellationToken ct = default)
        {
            try { return await ReadScaledAttributeAsync(MatterClusterId.OperationalState, 0x02, 60.0, ct).ConfigureAwait(false); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Ovens use Oven Cavity Operational State (0x48) with the same CountdownTime attribute
                return await ReadScaledAttributeAsync(MatterClusterId.OvenCavityOperationalState, 0x02, 60.0, ct).ConfigureAwait(false);
            }
        }

        private async Task<double?> ReadScaledAttributeAsync(uint cluster, uint attribute, double divisor, CancellationToken ct)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, cluster, attribute, ct).ConfigureAwait(false);
            if (node.Type == TlvType.Null)
                return null;
            return node.Type == TlvType.SignedInt ? node.SignedValue / divisor : node.UnsignedValue / divisor;
        }

        private async Task<double?> ReadScaledAsync(uint cluster, double divisor, CancellationToken ct)
        {
            var node = await _client.ReadAttributeAsync(EndpointId, cluster, 0, ct).ConfigureAwait(false);
            if (node.Type == TlvType.Null)
                return null;
            return node.Type == TlvType.SignedInt ? node.SignedValue / divisor : node.UnsignedValue / divisor;
        }

        /// <summary>Liest die Hardware-Adressen (MAC) der Netzwerk-Interfaces (General Diagnostics, NetworkInterfaces/HardwareAddress).</summary>
        public async Task<IReadOnlyList<string>> ReadHardwareAddressesAsync(CancellationToken ct = default)
        {
            var list = await _client.ReadAttributeAsync(0, MatterClusterId.GeneralDiagnostics, 0, ct).ConfigureAwait(false);
            var result = new List<string>();
            foreach (var iface in list.Children)
            {
                var hw = iface.Find(4);
                if (hw is { Type: TlvType.ByteString } && hw.BytesValue.Length >= 6)
                    result.Add(Convert.ToHexString(hw.BytesValue));
            }
            return result;
        }

        // Metadaten
        public async Task<string?> ReadNodeLabelAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(0, MatterClusterId.BasicInformation, 5, ct).ConfigureAwait(false);
            return string.IsNullOrEmpty(node.StringValue) ? null : node.StringValue;
        }

        public async Task<string?> ReadVendorNameAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(0, MatterClusterId.BasicInformation, 1, ct).ConfigureAwait(false);
            return string.IsNullOrEmpty(node.StringValue) ? null : node.StringValue;
        }

        public async Task<string?> ReadProductNameAsync(CancellationToken ct = default)
        {
            var node = await _client.ReadAttributeAsync(0, MatterClusterId.BasicInformation, 3, ct).ConfigureAwait(false);
            return string.IsNullOrEmpty(node.StringValue) ? null : node.StringValue;
        }

        /// <summary>Liest die Serverliste des Endpoints und leitet die Geräteart ab.</summary>
        public async Task<MatterDeviceKind> DetectKindAsync(CancellationToken ct = default)
        {
            var list = await _client.ReadAttributeAsync(EndpointId, MatterClusterId.Descriptor, 1, ct).ConfigureAwait(false);
            return ClassifyServerList(list.Children.Select(c => (uint)c.UnsignedValue));
        }

        public static MatterDeviceKind ClassifyServerList(IEnumerable<uint> serverClusters)
        {
            var set = serverClusters.ToHashSet();
            if (set.Contains(MatterClusterId.DoorLock))
                return MatterDeviceKind.Lock;
            if (set.Contains(MatterClusterId.FanControl))
                return MatterDeviceKind.Fan;
            if (set.Contains(MatterClusterId.ValveConfigurationAndControl))
                return MatterDeviceKind.Valve;
            if (set.Contains(MatterClusterId.WindowCovering))
                return MatterDeviceKind.Cover;
            if (set.Contains(MatterClusterId.OnOff))
                return set.Contains(MatterClusterId.LevelControl) || set.Contains(MatterClusterId.ColorControl) ? MatterDeviceKind.Light : MatterDeviceKind.Switch;
            if (set.Overlaps(new[] { MatterClusterId.TemperatureMeasurement, MatterClusterId.RelativeHumidityMeasurement, MatterClusterId.IlluminanceMeasurement, MatterClusterId.OccupancySensing, MatterClusterId.BooleanState, MatterClusterId.PressureMeasurement, MatterClusterId.SmokeCoAlarm, MatterClusterId.Thermostat, MatterClusterId.Switch }))
                return MatterDeviceKind.Sensor;
            return MatterDeviceKind.Unknown;
        }
    }
}
