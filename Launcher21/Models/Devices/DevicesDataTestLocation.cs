using System.Text.Json;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        private const string TestLocationName = "Test";
        private const string TestDevicePrefix = "TEST-";
        private const bool TestLocationEnabled = false;

#if DEBUG
        /// <summary>DEBUG only: applies a Home Assistant action locally to a simulated test device.</summary>
        private static void SimulateHaAction(DeviceItem device, string service, Dictionary<string, object>? extra)
        {
            var ctx = Android.App.Application.Context;
            switch (service)
            {
                case "start": device.On = true; device.SetSensorText(ctx.GetString(Resource.String.VacuumCleaning)); break;
                case "start_mowing": device.On = true; device.SetSensorText(ctx.GetString(Resource.String.LawnMowerMowing)); break;
                case "pause": device.On = false; device.SetSensorText(ctx.GetString(Resource.String.MediaPaused)); break;
                case "stop": device.On = false; device.SetSensorText(ctx.GetString(Resource.String.VacuumIdle)); break;
                case "return_to_base":
                case "dock": device.On = false; device.SetSensorText(ctx.GetString(Resource.String.VacuumReturning)); break;
                case "media_next_track":
                case "media_previous_track": device.SetSensorText($"Testsong {Random.Shared.Next(1, 99)}"); break;
                case "alarm_arm_home": device.On = true; _haAlarmLastArm[device.ID] = service; device.SetSensorText(ctx.GetString(Resource.String.AlarmArmedHome)); break;
                case "alarm_arm_away": device.On = true; _haAlarmLastArm[device.ID] = service; device.SetSensorText(ctx.GetString(Resource.String.AlarmArmedAway)); break;
                case "alarm_arm_night": device.On = true; _haAlarmLastArm[device.ID] = service; device.SetSensorText(ctx.GetString(Resource.String.AlarmArmedNight)); break;
                case "alarm_disarm": device.On = false; device.SetSensorText(ctx.GetString(Resource.String.AlarmDisarmed)); break;
                case "set_valve_position" when extra?.TryGetValue("position", out var p) == true && p is int pos:
                    device.On = pos > 0;
                    if (pos > 0) device.SetSensorReading(pos, "%", "0"); else device.SetSensorText(ctx.GetString(Resource.String.Closed));
                    break;
                case "set_percentage" when extra?.TryGetValue("percentage", out var f) == true && f is int pct:
                    device.SetSensorReading(pct, "%", "0");
                    break;
                default: return;
            }
            if (service.StartsWith("alarm_", StringComparison.Ordinal))
                _haLastState[device.ID] = service == "alarm_disarm" ? "disarmed" : "armed_" + service[10..];
            NotifyItemUpdated(device.ID);
        }
