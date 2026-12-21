using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Views.Animations;

namespace TouchImageViewer
{
    public sealed class TouchImageView : ImageView, IDisposable
    {
        private const float SuperMinMultiplier = 0.75f;
        private const float SuperMaxMultiplier = 1.25f;
        private const float DefaultMinScale = 1f;
        private const float DefaultMaxScale = 5f;
        private const int DefaultViewSize = 500;
        private const float ZoomAnimationDuration = 500f;
        private const int AnimationFrameRate = 60;
        private const float HalfScale = 0.5f;
        private const int MatrixSize = 9;

        public int ViewOrgWidth { get; set; } = DefaultViewSize;
        public int ViewOrgHeight { get; set; } = DefaultViewSize;

        public enum TouchState { None, Drag, Zoom, Fling, AnimateZoom }

        private readonly Context _context;
        private readonly Matrix _matrix = new();
        private readonly Matrix _prevMatrix = new();
        private readonly float[] _matrixValues = new float[MatrixSize];
        private readonly object _lockObject = new();

        private ScaleGestureDetector _scaleDetector = null!;
        private GestureDetector _gestureDetector = null!;
        private TouchState _state;
        private float _normalizedScale = 1f;
        private float _minScale = DefaultMinScale;
        private float _maxScale = DefaultMaxScale;
        private float _superMinScale;
        private float _superMaxScale;
        private ScaleType? _scaleType = ScaleType.FitCenter;
        private Fling? _fling;
        private ZoomVariables? _delayedZoomVariables;
        private GestureDetector.IOnDoubleTapListener? _doubleTapListener;
        private IOnTouchListener? _touchListener;

        public event EventHandler<PointF>? PointClicked;
        public event EventHandler? MatrixChanged;

        internal void OnPointClicked(PointF point) => PointClicked?.Invoke(this, point);
        internal void OnMatrixChanged() => MatrixChanged?.Invoke(this, EventArgs.Empty);

        private bool _imageRenderedAtLeastOnce;
        private bool _onDrawReady;
        private bool _isDisposed;

        private int _viewWidth;
        private int _viewHeight;
        private int _prevViewWidth;
        private int _prevViewHeight;
        private float _matchViewWidth;
        private float _matchViewHeight;
        private float _prevMatchViewWidth;
        private float _prevMatchViewHeight;

        public TouchImageView(Context context) : base(context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            SharedConstructing();
        }

        public TouchImageView(Context context, IAttributeSet attrs) : base(context, attrs)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            SharedConstructing();
        }

