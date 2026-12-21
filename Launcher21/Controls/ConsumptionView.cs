using Android.Content;
using Android.Runtime;
using Android.Util;
using Launcher21.Models.Devices;
using AG = Android.Graphics;
using AV = Android.Views;
using DetailRow = Launcher21.Helpers.PopupStyle.DetailRow;

namespace Launcher21
{
    /// <summary>
    /// Consumption of today and the last 30 days in the app accent color. One medium: today's value large, below it a
    /// soft area chart of today per hour (0–24 h). Several media: one compact row each with value and sparkline.
    /// Tapping the chart shows the details (incl. the last 30 days) and the value of that hour; other taps reach the tile.
    /// </summary>
    [Register("launcher21.ConsumptionView")]
    public class ConsumptionView : AV.View
    {
        private readonly AG.Paint _paint = new(AG.PaintFlags.AntiAlias);
        private readonly AG.Paint _textPaint = new(AG.PaintFlags.AntiAlias);
        private readonly AG.Path _line = new();
        private readonly AG.Path _fill = new();
        private readonly Dictionary<int, AG.Drawables.Drawable?> _icons = [];
        private readonly List<Row> _rows = [];
        private ConsumptionData? _data;
        private bool _layoutDirty = true;
        private AV.View[] _avoidViews = [];
        private int _avoidSignature;
        private Android.Widget.PopupWindow? _popup;
        private int? _pressedRow;
        // Row and hour of the open popup (highlighted in the chart)
        private (int Row, int Hour)? _selected;

        /// <param name="Chart">Chart area (empty = no chart).</param>
        /// <param name="ValueY">Vertical center of the value line.</param>
        /// <param name="CaptionY">Baseline of the caption below the value (only with <paramref name="Caption"/>).</param>
        private sealed record Row(ConsumptionSeries Series, AG.RectF Bounds, AG.RectF Chart, bool Hero,
            float TextLeft, float ValueY, float ValueSize, string Value, string? Caption, float CaptionY, float CaptionSize);

        public ConsumptionView(Context context) : base(context) { }
        public ConsumptionView(Context context, IAttributeSet? attrs) : base(context, attrs) { }
        protected ConsumptionView(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }

        public void SetData(ConsumptionData? data)
        {
            // Same data: still redraw, the app colors may have changed (light/dark switch)
            if (!(data is null ? _data is null : data.ContentEquals(_data)))
            {
                _data = data;
                _layoutDirty = true;
            }
            Invalidate();
        }

