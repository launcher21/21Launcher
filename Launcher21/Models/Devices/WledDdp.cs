using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Streams smooth, per-LED effect frames to WLED via DDP (UDP port 4048).
    /// A strip is divided into virtual sections; each section has its own color/brightness
    /// and transitions. Colors are interpolated between section centers along the strip.
    /// </summary>
    internal static class WledDdp
    {
        private const int DdpPort = 4048;
        private const int FrameMs = 40;                 // 25 fps
        private const int MaxLedsPerPacket = 480;       // 1440 bytes payload
        private const int IdleTimeoutMs = 300_000;      // safety net if a stop was missed

        private sealed class Section
        {
            public bool Initialized;
            public float[] From = new float[3];
            public float[] To = new float[3];
            public float[] Base = [255f, 255f, 255f];
            public int Bri = 254;
            public long StartMs;
            public int DurMs;

            public void Current(long now, float[] result)
            {
                float t = DurMs <= 0 ? 1f : Math.Clamp((now - StartMs) / (float)DurMs, 0f, 1f);
                LerpHsv(From, To, t, result);
            }

            public void Update(long now, (byte R, byte G, byte B)? color, int? brightness, int transitionTime)
            {
                var cur = new float[3];
                Current(now, cur);

                if (color.HasValue)
                {
                    Base[0] = color.Value.R; Base[1] = color.Value.G; Base[2] = color.Value.B;
                }
                if (brightness.HasValue)
                    Bri = Math.Clamp(brightness.Value, 1, 254);

                float f = Bri / 254f;
                for (int i = 0; i < 3; i++) To[i] = Base[i] * f;

                if (!Initialized)
                {
                    Initialized = true;
                    for (int i = 0; i < 3; i++) From[i] = To[i];
                    DurMs = 0;
                }
                else
                {
                    for (int i = 0; i < 3; i++) From[i] = cur[i];
                    int newDur = Math.Max(0, transitionTime) * 100;
                    // The effect loops wait slightly longer than the transition, so the next target arrives
                    // a bit late. Stretch the transition to the real gap to avoid a short standstill.
                    long gap = now - StartMs;
                    if (newDur >= 1000 && gap > newDur && gap < newDur * 1.25)
                        newDur = (int)gap;
                    DurMs = newDur;
                }
                StartMs = now;
            }
        }

        private sealed class DdpStream
        {
            public required string Id { get; init; }
            public required string Host { get; init; }
            public required int LedCount { get; init; }
            public required Section[] Sections { get; init; }
            public CancellationTokenSource Cts { get; } = new();
            public object Lock { get; } = new();
            public long LastUpdate = Environment.TickCount64;
            public volatile bool Sent;
        }

        private static readonly object _gate = new();
        private static readonly Dictionary<string, DdpStream> _streams = [];
        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(3) };

        public static void SetColor(DeviceItem section, byte r, byte g, byte b, int? brightness, int transitionTime) =>
            SetSection(section, (r, g, b), brightness, transitionTime);

        public static void SetBrightness(DeviceItem section, int brightness, int transitionTime) =>
            SetSection(section, null, brightness, transitionTime);

        private static void SetSection(DeviceItem section, (byte R, byte G, byte B)? color, int? brightness, int transitionTime)
        {
            var parent = section.Parent;
            if (parent is null || section.DdpSection < 0 || section.DdpSectionCount <= 0 || section.DdpLedCount <= 0) return;

            var stream = GetOrCreate(parent, section);
            long now = Environment.TickCount64;
            lock (stream.Lock)
            {
                int idx = Math.Clamp(section.DdpSection, 0, stream.Sections.Length - 1);
                stream.Sections[idx].Update(now, color, brightness, transitionTime);
                stream.LastUpdate = now;
            }
        }

        private static DdpStream GetOrCreate(DeviceItem parent, DeviceItem section)
        {
            lock (_gate)
            {
                if (_streams.TryGetValue(parent.ID, out var existing))
                    return existing;

                var stream = new DdpStream
                {
                    Id = parent.ID,
                    Host = ExtractHost(parent.NetworkAddress),
                    LedCount = section.DdpLedCount,
                    Sections = Enumerable.Range(0, section.DdpSectionCount).Select(_ => new Section()).ToArray()
                };
                _streams[parent.ID] = stream;
                _ = Task.Run(() => Loop(stream));
                return stream;
            }
        }

        /// <summary>
        /// Stops the stream of the given (physical) device and hands control back to WLED.
        /// </summary>
        public static void Stop(string deviceId)
        {
            DdpStream? stream;
            lock (_gate) { _streams.TryGetValue(deviceId, out stream); }
            if (stream is not null) StopStream(stream);
        }

        public static void StopAll()
        {
            List<DdpStream> all;
            lock (_gate) { all = [.. _streams.Values]; }
            foreach (var s in all) StopStream(s);
        }

        private static void StopStream(DdpStream stream)
        {
            bool removed;
            lock (_gate)
            {
                removed = _streams.TryGetValue(stream.Id, out var cur) && ReferenceEquals(cur, stream);
                if (removed) _streams.Remove(stream.Id);
            }

            stream.Cts.Cancel();

            // Leave realtime mode immediately (override is reset by WLED once live data has ended)
            if (removed && stream.Sent)
                _ = PostStateAsync(stream.Host, "{\"lor\":1}");
        }

        private static async Task Loop(DdpStream stream)
        {
            try
            {
                var token = stream.Cts.Token;
                var ip = await ResolveAsync(stream.Host).ConfigureAwait(false);
                if (ip is null) return;

                // Make sure a previous override does not block this stream
                await PostStateAsync(stream.Host, "{\"lor\":0}").ConfigureAwait(false);

                var endpoint = new IPEndPoint(ip, DdpPort);
                using var udp = new UdpClient();
                var rgb = new byte[stream.LedCount * 3];
                var packet = new byte[10 + MaxLedsPerPacket * 3];
                var current = new float[stream.Sections.Length][];
                for (int i = 0; i < current.Length; i++) current[i] = new float[3];

                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(FrameMs));
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    long now = Environment.TickCount64;
                    if (now - stream.LastUpdate > IdleTimeoutMs) break;

                    lock (stream.Lock)
                    {
                        bool anyInitialized = false;
                        for (int i = 0; i < current.Length; i++)
                        {
                            stream.Sections[i].Current(now, current[i]);
                            anyInitialized |= stream.Sections[i].Initialized;
                        }
                        if (!anyInitialized) continue;
                    }

                    Render(current, stream.LedCount, rgb);

                    int offsetLeds = 0;
                    while (offsetLeds < stream.LedCount)
                    {
                        int count = Math.Min(MaxLedsPerPacket, stream.LedCount - offsetLeds);
                        bool last = offsetLeds + count >= stream.LedCount;
                        int byteOffset = offsetLeds * 3;
                        int length = count * 3;

                        packet[0] = (byte)(last ? 0x41 : 0x40);
                        packet[1] = 0;
                        packet[2] = 0;
                        packet[3] = 1;
                        packet[4] = (byte)(byteOffset >> 24);
                        packet[5] = (byte)(byteOffset >> 16);
                        packet[6] = (byte)(byteOffset >> 8);
                        packet[7] = (byte)byteOffset;
                        packet[8] = (byte)(length >> 8);
                        packet[9] = (byte)length;
                        Buffer.BlockCopy(rgb, byteOffset, packet, 10, length);

                        await udp.SendAsync(packet.AsMemory(0, 10 + length), endpoint, token).ConfigureAwait(false);
                        stream.Sent = true;
                        offsetLeds += count;
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                StopStream(stream);
            }
        }

        private static void Render(float[][] sections, int ledCount, byte[] rgb)
        {
            int n = sections.Length;
            var tmp = new float[3];
            for (int i = 0; i < ledCount; i++)
            {
                double pos = (i + 0.5) * n / ledCount - 0.5;
                int i0 = Math.Clamp((int)Math.Floor(pos), 0, n - 1);
                int i1 = Math.Min(i0 + 1, n - 1);
                float f = (float)Math.Clamp(pos - i0, 0.0, 1.0);

                LerpHsv(sections[i0], sections[i1], f, tmp);
                for (int c = 0; c < 3; c++)
                    rgb[i * 3 + c] = (byte)Math.Clamp((int)Math.Round(tmp[c]), 0, 255);
            }
        }

        // Interpolates two RGB colors (0-255) via HSV along the shortest way around the color wheel.
        private static void LerpHsv(float[] a, float[] b, float t, float[] result)
        {
            RgbToHsv(a, out float h1, out float s1, out float v1);
            RgbToHsv(b, out float h2, out float s2, out float v2);

            bool u1 = v1 < 0.004f || s1 < 0.02f;
            bool u2 = v2 < 0.004f || s2 < 0.02f;
            if (u1 && !u2) h1 = h2;
            else if (u2 && !u1) h2 = h1;

            float dh = h2 - h1;
            if (dh > 180f) dh -= 360f;
            else if (dh < -180f) dh += 360f;

            float h = (h1 + dh * t + 360f) % 360f;
            float s = s1 + (s2 - s1) * t;
            float v = v1 + (v2 - v1) * t;
            HsvToRgbF(h, s, v, result);
        }

        private static void RgbToHsv(float[] c, out float h, out float s, out float v)
        {
            float r = c[0] / 255f, g = c[1] / 255f, b = c[2] / 255f;
            float max = Math.Max(r, Math.Max(g, b));
            float min = Math.Min(r, Math.Min(g, b));
            float d = max - min;
            v = max;
            s = max <= 0f ? 0f : d / max;
            if (d <= 0f) { h = 0f; return; }
            if (max == r) h = 60f * (((g - b) / d) % 6f);
            else if (max == g) h = 60f * ((b - r) / d + 2f);
            else h = 60f * ((r - g) / d + 4f);
            if (h < 0f) h += 360f;
        }

        private static void HsvToRgbF(float h, float s, float v, float[] result)
        {
            float c = v * s;
            float x = c * (1f - Math.Abs(h / 60f % 2f - 1f));
            float m = v - c;
            float r, g, b;
            if (h < 60f) { r = c; g = x; b = 0; }
            else if (h < 120f) { r = x; g = c; b = 0; }
            else if (h < 180f) { r = 0; g = c; b = x; }
            else if (h < 240f) { r = 0; g = x; b = c; }
            else if (h < 300f) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            result[0] = (r + m) * 255f;
            result[1] = (g + m) * 255f;
            result[2] = (b + m) * 255f;
        }

        private static string ExtractHost(string address)
        {
            string a = address.Trim();
            int scheme = a.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0) a = a[(scheme + 3)..];
            int slash = a.IndexOf('/');
            if (slash >= 0) a = a[..slash];
            int colon = a.IndexOf(':');
            if (colon >= 0) a = a[..colon];
            return a;
        }

        private static async Task<IPAddress?> ResolveAsync(string host)
        {
            if (IPAddress.TryParse(host, out var ip)) return ip;
            try
            {
                var addresses = await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
                return addresses.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
            }
            catch (Exception) { return null; }
        }

        private static async Task PostStateAsync(string host, string json)
        {
            try
            {
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                await _http.PostAsync($"http://{host}/json/state", content).ConfigureAwait(false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
