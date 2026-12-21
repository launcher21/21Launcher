using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Widget;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Semi-transparent rounded background that hugs the actual text of its TextView (not the whole view),
    /// so texts stay readable on top of an image. Colors follow the current card style at draw time.
    /// </summary>
    internal sealed class TextBackdropDrawable : Drawable
    {
        private const int BackdropAlpha = 166;
        // Same corner radius as the sensor badges
        private const float CornerRadius = 15f;

        private readonly Paint _paint = new(PaintFlags.AntiAlias);
        private readonly RectF _rect = new();

        public override void Draw(Canvas canvas)
        {
            if (Callback is not TextView textView || textView.Layout is not { LineCount: > 0 } layout
                || string.IsNullOrEmpty(textView.Text) || AppLayout.AppStyle is null) return;

            int padH = textView.PaddingLeft;
            int padV = AppLayout.DpToPixel(2);
            float textLeft = textView.TotalPaddingLeft + layout.GetLineLeft(0);
            float textRight = textView.TotalPaddingLeft + layout.GetLineRight(0);
            float textTop = textView.TotalPaddingTop + layout.GetLineTop(0);
            float textBottom = textView.TotalPaddingTop + layout.GetLineBottom(layout.LineCount - 1);
            var bounds = Bounds;
            _rect.Set(Math.Max(bounds.Left, textLeft - padH), Math.Max(bounds.Top, textTop - padV),
                Math.Min(bounds.Right, textRight + padH), Math.Min(bounds.Bottom, textBottom + padV));
            if (_rect.Width() <= 0 || _rect.Height() <= 0) return;

            var c = AppLayout.AppStyle.CardColorBackground;
            _paint.Color = new Color(c.R, c.G, c.B, (byte)BackdropAlpha);
            float radius = Math.Min(CornerRadius, _rect.Height() / 2f);
            canvas.DrawRoundRect(_rect, radius, radius, _paint);
        }

        public override void SetAlpha(int alpha) { }

        public override void SetColorFilter(ColorFilter? colorFilter) { }

        [Obsolete("Deprecated in Android")]
        public override int Opacity => (int)Format.Translucent;
    }
}
