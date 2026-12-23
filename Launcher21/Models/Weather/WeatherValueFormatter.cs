using System.Globalization;

namespace Launcher21;

internal static class WeatherValueFormatter
{
    internal static string Rain(double value, CultureInfo culture) => value.ToString(culture);

    internal static string RainSummary(double rain, double min, double max, string? unit, int probability,
        string noRain, string upTo, CultureInfo culture)
    {
        string amount = (min, max) switch
        {
            (0, 0) when rain == 0 => noRain,
            (0, 0) => $"{Rain(rain, culture)} {unit}",
            var (mn, mx) when mn == mx => $"{Rain(mn, culture)} {unit}",
            (0, var mx) => $"{upTo} {Rain(mx, culture)} {unit}",
            var (mn, mx) => $"{Rain(mn, culture)}\u2013{Rain(mx, culture)} {unit}"
        };
        return probability > 0 ? $"{amount} ({probability.ToString(culture)}%)" : amount;
    }

    internal static string Pressure(double value, CultureInfo culture) => value.ToString("0.0", culture);
}
