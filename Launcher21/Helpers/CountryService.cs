using System.Globalization;

namespace Launcher21;

/// <summary>
/// Central country registry used across News, Radio, TV and Weather features.
/// Provides a fixed set of supported countries with ISO codes, native display names and capital cities.
/// </summary>
public static class CountryService
{
    /// <summary>
    /// Immutable descriptor for a supported country.
    /// </summary>
    public sealed record CountryInfo(
        string Code,          // ISO 3166-1 alpha-2  (e.g. "DE")
        string EnglishName,   // English name used as key in newssources.json and APIs
        string NativeName,    // Name in the country's own language
        string Capital,       // Capital city (common form accepted by weather APIs)
        double Latitude,      // Capital city latitude  (WGS 84)
        double Longitude      // Capital city longitude (WGS 84)
    );

    /// <summary>
    /// The complete list of supported countries in a fixed, deterministic order.
    /// </summary>
    public static IReadOnlyList<CountryInfo> All { get; } =
    [
        new("DE", "Germany",        "Deutschland",    "Berlin",         52.5200,  13.4050),
        new("FR", "France",         "France",         "Paris",          48.8566,   2.3522),
        new("US", "United States",  "United States",  "Washington, D.C.", 38.9072, -77.0369),
        new("CA", "Canada",         "Canada",         "Ottawa",         45.4215, -75.6972),
        new("GB", "United Kingdom", "United Kingdom", "London",         51.5074,  -0.1278),
        new("CH", "Switzerland",    "Schweiz",        "Bern",           46.9480,   7.4474),
        new("AT", "Austria",        "Österreich",     "Wien",           48.2082,  16.3738),
        new("IT", "Italy",          "Italia",         "Roma",           41.9028,  12.4964),
        new("ES", "Spain",          "España",         "Madrid",         40.4168,  -3.7038),
        new("NL", "Netherlands",    "Nederland",      "Amsterdam",      52.3676,   4.9041),
        new("BE", "Belgium",        "België",         "Bruxelles",      50.8503,   4.3517),
        new("DK", "Denmark",        "Danmark",        "København",      55.6761,  12.5683),
        new("SE", "Sweden",         "Sverige",        "Stockholm",      59.3293,  18.0686),
        new("NO", "Norway",         "Norge",          "Oslo",           59.9139,  10.7522),
        new("FI", "Finland",        "Suomi",          "Helsinki",       60.1699,  24.9384),
        new("IS", "Iceland",        "Ísland",         "Reykjavík",      64.1466, -21.9426),
        new("PL", "Poland",         "Polska",         "Warszawa",       52.2297,  21.0122),
        new("CZ", "Czech Republic", "Česko",          "Praha",          50.0755,  14.4378),
        new("SK", "Slovakia",       "Slovensko",      "Bratislava",     48.1486,  17.1077),
        new("HU", "Hungary",        "Magyarország",   "Budapest",       47.4979,  19.0402),
        new("RO", "Romania",        "România",        "București",      44.4268,  26.1025),
        new("BG", "Bulgaria",       "България",       "София",          42.6977,  23.3219),
        new("UA", "Ukraine",        "Україна",        "Київ",           50.4501,  30.5234),
        new("MD", "Moldova",        "Moldova",        "Chișinău",       47.0105,  28.8638),
    ];

    // ── Central user-selected country (persisted) ──────────────────────

    private const string StorageGroup = "CountryService";
    private const string StorageKeyUserCountry = "UserCountryCode";

    /// <summary>
    /// Returns <c>true</c> if the device locale contains a region subtag (e.g. "de-DE")
    /// that maps to a supported country.  A bare language tag such as "de" is considered unreliable.
    /// </summary>
    public static bool IsLocaleReliable()
    {
        try
        {
            var cultureName = CultureInfo.CurrentCulture.Name;
            if (string.IsNullOrEmpty(cultureName) || !cultureName.Contains('-'))
                return false;

            var region = new RegionInfo(cultureName);
            return ByCode.ContainsKey(region.TwoLetterISORegionName);
        }
        catch { return false; }
    }

