using System.Text.Json;
using Kevsoft.WLED;
using Launcher21.Helpers;
using Launcher21.Models;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        // ── Helpers ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Maps a device brightness value to the WLED range [1..255].
        /// WLED uses 254 as "keep current"; we normalise it to 255.
        /// </summary>
        private static byte ToWledBrightness(byte brightness) =>
            (byte)Math.Clamp(brightness == 254 ? 255 : brightness, 1, 255);

        /// <summary>
        /// Ensures the network address has an http:// scheme and no trailing slash.
        /// </summary>
        private static string GetWledBaseUrl(string networkAddress) =>
            networkAddress.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? networkAddress.TrimEnd('/')
                : $"http://{networkAddress}";

        // ── Main send method ─────────────────────────────────────────────────────

        private static async Task SetWLEDDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags, CancellationToken ct = default)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(device.NetworkAddress))
                    return;

                var client = GetWLedClient(device.NetworkAddress);

                // ── CTLight (CCT strip) ──────────────────────────────────────────
                // Handles On/Off + brightness via the typed client,
                // and color temperature via raw JSON (WLED "cct" field).
                if (device.Type == DeviceType.LightCT)
                {
                    await client.UpdateState(update =>
                    {
                        if (device.On) update.TurnOn(); else update.TurnOff();
                        if (changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                            update.Brightness(ToWledBrightness(device.LightBrightness));
                    }).ConfigureAwait(false);

                    if (device.On && changeFlags.HasFlag(DeviceChangeFlags.ColorTemperature) && device.LightColorTemperature > 0)
                    {
                        const double MiredMin = 153.0;
                        const double MiredMax = 500.0;
                        int cct = Math.Clamp(
                            (int)Math.Round((MiredMax - device.LightColorTemperature) / (MiredMax - MiredMin) * 255),
                            0, 255);
                        var payload = new { seg = new[] { new { id = 0, cct } } };
                        var json = JsonSerializer.Serialize(payload);
                        var content = new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json");
                        await _sharedHttpClient
                            .PostAsync($"{GetWledBaseUrl(device.NetworkAddress)}/json/state", content, ct)
                            .ConfigureAwait(false);
                    }
                    return;
                }

                // ── Preset ───────────────────────────────────────────────────────
                if (device.On && changeFlags.HasFlag(DeviceChangeFlags.Preset) && device.LightPreset >= 1)
                {
                    await client.UpdateState(update =>
                    {
                        update.On(device.On);
                        if (changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                            update.Brightness(ToWledBrightness(device.LightBrightness));
                        update.Preset(device.LightPreset);
                    }).ConfigureAwait(false);
                    return;
                }

                // ── Color / Effect ───────────────────────────────────────────────
                // Uses raw JSON to avoid dependency on internal builder API shapes.
                if (device.On && (changeFlags.HasFlag(DeviceChangeFlags.Color) || changeFlags.HasFlag(DeviceChangeFlags.Effect)))
                {
                    var seg = new Dictionary<string, object> { ["id"] = 0 };

                    if (changeFlags.HasFlag(DeviceChangeFlags.Color))
                        seg["col"] = new int[][]
                        {
                            [device.LightColor.R,          device.LightColor.G,          device.LightColor.B,          Math.Clamp(device.LightWhiteIntensity,          0, 255)],
                            [device.LightSecondaryColor.R, device.LightSecondaryColor.G, device.LightSecondaryColor.B, Math.Clamp(device.LightSecondaryWhiteIntensity, 0, 255)],
                            [0, 0, 0, 0]
                        };

                    if (changeFlags.HasFlag(DeviceChangeFlags.Effect))
                        {
                            seg["fx"] = device.LightEffect;
                            seg["sx"] = (int)Math.Round(LightEffectEngine.SpeedFraction * 255);
                        }

                    var top = new Dictionary<string, object>
                    {
                        ["on"]  = device.On,
                        ["tt"]  = 0,
                        ["seg"] = new[] { seg }
                    };
                    if (changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                        top["bri"] = ToWledBrightness(device.LightBrightness);

                    var json = JsonSerializer.Serialize(top);
                    var content = new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json");
                    await _sharedHttpClient
                        .PostAsync($"{GetWledBaseUrl(device.NetworkAddress)}/json/state", content, ct)
                        .ConfigureAwait(false);
                    return;
                }

                // ── On/Off + brightness only ─────────────────────────────────────
                var onOffTop = new Dictionary<string, object> { ["on"] = device.On, ["tt"] = 0 };
                if (changeFlags.HasFlag(DeviceChangeFlags.Brightness))
                    onOffTop["bri"] = ToWledBrightness(device.LightBrightness);
                var onOffContent = new System.Net.Http.StringContent(JsonSerializer.Serialize(onOffTop), System.Text.Encoding.UTF8, "application/json");
                await _sharedHttpClient
                    .PostAsync($"{GetWledBaseUrl(device.NetworkAddress)}/json/state", onOffContent, ct)
                    .ConfigureAwait(false);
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
