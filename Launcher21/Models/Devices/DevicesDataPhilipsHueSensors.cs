using System.Globalization;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Philips Hue sensors (motion, contact) incl. temperature, light level and battery (partial class for DataPoolDevices)
    /// </summary>
    public static partial class DataPoolDevices
    {
        private const int HueSensorIdMain = 0;
        private const int HueSensorIdTemperature = 1;
        private const int HueSensorIdIlluminance = 2;
        private const int HueSensorIdBattery = 3;

        private static bool IsHueSensor(DeviceItem device) =>
            device.SourceType == DeviceSourceType.PhilipsHue && device.Type is DeviceType.MotionSensor or DeviceType.DoorWindowSensor;

        private static async Task PollHueSensorDevice(DeviceItem device, CancellationToken token)
        {
            if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey) || string.IsNullOrEmpty(device.SourceId))
                return;

            var resources = await DevicesDataPhilipsHue.GetSensorResources(device.NetworkAddress, device.HueApiKey, device.SourceId, token).ConfigureAwait(false);
            bool reachable = resources is not null && !resources.Any(r =>
                r.TryGetProperty("type", out var t) && t.GetString() == "zigbee_connectivity"
                && r.TryGetProperty("status", out var st) && st.GetString() is { Length: > 0 } s && s != "connected");
            if (resources is null || !reachable)
            {
                if (ShouldMarkDeviceOffline(device))
                    MarkDeviceOffline(device, resources is null ? "No status response" : "Not reachable (Zigbee)");
                else
                    EnsureOnlineIfIgnored(device);
                return;
            }

            bool changed;
            lock (_lockObject)
            {
                changed = MarkDeviceOnlineInternal(device);
                EnsureHueMainSensor(device);
                foreach (var r in resources)
                    changed |= ApplyHueSensorResource(device, r);
                if (resources.Any())
                    device.Log(() => "Hue: " + string.Join(", ", (device.Sensors ?? []).Select(s => $"{s.Type}={(s.IsUnknown ? "?" : s.Value)}")));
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

        /// <summary>Applies a v2 sensor resource (full or event delta). Returns true if changed. Caller holds _lockObject.</summary>
        private static bool ApplyHueSensorResource(DeviceItem device, JsonElement r)
        {
            string? type = r.TryGetProperty("type", out var t) ? t.GetString() : null;
            switch (type)
            {
                case "motion":
                    {
                        bool? m = ReadHueBool(r, "motion", "motion_report", "motion") ?? ReadHueBool(r, "motion", null, "motion");
                        return m.HasValue && SetHueMainState(device, m.Value);
                    }
                case "contact":
                    if (r.TryGetProperty("contact_report", out var cr) && cr.TryGetProperty("state", out var cs) && cs.GetString() is { } state)
                        return SetHueMainState(device, state == "no_contact");
                    return false;
                case "temperature":
                    {
                        double? v = ReadHueNumber(r, "temperature", "temperature_report", "temperature") ?? ReadHueNumber(r, "temperature", null, "temperature");
                        return v.HasValue && SetHueSubSensor(device, HueSensorIdTemperature, "Temperature", "°C", v.Value.ToString("0.#", CultureInfo.InvariantCulture));
                    }
                case "light_level":
                    {
                        double? v = ReadHueNumber(r, "light", "light_level_report", "light_level") ?? ReadHueNumber(r, "light", null, "light_level");
                        if (!v.HasValue) return false;
                        double lux = v.Value <= 0 ? 0 : Math.Pow(10, (v.Value - 1) / 10000.0);
                        return SetHueSubSensor(device, HueSensorIdIlluminance, "Illuminance", " lx", lux.ToString("0", CultureInfo.InvariantCulture));
                    }
                case "device_power":
                    {
                        double? v = ReadHueNumber(r, "power_state", null, "battery_level");
                        return v.HasValue && SetHueSubSensor(device, HueSensorIdBattery, "Battery", "%", v.Value.ToString("0", CultureInfo.InvariantCulture));
                    }
            }
            return false;
        }

        private static bool? ReadHueBool(JsonElement r, string obj, string? report, string prop)
        {
            if (!r.TryGetProperty(obj, out var o)) return null;
            if (report is not null && !o.TryGetProperty(report, out o)) return null;
            return o.TryGetProperty(prop, out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.GetBoolean() : null;
        }

        private static double? ReadHueNumber(JsonElement r, string obj, string? report, string prop)
        {
            if (!r.TryGetProperty(obj, out var o)) return null;
            if (report is not null && !o.TryGetProperty(report, out o)) return null;
            return o.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : null;
        }

        private static string HueMainSensorType(DeviceItem device) =>
            SensorTypes.GetMainSensorTypes(device.Type).FirstOrDefault() is { } t && t != SensorTypes.Opening ? t : SensorTypes.DoorWindow;

        private static SensorItem EnsureHueMainSensor(DeviceItem device)
        {
            device.Sensors ??= new List<SensorItem>();
            string mainType = HueMainSensorType(device);
            var main = device.Sensors.FirstOrDefault(s => s.Id == HueSensorIdMain && s.Type == mainType);
            if (main is null)
            {
                main = new SensorItem
                {
                    Id = HueSensorIdMain,
                    Type = mainType,
                    Value = string.Empty,
                    ShowOnDeviceTile = true,
                    IsDefaultSensor = !device.Sensors.Any(s => s.IsDefaultSensor)
                };
                SensorWarningDefaults.ApplyDefaults(main, false);
                device.Sensors.Insert(0, main);
                _saveRequired = true;
            }
            return main;
        }

        private static bool SetHueMainState(DeviceItem device, bool active)
        {
            bool changed = false;
            var main = EnsureHueMainSensor(device);
            string raw = active ? "1" : "0";
            if (main.Value != raw || main.IsUnknown) { main.Value = raw; changed = true; }
            if (device.On != active) { device.On = active; changed = true; }
            if (device.SetSensorText(GetLocalizedSensorValue(device.Type, raw))) changed = true;
            return changed;
        }

        private static bool SetHueSubSensor(DeviceItem device, int id, string type, string unit, string value)
        {
            device.Sensors ??= new List<SensorItem>();
            var sensor = device.Sensors.FirstOrDefault(s => s.Id == id && s.Type == type);
            if (sensor is null)
            {
                sensor = new SensorItem { Id = id, Type = type, Value = value, Unit = unit, ShowOnDeviceTile = true };
                SensorWarningDefaults.ApplyDefaults(sensor, false);
                device.Sensors.Add(sensor);
                _saveRequired = true;
                return true;
            }
            return DeviceItem.ReportSensorValue(sensor, value);
        }
    }
}
