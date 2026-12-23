using System.Globalization;

namespace Launcher21;

internal static class NavigationDistanceFormatter
{
    internal static string Format(double meters, bool imperial, CultureInfo culture)
    {
        if (imperial)
        {
            const double metersPerMile = 1609.344;
            return meters >= metersPerMile
                ? $"{(meters / metersPerMile).ToString("0.#", culture)} mi"
                : $"{(meters / 0.3048).ToString("0", culture)} ft";
        }

        return meters >= 1000
            ? $"{(meters / 1000).ToString("0.#", culture)} km"
            : $"{meters.ToString("0", culture)} m";
    }

    internal static string FormatWalkingInstruction(string? instruction, string? sourceDistance, string displayDistance)
    {
        if (string.IsNullOrEmpty(instruction))
            return string.Empty;
        if (string.IsNullOrEmpty(sourceDistance))
            return instruction;

        foreach (string prefix in new[] { "Walk", "Zu Fuß" })
        {
            if (instruction == $"{prefix} ({sourceDistance})")
                return $"{prefix} ({displayDistance})";
        }
        return instruction;
    }
}
