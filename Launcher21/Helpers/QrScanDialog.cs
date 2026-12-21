using Android.Content;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Views;
using Android.Widget;
using Android.Runtime;
using Microsoft.Maui.ApplicationModel;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using static Launcher21.AppDimension;
using Orientation = Android.Widget.Orientation;

namespace Launcher21.Helpers
{
    /// <summary>QR-Scanner ohne Google Play Services (Camera2 + ZXing.Net).</summary>
    public sealed class QrScanDialog
    {
        private readonly Context _context;
        private readonly TaskCompletionSource<string?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Dictionary<DecodeHintType, object> _hints = new()
        {
            [DecodeHintType.TRY_HARDER] = true,
            [DecodeHintType.POSSIBLE_FORMATS] = new List<BarcodeFormat> { BarcodeFormat.QR_CODE },
        };
        private readonly QRCodeReader _reader = new();
        private readonly object _lock = new();

        private Android.App.Dialog? _dialog;
        private FrameLayout? _container;
        private TextureView? _textureView;
        private HandlerThread? _thread;
        private Handler? _handler;
        private CameraDevice? _camera;
        private CameraCaptureSession? _session;
        private ImageReader? _imageReader;
        private Android.Util.Size? _previewSize;
        private int _sensorOrientation;
        private string? _cameraId;
        private bool _closed;
        private int _decoding;

        private QrScanDialog(Context context) => _context = context;

        /// <summary>Öffnet den Scanner und liefert den QR-Inhalt bzw. null bei Abbruch. Wirft, wenn keine Kamera/Berechtigung verfügbar ist.</summary>
        public static async Task<string?> ScanAsync(Context context, string title, string cancelText)
        {
            var status = await MainThread.InvokeOnMainThreadAsync(() => Permissions.RequestAsync<Permissions.Camera>());
            if (status != PermissionStatus.Granted)
                throw new InvalidOperationException("Camera permission denied");

            var scanner = new QrScanDialog(context);
            scanner.Show(title, cancelText);
            return await scanner._tcs.Task;
        }

        private int Dp(int value) => (int)(value * (_context.Resources?.DisplayMetrics?.Density ?? 1f));

