using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Periodically loads the snapshot of a camera into the tile background while the tile is attached.
    /// One instance per view holder; rebinding to another device cancels the previous loop.
    /// </summary>
    internal sealed class CameraTileSnapshot
    {
        private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(10);
        private const int TargetWidth = 480;

        private readonly ImageView _view;
        private CancellationTokenSource? _cts;
        private DeviceItem? _device;
        private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Weak: view holders of discarded adapters must not be kept alive
        private static readonly List<WeakReference<CameraTileSnapshot>> Instances = [];

        /// <summary>Delays after a snapshot command until the camera delivers the new image (slow cameras get a second try).</summary>
        private static readonly TimeSpan[] SnapshotRefreshDelays = [TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(4)];

        /// <summary>A snapshot command was sent: reload the tile image of this camera shortly afterwards.</summary>
        public static void RequestRefreshAfterSnapshot(string deviceId)
        {
            foreach (var delay in SnapshotRefreshDelays)
                _ = Task.Delay(delay).ContinueWith(_ => RefreshNow(deviceId), TaskScheduler.Default);
        }

        private static void RefreshNow(string deviceId)
        {
            lock (Instances)
            {
                Instances.RemoveAll(w => !w.TryGetTarget(out _));
                foreach (var weak in Instances)
                    if (weak.TryGetTarget(out var instance) && instance._device?.ID == deviceId)
                        Interlocked.Exchange(ref instance._wake, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
            }
        }

        /// <summary>A snapshot is currently shown as tile background.</summary>
        public bool HasImage => _view.Visibility == ViewStates.Visible;

        /// <summary>Raised on the UI thread when <see cref="HasImage"/> changes.</summary>
        public event Action? ImageChanged;

        public CameraTileSnapshot(ImageView view)
        {
            _view = view;
            lock (Instances) Instances.Add(new WeakReference<CameraTileSnapshot>(this));
            _view.ViewAttachedToWindow += (_, _) => Start();
            _view.ViewDetachedFromWindow += (_, _) => Stop();
        }

        public void Bind(DeviceItem device)
        {
            bool isCamera = DataPoolDevices.IsCamera(device) && device.IsOnline;
            if (!isCamera)
            {
                _device = null;
                Stop();
                ClearImage();
                return;
            }
            if (_device?.ID == device.ID && _cts is not null) return;
            if (_device?.ID != device.ID)
                ClearImage();
            _device = device;
            Stop();
            if (_view.IsAttachedToWindow) Start();
        }

        private int _scrimColor;
        private int _frameInset = -1;
        private float _frameRadius = -1;

        /// <summary>Keeps the snapshot a little inside the tile frame with rounded corners following the card shape.</summary>
        public void SetFrame(int inset, float radius)
        {
            if (_frameInset == inset && _frameRadius == radius) return;
            _frameInset = inset;
            _frameRadius = radius;
            if (_view.LayoutParameters is ViewGroup.MarginLayoutParams lp)
            {
                lp.SetMargins(inset, inset, inset, inset);
                _view.LayoutParameters = lp;
            }
            _view.OutlineProvider = new RoundOutline(radius);
            _view.ClipToOutline = radius > 0;
            _view.InvalidateOutline();
        }

        private sealed class RoundOutline(float radius) : ViewOutlineProvider
        {
            public override void GetOutline(View? view, Outline? outline)
            {
                if (view is null || outline is null) return;
                outline.SetRoundRect(0, 0, view.Width, view.Height, radius);
            }
        }

        /// <summary>Removes the edge fade (image shown unchanged).</summary>
        public void ClearScrim()
        {
            if (_view.Foreground is null) return;
            _view.Foreground = null;
            _scrimColor = 0;
        }

        /// <summary>Fades all edges of the snapshot into the card color; values and the corner button stay readable.</summary>
        public void SetScrim(Color cardColor)
        {
            int argb = cardColor.ToArgb();
            if (_view.Foreground is not null && _scrimColor == argb) return;
            _scrimColor = argb;
            int Alpha(int a) => Color.Argb(a, cardColor.R, cardColor.G, cardColor.B).ToArgb();
            int solid = Alpha(0xFF), half = Alpha(0x90), clear = Alpha(0);
            // All edges run out into the card color within a narrow band (8 % per edge: 2 of 25 gradient segments)
            static int[] Edge(int solid, int mid, int clear, int stops)
            {
                var colors = Enumerable.Repeat(clear, stops).ToArray();
                colors[0] = colors[^1] = solid;
                colors[1] = colors[^2] = mid;
                return colors;
            }
            var vertical = new Android.Graphics.Drawables.GradientDrawable(
                Android.Graphics.Drawables.GradientDrawable.Orientation.TopBottom!, Edge(solid, half, clear, 26));
            var horizontal = new Android.Graphics.Drawables.GradientDrawable(
                Android.Graphics.Drawables.GradientDrawable.Orientation.LeftRight!, Edge(solid, half, clear, 26));
            _view.Foreground = new Android.Graphics.Drawables.LayerDrawable([vertical, horizontal]);
        }

        /// <summary>Bitmap currently shown by <see cref="_view"/> (UI thread only); released explicitly because the Mono GC does not see its native size.</summary>
        private Bitmap? _current;

        private static void Release(Bitmap? bitmap)
        {
            if (bitmap is null) return;
            try
            {
                if (!bitmap.IsRecycled) bitmap.Recycle();
                bitmap.Dispose();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ClearImage()
        {
            bool had = HasImage;
            _view.SetImageDrawable(null);
            _view.Visibility = ViewStates.Gone;
            var previous = _current;
            _current = null;
            Release(previous);
            if (had) ImageChanged?.Invoke();
        }

        private void Start()
        {
            if (_device is not { } device || _cts is not null) return;
            _cts = new CancellationTokenSource();
            _ = RunAsync(device, _cts.Token);
        }

        private void Stop()
        {
            if (_cts is null) return;
            try { _cts.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            _cts.Dispose();
            _cts = null;
        }

        private async Task RunAsync(DeviceItem device, CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var bitmap = await Task.Run(async () => Decode(await DataPoolDevices.GetCameraSnapshotAsync(device, ct).ConfigureAwait(false)), ct).ConfigureAwait(false);
                    if (bitmap is not null)
                    {
                        _view.Post(() =>
                        {
                            if (ct.IsCancellationRequested || _device?.ID != device.ID) { Release(bitmap); return; }
                            bool had = HasImage;
                            var previous = _current;
                            _current = bitmap;
                            _view.SetImageBitmap(bitmap);
                            _view.Visibility = ViewStates.Visible;
                            // The view no longer references the previous bitmap; free its pixels now instead of after the next Mono GC
                            if (previous is not null && previous.Handle != bitmap.Handle) Release(previous);
                            if (!had) ImageChanged?.Invoke();
                        });
                    }
                    // Regular refresh, or earlier after a snapshot command (RequestRefreshAfterSnapshot)
                    var wake = Volatile.Read(ref _wake).Task;
                    await Task.WhenAny(Task.Delay(RefreshInterval, ct), wake).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static Bitmap? Decode(byte[]? data)
        {
            if (data is not { Length: > 0 }) return null;
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeByteArray(data, 0, data.Length, bounds);
            int sample = 1;
            while (bounds.OutWidth / (sample * 2) >= TargetWidth) sample *= 2;
            return BitmapFactory.DecodeByteArray(data, 0, data.Length, new BitmapFactory.Options { InSampleSize = sample });
        }
    }
}
