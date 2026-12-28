using System.Globalization;

namespace Launcher21;

internal static class BinarySensorState
{
    internal static bool TryGetKnownState(string? value, out bool active)
    {
        active = false;
        if (string.IsNullOrWhiteSpace(value)) return true;
        string trimmed = value.Trim();
        if (double.TryParse(trimmed.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out double number))
        {
            active = number > 0;
            return true;
        }
        return trimmed.ToLowerInvariant() is "false" or "off" or "clear" or "closed" or "dry" or "quiet" or "no" or "none" or "inactive" or "unknown" or "unavailable"
            or "aus" or "geschlossen" or "trocken" or "klar" or "ruhig"
            or "uit" or "gesloten" or "droog" or "geen rook" or "rustig"
            or "éteint" or "fermé" or "sec" or "sans fumée" or "calme";
    }
}
