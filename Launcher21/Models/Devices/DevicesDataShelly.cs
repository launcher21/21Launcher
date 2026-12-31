using Launcher21.Models;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        // Helper to preserve user settings usually found in _devicesInfo or existing device
        private static string GetLocalizedSensorType(string type)
        {
            try
            {
                var context = Android.App.Application.Context;
                if (context == null) return type;

                // Map standard BTHome/Shelly types to localized resources
                // Note: Resource names are fixed (including typo in DevicesTemrerature)
                return type switch
                {
                    "Temperature" => context.GetString(Launcher21.Resource.String.DevicesTemrerature),
                    "Humidity" => context.GetString(Launcher21.Resource.String.DevicesHumidity),
                    "Battery" => context.GetString(Launcher21.Resource.String.DevicesBattery),
                    "Moisture" => context.GetString(Launcher21.Resource.String.DevicesMoisture),
                    "Motion" => context.GetString(Launcher21.Resource.String.DevicesMovement),
                    "Presence" => context.GetString(Launcher21.Resource.String.DevicesPresence),
                    "Illuminance" => context.GetString(Launcher21.Resource.String.DevicesIlluminance),
                    "Pressure" => context.GetString(Launcher21.Resource.String.DevicesPressure),
                    "Dewpoint" => context.GetString(Launcher21.Resource.String.DevicesDewpoint),
                    "Energy" => context.GetString(Launcher21.Resource.String.DevicesEnergy),
                    "Power" => context.GetString(Launcher21.Resource.String.DevicesPower),
                    "Voltage" => context.GetString(Launcher21.Resource.String.DevicesVoltage),
                    "Flood" => context.GetString(Launcher21.Resource.String.DevicesFlood),
                    "Opening" => context.GetString(Launcher21.Resource.String.DevicesOpening),
                    "Door" => context.GetString(Launcher21.Resource.String.DevicesDoor),
                    "Window" => context.GetString(Launcher21.Resource.String.DevicesWindow),
                    "DoorWindow" => context.GetString(Launcher21.Resource.String.DevicesDoorWindow),
                    "Rotation" => context.GetString(Launcher21.Resource.String.DevicesRotation),
                    "Tilt" => context.GetString(Launcher21.Resource.String.DevicesTilt),
                    "Valve" => context.GetString(Launcher21.Resource.String.DevicesValve),
                    "Tampering" => context.GetString(Launcher21.Resource.String.DevicesTampering),
                    "InputDigital" => context.GetString(Launcher21.Resource.String.DevicesInputDigital),
                    "InputAnalog" => context.GetString(Launcher21.Resource.String.DevicesInputAnalog),
                    "CO2" => context.GetString(Launcher21.Resource.String.DevicesCO2),
                    "PM25" => context.GetString(Launcher21.Resource.String.DevicesPM25),
                    "PM10" => context.GetString(Launcher21.Resource.String.DevicesPM10),
                    "VOC" => context.GetString(Launcher21.Resource.String.DevicesVOC),
                    "Problem" => context.GetString(Launcher21.Resource.String.DevicesProblem),
                    "Remaining" => context.GetString(Launcher21.Resource.String.DevicesRemaining),
                    "Charging" => context.GetString(Launcher21.Resource.String.DevicesCharging),
                    _ when type.StartsWith("Input") => context.GetString(Launcher21.Resource.String.DevicesInput),
                    _ => type
                };
            }
            catch 
            {
                return type; 
            }
        }

        // Get display name for a sensor: UserName if set, otherwise localized type without trailing numbers
        public static string GetSensorDisplayName(SensorItem sensor)
        {
            var preferredName = SensorDefaultNames.PreferredName(sensor.UserName, sensor.SourceName);
            if (preferredName is not null)
                return preferredName;

            var context = Android.App.Application.Context;
            int nameResource = sensor.DefaultName switch
            {
                SensorDefaultName.Battery => Resource.String.DevicesBattery,
                SensorDefaultName.Connection => Resource.String.SensorNameConnection,
                SensorDefaultName.BatteryAndConnection => Resource.String.SensorNameBatteryAndConnection,
                _ => 0
            };
            if (nameResource != 0)
                return context.GetString(nameResource);

            // Extract the base type without numbers (e.g., "Battery 201" -> "Battery")
            string baseType = System.Text.RegularExpressions.Regex.Replace(sensor.Type, @"\s*\d+\s*$", "").Trim();
            
            // Localize the base type
            string localizedType = GetLocalizedSensorType(baseType);
            
            // For Input/Switch types, append the ID to distinguish multiple inputs/switches
            // For other sensor types, use the localized name without numbers
            if (baseType.StartsWith("Input", StringComparison.OrdinalIgnoreCase) || 
                baseType.StartsWith("Switch", StringComparison.OrdinalIgnoreCase))
            {
                return $"{localizedType} {sensor.Id}";
            }
            
            // For all other sensor types, return just the localized name (no numbers)
            return localizedType;
        }

        /// <summary>
        /// Returns the appropriate drawable resource ID for a given sensor type string.
        /// Used by device tiles and status tile to show correct icons.
        /// </summary>
        public static int GetSensorIconResource(string sensorType)
        {
            return sensorType switch
            {
                // Temperature & Climate
                "Temperature" => Launcher21.Resource.Drawable.devicethermometer,
                "Humidity" => Launcher21.Resource.Drawable.devicehumidity,
                "Pressure" => Launcher21.Resource.Drawable.devicepressure,
                "Dewpoint" => Launcher21.Resource.Drawable.devicethermometerlow,
                "Moisture" => Launcher21.Resource.Drawable.devicewater,

                // Power & Energy
                "Power" => Launcher21.Resource.Drawable.devicepowermeter,
                "Energy" => Launcher21.Resource.Drawable.deviceenergy,
                "Voltage" or "Voltmeter" => Launcher21.Resource.Drawable.devicegauge,
                "Battery" => Launcher21.Resource.Drawable.FABBattery100,

                // Binary Sensors
                "Motion" => Launcher21.Resource.Drawable.devicemotionon,
                "Presence" => Launcher21.Resource.Drawable.devicemotionon,
                "Door" or "Window" or "Opening" or "DoorWindow" => Launcher21.Resource.Drawable.devicewindowclosed,
                "Flood" => Launcher21.Resource.Drawable.devicewaternone,
                "Smoke" => Launcher21.Resource.Drawable.devicesmokedetect,
                "Tampering" => Launcher21.Resource.Drawable.devicethief,
                "Problem" => Launcher21.Resource.Drawable.devicetamper,
                "Connectivity" => Launcher21.Resource.Drawable.FABWifi,
                "Charging" => Launcher21.Resource.Drawable.FABBattery100,

                // Air quality
                "CO2" or "PM25" or "PM10" or "VOC" => Launcher21.Resource.Drawable.deviceairquality,

                // Light & Environment
                "Illuminance" => Launcher21.Resource.Drawable.devicebrightness,
                "Remaining" => Launcher21.Resource.Drawable.timetimer,

                // Position & Angle
                "Rotation" => Launcher21.Resource.Drawable.deviceangle,
                "Tilt" => Launcher21.Resource.Drawable.devicerotate,
                "Distance" => Launcher21.Resource.Drawable.devicedistancevertical,

                // Climate Control
                "Valve" => Launcher21.Resource.Drawable.devicevalve,

                // Switches & Relays
                "Switch" or "Relay" or "Plug" => Launcher21.Resource.Drawable.deviceswitchon,

                // Inputs & Buttons
                "Input" => Launcher21.Resource.Drawable.deviceinput,
                "InputDigital" => Launcher21.Resource.Drawable.devicetoggleoff,
                "InputAnalog" => Launcher21.Resource.Drawable.devicegauge,
                "Button" => Launcher21.Resource.Drawable.devicebuttonopen,

                // Fallback
                _ => Launcher21.Resource.Drawable.devicegauge
            };
        }

        /// <summary>
        /// ? NEW: Helper to detect motion from numeric or string values
        /// Handles: 0, 0.0, 0,0, false = no motion | >0, 1, true, detected = motion
        /// </summary>
        private static bool IsMotionDetected(string rawValue)
        {
            if (string.IsNullOrEmpty(rawValue))
                return false;
            
            // Try numeric parsing first (handles "0", "0.0", "0,0", "1", "1.0", etc.)
            string cleanValue = rawValue.Replace(",", ".").Trim();
            if (double.TryParse(cleanValue, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double numVal))
            {
                return numVal > 0;
            }
            
            // Fallback for non-numeric strings
            string lowerValue = rawValue.ToLowerInvariant();
            return lowerValue != "false" &&
                   lowerValue != "off" &&
                   lowerValue != "aus" &&
                   lowerValue != "ruhe" &&
                   lowerValue != "ruhig" &&
                   lowerValue != "quiet";
        }

        /// <summary>
        /// ? NEW: Get localized sensor value based on DeviceType and raw value
        /// Converts raw sensor values (0, 1, true, false, etc.) to localized strings
        /// </summary>
        public static string GetLocalizedSensorValue(DeviceType deviceType, string rawValue)
        {
            if (string.IsNullOrEmpty(rawValue))
                return string.Empty;
            
            var context = Android.App.Application.Context;
            string lowerValue = rawValue.ToLowerInvariant();
            
            return deviceType switch
            {
                // Binary sensors with On/Off states
                DeviceType.Switch or DeviceType.Relay or DeviceType.Plug or DeviceType.InputDigital or DeviceType.Button =>
                    (lowerValue == "1" || lowerValue == "true" || lowerValue == "on") 
                        ? context.Resources!.GetString(Resource.String.On)!
                        : context.Resources!.GetString(Resource.String.Off)!,

                // Door/Window sensors
                DeviceType.DoorWindowSensor or DeviceType.OpeningSensor =>
                    (lowerValue == "1" || lowerValue == "true" || lowerValue == "open" || lowerValue == "offen")
                        ? context.Resources!.GetString(Resource.String.Open)!
                        : context.Resources!.GetString(Resource.String.Closed)!,

                // Flood sensor
                DeviceType.FloodSensor =>
                    (lowerValue == "1" || lowerValue == "true" || lowerValue == "alarm" || lowerValue == "wet" || lowerValue == "nass")
                        ? context.Resources!.GetString(Resource.String.Wet)!
                        : context.Resources!.GetString(Resource.String.Dry)!,

                // Smoke sensor
                DeviceType.SmokeSensor =>
                    (lowerValue == "1" || lowerValue == "true" || lowerValue == "alarm" || lowerValue == "smoke" || lowerValue == "rauch")
                        ? context.Resources!.GetString(Resource.String.Smoke)!
                        : context.Resources!.GetString(Resource.String.Clear)!,

                // Motion/Presence sensors - ? FIX: Numeric parsing: 0/0.0/0,0 = no motion, >0 = motion
                DeviceType.MotionSensor or DeviceType.PresenceSensor =>
                    IsMotionDetected(rawValue)
                        ? context.Resources!.GetString(Resource.String.Motion)!
                        : context.Resources!.GetString(Resource.String.Quiet)!,

                // Tampering/vibration sensor
                DeviceType.TamperSensor =>
                    (lowerValue == "1" || lowerValue == "true" || lowerValue == "alarm")
                        ? context.Resources!.GetString(Resource.String.Tampering)!
                        : context.Resources!.GetString(Resource.String.NoTampering)!,

                // Problem / safety / low battery
                DeviceType.ConnectivitySensor =>
                    (lowerValue == "1" || lowerValue == "true" || lowerValue == "on")
                        ? context.Resources!.GetString(Resource.String.DeviceInfoOnline)!
                        : context.Resources!.GetString(Resource.String.DeviceInfoOffline)!,

                DeviceType.ProblemSensor =>
                    (lowerValue == "1" || lowerValue == "true" || lowerValue == "on" || lowerValue == "problem")
                        ? context.Resources!.GetString(Resource.String.DevicesProblemActive)!
                        : context.Resources!.GetString(Resource.String.DevicesProblemOk)!,

                // All other sensors: return raw value (with units)
                _ => rawValue
            };
        }
        
        /// <summary>
        /// ? NEW: Get localized sensor value based on Type string (for SensorItem.LocalizedValue)
        /// Maps Type string to DeviceType and calls GetLocalizedSensorValue
        /// </summary>
        public static string GetLocalizedSensorValueByType(string sensorType, string rawValue)
        {
            if (string.IsNullOrEmpty(rawValue))
                return string.Empty;
            
            // Map sensorType string to DeviceType
            var deviceType = sensorType switch
            {
                "Motion" or "Presence" => DeviceType.MotionSensor,
                "Opening" or "Door" or "Window" or "DoorWindow" => DeviceType.DoorWindowSensor,
                "Flood" => DeviceType.FloodSensor,
                "Smoke" => DeviceType.SmokeSensor,
                "Tampering" => DeviceType.TamperSensor,
                "Problem" => DeviceType.ProblemSensor,
                "Connectivity" => DeviceType.ConnectivitySensor,
                "Input" or
                "InputAnalog" => DeviceType.InputAnalog,
                "Switch" or "Relay" or "Plug" => DeviceType.Switch,
                "InputDigital" or "Button" => DeviceType.InputDigital,
                _ => DeviceType.GenericSensor  // For non-binary sensors, return raw value
            };

            // Binary type without own wording: generic On/Off instead of raw 1/0
            if (deviceType == DeviceType.GenericSensor && new SensorItem { Type = sensorType }.IsBinarySensor)
                deviceType = DeviceType.InputDigital;
            
            return GetLocalizedSensorValue(deviceType, rawValue);
        }

        /// <summary>
        /// Gets the sensor value to display on the device tile.
        /// Uses the user-selected default sensor if one is marked, otherwise falls back to API value or first sensor.
        /// </summary>
        private static string GetDefaultSensorValue(DeviceItem device, string? apiSensorValue, DeviceType deviceType)
        {
            var source = ResolveMainSensor(device, apiSensorValue, deviceType);
            // Keep raw value/unit of the main sensor on the device for unit-independent consumers
            device.SensorRawValue = source?.NumericValue;
            device.SensorUnit = source?.NumericValue is null ? null : source.Unit.Trim();
            return source?.FullValue ?? GetLocalizedSensorValue(deviceType, apiSensorValue ?? string.Empty);
        }

        /// <summary>Main sensor shown on the tile: user selection, then primary type, then first non-battery sensor (only if no API value).</summary>
        private static SensorItem? ResolveMainSensor(DeviceItem device, string? apiSensorValue, DeviceType deviceType) =>
            // Without an API main value any sensor may provide the main value
            SensorTypes.ResolveMainSensor(device.Sensors, deviceType, allowFallback: string.IsNullOrEmpty(apiSensorValue));

        private static void MergeSensorConfigs(List<SensorItem> newSensors, List<SensorItem>? oldSensors)
        {
            MergeSensorConfigs(newSensors, oldSensors, DeviceType.Unknown);
        }
        
        private static bool IsMainSensorTypeForDevice(string sensorType, DeviceType deviceType) =>
            SensorTypes.IsMainSensorType(sensorType, deviceType);

        private static void MergeSensorConfigs(List<SensorItem> newSensors, List<SensorItem>? oldSensors, DeviceType deviceType)
        {
            if (oldSensors == null || oldSensors.Count == 0)
            {
                // ? NEW: If no old sensors (new device), ensure defaults are correct for visibility
                if (newSensors != null)
                {
                    foreach (var s in newSensors)
                    {
                        s.ShowOnDeviceTile = SensorTypes.ShowAsBadgeByDefault(s.Type, deviceType);

                        // ? FIX: Apply default warning values for new sensors
                        SensorWarningDefaults.ApplyDefaults(s, deviceType is DeviceType.Plug or DeviceType.Switch or DeviceType.Relay);
                    }
                    
                    // ? FIX: Auto-set the primary sensor as default for new devices
                    EnsureDefaultSensorIsSet(newSensors, deviceType);
                }
                return;
            }

            foreach (var newSensor in newSensors)
            {
                // ? FIX: Try exact match first (ID + Type)
                var oldSensor = oldSensors.Find(x => x.Id == newSensor.Id && x.Type == newSensor.Type);
                
                // ? FIX: Migration for old data where all sensors had the same ID
                // Try to match by Type only if ID doesn't match (old sensors may have ID=200, new have ID=20000)
                if (oldSensor == null)
                {
                    oldSensor = oldSensors.Find(x => x.Type == newSensor.Type);
                    if (oldSensor != null)
                    {
                    }
                }
                
                // ? FIX: If not found and new sensor is generic "BTHome", try to match by old ID pattern
                if (oldSensor == null && newSensor.Type == "BTHome")
                {
                     // Try matching by base ID (divide by 100 to get original ID)
                     int baseId = newSensor.Id / 100;
                     oldSensor = oldSensors.Find(x => x.Id == baseId && x.Type != "BTHome");
                     if (oldSensor == null)
                     {
                         // Also try direct ID match
                         oldSensor = oldSensors.Find(x => x.Id == newSensor.Id && x.Type != "BTHome");
                     }
                     
                     if (oldSensor != null)
                     {
                         newSensor.Type = oldSensor.Type;
                         // The generic BTHome value is the raw °C reading
                         newSensor.Unit = UnitsService.IsTemperatureUnit(oldSensor.Unit)
                             ? SensorTypes.GetCanonicalUnit(SensorTypes.Temperature) : oldSensor.Unit;
                     }
                }

                if (oldSensor != null)
                {
                    newSensor.ShowAsTile = oldSensor.ShowAsTile;

                    // ✅ FIX: Always preserve ShowOnDeviceTile from old sensor.
                    // ShowOnDeviceTile defaults to true (SensorItem default), so any false value
                    // was intentionally set — by ConfigureInputSwitchSensorDefaults, EnsureDefaultSensorIsSet,
                    // ProcessOutputChannelDevice, or the user. The previous conditional preserve
                    // (only when oldHasUserConfig or oldShowOnDeviceTile=true) caused sensors that
                    // were programmatically hidden (e.g., non-matching channel sensors in multi-output
                    // devices) to revert to true on re-discovery, showing all badges.
                    newSensor.ShowOnDeviceTile = oldSensor.ShowOnDeviceTile;
                    
                    // ? NEW: Preserve IsDefaultSensor flag
                    newSensor.IsDefaultSensor = oldSensor.IsDefaultSensor;
                    
                    // ? NEW: Preserve warning configuration
                    newSensor.WarningMinValue = oldSensor.WarningMinValue;
                    newSensor.WarningMaxValue = oldSensor.WarningMaxValue;
                    newSensor.WarningOnState = oldSensor.WarningOnState;
                    newSensor.LastTriggered = oldSensor.LastTriggered;
                    newSensor.LastActiveState = oldSensor.LastActiveState;
                    newSensor.WarningLevel = oldSensor.WarningLevel;
                    
                    // ? NEW: Preserve analog input type
                    newSensor.AnalogType = oldSensor.AnalogType;
                    
                    // ? NEW: Preserve Category, DisplayCategory and Group
                    newSensor.DeviceCategory = oldSensor.DeviceCategory;
                    newSensor.DisplayCategoryOverride = oldSensor.DisplayCategoryOverride;
                    newSensor.DeviceGroup = oldSensor.DeviceGroup;
                    newSensor.TileGroupName = oldSensor.TileGroupName;
                    newSensor.TileSortPosition = oldSensor.TileSortPosition;
                    newSensor.TileFavoriteSortPosition = oldSensor.TileFavoriteSortPosition;
                    newSensor.TileRoomSortPosition = oldSensor.TileRoomSortPosition;
                    newSensor.TileRoomFavoriteSortPosition = oldSensor.TileRoomFavoriteSortPosition;
                    
                    // ALWAYS preserve UserName from saved config
                    if (!string.IsNullOrEmpty(oldSensor.UserName))
                    {
                        newSensor.UserName = oldSensor.UserName;
                    }
                }
            }

            // ? NEW: Retain missing sensors that have vital user configuration to prevent configuration loss during transient API failures
            foreach (var oldSensor in oldSensors)
            {
                // If old sensor is NOT in the new list (check exact match or restored type match)
                if (!newSensors.Any(x => x.Id == oldSensor.Id && x.Type == oldSensor.Type))
                {
                    // Check if it has custom config worth saving:
                    // - IsDefaultSensor: User marked this as the main display sensor
                    // - ShowAsTile: User wants this as a separate tile
                    // - !ShowOnDeviceTile: User explicitly disabled badge
                    // - UserName: User renamed the sensor
                    // - Warning config: User set custom warning thresholds
                    bool hasCustomConfig = oldSensor.IsDefaultSensor ||
                                           oldSensor.ShowAsTile || 
                                           !oldSensor.ShowOnDeviceTile || 
                                           !string.IsNullOrEmpty(oldSensor.UserName) ||
                                           oldSensor.WarningMinValue.HasValue ||
                                           oldSensor.WarningMaxValue.HasValue ||
                                           !string.IsNullOrEmpty(oldSensor.WarningOnState) ||
                                           IsMainSensorTypeForDevice(oldSensor.Type, deviceType);
                    
                    if (hasCustomConfig)
                    {
                        newSensors.Add(oldSensor);
                    }
                }
            }
            
            // ? FIX: Ensure a default sensor is always set (for existing devices that might not have one)
            EnsureDefaultSensorIsSet(newSensors, deviceType);
        }
        
        /// <summary>
        /// Ensures that exactly one sensor is marked as the default sensor.
        /// If no sensor is marked, the primary sensor based on device type is marked.
        /// </summary>
        private static void EnsureDefaultSensorIsSet(List<SensorItem> sensors, DeviceType deviceType)
        {
            if (sensors == null || sensors.Count == 0)
                return;

            // Only mark a default sensor for sensor-type devices and TRV.
            // Switch/Relay/Universal/Dimmer/etc. don't display a "main sensor value" on the tile —
            // their sensors are shown as badges only, so none should be hidden.
            bool isSensorDevice = (deviceType >= DeviceType.TemperatureSensor && deviceType <= DeviceType.GenericSensor) || deviceType == DeviceType.TRV;
            if (!isSensorDevice)
                return;

            bool hasMainTypes = SensorTypes.GetMainSensorTypes(deviceType).Length > 0;
            var current = sensors.FirstOrDefault(s => s.IsDefaultSensor);
            // A battery marked as default while the real main sensor is not (yet) reported is replaced as soon as it appears
            if (current is not null && hasMainTypes && current.Type == SensorTypes.Battery
                && !SensorTypes.IsMainSensorType(current.Type, deviceType)
                && SensorTypes.ResolveMainSensor(sensors.Where(s => s != current).ToList(), deviceType, allowFallback: false) is not null)
            {
                current.IsDefaultSensor = false;
                current.ShowOnDeviceTile = true;
                current = null;
            }
            // Generic devices: a default chosen at discovery without a reading (e.g. probe not yet reported, unused input)
            // is replaced by a sensor that actually reports a value
            else if (current is not null && !hasMainTypes && !SensorTypes.HasReading(current)
                && sensors.Any(s => s != current && s.Type != SensorTypes.Battery && SensorTypes.HasReading(s)))
            {
                current.IsDefaultSensor = false;
                current.ShowOnDeviceTile = true;
                current = null;
            }

            if (current is not null)
                return;

            // Never persist a fallback (e.g. battery) as default when the device type defines its main sensor type
            var sensorToMark = SensorTypes.ResolveMainSensor(sensors, deviceType, allowFallback: !hasMainTypes);
            
            if (sensorToMark != null)
            {
                sensorToMark.IsDefaultSensor = true;
                // ? FIX: Hide badge for the default sensor — its value is already shown as the main tile value
                // Exception: Battery12V/24V show percentage as main value — badge can show voltage
                bool isBatteryAnalog = sensorToMark.AnalogType is AnalogInputType.Battery12V or AnalogInputType.Battery24V;
                if (!isBatteryAnalog)
                {
                    sensorToMark.ShowOnDeviceTile = false;
                }
            }
        }

        /// <summary>
        /// For switch-category devices that have both an InputDigital and a matching Switch sensor:
        /// Promotes the InputDigital as the default (main) sensor — its state is shown as the
        /// device tile icon (via GetEffectiveDeviceType → InputDigital). The Switch sensor
        /// is explicitly hidden because the relay state is already reflected by the device
        /// on/off button. This must run after MergeSensorConfigs which may reset
        /// ShowOnDeviceTile to true for all sensors on new devices.
        /// Note: InputAnalog is NOT affected — analog values are independent from switch state.
        /// </summary>
        private static void ConfigureInputSwitchSensorDefaults(List<SensorItem> sensors)
        {
            var inputIds = new HashSet<int>(sensors.Where(s => s.Type == global::Launcher21.Models.Devices.SensorTypes.InputDigital).Select(s => s.Id));
            if (inputIds.Count == 0) return;

            // Hide Switch sensors that have a matching InputDigital — the relay state
            // is redundant with the device on/off button. Must run unconditionally because
            // MergeSensorConfigs (new device path) sets ShowOnDeviceTile = true for all sensors.
            foreach (var sw in sensors.Where(s => s.Type == "Switch" && inputIds.Contains(s.Id)))
            {
                sw.ShowOnDeviceTile = false;
            }

            // Don't override Hauptsensor if one is already marked (user config or prior logic)
            if (sensors.Any(s => s.IsDefaultSensor)) return;

            // Promote the first InputDigital with a matching Switch as Hauptsensor
            var inputSensor = sensors.FirstOrDefault(s => s.Type == global::Launcher21.Models.Devices.SensorTypes.InputDigital && inputIds.Contains(s.Id)
                && sensors.Any(sw => sw.Type == "Switch" && sw.Id == s.Id));
            if (inputSensor != null)
            {
                inputSensor.IsDefaultSensor = true;
                inputSensor.ShowOnDeviceTile = false; // Value shown as main tile icon, not as badge
            }
        }

        // Sync sensor tile names back to parent device before updating
        private static void SyncSensorTileNamesToParent(DeviceItem parentDevice)
        {
            if (parentDevice?.Sensors == null || parentDevice.Sensors.Count == 0) return;

            bool anyChanged = false;
            
            foreach (var sensor in parentDevice.Sensors)
            {
                // Find corresponding sensor tile device
                string sensorMac = $"{parentDevice.MACAddress}_{sensor.Type}_{sensor.Id}";
                var sensorTile = _devices.Find(x => x.Identifier == sensorMac);
                
                if (sensorTile != null && sensorTile.IsNameCustomized)
                {
                    // Sync customized name from tile back to parent sensor
                    if (sensor.UserName != sensorTile.Label)
                    {
                        sensor.UserName = sensorTile.Label;
                        anyChanged = true;
                    }
                }
            }
            
            if (anyChanged)
            {
                _saveRequired = true;
            }
        }

        private static async Task ReadShellyDeviceValuesAsync(DiscoveredDevice device)
        {
            // ? NEW: Inject valid SSID if missing
            if (string.IsNullOrEmpty(device.WifiSSID))
            {
                device.WifiSSID = GetCurrentSSID();
            }

            if (string.IsNullOrEmpty(device.NetworkAddress))
            {
                return;
            }


            try
            {
                if (!IsLocalNetworkAvailable())
                {
                    return;
                }

                // ? UNIFIED: Determine DeviceType from model string
                var deviceType = DetermineShellyDeviceType(device.DeviceType);

                var status = await GetShellyStatus(device.NetworkAddress, device.ShellyGeneration);
                // Devices with few HTTP slots (e.g. BLU Gateway) may reject requests while discovery
                // queries them in parallel; retry instead of silently dropping the device
                for (int attempt = 1; status is null && attempt <= 3; attempt++)
                {
                    await Task.Delay(700 * attempt);
                    status = await GetShellyStatus(device.NetworkAddress, device.ShellyGeneration);
                }

                // ? FIX: For Universal devices, ensure NumOutputs is correct by counting actual switch sensors
                if (deviceType == DeviceType.Universal && device.ShellyNumOutputs < 2 && status?.Sensors != null)
                {
                    int switchCount = status.Sensors.Count(s => s.Type == "Switch");
                    if (switchCount >= 2)
                        device.ShellyNumOutputs = switchCount;
                }

                // ? NEW: For Dimmer/RGBW devices, detect multi-channel mode by counting light components
                if ((deviceType == DeviceType.Dimmer || deviceType == DeviceType.LightRGBW) && device.ShellyNumOutputs < 2 && status?.Sensors != null)
                {
                    int lightCount = status.Sensors.Count(s => s.Type == "Light");
                    if (lightCount >= 2)
                        device.ShellyNumOutputs = lightCount;
                }

                // Detect RGBW/RGB mode: override deviceType to treat device as a real color light
                if (status != null && (deviceType == DeviceType.Dimmer || deviceType == DeviceType.LightRGBW || deviceType == DeviceType.LightRGB))
                {
                    if (status.Sensors.Any(s => s.Type == "RGBW"))
                        deviceType = DeviceType.LightRGBW;
                    else if (status.Sensors.Any(s => s.Type == "RGB"))
                        deviceType = DeviceType.LightRGB;
                    else if ((deviceType == DeviceType.LightRGBW || deviceType == DeviceType.Dimmer)
                             && status.Sensors.Any(s => s.Type == "Switch")
                             && !status.Sensors.Any(s => s.Type is "RGBW" or "RGB"))
                    {
                        // RGBW2 configured in 4-switch mode: no color/light channels, only switch outputs
                        deviceType = DeviceType.Relay;
                        int switchCount = status.Sensors.Count(s => s.Type == "Switch");
                        if (switchCount >= 2) device.ShellyNumOutputs = switchCount;
                    }
                }

                // Roller/cover mode: device reports cover components instead of switch outputs
                if (status != null && status.CoverPositions.Count > 0)
                {
                    deviceType = DeviceType.Cover;
                    device.ShellyNumOutputs = status.CoverPositions.Count;
                }

                // ? NEW: Enhance status with GetComponents for better sensor naming/identification (Gen2+)
                // Always check components for Gen2+ to find BTHome Sensors even if regular sensors list is empty
                if (device.ShellyGeneration >= 2 && status != null)
                {
                    try
                    {
                         var components = await GetShellyComponents(device.NetworkAddress);
                         if (components != null)
                         {
                             // 1. Map names for existing sensors
                             if (status.Sensors.Count > 0)
                             {
                                 foreach (var sensor in status.Sensors)
                                 {
                                     // Try to find matching component config
                                     var compKey = $"{sensor.Type.ToLower()}:{sensor.Id}";
                                     var compConfig = components.FirstOrDefault(c => c.Key == compKey || (sensor.Type == global::Launcher21.Models.Devices.SensorTypes.Temperature && c.Key == $"temperature:{sensor.Id}"));
                                     
                                     if (compConfig != null && !string.IsNullOrEmpty(compConfig.Name))
                                     {
                                         sensor.UserName = compConfig.Name;
                                     }
                                 }
                             }

                             // 2. BTHome sensors are now handled as independent devices
                             // Skip adding them as child sensors to the parent Shelly device
                             // See: DevicesShellyDiscovery.GetBluetoothSensorsFromComponentsAsync()
                             // and DevicesDataDiscovery.ProcessBluetoothSensorAsync()
                         }
                         else
                         {
                         }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                else if (status != null && device.ShellyGeneration < 2) // Gen1 devices use legacy API
                {
                }
                
                if (status is null) return;

                // ? NEW: Fetch Config name
                bool checkConfigName = false;
                lock (_lockObject)
                {
                    // Only fetch if it's a new device to avoid polling overhead
                    // Also check for derived channel/sensor devices (multi-output devices like Shelly Uni never add parent to _devices)
                    checkConfigName = !_devices.Any(x => x.Identifier == device.MACAddress || x.Identifier.StartsWith(device.MACAddress + "_"));
                }

                if (checkConfigName && string.IsNullOrEmpty(status.Name))
                {
                    var shellyConfig = await GetShellyConfig(device.NetworkAddress, device.ShellyGeneration);
                    if (!string.IsNullOrEmpty(shellyConfig.Name))
                    {
                         status.Name = shellyConfig.Name;
                    }
                    // Apply auto-detected voltage ranges to sensors before merge
                    ApplyVoltageRanges(status.Sensors, shellyConfig.VoltageRanges);
                }


                // ? FIX: Use friendly model name via centralized logic (handles technical check)
                // Use device.DeviceName from discovery (IsShellyDevice) as fallback — it already
                // contains the user-configured Shelly name when one is set.
                string deviceName = DevicesShellyDiscovery.GetFriendlyName(status.Name ?? device.DeviceName ?? "", device.DeviceType, device.ShellyGeneration);


                #pragma warning disable CS0219
                                bool deviceUpdated = false;
                #pragma warning restore CS0219
                                string deviceIdForEvent = "";

                lock (_lockObject)
                {
                    var existingDevice = _devices.Find(x => x.Identifier == device.MACAddress);
                    if (existingDevice is null)
                    {

                        var savedInfo = _devicesInfo.Find(x => x.Identifier == device.MACAddress);
                        
                        // ? UNIFIED: Default category based on DeviceType
                        // DeviceCategory "light": RGBW, Bulb, Dimmer
                        // DeviceCategory "switch": Switch, Relay, Plug, Button, Universal, Unknown
                        // DeviceCategory "sensor": EnergyMeter, TemperatureSensor, DoorWindowSensor, FloodSensor, SmokeSensor, MotionSensor, DistanceSensor, Sensor
                        // DeviceCategory "climate": TRV
                        string category = deviceType switch 
                        {
                            DeviceType.LightRGBW or DeviceType.LightRGB or DeviceType.Bulb or DeviceType.Dimmer => "light",
                            DeviceType.TRV => "climate",
                            DeviceType.EnergyMeter or DeviceType.PowerMeter => "sensor",
                            DeviceType.TemperatureSensor or DeviceType.HumiditySensor or DeviceType.PressureSensor => "sensor",
                            DeviceType.DoorWindowSensor or DeviceType.OpeningSensor => "sensor",
                            DeviceType.FloodSensor or DeviceType.SmokeSensor or DeviceType.TamperSensor => "sensor",
                            DeviceType.MotionSensor or DeviceType.PresenceSensor => "sensor",
                            DeviceType.DistanceSensor or DeviceType.IlluminanceSensor => "sensor",
                            DeviceType.GenericSensor or DeviceType.InputDigital or DeviceType.InputAnalog => "sensor",
                            DeviceType.Switch or DeviceType.Relay or DeviceType.Plug => "switch",
                            DeviceType.Button or DeviceType.Universal or DeviceType.Gateway => "switch",
                            _ => "switch" // Unknown and others default to switch
                        };
                        DeviceGroup group = DeviceGroup.None;


                        if (savedInfo is not null)
                        {
                            category = !string.IsNullOrEmpty(savedInfo.DeviceCategory) ? savedInfo.DeviceCategory : category;

                            // ? FIX: Force-correct category if saved value doesn't match current deviceType
                            // Handles devices persisted with wrong type (e.g., InputDigital saved as Unknown → "switch", TRV saved as "sensor")
                            string correctCategory = DevicesPersistence.MapDeviceTypeToCategory(deviceType);
                            if (category != correctCategory)
                            {
                                category = correctCategory;
                            }
                            
                            if (!string.IsNullOrEmpty(savedInfo.DeviceGroup) && Enum.TryParse<DeviceGroup>(savedInfo.DeviceGroup, out var parsedGroup))
                            {
                                group = parsedGroup;
                            }
                            // ? FIX: Use saved user-defined name if available
                            if (savedInfo.IsNameCustomized && !string.IsNullOrEmpty(savedInfo.Label))
                            {
                                deviceName = savedInfo.Label; 
                            }
                            
                        
                            // ? NEW: Restore sensor configurations from saved info
                            MergeSensorConfigs(status.Sensors, savedInfo.Sensors, deviceType);
                        }

                        var newDevice = new DeviceItem(
                            identifier: device.MACAddress,
                            networkName: device.NetworkName,
                            networkAddress: device.NetworkAddress,
                            macAddress: device.MACAddress,
                            label: deviceName,
                            category: category,

                            sortPosition: savedInfo?.SortPosition ?? _devices.Count + 1,
                            favorite: savedInfo?.Favorite ?? false,
                            favoriteSortPosition: savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                            favoriteButtonShow: true,
                            calls: savedInfo?.Calls ?? 0,
                            hide: savedInfo?.Hide ?? false,
                            isSelected: true,
                            on: status.IsOn,
                            lightColor: Android.Graphics.Color.Transparent,
                            lightBrightness: status.Brightness,
                            wifiSSID: device.WifiSSID);







                        // ? FIX: Assign sensors first, then use GetDefaultSensorValue for consistent behavior
                        // Only run default-init merge when there was no savedInfo (truly new device);
                        // otherwise line 631 already merged saved sensor configs and re-merging with null
                        // would overwrite ShowOnDeviceTile to true for all sensors.
                        if (savedInfo is null)
                        {
                            MergeSensorConfigs(status.Sensors, null, deviceType);
                        }
                        ConfigureInputSwitchSensorDefaults(status.Sensors);
                        if (deviceType == DeviceType.LightRGBW || deviceType == DeviceType.LightRGB)
                            foreach (var s in status.Sensors) { s.ShowAsTile = false; s.ShowOnDeviceTile = false; s.IsDefaultSensor = false; }
                        newDevice.Sensors = status.Sensors;

                        // ? NEW: Populate SensorValue using DefaultSensor (user-configurable main sensor)
                        if (deviceType >= DeviceType.TemperatureSensor && deviceType <= DeviceType.GenericSensor)
                        {
                            newDevice.SetSensorText(GetDefaultSensorValue(newDevice, status.SensorValue, deviceType), keepRaw: true);
                        }
                        else
                        {
                            newDevice.SetSensorText(string.Empty);
                        }
                        
                        // ? NEW: Set TRV target temperature
                        if (deviceType == DeviceType.TRV)
                        {
                            newDevice.TargetTemperature = status.TargetTemperature;
                            if (status.TargetTemperature > 5f)
                                newDevice.LastTargetTemperature = status.TargetTemperature;
                            newDevice.On = status.TargetTemperature > 5f;
                        }

                        if (deviceType == DeviceType.Cover && status.CoverPositions.TryGetValue(0, out var newCoverPos))
                        {
                            newDevice.CoverPosition = newCoverPos;
                            newDevice.On = newCoverPos > 0;
                        }

                        newDevice.IsNameCustomized = savedInfo?.IsNameCustomized ?? false; // ? NEW
                        newDevice.SourceType = DeviceSourceType.Shelly;
                        newDevice.Type = deviceType; // ? UNIFIED

                        newDevice.ShellyModelType = device.DeviceType;
                        newDevice.ShellyGen = device.ShellyGeneration;
                        newDevice.ShellyNumOutputs = device.ShellyNumOutputs;
                        newDevice.Group = group;
                        
                        // ? FIX: Restore CustomGroupName from saved info
                        if (!string.IsNullOrEmpty(savedInfo?.CustomGroupName))
                        {
                            newDevice.CustomGroupName = savedInfo.CustomGroupName;
                        }
                        
                        // ? NEW: Restore user's DisplayCategory preference
                        if (!string.IsNullOrEmpty(savedInfo?.DisplayCategory))
                        {
                            // ? FIX: Correct stale DisplayCategory if it tracked a wrong Category
                            string correctCat = DevicesPersistence.MapDeviceTypeToCategory(deviceType);
                            if (savedInfo.DisplayCategory == savedInfo.DeviceCategory && savedInfo.DeviceCategory != correctCat)
                            {
                                newDevice.DisplayCategory = correctCat;
                            }
                            else
                            {
                                newDevice.DisplayCategory = savedInfo.DisplayCategory;
                            }
                        }
                        
                        newDevice.IsOnline = true;

                        if (!((deviceType == DeviceType.Universal || deviceType == DeviceType.Relay || deviceType == DeviceType.Cover) && device.ShellyNumOutputs >= 2))
                        {
                            AddDeviceItem(newDevice);
                            _saveRequired = true;
                        }
                    }
                    else
                    {
                        if (existingDevice.SourceType == DeviceSourceType.Unknown)
                        {
                            existingDevice.SourceType = DeviceSourceType.Shelly;
                        }

                        // Update WifiSSID if discovered again
                        if (!string.IsNullOrEmpty(device.WifiSSID))
                        {
                             existingDevice.WifiSSID = device.WifiSSID;
                        }

                        bool wasOffline = !existingDevice.IsOnline;

                        // ? NEW: Calculate localized sensor value for comparison
                        string? expectedSensorValue = null;
                        if (deviceType >= DeviceType.TemperatureSensor && deviceType <= DeviceType.GenericSensor)
                        {
                            expectedSensorValue = GetLocalizedSensorValue(deviceType, status.SensorValue ?? string.Empty);
                        }
                        
                        bool changed = wasOffline ||
                                       existingDevice.NetworkAddress != device.NetworkAddress ||
                                       existingDevice.On != status.IsOn ||
                                       existingDevice.LightBrightness != status.Brightness ||
                                       existingDevice.SensorValue != expectedSensorValue || // ? Check change with localized value
                                       existingDevice.Type != deviceType || // ? FIX: Detect stale DeviceType from persistence (e.g. Unknown → InputDigital)
                                       (deviceType == DeviceType.Cover && status.CoverPositions.TryGetValue(0, out var cmpPos) && existingDevice.CoverPosition != cmpPos);

                        // ? FIX: Always check for new sensor types from API (sleep devices may return null initially)
                        bool hasNewSensors = false;
                        if (status.Sensors != null && status.Sensors.Count > 0)
                        {
                            if (existingDevice.Sensors == null || existingDevice.Sensors.Count == 0)
                            {
                                hasNewSensors = true;
                            }
                            else
                            {
                                foreach (var s in status.Sensors)
                                {
                                    if (!existingDevice.Sensors.Any(e => e.Id == s.Id && e.Type == s.Type))
                                    {
                                        hasNewSensors = true;
                                        break;
                                    }
                                }
                            }
                        }
                        if (hasNewSensors) changed = true;

                        if (changed)
                        {
                            existingDevice.NetworkAddress = device.NetworkAddress;

                            // ? FIX: Sync name from Shelly configuration if available AND not customized by user
                            if (!string.IsNullOrEmpty(deviceName) && !existingDevice.IsNameCustomized)
                            {
                                existingDevice.Label = deviceName;
                            }
                            else if (string.IsNullOrEmpty(existingDevice.Label))
                            {
                                existingDevice.Label = device.NetworkName;
                            }

                            existingDevice.On = status.IsOn;

                            // ? FIX: Clamp to valid range (1-254) to match SeekBar Max
                            existingDevice.LightBrightness = (byte)System.Math.Clamp((int)status.Brightness, 1, 254);
                            existingDevice.CommunicationRunning = false;
                            existingDevice.NetworkName = device.NetworkName;
                            existingDevice.IsOnline = true;
                            existingDevice.Type = deviceType; // ? UNIFIED

                            // ? FIX: Update category based on current deviceType (correct wrong saved categories)
                            string correctCategory = DevicesPersistence.MapDeviceTypeToCategory(deviceType);
                            if (existingDevice.Category != correctCategory)
                            {
                                existingDevice.Category = correctCategory;
                            }

                            existingDevice.ShellyModelType = device.DeviceType;
                            existingDevice.ShellyGen = device.ShellyGeneration;
                            existingDevice.ShellyNumOutputs = device.ShellyNumOutputs;

                            // ? NEW: Sync sensor tile names back to parent BEFORE merging
                            SyncSensorTileNamesToParent(existingDevice);

                            // ? NEW: Merge sensor configurations before replacing (preserves IsDefaultSensor, warnings, etc.)
                            status.Sensors ??= new List<SensorItem>();
                            MergeSensorConfigs(status.Sensors, existingDevice.Sensors, deviceType);
                            ConfigureInputSwitchSensorDefaults(status.Sensors!);
                            if (deviceType == DeviceType.LightRGBW || deviceType == DeviceType.LightRGB)
                                foreach (var s in status.Sensors ?? []) { s.ShowAsTile = false; s.ShowOnDeviceTile = false; s.IsDefaultSensor = false; }
                            existingDevice.Sensors = status.Sensors!;

                            // ? FIX: Update Sensor value using DefaultSensor (user-configurable main sensor)
                            if (deviceType >= DeviceType.TemperatureSensor && deviceType <= DeviceType.GenericSensor)
                            {
                                // Get the user-selected default sensor, or fall back to API value
                                string sensorValue = GetDefaultSensorValue(existingDevice, status.SensorValue, deviceType);
                                existingDevice.SetSensorText(sensorValue, keepRaw: true);
                            }
                            else
                            {
                                existingDevice.SetSensorText(string.Empty);
                            }

                            // ? NEW: Update TRV target temperature
                            if (deviceType == DeviceType.TRV)
                            {
                                existingDevice.TargetTemperature = status.TargetTemperature;
                                if (status.TargetTemperature > 5f)
                                    existingDevice.LastTargetTemperature = status.TargetTemperature;
                                existingDevice.On = status.TargetTemperature > 5f;
                            }

                            if (deviceType == DeviceType.Cover && status.CoverPositions.TryGetValue(0, out var exCoverPos))
                            {
                                existingDevice.CoverPosition = exCoverPos;
                                existingDevice.On = exCoverPos > 0;
                            }

                            deviceUpdated = true;
                            _saveRequired = true;
                            deviceIdForEvent = existingDevice.ID;
                        }

                        // ? FIX: Always populate ShellyModelType metadata if missing (independent of status changes)
                        if (string.IsNullOrEmpty(existingDevice.ShellyModelType) && !string.IsNullOrEmpty(device.DeviceType))
                        {
                            existingDevice.ShellyModelType = device.DeviceType;
                            existingDevice.ShellyGen = device.ShellyGeneration;
                            existingDevice.ShellyNumOutputs = device.ShellyNumOutputs;
                            _saveRequired = true;
                        }
                    }

                    // ? NEW: Handle attached sensor (Add-On) or BLU sensors mapped to components
                    // Only if device is NOT a sensor itself
                    // ? UNIFIED: Process sensors for sensor devices
                    if (deviceType >= DeviceType.TemperatureSensor && deviceType <= DeviceType.GenericSensor)
                    {
                        // 1. Handle structured sensors (Gen2+)
                        if (status.Sensors != null && status.Sensors.Count > 0)
                        {
                            foreach (var sensor in status.Sensors)
                            {
                                
                                // Skip internal temperature (ID 0) only for pure temperature sensor devices
                                // (avoids redundant tile when temperature is already the main value)
                                // For MotionSensor, FloodSensor etc., temperature:0 is a useful sub-sensor
                                if (sensor.Id == 0 && sensor.Type == global::Launcher21.Models.Devices.SensorTypes.Temperature && deviceType == DeviceType.TemperatureSensor) 
                                {
                                    continue;
                                }
                                // ? FIX: Removed hard skip for Battery ID 0 to allow user configuration if desired
                                // if (sensor.Id == 0 && sensor.Type == global::Launcher21.Models.Devices.SensorTypes.Battery) 
                                // {
                                //     continue;
                                // }
                                // Skip Input 0 (Switch button) usually, unless explicitly named
                                if (sensor.Id == 0 && sensor.Type == "Input" && string.IsNullOrEmpty(sensor.UserName)) 
                                {
                                    continue;
                                }

                                string sensorMac = $"{device.MACAddress}_Sensor_{sensor.Type}_{sensor.Id}"; // Added Type to make unique if multiple types share ID in future (though GetIdFromKey usually unique per component)
                                // Actually, Shelly components are unique by Key. Temperature:100 and Humidity:100 usually go together as one physical sensor with ID 100.
                                // But if we make separate devices for Temp and Humidity, we need unique MACs.
                                // Previous code: $"{device.MACAddress}_Sensor_{sensor.Id}"
                                // If ID 100 has both Temp and Humidity, we will overwrite or conflict.
                                // Better: Use key based MAC.
                                sensorMac = $"{device.MACAddress}_{sensor.Type}_{sensor.Id}";
                                
                                // Get localized display name (handles Input/Switch ID appending internally)
                                string sensorDisplayName = GetSensorDisplayName(sensor);
                                
                                // For sensor tiles, use only the sensor display name (e.g., "Temperatur", "Eingang 1")
                                // The device name will be added in ProcessSensorDevice only if user hasn't customized it
                                string sensorName = sensorDisplayName;
                                
                                // ? FIX: Check if we should create a tile for this sensor
                                if (sensor.ShowAsTile)
                                {
                                    ProcessSensorDevice(device, sensor, sensorMac);
                                }
                                else
                                {
                                    // Ensure it's removed if it existed and user disabled "Tile"
                                    RemoveDevice(sensorMac);
                                }
                            }
                        }
                        // 2. Fallback to legacy single sensor logic (Gen1 or unparsed)
                        else if (!string.IsNullOrEmpty(status.SensorValue))
                        {
                            string sensorMac = $"{device.MACAddress}_Sensor";
                            var legacySensor = new SensorItem 
                            { 
                                Id = 0, 
                                Type = "Sensor", 
                                Value = status.SensorValue, 
                                Unit = "" 
                            };
                            ProcessSensorDevice(device, legacySensor, sensorMac);
                        }
                    }

                    // For Universal devices with multiple outputs (e.g., Shelly Uni), create virtual channel switch devices
                    // Also handles RGBW2 in 4-switch mode (reclassified to Relay with NumOutputs set above)
                    if ((deviceType == DeviceType.Universal || deviceType == DeviceType.Relay) && device.ShellyNumOutputs >= 2)
                    {
                        // Keep only actual data sensors (inputs, voltages, etc.) — drop internal relay state sensors
                        var dataSensors = (status.Sensors ?? [])
                            .Where(s => s.Type != "Switch")
                            .ToList();

                        for (int ch = 0; ch < device.ShellyNumOutputs; ch++)
                        {
                            var switchSensor = (status.Sensors ?? []).FirstOrDefault(s => s.Type == "Switch" && s.Id == ch);
                            bool channelOn = switchSensor != null ? switchSensor.Value == "1" : (ch == 0 && status.IsOn);
                            ProcessOutputChannelDevice(device, ch, channelOn, deviceName, dataSensors, channelName: switchSensor?.UserName);
                        }

                        // Remove stale parent device so only the 2 channel devices remain
                        RemoveDevice(device.MACAddress);
                    }

                    // Multi-channel roller devices (e.g. Shelly Pro Dual Cover PM): one cover tile per channel
                    if (deviceType == DeviceType.Cover && device.ShellyNumOutputs >= 2)
                    {
                        var dataSensors = (status.Sensors ?? []).Where(s => s.Type != "Switch").ToList();
                        for (int ch = 0; ch < device.ShellyNumOutputs; ch++)
                        {
                            int pos = status.CoverPositions.TryGetValue(ch, out var p) ? p : 0;
                            ProcessOutputChannelDevice(device, ch, pos > 0, deviceName, dataSensors, DeviceType.Cover, defaultCategory: "switch", coverPosition: pos);
                        }
                        RemoveDevice(device.MACAddress);
                    }

                    // ? NEW: For Dimmer/RGBW devices with multiple light outputs (e.g., RGBW PM white mode), create virtual channel devices
                    if ((deviceType == DeviceType.Dimmer || deviceType == DeviceType.LightRGBW) && device.ShellyNumOutputs >= 2)
                    {
                        // Keep only actual data sensors (inputs, power, etc.) — drop internal light state sensors
                        var dataSensors = (status.Sensors ?? [])
                            .Where(s => s.Type != "Light")
                            .ToList();

                        for (int ch = 0; ch < device.ShellyNumOutputs; ch++)
                        {
                            var lightSensor = (status.Sensors ?? []).FirstOrDefault(s => s.Type == "Light" && s.Id == ch);
                            bool channelOn = lightSensor != null ? lightSensor.Value == "1" : (ch == 0 && status.IsOn);
                            byte channelBrightness = 0;
                            if (lightSensor != null && byte.TryParse(lightSensor.Unit, out byte parsedBri))
                                channelBrightness = parsedBri;
                            // ? FIX: Use Shelly-configured name from Light or Switch component
                            var switchSensor = (status.Sensors ?? []).FirstOrDefault(s => s.Type == "Switch" && s.Id == ch);
                            string? chName = lightSensor?.UserName ?? switchSensor?.UserName;
                            ProcessOutputChannelDevice(device, ch, channelOn, deviceName, dataSensors, DeviceType.Dimmer, channelBrightness, defaultCategory: "switch", channelName: chName);
                        }

                        // Remove stale parent device so only the channel devices remain
                        RemoveDevice(device.MACAddress);
                    }
                }
                {
                    _mainHandler.Post(() =>
                    {
                        try { ItemUpdated?.Invoke(null, deviceIdForEvent); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Process sensor device - creates or updates a virtual device tile for a sensor
        private static void ProcessSensorDevice(DiscoveredDevice parentDevice, SensorItem sensor, string sensorMac)
        {
            // Get the display name (localized, without numbers for most types)
            string sensorLabel = GetSensorDisplayName(sensor);
            
            // Use sensor.Value directly (already normalized at API level with InvariantCulture)
            string rawSensorValue = sensor.Value;
            
            try
            {
                lock (_lockObject)
                {
                    var sensorDevice = _devices.Find(x => x.Identifier == sensorMac);
                
                    if (sensorDevice is null)
                    {
                    
                        var savedInfo = _devicesInfo.Find(x => x.Identifier == sensorMac);
                        
                        // Restore user-configured category from SensorItem first, then savedInfo, otherwise default to "sensor"
                        // ? FIX: SensorItem now holds the source of truth for Category
                        string category = (sensor.DeviceCategory != "sensor") 
                            ? sensor.DeviceCategory 
                            : (!string.IsNullOrEmpty(savedInfo?.DeviceCategory) ? savedInfo.DeviceCategory : "sensor");
                    
                        var newSensor = new DeviceItem(
                            identifier: sensorMac,
                            networkName: parentDevice.NetworkName,
                            networkAddress: parentDevice.NetworkAddress,
                            macAddress: sensorMac,
                            label: sensorLabel,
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
                            wifiSSID: parentDevice.WifiSSID);

                        newSensor.SourceType = DeviceSourceType.Shelly;
                        
                        // Restore user-configured group
                        if (sensor.DeviceGroup != DeviceGroup.None)
                        {
                            newSensor.Group = sensor.DeviceGroup;
                        }
                        else if (savedInfo != null && !string.IsNullOrEmpty(savedInfo.DeviceGroup))
                        {
                            newSensor.Group = DevicesPersistence.ParseDeviceGroup(savedInfo.DeviceGroup);
                        }
                        
                        // ? FIX: Restore CustomGroupName from saved info
                        if (!string.IsNullOrEmpty(savedInfo?.CustomGroupName))
                        {
                            newSensor.CustomGroupName = savedInfo.CustomGroupName;
                        }
                        
                        // ? NEW: Determine specific DeviceType based on sensor type
                        newSensor.Type = SensorTypes.ToDeviceType(sensor.Type);

                        newSensor.ShellyModelType = parentDevice.DeviceType;
                        // Use localized sensor value (raw value already normalized with InvariantCulture at API level)
                        newSensor.ApplySensorState(sensor, GetLocalizedSensorValue(newSensor.Type, rawSensorValue), isOnline: true);
                        newSensor.IsNameCustomized = savedInfo?.IsNameCustomized ?? false;

                        // ? FIX: Add the sensor
                        // This ensures HasActiveWarning works correctly for sensor-only devices
                        SensorWarningDefaults.ApplyDefaults(sensor, SensorWarningDefaults.IsSwitchingModel(parentDevice.DeviceType));
                        newSensor.Sensors.Add(sensor);
                    
                        AddDeviceItem(newSensor);
                        _saveRequired = true;
                    }
                    else
                    {
                        bool changed = false;
                        
                        // ? NEW: Sync Category and Group from SensorItem to Virtual Device
                        if (sensorDevice.Category != sensor.DeviceCategory && sensor.DeviceCategory != "sensor")
                        {
                            sensorDevice.Category = sensor.DeviceCategory;
                            changed = true;
                        }
                        if (sensorDevice.Group != sensor.DeviceGroup && sensor.DeviceGroup != DeviceGroup.None)
                        {
                            sensorDevice.Group = sensor.DeviceGroup;
                            changed = true;
                        }

                        // ? NEW: Update DeviceType if it has changed or is still set to GenericSensor
                        var expectedType = SensorTypes.ToDeviceType(sensor.Type);

                        // Keep parent model code on existing virtual tiles (needed to detect plug temperature sensors)
                        if (!string.IsNullOrEmpty(parentDevice.DeviceType) && sensorDevice.ShellyModelType != parentDevice.DeviceType)
                        {
                            sensorDevice.ShellyModelType = parentDevice.DeviceType;
                            changed = true;
                        }                        

                        // Update type, sensor value and online state
                        if (sensorDevice.ApplySensorState(sensor, GetLocalizedSensorValue(expectedType, rawSensorValue), isOnline: true, expectedType))
                        {
                            sensorDevice.NetworkAddress = parentDevice.NetworkAddress;
                            changed = true;
                        }

                        // Sync wifiSSID from parent if the tile was created without one
                        if (string.IsNullOrEmpty(sensorDevice.WifiSSID) && !string.IsNullOrEmpty(parentDevice.WifiSSID))
                        {
                            sensorDevice.WifiSSID = parentDevice.WifiSSID;
                            changed = true;
                        }

                        // Check if current label uses old format (e.g., "Battery 201", "Temperature 200")
                        bool isOldFormat = false;
                        if (!string.IsNullOrEmpty(sensorDevice.Label))
                        {
                            var oldFormatPatterns = new[] { "Battery ", "Temperature ", "Humidity ", "Illuminance ", "Pressure ", "Voltage ", "Moisture ", "Input ", "Flood " };
                            foreach (var pattern in oldFormatPatterns)
                            {
                                if (sensorDevice.Label.StartsWith(pattern, StringComparison.OrdinalIgnoreCase) &&
                                    System.Text.RegularExpressions.Regex.IsMatch(sensorDevice.Label, $@"^{pattern}\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                                {
                                    isOldFormat = true;
                                    break;
                                }
                            }
                        }

                        // Synchronize names bidirectionally:
                        // 1. If sensor tile has customized name, sync it back to parent device sensor
                        // 2. If not customized (or old format), sync from parent device sensor to tile
                        
                        if (sensorDevice.IsNameCustomized && !isOldFormat)
                        {
                            // Sensor tile name was customized by user -> sync back to parent device
                            if (sensor.UserName != sensorDevice.Label)
                            {
                                sensor.UserName = sensorDevice.Label;
                                
                                // Mark parent device as changed so it gets saved with updated sensor.UserName
                                var parentDeviceItem = _devices.Find(x => x.Identifier == parentDevice.MACAddress);
                                if (parentDeviceItem != null)
                                {
                                    // Find and update the sensor in parent device's Sensors list
                                    var parentSensor = parentDeviceItem.Sensors?.FirstOrDefault(s => s.Id == sensor.Id && s.Type == sensor.Type);
                                    if (parentSensor != null)
                                    {
                                        parentSensor.UserName = sensorDevice.Label;
                                    }
                                }
                                _saveRequired = true; // Ensure save happens
                            }
                        }
                        else
                        {
                            // Sync from parent device sensor to tile (or migrate old format)
                            if (sensorDevice.Label != sensorLabel || isOldFormat)
                            {
                                sensorDevice.Label = sensorLabel;
                                
                                // Reset IsNameCustomized if we're migrating from old format
                                if (isOldFormat)
                                {
                                    sensorDevice.IsNameCustomized = false;
                                }
                                
                                changed = true;
                            }
                        }

                        // ? FIX: Ensure sensor is in device's Sensors list for HasActiveWarning to work
                        if (!sensorDevice.Sensors.Any(s => s.Type == sensor.Type && s.Id == sensor.Id))
                        {
                            // New sensor - apply defaults only if not already configured
                            SensorWarningDefaults.ApplyDefaults(sensor, SensorWarningDefaults.IsSwitchingModel(parentDevice.DeviceType));
                            sensorDevice.Sensors.Clear();
                            sensorDevice.Sensors.Add(sensor);
                            changed = true;
                        }
                        else
                        {
                            // Update existing sensor with latest value, but KEEP user's warning config
                            var existingSensor = sensorDevice.Sensors.First(s => s.Type == sensor.Type && s.Id == sensor.Id);
                            existingSensor.Value = sensor.Value;
                            existingSensor.Unit = sensor.Unit;
                            existingSensor.XPercent = sensor.XPercent;
                            // Do NOT override warning config - user may have customized it
                        }
                    
                        if (changed)
                        {
                            _saveRequired = true;
                            // Notify update
                            _mainHandler.Post(() => ItemUpdated?.Invoke(null, sensorDevice.ID));
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Creates or updates a virtual channel device for a multi-output Shelly (e.g., Shelly Uni for switches, RGBW PM for lights)
        private static void ProcessOutputChannelDevice(DiscoveredDevice parentDevice, int channelIndex, bool isOn, string parentDeviceName, List<SensorItem>? sensors = null, DeviceType channelType = DeviceType.Switch, byte channelBrightness = 0, string? defaultCategory = null, string? channelName = null, int coverPosition = -1)
        {
            string channelMac = $"{parentDevice.MACAddress}_Channel_{channelIndex}";
            try
            {
                lock (_lockObject)
                {
                    var channelDevice = _devices.Find(x => x.Identifier == channelMac);

                    if (channelDevice is null)
                    {
                        var savedInfo = _devicesInfo.Find(x => x.Identifier == channelMac);

                        string defaultLabel = !string.IsNullOrEmpty(channelName)
                            ? channelName
                            : $"{parentDeviceName} {channelIndex + 1}";
                        string label = (savedInfo?.IsNameCustomized == true && !string.IsNullOrEmpty(savedInfo.Label))
                            ? savedInfo.Label
                            : defaultLabel;

                        string category = savedInfo?.DeviceCategory ?? defaultCategory ?? (channelType == DeviceType.Dimmer ? "light" : "switch");

                        var newDevice = new DeviceItem(
                            identifier: channelMac,
                            networkName: parentDevice.NetworkName,
                            networkAddress: parentDevice.NetworkAddress,
                            macAddress: channelMac,
                            label: label,
                            category: category,
                            sortPosition: savedInfo?.SortPosition ?? _devices.Count + 1,
                            favorite: savedInfo?.Favorite ?? false,
                            favoriteSortPosition: savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                            favoriteButtonShow: true,
                            calls: savedInfo?.Calls ?? 0,
                            hide: savedInfo?.Hide ?? false,
                            isSelected: true,
                            on: isOn,
                            lightColor: Android.Graphics.Color.Transparent,
                            lightBrightness: channelBrightness);

                        newDevice.SourceType = DeviceSourceType.Shelly;
                        newDevice.Type = channelType;
                        newDevice.ShellyModelType = parentDevice.DeviceType;
                        newDevice.ShellyGen = parentDevice.ShellyGeneration;
                        newDevice.ShellyNumOutputs = 1;
                        newDevice.ShellyOutputChannel = channelIndex;
                        if (coverPosition >= 0) newDevice.CoverPosition = coverPosition;
                        newDevice.IsNameCustomized = savedInfo?.IsNameCustomized ?? false;
                        newDevice.IsOnline = true;
                        newDevice.WifiSSID = parentDevice.WifiSSID;

                        if (sensors != null && sensors.Count > 0)
                        {
                            var sensorsCopy = sensors.Select(s => new SensorItem
                                {
                                    Id = s.Id, Type = s.Type, Value = s.Value, Unit = s.Unit,
                                    UserName = s.UserName, ShowAsTile = false, ShowOnDeviceTile = s.ShowOnDeviceTile,
                                    IsDefaultSensor = false, XPercent = s.XPercent
                                }).ToList();
                                // Merge saved sensor config (UserName, warnings, etc.) if available
                                if (savedInfo?.Sensors?.Count > 0)
                                    MergeSensorConfigs(sensorsCopy, savedInfo.Sensors);
                            // Reset IsDefaultSensor, then set matching digital input as default for this channel
                            foreach (var s in sensorsCopy) s.IsDefaultSensor = false;
                            var matchingInput = sensorsCopy.FirstOrDefault(s =>
                                (s.Type == global::Launcher21.Models.Devices.SensorTypes.InputDigital || s.Type == global::Launcher21.Models.Devices.SensorTypes.InputAnalog) && s.Id == channelIndex);
                            if (matchingInput != null)
                                matchingInput.IsDefaultSensor = true;
                            // Default badge visibility for multi-output channel devices:
                            // Only show the matching digital input badge, disable all others.
                            // User can re-enable badges manually in device settings.
                            if (savedInfo?.Sensors == null || savedInfo.Sensors.Count == 0)
                            {
                                foreach (var s in sensorsCopy)
                                    s.ShowOnDeviceTile = (s.Type is "InputDigital" or "InputAnalog") && s.Id == channelIndex;
                            }
                            newDevice.Sensors = sensorsCopy;
                        }

                        if (savedInfo != null && !string.IsNullOrEmpty(savedInfo.DeviceGroup) &&
                            Enum.TryParse<DeviceGroup>(savedInfo.DeviceGroup, out var parsedGroup))
                        {
                            newDevice.Group = parsedGroup;
                        }

                        if (!string.IsNullOrEmpty(savedInfo?.CustomGroupName))
                        {
                            newDevice.CustomGroupName = savedInfo.CustomGroupName;
                        }

                        if (!string.IsNullOrEmpty(savedInfo?.DisplayCategory))
                        {
                            newDevice.DisplayCategory = savedInfo.DisplayCategory;
                        }

                        AddDeviceItem(newDevice);
                        _saveRequired = true;
                    }
                    else
                    {
                        bool changed = false;

                        if (!channelDevice.IsNameCustomized)
                        {
                            string expectedLabel = !string.IsNullOrEmpty(channelName)
                                ? channelName
                                : $"{parentDeviceName} {channelIndex + 1}";
                            if (channelDevice.Label != expectedLabel)
                            {
                                channelDevice.Label = expectedLabel;
                                changed = true;
                            }
                        }

                        if (channelDevice.Type != channelType)
                        {
                            channelDevice.Type = channelType;
                            changed = true;
                        }

                        if (channelDevice.On != isOn)
                        {
                            channelDevice.On = isOn;
                            changed = true;
                        }

                        if (coverPosition >= 0 && channelDevice.CoverPosition != coverPosition)
                        {
                            channelDevice.CoverPosition = coverPosition;
                            changed = true;
                        }

                        // ? NEW: Update brightness for Dimmer channels
                        if (channelBrightness > 0 && channelDevice.LightBrightness != channelBrightness)
                        {
                            channelDevice.LightBrightness = channelBrightness;
                            changed = true;
                        }

                        if (!channelDevice.IsOnline)
                        {
                            channelDevice.IsOnline = true;
                            changed = true;
                        }

                        if (channelDevice.NetworkAddress != parentDevice.NetworkAddress)
                        {
                            channelDevice.NetworkAddress = parentDevice.NetworkAddress;
                            changed = true;
                        }

                        if (sensors != null && sensors.Count > 0)
                        {
                            var sensorsCopy = sensors.Select(s => new SensorItem
                            {
                                Id = s.Id, Type = s.Type, Value = s.Value, Unit = s.Unit,
                                UserName = s.UserName, ShowAsTile = false, ShowOnDeviceTile = s.ShowOnDeviceTile,
                                IsDefaultSensor = false, XPercent = s.XPercent
                            }).ToList();
                            MergeSensorConfigs(sensorsCopy, channelDevice.Sensors);
                            // Reset IsDefaultSensor, then set matching digital input as default for this channel
                            foreach (var s in sensorsCopy) s.IsDefaultSensor = false;
                            var matchingInput = sensorsCopy.FirstOrDefault(s =>
                                (s.Type == global::Launcher21.Models.Devices.SensorTypes.InputDigital || s.Type == global::Launcher21.Models.Devices.SensorTypes.InputAnalog) && s.Id == channelIndex);
                            if (matchingInput != null)
                                matchingInput.IsDefaultSensor = true;
                            channelDevice.Sensors = sensorsCopy;
                            changed = true;
                        }

                        if (changed)
                        {
                            _saveRequired = true;
                            _mainHandler.Post(() => ItemUpdated?.Invoke(null, channelDevice.ID));
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Result from parsing Shelly.GetConfig — contains device name and voltage range info.
        /// </summary>
        private sealed record ShellyConfigResult(string? Name, Dictionary<(string SensorType, int Id), AnalogInputType>? VoltageRanges);

        private static async Task<ShellyConfigResult> GetShellyConfig(string ipAddress, int gen)
        {
            try 
            {
                if (gen >= 2)
                {
                    var url = $"{ipAddress}rpc/Shelly.GetConfig";
                    var response = await _sharedHttpClient.GetStringAsync(url);
                    using var doc = JsonDocument.Parse(response);

                    // Extract device name
                    string? configName = null;
                    if (doc.RootElement.TryGetProperty("sys", out var sys) && 
                        sys.TryGetProperty("device", out var dev) && 
                        dev.TryGetProperty("name", out var name) &&
                        name.ValueKind == JsonValueKind.String)
                    {
                        configName = name.GetString();
                    }
                    else if (doc.RootElement.TryGetProperty("name", out var nameTop) && nameTop.ValueKind == JsonValueKind.String)
                    {
                        configName = nameTop.GetString();
                    }

                    // Extract voltage ranges from voltmeter and analog input configs
                    var voltageRanges = ParseVoltageRangesFromConfig(doc.RootElement);

                    return new ShellyConfigResult(configName, voltageRanges);
                }
                else 
                {
                    var url = $"{ipAddress}settings";
                    var response = await _sharedHttpClient.GetStringAsync(url);
                    using var doc = JsonDocument.Parse(response);

                    string? configName = null;
                    if (doc.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                    {
                        configName = name.GetString();
                    }
                    return new ShellyConfigResult(configName, null);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return new ShellyConfigResult(null, null);
        }

        /// <summary>
        /// Parses voltage range configurations from Shelly.GetConfig response.
        /// Extracts "voltage_range" from voltmeter:N and "range" from input:N (analog) components.
        /// </summary>
        private static Dictionary<(string SensorType, int Id), AnalogInputType>? ParseVoltageRangesFromConfig(JsonElement root)
        {
            Dictionary<(string, int), AnalogInputType>? ranges = null;

            foreach (var prop in root.EnumerateObject())
            {
                // voltmeter:N → "voltage_range": "0/15V" or "0/30V"
                if (prop.Name.StartsWith("voltmeter:"))
                {
                    int id = GetIdFromKey(prop.Name);
                    if (prop.Value.TryGetProperty("voltage_range", out var vr) && vr.ValueKind == JsonValueKind.String)
                    {
                        var analogType = ParseVoltageRange(vr.GetString());
                        if (analogType.HasValue)
                        {
                            ranges ??= new();
                            ranges[("Voltage", id)] = analogType.Value;
                        }
                    }
                }
                // input:N (analog) → "range": "0/15V" or "0/30V"  
                else if (prop.Name.StartsWith("input:"))
                {
                    int id = GetIdFromKey(prop.Name);
                    // Only for analog inputs (type == "analog")
                    if (prop.Value.TryGetProperty("type", out var inputType) && 
                        inputType.ValueKind == JsonValueKind.String &&
                        inputType.GetString() == "analog" &&
                        prop.Value.TryGetProperty("range", out var rng) && rng.ValueKind == JsonValueKind.String)
                    {
                        var analogType = ParseVoltageRange(rng.GetString());
                        if (analogType.HasValue)
                        {
                            ranges ??= new();
                            ranges[("InputAnalog", id)] = analogType.Value;
                        }
                    }
                }
            }

            return ranges;
        }

        /// <summary>
        /// Converts Shelly voltage range string to AnalogInputType.
        /// </summary>
        private static AnalogInputType? ParseVoltageRange(string? range) => range switch
        {
            "0/15V" => AnalogInputType.Voltage0to15V,
            "0/30V" => AnalogInputType.Voltage0to30V,
            _ => null
        };

        /// <summary>
        /// Applies auto-detected voltage ranges to newly created sensors.
        /// Only sets AnalogType if the sensor still has the default value (not yet configured by user).
        /// </summary>
        private static void ApplyVoltageRanges(List<SensorItem> sensors, Dictionary<(string SensorType, int Id), AnalogInputType>? voltageRanges)
        {
            if (voltageRanges is null || sensors.Count == 0) return;

            foreach (var sensor in sensors)
            {
                if (sensor.Type is not ("InputAnalog" or "Voltage" or "Voltmeter")) continue;

                // Map Voltmeter sensor type to the "Voltage" key used in config
                string lookupType = sensor.Type == "Voltmeter" ? "Voltage" : sensor.Type;

                if (voltageRanges.TryGetValue((lookupType, sensor.Id), out var detectedType))
                {
                    // Only override if still at the default (Voltage0to5V — the initial enum value)
                    if (sensor.AnalogType == AnalogInputType.Voltage0to5V)
                    {
                        sensor.AnalogType = detectedType;
                    }
                }
            }
        }

        /// <summary>
        /// Reads the opening position (0-100) of a Shelly roller/cover component (Gen1 rollers[] or Gen2 cover:N).
        /// Falls back to the movement state if the cover is not calibrated (no position available).
        /// </summary>
        private static int ParseShellyCoverPosition(JsonElement cover)
        {
            if (cover.TryGetProperty("current_pos", out var pos) && pos.ValueKind == JsonValueKind.Number)
                return Math.Clamp(pos.GetInt32(), 0, 100);

            string? state = cover.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;
            if (state == "stop" || state == "stopped")
            {
                string? lastDir = cover.TryGetProperty("last_direction", out var ld) && ld.ValueKind == JsonValueKind.String ? ld.GetString() : null;
                return lastDir == "close" ? 0 : 100;
            }
            return state is "closed" or "close" or "closing" ? 0 : 100;
        }

        /// <summary>
        /// Reads peripheral sensor components (temperature/humidity/voltmeter) from Shelly.GetComponents
        /// for devices whose Shelly.GetStatus omits them (e.g. Shelly The Pill).
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (bool Needed, DateTime Checked)> _peripheralCheck = new();
        private static readonly TimeSpan PeripheralRecheck = TimeSpan.FromMinutes(30);

        /// <returns>True if components missing in Shelly.GetStatus were found.</returns>
        private static async Task<bool> AddShellyPeripheralSensors(string ipAddress, List<SensorItem> sensors, List<string> sensorParts)
        {
            bool found = false;
            try
            {
                var json = await _sharedHttpClient.GetStringAsync($"{ipAddress}rpc/Shelly.GetComponents?t={DateTime.Now.Ticks}");
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("components", out var comps) || comps.ValueKind != JsonValueKind.Array)
                    return false;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                foreach (var comp in comps.EnumerateArray())
                {
                    if (!comp.TryGetProperty("key", out var keyEl) || keyEl.GetString() is not { } key
                        || !comp.TryGetProperty("status", out var st) || st.ValueKind != JsonValueKind.Object)
                        continue;
                    int id = GetIdFromKey(key);
                    (string type, string prop, string fmt, string unit)? map =
                        key.StartsWith("temperature:") ? (SensorTypes.Temperature, UnitsService.IsImperial ? "tF" : "tC", "F1", UnitsService.GetTempUnit())
                        : key.StartsWith("humidity:") ? (SensorTypes.Humidity, "rh", "F0", "%")
                        : key.StartsWith("voltmeter:") ? (SensorTypes.Voltage, "voltage", "F2", " V")
                        : null;
                    if (map is not { } m || sensors.Any(s => s.Type == m.type && s.Id == id))
                        continue;
                    found = true;
                    bool hasValue = st.TryGetProperty(m.prop, out var v) && v.ValueKind == JsonValueKind.Number;
                    double val = hasValue ? v.GetDouble() : 0;
                    if (hasValue) sensorParts.Add(val.ToString(m.fmt) + m.unit);
                    sensors.Add(new SensorItem
                    {
                        Id = id,
                        Type = m.type,
                        Value = hasValue ? val.ToString(m.fmt, inv) : "\u2014",
                        Unit = m.unit,
                        ShowOnDeviceTile = true
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return found;
        }

        private static async Task<DeviceStatus?> GetShellyStatus(string ipAddress, int gen)
        {
            try
            {
                if (gen >= 2)
                {
                    // Gen 2+ (RPC API - Gen2, Gen3, and future generations)
                    try
                    {
                        var url = $"{ipAddress}rpc/Shelly.GetStatus?t={DateTime.Now.Ticks}";
                        
                        // ? FIX: Use explicit request with no-cache headers
                        using var request = new HttpRequestMessage(HttpMethod.Get, url);
                        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
                        {
                            NoCache = true,
                            NoStore = true,
                            MaxAge = TimeSpan.Zero
                        };
                        request.Headers.Pragma.Add(new System.Net.Http.Headers.NameValueHeaderValue("no-cache"));
                        
                        using var httpResponse = await _sharedHttpClient.SendAsync(request);
                        httpResponse.EnsureSuccessStatusCode();
                        var response = await httpResponse.Content.ReadAsStringAsync();
                        
                        using var doc = JsonDocument.Parse(response);
                        var root = doc.RootElement;

                        bool isOn = false;
                        byte brightness = 0;
                        string? name = null;
                        float targetTemperature = 20f; // TRV target temperature

                        List<string> sensorParts = new();
                        List<SensorItem> statusSensors = new();
                        var coverPositions = new Dictionary<int, int>();

                        // Parse TRV thermostat component
                        if (root.TryGetProperty("thermostat:0", out var thermostat0))
                        {
                            // TRV is "on" when it's actively heating (or target temp > current temp)
                            if (thermostat0.TryGetProperty("output", out var output))
                                isOn = output.GetBoolean();
                            
                            // Get target temperature
                            if (thermostat0.TryGetProperty("target_C", out var targetC) && targetC.ValueKind == JsonValueKind.Number)
                            {
                                targetTemperature = (float)targetC.GetDouble();
                            }
                            
                            // Get current temperature if available - show as badge on tile
                            string currentTempKey = UnitsService.IsImperial ? "current_F" : "current_C";
                            string currentTempUnit = UnitsService.GetTempUnit();
                            if (thermostat0.TryGetProperty(currentTempKey, out var currentTempEl) && currentTempEl.ValueKind == JsonValueKind.Number)
                            {
                                double currentTemp = currentTempEl.GetDouble();
                                string valStr = $"{currentTemp:F1}{currentTempUnit}";
                                sensorParts.Add(valStr);
                                
                                var tempSensor = new SensorItem 
                                { 
                                    Id = 0, 
                                    Type = "Temperature", 
                                    Value = currentTemp.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), 
                                    Unit = currentTempUnit,
                                    ShowOnDeviceTile = true // Show current temperature as badge
                                };
                                statusSensors.Add(tempSensor);
                            }
                            else
                            {
                            }
                        }

                        // Parse standard components
                        if (root.TryGetProperty("switch:0", out var switch0))
                        {
                            if (switch0.TryGetProperty("output", out var output))
                                isOn = output.GetBoolean();
                            
                            // ? NEW: Extract power monitoring data (apower, voltage)
                            if (switch0.TryGetProperty("apower", out var apower) && apower.ValueKind == JsonValueKind.Number)
                            {
                                double powerVal = apower.GetDouble();
                                statusSensors.Add(new SensorItem 
                                { 
                                    Id = 0, 
                                    Type = "Power", 
                                    Value = powerVal.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), 
                                    Unit = " W",
                                    ShowOnDeviceTile = true
                                });
                            }

                            if (switch0.TryGetProperty("voltage", out var voltage) && voltage.ValueKind == JsonValueKind.Number)
                            {
                                double voltageVal = voltage.GetDouble();
                                statusSensors.Add(new SensorItem 
                                { 
                                    Id = 0, 
                                    Type = "Voltage", 
                                    Value = voltageVal.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), 
                                    Unit = " V",
                                    ShowOnDeviceTile = true
                                });
                            }
                        }
                            
                        // Robust Sensor Parsing: Scan ALL components
                        foreach (var prop in root.EnumerateObject())
                        {
                            if (prop.Name.StartsWith("light:"))
                            {
                                int lightId = GetIdFromKey(prop.Name);
                                bool lightOn = false;
                                byte lightBri = 0;
                                if (prop.Value.TryGetProperty("ison", out var lOn)) lightOn = lOn.GetBoolean();
                                if (prop.Value.TryGetProperty("brightness", out var lBri))
                                {
                                    double shellyBri = lBri.GetDouble();
                                    lightBri = (byte)Math.Clamp((int)Math.Round(shellyBri / 100.0 * 253 + 1), 1, 254);
                                }

                                // Use first light channel for top-level isOn/brightness
                                if (lightId == 0)
                                {
                                    isOn = lightOn;
                                    brightness = lightBri;
                                }

                                // Store as "Light" sensor for multi-channel detection
                                statusSensors.Add(new SensorItem
                                {
                                    Id = lightId,
                                    Type = "Light",
                                    Value = lightOn ? "1" : "0",
                                    Unit = lightBri.ToString(),
                                    ShowOnDeviceTile = false
                                });
                            }
                            else if (prop.Name.StartsWith("temperature:"))
                            {
                                int id = GetIdFromKey(prop.Name);
                                string tKey = UnitsService.IsImperial ? "tF" : "tC";
                                string tUnit = UnitsService.GetTempUnit();
                                if (prop.Value.TryGetProperty(tKey, out var tVal2) && tVal2.ValueKind == JsonValueKind.Number)
                                {
                                    double val = tVal2.GetDouble();
                                    string valStr = $"{val:F1}{tUnit}";
                                    sensorParts.Add(valStr);

                                    // Add to structured list (ID > 0 usually external)
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Temperature", 
                                        Value = val.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), 
                                        Unit = tUnit,
                                        ShowOnDeviceTile = true
                                    });
                                }
                                else
                                {
                                    // Component exists but value is null (sleep device, reading not yet available)
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Temperature", 
                                        Value = "\u2014", 
                                        Unit = tUnit,
                                        ShowOnDeviceTile = true
                                    });
                                }
                            }
                            else if (prop.Name.StartsWith("humidity:"))
                            {
                                int id = GetIdFromKey(prop.Name);
                                if (prop.Value.TryGetProperty("rh", out var rh) && rh.ValueKind == JsonValueKind.Number)
                                {
                                    double val = rh.GetDouble();
                                    string valStr = $"{val:F0}%";
                                    sensorParts.Add(valStr);

                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Humidity", 
                                        Value = val.ToString("F0", System.Globalization.CultureInfo.InvariantCulture), 
                                        Unit = "%" 
                                    });
                                }
                                else
                                {
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Humidity", 
                                        Value = "\u2014", 
                                        Unit = "%" ,
                                        ShowOnDeviceTile = true
                                    });
                                }
                            }
                            else if (prop.Name.StartsWith("illuminance:"))
                            {
                                int id = GetIdFromKey(prop.Name);
                                if (prop.Value.TryGetProperty("lux", out var lux) && lux.ValueKind == JsonValueKind.Number)
                                {
                                    double val = lux.GetDouble();

                                    // Check for illumination level string (dark/twilight/bright)
                                    string unit = " lx";
                                    if (prop.Value.TryGetProperty("illumination", out var illum) && illum.ValueKind == JsonValueKind.String)
                                    {
                                        string? level = illum.GetString();
                                        if (!string.IsNullOrEmpty(level))
                                        {
                                            try
                                            {
                                                var ctx = Android.App.Application.Context;
                                                string localizedLevel = level.ToLowerInvariant() switch
                                                {
                                                    "dark" => ctx.GetString(Resource.String.IlluminationDark),
                                                    "twilight" => ctx.GetString(Resource.String.IlluminationTwilight),
                                                    "bright" => ctx.GetString(Resource.String.IlluminationBright),
                                                    _ => level
                                                };
                                                unit = $" ({localizedLevel})";
                                            }
                                            catch { unit = $" ({level})"; }
                                        }
                                    }

                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Illuminance", 
                                        Value = val.ToString("F0", System.Globalization.CultureInfo.InvariantCulture), 
                                        Unit = unit,
                                        ShowOnDeviceTile = true
                                    });
                                }
                                else
                                {
                                    // Component exists but lux value is null (sleep device, reading not yet available)
                                    // Still check for illumination string
                                    string unit = " lx";
                                    if (prop.Value.TryGetProperty("illumination", out var illumNull) && illumNull.ValueKind == JsonValueKind.String)
                                    {
                                        string? level = illumNull.GetString();
                                        if (!string.IsNullOrEmpty(level))
                                        {
                                            try
                                            {
                                                var ctx = Android.App.Application.Context;
                                                string localizedLevel = level.ToLowerInvariant() switch
                                                {
                                                    "dark" => ctx.GetString(Resource.String.IlluminationDark),
                                                    "twilight" => ctx.GetString(Resource.String.IlluminationTwilight),
                                                    "bright" => ctx.GetString(Resource.String.IlluminationBright),
                                                    _ => level
                                                };
                                                unit = $" ({localizedLevel})";
                                            }
                                            catch { unit = $" ({level})"; }
                                        }
                                    }
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Illuminance", 
                                        Value = "\u2014", 
                                        Unit = unit,
                                        ShowOnDeviceTile = true
                                    });
                                }
                            }
                            else if (prop.Name.StartsWith("voltmeter:"))
                            {
                                int id = GetIdFromKey(prop.Name);
                                if (prop.Value.TryGetProperty("voltage", out var volt) && volt.ValueKind == JsonValueKind.Number)
                                {
                                    double val = volt.GetDouble();
                                    var voltSensor = new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Voltage", 
                                        Value = val.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), 
                                        Unit = " V",
                                        ShowOnDeviceTile = true
                                    };
                                    // ? NEW: Parse device-calculated percentage (based on configured 0-15V or 0-30V range)
                                    if (prop.Value.TryGetProperty("xpercent", out var xpct) && xpct.ValueKind == JsonValueKind.Number)
                                    {
                                        voltSensor.XPercent = (float)xpct.GetDouble();
                                    }
                                    statusSensors.Add(voltSensor);
                                }
                            }
                            else if (prop.Name.StartsWith("input:"))
                            {
                                int id = GetIdFromKey(prop.Name);
                                if (prop.Value.TryGetProperty("percent", out var pct) && pct.ValueKind == JsonValueKind.Number)
                                {
                                     // Analog input (has percent value)
                                     statusSensors.Add(new SensorItem 
                                     { 
                                         Id = id, 
                                         Type = "InputAnalog", 
                                         Value = pct.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), 
                                         Unit = "%",
                                         ShowOnDeviceTile = true // Show as optional badge on switch tile
                                     });
                                }
                                else if (prop.Value.TryGetProperty("state", out var state))
                                {
                                    // Digital input (binary state)
                                    string v = (state.ValueKind == JsonValueKind.True) ? "1" : "0";
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "InputDigital", 
                                        Value = v, 
                                        Unit = "",
                                        ShowOnDeviceTile = true // Show as optional badge on switch tile
                                    });
                                }
                            }
                            else if (prop.Name.StartsWith("flood:"))
                            {
                                int id = GetIdFromKey(prop.Name);
                                if (prop.Value.TryGetProperty("alarm", out var alarm) && (alarm.ValueKind == JsonValueKind.True || alarm.ValueKind == JsonValueKind.False))
                                {
                                    bool isWet = alarm.GetBoolean();
                                    string valStr = isWet ? "\u26A0 Feuchtigkeit" : "Trocken";  // ? warning sign
                                    // Insert at beginning to prioritize visibility
                                    sensorParts.Insert(0, valStr);
                                    
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Flood", 
                                        Value = isWet ? "Wet" : "Dry", 
                                        Unit = "",
                                        ShowOnDeviceTile = false // ? FIX: Hide redundant badge (shown as main value)
                                    });
                                }
                            }
                            else if (prop.Name.StartsWith("motion:"))
                            {
                                int id = GetIdFromKey(prop.Name);
                                if (prop.Value.TryGetProperty("motion", out var motionVal))
                                {
                                    bool isMotion = motionVal.ValueKind == JsonValueKind.True || 
                                                    (motionVal.ValueKind == JsonValueKind.Number && motionVal.GetDouble() > 0);
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Motion", 
                                        Value = isMotion ? "1" : "0", 
                                        Unit = "",
                                        ShowOnDeviceTile = false
                                    });
                                }
                                else
                                {
                                    // Motion component exists but motion property missing (sleep device wake)
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Motion", 
                                        Value = "0", 
                                        Unit = "",
                                        ShowOnDeviceTile = false
                                    });
                                }

                                // Vibration/tampering detection (some motion sensors report this inside motion component)
                                if (prop.Value.TryGetProperty("vibration", out var vibVal) && 
                                    (vibVal.ValueKind == JsonValueKind.True || vibVal.ValueKind == JsonValueKind.False))
                                {
                                    bool isTamper = vibVal.GetBoolean();
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Tampering", 
                                        Value = isTamper ? "1" : "0", 
                                        Unit = "",
                                        ShowOnDeviceTile = true
                                    });
                                }
                            }
                            else if (prop.Name.StartsWith("sensor:"))
                            {
                                // Generic sensor component (vibration, tampering, etc.)
                                int id = GetIdFromKey(prop.Name);

                                if (prop.Value.TryGetProperty("vibration", out var vibration) && 
                                    (vibration.ValueKind == JsonValueKind.True || vibration.ValueKind == JsonValueKind.False))
                                {
                                    bool isTamper = vibration.GetBoolean();
                                    if (!statusSensors.Any(s => s.Type == "Tampering" && s.Id == id))
                                    {
                                        statusSensors.Add(new SensorItem 
                                        { 
                                            Id = id, 
                                            Type = "Tampering", 
                                            Value = isTamper ? "1" : "0", 
                                            Unit = "",
                                            ShowOnDeviceTile = true
                                        });
                                    }
                                }

                                if (prop.Value.TryGetProperty("tamper_detected", out var tamper) && 
                                    (tamper.ValueKind == JsonValueKind.True || tamper.ValueKind == JsonValueKind.False))
                                {
                                    bool isTamper = tamper.GetBoolean();
                                    if (!statusSensors.Any(s => s.Type == "Tampering" && s.Id == id))
                                    {
                                        statusSensors.Add(new SensorItem 
                                        { 
                                            Id = id, 
                                            Type = "Tampering", 
                                            Value = isTamper ? "1" : "0", 
                                            Unit = "",
                                            ShowOnDeviceTile = true
                                        });
                                    }
                                }
                            }
                            else if (prop.Name.StartsWith("switch:"))
                            {
                                int switchId = GetIdFromKey(prop.Name);
                                if (prop.Value.TryGetProperty("output", out var swOutput))
                                {
                                    string swVal = swOutput.GetBoolean() ? "1" : "0";
                                    if (!statusSensors.Any(s => s.Type == "Switch" && s.Id == switchId))
                                    {
                                        statusSensors.Add(new SensorItem
                                        {
                                            Id = switchId,
                                            Type = "Switch",
                                            Value = swVal,
                                            Unit = "",
                                            ShowOnDeviceTile = false
                                        });
                                    }
                                }
                            }
                            else if (prop.Name.StartsWith("devicepower:")) // Battery
                            {
                                if (prop.Value.TryGetProperty("battery", out var bat) && bat.TryGetProperty("percent", out var bp) && bp.ValueKind == JsonValueKind.Number)
                                {
                                    // ? FIX: Battery only as badge, remove from main text
                                    // sensorParts.Add($"??{bp.GetDouble():F0}%");
                                    
                                    // Battery is device global usually, ID 0
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = 0, 
                                        Type = "Battery", 
                                        Value = bp.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), 
                                        Unit = "%",
                                        ShowOnDeviceTile = true // Explicitly ensure it shows as badge
                                    });
                                }
                            }
                            else if (prop.Name.StartsWith("bthomesensor:") || prop.Name.Contains("bthome", StringComparison.OrdinalIgnoreCase)) // Bluetooth Sensors
                            {
                                // ? FIX: Use the unique ID from the component key directly
                                // Each bthomesensor:X has a unique ID (200, 201, 202, etc.)
                                int id = GetIdFromKey(prop.Name);
                                
                                // Temperature
                                {
                                    string btTempUnit = UnitsService.GetTempUnit();
                                    double? btTemp = null;
                                    if (UnitsService.IsImperial && prop.Value.TryGetProperty("tF", out var tF) && tF.ValueKind == JsonValueKind.Number)
                                        btTemp = tF.GetDouble();
                                    else if (prop.Value.TryGetProperty("tC", out var tC) && tC.ValueKind == JsonValueKind.Number)
                                    {
                                        btTemp = tC.GetDouble();
                                        if (UnitsService.IsImperial) btTemp = UnitsService.CelsiusToFahrenheit(btTemp.Value);
                                    }
                                    else if (prop.Value.TryGetProperty("temperature", out var tVal) && tVal.ValueKind == JsonValueKind.Number)
                                    {
                                        btTemp = tVal.GetDouble();
                                        if (UnitsService.IsImperial) btTemp = UnitsService.CelsiusToFahrenheit(btTemp.Value);
                                    }
                                    if (btTemp.HasValue)
                                        statusSensors.Add(new SensorItem { Id = id, Type = "Temperature", Value = btTemp.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), Unit = btTempUnit });
                                }
                                
                                // Humidity
                                if (prop.Value.TryGetProperty("humidity", out var hVal) && hVal.ValueKind == JsonValueKind.Number)
                                {
                                     statusSensors.Add(new SensorItem { Id = id, Type = "Humidity", Value = hVal.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = "%" });
                                }
                                else if (prop.Value.TryGetProperty("rh", out var rh) && rh.ValueKind == JsonValueKind.Number)
                                {
                                     statusSensors.Add(new SensorItem { Id = id, Type = "Humidity", Value = rh.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = "%" });
                                }
                                
                                // Illuminance
                                if (prop.Value.TryGetProperty("illuminance", out var iVal) && iVal.ValueKind == JsonValueKind.Number)
                                {
                                     statusSensors.Add(new SensorItem { Id = id, Type = "Illuminance", Value = iVal.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = " lx" });
                                }
                                else if (prop.Value.TryGetProperty("lux", out var lux) && lux.ValueKind == JsonValueKind.Number)
                                {
                                     statusSensors.Add(new SensorItem { Id = id, Type = "Illuminance", Value = lux.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = " lx" });
                                }
                                
                                // Battery
                                if (prop.Value.TryGetProperty("battery", out var bVal) && bVal.ValueKind == JsonValueKind.Number)
                                {
                                     statusSensors.Add(new SensorItem { Id = id, Type = "Battery", Value = bVal.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = "%" });
                                }
                                
                                // Voltmeter
                                if (prop.Value.TryGetProperty("voltmeter", out var vVal) && vVal.ValueKind == JsonValueKind.Number)
                                {
                                     statusSensors.Add(new SensorItem { Id = id, Type = "Voltmeter", Value = vVal.GetDouble().ToString("F2", System.Globalization.CultureInfo.InvariantCulture), Unit = " V" });
                                }

                                // Motion
                                if (prop.Value.TryGetProperty("motion", out var motion))
                                {
                                     double motionNum = (motion.ValueKind == JsonValueKind.True || (motion.ValueKind == JsonValueKind.Number && motion.GetDouble() > 0)) ? 1.0 : 0.0;
                                     string mStr = motionNum.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
                                     statusSensors.Add(new SensorItem { Id = id, Type = "Motion", Value = mStr, Unit = "" });
                                }

                                // Fallback: Generic Value
                                if (prop.Value.TryGetProperty("value", out var valProp))
                                {
                                    string? rawVal = null;
                                    if (valProp.ValueKind == JsonValueKind.Number)
                                    {
                                         rawVal = valProp.GetDouble().ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
                                    }
                                    else if (valProp.ValueKind == JsonValueKind.True || valProp.ValueKind == JsonValueKind.False)
                                    {
                                         rawVal = valProp.GetBoolean() ? "1" : "0";
                                    }
                                    
                                    if (rawVal != null)
                                    {
                                         // Use "BTHome" only if we didn't add other specific sensors with this ID
                                         if (!statusSensors.Any(x => x.Id == id))
                                         {
                                              statusSensors.Add(new SensorItem 
                                              { 
                                                  Id = id, 
                                                  Type = "BTHome",
                                                  Value = rawVal, 
                                                  Unit = "" 
                                              });
                                         }
                                    }
                                }
                            }
                            else if (prop.Name.StartsWith("cover:") && prop.Value.ValueKind == JsonValueKind.Object)
                            {
                                int id = GetIdFromKey(prop.Name);
                                int pos = ParseShellyCoverPosition(prop.Value);
                                coverPositions[id] = pos;
                                if (id == 0) isOn = pos > 0;
                            }
                            else if (prop.Name.StartsWith("rgbw:"))
                            {
                                int id = GetIdFromKey(prop.Name);
                                bool rgbwOn = false;
                                byte rgbwBri = 0;
                                int r = 0, g = 0, b = 0, w = 0;
                                if (prop.Value.TryGetProperty("output", out var rgbwOut)) rgbwOn = rgbwOut.GetBoolean();
                                if (prop.Value.TryGetProperty("brightness", out var rgbwBriEl) && rgbwBriEl.ValueKind == JsonValueKind.Number)
                                    rgbwBri = (byte)Math.Clamp((int)Math.Round(rgbwBriEl.GetDouble() / 100.0 * 253 + 1), 1, 254);
                                if (prop.Value.TryGetProperty("rgb", out var rgbwArr) && rgbwArr.ValueKind == JsonValueKind.Array && rgbwArr.GetArrayLength() >= 3)
                                { r = rgbwArr[0].GetInt32(); g = rgbwArr[1].GetInt32(); b = rgbwArr[2].GetInt32(); }
                                if (prop.Value.TryGetProperty("white", out var rgbwW) && rgbwW.ValueKind == JsonValueKind.Number) w = rgbwW.GetInt32();
                                if (id == 0) { isOn = rgbwOn; brightness = rgbwBri; }
                                statusSensors.Add(new SensorItem { Id = id, Type = "RGBW", Value = rgbwOn ? "1" : "0", Unit = $"{r},{g},{b},{w}", ShowOnDeviceTile = false });
                            }
                            else if (prop.Name.StartsWith("rgb:"))
                            {
                                int id = GetIdFromKey(prop.Name);
                                bool rgbOn = false;
                                byte rgbBri = 0;
                                int r = 0, g = 0, b = 0;
                                if (prop.Value.TryGetProperty("output", out var rgbOut)) rgbOn = rgbOut.GetBoolean();
                                if (prop.Value.TryGetProperty("brightness", out var rgbBriEl) && rgbBriEl.ValueKind == JsonValueKind.Number)
                                    rgbBri = (byte)Math.Clamp((int)Math.Round(rgbBriEl.GetDouble() / 100.0 * 253 + 1), 1, 254);
                                if (prop.Value.TryGetProperty("rgb", out var rgbArr) && rgbArr.ValueKind == JsonValueKind.Array && rgbArr.GetArrayLength() >= 3)
                                { r = rgbArr[0].GetInt32(); g = rgbArr[1].GetInt32(); b = rgbArr[2].GetInt32(); }
                                if (id == 0) { isOn = rgbOn; brightness = rgbBri; }
                                statusSensors.Add(new SensorItem { Id = id, Type = "RGB", Value = rgbOn ? "1" : "0", Unit = $"{r},{g},{b}", ShowOnDeviceTile = false });
                            }
                            // Note: bthomesensor is handled via GetComponents + BTHomeSensor.GetStatus usually
                        }

                        // Some devices (e.g. The Pill) omit peripheral sensors in Shelly.GetStatus and report them
                        // only via Shelly.GetComponents. Checked once per device (recheck every 30 min); only
                        // devices that actually need it pay the extra request on every poll.
                        if (!_peripheralCheck.TryGetValue(ipAddress, out var pc) || pc.Needed || DateTime.UtcNow - pc.Checked > PeripheralRecheck)
                        {
                            bool needed = await AddShellyPeripheralSensors(ipAddress, statusSensors, sensorParts);
                            _peripheralCheck[ipAddress] = (needed, needed && pc.Checked != default ? pc.Checked : DateTime.UtcNow);
                        }

                        // Deduplicate logic or formatting could go here if needed
                        
                        return new DeviceStatus
                        {
                            IsOn = isOn,
                            Brightness = brightness,
                            Name = name,
                            SensorValue = sensorParts.Count > 0 ? string.Join("  ", sensorParts) : null,
                            TargetTemperature = targetTemperature,
                            Sensors = statusSensors,
                            CoverPositions = coverPositions
                        };
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                else
                {
                    // Gen 1 (Legacy)
                    try
                    {
                        var url = $"{ipAddress}status?t={DateTime.Now.Ticks}";
                        
                        // ? FIX: Use explicit request with no-cache headers
                        using var request = new HttpRequestMessage(HttpMethod.Get, url);
                        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
                        {
                            NoCache = true,
                            NoStore = true,
                            MaxAge = TimeSpan.Zero
                        };
                        request.Headers.Pragma.Add(new System.Net.Http.Headers.NameValueHeaderValue("no-cache"));
                        
                        using var httpResponse = await _sharedHttpClient.SendAsync(request);
                        httpResponse.EnsureSuccessStatusCode();
                        var response = await httpResponse.Content.ReadAsStringAsync();
                        
                        using var doc = JsonDocument.Parse(response);
                        var root = doc.RootElement;

                        bool isOn = false;
                        byte brightness = 0;
                        float targetTemperature = 20f; // TRV target temperature
                        List<string> sensorParts = new();
                        List<SensorItem> statusSensors = new();

                        // ? NEW: Parse Gen 1 TRV (thermostats array)
                        bool isTRV = false;
                        if (root.TryGetProperty("thermostats", out var thermostats) && thermostats.GetArrayLength() > 0)
                        {
                            isTRV = true;
                            var thermostat = thermostats[0];
                            
                            // Get target temperature
                            if (thermostat.TryGetProperty("target_t", out var targetT))
                            {
                                if (targetT.TryGetProperty("enabled", out var enabled))
                                {
                                    isOn = enabled.GetBoolean();
                                }
                                if (targetT.TryGetProperty("value", out var targetVal) && targetVal.ValueKind == JsonValueKind.Number)
                                {
                                    targetTemperature = (float)targetVal.GetDouble();
                                }
                            }
                            
                            // Get current temperature - show as badge on tile
                            if (thermostat.TryGetProperty("tmp", out var tmp))
                            {
                                string gen1TmpKey = UnitsService.IsImperial ? "tF" : "tC";
                                string gen1TmpUnit = UnitsService.GetTempUnit();
                                double gen1Temp = 0;
                                bool hasGen1Temp = false;
                                
                                if (tmp.TryGetProperty(gen1TmpKey, out var tmpTyped) && tmpTyped.ValueKind == JsonValueKind.Number)
                                {
                                    gen1Temp = tmpTyped.GetDouble();
                                    hasGen1Temp = true;
                                }
                                else if (tmp.TryGetProperty("value", out var tmpVal) && tmpVal.ValueKind == JsonValueKind.Number)
                                {
                                    gen1Temp = tmpVal.GetDouble();
                                    if (UnitsService.IsImperial) gen1Temp = UnitsService.CelsiusToFahrenheit(gen1Temp);
                                    hasGen1Temp = true;
                                }
                                
                                if (hasGen1Temp)
                                {
                                    string valStr = $"{gen1Temp:F1}{gen1TmpUnit}";
                                    sensorParts.Add(valStr);
                                    
                                    var tempSensor = new SensorItem 
                                    { 
                                        Id = 0, 
                                        Type = "Temperature", 
                                        Value = gen1Temp.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), 
                                        Unit = gen1TmpUnit,
                                        ShowOnDeviceTile = true // Show current temperature as badge
                                    };
                                    statusSensors.Add(tempSensor);
                                }
                            }
                            
                            // Get valve position (0-100%)
                            if (thermostat.TryGetProperty("pos", out var pos) && pos.ValueKind == JsonValueKind.Number)
                            {
                                double valvePos = pos.GetDouble();
                                statusSensors.Add(new SensorItem 
                                { 
                                    Id = 1, 
                                    Type = "Valve", 
                                    Value = valvePos.ToString("F0", System.Globalization.CultureInfo.InvariantCulture), 
                                    Unit = "%",
                                    ShowOnDeviceTile = false // Optional: show valve position
                                });
                            }
                        }
                        
                        // ? NEW: For Gen1 TRVs, also fetch the name from /settings since /status doesn't include it
                        string? gen1Name = null;
                        if (isTRV)
                        {
                            gen1Name = (await GetShellyConfig(ipAddress, 1)).Name;
                        }

                        var gen1CoverPositions = new Dictionary<int, int>();
                        if (root.TryGetProperty("rollers", out var rollers) && rollers.ValueKind == JsonValueKind.Array)
                        {
                            int rollerIdx = 0;
                            foreach (var roller in rollers.EnumerateArray())
                            {
                                gen1CoverPositions[rollerIdx] = ParseShellyCoverPosition(roller);
                                rollerIdx++;
                            }
                            if (gen1CoverPositions.TryGetValue(0, out var firstPos)) isOn = firstPos > 0;
                        }

                        if (gen1CoverPositions.Count == 0 && root.TryGetProperty("relays", out var relays) && relays.GetArrayLength() > 0)
                        {
                            var relay = relays[0];
                            if (relay.TryGetProperty("ison", out var ison)) isOn = ison.GetBoolean();

                            // Store per-relay states for multi-output devices (e.g., Shelly Uni Gen1)
                            int relayIdx = 0;
                            foreach (var r in relays.EnumerateArray())
                            {
                                if (r.TryGetProperty("ison", out var rIsOn))
                                {
                                    statusSensors.Add(new SensorItem
                                    {
                                        Id = relayIdx,
                                        Type = "Switch",
                                        Value = rIsOn.GetBoolean() ? "1" : "0",
                                        Unit = "",
                                        ShowOnDeviceTile = false
                                    });
                                }
                                relayIdx++;
                            }
                        }
                        
                        if (root.TryGetProperty("lights", out var lights) && lights.GetArrayLength() > 0)
                        {
                             // Use first light for top-level isOn/brightness
                             var light = lights[0];
                             if (light.TryGetProperty("ison", out var ison)) isOn = ison.GetBoolean();
                             if (light.TryGetProperty("brightness", out var bri))
                             {
                                 // Convert Shelly brightness (0-100) to our 1-254 range
                                 double shellyBri = bri.GetInt32();
                                 brightness = (byte)Math.Clamp((int)Math.Round(shellyBri / 100.0 * 253 + 1), 1, 254);
                             }

                             // Store all light channels as "Light" sensors for multi-channel detection
                             int lightIdx = 0;
                             foreach (var l in lights.EnumerateArray())
                             {
                                 bool lOn = false;
                                 byte lBri = 0;
                                 if (l.TryGetProperty("ison", out var lIsOn)) lOn = lIsOn.GetBoolean();
                                 if (l.TryGetProperty("brightness", out var lBriVal))
                                 {
                                     double shellyLBri = lBriVal.GetInt32();
                                     lBri = (byte)Math.Clamp((int)Math.Round(shellyLBri / 100.0 * 253 + 1), 1, 254);
                                 }
                                 statusSensors.Add(new SensorItem
                                 {
                                     Id = lightIdx,
                                     Type = "Light",
                                     Value = lOn ? "1" : "0",
                                     Unit = lBri.ToString(),
                                     ShowOnDeviceTile = false
                                 });
                                 lightIdx++;
                             }
                        }

                        // Parse Native Sensors (for non-TRV devices)
                        if (root.TryGetProperty("tmp", out var tmpObj))
                        {
                            string nativeTmpKey = UnitsService.IsImperial ? "tF" : "tC";
                            string nativeTmpUnit = UnitsService.GetTempUnit();
                            double nativeTempVal = double.NaN;
                            if (tmpObj.TryGetProperty(nativeTmpKey, out var tTyped) && tTyped.ValueKind == JsonValueKind.Number)
                            {
                                nativeTempVal = tTyped.GetDouble();
                            }
                            else if (tmpObj.TryGetProperty("value", out var tVal) && tVal.ValueKind == JsonValueKind.Number)
                            {
                                nativeTempVal = tVal.GetDouble();
                                if (UnitsService.IsImperial) nativeTempVal = UnitsService.CelsiusToFahrenheit(nativeTempVal);
                            }
                            if (!double.IsNaN(nativeTempVal))
                            {
                                sensorParts.Add($"{nativeTempVal:F1}{nativeTmpUnit}");
                                statusSensors.Add(new SensorItem
                                {
                                    Id = 0,
                                    Type = "Temperature",
                                    Value = nativeTempVal.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                                    Unit = nativeTmpUnit,
                                    ShowOnDeviceTile = true
                                });
                            }
                        }

                        if (root.TryGetProperty("hum", out var humObj) && humObj.TryGetProperty("value", out var hVal) && hVal.ValueKind == JsonValueKind.Number)
                        {
                             double humVal = hVal.GetDouble();
                             sensorParts.Add($"{humVal:F0}%");
                             statusSensors.Add(new SensorItem
                             {
                                 Id = 0,
                                 Type = "Humidity",
                                 Value = humVal.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                                 Unit = "%",
                                 ShowOnDeviceTile = true
                             });
                        }

                        // Parse Gen1 motion/presence sensor (Shelly Motion, Shelly Motion 2)
                        if (root.TryGetProperty("sensor", out var sensorObj))
                        {
                            if (sensorObj.TryGetProperty("motion", out var motionVal))
                            {
                                bool isMotion = motionVal.ValueKind == JsonValueKind.True ||
                                                (motionVal.ValueKind == JsonValueKind.Number && motionVal.GetDouble() > 0);
                                statusSensors.Add(new SensorItem
                                {
                                    Id = 0,
                                    Type = "Motion",
                                    Value = isMotion ? "1" : "0",
                                    Unit = "",
                                    ShowOnDeviceTile = false
                                });
                            }
                            if (sensorObj.TryGetProperty("vibration", out var vibVal) &&
                                (vibVal.ValueKind == JsonValueKind.True || vibVal.ValueKind == JsonValueKind.False))
                            {
                                bool isTamper = vibVal.GetBoolean();
                                statusSensors.Add(new SensorItem
                                {
                                    Id = 0,
                                    Type = "Tampering",
                                    Value = isTamper ? "1" : "0",
                                    Unit = "",
                                    ShowOnDeviceTile = true
                                });
                            }
                        }

                        // Parse Gen1 illuminance sensor (Shelly Motion, Shelly Motion 2)
                        if (root.TryGetProperty("lux", out var luxObj))
                        {
                            if (luxObj.TryGetProperty("value", out var luxVal) && luxVal.ValueKind == JsonValueKind.Number)
                            {
                                double luxValue = luxVal.GetDouble();
                                string luxUnit = " lx";
                                if (luxObj.TryGetProperty("illumination", out var illum) && illum.ValueKind == JsonValueKind.String)
                                {
                                    string? level = illum.GetString();
                                    if (!string.IsNullOrEmpty(level))
                                    {
                                        try
                                        {
                                            var ctx = Android.App.Application.Context;
                                            string localizedLevel = level.ToLowerInvariant() switch
                                            {
                                                "dark" => ctx.GetString(Resource.String.IlluminationDark),
                                                "twilight" => ctx.GetString(Resource.String.IlluminationTwilight),
                                                "bright" => ctx.GetString(Resource.String.IlluminationBright),
                                                _ => level
                                            };
                                            luxUnit = $" ({localizedLevel})";
                                        }
                                        catch { luxUnit = $" ({level})"; }
                                    }
                                }
                                statusSensors.Add(new SensorItem
                                {
                                    Id = 0,
                                    Type = "Illuminance",
                                    Value = luxValue.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                                    Unit = luxUnit,
                                    ShowOnDeviceTile = true
                                });
                            }
                        }

                        if (root.TryGetProperty("bat", out var batObj) && batObj.TryGetProperty("value", out var bVal) && bVal.ValueKind == JsonValueKind.Number)
                        {
                             // ? FIX: Battery only as badge
                             // sensorParts.Add($"??{bVal.GetDouble():F0}%");
                             
                             statusSensors.Add(new SensorItem 
                             { 
                                 Id = 0, 
                                 Type = "Battery", 
                                 Value = bVal.GetDouble().ToString("F0"), 
                                 Unit = "%",
                                 ShowOnDeviceTile = true 
                             });
                        }


                        // Parse Add-On Sensors (Overrides or Appends?)
                        // Usually if add-on exists, native tmp is internal heat, which users might not care about if they have room sensor.
                        // But let's append for now to ensure visibility.
                        
                        if (root.TryGetProperty("ext_temperature", out var extTemp))
                        {
                            string extTempUnit = UnitsService.GetTempUnit();
                            foreach (var prop in extTemp.EnumerateObject())
                            {
                                if (prop.Value.TryGetProperty("value", out var val) && val.ValueKind == JsonValueKind.Number)
                                {
                                    double valDouble = val.GetDouble();
                                    if (UnitsService.IsImperial) valDouble = UnitsService.CelsiusToFahrenheit(valDouble);
                                    string valStr = $"{valDouble:F1}";
                                    sensorParts.Add($"{valStr}{extTempUnit}");
                                    
                                    // Extract ID from key (usually "0", "1", etc.)
                                    int id = 0;
                                    int.TryParse(prop.Name, out id);
                                    
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Temperature", 
                                        Value = valStr, 
                                        Unit = extTempUnit,
                                        ShowOnDeviceTile = true
                                    });
                                }
                            }
                        }

                        if (root.TryGetProperty("ext_humidity", out var extHum))
                        {
                            foreach (var prop in extHum.EnumerateObject())
                            {
                                if (prop.Value.TryGetProperty("value", out var val) && val.ValueKind == JsonValueKind.Number)
                                {
                                    double valDouble = val.GetDouble();
                                    string valStr = $"{valDouble:F0}";
                                    sensorParts.Add($"{valStr}%");
                                    
                                    int id = 0;
                                    int.TryParse(prop.Name, out id);
                                    
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = id, 
                                        Type = "Humidity", 
                                        Value = valStr, 
                                        Unit = "%",
                                        ShowOnDeviceTile = true
                                    });
                                }
                            }
                        }

                        // ? NEW: Parse power monitoring data from meters (Gen1 PM devices)
                        if (root.TryGetProperty("meters", out var meters) && meters.ValueKind == JsonValueKind.Array)
                        {
                            int meterIndex = 0;
                            foreach (var meter in meters.EnumerateArray())
                            {
                                // Power
                                if (meter.TryGetProperty("power", out var powerVal) && powerVal.ValueKind == JsonValueKind.Number)
                                {
                                    double power = powerVal.GetDouble();
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = meterIndex, 
                                        Type = "Power", 
                                        Value = power.ToString("F1"), 
                                        Unit = " W",
                                        ShowOnDeviceTile = true
                                    });
                                }

                                // Voltage
                                if (meter.TryGetProperty("voltage", out var voltageVal) && voltageVal.ValueKind == JsonValueKind.Number)
                                {
                                    double voltage = voltageVal.GetDouble();
                                    statusSensors.Add(new SensorItem 
                                    { 
                                        Id = meterIndex, 
                                        Type = "Voltage", 
                                        Value = voltage.ToString("F1"), 
                                        Unit = " V",
                                        ShowOnDeviceTile = true
                                    });
                                }

                                meterIndex++;
                            }
                        }

                        // Parse ADC inputs (Gen1 Shelly Uni)
                        if (root.TryGetProperty("adcs", out var adcs) && adcs.ValueKind == JsonValueKind.Array)
                        {
                            int adcIndex = 0;
                            foreach (var adc in adcs.EnumerateArray())
                            {
                                if (adc.TryGetProperty("voltage", out var adcVoltage) && adcVoltage.ValueKind == JsonValueKind.Number)
                                {
                                    double voltage = adcVoltage.GetDouble();
                                    statusSensors.Add(new SensorItem
                                    {
                                        Id = adcIndex,
                                        Type = "Voltage",
                                        Value = voltage.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                                        Unit = " V",
                                        ShowOnDeviceTile = true
                                    });
                                }
                                adcIndex++;
                            }
                        }

                        // Remove duplicates?
                        // Simplify: show string distinct parts
                        var finalSensorString = sensorParts.Count > 0 ? string.Join("  ", sensorParts.Distinct()) : null;

                        return new DeviceStatus
                        {
                            IsOn = isOn,
                            Brightness = brightness,
                            Name = gen1Name, // ? NEW: Include TRV name from /settings
                            SensorValue = finalSensorString,
                            TargetTemperature = targetTemperature, // ? NEW: Include TRV target temperature
                            Sensors = statusSensors,
                            CoverPositions = gen1CoverPositions
                        };
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                return null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        // Legacy method removed as part of refactoring to use DevicesShellyDiscovery.GetFriendlyName

        /// <summary>
        /// ? NEW: Try to send pending commands to a device (called during polling)
        /// </summary>
        private static async Task<bool> TrySendPendingCommandAsync(DeviceItem device)
        {
            var pendingCmd = GetPendingCommand(device.ID);
            if (pendingCmd == null) return false;

            if (!device.IsOnline)
            {
                return false;
            }

            try
            {
                pendingCmd.RetryCount++;

                bool success = false;

                if (pendingCmd.Type == CommandType.SetTargetTemperature && device.Type == DeviceType.TRV)
                {
                    success = await SendTRVTemperatureCommandAsync(device, pendingCmd.TargetTemperature);
                }

                if (success)
                {
                    RemovePendingCommand(device.ID);
                    return true;
                }
                else if (!pendingCmd.ShouldRetry)
                {
                    RemovePendingCommand(device.ID);
                }

                return false;
            }
            catch (Exception)
            {

                if (!pendingCmd.ShouldRetry)
                {
                    RemovePendingCommand(device.ID);
                }
                
                return false;
            }
        }

        /// <summary>
        /// ? NEW: Send TRV temperature command with proper error handling
        /// </summary>
        private static async Task<bool> SendTRVTemperatureCommandAsync(DeviceItem device, float targetTemperature)
        {
            try
            {
                string targetTemp = targetTemperature.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
                string url;

                if (device.ShellyGen >= 2)
                {
                    // Gen 2+ TRV API (RPC)
                    url = $"{device.NetworkAddress}rpc/Thermostat.SetConfig?id=0&config={{\"target_C\":{targetTemp}}}";
                }
                else
                {
                    // Gen 1 TRV API - Use /settings/ for persistent change
                    url = $"{device.NetworkAddress}settings/thermostat/0?target_t={targetTemp}";
                }

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var response = await _sharedHttpClient.GetAsync(url, cts.Token);

                if (response.IsSuccessStatusCode)
                {
                    device.TargetTemperature = targetTemperature;
                    return true;
                }
                else
                {
                    return false;
                }
            }
            catch (TaskCanceledException)
            {
                return false;
            }
            catch (HttpRequestException)
            {
                return false;
            }
        }

        private static async Task SetShellyDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags, CancellationToken ct = default)
        {
            try
            {
                if (string.IsNullOrEmpty(device.NetworkAddress)) return;

                // ? UNIFIED: Use Type instead of SwitchType
                // Skip sensors but allow TRV (which is in sensor range but controllable)
                if (device.Type >= DeviceType.TemperatureSensor && device.Type <= DeviceType.GenericSensor && device.Type != DeviceType.TRV)
                {
                    return;
                }

                // ? NEW: TRV commands use queue-based delivery for reliability
                if (device.Type == DeviceType.TRV)
                {
                    // Queue the command - it will be sent when device wakes up
                    var pendingCmd = new PendingCommand
                    {
                        DeviceId = device.ID,
                        Type = CommandType.SetTargetTemperature,
                        TargetTemperature = device.TargetTemperature
                    };
                    QueueCommand(pendingCmd);

                    // Try to send immediately (device might be awake right now)
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await Task.Delay(100).ConfigureAwait(false); // Small delay to not block UI
                            await TrySendPendingCommandAsync(device).ConfigureAwait(false);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });

                    return;
                }

                if (device.Type == DeviceType.Cover)
                {
                    int coverId = device.ShellyOutputChannel >= 0 ? device.ShellyOutputChannel : 0;
                    bool setPosition = changeFlags.HasFlag(DeviceChangeFlags.CoverPosition);
                    int pos = Math.Clamp(device.CoverPosition, 0, 100);
                    string coverUrl = device.ShellyGen >= 2
                        ? (setPosition
                            ? $"{device.NetworkAddress}rpc/Cover.GoToPosition?id={coverId}&pos={pos}"
                            : $"{device.NetworkAddress}rpc/Cover.{(device.On ? "Open" : "Close")}?id={coverId}")
                        : (setPosition
                            ? $"{device.NetworkAddress}roller/{coverId}?go=to_pos&roller_pos={pos}"
                            : $"{device.NetworkAddress}roller/{coverId}?go={(device.On ? "open" : "close")}");
                    using var coverResponse = await _sharedHttpClient.GetAsync(coverUrl, ct).ConfigureAwait(false);
                    coverResponse.EnsureSuccessStatusCode();
                    return;
                }

                bool isRgbw = device.Type == DeviceType.LightRGBW;
                bool isRgb  = device.Type == DeviceType.LightRGB;
                bool isLight = device.Type == DeviceType.Bulb || device.Type == DeviceType.Dimmer || isRgbw || isRgb;
                bool includeBrightness = isLight && device.On && changeFlags.HasFlag(DeviceChangeFlags.Brightness);
                bool includeColor = (isRgbw || isRgb) && changeFlags.HasFlag(DeviceChangeFlags.Color);
                int channelId = device.ShellyOutputChannel >= 0 ? device.ShellyOutputChannel : 0;

                if (device.ShellyGen >= 2)
                {
                    // Gen 2+ (RPC API)
                    string method = isRgbw ? "RGBW.Set" : (isRgb ? "RGB.Set" : (isLight ? "Light.Set" : "Switch.Set"));

                    if (includeColor)
                    {
                        // Color commands require a JSON body because rgb is an array
                        int r = device.LightColor.R;
                        int g = device.LightColor.G;
                        int b = device.LightColor.B;

                        var paramObj = new System.Text.Json.Nodes.JsonObject
                        {
                            ["id"] = channelId,
                            ["on"] = device.On,
                            ["rgb"] = new System.Text.Json.Nodes.JsonArray(
                                System.Text.Json.Nodes.JsonValue.Create(r),
                                System.Text.Json.Nodes.JsonValue.Create(g),
                                System.Text.Json.Nodes.JsonValue.Create(b))
                        };
                        if (isRgbw) paramObj["white"] = device.LightWhiteIntensity;
                        if (includeBrightness)
                        {
                            int shellyBri = Math.Clamp((int)Math.Round((device.LightBrightness - 1) / 253.0 * 100), 0, 100);
                            paramObj["brightness"] = shellyBri;
                        }

                        var rpcBody = new System.Text.Json.Nodes.JsonObject
                        {
                            ["id"] = 1,
                            ["method"] = method,
                            ["params"] = paramObj
                        };

                        using var content = new System.Net.Http.StringContent(
                            rpcBody.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
                        await _sharedHttpClient.PostAsync($"{device.NetworkAddress}rpc", content, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        string switchUrl;
                        if (includeBrightness)
                        {
                            // Convert brightness from 1-254 to Shelly's 0-100 range
                            int shellyBrightness = Math.Clamp((int)Math.Round((device.LightBrightness - 1) / 253.0 * 100), 0, 100);
                            switchUrl = $"{device.NetworkAddress}rpc/{method}?id={channelId}&on=true&brightness={shellyBrightness}";
                        }
                        else
                        {
                            switchUrl = $"{device.NetworkAddress}rpc/{method}?id={channelId}&on={(device.On ? "true" : "false")}";
                        }
                        await _sharedHttpClient.GetAsync(switchUrl, ct).ConfigureAwait(false);
                    }
                }
                else
                {
                    // Gen 1 (Legacy HTTP API)

                    if (isRgbw || isRgb)
                    {
                        // RGBW/RGB Gen1 API: /light/0?turn=on&red=255&green=0&blue=0[&white=0][&brightness=100]
                        string url = $"{device.NetworkAddress}light/{channelId}?turn={(device.On ? "on" : "off")}";
                        if (includeColor)
                        {
                            url += $"&red={device.LightColor.R}&green={device.LightColor.G}&blue={device.LightColor.B}";
                            if (isRgbw) url += $"&white={device.LightWhiteIntensity}";
                        }
                        if (includeBrightness)
                        {
                            int shellyBrightness = Math.Clamp((int)Math.Round((device.LightBrightness - 1) / 253.0 * 100), 0, 100);
                            url += $"&brightness={shellyBrightness}";
                        }
                        await _sharedHttpClient.GetAsync(url, ct).ConfigureAwait(false);
                    }
                    else if (isLight)
                    {
                        // Dimmer/Bulb Light API
                        string url = $"{device.NetworkAddress}light/{channelId}?turn={(device.On ? "on" : "off")}";
                        if (includeBrightness)
                        {
                            // Convert brightness from 1-254 to Shelly's 0-100 range
                            int shellyBrightness = Math.Clamp((int)Math.Round((device.LightBrightness - 1) / 253.0 * 100), 0, 100);
                            url += $"&brightness={shellyBrightness}";
                        }
                        await _sharedHttpClient.GetAsync(url, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        // Relay API
                        string url = $"{device.NetworkAddress}relay/{channelId}?turn={(device.On ? "on" : "off")}";
                        await _sharedHttpClient.GetAsync(url, ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Request was cancelled (e.g. app suspend) – do not mark device offline.
            }
            catch (Exception)
            {
                MarkDeviceOffline(device, "Send failed");
            }
        }

        private static int GetIdFromKey(string key)
        {
            try
            {
                var parts = key.Split(':');
                if (parts.Length > 1 && int.TryParse(parts[1], out int id))
                {
                    return id;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return 0;
        }

        private static async Task<List<ShellyComponent>?> GetShellyComponents(string ipAddress)
        {
            try
            {
                var result = new List<ShellyComponent>();
                int offset = 0;

                while (true)
                {
                    var url = $"{ipAddress}rpc/Shelly.GetComponents?offset={offset}";
                    var response = await _sharedHttpClient.GetStringAsync(url);
                    using var doc = JsonDocument.Parse(response);

                    // Try direct array first (new API format — no pagination metadata)
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var comp in doc.RootElement.EnumerateArray())
                        {
                            ParseComponent(comp, result);
                        }
                        break; // No pagination info available in array format
                    }

                    // Standard format: { "components": [...], "offset": N, "total": N }
                    if (doc.RootElement.TryGetProperty("components", out var componentsArray))
                    {
                        int count = 0;
                        foreach (var comp in componentsArray.EnumerateArray())
                        {
                            ParseComponent(comp, result);
                            count++;
                        }

                        // Check for more pages
                        if (doc.RootElement.TryGetProperty("total", out var totalProp) && totalProp.ValueKind == JsonValueKind.Number)
                        {
                            int total = totalProp.GetInt32();
                            offset += count;
                            if (offset >= total || count == 0)
                                break;
                        }
                        else
                        {
                            break; // No total field — assume single page
                        }
                    }
                    else
                    {
                        break; // Unexpected format
                    }
                }

                return result.Count > 0 ? result : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void ParseComponent(JsonElement comp, List<ShellyComponent> result)
        {
            var key = "";
            if (comp.TryGetProperty("key", out var k)) key = k.GetString() ?? "";

            var type = "";
            if (comp.TryGetProperty("type", out var t)) 
            {
                type = t.GetString() ?? "";
            }
            else
            {
                // Infer type from key if missing (e.g. "bthomesensor:200" -> "bthomesensor")
                var parts = key.Split(':');
                if (parts.Length > 0) type = parts[0];
            }
            
            // ? FIX: If type is "sensor" but key is "bthomesensor:...", normalize it
            if (type == "sensor" && key.StartsWith("bthome", StringComparison.OrdinalIgnoreCase))
            {
                type = "bthomesensor";
            }

            string? name = null;
            // Check both "name" and "config.name"
            if (comp.TryGetProperty("name", out var n))
            {
                name = n.GetString();
            }
            else if (comp.TryGetProperty("config", out var cfg) && cfg.TryGetProperty("name", out var cfgName))
            {
                name = cfgName.GetString();
            }
            
            // Extract sensor value from status for bthomesensor components
            double? sensorValue = null;
            if (type == "bthomesensor" && comp.TryGetProperty("status", out var status))
            {
                if (status.TryGetProperty("value", out var val))
                {
                    if (val.ValueKind == JsonValueKind.Number)
                    {
                        sensorValue = val.GetDouble();
                    }
                    else if (val.ValueKind == JsonValueKind.True)
                    {
                        sensorValue = 1.0;
                    }
                    else if (val.ValueKind == JsonValueKind.False)
                    {
                        sensorValue = 0.0;
                    }
                }
            }
            
            // Extract obj_id to determine sensor type (Temperature, Humidity, Battery)
            int? objId = null;
            if (comp.TryGetProperty("config", out var config) && config.TryGetProperty("obj_id", out var objIdProp))
            {
                objId = objIdProp.GetInt32();
            }
            else
            {
            }
                
            result.Add(new ShellyComponent { Key = key, Type = type, Name = name, SensorValue = sensorValue, ObjectId = objId });
        }

        // ? NEW: Fetch BTHomeSensor status
        private static async Task<List<SensorItem>> GetBTHomeSensorStatus(string ipAddress, int id)
        {
            var result = new List<SensorItem>();
            try
            {
                // ? FIX: Generate fresh timestamp for each attempt to prevent caching
                long timestamp = DateTime.Now.Ticks;
                
                // Try multiple API endpoints (different Shelly firmware versions use different names)
                string[] endpoints = [
                    $"{ipAddress}rpc/BTHome.GetStatus?id={id}&t={timestamp}", // ? FIX: Add generic BTHome endpoint
                    $"{ipAddress}rpc/BTHomeSensor.GetStatus?id={id}&t={timestamp}",
                    $"{ipAddress}rpc/BtHomeDevice.GetStatus?id={id}&t={timestamp}",
                    $"{ipAddress}rpc/BThomeDevice.GetStatus?id={id}&t={timestamp}"
                ];
                
                string? response = null;
                string? workingUrl = null;
                
                foreach (var url in endpoints)
                {
                    try
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                        
                        // ? FIX: Create request with explicit no-cache headers
                        using var request = new HttpRequestMessage(HttpMethod.Get, url);
                        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
                        {
                            NoCache = true,
                            NoStore = true,
                            MaxAge = TimeSpan.Zero
                        };
                        request.Headers.Pragma.Add(new System.Net.Http.Headers.NameValueHeaderValue("no-cache"));
                        
                        using var httpResponse = await _sharedHttpClient.SendAsync(request, cts.Token);
                        httpResponse.EnsureSuccessStatusCode();
                        response = await httpResponse.Content.ReadAsStringAsync();
                        
                        workingUrl = url;
                        break;
                    }
                    catch (TaskCanceledException)
                    {
                    }
                    catch (HttpRequestException)
                    {
                    }
                }
                
                if (response == null)
                {
                    return result;
                }
                
                
                using var doc = JsonDocument.Parse(response);
                var root = doc.RootElement; 
                
                // List all properties for debugging
                foreach (var prop in root.EnumerateObject())
                {
                }

                // Check if there's a nested "value" object
                if (root.TryGetProperty("value", out var valObj) && valObj.ValueKind == JsonValueKind.Object)
                {
                    root = valObj;
                    
                    // List nested properties
                    foreach (var prop in root.EnumerateObject())
                    {
                    }
                }

                // ? FIX: Use the component ID directly - each BTHome sensor has a unique ID in the API
                // The 'id' parameter is already the unique component ID (200, 201, 202, etc.)
                // We use this ID for all sensors from this component
                
                // Temperature
                {
                    string compTempUnit = UnitsService.GetTempUnit();
                    double? compTemp = null;
                    if (UnitsService.IsImperial && root.TryGetProperty("tF", out var tF2) && tF2.ValueKind == JsonValueKind.Number)
                        compTemp = tF2.GetDouble();
                    else if (root.TryGetProperty("tC", out var tC2) && tC2.ValueKind == JsonValueKind.Number)
                    {
                        compTemp = tC2.GetDouble();
                        if (UnitsService.IsImperial) compTemp = UnitsService.CelsiusToFahrenheit(compTemp.Value);
                    }
                    else if (root.TryGetProperty("temperature", out var tVal) && tVal.ValueKind == JsonValueKind.Number)
                    {
                        compTemp = tVal.GetDouble();
                        if (UnitsService.IsImperial) compTemp = UnitsService.CelsiusToFahrenheit(compTemp.Value);
                    }
                    if (compTemp.HasValue)
                        result.Add(new SensorItem { Id = id, Type = "Temperature", Value = compTemp.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), Unit = compTempUnit });
                }

                // Humidity
                if (root.TryGetProperty("humidity", out var hVal) && hVal.ValueKind == JsonValueKind.Number)
                {
                    result.Add(new SensorItem { Id = id, Type = "Humidity", Value = hVal.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = "%" });
                }
                else if (root.TryGetProperty("rh", out var rh) && rh.ValueKind == JsonValueKind.Number)
                {
                    result.Add(new SensorItem { Id = id, Type = "Humidity", Value = rh.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = "%" });
                }

                // Illuminance
                if (root.TryGetProperty("illuminance", out var iVal) && iVal.ValueKind == JsonValueKind.Number)
                {
                    result.Add(new SensorItem { Id = id, Type = "Illuminance", Value = iVal.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = " lx" });
                }
                else if (root.TryGetProperty("lux", out var lux) && lux.ValueKind == JsonValueKind.Number)
                {
                    result.Add(new SensorItem { Id = id, Type = "Illuminance", Value = lux.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = " lx" });
                }

                // Battery
                if (root.TryGetProperty("battery", out var bVal) && bVal.ValueKind == JsonValueKind.Number)
                {
                    result.Add(new SensorItem { Id = id, Type = "Battery", Value = bVal.GetDouble().ToString("F0", System.Globalization.CultureInfo.InvariantCulture), Unit = "%" });
                }
                
                // Voltmeter
                if (root.TryGetProperty("voltmeter", out var vVal) && vVal.ValueKind == JsonValueKind.Number)
                {
                    result.Add(new SensorItem { Id = id, Type = "Voltmeter", Value = vVal.GetDouble().ToString("F2", System.Globalization.CultureInfo.InvariantCulture), Unit = " V" });
                }

                // Motion
                if (root.TryGetProperty("motion", out var mVal))
                {
                    double motionNum = (mVal.ValueKind == JsonValueKind.True || (mVal.ValueKind == JsonValueKind.Number && mVal.GetDouble() > 0)) ? 1.0 : 0.0;
                    string mStr = motionNum.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
                    result.Add(new SensorItem { Id = id, Type = "Motion", Value = mStr, Unit = "" });
                }

                // Generic Value (fallback)
                if (root.TryGetProperty("value", out var valProp))
                {
                    if (valProp.ValueKind == JsonValueKind.Number)
                    {
                         double numValue = valProp.GetDouble();
                         string formattedValue;
                         if (numValue == 0.0 || numValue == 1.0)
                         {
                             formattedValue = numValue.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
                         }
                         else
                         {
                             formattedValue = numValue.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
                         }
                         
                         result.Add(new SensorItem { Id = id, Type = "Value", Value = formattedValue, Unit = "" });
                    }
                    else if (valProp.ValueKind == JsonValueKind.True || valProp.ValueKind == JsonValueKind.False)
                    {
                         string boolStr = valProp.GetBoolean() ? "1" : "0";
                         result.Add(new SensorItem { Id = id, Type = "Value", Value = boolStr, Unit = "" });
                    }
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return result;
        }
    }

    public class ShellyComponent
    {
        public string Key { get; set; } = "";
        public string Type { get; set; } = "";
        public string? Name { get; set; }
        public double? SensorValue { get; set; }  // Value from status (for bthomesensor)
        public int? ObjectId { get; set; }        // obj_id from config (BTHome sensor type)
        
        // BTHome object IDs (from BTHome v2 specification)
        // See: https://bthome.io/format/
        // NOTE: Shelly BLU H&T uses non-standard obj_ids!
        public string GetSensorType()
        {
            if (ObjectId == null) return "Unknown";
            
            // SPECIAL CASE: Shelly BLU H&T sensor uses different obj_ids than BTHome spec
            // Based on observed behavior:
            // - 0x45 (69) = Temperature (NOT Rotation as per BTHome spec!)
            // - 0x2E (46) = Humidity (2 decimals) - this matches BTHome spec
            // - 0x01 (1) = Battery - matches BTHome spec
            
            // Check for Shelly BLU H&T specific IDs first
            if (ObjectId == 0x45) // Shelly uses this for Temperature!
            {
                // Verify by value range (-40 to 85?C is reasonable for temperature)
                if (SensorValue.HasValue && SensorValue.Value >= -40 && SensorValue.Value <= 85)
                    return "Temperature";
            }
            
            // ? FIX: Shelly BT Motion Sensor bug - sends 0x21 (Window) instead of 0x15 (Motion)!
            // Detection: ObjectId 0x21 with binary value (0/1) and name contains "Motion" or key is from ID 205+
            if (ObjectId == 0x21)
            {
                // Check if sensor name indicates motion detection
                bool isMotionByName = DeviceTypeClassifier.Matches(Name, DeviceTypeClassifier.MotionKeywords);
                
                // Check if ID range suggests BT Motion sensor (usually 205+)
                int id = GetIdFromKey(Key);
                bool isMotionById = (id >= 205 && id <= 210);
                
                // Check if value is binary (0 or 1) which is typical for motion, not analog like some window sensors
                bool isBinaryValue = !SensorValue.HasValue || SensorValue.Value == 0.0 || SensorValue.Value == 1.0;
                
                if (isMotionByName || (isMotionById && isBinaryValue))
                {
                    return "Motion";
                }
                
                // Otherwise, it's really a Window sensor
                return "Window";
            }
            
            // Standard BTHome v2 Object IDs
            // Reference: https://bthome.io/format/
            return ObjectId switch
            {
                0x01 => "Battery",           // Battery %
                0x02 => "Temperature",       // Temperature ?C (0.01 factor)
                0x03 => "Humidity",          // Humidity % (0.01 factor)
                0x04 => "Pressure",          // Pressure hPa
                0x05 => "Illuminance",       // Illuminance lux
                0x06 => "Mass",              // Mass kg
                0x07 => "Mass",              // Mass lb
                0x08 => "Dewpoint",          // Dewpoint ?C
                0x09 => "Count",             // Count
                0x0A => "Energy",            // Energy kWh
                0x0B => "Power",             // Power W
                0x0C => "Voltage",           // Voltage V
                0x0D => "PM2.5",             // PM2.5 ?g/m?
                0x0E => "PM10",              // PM10 ?g/m?
                0x0F => "CO2",               // CO2 ppm
                0x10 => "VOC",               // VOC
                0x11 => "Moisture",          // Moisture %
                0x12 => "Battery",           // Battery (binary)
                0x15 => "Motion",            // Motion (binary)
                0x16 => "Opening",           // Opening (binary)
                0x17 => "CO",                // CO (binary)
                // ? FIX: Shelly BLU D/W sends both 0x1A and 0x2D for the same opening sensor
                0x1A => "DoorWindow",        // Door (binary) - Shelly BLU D/W
                0x1B => "Garage",            // Garage door (binary)
                // 0x21 handled above with special Motion detection
                0x2D => "DoorWindow",        // Window (binary) - Shelly BLU D/W (same sensor)
                0x2E => "Humidity",          // Humidity (2 decimals) - Shelly BLU H&T uses this
                0x3A => "Button",            // Button event
                0x3C => "Dimmer",            // Dimmer
                0x3F => "Rotation",          // Rotation angle
                // 0x45 handled above as special case (Temperature for Shelly BLU H&T)
                0x46 => "Humidity",          // Humidity (2 decimals, alternate)
                0x52 => "Tilt",              // Tilt angle
                _ => GuessTypeByIdAndValue() ?? $"Unknown({ObjectId})"
            };
        }
        
        // Heuristic: Guess sensor type by ID pattern (Shelly BLU H&T convention)
        private string? GuessTypeByIdAndValue()
        {
            if (ObjectId == null) return null;
            
            // Shelly BLU sensors typically use IDs 200, 201, 202
            // Try to guess based on ID and value range
            int id = GetIdFromKey(Key);
            
            if (id >= 200 && id <= 202)
            {
                // Standard Shelly BLU H&T pattern:
                // 200 = Temperature, 201 = Humidity, 202 = Battery
                return (id - 200) switch
                {
                    0 => "Temperature",  // 200
                    1 => "Humidity",     // 201
                    2 => "Battery",      // 202
                    _ => null
                };
            }
            
            // ? FIX: Check for binary values first (0 or 1) - likely Motion, Door, etc.
            // Don't misclassify as Humidity/Battery just because value is 0-100
            if (SensorValue.HasValue)
            {
                double val = SensorValue.Value;
                
                // Binary value (0 or 1) = likely a binary sensor type
                if (val == 0.0 || val == 1.0)
                {
                    // Check name for hints
                    if (DeviceTypeClassifier.Matches(Name, DeviceTypeClassifier.MotionKeywords))
                        return "Motion";
                    // ? FIX: Use "DoorWindow" for both Door and Window sensors
                    if (DeviceTypeClassifier.Matches(Name, DeviceTypeClassifier.DoorWindowKeywords))
                        return "DoorWindow";
                    // Default binary sensor for IDs >= 205
                    if (id >= 205) return "Motion";
                    return null; // Don't guess for other binary values
                }
                
                // Temperature typically -40 to 85?C
                if (val >= -40 && val <= 85) return "Temperature";
                // Humidity/Battery typically 0-100% (but NOT for binary 0/1 which is handled above)
                if (val > 1 && val <= 100) return "Humidity"; // Note: val > 1 to exclude binary
            }
            
            
            return null;
        }
        
        private static int GetIdFromKey(string key)
        {
            try
            {
                var parts = key.Split(':');
                if (parts.Length > 1 && int.TryParse(parts[1], out int id))
                    return id;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return 0;
        }
        
        public string GetSensorUnit()
        {
            if (ObjectId == null) return "";
            
            // SPECIAL CASE: Shelly BLU H&T uses 0x45 for Temperature (not Rotation!)
            if (ObjectId == 0x45)
            {
                if (SensorValue.HasValue && SensorValue.Value >= -40 && SensorValue.Value <= 85)
                    return SensorTypes.GetCanonicalUnit(SensorTypes.Temperature);  // SensorValue is the raw °C reading
            }
            
            // ? FIX: Binary sensor types should never have a unit
            // Check if this is detected as a binary sensor
            string sensorType = GetSensorType();
            if (sensorType is "Motion" or "Presence" or "Opening" or "Door" or "Window" or "DoorWindow" or "Flood" or "Smoke")
            {
                return ""; // Binary sensors have no unit
            }
            
            return ObjectId switch
            {
                0x01 => "%",      // Battery
                0x02 => SensorTypes.GetCanonicalUnit(SensorTypes.Temperature), // Temperature (raw °C)
                0x03 => "%",      // Humidity
                0x04 => " hPa",   // Pressure
                0x05 => " lx",    // Illuminance
                0x0B => " W",     // Power
                0x0C => " V",     // Voltage
                0x0D => " ?g/m?", // PM2.5
                0x0E => " ?g/m?", // PM10
                0x0F => " ppm",   // CO2
                0x11 => "%",      // Moisture
                // Note: 0x2D is now DoorWindow (no unit), not Humidity
                0x2E => "%",      // Moisture/Humidity (2 decimals)
                _ => ""
            };
        }
    }
}
