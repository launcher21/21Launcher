using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.UI;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Full screen live view of a camera. Vendor-neutral: stream is requested via <see cref="ICameraProvider"/>.
    /// Shows the snapshot as placeholder until the stream plays; falls back to periodic snapshots if no stream is available.
    /// </summary>
    internal static class CameraLiveDialog
    {
        /// <param name="openSettings">Opens the device settings (gear button); null hides the gear.</param>
        public static void Show(Context context, DeviceItem device, Action? openSettings = null)
        {
            var dialog = new Android.App.Dialog(context, Android.Resource.Style.ThemeBlackNoTitleBarFullScreen);
            var cts = new CancellationTokenSource();
            IExoPlayer? player = null;

            var root = new FrameLayout(context) { Tag = "noautostyle" };
            root.SetBackgroundColor(Color.Black);

            var snapshot = new ImageView(context) { Tag = "nostyle" };
            snapshot.SetScaleType(ImageView.ScaleType.FitCenter);
            root.AddView(snapshot, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

            var playerView = new PlayerView(context) { Visibility = ViewStates.Invisible };
            playerView.UseController = false;
            root.AddView(playerView, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

            var status = new TextView(context) { Tag = "nostyle", Text = context.GetString(Resource.String.CameraLoading) };
            status.SetTextColor(Color.White);
            status.SetShadowLayer(4f, 0f, 0f, Color.Black);
            root.AddView(status, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));

            var title = new TextView(context) { Tag = "nostyle", Text = device.Label };
            title.SetTextColor(Color.White);
            title.SetShadowLayer(4f, 0f, 0f, Color.Black);
            int pad = (int)(16 * context.Resources!.DisplayMetrics!.Density);
            title.SetPadding(pad, pad, pad, pad);
            root.AddView(title, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Start));

            var close = new ImageButton(context) { Tag = "nostyle" };
            close.SetImageResource(Resource.Drawable.FABClose);
            close.SetColorFilter(Color.White);
            close.SetBackgroundColor(Color.Transparent);
            close.SetPadding(pad, pad, pad, pad);
            close.Click += (_, _) => dialog.Dismiss();
            var topActions = new LinearLayout(context) { Orientation = Orientation.Horizontal };
            // Snapshot function of the source (e.g. HA button "Snapshot"), if the camera has one
            if (device.Functions?.Find(f => f.Kind == DeviceFunctionKind.Button && DeviceTypeClassifier.IsSnapshotFunction(f)) is { } snapshotFn)
            {
                var flash = new View(context) { Alpha = 0f, Clickable = false };
                flash.SetBackgroundColor(Color.White);
                root.AddView(flash, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
                var shot = new ImageButton(context) { Tag = "nostyle", ContentDescription = snapshotFn.DisplayName };
                shot.SetImageResource(Resource.Drawable.FABCamera);
                shot.SetColorFilter(Color.White);
                shot.SetBackgroundColor(Color.Transparent);
                shot.SetPadding(pad, pad, pad, pad);
                shot.Click += (_, _) =>
                {
                    AppLayout.AnimateClickedView(shot);
                    // Short shutter flash as feedback
                    flash.Animate()?.Cancel();
                    flash.Alpha = 0.6f;
                    flash.Animate()?.Alpha(0f).SetDuration(250).Start();
                    DataPoolDevices.TriggerDeviceFunction(device, snapshotFn);
                };
                topActions.AddView(shot);
            }
            if (openSettings is not null)
            {
                var settings = new ImageButton(context) { Tag = "nostyle", ContentDescription = context.GetString(Resource.String.Settings) };
                settings.SetImageResource(Resource.Drawable.FABSettings);
                settings.SetColorFilter(Color.White);
                settings.SetBackgroundColor(Color.Transparent);
                settings.SetPadding(pad, pad, pad, pad);
                settings.Click += (_, _) =>
                {
                    dialog.Dismiss();
                    openSettings();
                };
                topActions.AddView(settings);
            }
            topActions.AddView(close);
            root.AddView(topActions, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.End));

            dialog.SetContentView(root);
            dialog.Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
            dialog.DismissEvent += (_, _) =>
            {
                try { cts.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                playerView.Player = null;
                player?.Release();
                player = null;
                _ = DataPoolDevices.StopCameraStreamAsync(device);
            };
            dialog.Show();

            _ = LoadSnapshotsAsync(device, snapshot, () => player is null || playerView.Visibility != ViewStates.Visible, cts.Token);
            _ = StartStreamAsync();

            async Task StartStreamAsync()
            {
                CameraStream? stream = null;
                try { stream = await DataPoolDevices.GetCameraStreamAsync(device, cts.Token); }
                catch (OperationCanceledException) { return; }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                if (cts.IsCancellationRequested) return;
                if (stream is null)
                {
                    status.Text = context.GetString(DataPoolDevices.UsesCameraAccess(device) && DataPoolDevices.GetCameraAccess(device) is null
                        ? Resource.String.CameraAccessMissing
                        : Resource.String.CameraStreamUnavailable);
                    return;
                }

                player = Media3Defaults.CreatePlayerBuilder(context).Build();
                player.AddListener(new ReadyListener(() =>
                {
                    playerView.Visibility = ViewStates.Visible;
                    snapshot.Visibility = ViewStates.Gone;
                    status.Visibility = ViewStates.Gone;
                }, () => status.Text = context.GetString(Resource.String.CameraStreamUnavailable)));
                playerView.Player = player;
                var builder = new MediaItem.Builder().SetUri(stream.Url)!;
                builder = stream.Protocol switch
                {
                    CameraStreamProtocol.Hls => builder.SetMimeType(MimeTypes.ApplicationM3u8)!,
                    CameraStreamProtocol.Rtsp => builder.SetMimeType(MimeTypes.ApplicationRtsp)!,
                    _ => builder
                };
                player.SetMediaItem(builder.Build()!);
                player.Volume = 0f;
                player.PlayWhenReady = true;
                player.Prepare();
            }
        }

        private static async Task LoadSnapshotsAsync(DeviceItem device, ImageView view, Func<bool> needed, CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested && needed())
                {
                    var data = await DataPoolDevices.GetCameraSnapshotAsync(device, ct);
                    if (data is { Length: > 0 } && !ct.IsCancellationRequested
                        && await Task.Run(() => BitmapFactory.DecodeByteArray(data, 0, data.Length), ct) is { } bmp)
                        view.SetImageBitmap(bmp);
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private sealed class ReadyListener(Action onReady, Action onError) : Java.Lang.Object, IPlayerListener
        {
            public void OnPlaybackStateChanged(int playbackState)
            {
                if (playbackState == 3) onReady(); // STATE_READY
            }

            public void OnPlayerError(PlaybackException error) => onError();
        }
    }
}