        /// <summary>Overlays on top of the tile (e.g. the online status dot): the content is kept clear of their visible area.</summary>
        public void SetAvoidViews(params AV.View?[] views)
        {
            var list = views.OfType<AV.View>().ToArray();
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

        protected override void OnDetachedFromWindow()
        {
            _popup?.Dismiss();
            base.OnDetachedFromWindow();
        }

        private static (int Title, int Icon, int Info) Describe(ConsumptionMedium medium) => medium switch
        {
            ConsumptionMedium.Gas => (Resource.String.ConsumptionGas, Resource.Drawable.devicefire, Resource.String.ConsumptionInfoGas),
            ConsumptionMedium.Water => (Resource.String.ConsumptionWater, Resource.Drawable.devicewater, Resource.String.ConsumptionInfoWater),
            ConsumptionMedium.Heat => (Resource.String.ConsumptionHeat, Resource.Drawable.deviceradiator, Resource.String.ConsumptionInfoHeat),
            _ => (Resource.String.ConsumptionElectricity, Resource.Drawable.deviceelectricity, Resource.String.ConsumptionInfoElectricity)
        };

        private const double MinAccentContrast = 1.8;

        /// <summary>
        /// App accent color; darkened or lightened against the tile background if it would hardly stand out there
        /// (e.g. a light accent on light tiles), so that the chart never disappears.
        /// </summary>
        private static AG.Color Accent
        {
            get
            {
                if (AppLayout.AppStyle is not { } style) return AG.Color.White;
                int background = AndroidX.Core.Graphics.ColorUtils.CompositeColors(style.CardColorBackground.ToArgb(), Opaque(style.ColorBackground));
                int accent = Opaque(style.ColorAccent);
                if (AndroidX.Core.Graphics.ColorUtils.CalculateContrast(accent, background) >= MinAccentContrast) return new AG.Color(accent);
                int target = AndroidX.Core.Graphics.ColorUtils.CalculateLuminance(background) < 0.5 ? AG.Color.White : AG.Color.Black;
                for (int step = 1; step <= 20; step++)
                {
                    int blended = AndroidX.Core.Graphics.ColorUtils.BlendARGB(accent, target, step / 20f);
                    if (AndroidX.Core.Graphics.ColorUtils.CalculateContrast(blended, background) >= MinAccentContrast) return new AG.Color(blended);
                }
                return new AG.Color(target);
            }
        }

        private static int Opaque(AG.Color c) => AG.Color.Argb(255, c.R, c.G, c.B);

        private float Density => Resources?.DisplayMetrics?.Density ?? 1f;

        private float MeasureValue(string text, float size)
        {
            _textPaint.TextSize = size;
            _textPaint.FakeBoldText = true;
            float width = _textPaint.MeasureText(text);
            _textPaint.FakeBoldText = false;
            return width;
        }

        private void BuildLayout(ConsumptionData d)
        {
            _rows.Clear();
            _layoutDirty = false;
            int n = d.Series.Count;
            float left = PaddingLeft, right = Width - PaddingRight;
            float top = PaddingTop, bottom = Height - PaddingBottom;
            float w = right - left, h = bottom - top;
            if (n == 0 || w <= 0 || h <= 0) return;
            float density = Density;

            var areas = TileOverlayAreas.Get(this, _avoidViews, 2 * density)
                .Where(a => a.Right > left && a.Left < right && a.Bottom > top && a.Top < bottom).ToList();
            // Overlays in the lower half lift the content, those in the upper half narrow the lines beside them
            foreach (var a in areas)
                if ((a.Top + a.Bottom) / 2 >= top + h / 2) bottom = Math.Min(bottom, a.Top);
            bottom = Math.Max(bottom, Height - PaddingBottom - h * 0.2f);
            h = bottom - top;

            (float Left, float Right) Span(float bandTop, float bandBottom)
            {
                float l = left, r = right;
                foreach (var a in areas)
                {
                    if (a.Bottom <= bandTop || a.Top >= bandBottom) continue;
                    if ((a.Left + a.Right) / 2 < left + w / 2) l = Math.Max(l, a.Right);
                    else r = Math.Min(r, a.Left);
                }
                return (l, r);
            }

            string today(ConsumptionSeries s) => ConsumptionData.FormatValue(s.Today ?? 0, s.Unit);

            if (n == 1)
            {
                var s = d.Series[0];
                string value = today(s);
                float valueSize = Math.Min(h * 0.2f, w * 0.17f);
                float lineH = valueSize * 1.3f;
                var (tl, tr) = Span(top, top + lineH);
                // Fit icon + value into the free part of the line
                float needed = valueSize * 1.2f + MeasureValue(value, valueSize);
                if (needed > tr - tl) valueSize *= Math.Max(0.5f, (tr - tl) / needed);
                lineH = valueSize * 1.3f;
                float captionSize = valueSize * 0.5f;

                string caption = Context?.GetString(Resource.String.ConsumptionTileToday) ?? string.Empty;
                if (s.PastAverage(ConsumptionData.PastDays) is { } average)
                {
                    string withAverage = caption + " · Ø " + ConsumptionData.FormatValue(average, s.Unit);
                    _textPaint.TextSize = captionSize;
                    if (_textPaint.MeasureText(withAverage) <= Span(top + lineH, top + lineH + captionSize * 1.3f).Right - tl) caption = withAverage;
                }
                float captionY = top + lineH + captionSize * 0.9f;
                float chartTop = captionY + captionSize * 0.4f + 6 * density;
                var chart = bottom - chartTop >= 16 * density ? new AG.RectF(left, chartTop, right, bottom) : new AG.RectF();
                _rows.Add(new Row(s, new AG.RectF(left, top, right, bottom), chart, true,
                    tl, top + lineH / 2, valueSize, value, caption, captionY, captionSize));
                return;
            }

            float gap = Math.Min(h * 0.06f, 8 * density);
            float rowH = (h - gap * (n - 1)) / n;
            bool stacked = rowH >= w * 0.42f;
            for (int i = 0; i < n; i++)
            {
                var s = d.Series[i];
                string value = today(s);
                float rowTop = top + i * (rowH + gap), rowBottom = rowTop + rowH;
                AG.RectF chart;
                float valueSize, valueY, textLeft;
                if (stacked)
                {
                    // Value line on top, sparkline below across the whole width
                    valueSize = Math.Min(rowH * 0.3f, w * 0.13f);
                    float lineH = valueSize * 1.3f;
                    var (tl, tr) = Span(rowTop, rowTop + lineH);
                    float needed = valueSize * 1.2f + MeasureValue(value, valueSize);
                    if (needed > tr - tl) valueSize *= Math.Max(0.6f, (tr - tl) / needed);
                    textLeft = tl;
                    valueY = rowTop + lineH / 2;
                    float chartTop = rowTop + lineH + 3 * density;
                    chart = rowBottom - chartTop >= 10 * density ? new AG.RectF(left, chartTop, right, rowBottom) : new AG.RectF();
                }
                else
                {
                    // Value left, sparkline right beside it
                    valueSize = Math.Min(rowH * 0.5f, w * 0.12f);
                    var (tl, tr) = Span(rowTop, rowBottom);
                    float spacing = 6 * density;
                    float minChart = (tr - tl) * 0.35f;
                    float needed = valueSize * 1.2f + MeasureValue(value, valueSize);
                    if (needed > tr - tl - minChart - spacing)
                        valueSize *= Math.Max(0.75f, (tr - tl - minChart - spacing) / needed);
                    needed = valueSize * 1.2f + MeasureValue(value, valueSize);
                    float chartLeft = tl + needed + spacing;
                    float inset = rowH * 0.12f;
                    chart = tr - chartLeft >= minChart * 0.8f && rowH >= 10 * density
                        ? new AG.RectF(chartLeft, rowTop + inset, tr, rowBottom - inset)
                        : new AG.RectF();
                    textLeft = tl;
                    valueY = rowTop + rowH / 2;
                }
                _rows.Add(new Row(s, new AG.RectF(left, rowTop, right, rowBottom), chart, false,
                    textLeft, valueY, valueSize, value, null, 0, 0));
            }
        }

        protected override void OnDraw(AG.Canvas canvas)
        {
            base.OnDraw(canvas);
            try
            {
                if (Width - PaddingLeft - PaddingRight <= 0 || Height - PaddingTop - PaddingBottom <= 0) return;
                AG.Color text = AppLayout.AppStyle?.ColorText ?? AG.Color.White;
                if (_data is not { } d || d.Series.Count == 0)
                {
                    _textPaint.Color = WithAlpha(text, 160);
                    _textPaint.TextAlign = AG.Paint.Align.Center;
                    _textPaint.TextSize = Math.Min(Width, Height) * 0.12f;
                    canvas.DrawText("–", Width / 2f, Height / 2f, _textPaint);
                    return;
                }
                if (_avoidViews.Length > 0 && TileOverlayAreas.Signature(this, _avoidViews) is var signature && signature != _avoidSignature)
                {
                    _avoidSignature = signature;
                    _layoutDirty = true;
                }
                if (_layoutDirty) BuildLayout(d);
                for (int i = 0; i < _rows.Count; i++)
                    DrawRow(canvas, i, _rows[i], text);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ConsumptionView.OnDraw: {ex.Message}");
            }
        }

        private void DrawRow(AG.Canvas canvas, int index, Row row, AG.Color text)
        {
            var (_, icon, _) = Describe(row.Series.Medium);
            AG.Color color = Accent;
            float iconSize = row.ValueSize * 0.9f;
            if (GetIcon(icon) is { } drawable)
            {
                drawable.SetTint(color.ToArgb());
                drawable.SetBounds((int)row.TextLeft, (int)(row.ValueY - iconSize / 2), (int)(row.TextLeft + iconSize), (int)(row.ValueY + iconSize / 2));
                drawable.Draw(canvas);
            }
            float valueX = row.TextLeft + row.ValueSize * 1.2f;
            _textPaint.TextAlign = AG.Paint.Align.Left;
            _textPaint.TextSize = row.ValueSize;
            _textPaint.FakeBoldText = true;
            _textPaint.Color = text;
            canvas.DrawText(row.Value, valueX, row.ValueY + row.ValueSize * 0.36f, _textPaint);
            _textPaint.FakeBoldText = false;
            if (row.Caption is { Length: > 0 } caption)
            {
                _textPaint.TextSize = row.CaptionSize;
                _textPaint.Color = WithAlpha(text, 150);
                canvas.DrawText(caption, row.TextLeft, row.CaptionY, _textPaint);
            }

            if (row.Chart.Width() > 0 && row.Chart.Height() > 0)
            {
                int? selected = _selected is { } s && s.Row == index && s.Hour >= 0 ? s.Hour : null;
                DrawChart(canvas, row, color, text, selected);
            }
        }

        /// <summary>
        /// Plot area inside the chart rectangle (room for the end dot and, in the large display, the hour labels below),
        /// the width of one hour and the label text size (0 = no labels).
        /// </summary>
        private (float Left, float Top, float Right, float Bottom, float Dot, float Step, float Label) Plot(Row row)
        {
            var c = row.Chart;
            float density = Density;
            float dot = Math.Clamp(c.Height() * 0.08f, 2f * density, 3.5f * density);
            float label = row.Hero && c.Height() >= 44 * density ? Math.Min(row.CaptionSize * 0.85f, 10 * density) : 0;
            float bottom = c.Bottom - (label > 0 ? label * 1.35f : density);
            float l = c.Left + 1, r = c.Right - 1;
            return (l, c.Top + dot * 1.6f, r, bottom, dot, (r - l) / ConsumptionData.HourCount, label);
        }

        private void DrawChart(AG.Canvas canvas, Row row, AG.Color color, AG.Color text, int? selected)
        {
            var hours = row.Series.Hours;
            float density = Density;
            var (pl, pt, pr, pb, dot, step, label) = Plot(row);
            double max = hours.Max(v => v ?? 0);
            if (max <= 0) max = 1;
            float X(int hour) => pl + (hour + 0.5f) * step;
            float Y(double v) => pb - (float)(Math.Max(v, 0) / max) * (pb - pt);

            // Baseline with marks at 6, 12 and 18 o'clock
            _paint.SetStyle(AG.Paint.Style.Stroke);
            _paint.SetPathEffect(null);
            _paint.StrokeWidth = Math.Max(1f, density * 0.75f);
            _paint.Color = WithAlpha(text, 40);
            canvas.DrawLine(pl, pb, pr, pb, _paint);
            _textPaint.TextAlign = AG.Paint.Align.Center;
            _textPaint.TextSize = label;
            for (int hour = 6; hour < ConsumptionData.HourCount; hour += 6)
            {
                float x = pl + hour * step;
                _paint.Color = WithAlpha(text, 40);
                canvas.DrawLine(x, pb, x, pb + 3 * density, _paint);
                if (label <= 0) continue;
                _textPaint.Color = WithAlpha(text, 120);
                canvas.DrawText(hour.ToString(System.Globalization.CultureInfo.InvariantCulture), x, row.Chart.Bottom - label * 0.2f, _textPaint);
            }
            _textPaint.TextAlign = AG.Paint.Align.Left;

            int last = -1;
            for (int i = hours.Count - 1; i >= 0; i--)
                if (hours[i] is not null) { last = i; break; }
            if (last < 0) return;

            // Smooth curve without overshoot (horizontal tangents at every hour); hours without data count as 0
            _line.Reset();
            float lastX = X(0), lastY = Y(hours[0] ?? 0);
            _line.MoveTo(lastX, lastY);
            for (int i = 1; i <= last; i++)
            {
                float x = X(i), y = Y(hours[i] ?? 0), mx = (lastX + x) / 2;
                _line.CubicTo(mx, lastY, mx, y, x, y);
                lastX = x;
                lastY = y;
            }
            _fill.Set(_line);
            _fill.LineTo(lastX, pb);
            _fill.LineTo(X(0), pb);
            _fill.Close();

            // int[] overload: single int colors would bind to the ColorLong overload (invalid color space -> exception)
            using (var gradient = new AG.LinearGradient(0, pt, 0, pb,
                       [WithAlpha(color, 130).ToArgb(), WithAlpha(color, 10).ToArgb()], null, AG.Shader.TileMode.Clamp!))
            {
                _paint.SetStyle(AG.Paint.Style.Fill);
                _paint.SetShader(gradient);
                canvas.DrawPath(_fill, _paint);
                _paint.SetShader(null);
            }
            _paint.SetStyle(AG.Paint.Style.Stroke);
            _paint.StrokeWidth = Math.Max(1.5f, density * 1.6f);
            _paint.StrokeJoin = AG.Paint.Join.Round;
            _paint.StrokeCap = AG.Paint.Cap.Round;
            _paint.Color = color;
            canvas.DrawPath(_line, _paint);

            // Latest recorded hour
            DrawDot(canvas, lastX, lastY, dot, color, selected is null || selected == last);

            // Selected hour of the open popup
            if (selected is { } sel && sel != last && sel <= last)
            {
                float sx = X(sel), sy = Y(hours[sel] ?? 0);
                _paint.SetStyle(AG.Paint.Style.Stroke);
                _paint.StrokeWidth = Math.Max(1f, density);
                _paint.Color = WithAlpha(text, 70);
                canvas.DrawLine(sx, row.Chart.Top, sx, pb, _paint);
                DrawDot(canvas, sx, sy, dot, color, true);
            }
        }

        private void DrawDot(AG.Canvas canvas, float x, float y, float radius, AG.Color color, bool emphasized)
        {
            AG.Color background = AppLayout.AppStyle?.CardColorBackground ?? AG.Color.Black;
            _paint.SetStyle(AG.Paint.Style.Fill);
            if (emphasized)
            {
                _paint.Color = WithAlpha(color, 60);
                canvas.DrawCircle(x, y, radius * 2f, _paint);
            }
            _paint.Color = WithAlpha(background, 255);
            canvas.DrawCircle(x, y, radius * 1.35f, _paint);
            _paint.Color = emphasized ? color : WithAlpha(color, 140);
            canvas.DrawCircle(x, y, radius, _paint);
        }

        /// <summary>Row and hour of the chart at the position (null = outside every chart).</summary>
        private (int Row, int Hour)? HitTest(float x, float y)
        {
            if (_layoutDirty) return null;
            float slop = 4 * Density;
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                var chart = row.Chart;
                if (chart.Width() <= 0 || x < chart.Left || x > chart.Right || y < chart.Top - slop || y > chart.Bottom + slop) continue;
                var (pl, _, _, _, _, step, _) = Plot(row);
                return (i, Math.Clamp((int)Math.Floor((x - pl) / step), 0, ConsumptionData.HourCount - 1));
            }
            return null;
        }

