using Android.Content;
using Android.Runtime;
using Android.Util;
using Android.Widget;
using AG = Android.Graphics;
using AGD = Android.Graphics.Drawables;

namespace Launcher21
{
    /// <summary>
    /// Own neumorphic shape container (replacement for the sshadkany library shapes).
    /// The shape and its shadows are drawn inside the view bounds, so no negative margins are needed.
    /// </summary>
    public abstract class NeoShapeView : FrameLayout
    {
        private readonly NeoDrawable _drawable;

        protected NeoShapeView(Context context, bool circle) : base(context)
        {
            _drawable = new NeoDrawable(circle);
            Background = _drawable;
        }

        protected NeoShapeView(Context context, IAttributeSet? attrs, bool circle) : base(context, attrs)
        {
            _drawable = new NeoDrawable(circle);
            Background = _drawable;
        }

        protected NeoShapeView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
        {
            _drawable = new NeoDrawable(this is NeoCircleView);
        }

        public NeoDrawable Shape => _drawable;

        /// <summary>Keeps the pressed look until this time (Environment.TickCount64), e.g. as feedback for fire-and-forget actions.</summary>
        public long HoldPressedUntil { get; set; }

        /// <summary>Pressed (inner shadow) look instead of the raised look.</summary>
        public bool Inset
        {
            get => _drawable.Inset;
            set
            {
                if (_drawable.Inset == value) return;
                _drawable.Inset = value;
                _drawable.InvalidateSelf();
            }
        }
    }

