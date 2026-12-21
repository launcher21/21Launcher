using Launcher21.Models;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Parser for BTHome protocol sensor data from Shelly Bluetooth devices.
    /// Reference: https://bthome.io/format/
    /// </summary>
    internal static class DevicesShellyBTParser
    {
        /// <summary>
        /// BLU device as reported by older Shelly gateways (e.g. SNGW-BT01) via BLE.CloudRelay.ListInfos.
        /// These gateways have no bthomedevice/bthomesensor components; values come as raw BTHome service data.
        /// </summary>
        public sealed record CloudRelayDevice(string Mac, string? Name, int? ModelId, List<(int ObjId, double Value)> Values);

        /// <summary>
        /// Reads all BLU devices from BLE.CloudRelay.ListInfos (paginated). Returns an empty list if unsupported.
        /// </summary>
        public static async Task<List<CloudRelayDevice>> GetCloudRelayDevicesAsync(HttpClient client, string gatewayAddress, CancellationToken token)
        {
            var result = new List<CloudRelayDevice>();
            int offset = 0;
            int total = int.MaxValue;
            while (offset < total)
            {
                using var response = await client.GetAsync(new Uri($"{gatewayAddress}rpc/BLE.CloudRelay.ListInfos?offset={offset}"), token);
                if (!response.IsSuccessStatusCode)
                    break;

                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                var root = doc.RootElement;
                if (root.TryGetProperty("total", out var totalProp) && totalProp.TryGetInt32(out int t))
                    total = t;
                if (!root.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Array)
                    break;

                int count = devices.GetArrayLength();
                if (count == 0)
                    break;
                offset += count;

                foreach (var entry in devices.EnumerateArray())
                {
                    foreach (var prop in entry.EnumerateObject())
                    {
                        var info = prop.Value;
                        string? name = info.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                        int? modelId = info.TryGetProperty("model", out var m) && m.TryGetInt32(out int mid) && mid > 0 ? mid : null;
                        var values = new List<(int, double)>();
                        if (info.TryGetProperty("sdata", out var sdata) &&
                            sdata.TryGetProperty("fcd2", out var fcd2) &&
                            fcd2.ValueKind == JsonValueKind.String)
                        {
                            values = DecodeBTHome(fcd2.GetString(), out int? deviceTypeId);
                            modelId ??= deviceTypeId;
                        }
                        result.Add(MergeWithLastKnown(new CloudRelayDevice(NormalizeMacAddress(prop.Name), name, modelId, values)));
                    }
                }
            }
            return result;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CloudRelayDevice> _lastCloudRelay = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// BLU devices alternate between data packets and info packets (device type/firmware only, e.g. no window state).
        /// Keeps the last known values and model per MAC so a sensor does not lose its state or type.
        /// </summary>
        private static CloudRelayDevice MergeWithLastKnown(CloudRelayDevice current)
        {
            if (_lastCloudRelay.TryGetValue(current.Mac, out var last))
            {
                var values = current.Values.ToList();
                foreach (var old in last.Values)
                {
                    if (!values.Any(v => v.ObjId == old.ObjId))
                        values.Add(old);
                }
                current = current with { ModelId = current.ModelId ?? last.ModelId, Name = current.Name ?? last.Name, Values = values };
            }
            _lastCloudRelay[current.Mac] = current;
            return current;
        }

        /// <summary>
        /// Decodes an unencrypted BTHome v2 service data payload (base64). Device type id (0xF0) is returned separately.
        /// </summary>
        public static List<(int ObjId, double Value)> DecodeBTHome(string? base64, out int? deviceTypeId)
        {
            deviceTypeId = null;
            var values = new List<(int, double)>();
            if (string.IsNullOrEmpty(base64))
                return values;

            byte[] data;
            try { data = Convert.FromBase64String(base64); }
            catch (FormatException) { return values; }

            // Byte 0: device info - bit 0 = encrypted, bits 5-7 = version (2)
            if (data.Length < 2 || (data[0] & 0x01) != 0 || (data[0] >> 5) != 2)
                return values;

            int i = 1;
            while (i < data.Length)
            {
                int objId = data[i++];
                if (!TryGetBTHomeFormat(objId, out int len, out bool signed, out double factor))
                    break; // unknown object id - length unknown, stop parsing
                if (i + len > data.Length)
                    break;

                long raw = 0;
                for (int b = len - 1; b >= 0; b--)
                    raw = (raw << 8) | data[i + b];
                if (signed && len < 8 && (raw & (1L << (len * 8 - 1))) != 0)
                    raw -= 1L << (len * 8);
                i += len;

                if (objId == 0xF0)
                    deviceTypeId = (int)raw;
                else if (objId != 0x00 && objId < 0xF0)
                    values.Add((objId, raw * factor));
            }
            return values;
        }

        private static bool TryGetBTHomeFormat(int objId, out int len, out bool signed, out double factor)
        {
            signed = false;
            factor = 1;
            switch (objId)
            {
                case 0x00: case 0x01: case 0x09: case 0x2E: case 0x2F: case 0x3A: case 0x60:
                case >= 0x0F and <= 0x11:
                case >= 0x15 and <= 0x2D:
                    len = 1; break;
                case 0x46: len = 1; factor = 0.1; break;
                case 0x57: case 0x59: len = 1; signed = true; break;
                case 0x58: len = 1; signed = true; factor = 0.35; break;
                case 0x02: case 0x08: len = 2; signed = true; factor = 0.01; break;
                case 0x03: case 0x14: len = 2; factor = 0.01; break;
                case 0x06: case 0x07: len = 2; factor = 0.01; break;
                case 0x0C: len = 2; factor = 0.001; break;
                case 0x0D: case 0x0E: case 0x12: case 0x13: case 0x3D: case 0x40: case 0x56:
                    len = 2; break;
                case 0x3C: len = 2; break;
                case 0x3F: case 0x45: len = 2; signed = true; factor = 0.1; break;
                case 0x41: case 0x4A: len = 2; factor = 0.1; break;
                case 0x43: case 0x44: case 0x51: case 0x52: len = 2; factor = 0.001; break;
                case 0x47: len = 2; factor = 0.1; break;
                case 0x48: case 0x49: len = 2; factor = 0.001; break;
                case 0x5A: len = 2; signed = true; break;
                case 0x5D: len = 2; signed = true; factor = 0.001; break;
                case 0x5E: case 0x5F: len = 2; factor = 0.01; break;
                case 0xF0: len = 2; break;
                case 0x04: case 0x05: case 0x0B: len = 3; factor = 0.01; break;
                case 0x0A: case 0x4B: len = 3; factor = 0.001; break;
                case 0x42: len = 3; factor = 0.001; break;
                case 0xF2: len = 3; break;
                case 0x3E: case 0x50: case 0xF1: len = 4; break;
                case 0x4C: case 0x4D: case 0x4E: case 0x4F: case 0x55: len = 4; factor = 0.001; break;
                case 0x5B: len = 4; signed = true; break;
                case 0x5C: len = 4; signed = true; factor = 0.01; break;
                default: len = 0; return false;
            }
            return true;
        }

        /// <summary>
        /// Infers the Shelly BLU model from the decoded BTHome objects when no model id is available.
        /// </summary>
        public static (string ModelCode, DeviceType DeviceType) InferModel(CloudRelayDevice device)
        {
            if (device.ModelId is int modelId)
            {
                var mapped = MapModelId(modelId);
                if (mapped.ModelCode != "Unknown")
                    return mapped;
            }
            var ids = device.Values.Select(v => v.ObjId).ToHashSet();
            if (ids.Contains(0x2D) || ids.Contains(0x1A)) return MapModelId(2);
            if (ids.Contains(0x21)) return MapModelId(5);
            if (ids.Contains(0x45) || ids.Contains(0x02) || ids.Contains(0x2E) || ids.Contains(0x03)) return MapModelId(3);
            if (ids.Contains(0x3A)) return MapModelId(1);
            return ("Unknown", DeviceType.GenericSensor);
        }

        /// <summary>
        /// Converts decoded BTHome values to sensor items (Id = 200 + object id, stable across polls).
        /// </summary>
        public static List<SensorItem> ToSensorItems(CloudRelayDevice device)
        {
            var sensors = new List<SensorItem>();
            foreach (var (objId, value) in device.Values)
            {
                var (type, unit) = MapObjectId(objId);
                if (type == "Unknown" || sensors.Any(s => s.Type == type))
                    continue;
                sensors.Add(new SensorItem
                {
                    Id = 200 + objId,
                    Type = type,
                    Value = FormatSensorValue(type, value),
                    Unit = unit
                });
            }

            // Info packets (battery/device type/firmware only) carry no state: create the main sensor
            // of the known model as "unknown" so it is the main sensor from the start (not the battery)
            var (mainObjId, mainType) = InferModel(device).DeviceType switch
            {
                DeviceType.DoorWindowSensor => (0x2D, SensorTypes.DoorWindow),
                DeviceType.MotionSensor => (0x21, SensorTypes.Motion),
                _ => (0, string.Empty)
            };
            if (mainObjId != 0 && !sensors.Any(s => SensorTypes.IsMainSensorType(s.Type, InferModel(device).DeviceType)
                || (mainType == SensorTypes.Motion && s.Type == SensorTypes.Opening)))
            {
                sensors.Add(new SensorItem { Id = 200 + mainObjId, Type = mainType, Value = string.Empty, Unit = string.Empty, IsUnknown = true });
            }
            return sensors;
        }

        /// <summary>
        /// Parses sensor components from a Shelly GetComponents JSON response for a specific BT device.
        /// </summary>
        /// <param name="componentsArray">The "components" array from the JSON response</param>
        /// <param name="targetMac">The normalized MAC address (uppercase, no colons) of the target BT device</param>
        /// <returns>List of parsed SensorItem objects</returns>
        public static List<SensorItem> ParseSensorsFromComponents(JsonElement componentsArray, string targetMac)
        {
            var sensors = new List<SensorItem>();


            foreach (var comp in componentsArray.EnumerateArray())
            {
                if (!comp.TryGetProperty("key", out var keyProp))
                    continue;

                string key = keyProp.GetString() ?? "";

                // Only process bthomesensor:* components
                if (!key.StartsWith("bthomesensor:", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Check if this sensor belongs to our BT device (by MAC address in config)
                if (!comp.TryGetProperty("config", out var configProp))
                    continue;

                if (!configProp.TryGetProperty("addr", out var addrProp))
                    continue;

                string? sensorAddr = addrProp.GetString();
                if (string.IsNullOrEmpty(sensorAddr))
                    continue;

                // Compare normalized MAC addresses
                string normalizedSensorAddr = NormalizeMacAddress(sensorAddr);
                if (normalizedSensorAddr != targetMac)
                    continue;

                // This sensor belongs to our BT device - extract the value
                // ? FIX: Pass the key to get the unique component ID
                var sensor = ParseSensorComponent(comp, configProp, key);
                if (sensor != null)
                {
                    // ? FIX: Deduplicate by Type - Shelly BLU D/W sends both 0x1A and 0x2D as "DoorWindow"
                    // Only keep the first one for each type
                    var dup = sensors.FirstOrDefault(s => s.Type == sensor.Type);
                    if (dup is null)
                    {
                        sensors.Add(sensor);
                    }
                    else if (dup.IsUnknown && !sensor.IsUnknown)
                    {
                        sensors[sensors.IndexOf(dup)] = sensor;
                    }
                }
            }

            return sensors;
        }

        /// <summary>
        /// Parses a BTHome device entry from components to extract device information.
        /// </summary>
        public static (string? Mac, string? Name, string ModelCode, DeviceType DeviceType)? ParseBTHomeDevice(JsonElement component)
        {
            if (!component.TryGetProperty("key", out var keyProp))
                return null;

            string key = keyProp.GetString() ?? "";

            // Only look for bthomedevice:* (the actual BT device entries)
            if (!key.StartsWith("bthomedevice:", StringComparison.OrdinalIgnoreCase))
                return null;

            // Get config.addr for MAC address
            if (!component.TryGetProperty("config", out var configProp))
                return null;

            if (!configProp.TryGetProperty("addr", out var addrProp))
                return null;

            string? btAddress = addrProp.GetString();
            if (string.IsNullOrEmpty(btAddress))
                return null;

            // Normalize MAC address
            string btMac = NormalizeMacAddress(btAddress);

            // Get name from config
            string? btName = null;
            if (configProp.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
            {
                btName = nameProp.GetString();
            }

            // Get model_id from attrs
            string modelCode = "Unknown";
            DeviceType deviceType = DeviceType.GenericSensor;

            if (component.TryGetProperty("attrs", out var attrsProp) &&
                attrsProp.TryGetProperty("model_id", out var modelIdProp) &&
                modelIdProp.TryGetInt32(out int modelId))
            {
                (modelCode, deviceType) = MapModelId(modelId);
            }


            return (btMac, btName, modelCode, deviceType);
        }

        /// <summary>
        /// Parses a single sensor component and returns a SensorItem.
        /// Uses the unique component ID from the key (e.g., "bthomesensor:200" -> 200).
        /// </summary>
        private static SensorItem? ParseSensorComponent(JsonElement comp, JsonElement configProp, string componentKey)
        {
            if (!comp.TryGetProperty("status", out var statusProp))
                return null;

            // Get obj_id for sensor type
            int? objId = null;
            if (configProp.TryGetProperty("obj_id", out var objIdProp) && objIdProp.TryGetInt32(out int oid))
            {
                objId = oid;
            }

            // Get value
            double? value = ParseSensorValue(statusProp);

            if (!objId.HasValue)
                return null;

            // Get name from config
            string? sensorName = null;
            if (configProp.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
            {
                sensorName = nameProp.GetString();
            }

            // Map obj_id to sensor type and unit
            var (sensorType, sensorUnit) = MapObjectId(objId.Value);

            // Format value based on type
            // Not yet reported since gateway start (value null): keep the sensor as "unknown" so the
            // main sensor exists from the start and is not replaced by e.g. the battery
            string formattedValue = value.HasValue ? FormatSensorValue(sensorType, value.Value) : string.Empty;

            // ? FIX: Use the unique ID from the component key (e.g., "bthomesensor:200" -> 200)
            // This is already unique per sensor and consistent across all polling cycles
            int componentId = GetIdFromComponentKey(componentKey);

            return new SensorItem
            {
                Id = componentId,
                Type = sensorType,
                Value = formattedValue,
                Unit = sensorUnit,
                UserName = sensorName,
                IsUnknown = !value.HasValue
            };
        }

        /// <summary>
        /// Extracts the numeric ID from a component key (e.g., "bthomesensor:200" -> 200)
        /// </summary>
        private static int GetIdFromComponentKey(string key)
        {
            int colonIndex = key.LastIndexOf(':');
            if (colonIndex >= 0 && colonIndex < key.Length - 1)
            {
                if (int.TryParse(key.AsSpan(colonIndex + 1), out int id))
                    return id;
            }
            return 0;
        }

        /// <summary>
        /// Parses the sensor value from the status property.
        /// </summary>
        private static double? ParseSensorValue(JsonElement statusProp)
        {
            if (!statusProp.TryGetProperty("value", out var valueProp))
                return null;

            return valueProp.ValueKind switch
            {
                JsonValueKind.Number => valueProp.GetDouble(),
                JsonValueKind.True => 1,
                JsonValueKind.False => 0,
                _ => null
            };
        }

        /// <summary>
        /// Maps BTHome object ID to sensor type and unit.
        /// Reference: https://bthome.io/format/
        /// </summary>
        public static (string Type, string Unit) MapObjectId(int objId)
        {
            return objId switch
            {
                0x01 => ("Battery", "%"),
                0x02 => ("Temperature", "°C"),
                0x03 => ("Humidity", "%"),
                0x04 => ("Pressure", " hPa"),
                0x05 => ("Illuminance", " lx"),
                0x08 => ("Dewpoint", "°C"),
                0x0A => ("Power", " W"),        // Power in W (0.01 factor)
                0x0B => ("Power", " W"),        // Power in W (0.1 factor)
                0x0C => ("Voltage", " V"),      // Voltage in V (0.001 factor)
                0x15 => ("Motion", ""),         // Motion (binary)
                // ? FIX: Shelly BLU D/W sends both 0x1A (Door) and 0x2D (Window) for the same sensor
                // Map both to "DoorWindow" - they will be deduplicated by ID
                0x1A => ("DoorWindow", ""),     // Door (binary) - Shelly BLU D/W primary sensor
                0x1B => ("GarageDoor", ""),     // Garage Door (binary)
                0x21 => ("Opening", ""),        // Opening (binary) - Shelly BLU Motion uses this for Motion
                0x2D => ("DoorWindow", ""),     // Window (binary) - Shelly BLU D/W (same as Door, different obj_id)
                0x2E => ("Humidity", "%"),
                0x3F => ("Rotation", "°"),      // Rotation angle for Door/Window sensors
                0x45 => ("Temperature", "°C"),  // Shelly BLU H&T uses this
                0x46 => ("Humidity", "%"),
                0x52 => ("Tilt", "°"),          // Tilt angle
                _ => ("Unknown", "")
            };
        }

        /// <summary>
        /// Maps Shelly BLU model_id to model code and device type.
        /// </summary>
        public static (string ModelCode, DeviceType DeviceType) MapModelId(int modelId)
        {
            return modelId switch
            {
                1 => ("SBBT-002", DeviceType.Button),
                2 => ("SBDW-002", DeviceType.DoorWindowSensor),
                3 => ("SBHT-003", DeviceType.TemperatureSensor),
                4 => ("SBDI-003", DeviceType.DistanceSensor),
                5 => ("SBMS-002", DeviceType.MotionSensor),
                6 => ("SBBT-004CEU", DeviceType.Button),
                7 => ("SBBT-004CUS", DeviceType.Button),
                _ => ("Unknown", DeviceType.GenericSensor)
            };
        }

        /// <summary>
        /// Formats a sensor value based on its type.
        /// </summary>
        public static string FormatSensorValue(string sensorType, double value)
        {
            return sensorType switch
            {
                "Temperature" or "Dewpoint" => value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                "Humidity" or "Moisture" or "Battery" => value.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                "Illuminance" => value.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                "Voltage" => value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                "Rotation" or "Tilt" => value.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                "Motion" or "Opening" or "DoorWindow" or "Flood" or "Smoke" =>
                    value.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                _ => value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
            };
        }

        /// <summary>
        /// Normalizes a MAC address to uppercase without colons.
        /// </summary>
        public static string NormalizeMacAddress(string macAddress)
        {
            return macAddress.Replace(":", "").ToUpperInvariant();
        }

        /// <summary>
        /// Corrects sensor types based on the device type context.
        /// Fixes Shelly BLU Motion bug where obj_id 0x21 (Opening) is used for Motion detection.
        /// </summary>
        public static void CorrectSensorTypesForDevice(List<SensorItem> sensors, DeviceType deviceType)
        {
            if (sensors == null || sensors.Count == 0)
                return;

            // Shelly BLU Motion sensor bug: Uses obj_id 0x21 which maps to "Opening",
            // but it should be "Motion" for Motion sensors
            if (deviceType == DeviceType.MotionSensor || deviceType == DeviceType.PresenceSensor)
            {
                foreach (var sensor in sensors)
                {
                    if (sensor.Type == global::Launcher21.Models.Devices.SensorTypes.Opening)
                    {
                        sensor.Type = "Motion";
                    }
                }
            }

            // Shelly BLU Door/Window sensor: "Opening" is correct, no change needed
            // But if we get "Motion" on a DoorWindowSensor, correct it
            if (deviceType is DeviceType.DoorWindowSensor or DeviceType.OpeningSensor)
            {
                foreach (var sensor in sensors)
                {
                    if (sensor.Type == global::Launcher21.Models.Devices.SensorTypes.Motion)
                    {
                        sensor.Type = "Opening";
                    }
                }
            }
        }

        /// <summary>
        /// Filters out the primary sensor from the badges list.
        /// The primary sensor value is already shown in the main value field.
        /// </summary>
        public static void FilterPrimarySensorForBadges(List<SensorItem> sensors, DeviceType deviceType)
        {
            // User selection (IsDefaultSensor) first, then the main type of the device type
            if (SensorTypes.ResolveMainSensor(sensors, deviceType, allowFallback: false) is { } primarySensor)
                sensors.Remove(primarySensor);
        }

        /// <summary>
        /// Gets the primary sensor value for display based on device type.
        /// </summary>
        public static string GetPrimarySensorValue(DeviceType deviceType, List<SensorItem> sensors, Func<DeviceType, string, string> localizeFunc)
        {
            var primarySensor = GetPrimarySensor(deviceType, sensors);
            if (primarySensor == null)
                return string.Empty;

            // For binary sensors, localize the value
            if (SensorTypes.IsBinary(primarySensor.Type))
            {
                return localizeFunc(SensorTypes.ToDeviceType(primarySensor.Type, deviceType), primarySensor.Value);
            }

            return string.IsNullOrWhiteSpace(primarySensor.Value) ? string.Empty : primarySensor.FullValue;
        }

        /// <summary>Applies the primary sensor (raw value, unit and display text) as device main value.</summary>
        public static void ApplyPrimarySensor(DeviceItem device, DeviceType deviceType, List<SensorItem> sensors, Func<DeviceType, string, string> localizeFunc)
        {
            var primarySensor = GetPrimarySensor(deviceType, sensors);
            if (primarySensor is null)
            {
                device.SetSensorText(string.Empty);
                return;
            }
            device.SetSensorRawFrom(primarySensor);
            device.SetSensorText(GetPrimarySensorValue(deviceType, sensors, localizeFunc), keepRaw: true);
        }

        private static SensorItem? GetPrimarySensor(DeviceType deviceType, List<SensorItem> sensors) =>
            SensorTypes.ResolveMainSensor(sensors, deviceType);
    }
}
