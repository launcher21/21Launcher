using Android.Views;
using Android.Widget;
using AndroidX.CardView.Widget;
using AndroidX.RecyclerView.Widget;

namespace Launcher21.Models.Notes
{
    /// <summary>
    /// RecyclerView adapter rendering <see cref="StickyNote"/> items as colored
    /// sticky-note tiles. Tapping a tile raises <see cref="NoteClicked"/>.
    /// Supports drag &amp; drop reordering via <see cref="ItemTouchHelperAdapter"/>.
    /// </summary>
    public sealed class StickyNotesAdapter : RecyclerView.Adapter, ItemTouchHelperAdapter
    {
        private readonly List<StickyNote> _notes = [];
        private Android.Graphics.Typeface? _handwritingTypeface;

        /// <summary>
        /// Optional fixed height (px) applied to each tile based on the optimal card size.
        /// A value &lt;= 0 keeps the intrinsic (wrap_content) height.
        /// </summary>
        public int ItemHeight { get; set; }

        private int _footerInset;
        private int _columnCount = 1;

        /// <summary>Keeps the footer of the right column free for an overlaying button.</summary>
        public void SetFooterInset(int insetPx, int columnCount)
        {
            columnCount = Math.Max(1, columnCount);
            if (insetPx == _footerInset && columnCount == _columnCount) return;

            _footerInset = insetPx;
            _columnCount = columnCount;
            NotifyDataSetChanged();
        }

        /// <summary>Raised with the clicked note (for editing).</summary>
        public event EventHandler<StickyNote>? NoteClicked;

        /// <summary>Raised with the note whose delete button was tapped.</summary>
        public event EventHandler<StickyNote>? NoteDeleteClicked;

        /// <summary>Raised with the pinned note whose pin button was tapped (to unpin it).</summary>
        public event EventHandler<StickyNote>? NoteUnpinClicked;

        /// <summary>Raised after a drag &amp; drop reorder finished, with the new id order.</summary>
        public event EventHandler<IReadOnlyList<string>>? NotesReordered;

        public override int ItemCount => _notes.Count;

        public void SetNotes(IEnumerable<StickyNote> notes)
        {
            _notes.Clear();
            _notes.AddRange(notes);
            NotifyDataSetChanged();
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var view = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.InfoNotesCard, parent, false)!;
            return new NoteViewHolder(view);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not NoteViewHolder vh || position < 0 || position >= _notes.Count) return;

            var note = _notes[position];

            var (fillColorId, _) = GetColorResources(note.Color);
            var context = vh.ItemView.Context;
            if (context is null) return;

            var fill = new Android.Graphics.Color(
                AndroidX.Core.Content.ContextCompat.GetColor(context, fillColorId));
            var textColor = new Android.Graphics.Color(
                AndroidX.Core.Content.ContextCompat.GetColor(context, Resource.Color.StickyNoteText));

            var typeface = AppLayout.AppStyle?.FontTypeFace;

            // Nanum Pen Script is a Korean handwriting font with a very limited Latin
            // glyph set and does not contain German umlauts (ä/ö/ü/ß). Use Caveat
            // instead, which is closer to the original thin handwriting style but
            // covers the full Latin character set including umlauts.
            _handwritingTypeface ??= AndroidX.Core.Content.Resources.ResourcesCompat.GetFont(
                context, Resource.Font.family_caveat);
            var bodyTypeface = _handwritingTypeface ?? typeface;

            vh.Card?.SetCardBackgroundColor(fill);
            if (vh.Card is not null && AppLayout.AppStyle is not null)
            {
                vh.Card.Radius = AppLayout.AppStyle.CardCorners;
            }

            var itemParams = vh.ItemView.LayoutParameters;
            if (itemParams is not null)
            {
                int desiredHeight = ItemHeight > 0
                    ? ItemHeight
                    : ViewGroup.LayoutParams.WrapContent;
                if (itemParams.Height != desiredHeight)
                {
                    itemParams.Height = desiredHeight;
                    vh.ItemView.LayoutParameters = itemParams;
                }
            }

            if (vh.Footer is not null)
            {
                int inset = (position + 1) % _columnCount == 0 ? _footerInset : 0;
                vh.Footer.SetPaddingRelative(0, vh.Footer.PaddingTop, inset, 0);
            }

