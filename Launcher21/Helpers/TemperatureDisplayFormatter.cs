using System.Globalization;

namespace Launcher21;

internal static class TemperatureDisplayFormatter
{
    internal static string Format(double value, string unit, CultureInfo culture) =>
        $"{value.ToString("0.#", culture)} {unit}";
}