    [Register("launcher21.NeoRectView")]
    public class NeoRectView : NeoShapeView
    {
        public NeoRectView(Context context) : base(context, false) { }
        public NeoRectView(Context context, IAttributeSet? attrs) : base(context, attrs, false) { }
        protected NeoRectView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }
    }

    [Register("launcher21.NeoCircleView")]
    public class NeoCircleView : NeoShapeView
    {
        public NeoCircleView(Context context) : base(context, true) { }
        public NeoCircleView(Context context, IAttributeSet? attrs) : base(context, attrs, true) { }
        protected NeoCircleView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }

        private const float MaxPaddingRatio = 0.12f;
        private int _shapeInset = -1;
        private int _minPadding;

        /// <summary>
        /// Sets the padding (shadow inset + minimum padding). The minimum padding is limited relative
        /// to the button size and re-evaluated whenever the size changes (e.g. on the first layout).
        /// </summary>
        public void ApplyNeoPadding(int shapeInset, int minPadding)
        {
            _shapeInset = shapeInset;
            _minPadding = minPadding;
            UpdateNeoPadding(Math.Min(Width, Height));
        }

        private void UpdateNeoPadding(int size)
        {
            if (_shapeInset < 0) return;
            int min = size > 0 ? Math.Min(_minPadding, (int)Math.Round(size * MaxPaddingRatio)) : _minPadding;
            int padding = _shapeInset + min;
            if (PaddingLeft != padding || PaddingTop != padding || PaddingRight != padding || PaddingBottom != padding)
                SetPadding(padding, padding, padding, padding);
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            // Adjust the padding before the children are measured, so the icon has its final size on the first layout
            int w = Android.Views.View.MeasureSpec.GetSize(widthMeasureSpec);
            int h = Android.Views.View.MeasureSpec.GetSize(heightMeasureSpec);
            bool wKnown = w > 0;
            bool hKnown = h > 0;
            int size = wKnown && hKnown ? Math.Min(w, h) : wKnown ? w : hKnown ? h : 0;
            if (size > 0) UpdateNeoPadding(size);
            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            int size = Math.Min(w, h);
            if (size > 0 && size != Math.Min(oldw, oldh))
            {
                // Fallback if the final size differs from the measured size
                Post(() => UpdateNeoPadding(Math.Min(Width, Height)));
            }
        }
    }

    /// <summary>
    /// Draws a neumorphic rounded rectangle or circle: raised (drop shadow) or pressed (inner shadow).
    /// With <see cref="ShadowSize"/> 0 it draws a flat shape with optional border.
    /// </summary>
    public class NeoDrawable(bool circle) : AGD.Drawable
    {
        private readonly AG.Paint _paint = new(AG.PaintFlags.AntiAlias);
        // Reused per draw: every new Java object would also create a managed peer and GC work on both sides.
        private readonly AG.RectF _rect = new();
        private readonly AG.RectF _borderRect = new();
        private readonly AG.Rect _bounds = new();
        private readonly AG.Rect _outlineRect = new();
        private readonly AG.Path _shapePath = new();
        private readonly AG.Path _framePath = new();

        public bool Circle { get; } = circle;
        public bool Inset { get; set; }
        public int ShadowSize { get; set; }
        /// <summary>Distance between view bounds and the drawn shape (px). Negative values are not allowed.</summary>
        public int ShapeInset { get; set; }
        public float CornerRadius { get; set; }
        public AG.Color BackgroundColor { get; set; } = AG.Color.Transparent;
        public AG.Color DarkColor { get; set; } = AG.Color.Transparent;
        public AG.Color LightColor { get; set; } = AG.Color.Transparent;
        public AG.Color BorderColor { get; set; } = AG.Color.Transparent;
        public int BorderWidth { get; set; }

        private AG.RectF ShapeRect()
        {
            CopyBounds(_bounds);
            float inset = ShapeInset;
            var rect = _rect;
            rect.Set(_bounds.Left + inset, _bounds.Top + inset, _bounds.Right - inset, _bounds.Bottom - inset);
            if (Circle)
            {
                float size = Math.Min(rect.Width(), rect.Height());
                float cx = rect.CenterX(), cy = rect.CenterY();
                rect.Set(cx - (size / 2), cy - (size / 2), cx + (size / 2), cy + (size / 2));
            }
            return rect;
        }

        private float Radius(AG.RectF rect) => Circle ? rect.Width() / 2 : CornerRadius;

        private AG.Path ShapePath(AG.RectF rect)
        {
            var path = _shapePath;
            path.Reset();
            float r = Radius(rect);
            path.AddRoundRect(rect, r, r, AG.Path.Direction.Cw!);
            return path;
        }

        public override void Draw(AG.Canvas canvas)
        {
            var rect = ShapeRect();
            if (rect.Width() <= 0 || rect.Height() <= 0) return;
            float r = Radius(rect);
            float offset = ShadowSize * 0.7f;

            _paint.SetStyle(AG.Paint.Style.Fill);
            if (ShadowSize > 0 && !Inset)
            {
                _paint.Color = BackgroundColor;
                _paint.SetShadowLayer(ShadowSize, offset, offset, DarkColor);
                canvas.DrawRoundRect(rect, r, r, _paint);
                _paint.SetShadowLayer(ShadowSize, -offset, -offset, LightColor);
                canvas.DrawRoundRect(rect, r, r, _paint);
                _paint.ClearShadowLayer();
            }
            else
            {
                _paint.Color = BackgroundColor;
                canvas.DrawRoundRect(rect, r, r, _paint);
            }

            if (ShadowSize > 0 && Inset)
                DrawInnerShadow(canvas, rect, offset);

            if (BorderWidth > 0)
            {
                _paint.SetStyle(AG.Paint.Style.Stroke);
                _paint.StrokeWidth = BorderWidth;
                _paint.Color = BorderColor;
                float half = BorderWidth / 2f;
                var borderRect = _borderRect;
                borderRect.Set(rect.Left + half, rect.Top + half, rect.Right - half, rect.Bottom - half);
                float br = Math.Max(0, r - half);
                canvas.DrawRoundRect(borderRect, br, br, _paint);
                _paint.SetStyle(AG.Paint.Style.Fill);
            }
        }

        // A frame around the shape casts its shadow into the (clipped) shape area
        private void DrawInnerShadow(AG.Canvas canvas, AG.RectF rect, float offset)
        {
            var shape = ShapePath(rect);
            float pad = ShadowSize * 3;
            var frame = _framePath;
            frame.Reset();
            frame.AddRect(rect.Left - pad, rect.Top - pad, rect.Right + pad, rect.Bottom + pad, AG.Path.Direction.Cw!);
            frame.AddPath(shape);
            frame.SetFillType(AG.Path.FillType.EvenOdd!);

            canvas.Save();
            canvas.ClipPath(shape);
            _paint.Color = DarkColor;
            _paint.SetShadowLayer(ShadowSize, offset, offset, DarkColor);
            canvas.DrawPath(frame, _paint);
            _paint.Color = LightColor;
            _paint.SetShadowLayer(ShadowSize, -offset, -offset, LightColor);
            canvas.DrawPath(frame, _paint);
            _paint.ClearShadowLayer();
            canvas.Restore();
        }

        public override void GetOutline(AG.Outline outline)
        {
            var rect = ShapeRect();
            if (rect.Width() <= 0 || rect.Height() <= 0) return;
            var r = _outlineRect;
            r.Set((int)rect.Left, (int)rect.Top, (int)rect.Right, (int)rect.Bottom);
            if (Circle) outline.SetOval(r);
            else outline.SetRoundRect(r, CornerRadius);
        }

        public override void SetAlpha(int alpha) => _paint.Alpha = alpha;
        public override void SetColorFilter(AG.ColorFilter? colorFilter) => _paint.SetColorFilter(colorFilter);
        [Obsolete("Required by Drawable")]
        public override int Opacity => (int)AG.Format.Translucent;
    }
}
