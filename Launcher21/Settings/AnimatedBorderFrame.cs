using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views.Animations;
using Android.Widget;
using Launcher21.Layout;

namespace Launcher21
{
    /// <summary>
    /// FrameLayout that draws a colorful, rotating gradient border around its child.
    /// </summary>
    public sealed class AnimatedBorderFrame : FrameLayout
    {
        private static readonly int[] BorderColors =
        [
            Color.ParseColor("#FF1744"), Color.ParseColor("#FF9100"), Color.ParseColor("#FFEA00"),
            Color.ParseColor("#00E676"), Color.ParseColor("#00B0FF"), Color.ParseColor("#D500F9"),
            Color.ParseColor("#FF1744")
        ];

        private readonly Paint _paint = new(PaintFlags.AntiAlias);
        private readonly Matrix _matrix = new();
        private readonly RectF _rect = new();
        private SweepGradient? _shader;
        private ValueAnimator? _animator;
        private float _angle;
        private float _strokeWidth;
        private float _cornerRadius;

        public AnimatedBorderFrame(Context context) : base(context) { Init(); }

        public AnimatedBorderFrame(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { Init(); }

        private void Init()
        {
            _strokeWidth = AppLayout.DpToPixel(3);
            _cornerRadius = AppLayout.DpToPixel(8);
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeWidth = _strokeWidth;
            int pad = (int)Math.Ceiling(_strokeWidth);
            SetPadding(pad, pad, pad, pad);
            SetWillNotDraw(false);
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            _shader = new SweepGradient(w / 2f, h / 2f, BorderColors, null);
            _paint.SetShader(_shader);
            float half = _strokeWidth / 2f;
            _rect.Set(half, half, w - half, h - half);
        }

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            _animator?.Cancel();
            _animator = ValueAnimator.OfFloat(0f, 360f);
            if (_animator is null) return;
            _animator.SetDuration(3000);
            _animator.RepeatCount = ValueAnimator.Infinite;
            _animator.SetInterpolator(new LinearInterpolator());
            _animator.Update += (_, e) =>
            {
                _angle = (float)(e.Animation.AnimatedValue ?? 0f);
                Invalidate();
            };
            _animator.Start();
        }

        protected override void OnDetachedFromWindow()
        {
            _animator?.Cancel();
            _animator = null;
            base.OnDetachedFromWindow();
        }

        protected override void DispatchDraw(Canvas canvas)
        {
            base.DispatchDraw(canvas);
            if (_shader is null) return;
            _matrix.SetRotate(_angle, Width / 2f, Height / 2f);
            _shader.SetLocalMatrix(_matrix);
            canvas.DrawRoundRect(_rect, _cornerRadius, _cornerRadius, _paint);
        }
    }
}
