using Android.Animation;
using Android.Content;
using Android.Runtime;
using Android.Util;
using AG = Android.Graphics;

namespace Launcher21
{
    /// <summary>
    /// Solar producer display: sun on the left, house on the right, energy dots flowing
    /// from sun to house with speed/density by current power relative to peak power.
    /// </summary>
    [Register("launcher21.SolarFlowView")]
    public class SolarFlowView : Android.Views.View
    {
        private readonly AG.Paint _paint = new(AG.PaintFlags.AntiAlias);
        private readonly AG.Paint _textPaint = new(AG.PaintFlags.AntiAlias);
        private readonly AG.Path _path = new();
        private double? _power;
        public const int AutoPeakPower = 800;
        private double _peak;
        private string _powerText = "–";
        private bool _active = true;
        private float _phase;
        private float _ratio;
        private long _lastFrame;
        private ValueAnimator? _animator;

        public SolarFlowView(Context context) : base(context) { }
        public SolarFlowView(Context context, IAttributeSet? attrs) : base(context, attrs) { }
        protected SolarFlowView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }

        /// <param name="power">Current power in W (null = unknown).</param>
        /// <param name="peakPower">Nominal peak power in W (0 = auto).</param>
        public void SetData(double? power, int peakPower, string powerText, bool active)
        {
            _power = power;
            // Auto peak: grows with observed maximum, at least a typical balcony plant (800 W)
            if (peakPower > 0) _peak = peakPower;
            else _peak = Math.Max(Math.Max(_peak, AutoPeakPower), power ?? 0);
            _ratio = power is > 0 && _peak > 0 ? (float)Math.Clamp(power.Value / _peak, 0, 1) : 0f;
            _powerText = powerText;
            _active = active;
            UpdateAnimation();
            Invalidate();
        }

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            UpdateAnimation();
        }

        protected override void OnDetachedFromWindow()
        {
            StopAnimation();
            base.OnDetachedFromWindow();
        }

        protected override void OnVisibilityChanged(Android.Views.View changedView, [GeneratedEnum] Android.Views.ViewStates visibility)
        {
            base.OnVisibilityChanged(changedView, visibility);
            UpdateAnimation();
        }

        private bool _paused;

        /// <summary>Stops the flow while the hosting page is not visible.</summary>
        public void SetPaused(bool paused)
        {
            if (_paused == paused) return;
            _paused = paused;
            UpdateAnimation();
        }

        private void UpdateAnimation()
        {
            bool run = _active && !_paused && _ratio > 0 && IsAttachedToWindow && IsShown;
            if (!run) { StopAnimation(); return; }
            if (_animator is not null) return;
            _animator = ValueAnimator.OfFloat(0f, 1f);
            _animator!.SetDuration(1000);
            _animator.RepeatCount = ValueAnimator.Infinite;
            _animator.SetInterpolator(new Android.Views.Animations.LinearInterpolator());
            _lastFrame = 0;
            _animator.Update += (_, _) =>
            {
                long now = Java.Lang.JavaSystem.CurrentTimeMillis();
                if (_lastFrame != 0)
                {
                    // Speed 0.15..0.8 path lengths per second
                    float speed = 0.15f + 0.65f * _ratio;
                    _phase = (_phase + speed * (now - _lastFrame) / 1000f) % 1f;
                }
                _lastFrame = now;
                Invalidate();
            };
            _animator.Start();
        }

        private void StopAnimation()
        {
            _animator?.Cancel();
            _animator?.Dispose();
            _animator = null;
        }

        protected override void OnDraw(AG.Canvas canvas)
        {
            base.OnDraw(canvas);
            try
            {
                float w = Width - PaddingLeft - PaddingRight;
                float h = Height - PaddingTop - PaddingBottom;
                if (w <= 0 || h <= 0) return;
                float left = PaddingLeft, top = PaddingTop;

                AG.Color text = AppLayout.AppStyle?.ColorText ?? AG.Color.White;
                AG.Color accent = AppLayout.AppStyle?.ColorAccent ?? text;
                var sunColor = new AG.Color(255, 193, 7);
                bool producing = _active && _ratio > 0;

                // Flat strip: sun left, house right, power value above the flow line
                float unit = Math.Min(w / 4.2f, h / 1.6f);
                float iconY = top + h * 0.55f;
                float sunX = left + unit * 0.75f;
                float houseX = left + w - unit * 0.75f;
                float sunR = unit * 0.32f;

                // Power text on top
                _textPaint.Color = text;
                _textPaint.TextAlign = AG.Paint.Align.Center;
                _textPaint.FakeBoldText = true;
                _textPaint.TextSize = unit * 0.34f;
                canvas.DrawText(_powerText, left + w / 2f, iconY - unit * 0.18f, _textPaint);
                _textPaint.FakeBoldText = false;

                // Sun: glow by ratio, grey when not producing
                var sun = producing ? sunColor : WithAlpha(text, 110);
                _paint.SetStyle(AG.Paint.Style.Fill);
                if (producing && _ratio > 0.05f)
                {
                    // Soft radial glow, fading out to transparent
                    float glowR = sunR * (1.6f + 0.6f * _ratio);
                    using var glow = new AG.RadialGradient(sunX, iconY, glowR,
                        [WithAlpha(sunColor, (int)(30 + 90 * _ratio)).ToArgb(), WithAlpha(sunColor, 0).ToArgb()],
                        [0.5f, 1f], AG.Shader.TileMode.Clamp!);
                    _paint.SetShader(glow);
                    canvas.DrawCircle(sunX, iconY, glowR, _paint);
                    _paint.SetShader(null);
                }
                _paint.Color = sun;
                canvas.DrawCircle(sunX, iconY, sunR, _paint);
                _paint.SetStyle(AG.Paint.Style.Stroke);
                _paint.StrokeWidth = Math.Max(1.5f, sunR * 0.18f);
                _paint.StrokeCap = AG.Paint.Cap.Round;
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                    canvas.DrawLine(sunX + c * sunR * 1.35f, iconY + s * sunR * 1.35f,
                        sunX + c * sunR * 1.75f, iconY + s * sunR * 1.75f, _paint);
                }

                // House
                float hw = unit * 0.38f;
                _paint.Color = producing ? accent : WithAlpha(text, 160);
                _paint.StrokeJoin = AG.Paint.Join.Round;
                _path.Reset();
                _path.MoveTo(houseX - hw, iconY - hw * 0.1f);
                _path.LineTo(houseX, iconY - hw * 1.05f);
                _path.LineTo(houseX + hw, iconY - hw * 0.1f);
                _path.MoveTo(houseX - hw * 0.75f, iconY - hw * 0.35f);
                _path.LineTo(houseX - hw * 0.75f, iconY + hw * 0.85f);
                _path.LineTo(houseX + hw * 0.75f, iconY + hw * 0.85f);
                _path.LineTo(houseX + hw * 0.75f, iconY - hw * 0.35f);
                canvas.DrawPath(_path, _paint);

                // Flow line
                float x0 = sunX + sunR * 2f, x1 = houseX - hw * 1.2f;
                if (x1 > x0)
                {
                    _paint.StrokeWidth = Math.Max(1f, unit * 0.04f);
                    _paint.Color = WithAlpha(text, 50);
                    canvas.DrawLine(x0, iconY, x1, iconY, _paint);
                    if (producing)
                    {
                        _paint.SetStyle(AG.Paint.Style.Fill);
                        int dots = 2 + (int)Math.Round(4 * _ratio);
                        float dotR = unit * (0.05f + 0.04f * _ratio);
                        for (int i = 0; i < dots; i++)
                        {
                            float t = (_phase + (float)i / dots) % 1f;
                            // Fade in/out at the ends
                            float fade = Math.Min(1f, Math.Min(t, 1f - t) * 6f);
                            _paint.Color = WithAlpha(sunColor, (int)(255 * fade));
                            canvas.DrawCircle(x0 + (x1 - x0) * t, iconY, dotR, _paint);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SolarFlowView.OnDraw: {ex.Message}");
            }
        }

        private static AG.Color WithAlpha(AG.Color c, int alpha) =>
            new(c.R, c.G, c.B, (byte)Math.Clamp(alpha, 0, 255));
    }
}
