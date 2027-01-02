using Microsoft.Maui.Networking;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher21;

/// <summary>
/// Loads public holidays for a given country and year from the free Nager.Date API.
/// Results are cached in memory per (countryCode, year) to avoid redundant network calls.
/// No API key required – fully F-Droid compatible.
/// </summary>
public static class PublicHolidayService
{
    private const string BaseUrl = "https://date.nager.at/api/v3/PublicHolidays";
    private const string SourceCalendarName = "Public Holidays";

    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    // Cache: key = "DE-2025", value = list of holidays
    private static readonly Dictionary<string, List<CalendarEvent>> _cache = [];
    private static readonly object _cacheLock = new();

    /// <summary>
    /// Returns public holidays as <see cref="CalendarEvent"/> objects for the years
    /// that overlap with <paramref name="from"/> to <paramref name="to"/>.
    /// Returns an empty list if offline, country is unknown, or the API fails.
    /// </summary>
    public static async Task<List<CalendarEvent>> GetHolidaysAsync(
        string countryCode,
        DateTime from,
        DateTime to)
    {
        if (string.IsNullOrWhiteSpace(countryCode))
            return [];

        if (Connectivity.NetworkAccess != NetworkAccess.Internet)
            return GetCachedRange(countryCode, from, to);

        var years = Enumerable.Range(from.Year, to.Year - from.Year + 1).ToList();
        var fetchTasks = years
            .Where(y => !IsCached(countryCode, y))
            .Select(y => FetchAndCacheAsync(countryCode, y));

        await Task.WhenAll(fetchTasks).ConfigureAwait(false);

        return GetCachedRange(countryCode, from, to);
    }

    // ── Cache helpers ────────────────────────────────────────────────────

    private static bool IsCached(string countryCode, int year)
    {
        lock (_cacheLock)
            return _cache.ContainsKey(CacheKey(countryCode, year));
    }

    private static List<CalendarEvent> GetCachedRange(string countryCode, DateTime from, DateTime to)
    {
        var result = new List<CalendarEvent>();
        var years = Enumerable.Range(from.Year, to.Year - from.Year + 1);

        lock (_cacheLock)
        {
            foreach (var year in years)
            {
                var key = CacheKey(countryCode, year);
                if (!_cache.TryGetValue(key, out var holidays)) continue;

                result.AddRange(holidays.Where(h =>
                    h.EventStartDate.Date >= from.Date &&
                    h.EventStartDate.Date <= to.Date));
            }
        }

        return result;
    }

    private static string CacheKey(string countryCode, int year) =>
        $"{countryCode.ToUpperInvariant()}-{year}";

    // ── Network fetch ────────────────────────────────────────────────────

    private static async Task FetchAndCacheAsync(string countryCode, int year)
    {
        try
        {
            var url = $"{BaseUrl}/{year}/{countryCode.ToUpperInvariant()}";
            using var response = await _httpClient.GetAsync(url).ConfigureAwait(false);

            // Unknown country: definitive, so cache the empty result
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent)
            {
                StoreInCache(countryCode, year, []);
                return;
            }

            // Temporary errors are not cached, so the next Init tries again
            if (!response.IsSuccessStatusCode)
                return;

            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var dtos = JsonSerializer.Deserialize<List<NagerHolidayDto>>(json);

            var regionalLabel = Android.App.Application.Context.Resources?.GetString(Resource.String.HolidayRegional)
                ?? "regional holiday";

            var events = dtos?
                .Select((dto, index) => ToCalendarEvent(dto, index, regionalLabel))
                .Where(e => e is not null)
                .Cast<CalendarEvent>()
                .ToList() ?? [];

            StoreInCache(countryCode, year, events);
        }
        catch (Exception exSwallowed)
        {
            global::Launcher21.AppLog.Swallowed(exSwallowed);
        }
    }

    private static void StoreInCache(string countryCode, int year, List<CalendarEvent> events)
    {
        lock (_cacheLock)
            _cache[CacheKey(countryCode, year)] = events;
    }

    private static CalendarEvent? ToCalendarEvent(NagerHolidayDto dto, int index, string regionalLabel)
    {
        if (!DateTime.TryParse(dto.Date, out var date))
            return null;

        var title = dto.LocalName ?? dto.Name ?? string.Empty;
        if (!dto.Global)
            title = $"{title} ({regionalLabel})";

        return new CalendarEvent(
            id: index,
            calendarEventID: $"holiday-{dto.CountryCode}-{dto.Date}",
            sourceCalendar: SourceCalendarName,
            eventStartDate: date.Date,
            eventEndDate: date.Date.AddHours(23).AddMinutes(59),
            eventTitle: title,
            eventLocation: string.Empty,
            eventDescription: dto.Name ?? string.Empty,
            eventAllDay: true);
    }

    // ── DTO + JSON source-gen context ────────────────────────────────────

    internal sealed class NagerHolidayDto
    {
        [JsonPropertyName("date")]        public string? Date        { get; init; }
        [JsonPropertyName("localName")]   public string? LocalName   { get; init; }
        [JsonPropertyName("name")]        public string? Name        { get; init; }
        [JsonPropertyName("countryCode")] public string? CountryCode { get; init; }
        [JsonPropertyName("global")]      public bool    Global      { get; init; } = true;
    }
}
