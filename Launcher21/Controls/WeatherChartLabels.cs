using System.Globalization;

namespace Launcher21;

internal static class WeatherChartLabels
{
    internal readonly record struct LabelPosition(int Index, float Center);

    internal static string FormatTime(DateTime? time, string fallback, CultureInfo culture) =>
        time.HasValue ? time.Value.ToString("t", culture) : fallback;

    internal static LabelPosition[] SelectPositions(IReadOnlyList<float> widths, float chartWidth, float gap)
    {
        if (widths.Count == 0 || chartWidth <= 0) return [];

        for (int indexStep = 1; indexStep < widths.Count; indexStep++)
        {
            int count = (widths.Count - 1) / indexStep + 1;
            if (count > 5) continue;

            var positions = new LabelPosition[count];
            float previousRight = float.NegativeInfinity;
            bool fits = true;
            for (int i = 0; i < count; i++)
            {
                int index = i * indexStep;
                float width = widths[index];
                if (width > chartWidth) { fits = false; break; }
                float center = Math.Clamp(index * chartWidth / (widths.Count - 1), width / 2, chartWidth - width / 2);
                float left = center - width / 2;
                if (left < previousRight + gap) { fits = false; break; }
                positions[i] = new LabelPosition(index, center);
                previousRight = center + width / 2;
            }
            if (fits) return positions;
        }

        return widths[0] <= chartWidth ? [new LabelPosition(0, widths[0] / 2)] : [];
    }
}
