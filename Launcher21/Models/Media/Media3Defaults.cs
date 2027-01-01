using Android.Content;
using AndroidX.Media3.ExoPlayer;

namespace Launcher21
{
    /// <summary>
    /// Shared ExoPlayer configuration for every player in the process (in-app player, Android Auto, camera).
    /// Each ExoPlayer keeps its sample buffer pool on the Java heap and never shrinks it below its target
    /// size again. With the Media3 defaults (about 144 MB per player for video + audio) a single TV stream
    /// can exhaust the Java heap together with the launcher UI, which ends in an OutOfMemoryError.
    /// </summary>
    internal static class Media3Defaults
    {
        /// <summary>Upper bound of the sample buffer pool per player (roughly 30 s of a 6 Mbit/s stream).</summary>
        public const int TargetBufferBytes = 24 * 1024 * 1024;

        /// <summary>Buffer window for live streams; the default 50 s is wasted memory for TV and radio.</summary>
        public const int MinBufferMs = 15_000;
        public const int MaxBufferMs = 30_000;

        /// <summary>
        /// Creates a load control whose memory usage is capped by <see cref="TargetBufferBytes"/>. The byte limit
        /// wins over the time thresholds, so high bitrate streams simply buffer a shorter time span.
        /// </summary>
        public static DefaultLoadControl BuildLoadControl(
            int bufferForPlaybackMs = DefaultLoadControl.DefaultBufferForPlaybackMs,
            int bufferForPlaybackAfterRebufferMs = DefaultLoadControl.DefaultBufferForPlaybackAfterRebufferMs)
        {
            return new DefaultLoadControl.Builder()
                .SetBufferDurationsMs(MinBufferMs, MaxBufferMs, bufferForPlaybackMs, bufferForPlaybackAfterRebufferMs)!
                .SetTargetBufferBytes(TargetBufferBytes)!
                .SetPrioritizeTimeOverSizeThresholds(false)!
                .SetBackBuffer(0, false)!
                .Build()!;
        }

        /// <summary>
        /// Creates a player builder with the bounded load control and decoder fallback enabled, so a failing
        /// hardware decoder falls back to another decoder instead of ending the playback with an error.
        /// </summary>
        public static ExoPlayerBuilder CreatePlayerBuilder(Context context, ILoadControl? loadControl = null)
        {
            var renderersFactory = new DefaultRenderersFactory(context)
                .SetEnableDecoderFallback(true)!;

            return new ExoPlayerBuilder(context, renderersFactory)
                .SetLoadControl(loadControl ?? BuildLoadControl())!;
        }
    }
}
