using System.Globalization;

namespace Launcher21.Models.Devices;

internal static class SensorThresholdInput
{
    internal static string Format(float value, CultureInfo culture) => value.ToString(culture);

    internal static bool TryParse(string? text, CultureInfo culture, out float? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(text)) return true;

        bool parsed = float.TryParse(text, NumberStyles.Float, culture, out float value)
            || float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        if (!parsed || !float.IsFinite(value)) return false;

        result = value;
        return true;
    }
}
