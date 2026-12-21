using Android.Animation;
using Android.Content;
using Android.Runtime;
using Android.Util;
using Launcher21.Models.Devices;
using AG = Android.Graphics;
using AV = Android.Views;
using Area = Launcher21.TileOverlayAreas.Area;
using DetailRow = Launcher21.Helpers.PopupStyle.DetailRow;

namespace Launcher21
{
    /// <summary>
    /// Energy distribution of the day like the Home Assistant energy distribution card: circles for
    /// CO2-neutral, solar, grid, home and battery, connected by lines with one energy dot flowing along each
    /// (faster with a larger share). The home ring shows the origin of the consumed energy.
    /// </summary>
    [Register("launcher21.EnergyFlowView")]
    public class EnergyFlowView : Android.Views.View
    {
        private static readonly AG.Color GridColor = new(0x48, 0x8F, 0xC2);
        private static readonly AG.Color ReturnColor = new(0x83, 0x53, 0xD1);
        private static readonly AG.Color SolarColor = new(0xFF, 0x98, 0x00);
        private static readonly AG.Color BatteryColor = new(0xF0, 0x62, 0x92);
        private static readonly AG.Color LowCarbonColor = new(0x0F, 0x9D, 0x58);

        private readonly AG.Paint _paint = new(AG.PaintFlags.AntiAlias);
        private readonly AG.Paint _textPaint = new(AG.PaintFlags.AntiAlias);
        private readonly Dictionary<int, AG.Drawables.Drawable?> _icons = [];
        private readonly List<Flow> _flows = [];
        private readonly float[] _pos = new float[2];
        private EnergyFlowData? _data;
        private bool _active = true;
        private bool _paused;
        private bool _layoutDirty = true;
        private float _time;
        private long _lastFrame;
        private ValueAnimator? _animator;

        // Ring radius relative to the content scale: smaller rings leave more room for the lines
        private const float RingScale = 0.86f;

        // Layout (computed in BuildLayout); _c scales icon and texts, _r is the ring radius
        private float _c, _r, _xLeft, _xCenter, _xRight, _yTop, _yMid, _yBottom;

        private enum Node { LowCarbon, Solar, Grid, Battery, Home }
        private Node? _pressed;
        private Android.Widget.PopupWindow? _popup;

        // Overlays of the tile (status, selection, favorite) the diagram keeps clear of
        private Android.Views.View[] _avoidViews = [];
        private int _avoidSignature;

        private sealed class Flow(AG.Path path, AG.Color color, double amount, bool reverse, bool drawLine, double? lineAmount = null)
        {
            public AG.Path Path { get; } = path;
            public AG.PathMeasure Measure { get; } = new(path, false);
            public AG.Color Color { get; } = color;
            public double Amount { get; } = amount;
            public bool Reverse { get; } = reverse;
            public bool DrawLine { get; } = drawLine;
            /// <summary>Energy over the line in both directions (line colored when > 0).</summary>
            public double LineAmount { get; } = lineAmount ?? amount;
            public float Share { get; set; }
            /// <summary>Seconds a dot needs from start to end of the line.</summary>
            public float Duration { get; set; } = 6f;
        }

        public EnergyFlowView(Context context) : base(context) { }
        public EnergyFlowView(Context context, IAttributeSet? attrs) : base(context, attrs) { }
        protected EnergyFlowView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }

        public void SetData(EnergyFlowData? data, bool active)
        {
            if (Equals(_data, data) && _active == active) return;
            _data = data;
            _active = active;
            _layoutDirty = true;
            UpdateAnimation();
            Invalidate();
        }

        /// <summary>Stops the flow while the hosting page is not visible.</summary>
        public void SetPaused(bool paused)
        {
            if (_paused == paused) return;
            _paused = paused;
            UpdateAnimation();
        }

