using Android.Accounts;
using Android.Content;
using Android.Provider;
using Microsoft.Maui.Networking;

namespace Launcher21
{
    public sealed class CalendarEvent(
        int id, 
        string calendarEventID, 
        string sourceCalendar, 
        DateTime eventStartDate, 
        DateTime eventEndDate, 
        string eventTitle, 
        string eventLocation, 
        string eventDescription, 
        bool eventAllDay)
    {
        public int EventID { get; set; } = id;
        public string CalendarEventID { get; } = calendarEventID;
        public string SourceCalendar { get; set; } = sourceCalendar;
        public DateTime EventStartDate { get; set; } = eventStartDate;
        public DateTime EventEndDate { get; set; } = eventEndDate;
        public string EventTitle { get; set; } = eventTitle;
        public string EventLocation { get; set; } = eventLocation;
        public string EventDescription { get; set; } = eventDescription;
        public bool EventAllDay { get; set; } = eventAllDay;
    }

    public static class DataPoolCalendarEvents
    {
        private const int UpdateIntervalMinMinutes = 30;  // ? FIX: 1h ? 30min (in minutes for precision)
        private const int UpdateIntervalMaxSeconds = 2;
        private const int PoolID = 32;

        public static event EventHandler<DataPoolInitEventArgs>? InitFinished;
        
        // ? Thread-Safe Properties mit backing fields
        private static DateTime _updateLastTime = DateTime.MinValue;
        private static bool _isInitialized;
        
        public static DateTime UpdateLastTime
        {
            get { lock (_lockObject) { return _updateLastTime; } }
            private set { lock (_lockObject) { _updateLastTime = value; } }
        }
        
        public static bool IsInitialized
        {
            get { lock (_lockObject) { return _isInitialized; } }
            private set { lock (_lockObject) { _isInitialized = value; } }
        }
        
        private static List<CalendarEvent> _calendarEvents = [];
        private static readonly SemaphoreSlim _initSemaphore = new(1, 1);
        private static DateTime _updateLastTry = DateTime.MinValue;
        private static bool _isDataChanged;
        private static int _monthPast;
        private static int _monthFuture;
        private static readonly object _lockObject = new();
        private static readonly Android.OS.Handler _mainHandler = new(Android.OS.Looper.MainLooper!);

