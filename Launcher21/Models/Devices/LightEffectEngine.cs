using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Custom light effect IDs (negative to avoid collision with WLED built-in effect IDs)
    /// </summary>
    public enum LightCustomEffect
    {
        None = 0,
        RainbowCycle = -1,
        ColorBreathing = -2,
        CandleFlicker = -3,
        Sunset = -4,
        OceanWave = -5,
        NorthernLights = -6,
        Fireplace = -7,
        ColorJump = -8,
        StrobeSoft = -9,
        SunriseWakeUp = -10,
        ColorDrift = -11,
        PulseSync = -12,
        Lava = -13,
        Fireflies = -14,
        Miami = -15,
        Synthwave = -16,
        SunsetBeach = -17
    }

    /// <summary>
    /// Software-driven effect engine for Philips Hue and WLED lights.
    /// Runs a background loop that calculates and sends color commands
    /// to create effects not natively supported by the device firmware.
    /// </summary>
    public static partial class LightEffectEngine
    {
        /// <summary>
        /// Effects that only need brightness and therefore also make sense for white-only / color-temperature lights.
        /// </summary>
        private static readonly HashSet<LightCustomEffect> _brightnessEffects =
        [
            LightCustomEffect.ColorBreathing,
            LightCustomEffect.CandleFlicker,
            LightCustomEffect.StrobeSoft,
            LightCustomEffect.SunriseWakeUp,
            LightCustomEffect.Fireflies,
            LightCustomEffect.PulseSync
        ];

        private const string SpeedStorageKey = "LightEffectSpeed";
        private static double _effectSpeed = 0;

        /// <summary>
        /// Speed multiplier for the internal effects (0.25 = slow, 1 = default, 4 = fast).
        /// </summary>
        public static double EffectSpeed
        {
            get
            {
                if (_effectSpeed <= 0)
                {
                    try { _effectSpeed = Math.Clamp(new SimpleStorage("UserSettings").Get(SpeedStorageKey, 1.0), MinSpeed, MaxSpeed); }
                    catch (Exception) { _effectSpeed = 1.0; }
                }
                return _effectSpeed;
            }
            set
            {
                _effectSpeed = Math.Clamp(value, MinSpeed, MaxSpeed);
                try { new SimpleStorage("UserSettings").Put(SpeedStorageKey, _effectSpeed); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        private static Task Wait(int ms, CancellationToken token) =>
            Task.Delay(ms <= 30 ? ms : Math.Max(30, (int)(ms / EffectSpeed)), token);

        private static int ScaleTransition(int transitionTime) =>
            Math.Max(1, (int)Math.Round(transitionTime / EffectSpeed));

        public static bool IsColorLight(DeviceItem light) => light.Type is not (DeviceType.LightWhite or DeviceType.LightCT);

        public const string SpeedItemKey = "speed";

        private const double MinSpeed = 0.05;
        private const double MaxSpeed = 2.0;
        private const int SpeedLevels = 10;

        private static double SpeedFromLevel(int level) =>
            MinSpeed * Math.Pow(MaxSpeed / MinSpeed, (Math.Clamp(level, 1, SpeedLevels) - 1) / (double)(SpeedLevels - 1));

        private static int LevelFromSpeed(double speed) =>
            Math.Clamp((int)Math.Round(Math.Log(Math.Clamp(speed, MinSpeed, MaxSpeed) / MinSpeed) / Math.Log(MaxSpeed / MinSpeed) * (SpeedLevels - 1)) + 1, 1, SpeedLevels);

        /// <summary>Current speed level as fraction 0..1 (for WLED sx / Hue scene speed).</summary>
        public static double SpeedFraction => (LevelFromSpeed(EffectSpeed) - 1) / (double)(SpeedLevels - 1);

        public static Android.Views.View CreateSpeedView(Android.Content.Context context)
        {
            const int Max = SpeedLevels - 1;
            var layout = new Android.Widget.LinearLayout(context) { Orientation = Android.Widget.Orientation.Vertical };
            int pad = (int)(8 * context.Resources!.DisplayMetrics!.Density);
            layout.SetPadding(pad * 2, pad, pad * 2, pad);

            var label = new Android.Widget.TextView(context) { Gravity = Android.Views.GravityFlags.Center };
            var seek = new Android.Widget.SeekBar(context) { Max = Max };
            seek.Progress = LevelFromSpeed(EffectSpeed) - 1;
            label.Text = $"{context.GetString(Resource.String.EffectSpeed)}: {seek.Progress + 1}";
            seek.ProgressChanged += (s, e) =>
            {
                label.Text = $"{context.GetString(Resource.String.EffectSpeed)}: {e.Progress + 1}";
                if (e.FromUser) EffectSpeed = SpeedFromLevel(e.Progress + 1);
            };
            layout.AddView(label);
            layout.AddView(seek);
            AppLayout.AppLayoutApply(layout);
            return layout;
        }

        /// <summary>
        /// Dialog with a speed slider (level 1 = very slow, 10 = fast); changes apply live to running effects.
        /// </summary>
        public static void ShowSpeedDialog(Android.App.Activity activity)
        {
            new Android.App.AlertDialog.Builder(activity)
                .SetTitle(activity.GetString(Resource.String.EffectSpeed))!
                .SetView(CreateSpeedView(activity))!
                .SetPositiveButton(Android.Resource.String.Ok, (s, e) => { })!
                .Show();
        }

        public static bool IsEffectSupported(LightCustomEffect effect, DeviceItem light)
            => effect == LightCustomEffect.None || IsColorLight(light) || _brightnessEffects.Contains(effect);

        public static bool IsEffectSupported(LightCustomEffect effect, IEnumerable<DeviceItem> lights)
            => effect == LightCustomEffect.None || lights.Any(l => IsEffectSupported(effect, l));

        private sealed class EffectSession
        {
            public required LightCustomEffect Effect { get; init; }
            public required List<DeviceItem> Lights { get; init; }
            public CancellationTokenSource Cts { get; } = new();
        }

        private static readonly object _lock = new();
        // Maximum brightness per device while an effect runs (set by the brightness slider)
        private static readonly Dictionary<string, byte> _maxBrightness = [];
        private static readonly List<EffectSession> _sessions = [];
        private static readonly AsyncLocal<EffectSession?> _current = new();

        // Lights of the session the calling effect loop belongs to
        private static List<DeviceItem> _effectLights => _current.Value?.Lights ?? [];

        // Shared HttpClient for all WLED/Hue light effect requests
        private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromMilliseconds(3000) };

        /// <summary>
        /// Currently active effect (None if no effect is running)
        /// </summary>
        public static LightCustomEffect ActiveEffect
        {
            get { lock (_lock) { return _sessions.Count > 0 ? _sessions[^1].Effect : LightCustomEffect.None; } }
        }

        /// <summary>
        /// Whether a software effect is currently controlling the given device
        /// (device brightness reported back by the device must then be ignored).
        /// </summary>
        public static bool IsEffectActiveFor(DeviceItem device)
        {
            lock (_lock)
            {
                return _sessions.Any(s => !s.Cts.IsCancellationRequested &&
                    s.Lights.Any(l => l.ID == device.ID || l.ParentId == device.ID));
            }
        }

        /// <summary>
        /// Whether an effect is currently running
        /// </summary>
        public static bool IsRunning
        {
            get { lock (_lock) { return _sessions.Any(s => !s.Cts.IsCancellationRequested); } }
        }

        /// <summary>
        /// Starts a custom light effect on the given lights.
        /// Lights are ordered by SortPosition — each gets a phase offset in the color wheel.
        /// </summary>
        public static void StartEffect(LightCustomEffect effect, List<DeviceItem> lights)
        {
            if (lights.Count == 0) return;

            if (effect == LightCustomEffect.None)
            {
                StopEffect(lights);
                return;
            }

            foreach (var light in lights.Where(l => !l.On))
                DataPoolDevices.SetPower(light.ID, true);

            var session = new EffectSession
            {
                Effect = effect,
                Lights = ExpandSegments(lights.OrderBy(l => l.SortPosition))
            };

            lock (_lock)
            {
                DetachLights(session.Lights);
                foreach (var l in lights)
                    _maxBrightness[l.ID] = l.LightBrightness;
                _sessions.Add(session);
            }
            DataPoolDevices.NotifyItemsBulkUpdated();

            var token = session.Cts.Token;
            _current.Value = session;

            _ = Task.Run(async () =>
            {
                try
                {
                    await ExpandDynamicSegments(session);
                    switch (effect)
                    {
                        case LightCustomEffect.RainbowCycle:
                            await RunRainbowCycle(token);
                            break;
                        case LightCustomEffect.ColorBreathing:
                            await RunColorBreathing(token);
                            break;
                        case LightCustomEffect.CandleFlicker:
                            await RunCandleFlicker(token);
                            break;
                        case LightCustomEffect.Sunset:
                            await RunSunset(token);
                            break;
                        case LightCustomEffect.OceanWave:
                            await RunOceanWave(token);
                            break;
                        case LightCustomEffect.NorthernLights:
                            await RunNorthernLights(token);
                            break;
                        case LightCustomEffect.Fireplace:
                            await RunFireplace(token);
                            break;
                        case LightCustomEffect.ColorJump:
                            await RunColorJump(token);
                            break;
                        case LightCustomEffect.StrobeSoft:
                            await RunStrobeSoft(token);
                            break;
                        case LightCustomEffect.SunriseWakeUp:
                            await RunSunriseWakeUp(token);
                            break;
                        case LightCustomEffect.ColorDrift:
                            await RunColorDrift(token);
                            break;
                        case LightCustomEffect.PulseSync:
                            await RunPulseSync(token);
                            break;
                        case LightCustomEffect.Lava:
                            await RunLava(token);
                            break;
                        case LightCustomEffect.Fireflies:
                            await RunFireflies(token);
                            break;
                        case LightCustomEffect.Miami:
                            await RunMiami(token);
                            break;
                        case LightCustomEffect.Synthwave:
                            await RunSynthwave(token);
                            break;
                        case LightCustomEffect.SunsetBeach:
                            await RunSunsetBeach(token);
                            break;
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                finally { RemoveSession(session); }
            }, token);
            _current.Value = null;
        }

        /// <summary>
        /// Stops any currently running effect and resets the engine state
        /// </summary>
        public static void StopEffect()
        {
            lock (_lock)
            {
                foreach (var session in _sessions)
                    session.Cts.Cancel();
                _sessions.Clear();
                _maxBrightness.Clear();
                _nativeEffectDevices.Clear();
            }
            WledDdp.StopAll();
            DataPoolDevices.NotifyItemsBulkUpdated();
        }

        /// <summary>
        /// Stops the effect only on the given lights; other running effects continue.
        /// </summary>
        public static void StopEffect(IEnumerable<DeviceItem> lights)
        {
            bool changed;
            lock (_lock)
            {
                changed = DetachLights(lights);
            }
            if (changed) DataPoolDevices.NotifyItemsBulkUpdated();
        }

        private static List<DeviceItem> ExpandSegments(IEnumerable<DeviceItem> ordered)
        {
            var result = new List<DeviceItem>();
            foreach (var l in ordered)
            {
                if (l.SegmentIndex < 0 && DataPoolDevices.GetEffectZones(l) is { } zones)
                {
                    result.AddRange(zones);
                    continue;
                }

                int n = l.SegmentIndex < 0 ? DataPoolDevices.GetEffectSegmentCount(l) : 1;
                if (n <= 1)
                {
                    result.Add(l);
                    continue;
                }

                for (int i = 0; i < n; i++)
                {
                    result.Add(new DeviceItem(l.Identifier + "#seg" + i, l.NetworkName, l.NetworkAddress, l.MACAddress, l.Label, l.Category,
                        result.Count, false, 0, false, 0, false, false, true, l.LightColor, l.LightBrightness)
                    {
                        SourceType = l.SourceType,
                        SegmentIndex = i,
                        ParentId = l.ID,
                        Parent = l
                    });
                }
            }
            return result;
        }

        /// <summary>
        /// Queries devices with a dynamic segment layout; devices with more than one native segment
        /// are replaced by one virtual light per segment (SegmentIndex = native segment id),
        /// single-segment strips are split into pixel sections.
        /// </summary>
        private static async Task ExpandDynamicSegments(EffectSession session)
        {
            List<DeviceItem> candidates;
            lock (_lock) { candidates = session.Lights.Where(l => l.SegmentIndex < 0 && l.ParentId is null).ToList(); }

            foreach (var device in candidates)
            {
                var layout = await DataPoolDevices.GetEffectSegmentLayoutAsync(device);
                if (layout is null) continue;
                var ids = layout.SegmentIds;

                if (ids.Count <= 1)
                {
                    if (device.SegmentCount == 1) continue;
                    int ledCount = layout.PixelCount;
                    if (ledCount < 4) continue;
                    int sections = device.SegmentCount > 1
                        ? Math.Clamp(device.SegmentCount, 2, Math.Max(2, ledCount))
                        : Math.Clamp(ledCount / 8, 2, 8);

                    lock (_lock)
                    {
                        int pos = session.Lights.IndexOf(device);
                        if (pos < 0) continue;
                        session.Lights.RemoveAt(pos);
                        for (int s = 0; s < sections; s++)
                        {
                            session.Lights.Insert(pos++, new DeviceItem(device.Identifier + "#ddp" + s, device.NetworkName, device.NetworkAddress, device.MACAddress, device.Label, device.Category,
                                pos, false, 0, false, 0, false, false, true, device.LightColor, device.LightBrightness)
                            {
                                SourceType = device.SourceType,
                                ParentId = device.ID,
                                Parent = device,
                                DdpSection = s,
                                DdpSectionCount = sections,
                                DdpLedCount = ledCount
                            });
                        }
                    }
                    continue;
                }

                lock (_lock)
                {
                    int pos = session.Lights.IndexOf(device);
                    if (pos < 0) continue;
                    session.Lights.RemoveAt(pos);
                    foreach (var id in ids)
                    {
                        session.Lights.Insert(pos++, new DeviceItem(device.Identifier + "#seg" + id, device.NetworkName, device.NetworkAddress, device.MACAddress, device.Label, device.Category,
                            pos, false, 0, false, 0, false, false, true, device.LightColor, device.LightBrightness)
                        {
                            SourceType = device.SourceType,
                            SegmentIndex = id,
                            ParentId = device.ID,
                            Parent = device
                        });
                    }
                }
            }
        }

        private static bool DetachLights(IEnumerable<DeviceItem> lights)
        {
            var ids = lights.Select(l => l.ID).ToHashSet();
            bool changed = false;
            foreach (var id in ids) { changed |= _maxBrightness.Remove(id); WledDdp.Stop(id); }
            foreach (var session in _sessions)
            {
                changed |= session.Lights.RemoveAll(l => ids.Contains(l.ID) || (l.ParentId is not null && ids.Contains(l.ParentId))) > 0;
                if (session.Lights.Count == 0)
                    session.Cts.Cancel();
            }
            _sessions.RemoveAll(s => s.Lights.Count == 0);
            return changed;
        }

        private static void RemoveSession(EffectSession? session)
        {
            if (session is null) return;
            lock (_lock)
            {
                _sessions.Remove(session);
            }
            DataPoolDevices.NotifyItemsBulkUpdated();
        }

        /// <summary>
        /// Rainbow Cycle:
        /// All lights slowly cycle through the full hue range (0-65535).
        /// With N lights, light[i] offset = (65535 / N) * i — so each light always
        /// shows a different color, creating a flowing rainbow across the room.
        /// 
        /// Update interval: 3 seconds with transitiontime=30 (3s smooth fade)
        /// Full cycle duration: ~6 minutes (adjustable via HueIncrement)
        /// </summary>
        private static async Task RunRainbowCycle(CancellationToken token)
        {
            const int UpdateIntervalMs = 3000;        // Send new color every 3 seconds
            const int TransitionTime = 30;             // 30 = 3.0 seconds (smooth transition)
            const int HueIncrement = 546;              // ~65535/120 → full cycle in ~6 minutes
            const byte Saturation = 254;               // Full saturation for vivid colors

            int baseHue = 0;

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock)
                {
                    lights = [.. _effectLights];
                }

                if (lights.Count == 0) break;

                int phaseStep = 65535 / lights.Count;

                // Send color commands to all lights with staggered hue offsets
                var tasks = new List<Task>();
                for (int i = 0; i < lights.Count; i++)
                {
                    int lightHue = (baseHue + phaseStep * i) % 65536;
                    var light = lights[i];

                    tasks.Add(SendHueColor(light, lightHue, Saturation, TransitionTime + (lights.Count * 100 + 300) / 100));

                    // Small delay between individual light commands to respect Hue rate limits
                    // (~10 commands/sec max for the bridge)
                    if (i < lights.Count - 1)
                        await Wait(100, token);
                }

                await Task.WhenAll(tasks);

                baseHue = (baseHue + HueIncrement) % 65536;

                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Color Breathing: All lights slowly pulse between bright and dim,
        /// synchronized, using the current light color. Creates a calm,
        /// organic ambient effect.
        /// </summary>
        private static async Task RunColorBreathing(CancellationToken token)
        {
            const int UpdateIntervalMs = 2000;
            const int TransitionTime = 20;       // 2 second transitions
            const byte Saturation = 240;         // Vivid saturation
            const int HueIncrement = 3000;       // Slowly shift hue each breath cycle

            int step = 0;
            int baseHue = 0;
            // Sine wave for smooth breathing: 8 steps per full cycle = 16 seconds
            double[] brightnessPattern = [0.3, 0.5, 0.8, 1.0, 1.0, 0.8, 0.5, 0.3];

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock)
                {
                    lights = [.. _effectLights];
                }

                if (lights.Count == 0) break;

                double factor = brightnessPattern[step % brightnessPattern.Length];
                int brightness = Math.Clamp((int)(254 * factor), 1, 254);

                // Advance hue once per full breath cycle (every 8 steps)
                if (step % brightnessPattern.Length == 0)
                    baseHue = (baseHue + HueIncrement) % 65536;

                int phaseStep = lights.Count > 1 ? 65535 / lights.Count : 0;
                for (int i = 0; i < lights.Count; i++)
                {
                    int hue = (baseHue + phaseStep * i) % 65536;
                    await SendHueColorWithBrightness(lights[i], hue, Saturation, brightness, TransitionTime + (lights.Count * 80 + 300) / 100);
                    await Wait(80, token);
                }

                step++;
                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Candle Flicker: Simulates warm candlelight with random brightness
        /// fluctuations and warm color temperature. Each light flickers independently.
        /// </summary>
        private static async Task RunCandleFlicker(CancellationToken token)
        {
            const int UpdateIntervalMs = 800;
            const int TransitionTime = 6;       // 600ms for quick flicker
            const int WarmHue = 7000;            // Warm orange/amber hue
            const byte WarmSat = 220;            // High but not full saturation

            var rng = new Random();

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock)
                {
                    lights = [.. _effectLights];
                }

                if (lights.Count == 0) break;

                foreach (var light in lights)
                {
                    // Random brightness between 60-254 for flicker effect
                    int bri = rng.Next(60, 255);
                    // Slight hue variation for natural feel
                    int hue = WarmHue + rng.Next(-500, 500);

                    await SendHueColorWithBrightness(light, hue, WarmSat, bri, TransitionTime);
                    await Wait(60, token);
                }

                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Sunset: Warm gradient from Yellow → Orange → Red → Violet → Deep Blue.
        /// All lights walk through the same palette with phase offsets.
        /// One full cycle takes ~5 minutes, then loops.
        /// </summary>
        private static async Task RunSunset(CancellationToken token)
        {
            const int UpdateIntervalMs = 4000;
            const int TransitionTime = 40;

            // Hue waypoints: Yellow(10000) → Orange(5000) → Red(0/65535) → Pink(56000) → Violet(48000) → Deep Blue(46000)
            int[] sunsetHues = [10000, 7000, 5000, 2000, 0, 64000, 56000, 48000, 46000, 46000];
            byte[] sunsetSats = [200, 220, 254, 254, 254, 254, 254, 254, 254, 254];
            int[] sunsetBris = [254, 240, 220, 200, 180, 150, 120, 90, 60, 30];

            int step = 0;

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                int totalSteps = sunsetHues.Length;
                int phaseStep = Math.Max(1, totalSteps / lights.Count);

                for (int i = 0; i < lights.Count; i++)
                {
                    int idx = (step + phaseStep * i) % totalSteps;
                    await SendHueColorWithBrightness(lights[i], sunsetHues[idx], sunsetSats[idx], sunsetBris[idx], TransitionTime + (lights.Count * 100 + 300) / 100);
                    if (i < lights.Count - 1) await Wait(100, token);
                }

                step = (step + 1) % totalSteps;
                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Ocean Wave: Cycles through various shades of blue, teal, and cyan.
        /// Each light has a phase offset creating a gentle wave-like motion.
        /// </summary>
        private static async Task RunOceanWave(CancellationToken token)
        {
            const int UpdateIntervalMs = 3000;
            const int TransitionTime = 30;

            // Ocean hues: Deep Blue(46000) → Blue(46500) → Teal(38000) → Cyan(35000) → Aqua(37000)
            int[] oceanHues = [46000, 46500, 44000, 41000, 38000, 35000, 37000, 41000, 44000, 46000];
            byte[] oceanSats = [254, 240, 220, 200, 180, 200, 220, 240, 254, 254];
            int[] oceanBris = [120, 140, 170, 200, 230, 254, 230, 200, 160, 120];

            int step = 0;

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                int totalSteps = oceanHues.Length;
                int phaseStep = Math.Max(1, totalSteps / Math.Max(1, lights.Count));

                for (int i = 0; i < lights.Count; i++)
                {
                    int idx = (step + phaseStep * i) % totalSteps;
                    await SendHueColorWithBrightness(lights[i], oceanHues[idx], oceanSats[idx], oceanBris[idx], TransitionTime + (lights.Count * 100 + 300) / 100);
                    if (i < lights.Count - 1) await Wait(100, token);
                }

                step = (step + 1) % totalSteps;
                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Northern Lights: Green, teal, and violet with random brightness fluctuations.
        /// Each light independently picks from the aurora palette, creating
        /// an organic, unpredictable effect reminiscent of the aurora borealis.
        /// </summary>
        private static async Task RunNorthernLights(CancellationToken token)
        {
            const int UpdateIntervalMs = 2500;
            const int TransitionTime = 25;

            // Aurora palette: Green(25500) → Teal(36000) → Cyan(34000) → Blue-Violet(48000) → Magenta(56000)
            int[] auroraHues = [25500, 30000, 34000, 36000, 40000, 48000, 52000, 56000];
            var rng = new Random();

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                foreach (var light in lights)
                {
                    int hue = auroraHues[rng.Next(auroraHues.Length)];
                    // Add slight random variation to the hue
                    hue = Math.Clamp(hue + rng.Next(-2000, 2000), 0, 65535);
                    byte sat = (byte)rng.Next(180, 255);
                    int bri = rng.Next(80, 255);

                    await SendHueColorWithBrightness(light, hue, sat, bri, TransitionTime + (lights.Count * 80 + 300) / 100);
                    await Wait(80, token);
                }

                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Fireplace: Similar to Candle Flicker but with more red variations
        /// and larger brightness jumps. Creates a more dramatic fire effect.
        /// </summary>
        private static async Task RunFireplace(CancellationToken token)
        {
            const int UpdateIntervalMs = 600;
            const int TransitionTimeSlow = 8;    // 800ms
            const int TransitionTimeFast = 3;    // 300ms

            // Fire palette: Deep Red → Orange → Amber (max ~30°, yellow looks greenish on RGB strips)
            int[] fireHues = [0, 1000, 2000, 3000, 4000, 5000, 2500, 1500];
            var rng = new Random();

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                foreach (var light in lights)
                {
                    int hue = fireHues[rng.Next(fireHues.Length)] + rng.Next(-300, 300);
                    hue = Math.Clamp(hue, 0, 5500);
                    byte sat = (byte)rng.Next(200, 255);
                    // Larger brightness range than candle for more dramatic effect
                    int bri = rng.Next(40, 255);
                    // Randomly pick fast or slow transition for organic feel
                    int tt = rng.Next(3) == 0 ? TransitionTimeFast : TransitionTimeSlow;

                    await SendHueColorWithBrightness(light, hue, sat, bri, tt);
                    await Wait(50, token);
                }

                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Color Jump: Fast, hard color changes without smooth transitions.
        /// All lights jump to random vivid colors simultaneously — party mode.
        /// With multiple lights each gets a different random color.
        /// </summary>
        private static async Task RunColorJump(CancellationToken token)
        {
            const int UpdateIntervalMs = 1500;
            const int TransitionTime = 0;          // Instant change
            const byte Saturation = 254;

            var rng = new Random();

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                foreach (var light in lights)
                {
                    int hue = rng.Next(65536);
                    await SendHueColor(light, hue, Saturation, TransitionTime);
                    await Wait(50, token);
                }

                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Strobe Soft: Gentle brightness pulses at a moderate tempo.
        /// Less aggressive than a true strobe — lights briefly flash bright
        /// then dim back down. Good for parties without being overwhelming.
        /// </summary>
        private static async Task RunStrobeSoft(CancellationToken token)
        {
            const int FlashIntervalMs = 800;
            const int TransitionTimeFlash = 1;   // 100ms quick flash
            const int TransitionTimeDim = 5;     // 500ms fade back
            const byte Saturation = 254;

            var rng = new Random();
            // Pre-assign each light a vivid hue, shuffled each cycle
            int[] vividHues = [0, 5500, 10000, 25500, 46000, 54000]; // Red, Orange, Yellow, Green, Blue, Magenta

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                // Flash: each light gets a random vivid color at full brightness
                for (int i = 0; i < lights.Count; i++)
                {
                    int hue = vividHues[rng.Next(vividHues.Length)];
                    await SendHueColorWithBrightness(lights[i], hue, Saturation, 254, TransitionTimeFlash);
                    await Wait(30, token);
                }

                await Wait(200, token);

                // Dim back: keep color, reduce brightness
                foreach (var light in lights)
                {
                    await SendHueBrightness(light, rng.Next(20, 60), TransitionTimeDim);
                    await Wait(30, token);
                }

                await Wait(FlashIntervalMs, token);
            }
        }

        /// <summary>
        /// Sunrise Wake-Up: One-time effect that simulates a sunrise over ~15 minutes.
        /// Starts at very dim deep red and slowly transitions to bright warm white.
        /// Automatically stops when the cycle completes.
        /// </summary>
        private static async Task RunSunriseWakeUp(CancellationToken token)
        {
            // 60 steps over 15 minutes = 15 seconds per step
            const int StepIntervalMs = 15000;
            const int TransitionTime = 150;       // 15 seconds smooth transition
            const int TotalSteps = 60;

            // Sunrise progression: Deep Red → Red → Orange → Warm Yellow → Warm White
            // Hue:        0     → 2000  → 7000  → 10000     → 12000
            // Saturation: 254   → 254   → 254   → 200       → 140
            // Brightness: 1     → 30    → 100   → 180       → 254

            for (int step = 0; step < TotalSteps; step++)
            {
                if (token.IsCancellationRequested) return;

                double t = (double)step / (TotalSteps - 1); // 0.0 → 1.0

                // Interpolate hue: 0 → 12000
                int hue = (int)(t * 12000);
                // Interpolate saturation: 254 → 180 (stays warm-amber, avoids cold white)
                byte sat = (byte)(254 - (int)(t * 74));
                // Interpolate brightness: 1 → 254 (exponential curve for natural sunrise feel)
                int bri = Math.Clamp((int)(1 + 253 * Math.Pow(t, 2.0)), 1, 254);

                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                foreach (var light in lights)
                {
                    await SendHueColorWithBrightness(light, hue, sat, bri, TransitionTime);
                    await Wait(80, token);
                }

                if (step < TotalSteps - 1)
                    await Wait(StepIntervalMs, token);
            }

            // Sunrise complete — effect ends naturally
            RemoveSession(_current.Value);
        }

        /// <summary>
        /// Color Drift:
        /// at different speeds. Unlike Rainbow Cycle (synchronized), each light
        /// moves unpredictably, creating an organic ambient atmosphere.
        /// </summary>
        private static async Task RunColorDrift(CancellationToken token)
        {
            const int UpdateIntervalMs = 4000;
            const int TransitionTime = 40;        // 4 seconds for slow drift

            var rng = new Random();
            // Each light gets its own current hue and drift speed
            Dictionary<string, (int hue, int speed)> lightStates = [];

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                foreach (var light in lights)
                {
                    if (!lightStates.TryGetValue(light.ID, out var state))
                    {
                        // Initialize with random hue and drift speed
                        state = (rng.Next(65536), rng.Next(1000, 5000));
                        lightStates[light.ID] = state;
                    }

                    // Advance hue by the light's individual speed
                    int newHue = (state.hue + state.speed) % 65536;

                    // Occasionally change drift speed for organic feel
                    int newSpeed = rng.Next(10) == 0
                        ? rng.Next(1000, 5000)
                        : state.speed;

                    lightStates[light.ID] = (newHue, newSpeed);

                    byte sat = (byte)rng.Next(200, 255);
                    int bri = rng.Next(140, 255);

                    await SendHueColorWithBrightness(light, newHue, sat, bri, TransitionTime);
                    await Wait(100, token);
                }

                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Pulse Sync: All lights pulse in unison (brightness) but each light
        /// holds a different fixed color from the spectrum. The synchronized
        /// pulsing creates a dramatic coordinated effect.
        /// </summary>
        private static async Task RunPulseSync(CancellationToken token)
        {
            const int UpdateIntervalMs = 1500;
            const int TransitionTime = 14;        // 1.4 seconds

            // Smooth pulse curve: 10 steps per cycle = 15 seconds
            int[] pulseBri = [40, 80, 140, 200, 254, 254, 200, 140, 80, 40];
            int step = 0;

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                int bri = pulseBri[step % pulseBri.Length];

                // Assign each light a fixed hue position evenly distributed in the spectrum
                int phaseStep = lights.Count > 0 ? 65535 / lights.Count : 0;

                for (int i = 0; i < lights.Count; i++)
                {
                    int hue = (phaseStep * i) % 65536;
                    await SendHueColorWithBrightness(lights[i], hue, 254, bri, TransitionTime);
                    if (i < lights.Count - 1) await Wait(50, token);
                }

                step++;
                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Lava: slow transitions between dark red, red and orange with occasional bright peaks.
        /// Each light moves independently.
        /// </summary>
        private static async Task RunLava(CancellationToken token)
        {
            const int TransitionTime = 40;
            var rng = new Random();

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                foreach (var light in lights)
                {
                    int hue = rng.Next(0, 4500);
                    byte sat = (byte)rng.Next(230, 255);
                    int bri = rng.Next(10) == 0 ? rng.Next(200, 255) : rng.Next(30, 130);
                    await SendHueColorWithBrightness(light, hue, sat, bri, TransitionTime);
                    await Wait(60, token);
                }

                await Wait(rng.Next(3000, 5000), token);
            }
        }

        /// <summary>
        /// Fireflies: dark warm yellow, each light rarely and softly glows up and fades again.
        /// </summary>
        private static async Task RunFireflies(CancellationToken token)
        {
            const int GlowTime = 12;
            const int FadeTime = 25;
            const int Hue = 9000;
            const byte Sat = 230;
            var rng = new Random();
            var nextGlow = new Dictionary<string, DateTime>();
            var glowing = new Dictionary<string, DateTime>();
            bool first = true;

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                var now = DateTime.UtcNow;
                foreach (var light in lights)
                {
                    if (first)
                    {
                        await SendHueColorWithBrightness(light, Hue, Sat, 3, 10);
                        nextGlow[light.ID] = now.AddMilliseconds(rng.Next(500, 6000));
                        await Wait(50, token);
                        continue;
                    }

                    if (glowing.TryGetValue(light.ID, out var until))
                    {
                        if (now >= until)
                        {
                            glowing.Remove(light.ID);
                            nextGlow[light.ID] = now.AddMilliseconds(rng.Next(3000, 12000));
                            await SendHueBrightness(light, 3, FadeTime);
                            await Wait(50, token);
                        }
                    }
                    else if (!nextGlow.TryGetValue(light.ID, out var at) || now >= at)
                    {
                        glowing[light.ID] = now.AddMilliseconds(rng.Next(1200, 2500));
                        await SendHueColorWithBrightness(light, Hue + rng.Next(-800, 800), Sat, rng.Next(150, 255), GlowTime);
                        await Wait(50, token);
                    }
                }

                first = false;
                await Wait(250, token);
            }
        }

        /// <summary>
        /// Miami: strong pastel colors (pink, turquoise, purple, peach, sky blue) changing slowly.
        /// Each light starts at a different palette position.
        /// </summary>
        private static async Task RunMiami(CancellationToken token)
        {
            const int UpdateIntervalMs = 5000;
            const int TransitionTime = 50;        // 5 seconds, overlaps with next update
            const double SecondsPerColor = 75.0;  // very slow, barely noticeable drift

            // Hue (0-65535), saturation (pastel but vivid)
            (int hue, byte sat)[] palette =
            [
                (60500, 150), // pink
                (31000, 160), // turquoise
                (49500, 140), // lavender purple
                (4500, 140),  // peach
                (40500, 130), // sky blue
                (57000, 170)  // magenta pink
            ];

            var start = DateTime.UtcNow;

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                double phase = (DateTime.UtcNow - start).TotalSeconds / (SecondsPerColor / EffectSpeed);

                for (int i = 0; i < lights.Count; i++)
                {
                    // Look slightly ahead so the device fades toward the next value
                    double p = phase + (UpdateIntervalMs / 1000.0) / (SecondsPerColor / EffectSpeed) + i * 1.5;
                    int idx = (int)Math.Floor(p);
                    double f = p - idx;
                    f = f * f * (3 - 2 * f); // smoothstep
                    var a = palette[idx % palette.Length];
                    var b = palette[(idx + 1) % palette.Length];

                    // Interpolate hue along the shortest way around the color wheel
                    int diff = ((b.hue - a.hue + 98304) % 65536) - 32768;
                    int hue = ((int)Math.Round(a.hue + diff * f) % 65536 + 65536) % 65536;
                    byte sat = (byte)Math.Round(a.sat + (b.sat - a.sat) * f);

                    await SendHueColorWithBrightness(lights[i], hue, sat, 235, TransitionTime);
                    await Wait(60, token);
                }

                await Wait(UpdateIntervalMs, token);
            }
        }

        private static async Task RunPalette(CancellationToken token, (int hue, byte sat, int bri)[] palette, double secondsPerColor, double phaseOffsetPerLight)
        {
            const int UpdateIntervalMs = 5000;
            const int TransitionTime = 50;

            var start = DateTime.UtcNow;

            while (!token.IsCancellationRequested)
            {
                List<DeviceItem> lights;
                lock (_lock) { lights = [.. _effectLights]; }
                if (lights.Count == 0) break;

                double phase = (DateTime.UtcNow - start).TotalSeconds / (secondsPerColor / EffectSpeed);

                for (int i = 0; i < lights.Count; i++)
                {
                    double p = phase + (UpdateIntervalMs / 1000.0) / (secondsPerColor / EffectSpeed) + i * phaseOffsetPerLight;
                    int idx = (int)Math.Floor(p);
                    double f = p - idx;
                    f = f * f * (3 - 2 * f);
                    var a = palette[idx % palette.Length];
                    var b = palette[(idx + 1) % palette.Length];

                    int diff = ((b.hue - a.hue + 98304) % 65536) - 32768;
                    int hue = ((int)Math.Round(a.hue + diff * f) % 65536 + 65536) % 65536;
                    byte sat = (byte)Math.Round(a.sat + (b.sat - a.sat) * f);
                    int bri = (int)Math.Round(a.bri + (b.bri - a.bri) * f);

                    await SendHueColorWithBrightness(lights[i], hue, sat, bri, TransitionTime);
                    await Wait(60, token);
                }

                await Wait(UpdateIntervalMs, token);
            }
        }

        /// <summary>
        /// Synthwave: neon magenta, violet, cyan and hot pink with a warm orange accent.
        /// </summary>
        private static Task RunSynthwave(CancellationToken token)
        {
            (int hue, byte sat, int bri)[] palette =
            [
                (56000, 254, 254),
                (48000, 240, 200),
                (33000, 230, 254),
                (60500, 230, 230),
                (3000, 240, 210),
                (60500, 240, 254),
                (46500, 254, 160),
                (36000, 220, 240)
            ];
            return RunPalette(token, palette, 45.0, 1.2);
        }

        /// <summary>
        /// Sunset Beach: golden sun, orange, coral and pink fading into violet and indigo and back.
        /// </summary>
        private static Task RunSunsetBeach(CancellationToken token)
        {
            (int hue, byte sat, int bri)[] palette =
            [
                (6000, 200, 254),
                (3500, 230, 250),
                (1200, 220, 240),
                (62500, 190, 230),
                (59500, 170, 215),
                (52000, 190, 190),
                (47000, 220, 150),
                (52000, 190, 190),
                (59500, 170, 215),
                (62500, 190, 230),
                (1200, 220, 240),
                (3500, 230, 250)
            ];
            return RunPalette(token, palette, 60.0, 0.8);
        }

        /// <summary>
        /// Converts Hue API color parameters (hue/saturation) to RGB.
        /// Hue: 0-65535 → 0-360°, Saturation: 0-254 → 0-100%, Value: 1.0 (max).
        /// Brightness is handled separately by the device's brightness API.
        /// </summary>
        private static (byte R, byte G, byte B) HsvToRgb(int hue, byte saturation)
        {
            double h = Math.Clamp(hue, 0, 65535) / 65535.0 * 360.0;
            double s = Math.Clamp((int)saturation, 0, 254) / 254.0;

            double c = s;
            double x = c * (1 - Math.Abs(h / 60.0 % 2 - 1));
            double m = 1.0 - c;

            double r, g, b;
            if (h < 60)       { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else              { r = c; g = 0; b = x; }

            return ((byte)Math.Clamp((int)((r + m) * 255), 0, 255),
                    (byte)Math.Clamp((int)((g + m) * 255), 0, 255),
                    (byte)Math.Clamp((int)((b + m) * 255), 0, 255));
        }

        /// <summary>
        /// Sends a JSON state command to a WLED device via POST /json/state
        /// </summary>
        private static async Task SendWledState(DeviceItem device, string json)
        {
            try
            {
                string baseUrl = device.NetworkAddress.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? device.NetworkAddress.TrimEnd('/')
                    : $"http://{device.NetworkAddress}";
                string url = $"{baseUrl}/json/state";
                var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
                await _httpClient.PostAsync(url, content);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static async Task SendGoveeBlePackets(DeviceItem device, params byte[][] packets)
        {
            try
            {
                await GoveeBle.SendAsync(device.NetworkAddress, packets).ConfigureAwait(false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static Task SendGoveeLanColor(DeviceItem device, byte r, byte g, byte b) =>
            GoveeLan.SendAsync(device.NetworkAddress, "colorwc", new
            {
                color = new { r = (int)r, g = (int)g, b = (int)b },
                colorTemInKelvin = 0
            });

        private static Task SendGoveeLanSegment(DeviceItem device, byte r, byte g, byte b, int? brightness)
        {
            device.LightColor = Android.Graphics.Color.Argb(255, r, g, b);
            double f = GoveeBaseFactor(device) * (brightness.HasValue ? brightness.Value / 254.0 : 1.0);
            return GoveeLan.SendPtRealAsync(device.NetworkAddress,
                GoveeBle.SegmentRgbicPacket((byte)(r * f), (byte)(g * f), (byte)(b * f), device.SegmentIndex));
        }

        private static async Task SendGoveeLanBrightness(DeviceItem device, int brightness)
        {
            await GoveeLan.SendAsync(device.NetworkAddress, "turn", new { value = 1 });
            int percent = Math.Clamp((int)Math.Round(ScaleGoveeBrightness(device, brightness) / 254.0 * 100), 1, 100);
            await GoveeLan.SendAsync(device.NetworkAddress, "brightness", new { value = percent });
        }

        private static double GoveeBaseFactor(DeviceItem device)
        {
            var root = device.Parent ?? device;
            int max;
            lock (_lock)
            {
                max = _maxBrightness.TryGetValue(root.ID, out var m) ? m : root.LightBrightness;
            }
            return Math.Clamp(max, 1, 254) / 254.0;
        }

        /// <summary>
        /// Called when the user changes the brightness slider: sets the maximum brightness of a running effect.
        /// </summary>
        public static void SetEffectMaxBrightness(string deviceId, byte brightness)
        {
            lock (_lock)
            {
                if (_maxBrightness.ContainsKey(deviceId))
                    _maxBrightness[deviceId] = brightness;
            }
        }

        private static byte ScaleGoveeBrightness(DeviceItem device, int brightness) =>
            (byte)Math.Clamp((int)Math.Round(Math.Clamp(brightness, 1, 254) * GoveeBaseFactor(device)), 1, 254);

        private static Task SendGoveeBleColor(DeviceItem device, byte r, byte g, byte b, int? brightness)
        {
            if (device.SegmentIndex >= 0)
            {
                device.LightColor = Android.Graphics.Color.Argb(255, r, g, b);
                double f = GoveeBaseFactor(device) * (brightness.HasValue ? brightness.Value / 254.0 : 1.0);
                return SendGoveeBlePackets(device, GoveeBle.SegmentRgbicPacket((byte)(r * f), (byte)(g * f), (byte)(b * f), device.SegmentIndex));
            }

            var packets = new List<byte[]> { GoveeBle.PowerPacket(true) };
            if (brightness.HasValue)
                packets.Add(GoveeBle.BrightnessPacket(ScaleGoveeBrightness(device, brightness.Value)));
            packets.Add(GoveeBle.ColorRgbicPacket(r, g, b));
            packets.Add(GoveeBle.ColorSegmentPacket(r, g, b));
            packets.Add(GoveeBle.ColorPacket(r, g, b));
            return SendGoveeBlePackets(device, packets.ToArray());
        }

        /// <summary>
        /// Sends a hue+saturation color command to a single light.
        /// Supports both Philips Hue (native hue/sat API) and WLED (HSV→RGB conversion).
        /// </summary>
        private static async Task SendHueColor(DeviceItem device, int hue, byte saturation, int transitionTime)
        {
            transitionTime = ScaleTransition(transitionTime);
            if (string.IsNullOrEmpty(device.NetworkAddress) && device.SourceType != DeviceSourceType.HomeAssistant) return;

            try
            {
                var sender = GetEffectSender(device);
                if (sender is not null)
                    await sender.SendColorAsync(device, hue, saturation, transitionTime);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Sends a brightness-only
        /// Supports both Philips Hue and WLED.
        /// </summary>
        private static async Task SendHueBrightness(DeviceItem device, int brightness, int transitionTime)
        {
            transitionTime = ScaleTransition(transitionTime);
            if (string.IsNullOrEmpty(device.NetworkAddress) && device.SourceType != DeviceSourceType.HomeAssistant) return;

            try
            {
                var sender = GetEffectSender(device);
                if (sender is not null)
                    await sender.SendBrightnessAsync(device, brightness, transitionTime);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Sends a combined hue+saturation+brightness command to a single light.
        /// Supports both Philips Hue and WLED.
        /// </summary>
        private static async Task SendHueColorWithBrightness(DeviceItem device, int hue, byte saturation, int brightness, int transitionTime)
        {
            transitionTime = ScaleTransition(transitionTime);
            if (string.IsNullOrEmpty(device.NetworkAddress) && device.SourceType != DeviceSourceType.HomeAssistant) return;

            try
            {
                var sender = GetEffectSender(device);
                if (sender is not null)
                    await sender.SendColorWithBrightnessAsync(device, hue, saturation, brightness, transitionTime);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Gets the display name for a custom light effect
        /// </summary>
        public static string GetEffectName(LightCustomEffect effect) =>
            Android.App.Application.Context.GetString(effect switch
            {
                LightCustomEffect.RainbowCycle => Resource.String.EffectNameRainbowCycle,
                LightCustomEffect.ColorBreathing => Resource.String.EffectNameColorBreathing,
                LightCustomEffect.CandleFlicker => Resource.String.EffectNameCandleFlicker,
                LightCustomEffect.Sunset => Resource.String.EffectNameSunset,
                LightCustomEffect.OceanWave => Resource.String.EffectNameOceanWave,
                LightCustomEffect.NorthernLights => Resource.String.EffectNameNorthernLights,
                LightCustomEffect.Fireplace => Resource.String.EffectNameFireplace,
                LightCustomEffect.ColorJump => Resource.String.EffectNameColorJump,
                LightCustomEffect.StrobeSoft => Resource.String.EffectNameStrobeSoft,
                LightCustomEffect.SunriseWakeUp => Resource.String.EffectNameSunriseWakeUp,
                LightCustomEffect.ColorDrift => Resource.String.EffectNameColorDrift,
                LightCustomEffect.PulseSync => Resource.String.EffectNamePulseSync,
                LightCustomEffect.Lava => Resource.String.EffectNameLava,
                LightCustomEffect.Fireflies => Resource.String.EffectNameFireflies,
                LightCustomEffect.Miami => Resource.String.EffectNameMiami,
                LightCustomEffect.Synthwave => Resource.String.EffectNameSynthwave,
                LightCustomEffect.SunsetBeach => Resource.String.EffectNameSunsetBeach,
                _ => Resource.String.EffectNameNone
            })!;
    }
}