#endif

        /// <summary>
        /// DEBUG only: ensures a location "Test" exists and fills it with simulated devices of all supported types.
        /// Home Assistant devices have no connection, so state comes from the simulated attributes and actions only change the local state.
        /// </summary>
        private static void AddTestLocationDevices(string? ssid)
        {
#if DEBUG
            if (!TestLocationEnabled) return;
            var location = DeviceLocations.GetAll().FirstOrDefault(l => l.Name == TestLocationName) ?? DeviceLocations.Add(TestLocationName);
            if (DeviceLocations.ActiveLocationId != location.Id) return;

            var items = new List<DeviceItem>();
            int sort = 9000;

            DeviceItem Make(string key, string label, DeviceType type, DeviceGroup group, DeviceSourceType source, string? sourceId = null, bool on = false)
            {
                string id = TestDevicePrefix + key;
                string category = type switch
                {
                    DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT or DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT or DeviceType.Dimmer or DeviceType.Bulb => "light",
                    DeviceType.TRV or DeviceType.Climate or DeviceType.WaterHeater => "climate",
                    DeviceType.Vacuum or DeviceType.LawnMower or DeviceType.Fan or DeviceType.Universal => "switch",
                    _ => "sensor"
                };
                var d = new DeviceItem(id, label, "127.0.0.1", id, label, category, sort++, false, 0, false, 0, false, false, on, Android.Graphics.Color.Transparent, 0, 0, ssid)
                {
                    SourceType = source,
                    SourceId = sourceId,
                    Type = type,
                    Group = group,
                    IsOnline = true,
                    IgnoreConnectionStatus = true,
                    LocationId = location.Id
                };
                items.Add(d);
                return d;
            }

            void Sensor(DeviceItem d, int id, string type, string unit, string value, bool isDefault = false)
            {
                d.Sensors ??= new List<SensorItem>();
                var s = new SensorItem { Id = id, Type = type, Value = value, Unit = unit, ShowOnDeviceTile = true, IsDefaultSensor = isDefault };
                SensorWarningDefaults.ApplyDefaults(s, false);
                d.Sensors.Add(s);
            }

            void Ha(string key, string label, DeviceType type, DeviceGroup group, string entityId, string state, string attributesJson)
            {
                var d = Make(key, label, type, group, DeviceSourceType.HomeAssistant, entityId);
                using var doc = JsonDocument.Parse($"{{\"state\":\"{state}\",\"attributes\":{attributesJson}}}");
                ApplyHaState(d, doc.RootElement.Clone());
                _haInitialStateLoaded[d.ID] = 0;
            }

            // Lights
            var rgb = Make("LIGHT-RGB", "Test RGB-Licht", DeviceType.LightRGB, DeviceGroup.LivingRoom, DeviceSourceType.WLED, on: true);
            rgb.LightBrightness = 180; rgb.LightColor = new Android.Graphics.Color(255, 140, 0);
            var ct = Make("LIGHT-CT", "Test Weißlicht CT", DeviceType.LightCT, DeviceGroup.LivingRoom, DeviceSourceType.Shelly, on: true);
            ct.LightBrightness = 120; ct.LightColorTemperature = 300;
            var white = Make("LIGHT-WHITE", "Test Dimmer", DeviceType.LightWhite, DeviceGroup.Bedroom, DeviceSourceType.Shelly);
            white.LightBrightness = 80;

            // Switches
            Make("SWITCH", "Test Schalter", DeviceType.Switch, DeviceGroup.Kitchen, DeviceSourceType.Shelly, on: true);
            Make("PLUG", "Test Steckdose", DeviceType.Plug, DeviceGroup.Office, DeviceSourceType.Shelly);
            var trv = Make("TRV", "Test Thermostat", DeviceType.TRV, DeviceGroup.Bathroom, DeviceSourceType.Shelly, on: true);
            trv.TargetTemperature = 21f; trv.SetSensorReading(20.5, "°C");

            // Sensors
            Make("TEMP", "Test Temperatur", DeviceType.TemperatureSensor, DeviceGroup.Outdoor, DeviceSourceType.Shelly).SetSensorReading(12.3, "°C");
            Make("HUM", "Test Luftfeuchte", DeviceType.HumiditySensor, DeviceGroup.Bathroom, DeviceSourceType.Shelly).SetSensorReading(58, "%");
            Make("MOTION", "Test Bewegung", DeviceType.MotionSensor, DeviceGroup.Hallway, DeviceSourceType.Shelly, on: true).SetSensorText(GetLocalizedSensorValue(DeviceType.MotionSensor, "1"));
            Make("DOOR", "Test Fenster", DeviceType.DoorWindowSensor, DeviceGroup.Kitchen, DeviceSourceType.Shelly).SetSensorText(GetLocalizedSensorValue(DeviceType.DoorWindowSensor, "0"));
            Make("FLOOD", "Test Wassermelder", DeviceType.FloodSensor, DeviceGroup.Basement, DeviceSourceType.Shelly).SetSensorText(GetLocalizedSensorValue(DeviceType.FloodSensor, "0"));
            Make("SMOKE", "Test Rauchmelder", DeviceType.SmokeSensor, DeviceGroup.Hallway, DeviceSourceType.Shelly).SetSensorText(GetLocalizedSensorValue(DeviceType.SmokeSensor, "0"));
            Make("ENERGY", "Test Energiezähler", DeviceType.EnergyMeter, DeviceGroup.Basement, DeviceSourceType.Shelly).SetSensorReading(1234.5, "kWh");
            Make("POWER", "Test Leistung", DeviceType.PowerMeter, DeviceGroup.Basement, DeviceSourceType.Shelly).SetSensorReading(345, "W");
            Make("CO2", "Test CO2", DeviceType.CO2Sensor, DeviceGroup.Office, DeviceSourceType.HomeAssistant).SetSensorReading(820, "ppm");
            Make("LUX", "Test Helligkeit", DeviceType.IlluminanceSensor, DeviceGroup.Garden, DeviceSourceType.Shelly).SetSensorReading(350, "lx");
            Make("BATTERY", "Test Batterie", DeviceType.BatterySensor, DeviceGroup.Garage, DeviceSourceType.Shelly).SetSensorReading(15, "%");
            Make("PROBLEM", "Test Problem", DeviceType.ProblemSensor, DeviceGroup.Heating, DeviceSourceType.HomeAssistant, on: true).SetSensorText(GetLocalizedSensorValue(DeviceType.ProblemSensor, "1"));

            // Additional light types
            var rgbw = Make("LIGHT-RGBW", "Test RGBW-Streifen", DeviceType.LightRGBW, DeviceGroup.Kitchen, DeviceSourceType.WLED, on: true);
            rgbw.LightBrightness = 200; rgbw.LightColor = new Android.Graphics.Color(0, 120, 255);
            var rgbct = Make("LIGHT-RGBCT", "Test RGB+CT-Lampe", DeviceType.LightRGBCT, DeviceGroup.DiningRoom, DeviceSourceType.HomeAssistant, on: true);
            rgbct.LightBrightness = 150; rgbct.LightColor = new Android.Graphics.Color(200, 0, 180);
            Make("LIGHT-GENERIC", "Test Licht (ein/aus)", DeviceType.Light, DeviceGroup.Stairway, DeviceSourceType.Shelly);
            var bulb = Make("BULB", "Test Glühbirne", DeviceType.Bulb, DeviceGroup.Guestroom, DeviceSourceType.Shelly, on: true);
            bulb.LightBrightness = 100;
            var dimmer = Make("DIMMER", "Test Dimmer-Aktor", DeviceType.Dimmer, DeviceGroup.Bedroom, DeviceSourceType.Shelly, on: true);
            dimmer.LightBrightness = 60;

            // Additional switch types with measurement sensors
            var relay = Make("RELAY", "Test Relais mit Messung", DeviceType.Relay, DeviceGroup.Laundry, DeviceSourceType.Shelly, on: true);
            Sensor(relay, 1, "Power", "W", "1250");
            Sensor(relay, 2, "Energy", "kWh", "87.4");
            Sensor(relay, 3, "Temperature", "°C", "41.2");
            Make("UNI", "Test Universal", DeviceType.Universal, DeviceGroup.Workshop, DeviceSourceType.Shelly);
            Make("SHELLY-BUTTON", "Test Funktaster", DeviceType.Button, DeviceGroup.Hallway, DeviceSourceType.Shelly);

            // Multi-sensors
            var ht = Make("HT", "Test Klimasensor", DeviceType.TemperatureSensor, DeviceGroup.Childroom, DeviceSourceType.Shelly);
            ht.SetSensorReading(22.1, "°C");
            Sensor(ht, 0, "Temperature", "°C", "22.1", true);
            Sensor(ht, 1, "Humidity", "%", "47");
            Sensor(ht, 2, "Battery", "%", "76");
            var motionMulti = Make("MOTION-MULTI", "Test Bewegung+Licht", DeviceType.MotionSensor, DeviceGroup.Hallway, DeviceSourceType.Shelly);
            motionMulti.SetSensorText(GetLocalizedSensorValue(DeviceType.MotionSensor, "0"));
            Sensor(motionMulti, 1, "Illuminance", " lx", "120");
            Sensor(motionMulti, 2, "Battery", "%", "9");
            var air = Make("AIR", "Test Luftqualität", DeviceType.CO2Sensor, DeviceGroup.Office, DeviceSourceType.HomeAssistant);
            air.SetSensorReading(1450, "ppm");
            Sensor(air, 0, "CO2", "ppm", "1450", true);
            Sensor(air, 1, "PM2.5", "µg/m³", "18");
            Sensor(air, 2, "VOC", "ppb", "320");

            // Further sensor types
            Make("PRESSURE", "Test Luftdruck", DeviceType.PressureSensor, DeviceGroup.Outdoor, DeviceSourceType.HomeAssistant).SetSensorReading(1013, "hPa");
            Make("VOLTAGE", "Test Spannung", DeviceType.VoltageSensor, DeviceGroup.Basement, DeviceSourceType.Shelly).SetSensorReading(231.4, "V");
            Make("VALVEPOS", "Test Ventilstellung", DeviceType.ValveSensor, DeviceGroup.Bathroom, DeviceSourceType.Shelly).SetSensorReading(35, "%");
            Make("PRESENCE", "Test Präsenz", DeviceType.PresenceSensor, DeviceGroup.LivingRoom, DeviceSourceType.HomeAssistant, on: true).SetSensorText(GetLocalizedSensorValue(DeviceType.PresenceSensor, "1"));
            Make("OPENING", "Test Garagentor", DeviceType.OpeningSensor, DeviceGroup.Garage, DeviceSourceType.HomeAssistant, on: true).SetSensorText(GetLocalizedSensorValue(DeviceType.OpeningSensor, "1"));
            Make("TAMPER", "Test Sabotage", DeviceType.TamperSensor, DeviceGroup.Storage, DeviceSourceType.Shelly).SetSensorText(GetLocalizedSensorValue(DeviceType.TamperSensor, "0"));
            Make("INPUT-DIG", "Test Digitaleingang", DeviceType.InputDigital, DeviceGroup.Workshop, DeviceSourceType.Shelly, on: true).SetSensorText(GetLocalizedSensorValue(DeviceType.InputDigital, "1"));
            var analog = Make("INPUT-ANA", "Test Analogeingang", DeviceType.InputAnalog, DeviceGroup.Workshop, DeviceSourceType.Shelly);
            Sensor(analog, 0, "InputAnalog", "%", "42", isDefault: true);
            analog.SetSensorText(analog.Sensors![0].ConvertedAnalogValue);
            Make("DISTANCE", "Test Füllstand", DeviceType.DistanceSensor, DeviceGroup.Garden, DeviceSourceType.Shelly).SetSensorReading(1.24, "m");
            Make("PM25", "Test Feinstaub 2.5", DeviceType.PM25Sensor, DeviceGroup.Outdoor, DeviceSourceType.HomeAssistant).SetSensorReading(12, "µg/m³");
            Make("PM10", "Test Feinstaub 10", DeviceType.PM10Sensor, DeviceGroup.Outdoor, DeviceSourceType.HomeAssistant).SetSensorReading(21, "µg/m³");
            Make("VOC", "Test VOC", DeviceType.VOCSensor, DeviceGroup.Bedroom, DeviceSourceType.HomeAssistant).SetSensorReading(180, "ppb");
            Make("GENERIC", "Test Generischer Sensor", DeviceType.GenericSensor, DeviceGroup.Storage, DeviceSourceType.HomeAssistant).SetSensorText("Bereit");
            Make("GATEWAY", "Test Gateway", DeviceType.Gateway, DeviceGroup.Office, DeviceSourceType.Shelly);

            // Home Assistant actuators
            Ha("HA-CLIMATE", "Test Klima", DeviceType.Climate, DeviceGroup.LivingRoom, "climate.test", "heat",
                "{\"hvac_modes\":[\"off\",\"heat\",\"cool\",\"heat_cool\",\"dry\",\"fan_only\"],\"min_temp\":7,\"max_temp\":30,\"current_temperature\":21.4,\"temperature\":22}");
            Ha("HA-WATERHEATER", "Test Warmwasser", DeviceType.WaterHeater, DeviceGroup.Bathroom, "water_heater.test", "eco",
                "{\"operation_list\":[\"off\",\"eco\",\"electric\",\"heat_pump\",\"performance\"],\"operation_mode\":\"eco\",\"min_temp\":30,\"max_temp\":65,\"current_temperature\":48,\"temperature\":50}");
            Ha("HA-FAN", "Test Ventilator", DeviceType.Fan, DeviceGroup.Bedroom, "fan.test", "on",
                "{\"percentage\":60,\"oscillating\":true,\"preset_modes\":[\"auto\",\"sleep\",\"nature\"],\"preset_mode\":\"auto\"}");
            Ha("HA-HUMIDIFIER", "Test Luftbefeuchter", DeviceType.Switch, DeviceGroup.Childroom, "humidifier.test", "on",
                "{\"humidity\":50,\"current_humidity\":42,\"min_humidity\":30,\"max_humidity\":80,\"available_modes\":[\"normal\",\"eco\",\"boost\"],\"mode\":\"normal\"}");
            Ha("HA-ALARM", "Test Alarmanlage", DeviceType.Lock, DeviceGroup.Hallway, "alarm_control_panel.test", "armed_home",
                "{\"supported_features\":7}");
            Ha("HA-MEDIA", "Test Mediaplayer", DeviceType.MediaPlayer, DeviceGroup.LivingRoom, "media_player.test", "playing",
                "{\"supported_features\":30269,\"volume_level\":0.35,\"media_title\":\"Testsong\"}");
            Ha("HA-VACUUM", "Test Saugroboter", DeviceType.Vacuum, DeviceGroup.Kitchen, "vacuum.test", "docked",
                "{\"supported_features\":15900,\"battery_level\":87}");
            Ha("HA-MOWER", "Test Mähroboter", DeviceType.LawnMower, DeviceGroup.Garden, "lawn_mower.test", "docked",
                "{\"supported_features\":7}");
            Ha("HA-COVER", "Test Rollladen", DeviceType.Cover, DeviceGroup.Bedroom, "cover.test", "open",
                "{\"current_position\":70}");
            Ha("HA-LOCK", "Test Türschloss", DeviceType.Lock, DeviceGroup.Hallway, "lock.test", "locked", "{}");
            Ha("HA-VALVE", "Test Ventil", DeviceType.Valve, DeviceGroup.Garden, "valve.test", "open", "{\"current_position\":40}");
            Ha("HA-SIREN", "Test Sirene", DeviceType.Switch, DeviceGroup.Outdoor, "siren.test", "off", "{}");
            Ha("HA-SCENE", "Test Szene", DeviceType.Button, DeviceGroup.LivingRoom, "scene.test", "unknown", "{}");
            Ha("HA-SCRIPT", "Test Skript", DeviceType.Button, DeviceGroup.Office, "script.test", "off", "{}");
            Ha("HA-BUTTON", "Test Taster", DeviceType.Button, DeviceGroup.Workshop, "button.test", "unknown", "{}");

            lock (_lockObject)
            {
                _devices.RemoveAll(d => d.Identifier.StartsWith(TestDevicePrefix, StringComparison.Ordinal));
                _devices.AddRange(items);
            }
#endif
        }
    }
}
