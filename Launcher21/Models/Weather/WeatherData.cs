using Microsoft.Maui.Networking;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Launcher21;

/// <summary>
/// Represents weather data for a specific time or day.
/// </summary>
public sealed class Weather
{
    public Weather(int id)
    {
        WeatherID = id;
    }

    public int WeatherID { get; set; }
    public bool IsCurrentWeather { get; set; }
    public string? City { get; set; }
    public int Clouds { get; set; }
    public string? Description { get; set; }
    public double Humidity { get; set; }
    public string? HumidityUnit { get; set; }
    public string? Image { get; set; }
    public bool IsDaylightTime { get; set; } = true;
    public double Rain { get; set; }
    public double RainMax { get; set; }
    public double RainMin { get; set; }
    public int RainProbability { get; set; }
    public string? RainUnit { get; set; }
    public string? RainType { get; set; }
    public double Pressure { get; set; }
    public string? PressureUnit { get; set; }
    public DateTime Sunrise { get; set; }
    public DateTime Sunset { get; set; }
    public int Temp { get; set; }
    public int TempMax { get; set; }
    public int TempMin { get; set; }
    public int TempFeelsLike { get; set; }
    public string? TempUnit { get; set; }
    public int WeatherDay { get; set; }
    public DateTime WeatherDate { get; set; }
    public DateTime WeatherDateTime { get; set; }
    public string? WeatherDateText { get; set; }
    public string? WeatherDateTextShort { get; set; }
    public int WeatherNumber { get; set; }
    public int Wind { get; set; }
    public int WindMax { get; set; }
    public int WindMin { get; set; }
    public string? WindUnit { get; set; }
    public List<Weather>? Details { get; set; }

    /// <summary>
    /// Dew point in °C calculated from temperature and relative humidity (Magnus formula).
    /// </summary>
    public double DewPointCelsius
    {
        get
        {
            double tempC = TempUnit?.Contains('F', StringComparison.OrdinalIgnoreCase) == true
                ? (Temp - 32) * 5.0 / 9.0
                : Temp;
            double rh = Math.Clamp(Humidity, 1, 100);
            const double a = 17.62, b = 243.12;
            double gamma = Math.Log(rh / 100.0) + a * tempC / (b + tempC);
            return b * gamma / (a - gamma);
        }
    }

    /// <summary>
    /// True when the air is perceived as muggy (dew point of 16 °C or higher).
    /// </summary>
    public bool IsMuggy => Humidity > 0 && DewPointCelsius >= 16;

    /// <summary>
    /// Creates a shallow clone of the weather object.
    /// </summary>
    public Weather Clone() => new(WeatherID)
    {
        IsCurrentWeather = IsCurrentWeather,
        City = City,
        Clouds = Clouds,
        Description = Description,
        Details = Details,
        Humidity = Humidity,
        HumidityUnit = HumidityUnit,
        Image = Image,
        IsDaylightTime = IsDaylightTime,
        Pressure = Pressure,
        PressureUnit = PressureUnit,
        Rain = Rain,
        RainMax = RainMax,
        RainMin = RainMin,
        RainProbability = RainProbability,
        RainType = RainType,
        RainUnit = RainUnit,
        Sunrise = Sunrise,
        Sunset = Sunset,
        Temp = Temp,
        TempMax = TempMax,
        TempMin = TempMin,
        TempFeelsLike = TempFeelsLike,
        TempUnit = TempUnit,
        WeatherDate = WeatherDate,
        WeatherDateText = WeatherDateText,
        WeatherDateTextShort = WeatherDateTextShort,
        WeatherDateTime = WeatherDateTime,
        WeatherDay = WeatherDay,
        WeatherNumber = WeatherNumber,
        Wind = Wind,
        WindMax = WindMax,
        WindMin = WindMin,
        WindUnit = WindUnit
    };
}

/// <summary>
/// Manages weather forecast data from OpenWeatherMap API.
/// </summary>
public static class DataPoolWeather
{
    // Constants
    private const int PoolID = 8;
    private const int UpdateIntervalMinHours = 1;
    private const int UpdateIntervalMaxMinutes = 30;
    private const int RetryAfterFailureMinutes = 5;
    private const int LocationChangeThresholdMeters = 3000;
    private const int ForecastDaysCount = 5;        // OWM: max. 5 days (cnt=40, 3h steps)
    private const int ForecastDaysCountOpenMeteo = 8; // Open-Meteo: up to 16 days free
    private const int ForecastRainfallHours = 3;
    private const double MpsToKmhFactor = 3.6;
    
    // Thread-safe fields
    private static readonly SemaphoreSlim _initSemaphore = new(1, 1);
    private static readonly object _forecastLock = new();
    private static readonly object _stateLock = new();
    private static readonly Android.OS.Handler _mainHandler = new(Android.OS.Looper.MainLooper!);
    private static List<Weather> _forecast = [];

    // State fields (protected by _stateLock or _forecastLock)
    private static DateTime _updateLastTry = DateTime.MinValue;
    private static DateTime _updateLastTime = DateTime.MinValue;
    private static bool _isDataChanged;
    private static bool _isInitialized;
    private static string? _apiKey;
    private static readonly HttpClient _httpClient = new(new Xamarin.Android.Net.AndroidMessageHandler()) { Timeout = TimeSpan.FromSeconds(30) };
    private static Microsoft.Maui.Devices.Sensors.Location? _lastUsedLocation;

    /// <summary>
    /// Latitude of the location used for the last weather request, if known.
    /// </summary>
    public static double? LastLatitude
    {
        get { lock (_stateLock) { return _lastUsedLocation?.Latitude; } }
    }

    /// <summary>
    /// Longitude of the location used for the last weather request, if known.
    /// </summary>
    public static double? LastLongitude
    {
        get { lock (_stateLock) { return _lastUsedLocation?.Longitude; } }
    }

    // Nominatim cache
    private static string? _cachedCityName;
    private static double _cachedCityLat = double.NaN;
    private static double _cachedCityLon = double.NaN;

    /// <summary>
    /// Event raised when weather data initialization completes.
    /// </summary>
    public static event EventHandler<DataPoolInitEventArgs>? InitFinished;

    /// <summary>
    /// Gets a snapshot copy of the current weather forecast list (thread-safe).
    /// </summary>
    public static List<Weather> Forecast
    {
        get
        {
            lock (_forecastLock)
            {
                return [.. _forecast];
            }
        }
    }

    /// <summary>
    /// Gets the timestamp of the last successful weather data update (thread-safe).
    /// </summary>
    public static DateTime UpdateLastTime
    {
        get
        {
            lock (_stateLock)
            {
                return _updateLastTime;
            }
        }
        private set
        {
            lock (_stateLock)
            {
                _updateLastTime = value;
            }
        }
    }

    /// <summary>
    /// Gets whether the weather data has been successfully initialized (thread-safe).
    /// </summary>
    public static bool IsInitialized
    {
        get
        {
            lock (_stateLock)
            {
                return _isInitialized;
            }
        }
        private set
        {
            lock (_stateLock)
            {
                _isInitialized = value;
            }
        }
    }

