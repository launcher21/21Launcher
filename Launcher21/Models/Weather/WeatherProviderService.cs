namespace Launcher21;

/// <summary>
/// Manages the user-selected weather data provider (OpenWeatherMap / Open-Meteo).
/// </summary>
public static class WeatherProviderService
{
    private const string KeyProvider = "WeatherProvider";

    public const string ProviderOpenWeatherMap = "OpenWeatherMap";
    public const string ProviderOpenMeteo      = "OpenMeteo";

    public static readonly string[] Providers = [ProviderOpenWeatherMap, ProviderOpenMeteo];

    /// <summary>
    /// Returns true if a non-empty OpenWeatherMap API key is present in string resources.
    /// </summary>
    public static bool HasOwmApiKey()
    {
        try
        {
            var key = Android.App.Application.Context.Resources?.GetString(Resource.String.openweathermap_api_key);
            return !string.IsNullOrWhiteSpace(key);
        }
        catch { return false; }
    }

    public static string GetProvider()
    {
        var stored = AppLayout.storageUserSettings?.Get(KeyProvider, ProviderOpenMeteo) ?? ProviderOpenMeteo;
        // If the stored value is OpenWeatherMap but no API key exists, fall back to OpenMeteo.
        if (stored == ProviderOpenWeatherMap && !HasOwmApiKey())
            return ProviderOpenMeteo;
        return stored;
    }

    public static void SetProvider(string provider) =>
        AppLayout.storageUserSettings?.Put(KeyProvider, provider);

    public static bool IsOpenMeteo => GetProvider() == ProviderOpenMeteo;
}