        // Only taps on a chart are consumed (details popup); everything else reaches the tile (settings)
        public override bool OnTouchEvent(AV.MotionEvent? e)
        {
            if (e is null) return false;
            switch (e.Action)
            {
                case AV.MotionEventActions.Down:
                    _pressedRow = HitTest(e.GetX(), e.GetY())?.Row;
                    return _pressedRow is not null;
                case AV.MotionEventActions.Up:
                    if (_pressedRow is { } pressed && HitTest(e.GetX(), e.GetY()) is { } hit && hit.Row == pressed)
                        ShowDetails(hit.Row, hit.Hour, e.GetX());
                    _pressedRow = null;
                    return true;
                case AV.MotionEventActions.Cancel:
                    _pressedRow = null;
                    return true;
            }
            return _pressedRow is not null;
        }

        private void ShowDetails(int rowIndex, int hour, float x)
        {
            if (Context is not { } context || _data is not { } d || AppLayout.AppStyle is null || rowIndex >= _rows.Count) return;
            _popup?.Dismiss();
            var row = _rows[rowIndex];
            var series = row.Series;
            var (title, icon, info) = Describe(series.Medium);
            AG.Color color = Accent;
            string S(int id) => context.GetString(id) ?? string.Empty;
            string F(double? value) => value is { } v ? ConsumptionData.FormatValue(v, series.Unit) : "–";
            string C(double value) => ConsumptionData.FormatCost(value, d.Currency);
            var culture = System.Globalization.CultureInfo.CurrentCulture;

            var rows = new List<DetailRow>();
            void AddCost(IReadOnlyList<double?>? costs, int index, int label)
            {
                if (costs is not null && costs[index] is { } cost) rows.Add(new(S(label), C(cost), true));
            }
            void AddPastCost(double? cost, int label)
            {
                if (cost is { } c) rows.Add(new(S(label), C(c), true));
            }

            int todayIndex = series.Days.Count - 1;
            if (hour >= 0 && hour < series.Hours.Count && series.Hours[hour] is { } hourValue)
                rows.Add(new(context.GetString(Resource.String.ConsumptionRowHour, hour.ToString("00", culture), (hour + 1).ToString("00", culture)) ?? string.Empty,
                    F(hourValue), false));
            rows.Add(new(S(Resource.String.ConsumptionRowToday), F(series.Today), false));
            AddCost(series.Costs, todayIndex, Resource.String.ConsumptionRowCosts);
            rows.Add(new(S(Resource.String.ConsumptionRowYesterday), F(series.Yesterday), false));
            AddCost(series.Costs, todayIndex - 1, Resource.String.ConsumptionRowCosts);
            rows.Add(new(S(Resource.String.ConsumptionRow7Days), F(series.PastSum(7)), false));
            AddPastCost(series.PastCost(7), Resource.String.ConsumptionRowCosts);
            rows.Add(new(S(Resource.String.ConsumptionRow30Days), F(series.PastSum(ConsumptionData.PastDays)), false));
            AddPastCost(series.PastCost(ConsumptionData.PastDays), Resource.String.ConsumptionRowCosts);
            AddPastCost(series.PastCompensation(ConsumptionData.PastDays), Resource.String.ConsumptionRowCompensation);
            rows.Add(new(S(Resource.String.ConsumptionRowAverage), F(series.PastAverage(ConsumptionData.PastDays)), false));
            if (series.PastMax(ConsumptionData.PastDays) is { } peak)
                rows.Add(new(S(Resource.String.ConsumptionRowMax), $"{F(peak.Value)} ({d.DateOf(peak.Index).ToString("dd.MM.", culture)})", false));

            var content = Helpers.PopupStyle.DetailsContent(context, icon, color, S(title), rows,
                [S(info), S(Resource.String.ConsumptionInfoDays)]);
            var popup = Helpers.PopupStyle.ShowDetails(this, content, color, x, row.Bounds.Top, row.Bounds.Bottom);
            popup.DismissEvent += (_, _) =>
            {
                if (!ReferenceEquals(_popup, popup)) return;
                _popup = null;
                _selected = null;
                Invalidate();
            };
            _popup = popup;
            _selected = (rowIndex, hour);
            Invalidate();
        }

        private AG.Drawables.Drawable? GetIcon(int resId)
        {
            if (_icons.TryGetValue(resId, out var cached)) return cached;
            AG.Drawables.Drawable? drawable = null;
            try { drawable = Context?.GetDrawable(resId)?.Mutate(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"ConsumptionView.GetIcon: {ex.Message}"); }
            _icons[resId] = drawable;
            return drawable;
        }

        private static AG.Color WithAlpha(AG.Color c, int alpha) =>
            new(c.R, c.G, c.B, (byte)Math.Clamp(alpha, 0, 255));
    }
}
