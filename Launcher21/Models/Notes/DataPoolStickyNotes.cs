using Newtonsoft.Json;

namespace Launcher21.Models.Notes
{
    /// <summary>
    /// Global (app-wide) persistent store for sticky notes.
    /// Notes are serialized to a single JSON string via <see cref="SimpleStorage"/>
    /// (MAUI Preferences), analogous to the device configuration storage.
    /// Notes whose <see cref="StickyNote.ShowUntil"/> date has passed are permanently
    /// removed on load.
    /// </summary>
    public static class DataPoolStickyNotes
    {
        private const string StorageGroup = "StickyNotes";
        private const string KeyNotes = "NotesJson";

        private static readonly object _lock = new();
        private static readonly SimpleStorage _storage = new(StorageGroup);

        /// <summary>Raised (on an arbitrary thread) whenever the note collection changes.</summary>
        public static event EventHandler? NotesChanged;

        /// <summary>
        /// When set to a future point in time, <see cref="GetVisibleNotes"/> temporarily ignores
        /// the <see cref="StickyNote.ShowFrom"/> and <see cref="StickyNote.WeekDays"/> filters so
        /// notes that are otherwise hidden can be reviewed/edited. This is purely in-memory and is
        /// therefore automatically reset on app restart.
        /// </summary>
        private static DateTime? _temporaryShowAllUntilUtc;
        private static Android.OS.Handler? _temporaryShowAllHandler;
        private static Action? _temporaryShowAllExpireAction;