        public static async Task Init(bool forceInit = false, int monthToPast = 3, int monthToFuture = 12)
        {
            // ? Thread-Safe: Check if month range has changed
            lock (_lockObject)
            {
                if (_monthPast != monthToPast || _monthFuture != monthToFuture)
                {
                    forceInit = true;
                    _monthPast = monthToPast;
                    _monthFuture = monthToFuture;
                }
            }

            if (!await _initSemaphore.WaitAsync(0))
            {
                // Already initializing - trigger event with current state
                TriggerInitFinishedEvent();
                return;
            }

            try
            {
                if (ShouldUpdate(forceInit))
                {
                    // ? Thread-Safe: Set _updateLastTry
                    lock (_lockObject)
                    {
                        _updateLastTry = DateTime.Now;
                    }
                    
                    await LoadEvents().ConfigureAwait(false);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                TriggerInitFinishedEvent();
                _initSemaphore.Release();
            }
        }

        private static bool ShouldUpdate(bool forceInit)
        {
            // Without calendar permission we load public holidays (internet optional – cache works offline).
            // With calendar permission we need internet to sync, but local ContentResolver always works.
            bool hasCalendarPermission = PermissionCheck.PermissionManager.HasCalendarPermission();
            if (hasCalendarPermission && Connectivity.NetworkAccess != NetworkAccess.Internet)
                return false;

            // ? Thread-Safe: Read state variables under lock
            bool isInitialized;
            DateTime updateLastTry;
            DateTime updateLastTime;
            lock (_lockObject)
            {
                isInitialized = _isInitialized;
                updateLastTry = _updateLastTry;
                updateLastTime = _updateLastTime;
            }

            // FIX: Use _updateLastTry for cooldown ("when did we last check?"),
            // not _updateLastTime ("when did data last change?").
            var minutesSinceLastTry = (DateTime.Now - updateLastTry).TotalMinutes;

            if (isInitialized && !forceInit && minutesSinceLastTry < UpdateIntervalMinMinutes)
                return false;

            return !isInitialized || updateLastTry.AddSeconds(UpdateIntervalMaxSeconds) < DateTime.Now;
        }

        private static void TriggerInitFinishedEvent()
        {
            try
            {
                bool initResult;
                bool dataChanged;
                DateTime lastUpdate;
                
                // ? Thread-Safe: Read all state under ONE lock
                lock (_lockObject)
                {
                    _isInitialized = _calendarEvents.Count > 0;
                    initResult = _isInitialized;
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
                            new DataPoolInitEventArgs(PoolID, "calendar", initResult, dataChanged, lastUpdate));
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void Dispose()
        {
            bool acquired = false;
            try
            {
                acquired = _initSemaphore.Wait(TimeSpan.FromSeconds(5));

                lock (_lockObject)
                {
                    _calendarEvents.Clear();
                    _isInitialized = false;
                    _updateLastTime = DateTime.MinValue;
                    _updateLastTry = DateTime.MinValue;
                    _isDataChanged = false;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                if (acquired)
                    _initSemaphore.Release();
            }
        }

        private static async Task LoadEvents()
        {
            try
            {
                var now = DateTime.Now;
                int monthPast, monthFuture;

                // ? Thread-Safe: Read month range under lock
                lock (_lockObject)
                {
                    monthPast = _monthPast;
                    monthFuture = _monthFuture;
                }

                var (eventsFrom, eventsTo) = GetDateRange(now, monthPast, monthFuture);

                List<CalendarEvent> newEvents;

                if (PermissionCheck.PermissionManager.HasCalendarPermission())
                {
                    // Normal path: read device calendar
                    SyncCalendars();
                    newEvents = await LoadCalendarData(eventsFrom, eventsTo).ConfigureAwait(false);
                }
                else
                {
                    // Fallback: load public holidays from Nager.Date API
                    var country = CountryService.DetectFromLocale();

                    newEvents = await PublicHolidayService
                        .GetHolidaysAsync(country.Code, eventsFrom, eventsTo)
                        .ConfigureAwait(false);
                }

                if (newEvents.Count == 0)
                    return;

                // ⚠️ KRITISCH: Atomare List-Ersetzung unter EINEM Lock!
                lock (_lockObject)
                {
                    _isDataChanged = IsDataChanged(_calendarEvents, newEvents);

                    if (_isDataChanged)
                    {
                        // Atomare Ersetzung: Clear + AddRange statt Zuweisung
                        _calendarEvents.Clear();
                        _calendarEvents.AddRange(newEvents);
                        _updateLastTime = DateTime.Now;
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static (DateTime from, DateTime to) GetDateRange(DateTime now, int monthsPast, int monthsFuture)
        {
            var startMonth = now.AddMonths(-monthsPast);
            var endMonth = now.AddMonths(monthsFuture);
            
            var from = new DateTime(startMonth.Year, startMonth.Month, 1);
            var to = new DateTime(endMonth.Year, endMonth.Month, DateTime.DaysInMonth(endMonth.Year, endMonth.Month), 23, 59, 59);
            
            return (from, to);
        }

        private static bool IsDataChanged(List<CalendarEvent> oldList, List<CalendarEvent> newList)
        {
            if (oldList.Count != newList.Count) 
                return true;

            var oldSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(oldList);
            var newSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(newList);

            for (int i = 0; i < oldList.Count; i++)
            {
                if (oldSpan[i].EventStartDate != newSpan[i].EventStartDate || 
                    oldSpan[i].EventEndDate != newSpan[i].EventEndDate ||
                    oldSpan[i].EventAllDay != newSpan[i].EventAllDay ||
                    oldSpan[i].CalendarEventID != newSpan[i].CalendarEventID ||
                    oldSpan[i].SourceCalendar != newSpan[i].SourceCalendar ||
                    oldSpan[i].EventTitle != newSpan[i].EventTitle ||
                    oldSpan[i].EventLocation != newSpan[i].EventLocation ||
                    oldSpan[i].EventDescription != newSpan[i].EventDescription)
                {
                    return true;
                }
            }

            return false;
        }

        public static void SyncCalendars()
        {
            try
            {
                var accounts = AccountManager.Get(Android.App.Application.Context)?.GetAccounts();
                
                if (accounts is not { Length: > 0 })
                    return;

                var authority = CalendarContract.Calendars.ContentUri?.Authority;
                if (string.IsNullOrEmpty(authority))
                    return;

                var extras = new Android.OS.Bundle();
                extras.PutBoolean(ContentResolver.SyncExtrasManual, true);

                foreach (var account in accounts)
                {
                    ContentResolver.RequestSync(account, authority, extras);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private readonly record struct RawCalendarEvent(
            string ExternalID,
            string Name,
            DateTime Start,
            DateTime End,
            string? Location,
            string? Description,
            bool AllDay);

        /// <summary>
        /// Events deleted by the app stay in the provider (deleted = 1) until the next sync.
        /// </summary>
        private static HashSet<string> GetDeletedEventIds(Android.Content.ContentResolver cr)
        {
            var result = new HashSet<string>();
            try
            {
                var eventsUri = CalendarContract.Events.ContentUri;
                if (eventsUri is null) return result;

                using var cursor = cr.Query(eventsUri, ["_id"], "deleted = 1", null, null);
                while (cursor is not null && cursor.MoveToNext())
                {
                    result.Add(cursor.GetLong(0).ToString());
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return result;
        }

        private static async Task<List<CalendarEvent>> LoadCalendarData(DateTime fromDate, DateTime toDate)
        {
            var resultList = new List<CalendarEvent>();

            try
            {
                return await Task.Run(() =>
                {
                    var cr = Android.App.Application.Context.ContentResolver;
                    if (cr is null) return resultList;

                    long fromMs = ToUnixMs(fromDate);
                    long toMs = ToUnixMs(toDate);

                    // CalendarContract.Instances expands recurring events into individual occurrences
                    // and joins Events + Calendars tables — time range must be appended to the URI
                    var contentUri = CalendarContract.Instances.ContentUri;
                    if (contentUri is null)
                        return resultList;

                    var builder = contentUri.BuildUpon();
                    if (builder is null)
                        return resultList;

                    builder.AppendPath(fromMs.ToString());
                    builder.AppendPath(toMs.ToString());
                    var uri = builder.Build();
                    if (uri is null)
                        return resultList;

                    // Columns: "event_id"/"begin"/"end" are Instances-specific class constants;
                    // the rest come from the EventsColumns / CalendarColumns interfaces via the join
                    string[] projection = [
                        "event_id",           // CalendarContract.Instances.EVENT_ID
                        "begin",              // CalendarContract.Instances.BEGIN
                        "end",                // CalendarContract.Instances.END
                        "title",              // CalendarContract.Events.TITLE
                        "eventLocation",      // CalendarContract.Events.EVENT_LOCATION
                        "description",        // CalendarContract.Events.DESCRIPTION
                        "allDay",             // CalendarContract.Events.ALL_DAY
                        "calendar_displayName" // CalendarContract.Calendars.CALENDAR_DISPLAY_NAME
                    ];

                    var deletedIds = GetDeletedEventIds(cr);

                    using var cursor = cr.Query(uri, projection, null, null, "begin ASC");
                    if (cursor is null) return resultList;

                    while (cursor.MoveToNext())
                    {
                        string externalId = cursor.GetString(0) ?? string.Empty;
                        if (deletedIds.Contains(externalId)) continue;
                        long dtStart = cursor.GetLong(1);
                        long dtEnd = cursor.GetLong(2);
                        if (dtEnd == 0 || dtEnd < dtStart) dtEnd = dtStart + 3_600_000;
                        string title = cursor.GetString(3) ?? string.Empty;
                        string location = cursor.GetString(4) ?? string.Empty;
                        string description = cursor.GetString(5) ?? string.Empty;
                        bool allDay = cursor.GetInt(6) == 1;
                        string calName = cursor.GetString(7) ?? string.Empty;

                        DateTime start, end;
                        if (allDay)
                        {
                            start = DateTimeOffset.FromUnixTimeMilliseconds(dtStart).UtcDateTime.Date;
                            end = DateTimeOffset.FromUnixTimeMilliseconds(dtEnd).UtcDateTime.Date;
                        }
                        else
                        {
                            start = DateTimeOffset.FromUnixTimeMilliseconds(dtStart).LocalDateTime;
                            end = DateTimeOffset.FromUnixTimeMilliseconds(dtEnd).LocalDateTime;
                        }

                        var raw = new RawCalendarEvent(externalId, title, start, end, location, description, allDay);
                        var mainEvent = CreateCalendarEvent(resultList.Count, raw, calName);

                        if (IsMultiDayEvent(raw))
                        {
                            AddMultiDayEvents(resultList, raw, calName);
                            mainEvent.EventEndDate = mainEvent.EventStartDate.Date.AddHours(23).AddMinutes(59);
                        }

                        resultList.Add(mainEvent);
                    }

                    if (resultList.Count > 0)
                    {
                        resultList.Sort(CompareEvents);
                        RemoveDuplicatesInPlace(resultList);
                    }

                    return resultList;
                }).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return resultList;
            }
        }

        private static long ToUnixMs(DateTime dt) =>
            (long)(dt.ToUniversalTime() - DateTime.UnixEpoch).TotalMilliseconds;

        private static CalendarEvent CreateCalendarEvent(
            int id,
            RawCalendarEvent calEvent,
            string calendarName) => new(
                id,
                calEvent.ExternalID,
                calendarName,
                calEvent.Start,
                calEvent.End,
                calEvent.Name,
                calEvent.Location ?? string.Empty,
                calEvent.Description ?? string.Empty,
                calEvent.AllDay);

        private static bool IsMultiDayEvent(RawCalendarEvent calEvent) =>
            calEvent.End.Date > calEvent.Start.Date &&
            (calEvent.End.Date != calEvent.Start.Date.AddDays(1) || calEvent.End.Hour != 0 || calEvent.End.Minute != 0);

        private static void AddMultiDayEvents(
            List<CalendarEvent> resultList,
            RawCalendarEvent calEvent,
            string calendarName)
        {
            var totalDays = (int)(calEvent.End.Date - calEvent.Start.Date).TotalDays;
            var location = calEvent.Location ?? string.Empty;
            var description = calEvent.Description ?? string.Empty;

            for (int i = 1; i <= totalDays; i++)
            {
                var nextStartDate = calEvent.Start.Date.AddDays(i);

                if (!TryCalculateEventEnd(calEvent, nextStartDate, out var nextEndDate, out var isAllDay))
                    continue;

                resultList.Add(new CalendarEvent(
                    resultList.Count,
                    calEvent.ExternalID,
                    calendarName,
                    nextStartDate,
                    nextEndDate,
                    calEvent.Name,
                    location,
                    description,
                    isAllDay));
            }
        }

        private static bool TryCalculateEventEnd(
            RawCalendarEvent calEvent,
            DateTime nextStartDate,
            out DateTime endDate,
            out bool isAllDay)
        {
            if (nextStartDate < calEvent.End.Date)
            {
                endDate = nextStartDate.AddHours(23).AddMinutes(59);
                isAllDay = true;
                return true;
            }

            if (calEvent.End is { Hour: 0, Minute: 0 })
            {
                endDate = DateTime.MinValue;
                isAllDay = false;
                return false;
            }

            endDate = calEvent.End;
            isAllDay = calEvent.AllDay;
            return true;
        }

        private static int CompareEvents(CalendarEvent x, CalendarEvent y)
        {
            var result = x.EventStartDate.CompareTo(y.EventStartDate);
            if (result != 0) return result;

            result = x.EventEndDate.CompareTo(y.EventEndDate);
            if (result != 0) return result;

            result = x.EventAllDay.CompareTo(y.EventAllDay);
            if (result != 0) return result;

            return string.Compare(x.EventTitle, y.EventTitle, StringComparison.OrdinalIgnoreCase);
        }

        private static void RemoveDuplicatesInPlace(List<CalendarEvent> events)
        {
            var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(events);
            
            for (int i = events.Count - 1; i > 0; i--)
            {
                if (IsDuplicate(in span[i], in span[i - 1]))
                {
                    events.RemoveAt(i);
                }
            }
        }

        private static bool IsDuplicate(in CalendarEvent current, in CalendarEvent previous) =>
            current.EventStartDate == previous.EventStartDate &&
            current.EventEndDate == previous.EventEndDate &&
            current.EventTitle == previous.EventTitle &&
            current.EventLocation == previous.EventLocation &&
            current.EventDescription == previous.EventDescription &&
            current.EventAllDay == previous.EventAllDay;

        public static List<CalendarEvent> GetEvents()
        {
            lock (_lockObject)
            {
                return new List<CalendarEvent>(_calendarEvents);
            }
        }

        public static List<CalendarEvent> GetCalendarEventsForDate(DateTime forDate)
        {
            var checkDate = forDate.Date;
            var checkHour = forDate.Hour;

            lock (_lockObject)
            {
                if (_calendarEvents.Count == 0)
                    return [];

                return _calendarEvents
                    .Where(e => IsEventOnDate(e, checkDate, checkHour))
                    .OrderBy(e => e.EventStartDate)
                    .ThenBy(e => e.EventEndDate)
                    .ToList();
            }
        }

        private static bool IsEventOnDate(CalendarEvent e, DateTime checkDate, int checkHour)
        {
            var eventStart = e.EventStartDate.Date;
            var eventEnd = e.EventEndDate.Date;

            if (eventStart == checkDate && eventEnd == checkDate)
                return e.EventEndDate.Hour > checkHour || e.EventAllDay;

            // Multi-day event spanning or intersecting with checkDate
            return (eventStart <= checkDate && eventEnd >= checkDate) &&
                   (eventStart < checkDate || eventEnd > checkDate || e.EventEndDate.Hour > checkHour);
        }

        public static List<CalendarEvent> GetEventsForNext25h()
        {
            var now = DateTime.Now;
            var windowStart = now.Date.AddHours(now.Hour);
            var windowEnd = now.Date.AddDays(1).AddHours(23).AddMinutes(59);

            lock (_lockObject)
            {
                if (_calendarEvents.Count == 0)
                    return [];

                return _calendarEvents
                    .Where(e => IsEventInWindow(e, windowStart, windowEnd))
                    .OrderBy(e => e.EventStartDate)
                    .ThenBy(e => e.EventEndDate)
                    .ToList();
            }
        }

        private static bool IsEventInWindow(CalendarEvent e, DateTime windowStart, DateTime windowEnd) =>
            (e.EventStartDate >= windowStart && e.EventStartDate <= windowEnd) ||
            (e.EventStartDate < windowStart && IsEventActiveAt(e, windowStart));

        private static bool IsEventActiveAt(CalendarEvent e, DateTime checkTime)
        {
            var eventStart = e.EventStartDate.Date;
            var eventEnd = e.EventEndDate.Date;
            var checkDate = checkTime.Date;
            var checkHour = checkTime.Hour;

            if (eventStart == checkDate && eventEnd == checkDate)
                return e.EventEndDate.Hour >= checkHour || e.EventAllDay;

            // Multi-day event spanning or intersecting with checkTime
            return (eventStart <= checkDate && eventEnd >= checkDate) &&
                   (eventStart < checkDate || eventEnd > checkDate || e.EventEndDate.Hour >= checkHour);
        }

        public static int GetCalendarImage(int dayToSet) => dayToSet switch
        {
            >= 1 and <= 31 => Resource.Drawable.timecal01 + (dayToSet - 1),
            _ => Resource.Drawable.timecal01
        };
    }
}
