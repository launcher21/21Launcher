namespace Launcher21;

/// <summary>
/// Manages the user-selected weather unit system (Metric / Imperial).
/// Values in the Weather model are stored in the user's selected unit system;
/// conversions happen once at data load time in DataPoolWeather, not at display time.
/// When no user preference is stored, the default is derived from the Android system locale.
/// </summary>
public static class UnitsService
{
    private const string KeyUnitSystem = "WeatherUnitSystem";

    public const string UnitSystemMetric   = "Metric";
    public const string UnitSystemImperial = "Imperial";

    public static readonly string[] UnitSystems = [UnitSystemMetric, UnitSystemImperial];

    // ─── Locale-based default ─────────────────────────────────────────────────

    /// <summary>
    /// Returns the ISO 3166-1 alpha-2 country code of the Android system locale (e.g. "DE", "US").
    /// </summary>
    private static string SystemCountry()
    {
        try { return Java.Util.Locale.Default?.Country?.ToUpperInvariant() ?? ""; }
        catch { return ""; }
    }

    /// <summary>
    /// Default unit system based on locale.
    /// The US, Liberia (LR) and Myanmar (MM) use Imperial; all others use Metric.
    /// </summary>
    private static string DefaultUnitSystem() =>
        SystemCountry() is "US" or "LR" or "MM" ? UnitSystemImperial : UnitSystemMetric;

    // ─── Settings getters / setters ───────────────────────────────────────────

    public static string GetUnitSystem() =>
        AppLayout.storageUserSettings?.Get(KeyUnitSystem, DefaultUnitSystem()) ?? DefaultUnitSystem();

    public static void SetUnitSystem(string system)
    {
        AppLayout.storageUserSettings?.Put(KeyUnitSystem, system);
    }

    public static bool IsImperial => GetUnitSystem() == UnitSystemImperial;

    public static string GetTempUnit()     => IsImperial ? "°F"  : "°C";
    public static string GetWindUnit()     => IsImperial ? "mph" : "km/h";
    public static string GetPressureUnit() => IsImperial ? "inHg" : "hPa";
    public static string GetRainUnit()     => IsImperial ? "in/h" : "l/h";

    // ─── Temperature conversion ───────────────────────────────────────────────

    public static int CelsiusToFahrenheit(int celsius) =>
        (int)Math.Round(celsius * 9.0 / 5.0 + 32);

    public static double CelsiusToFahrenheit(double celsius) =>
        Math.Round(celsius * 9.0 / 5.0 + 32, 1);

    public static int FahrenheitToCelsius(int fahrenheit) =>
        (int)Math.Round((fahrenheit - 32) * 5.0 / 9.0);

    /// <summary>
    /// Converts a Celsius value to the current display unit (°C or °F).
    /// </summary>
    public static int ToDisplayTemp(int celsius) =>
        IsImperial ? CelsiusToFahrenheit(celsius) : celsius;

    /// <summary>
    /// Converts a display-unit value back to Celsius.
    /// </summary>
    public static int FromDisplayTemp(int displayTemp) =>
        IsImperial ? FahrenheitToCelsius(displayTemp) : displayTemp;

    public static double FahrenheitToCelsius(double fahrenheit) =>
        Models.Devices.SensorThresholdUnits.FahrenheitToCelsius(fahrenheit);

    /// <summary>True if the unit string denotes a temperature (°C / °F, with or without leading space).</summary>
    public static bool IsTemperatureUnit(string? unit) =>
        Models.Devices.SensorThresholdUnits.IsTemperatureUnit(unit);

    /// <summary>Converts a temperature in the given source unit to Celsius.</summary>
    public static double ToCelsius(double value, string? sourceUnit) =>
        Models.Devices.SensorThresholdUnits.ToCelsius(value, sourceUnit);

    /// <summary>Converts a Celsius value to the current display unit, keeping one decimal.</summary>
    public static double ToDisplayTemp(double celsius) =>
        IsImperial ? CelsiusToFahrenheit(celsius) : Math.Round(celsius, 1);

    /// <summary>Formats a Celsius value in the current display unit and culture.</summary>
    public static string FormatTemperature(double celsius) =>
        TemperatureDisplayFormatter.Format(ToDisplayTemp(celsius), GetTempUnit(), System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>
    /// Converts a raw sensor value with its source unit to the display unit.
    /// Non-temperature values are returned unchanged.
    /// </summary>
    public static (string Value, string Unit) ToDisplay(string value, string unit)
    {
        if (string.IsNullOrEmpty(unit) ||
            !double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
            return (value, unit);
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        string prefix = unit.StartsWith(' ') ? " " : string.Empty;

        if (IsTemperatureUnit(unit))
            return (ToDisplayTemp(ToCelsius(v, unit)).ToString("0.#", ci), prefix + GetTempUnit());

        // Energy counters (all sources): large totals as whole kWh, from 1000 kWh on in MWh
        switch (unit.Trim())
        {
            case "Wh" when Math.Abs(v) >= 1000:
                return FormatEnergy(v / 1000, prefix, ci);
            case "kWh":
                return FormatEnergy(v, prefix, ci);
            case "MWh":
                return (v.ToString("0.00", ci), prefix + "MWh");
            // Power (all sources): whole watts, from 1000 W on in kW
            case "W" when Math.Abs(v) >= 1000:
                return ((v / 1000).ToString("0.00", ci), prefix + "kW");
            case "W":
                return (Math.Round(v).ToString("0", ci), prefix + "W");
        }

        if (!IsImperial) return (value, unit);

        // Metric source units are converted to imperial; imperial source units are shown unchanged
        switch (unit.Trim())
        {
            case "hPa":
            case "mbar":
                return ((v * 0.0295299830714).ToString("0.00", ci), " inHg");
            case "kPa":
                return ((v * 0.295299830714).ToString("0.00", ci), " inHg");
            case "Pa":
                return ((v * 0.000295299830714).ToString("0.00", ci), " inHg");
            case "mm":
                return FormatLength(v / 25.4, ci);
            case "cm":
                return FormatLength(v / 2.54, ci);
            case "m":
                return FormatLength(v / 0.0254, ci);
            default:
                return (value, unit);
        }
    }

    /// <summary>Small daily values keep one decimal, totals from 100 kWh whole kWh, from 1000 kWh MWh.</summary>
    private static (string Value, string Unit) FormatEnergy(double kwh, string prefix, System.Globalization.CultureInfo ci) =>
        Math.Abs(kwh) >= 1000 ? ((kwh / 1000).ToString("0.00", ci), prefix + "MWh")
        : Math.Abs(kwh) >= 100 ? (Math.Round(kwh).ToString("0", ci), prefix + "kWh")
        : (kwh.ToString("0.0", ci), prefix + "kWh");

    /// <summary>Lengths below 3 ft are shown in inches, larger ones in feet.</summary>
    private static (string Value, string Unit) FormatLength(double inches, System.Globalization.CultureInfo ci) =>
        Math.Abs(inches) < 36
            ? (inches.ToString("0.#", ci), " in")
            : ((inches / 12.0).ToString("0.#", ci), " ft");

    /// <summary>Formats a navigation distance in the selected unit system.</summary>
    public static string FormatNavigationDistance(double meters) =>
        NavigationDistanceFormatter.Format(meters, IsImperial, System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>Formats a metric value with its unit in the current display system (pressure/length/temperature).</summary>
    public static string FormatValue(double value, string metricUnit)
    {
        var (v, u) = ToDisplay(value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), " " + metricUnit.Trim());
        return $"{RegionalNumericText.FormatInvariant(v, System.Globalization.CultureInfo.CurrentCulture)}{u}";
    }
}
