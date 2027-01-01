using Android.Content.Res;
using Android.Views;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.FloatingActionButton;
using Launcher21.Models.Notes;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Fragment displaying persistent sticky notes as colored tiles in the Info module.
    /// Notes are global (app-wide) and stored via <see cref="DataPoolStickyNotes"/>.
    /// </summary>
    public class InfoNotes : AndroidX.Fragment.App.Fragment
    {
        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private readonly bool _forceSingleColumn;

        private View? _view;
        private Size _viewSize;
        private RecyclerView? _recyclerView;
        private StickyNotesAdapter? _adapter;
        private ItemTouchHelper? _itemTouchHelper;
        private bool _viewIsDrawn;
        private bool _visibleToUser;
        private bool _isDisposed;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public InfoNotes() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.each; }

        public InfoNotes(ModuleParentPageInfo parentPage,
            AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.each,
            bool forceSingleColumn = false)
        {
            _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
            _viewFrameStyle = frameStyle;
            _forceSingleColumn = forceSingleColumn;
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            _view = inflater.Inflate(Resource.Layout.InfoNotes, null);

            if (_view is not null)
            {
                _recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewNotes);
                _adapter = new StickyNotesAdapter();
                _adapter.NoteClicked += OnNoteClicked;
                _adapter.NoteDeleteClicked += OnNoteDeleteClicked;
                _adapter.NoteUnpinClicked += OnNoteUnpinClicked;
                _adapter.NotesReordered += OnNotesReordered;

                if (_recyclerView is not null)
                {
                    _recyclerView.SetLayoutManager(new GridLayoutManager(Activity, 2));
                    _recyclerView.SetAdapter(_adapter);

                    var callback = new SimpleItemTouchHelperCallback(_adapter, longPressDragEnabled: true, swipeDismissEnabled: false);
                    _itemTouchHelper = new ItemTouchHelper(callback);
                    _itemTouchHelper.AttachToRecyclerView(_recyclerView);
                }

                var fab = _view.FindViewById<FloatingActionButton>(Resource.Id.fabNotesAdd);
                if (fab is not null)
                {
                    fab.Click -= OnAddClicked;
                    fab.Click += OnAddClicked;
                }

                if (_view.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
                }
            }

            DataPoolStickyNotes.NotesChanged -= OnNotesChanged;
            DataPoolStickyNotes.NotesChanged += OnNotesChanged;

            base.OnCreateView(inflater, container, savedInstanceState);
            return _view;
        }

        public override void OnDestroyView()
        {
            _isDisposed = true;
            DataPoolStickyNotes.NotesChanged -= OnNotesChanged;

            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            if (_adapter is not null)
            {
                _adapter.NoteClicked -= OnNoteClicked;
                _adapter.NoteDeleteClicked -= OnNoteDeleteClicked;
                _adapter.NoteUnpinClicked -= OnNoteUnpinClicked;
                _adapter.NotesReordered -= OnNotesReordered;
            }

            if (_itemTouchHelper is not null)
            {
                _itemTouchHelper.AttachToRecyclerView(null);
                _itemTouchHelper = null;
            }

            var fab = _view?.FindViewById<FloatingActionButton>(Resource.Id.fabNotesAdd);
            if (fab is not null)
            {
                fab.Click -= OnAddClicked;
            }

            _recyclerView = null;
            _adapter = null;
            _view = null;
            base.OnDestroyView();
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(0, 0);
            }
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null) return;

            var newSize = new Size(_view.Width, _view.Height);

            if (!_viewIsDrawn)
            {
                _viewIsDrawn = true;
                _viewSize = newSize;
                SetLayout();
                RefreshNotes();
            }
            else if (!AppLayout.VideoShowingFullScreen && (_viewSize.Width != newSize.Width || _viewSize.Height != newSize.Height))
            {
                _viewSize = newSize;
                SetLayout();
            }

            AlignSlideshowFab();
        }

        // Centers the add button on the footer row (date, delete) of the lowest note. Measured after
        // layout, as card and button are positioned independently of each other.
        private void AlignSlideshowFab()
        {
            if (_viewFrameStyle != AppLayout.AppModuleFrameStyle.none || _recyclerView is null ||
                _view?.FindViewById<FloatingActionButton>(Resource.Id.fabNotesAdd) is not { Height: > 0 } fab) return;

            View? deleteButton = null;
            int lowestBottom = 0;
            for (int i = 0; i < _recyclerView.ChildCount; i++)
            {
                var card = _recyclerView.GetChildAt(i);
                if (card is null || card.Bottom <= lowestBottom || card.Bottom > _recyclerView.Height + fab.Height / 4) continue;

                lowestBottom = card.Bottom;
                deleteButton = card.FindViewById(Resource.Id.imageButtonNoteDelete);
            }
            if (deleteButton is not { Height: > 0 }) return;

            var deletePosition = new int[2];
            var fabPosition = new int[2];
            deleteButton.GetLocationInWindow(deletePosition);
            fab.GetLocationInWindow(fabPosition);

            int offset = deletePosition[1] + deleteButton.Height / 2 - (fabPosition[1] + fab.Height / 2);
            if (offset != 0) fab.TranslationY += offset;
        }

        private void SetLayout()
        {
            if (_view is null) return;

            var mainLayout = _view.FindViewById<ViewGroup>(Resource.Id.coordinatorLayoutInfoNotes);
            if (mainLayout is not null)
            {
                var moduleLayout = new ModuleLayout();
                var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

                // Apply the module margin only to the content (RecyclerView), not to the root
                // CoordinatorLayout: fabNotesAdd is anchored via layout_gravity within that root,
                // so a margin on the root would shift the FAB inward in addition to its own margin.
                if (_recyclerView is not null)
                {
                    moduleLayout.SetModuleLayout(_recyclerView, _viewFrameStyle, viewInnerMargin);
                }

                AppLayout.AppLayoutApply(mainLayout);

                if (_viewFrameStyle == AppLayout.AppModuleFrameStyle.none)
                {
                    PlaceSlideshowFab();
                }
            }

            // AppLayoutApply/SetModuleLayout may change margins that only take effect on the
            // next layout pass, so the RecyclerView's Width/Height are not yet up to date here.
            // Defer the span/height calculation until after that layout pass has completed.
            if (_recyclerView is not null)
            {
                _recyclerView.Post(UpdateSpanCount);
            }
            else
            {
                UpdateSpanCount();
            }
        }

        // The note card (InfoNotesCard.xml) uses a layout_margin of 4dp on all sides instead of
        // a RecyclerView ItemDecoration. CardSize doesn't know about this margin, so it must be
        // subtracted here, otherwise the actual row height (ItemHeight + margins) exceeds the
        // calculated budget and the last row is clipped by the RecyclerView.
        private const int NoteCardVerticalMarginDp = 4;

        private const int MiniFabSizeDp = 40;

        // In the Home slideshow the add button sits inside the bottom-right corner of the note,
        // level with its footer row (the footer makes room for it, see UpdateSpanCount).
        private void PlaceSlideshowFab()
        {
            if (_view?.FindViewById<FloatingActionButton>(Resource.Id.fabNotesAdd) is not { } fab ||
                fab.LayoutParameters is not CoordinatorLayout.LayoutParams fabParams ||
                _recyclerView?.LayoutParameters is not ViewGroup.MarginLayoutParams listParams) return;

            var density = Resources?.DisplayMetrics?.Density ?? 1f;
            // list padding (4dp) + card margin (4dp) + gap to the card edge (4dp)
            fabParams.RightMargin = listParams.RightMargin + (int)Math.Round(12 * density);
            fabParams.BottomMargin = listParams.BottomMargin + (int)Math.Round(6 * density);
            fab.LayoutParameters = fabParams;
        }

        private void UpdateSpanCount()
        {
            if (_isDisposed || _recyclerView?.GetLayoutManager() is not GridLayoutManager gridManager || _view is null) return;

            var density = Resources?.DisplayMetrics?.Density ?? 1f;

            // In the Home slideshow, always show notes full-size (one per screen) when there
            // are fewer than 4 notes, regardless of the "always single" setting; with 4 or
            // more notes, fall back to the normal grid (or forced single column) behavior.
            bool isSlideshow = _viewFrameStyle == AppLayout.AppModuleFrameStyle.none;
            bool forceSingle = _forceSingleColumn || (isSlideshow && (_adapter?.ItemCount ?? 0) < 4);

            var settings = new SimpleStorage($"SettingsInfo{_parentPage.ModuleID}");
            int tileSize = settings.Get("InfoNotesTileSize", 3);

            // Use the shared CardSize helper to compute both the column count and a near-square
            // tile height in one pass, driven by the same cardStyleNumber (1-5) mechanism used
            // elsewhere in the app (e.g. Calendar), so the tile-size setting reliably affects
            // the layout instead of being clamped away by a fixed minimum column count.
            // Use the RecyclerView's own dimensions (not the whole fragment view, which also
            // contains the FAB and the empty-state text) so the calculated rows actually fit.
            if (_adapter is not null && _recyclerView.Width > 0 && _recyclerView.Height > 0)
            {
                int verticalMarginPx = (int)Math.Round(2 * NoteCardVerticalMarginDp * density);

                if (forceSingle)
                {
                    // Show exactly one note at a time, filling the full width and height
                    // of the RecyclerView instead of computing a near-square tile size.
                    if (gridManager.SpanCount != 1)
                    {
                        gridManager.SpanCount = 1;
                    }
                    _adapter.ItemHeight = Math.Max(0, _recyclerView.Height - verticalMarginPx);
                }
                else
                {
                    // Notes tiles should be roughly twice as large as the generic CardSize
                    // scale used elsewhere (e.g. Calendar), so feed CardSize half the actual
                    // available space; the resulting (halved) column count still spans the
                    // full RecyclerView width, effectively doubling each tile's width, and
                    // the computed height is doubled to match.
                    var cardSize = new CardSize(
                        new Android.Util.Size(_recyclerView.Width / 2, _recyclerView.Height / 2),
                        Math.Max(1, _adapter.ItemCount),
                        cardStyleNumber: tileSize,
                        minItemsPerRow: 1,
                        maxItemsPerRow: 100,
                        cardType: CardType.NearSquare);

                    int spanCount = Math.Max(1, cardSize.CardsPerRow);
                    if (spanCount != gridManager.SpanCount)
                    {
                        gridManager.SpanCount = spanCount;
                    }

                    _adapter.ItemHeight = Math.Max(0, (cardSize.CardHeight * 2) - verticalMarginPx);
                }
            }

            _adapter?.SetFooterInset(isSlideshow ? (int)Math.Round(MiniFabSizeDp * density) : 0, gridManager.SpanCount);
        }

        private void OnNotesChanged(object? sender, EventArgs e)
        {
            Activity?.RunOnUiThread(RefreshNotes);
        }

        private void RefreshNotes()
        {
            if (_isDisposed || _view is null || _adapter is null) return;

            var notes = DataPoolStickyNotes.GetVisibleNotes();
            _adapter.SetNotes(notes);

            var empty = _view.FindViewById<TextView>(Resource.Id.textViewNotesEmpty);
            if (empty is not null)
            {
                empty.Visibility = notes.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
            }
        }

        private void OnAddClicked(object? sender, EventArgs e)
        {
            if (Activity is null) return;
            InfoNotesEditDialog.Show(Activity, null, RefreshNotes);
        }

        private void OnNoteClicked(object? sender, StickyNote note)
        {
            if (Activity is null) return;
            InfoNotesEditDialog.Show(Activity, note, RefreshNotes);
        }

        private async void OnNoteDeleteClicked(object? sender, StickyNote note)
        {
            if (Activity is null) return;

            var res = Activity.Resources;
            var dialogs = new Dialogs(Activity);
            var deleteLabel = res?.GetString(Resource.String.NotesDelete) ?? "Löschen";
            var cancelLabel = res?.GetString(Resource.String.NotesCancel) ?? "Abbrechen";
            var title = res?.GetString(Resource.String.NotesDelete) ?? "Löschen";
            var message = res?.GetString(Resource.String.NotesDeleteConfirm) ?? "Notiz wirklich löschen?";

            var result = await dialogs.QuestionBox(title, message, deleteLabel, cancelLabel);
            if (result == deleteLabel)
            {
                DataPoolStickyNotes.Delete(note.Id);
                RefreshNotes();
            }
        }

        private void OnNoteUnpinClicked(object? sender, StickyNote note)
        {
            note.IsPinned = false;
            DataPoolStickyNotes.AddOrUpdate(note);
            RefreshNotes();
        }

        private void OnNotesReordered(object? sender, IReadOnlyList<string> orderedIds)
        {
            DataPoolStickyNotes.SaveOrder(orderedIds);
        }

        public void SetVisibleToUser(bool visible)
        {
            if (_isDisposed || _view is null) return;

            _visibleToUser = visible;
            if (_visibleToUser)
            {
                SetLayout();
                RefreshNotes();
            }
        }

        public void Reload()
        {
            if (_view is null || _isDisposed || !_visibleToUser) return;
            RefreshNotes();
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null || _isDisposed) return;
            SetLayout();
            RefreshNotes();
        }

        /// <summary>Scrolls to the first note (pinned notes are sorted first).</summary>
        public void ScrollToTop()
        {
            if (_isDisposed || _view is null) return;
            RefreshNotes();
            _recyclerView?.ScrollToPosition(0);
        }

        /// <summary>
        /// Advances the notes grid by one row, used when this fragment is shown as a
        /// slideshow item on the Home screen. Wraps back to the top once the end is reached.
        /// </summary>
        public bool SwitchTick(bool reverse = false)
        {
            if (_isDisposed || _view is null) return false;
            if (_recyclerView?.GetLayoutManager() is not GridLayoutManager gridManager) return false;
            if (_adapter is null || _adapter.ItemCount == 0) return false;

            int spanCount = Math.Max(1, gridManager.SpanCount);
            int currentFirst = gridManager.FindFirstVisibleItemPosition();
            int currentLast = gridManager.FindLastVisibleItemPosition();
            if (currentFirst < 0 || currentLast < 0) return false;

            if (reverse)
            {
                int newPos = Math.Max(0, currentFirst - spanCount);
                if (currentFirst <= 0)
                {
                    newPos = Math.Max(0, _adapter.ItemCount - 1);
                }
                _recyclerView.SmoothScrollToPosition(newPos);
            }
            else
            {
                if (currentLast >= _adapter.ItemCount - 1)
                {
                    _recyclerView.SmoothScrollToPosition(0);
                }
                else
                {
                    int newPos = Math.Min(_adapter.ItemCount - 1, currentLast + spanCount);
                    _recyclerView.SmoothScrollToPosition(newPos);
                }
            }

            return true;
        }
    }
}
