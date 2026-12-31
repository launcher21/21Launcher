namespace Launcher21.Models.Devices
{
    // ? FIX: Updated tab order - Overview first, then Lights, Switches, Climate, Sensors
    public enum DevicesView { Overview, Lights, Switches, Climate, Sensors }
    public enum DeviceCategory { None, Light, Switch, Sensor, Climate } // Added Climate

    // ? NEW: Enum for discovery targets
    public enum DiscoveryTarget { All, WLED, Shelly, PhilipsHue, Govee, Matter, Wiz, Solarman }

    // ? NEW: Enum for device groups (language-independent)
    public enum DeviceGroup
    {
        None,
        LivingRoom,
        Kitchen,
        DiningRoom,      // ? NEW: Esszimmer (after Kitchen)
        Bedroom,
        Bathroom,
        Bath,
        Toilet,
        Hallway,
        Stairway,
        Office,
        Workroom,
        Childroom,
        Guestroom,
        Basement,
        Laundry,
        Heating,
        Storage,
        Workshop,
        Outdoor,
        Terrace,
        Garden,
        Conservatory,    // ? NEW: Wintergarten (after Garden)
        Garage,
        Carport,
        GardenHouse,
        Car,
        Van,
        Camper,
        RV,
        Caravan,
        Vehicle,
        System,
        Technology,
        Security,
        Climate,
        Water,
        Gas,
        Electricity,
        Battery,
        Solar,
        Light,
        Indoor,
        Outside,
        Other
    }

    // ? NEW: Device source type (where was it discovered from?)
    public enum DeviceSourceType
    {
        Unknown,
        WLED,
        Shelly,
        ShellyBluetooth,  // BT sensors connected via Shelly gateway
        PhilipsHue,       // Philips Hue lights and sensors
        Govee,            // Govee lights via LAN API
        GoveeBle,         // Govee lights via Bluetooth LE (experimental)
        Matter,           // Matter devices via own controller (IP)
        HomeAssistant,    // Home Assistant entities (SourceId = entity_id, SourceConnectionId = HA instance)
        Wiz,              // WiZ lights via local UDP API
        ShellyCloud,      // Shelly Cloud Control API (SourceId = deviceId/component:channel, SourceConnectionId = cloud server)
        GoveeCloud,       // Govee Open API (SourceId = sku|device)
        SwitchBot,        // SwitchBot API v1.1 (SourceId = deviceId|deviceType)
        Tado,             // tado° cloud (SourceId = zoneId|zoneType)
        Solarman          // Solarman WiFi logger of PV inverters, local V5 protocol (SourceId = logger serial)
    }

    // ? UNIFIED: Single model for all discovered devices (WLED + Shelly)
    public sealed class DiscoveredDevice
    {
        public DiscoveredDevice(
            string networkName, 
            string networkAddress, 
            string macAddress,
            DeviceSourceType sourceType,
            string? deviceName = null,
            string? deviceType = null,
            int generation = 1,
            int numOutputs = 1,
            string? wifiSSID = null,
            string? connectedViaDeviceId = null)
        {
            NetworkName = networkName;
            NetworkAddress = networkAddress;
            MACAddress = macAddress;
            SourceType = sourceType;
            DeviceName = deviceName ?? networkName;
            DeviceType = deviceType ?? string.Empty;
            WifiSSID = wifiSSID;
            if (sourceType is DeviceSourceType.Shelly or DeviceSourceType.ShellyBluetooth)
            {
                ShellyGeneration = generation;
                ShellyNumOutputs = numOutputs;
            }
            ConnectedViaDeviceId = connectedViaDeviceId;
        }

        public string NetworkName { get; set; }
        public string NetworkAddress { get; set; }
        public string MACAddress { get; set; }
        public DeviceSourceType SourceType { get; set; }
        public string DeviceName { get; set; }

        // Model/type string as reported by the source (e.g. "SHPLG-S", Hue archetype, HA domain)
        public string DeviceType { get; set; }

        public string? WifiSSID { get; set; }

        // Source-native identity (Hue light resource ID, HA entity_id, ...)
        public string? SourceId { get; set; }

        // Source-specific attributes without dedicated properties. Keys: see SourceMetadataKeys.
        public Dictionary<string, string> SourceMetadata { get; } = [];

        public int ShellyGeneration
        {
            get => SourceMetadata.GetInt(SourceMetadataKeys.ShellyGeneration, 0);
            set => SourceMetadata.SetInt(SourceMetadataKeys.ShellyGeneration, value, 0);
        }

        public int ShellyNumOutputs
        {
            get => SourceMetadata.GetInt(SourceMetadataKeys.ShellyNumOutputs, 1);
            set => SourceMetadata.SetInt(SourceMetadataKeys.ShellyNumOutputs, value, 1);
        }

        // Gateway/parent device this device is reached through (Shelly BT gateway, HA via_device, ...)
        public string? ConnectedViaDeviceId
        {
            get => SourceMetadata.GetValue(SourceMetadataKeys.ConnectedVia);
            set => SourceMetadata.SetValue(SourceMetadataKeys.ConnectedVia, value);
        }
    }

    public static class SourceMetadataKeys
    {
        public const string ConnectedVia = "connectedVia";
        public const string SourceArea = "area";
        public const string EffectList = "effects";
        public const string ShellyModelType = "shelly.model";
        public const string ShellyGeneration = "shelly.gen";
        public const string ShellyNumOutputs = "shelly.outputs";
        public const string Manufacturer = "manufacturer";
        public const string AlsoConnectedVia = "alsoConnectedVia";
        public const string ShellyCloudName = "shellycloud.name";
        public const string ShellyCloudId = "shellycloud.id";
        /// <summary>Kind of cover (garage, gate, door, awning, blind, shutter, ...), provider-neutral.</summary>
        public const string CoverClass = "cover.class";

        /// <summary>Covers that are only open or closed (no meaningful position): garage doors, gates, doors.</summary>
        public static bool IsGateCover(DeviceItem device) =>
            device.Type == DeviceType.Cover && device.SourceMetadata.GetValue(CoverClass) is "garage" or "gate" or "door";
    }

    public static class SourceMetadataExtensions
    {
        public static string? GetValue(this Dictionary<string, string> metadata, string key) =>
            metadata.TryGetValue(key, out var value) ? value : null;

        public static void SetValue(this Dictionary<string, string> metadata, string key, string? value)
        {
            if (string.IsNullOrEmpty(value)) metadata.Remove(key);
            else metadata[key] = value;
        }

        public static int GetInt(this Dictionary<string, string> metadata, string key, int defaultValue) =>
            int.TryParse(metadata.GetValue(key), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : defaultValue;

        public static void SetInt(this Dictionary<string, string> metadata, string key, int value, int defaultValue) =>
            metadata.SetValue(key, value == defaultValue ? null : value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public sealed class DeviceStatus
    {
        public bool IsOn { get; set; }
        public byte Brightness { get; set; }
        public string? Name { get; set; }
        public string? SensorValue { get; set; }
        // ? NEW: Color information (for Philips Hue and RGB lights)
        public Android.Graphics.Color? Color { get; set; }
        // ? NEW: TRV Target Temperature
        public float TargetTemperature { get; set; } = 20f;
        // ? NEW: Structured sensor data
        public List<SensorItem> Sensors { get; set; } = new();
        // Philips Hue: reachable flag (true = bulb is reachable via Zigbee, false = offline at wall)
        // Defaults to true so Shelly/WLED devices are unaffected.
        public bool IsReachable { get; set; } = true;
        // Philips Hue CT lights: color temperature in Mireds (153-500), null = not applicable
        public int? ColorTemperature { get; set; }
        // Philips Hue: true if the API response contained xy color coordinates (= light is truly RGB-capable)
        public bool HasColorXY { get; set; }
        public bool HasColorTemperatureCapability { get; set; }
        // Shelly roller/cover channels: channel index -> opening position in percent (0 = closed, 100 = open)
        public Dictionary<int, int> CoverPositions { get; set; } = new();
    }

    /// <summary>
    /// ? NEW: Represents a pending command for battery-powered devices (TRV, etc.)
    /// Commands are queued and sent when the device wakes up.
    /// </summary>
    public sealed class PendingCommand
    {
        public string DeviceId { get; set; } = string.Empty;
        public CommandType Type { get; set; }
        public float TargetTemperature { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public int RetryCount { get; set; } = 0;
        public const int MaxRetries = 10;
        public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);
        
        public bool IsExpired => DateTime.UtcNow - CreatedAt > Timeout;
        public bool ShouldRetry => RetryCount < MaxRetries && !IsExpired;
    }

    /// <summary>
    /// ? NEW: Types of pending commands
    /// </summary>
    public enum CommandType
    {
        SetTargetTemperature
    }

    /// <summary>
    /// ? NEW: Status of command delivery
    /// </summary>
    public enum CommandStatus
    {
        Pending,    // Command queued, not yet sent
        Sent,       // Command sent successfully
        Failed      // Command failed after max retries or timeout
    }

    /// <summary>
    /// Analog input value type for InputAnalog sensors
    /// </summary>
    public enum AnalogInputType
    {
        Voltage0to5V,           // Raw 0-5V display
        Voltage0to15V,          // Raw 0-15V display  
        Voltage0to30V,          // Raw 0-30V display
        Voltage0to5VPercent,    // 0-5V as 0-100%
        Voltage0to15VPercent,   // 0-15V as 0-100%
        Voltage0to30VPercent,   // 0-30V as 0-100%
        OnOff,                  // On/Off based on threshold
        Battery12V,             // 12V battery monitoring (0-15V range, warning defaults 11.5–14.8V)
        Battery24V              // 24V battery monitoring (0-30V range, warning defaults 23.0–29.5V)
    }

    /// <summary>
    /// Warning level for sensor warnings
    /// </summary>
    public enum SensorWarningLevel
    {
        None,      // No notification
        Warning,   // Orange warning indicator
        Alert      // Red alert indicator
    }

    public sealed class SensorItem
    {
        /// <summary>
        /// Threshold voltage for On/Off detection in AnalogInputType.OnOff mode
        /// </summary>
        public const float AnalogOnOffThresholdVoltage = 1.5f;

        public int Id { get; set; }
        public string Type { get; set; } = string.Empty;
        public string Value
        {
            get => _value;
            set { _value = value; IsUnknown = false; }
        }
        private string _value = string.Empty;

        /// <summary>Restored value that has not been confirmed by its source in this session (runtime only).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsUnknown { get; set; }

        /// <summary>Time (UTC) the source last received this value, if reported (runtime only).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public DateTime? LastUpdated { get; set; }

        public string Unit { get; set; } = string.Empty;
        public string? UserName { get; set; }
        /// <summary>Name reported by the device source (e.g. HA entity name); used when no UserName is set.</summary>
        public string? SourceName { get; set; }
        public SensorDefaultName DefaultName { get; set; }

        /// <summary>Time of the last inactive-to-active transition (binary sensors only).</summary>
        public DateTime? LastTriggered { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public bool? LastActiveState { get; set; }

        /// <summary>Raw numeric value in the canonical unit; null if unknown or not numeric.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public double? NumericValue => IsUnknown ? null : SensorTypes.ParseNumeric(Value);

        // ? NEW: Default sensor flag - only one sensor per device should be true
        public bool IsDefaultSensor { get; set; } = false;
        
        // Warning configuration for numeric sensors (temperatures always in °C, see SensorThresholdUnits)
        public float? WarningMinValue { get; set; }
        public float? WarningMaxValue { get; set; }
        
        // ? NEW: Warning configuration for binary sensors (which state triggers warning: "0", "1", or null for none)
        public string? WarningOnState { get; set; }

        // ? NEW: Warning level (None = disabled, Warning = orange, Alert = red)
        public SensorWarningLevel WarningLevel { get; set; } = SensorWarningLevel.Warning;

        // ? NEW: Analog input type configuration (only for InputAnalog sensors)
        public AnalogInputType AnalogType { get; set; } = AnalogInputType.Voltage0to5V;

        // ? NEW: Device-calculated percentage from Shelly voltmeter API (xpercent field)
        // Transient - not persisted, refreshed on every API/WebSocket update
        [System.Text.Json.Serialization.JsonIgnore]
        public float? XPercent { get; set; }
        
        /// <summary>
        /// Checks if the current sensor value triggers a warning condition
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsWarningActive
        {
            get
            {
                // If warning level is None, warnings are disabled; unconfirmed restored values never warn
                if (WarningLevel == SensorWarningLevel.None || IsUnknown) return false;

                // Binary sensor warning check
                if (!string.IsNullOrEmpty(WarningOnState))
                {
                    return Value == WarningOnState;
                }

                // Numeric sensor warning check
                if (NumericValue is double rawValue)
                {
                    float numValue = SensorThresholdUnits.ToThresholdUnit(rawValue, Type, Unit);
                    // For InputAnalog sensors with voltage-based AnalogTypes, convert percentage to voltage
                    // because the user enters warning thresholds in voltage but Value is a percentage (0-100)
                    float compareValue = numValue;
                    if (Type == SensorTypes.InputAnalog && AnalogType is not (AnalogInputType.Voltage0to5VPercent 
                        or AnalogInputType.Voltage0to15VPercent
                        or AnalogInputType.OnOff))
                    {
                        var effectiveType = AnalogType;
                        if (effectiveType == AnalogInputType.Voltage0to5V) effectiveType = AnalogInputType.Voltage0to15V;
                        float maxV = effectiveType is AnalogInputType.Voltage0to30V or AnalogInputType.Battery24V ? 30f : 15f;
                        compareValue = numValue / 100f * maxV;
                    }

                    // Use explicit thresholds, or fall back to AnalogType-specific defaults (Battery12V/24V),
                    // then to sensor-type defaults (Temperature 5/35, Humidity 30/70, etc.)
                    float? effectiveMin = WarningMinValue 
                        ?? SensorWarningDefaults.GetDefaultMinValueForAnalogType(AnalogType)
                        ?? SensorWarningDefaults.GetDefaultMinValue(Type);
                    float? effectiveMax = WarningMaxValue 
                        ?? SensorWarningDefaults.GetDefaultMaxValueForAnalogType(AnalogType)
                        ?? SensorWarningDefaults.GetDefaultMaxValue(Type);

                    if (effectiveMin.HasValue && compareValue < effectiveMin.Value)
                        return true;

                    // Battery sensors only warn downward (battery getting empty), not upward
                    bool isBatteryType = Type == "Battery"
                        || AnalogType is AnalogInputType.Battery12V or AnalogInputType.Battery24V;
                    if (!isBatteryType && effectiveMax.HasValue && compareValue > effectiveMax.Value)
                        return true;
                }

                return false;
            }
        }

        /// <summary>
        /// Pre-warning for Alert-level sensors: value within 10% of the Min..Max span of a threshold
        /// (10% of the threshold itself when only one bound exists). Warning-level sensors warn exactly at the threshold.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsToCheckActive
        {
            get
            {
                if (WarningLevel != SensorWarningLevel.Alert || IsUnknown) return false;

                // Binary sensors have no pre-warning state
                if (!string.IsNullOrEmpty(WarningOnState))
                    return false;

                // Already in warning - no need for pre-warning
                if (IsWarningActive)
                    return false;

                if (float.TryParse(Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float numValue))
                {
                    // Same unit and InputAnalog conversion as IsWarningActive
                    numValue = SensorThresholdUnits.ToThresholdUnit(numValue, Type, Unit);
                    float compareValue = numValue;
                    if (Type == "InputAnalog" && AnalogType is not (AnalogInputType.Voltage0to5VPercent
                        or AnalogInputType.Voltage0to15VPercent or AnalogInputType.Voltage0to30VPercent
                        or AnalogInputType.OnOff))
                    {
                        var effectiveType = AnalogType;
                        if (effectiveType == AnalogInputType.Voltage0to5V) effectiveType = AnalogInputType.Voltage0to15V;
                        float maxV = effectiveType is AnalogInputType.Voltage0to30V or AnalogInputType.Battery24V ? 30f : 15f;
                        compareValue = numValue / 100f * maxV;
                    }

                    float? effectiveMin = WarningMinValue 
                        ?? SensorWarningDefaults.GetDefaultMinValueForAnalogType(AnalogType)
                        ?? SensorWarningDefaults.GetDefaultMinValue(Type);
                    float? effectiveMax = WarningMaxValue 
                        ?? SensorWarningDefaults.GetDefaultMaxValueForAnalogType(AnalogType)
                        ?? SensorWarningDefaults.GetDefaultMaxValue(Type);

                    // Battery sensors only warn downward (battery getting empty), not upward
                    bool isBatteryType = Type == "Battery"
                        || AnalogType is AnalogInputType.Battery12V or AnalogInputType.Battery24V;
                    float? span = effectiveMin.HasValue && effectiveMax.HasValue && effectiveMax.Value > effectiveMin.Value
                        ? effectiveMax.Value - effectiveMin.Value
                        : null;

                    if (effectiveMin.HasValue)
                    {
                        float buffer = (span ?? Math.Abs(effectiveMin.Value)) * AppStyle.ToCheckProximityFactor;
                        if (compareValue < effectiveMin.Value + buffer)
                            return true;
                    }

                    if (!isBatteryType && effectiveMax.HasValue)
                    {
                        float buffer = (span ?? Math.Abs(effectiveMax.Value)) * AppStyle.ToCheckProximityFactor;
                        if (compareValue > effectiveMax.Value - buffer)
                            return true;
                    }
                }

                return false;
            }
        }

        /// <summary>
        /// Gets the converted/formatted value for InputAnalog and Voltage sensors based on AnalogType.
        /// InputAnalog: Value is percentage (0-100) from Shelly input: component ? convert to voltage for V modes.
        /// Voltage/Voltmeter: Value is actual voltage (V) from Shelly voltmeter: component ? convert to % for % modes.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string ConvertedAnalogValue
        {
            get
            {
                if (Type is not ("InputAnalog" or "Voltage" or "Voltmeter") || !float.TryParse(Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float rawValue))
                {
                    return string.IsNullOrWhiteSpace(Value) ? string.Empty : $"{Value}{Unit}";
                }

                // Migrate
                var effectiveType = AnalogType;
                if (effectiveType == AnalogInputType.Voltage0to5V)
                    effectiveType = AnalogInputType.Voltage0to15V;
                else if (effectiveType == AnalogInputType.Voltage0to5VPercent)
                    effectiveType = AnalogInputType.Voltage0to15VPercent;

                // Determine max voltage for the selected range
                float maxV = effectiveType is AnalogInputType.Voltage0to30V or AnalogInputType.Voltage0to30VPercent or AnalogInputType.Battery24V ? 30f : 15f;

                if (Type == "InputAnalog")
                {
                    // rawValue is percentage (0-100) from Shelly input: component
                    return effectiveType switch
                    {
                        AnalogInputType.Battery12V or AnalogInputType.Battery24V =>
                            FormatBatteryPercent(rawValue / 100f * maxV, effectiveType),
                        AnalogInputType.Voltage0to15V or AnalogInputType.Voltage0to30V =>
                            $"{(rawValue / 100f * maxV):F2} V",
                        AnalogInputType.Voltage0to15VPercent or AnalogInputType.Voltage0to30VPercent =>
                            $"{rawValue:F1}%",
                        AnalogInputType.OnOff =>
                            (rawValue / 100f * maxV) >= AnalogOnOffThresholdVoltage
                                ? DataPoolDevices.GetLocalizedSensorValueByType("Switch", "1")
                                : DataPoolDevices.GetLocalizedSensorValueByType("Switch", "0"),
                        _ => $"{rawValue:F1}%"
                    };
                }
                else
                {
                    // rawValue is actual voltage (V) from Shelly voltmeter: component
                    return effectiveType switch
                    {
                        AnalogInputType.Battery12V or AnalogInputType.Battery24V =>
                            FormatBatteryPercent(rawValue, effectiveType),
                        AnalogInputType.Voltage0to15V or AnalogInputType.Voltage0to30V =>
                            $"{rawValue:F2} V",
                        AnalogInputType.Voltage0to15VPercent or AnalogInputType.Voltage0to30VPercent =>
                            XPercent.HasValue ? $"{XPercent.Value:F1}%" : $"{(rawValue / maxV * 100f):F1}%",
                        AnalogInputType.OnOff =>
                            rawValue >= AnalogOnOffThresholdVoltage
                                ? DataPoolDevices.GetLocalizedSensorValueByType("Switch", "1")
                                : DataPoolDevices.GetLocalizedSensorValueByType("Switch", "0"),
                        _ => $"{rawValue:F2} V"
                    };
                }
            }
        }
        
        /// <summary>
        /// Gets the voltage display string for Battery12V/24V sensors.
        /// Used on badges when the main tile already shows the percentage.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string? BatteryVoltageDisplay
        {
            get
            {
                if (AnalogType is not (AnalogInputType.Battery12V or AnalogInputType.Battery24V))
                    return null;
                if (!float.TryParse(Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float rawValue))
                    return null;

                float maxV = AnalogType == AnalogInputType.Battery24V ? 30f : 15f;
                float voltage = Type == "InputAnalog" ? rawValue / 100f * maxV : rawValue;
                return $"{voltage:F2} V";
            }
        }

        /// <summary>
        /// Formats a battery voltage as percentage using the user's WarningMin (0%) and WarningMax (100%) range.
        /// Falls back to AnalogType-specific defaults (e.g. 11.5V–14.8V for Battery12V).
        /// </summary>
        private string FormatBatteryPercent(float voltage, AnalogInputType analogType)
        {
            float minV = WarningMinValue ?? SensorWarningDefaults.GetDefaultMinValueForAnalogType(analogType) ?? 0f;
            float maxV = WarningMaxValue ?? SensorWarningDefaults.GetDefaultMaxValueForAnalogType(analogType) ?? voltage;
            float percent = (maxV > minV)
                ? Math.Clamp((voltage - minV) / (maxV - minV) * 100f, 0f, 100f)
                : 0f;
            return $"{percent:F0}%";
        }

        // ? FIX: For binary sensors
        public string FullValue
        {
            get
            {
                if (IsUnknown)
                    return Android.App.Application.Context.GetString(Resource.String.SensorStateUnknownShort);

                // For InputAnalog/Voltage/Voltmeter with custom type, use converted value
                if (Type is "InputAnalog" or "Voltage" or "Voltmeter")
                {
                    return ConvertedAnalogValue;
                }
                
                // For binary sensors, return localized value (e.g., "Bewegung" instead of "1")
                if (IsBinarySensor)
                {
                    return LocalizedValue;
                }
                // For numeric sensors, return value + unit (e.g., "22.5\u00B0C"); no unit without a value
                if (string.IsNullOrWhiteSpace(Value)) return string.Empty;
                // Some update paths deliver values without unit (e.g. battery "100") - fall back to the type's unit
                string unit = string.IsNullOrEmpty(Unit) ? SensorTypes.GetCanonicalUnit(Type ?? string.Empty) : Unit;
                var (displayValue, displayUnit) = UnitsService.ToDisplay(Value, unit);
                return $"{displayValue}{displayUnit}";
            }
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public string DisplayValue => IsBinarySensor ? FullValue :
            RegionalNumericText.FormatSensorReading(FullValue, System.Globalization.CultureInfo.CurrentCulture);

        // ? NEW: Localized sensor value based on Type string
        public string LocalizedValue => DataPoolDevices.GetLocalizedSensorValueByType(Type, Value);

        // Display name: UserName if set, otherwise localized type without trailing numbers
        public string DisplayName => DataPoolDevices.GetSensorDisplayName(this);

        // ? NEW: Display settings
        public bool ShowAsTile { get; set; } = false;
        public bool ShowOnDeviceTile { get; set; } = true;
        public bool ExcludeFromStatusTile { get; set; } = false;

        // ? NEW: Category and Group persistence for virtual sensors
        public string DeviceCategory { get; set; } = "sensor"; // Default to sensor
        
        /// <summary>
        /// User-configurable display category that determines which tab the sensor tile appears on.
        /// Defaults to Category if not set. Stored separately for JSON persistence.
        /// </summary>
        public string? DisplayCategoryOverride { get; set; }
        
        [System.Text.Json.Serialization.JsonIgnore]
        public string DisplayCategory 
        { 
            get => string.IsNullOrEmpty(DisplayCategoryOverride) ? DeviceCategory : DisplayCategoryOverride;
            set => DisplayCategoryOverride = value;
        }
        
        public DeviceGroup DeviceGroup { get; set; } = DeviceGroup.None;

        /// <summary>Room of the sensor's own tile: null = same as the device, empty = no room.</summary>
        public string? TileGroupName { get; set; }

        // User-defined positions of the sensor's own tile; null = next to its device
        public int? TileSortPosition { get; set; }
        public int? TileFavoriteSortPosition { get; set; }
        public int? TileRoomSortPosition { get; set; }
        public int? TileRoomFavoriteSortPosition { get; set; }
        
        /// <summary>
        /// Checks if this sensor type is a binary sensor (on/off, open/closed, etc.)
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsBinarySensor => Type is "Motion" or "Presence" or "Opening" or "Door" or "Window" or "DoorWindow"
            or "Flood" or "Smoke" or "Tampering" or "Problem" or "Connectivity" or "Charging" or "InputDigital" or "Button" or "Switch" or "Relay" or "Plug";
    }

    /// <summary>Provider-neutral kind of an additional device function.</summary>
    public enum DeviceFunctionKind
    {
        Switch,
        Button,
        Number,
        Select,
        Value
    }

    /// <summary>Place of an additional function on the device tile. Left/Icon/Right hold at most one function.</summary>
    public enum DeviceFunctionSlot
    {
        Menu,
        Left,
        Icon,
        Right,
        None,
        Main
    }

    /// <summary>
    /// Additional function of a multi-function device (e.g. further switches/buttons of a HA device).
    /// Key is source specific (HA: entity id). Config/diagnostic functions are hidden by default.
    /// </summary>
    public sealed class DeviceFunctionItem
    {
        public string Key { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? UserName { get; set; }
        public DeviceFunctionKind Kind { get; set; }
        /// <summary>Device type the function would have as own tile.</summary>
        public DeviceType Type { get; set; } = DeviceType.Switch;
        public string State { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public double Min { get; set; }
        public double Max { get; set; } = 100;
        public double Step { get; set; } = 1;
        public List<string> Options { get; set; } = new();
        public bool IsConfig { get; set; }
        public DeviceFunctionSlot Slot { get; set; } = DeviceFunctionSlot.Right;
        /// <summary>Fixed tile action of the device (power/left/right/icon), null for source functions.</summary>
        public string? Builtin { get; set; }
        public bool ShowAsTile { get; set; }
        /// <summary>Function can serve as main function of the device.</summary>
        public bool CanBeMain { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string DisplayName => string.IsNullOrWhiteSpace(UserName) ? DeviceFunctionNames.Localize(Name) : UserName!;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsOn => State is not ("" or "off" or "closed" or "closing" or "unlocked" or "idle" or "paused" or "standby"
            or "docked" or "disarmed" or "unavailable" or "unknown");
    }

    /// <summary>
    /// Helper class for default sensor warning values (temperatures in °C)
    /// </summary>
    public static class SensorWarningDefaults
    {
        /// <summary>
        /// Gets the default minimum warning value for a sensor type
        /// </summary>
        public static float? GetDefaultMinValue(string sensorType)
        {
            return sensorType switch
            {
                "Battery" => 20f,           // Battery below 20%
                "Temperature" => 5f,        // Temperature below 5\u00B0C
                "Humidity" => 30f,          // Humidity below 30%
                _ => null
            };
        }

        /// <summary>
        /// Gets the default maximum warning value for a sensor type
        /// </summary>
        public static float? GetDefaultMaxValue(string sensorType)
        {
            return sensorType switch
            {
                "Temperature" => 35f,       // Temperature above 35\u00B0C
                "Humidity" => 70f,          // Humidity above 70%
                "Power" => 2500f,           // Power above 2500W
                // Energy is a cumulative counter (kWh): no sensible default threshold
                "CO2" => 1400f,             // CO2 above 1400 ppm
                "PM25" => 25f,              // PM2.5 above 25 µg/m³
                "PM10" => 50f,              // PM10 above 50 µg/m³
                _ => null
            };
        }

        /// <summary>
        /// Gets the default warning state for binary sensors (which state triggers warning)
        /// Returns "1" for active state warning, "0" for inactive, null for no default
        /// </summary>
        public static string? GetDefaultWarningState(string sensorType)
        {
            return sensorType switch
            {
                "Motion" => "1",            // Motion detected
                "Presence" => "1",          // Presence detected
                "Opening" => "1",           // Open state
                "Door" => "1",              // Door open
                "Window" => "1",            // Window open
                "DoorWindow" => "1",        // Door/Window open
                "Flood" => "1",             // Flood detected
                "Smoke" => "1",             // Smoke detected
                "Tampering" => "1",         // Tampering detected
                "Problem" => "1",           // Problem reported
                _ => null
            };
        }

        /// <summary>
        /// Gets default minimum warning value based on AnalogInputType (for battery presets)
        /// </summary>
        public static float? GetDefaultMinValueForAnalogType(AnalogInputType analogType)
        {
            return analogType switch
            {
                AnalogInputType.Battery12V => 11.5f,    // 12V battery critically low
                AnalogInputType.Battery24V => 23.0f,    // 24V battery critically low
                _ => null
            };
        }

        /// <summary>
        /// Gets default maximum warning value based on AnalogInputType (for battery presets)
        /// </summary>
        public static float? GetDefaultMaxValueForAnalogType(AnalogInputType analogType)
        {
            return analogType switch
            {
                AnalogInputType.Battery12V => 14.8f,    // 12V battery overcharging
                AnalogInputType.Battery24V => 29.5f,    // 24V battery overcharging
                _ => null
            };
        }

        /// <summary>
        /// Applies default warning values to a sensor if not already set
        /// </summary>
        /// <summary>
        /// Default maximum for the internal temperature of switching devices (plugs, relays, switches).
        /// These devices run warm by design; the generic 35 degC ambient limit does not apply.
        /// </summary>
        public const float SwitchingDeviceTempMax = 80f;

        public static bool IsSwitchingModel(string? modelCode)
            => !string.IsNullOrEmpty(modelCode)
               && DevicesShellyDiscovery.GetModelInfo(modelCode)?.Category is DeviceType.Plug or DeviceType.Switch or DeviceType.Relay;

        /// <summary>
        /// Devices whose temperature is a device/technical temperature (CPU, relay, router) rather than room climate.
        /// </summary>
        public static bool IsTechnicalDeviceType(DeviceType type)
            => type is DeviceType.Plug or DeviceType.Switch or DeviceType.Relay or DeviceType.Router or DeviceType.Gateway
               or DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT or DeviceType.LightRGB or DeviceType.LightRGBW
               or DeviceType.LightRGBCT or DeviceType.Dimmer or DeviceType.Bulb or DeviceType.Cover or DeviceType.Fan
               or DeviceType.EnergyMeter or DeviceType.PowerMeter or DeviceType.Lock or DeviceType.Valve or DeviceType.Vacuum or DeviceType.LawnMower
               or DeviceType.Wallbox or DeviceType.SolarInverter or DeviceType.BatteryStorage or DeviceType.Appliance;

        public static void ApplyDefaults(SensorItem sensor, bool isSwitchingDevice)
        {
            ApplyDefaults(sensor);
            if (isSwitchingDevice && sensor.Type == global::Launcher21.Models.Devices.SensorTypes.Temperature
                && (sensor.WarningMaxValue is null || sensor.WarningMaxValue == GetDefaultMaxValue("Temperature")))
            {
                sensor.WarningMaxValue = SwitchingDeviceTempMax;
            }
        }

        public static void ApplyDefaults(SensorItem sensor)
        {
            if (sensor.IsBinarySensor)
            {
                sensor.WarningOnState ??= GetDefaultWarningState(sensor.Type);
                // Flood, Smoke and Tampering default to Alert level
                if (sensor.Type is "Flood" or "Smoke" or "Tampering")
                    sensor.WarningLevel = SensorWarningLevel.Alert;
            }
            else
            {
                sensor.WarningMinValue ??= GetDefaultMinValue(sensor.Type);
                sensor.WarningMaxValue ??= GetDefaultMaxValue(sensor.Type);
            }
        }
    }

    // ? UNIFIED: Comprehensive device type enum (replaces ShellyDeviceType and ShellyDeviceCategory)
    // Used by both WLED and Shelly devices
    public enum DeviceType
    {
        Unknown,
        
        // Lights & Dimmers (WLED + Shelly)
        Light,              // Generic light
        LightWhite,         // White-only light (brightness only)
        LightCT,            // Color temperature light (brightness + cold/warm white, e.g. Hue Ambiance)
        LightRGB,           // RGB light (no white channel)
        LightRGBW,          // RGBW light (with white channel)
        Dimmer,             // Dimmable light/dimmer
        Bulb,               // Smart bulbs (Shelly Bulb, etc.)
        
        // Switches & Relays (Shelly)
        Switch,             // Basic relay/switch
        Relay,              // Relay (Shelly 1, 1PM, 2.5, 4Pro, etc.)
        Plug,               // Smart plugs/outlets
        
        // Energy Management (Shelly)
        EnergyMeter,        // Energy meters (EM, 3EM)
        PowerMeter,         // Power measurement
        VoltageSensor,      // Voltage sensors
        BatterySensor,      // Battery level sensors
        
        // Climate Sensors (Shelly)
        TemperatureSensor,  // Temperature sensors (H&T, BLU TH)
        HumiditySensor,     // Humidity sensors
        PressureSensor,     // Barometric pressure sensors
        TRV,                // Thermostat/radiator valve
        ValveSensor,        // Valve position sensor (TRV valve %)
        
        // Motion & Presence (Shelly)
        MotionSensor,       // Motion sensors (Motion, BLU Motion)
        PresenceSensor,     // Presence detection
        
        // Opening/Contact (Shelly)
        DoorWindowSensor,   // Door/Window sensors (Shelly BLU D/W, etc.)
        OpeningSensor,      // Generic opening sensor
        
        // Environmental (Shelly)
        FloodSensor,        // Flood/water leak sensors
        SmokeSensor,        // Smoke detectors
        TamperSensor,       // Tampering/vibration sensor
        IlluminanceSensor,  // Light level sensors
        
        // Input Devices (Shelly)
        Button,             // Buttons (BLU Button)
        InputDigital,       // Digital input (on/off)
        InputAnalog,        // Analog input (voltage, percentage)
        
        // Distance & Positioning
        DistanceSensor,     // Distance sensors
        
        // Generic/Other
        Universal,          // Universal devices (Shelly UNI)
        Gateway,            // Bridge/gateway devices (Shelly BLU Gateway)
        GenericSensor,      // Generic sensor type

        LightRGBCT,         // RGB light with real white (color temperature)

        Cover,              // Roller shutter / window covering (Matter)

        // Air quality & problem reporting
        CO2Sensor,          // Carbon dioxide (ppm)
        PM25Sensor,         // Particulate matter 2.5 µm
        PM10Sensor,         // Particulate matter 10 µm
        VOCSensor,          // Volatile organic compounds
        ProblemSensor,      // Binary problem/safety/low-battery indicator

        // Controllable actuators
        Lock,               // Door lock (On = locked)
        Valve,              // Water/gas valve (On = open)
        MediaPlayer,        // Media player (On = playing)
        Vacuum,             // Robot vacuum (On = cleaning)
        Climate,            // Air conditioner / heat pump / climate entity (On = not off)
        WaterHeater,        // Boiler / hot water tank (On = not off)
        Fan,                // Fan / air purifier (On = running)
        Geofence,           // Home presence / geofencing (On = someone at home)
        TV,                 // Television / set-top box (media player with device class tv)
        Speaker,            // Speaker / AV receiver (media player with device class speaker/receiver)
        Router,             // Internet router (e.g. FRITZ!Box)
        ConnectivitySensor, // Connection state (On = connected)
        Wallbox,            // EV charger (On = charging enabled)
        SolarInverter,      // PV inverter (main value: generated power)
        BatteryStorage,     // Home battery storage (main value: state of charge)
        Appliance,          // Washing machine / dryer / dishwasher (main value: remaining time)
        RemainingSensor,    // Remaining program time (minutes)
        MobileDevice,       // Smartphone / tablet (main value: battery)
        ChargingSensor,     // Battery charging state (On = charging)
        Camera,             // Camera (snapshot / live stream via ICameraProvider; On = recording/streaming)
        EnergyFlow,         // Energy distribution of the day (Home Assistant energy dashboard)
        LawnMower,          // Robot lawn mower (On = mowing)
        EnergyConsumption   // Daily consumption of the last 30 days (Home Assistant energy dashboard meters)
    }

    // ? Model for WLED Presets / Philips Hue Scenes
    public sealed class DevicePreset
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public bool QuickLoad { get; set; }
        public int DeviceCount { get; set; } = 1;
        // Philips Hue scenes use alphanumeric IDs (e.g. "ABcdEF"), not integers
        public string? SceneId { get; set; }
        // Philips Hue: group/room ID this scene belongs to
        public string? GroupId { get; set; }
        // Philips Hue: scene plays a dynamic palette (auto_dynamic)
        public bool IsDynamic { get; set; }
        // Philips Hue: light resource IDs contained in the scene
        public HashSet<string> MemberIds { get; set; } = [];

        public DevicePreset(int id, string name, bool quickLoad = false, int deviceCount = 1)
        {
            Id = id;
            Name = name;
            QuickLoad = quickLoad;
            DeviceCount = deviceCount;
        }
    }

    /// <summary>Alternative use of a dimmable output; the level slider then controls speed/power instead of brightness.</summary>
    public enum DeviceUsage
    {
        Light,
        Fan,
        Heater,
        Pump
    }

    public sealed class DeviceItem
    {
        public string ID { get; }
        public string Identifier { get; }
        
        // ? NEW: Track where this device was discovered from
        public DeviceSourceType SourceType { get; set; } = DeviceSourceType.Unknown;
        
        public string NetworkName { get; set; }
        public string NetworkAddress { get; set; }
        public string MACAddress { get; set; }
        public string Label { get; set; }
        
        // ? NEW: Track if user customized the name to prevent overwrite from discovery
        public bool IsNameCustomized { get; set; }

        /// <summary>
        /// Number of segments for effects (0 = automatic, 1 = no segmentation).
        /// </summary>
        public int SegmentCount { get; set; }
        
        /// <summary>
        /// The actual device category based on device type (light, switch, sensor, climate)
        /// </summary>
        public string Category { get; set; }
        
        /// <summary>
        /// User-configurable display category that determines which tab the device appears on.
        /// Defaults to Category if not set. Never returns null.
        /// </summary>
        private string? _displayCategory;
        public string DisplayCategory 
        { 
            get => string.IsNullOrEmpty(_displayCategory) 
                ? (string.IsNullOrEmpty(Category) ? "sensor" : Category) 
                : _displayCategory;
            set => _displayCategory = value;
        }


        public string? WifiSSID { get; set; }

        /// <summary>Id of the user-defined location (Standort) the device belongs to.</summary>
        public string? LocationId { get; set; }

        // ? User-configurable group assignment
        public DeviceGroup Group { get; set; } = DeviceGroup.None;
        
        /// <summary>
        /// Custom user-defined group name. When set, this takes precedence over Group enum.
        /// </summary>
        public string? CustomGroupName { get; set; }
        
        /// <summary>
        /// Gets the display name for the group (custom name if set, otherwise localized enum name)
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string GroupDisplayName => !string.IsNullOrEmpty(CustomGroupName) ? CustomGroupName : Group.ToString();
        
        public int SortPosition { get; set; }
        public bool Favorite { get; set; }
        public int FavoriteSortPosition { get; set; }
        public int RoomSortPosition { get; set; }
        public int RoomFavoriteSortPosition { get; set; }
        public bool FavoriteButtonShow { get; set; }
        public int Calls { get; set; }
        public bool Hide { get; set; }
        private bool _isSelected;
        // Devices without a selection checkbox can never be selected, regardless of which code path sets the flag
        public bool IsSelected
        {
            get => _isSelected && DataPoolDevices.IsControllerSelectable(this);
            set => _isSelected = value;
        }
        public bool On { get; set; }
        public bool IsOnline { get; set; } = true;

        // Set when a complete source inventory (HA, Hue bridge) no longer contains this device
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsMissingAtSource { get; set; }

        // ? NEW:
        public bool IgnoreConnectionStatus { get; set; }

        // ? NEW: When true, hide the brightness SeekBar and show only the power button
        public bool HideBrightnessSlider { get; set; }

        /// <summary>What a dimmable output actually drives (light, fan, heater, pump).</summary>
        public DeviceUsage Usage { get; set; } = DeviceUsage.Light;

        /// <summary>User-chosen drawable name for the main tile icon (empty = automatic).</summary>
        public string CustomIcon { get; set; } = string.Empty;

        // When true, this device and its sensors are excluded from the Status Tile
        public bool ExcludeFromStatusTile { get; set; } = false;

        // Group / multi-control flags (see DataPoolDevices.IsControllerSelectable / IncludeInGroupPower)
        public bool IncludeInSelection { get; set; } = true;
        public bool IncludeInAllPower { get; set; } = true;
        public bool IncludeInAllCover { get; set; } = true;
        public bool IncludeInAllTemperature { get; set; } = true;
        // Inverts on/off (open/close) only for group and "all" commands, not for the device tile
        public bool InvertGroupSwitching { get; set; }
        // Asks for confirmation before switching the single device
        public bool ConfirmSwitching { get; set; }
        // Shows the device as solar producer tile (energy flow sun -> house), all sources
        public bool IsSolarProducer { get; set; }
        // Nominal peak power in W for the flow animation (0 = auto)
        public int SolarPeakPower { get; set; }

        // Virtual segment light created by the effect engine (-1 = real device)
        [System.Text.Json.Serialization.JsonIgnore]
        public int SegmentIndex { get; set; } = -1;
        [System.Text.Json.Serialization.JsonIgnore]
        public string? ParentId { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public DeviceItem? Parent { get; set; }

        // Virtual DDP section created by the effect engine for single-segment WLED strips (-1 = none)
        [System.Text.Json.Serialization.JsonIgnore]
        public int DdpSection { get; set; } = -1;
        [System.Text.Json.Serialization.JsonIgnore]
        public int DdpSectionCount { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public int DdpLedCount { get; set; }

        // ? WLED-specific properties
        public Android.Graphics.Color LightColor { get; set; } = Android.Graphics.Color.Transparent;
        // Philips Hue CT lights: color temperature in Mireds (153-500), 0 = not set
        public int LightColorTemperature { get; set; } = 0;
        public int LightColorPalette { get; set; } = -1;
        public int LightPreset { get; set; } = -1;
        public int LightEffect { get; set; }
        public byte LightBrightness { get; set; }
        // Roller shutter / cover opening position in percent (0 = closed, 100 = open)
        public int CoverPosition { get; set; }
        public int LightWhiteIntensity { get; set; }
        public Android.Graphics.Color LightSecondaryColor { get; set; } = Android.Graphics.Color.Transparent;
        public int LightSecondaryWhiteIntensity { get; set; } = 0;
        public bool CommunicationRunning { get; set; }
        public bool HasActiveEffect => LightEffect > 0 && LightPreset <= 0;
        public string? EffectName => GetWLEDEffectName(LightEffect);

        // ? Cached presets (WLED only)
        public List<DevicePreset> Presets { get; set; } = [];
        public DateTime PresetsLastUpdate { get; set; } = DateTime.MinValue;

        // ? UNIFIED: Single DeviceType property for all devices
        public DeviceType Type { get; set; } = DeviceType.Unknown;
        
        // Source-specific attributes without dedicated properties. Keys: see SourceMetadataKeys.
        public Dictionary<string, string> SourceMetadata { get; set; } = [];

        [System.Text.Json.Serialization.JsonIgnore]
        public string ShellyModelType
        {
            get => SourceMetadata.GetValue(SourceMetadataKeys.ShellyModelType) ?? string.Empty;
            set => SourceMetadata.SetValue(SourceMetadataKeys.ShellyModelType, value);
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public int ShellyGen
        {
            get => SourceMetadata.GetInt(SourceMetadataKeys.ShellyGeneration, 0);
            set => SourceMetadata.SetInt(SourceMetadataKeys.ShellyGeneration, value, 0);
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public int ShellyNumOutputs
        {
            get => SourceMetadata.GetInt(SourceMetadataKeys.ShellyNumOutputs, 1);
            set => SourceMetadata.SetInt(SourceMetadataKeys.ShellyNumOutputs, value, 1);
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public string? Manufacturer
        {
            get => SourceMetadata.GetValue(SourceMetadataKeys.Manufacturer) ?? SourceType switch
            {
                DeviceSourceType.Shelly or DeviceSourceType.ShellyBluetooth or DeviceSourceType.ShellyCloud => "Shelly",
                DeviceSourceType.WLED => "WLED",
                DeviceSourceType.PhilipsHue => "Philips Hue",
                DeviceSourceType.Govee or DeviceSourceType.GoveeBle or DeviceSourceType.GoveeCloud => "Govee",
                DeviceSourceType.SwitchBot => "SwitchBot",
                DeviceSourceType.Tado => "tado°",
                DeviceSourceType.Wiz => "WiZ",
                _ => null
            };
            set => SourceMetadata.SetValue(SourceMetadataKeys.Manufacturer, value);
        }

        // -1 = whole device (default), 0+ = specific relay/switch output channel (for multi-channel devices like Shelly Uni)
        public int ShellyOutputChannel { get; set; } = -1;

        // Gateway/parent device this device is reached through (Shelly BT gateway, HA via_device, ...)
        [System.Text.Json.Serialization.JsonIgnore]
        public string? ConnectedViaDeviceId
        {
            get => SourceMetadata.GetValue(SourceMetadataKeys.ConnectedVia);
            set => SourceMetadata.SetValue(SourceMetadataKeys.ConnectedVia, value);
        }
        
        // Philips Hue: SourceConnectionId = bridge ID (mDNS bridgeid), SourceId = light resource ID
        [System.Text.Json.Serialization.JsonIgnore]
        public string? HueApiKey => SourceType == DeviceSourceType.PhilipsHue ? DeviceConnectionStore.GetSecret(SourceConnectionId) : null;

        [System.Text.Json.Serialization.JsonIgnore]
        public string? HueLightId
        {
            get => SourceType == DeviceSourceType.PhilipsHue ? SourceId : null;
            set => SourceId = value;
        }

        // Matter: SourceConnectionId = fabric ID (hex), SourceId = "{nodeId:X16}/{endpointId}"
        [System.Text.Json.Serialization.JsonIgnore]
        public ulong MatterFabricId
        {
            get => ulong.TryParse(SourceConnectionId, System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : 0;
            set => SourceConnectionId = value.ToString("X16");
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public ulong MatterNodeId
        {
            get => ParseMatterSourceId().NodeId;
            set => SourceId = $"{value:X16}/{ParseMatterSourceId().EndpointId}";
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public ushort MatterEndpointId
        {
            get => ParseMatterSourceId().EndpointId;
            set => SourceId = $"{ParseMatterSourceId().NodeId:X16}/{value}";
        }

        private (ulong NodeId, ushort EndpointId) ParseMatterSourceId()
        {
            if (string.IsNullOrEmpty(SourceId)) return (0, 0);
            int sep = SourceId.IndexOf('/');
            string nodePart = sep >= 0 ? SourceId[..sep] : SourceId;
            string epPart = sep >= 0 ? SourceId[(sep + 1)..] : string.Empty;
            ulong.TryParse(nodePart, System.Globalization.NumberStyles.HexNumber, null, out var node);
            ushort.TryParse(epPart, out var ep);
            return (node, ep);
        }

        public string? MatterMac { get; set; }
        public int MatterPort { get; set; } = 5540;
        public ushort MatterColorCapabilities { get; set; }
        public string? MatterLinkedEndpoints { get; set; }

        /// <summary>
        /// Source-native identifier, independent of network address (e.g. Home Assistant entity_id "light.wohnzimmer").
        /// </summary>
        public string? SourceId { get; set; }

        /// <summary>
        /// Identifies the connection/account the device is reached through (e.g. a Home Assistant instance).
        /// Credentials (base URL, token) belong to the connection, not to the device.
        /// </summary>
        public string? SourceConnectionId { get; set; }

        // ? NEW: Generic sensor value (formatted display text)
        public string SensorValue { get; set; } = string.Empty;

        /// <summary>Time of the last inactive-to-active transition of the main binary state.</summary>
        public DateTime? LastTriggered { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public bool? LastActiveState { get; set; }

        /// <summary>Last observed main value text (runtime only).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string? LastMainValue { get; set; }

        /// <summary>Time of the last main value change (persisted; dropped if the confirmed value differs after a restart).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public DateTime? MainValueChanged { get; set; }

        /// <summary>Main value persisted at the last session end; compared with the first confirmed value (runtime only).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string? RestoredMainValue { get; set; }

        /// <summary>Time of the last report of the source (e.g. Shelly Cloud), local time (runtime only).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public DateTime? LastReport { get; set; }

        /// <summary>
        /// False while a restored state has not been reported by its source in this session (runtime only).
        /// Only battery devices are marked unconfirmed on load; every main value update of a source confirms.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsStateConfirmed { get; set; } = true;

        /// <summary>True while the main state has not been reported by its source in this session.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsStateUnknown => !IsStateConfirmed;

        /// <summary>True if the main state or any sensor still waits for a report of its source.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasUnknownValues => !IsStateConfirmed || (Sensors?.Any(s => s is not null && s.IsUnknown) ?? false);

        /// <summary>Runtime log of source queries and reports (newest last); only recorded while enabled.</summary>
        private List<string>? _sourceLog;

        /// <summary>Logging is active until this time (runtime only).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public DateTime? LogActiveUntil { get; private set; }

        /// <summary>Test switch: true records the source log of all devices from app start (no 5-minute activation).</summary>
        public const bool LogAlways = false;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsLogActive => LogAlways || (LogActiveUntil is { } until && DateTime.Now < until);

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasSourceLog => LogAlways || _sourceLog is { Count: > 0 };

        /// <summary>Starts a new log for the given duration (previous entries are discarded).</summary>
        public void EnableLog(TimeSpan duration)
        {
            lock (_logLock)
            {
                _sourceLog = [];
                LogActiveUntil = DateTime.Now + duration;
            }
        }

        private readonly object _logLock = new();

        /// <summary>Logs a message built only while logging is active.</summary>
        public void Log(Func<string> message)
        {
            if (IsLogActive) Log(message());
        }

        public void Log(string message)
        {
            if (!IsLogActive) return;
            lock (_logLock)
            {
                if (LogAlways) _sourceLog ??= [];
                if (_sourceLog is null) return;
                _sourceLog.Add($"{DateTime.Now.ToLongTimeString()} {message}");
                if (_sourceLog.Count > 100) _sourceLog.RemoveAt(0);
            }
        }

        public string GetSourceLogText()
        {
            lock (_logLock)
                return _sourceLog is not { Count: > 0 } ? "-" : string.Join("\n", Enumerable.Reverse(_sourceLog));
        }

        /// <summary>
        /// Registers a report of the source (all providers): sets LastReport (source time, or now for push reports) and logs the message.
        /// Returns true if a source time changed LastReport (push reports without time do not force a redraw).
        /// </summary>
        public bool RegisterReport(Func<string> message, DateTime? reportTime = null)
        {
            Log(message);
            if (reportTime is null) { LastReport = DateTime.Now; return false; }
            var time = reportTime.Value.ToLocalTime();
            if (LastReport == time) return false;
            LastReport = time;
            return true;
        }

        /// <summary>Sets a reported sensor value; an unchanged value still confirms an unknown sensor. Returns true if changed.</summary>
        public static bool ReportSensorValue(SensorItem sensor, string value, DateTime? reportTime = null)
        {
            if (reportTime is { } t) sensor.LastUpdated = t.ToUniversalTime();
            if (sensor.Value == value && !sensor.IsUnknown) return false;
            sensor.Value = value;
            return true;
        }

        /// <summary>
        /// Called for every main value reported by a source: confirms the state and records changes.
        /// The first report of a session only keeps the persisted change time if the state is unchanged.
        /// Returns true if the state was unconfirmed before.
        /// </summary>
        private bool ReportMainValue(string text)
        {
            bool wasUnconfirmed = !IsStateConfirmed;
            IsStateConfirmed = true;
            if (string.IsNullOrEmpty(text)) return wasUnconfirmed;
            if (LastMainValue == null)
            {
                if (RestoredMainValue != null && RestoredMainValue != text) MainValueChanged = null;
                RestoredMainValue = null;
            }
            else if (LastMainValue != text) MainValueChanged = DateTime.Now;
            LastMainValue = text;
            return wasUnconfirmed;
        }

        /// <summary>
        /// Records inactive-to-active transitions of binary sensors (main state and sensor list).
        /// </summary>
        public void TrackBinaryEvents()
        {
            if (SensorTypes.IsBinary(SensorTypes.FromDeviceType(Type)))
            {
                var (state, stamp) = SensorTypes.TrackTransition(SensorValue, LastActiveState, LastTriggered);
                LastActiveState = state;
                LastTriggered = stamp;
            }
            var sensors = Sensors;
            if (sensors == null) return;
            foreach (var s in sensors.ToList())
            {
                if (s == null || !SensorTypes.IsBinary(s.Type)) continue;
                var (state, stamp) = SensorTypes.TrackTransition(s.Value, s.LastActiveState, s.LastTriggered);
                s.LastActiveState = state;
                s.LastTriggered = stamp;
            }
        }

        /// <summary>Raw numeric main value in <see cref="SensorUnit"/>.</summary>
        public double? SensorRawValue { get; set; }

        /// <summary>Canonical unit of <see cref="SensorRawValue"/> (e.g. "°C", "hPa", "%").</summary>
        public string? SensorUnit { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string DisplaySensorValue => SensorRawValue.HasValue
            ? RegionalNumericText.FormatSensorReading(SensorValue, System.Globalization.CultureInfo.CurrentCulture)
            : SensorValue;

        /// <summary>
        /// Sets the numeric main value in its canonical unit and derives the display text
        /// in the user's unit system. Returns true if the display text changed.
        /// </summary>
        public bool SetSensorReading(double value, string canonicalUnit, string format = "0.#")
        {
            SensorRawValue = value;
            SensorUnit = canonicalUnit;
            string text = FormatSensorReading(value, canonicalUnit, format);
            bool wasUnconfirmed = ReportMainValue(text);
            if (SensorValue == text) return wasUnconfirmed;
            SensorValue = text;
            return true;
        }

        /// <summary>Sets a non-numeric (text/binary) main value. Returns true if the display text changed.
        /// <paramref name="keepRaw"/>: raw value/unit were already set (e.g. by the main sensor resolution).</summary>
        public bool SetSensorText(string? text, bool keepRaw = false)
        {
            text ??= string.Empty;
            if (!keepRaw)
            {
                SensorRawValue = null;
                SensorUnit = null;
            }
            bool wasUnconfirmed = ReportMainValue(text);
            if (SensorValue == text) return wasUnconfirmed;
            SensorValue = text;
            return true;
        }

        /// <summary>Re-formats the display text from the raw value, e.g. after the unit system was changed.</summary>
        public void RefreshSensorDisplay()
        {
            if (SensorRawValue is double v && SensorUnit is not null)
            {
                string text = FormatSensorReading(v, SensorUnit, "0.#");
                // A pure re-format is no state change
                if (LastMainValue == SensorValue) LastMainValue = text;
                SensorValue = text;
            }
        }

        /// <summary>Restores the persisted main value; numeric values are re-formatted in the current unit system.</summary>
        public void RestoreSensorValue(string? text, double? rawValue, string? unit)
        {
            if (rawValue is double v && unit is not null)
                SetSensorReading(v, unit);
            else
                SetSensorText(text);
            // A restored value is no source report: change tracking starts with the first real report
            LastMainValue = null;
        }

        /// <summary>
        /// Common state update path for (virtual) sensor devices of all sources: device type,
        /// raw value/unit, display text and online state. Returns true if anything visible changed.
        /// </summary>
        public bool ApplySensorState(SensorItem sensor, string displayText, bool isOnline, DeviceType? deviceType = null)
        {
            bool changed = false;
            if (deviceType is DeviceType t && Type != t)
            {
                Type = t;
                changed = true;
            }
            SetSensorRawFrom(sensor);
            if (SetSensorText(displayText, keepRaw: true)) changed = true;
            if (IsOnline != isOnline)
            {
                IsOnline = isOnline;
                changed = true;
            }
            return changed;
        }

        /// <summary>Takes over raw value and unit of a sensor without touching the display text.</summary>
        public void SetSensorRawFrom(SensorItem sensor)
        {
            SensorRawValue = sensor.NumericValue;
            SensorUnit = SensorRawValue is null ? null : sensor.Unit.Trim();
        }

        /// <summary>Takes over raw value, unit and display text of a sensor as the device main value.</summary>
        public bool ApplyMainSensor(SensorItem sensor)
        {
            SensorRawValue = sensor.NumericValue;
            SensorUnit = SensorRawValue is null ? null : sensor.Unit.Trim();
            string text = sensor.FullValue;
            bool wasUnconfirmed = ReportMainValue(text);
            if (SensorValue == text) return wasUnconfirmed;
            SensorValue = text;
            return true;
        }

        public static string FormatSensorReading(double value, string canonicalUnit, string format = "0.#")
        {
            string unit = canonicalUnit.Trim();
            if (unit.Length == 0) return value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
            var (v, u) = UnitsService.ToDisplay(value.ToString(format, System.Globalization.CultureInfo.InvariantCulture), " " + unit);
            return $"{v}{u}";
        }

        // ? NEW: TRV Target Temperature (in °C, 5-30 range typical)
        public float TargetTemperature { get; set; } = 20f;

        // Last target temperature above the TRV minimum; restored when the TRV is switched "on" again
        public float LastTargetTemperature { get; set; } = 20f;

        // ? NEW: Detailed sensor data
        public List<SensorItem> Sensors { get; set; } = new();

        /// <summary>Additional functions of a multi-function device (shown in the function popup or as own tile).</summary>
        public List<DeviceFunctionItem> Functions { get; set; } = new();

        /// <summary>User-selected main function key (source specific, e.g. HA entity id); null = automatic.</summary>
        public string? MainFunctionKey { get; set; }

        /// <summary>User-selected secondary function shown on the left tile button; null = automatic, "" = none.</summary>
        public string? SecondaryFunctionKey { get; set; }

        /// <summary>Device with an adjustable target temperature (TRV, climate, water heater).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasTargetTemperature => Type is DeviceType.TRV or DeviceType.Climate or DeviceType.WaterHeater;

        // ? Indicates if device supports brightness control (including TRV for temperature)
        public bool SupportsBrightness => Type is 
            DeviceType.LightWhite or DeviceType.LightCT or DeviceType.LightRGB or DeviceType.LightRGBW or 
            DeviceType.Dimmer or DeviceType.Bulb or DeviceType.TRV or DeviceType.LightRGBCT;

        /// <summary>RGB-capable light (RGB, RGBW, RGBCT).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsColorLight => Type is DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT;

        /// <summary>Light that can be controlled via the color / white tone picker (RGB, RGBW, RGBCT, CT).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsColorOrCtLight => IsColorLight || Type == DeviceType.LightCT;

        /// <summary>Any light type (lights never use a main sensor, only sensor badges).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsLight => Type is DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT
            or DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT or DeviceType.Bulb;

        /// <summary>Single-channel dimmer that may drive something else than a light (fan, heater, pump).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool SupportsUsageSelection =>
            Type is DeviceType.Dimmer or DeviceType.LightWhite or DeviceType.Bulb or DeviceType.Light;

        /// <summary>Dimmer used for a non-light load: no light features, level slider means speed/power.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsAlternativeUsage => Usage != DeviceUsage.Light && SupportsUsageSelection;

        /// <summary>Device offers a color picker (RGB lights; WLED always, as every strip supports color).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool SupportsColor => DataPoolDevices.SupportsColor(this);

        /// <summary>Device offers effects/scenes. Source-specific rules are centralized here so UI only asks for the capability.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool SupportsEffects => DataPoolDevices.SupportsEffects(this);

        /// <summary>Device can take part in group-wide effects (software effect engine or native effects).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool SupportsGroupEffects => DataPoolDevices.SupportsGroupEffects(this);

        /// <summary>
        /// Gets the default sensor
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public SensorItem? DefaultSensor => SensorTypes.ResolveMainSensor(Sensors, Type);

        /// <summary>
        /// Checks if any sensor on this device has an active warning condition
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasActiveWarning => Sensors.Any(s => s.IsWarningActive);

        /// <summary>
        /// Checks if any sensor on this device has an active pre-warning (approaching threshold)
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasActiveToCheck => Sensors.Any(s => s.IsToCheckActive);

        public DeviceItem(
            string identifier,
            string networkName,
            string networkAddress,
            string macAddress,
            string label,
            string category,
            int sortPosition,
            bool favorite,
            int favoriteSortPosition,
            bool favoriteButtonShow,
            int calls,
            bool hide,
            bool isSelected,
            bool on,
            Android.Graphics.Color lightColor,
            int lightBrightness,
            int lightWhiteIntensity = 0,
            string? wifiSSID = null)
        {
            ID = identifier; // Currently using identifier as ID
            Identifier = identifier;
            NetworkName = networkName;
            NetworkAddress = networkAddress;
            MACAddress = macAddress;
            Label = label;
            Category = category;
            SortPosition = sortPosition;
            Favorite = favorite;
            FavoriteSortPosition = favoriteSortPosition;
            FavoriteButtonShow = favoriteButtonShow;
            Calls = calls;
            Hide = hide;
            IsSelected = isSelected;
            On = on;
            LightColor = lightColor;
            LightBrightness = (byte)lightBrightness;
            LightWhiteIntensity = lightWhiteIntensity;
            WifiSSID = wifiSSID;
        }

        // ? WLED effect name helper
        private static string? GetWLEDEffectName(int effectId) => effectId switch
        {
            0 => null,
            1 => "Blink",
            2 => "Breathe",
            3 => "Wipe",
            4 => "Wipe Random",
            5 => "Random Colors",
            6 => "Sweep",
            7 => "Dynamic",
            8 => "Colorloop",
            9 => "Rainbow",
            10 => "Scan",
            11 => "Dual Scan",
            12 => "Fade",
            13 => "Theater Chase",
            14 => "Theater Rainbow",
            15 => "Running",
            16 => "Saw",
            17 => "Twinkle",
            18 => "Dissolve",
            19 => "Dissolve Rnd",
            20 => "Sparkle",
            21 => "Dark Sparkle",
            22 => "Sparkle+",
            23 => "Strobe",
            24 => "Strobe Rainbow",
            25 => "Mega Strobe",
            26 => "Blink Rainbow",
            27 => "Android",
            28 => "Chase",
            29 => "Chase Random",
            30 => "Chase Rainbow",
            31 => "Chase Flash",
            32 => "Chase Flash Rnd",
            33 => "Rainbow Runner",
            34 => "Colorful",
            35 => "Traffic Light",
            36 => "Sweep Random",
            37 => "Running 2",
            38 => "Red & Blue",
            39 => "Stream",
            40 => "Scanner",
            41 => "Lighthouse",
            42 => "Fireworks",
            43 => "Rain",
            44 => "Merry Christmas",
            45 => "Fire Flicker",
            46 => "Gradient",
            47 => "Loading",
            48 => "Police",
            49 => "Police All",
            50 => "Two Dots",
            51 => "Two Areas",
            52 => "Circus",
            53 => "Halloween",
            54 => "Tri Chase",
            55 => "Tri Wipe",
            56 => "Tri Fade",
            57 => "Lightning",
            58 => "ICU",
            59 => "Multi Comet",
            60 => "Scanner Dual",
            61 => "Stream 2",
            62 => "Oscillate",
            63 => "Pride 2015",
            64 => "Juggle",
            65 => "Palette",
            66 => "Fire 2012",
            67 => "Colorwaves",
            68 => "BPM",
            69 => "Fill Noise",
            70 => "Noise 1",
            71 => "Noise 2",
            72 => "Noise 3",
            73 => "Noise 4",
            _ => $"Effect {effectId}"
        };
    }

    public sealed class DeviceInfo
    {
        // ? NEW: Parameterless constructor for JSON deserialization
        public DeviceInfo()
        {
            Identifier = string.Empty;
            SortPosition = 0;
            Favorite = false;
            FavoriteSortPosition = 0;
            Calls = 0;
            Hide = false;
        }
        
        public DeviceInfo(string identifier, int sortPosition, bool favorite, int favoriteSortPosition, int calls, bool hide)
        {
            Identifier = identifier;
            SortPosition = sortPosition;
            Favorite = favorite;
            FavoriteSortPosition = favoriteSortPosition;
            Calls = calls;
            Hide = hide;
            WifiSSID = null;
        }

        // Constructor with full device data for persistence
        public DeviceInfo(string identifier, int sortPosition, bool favorite, int favoriteSortPosition, int calls, bool hide,
            string networkAddress, string networkName, string label,
            List<DevicePreset>? presets = null, DateTime? presetsLastUpdate = null, string? wifiSSID = null)
        {
            Identifier = identifier;
            SortPosition = sortPosition;
            Favorite = favorite;
            FavoriteSortPosition = favoriteSortPosition;
            Calls = calls;
            Hide = hide;
            NetworkAddress = networkAddress;
            NetworkName = networkName;
            Label = label;
            Presets = presets ?? [];
            PresetsLastUpdate = presetsLastUpdate ?? DateTime.MinValue;
            WifiSSID = wifiSSID;
        }

        public string Identifier { get; set; }
        public int SortPosition { get; set; }
        public bool Favorite { get; set; }
        public int FavoriteSortPosition { get; set; }
        public int RoomSortPosition { get; set; }
        public int RoomFavoriteSortPosition { get; set; }
        public int Calls { get; set; }
        public bool Hide { get; set; }

        // ? NEW: Track device source for proper restoration
        public DeviceSourceType SourceType { get; set; } = DeviceSourceType.Unknown;
        
        // Additional device data for offline persistence
        public string NetworkAddress { get; set; } = string.Empty;
        public string NetworkName { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        
        // ? NEW: Track if name was customized
        public bool IsNameCustomized { get; set; }

        public int SegmentCount { get; set; }
        
        
        public string? WifiSSID { get; set; }

        public string? LocationId { get; set; }

        // ? NEW: Persist sensor configurations
        public List<SensorItem> Sensors { get; set; } = new();

        public List<DeviceFunctionItem> Functions { get; set; } = new();
        public string? MainFunctionKey { get; set; }
        public string? SecondaryFunctionKey { get; set; }

        public List<DevicePreset> Presets { get; set; } = new();
        public DateTime PresetsLastUpdate { get; set; } = DateTime.MinValue;

        // ? UNIFIED: Device type for persistence
        public DeviceType Type { get; set; } = DeviceType.Unknown;
        
        // Source-specific attributes (Shelly model/gen/outputs, gateway, ...). Keys: see SourceMetadataKeys.
        public Dictionary<string, string> SourceMetadata { get; set; } = [];

        // -1 = whole device (default), 0+ = specific relay/switch output channel
        public int ShellyOutputChannel { get; set; } = -1;

        // Matter specific properties for persistence
        public string? MatterMac { get; set; }
        public int MatterPort { get; set; } = 5540;
        public ushort MatterColorCapabilities { get; set; }
        public string? MatterLinkedEndpoints { get; set; }

        // Generic source identity (see DeviceItem.SourceId / SourceConnectionId)
        public string? SourceId { get; set; }
        public string? SourceConnectionId { get; set; }

        // ? User-configurable settings
        public string DeviceCategory { get; set; } = string.Empty; // "light", "switch", "sensor", "climate"
        public string DisplayCategory { get; set; } = string.Empty; // User-configurable tab assignment
        public string DeviceGroup { get; set; } = string.Empty; // Stored as enum name (e.g., "LivingRoom")
        
        /// <summary>
        /// Custom user-defined group name. When set, this takes precedence over DeviceGroup enum.
        /// </summary>
        public string? CustomGroupName { get; set; }

        // ? NEW: Persist sensor value
        public string SensorValue { get; set; } = string.Empty;
        public DateTime? LastTriggered { get; set; }
        public double? SensorRawValue { get; set; }
        public string? SensorUnit { get; set; }
        public string? LastMainValue { get; set; }
        public DateTime? MainValueChanged { get; set; }

        // ? NEW: When true, skip connection status checks
        public bool IgnoreConnectionStatus { get; set; }

        // ? NEW: When true, hide the brightness SeekBar and show only the power button
        public bool HideBrightnessSlider { get; set; }

        public DeviceUsage Usage { get; set; } = DeviceUsage.Light;

        public string CustomIcon { get; set; } = string.Empty;

        // Last TRV target temperature
        public float LastTargetTemperature { get; set; } = 20f;

        // When true, this device and its sensors are excluded from the Status Tile
        public bool ExcludeFromStatusTile { get; set; } = false;

        public bool IncludeInSelection { get; set; } = true;
        public bool IncludeInAllPower { get; set; } = true;
        public bool IncludeInAllCover { get; set; } = true;
        public bool IncludeInAllTemperature { get; set; } = true;
        public bool InvertGroupSwitching { get; set; }
        public bool ConfirmSwitching { get; set; }
        public bool IsSolarProducer { get; set; }
        public int SolarPeakPower { get; set; }
    }
}
