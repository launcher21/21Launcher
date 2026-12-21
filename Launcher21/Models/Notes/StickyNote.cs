namespace Launcher21.Models.Notes
{
    /// <summary>
    /// Available sticker colors for a <see cref="StickyNote"/>.
    /// The order defines the order shown in the editor. <see cref="Yellow"/> is the default.
    /// </summary>
    public enum StickyNoteColor
    {
        Yellow = 0,
        Green = 1,
        Blue = 2,
        Pink = 3,
        Orange = 4,
        Purple = 5,
        Red = 6,
        Teal = 7,
        Gray = 8,
        Brown = 9
    }

    /// <summary>
    /// Flags describing on which weekdays a <see cref="StickyNote"/> should be visible.
    /// Combine multiple values to allow more than one weekday. <see cref="All"/> (the
    /// default) means the note is shown on every day.
    /// </summary>
    [Flags]
    public enum StickyNoteWeekDays
    {
        None = 0,
        Monday = 1 << 0,
        Tuesday = 1 << 1,
        Wednesday = 1 << 2,
        Thursday = 1 << 3,
        Friday = 1 << 4,
        Saturday = 1 << 5,
        Sunday = 1 << 6,
        All = Monday | Tuesday | Wednesday | Thursday | Friday | Saturday | Sunday
    }

    /// <summary>
    /// A single persistent sticky note shown as a tile in the Info "Notes" tab.
    /// </summary>
    public sealed class StickyNote
    {
        /// <summary>Stable unique identifier used to find the note for edit/delete.</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>Date from which the note is shown. Defaults to today.</summary>
        public DateTime ShowFrom { get; set; } = DateTime.Now.Date;

        /// <summary>
        /// Last date (inclusive) the note is shown. <c>null</c> means "show until deleted".
        /// Once this date has passed the note is permanently removed.
        /// </summary>
        public DateTime? ShowUntil { get; set; }

        /// <summary>
        /// Weekdays on which the note is shown (in addition to the <see cref="ShowFrom"/>/
        /// <see cref="ShowUntil"/> range). Defaults to <see cref="StickyNoteWeekDays.All"/>.
        /// </summary>
        public StickyNoteWeekDays WeekDays { get; set; } = StickyNoteWeekDays.All;

        /// <summary>Optional subject/title (not required).</summary>
        public string Subject { get; set; } = string.Empty;

        /// <summary>Note body text.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>True if the note is a handwritten drawing (stored as PNG) instead of text.</summary>
        public bool HasDrawing { get; set; }

        /// <summary>Sticker color. Defaults to <see cref="StickyNoteColor.Yellow"/>.</summary>
        public StickyNoteColor Color { get; set; } = StickyNoteColor.Yellow;

        /// <summary>
        /// Manual sort order for drag &amp; drop. Lower values are shown first.
        /// Notes with the same order fall back to <see cref="Created"/>.
        /// </summary>
        public int Order { get; set; }

        /// <summary>
        /// Pinned notes are shown first and keep the Home slideshow fixed on the notes page
        /// until the pin is removed (e.g. message board between residents).
        /// </summary>
        public bool IsPinned { get; set; }

        /// <summary>Creation timestamp, used for stable sorting.</summary>
        public DateTime Created { get; set; } = DateTime.Now;
    }
}