        private void Show(string title, string cancelText)
        {
            var manager = _context.GetSystemService(Context.CameraService) as CameraManager
                ?? throw new InvalidOperationException("No camera service");
            SelectCamera(manager);

            _thread = new HandlerThread("QrScan");
            _thread.Start();
            _handler = new Handler(_thread.Looper!);

            _dialog = new Android.App.Dialog(_context);
            _dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
            _dialog.SetCanceledOnTouchOutside(false);

            var root = new LinearLayout(_context) { Orientation = Orientation.Vertical };
            var titleView = new TextView(_context) { Text = title, Gravity = GravityFlags.CenterVertical };
            titleView.SetPadding(Dp(15), Dp(12), Dp(15), Dp(12));
            titleView.SetTextColor(Color.White);
            if (AppLayout.AppStyle is not null)
                titleView.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
            root.AddView(titleView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            _container = new FrameLayout(_context);
            _container.SetBackgroundColor(Color.Black);
            _textureView = new TextureView(_context) { SurfaceTextureListener = new SurfaceListener(this) };
            _container.AddView(_textureView, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent, GravityFlags.Center));
            root.AddView(_container, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

            var cancelButton = new Google.Android.Material.Button.MaterialButton(_context) { Text = cancelText };
            cancelButton.Click += (_, _) => Finish(null);
            var buttonLayout = new LinearLayout(_context) { Orientation = Orientation.Horizontal };
            buttonLayout.SetPadding(Dp(15), Dp(5), Dp(15), Dp(5));
            buttonLayout.AddView(cancelButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            root.AddView(buttonLayout, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            _dialog.SetContentView(root);
            AppLayout.SetPopUpLayout(_dialog, PopUpDialogSize.Small);
            _dialog.CancelEvent += (_, _) => Finish(null);
            _dialog.DismissEvent += (_, _) => Finish(null);
            _dialog.Show();
            AppLayout.AppLayoutApply(root);
        }

        private void SelectCamera(CameraManager manager)
        {
            string[] ids = manager.GetCameraIdList();
            string? fallback = null;
            foreach (string id in ids)
            {
                var chars = manager.GetCameraCharacteristics(id);
                var map = chars.Get(CameraCharacteristics.ScalerStreamConfigurationMap!) as StreamConfigurationMap;
                if (map is null)
                    continue;
                fallback ??= id;
                if (chars.Get(CameraCharacteristics.LensFacing!) is Java.Lang.Integer facing && facing.IntValue() == (int)LensFacing.Back)
                {
                    fallback = id;
                    break;
                }
            }
            _cameraId = fallback ?? throw new InvalidOperationException("No camera available");

            var selected = manager.GetCameraCharacteristics(_cameraId);
            _sensorOrientation = (selected.Get(CameraCharacteristics.SensorOrientation!) as Java.Lang.Integer)?.IntValue() ?? 90;
            var configMap = (StreamConfigurationMap)selected.Get(CameraCharacteristics.ScalerStreamConfigurationMap!)!;
            var sizes = configMap.GetOutputSizes((int)ImageFormatType.Yuv420888) ?? [];
            _previewSize = sizes
                .Where(s => s.Width * s.Height <= 1280 * 960)
                .OrderByDescending(s => s.Width * s.Height)
                .FirstOrDefault()
                ?? sizes.OrderBy(s => s.Width * s.Height).FirstOrDefault()
                ?? throw new InvalidOperationException("No preview size");
        }

        private int DisplayRotation()
        {
#pragma warning disable CA1422, CS0618
            var wm = _context.GetSystemService(Context.WindowService)?.JavaCast<IWindowManager>();
            return wm?.DefaultDisplay?.Rotation switch
            {
                SurfaceOrientation.Rotation90 => 90,
                SurfaceOrientation.Rotation180 => 180,
                SurfaceOrientation.Rotation270 => 270,
                _ => 0,
            };
#pragma warning restore CA1422, CS0618
        }

        private void OnSurfaceAvailable()
        {
            if (_closed || _textureView is null || _container is null || _previewSize is null)
                return;
            try
            {
                int displayDeg = DisplayRotation();
                bool swapped = (_sensorOrientation - displayDeg + 360) % 360 is 90 or 270;
                float previewW = swapped ? _previewSize.Height : _previewSize.Width;
                float previewH = swapped ? _previewSize.Width : _previewSize.Height;
                float scale = Math.Min(_container.Width / previewW, _container.Height / previewH);
                int viewW = Math.Max(1, (int)(previewW * scale));
                int viewH = Math.Max(1, (int)(previewH * scale));
                _textureView.LayoutParameters = new FrameLayout.LayoutParams(viewW, viewH, GravityFlags.Center);
                ConfigureTransform(viewW, viewH, displayDeg);

                var manager = (CameraManager)_context.GetSystemService(Context.CameraService)!;
                manager.OpenCamera(_cameraId!, new CameraStateCallback(this), _handler);
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
                Fail(ex);
            }
        }

        private void ConfigureTransform(int viewW, int viewH, int displayDeg)
        {
            if (_textureView is null || _previewSize is null)
                return;
            var matrix = new Matrix();
            var viewRect = new RectF(0, 0, viewW, viewH);
            float cx = viewRect.CenterX();
            float cy = viewRect.CenterY();
            if (displayDeg is 90 or 270)
            {
                var bufferRect = new RectF(0, 0, _previewSize.Height, _previewSize.Width);
                bufferRect.Offset(cx - bufferRect.CenterX(), cy - bufferRect.CenterY());
                matrix.SetRectToRect(viewRect, bufferRect, Matrix.ScaleToFit.Fill!);
                float scale = Math.Max((float)viewH / _previewSize.Height, (float)viewW / _previewSize.Width);
                matrix.PostScale(scale, scale, cx, cy);
                matrix.PostRotate(displayDeg - 180, cx, cy);
            }
            else if (displayDeg == 180)
            {
                matrix.PostRotate(180, cx, cy);
            }
            _textureView.SetTransform(matrix);
        }

        private void OnCameraOpened(CameraDevice camera)
        {
            lock (_lock)
            {
                if (_closed)
                {
                    camera.Close();
                    return;
                }
                _camera = camera;
            }
            try
            {
                var texture = _textureView?.SurfaceTexture ?? throw new InvalidOperationException("No surface");
                texture.SetDefaultBufferSize(_previewSize!.Width, _previewSize.Height);
                var previewSurface = new Surface(texture);

                _imageReader = ImageReader.NewInstance(_previewSize.Width, _previewSize.Height, ImageFormatType.Yuv420888, 2);
                _imageReader.SetOnImageAvailableListener(new ImageListener(this), _handler);

#pragma warning disable CA1422, CS0618
                camera.CreateCaptureSession([previewSurface, _imageReader.Surface!], new SessionCallback(this, previewSurface), _handler);
#pragma warning restore CA1422, CS0618
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
                Fail(ex);
            }
        }

        private void OnSessionConfigured(CameraCaptureSession session, Surface previewSurface)
        {
            lock (_lock)
            {
                if (_closed || _camera is null)
                {
                    session.Close();
                    return;
                }
                _session = session;
            }
            try
            {
                var builder = _camera.CreateCaptureRequest(CameraTemplate.Preview);
                builder.AddTarget(previewSurface);
                builder.AddTarget(_imageReader!.Surface!);
                builder.Set(CaptureRequest.ControlAfMode!, Java.Lang.Integer.ValueOf((int)ControlAFMode.ContinuousPicture));
                session.SetRepeatingRequest(builder.Build(), null, _handler);
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
                Fail(ex);
            }
        }

        private void OnImageAvailable(ImageReader reader)
        {
            Image? image = null;
            try
            {
                image = reader.AcquireLatestImage();
                if (image is null || _closed || Interlocked.CompareExchange(ref _decoding, 1, 0) != 0)
                    return;

                var plane = image.GetPlanes()![0];
                var buffer = plane.Buffer!;
                int rowStride = plane.RowStride;
                int width = image.Width;
                int height = image.Height;
                byte[] data = new byte[buffer.Remaining()];
                buffer.Get(data);
                image.Close();
                image = null;

                string? text = Decode(data, rowStride, width, height);
                if (!string.IsNullOrEmpty(text))
                    Finish(text);
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
            }
            finally
            {
                image?.Close();
                Interlocked.Exchange(ref _decoding, 0);
            }
        }

        private string? Decode(byte[] data, int rowStride, int width, int height)
        {
            int dataHeight = Math.Min(height, (data.Length + rowStride - width) / rowStride);
            if (dataHeight < height)
                return null;
            var source = new PlanarYUVLuminanceSource(data, rowStride, height, 0, 0, width, height, false);
            var result = _reader.decode(new BinaryBitmap(new HybridBinarizer(source)), _hints);
            if (result is null)
            {
                _reader.reset();
                result = _reader.decode(new BinaryBitmap(new HybridBinarizer(source.invert())), _hints);
            }
            _reader.reset();
            return result?.Text;
        }

        private void Fail(Exception ex)
        {
            Release();
            DismissDialog();
            _tcs.TrySetException(ex);
        }

        private void Finish(string? result)
        {
            Release();
            DismissDialog();
            _tcs.TrySetResult(result);
        }

        private void DismissDialog()
        {
            var dialog = _dialog;
            _dialog = null;
            if (dialog is null)
                return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                try
                {
                    if (dialog.IsShowing)
                        dialog.Dismiss();
                }
                catch (Exception ex)
                {
                    AppLog.Swallowed(ex);
                }
            });
        }

        private void Release()
        {
            CameraCaptureSession? session;
            CameraDevice? camera;
            ImageReader? imageReader;
            HandlerThread? thread;
            lock (_lock)
            {
                if (_closed)
                    return;
                _closed = true;
                session = _session;
                camera = _camera;
                imageReader = _imageReader;
                thread = _thread;
                _session = null;
                _camera = null;
                _imageReader = null;
                _thread = null;
            }
            try { session?.Close(); } catch (Exception ex) { AppLog.Swallowed(ex); }
            try { camera?.Close(); } catch (Exception ex) { AppLog.Swallowed(ex); }
            try { imageReader?.Close(); } catch (Exception ex) { AppLog.Swallowed(ex); }
            try { thread?.QuitSafely(); } catch (Exception ex) { AppLog.Swallowed(ex); }
        }

        private sealed class SurfaceListener : Java.Lang.Object, TextureView.ISurfaceTextureListener
        {
            private readonly QrScanDialog _owner;
            public SurfaceListener(QrScanDialog owner) => _owner = owner;
            public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height) => _owner.OnSurfaceAvailable();
            public bool OnSurfaceTextureDestroyed(SurfaceTexture surface) { _owner.Release(); return true; }
            public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height) { }
            public void OnSurfaceTextureUpdated(SurfaceTexture surface) { }
        }