    /// <summary>
    /// Initializes or refreshes weather data from the API.
    /// </summary>
    /// <param name="forceInit">Force data refresh regardless of update intervals.</param>
    public static async Task Init(bool forceInit = false)
    {
        if (!await _initSemaphore.WaitAsync(0))
        {
            Android.Util.Log.Debug("WX", "Init: semaphore busy, skipping");
            TriggerInitFinishedEvent();
            return;
        }

        try
        {
            var now = DateTime.Now;

            if (_apiKey is null)
            {
                try { _apiKey = Android.App.Application.Context.Resources?.GetString(Resource.String.openweathermap_api_key); }
                catch { _apiKey = ""; }
                Android.Util.Log.Debug("WX", $"Init: apiKey loaded, empty={string.IsNullOrEmpty(_apiKey)}, IsOpenMeteo={WeatherProviderService.IsOpenMeteo}");
                if (string.IsNullOrEmpty(_apiKey) && !WeatherProviderService.IsOpenMeteo)
                {
                    Android.Util.Log.Warn("WX", "Init: no OWM key and not OpenMeteo – aborting");
                    return;
                }
            }

            INavigationFunctions navigationFunctions = NavigationServiceFactory.Create();
            var currentLocation = await navigationFunctions.GetLastKnownLocation();
            Android.Util.Log.Debug("WX", $"Init: location={currentLocation?.Latitude:F4},{currentLocation?.Longitude:F4}");

            bool locationChanged = false;
            if (currentLocation is not null && _lastUsedLocation is not null)
            {
                var distance = navigationFunctions.GetDistanceBetweenCoordinates(
                    new LatLng(currentLocation.Latitude, currentLocation.Longitude),
                    new LatLng(_lastUsedLocation.Latitude, _lastUsedLocation.Longitude));

                if (distance > LocationChangeThresholdMeters)
                {
                    forceInit = true;
                    locationChanged = true;
                }
            }

            DateTime updateLastTry;
            DateTime updateLastTime;
            bool isInitialized;
            lock (_stateLock)
            {
                updateLastTry = _updateLastTry;
                updateLastTime = _updateLastTime;
                isInitialized = _isInitialized;
            }

            var hoursSinceLastTry = (now - updateLastTry).TotalHours;
            var minutesSinceLastTry = (now - updateLastTry).TotalMinutes;

            // Never tried yet (MinValue) → minutesSinceLastTry will be huge, so always passes the cooldown check.
            bool shouldUpdate = locationChanged ||
                             (forceInit && minutesSinceLastTry >= UpdateIntervalMaxMinutes) ||
                             (!isInitialized && minutesSinceLastTry >= RetryAfterFailureMinutes) ||
                             (isInitialized && hoursSinceLastTry >= UpdateIntervalMinHours);

            var network = Connectivity.NetworkAccess;
            Android.Util.Log.Debug("WX", $"Init: shouldUpdate={shouldUpdate}, network={network}, isInitialized={isInitialized}, hoursSinceLastTry={hoursSinceLastTry:F1}");

            if (shouldUpdate && network == NetworkAccess.Internet)
            {
                lock (_stateLock) { _updateLastTry = now; }
                bool ok = await WeatherLoadData(currentLocation);
                Android.Util.Log.Debug("WX", $"Init: WeatherLoadData result={ok}");
            }
            else if (!shouldUpdate)
            {
                Android.Util.Log.Debug("WX", "Init: update not needed (cooldown)");
            }
            else
            {
                Android.Util.Log.Warn("WX", $"Init: skipped – no internet (network={network})");
            }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("WX", $"Init exception: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            TriggerInitFinishedEvent();
            _initSemaphore.Release();
        }
    }

    private static void TriggerInitFinishedEvent()
    {
        try
        {
            bool isInitialized;
            bool dataChanged;
            DateTime lastUpdate;

            // Fix: Determine forecast count first under forecastLock (avoid nested lock)
            bool hasForecast;
            lock (_forecastLock)
            {
                hasForecast = _forecast.Count > 0;
            }

            // Then update state under stateLock
            lock (_stateLock)
            {
                _isInitialized = hasForecast;
                isInitialized = _isInitialized;
                dataChanged = _isDataChanged;
                lastUpdate = _updateLastTime;
                _isDataChanged = false; // Reset after reading
            }

            // Always invoke on UI thread for consistency
            _mainHandler.Post(() =>
            {
                try
                {
                    InitFinished?.Invoke(Android.App.Application.Context,
                        new DataPoolInitEventArgs(PoolID, "weather", isInitialized, dataChanged, lastUpdate));
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Dispose method for cleanup.
    /// </summary>
    public static void Dispose()
    {
        bool acquired = false;
        try
        {
            acquired = _initSemaphore.Wait(TimeSpan.FromSeconds(5));

            lock (_forecastLock)
            {
                _forecast.Clear();
            }

            lock (_stateLock)
            {
                _isInitialized = false;
                _updateLastTime = DateTime.MinValue;
                _updateLastTry = DateTime.MinValue;
                _isDataChanged = false;
            }

            _apiKey = null;
            _lastUsedLocation = null;
            _cachedCityName = null;
            _cachedCityLat = double.NaN;
            _cachedCityLon = double.NaN;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        finally
        {
            if (acquired)
                _initSemaphore.Release();
        }
    }

    /// <summary>
    /// Resets update timestamps so the next Init call fetches fresh data.
    /// </summary>
    public static void Invalidate()
    {
        lock (_stateLock)
        {
            _updateLastTry = DateTime.MinValue;
            _updateLastTime = DateTime.MinValue;
        }
        _apiKey = null;
        _cachedCityName = null;
        _cachedCityLat = double.NaN;
        _cachedCityLon = double.NaN;
    }

    private static string GetOwmLanguage()
    {
        try
        {
            string lang = Java.Util.Locale.Default?.Language ?? "en";
            return lang switch
            {
                "cs" => "cz",
                "ko" => "kr",
                "uk" => "ua",
                "sv" => "se",
                "lv" => "la",
                "zh" => "zh_cn",
                _    => lang
            };
        }
        catch { return "en"; }
    }

    private static string GetOwmUnitsParam() =>
        UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial
            ? "imperial"
            : "metric";

    private static int ToWindDisplayValue(double apiWindSpeed) =>
        UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial
            ? (int)Math.Round(apiWindSpeed)
            : (int)(apiWindSpeed * MpsToKmhFactor);

    private static double ToPressureDisplayValue(double hpa) =>
        UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial
            ? Math.Round(hpa * 0.02953, 2)
            : hpa;

    private static double ToRainDisplayValue(double mmPerHour) =>
        UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial
            ? Math.Round(mmPerHour * 0.0393701, 2)
            : mmPerHour;

    private static async Task<bool> WeatherLoadData(Microsoft.Maui.Devices.Sensors.Location? forLocation)
    {
        if (forLocation is null)
            return false;

        if (WeatherProviderService.IsOpenMeteo)
        {
            bool ok = await WeatherLoadDataOpenMeteo(forLocation);
            if (!ok && !string.IsNullOrEmpty(_apiKey))
            {
                Android.Util.Log.Warn("WX", "OM failed – falling back to OWM");
                return await WeatherLoadDataOwm(forLocation);
            }
            return ok;
        }

        return await WeatherLoadDataOwm(forLocation);
    }

    // ─── OpenWeatherMap ───────────────────────────────────────────────────────

    private static async Task<bool> WeatherLoadDataOwm(Microsoft.Maui.Devices.Sensors.Location forLocation)
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            return false;
        }

        try
        {
            lock (_stateLock) { _lastUsedLocation = forLocation; }

            string lat = forLocation.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string lon = forLocation.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string lang = GetOwmLanguage();
            string forecastUrl = $"https://api.openweathermap.org/data/2.5/forecast?lat={lat}&lon={lon}&units={GetOwmUnitsParam()}&lang={lang}&cnt=40&appid={_apiKey}";

            Android.Util.Log.Debug("WX", $"OWM: fetching forecast lat={lat} lon={lon}");
            var forecastWeather = await _httpClient.GetFromJsonAsync<OwmForecastResponse>(forecastUrl);

            if (forecastWeather is null)
            {
                Android.Util.Log.Warn("WX", "OWM: forecast response is null");
                return false;
            }
            Android.Util.Log.Debug("WX", $"OWM: forecast items={forecastWeather.List.Count}");

            var now = DateTime.Now;
            var newWeatherData = new List<Weather>();

            for (int day = 1; day <= ForecastDaysCount; day++)
            {
                int newID = day * 10;
                var detailList = new List<Weather>();

                // Add current weather for day 1
                if (day == 1)
                {
                    var currentWeather = await GetWeatherCurrent(forLocation.Latitude, forLocation.Longitude);
                    if (currentWeather is not null)
                    {
                        detailList.Add(currentWeather);
                        currentWeather.WeatherID = 0;
                        newWeatherData.Add(currentWeather);
                        newID++;
                    }
                }

                // Process forecast data
                foreach (var forecast in forecastWeather.List)
                {
                    if (forecast.DateTime > now && 
                        (forecast.DateTime.Date - now.Date).TotalDays == day - 1)
                    {
                        newID++;
                        var weatherItem = CreateWeatherItemFromForecast(
                            forecast, forecastWeather, newID, day);
                        detailList.Add(weatherItem);
                    }
                }

                if (detailList.Count > 0)
                {
                    detailList.Sort((x, y) => DateTime.Compare(x.WeatherDateTime, y.WeatherDateTime));
                    var dayForecast = GetDayForecast(day, detailList);
                    if (dayForecast is not null)
                    {
                        dayForecast.Details = detailList;
                        newWeatherData.Add(dayForecast);
                    }
                }
            }

            if (newWeatherData.Count > 0)
            {
                // ? Thread-Safe: Update _forecast UND State-Variablen
                bool dataChanged;
                lock (_forecastLock)
                {
                    dataChanged = IsDataChanged(_forecast, newWeatherData);
                    _forecast.Clear();
                    _forecast.AddRange(newWeatherData);
                }
                
                lock (_stateLock)
                {
                    _isDataChanged = dataChanged;
                    if (dataChanged)
                    {
                        _updateLastTime = DateTime.Now;
                    }
                }
                
            }

            return true;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("WX", $"OWM exception: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    // ─── Open-Meteo ───────────────────────────────────────────────────────────

    private static async Task<bool> WeatherLoadDataOpenMeteo(Microsoft.Maui.Devices.Sensors.Location forLocation)
    {
        try
        {
            lock (_stateLock) { _lastUsedLocation = forLocation; }

            string lat = forLocation.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string lon = forLocation.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture);

            bool imperial = UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial;
            string tempUnit     = imperial ? "fahrenheit" : "celsius";
            string windUnit     = imperial ? "mph" : "kmh";
            string precipUnit   = imperial ? "inch" : "mm";

            string url = $"https://api.open-meteo.com/v1/forecast" +
                $"?latitude={lat}&longitude={lon}" +
                $"&hourly=temperature_2m,apparent_temperature,precipitation,precipitation_probability," +
                $"weathercode,windspeed_10m,surface_pressure,relativehumidity_2m,cloudcover,is_day" +
                $"&daily=weathercode,temperature_2m_max,temperature_2m_min,sunrise,sunset" +
                $"&temperature_unit={tempUnit}&wind_speed_unit={windUnit}&precipitation_unit={precipUnit}" +
                $"&timezone=auto&forecast_days={ForecastDaysCountOpenMeteo}";

            Android.Util.Log.Debug("WX", $"OM: fetching url={url[..80]}…");
            var response = await _httpClient.GetFromJsonAsync<OmForecastResponse>(url);

            if (response is null || response.Hourly is null || response.Daily is null)
            {
                Android.Util.Log.Warn("WX", $"OM: response null or incomplete (response={response is null}, hourly={response?.Hourly is null}, daily={response?.Daily is null})");
                return false;
            }
            Android.Util.Log.Debug("WX", $"OM: hourly slots={response.Hourly.Time?.Count}, daily days={response.Daily.Time?.Count}");

            // Reverse-geocode city name via Nominatim
            string cityName = await GetCityNameAsync(forLocation.Latitude, forLocation.Longitude);

            var now = DateTime.Now;
            var newWeatherData = new List<Weather>();

            var daily   = response.Daily;
            var hourly  = response.Hourly;
            int hourlyCount = hourly.Time?.Count ?? 0;

            for (int dayIndex = 0; dayIndex < daily.Time?.Count && dayIndex < ForecastDaysCountOpenMeteo; dayIndex++)
            {
                int weatherDay = dayIndex + 1;
                DateTime dayDate = DateTime.Parse(daily.Time![dayIndex], System.Globalization.CultureInfo.InvariantCulture).Date;

                var sunriseLocal = ParseIso8601(daily.Sunrise?[dayIndex]);
                var sunsetLocal  = ParseIso8601(daily.Sunset?[dayIndex]);

                int newID = weatherDay * 10;
                var detailList = new List<Weather>();

                // For day 1 add current-weather card from first matching hourly slot
                if (weatherDay == 1)
                {
                    // Find the most-recent past hourly slot as "current"
                    int currentIdx = -1;
                    for (int i = 0; i < hourlyCount; i++)
                    {
                        var t = ParseIso8601(hourly.Time![i]);
                        if (t <= now && t.Date == dayDate)
                            currentIdx = i;
                    }
                    if (currentIdx >= 0)
                    {
                        var currentItem = CreateOmWeatherItem(
                            hourly, currentIdx, 0, cityName, sunriseLocal, sunsetLocal, weatherDay, isCurrentWeather: true);
                        newWeatherData.Add(currentItem);
                        detailList.Add(currentItem);
                        newID++;
                    }
                }

                if (weatherDay == 1)
                {
                    // For today: collect all future hourly slots first.
                    const int maxCards        = 8;
                    const int hourlyHorizon   = 3; // show this many slots at 1-hour resolution

                    var futureSlots = new List<(int idx, DateTime time)>();
                    for (int i = 0; i < hourlyCount; i++)
                    {
                        var t = ParseIso8601(hourly.Time![i]);
                        if (t.Date == dayDate && t > now)
                            futureSlots.Add((i, t));
                    }

                    // Choose resolution: all-hourly when few slots remain, mixed otherwise.
                    IEnumerable<(int idx, DateTime time)> selected;
                    if (futureSlots.Count <= maxCards)
                    {
                        // Enough room – show every hour.
                        selected = futureSlots;
                    }
                    else
                    {
                        // First `hourlyHorizon` slots stay hourly for near-term precision,
                        // then switch to 3-hourly to stay within maxCards.
                        var hourlyPart     = futureSlots.Take(hourlyHorizon);
                        var threeHourlyPart = futureSlots
                            .Skip(hourlyHorizon)
                            .Where(s => s.time.Hour % 3 == 0)
                            .Take(maxCards - hourlyHorizon);
                        selected = hourlyPart.Concat(threeHourlyPart);
                    }

                    foreach (var (idx, _) in selected)
                    {
                        newID++;
                        detailList.Add(CreateOmWeatherItem(
                            hourly, idx, newID, cityName, sunriseLocal, sunsetLocal, weatherDay, isCurrentWeather: false));
                    }
                }
                else
                {
                    // Future days: fixed 3-hourly slots (hours 0,3,6,9,12,15,18,21).
                    for (int i = 0; i < hourlyCount; i++)
                    {
                        var slotTime = ParseIso8601(hourly.Time![i]);
                        if (slotTime.Date != dayDate) continue;
                        if (slotTime.Hour % 3 != 0) continue;

                        newID++;
                        detailList.Add(CreateOmWeatherItem(
                            hourly, i, newID, cityName, sunriseLocal, sunsetLocal, weatherDay, isCurrentWeather: false));
                    }
                }

                if (detailList.Count == 0) continue;

                detailList.Sort((x, y) => DateTime.Compare(x.WeatherDateTime, y.WeatherDateTime));

                var dayForecast = GetDayForecastFromDaily(
                    daily, dayIndex, dayDate, cityName,
                    sunriseLocal, sunsetLocal, weatherDay, detailList);

                if (dayForecast is not null)
                {
                    dayForecast.Details = detailList;
                    newWeatherData.Add(dayForecast);
                }
            }

            Android.Util.Log.Debug("WX", $"OM: built {newWeatherData.Count} weather entries");
            if (newWeatherData.Count > 0)
            {
                bool dataChanged;
                lock (_forecastLock)
                {
                    dataChanged = IsDataChanged(_forecast, newWeatherData);
                    _forecast.Clear();
                    _forecast.AddRange(newWeatherData);
                }
                lock (_stateLock)
                {
                    _isDataChanged = dataChanged;
                    if (dataChanged)
                        _updateLastTime = DateTime.Now;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("WX", $"OM exception: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static Weather CreateOmWeatherItem(
        OmHourly hourly, int idx, int id, string city,
        DateTime sunrise, DateTime sunset, int weatherDay, bool isCurrentWeather)
    {
        var slotTime   = ParseIso8601(hourly.Time![idx]);
        int wmoCode    = hourly.Weathercode?[idx] ?? 0;
        int weatherNum = WmoCodeOffset + wmoCode;
        double tempVal = hourly.Temperature2m?[idx] ?? 0;
        double feelsLike = hourly.ApparentTemperature?[idx] ?? tempVal;
        double precip  = hourly.Precipitation?[idx] ?? 0;
        double wind    = hourly.Windspeed10m?[idx] ?? 0;
        double pressure = ToPressureDisplayValue(hourly.SurfacePressure?[idx] ?? 0);
        double humidity = hourly.Relativehumidity2m?[idx] ?? 0;
        int clouds     = hourly.Cloudcover?[idx] ?? 0;
        int rainProb   = hourly.PrecipitationProbability?[idx] ?? 0;
        bool isDay     = hourly.IsDay?[idx] == 1;

        bool imperial  = UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial;
        double rainDisplay = imperial ? Math.Round(precip * 0.0393701, 2) : precip;

        var item = new Weather(id)
        {
            IsCurrentWeather = isCurrentWeather,
            City         = city,
            Clouds       = clouds,
            Description  = WmoCodeDescription(wmoCode),
            Humidity     = humidity,
            HumidityUnit = "%",
            Image        = string.Empty,
            Rain         = rainDisplay,
            RainMax      = rainDisplay,
            RainMin      = rainDisplay,
            RainUnit     = UnitsService.GetRainUnit(),
            RainType     = string.Empty,
            RainProbability = rainProb,
            Pressure     = pressure,
            PressureUnit = UnitsService.GetPressureUnit(),
            Sunrise      = sunrise,
            Sunset       = sunset,
            Temp         = (int)Math.Round(tempVal),
            TempMax      = (int)Math.Round(tempVal),
            TempMin      = (int)Math.Round(tempVal),
            TempFeelsLike = (int)Math.Round(feelsLike),
            TempUnit     = UnitsService.GetTempUnit(),
            WeatherDay   = weatherDay,
            WeatherDate  = slotTime.Date,
            WeatherDateTime = slotTime,
            WeatherDateText = GetDateWeekDay(slotTime, onlyWeekdays: true, useTodayTomorrow: true),
            WeatherDateTextShort = slotTime.ToString("t"),
            WeatherNumber = weatherNum,
            Wind         = (int)Math.Round(wind),
            WindMax      = (int)Math.Round(wind),
            WindMin      = (int)Math.Round(wind),
            WindUnit     = UnitsService.GetWindUnit(),
            IsDaylightTime = isDay
        };

        return item;
    }

    private static Weather? GetDayForecastFromDaily(
        OmDaily daily, int dayIndex, DateTime dayDate, string city,
        DateTime sunrise, DateTime sunset, int weatherDay, List<Weather> detailList)
    {
        if (detailList.Count == 0) return null;

        double tMax    = daily.Temperature2mMax?[dayIndex] ?? 0;
        double tMin    = daily.Temperature2mMin?[dayIndex] ?? 0;

        var (weatherNum, description, _, _, rainMax, rainMin, windMax, windMin, humidity, pressure)
            = CalculateDayDetails(detailList);

        int wmoCode = weatherNum >= WmoCodeOffset ? weatherNum - WmoCodeOffset : daily.Weathercode?[dayIndex] ?? 0;

        var dayForecast = new Weather(weatherDay)
        {
            City         = city,
            Description  = !string.IsNullOrEmpty(description) ? description : WmoCodeDescription(wmoCode),
            Humidity     = humidity,
            HumidityUnit = "%",
            Image        = string.Empty,
            Pressure     = pressure,
            PressureUnit = UnitsService.GetPressureUnit(),
            Rain         = (rainMax + rainMin) / 2,
            RainMax      = rainMax,
            RainMin      = rainMin,
            RainUnit     = UnitsService.GetRainUnit(),
            RainType     = string.Empty,
            Sunrise      = sunrise,
            Sunset       = sunset,
            Temp         = (int)Math.Round((tMax + tMin) / 2),
            TempMax      = (int)Math.Round(tMax),
            TempMin      = (int)Math.Round(tMin),
            TempUnit     = UnitsService.GetTempUnit(),
            WeatherDay   = weatherDay,
            WeatherDate  = dayDate,
            WeatherDateTime = new DateTime(dayDate.Year, dayDate.Month, dayDate.Day, 12, 0, 0),
            WeatherNumber = weatherNum,
            Wind         = (windMax + windMin) / 2,
            WindMax      = windMax,
            WindMin      = windMin,
            WindUnit     = UnitsService.GetWindUnit(),
            IsDaylightTime = weatherDay == 1
                ? (DateTime.Now >= sunrise && DateTime.Now < sunset)
                : true
        };
        dayForecast.WeatherDateText = GetDateWeekDay(dayForecast.WeatherDateTime, onlyWeekdays: true, useTodayTomorrow: true);
        dayForecast.WeatherDateTextShort = GetDateWeekDay(dayForecast.WeatherDateTime, onlyWeekdays: true);
        return dayForecast;
    }

    private static DateTime ParseIso8601(string? value)
    {
        if (string.IsNullOrEmpty(value)) return DateTime.Now;
        return DateTime.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<string> GetCityNameAsync(double lat, double lon)
    {
        // Return cached city name if location hasn't changed significantly (~1 km)
        if (_cachedCityName is not null &&
            !double.IsNaN(_cachedCityLat) && !double.IsNaN(_cachedCityLon))
        {
            double dlat = lat - _cachedCityLat;
            double dlon = lon - _cachedCityLon;
            double distApprox = Math.Sqrt(dlat * dlat + dlon * dlon) * 111_000;
            if (distApprox < LocationChangeThresholdMeters)
                return _cachedCityName;
        }

        try
        {
            string url = $"https://nominatim.openstreetmap.org/reverse?lat={lat.ToString(System.Globalization.CultureInfo.InvariantCulture)}" +
                         $"&lon={lon.ToString(System.Globalization.CultureInfo.InvariantCulture)}&format=json&zoom=10";

            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("Launcher21/1.0");
            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return _cachedCityName ?? string.Empty;
            var json = await resp.Content.ReadFromJsonAsync<NominatimReverseResult>();
            string city = json?.Address?.City
                ?? json?.Address?.Town
                ?? json?.Address?.Village
                ?? json?.Address?.County
                ?? string.Empty;

            _cachedCityName = city;
            _cachedCityLat = lat;
            _cachedCityLon = lon;
            return city;
        }
        catch { return _cachedCityName ?? string.Empty; }
    }

    /// <summary>
    /// Maps WMO weather interpretation codes to OWM-compatible condition IDs
    /// so the existing icon/description logic works unchanged.
    /// </summary>
    private static int WmoToOwmConditionId(int wmo, bool isDay)
    {
        return wmo switch
        {
            0                         => 800,  // Clear sky
            1                         => isDay ? 801 : 800,
            2                         => 802,
            3                         => 804,
            45 or 48                  => 741,  // Fog
            51 or 53                  => 300,  // Light drizzle
            55                        => 302,  // Heavy drizzle
            56 or 57                  => 511,  // Freezing drizzle
            61                        => 500,  // Slight rain
            63                        => 501,  // Moderate rain
            65                        => 502,  // Heavy rain
            66 or 67                  => 511,  // Freezing rain
            71                        => 600,  // Slight snow
            73                        => 601,  // Moderate snow
            75                        => 602,  // Heavy snow
            77                        => 611,  // Snow grains
            80                        => 520,  // Slight showers
            81                        => 521,  // Moderate showers
            82                        => 522,  // Violent showers
            85 or 86                  => 621,  // Snow showers
            95                        => 211,  // Thunderstorm
            96 or 99                  => 212,  // Thunderstorm with hail
            _                         => 800
        };
    }

    private static string WmoCodeDescription(int wmo) => wmo switch
    {
        0  => "Klarer Himmel",
        1  => "Überwiegend klar",
        2  => "Teilweise bewölkt",
        3  => "Bedeckt",
        45 => "Nebel",
        48 => "Reifnebel",
        51 => "Leichter Nieselregen",
        53 => "Mäßiger Nieselregen",
        55 => "Starker Nieselregen",
        56 => "Leichter gefrierender Nieselregen",
        57 => "Starker gefrierender Nieselregen",
        61 => "Leichter Regen",
        63 => "Mäßiger Regen",
        65 => "Starker Regen",
        66 => "Leichter gefrierender Regen",
        67 => "Starker gefrierender Regen",
        71 => "Leichter Schneefall",
        73 => "Mäßiger Schneefall",
        75 => "Starker Schneefall",
        77 => "Schneekörner",
        80 => "Leichte Regenschauer",
        81 => "Mäßige Regenschauer",
        82 => "Starke Regenschauer",
        85 => "Leichte Schneeschauer",
        86 => "Starke Schneeschauer",
        95 => "Gewitter",
        96 => "Gewitter mit leichtem Hagel",
        99 => "Gewitter mit starkem Hagel",
        _  => string.Empty
    };

    private static Weather CreateWeatherItemFromForecast(
        OwmForecastItem forecast, 
        OwmForecastResponse forecastWeather, 
        int id, 
        int day)
    {
        var sunrise = forecastWeather.City.SunriseLocal;
        var sunset = forecastWeather.City.SunsetLocal;
        var forecastTime = forecast.DateTime;
        var condition = forecast.Weather.FirstOrDefault();

        var weatherItem = new Weather(id)
        {
            City = forecastWeather.City.Name,
            Clouds = forecast.Clouds.All,
            Description = condition?.Description ?? string.Empty,
            Humidity = forecast.Main.Humidity,
            HumidityUnit = "%",
            Image = condition?.Icon ?? string.Empty,
            Rain = ToRainDisplayValue(CalculateForecastRainfall(forecast.Rain)),
            RainUnit = UnitsService.GetRainUnit(),
            RainType = string.Empty,
            RainProbability = (int)Math.Round(forecast.Pop * 100),
            Pressure = ToPressureDisplayValue(forecast.Main.Pressure),
            PressureUnit = UnitsService.GetPressureUnit(),
            Sunrise = sunrise,
            Sunset = sunset,
            Temp = (int)Math.Round(forecast.Main.Temp),
            TempMin = (int)Math.Round(forecast.Main.TempMin),
            TempMax = (int)Math.Round(forecast.Main.TempMax),
            TempFeelsLike = (int)Math.Round(forecast.Main.FeelsLike),
            TempUnit = UnitsService.GetTempUnit(),
            WeatherDay = day,
            WeatherDate = forecastTime.Date,
            WeatherDateTime = forecastTime,
            WeatherDateText = GetDateWeekDay(forecastTime, onlyWeekdays: true, useTodayTomorrow: true),
            WeatherDateTextShort = forecastTime.ToString("t"),
            WeatherNumber = condition?.Id ?? 800,
            Wind = ToWindDisplayValue(forecast.Wind.Speed),
            WindUnit = UnitsService.GetWindUnit()
        };

        weatherItem.RainMax = weatherItem.Rain;
        weatherItem.RainMin = weatherItem.Rain;
        weatherItem.WindMin = weatherItem.Wind;
        weatherItem.WindMax = weatherItem.Wind;
        weatherItem.IsDaylightTime = forecastTime.TimeOfDay >= sunrise.TimeOfDay && 
                                     forecastTime.TimeOfDay <= sunset.TimeOfDay;

        return weatherItem;
    }

    private static double CalculateForecastRainfall(OwmPrecip? precip)
    {
        double value = precip?.ThreeHour ?? 0;
        return value > 0 ? Math.Round(value / ForecastRainfallHours, 1) : 0;
    }

    private static double CalculateRainfall(OwmPrecip? precip)
    {
        double value = precip?.OneHour ?? precip?.ThreeHour ?? 0;
        return value > 0 ? Math.Round(value, 1) : 0;
    }

    private static bool IsDataChanged(List<Weather> oldList, List<Weather> newList)
    {
        if (oldList.Count != newList.Count)
        {
            return true;
        }

        // Quick check: only compare first 3 items for performance
        int checkCount = Math.Min(3, oldList.Count);
        for (int i = 0; i < checkCount; i++)
        {
            if (oldList[i].WeatherDateTime != newList[i].WeatherDateTime ||
                oldList[i].Temp != newList[i].Temp ||
                oldList[i].WeatherNumber != newList[i].WeatherNumber)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Gets a cloned list of all weather forecast data.
    /// </summary>
    public static List<Weather> GetWeather()
    {
        lock (_forecastLock)
        {
            return _forecast.Select(w => w.Clone()).ToList();
        }
    }

    /// <summary>
    /// Gets weather data for a specific day.
    /// </summary>
    /// <param name="dayNumber">Day number (1 = today, 2 = tomorrow, etc.)</param>
    /// <returns>Cloned weather data or null if not found.</returns>
    public static Weather? GetWeatherForDay(int dayNumber)
    {
        lock (_forecastLock)
        {
            var weather = _forecast.FirstOrDefault(w => w.WeatherDay == dayNumber);
            return weather?.Clone();
        }
    }

    private static async Task<Weather?> GetWeatherCurrent(double latitude, double longitude)
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            return null;
        }

        try
        {
            string lat = latitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string lon = longitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string url = $"https://api.openweathermap.org/data/2.5/weather?lat={lat}&lon={lon}&units={GetOwmUnitsParam()}&lang={GetOwmLanguage()}&appid={_apiKey}";

            var currentWeather = await _httpClient.GetFromJsonAsync<OwmCurrentResponse>(url);

            if (currentWeather is null)
            {
                return null;
            }

            var updateTime = currentWeather.DateTime;
            var sunrise = currentWeather.Sys.SunriseLocal;
            var sunset = currentWeather.Sys.SunsetLocal;
            var condition = currentWeather.Weather.FirstOrDefault();

            var weatherItem = new Weather(11)
            {
                IsCurrentWeather = true,
                City = currentWeather.Name,
                Clouds = currentWeather.Clouds.All,
                Description = condition?.Description ?? string.Empty,
                Humidity = currentWeather.Main.Humidity,
                HumidityUnit = "%",
                Image = condition?.Icon ?? string.Empty,
                Rain = ToRainDisplayValue(CalculateRainfall(currentWeather.Rain)),
                RainUnit = UnitsService.GetRainUnit(),
                RainType = string.Empty,
                Pressure = ToPressureDisplayValue(currentWeather.Main.Pressure),
                PressureUnit = UnitsService.GetPressureUnit(),
                Sunrise = sunrise,
                Sunset = sunset,
                Temp = (int)Math.Round(currentWeather.Main.Temp),
                TempMin = (int)Math.Round(currentWeather.Main.TempMin),
                TempMax = (int)Math.Round(currentWeather.Main.TempMax),
                TempFeelsLike = (int)Math.Round(currentWeather.Main.FeelsLike),
                TempUnit = UnitsService.GetTempUnit(),
                WeatherDay = 1,
                WeatherDate = updateTime.Date,
                WeatherDateTime = updateTime,
                WeatherDateText = GetDateWeekDay(updateTime, onlyWeekdays: true, useTodayTomorrow: true),
                WeatherDateTextShort = updateTime.ToString("t"),
                WeatherNumber = condition?.Id ?? 800,
                Wind = ToWindDisplayValue(currentWeather.Wind.Speed),
                WindUnit = UnitsService.GetWindUnit()
            };

            weatherItem.RainMax = weatherItem.Rain;
            weatherItem.RainMin = weatherItem.Rain;
            weatherItem.WindMin = weatherItem.Wind;
            weatherItem.WindMax = weatherItem.Wind;
            weatherItem.IsDaylightTime = updateTime.TimeOfDay <= sunset.TimeOfDay;

            return weatherItem;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Weather? GetDayForecast(int id, List<Weather> weatherList)
    {
        if (weatherList.Count == 0)
        {
            return null;
        }

        try
        {
            var firstItem = weatherList[0];
            var (weatherNumber, weatherDescription, tempMax, tempMin, rainMax, rainMin, windMax, windMin, humidity, pressure) 
                = CalculateDayDetails(weatherList);

            var dayForecast = new Weather(id)
            {
                City = firstItem.City,
                Clouds = 0,
                Description = weatherDescription,
                Humidity = humidity,
                HumidityUnit = firstItem.HumidityUnit,
                Image = string.Empty,
                Pressure = pressure,
                PressureUnit = firstItem.PressureUnit,
                Rain = (rainMax + rainMin) / 2,
                RainMax = rainMax,
                RainMin = rainMin,
                RainUnit = firstItem.RainUnit,
                RainType = string.Empty,
                Sunrise = firstItem.Sunrise,
                Sunset = firstItem.Sunset,
                Temp = (tempMax + tempMin) / 2,
                TempMax = tempMax,
                TempMin = tempMin,
                TempUnit = firstItem.TempUnit,
                WeatherDay = firstItem.WeatherDay,
                WeatherDate = firstItem.WeatherDate,
                WeatherDateText = firstItem.WeatherDateText,
                WeatherDateTime = new DateTime(firstItem.WeatherDate.Year, firstItem.WeatherDate.Month, 
                    firstItem.WeatherDate.Day, 12, 0, 0),
                WeatherNumber = weatherNumber,
                Wind = (windMax + windMin) / 2,
                WindMax = windMax,
                WindMin = windMin,
                WindUnit = firstItem.WindUnit
            };

            dayForecast.WeatherDateTextShort = GetDateWeekDay(dayForecast.WeatherDateTime, onlyWeekdays: true);
            dayForecast.IsDaylightTime = !(dayForecast.WeatherDay == 1 && 
                firstItem.WeatherDateTime.TimeOfDay > dayForecast.Sunset.TimeOfDay);

            return dayForecast;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static (int weatherNumber, string description, int tempMax, int tempMin, 
        double rainMax, double rainMin, int windMax, int windMin, int humidity, int pressure) 
        CalculateDayDetails(List<Weather> weatherList)
    {
        const int morningHour = 4;
        const int eveningHour = 23;
        const int noonHourStart = 11;
        const int noonHourEnd = 13;

        int weatherNumberMax = 800;
        string weatherDescription = string.Empty;
        int maxCount = 0;
        int tempMax = int.MinValue;
        int tempMin = int.MaxValue;
        double rainMax = double.MinValue;
        double rainMin = double.MaxValue;
        int windMax = int.MinValue;
        int windMin = int.MaxValue;
        double humiditySum = 0;
        double pressureSum = 0;

        var weatherCounts = new Dictionary<int, (int count, string description)>();

        foreach (var item in weatherList)
        {
            // Count weather numbers (only during relevant hours for non-current day)
            if (item.WeatherDay == 1 || (item.WeatherDateTime.Hour > morningHour && item.WeatherDateTime.Hour < eveningHour))
            {
                if (!weatherCounts.TryGetValue(item.WeatherNumber, out var current))
                {
                    weatherCounts[item.WeatherNumber] = (1, item.Description ?? string.Empty);
                }
                else
                {
                    weatherCounts[item.WeatherNumber] = (current.count + 1, current.description);
                }
            }

            // Update min/max values
            tempMax = Math.Max(tempMax, item.Temp);
            tempMin = Math.Min(tempMin, item.Temp);
            rainMax = Math.Max(rainMax, item.Rain);
            rainMin = Math.Min(rainMin, item.Rain);
            windMax = Math.Max(windMax, item.Wind);
            windMin = Math.Min(windMin, item.Wind);

            humiditySum += item.Humidity;
            pressureSum += item.Pressure;
        }

        // Find most common weather number
        foreach (var kvp in weatherCounts)
        {
            if (kvp.Value.count > maxCount)
            {
                maxCount = kvp.Value.count;
                weatherNumberMax = kvp.Key;
                weatherDescription = kvp.Value.description;
            }
        }

        // Special handling for edge cases
        if (weatherList[0].WeatherDateTime.Hour > 12 && maxCount <= 1)
        {
            weatherNumberMax = weatherList[0].WeatherNumber;
            weatherDescription = weatherList[0].Description ?? string.Empty;
        }
        else if (maxCount <= 2)
        {
            // Use noon weather
            var noonWeather = weatherList.FirstOrDefault(w => 
                w.WeatherDateTime.Hour >= noonHourStart && w.WeatherDateTime.Hour <= noonHourEnd);
            
            if (noonWeather is not null)
            {
                weatherNumberMax = noonWeather.WeatherNumber;
                weatherDescription = noonWeather.Description ?? string.Empty;
            }
        }

        int avgHumidity = (int)(humiditySum / weatherList.Count);
        int avgPressure = (int)(pressureSum / weatherList.Count);

        return (weatherNumberMax, weatherDescription, tempMax, tempMin, 
            rainMax, rainMin, windMax, windMin, avgHumidity, avgPressure);
    }

    private static string GetDateWeekDay(DateTime date, bool onlyWeekdays = false, bool useTodayTomorrow = true)
    {
        try
        {
            var context = Android.App.Application.Context;
            var now = DateTime.Now;
            
            string result = onlyWeekdays
                ? date.DayOfWeek switch
                {
                    DayOfWeek.Sunday => context.Resources?.GetString(Resource.String.Sunday) ?? "Sunday",
                    DayOfWeek.Monday => context.Resources?.GetString(Resource.String.Monday) ?? "Monday",
                    DayOfWeek.Tuesday => context.Resources?.GetString(Resource.String.Tuesday) ?? "Tuesday",
                    DayOfWeek.Wednesday => context.Resources?.GetString(Resource.String.Wednesday) ?? "Wednesday",
                    DayOfWeek.Thursday => context.Resources?.GetString(Resource.String.Thursday) ?? "Thursday",
                    DayOfWeek.Friday => context.Resources?.GetString(Resource.String.Friday) ?? "Friday",
                    DayOfWeek.Saturday => context.Resources?.GetString(Resource.String.Saturday) ?? "Saturday",
                    _ => date.ToString("D")
                }
                : date.ToString("D");

            if (useTodayTomorrow)
            {
                if (date.Date == now.Date)
                {
                    var todayText = context.Resources?.GetString(Resource.String.Today) ?? "Today";
                    result = onlyWeekdays ? todayText : $"{todayText} - {result}";
                }
                else if (date.Date == now.AddDays(1).Date)
                {
                    var tomorrowText = context.Resources?.GetString(Resource.String.Tomorrow) ?? "Tomorrow";
                    result = onlyWeekdays ? tomorrowText : $"{tomorrowText} - {result}";
                }
            }

            return result;
        }
        catch (Exception)
        {
            return date.ToString("D");
        }
    }

    /// <summary>
    /// WMO weather code offset – WeatherNumber values >= this indicate a WMO code (Open-Meteo).
    /// Actual WMO code = WeatherNumber - WmoCodeOffset.
    /// </summary>
    public const int WmoCodeOffset = 20000;

    /// <summary>
    /// Gets the appropriate weather icon resource ID.
    /// </summary>
    /// <param name="conditionId">OpenWeatherMap condition ID.</param>
    /// <param name="isDay">Whether it's daytime.</param>
    /// <param name="monochrome">Use monochrome icons.</param>
    /// <param name="thin">Use thin/line icons.</param>
    /// <returns>Resource ID or -1 on error.</returns>
    public static int GetWeatherIconResource(int conditionId, bool isDay = true, bool monochrome = false, bool thin = false)
    {
        try
        {
            if (conditionId >= WmoCodeOffset)
            {
                int wmo = conditionId - WmoCodeOffset;
                return monochrome
                    ? GetWmoMonochromeIconResource(wmo, isDay)
                    : GetWmoColorIconResource(wmo, isDay);
            }

            return thin ? GetThinIconResource(conditionId, isDay)
                : monochrome ? GetMonochromeIconResource(conditionId, isDay)
                : GetColorIconResource(conditionId, isDay);
        }
        catch (Exception)
        {
            return -1;
        }
    }

    // ─── WMO direct icon lookup (color) ──────────────────────────────────────
    private static int GetWmoColorIconResource(int wmo, bool isDay) => wmo switch
    {
        0                    => isDay ? Resource.Drawable.wsymbol_0001  : Resource.Drawable.wsymbol_0008,
        1                    => isDay ? Resource.Drawable.wsymbol_0002  : Resource.Drawable.wsymbol_0041,
        2                    => isDay ? Resource.Drawable.wsymbol_0003  : Resource.Drawable.wsymbol_0041,
        3                    => isDay ? Resource.Drawable.wsymbol_0004  : Resource.Drawable.wsymbol_0042,
        45 or 46 or 47
            or 48 or 49      => isDay ? Resource.Drawable.wsymbol_0007  : Resource.Drawable.wsymbol_0064,
        51 or 52 or 53
            or 54 or 55
            or 56 or 57      => isDay ? Resource.Drawable.wsymbol_0048  : Resource.Drawable.wsymbol_0066,
        58                   => isDay ? Resource.Drawable.wsymbol_0017  : Resource.Drawable.wsymbol_0033,
        59                   => isDay ? Resource.Drawable.wsymbol_0018  : Resource.Drawable.wsymbol_0034,
        60 or 61             => isDay ? Resource.Drawable.wsymbol_0017  : Resource.Drawable.wsymbol_0033,
        62 or 63
            or 64 or 65      => isDay ? Resource.Drawable.wsymbol_0018  : Resource.Drawable.wsymbol_0034,
        66 or 67             => isDay ? Resource.Drawable.wsymbol_0050  : Resource.Drawable.wsymbol_0068,
        68 or 69             => isDay ? Resource.Drawable.wsymbol_0021  : Resource.Drawable.wsymbol_0037,
        70 or 71             => isDay ? Resource.Drawable.wsymbol_0019  : Resource.Drawable.wsymbol_0035,
        72 or 73
            or 74 or 75      => isDay ? Resource.Drawable.wsymbol_0020  : Resource.Drawable.wsymbol_0036,
        76 or 77 or 78       => isDay ? Resource.Drawable.wsymbol_0019  : Resource.Drawable.wsymbol_0035,
        79                   => isDay ? Resource.Drawable.wsymbol_0022  : Resource.Drawable.wsymbol_0038,
        80                   => isDay ? Resource.Drawable.wsymbol_0009  : Resource.Drawable.wsymbol_0025,
        81                   => isDay ? Resource.Drawable.wsymbol_0010  : Resource.Drawable.wsymbol_0028,
        82                   => isDay ? Resource.Drawable.wsymbol_0085  : Resource.Drawable.wsymbol_0086,
        83 or 84             => isDay ? Resource.Drawable.wsymbol_0013  : Resource.Drawable.wsymbol_0029,
        85                   => isDay ? Resource.Drawable.wsymbol_0011  : Resource.Drawable.wsymbol_0027,
        86                   => isDay ? Resource.Drawable.wsymbol_0012  : Resource.Drawable.wsymbol_0028,
        87 or 89             => isDay ? Resource.Drawable.wsymbol_0014  : Resource.Drawable.wsymbol_0030,
        88 or 90             => isDay ? Resource.Drawable.wsymbol_0015  : Resource.Drawable.wsymbol_0031,
        91                   => isDay ? Resource.Drawable.wsymbol_0017  : Resource.Drawable.wsymbol_0033,
        92                   => isDay ? Resource.Drawable.wsymbol_0018  : Resource.Drawable.wsymbol_0034,
        93                   => isDay ? Resource.Drawable.wsymbol_0021  : Resource.Drawable.wsymbol_0037,
        94                   => isDay ? Resource.Drawable.wsymbol_0021  : Resource.Drawable.wsymbol_0037,
        95 or 97 or 98       => isDay ? Resource.Drawable.wsymbol_0024  : Resource.Drawable.wsymbol_0040,
        96 or 99             => isDay ? Resource.Drawable.wsymbol_0059  : Resource.Drawable.wsymbol_0077,
        _                    => isDay ? Resource.Drawable.wsymbol_0004  : Resource.Drawable.wsymbol_0042
    };

    // ─── WMO direct icon lookup (monochrome) ─────────────────────────────────
    private static int GetWmoMonochromeIconResource(int wmo, bool isDay) => wmo switch
    {
        0                    => isDay ? Resource.Drawable.wsymbol_0001m : Resource.Drawable.wsymbol_0008m,
        1                    => isDay ? Resource.Drawable.wsymbol_0002m : Resource.Drawable.wsymbol_0041m,
        2                    => isDay ? Resource.Drawable.wsymbol_0003m : Resource.Drawable.wsymbol_0041m,
        3                    => isDay ? Resource.Drawable.wsymbol_0004m : Resource.Drawable.wsymbol_0042m,
        45 or 46 or 47
            or 48 or 49      => isDay ? Resource.Drawable.wsymbol_0007m : Resource.Drawable.wsymbol_0064m,
        51 or 52 or 53
            or 54 or 55
            or 56 or 57      => isDay ? Resource.Drawable.wsymbol_0048m : Resource.Drawable.wsymbol_0066m,
        58                   => isDay ? Resource.Drawable.wsymbol_0017m : Resource.Drawable.wsymbol_0033m,
        59                   => isDay ? Resource.Drawable.wsymbol_0018m : Resource.Drawable.wsymbol_0034m,
        60 or 61             => isDay ? Resource.Drawable.wsymbol_0017m : Resource.Drawable.wsymbol_0033m,
        62 or 63
            or 64 or 65      => isDay ? Resource.Drawable.wsymbol_0018m : Resource.Drawable.wsymbol_0034m,
        66 or 67             => isDay ? Resource.Drawable.wsymbol_0050m : Resource.Drawable.wsymbol_0068m,
        68 or 69             => isDay ? Resource.Drawable.wsymbol_0021m : Resource.Drawable.wsymbol_0037m,
        70 or 71             => isDay ? Resource.Drawable.wsymbol_0019m : Resource.Drawable.wsymbol_0035m,
        72 or 73
            or 74 or 75      => isDay ? Resource.Drawable.wsymbol_0020m : Resource.Drawable.wsymbol_0036m,
        76 or 77 or 78       => isDay ? Resource.Drawable.wsymbol_0019m : Resource.Drawable.wsymbol_0035m,
        79                   => isDay ? Resource.Drawable.wsymbol_0022m : Resource.Drawable.wsymbol_0038m,
        80                   => isDay ? Resource.Drawable.wsymbol_0009m : Resource.Drawable.wsymbol_0025m,
        81                   => isDay ? Resource.Drawable.wsymbol_0010m : Resource.Drawable.wsymbol_0028m,
        82                   => isDay ? Resource.Drawable.wsymbol_0085m : Resource.Drawable.wsymbol_0086m,
        83 or 84             => isDay ? Resource.Drawable.wsymbol_0013m : Resource.Drawable.wsymbol_0029m,
        85                   => isDay ? Resource.Drawable.wsymbol_0011m : Resource.Drawable.wsymbol_0027m,
        86                   => isDay ? Resource.Drawable.wsymbol_0012m : Resource.Drawable.wsymbol_0028m,
        87 or 89             => isDay ? Resource.Drawable.wsymbol_0014m : Resource.Drawable.wsymbol_0030m,
        88 or 90             => isDay ? Resource.Drawable.wsymbol_0015m : Resource.Drawable.wsymbol_0031m,
        91                   => isDay ? Resource.Drawable.wsymbol_0017m : Resource.Drawable.wsymbol_0033m,
        92                   => isDay ? Resource.Drawable.wsymbol_0018m : Resource.Drawable.wsymbol_0034m,
        93 or 94             => isDay ? Resource.Drawable.wsymbol_0021m : Resource.Drawable.wsymbol_0037m,
        95 or 97 or 98       => isDay ? Resource.Drawable.wsymbol_0024m : Resource.Drawable.wsymbol_0040m,
        96 or 99             => isDay ? Resource.Drawable.wsymbol_0059m : Resource.Drawable.wsymbol_0077m,
        _                    => isDay ? Resource.Drawable.wsymbol_0004m : Resource.Drawable.wsymbol_0042m
    };

    private static int GetThinIconResource(int conditionId, bool isDay)
    {
        return conditionId switch
        {
            200 => Resource.Drawable.weather200,
            201 => Resource.Drawable.weather201,
            202 => Resource.Drawable.weather202,
            210 => Resource.Drawable.weather210,
            211 => Resource.Drawable.weather211,
            212 => Resource.Drawable.weather212,
            221 => Resource.Drawable.weather221,
            230 => Resource.Drawable.weather230,
            231 => Resource.Drawable.weather231,
            232 => Resource.Drawable.weather232,
            300 => Resource.Drawable.weather300,
            301 => Resource.Drawable.weather301,
            302 => Resource.Drawable.weather302,
            310 => Resource.Drawable.weather310,
            311 => Resource.Drawable.weather311,
            312 => Resource.Drawable.weather312,
            313 => Resource.Drawable.weather313,
            314 => Resource.Drawable.weather314,
            321 => Resource.Drawable.weather321,
            500 => isDay ? Resource.Drawable.weather500 : Resource.Drawable.weather500n,
            501 => isDay ? Resource.Drawable.weather501 : Resource.Drawable.weather501n,
            502 => isDay ? Resource.Drawable.weather502 : Resource.Drawable.weather502n,
            503 => isDay ? Resource.Drawable.weather503 : Resource.Drawable.weather503n,
            504 => isDay ? Resource.Drawable.weather504 : Resource.Drawable.weather504n,
            511 => Resource.Drawable.weather511,
            520 => Resource.Drawable.weather520,
            521 => Resource.Drawable.weather521,
            522 => Resource.Drawable.weather522,
            531 => Resource.Drawable.weather531,
            600 => Resource.Drawable.weather600,
            601 => Resource.Drawable.weather601,
            602 => Resource.Drawable.weather602,
            611 => Resource.Drawable.weather611,
            612 => Resource.Drawable.weather612,
            613 => Resource.Drawable.weather613,
            615 => Resource.Drawable.weather615,
            616 => Resource.Drawable.weather616,
            620 => Resource.Drawable.weather620,
            621 => Resource.Drawable.weather621,
            622 => Resource.Drawable.weather622,
            701 => Resource.Drawable.weather701,
            711 => Resource.Drawable.weather711,
            721 => Resource.Drawable.weather721,
            731 => Resource.Drawable.weather731,
            741 => Resource.Drawable.weather741,
            751 => Resource.Drawable.weather751,
            761 => Resource.Drawable.weather761,
            762 => Resource.Drawable.weather762,
            771 => Resource.Drawable.weather771,
            781 => Resource.Drawable.weather781,
            800 => isDay ? Resource.Drawable.weather800 : Resource.Drawable.weather800n,
            801 => isDay ? Resource.Drawable.weather801 : Resource.Drawable.weather801n,
            802 => isDay ? Resource.Drawable.weather802 : Resource.Drawable.weather802n,
            803 => isDay ? Resource.Drawable.weather803 : Resource.Drawable.weather803n,
            804 => Resource.Drawable.weather804,
            _ => isDay ? Resource.Drawable.weather800 : Resource.Drawable.weather800n
        };
    }

    private static int GetMonochromeIconResource(int conditionId, bool isDay)
    {
        return conditionId switch
        {
            200 => isDay ? Resource.Drawable.wsymbol_0016m : Resource.Drawable.wsymbol_0032m,
            >= 201 and <= 202 => isDay ? Resource.Drawable.wsymbol_0024m : Resource.Drawable.wsymbol_0040m,
            >= 210 and <= 212 => isDay ? Resource.Drawable.wsymbol_0024m : Resource.Drawable.wsymbol_0040m,
            221 => isDay ? Resource.Drawable.wsymbol_0024m : Resource.Drawable.wsymbol_0040m,
            230 => isDay ? Resource.Drawable.wsymbol_0016m : Resource.Drawable.wsymbol_0032m,
            >= 231 and <= 232 => isDay ? Resource.Drawable.wsymbol_0024m : Resource.Drawable.wsymbol_0040m,
            >= 300 and <= 301 => isDay ? Resource.Drawable.wsymbol_0048m : Resource.Drawable.wsymbol_0066m,
            302 => isDay ? Resource.Drawable.wsymbol_0081m : Resource.Drawable.wsymbol_0082m,
            >= 310 and <= 311 => isDay ? Resource.Drawable.wsymbol_0048m : Resource.Drawable.wsymbol_0066m,
            312 => isDay ? Resource.Drawable.wsymbol_0081m : Resource.Drawable.wsymbol_0082m,
            313 => isDay ? Resource.Drawable.wsymbol_0018m : Resource.Drawable.wsymbol_0034m,
            314 => isDay ? Resource.Drawable.wsymbol_0051m : Resource.Drawable.wsymbol_0069m,
            321 or 500 => isDay ? Resource.Drawable.wsymbol_0009m : Resource.Drawable.wsymbol_0025m,
            501 => isDay ? Resource.Drawable.wsymbol_0017m : Resource.Drawable.wsymbol_0033m,
            >= 502 and <= 503 => isDay ? Resource.Drawable.wsymbol_0018m : Resource.Drawable.wsymbol_0034m,
            504 => isDay ? Resource.Drawable.wsymbol_0051m : Resource.Drawable.wsymbol_0069m,
            511 => isDay ? Resource.Drawable.wsymbol_0050m : Resource.Drawable.wsymbol_0068m,
            >= 520 and <= 521 => isDay ? Resource.Drawable.wsymbol_0009m : Resource.Drawable.wsymbol_0025m,
            522 => isDay ? Resource.Drawable.wsymbol_0010m : Resource.Drawable.wsymbol_0026m,
            531 => isDay ? Resource.Drawable.wsymbol_0051m : Resource.Drawable.wsymbol_0069m,
            >= 600 and <= 601 => isDay ? Resource.Drawable.wsymbol_0019m : Resource.Drawable.wsymbol_0035m,
            602 => isDay ? Resource.Drawable.wsymbol_0020m : Resource.Drawable.wsymbol_0036m,
            611 => isDay ? Resource.Drawable.wsymbol_0013m : Resource.Drawable.wsymbol_0029m,
            612 or 615 => isDay ? Resource.Drawable.wsymbol_0021m : Resource.Drawable.wsymbol_0037m,
            613 or 616 => isDay ? Resource.Drawable.wsymbol_0089m : Resource.Drawable.wsymbol_0090m,
            620 => isDay ? Resource.Drawable.wsymbol_0011m : Resource.Drawable.wsymbol_0027m,
            621 => isDay ? Resource.Drawable.wsymbol_0012m : Resource.Drawable.wsymbol_0028m,
            622 => isDay ? Resource.Drawable.wsymbol_0052m : Resource.Drawable.wsymbol_0070m,
            701 => isDay ? Resource.Drawable.wsymbol_0006m : Resource.Drawable.wsymbol_0063m,
            711 => isDay ? Resource.Drawable.wsymbol_0055m : Resource.Drawable.wsymbol_0073m,
            721 => isDay ? Resource.Drawable.wsymbol_0005m : Resource.Drawable.wsymbol_0041m,
            731 => isDay ? Resource.Drawable.wsymbol_0056m : Resource.Drawable.wsymbol_0074m,
            741 => isDay ? Resource.Drawable.wsymbol_0007m : Resource.Drawable.wsymbol_0064m,
            751 or 761 => isDay ? Resource.Drawable.wsymbol_0056m : Resource.Drawable.wsymbol_0074m,
            762 => Resource.Drawable.wsymbol_0091m,
            771 => isDay ? Resource.Drawable.wsymbol_0060m : Resource.Drawable.wsymbol_0078m,
            781 => Resource.Drawable.wsymbol_0079m,
            // ? FIX: Use monochrome versions (with 'm' suffix) for all weather codes
            800 => isDay ? Resource.Drawable.wsymbol_0001m : Resource.Drawable.wsymbol_0008m,
            >= 801 and <= 802 => isDay ? Resource.Drawable.wsymbol_0002m : Resource.Drawable.wsymbol_0041m,
            803 => isDay ? Resource.Drawable.wsymbol_0043m : Resource.Drawable.wsymbol_0044m,
            804 => isDay ? Resource.Drawable.wsymbol_0004m : Resource.Drawable.wsymbol_0042m,
            >= 900 and <= 902 => Resource.Drawable.wsymbol_0080m,
            903 => isDay ? Resource.Drawable.wsymbol_0046m : Resource.Drawable.wsymbol_0062m,
            904 => isDay ? Resource.Drawable.wsymbol_0045m : Resource.Drawable.wsymbol_0061m,
            905 => isDay ? Resource.Drawable.wsymbol_0060m : Resource.Drawable.wsymbol_0078m,
            906 => isDay ? Resource.Drawable.wsymbol_0023m : Resource.Drawable.wsymbol_0039m,
            _ => Resource.Drawable.wsymbol_0999m
        };
    }

    private static int GetColorIconResource(int conditionId, bool isDay)
    {
        return conditionId switch
        {
            200 => isDay ? Resource.Drawable.wsymbol_0016 : Resource.Drawable.wsymbol_0032,
            >= 201 and <= 202 => isDay ? Resource.Drawable.wsymbol_0024 : Resource.Drawable.wsymbol_0040,
            >= 210 and <= 212 => isDay ? Resource.Drawable.wsymbol_0024 : Resource.Drawable.wsymbol_0040,
            221 => isDay ? Resource.Drawable.wsymbol_0024 : Resource.Drawable.wsymbol_0040,
            230 => isDay ? Resource.Drawable.wsymbol_0016 : Resource.Drawable.wsymbol_0032,
            >= 231 and <= 232 => isDay ? Resource.Drawable.wsymbol_0024 : Resource.Drawable.wsymbol_0040,
            >= 300 and <= 301 => isDay ? Resource.Drawable.wsymbol_0048 : Resource.Drawable.wsymbol_0066,
            302 => isDay ? Resource.Drawable.wsymbol_0081 : Resource.Drawable.wsymbol_0082,
            >= 310 and <= 311 => isDay ? Resource.Drawable.wsymbol_0048 : Resource.Drawable.wsymbol_0066,
            312 => isDay ? Resource.Drawable.wsymbol_0081 : Resource.Drawable.wsymbol_0082,
            313 => isDay ? Resource.Drawable.wsymbol_0018 : Resource.Drawable.wsymbol_0034,
            314 => isDay ? Resource.Drawable.wsymbol_0051 : Resource.Drawable.wsymbol_0069,
            321 or 500 => isDay ? Resource.Drawable.wsymbol_0009 : Resource.Drawable.wsymbol_0025,
            501 => isDay ? Resource.Drawable.wsymbol_0017 : Resource.Drawable.wsymbol_0033,
            >= 502 and <= 503 => isDay ? Resource.Drawable.wsymbol_0018 : Resource.Drawable.wsymbol_0034,
            504 => isDay ? Resource.Drawable.wsymbol_0051 : Resource.Drawable.wsymbol_0069,
            511 => isDay ? Resource.Drawable.wsymbol_0050 : Resource.Drawable.wsymbol_0068,
            >= 520 and <= 521 => isDay ? Resource.Drawable.wsymbol_0009 : Resource.Drawable.wsymbol_0025,
            522 => isDay ? Resource.Drawable.wsymbol_0010 : Resource.Drawable.wsymbol_0026,
            531 => isDay ? Resource.Drawable.wsymbol_0051 : Resource.Drawable.wsymbol_0069,
            >= 600 and <= 601 => isDay ? Resource.Drawable.wsymbol_0019 : Resource.Drawable.wsymbol_0035,
            602 => isDay ? Resource.Drawable.wsymbol_0020 : Resource.Drawable.wsymbol_0036,
            611 => isDay ? Resource.Drawable.wsymbol_0013 : Resource.Drawable.wsymbol_0029,
            612 => isDay ? Resource.Drawable.wsymbol_0021 : Resource.Drawable.wsymbol_0037,
            613 => isDay ? Resource.Drawable.wsymbol_0089 : Resource.Drawable.wsymbol_0090,
            615 => isDay ? Resource.Drawable.wsymbol_0021 : Resource.Drawable.wsymbol_0037,
            616 => isDay ? Resource.Drawable.wsymbol_0089 : Resource.Drawable.wsymbol_0090,
            620 => isDay ? Resource.Drawable.wsymbol_0011 : Resource.Drawable.wsymbol_0027,
            621 => isDay ? Resource.Drawable.wsymbol_0012 : Resource.Drawable.wsymbol_0028,
            622 => isDay ? Resource.Drawable.wsymbol_0052 : Resource.Drawable.wsymbol_0070,
            701 => isDay ? Resource.Drawable.wsymbol_0006 : Resource.Drawable.wsymbol_0063,
            711 => isDay ? Resource.Drawable.wsymbol_0055 : Resource.Drawable.wsymbol_0073,
            721 => isDay ? Resource.Drawable.wsymbol_0005 : Resource.Drawable.wsymbol_0041,
            731 => isDay ? Resource.Drawable.wsymbol_0056 : Resource.Drawable.wsymbol_0074,
            741 => isDay ? Resource.Drawable.wsymbol_0007 : Resource.Drawable.wsymbol_0064,
            751 or 761 => isDay ? Resource.Drawable.wsymbol_0056 : Resource.Drawable.wsymbol_0074,
            762 => Resource.Drawable.wsymbol_0091,
            771 => isDay ? Resource.Drawable.wsymbol_0060 : Resource.Drawable.wsymbol_0078,
            781 => Resource.Drawable.wsymbol_0079,
            // ? FIX: Use COLOR versions (WITHOUT 'm' suffix) for InfoWeather
            800 => isDay ? Resource.Drawable.wsymbol_0001 : Resource.Drawable.wsymbol_0008,
            >= 801 and <= 802 => isDay ? Resource.Drawable.wsymbol_0002 : Resource.Drawable.wsymbol_0041,
            803 => isDay ? Resource.Drawable.wsymbol_0043 : Resource.Drawable.wsymbol_0044,
            804 => isDay ? Resource.Drawable.wsymbol_0004 : Resource.Drawable.wsymbol_0042,
            >= 900 and <= 902 => Resource.Drawable.wsymbol_0080,
            903 => isDay ? Resource.Drawable.wsymbol_0046 : Resource.Drawable.wsymbol_0062,
            904 => isDay ? Resource.Drawable.wsymbol_0045 : Resource.Drawable.wsymbol_0061,
            905 => isDay ? Resource.Drawable.wsymbol_0060 : Resource.Drawable.wsymbol_0078,
            906 => isDay ? Resource.Drawable.wsymbol_0023 : Resource.Drawable.wsymbol_0039,
            _ => Resource.Drawable.wsymbol_0999
        };
    }
}

// ─── OWM API v2.5 JSON response models ───────────────────────────────────────

internal sealed class OwmForecastResponse
{
    [JsonPropertyName("list")]
    public List<OwmForecastItem> List { get; set; } = [];

    [JsonPropertyName("city")]
    public OwmCity City { get; set; } = new();
}

internal sealed class OwmCurrentResponse
{
    [JsonPropertyName("dt")]
    public long Dt { get; set; }

    [JsonPropertyName("main")]
    public OwmMain Main { get; set; } = new();

    [JsonPropertyName("weather")]
    public List<OwmCondition> Weather { get; set; } = [];

    [JsonPropertyName("clouds")]
    public OwmClouds Clouds { get; set; } = new();

    [JsonPropertyName("wind")]
    public OwmWind Wind { get; set; } = new();

    [JsonPropertyName("rain")]
    public OwmPrecip? Rain { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("sys")]
    public OwmSys Sys { get; set; } = new();

    public DateTime DateTime => DateTimeOffset.FromUnixTimeSeconds(Dt).LocalDateTime;
}

internal sealed class OwmForecastItem
{
    [JsonPropertyName("dt")]
    public long Dt { get; set; }

    [JsonPropertyName("main")]
    public OwmMain Main { get; set; } = new();

    [JsonPropertyName("weather")]
    public List<OwmCondition> Weather { get; set; } = [];

    [JsonPropertyName("clouds")]
    public OwmClouds Clouds { get; set; } = new();

    [JsonPropertyName("wind")]
    public OwmWind Wind { get; set; } = new();

    [JsonPropertyName("rain")]
    public OwmPrecip? Rain { get; set; }

    [JsonPropertyName("pop")]
    public double Pop { get; set; }

    public DateTime DateTime => DateTimeOffset.FromUnixTimeSeconds(Dt).LocalDateTime;
}

internal sealed class OwmMain
{
    [JsonPropertyName("temp")]
    public double Temp { get; set; }

    [JsonPropertyName("temp_min")]
    public double TempMin { get; set; }

    [JsonPropertyName("temp_max")]
    public double TempMax { get; set; }

    [JsonPropertyName("feels_like")]
    public double FeelsLike { get; set; }

    [JsonPropertyName("humidity")]
    public double Humidity { get; set; }

    [JsonPropertyName("pressure")]
    public double Pressure { get; set; }
}

internal sealed class OwmCondition
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = string.Empty;
}

internal sealed class OwmClouds
{
    [JsonPropertyName("all")]
    public int All { get; set; }
}

internal sealed class OwmWind
{
    [JsonPropertyName("speed")]
    public double Speed { get; set; }
}

internal sealed class OwmPrecip
{
    [JsonPropertyName("1h")]
    public double? OneHour { get; set; }

    [JsonPropertyName("3h")]
    public double? ThreeHour { get; set; }
}

internal sealed class OwmCity
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("sunrise")]
    public long Sunrise { get; set; }

    [JsonPropertyName("sunset")]
    public long Sunset { get; set; }

    public DateTime SunriseLocal => DateTimeOffset.FromUnixTimeSeconds(Sunrise).LocalDateTime;
    public DateTime SunsetLocal => DateTimeOffset.FromUnixTimeSeconds(Sunset).LocalDateTime;
}

internal sealed class OwmSys
{
    [JsonPropertyName("sunrise")]
    public long Sunrise { get; set; }

    [JsonPropertyName("sunset")]
    public long Sunset { get; set; }

    public DateTime SunriseLocal => DateTimeOffset.FromUnixTimeSeconds(Sunrise).LocalDateTime;
    public DateTime SunsetLocal => DateTimeOffset.FromUnixTimeSeconds(Sunset).LocalDateTime;
}

// ─── Open-Meteo API JSON response models ─────────────────────────────────────

internal sealed class OmForecastResponse
{
    [JsonPropertyName("hourly")]
    public OmHourly? Hourly { get; set; }

    [JsonPropertyName("daily")]
    public OmDaily? Daily { get; set; }
}

internal sealed class OmHourly
{
    [JsonPropertyName("time")]
    public List<string>? Time { get; set; }

    [JsonPropertyName("temperature_2m")]
    public List<double>? Temperature2m { get; set; }

    [JsonPropertyName("apparent_temperature")]
    public List<double>? ApparentTemperature { get; set; }

    [JsonPropertyName("precipitation")]
    public List<double>? Precipitation { get; set; }

    [JsonPropertyName("precipitation_probability")]
    public List<int>? PrecipitationProbability { get; set; }

    [JsonPropertyName("weathercode")]
    public List<int>? Weathercode { get; set; }

    [JsonPropertyName("windspeed_10m")]
    public List<double>? Windspeed10m { get; set; }

    [JsonPropertyName("surface_pressure")]
    public List<double>? SurfacePressure { get; set; }

    [JsonPropertyName("relativehumidity_2m")]
    public List<double>? Relativehumidity2m { get; set; }

    [JsonPropertyName("cloudcover")]
    public List<int>? Cloudcover { get; set; }

    [JsonPropertyName("is_day")]
    public List<int>? IsDay { get; set; }
}

internal sealed class OmDaily
{
    [JsonPropertyName("time")]
    public List<string>? Time { get; set; }

    [JsonPropertyName("weathercode")]
    public List<int>? Weathercode { get; set; }

    [JsonPropertyName("temperature_2m_max")]
    public List<double>? Temperature2mMax { get; set; }

    [JsonPropertyName("temperature_2m_min")]
    public List<double>? Temperature2mMin { get; set; }

    [JsonPropertyName("sunrise")]
    public List<string>? Sunrise { get; set; }

    [JsonPropertyName("sunset")]
    public List<string>? Sunset { get; set; }
}

// ─── Nominatim Reverse-Geocoding (für Open-Meteo Stadtname) ──────────────────

internal sealed class NominatimReverseResult
{
    [JsonPropertyName("address")]
    public NominatimReverseAddress? Address { get; set; }
}

internal sealed class NominatimReverseAddress
{
    [JsonPropertyName("city")]
    public string? City { get; set; }

    [JsonPropertyName("town")]
    public string? Town { get; set; }

    [JsonPropertyName("village")]
    public string? Village { get; set; }

    [JsonPropertyName("county")]
    public string? County { get; set; }
}
