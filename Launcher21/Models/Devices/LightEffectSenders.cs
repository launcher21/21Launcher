namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Source-specific sender for custom light effects.
    /// New integrations register an implementation in <see cref="LightEffectEngine"/>.
    /// </summary>
    internal interface ILightEffectSender
    {
        DeviceSourceType SourceType { get; }
        Task SendColorAsync(DeviceItem device, int hue, byte saturation, int transitionTime);
        Task SendBrightnessAsync(DeviceItem device, int brightness, int transitionTime);
        Task SendColorWithBrightnessAsync(DeviceItem device, int hue, byte saturation, int brightness, int transitionTime);
    }

    public static partial class LightEffectEngine
    {
        private static readonly Dictionary<DeviceSourceType, ILightEffectSender> _effectSenders = new ILightEffectSender[]
        {
            new PhilipsHueEffectSender(),
            new WledEffectSender(),
            new MatterEffectSender(),
            new GoveeBleEffectSender(),
            new GoveeEffectSender(),
            new WizEffectSender(),
            new HomeAssistantEffectSender()
        }.ToDictionary(s => s.SourceType);

        private static ILightEffectSender? GetEffectSender(DeviceItem device) =>
            _effectSenders.TryGetValue(device.SourceType, out var sender) ? sender : null;

        private sealed class PhilipsHueEffectSender : ILightEffectSender
        {
            public DeviceSourceType SourceType => DeviceSourceType.PhilipsHue;

            public Task SendColorAsync(DeviceItem device, int hue, byte saturation, int transitionTime)
            {
                var xy = DevicesDataPhilipsHue.HueSatToXY(hue, saturation);
                return DevicesDataPhilipsHue.PutLightState(device,
                    DevicesDataPhilipsHue.BuildLightState(on: true, xy: xy, durationMs: transitionTime * 100));
            }

            public Task SendBrightnessAsync(DeviceItem device, int brightness, int transitionTime)
            {
                int bri = (int)ScaleGoveeBrightness(device, brightness);
                return DevicesDataPhilipsHue.PutLightState(device,
                    DevicesDataPhilipsHue.BuildLightState(on: true, brightness254: bri, durationMs: transitionTime * 100));
            }

            public Task SendColorWithBrightnessAsync(DeviceItem device, int hue, byte saturation, int brightness, int transitionTime)
            {
                int bri = (int)ScaleGoveeBrightness(device, brightness);
                var xy = DevicesDataPhilipsHue.HueSatToXY(hue, saturation);
                return DevicesDataPhilipsHue.PutLightState(device,
                    DevicesDataPhilipsHue.BuildLightState(on: true, brightness254: bri, xy: xy, durationMs: transitionTime * 100));
            }
        }

        private sealed class WledEffectSender : ILightEffectSender
        {
            public DeviceSourceType SourceType => DeviceSourceType.WLED;

            public async Task SendColorAsync(DeviceItem device, int hue, byte saturation, int transitionTime)
            {
                var (r, g, b) = HsvToRgb(hue, saturation);
                if (device.DdpSection >= 0)
                {
                    WledDdp.SetColor(device, r, g, b, null, transitionTime);
                    return;
                }
                int segId = device.SegmentIndex >= 0 ? device.SegmentIndex : 0;
                string json = $"{{\"on\":true,\"seg\":[{{\"id\":{segId},\"col\":[[{r},{g},{b}]],\"fx\":0}}],\"tt\":{transitionTime}}}";
                await SendWledState(device, json);
            }

            public async Task SendBrightnessAsync(DeviceItem device, int brightness, int transitionTime)
            {
                int bri = (int)ScaleGoveeBrightness(device, brightness);
                if (device.DdpSection >= 0)
                {
                    WledDdp.SetBrightness(device, bri, transitionTime);
                    return;
                }
                int wledBri = bri == 254 ? 255 : bri;
                string json = device.SegmentIndex >= 0
                    ? $"{{\"on\":true,\"seg\":[{{\"id\":{device.SegmentIndex},\"on\":true,\"bri\":{wledBri}}}],\"tt\":{transitionTime}}}"
                    : $"{{\"on\":true,\"bri\":{wledBri},\"tt\":{transitionTime}}}";
                await SendWledState(device, json);
            }

            public async Task SendColorWithBrightnessAsync(DeviceItem device, int hue, byte saturation, int brightness, int transitionTime)
            {
                var (r, g, b) = HsvToRgb(hue, saturation);
                int bri = (int)ScaleGoveeBrightness(device, brightness);
                if (device.DdpSection >= 0)
                {
                    WledDdp.SetColor(device, r, g, b, bri, transitionTime);
                    return;
                }
                int wledBri = bri == 254 ? 255 : bri;
                string json = device.SegmentIndex >= 0
                    ? $"{{\"on\":true,\"seg\":[{{\"id\":{device.SegmentIndex},\"on\":true,\"bri\":{wledBri},\"col\":[[{r},{g},{b}]],\"fx\":0}}],\"tt\":{transitionTime}}}"
                    : $"{{\"on\":true,\"bri\":{wledBri},\"seg\":[{{\"id\":0,\"col\":[[{r},{g},{b}]],\"fx\":0}}],\"tt\":{transitionTime}}}";
                await SendWledState(device, json);
            }
        }

        private sealed class HomeAssistantEffectSender : ILightEffectSender
        {
            public DeviceSourceType SourceType => DeviceSourceType.HomeAssistant;

            public Task SendColorAsync(DeviceItem device, int hue, byte saturation, int transitionTime) =>
                DataPoolDevices.SendHomeAssistantEffectColorAsync(device, hue, saturation, null, transitionTime);

            public Task SendBrightnessAsync(DeviceItem device, int brightness, int transitionTime) =>
                DataPoolDevices.SendHomeAssistantEffectColorAsync(device, null, null, (int)ScaleGoveeBrightness(device, brightness), transitionTime);

            public Task SendColorWithBrightnessAsync(DeviceItem device, int hue, byte saturation, int brightness, int transitionTime) =>
                DataPoolDevices.SendHomeAssistantEffectColorAsync(device, hue, saturation, (int)ScaleGoveeBrightness(device, brightness), transitionTime);
        }

        private sealed class MatterEffectSender : ILightEffectSender
        {
            public DeviceSourceType SourceType => DeviceSourceType.Matter;

            public Task SendColorAsync(DeviceItem device, int hue, byte saturation, int transitionTime) =>
                DataPoolDevices.SendMatterEffectColorAsync(device, hue, saturation, null, transitionTime);

            public Task SendBrightnessAsync(DeviceItem device, int brightness, int transitionTime)
            {
                var c = device.LightColor;
                float[] hsv = new float[3];
                Android.Graphics.Color.ColorToHSV(c, hsv);
                return DataPoolDevices.SendMatterEffectColorAsync(device, (int)(hsv[0] / 360f * 65535f), (byte)Math.Clamp(hsv[1] * 254f, 0, 254), Math.Clamp(brightness, 1, 254), transitionTime);
            }

            public Task SendColorWithBrightnessAsync(DeviceItem device, int hue, byte saturation, int brightness, int transitionTime) =>
                DataPoolDevices.SendMatterEffectColorAsync(device, hue, saturation, Math.Clamp(brightness, 1, 254), transitionTime);
        }

        private sealed class GoveeBleEffectSender : ILightEffectSender
        {
            public DeviceSourceType SourceType => DeviceSourceType.GoveeBle;

            public Task SendColorAsync(DeviceItem device, int hue, byte saturation, int transitionTime)
            {
                var (r, g, b) = HsvToRgb(hue, saturation);
                return SendGoveeBleColor(device, r, g, b, null);
            }

            public Task SendBrightnessAsync(DeviceItem device, int brightness, int transitionTime)
            {
                if (device.SegmentIndex >= 0)
                    return SendGoveeBleColor(device, device.LightColor.R, device.LightColor.G, device.LightColor.B, Math.Clamp(brightness, 1, 254));
                return SendGoveeBlePackets(device, GoveeBle.BrightnessPacket(ScaleGoveeBrightness(device, brightness)));
            }

            public Task SendColorWithBrightnessAsync(DeviceItem device, int hue, byte saturation, int brightness, int transitionTime)
            {
                var (r, g, b) = HsvToRgb(hue, saturation);
                return SendGoveeBleColor(device, r, g, b, Math.Clamp(brightness, 1, 254));
            }
        }

        private sealed class WizEffectSender : ILightEffectSender
        {
            public DeviceSourceType SourceType => DeviceSourceType.Wiz;

            public Task SendColorAsync(DeviceItem device, int hue, byte saturation, int transitionTime)
            {
                var (r, g, b) = HsvToRgb(hue, saturation);
                return DataPoolDevices.SendWizColorAsync(device, r, g, b, null);
            }

            public Task SendBrightnessAsync(DeviceItem device, int brightness, int transitionTime) =>
                DataPoolDevices.SendWizBrightnessAsync(device, brightness);

            public Task SendColorWithBrightnessAsync(DeviceItem device, int hue, byte saturation, int brightness, int transitionTime)
            {
                var (r, g, b) = HsvToRgb(hue, saturation);
                return DataPoolDevices.SendWizColorAsync(device, r, g, b, brightness);
            }
        }

        private sealed class GoveeEffectSender : ILightEffectSender
        {
            public DeviceSourceType SourceType => DeviceSourceType.Govee;

            public async Task SendColorAsync(DeviceItem device, int hue, byte saturation, int transitionTime)
            {
                var (r, g, b) = HsvToRgb(hue, saturation);
                if (device.SegmentIndex >= 0)
                {
                    await SendGoveeLanSegment(device, r, g, b, null);
                    return;
                }
                await SendGoveeLanColor(device, r, g, b);
            }

            public async Task SendBrightnessAsync(DeviceItem device, int brightness, int transitionTime)
            {
                if (device.SegmentIndex >= 0)
                {
                    await SendGoveeLanSegment(device, device.LightColor.R, device.LightColor.G, device.LightColor.B, Math.Clamp(brightness, 1, 254));
                    return;
                }
                await SendGoveeLanBrightness(device, brightness);
            }

            public async Task SendColorWithBrightnessAsync(DeviceItem device, int hue, byte saturation, int brightness, int transitionTime)
            {
                var (r, g, b) = HsvToRgb(hue, saturation);
                if (device.SegmentIndex >= 0)
                {
                    await SendGoveeLanSegment(device, r, g, b, Math.Clamp(brightness, 1, 254));
                    return;
                }
                await SendGoveeLanBrightness(device, brightness);
                await SendGoveeLanColor(device, r, g, b);
            }
        }
    }
}
