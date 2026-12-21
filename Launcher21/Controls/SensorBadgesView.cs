using Android.Animation;
using Android.Content;
using Android.Runtime;
using Android.Util;
using Android.Views;
using AG = Android.Graphics;

namespace Launcher21
{
    /// <summary>
    /// Sensor badges of a device tile (max 2 rows x 3 badges), drawn in one view instead of
    /// one LinearLayout/ImageView/TextView per badge. A single badge in a row is centered (half width).
    /// Text size is the same for all badges (largest size that fits every badge).
    /// </summary>
    [Register("launcher21.SensorBadgesView")]
    public class SensorBadgesView : View
    {
        public sealed class Badge
        {
            public int IconResource;
            public string? Text; // null = icon only (e.g. "..." overflow badge)
            public AG.Color Background;
            public bool Blink;
            public bool IsOverflow;
        }

        private const int BadgesPerRow = 3;
        private const float HeightTextScale = 1.5f;
        private const float CornerRadius = 15f;

        private readonly AG.Paint _bgPaint = new(AG.PaintFlags.AntiAlias);
        private readonly AG.Paint _textPaint = new(AG.PaintFlags.AntiAlias);
        private readonly AG.RectF _rect = new();
        private readonly AG.Rect _iconRect = new();
        private readonly Dictionary<int, AG.Drawables.Drawable> _icons = new();
        private readonly List<Badge> _row1 = new();
        private readonly List<Badge> _row2 = new();
        private readonly List<(Badge Badge, AG.RectF Rect)> _layout = new();
        private AG.Color _textColor = AG.Color.White;
        private float _restAlpha = 1f;
        private float _blinkFactor = 1f;
        private float _textSize;
        private bool _layoutDirty = true;
        private ValueAnimator? _blinkAnimator;
        private AG.RectF? _pressedOverflow;

        /// <summary>Tap on the overflow badge; anchor rect is relative to this view.</summary>
        public event Action<SensorBadgesView, AG.RectF>? OverflowClick;

        public SensorBadgesView(Context context) : base(context) { Init(); }
        public SensorBadgesView(Context context, IAttributeSet? attrs) : base(context, attrs) { Init(); }
        protected SensorBadgesView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }

        private float Dp(float v) => v * (Resources?.DisplayMetrics?.Density ?? 1f);

        private void Init()
        {
            _textPaint.TextAlign = AG.Paint.Align.Left;
        }

        public void SetBadges(IReadOnlyList<Badge> row1, IReadOnlyList<Badge> row2, AG.Color textColor, AG.Typeface? typeface, float restAlpha)
        {
            _row1.Clear(); _row1.AddRange(row1);
            _row2.Clear(); _row2.AddRange(row2);
            _textColor = textColor;
            if (typeface is not null && _textPaint.Typeface != typeface) _textPaint.SetTypeface(typeface);
            _restAlpha = restAlpha;
            _layoutDirty = true;
            UpdateBlink();
            Invalidate();
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            _layoutDirty = true;
        }

        private void ComputeLayout()
        {
            _layoutDirty = false;
            _layout.Clear();
            int rows = _row2.Count > 0 ? 2 : (_row1.Count > 0 ? 1 : 0);
            if (rows == 0 || Width <= 0 || Height <= 0) return;

            float maxText = Resources?.GetDimension(Resource.Dimension.fontSizeSmall) ?? Dp(12);
            float minText = TypedValue.ApplyDimension(ComplexUnitType.Sp, 1, Resources?.DisplayMetrics);
            float padV = Dp(1), padH = Dp(4), margin = Dp(1), gap = Dp(3);
            float rowHeight = Height / (float)rows;
            float badgeHeight = Math.Min((float)Math.Ceiling(maxText * HeightTextScale) + 2 * padV, rowHeight - 2 * margin);

            float size = maxText;
            for (int r = 0; r < rows; r++)
            {
                var row = r == 0 ? _row1 : _row2;
                // A single badge takes half the width and is centered
                int slots = row.Count == 1 ? 2 : row.Count;
                float slotWidth = Width / (float)slots;
                float startX = row.Count == 1 ? slotWidth / 2f : 0f;
                float top = r * rowHeight + (rowHeight - badgeHeight) / 2f;
                for (int i = 0; i < row.Count; i++)
                {
                    var rect = new AG.RectF(startX + i * slotWidth + margin, top, startX + (i + 1) * slotWidth - margin, top + badgeHeight);
                    _layout.Add((row[i], rect));
                    if (row[i].Text is not { Length: > 0 } text) continue;

                    // Icon 1/3, text 2/3 of the inner width (as the former weights 1:2)
                    float inner = rect.Width() - 2 * padH - gap;
                    float textW = inner * 2f / 3f;
                    float textH = rect.Height() - 2 * padV;
                    _textPaint.TextSize = maxText;
                    float measured = _textPaint.MeasureText(text);
                    var fm = _textPaint.GetFontMetrics();
                    float lineHeight = fm is null ? maxText : fm.Descent - fm.Ascent;
                    if (measured > 0) size = Math.Min(size, maxText * textW * 0.92f / measured);
                    if (lineHeight > 0) size = Math.Min(size, maxText * textH / lineHeight);
                }
            }
            _textSize = Math.Max(minText, (float)Math.Floor(size));
        }

