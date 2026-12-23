namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Zuordnung der Matter-Device-Type-ID (TXT-Key DT) zu einer lesbaren Bezeichnung.</summary>
    public static class MatterDeviceTypes
    {
        public static bool TryGetName(uint deviceType, out string name)
        {
            int resourceId = deviceType switch
            {
                0x000A => Resource.String.MatterTypeDoorLock,
                0x000E => Resource.String.MatterTypeBridge,
                0x000F => Resource.String.MatterTypeButton,
                0x0015 => Resource.String.MatterTypeContactSensor,
                0x0017 => Resource.String.MatterTypeSolarInverter,
                0x0018 => Resource.String.MatterTypeBatteryStorage,
                0x0073 => Resource.String.MatterTypeWasher,
                0x0075 => Resource.String.MatterTypeDishwasher,
                0x007C => Resource.String.MatterTypeDryer,
                0x0078 => Resource.String.MatterTypeCooktop,
                0x0079 => Resource.String.MatterTypeMicrowave,
                0x007B => Resource.String.MatterTypeOven,
                0x050C => Resource.String.MatterTypeEVSE,
                0x0022 => Resource.String.MatterTypeSpeaker,
                0x0028 => Resource.String.MatterTypeVideoPlayer,
                0x002B => Resource.String.MatterTypeFan,
                0x0043 => Resource.String.MatterTypeWaterLeakSensor,
                0x0076 => Resource.String.MatterTypeSmokeSensor,
                0x0100 => Resource.String.MatterTypeLight,
                0x0101 => Resource.String.MatterTypeDimmableLight,
                0x010A => Resource.String.MatterTypeOutlet,
                0x010B => Resource.String.MatterTypeDimmableOutlet,
                0x010C => Resource.String.MatterTypeColorTemperatureLight,
                0x010D => Resource.String.MatterTypeColorLight,
                0x0103 => Resource.String.MatterTypeLightSwitch,
                0x0104 => Resource.String.MatterTypeDimmer,
                0x0107 => Resource.String.MatterTypeMotionSensor,
                0x0202 => Resource.String.MatterTypeCover,
                0x0301 => Resource.String.MatterTypeThermostat,
                0x0302 => Resource.String.MatterTypeTemperatureSensor,
                0x0307 => Resource.String.MatterTypeHumiditySensor,
                _ => 0
            };

            if (deviceType != 0 && resourceId != 0)
            {
                name = Android.App.Application.Context.Resources?.GetString(resourceId) ?? string.Empty;
                return !string.IsNullOrEmpty(name);
            }
            name = string.Empty;
            return false;
        }
    }
}
