using Android.Content;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using static Launcher21.AppDimension;

namespace Launcher21.Settings
{
    /// <summary>
    /// One action button behind a list entry.
    /// </summary>
    internal sealed record ManageListAction(int IconResId, Func<Task> Execute, bool Highlight = false);

    /// <summary>
    /// One entry of a <see cref="ManageListDialog"/>.
    /// </summary>
    internal sealed record ManageListEntry(string Title, string? SubTitle, IReadOnlyList<ManageListAction> Actions, bool Dimmed = false, Func<Task>? OnTitleClick = null);

    /// <summary>
    /// One section (with optional header) of a <see cref="ManageListDialog"/>.
    /// </summary>
    internal sealed record ManageListSection(string? Header, IReadOnlyList<ManageListEntry> Entries, Func<int, int, Task>? Move = null);

    /// <summary>
    /// Unified management dialog: header with close/add buttons, list with action buttons per entry.
    /// The content is rebuilt via the provider after every action.
    /// </summary>
    internal sealed class ManageListDialog
    {
        public event EventHandler? Closed;

        private readonly Context _context;
        private readonly string _title;
        private readonly Func<Task<IReadOnlyList<ManageListSection>>> _provider;
        private readonly Func<Task>? _add;
        private readonly Func<Task>? _deleteAll;
        private Android.App.Dialog? _dialog;
        private LinearLayout? _list;
        private TextView? _countText;
        private bool _busy;

        public ManageListDialog(Context context, string title, Func<Task<IReadOnlyList<ManageListSection>>> provider, Func<Task>? add, Func<Task>? deleteAll = null)
        {
            _context = context;
            _title = title;
            _provider = provider;
            _add = add;
            _deleteAll = deleteAll;
        }

        public void Show()
        {
            try
            {
                _dialog = new Android.App.Dialog(_context);
                _dialog.SetContentView(Resource.Layout.DevicesSavedDialog);
                AppLayout.SetPopUpLayout(_dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
                _dialog.DismissEvent += (_, _) => Closed?.Invoke(this, EventArgs.Empty);

                if (_dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainDevicesSaved) is { } main)
                    AppLayout.AppLayoutApply(main);
                if (_dialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutDevicesSavedHeader) is { } header && AppLayout.AppStyle is not null)
                    header.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);
                if (_dialog.FindViewById<TextView>(Resource.Id.textViewDevicesSavedTitle) is { } title)
                    title.Text = _title;
                if (_dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDevicesSavedClose) is { } close)
                    close.Click += (_, _) => _dialog.Dismiss();
                if (_dialog.FindViewById<ImageButton>(Resource.Id.imageButtonDevicesSavedDeleteAll) is { } deleteAll)
                {
                    if (_deleteAll is null) deleteAll.Visibility = ViewStates.Gone;
                    else deleteAll.Click += async (_, _) => await RunAsync(ConfirmDeleteAllAsync);
                }
                if (_dialog.FindViewById<Button>(Resource.Id.buttonDevicesSavedAdd) is { } addButton && _add is not null)
                {
                    addButton.Visibility = ViewStates.Visible;
                    addButton.Click += async (_, _) => await RunAsync(_add);
                }