        public TouchImageView(Context context, IAttributeSet attrs, int defStyle) : base(context, attrs, defStyle)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            SharedConstructing();
        }

        private void SharedConstructing()
        {
            try
            {
                Clickable = true;
                _scaleDetector = new ScaleGestureDetector(_context, new ScaleListener(this));
                _gestureDetector = new GestureDetector(_context, new GestureListener(this));
                
                UpdateScaleLimits();
                
                ImageMatrix = _matrix;
                SetScaleType(ScaleType.Matrix);
                SetState(TouchState.None);
                base.SetOnTouchListener(new TouchImageViewListener(this));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void UpdateScaleLimits()
        {
            _superMinScale = SuperMinMultiplier * _minScale;
            _superMaxScale = SuperMaxMultiplier * _maxScale;
        }

        public bool CanScrollHorizontallyFroyo(int direction)
        {
            try { return CanScrollHorizontally(direction); }
            catch { return false; }
        }

        public override void SetOnTouchListener(IOnTouchListener? l) => _touchListener = l;

        public void SetOnDoubleTapListener(GestureDetector.IOnDoubleTapListener? l) => _doubleTapListener = l;

        public override void SetImageResource(int resId)
        {
            base.SetImageResource(resId);
            RefreshImage();
        }

        public override void SetImageBitmap(Bitmap? bm)
        {
            base.SetImageBitmap(bm);
            RefreshImage();
        }

        public override void SetImageDrawable(Drawable? drawable)
        {
            base.SetImageDrawable(drawable);
            RefreshImage();
        }

        public override void SetImageURI(Android.Net.Uri? uri)
        {
            base.SetImageURI(uri);
            RefreshImage();
        }

        private void RefreshImage()
        {
            SavePreviousImageValues();
            FitImageToView();
        }

        public override void SetScaleType(ScaleType? type)
        {
            if (type == ScaleType.FitStart || type == ScaleType.FitEnd)
            {
                throw new NotSupportedException("TouchImageView does not support FitStart or FitEnd");
            }
            
            if (type == ScaleType.Matrix)
            {
                base.SetScaleType(ScaleType.Matrix);
            }
            else
            {
                _scaleType = type;
            }
        }

        public override ScaleType? GetScaleType() => _scaleType;

        public bool IsZoomed() => _normalizedScale != 1f;

        public RectF GetZoomedRect()
        {
            if (_scaleType == ScaleType.FitXy)
            {
                throw new NotSupportedException("GetZoomedRect() not supported with FitXy");
            }

            if (Drawable is null)
            {
                return new RectF(0f, 0f, DefaultViewSize, DefaultViewSize);
            }

            var topLeft = TransformCoordTouchToBitmap(0, 0, true);
            var bottomRight = TransformCoordTouchToBitmap(_viewWidth, _viewHeight, true);

            float w = Drawable.IntrinsicWidth;
            float h = Drawable.IntrinsicHeight;
            
            return new RectF(topLeft.X / w, topLeft.Y / h, bottomRight.X / w, bottomRight.Y / h);
        }

        private void SavePreviousImageValues()
        {
            if (_viewHeight == 0 || _viewWidth == 0) return;

            _matrix.GetValues(_matrixValues);
            _prevMatrix.SetValues(_matrixValues);
            _prevMatchViewHeight = _matchViewHeight;
            _prevMatchViewWidth = _matchViewWidth;
            _prevViewHeight = _viewHeight;
            _prevViewWidth = _viewWidth;
        }

        protected override IParcelable? OnSaveInstanceState()
        {
            var bundle = new Bundle();
            bundle.PutParcelable("instanceState", base.OnSaveInstanceState());
            bundle.PutFloat("saveScale", _normalizedScale);
            bundle.PutFloat("matchViewHeight", _matchViewHeight);
            bundle.PutFloat("matchViewWidth", _matchViewWidth);
            bundle.PutInt("viewWidth", _viewWidth);
            bundle.PutInt("viewHeight", _viewHeight);
            _matrix.GetValues(_matrixValues);
            bundle.PutFloatArray("matrix", _matrixValues);
            bundle.PutBoolean("imageRendered", _imageRenderedAtLeastOnce);
            return bundle;
        }

        protected override void OnRestoreInstanceState(IParcelable? state)
        {
            if (state is Bundle bundle)
            {
                _normalizedScale = bundle.GetFloat("saveScale");
                var matrixValues = bundle.GetFloatArray("matrix");
                if (matrixValues != null)
                {
                    _prevMatrix.SetValues(matrixValues);
                }
                _prevMatchViewHeight = bundle.GetFloat("matchViewHeight");
                _prevMatchViewWidth = bundle.GetFloat("matchViewWidth");
                _prevViewHeight = bundle.GetInt("viewHeight");
                _prevViewWidth = bundle.GetInt("viewWidth");
                _imageRenderedAtLeastOnce = bundle.GetBoolean("imageRendered");

                IParcelable? instanceState;
                if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
                {
                    instanceState = bundle.GetParcelable("instanceState", Java.Lang.Class.FromType(typeof(IParcelable))) as IParcelable;
                }
                else
                {
#pragma warning disable CA1422
                    instanceState = bundle.GetParcelable("instanceState") as IParcelable;
#pragma warning restore CA1422
                }
                base.OnRestoreInstanceState(instanceState);
                return;
            }

            base.OnRestoreInstanceState(state);
        }

        protected override void OnDraw(Canvas canvas)
        {
            _onDrawReady = true;
            _imageRenderedAtLeastOnce = true;
            
            if (_delayedZoomVariables != null)
            {
                var zoom = _delayedZoomVariables;
                SetZoom(zoom.Scale, zoom.FocusX, zoom.FocusY, zoom.ScaleType);
                _delayedZoomVariables = null;
            }
            
            base.OnDraw(canvas);
        }

        protected override void OnConfigurationChanged(Configuration? newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            SavePreviousImageValues();
        }

        public float GetMaxZoom() => _maxScale;

        public void SetMaxZoom(float max)
        {
            _maxScale = max;
            UpdateScaleLimits();
        }

        public float GetMinZoom() => _minScale;

        public float GetCurrentZoom() => _normalizedScale;

        public void SetMinZoom(float min)
        {
            _minScale = min;
            UpdateScaleLimits();
        }

        public void ResetZoom()
        {
            _normalizedScale = 1f;
            FitImageToView();
        }

        public void SetZoom(float scale) => SetZoom(scale, HalfScale, HalfScale);

        public void SetZoom(float scale, float focusX, float focusY) => SetZoom(scale, focusX, focusY, _scaleType!);

        public void SetZoom(float scale, float focusX, float focusY, ScaleType scaleType)
        {
            if (!_onDrawReady)
            {
                _delayedZoomVariables = new ZoomVariables(scale, focusX, focusY, scaleType);
                return;
            }

            SetScaleType(scaleType);
            ResetZoom();
            ScaleImage(scale, _viewWidth / 2, _viewHeight / 2, false);
            _matrix.GetValues(_matrixValues);
            _matrixValues[Matrix.MtransX] = -((focusX * GetImageWidth()) - (_viewWidth * HalfScale));
            _matrixValues[Matrix.MtransY] = -((focusY * GetImageHeight()) - (_viewHeight * HalfScale));
            _matrix.SetValues(_matrixValues);
            FixTrans();
            ImageMatrix = _matrix;
            OnMatrixChanged();
        }

        public void SetZoom(TouchImageView img)
        {
            var center = img.GetScrollPosition();
            if (center != null)
            {
                SetZoom(img.GetCurrentZoom(), center.X, center.Y, img.GetScaleType()!);
            }
        }

        public PointF? GetScrollPosition()
        {
            var drawable = Drawable;
            if (drawable is null) return null;

            int drawableWidth = drawable.IntrinsicWidth;
            int drawableHeight = drawable.IntrinsicHeight;

            var point = TransformCoordTouchToBitmap(_viewWidth / 2f, _viewHeight / 2f, true);
            point.X /= drawableWidth;
            point.Y /= drawableHeight;
            return point;
        }

        public void SetScrollPosition(float focusX, float focusY) => SetZoom(_normalizedScale, focusX, focusY);

        private void FixTrans()
        {
            _matrix.GetValues(_matrixValues);
            float transX = _matrixValues[Matrix.MtransX];
            float transY = _matrixValues[Matrix.MtransY];

            float fixTransX = GetFixTrans(transX, _viewWidth, GetImageWidth());
            float fixTransY = GetFixTrans(transY, _viewHeight, GetImageHeight());

            if (fixTransX != 0 || fixTransY != 0)
            {
                _matrix.PostTranslate(fixTransX, fixTransY);
            }
        }

        private void FixScaleTrans()
        {
            FixTrans();
            _matrix.GetValues(_matrixValues);
            
            if (GetImageWidth() < _viewWidth)
            {
                _matrixValues[Matrix.MtransX] = (_viewWidth - GetImageWidth()) / 2;
            }

            if (GetImageHeight() < _viewHeight)
            {
                _matrixValues[Matrix.MtransY] = (_viewHeight - GetImageHeight()) / 2;
            }
            
            _matrix.SetValues(_matrixValues);
        }

        private float GetFixTrans(float trans, float viewSize, float contentSize)
        {
            float minTrans, maxTrans;

            if (contentSize <= viewSize)
            {
                minTrans = 0;
                maxTrans = viewSize - contentSize;
            }
            else
            {
                minTrans = viewSize - contentSize;
                maxTrans = 0;
            }

            if (trans < minTrans) return -trans + minTrans;
            if (trans > maxTrans) return -trans + maxTrans;
            return 0;
        }

        private float GetFixDragTrans(float delta, float viewSize, float contentSize)
            => contentSize <= viewSize ? 0 : delta;

        private float GetImageWidth() => _matchViewWidth * _normalizedScale;

        private float GetImageHeight() => _matchViewHeight * _normalizedScale;

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            try
            {
                // ? Declare all variables at method scope to avoid CS0136
                int widthSize = MeasureSpec.GetSize(widthMeasureSpec);
                var widthMode = MeasureSpec.GetMode(widthMeasureSpec);
                int heightSize = MeasureSpec.GetSize(heightMeasureSpec);
                var heightMode = MeasureSpec.GetMode(heightMeasureSpec);
                
                var drawable = Drawable;
                
                // ? FIX: Handle case where drawable is missing or invalid
                if (drawable is null || drawable.IntrinsicWidth == 0 || drawable.IntrinsicHeight == 0)
                {
                    // Use parent's constraints or fallback to minimal size
                    int finalWidth = widthMode switch
                    {
                        MeasureSpecMode.Exactly => widthSize,
                        MeasureSpecMode.AtMost => Math.Min(widthSize, ViewOrgWidth),
                        _ => ViewOrgWidth
                    };
                    
                    int finalHeight = heightMode switch
                    {
                        MeasureSpecMode.Exactly => heightSize,
                        MeasureSpecMode.AtMost => Math.Min(heightSize, ViewOrgHeight),
                        _ => ViewOrgHeight
                    };
                    
                    // ? Ensure at least 1x1 to prevent IllegalStateException
                    finalWidth = Math.Max(finalWidth, 1);
                    finalHeight = Math.Max(finalHeight, 1);
                    
                    SetMeasuredDimension(finalWidth, finalHeight);
                    return;
                }

                int drawableWidth = drawable.IntrinsicWidth;
                int drawableHeight = drawable.IntrinsicHeight;
                
                _viewWidth = SetViewSize(widthMode, widthSize, drawableWidth);
                _viewHeight = SetViewSize(heightMode, heightSize, drawableHeight);

                // ? Ensure dimensions are at least 1x1
                _viewWidth = Math.Max(_viewWidth, 1);
                _viewHeight = Math.Max(_viewHeight, 1);

                SetMeasuredDimension(_viewWidth, _viewHeight);
                FitImageToView();
            }
            catch (Exception)
            {
                SetMeasuredDimension(100, 100); // Fallback to avoid crash
            }
        }

        private void FitImageToView()
        {
            var drawable = Drawable;
            if (drawable is null || drawable.IntrinsicWidth == 0 || drawable.IntrinsicHeight == 0) return;

            int drawableWidth = drawable.IntrinsicWidth;
            int drawableHeight = drawable.IntrinsicHeight;

            if (_viewWidth == 0) _viewWidth = ViewOrgWidth;
            if (_viewHeight == 0) _viewHeight = ViewOrgHeight;

            float scaleX = (float)_viewWidth / drawableWidth;
            float scaleY = (float)_viewHeight / drawableHeight;

            // Calculate scale based on ScaleType
            if (_scaleType == ScaleType.Center)
            {
                scaleX = scaleY = 1f;
            }
            else if (_scaleType == ScaleType.CenterCrop)
            {
                scaleX = scaleY = Math.Max(scaleX, scaleY);
            }
            else if (_scaleType == ScaleType.CenterInside)
            {
                scaleX = scaleY = Math.Min(1f, Math.Min(scaleX, scaleY));
            }
            else if (_scaleType == ScaleType.FitCenter)
            {
                scaleX = scaleY = Math.Min(scaleX, scaleY);
            }
            else if (_scaleType != ScaleType.FitXy)
            {
                throw new NotSupportedException("TouchImageView does not support FitStart or FitEnd");
            }

            float redundantYSpace = _viewHeight - (scaleX * drawableHeight);
            float redundantXSpace = _viewWidth - (scaleY * drawableWidth);
            _matchViewWidth = _viewWidth - redundantXSpace;
            _matchViewHeight = _viewHeight - redundantYSpace;

            if (!IsZoomed() && !_imageRenderedAtLeastOnce)
            {
                _matrix.SetScale(scaleX, scaleY);
                _matrix.PostTranslate(redundantXSpace / 2, redundantYSpace / 2);
                _normalizedScale = 1f;
            }
            else
            {
                if (_prevMatchViewWidth == 0 || _prevMatchViewHeight == 0)
                {
                    SavePreviousImageValues();
                }

                _prevMatrix.GetValues(_matrixValues);

                _matrixValues[Matrix.MscaleX] = _matchViewWidth / drawableWidth * _normalizedScale;
                _matrixValues[Matrix.MscaleY] = _matchViewHeight / drawableHeight * _normalizedScale;

                float transX = _matrixValues[Matrix.MtransX];
                float transY = _matrixValues[Matrix.MtransY];

                float prevActualWidth = _prevMatchViewWidth * _normalizedScale;
                float actualWidth = GetImageWidth();
                TranslateMatrixAfterRotate(Matrix.MtransX, transX, prevActualWidth, actualWidth, 
                    _prevViewWidth, _viewWidth, drawableWidth);

                float prevActualHeight = _prevMatchViewHeight * _normalizedScale;
                float actualHeight = GetImageHeight();
                TranslateMatrixAfterRotate(Matrix.MtransY, transY, prevActualHeight, actualHeight, 
                    _prevViewHeight, _viewHeight, drawableHeight);

                _matrix.SetValues(_matrixValues);
            }
            
            FixTrans();
            ImageMatrix = _matrix;
        }

        private int SetViewSize(MeasureSpecMode mode, int size, int drawableWidth)
        {
            return mode switch
            {
                MeasureSpecMode.Exactly => size,
                MeasureSpecMode.AtMost => Math.Min(drawableWidth, size),
                MeasureSpecMode.Unspecified => drawableWidth,
                _ => size
            };
        }

        private void TranslateMatrixAfterRotate(int axis, float trans, float prevImageSize, 
            float imageSize, int prevViewSize, int viewSize, int drawableSize)
        {
            if (imageSize < viewSize)
            {
                _matrixValues[axis] = (viewSize - (drawableSize * _matrixValues[Matrix.MscaleX])) * HalfScale;
            }
            else if (trans > 0)
            {
                _matrixValues[axis] = -((imageSize - viewSize) * HalfScale);
            }
            else
            {
                float percentage = (Math.Abs(trans) + (HalfScale * prevViewSize)) / prevImageSize;
                _matrixValues[axis] = -((percentage * imageSize) - (viewSize * HalfScale));
            }
        }

        private void SetState(TouchState state)
        {
            lock (_lockObject)
            {
                _state = state;
            }
        }

        private void ScaleImage(float deltaScale, float focusX, float focusY, bool stretchImageToSuper)
        {
            float lowerScale = stretchImageToSuper ? _superMinScale : _minScale;
            float upperScale = stretchImageToSuper ? _superMaxScale : _maxScale;

            float origScale = _normalizedScale;
            _normalizedScale *= deltaScale;
            
            if (_normalizedScale > upperScale)
            {
                _normalizedScale = upperScale;
                deltaScale = upperScale / origScale;
            }
            else if (_normalizedScale < lowerScale)
            {
                _normalizedScale = lowerScale;
                deltaScale = lowerScale / origScale;
            }

            _matrix.PostScale(deltaScale, deltaScale, focusX, focusY);
            FixScaleTrans();
        }

        public PointF TransformCoordTouchToBitmap(float x, float y, bool clipToBitmap = true)
        {
            _matrix.GetValues(_matrixValues);
            float origW = Drawable!.IntrinsicWidth;
            float origH = Drawable.IntrinsicHeight;
            float transX = _matrixValues[Matrix.MtransX];
            float transY = _matrixValues[Matrix.MtransY];
            float finalX = ((x - transX) * origW) / GetImageWidth();
            float finalY = ((y - transY) * origH) / GetImageHeight();

            if (clipToBitmap)
            {
                finalX = Math.Min(Math.Max(finalX, 0), origW);
                finalY = Math.Min(Math.Max(finalY, 0), origH);
            }

            return new PointF(finalX, finalY);
        }

        public PointF TransformCoordBitmapToTouch(float bx, float by)
        {
            if (Drawable is null)
            {
                return new PointF(DefaultViewSize / 2f, DefaultViewSize / 2f);
            }

            _matrix.GetValues(_matrixValues);
            float origW = Drawable.IntrinsicWidth;
            float origH = Drawable.IntrinsicHeight;
            float px = bx / origW;
            float py = by / origH;
            float finalX = _matrixValues[Matrix.MtransX] + GetImageWidth() * px;
            float finalY = _matrixValues[Matrix.MtransY] + GetImageHeight() * py;
            return new PointF(finalX, finalY);
        }

        private void CompatPostOnAnimation(Java.Lang.IRunnable runnable)
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.JellyBean)
            {
                PostOnAnimation(runnable);
            }
            else
            {
                PostDelayed(runnable, 1000 / AnimationFrameRate);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (_isDisposed) return;

            if (disposing)
            {
                _fling?.CancelFling();
                _fling = null;
                _doubleTapListener = null;
                _touchListener = null;
            }

            _isDisposed = true;
            base.Dispose(disposing);
        }

        // Nested classes follow...
        private sealed class GestureListener : GestureDetector.SimpleOnGestureListener
        {
            private readonly TouchImageView _view;

            public GestureListener(TouchImageView view)
            {
                _view = view ?? throw new ArgumentNullException(nameof(view));
            }

            public override bool OnSingleTapConfirmed(MotionEvent? e)
            {
                
                if (e != null)
                {
                    try
                    {
                        var point = _view.TransformCoordTouchToBitmap(e.GetX(), e.GetY(), true);
                        
                        if (_view.Drawable != null && _view.Drawable.IntrinsicWidth > 0 && _view.Drawable.IntrinsicHeight > 0)
                        {
                            // Normalize coordinates 0..1
                            var normalized = new PointF(
                                point.X / _view.Drawable.IntrinsicWidth,
                                point.Y / _view.Drawable.IntrinsicHeight
                            );
                            _view.OnPointClicked(normalized);
                        }
                        else
                        {
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                if (_view._doubleTapListener != null && e != null)
                {
                    return _view._doubleTapListener.OnSingleTapConfirmed(e);
                }
                return _view.PerformClick();
            }

            public override void OnLongPress(MotionEvent? e) => _view.PerformLongClick();

            public override bool OnFling(MotionEvent? e1, MotionEvent? e2, float velocityX, float velocityY)
            {
                _view._fling?.CancelFling();
                _view._fling = new Fling(_view, (int)velocityX, (int)velocityY);
                _view.CompatPostOnAnimation(_view._fling);
                return base.OnFling(e1, e2!, velocityX, velocityY);
            }

            public override bool OnDoubleTap(MotionEvent? e)
            {
                if (e is null) return false;

                bool consumed = _view._doubleTapListener?.OnDoubleTap(e) ?? false;
                
                if (_view._state == TouchState.None)
                {
                    float targetZoom = _view._normalizedScale == _view._minScale 
                        ? _view._maxScale 
                        : _view._minScale;
                    var doubleTap = new DoubleTapZoom(_view, targetZoom, e.GetX(), e.GetY(), false);
                    _view.CompatPostOnAnimation(doubleTap);
                    consumed = true;
                }
                
                return consumed;
            }

            public override bool OnDoubleTapEvent(MotionEvent? e)
                => e != null && (_view._doubleTapListener?.OnDoubleTapEvent(e) ?? false);
        }

        private sealed class TouchImageViewListener : Java.Lang.Object, IOnTouchListener
        {
            private readonly TouchImageView _view;
            private readonly PointF _last = new();

            public TouchImageViewListener(TouchImageView view)
            {
                _view = view ?? throw new ArgumentNullException(nameof(view));
            }

            public bool OnTouch(View? v, MotionEvent? evt)
            {
                if (evt is null) return false;

                // ? FIX: Null-check für GestureDetector und ScaleGestureDetector
                if (_view._scaleDetector is null || _view._gestureDetector is null)
                {
                    return false;
                }

                _view._touchListener?.OnTouch(v, evt);
                
                try
                {
                    _view._scaleDetector.OnTouchEvent(evt);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                
                try
                {
                    _view._gestureDetector.OnTouchEvent(evt);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                
                var curr = new PointF(evt.GetX(), evt.GetY());

                if (_view._state is TouchState.None or TouchState.Drag or TouchState.Fling)
                {
                    switch (evt.Action)
                    {
                        case MotionEventActions.Down:
                            _last.Set(curr);
                            _view._fling?.CancelFling();
                            _view.SetState(TouchState.Drag);
                            break;

                        case MotionEventActions.Move:
                            if (_view._state == TouchState.Drag)
                            {
                                float deltaX = curr.X - _last.X;
                                float deltaY = curr.Y - _last.Y;
                                float fixTransX = _view.GetFixDragTrans(deltaX, _view._viewWidth, _view.GetImageWidth());
                                float fixTransY = _view.GetFixDragTrans(deltaY, _view._viewHeight, _view.GetImageHeight());
                                _view._matrix.PostTranslate(fixTransX, fixTransY);
                                _view.FixTrans();
                                _last.Set(curr.X, curr.Y);
                            }
                            break;

                        case MotionEventActions.Up:
                        case MotionEventActions.PointerUp:
                            _view.SetState(TouchState.None);
                            break;
                    }
                }

                _view.ImageMatrix = _view._matrix;
                _view.OnMatrixChanged();
                return true;
            }
        }

        private sealed class ScaleListener : ScaleGestureDetector.SimpleOnScaleGestureListener
        {
            private readonly TouchImageView _view;

            public ScaleListener(TouchImageView view)
            {
                _view = view ?? throw new ArgumentNullException(nameof(view));
            }

            public override bool OnScaleBegin(ScaleGestureDetector? detector)
            {
                _view.SetState(TouchState.Zoom);
                return true;
            }

            public override bool OnScale(ScaleGestureDetector? detector)
            {
                if (detector is null) return false;
                
                _view.ScaleImage(detector.ScaleFactor, detector.FocusX, detector.FocusY, true);
                return true;
            }

            public override void OnScaleEnd(ScaleGestureDetector? detector)
            {
                base.OnScaleEnd(detector!);
                _view.SetState(TouchState.None);
                
                bool animateToZoomBoundary = false;
                float targetZoom = _view._normalizedScale;
                
                if (_view._normalizedScale > _view._maxScale)
                {
                    targetZoom = _view._maxScale;
                    animateToZoomBoundary = true;
                }
                else if (_view._normalizedScale < _view._minScale)
                {
                    targetZoom = _view._minScale;
                    animateToZoomBoundary = true;
                }

                if (animateToZoomBoundary)
                {
                    var doubleTap = new DoubleTapZoom(_view, targetZoom, 
                        _view._viewWidth / 2f, _view._viewHeight / 2f, true);
                    _view.CompatPostOnAnimation(doubleTap);
                }
            }
        }

        private sealed class DoubleTapZoom : Java.Lang.Object, Java.Lang.IRunnable
        {
            private readonly TouchImageView _view;
            private readonly long _startTime;
            private readonly float _startZoom;
            private readonly float _targetZoom;
            private readonly float _bitmapX;
            private readonly float _bitmapY;
            private readonly bool _stretchImageToSuper;
            private readonly AccelerateDecelerateInterpolator _interpolator = new();
            private readonly PointF _startTouch;
            private readonly PointF _endTouch;

            public DoubleTapZoom(TouchImageView view, float targetZoom, float focusX, float focusY, bool stretchImageToSuper)
            {
                _view = view ?? throw new ArgumentNullException(nameof(view));
                _view.SetState(TouchState.AnimateZoom);
                _startTime = DateTime.Now.Ticks;
                _startZoom = _view._normalizedScale;
                _targetZoom = targetZoom;
                _stretchImageToSuper = stretchImageToSuper;
                
                var bitmapPoint = _view.TransformCoordTouchToBitmap(focusX, focusY, false);
                _bitmapX = bitmapPoint.X;
                _bitmapY = bitmapPoint.Y;

                _startTouch = _view.TransformCoordBitmapToTouch(_bitmapX, _bitmapY);
                _endTouch = new PointF(_view._viewWidth / 2f, _view._viewHeight / 2f);
            }

            public void Run()
            {
                float t = Interpolate();
                float deltaScale = CalculateDeltaScale(t);
                _view.ScaleImage(deltaScale, _bitmapX, _bitmapY, _stretchImageToSuper);
                TranslateImageToCenterTouchPosition(t);
                _view.FixScaleTrans();
                _view.ImageMatrix = _view._matrix;
                _view.OnMatrixChanged();

                if (t < 1f)
                {
                    _view.CompatPostOnAnimation(this);
                }
                else
                {
                    _view.SetState(TouchState.None);
                }
            }

            private void TranslateImageToCenterTouchPosition(float t)
            {
                float targetX = _startTouch.X + t * (_endTouch.X - _startTouch.X);
                float targetY = _startTouch.Y + t * (_endTouch.Y - _startTouch.Y);
                var curr = _view.TransformCoordBitmapToTouch(_bitmapX, _bitmapY);
                _view._matrix.PostTranslate(targetX - curr.X, targetY - curr.Y);
            }

            private float Interpolate()
            {
                long currTime = DateTime.Now.Ticks;
                float elapsed = (currTime - _startTime) / ZoomAnimationDuration;
                elapsed = Math.Min(1f, elapsed);
                return _interpolator.GetInterpolation(elapsed);
            }

            private float CalculateDeltaScale(float t)
            {
                float zoom = _startZoom + t * (_targetZoom - _startZoom);
                return zoom / _view._normalizedScale;
            }
        }

        private sealed class Fling : Java.Lang.Object, Java.Lang.IRunnable
        {
            private readonly TouchImageView _view;
            private readonly Scroller _scroller;
            private int _currX;
            private int _currY;

            public Fling(TouchImageView view, int velocityX, int velocityY)
            {
                _view = view ?? throw new ArgumentNullException(nameof(view));
                _view.SetState(TouchState.Fling);
                _scroller = new Scroller(_view._context);
                _view._matrix.GetValues(_view._matrixValues);

                int startX = (int)_view._matrixValues[Matrix.MtransX];
                int startY = (int)_view._matrixValues[Matrix.MtransY];

                int minX, maxX, minY, maxY;

                if (_view.GetImageWidth() > _view._viewWidth)
                {
                    minX = _view._viewWidth - (int)_view.GetImageWidth();
                    maxX = 0;
                }
                else
                {
                    minX = maxX = startX;
                }

                if (_view.GetImageHeight() > _view._viewHeight)
                {
                    minY = _view._viewHeight - (int)_view.GetImageHeight();
                    maxY = 0;
                }
                else
                {
                    minY = maxY = startY;
                }

                _scroller.Fling(startX, startY, velocityX, velocityY, minX, maxX, minY, maxY);
                _currX = startX;
                _currY = startY;
            }

            public void CancelFling()
            {
                _view.SetState(TouchState.None);
                _scroller.ForceFinished(true);
            }

            public void Run()
            {
                if (_scroller.IsFinished) return;

                if (_scroller.ComputeScrollOffset())
                {
                    int newX = _scroller.CurrX;
                    int newY = _scroller.CurrY;
                    int transX = newX - _currX;
                    int transY = newY - _currY;
                    _currX = newX;
                    _currY = newY;
                    _view._matrix.PostTranslate(transX, transY);
                    _view.FixTrans();
                    _view.ImageMatrix = _view._matrix;
                    _view.OnMatrixChanged();
                    _view.CompatPostOnAnimation(this);
                }
            }
        }

        private sealed class ZoomVariables(float scale, float focusX, float focusY, ScaleType scaleType)
        {
            public float Scale { get; } = scale;
            public float FocusX { get; } = focusX;
            public float FocusY { get; } = focusY;
            public ScaleType ScaleType { get; } = scaleType;
        }
    }
}