            bool hasSubject = !string.IsNullOrWhiteSpace(note.Subject);
            bool hasText = !string.IsNullOrWhiteSpace(note.Text);
            // If only a subject is set, show it as the (large) note body.
            bool subjectAsBody = hasSubject && !hasText;

            if (vh.Subject is not null)
            {
                if (!hasSubject || subjectAsBody)
                {
                    vh.Subject.Visibility = ViewStates.Gone;
                }
                else
                {
                    vh.Subject.Visibility = ViewStates.Visible;
                    vh.Subject.Text = note.Subject;
                    vh.Subject.SetTextColor(textColor);
                    if (typeface is not null)
                        vh.Subject.SetTypeface(typeface, Android.Graphics.TypefaceStyle.Bold);
                }
            }

            if (vh.Body is not null)
            {
                vh.Body.Text = subjectAsBody ? note.Subject : note.Text;
                vh.Body.SetTextColor(textColor);
                if (bodyTypeface is not null)
                    vh.Body.SetTypeface(bodyTypeface, Android.Graphics.TypefaceStyle.Normal);
            }

            if (vh.Drawing is not null)
            {
                var bmp = note.HasDrawing ? StickyNoteDrawing.Load(note.Id, 800) : null;
                vh.Drawing.SetImageBitmap(bmp);
                vh.Drawing.Visibility = bmp is null ? ViewStates.Gone : ViewStates.Visible;
                if (vh.Body is not null) vh.Body.Visibility = bmp is null ? ViewStates.Visible : ViewStates.Gone;
                if (bmp is not null && vh.Subject is not null) vh.Subject.Visibility = ViewStates.Gone;
            }

            if (vh.Dates is not null)
            {
                vh.Dates.Text = BuildDateRange(note);
                vh.Dates.SetTextColor(textColor);
                if (typeface is not null)
                    vh.Dates.SetTypeface(typeface, Android.Graphics.TypefaceStyle.Normal);

                AppLayout.SetTextViewStyle(vh.Dates);
            }

            if (vh.WeekDays is not null)
            {
                var weekDaysText = BuildWeekDaysText(note, context);
                if (string.IsNullOrEmpty(weekDaysText))
                {
                    vh.WeekDays.Visibility = ViewStates.Gone;
                }
                else
                {
                    vh.WeekDays.Visibility = ViewStates.Visible;
                    vh.WeekDays.Text = weekDaysText;
                    vh.WeekDays.SetTextColor(textColor);
                    if (typeface is not null)
                        vh.WeekDays.SetTypeface(typeface, Android.Graphics.TypefaceStyle.Normal);

                    AppLayout.SetTextViewStyle(vh.WeekDays);
                }
            }

            vh.ItemView.Click -= vh.ClickHandler;
            vh.ClickHandler = (s, e) => NoteClicked?.Invoke(this, note);
            vh.ItemView.Click += vh.ClickHandler;

            if (vh.Delete is not null)
            {
                vh.Delete.Click -= vh.DeleteHandler;
                vh.DeleteHandler = (s, e) => NoteDeleteClicked?.Invoke(this, note);
                vh.Delete.Click += vh.DeleteHandler;
            }

