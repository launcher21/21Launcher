using Android.Content;
using Android.Runtime;
using Android.Util;
using AG = Android.Graphics;

namespace Launcher21
{
    /// <summary>
    /// Minimalistic analog clock: hour, minute and second hands with optional dial marks.
    /// Colors are taken from <see cref="AppLayout.AppStyle"/> on every draw.
    /// </summary>
    [Register("launcher21.AnalogClockView")]
    public class AnalogClockView : Android.Views.View
    {
        private readonly AG.Paint _paint = new(AG.PaintFlags.AntiAlias);
        private DateTime _time = DateTime.Now;
        private bool _showTicks;

        public bool ShowTicks
        {
            get => _showTicks;
            set { if (_showTicks == value) return; _showTicks = value; Invalidate(); }
        }

        public AnalogClockView(Context context) : base(context) { Init(); }
        public AnalogClockView(Context context, IAttributeSet? attrs) : base(context, attrs) { Init(); }
        protected AnalogClockView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { Init(); }

        private void Init()
        {
            _paint.SetStyle(AG.Paint.Style.Stroke);
            _paint.StrokeCap = AG.Paint.Cap.Round;
        }

        public void SetTime(DateTime time)
        {
            if (_time.Hour == time.Hour && _time.Minute == time.Minute && _time.Second == time.Second) return;
            _time = time;
            Invalidate();
        }

        protected override void OnDraw(AG.Canvas canvas)
        {
            base.OnDraw(canvas);
            try
            {
                float w = Width - PaddingLeft - PaddingRight;
                float h = Height - PaddingTop - PaddingBottom;
                float radius = Math.Min(w, h) / 2f;
                if (radius <= 0) return;
                float cx = PaddingLeft + w / 2f;
                float cy = PaddingTop + h / 2f;

                AG.Color textColor = AppLayout.AppStyle?.ColorText ?? AG.Color.White;
                AG.Color accentColor = AppLayout.AppStyle?.ColorAccent ?? textColor;

                if (_showTicks)
                {
                    _paint.Color = textColor;
                    for (int i = 0; i < 12; i++)
                    {
                        bool major = i % 3 == 0;
                        double rad = i * 30.0 * Math.PI / 180.0;
                        float inner = radius * (major ? 0.86f : 0.92f);
                        _paint.StrokeWidth = Math.Max(1f, radius * (major ? 0.03f : 0.015f));
                        canvas.DrawLine(cx + (float)(Math.Cos(rad) * inner), cy + (float)(Math.Sin(rad) * inner),
                                        cx + (float)(Math.Cos(rad) * radius), cy + (float)(Math.Sin(rad) * radius), _paint);
                    }
                }

                float seconds = _time.Second;
                float minutes = _time.Minute + seconds / 60f;
                float hours = (_time.Hour % 12) + minutes / 60f;

                DrawHand(canvas, cx, cy, hours * 30f, radius * 0.5f, radius * 0.08f, textColor);
                DrawHand(canvas, cx, cy, minutes * 6f, radius * 0.8f, radius * 0.05f, textColor);
                DrawHand(canvas, cx, cy, seconds * 6f, radius * 0.9f, radius * 0.02f, accentColor);

                _paint.SetStyle(AG.Paint.Style.Fill);
                _paint.Color = accentColor;
                canvas.DrawCircle(cx, cy, radius * 0.05f, _paint);
                _paint.SetStyle(AG.Paint.Style.Stroke);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void DrawHand(AG.Canvas canvas, float cx, float cy, float angleDeg, float length, float width, AG.Color color)
        {
            double rad = (angleDeg - 90f) * Math.PI / 180.0;
            _paint.Color = color;
            _paint.StrokeWidth = Math.Max(1f, width);
            canvas.DrawLine(cx, cy, cx + (float)(Math.Cos(rad) * length), cy + (float)(Math.Sin(rad) * length), _paint);
        }
    }
}
