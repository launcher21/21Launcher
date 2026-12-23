using Android.Content;
using Android.Graphics;
using Android.Views;

namespace Launcher21;

/// <summary>
/// General-purpose chart View for weather data. Supports one or two data series
/// with configurable labels, units, and value formatting.
/// </summary>
public sealed class WeatherChartView : View
{
    /// <summary>
    /// Single data point for the chart.
    /// </summary>
    public sealed class DataPoint
    {
        public string TimeLabel { get; init; } = "";
        public DateTime? Time { get; init; }
        public double Value1 { get; init; }
        public double? Value2 { get; init; }
    }

    private List<DataPoint> _data = [];
    private string _unit = "";
    private string _series1Label = "";
    private string _series2Label = "";
    private bool _hasSeries2;
    private string _valueFormat = "0";
    private double? _yMinFloor;
    private double? _yMaxCeil;

    private readonly Paint _line1Paint;
    private readonly Paint _line2Paint;
    private readonly Paint _dot1Paint;
    private readonly Paint _dot2Paint;
    private readonly Paint _gridPaint;
    private readonly Paint _textPaint;
    private readonly Paint _labelPaintLeft;
    private readonly Paint _legendPaint;
    private readonly Paint _fillPaint;

    public WeatherChartView(Context context) : base(context)
    {
        _line1Paint = CreatePaint(Paint.Style.Stroke, 5f);
        _line2Paint = CreatePaint(Paint.Style.Stroke, 3f);
        _dot1Paint = CreatePaint(Paint.Style.Fill);
        _dot2Paint = CreatePaint(Paint.Style.Fill);
        _gridPaint = CreatePaint(Paint.Style.Stroke, 1f);
        _textPaint = CreatePaint(Paint.Style.Fill, align: Paint.Align.Center);
        _labelPaintLeft = CreatePaint(Paint.Style.Fill, align: Paint.Align.Right);
        _legendPaint = CreatePaint(Paint.Style.Fill, align: Paint.Align.Left);
        _fillPaint = CreatePaint(Paint.Style.Fill);
    }

    private static Paint CreatePaint(Paint.Style? style, float strokeWidth = 0f, Paint.Align? align = null)
    {
        var paint = new Paint { AntiAlias = true };
        if (style is not null) paint.SetStyle(style);
        if (strokeWidth > 0f) paint.StrokeWidth = strokeWidth;
        if (align is not null) paint.TextAlign = align;
        return paint;
    }

    /// <summary>
    /// Sets chart data with a single data series.
    /// </summary>
    public void SetData(List<DataPoint> data, string unit, string series1Label, string valueFormat = "0", double? yMinFloor = null, double? yMaxCeil = null)
    {
        _data = data ?? [];
        _unit = unit;
        _series1Label = series1Label;
        _series2Label = "";
        _hasSeries2 = false;
        _valueFormat = valueFormat;
        _yMinFloor = yMinFloor;
        _yMaxCeil = yMaxCeil;
        Invalidate();
    }

    /// <summary>
    /// Sets chart data with two data series.
    /// </summary>
    public void SetData(List<DataPoint> data, string unit, string series1Label, string series2Label, string valueFormat = "0", double? yMinFloor = null, double? yMaxCeil = null)
    {
        _data = data ?? [];
        _unit = unit;
        _series1Label = series1Label;
        _series2Label = series2Label;
        _hasSeries2 = true;
        _valueFormat = valueFormat;
        _yMinFloor = yMinFloor;
        _yMaxCeil = yMaxCeil;
        Invalidate();
    }

    /// <summary>
    /// Applies app theme colors to the chart.
    /// </summary>
    public void ApplyColors(Color primaryColor, Color secondaryColor, Color textColor, Color gridColor)
    {
        _line1Paint.Color = primaryColor;
        _dot1Paint.Color = primaryColor;
        _line2Paint.Color = secondaryColor;
        _dot2Paint.Color = secondaryColor;
        _gridPaint.Color = gridColor;
        _textPaint.Color = textColor;
        _labelPaintLeft.Color = textColor;
        _legendPaint.Color = textColor;

        _line2Paint.SetPathEffect(new DashPathEffect([8f, 6f], 0f));

        _fillPaint.Color = new Color((byte)primaryColor.R, (byte)primaryColor.G, (byte)primaryColor.B, (byte)40);
    }