    /// <summary>
    /// Returns the user-selected country, or <c>null</c> if the user has never chosen one.
    /// </summary>
    public static CountryInfo? GetUserCountry()
    {
        try
        {
            var storage = new SimpleStorage(StorageGroup);
            var code = storage.Get(StorageKeyUserCountry, "");
            if (!string.IsNullOrEmpty(code))
                return GetByCode(code);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        return null;
    }

    /// <summary>
    /// Persists the user's explicit country selection so that <see cref="DetectFromLocale"/>
    /// will prefer it over the device locale.
    /// </summary>
    public static void SetUserCountry(string code)
    {
        try
        {
            var storage = new SimpleStorage(StorageGroup);
            storage.Put(StorageKeyUserCountry, code.ToUpperInvariant());
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    // ── Lookup indexes (lazy, built once) ───────────────────────────────

    private static Dictionary<string, CountryInfo>? _byCode;
    private static Dictionary<string, CountryInfo>? _byEnglishName;

    private static Dictionary<string, CountryInfo> ByCode =>
        _byCode ??= All.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, CountryInfo> ByEnglishName =>
        _byEnglishName ??= All.ToDictionary(c => c.EnglishName, StringComparer.OrdinalIgnoreCase);

    // ── Public helpers ──────────────────────────────────────────────────

    /// <summary>
    /// Returns the sorted list of native display names for use in settings spinners / pickers.
    /// </summary>
    public static List<string> GetNativeNames() =>
        All.Select(c => c.NativeName).OrderBy(n => n, StringComparer.CurrentCulture).ToList();

    /// <summary>
    /// Returns the sorted list of English country names (e.g. for API keys).
    /// </summary>
    public static List<string> GetEnglishNames() =>
        All.Select(c => c.EnglishName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Looks up a country by its ISO 3166-1 alpha-2 code (e.g. "DE").
    /// </summary>
    public static CountryInfo? GetByCode(string code) =>
        ByCode.GetValueOrDefault(code);

    /// <summary>
    /// Looks up a country by its English name (e.g. "Germany").
    /// </summary>
    public static CountryInfo? GetByEnglishName(string englishName) =>
        ByEnglishName.GetValueOrDefault(englishName);

    /// <summary>
    /// Looks up a country by its native display name (e.g. "Deutschland").
    /// </summary>
    public static CountryInfo? GetByNativeName(string nativeName) =>
        All.FirstOrDefault(c => string.Equals(c.NativeName, nativeName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Returns the capital city for a given ISO country code, or <c>null</c> if unknown.
    /// </summary>
    public static string? GetCapital(string code) =>
        GetByCode(code)?.Capital;

    /// <summary>
    /// Returns the capital's coordinates for a given ISO country code, or <c>null</c> if unknown.
    /// Useful as a weather-location fallback when the device has no GPS permission.
    /// </summary>
    public static (double Latitude, double Longitude)? GetCapitalCoordinates(string code)
    {
        var info = GetByCode(code);
        return info is not null ? (info.Latitude, info.Longitude) : null;
    }

    /// <summary>
    /// Returns the English name for a given ISO country code, or <c>null</c> if unknown.
    /// </summary>
    public static string? GetEnglishName(string code) =>
        GetByCode(code)?.EnglishName;

    /// <summary>
    /// Returns the native display name for a given ISO country code, or <c>null</c> if unknown.
    /// </summary>
    public static string? GetNativeName(string code) =>
        GetByCode(code)?.NativeName;

    /// <summary>
    /// Detects the best matching <see cref="CountryInfo"/>.
    /// Priority: 1) explicit user selection  2) device locale  3) Germany fallback.
    /// </summary>
    public static CountryInfo DetectFromLocale()
    {
        var userCountry = GetUserCountry();
        if (userCountry is not null)
            return userCountry;

        try
        {
            var region = new RegionInfo(CultureInfo.CurrentCulture.Name);
            if (ByCode.TryGetValue(region.TwoLetterISORegionName, out var info))
                return info;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        return ByCode["DE"];
    }
}
