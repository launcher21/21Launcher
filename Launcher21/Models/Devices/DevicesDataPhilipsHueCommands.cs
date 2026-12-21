using Launcher21.Models;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Philips Hue command execution (partial class for DataPoolDevices)
    /// </summary>
    public static partial class DataPoolDevices
    {
        /// <summary>
        /// Sends pending state changes to a Philips Hue light.
        /// Called when device properties (On, Brightness, Color) have been changed locally.
        /// </summary>
        private static async Task SetPhilipsHueDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags, CancellationToken ct = default)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey) || string.IsNullOrEmpty(device.HueLightId))
                    return;
                if (IsHueSensor(device))
                    return;

                // Hue Scene activation: when a preset (scene) is selected, recall it via the v2 scene resource
                if (changeFlags.HasFlag(DeviceChangeFlags.Preset) && device.On && device.LightPreset > 0)
                {
                    var scene = device.Presets.FirstOrDefault(p => p.Id == device.LightPreset);
                    if (scene?.SceneId is not null)
                    {
                        if (scene.IsDynamic)
                        {
                            if (DevicesDataPhilipsHue.ShouldRecallDynamicScene(scene.SceneId))
                                await DevicesDataPhilipsHue.ActivateScene(device, scene.SceneId, ct, dynamic: true).ConfigureAwait(false);
                        }
                        else
                            await DevicesDataPhilipsHue.ActivateSceneForLight(device, scene.SceneId, ct).ConfigureAwait(false);
                        return;
                    }
                }

                // Always include power state (Hue API needs to know on/off for any command)
                int? brightness = null;
                int? mirek = null;
                (double x, double y)? xy = null;

                // Only include brightness when it was explicitly changed
                if (changeFlags.HasFlag(DeviceChangeFlags.Brightness) && device.On && device.LightBrightness >= 1)
                {
                    brightness = Math.Clamp((int)device.LightBrightness, 1, 254);
                }

                // Only include color when it was explicitly changed
                if (device.On && (changeFlags.HasFlag(DeviceChangeFlags.Color) || changeFlags.HasFlag(DeviceChangeFlags.ColorTemperature)))
                {
                    if (changeFlags.HasFlag(DeviceChangeFlags.ColorTemperature) && device.Type is (DeviceType.LightCT or DeviceType.LightRGBCT))
                    {
                        if (device.LightColorTemperature > 0)
                            mirek = Math.Clamp(device.LightColorTemperature, 153, 500);
                    }
                    else if (changeFlags.HasFlag(DeviceChangeFlags.Color) && device.LightColor != Android.Graphics.Color.Transparent)
                    {
                        xy = DevicesDataPhilipsHue.RGBtoXY(device.LightColor);
                    }
                }

                // Send single API request with only the changed properties (power state is always included)
                var state = DevicesDataPhilipsHue.BuildLightState(on: device.On, brightness254: brightness, xy: xy, mirek: mirek);
                await DevicesDataPhilipsHue.PutLightState(device, state, ct).ConfigureAwait(false);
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
    }
}