    protected override void OnDraw(Canvas? canvas)
    {
        base.OnDraw(canvas!);
        if (canvas is null || _data.Count < 2) return;

        canvas.Save();

        float w = Width;
        float h = Height;

        // 5% outer padding on each side
        float outerPadX = w * 0.05f;
        float outerPadY = h * 0.05f;
        canvas.Translate(outerPadX, outerPadY);
        w -= outerPadX * 2;
        h -= outerPadY * 2;

        float baseFontSize = Math.Max(8f, Math.Min(w, h) * 0.045f);

        float maxFontSize = Context?.Resources?.GetDimensionPixelSize(Resource.Dimension.fontSizeSmall) ?? baseFontSize;
        baseFontSize = Math.Min(baseFontSize, maxFontSize);

        _textPaint.TextSize = baseFontSize;
        _labelPaintLeft.TextSize = baseFontSize;
        _legendPaint.TextSize = baseFontSize;

        float leftMargin = baseFontSize * 3.5f;
        float rightMargin = baseFontSize * 1.5f;
        float topMargin = baseFontSize * 3f;
        float bottomMargin = baseFontSize * 2.5f;

        float chartW = w - leftMargin - rightMargin;
        float chartH = h - topMargin - bottomMargin;
        if (chartW <= 0 || chartH <= 0)
        {
            canvas.Restore();
            return;
        }

        // Determine value range
        double allMin = double.MaxValue, allMax = double.MinValue;
        foreach (var dp in _data)
        {
            allMin = Math.Min(allMin, dp.Value1);
            allMax = Math.Max(allMax, dp.Value1);
            if (_hasSeries2 && dp.Value2.HasValue)
            {
                allMin = Math.Min(allMin, dp.Value2.Value);
                allMax = Math.Max(allMax, dp.Value2.Value);
            }
        }

        double range = allMax - allMin;
        double padding = Math.Max(1, range * 0.15);
        double yMin = allMin - padding;
        double yMax = allMax + padding;

        // Clamp yMin to floor if set (e.g., 0 for rain/wind)
        if (_yMinFloor.HasValue && yMin < _yMinFloor.Value)
            yMin = _yMinFloor.Value;

        // Clamp yMax to ceiling if set (e.g., 100 for percentage values)
        if (_yMaxCeil.HasValue && yMax > _yMaxCeil.Value)
            yMax = _yMaxCeil.Value;

        if (Math.Abs(yMax - yMin) < 0.001) yMax = yMin + 1;

        DrawLegend(canvas, leftMargin, topMargin * 0.35f, baseFontSize);
        DrawGridAndLabels(canvas, leftMargin, topMargin, chartW, chartH, yMin, yMax, baseFontSize);
        DrawXLabels(canvas, leftMargin, topMargin, chartW, chartH, baseFontSize);
        DrawFill(canvas, leftMargin, topMargin, chartW, chartH, yMin, yMax, dp => dp.Value1);
        DrawCurve(canvas, leftMargin, topMargin, chartW, chartH, yMin, yMax,
            dp => dp.Value1, _line1Paint, _dot1Paint, baseFontSize * 0.35f);

        if (_hasSeries2)
        {
            DrawCurve(canvas, leftMargin, topMargin, chartW, chartH, yMin, yMax,
                dp => dp.Value2 ?? dp.Value1, _line2Paint, _dot2Paint, baseFontSize * 0.28f);
        }

        canvas.Restore();
    }

