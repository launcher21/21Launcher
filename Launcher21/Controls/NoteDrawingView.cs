using Android.Content;
using Android.Graphics;
using Android.Views;

namespace Launcher21.Controls
{
    /// <summary>
    /// Simple freehand drawing surface used for handwritten sticky notes.
    /// Strokes are transparent-background; the view background shows the note color.
    /// </summary>
    internal sealed class NoteDrawingView : View
    {
        private sealed class Stroke
        {
            public Android.Graphics.Path Path { get; } = new();
            public int Color { get; init; }
            public float Width { get; init; }
        }

        private readonly List<Stroke> _strokes = [];
        private readonly Paint _paint = new(PaintFlags.AntiAlias);
        private Stroke? _current;
        private Bitmap? _base;

        public int PenColor { get; set; } = Android.Graphics.Color.Black.ToArgb();

        public float PenWidth { get; set; } = 6f;

        public bool HasContent => _base is not null || _strokes.Count > 0;

        public NoteDrawingView(Context context) : base(context)
        {
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeCap = Paint.Cap.Round;
            _paint.StrokeJoin = Paint.Join.Round;
        }

        public void SetBaseBitmap(Bitmap? bitmap)
        {
            _base = bitmap;
            Invalidate();
        }

        public void Undo()
        {
            if (_strokes.Count > 0)
            {
                _strokes.RemoveAt(_strokes.Count - 1);
            }
            Invalidate();
        }

        public void Clear()
        {
            _strokes.Clear();
            _base = null;
            Invalidate();
        }

        public Bitmap? ExportBitmap()
        {
            if (Width <= 0 || Height <= 0) return null;
            var bmp = Bitmap.CreateBitmap(Width, Height, Bitmap.Config.Argb8888!);
            if (bmp is null) return null;
            using var canvas = new Canvas(bmp);
            DrawContent(canvas);
            return bmp;
        }

        private void DrawContent(Canvas canvas)
        {
            if (_base is not null)
            {
                canvas.DrawBitmap(_base, null, new Rect(0, 0, Width, Height), null);
            }

            foreach (var stroke in _strokes)
            {
                _paint.Color = new Android.Graphics.Color(stroke.Color);
                _paint.StrokeWidth = stroke.Width;
                canvas.DrawPath(stroke.Path, _paint);
            }
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            DrawContent(canvas);
        }

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e is null) return false;

            float x = e.GetX();
            float y = e.GetY();

            switch (e.Action)
            {
                case MotionEventActions.Down:
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    _current = new Stroke { Color = PenColor, Width = PenWidth };
                    _current.Path.MoveTo(x, y);
                    _current.Path.LineTo(x + 0.1f, y);
                    _strokes.Add(_current);
                    Invalidate();
                    return true;
                case MotionEventActions.Move:
                    _current?.Path.LineTo(x, y);
                    Invalidate();
                    return true;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    _current = null;
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    return true;
            }

            return base.OnTouchEvent(e);
        }
    }
}
