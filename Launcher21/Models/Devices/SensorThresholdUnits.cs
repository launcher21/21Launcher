namespace Launcher21.Models.Devices;

/// <summary>
/// Units of sensor warning thresholds. Temperature thresholds are always stored in °C, independent of the
/// unit reported by the source and of the selected unit system; other thresholds use the sensor's own unit.
/// </summary>
internal static class SensorThresholdUnits
{
    internal static bool IsTemperatureUnit(string? unit) =>
        unit?.Trim() is "°C" or "°F" or "C" or "F";

    internal static double FahrenheitToCelsius(double fahrenheit) => (fahrenheit - 32) * 5.0 / 9.0;

    internal static double ToCelsius(double value, string? sourceUnit) =>
        sourceUnit?.Trim() is "°F" or "F" ? FahrenheitToCelsius(value) : value;

    internal static bool IsTemperature(string? sensorType, string? unit) =>
        sensorType is "Temperature" or "Dewpoint" || IsTemperatureUnit(unit);

    /// <summary>Converts a sensor reading to the unit in which its thresholds are stored.</summary>
    internal static float ToThresholdUnit(double reading, string? sensorType, string? unit) =>
        (float)(IsTemperature(sensorType, unit) ? ToCelsius(reading, unit) : reading);

    /// <summary>Stored temperature threshold (°C) in the display unit.</summary>
    internal static float ToDisplay(float celsius, bool fahrenheit) =>
        fahrenheit ? (float)Math.Round(celsius * 9.0 / 5.0 + 32, 2) : celsius;

    /// <summary>
    /// Entered temperature threshold in °C. An unchanged input keeps the stored value,
    /// so saving the dialog never shifts a threshold through rounding.
    /// </summary>
    internal static float? FromDisplay(float? entered, float? stored, bool fahrenheit)
    {
        if (!fahrenheit || entered is not { } value) return entered;
        if (stored is { } old && ToDisplay(old, true) == value) return old;
        return (float)FahrenheitToCelsius(value);
    }
}