            if (vh.Pin is not null)
            {
                vh.Pin.Visibility = note.IsPinned ? ViewStates.Visible : ViewStates.Gone;
                vh.Pin.Click -= vh.PinHandler;
                vh.PinHandler = (s, e) => NoteUnpinClicked?.Invoke(this, note);
                vh.Pin.Click += vh.PinHandler;
            }
        }

        private static string BuildDateRange(StickyNote note)
        {
            var from = note.ShowFrom.ToShortDateString();
            if (note.ShowUntil is null)
            {
                return from;
            }
            return $"{from} – {note.ShowUntil.Value.ToShortDateString()}";
        }

        private static readonly (StickyNoteWeekDays Day, int LabelResId)[] WeekDayOrder =
        [
            (StickyNoteWeekDays.Monday, Resource.String.WeekDayMonShort),
            (StickyNoteWeekDays.Tuesday, Resource.String.WeekDayTueShort),
            (StickyNoteWeekDays.Wednesday, Resource.String.WeekDayWedShort),
            (StickyNoteWeekDays.Thursday, Resource.String.WeekDayThuShort),
            (StickyNoteWeekDays.Friday, Resource.String.WeekDayFriShort),
            (StickyNoteWeekDays.Saturday, Resource.String.WeekDaySatShort),
            (StickyNoteWeekDays.Sunday, Resource.String.WeekDaySunShort)
        ];

        /// <summary>
        /// Builds a short, comma-separated list of the weekdays a note is restricted to,
        /// or an empty string if the note is shown on all days (no restriction to display).
        /// </summary>
        private static string BuildWeekDaysText(StickyNote note, Android.Content.Context context)
        {
            if (note.WeekDays == StickyNoteWeekDays.None || note.WeekDays == StickyNoteWeekDays.All)
            {
                return string.Empty;
            }

            var selected = WeekDayOrder.Where(d => (note.WeekDays & d.Day) != 0).ToList();
            if (selected.Count == 0 || selected.Count == WeekDayOrder.Length)
            {
                return string.Empty;
            }

            return string.Join(",", selected.Select(d => context.GetString(d.LabelResId)));
        }

        // ---- ItemTouchHelperAdapter (drag & drop) ----

        public void OnItemMove(int fromPosition, int toPosition)
        {
            if (fromPosition < 0 || toPosition < 0 ||
                fromPosition >= _notes.Count || toPosition >= _notes.Count) return;

            var moved = _notes[fromPosition];
            _notes.RemoveAt(fromPosition);
            _notes.Insert(toPosition, moved);
            NotifyItemMoved(fromPosition, toPosition);
        }

        public void OnItemMoved(int fromPosition, int toPosition)
        {
            // Drag finished: persist the new order.
            NotesReordered?.Invoke(this, _notes.Select(n => n.Id).ToList());
        }

        public void OnItemDismiss(int position) { }

        public void OnLongClick(int position) { }

        public bool IsInteractiveControlBeingTouched => false;

        /// <summary>Maps a note color to (fill color resource, darker strip resource).</summary>
        public static (int fill, int dark) GetColorResources(StickyNoteColor color) => color switch
        {
            StickyNoteColor.Green => (Resource.Color.StickyNoteGreen, Resource.Color.StickyNoteGreenDark),
            StickyNoteColor.Blue => (Resource.Color.StickyNoteBlue, Resource.Color.StickyNoteBlueDark),
            StickyNoteColor.Pink => (Resource.Color.StickyNotePink, Resource.Color.StickyNotePinkDark),
            StickyNoteColor.Orange => (Resource.Color.StickyNoteOrange, Resource.Color.StickyNoteOrangeDark),
            StickyNoteColor.Purple => (Resource.Color.StickyNotePurple, Resource.Color.StickyNotePurpleDark),
            StickyNoteColor.Red => (Resource.Color.StickyNoteRed, Resource.Color.StickyNoteRedDark),
            StickyNoteColor.Teal => (Resource.Color.StickyNoteTeal, Resource.Color.StickyNoteTealDark),
            StickyNoteColor.Gray => (Resource.Color.StickyNoteGray, Resource.Color.StickyNoteGrayDark),
            StickyNoteColor.Brown => (Resource.Color.StickyNoteBrown, Resource.Color.StickyNoteBrownDark),
            _ => (Resource.Color.StickyNoteYellow, Resource.Color.StickyNoteYellowDark)
        };

        private sealed class NoteViewHolder : RecyclerView.ViewHolder
        {
            public CardView? Card { get; }
            public TextView? Subject { get; }
            public TextView? Body { get; }
            public ImageView? Drawing { get; }
            public View? Footer { get; }
            public TextView? Dates { get; }
            public TextView? WeekDays { get; }
            public ImageButton? Delete { get; }
            public ImageButton? Pin { get; }
            public EventHandler? PinHandler { get; set; }
            public EventHandler? ClickHandler { get; set; }
            public EventHandler? DeleteHandler { get; set; }

            public NoteViewHolder(View itemView) : base(itemView)
            {
                Card = itemView.FindViewById<CardView>(Resource.Id.cardViewNote);
                Subject = itemView.FindViewById<TextView>(Resource.Id.textViewNoteSubject);
                Body = itemView.FindViewById<TextView>(Resource.Id.textViewNoteText);
                Drawing = itemView.FindViewById<ImageView>(Resource.Id.imageViewNoteDrawing);
                Footer = itemView.FindViewById<View>(Resource.Id.linearLayoutNoteDates);
                Dates = itemView.FindViewById<TextView>(Resource.Id.textViewNoteDates);
                WeekDays = itemView.FindViewById<TextView>(Resource.Id.textViewNoteWeekDays);
                Delete = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonNoteDelete);
                Pin = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonNotePin);
            }
        }
    }
}
