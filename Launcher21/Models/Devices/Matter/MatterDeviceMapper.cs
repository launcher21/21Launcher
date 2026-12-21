namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Bildet Matter-Geräte auf die bestehenden Launcher21-Gerätetypen ab.</summary>
    public static class MatterDeviceMapper
    {
        public const ushort ColorCapHueSaturation = 0x01;
        public const ushort ColorCapXy = 0x08;
        public const ushort ColorCapColorTemperature = 0x10;

        public static DeviceType ToDeviceType(MatterDeviceKind kind, IReadOnlyCollection<uint> serverClusters, ushort? colorCapabilities = null, IReadOnlyCollection<uint>? deviceTypes = null)
        {
            if (deviceTypes is { Count: > 0 })
            {
                if (deviceTypes.Contains(MatterDeviceTypeId.Evse)) return DeviceType.Wallbox;
                if (deviceTypes.Contains(MatterDeviceTypeId.SolarPower)) return DeviceType.SolarInverter;
                if (deviceTypes.Contains(MatterDeviceTypeId.BatteryStorage)) return DeviceType.BatteryStorage;
                if (deviceTypes.Contains(MatterDeviceTypeId.LaundryWasher) || deviceTypes.Contains(MatterDeviceTypeId.LaundryDryer)
                    || deviceTypes.Contains(MatterDeviceTypeId.Dishwasher) || deviceTypes.Contains(MatterDeviceTypeId.Oven) || deviceTypes.Contains(MatterDeviceTypeId.Microwave) || deviceTypes.Contains(MatterDeviceTypeId.Cooktop)) return DeviceType.Appliance;
                if (deviceTypes.Contains(MatterDeviceTypeId.WaterLeakDetector)) return DeviceType.FloodSensor;
                if (deviceTypes.Contains(MatterDeviceTypeId.ContactSensor)) return DeviceType.DoorWindowSensor;
                if (deviceTypes.Contains(MatterDeviceTypeId.SmokeCoAlarm)) return DeviceType.SmokeSensor;
                if (deviceTypes.Contains(MatterDeviceTypeId.Thermostat)) return DeviceType.TRV;
                if (deviceTypes.Contains(MatterDeviceTypeId.PressureSensor)) return DeviceType.PressureSensor;
                if (deviceTypes.Contains(MatterDeviceTypeId.GenericSwitch)) return DeviceType.Button;
                if (deviceTypes.Contains(MatterDeviceTypeId.OnOffPlug)) return DeviceType.Plug;
                if (deviceTypes.Contains(MatterDeviceTypeId.DimmablePlug)) return DeviceType.Dimmer;
            }

            switch (kind)
            {
                case MatterDeviceKind.Switch:
                    return DeviceType.Switch;

                case MatterDeviceKind.Light:
                    bool color = serverClusters.Contains(MatterClusterId.ColorControl);
                    bool level = serverClusters.Contains(MatterClusterId.LevelControl);
                    if (color)
                    {
                        if (colorCapabilities is null) return DeviceType.LightRGBCT;
                        bool hs = (colorCapabilities.Value & (ColorCapHueSaturation | ColorCapXy)) != 0;
                        bool ct = (colorCapabilities.Value & ColorCapColorTemperature) != 0;
                        if (hs && ct) return DeviceType.LightRGBCT;
                        if (hs) return DeviceType.LightRGB;
                        if (ct) return DeviceType.LightCT;
                    }
                    return level ? DeviceType.Dimmer : DeviceType.Light;

                case MatterDeviceKind.Sensor:
                    if (serverClusters.Contains(MatterClusterId.SmokeCoAlarm)) return DeviceType.SmokeSensor;
                    if (serverClusters.Contains(MatterClusterId.Thermostat)) return DeviceType.TRV;
                    if (serverClusters.Contains(MatterClusterId.TemperatureMeasurement)) return DeviceType.TemperatureSensor;
                    if (serverClusters.Contains(MatterClusterId.RelativeHumidityMeasurement)) return DeviceType.HumiditySensor;
                    if (serverClusters.Contains(MatterClusterId.OccupancySensing)) return DeviceType.MotionSensor;
                    if (serverClusters.Contains(MatterClusterId.IlluminanceMeasurement)) return DeviceType.IlluminanceSensor;
                    if (serverClusters.Contains(MatterClusterId.PressureMeasurement)) return DeviceType.PressureSensor;
                    if (serverClusters.Contains(MatterClusterId.BooleanState)) return DeviceType.OpeningSensor;
                    if (serverClusters.Contains(MatterClusterId.Switch)) return DeviceType.Button;
                    return DeviceType.GenericSensor;

                case MatterDeviceKind.Cover:
                    return DeviceType.Cover;

                case MatterDeviceKind.Lock:
                    return DeviceType.Lock;

                case MatterDeviceKind.Valve:
                    return DeviceType.Valve;

                case MatterDeviceKind.Fan:
                    return DeviceType.Fan;

                default:
                    return DeviceType.Unknown;
            }
        }
    }
}
