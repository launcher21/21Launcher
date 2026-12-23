using Android.Content;

namespace Launcher21.Models.Devices;

internal static class DeviceTypeNames
{
    internal static string Get(Context context, DeviceType type)
    {
        int resource = type switch
        {
            DeviceType.Light => Resource.String.DeviceTypeLight,
            DeviceType.LightWhite => Resource.String.DeviceTypeLightWhite,
            DeviceType.LightCT => Resource.String.DeviceTypeLightCT,
            DeviceType.LightRGB => Resource.String.DeviceTypeLightRGB,
            DeviceType.LightRGBW => Resource.String.DeviceTypeLightRGBW,
            DeviceType.LightRGBCT => Resource.String.DeviceTypeLightRGBCT,
            DeviceType.Dimmer => Resource.String.DeviceTypeDimmer,
            DeviceType.Bulb => Resource.String.DeviceTypeBulb,
            DeviceType.Switch => Resource.String.DeviceTypeSwitch,
            DeviceType.Relay => Resource.String.DeviceTypeRelay,
            DeviceType.Plug => Resource.String.DeviceTypePlug,
            DeviceType.EnergyMeter => Resource.String.DeviceTypeEnergyMeter,
            DeviceType.PowerMeter => Resource.String.DeviceTypePowerMeter,
            DeviceType.VoltageSensor => Resource.String.DeviceTypeVoltageSensor,
            DeviceType.BatterySensor => Resource.String.DeviceTypeBatterySensor,
            DeviceType.TemperatureSensor => Resource.String.DeviceTypeTemperatureSensor,
            DeviceType.HumiditySensor => Resource.String.DeviceTypeHumiditySensor,
            DeviceType.PressureSensor => Resource.String.DeviceTypePressureSensor,
            DeviceType.TRV => Resource.String.DeviceTypeTRV,
            DeviceType.Climate => Resource.String.DeviceTypeClimate,
            DeviceType.WaterHeater => Resource.String.DeviceTypeWaterHeater,
            DeviceType.Fan => Resource.String.DeviceTypeFan,
            DeviceType.ValveSensor => Resource.String.DeviceTypeValveSensor,
            DeviceType.MotionSensor => Resource.String.DeviceTypeMotionSensor,
            DeviceType.PresenceSensor => Resource.String.DeviceTypePresenceSensor,
            DeviceType.DoorWindowSensor => Resource.String.DeviceTypeDoorWindowSensor,
            DeviceType.OpeningSensor => Resource.String.DeviceTypeOpeningSensor,
            DeviceType.FloodSensor => Resource.String.DeviceTypeFloodSensor,
            DeviceType.SmokeSensor => Resource.String.DeviceTypeSmokeSensor,
            DeviceType.TamperSensor => Resource.String.DeviceTypeTamperSensor,
            DeviceType.IlluminanceSensor => Resource.String.DeviceTypeIlluminanceSensor,
            DeviceType.Button => Resource.String.DeviceTypeButton,
            DeviceType.InputDigital => Resource.String.DeviceTypeInputDigital,
            DeviceType.InputAnalog => Resource.String.DeviceTypeInputAnalog,
            DeviceType.DistanceSensor => Resource.String.DeviceTypeDistanceSensor,
            DeviceType.Universal => Resource.String.DeviceTypeUniversal,
            DeviceType.Gateway => Resource.String.DeviceTypeGateway,
            DeviceType.GenericSensor => Resource.String.DeviceTypeGenericSensor,
            DeviceType.Cover => Resource.String.MatterTypeCover,
            DeviceType.CO2Sensor => Resource.String.DevicesCO2,
            DeviceType.PM25Sensor => Resource.String.DevicesPM25,
            DeviceType.PM10Sensor => Resource.String.DevicesPM10,
            DeviceType.VOCSensor => Resource.String.DevicesVOC,
            DeviceType.ProblemSensor => Resource.String.DevicesProblem,
            DeviceType.Lock => Resource.String.DeviceTypeLock,
            DeviceType.Valve => Resource.String.DeviceTypeValve,
            DeviceType.MediaPlayer => Resource.String.DeviceTypeMediaPlayer,
            DeviceType.TV => Resource.String.DeviceTypeTV,
            DeviceType.Speaker => Resource.String.DeviceTypeSpeaker,
            DeviceType.Vacuum => Resource.String.DeviceTypeVacuum,
            DeviceType.LawnMower => Resource.String.DeviceTypeLawnMower,
            DeviceType.Camera => Resource.String.DeviceTypeCamera,
            DeviceType.Geofence => Resource.String.DeviceTypeGeofence,
            DeviceType.EnergyFlow => Resource.String.DeviceTypeEnergyFlow,
            DeviceType.EnergyConsumption => Resource.String.DeviceTypeEnergyConsumption,
            DeviceType.Router => Resource.String.DeviceTypeRouter,
            DeviceType.ConnectivitySensor => Resource.String.Connectivity,
            DeviceType.MobileDevice => Resource.String.DeviceTypeMobile,
            DeviceType.Wallbox => Resource.String.DeviceTypeWallbox,
            DeviceType.SolarInverter => Resource.String.DeviceTypeSolarInverter,
            DeviceType.BatteryStorage => Resource.String.DeviceTypeBatteryStorage,
            DeviceType.Appliance => Resource.String.DeviceTypeAppliance,
            DeviceType.RemainingSensor => Resource.String.DevicesRemaining,
            DeviceType.ChargingSensor => Resource.String.DevicesCharging,
            _ => Resource.String.DeviceTypeUnknown
        };
        return context.GetString(resource);
    }
}