        /// <summary>Enables the temporary "show all notes" override for the given duration.</summary>
        public static void EnableTemporaryShowAll(TimeSpan duration)
        {
            _temporaryShowAllUntilUtc = DateTime.UtcNow.Add(duration);

            _temporaryShowAllHandler ??= new Android.OS.Handler(Android.OS.Looper.MainLooper!);
            if (_temporaryShowAllExpireAction is not null)
            {
                _temporaryShowAllHandler.RemoveCallbacks(_temporaryShowAllExpireAction);
            }
            _temporaryShowAllExpireAction = () => NotesChanged?.Invoke(null, EventArgs.Empty);
            _temporaryShowAllHandler.PostDelayed(_temporaryShowAllExpireAction, (long)duration.TotalMilliseconds);

            NotesChanged?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>Returns whether the temporary "show all notes" override is currently active.</summary>
        public static bool IsTemporaryShowAllActive => _temporaryShowAllUntilUtc is { } until && until > DateTime.UtcNow;

        /// <summary>
        /// Returns the remaining time of the temporary "show all notes" override, or
        /// <see cref="TimeSpan.Zero"/> if it is not active.
        /// </summary>
        public static TimeSpan GetTemporaryShowAllRemaining()
        {
            if (_temporaryShowAllUntilUtc is not { } until) return TimeSpan.Zero;
            var remaining = until - DateTime.UtcNow;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        private static List<StickyNote> LoadRaw()
        {
            try
            {
                var json = _storage.Get(KeyNotes, string.Empty);
                if (string.IsNullOrWhiteSpace(json)) return [];

                var options = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore };
                return JsonConvert.DeserializeObject<List<StickyNote>>(json, options) ?? [];
            }
            catch (Exception)
            {
                return [];
            }
        }

        private static void SaveRaw(List<StickyNote> notes)
        {
            try
            {
                var json = JsonConvert.SerializeObject(notes);
                _storage.Put(KeyNotes, json);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Removes notes whose display period has fully expired and persists the result.
        /// Returns the remaining notes. Must be called inside <see cref="_lock"/>.
        /// </summary>
        private static List<StickyNote> PurgeExpired(List<StickyNote> notes)
        {
            var today = DateTime.Now.Date;
            int before = notes.Count;
            var remaining = notes.Where(n => n.ShowUntil is null || n.ShowUntil.Value.Date >= today).ToList();

            if (remaining.Count != before)
            {
                SaveRaw(remaining);
            }

            return remaining;
        }

        /// <summary>
        /// Returns all stored notes (expired ones removed), newest first.
        /// </summary>
        public static List<StickyNote> GetAllNotes()
        {
            lock (_lock)
            {
                var notes = PurgeExpired(LoadRaw());
                return notes.OrderBy(n => n.Order).ThenByDescending(n => n.Created).ToList();
            }
        }

        /// <summary>True if at least one currently visible note is pinned.</summary>
        public static bool HasPinnedVisibleNote() => GetVisibleNotes().Any(n => n.IsPinned);

        /// <summary>
        /// Returns the notes that should currently be visible: expired notes are removed,
        /// notes with a future <see cref="StickyNote.ShowFrom"/> date are hidden, and notes
        /// restricted to specific weekdays are hidden on non-matching days.
        /// </summary>
        public static List<StickyNote> GetVisibleNotes()
        {
            var today = DateTime.Now.Date;
            var todayFlag = ToWeekDayFlag(today.DayOfWeek);
            lock (_lock)
            {
                var notes = PurgeExpired(LoadRaw());

                if (IsTemporaryShowAllActive)
                {
                    return notes
                        .OrderByDescending(n => n.IsPinned)
                        .ThenBy(n => n.Order)
                        .ThenByDescending(n => n.Created)
                        .ToList();
                }

                return notes
                    .Where(n => n.ShowFrom.Date <= today)
                    .Where(n => n.WeekDays == StickyNoteWeekDays.None || (n.WeekDays & todayFlag) != 0)
                    .OrderByDescending(n => n.IsPinned)
                    .ThenBy(n => n.Order)
                    .ThenByDescending(n => n.Created)
                    .ToList();
            }
        }

        /// <summary>Maps a <see cref="DayOfWeek"/> to the corresponding <see cref="StickyNoteWeekDays"/> flag.</summary>
        private static StickyNoteWeekDays ToWeekDayFlag(DayOfWeek day) => day switch
        {
            DayOfWeek.Monday => StickyNoteWeekDays.Monday,
            DayOfWeek.Tuesday => StickyNoteWeekDays.Tuesday,
            DayOfWeek.Wednesday => StickyNoteWeekDays.Wednesday,
            DayOfWeek.Thursday => StickyNoteWeekDays.Thursday,
            DayOfWeek.Friday => StickyNoteWeekDays.Friday,
            DayOfWeek.Saturday => StickyNoteWeekDays.Saturday,
            _ => StickyNoteWeekDays.Sunday
        };

        /// <summary>Adds a new note or updates an existing one (matched by <see cref="StickyNote.Id"/>).</summary>
        public static void AddOrUpdate(StickyNote note)
        {
            if (note is null) return;

            lock (_lock)
            {
                var notes = LoadRaw();
                var index = notes.FindIndex(n => n.Id == note.Id);
                if (index >= 0)
                {
                    notes[index] = note;
                }
                else
                {
                    notes.Add(note);
                }
                SaveRaw(notes);
            }

            NotesChanged?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>Permanently deletes the note with the given id.</summary>
        public static void Delete(string id)
        {
            if (string.IsNullOrEmpty(id)) return;

            lock (_lock)
            {
                var notes = LoadRaw();
                int removed = notes.RemoveAll(n => n.Id == id);
                if (removed == 0) return;
                SaveRaw(notes);
                StickyNoteDrawing.Delete(id);
            }

            NotifyChangedInternal();
        }

        /// <summary>
        /// Persists a new manual ordering. The supplied ids are stored with an
        /// increasing <see cref="StickyNote.Order"/> matching their position in the list.
        /// Does not raise <see cref="NotesChanged"/> (the list is already up to date on screen).
        /// </summary>
        public static void SaveOrder(IReadOnlyList<string> orderedIds)
        {
            if (orderedIds is null || orderedIds.Count == 0) return;

            lock (_lock)
            {
                var notes = LoadRaw();
                for (int i = 0; i < orderedIds.Count; i++)
                {
                    var note = notes.Find(n => n.Id == orderedIds[i]);
                    if (note is not null)
                    {
                        note.Order = i;
                    }
                }
                SaveRaw(notes);
            }
        }

        private static void NotifyChangedInternal()
        {
            NotesChanged?.Invoke(null, EventArgs.Empty);
        }
    }
}