        protected override void OnDraw(AG.Canvas canvas)
        {
            base.OnDraw(canvas);
            if (_layoutDirty) ComputeLayout();
            if (_layout.Count == 0) return;

            float padV = Dp(1), padH = Dp(4), gap = Dp(3);
            _textPaint.TextSize = _textSize;
            _textPaint.Color = _textColor;
            var fm = _textPaint.GetFontMetrics();

            foreach (var (badge, rect) in _layout)
            {
                int alpha = (int)(255 * _restAlpha * (badge.Blink ? _blinkFactor : 1f));
                _bgPaint.Color = badge.Background;
                _bgPaint.Alpha = alpha * badge.Background.A / 255;
                canvas.DrawRoundRect(rect, CornerRadius, CornerRadius, _bgPaint);

                float innerLeft = rect.Left + padH, innerRight = rect.Right - padH;
                float innerTop = rect.Top + padV, innerBottom = rect.Bottom - padV;
                bool hasText = badge.Text is { Length: > 0 };
                float iconAreaRight = hasText ? innerLeft + (innerRight - innerLeft - gap) / 3f : innerRight;

                if (GetIcon(badge.IconResource) is { } icon)
                {
                    float areaW = iconAreaRight - innerLeft, areaH = innerBottom - innerTop;
                    int iw = icon.IntrinsicWidth, ih = icon.IntrinsicHeight;
                    float scale = iw > 0 && ih > 0 ? Math.Min(areaW / iw, areaH / ih) : 1f;
                    float w = iw > 0 ? iw * scale : areaW, h = ih > 0 ? ih * scale : areaH;
                    float cx = (innerLeft + iconAreaRight) / 2f, cy = (innerTop + innerBottom) / 2f;
                    _iconRect.Set((int)(cx - w / 2f), (int)(cy - h / 2f), (int)(cx + w / 2f), (int)(cy + h / 2f));
                    icon.Bounds = _iconRect;
                    icon.SetTint(_textColor);
                    icon.Alpha = alpha;
                    icon.Draw(canvas);
                }

                if (hasText)
                {
                    _textPaint.Alpha = alpha;
                    float x = iconAreaRight + gap;
                    float maxW = innerRight - x;
                    string text = badge.Text!;
                    int count = _textPaint.BreakText(text, true, maxW, null);
                    if (count < text.Length) text = text[..Math.Max(0, count)];
                    float baseline = fm is null
                        ? innerBottom
                        : (innerTop + innerBottom) / 2f - (fm.Ascent + fm.Descent) / 2f;
                    canvas.DrawText(text, x, baseline, _textPaint);
                }
            }
        }

        private AG.Drawables.Drawable? GetIcon(int res)
        {
            if (res == 0 || Context is null) return null;
            if (_icons.TryGetValue(res, out var d)) return d;
            d = Context.GetDrawable(res)?.Mutate();
            if (d is not null) _icons[res] = d;
            return d;
        }

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e is null || OverflowClick is null) return base.OnTouchEvent(e);
            AG.RectF? overflow = _layout.FirstOrDefault(l => l.Badge.IsOverflow).Rect;
            if (overflow is null) return base.OnTouchEvent(e);

            switch (e.Action)
            {
                case MotionEventActions.Down:
                    if (!overflow.Contains(e.GetX(), e.GetY())) return false;
                    _pressedOverflow = overflow;
                    return true;
                case MotionEventActions.Up:
                    if (_pressedOverflow is not null && _pressedOverflow.Contains(e.GetX(), e.GetY()))
                        OverflowClick?.Invoke(this, _pressedOverflow);
                    _pressedOverflow = null;
                    return true;
                case MotionEventActions.Cancel:
                    _pressedOverflow = null;
                    return true;
            }
            return _pressedOverflow is not null;
        }

        private bool _paused;

        /// <summary>Stops blinking while the hosting page is not visible.</summary>
        public void SetPaused(bool paused)
        {
            if (_paused == paused) return;
            _paused = paused;
            UpdateBlink();
        }

        private void UpdateBlink()
        {
            bool blink = Launcher21.Models.Devices.TileAnimator.Enabled && !_paused && IsAttachedToWindow && IsShown
                && (_row1.Any(b => b.Blink) || _row2.Any(b => b.Blink));
            if (!blink)
            {
                StopBlink();
                return;
            }
            if (_blinkAnimator is not null) return;
            _blinkAnimator = ValueAnimator.OfFloat(1f, 0.3f);
            _blinkAnimator!.SetDuration(900);
            _blinkAnimator.RepeatCount = ValueAnimator.Infinite;
            _blinkAnimator.RepeatMode = ValueAnimatorRepeatMode.Reverse;
            _blinkAnimator.Update += (_, args) =>
            {
                _blinkFactor = (args.Animation.AnimatedValue as Java.Lang.Float)?.FloatValue() ?? 1f;
                Invalidate();
            };
            _blinkAnimator.Start();
        }

        private void StopBlink()
        {
            if (_blinkAnimator is null) return;
            _blinkAnimator.Cancel();
            _blinkAnimator.Dispose();
            _blinkAnimator = null;
            _blinkFactor = 1f;
        }

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            UpdateBlink();
        }

        protected override void OnDetachedFromWindow()
        {
            StopBlink();
            base.OnDetachedFromWindow();
        }

        protected override void OnVisibilityChanged(View changedView, [GeneratedEnum] ViewStates visibility)
        {
            base.OnVisibilityChanged(changedView, visibility);
            UpdateBlink();
        }
    }
}
