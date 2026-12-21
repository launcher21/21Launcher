using Android.Animation;
using Android.Content;
using Android.Runtime;
using Android.Util;
using AG = Android.Graphics;

namespace Launcher21
{
    /// <summary>
    /// Radar display for geofencing tiles: home in the center, persons as blips by distance,
    /// rotating sweep animation while the view is attached and visible.
    /// </summary>
    [Register("launcher21.GeofenceRadarView")]
    public class GeofenceRadarView : Android.Views.View
    {
        /// <param name="Bearing">Compass direction from home in degrees (0 = north, clockwise); null = unknown.</param>
        public sealed record Blip(string Name, bool AtHome, double Distance, double? Bearing = null);

        private const float SweepWidth = 70f;
        private readonly AG.Paint _paint = new(AG.PaintFlags.AntiAlias);
        private readonly AG.Paint _sweepPaint = new(AG.PaintFlags.AntiAlias);
        private IReadOnlyList<Blip> _blips = [];
        private bool _anyoneHome;
        private bool _active = true;
        private float _angle;
        private ValueAnimator? _animator;
        private AG.Shader? _sweepShader;
        private int _shaderColor;
        private float _shaderCx, _shaderCy;
        private readonly List<(Blip Blip, float X, float Y, float R)> _hitAreas = [];
        private readonly AG.Paint _labelPaint = new(AG.PaintFlags.AntiAlias);
        private Blip? _selected;
        private Blip? _pressed;
        private readonly Action _clearSelection;

        public GeofenceRadarView(Context context) : base(context) { _clearSelection = ClearSelection; }
        public GeofenceRadarView(Context context, IAttributeSet? attrs) : base(context, attrs) { _clearSelection = ClearSelection; }
        protected GeofenceRadarView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { _clearSelection = ClearSelection; }

        private void ClearSelection()
        {
            _selected = null;
            Invalidate();
        }

        private Blip? HitTest(float x, float y)
        {
            Blip? best = null;
            float bestDist = float.MaxValue;
            foreach (var (blip, bx, by, r) in _hitAreas)
            {
                float dx = x - bx, dy = y - by;
                float d = dx * dx + dy * dy;
                float touch = Math.Max(r * 2.5f, 24f * Resources!.DisplayMetrics!.Density);
                if (d <= touch * touch && d < bestDist) { best = blip; bestDist = d; }
            }
            return best;
        }

        // Only taps on a person are consumed; everything else reaches the tile
        public override bool OnTouchEvent(Android.Views.MotionEvent? e)
        {
            if (e is null) return false;
            switch (e.Action)
            {
                case Android.Views.MotionEventActions.Down:
                    _pressed = HitTest(e.GetX(), e.GetY());
                    return _pressed is not null;
                case Android.Views.MotionEventActions.Up:
                    if (_pressed is not null && HitTest(e.GetX(), e.GetY()) == _pressed)
                    {
                        _selected = _pressed;
                        RemoveCallbacks(_clearSelection);
                        PostDelayed(_clearSelection, 3000);
                        Invalidate();
                    }
                    _pressed = null;
                    return true;
                case Android.Views.MotionEventActions.Cancel:
                    _pressed = null;
                    return true;
            }
            return _pressed is not null;
        }

