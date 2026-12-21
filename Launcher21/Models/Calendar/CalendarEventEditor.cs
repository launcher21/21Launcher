using Android.Content;
using Android.Provider;

namespace Launcher21
{
    /// <summary>
    /// Editable snapshot of an event stored in the Android calendar provider.
    /// For all-day events <see cref="Start"/>/<see cref="End"/> are inclusive calendar days.
    /// </summary>
    internal sealed class CalendarEventDetails
    {
        public long EventId { get; set; }
        public long CalendarId { get; set; }
        public long OriginalCalendarId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Location { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public bool AllDay { get; set; }
        public bool IsRecurring { get; set; }
        public string RRule { get; set; } = string.Empty;
        public bool IsEditable { get; set; } = true;
    }

    internal sealed record CalendarInfo(long Id, string Name, bool IsPrimary)
    {
        public override string ToString() => Name;
    }

    /// <summary>
    /// Reads, writes and deletes events directly via <see cref="CalendarContract"/>.
    /// </summary>
    internal static class CalendarEventEditor
    {
        private const int MinWriteAccessLevel = 500; // CalendarAccessLevel.Contributor
        private const string LocalAccountName = "Launcher21";

        public static CalendarEventDetails? Load(string calendarEventId)
        {
            try
            {
                if (!long.TryParse(calendarEventId, out var eventId)) return null;

                var cr = Android.App.Application.Context.ContentResolver;
                var baseUri = CalendarContract.Events.ContentUri;
                if (cr is null || baseUri is null) return null;

                var uri = ContentUris.WithAppendedId(baseUri, eventId);
                string[] projection =
                [
                    "calendar_id", "title", "eventLocation", "description",
                    "dtstart", "dtend", "allDay", "rrule", "calendar_access_level", "duration", "deleted"
                ];

                using var cursor = cr.Query(uri, projection, null, null, null);
                if (cursor is null || !cursor.MoveToFirst() || cursor.GetString(10) == "1") return null;

                long dtStart = cursor.GetLong(4);
                long dtEnd = cursor.GetLong(5);
                bool allDay = cursor.GetInt(6) == 1;
                bool isRecurring = !string.IsNullOrEmpty(cursor.GetString(7));
                if (isRecurring && TryParseDuration(cursor.GetString(9), out var durationMs))
                    dtEnd = dtStart + durationMs;
                if (dtEnd <= dtStart) dtEnd = dtStart + (allDay ? 86_400_000 : 3_600_000);

                var details = new CalendarEventDetails
                {
                    EventId = eventId,
                    CalendarId = cursor.GetLong(0),
                    OriginalCalendarId = cursor.GetLong(0),
                    Title = cursor.GetString(1) ?? string.Empty,
                    Location = cursor.GetString(2) ?? string.Empty,
                    Description = cursor.GetString(3) ?? string.Empty,
                    AllDay = allDay,
                    IsRecurring = isRecurring,
                    RRule = cursor.GetString(7) ?? string.Empty,
                    IsEditable = cursor.GetInt(8) >= MinWriteAccessLevel
                };

                if (allDay)
                {
                    details.Start = DateTimeOffset.FromUnixTimeMilliseconds(dtStart).UtcDateTime.Date;
                    var end = DateTimeOffset.FromUnixTimeMilliseconds(dtEnd).UtcDateTime.Date.AddDays(-1);
                    details.End = end < details.Start ? details.Start : end;
                }
                else
                {
                    details.Start = DateTimeOffset.FromUnixTimeMilliseconds(dtStart).LocalDateTime;
                    details.End = DateTimeOffset.FromUnixTimeMilliseconds(dtEnd).LocalDateTime;
                }

                return details;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return null;
        }

        /// <summary>
        /// Inserts (EventId == 0) or updates the event. Returns <c>true</c> on success.
        /// </summary>
        public static bool Save(CalendarEventDetails details)
        {
            try
            {
                var cr = Android.App.Application.Context.ContentResolver;
                var eventsUri = CalendarContract.Events.ContentUri;
                if (cr is null || eventsUri is null) return false;

                var values = new ContentValues();
                values.Put("title", details.Title);
                values.Put("eventLocation", details.Location);
                values.Put("description", details.Description);

                if (details.AllDay)
                {
                    var startUtc = DateTime.SpecifyKind(details.Start.Date, DateTimeKind.Utc);
                    var endUtc = DateTime.SpecifyKind(details.End.Date.AddDays(1), DateTimeKind.Utc);
                    values.Put("dtstart", ToUnixMs(startUtc));
                    values.Put("dtend", ToUnixMs(endUtc));
                    values.Put("allDay", 1);
                    values.Put("eventTimezone", "UTC");
                }
                else
                {
                    var start = DateTime.SpecifyKind(details.Start, DateTimeKind.Local);
                    var end = DateTime.SpecifyKind(details.End, DateTimeKind.Local);
                    values.Put("dtstart", ToUnixMs(start));
                    values.Put("dtend", ToUnixMs(end));
                    values.Put("allDay", 0);
                    values.Put("eventTimezone", TimeZoneInfo.Local.Id);
                }

                details.IsRecurring = !string.IsNullOrEmpty(details.RRule);
                if (details.IsRecurring)
                {
                    // Recurring events must use DURATION instead of DTEND.
                    values.Put("rrule", details.RRule);
                    long startMs = values.GetAsLong("dtstart");
                    long endMs = values.GetAsLong("dtend");
                    values.Remove("dtend");
                    values.PutNull("dtend");
                    values.Put("duration", $"P{Math.Max(0, (endMs - startMs) / 1000)}S");
                }
                else if (details.EventId > 0)
                {
                    values.PutNull("rrule");
                    values.PutNull("duration");
                }

                if (details.EventId > 0 && (details.CalendarId <= 0 || details.CalendarId == details.OriginalCalendarId))
                {
                    var uri = ContentUris.WithAppendedId(eventsUri, details.EventId);
                    return cr.Update(uri, values, null, null) > 0;
                }

                if (details.EventId > 0)
                {
                    // The provider does not allow changing calendar_id: copy the event into the new calendar and delete the old one.
                    values.Put("calendar_id", details.CalendarId);
                    var newUri = cr.Insert(eventsUri, values);
                    if (newUri is null) return false;

                    long newEventId = ContentUris.ParseId(newUri);
                    CopyReminders(cr, details.EventId, newEventId);
                    if (!Delete(details.EventId))
                    {
                        Delete(newEventId);
                        return false;
                    }
                    details.EventId = newEventId;
                    details.OriginalCalendarId = details.CalendarId;
                    return true;
                }

                long calendarId = details.CalendarId > 0 ? details.CalendarId : FindWritableCalendarId();
                if (calendarId <= 0) return false;

                values.Put("calendar_id", calendarId);
                return cr.Insert(eventsUri, values) is not null;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return false;
        }

        private static void CopyReminders(ContentResolver cr, long fromEventId, long toEventId)
        {
            try
            {
                var remindersUri = CalendarContract.Reminders.ContentUri;
                if (remindersUri is null || toEventId <= 0) return;

                using var cursor = cr.Query(remindersUri, ["minutes", "method"], "event_id = ?", [fromEventId.ToString()], null);
                if (cursor is null) return;

                while (cursor.MoveToNext())
                {
                    var reminder = new ContentValues();
                    reminder.Put("event_id", toEventId);
                    reminder.Put("minutes", cursor.GetInt(0));
                    reminder.Put("method", cursor.GetInt(1));
                    cr.Insert(remindersUri, reminder);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static bool Delete(long eventId)
        {
            try
            {
                var cr = Android.App.Application.Context.ContentResolver;
                var eventsUri = CalendarContract.Events.ContentUri;
                if (cr is null || eventsUri is null || eventId <= 0) return false;

                var uri = ContentUris.WithAppendedId(eventsUri, eventId);
                return cr.Delete(uri, null, null) > 0;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return false;
        }

        /// <summary>
        /// Creates a device-local calendar (no account required). Returns <c>true</c> on success.
        /// </summary>
        public static bool CreateLocalCalendar()
        {
            try
            {
                var cr = Android.App.Application.Context.ContentResolver;
                var baseUri = CalendarContract.Calendars.ContentUri;
                if (cr is null || baseUri is null) return false;

                var uri = baseUri.BuildUpon()?
                    .AppendQueryParameter("caller_is_syncadapter", "true")?
                    .AppendQueryParameter("account_name", LocalAccountName)?
                    .AppendQueryParameter("account_type", "LOCAL")?
                    .Build();
                if (uri is null) return false;

                var values = new ContentValues();
                values.Put("account_name", LocalAccountName);
                values.Put("account_type", "LOCAL");
                values.Put("name", LocalAccountName);
                values.Put("calendar_displayName", LocalAccountName);
                values.Put("calendar_color", unchecked((int)0xFF3F51B5));
                values.Put("calendar_access_level", 700); // CalendarAccessLevel.Owner
                values.Put("ownerAccount", LocalAccountName);
                values.Put("visible", 1);
                values.Put("sync_events", 1);
                values.Put("calendar_timezone", TimeZoneInfo.Local.Id);

                return cr.Insert(uri, values) is not null;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return false;
        }

        /// <summary>
        /// Returns the id of a writable, visible calendar (primary one preferred) or 0.
        /// </summary>
        private static long FindWritableCalendarId()
        {
            var calendars = GetWritableCalendars();
            return (calendars.FirstOrDefault(c => c.IsPrimary) ?? calendars.FirstOrDefault())?.Id ?? 0;
        }

        /// <summary>
        /// Returns all visible calendars the user may write to (primary calendars first).
        /// </summary>
        public static List<CalendarInfo> GetWritableCalendars()
        {
            var result = new List<CalendarInfo>();

            try
            {
                var cr = Android.App.Application.Context.ContentResolver;
                var uri = CalendarContract.Calendars.ContentUri;
                if (cr is null || uri is null) return result;

                string[] projection =
                    ["_id", "calendar_access_level", "visible", "isPrimary", "calendar_displayName", "account_name"];
                using var cursor = cr.Query(uri, projection, null, null, null);
                if (cursor is null) return result;

                while (cursor.MoveToNext())
                {
                    if (cursor.GetInt(1) < MinWriteAccessLevel || cursor.GetInt(2) != 1) continue;

                    string name = cursor.GetString(4) ?? string.Empty;
                    string account = cursor.GetString(5) ?? string.Empty;
                    if (account.Length > 0 && !string.Equals(account, name, StringComparison.OrdinalIgnoreCase))
                        name = name.Length > 0 ? $"{name} ({account})" : account;

                    result.Add(new CalendarInfo(cursor.GetLong(0), name, cursor.GetInt(3) == 1));
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return [.. result.OrderByDescending(c => c.IsPrimary)];
        }

        /// <summary>
        /// Parses an RFC 2445 duration (e.g. "P1D", "PT1H30M", "P3600S", "P1W").
        /// </summary>
        private static bool TryParseDuration(string? value, out long milliseconds)
        {
            milliseconds = 0;
            if (string.IsNullOrWhiteSpace(value)) return false;

            var s = value.Trim().ToUpperInvariant();
            int sign = 1;
            if (s.StartsWith('-')) { sign = -1; s = s[1..]; }
            else if (s.StartsWith('+')) s = s[1..];
            if (!s.StartsWith('P')) return false;

            long seconds = 0, number = 0;
            bool hasNumber = false;
            foreach (var c in s[1..])
            {
                if (char.IsDigit(c)) { number = number * 10 + (c - '0'); hasNumber = true; continue; }
                if (c == 'T') continue;
                if (!hasNumber) return false;
                seconds += c switch
                {
                    'W' => number * 604_800,
                    'D' => number * 86_400,
                    'H' => number * 3_600,
                    'M' => number * 60,
                    'S' => number,
                    _ => 0
                };
                number = 0;
                hasNumber = false;
            }

            milliseconds = sign * seconds * 1000;
            return seconds > 0;
        }

        private static long ToUnixMs(DateTime dt) =>
            (long)(dt.ToUniversalTime() - DateTime.UnixEpoch).TotalMilliseconds;
    }
}
