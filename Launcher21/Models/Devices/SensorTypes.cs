using System.Globalization;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Central, provider-neutral sensor type identifiers. Providers map their native
    /// names to these constants; UI, warnings and sorting only use these identifiers.
    /// </summary>
    public static class SensorTypes
    {
        public const string Motion = "Motion";
        public const string Presence = "Presence";
        public const string Door = "Door";
        public const string Window = "Window";
        public const string DoorWindow = "DoorWindow";
        public const string Opening = "Opening";
        public const string Flood = "Flood";
        public const string Smoke = "Smoke";
        public const string Temperature = "Temperature";
        public const string Humidity = "Humidity";
        public const string Moisture = "Moisture";
        public const string Pressure = "Pressure";
        public const string Illuminance = "Illuminance";
        public const string Power = "Power";
        public const string Energy = "Energy";
        public const string Voltage = "Voltage";
        public const string Valve = "Valve";
        public const string Distance = "Distance";
        public const string Rotation = "Rotation";
        public const string Tilt = "Tilt";
        public const string InputDigital = "InputDigital";
        public const string InputAnalog = "InputAnalog";
        public const string Battery = "Battery";
        public const string CO2 = "CO2";
        public const string PM25 = "PM25";
        public const string PM10 = "PM10";
        public const string VOC = "VOC";
        public const string Problem = "Problem";
        public const string Tampering = "Tampering";
        public const string Connectivity = "Connectivity";
        public const string Remaining = "Remaining";
        public const string Charging = "Charging";

        private sealed record Definition(string CanonicalUnit, int SortPriority);

        private static readonly Dictionary<string, Definition> Definitions = new(StringComparer.OrdinalIgnoreCase)
        {
            [Motion] = new("", 10),
            [Presence] = new("", 11),
            [Door] = new("", 12),
            [Window] = new("", 12),
            [DoorWindow] = new("", 12),
            [Opening] = new("", 12),
            [Flood] = new("", 13),
            [Smoke] = new("", 14),
            [Connectivity] = new("", 15),
            [Remaining] = new("min", 16),
            [Charging] = new("", 99),
            [Temperature] = new("\u00B0C", 20),
            [Humidity] = new("%", 21),
            [Moisture] = new("%", 21),
            [Pressure] = new("hPa", 22),
            [Illuminance] = new("lx", 23),
            [Power] = new("W", 30),
            [Energy] = new("Wh", 31),
            [Voltage] = new("V", 32),
            [Valve] = new("%", 33),
            [Distance] = new("mm", 34),
            [Rotation] = new("", 35),
            [Tilt] = new("", 35),
            [InputDigital] = new("", 40),
            [InputAnalog] = new("", 41),
            [CO2] = new("ppm", 50),
            [PM25] = new("\u00B5g/m\u00B3", 50),
            [PM10] = new("\u00B5g/m\u00B3", 50),
            [VOC] = new("", 50),
            [Problem] = new("", 50),
            [Battery] = new("%", 100)
        };

        /// <summary>Internal (metric) unit in which providers should report values of this type.</summary>
        public static string GetCanonicalUnit(string sensorType) =>
            Definitions.TryGetValue(sensorType, out var d) ? d.CanonicalUnit : string.Empty;

        /// <summary>Display order; lower values appear first.</summary>
        public static int GetSortPriority(string sensorType) =>
            Definitions.TryGetValue(sensorType, out var d) ? d.SortPriority : 50;

        public static bool IsKnown(string sensorType) => Definitions.ContainsKey(sensorType);

        /// <summary>
        /// Whether a newly found sensor is shown as badge on the tile. Diagnostic problem flags
        /// (over-current, over-load, ...) are normally "OK" and only matter as alarm, not as permanent badge.
        /// </summary>
        public static bool ShowAsBadgeByDefault(string? sensorType) => sensorType != Problem;

        /// <summary>
        /// Device-aware variant: lights only consume power, so electrical metering values
        /// (power, energy, voltage) are no useful permanent badge on a light tile.
        /// </summary>
        public static bool ShowAsBadgeByDefault(string? sensorType, DeviceType deviceType) =>
            ShowAsBadgeByDefault(sensorType)
            && !IsStatusType(sensorType)
            && !(IsLightType(deviceType) && sensorType is Power or Energy or Voltage);

        /// <summary>
        /// State flags (smoke, motion, tamper, connectivity, ...) are "clear" almost all the time; as permanent
        /// badge they only clutter the tile. The main state is shown as main value, active states raise alarms.
        /// </summary>
        private static bool IsStatusType(string? sensorType) => IsBinary(sensorType) || sensorType is Tampering or Connectivity;

        private static bool IsLightType(DeviceType t) => t is DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT
            or DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT or DeviceType.Dimmer or DeviceType.Bulb;

        /// <summary>Main sensor type represented by a sensor device type; null for non-sensor types.</summary>
        public static string? FromDeviceType(DeviceType deviceType) => deviceType switch
        {
            DeviceType.MotionSensor => Motion,
            DeviceType.PresenceSensor => Presence,
            DeviceType.DoorWindowSensor => DoorWindow,
            DeviceType.OpeningSensor => Opening,
            DeviceType.FloodSensor => Flood,
            DeviceType.SmokeSensor => Smoke,
            DeviceType.TemperatureSensor => Temperature,
            DeviceType.HumiditySensor => Humidity,
            DeviceType.PressureSensor => Pressure,
            DeviceType.IlluminanceSensor => Illuminance,
            DeviceType.BatterySensor => Battery,
            DeviceType.VoltageSensor => Voltage,
            DeviceType.PowerMeter => Power,
            DeviceType.EnergyMeter => Energy,
            DeviceType.DistanceSensor => Distance,
            DeviceType.InputDigital => InputDigital,
            DeviceType.InputAnalog => InputAnalog,
            DeviceType.ValveSensor => Valve,
            DeviceType.CO2Sensor => CO2,
            DeviceType.PM25Sensor => PM25,
            DeviceType.PM10Sensor => PM10,
            DeviceType.VOCSensor => VOC,
            DeviceType.ProblemSensor => Problem,
            DeviceType.TamperSensor => Tampering,
            DeviceType.ConnectivitySensor => Connectivity,
            DeviceType.RemainingSensor => Remaining,
            DeviceType.ChargingSensor => Charging,
            _ => null
        };

        /// <summary>
        /// Sensor types that can provide the main value of a device type (in priority order).
        /// Single source for main sensor resolution, badge filtering and config merging.
        /// </summary>
        public static string[] GetMainSensorTypes(DeviceType deviceType) => deviceType switch
        {
            DeviceType.MotionSensor or DeviceType.PresenceSensor => [Motion, Presence],
            DeviceType.DoorWindowSensor or DeviceType.OpeningSensor => [Opening, Door, Window, DoorWindow],
            DeviceType.TRV => [Temperature],
            DeviceType.Router => [Connectivity],
            DeviceType.Plug or DeviceType.Switch or DeviceType.Relay => [Power],
            DeviceType.Wallbox or DeviceType.SolarInverter => [Power, Energy],
            DeviceType.BatteryStorage => [Battery, Power],
            DeviceType.MobileDevice => [Battery],
            DeviceType.Appliance => [Remaining, Power],
            DeviceType.Climate or DeviceType.WaterHeater => [Temperature],
            _ => FromDeviceType(deviceType) is { } t ? [t] : []
        };

        /// <summary>
        /// Device types whose state is shown by the device itself (button, position); no sensor becomes the main value automatically.
        /// </summary>
        public static bool HasNoAutoMainSensor(DeviceType deviceType) => deviceType is
            DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT or DeviceType.LightRGB or DeviceType.LightRGBW
            or DeviceType.LightRGBCT or DeviceType.Dimmer or DeviceType.Bulb
            or DeviceType.Cover or DeviceType.Valve or DeviceType.Lock or DeviceType.Vacuum or DeviceType.LawnMower;

        public static bool IsMainSensorType(string? sensorType, DeviceType deviceType) =>
            sensorType is not null && GetMainSensorTypes(deviceType).Contains(sensorType);

        /// <summary>
        /// Main sensor of a device: user selection, then the main type of the device type,
        /// then (if <paramref name="allowFallback"/>) the first non-battery sensor, finally the first sensor.
        /// </summary>
        public static SensorItem? ResolveMainSensor(IReadOnlyList<SensorItem>? sensors, DeviceType deviceType, bool allowFallback = true)
        {
            if (sensors is null || sensors.Count == 0) return null;
            if (sensors.FirstOrDefault(s => s is not null && s.IsDefaultSensor) is { } selected) return selected;
            foreach (var type in GetMainSensorTypes(deviceType))
                if (sensors.FirstOrDefault(s => s is not null && s.Type == type) is { } main) return main;
            if (!allowFallback || HasNoAutoMainSensor(deviceType)) return null;
            // Typed devices (door/window, motion, ...) never show a battery or other foreign value as main value;
            // until the main sensor reports, the tile stays empty/unknown
            if (GetMainSensorTypes(deviceType).Length > 0)
                return null;
            // Generic devices (e.g. Shelly The Pill with add-on probes): prefer a measuring sensor that reports a value
            // over unconfigured inputs, ordered by display priority; battery only as last resort.
            // Technical devices never show their device temperature (CPU, relay) as main value
            bool technical = SensorWarningDefaults.IsTechnicalDeviceType(deviceType);
            var candidates = sensors.Where(s => s is not null && s.Type != Battery && !(technical && s.Type == Temperature))
                .OrderBy(s => HasReading(s) ? 0 : 1)
                .ThenBy(s => GetSortPriority(s.Type))
                .ToList();
            return candidates.FirstOrDefault() ?? (technical ? null : sensors.FirstOrDefault(s => s is not null));
        }

        public static bool HasReading(SensorItem s) =>
            !string.IsNullOrWhiteSpace(s.Value) && s.Value != "\u2014" && !s.IsUnknown;

        /// <summary>Binary (state) sensor types whose value is shown as localized text.</summary>
        public static bool IsBinary(string? sensorType) => sensorType is Motion or Presence or Opening or Door or Window or DoorWindow or Flood or Smoke;

        /// <summary>Whether a binary sensor value (raw or localized) represents the active state.</summary>
        public static bool IsActiveState(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            string v = value.Trim();
            if (double.TryParse(v.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out double num))
                return num > 0;
            if (v is "false" or "False" or "off" or "Off" or "clear" or "Clear" or "closed" or "Closed" or "dry" or "Dry" or "quiet" or "Quiet" or "no" or "none" or "inactive" or "unknown" or "unavailable")
                return false;
            var ctx = Android.App.Application.Context;
            foreach (int id in new[] { Resource.String.Off, Resource.String.Closed, Resource.String.Dry, Resource.String.Clear, Resource.String.Quiet })
                if (string.Equals(v, ctx.GetString(id), StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>Maximum badge text length before names are cut with an ellipsis.</summary>
        private const int MaxBadgeTextLength = 7;

        /// <summary>Compact text for tile badges: abbreviated binary states, long names cut with "…".</summary>
        public static string ShortBadgeText(string? text)
        {
            string value = (text ?? string.Empty).Trim();
            if (value.Length == 0) return value;
            var ctx = Android.App.Application.Context;
            foreach (var (full, shortId) in new[]
            {
                (Resource.String.Closed, Resource.String.ClosedShort),
                (Resource.String.Detected, Resource.String.DetectedShort),
                (Resource.String.Motion, Resource.String.MotionShort)
            })
            {
                if (string.Equals(value, ctx.GetString(full), StringComparison.OrdinalIgnoreCase))
                    return ctx.GetString(shortId);
            }
            // Numeric values with unit (e.g. "100%", "22,5°C", "11 lx") stay complete
            if (value.Any(char.IsDigit) || value.Length <= MaxBadgeTextLength) return value;
            return value[..MaxBadgeTextLength].TrimEnd() + "\u2026";
        }

        /// <summary>Returns the new active state and the (possibly updated) last state-change timestamp.</summary>
        public static (bool State, DateTime? Stamp) TrackTransition(string? value, bool? previous, DateTime? lastTriggered)
        {
            bool active = IsActiveState(value);
            if ((previous.HasValue && previous != active) || (previous == null && lastTriggered == null))
                lastTriggered = DateTime.Now;
            return (active, lastTriggered);
        }

        /// <summary>Relative duration since the last state change, e.g. "seit 3 Minuten".</summary>
        public static string? SinceText(DateTime? lastChanged)
        {
            if (lastChanged is not DateTime t) return null;
            var ctx = Android.App.Application.Context;
            var age = DateTime.Now - t;
            if (age.TotalMinutes < 1) return ctx.GetString(Resource.String.SinceJustNow);
            if (age.TotalHours < 1)
            {
                int m = (int)age.TotalMinutes;
                return m == 1 ? ctx.GetString(Resource.String.SinceMinute) : ctx.GetString(Resource.String.SinceMinutes, m);
            }
            if (age.TotalDays < 1)
            {
                int h = (int)age.TotalHours;
                return h == 1 ? ctx.GetString(Resource.String.SinceHour) : ctx.GetString(Resource.String.SinceHours, h);
            }
            int d = (int)age.TotalDays;
            return d == 1 ? ctx.GetString(Resource.String.SinceDay) : ctx.GetString(Resource.String.SinceDays, d);
        }

        /// <summary>Appends a relative last-event time to an inactive binary state text.</summary>
        public static string WithLastEvent(string text, DateTime? lastTriggered)
        {
            if (lastTriggered is not DateTime t || IsActiveState(text)) return text;
            var ctx = Android.App.Application.Context;
            var age = DateTime.Now - t;
            string rel = age.TotalMinutes < 1 ? ctx.GetString(Resource.String.LastEventJustNow)
                : age.TotalHours < 1 ? ctx.GetString(Resource.String.LastEventMinutes, (int)age.TotalMinutes)
                : age.TotalDays < 1 ? ctx.GetString(Resource.String.LastEventHours, (int)age.TotalHours)
                : t.ToString("dd.MM. HH:mm", CultureInfo.CurrentCulture);
            return string.IsNullOrEmpty(text) ? rel : $"{text} · {rel}";
        }

        /// <summary>
        /// Device type of a (virtual) tile representing a sensor of the given type.
        /// Accepts provider aliases (e.g. "Voltmeter", "Tampering") and trailing indices ("Input 0").
        /// </summary>
        public static DeviceType ToDeviceType(string? sensorType, DeviceType fallback = DeviceType.GenericSensor)
        {
            if (string.IsNullOrWhiteSpace(sensorType)) return fallback;
            string type = sensorType.Trim();
            int lastSpace = type.LastIndexOf(' ');
            if (lastSpace > 0 && type[(lastSpace + 1)..].All(char.IsDigit))
                type = type[..lastSpace].TrimEnd();

            return type.ToLowerInvariant() switch
            {
                "temperature" => DeviceType.TemperatureSensor,
                "humidity" or "moisture" => DeviceType.HumiditySensor,
                "pressure" => DeviceType.PressureSensor,
                "illuminance" => DeviceType.IlluminanceSensor,
                "battery" => DeviceType.BatterySensor,
                "voltage" or "voltmeter" => DeviceType.VoltageSensor,
                "power" => DeviceType.PowerMeter,
                "energy" => DeviceType.EnergyMeter,
                "motion" => DeviceType.MotionSensor,
                "presence" => DeviceType.PresenceSensor,
                "opening" or "door" or "window" or "doorwindow" => DeviceType.DoorWindowSensor,
                "flood" => DeviceType.FloodSensor,
                "smoke" => DeviceType.SmokeSensor,
                "tampering" => DeviceType.TamperSensor,
                "remaining" => DeviceType.RemainingSensor,
                "distance" => DeviceType.DistanceSensor,
                "valve" => DeviceType.ValveSensor,
                "co2" => DeviceType.CO2Sensor,
                "pm25" => DeviceType.PM25Sensor,
                "pm10" => DeviceType.PM10Sensor,
                "voc" => DeviceType.VOCSensor,
                "problem" => DeviceType.ProblemSensor,
                "button" => DeviceType.Button,
                "switch" or "relay" or "plug" => DeviceType.Switch,
                "inputanalog" => DeviceType.InputAnalog,
                "input" or "inputdigital" => DeviceType.InputDigital,
                _ => fallback
            };
        }

        /// <summary>Parses a raw (invariant or localized) numeric sensor value; null for non-numeric values.</summary>
        public static double? ParseNumeric(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var match = System.Text.RegularExpressions.Regex.Match(value.Trim(), @"^-?\d+(?:[.,]\d+)?");
            if (!match.Success) return null;
            return double.TryParse(match.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
    }
}