        public void SetData(IReadOnlyList<Blip> blips, bool anyoneHome, bool active)
        {
            _blips = blips;
            _anyoneHome = anyoneHome;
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

        /// <summary>Stops the sweep while the hosting page is not visible.</summary>
        public void SetPaused(bool paused)
        {
            if (_paused == paused) return;
            _paused = paused;
            UpdateAnimation();
        }

        private void UpdateAnimation()
        {
            bool run = _active && !_paused && IsAttachedToWindow && IsShown;
            if (!run) { StopAnimation(); return; }
            if (_animator is not null) return;
            _animator = ValueAnimator.OfFloat(0f, 360f);
            _animator!.SetDuration(6000);
            _animator.RepeatCount = ValueAnimator.Infinite;
            _animator.SetInterpolator(new Android.Views.Animations.LinearInterpolator());
            _animator.Update += (_, e) =>
            {
                _angle = (float)(e.Animation.AnimatedValue ?? 0f);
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

        /// <summary>Stable angle per person so blips do not jump between refreshes.</summary>
        private static float BlipAngle(string name)
        {
            uint h = 2166136261;
            foreach (char c in name) h = (h ^ c) * 16777619;
            return h % 360;
        }

        protected override void OnDraw(AG.Canvas canvas)
        {
            base.OnDraw(canvas);
            try
            {
                float w = Width - PaddingLeft - PaddingRight;
                float h = Height - PaddingTop - PaddingBottom;
                float radius = Math.Min(w, h) / 2f - 2f;
                if (radius <= 0) return;
                float cx = PaddingLeft + w / 2f;
                float cy = PaddingTop + h / 2f;

                AG.Color text = AppLayout.AppStyle?.ColorText ?? AG.Color.White;
                AG.Color accent = AppLayout.AppStyle?.ColorAccent ?? text;
                float stroke = Math.Max(1.5f, radius / 40f);

                // Rings and cross; inner ring area tinted as "home" zone
                _paint.SetStyle(AG.Paint.Style.Fill);
                _paint.Color = WithAlpha(accent, 28);
                canvas.DrawCircle(cx, cy, radius / 3f, _paint);
                _paint.SetStyle(AG.Paint.Style.Stroke);
                _paint.StrokeWidth = stroke;
                _paint.Color = WithAlpha(text, 70);
                for (int i = 1; i <= 3; i++) canvas.DrawCircle(cx, cy, radius * i / 3f, _paint);
                _paint.Color = WithAlpha(text, 35);
                canvas.DrawLine(cx - radius, cy, cx + radius, cy, _paint);
                canvas.DrawLine(cx, cy - radius, cx, cy + radius, _paint);

                // Sweep
                if (_active)
                {
                    if (_sweepShader is null || _shaderColor != accent.ToArgb() || _shaderCx != cx || _shaderCy != cy)
                    {
                        _sweepShader?.Dispose();
                        float f = SweepWidth / 360f;
                        _sweepShader = new AG.SweepGradient(cx, cy,
                            [WithAlpha(accent, 0).ToArgb(), WithAlpha(accent, 0).ToArgb(), WithAlpha(accent, 140).ToArgb()],
                            [0f, 1f - f, 1f]);
                        _shaderColor = accent.ToArgb();
                        _shaderCx = cx; _shaderCy = cy;
                    }
                    _sweepPaint.SetShader(_sweepShader);
                    canvas.Save();
                    canvas.Rotate(_angle, cx, cy);
                    canvas.DrawCircle(cx, cy, radius, _sweepPaint);
                    canvas.Restore();
                    _paint.Color = WithAlpha(accent, 200);
                    double rad = _angle * Math.PI / 180.0;
                    canvas.DrawLine(cx, cy, cx + (float)Math.Cos(rad) * radius, cy + (float)Math.Sin(rad) * radius, _paint);
                }

                // Home
                _paint.SetStyle(AG.Paint.Style.Fill);
                _paint.Color = _anyoneHome ? accent : WithAlpha(text, 160);
                canvas.DrawCircle(cx, cy, radius * 0.06f, _paint);

                // Persons
                _hitAreas.Clear();
                (string Name, float X, float Y, float R)? label = null;
                // Persons at home are spread evenly on a ring inside the home zone; overflow shown as count badge
                var home = _blips.Where(b => b.AtHome).OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                const float homeRing = 0.19f;
                int capacity = Math.Max(1, (int)(2 * Math.PI * homeRing / (0.08f * 2.6f)));
                bool overflow = home.Count > capacity;
                int homeVisible = Math.Min(home.Count, capacity);
                foreach (var blip in _blips)
                {
                    int homeIndex = blip.AtHome ? home.IndexOf(blip) : -1;
                    if (homeIndex >= homeVisible) continue;
                    // Canvas angle 0 = east; compass 0 = north (north at the top of the radar)
                    float a = blip.AtHome
                        ? (270f + 360f * homeIndex / homeVisible) % 360f
                        : blip.Bearing is { } b ? (float)(((b - 90) % 360 + 360) % 360) : BlipAngle(blip.Name);
                    float dist = blip.AtHome ? (homeVisible == 1 && !overflow ? 0.15f : homeRing) : 0.4f + 0.55f * (float)Math.Clamp(blip.Distance, 0, 1);
                    double rad = a * Math.PI / 180.0;
                    float bx = cx + (float)Math.Cos(rad) * radius * dist;
                    float by = cy + (float)Math.Sin(rad) * radius * dist;

                    // Blip glows after the sweep passed and fades out
                    float since = _active ? (_angle - a + 360f) % 360f : 360f;
                    float glow = Math.Max(0f, 1f - since / 300f);
                    var color = blip.AtHome ? accent : text;
                    float r = radius * 0.08f;
                    if (glow > 0)
                    {
                        _paint.Color = WithAlpha(color, (int)(90 * glow));
                        canvas.DrawCircle(bx, by, r * (1.4f + glow), _paint);
                    }
                    _paint.Color = WithAlpha(color, (int)(140 + 115 * glow));
                    DrawPerson(canvas, bx, by, r * 1.15f);
                    _hitAreas.Add((blip, bx, by, r));
                    if (_selected is not null && _selected.Name == blip.Name)
                        label = (blip.Name, bx, by, r);
                }

                if (overflow)
                {
                    float density = Resources!.DisplayMetrics!.Density;
                    string count = home.Count.ToString();
                    float br = Math.Max(radius * 0.1f, 9f * density);
                    _paint.SetStyle(AG.Paint.Style.Fill);
                    _paint.Color = accent;
                    canvas.DrawCircle(cx, cy, br, _paint);
                    _labelPaint.TextSize = br * 1.1f;
                    _labelPaint.Color = AppLayout.AppStyle?.CardColorBackground ?? AG.Color.Black;
                    _labelPaint.FakeBoldText = true;
                    float tw = _labelPaint.MeasureText(count);
                    canvas.DrawText(count, cx - tw / 2f, cy - (_labelPaint.Ascent() + _labelPaint.Descent()) / 2f, _labelPaint);
                    _labelPaint.FakeBoldText = false;
                }

                // Name of the tapped person
                if (label is { } l && !string.IsNullOrEmpty(l.Name))
                {
                    float density = Resources!.DisplayMetrics!.Density;
                    _labelPaint.TextSize = 13f * density;
                    _labelPaint.Color = text;
                    float tw = _labelPaint.MeasureText(l.Name);
                    float pad = 6f * density;
                    float th = _labelPaint.TextSize;
                    float lx = Math.Clamp(l.X - tw / 2f, pad, Width - tw - pad);
                    float ly = l.Y - l.R - pad - th;
                    if (ly < pad) ly = l.Y + l.R + pad;
                    var rect = new AG.RectF(lx - pad, ly - pad / 2f, lx + tw + pad, ly + th + pad);
                    _paint.SetStyle(AG.Paint.Style.Fill);
                    _paint.Color = WithAlpha(AppLayout.AppStyle?.CardColorBackground ?? AG.Color.Black, 220);
                    canvas.DrawRoundRect(rect, rect.Height() / 2f, rect.Height() / 2f, _paint);
                    canvas.DrawText(l.Name, lx, ly + th - _labelPaint.Descent() / 2f, _labelPaint);
                }
            }
            catch (Exception exSwallowed) { AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Small person symbol (head + shoulders) centered at x/y, using the current fill paint.</summary>
        private void DrawPerson(AG.Canvas canvas, float x, float y, float size)
        {
            _paint.SetStyle(AG.Paint.Style.Fill);
            float head = size * 0.38f;
            canvas.DrawCircle(x, y - size * 0.42f, head, _paint);
            using var body = new AG.RectF(x - size * 0.75f, y + size * 0.05f, x + size * 0.75f, y + size * 1.55f);
            canvas.DrawArc(body, 180f, 180f, true, _paint);
        }

        private static AG.Color WithAlpha(AG.Color c, int alpha) => new(c.R, c.G, c.B, (byte)Math.Clamp(alpha, 0, 255));
    }
}
