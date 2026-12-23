using System.Globalization;
using System.Net;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        private const ushort MatterSubscriptionMaxInterval = 600;
        private static readonly TimeSpan MatterSubscriptionRetryDelay = TimeSpan.FromSeconds(30);

        private sealed class MatterSubscriptionState
        {
            public Task? Loop;
            public long LastReportTicks;
            public volatile bool Active;
        }

        /// <summary>True, solange für den Node eine bestätigte Subscription läuft (Polling kann dann entfallen).</summary>
        private static bool IsMatterSubscriptionActive(ulong nodeId)
        {
            lock (_matterSubscriptions)
                return _matterSubscriptions.TryGetValue(nodeId, out var s) && s.Active;
        }

        private static readonly Dictionary<ulong, MatterSubscriptionState> _matterSubscriptions = new();
        private static CancellationTokenSource _matterSubscriptionCts = new();

        /// <summary>Beendet alle laufenden Matter-Subscription-Schleifen.</summary>
        public static void StopMatterSubscriptions()
        {
            CancellationTokenSource old;
            lock (_matterSubscriptions)
            {
                old = _matterSubscriptionCts;
                _matterSubscriptionCts = new CancellationTokenSource();
                _matterSubscriptions.Clear();
            }
            try { old.Cancel(); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            old.Dispose();
        }

        /// <summary>Startet (einmalig pro Node) die Subscription-Schleife für schlafende Matter-Sensoren.</summary>
        private static void EnsureMatterSubscription(DeviceItem device, IPEndPoint address)
        {
            ulong nodeId = device.MatterNodeId;
            lock (_matterSubscriptions)
            {
                if (!_matterSubscriptions.TryGetValue(nodeId, out var state))
                    _matterSubscriptions[nodeId] = state = new MatterSubscriptionState();
                if (state.Loop is { IsCompleted: false })
                    return;
                var ct = _matterSubscriptionCts.Token;
                state.Loop = Task.Run(() => MatterSubscriptionLoopAsync(nodeId, address, state, ct));
            }
        }

        private static async Task MatterSubscriptionLoopAsync(ulong nodeId, IPEndPoint address, MatterSubscriptionState state, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                var devices = MatterNodeSubscribedDevices(nodeId);
                if (devices.Count == 0)
                {
                    lock (_matterSubscriptions)
                        if (_matterSubscriptions.TryGetValue(nodeId, out var s) && ReferenceEquals(s, state))
                            _matterSubscriptions.Remove(nodeId);
                    return;
                }
                bool sleepy = devices.Any(d => MatterMainSensorType(d.Type) is not null);

                try
                {
                    var controller = MatterService.Controller;
                    var (target, mrp) = await ResolveAwakeMatterNodeAsync(controller, nodeId, address,
                        sleepy ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                    var client = await controller.GetClientAsync(nodeId, target, mrp, ct).ConfigureAwait(false);
                    void Handler(uint? _, List<MatterAttributeReport> reports)
                    {
                        state.LastReportTicks = Environment.TickCount64;
                        ApplyMatterReports(nodeId, reports);
                    }

                    client.SubscriptionReport += Handler;
                    try
                    {
                        var paths = BuildMatterSubscriptionPaths(devices);
                        var (_, maxInterval) = await client.SubscribeAsync(paths, (ushort)(sleepy ? 0 : 1), MatterSubscriptionMaxInterval,
                            reports => ApplyMatterReports(nodeId, reports)).ConfigureAwait(false);
                        Android.Util.Log.Info("Matter", $"Subscription aktiv: Node {nodeId:X16}, MaxInterval {maxInterval}s");
                        state.LastReportTicks = Environment.TickCount64;
                        state.Active = true;

                        long timeoutMs = (maxInterval * 2L + 60) * 1000;
                        while (!ct.IsCancellationRequested && controller.IsCurrentClient(nodeId, client)
                               && Environment.TickCount64 - state.LastReportTicks < timeoutMs)
                        {
                            await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                            // Neue Geräte/Sensoren am Node: neu abonnieren
                            var current = BuildMatterSubscriptionPaths(MatterNodeSubscribedDevices(nodeId));
                            if (!current.ToHashSet().SetEquals(paths))
                                break;
                        }
                        Android.Util.Log.Info("Matter", $"Subscription beendet: Node {nodeId:X16}");
                    }
                    finally
                    {
                        state.Active = false;
                        client.SubscriptionReport -= Handler;
                    }
                    await controller.InvalidateAsync(nodeId).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ObjectDisposedException || ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    global::Launcher21.AppLog.Swallowed(ex);
                    try { await MatterService.Controller.InvalidateAsync(nodeId).ConfigureAwait(false); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { await Task.Delay(MatterSubscriptionRetryDelay, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
            }
        }

        /// <summary>
        /// Wartet auf die mDNS-Ankündigung des Nodes (schlafende Geräte melden sich beim Aufwachen) und liefert
        /// aktuelle Adresse sowie die MRP-Intervalle des Geräts (SII/SAI), damit CASE nicht vorzeitig abbricht.
        /// </summary>
        private static async Task<(IPEndPoint Address, MatterMrpParameters? Mrp)> ResolveAwakeMatterNodeAsync(MatterController controller, ulong nodeId, IPEndPoint fallback, TimeSpan timeout, CancellationToken ct)
        {
            try
            {
                using var discovery = new MatterDiscovery();
                discovery.Start();
                var info = await discovery.ResolveOperationalAsync(controller.Fabric.CompressedFabricId, nodeId, timeout, ct).ConfigureAwait(false);
                var ip = info is null ? null : PickMatterAddress(info.Addresses);
                if (info is not null && ip is not null)
                {
                    Android.Util.Log.Info("Matter", $"Node {nodeId:X16} erreichbar: {ip}:{info.Port}, SII {info.Mrp.IdleIntervalMs} ms, SAI {info.Mrp.ActiveIntervalMs} ms");
                    return (new IPEndPoint(ip, info.Port), info.Mrp);
                }
            }
            catch (Exception ex) when (ex is not ObjectDisposedException && !ct.IsCancellationRequested)
            {
                global::Launcher21.AppLog.Swallowed(ex);
            }
            ct.ThrowIfCancellationRequested();
            return (fallback, null);
        }

        private static List<DeviceItem> MatterNodeSubscribedDevices(ulong nodeId) =>
            GetDevices().Where(d => d.MatterNodeId == nodeId && !d.Identifier.Contains('_')
                && (MatterMainSensorType(d.Type) is not null || IsMatterFunctionalType(d.Type))).ToList();

        private const uint MatterAttrOnOff = 0x00, MatterAttrLevel = 0x00, MatterAttrColorTemp = 0x07, MatterAttrCoverClosed = 0x0E, MatterAttrLocalTemp = 0x00, MatterAttrHeatSetpoint = 0x12, MatterAttrSystemMode = 0x1C, MatterAttrFanPercentCurrent = 0x03;

        /// <summary>Attribute für den Gerätezustand schaltbarer Matter-Geräte.</summary>
        private static IEnumerable<(uint Cluster, uint Attribute)> MatterFunctionalAttributes(DeviceItem device)
        {
            var type = device.Type;
            if (IsMatterFan(device))
            {
                yield return (MatterClusterId.FanControl, MatterAttrFanPercentCurrent);
                yield break;
            }
            switch (type)
            {
                case DeviceType.Switch or DeviceType.Plug or DeviceType.Light:
                    yield return (MatterClusterId.OnOff, MatterAttrOnOff);
                    break;
                case DeviceType.Dimmer or DeviceType.LightRGB or DeviceType.LightCT or DeviceType.LightRGBCT:
                    yield return (MatterClusterId.OnOff, MatterAttrOnOff);
                    yield return (MatterClusterId.LevelControl, MatterAttrLevel);
                    if (type is DeviceType.LightCT or DeviceType.LightRGBCT)
                        yield return (MatterClusterId.ColorControl, MatterAttrColorTemp);
                    break;
                case DeviceType.Cover:
                    yield return (MatterClusterId.WindowCovering, MatterAttrCoverClosed);
                    break;
                case DeviceType.Lock:
                    yield return (MatterClusterId.DoorLock, 0);
                    break;
                case DeviceType.Valve:
                    yield return (MatterClusterId.ValveConfigurationAndControl, 4);
                    break;
                case DeviceType.TRV:
                    yield return (MatterClusterId.Thermostat, MatterAttrLocalTemp);
                    yield return (MatterClusterId.Thermostat, MatterAttrHeatSetpoint);
                    yield return (MatterClusterId.Thermostat, MatterAttrSystemMode);
                    break;
            }
        }

        private static (uint Cluster, uint Attribute)? MatterSensorAttribute(string type) => type switch
        {
            "Flood" or "DoorWindow" or "Opening" => (MatterClusterId.BooleanState, 0),
            "Smoke" => (MatterClusterId.SmokeCoAlarm, 1),
            "Motion" => (MatterClusterId.OccupancySensing, 0),
            "Temperature" => (MatterClusterId.TemperatureMeasurement, 0),
            "Humidity" => (MatterClusterId.RelativeHumidityMeasurement, 0),
            "Pressure" => (MatterClusterId.PressureMeasurement, 0),
            "Illuminance" => (MatterClusterId.IlluminanceMeasurement, 0),
            "Battery" => (MatterClusterId.PowerSource, 0x0C),
            "Power" => (MatterClusterId.ElectricalPowerMeasurement, 0x08),
            "Voltage" => (MatterClusterId.ElectricalPowerMeasurement, 0x04),
            "Current" => (MatterClusterId.ElectricalPowerMeasurement, 0x05),
            "Energy" => (MatterClusterId.ElectricalEnergyMeasurement, 0x01),
            "Remaining" => (MatterClusterId.OperationalState, 0x02),
            _ => null
        };

        /// <summary>Remaining time: Operational State (0x60) or Oven Cavity Operational State (0x48), both CountdownTime 0x02.</summary>
        private static bool IsMatterSensorReport(string type, uint cluster, uint attribute) =>
            MatterSensorAttribute(type) == (cluster, attribute)
            || (type == SensorTypes.Remaining && cluster == MatterClusterId.OvenCavityOperationalState && attribute == 0x02);

        private static List<(ushort? Endpoint, uint? Cluster, uint? Attribute)> BuildMatterSubscriptionPaths(List<DeviceItem> devices)
        {
            var result = new HashSet<(ushort?, uint?, uint?)>();
            foreach (var device in devices)
            {
                if (MatterMainSensorType(device.Type) is { } main && MatterSensorAttribute(main) is { } m)
                {
                    result.Add((device.MatterEndpointId, m.Cluster, m.Attribute));
                }
                foreach (var (c, a) in MatterFunctionalAttributes(device))
                    result.Add((device.MatterEndpointId, c, a));
                foreach (var sensor in device.Sensors?.ToList() ?? [])
                {
                    if (MatterSensorAttribute(sensor.Type) is { } s)
                        result.Add(((ushort)sensor.Id, s.Cluster, s.Attribute));
                    if (sensor.Type == SensorTypes.Remaining)
                        result.Add(((ushort)sensor.Id, MatterClusterId.OvenCavityOperationalState, 0x02));
                }
            }
            return result.ToList();
        }

        private static double? ConvertMatterReport(string type, TlvNode? data)
        {
            if (data is null || data.Type == TlvType.Null)
                return null;
            double Num() => data.Type == TlvType.SignedInt ? data.SignedValue : data.UnsignedValue;
            return type switch
            {
                "Flood" => data.BoolValue ? 1 : 0,
                "DoorWindow" or "Opening" => data.BoolValue ? 0 : 1,
                "Smoke" => data.UnsignedValue != 0 ? 1 : 0,
                "Motion" => (data.UnsignedValue & 1) != 0 ? 1 : 0,
                "Temperature" or "Humidity" => Num() / 100.0,
                "Pressure" => Num(),
                "Illuminance" => data.UnsignedValue == 0 ? null : Math.Pow(10, (data.UnsignedValue - 1) / 10000.0),
                "Battery" => Num() / 2.0,
                "Remaining" => Num() / 60.0,
                "Power" or "Voltage" or "Current" => Num() / 1000.0,
                "Energy" => data.Find(0) is { } e && e.Type != TlvType.Null
                    ? (e.Type == TlvType.SignedInt ? e.SignedValue : e.UnsignedValue) / 1_000_000.0
                    : null,
                _ => null
            };
        }

        private static bool ApplyMatterMainValue(DeviceItem device, string type, double v) => type switch
        {
            SensorTypes.Temperature or SensorTypes.Humidity => device.SetSensorReading(v, SensorTypes.GetCanonicalUnit(type), "0.#"),
            SensorTypes.Pressure => device.SetSensorReading(Math.Round(v), SensorTypes.GetCanonicalUnit(type), "0"),
            SensorTypes.Illuminance => device.SetSensorReading(v, SensorTypes.GetCanonicalUnit(type), "0"),
            SensorTypes.Motion => device.SetSensorText(v != 0 ? "1" : "0"),
            _ => device.SetSensorText(GetLocalizedSensorValue(device.Type, v != 0 ? "1" : "0"))
        };

        /// <summary>Übernimmt Ein/Aus, Helligkeit, Farbtemperatur, Rollladenposition und Thermostattemperatur (Aufruf unter _lockObject).</summary>
        private static bool ApplyMatterFunctionalReport(DeviceItem device, MatterAttributeReport report)
        {
            var data = report.Data;
            if (data is null || data.Type == TlvType.Null || !MatterFunctionalAttributes(device).Contains((report.Cluster, report.Attribute)))
                return false;

            switch (report.Cluster)
            {
                case MatterClusterId.OnOff:
                    if (device.On == data.BoolValue) return false;
                    device.On = data.BoolValue;
                    return true;
                case MatterClusterId.LevelControl:
                    byte percent = MatterEndpoint.LevelToPercent((byte)Math.Min(data.UnsignedValue, 254));
                    byte brightness = (byte)Math.Max(1, percent * 254 / 100);
                    if (device.LightBrightness == brightness) return false;
                    device.LightBrightness = brightness;
                    return true;
                case MatterClusterId.ColorControl:
                    return ApplyReportedColorTemperature(device, (int)Math.Min(data.UnsignedValue, 500));
                case MatterClusterId.WindowCovering:
                    int closed = (int)Math.Min(data.UnsignedValue / 100, 100);
                    bool ch = device.On != closed < 100;
                    device.On = closed < 100;
                    return device.SetSensorReading(100 - closed, "%", "0") | ch;
                case MatterClusterId.DoorLock:
                case MatterClusterId.ValveConfigurationAndControl:
                    if (data.Type == TlvType.Null) return false;
                    bool active = data.UnsignedValue == 1;
                    if (device.On == active) return false;
                    device.On = active;
                    return true;
                case MatterClusterId.FanControl:
                    if (IsDeviceUpdating(device.ID)) return false;
                    int fan = (int)Math.Min(data.UnsignedValue, 100);
                    bool fanChanged = device.On != fan > 0 || (fan > 0 && GetMatterFanPercent(device.ID) != fan);
                    if (fan > 0) _matterFanPercent[device.ID] = fan;
                    device.On = fan > 0;
                    return fanChanged;
                case MatterClusterId.Thermostat when report.Attribute == MatterAttrSystemMode:
                    return ApplyMatterSystemMode(device.ID, (byte)data.UnsignedValue);
                case MatterClusterId.Thermostat:
                    double t = (data.Type == TlvType.SignedInt ? data.SignedValue : data.UnsignedValue) / 100.0;
                    if (report.Attribute == MatterAttrHeatSetpoint)
                    {
                        if (IsDeviceUpdating(device.ID) || Math.Abs(device.TargetTemperature - (float)t) < 0.01f) return false;
                        device.TargetTemperature = (float)t;
                        return true;
                    }
                    return device.SetSensorReading(t, SensorTypes.GetCanonicalUnit(SensorTypes.Temperature), "0.#");
            }
            return false;
        }

        /// <summary>Überträgt Subscription-Reports auf Hauptwert und Zusatzsensoren aller Geräte des Nodes.</summary>
        private static void ApplyMatterReports(ulong nodeId, List<MatterAttributeReport> reports)
        {
            if (reports.Count == 0)
                return;

            foreach (var device in MatterNodeSubscribedDevices(nodeId))
            {
                bool changed = false;
                bool updating = IsDeviceUpdating(device.ID);
                lock (_lockObject)
                {
                    foreach (var report in reports.Where(r => r.Status == 0))
                    {
                        if (!updating && report.Endpoint == device.MatterEndpointId)
                            changed |= ApplyMatterFunctionalReport(device, report);
                        string? mainType = MatterMainSensorType(device.Type);
                        if (mainType is not null && report.Endpoint == device.MatterEndpointId
                            && MatterSensorAttribute(mainType) == (report.Cluster, report.Attribute)
                            && ConvertMatterReport(mainType, report.Data) is { } mv)
                        {
                            if (ApplyMatterMainValue(device, mainType, mv)) changed = true;
                            if (device.Type == DeviceType.MotionSensor && device.On != (mv != 0)) { device.On = mv != 0; changed = true; }
                        }

                        foreach (var sensor in device.Sensors?.ToList() ?? [])
                        {
                            if (sensor.Id != report.Endpoint || !IsMatterSensorReport(sensor.Type, report.Cluster, report.Attribute))
                                continue;
                            if (ConvertMatterReport(sensor.Type, report.Data) is not { } sv)
                                continue;
                            string value = FormatMatterSensorValue(sensor.Type, sv);
                            if (DeviceItem.ReportSensorValue(sensor, value)) changed = true;
                        }
                    }
                    var handled = reports.Where(r => r.Status == 0 && (r.Endpoint == device.MatterEndpointId || (device.Sensors?.Any(s => s.Id == r.Endpoint) ?? false))).ToList();
                    if (handled.Count > 0)
                        device.RegisterReport(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogMatterPush, handled.Count.ToString(),
                            string.Join(", ", (device.Sensors ?? []).Select(s => $"{s.Type}={(s.IsUnknown ? "?" : s.Value)}"))));
                    changed |= MarkDeviceOnlineInternal(device);
                }

                foreach (var sensor in device.Sensors?.ToList() ?? [])
                {
                    string virtualId = $"{device.MACAddress}_{sensor.Type}_{sensor.Id}";
                    if (sensor.ShowAsTile && !string.IsNullOrEmpty(sensor.Value))
                        ProcessMatterSensorDevice(device, sensor, virtualId);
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
        }
    }
}
