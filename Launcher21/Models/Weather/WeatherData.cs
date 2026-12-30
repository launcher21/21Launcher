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
/// Manages weather forecast data from the Open-Meteo API.
/// </summary>
public static class DataPoolWeather
{
    // Constants
    private const int PoolID = 8;
    private const int UpdateIntervalMinHours = 1;
    private const int UpdateIntervalMaxMinutes = 30;
    private const int RetryAfterFailureMinutes = 5;
    private const int LocationChangeThresholdMeters = 3000;
    private const int ForecastDaysCount = 8; // Open-Meteo: up to 16 days free
    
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
        _cachedCityName = null;
        _cachedCityLat = double.NaN;
        _cachedCityLon = double.NaN;
    }

    private static double ToPressureDisplayValue(double hpa) =>
        UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial
            ? Math.Round(hpa * 0.02953, 2)
            : hpa;

    private static async Task<bool> WeatherLoadData(Microsoft.Maui.Devices.Sensors.Location? forLocation)
    {
        if (forLocation is null)
            return false;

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
                $"&timezone=auto&forecast_days={ForecastDaysCount}";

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

            for (int dayIndex = 0; dayIndex < daily.Time?.Count && dayIndex < ForecastDaysCount; dayIndex++)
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

        int wmoCode = weatherNum - WmoCodeOffset;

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

    private static string WmoCodeDescription(int wmo)
    {
        int index = WeatherWmoDescriptions.GetIndex(wmo);
        if (index < 0) return string.Empty;
        return Android.App.Application.Context.Resources!.GetStringArray(Resource.Array.WeatherWmoDescriptions)![index];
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

    private static (int weatherNumber, string description, int tempMax, int tempMin, 
        double rainMax, double rainMin, int windMax, int windMin, int humidity, int pressure) 
        CalculateDayDetails(List<Weather> weatherList)
    {
        const int morningHour = 4;
        const int eveningHour = 23;
        const int noonHourStart = 11;
        const int noonHourEnd = 13;

        int weatherNumberMax = WmoCodeOffset;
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
    /// Offset of WeatherNumber: WMO weather code = WeatherNumber - WmoCodeOffset.
    /// </summary>
    public const int WmoCodeOffset = 20000;

    /// <summary>
    /// Gets the appropriate weather icon resource ID.
    /// </summary>
    /// <param name="weatherNumber">WMO weather code plus <see cref="WmoCodeOffset"/>.</param>
    /// <param name="isDay">Whether it's daytime.</param>
    /// <param name="monochrome">Use monochrome icons.</param>
    public static int GetWeatherIconResource(int weatherNumber, bool isDay = true, bool monochrome = false)
    {
        int wmo = weatherNumber - WmoCodeOffset;
        return monochrome
            ? GetWmoMonochromeIconResource(wmo, isDay)
            : GetWmoColorIconResource(wmo, isDay);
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