                _list = _dialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutDevicesList);
                _countText = _dialog.FindViewById<TextView>(Resource.Id.textViewDevicesSavedCount);
                _dialog.Show();
                _ = RefreshAsync();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Dismiss() => _dialog?.Dismiss();

        public async Task RefreshAsync()
        {
            try
            {
                if (_list is null) return;
                var sections = await _provider();
                _list.RemoveAllViews();

                int count = sections.Sum(s => s.Entries.Count);
                if (_countText is not null)
                    _countText.Visibility = count == 0 ? ViewStates.Visible : ViewStates.Gone;
                if (count == 0 && _countText is not null)
                    _countText.Text = _context.GetString(Resource.String.ManageNoEntries);

                foreach (var section in sections)
                {
                    if (!string.IsNullOrEmpty(section.Header))
                        _list.AddView(CreateHeader(section.Header));
                    var rows = new List<View>();
                    for (int i = 0; i < section.Entries.Count; i++)
                    {
                        var row = CreateRow(section.Entries[i], section.Move is null ? null : (section.Move, i, rows));
                        rows.Add(row);
                        _list.AddView(row);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task ConfirmDeleteAllAsync()
        {
            if (_deleteAll is null) return;
            var dialogs = new Dialogs(_context);
            string yes = _context.GetString(Resource.String.Yes);
            var answer = await dialogs.QuestionBox(_context.GetString(Resource.String.ManageDeleteAllTitle),
                _context.GetString(Resource.String.ManageDeleteAllConfirm), yes, _context.GetString(Resource.String.No));
            if (answer == yes)
                await _deleteAll();
        }

        private async Task RunAsync(Func<Task> action)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                await action();
                await RefreshAsync();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally { _busy = false; }
        }

        private View CreateHeader(string text)
        {
            var layout = new LinearLayout(_context)
            {
                Orientation = Orientation.Vertical,
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    TopMargin = AppLayout.DpToPixel(15)
                }
            };
            var header = new TextView(_context) { Text = text, TextSize = 16, Tag = "nostyle" };
            header.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            var separator = new View(_context)
            {
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AppLayout.DpToPixel(1))
            };
            if (AppLayout.AppStyle is not null)
            {
                header.SetTextColor(AppLayout.AppStyle.ColorAccent);
                separator.SetBackgroundColor(AppLayout.AppStyle.ColorAccent);
            }
            layout.AddView(header);
            layout.AddView(separator);
            return layout;
        }

        private View CreateRow(ManageListEntry entry, (Func<int, int, Task> Move, int Index, List<View> Rows)? drag = null)
        {
            var row = new LinearLayout(_context)
            {
                Orientation = Orientation.Horizontal,
                LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    TopMargin = AppLayout.DpToPixel(6),
                    BottomMargin = AppLayout.DpToPixel(6)
                }
            };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(AppLayout.DpToPixel(10), 0, 0, 0);

            if (drag is { } d)
                row.AddView(CreateDragHandle(row, d.Move, d.Index, d.Rows));

            var texts = new LinearLayout(_context)
            {
                Orientation = Orientation.Vertical,
                LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
            };
            var title = new TextView(_context) { Text = entry.Title, TextSize = 16, Tag = "nostyle" };
            title.SetMaxLines(1);
            title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            if (AppLayout.AppStyle is not null)
                title.SetTextColor(entry.Dimmed ? AppLayout.AppStyle.ColorSubText : AppLayout.AppStyle.ColorText);
            texts.AddView(title);

            if (!string.IsNullOrEmpty(entry.SubTitle))
            {
                var sub = new TextView(_context) { Text = entry.SubTitle, TextSize = 13, Tag = "nostyle" };
                sub.SetMaxLines(1);
                sub.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                if (AppLayout.AppStyle is not null)
                    sub.SetTextColor(new Android.Graphics.Color(AppLayout.AppStyle.ColorText) { A = 160 });
                texts.AddView(sub);
            }
            if ((entry.OnTitleClick ?? entry.Actions.FirstOrDefault(a => a.IconResId == Resource.Drawable.FABEdit)?.Execute) is { } titleClick)
                texts.Click += async (_, _) => await RunAsync(titleClick);
            row.AddView(texts);

            foreach (var action in entry.Actions)
            {
                var button = new ImageButton(_context)
                {
                    LayoutParameters = new LinearLayout.LayoutParams(AppLayout.DpToPixel(36), AppLayout.DpToPixel(36))
                };
                button.SetImageResource(action.IconResId);
                button.SetBackgroundColor(Android.Graphics.Color.Transparent);
                button.SetPadding(AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6));
                if (AppLayout.AppStyle is not null)
                    button.SetColorFilter(action.Highlight ? AppLayout.AppStyle.ColorAccent
                        : entry.Dimmed ? AppLayout.AppStyle.ColorSubText : AppLayout.AppStyle.ColorText);
                var execute = action.Execute;
                button.Click += async (_, _) => await RunAsync(execute);
                row.AddView(button);
            }
            return row;
        }

        private View CreateDragHandle(View row, Func<int, int, Task> move, int index, List<View> rows)
        {
            var handle = new ImageView(_context)
            {
                LayoutParameters = new LinearLayout.LayoutParams(AppLayout.DpToPixel(36), AppLayout.DpToPixel(36)) { RightMargin = AppLayout.DpToPixel(6) }
            };
            handle.SetImageResource(Resource.Drawable.draghandle);
            handle.SetPadding(AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6), AppLayout.DpToPixel(6));
            if (AppLayout.AppStyle is not null)
                handle.SetColorFilter(AppLayout.AppStyle.ColorText);

            float startY = 0;
            int target = index;
            handle.Touch += async (_, e) =>
            {
                var ev = e.Event;
                if (ev is null || _busy) { e.Handled = false; return; }
                e.Handled = true;
                switch (ev.ActionMasked)
                {
                    case MotionEventActions.Down:
                        startY = ev.RawY;
                        target = index;
                        row.Parent?.RequestDisallowInterceptTouchEvent(true);
                        row.Elevation = AppLayout.DpToPixel(4);
                        row.Alpha = 0.8f;
                        break;
                    case MotionEventActions.Move:
                        float dy = ev.RawY - startY;
                        row.TranslationY = dy;
                        int step = row.Height + AppLayout.DpToPixel(12);
                        target = Math.Clamp(index + (int)Math.Round(dy / Math.Max(1, step)), 0, rows.Count - 1);
                        for (int i = 0; i < rows.Count; i++)
                        {
                            if (i == index) continue;
                            rows[i].TranslationY = index < target && i > index && i <= target ? -step
                                : index > target && i < index && i >= target ? step : 0;
                        }
                        break;
                    case MotionEventActions.Up:
                    case MotionEventActions.Cancel:
                        row.Parent?.RequestDisallowInterceptTouchEvent(false);
                        foreach (var r in rows) r.TranslationY = 0;
                        row.Elevation = 0;
                        row.Alpha = 1f;
                        if (ev.ActionMasked == MotionEventActions.Up && target != index)
                            await RunAsync(() => move(index, target));
                        break;
                }
            };
            return handle;
        }
    }
}