        private sealed class CameraStateCallback : CameraDevice.StateCallback
        {
            private readonly QrScanDialog _owner;
            public CameraStateCallback(QrScanDialog owner) => _owner = owner;
            public override void OnOpened(CameraDevice camera) => _owner.OnCameraOpened(camera);
            public override void OnDisconnected(CameraDevice camera) { camera.Close(); _owner.Finish(null); }
            public override void OnError(CameraDevice camera, CameraError error)
            {
                camera.Close();
                _owner.Fail(new InvalidOperationException($"Camera error {error}"));
            }
        }

        private sealed class SessionCallback : CameraCaptureSession.StateCallback
        {
            private readonly QrScanDialog _owner;
            private readonly Surface _previewSurface;
            public SessionCallback(QrScanDialog owner, Surface previewSurface) { _owner = owner; _previewSurface = previewSurface; }
            public override void OnConfigured(CameraCaptureSession session) => _owner.OnSessionConfigured(session, _previewSurface);
            public override void OnConfigureFailed(CameraCaptureSession session) => _owner.Fail(new InvalidOperationException("Camera session failed"));
        }

        private sealed class ImageListener : Java.Lang.Object, ImageReader.IOnImageAvailableListener
        {
            private readonly QrScanDialog _owner;
            public ImageListener(QrScanDialog owner) => _owner = owner;
            public void OnImageAvailable(ImageReader? reader)
            {
                if (reader is not null)
                    _owner.OnImageAvailable(reader);
            }
        }
    }
}