        /// <summary>Overlays on top of the diagram (e.g. the online status dot): circles and labels are moved below their visible area.</summary>
        public void SetAvoidViews(params Android.Views.View?[] views)
        {
            var list = views.OfType<Android.Views.View>().ToArray();
            if (list.SequenceEqual(_avoidViews)) return;
            _avoidViews = list;
            _layoutDirty = true;
            Invalidate();
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            _layoutDirty = true;
        }

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            UpdateAnimation();
        }

        protected override void OnDetachedFromWindow()
        {
            StopAnimation();
            _popup?.Dismiss();
            base.OnDetachedFromWindow();
        }

        protected override void OnVisibilityChanged(Android.Views.View changedView, [GeneratedEnum] Android.Views.ViewStates visibility)
        {
            base.OnVisibilityChanged(changedView, visibility);
            UpdateAnimation();
        }

        private bool HasFlow => _data is { } d
            && (d.GridToHome + d.GridToBattery + d.SolarToHome + d.SolarToGrid + d.SolarToBattery + d.BatteryToHome + d.BatteryToGrid > 0
                || d.LowCarbon > 0);

        private void UpdateAnimation()
        {
            bool run = _active && !_paused && HasFlow && IsAttachedToWindow && IsShown;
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
                    _time = (_time + (now - _lastFrame) / 1000f) % 3600f;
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

        private static AG.PointF OnCircle(float cx, float cy, float r, float degrees)
        {
            double a = degrees * Math.PI / 180;
            return new AG.PointF(cx + r * (float)Math.Cos(a), cy + r * (float)Math.Sin(a));
        }

        private static AG.Path Line(AG.PointF a, AG.PointF b)
        {
            var p = new AG.Path();
            p.MoveTo(a.X, a.Y);
            p.LineTo(b.X, b.Y);
            return p;
        }

        private static AG.Path Curve(AG.PointF a, AG.PointF control, AG.PointF b)
        {
            var p = new AG.Path();
            p.MoveTo(a.X, a.Y);
            p.QuadTo(control.X, control.Y, b.X, b.Y);
            return p;
        }

        private void ComputeGeometry(EnergyFlowData d, float left, float top, float w, float h)
        {
            bool hasTop = d.HasSolar || d.HasLowCarbon;
            bool center = d.HasSolar || d.HasBattery;
            int cols = center ? 3 : 2;
            int rows = 1 + (hasTop ? 1 : 0) + (d.HasBattery ? 1 : 0);
            float cellW = w / cols, cellH = h / rows;

            _c = Math.Min(cellW * 0.4f, cellH * 0.42f);
            _r = _c * RingScale;

            _xLeft = left + cellW * 0.5f;
            _xRight = left + w - cellW * 0.5f;
            _xCenter = left + w / 2f;
            int midRow = hasTop ? 1 : 0;
            _yTop = top + cellH * 0.5f;
            _yMid = top + cellH * (midRow + 0.5f);
            _yBottom = top + cellH * (midRow + 1.5f);
        }

        private IEnumerable<(Node Node, float X, float Y)> Nodes(EnergyFlowData d)
        {
            if (d.HasLowCarbon) yield return (Node.LowCarbon, _xLeft, _yTop);
            if (d.HasSolar) yield return (Node.Solar, _xCenter, _yTop);
            if (d.HasGrid) yield return (Node.Grid, _xLeft, _yMid);
            if (d.HasBattery) yield return (Node.Battery, _xCenter, _yBottom);
            yield return (Node.Home, _xRight, _yMid);
        }

        /// <summary>How far the diagram has to move down so that no circle overlaps an overlay.</summary>
        private float RequiredShift(EnergyFlowData d, List<Area> avoid)
        {
            float need = 0;
            foreach (var (_, x, y) in Nodes(d))
                foreach (var a in avoid)
                    if (x - _r < a.Right && x + _r > a.Left && y - _r < a.Bottom && y + _r > a.Top)
                        need = Math.Max(need, a.Bottom - (y - _r));
            return need;
        }

        private Node? HitTest(float x, float y)
        {
            if (_data is not { } d || _layoutDirty) return null;
            float touch = Math.Max(_r * 1.1f, 24f * (Resources?.DisplayMetrics?.Density ?? 1f));
            Node? best = null;
            float bestDist = float.MaxValue;
            foreach (var (node, nx, ny) in Nodes(d))
            {
                float dx = x - nx, dy = y - ny, dist = dx * dx + dy * dy;
                if (dist <= touch * touch && dist < bestDist) { best = node; bestDist = dist; }
            }
            return best;
        }

        // Only taps on a circle are consumed; everything else reaches the tile
        public override bool OnTouchEvent(AV.MotionEvent? e)
        {
            if (e is null) return false;
            switch (e.Action)
            {
                case AV.MotionEventActions.Down:
                    _pressed = HitTest(e.GetX(), e.GetY());
                    return _pressed is not null;
                case AV.MotionEventActions.Up:
                    if (_pressed is { } node && HitTest(e.GetX(), e.GetY()) == node)
                        ShowDetails(node);
                    _pressed = null;
                    return true;
                case AV.MotionEventActions.Cancel:
                    _pressed = null;
                    return true;
            }
            return _pressed is not null;
        }

        private (float X, float Y, int Title, int Icon, AG.Color Color, List<DetailRow> Rows, int Info) Describe(Node node, EnergyFlowData d)
        {
            string S(int id) => Context?.GetString(id) ?? string.Empty;
            string F(double kWh) => EnergyFlowData.Format(kWh, d.Unit);
            static string Percent(double part, double total) => total > 0 ? $"{Math.Round(part / total * 100):0} %" : "–";
            string Share(double part, double total) => total > 0 ? $"{F(part)} · {Percent(part, total)}" : F(part);
            AG.Color text = AppLayout.AppStyle?.ColorText ?? AG.Color.White;
            var rows = new List<DetailRow>();
            switch (node)
            {
                case Node.LowCarbon:
                    rows.Add(new(S(Resource.String.EnergyFlowRowToday), F(d.LowCarbon ?? 0), false));
                    rows.Add(new(S(Resource.String.EnergyFlowRowShareOfImport), Percent(d.LowCarbon ?? 0, d.GridImport), false));
                    return (_xLeft, _yTop, Resource.String.EnergyFlowLowCarbon, Resource.Drawable.deviceleaf, LowCarbonColor, rows, Resource.String.EnergyFlowInfoLowCarbon);
                case Node.Solar:
                    rows.Add(new(S(Resource.String.EnergyFlowRowProduced), F(d.Solar ?? 0), false));
                    rows.Add(new(S(Resource.String.EnergyFlowRowToHome), Share(d.SolarToHome, d.Solar ?? 0), true));
                    if (d.HasBattery) rows.Add(new(S(Resource.String.EnergyFlowRowToBattery), Share(d.SolarToBattery, d.Solar ?? 0), true));
                    if (d.HasGrid && d.GridExport is not null) rows.Add(new(S(Resource.String.EnergyFlowRowToGrid), Share(d.SolarToGrid, d.Solar ?? 0), true));
                    return (_xCenter, _yTop, Resource.String.EnergyFlowSolar, Resource.Drawable.devicesun, SolarColor, rows, Resource.String.EnergyFlowInfoSolar);
                case Node.Grid:
                    rows.Add(new(S(Resource.String.EnergyFlowRowImport), F(d.GridImport), false));
                    rows.Add(new(S(Resource.String.EnergyFlowRowToHome), F(d.GridToHome), true));
                    if (d.HasBattery) rows.Add(new(S(Resource.String.EnergyFlowRowToBattery), F(d.GridToBattery), true));
                    if (d.GridExport is { } export)
                    {
                        rows.Add(new(S(Resource.String.EnergyFlowRowExport), F(export), false));
                        if (d.HasSolar) rows.Add(new(S(Resource.String.EnergyFlowRowFromSolar), F(d.SolarToGrid), true));
                        if (d.HasBattery) rows.Add(new(S(Resource.String.EnergyFlowRowFromBattery), F(d.BatteryToGrid), true));
                    }
                    return (_xLeft, _yMid, Resource.String.EnergyFlowGrid, Resource.Drawable.devicetransmissiontower, GridColor, rows, Resource.String.EnergyFlowInfoGrid);
                case Node.Battery:
                    rows.Add(new(S(Resource.String.EnergyFlowRowCharged), F(d.BatteryIn ?? 0), false));
                    if (d.HasSolar) rows.Add(new(S(Resource.String.EnergyFlowRowFromSolar), F(d.SolarToBattery), true));
                    if (d.HasGrid) rows.Add(new(S(Resource.String.EnergyFlowRowFromGrid), F(d.GridToBattery), true));
                    rows.Add(new(S(Resource.String.EnergyFlowRowDischarged), F(d.BatteryOut ?? 0), false));
                    rows.Add(new(S(Resource.String.EnergyFlowRowToHome), F(d.BatteryToHome), true));
                    if (d.HasGrid) rows.Add(new(S(Resource.String.EnergyFlowRowToGrid), F(d.BatteryToGrid), true));
                    return (_xCenter, _yBottom, Resource.String.EnergyFlowBattery, Resource.Drawable.FABBattery50, BatteryColor, rows, Resource.String.EnergyFlowInfoBattery);
                default:
                    rows.Add(new(S(Resource.String.EnergyFlowRowConsumption), F(d.Home), false));
                    if (d.HasSolar) rows.Add(new(S(Resource.String.EnergyFlowRowFromSolar), Share(d.SolarToHome, d.Home), true));
                    if (d.HasBattery) rows.Add(new(S(Resource.String.EnergyFlowRowFromBattery), Share(d.BatteryToHome, d.Home), true));
                    if (d.HasGrid) rows.Add(new(S(Resource.String.EnergyFlowRowFromGrid), Share(d.GridToHome, d.Home), true));
                    if (d.HasGrid && d.HasLowCarbon) rows.Add(new(S(Resource.String.EnergyFlowRowLowCarbonShare), Share(d.GridToHomeLowCarbon, d.Home), true));
                    return (_xRight, _yMid, Resource.String.EnergyFlowHome, Resource.Drawable.FABHome, text, rows, Resource.String.EnergyFlowInfoHome);
            }
        }

        /// <summary>Small popup next to the tapped circle with title, values and a short explanation.</summary>
        private void ShowDetails(Node node)
        {
            if (Context is not { } context || _data is not { } d || AppLayout.AppStyle is null) return;
            _popup?.Dismiss();
            var (cx, cy, title, icon, color, rows, info) = Describe(node, d);
            var content = Helpers.PopupStyle.DetailsContent(context, icon, color, context.GetString(title) ?? string.Empty, rows,
                [context.GetString(info) ?? string.Empty, context.GetString(Resource.String.EnergyFlowInfoHourly) ?? string.Empty]);
            var popup = Helpers.PopupStyle.ShowDetails(this, content, color, cx, cy - _r, cy + _r);
            popup.DismissEvent += (_, _) => { if (ReferenceEquals(_popup, popup)) _popup = null; };
            _popup = popup;
        }

        private List<Area> AvoidAreas(float gap) => TileOverlayAreas.Get(this, _avoidViews, gap);

        private int AvoidSignature() => TileOverlayAreas.Signature(this, _avoidViews);

        private void BuildLayout(EnergyFlowData d)
        {
            foreach (var f in _flows) { f.Measure.Dispose(); f.Path.Dispose(); }
            _flows.Clear();

            float w = Width - PaddingLeft - PaddingRight;
            float h = Height - PaddingTop - PaddingBottom;
            float left = PaddingLeft, top = PaddingTop;
            float density = Resources?.DisplayMetrics?.Density ?? 1f;

            ComputeGeometry(d, left, top, w, h);
            // Move the diagram down only as far as the overlays require (the circles shrink a little)
            var avoid = AvoidAreas(2 * density);
            float shift = 0, maxShift = h * 0.4f;
            for (int pass = 0; pass < 4 && avoid.Count > 0; pass++)
            {
                float need = RequiredShift(d, avoid);
                if (need < 0.5f || shift >= maxShift) break;
                shift = Math.Min(shift + need, maxShift);
                ComputeGeometry(d, left, top + shift, w, h - shift);
            }

            float r = _r;
            if (d.HasLowCarbon && d.HasGrid)
                _flows.Add(new(Line(new(_xLeft, _yTop + r), new(_xLeft, _yMid - r)), LowCarbonColor, d.LowCarbon ?? 0, false, true));
            if (d.HasGrid)
                _flows.Add(new(Line(new(_xLeft + r, _yMid), new(_xRight - r, _yMid)), GridColor, d.GridToHome, false, true));
            if (d.HasSolar)
            {
                var s = OnCircle(_xCenter, _yTop, r, 70);
                var e = OnCircle(_xRight, _yMid, r, 215);
                _flows.Add(new(Curve(s, new(s.X, e.Y), e), SolarColor, d.SolarToHome, false, true));
                if (d.HasGrid && d.GridExport is not null)
                {
                    var s2 = OnCircle(_xCenter, _yTop, r, 110);
                    var e2 = OnCircle(_xLeft, _yMid, r, -35);
                    _flows.Add(new(Curve(s2, new(s2.X, e2.Y), e2), ReturnColor, d.SolarToGrid, false, true));
                }
                if (d.HasBattery)
                    _flows.Add(new(Line(new(_xCenter, _yTop + r), new(_xCenter, _yBottom - r)), SolarColor, d.SolarToBattery, false, true));
            }
            if (d.HasBattery)
            {
                var s = OnCircle(_xCenter, _yBottom, r, -70);
                var e = OnCircle(_xRight, _yMid, r, 145);
                _flows.Add(new(Curve(s, new(s.X, e.Y), e), BatteryColor, d.BatteryToHome, false, true));
                if (d.HasGrid)
                {
                    var gs = OnCircle(_xLeft, _yMid, r, 35);
                    var be = OnCircle(_xCenter, _yBottom, r, -110);
                    var control = new AG.PointF(be.X, gs.Y);
                    _flows.Add(new(Curve(gs, control, be), GridColor, d.GridToBattery, false, true, d.GridToBattery + d.BatteryToGrid));
                    _flows.Add(new(Curve(gs, control, be), ReturnColor, d.BatteryToGrid, true, false));
                }
            }

            double max = _flows.Count == 0 ? 0 : _flows.Max(f => f.Amount);
            // Like Home Assistant: 6 s per line, down to 1 s for a line carrying all the energy
            double total = d.GridToHome + d.GridToBattery + d.SolarToHome + d.SolarToGrid + d.SolarToBattery + d.BatteryToHome + d.BatteryToGrid;
            foreach (var f in _flows)
            {
                f.Share = max > 0 ? (float)Math.Clamp(f.Amount / max, 0, 1) : 0f;
                f.Duration = 6f - 5f * (total > 0 ? (float)Math.Clamp(f.Amount / total, 0, 1) : 0f);
            }
            _layoutDirty = false;
        }

        protected override void OnDraw(AG.Canvas canvas)
        {
            base.OnDraw(canvas);
            try
            {
                if (Width - PaddingLeft - PaddingRight <= 0 || Height - PaddingTop - PaddingBottom <= 0) return;
                AG.Color text = AppLayout.AppStyle?.ColorText ?? AG.Color.White;
                var d = _data;
                if (d is null)
                {
                    _textPaint.Color = WithAlpha(text, 160);
                    _textPaint.TextAlign = AG.Paint.Align.Center;
                    _textPaint.TextSize = Math.Min(Width, Height) * 0.12f;
                    canvas.DrawText("–", Width / 2f, Height / 2f, _textPaint);
                    return;
                }
                if (_avoidViews.Length > 0 && AvoidSignature() is var signature && signature != _avoidSignature)
                {
                    _avoidSignature = signature;
                    _layoutDirty = true;
                }
                if (_layoutDirty) BuildLayout(d);
                float r = _r;
                float density = Resources?.DisplayMetrics?.Density ?? 1f;
                bool animate = _active && !_paused;

                // Lines and energy dots
                _paint.SetStyle(AG.Paint.Style.Stroke);
                _paint.StrokeCap = AG.Paint.Cap.Round;
                _paint.StrokeWidth = Math.Max(1f, r * 0.04f);
                foreach (var f in _flows.Where(f => f.DrawLine))
                {
                    _paint.Color = f.LineAmount > 0 ? WithAlpha(f.Color, 170) : WithAlpha(text, 45);
                    canvas.DrawPath(f.Path, _paint);
                }
                if (animate)
                {
                    _paint.SetStyle(AG.Paint.Style.Fill);
                    foreach (var f in _flows.Where(f => f.Amount > 0))
                    {
                        float length = f.Measure.Length;
                        if (length <= 0) continue;
                        float dotR = Math.Max(1.5f * density, r * (0.06f + 0.03f * f.Share));
                        float t = _time / f.Duration % 1f;
                        if (f.Reverse) t = 1f - t;
                        f.Measure.GetPosTan(t * length, _pos, null);
                        float fade = Math.Min(1f, Math.Min(t, 1f - t) * 8f);
                        _paint.Color = WithAlpha(f.Color, (int)(255 * fade));
                        canvas.DrawCircle(_pos[0], _pos[1], dotR, _paint);
                    }
                }

                // Nodes
                if (d.HasLowCarbon)
                    DrawNode(canvas, _xLeft, _yTop, LowCarbonColor, Resource.Drawable.deviceleaf, LowCarbonColor,
                        [(EnergyFlowData.Format(d.LowCarbon ?? 0, d.Unit), text)]);
                if (d.HasSolar)
                    DrawNode(canvas, _xCenter, _yTop, SolarColor, Resource.Drawable.devicesun, SolarColor,
                        [(EnergyFlowData.Format(d.Solar ?? 0, d.Unit), text)]);
                if (d.HasGrid)
                {
                    List<(string, AG.Color)> values = d.GridExport is { } export
                        ? [("← " + EnergyFlowData.Format(export, d.Unit), ReturnColor), ("→ " + EnergyFlowData.Format(d.GridImport, d.Unit), GridColor)]
                        : [(EnergyFlowData.Format(d.GridImport, d.Unit), GridColor)];
                    DrawNode(canvas, _xLeft, _yMid, GridColor, Resource.Drawable.devicetransmissiontower, GridColor, values);
                }
                if (d.HasBattery)
                    DrawNode(canvas, _xCenter, _yBottom, BatteryColor, Resource.Drawable.FABBattery50, BatteryColor,
                        [("↓ " + EnergyFlowData.Format(d.BatteryIn ?? 0, d.Unit), BatteryColor), ("↑ " + EnergyFlowData.Format(d.BatteryOut ?? 0, d.Unit), BatteryColor)]);
                DrawHome(canvas, d, text);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"EnergyFlowView.OnDraw: {ex.Message}");
            }
        }

        private void DrawHome(AG.Canvas canvas, EnergyFlowData d, AG.Color text)
        {
            float cx = _xRight, cy = _yMid, r = _r;
            float stroke = Math.Max(1.5f, r * 0.07f);
            _paint.SetStyle(AG.Paint.Style.Stroke);
            _paint.StrokeCap = AG.Paint.Cap.Butt;
            _paint.StrokeWidth = stroke;
            using var oval = new AG.RectF(cx - r, cy - r, cx + r, cy + r);
            double partsTotal = d.SolarToHome + d.BatteryToHome + d.GridToHome;
            if (partsTotal <= 0)
            {
                _paint.Color = WithAlpha(text, 90);
                canvas.DrawCircle(cx, cy, r, _paint);
            }
            else
            {
                // Origin of the consumed energy: solar, battery, CO2-neutral grid share, remaining grid share
                (double Amount, AG.Color Color)[] parts =
                [
                    (d.SolarToHome, SolarColor),
                    (d.BatteryToHome, BatteryColor),
                    (d.GridToHomeLowCarbon, LowCarbonColor),
                    (d.GridToHome - d.GridToHomeLowCarbon, GridColor)
                ];
                float start = -90f;
                foreach (var (amount, color) in parts)
                {
                    if (amount <= 0) continue;
                    float sweep = (float)(360 * amount / partsTotal);
                    _paint.Color = color;
                    canvas.DrawArc(oval, start, sweep, false, _paint);
                    start += sweep;
                }
            }
            DrawNodeContent(canvas, cx, cy, Resource.Drawable.FABHome, text, [(EnergyFlowData.Format(d.Home, d.Unit), text)]);
        }

        private void DrawNode(AG.Canvas canvas, float cx, float cy, AG.Color ring, int icon, AG.Color iconColor,
            List<(string Text, AG.Color Color)> values)
        {
            _paint.SetStyle(AG.Paint.Style.Stroke);
            _paint.StrokeWidth = Math.Max(1f, _r * 0.045f);
            _paint.Color = ring;
            canvas.DrawCircle(cx, cy, _r, _paint);
            DrawNodeContent(canvas, cx, cy, icon, iconColor, values);
        }

        private void DrawNodeContent(AG.Canvas canvas, float cx, float cy, int icon, AG.Color iconColor, List<(string Text, AG.Color Color)> values)
        {
            float c = _c;
            bool two = values.Count > 1;
            float iconSize = c * (two ? 0.5f : 0.62f);
            float iconY = cy - c * (two ? 0.42f : 0.28f);
            if (GetIcon(icon) is { } drawable)
            {
                drawable.SetTint(iconColor.ToArgb());
                drawable.SetBounds((int)(cx - iconSize / 2), (int)(iconY - iconSize / 2), (int)(cx + iconSize / 2), (int)(iconY + iconSize / 2));
                drawable.Draw(canvas);
            }

            _textPaint.TextAlign = AG.Paint.Align.Center;
            _textPaint.FakeBoldText = false;
            float maxWidth = _r * 1.68f;
            float size = c * (two ? 0.27f : 0.32f);
            // Same size for all lines, shrunk to fit the widest one
            _textPaint.TextSize = size;
            float widest = values.Max(v => _textPaint.MeasureText(v.Text));
            if (widest > maxWidth) size *= maxWidth / widest;
            _textPaint.TextSize = size;
            float baseline = two ? cy + c * 0.12f : cy + c * 0.40f;
            foreach (var (value, color) in values)
            {
                _textPaint.Color = color;
                canvas.DrawText(value, cx, baseline, _textPaint);
                baseline += size * 1.25f;
            }
        }

        private AG.Drawables.Drawable? GetIcon(int resId)
        {
            if (_icons.TryGetValue(resId, out var cached)) return cached;
            AG.Drawables.Drawable? drawable = null;
            try { drawable = Context?.GetDrawable(resId)?.Mutate(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"EnergyFlowView.GetIcon: {ex.Message}"); }
            _icons[resId] = drawable;
            return drawable;
        }

        private static AG.Color WithAlpha(AG.Color c, int alpha) =>
            new(c.R, c.G, c.B, (byte)Math.Clamp(alpha, 0, 255));
    }
}