    private void DrawLegend(Canvas canvas, float x, float y, float fontSize)
    {
        float lineLen = fontSize * 2f;
        float gap = fontSize * 0.6f;
        float dotR = fontSize * 0.25f;

        canvas.DrawLine(x, y, x + lineLen, y, _line1Paint);
        canvas.DrawCircle(x + lineLen / 2, y, dotR, _dot1Paint);
        canvas.DrawText(_series1Label, x + lineLen + gap, y + fontSize * 0.35f, _legendPaint);

        if (_hasSeries2 && !string.IsNullOrEmpty(_series2Label))
        {
            float offset = _legendPaint.MeasureText(_series1Label) + lineLen + gap + fontSize * 2f;
            canvas.DrawLine(x + offset, y, x + offset + lineLen, y, _line2Paint);
            canvas.DrawCircle(x + offset + lineLen / 2, y, dotR, _dot2Paint);
            canvas.DrawText(_series2Label, x + offset + lineLen + gap, y + fontSize * 0.35f, _legendPaint);
        }
    }

    private void DrawGridAndLabels(Canvas canvas, float left, float top, float chartW, float chartH,
        double yMin, double yMax, float fontSize)
    {
        double range = yMax - yMin;
        int steps = 5;
        double stepVal = range / steps;

        for (int i = 0; i <= steps; i++)
        {
            double v = yMin + i * stepVal;
            float yPos = top + chartH - (float)((v - yMin) / (yMax - yMin)) * chartH;
            canvas.DrawLine(left, yPos, left + chartW, yPos, _gridPaint);
            canvas.DrawText($"{v.ToString(_valueFormat, System.Globalization.CultureInfo.CurrentCulture)}{_unit}",
                left - fontSize * 0.4f, yPos + fontSize * 0.35f, _labelPaintLeft);
        }
    }

    private void DrawXLabels(Canvas canvas, float left, float top, float chartW, float chartH, float fontSize)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var labels = _data.Select(point => WeatherChartLabels.FormatTime(point.Time, point.TimeLabel, culture)).ToArray();
        var widths = labels.Select(label => _textPaint.MeasureText(label)).ToArray();
        var positions = WeatherChartLabels.SelectPositions(widths, chartW, fontSize * 0.5f);
        float yPos = top + chartH + fontSize * 1.4f;
        foreach (var position in positions)
            canvas.DrawText(labels[position.Index], left + position.Center, yPos, _textPaint);
    }

    private void DrawFill(Canvas canvas, float left, float top, float chartW, float chartH,
        double yMin, double yMax, Func<DataPoint, double> valueSelector)
    {
        int count = _data.Count;
        var path = new Android.Graphics.Path();
        double yRange = yMax - yMin;

        for (int i = 0; i < count; i++)
        {
            float xPos = left + (float)i / (count - 1) * chartW;
            float yPos = top + chartH - (float)((valueSelector(_data[i]) - yMin) / yRange) * chartH;

            if (i == 0) path.MoveTo(xPos, yPos);
            else path.LineTo(xPos, yPos);
        }

        path.LineTo(left + chartW, top + chartH);
        path.LineTo(left, top + chartH);
        path.Close();

        canvas.DrawPath(path, _fillPaint);
        path.Dispose();
    }

    private void DrawCurve(Canvas canvas, float left, float top, float chartW, float chartH,
        double yMin, double yMax, Func<DataPoint, double> valueSelector, Paint linePaint, Paint dotPaint, float dotRadius)
    {
        int count = _data.Count;
        double yRange = yMax - yMin;

        var path = new Android.Graphics.Path();
        for (int i = 0; i < count; i++)
        {
            float xPos = left + (float)i / (count - 1) * chartW;
            float yPos = top + chartH - (float)((valueSelector(_data[i]) - yMin) / yRange) * chartH;

            if (i == 0) path.MoveTo(xPos, yPos);
            else path.LineTo(xPos, yPos);

            canvas.DrawCircle(xPos, yPos, dotRadius, dotPaint);
        }

        canvas.DrawPath(path, linePaint);
        path.Dispose();
    }

    protected override void OnDetachedFromWindow()
    {
        base.OnDetachedFromWindow();
        _line1Paint.Dispose();
        _line2Paint.Dispose();
        _dot1Paint.Dispose();
        _dot2Paint.Dispose();
        _gridPaint.Dispose();
        _textPaint.Dispose();
        _labelPaintLeft.Dispose();
        _legendPaint.Dispose();
        _fillPaint.Dispose();
    }
}
