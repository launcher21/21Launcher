using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Launcher21.Models.Notes;

namespace Launcher21
{
    /// <summary>
    /// Builds and shows the create/edit dialog for a <see cref="StickyNote"/>.
    /// Saving persists via <see cref="DataPoolStickyNotes"/>; the trash action deletes
    /// the note after a confirmation prompt.
    /// </summary>
    internal static class InfoNotesEditDialog
    {
        private const string DateFormat = "dd.MM.yyyy";

        private static readonly StickyNoteColor[] ColorOrder =
        [
            StickyNoteColor.Yellow,
            StickyNoteColor.Green,
            StickyNoteColor.Blue,
            StickyNoteColor.Pink,
            StickyNoteColor.Orange
        ];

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
        /// Shows the editor. Pass <paramref name="existing"/> = <c>null</c> to create a new note.
        /// <paramref name="onChanged"/> is invoked after a successful save or delete.
        /// </summary>
        public static void Show(Activity activity, StickyNote? existing, Action onChanged)
        {
            ArgumentNullException.ThrowIfNull(activity);

            bool isNew = existing is null;
            var note = existing ?? new StickyNote();

            var view = activity.LayoutInflater.Inflate(Resource.Layout.InfoNotesEditDialog, null);
            if (view is null) return;

            var subjectEdit = view.FindViewById<EditText>(Resource.Id.editTextNoteSubject);
            var textEdit = view.FindViewById<EditText>(Resource.Id.editTextNoteText);
            var fromButton = view.FindViewById<ImageButton>(Resource.Id.buttonNoteShowFrom);
            var untilButton = view.FindViewById<ImageButton>(Resource.Id.buttonNoteShowUntil);            var fromText = view.FindViewById<TextView>(Resource.Id.textViewNoteShowFrom);
            var untilText = view.FindViewById<TextView>(Resource.Id.textViewNoteShowUntil);
            var untilRow = view.FindViewById<LinearLayout>(Resource.Id.linearLayoutNoteUntilRow);
            var untilForever = view.FindViewById<CompoundButton>(Resource.Id.checkBoxNoteUntilForever);
            var colorRow = view.FindViewById<Android.Flexbox.FlexboxLayout>(Resource.Id.linearLayoutNoteColors);
            var weekDaysRow = view.FindViewById<LinearLayout>(Resource.Id.linearLayoutNoteWeekDays);

            if (subjectEdit is null || textEdit is null || fromButton is null ||
                untilButton is null || untilForever is null || colorRow is null || weekDaysRow is null ||
                                fromText is null || untilText is null || untilRow is null)
            {
                return;
            }

            // Working state
            var showFrom = note.ShowFrom.Date;
            DateTime? showUntil = note.ShowUntil?.Date;
            var selectedColor = note.Color;
            var selectedWeekDays = note.WeekDays == StickyNoteWeekDays.None ? StickyNoteWeekDays.All : note.WeekDays;
            var pinnedCheck = view.FindViewById<CompoundButton>(Resource.Id.checkBoxNotePinned);
            if (pinnedCheck is not null) pinnedCheck.Checked = note.IsPinned;

            subjectEdit.Text = note.Subject;
            textEdit.Text = note.Text;

            void UpdateFromButton() => fromText.Text = showFrom.ToString(DateFormat);
            bool suppressUntilCheckedChange = false;
            void UpdateUntilUi()
            {
                bool forever = showUntil is null;
                suppressUntilCheckedChange = true;
                untilForever.Checked = forever;
                suppressUntilCheckedChange = false;
                untilRow.Visibility = forever ? ViewStates.Gone : ViewStates.Visible;
                untilText.Text = forever
                    ? string.Empty
                    : showUntil!.Value.ToString(DateFormat);
            }

            UpdateFromButton();
            UpdateUntilUi();

            fromButton.Click += (s, e) => PickDate(activity, showFrom, picked =>
            {
                showFrom = picked.Date;
                UpdateFromButton();
                // Keep "until" consistent (never before "from").
                if (showUntil is not null && showUntil.Value.Date < showFrom)
                {
                    showUntil = showFrom;
                    UpdateUntilUi();
                }
            });

            untilForever.CheckedChange += (s, e) =>
            {
                if (suppressUntilCheckedChange)
                {
                    return;
                }

                if (untilForever.Checked)
                {
                    showUntil = null;
                    UpdateUntilUi();
                }
                else
                {
                    // Flag removed: open the date picker directly.
                    var initial = showFrom > DateTime.Now.Date ? showFrom : DateTime.Now.Date;
                    PickDate(activity, initial, picked =>
                    {
                        var day = picked.Date;
                        if (day < showFrom) day = showFrom;
                        showUntil = day;
                        UpdateUntilUi();
                    });
                }
            };

            untilButton.Click += (s, e) => PickDate(activity, showUntil ?? DateTime.Now.Date, picked =>
            {
                var day = picked.Date;
                if (day < showFrom) day = showFrom;
                showUntil = day;
                UpdateUntilUi();
            });

            fromText.Click += (s, e) => fromButton.PerformClick();
            untilText.Click += (s, e) => untilButton.PerformClick();

            // Color swatches
            var swatches = new List<View>();
            void UpdateSwatchBorders()
            {
                for (int i = 0; i < swatches.Count; i++)
                {
                    ApplySwatchBackground(activity, swatches[i], ColorOrder[i], ColorOrder[i] == selectedColor);
                }
            }

            foreach (var color in ColorOrder)
            {
                var swatch = new View(activity);
                int size = (int)(44 * (activity.Resources?.DisplayMetrics?.Density ?? 1f));
                int margin = (int)(6 * (activity.Resources?.DisplayMetrics?.Density ?? 1f));
                var lp = new Android.Flexbox.FlexboxLayout.LayoutParams(size, size);
                lp.SetMargins(margin, margin, margin, margin);
                swatch.LayoutParameters = lp;
                var captured = color;
                swatch.Click += (s, e) =>
                {
                    selectedColor = captured;
                    UpdateSwatchBorders();
                };
                colorRow.AddView(swatch);
                swatches.Add(swatch);
            }
            UpdateSwatchBorders();

            // Text / drawing mode
            var modeTextButton = view.FindViewById<ImageButton>(Resource.Id.buttonNoteModeText);
            var modeDrawingButton = view.FindViewById<ImageButton>(Resource.Id.buttonNoteModeDrawing);
            var drawingContainer = view.FindViewById<LinearLayout>(Resource.Id.linearLayoutNoteDrawing);
            var canvasHost = view.FindViewById<FrameLayout>(Resource.Id.frameLayoutNoteDrawingCanvas);
            var penColorButton = view.FindViewById<ImageButton>(Resource.Id.buttonNotePenColor);
            var penWidthButton = view.FindViewById<ImageButton>(Resource.Id.buttonNotePenWidth);
            var penUndo = view.FindViewById<ImageButton>(Resource.Id.buttonNotePenUndo);
            var penClear = view.FindViewById<ImageButton>(Resource.Id.buttonNotePenClear);

            float dens = activity.Resources?.DisplayMetrics?.Density ?? 1f;
            var drawingView = new Controls.NoteDrawingView(activity);
            bool drawingMode = note.HasDrawing;

            if (modeTextButton is not null && modeDrawingButton is not null && drawingContainer is not null &&
                canvasHost is not null && penColorButton is not null && penWidthButton is not null &&
                penUndo is not null && penClear is not null)
            {
                canvasHost.AddView(drawingView, new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

                void ApplyCanvasBackground()
                {
                    var (fillId, _) = StickyNotesAdapter.GetColorResources(selectedColor);
                    drawingView.SetBackgroundColor(new Android.Graphics.Color(
                        AndroidX.Core.Content.ContextCompat.GetColor(activity, fillId)));
                }

                int[] penColors = [unchecked((int)0xFF000000), unchecked((int)0xFF1565C0), unchecked((int)0xFFC62828),
                    unchecked((int)0xFF2E7D32), unchecked((int)0xFFEF6C00), unchecked((int)0xFF6A1B9A), unchecked((int)0xFFFFFFFF)];
                drawingView.PenColor = penColors[0];

                void UpdatePenColorIcon() => penColorButton.SetColorFilter(new Android.Graphics.Color(drawingView.PenColor));
                UpdatePenColorIcon();

                PopupWindow CreatePopup(View content, View anchor)
                {
                    var bg = new GradientDrawable();
                    bg.SetShape(ShapeType.Rectangle);
                    bg.SetColor(Android.Graphics.Color.Argb(220, 30, 30, 30));
                    bg.SetStroke(1, Android.Graphics.Color.Argb(80, 255, 255, 255));
                    bg.SetCornerRadius(8 * dens);
                    content.SetPadding((int)(8 * dens), (int)(8 * dens), (int)(8 * dens), (int)(8 * dens));
                    var popup = new PopupWindow(content, ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, true)
                    {
                        OutsideTouchable = true,
                        Elevation = 8 * dens
                    };
                    popup.SetBackgroundDrawable(bg);
                    popup.ShowAsDropDown(anchor);
                    return popup;
                }

                penColorButton.Click += (s, e) =>
                {
                    var grid = new LinearLayout(activity) { Orientation = Orientation.Vertical };
                    PopupWindow? popup = null;
                    foreach (var pc in penColors)
                    {
                        int c = pc;
                        var sw = new View(activity);
                        var d = new GradientDrawable();
                        d.SetShape(ShapeType.Oval);
                        d.SetColor(c);
                        bool sel = c == drawingView.PenColor;
                        d.SetStroke((int)((sel ? 4 : 1) * dens), new Android.Graphics.Color(
                            sel ? unchecked((int)0xFFFFFFFF) : unchecked((int)0xFF808080)));
                        sw.Background = d;
                        var plp = new LinearLayout.LayoutParams((int)(36 * dens), (int)(36 * dens));
                        plp.SetMargins((int)(4 * dens), (int)(4 * dens), (int)(4 * dens), (int)(4 * dens));
                        sw.LayoutParameters = plp;
                        sw.Click += (s2, e2) =>
                        {
                            drawingView.PenColor = c;
                            UpdatePenColorIcon();
                            popup?.Dismiss();
                        };
                        grid.AddView(sw);
                    }
                    popup = CreatePopup(grid, penColorButton);
                };

                drawingView.PenWidth = 6 * dens;
                penWidthButton.Click += (s, e) =>
                {
                    var seek = new SeekBar(activity) { Max = 30, Progress = (int)Math.Round(drawingView.PenWidth / dens) - 2 };
                    seek.Tag = "nostyle";
                    if (AppLayout.AppStyle is not null)
                    {
                        seek.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                        seek.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
                    }
                    seek.ProgressBackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Argb(120, 255, 255, 255));
                    seek.Rotation = 270f;
                    seek.LayoutParameters = new FrameLayout.LayoutParams((int)(160 * dens), (int)(40 * dens), GravityFlags.Center);
                    seek.ProgressChanged += (s2, e2) => drawingView.PenWidth = (e2.Progress + 2) * dens;

                    var frame = new FrameLayout(activity);
                    frame.LayoutParameters = new ViewGroup.LayoutParams((int)(40 * dens), (int)(160 * dens));
                    frame.SetClipChildren(false);
                    frame.AddView(seek);
                    CreatePopup(frame, penWidthButton);
                };

                penUndo.Click += (s, e) => drawingView.Undo();
                penClear.Click += (s, e) => drawingView.Clear();

                if (note.HasDrawing)
                {
                    drawingView.SetBaseBitmap(StickyNoteDrawing.Load(note.Id));
                }

                void ApplyMode()
                {
                    subjectEdit.Visibility = drawingMode ? ViewStates.Gone : ViewStates.Visible;
                    textEdit.Visibility = drawingMode ? ViewStates.Gone : ViewStates.Visible;
                    drawingContainer.Visibility = drawingMode ? ViewStates.Visible : ViewStates.Gone;
                    modeTextButton.Alpha = drawingMode ? 0.5f : 1f;
                    modeDrawingButton.Alpha = drawingMode ? 1f : 0.5f;
                    var penVis = drawingMode ? ViewStates.Visible : ViewStates.Gone;
                    penColorButton.Visibility = penVis;
                    penWidthButton.Visibility = penVis;
                    penUndo.Visibility = penVis;
                    penClear.Visibility = penVis;
                    ApplyCanvasBackground();
                }

                modeTextButton.Click += (s, e) => { drawingMode = false; ApplyMode(); };
                modeDrawingButton.Click += (s, e) => { drawingMode = true; ApplyMode(); };
                for (int i = 0; i < swatches.Count; i++)
                {
                    swatches[i].Click += (s, e) => ApplyCanvasBackground();
                }
                ApplyMode();
            }

            // Week day toggles
            var weekDayViews = new List<(TextView View, StickyNoteWeekDays Day)>();
            void UpdateWeekDayBackgrounds()
            {
                foreach (var (dayView, day) in weekDayViews)
                {
                    ApplyWeekDayBackground(activity, dayView, (selectedWeekDays & day) != 0);
                }
            }

            foreach (var (day, labelResId) in WeekDayOrder)
            {
                var dayView = new TextView(activity)
                {
                    Text = activity.GetString(labelResId),
                    Gravity = GravityFlags.Center
                };
                float density = activity.Resources?.DisplayMetrics?.Density ?? 1f;
                int size = (int)(36 * density);
                int margin = (int)(4 * density);
                var lp = new LinearLayout.LayoutParams(size, size);
                lp.SetMargins(margin, margin, margin, margin);
                dayView.LayoutParameters = lp;
                var capturedDay = day;
                dayView.Click += (s, e) =>
                {
                    selectedWeekDays ^= capturedDay;
                    if (selectedWeekDays == StickyNoteWeekDays.None)
                    {
                        selectedWeekDays = capturedDay;
                    }
                    UpdateWeekDayBackgrounds();
                };
                weekDaysRow.AddView(dayView);
                weekDayViews.Add((dayView, day));
            }
            UpdateWeekDayBackgrounds();

            var dialog = new Dialog(activity);
            dialog.SetContentView(view);
            dialog.Show();
            AppLayout.SetPopUpLayout(dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape
                ? AppDimension.PopUpDialogSize.MediumSquare
                : AppDimension.PopUpDialogSize.Medium);
            AppLayout.FitPopUpHeightToContent(dialog, view);

            // Header
            var headerBar = view.FindViewById<AndroidX.ConstraintLayout.Widget.ConstraintLayout>(Resource.Id.constraintLayoutNoteEditHeader);
            headerBar?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

            var headerText = view.FindViewById<TextView>(Resource.Id.textViewNoteEditHeader);
            if (headerText is not null)
            {
                headerText.Text = activity.GetString(isNew ? Resource.String.NotesNew : Resource.String.NotesEdit);
            }

            var closeButton = view.FindViewById<ImageButton>(Resource.Id.imageButtonNoteEditClose);
            if (closeButton is not null)
            {
                closeButton.Click += (s, e) => dialog.Dismiss();
            }

            var saveButton = view.FindViewById<Button>(Resource.Id.buttonNoteSave);
            var cancelButton = view.FindViewById<Button>(Resource.Id.buttonNoteCancel);
            var deleteButton = view.FindViewById<ImageButton>(Resource.Id.imageButtonNoteEditDelete);

            if (saveButton is not null)
            {
                saveButton.Click += async (s, e) =>
                {
                    var subjectText = subjectEdit.Text?.Trim() ?? string.Empty;
                    var bodyText = textEdit.Text?.Trim() ?? string.Empty;

                    if (drawingMode)
                    {
                        if (!drawingView.HasContent)
                        {
                            var res = activity.Resources;
                            var dialogs = new Dialogs(activity);
                            var title = res?.GetString(Resource.String.NotesNew) ?? "Notiz";
                            var message = res?.GetString(Resource.String.NotesEmptyValidation) ?? "Bitte gib einen Betreff oder einen Notiztext ein.";
                            var okLabel = res?.GetString(Resource.String.OK) ?? "OK";
                            await dialogs.MessageBox(title, message, okLabel);
                            return;
                        }

                        using var bmp = drawingView.ExportBitmap();
                        if (bmp is null) return;
                        StickyNoteDrawing.Save(note.Id, bmp);
                        subjectText = string.Empty;
                        bodyText = string.Empty;
                        note.HasDrawing = true;
                    }
                    else
                    {
                        if (note.HasDrawing)
                        {
                            StickyNoteDrawing.Delete(note.Id);
                            note.HasDrawing = false;
                        }

                        if (string.IsNullOrWhiteSpace(subjectText) && string.IsNullOrWhiteSpace(bodyText))
                        {
                            var res = activity.Resources;
                            var dialogs = new Dialogs(activity);
                            var title = res?.GetString(Resource.String.NotesNew) ?? "Notiz";
                            var message = res?.GetString(Resource.String.NotesEmptyValidation) ?? "Bitte gib einen Betreff oder einen Notiztext ein.";
                            var okLabel = res?.GetString(Resource.String.OK) ?? "OK";
                            await dialogs.MessageBox(title, message, okLabel);
                            return;
                        }
                    }

                    note.Subject = subjectText;
                    note.Text = bodyText;
                    note.ShowFrom = showFrom;
                    note.ShowUntil = showUntil;
                    note.IsPinned = pinnedCheck?.Checked == true;
                    note.Color = selectedColor;
                    note.WeekDays = selectedWeekDays;

                    DataPoolStickyNotes.AddOrUpdate(note);
                    onChanged?.Invoke();
                    dialog.Dismiss();
                };
            }

            if (cancelButton is not null)
            {
                cancelButton.Click += (s, e) => dialog.Dismiss();
            }

            if (!isNew && deleteButton is not null)
            {
                deleteButton.Visibility = ViewStates.Visible;
                deleteButton.Click += async (s, e) =>
                {
                    var res = activity.Resources;
                    var dialogs = new Dialogs(activity);
                    var deleteLabel = res?.GetString(Resource.String.NotesDelete) ?? "Löschen";
                    var cancelLabel = res?.GetString(Resource.String.NotesCancel) ?? "Abbrechen";
                    var title = res?.GetString(Resource.String.NotesDelete) ?? "Löschen";
                    var message = res?.GetString(Resource.String.NotesDeleteConfirm) ?? "Notiz wirklich löschen?";

                    var result = await dialogs.QuestionBox(title, message, deleteLabel, cancelLabel);
                    if (result == deleteLabel)
                    {
                        DataPoolStickyNotes.Delete(note.Id);
                        onChanged?.Invoke();
                        dialog.Dismiss();
                    }
                };
            }
        }

        private static void PickDate(Context context, DateTime initial, Action<DateTime> onPicked)
        {
            var picker = new DatePickerDialog(context, (s, e) => onPicked(e.Date),
                initial.Year, initial.Month - 1, initial.Day);
            AppLayout.StylePickerDialog(picker);
            picker.Show();
        }

        private static void ApplySwatchBackground(Context context, View swatch, StickyNoteColor color, bool selected)
        {
            var (fillId, darkId) = StickyNotesAdapter.GetColorResources(color);
            int fill = AndroidX.Core.Content.ContextCompat.GetColor(context, fillId);
            int border = AndroidX.Core.Content.ContextCompat.GetColor(context, darkId);

            var drawable = new GradientDrawable();
            drawable.SetShape(ShapeType.Oval);
            drawable.SetColor(fill);
            float density = context.Resources?.DisplayMetrics?.Density ?? 1f;
            int strokeWidth = (int)((selected ? 4 : 1) * density);
            drawable.SetStroke(strokeWidth, selected
                ? new Android.Graphics.Color(AppLayout.AppStyle?.ColorText.ToArgb() ?? unchecked((int)0xFF000000))
                : new Android.Graphics.Color(border));

            swatch.Background = drawable;
        }

        private static void ApplyWeekDayBackground(Context context, TextView dayView, bool selected)
        {
            float density = context.Resources?.DisplayMetrics?.Density ?? 1f;
            var drawable = new GradientDrawable();
            drawable.SetShape(ShapeType.Oval);
            int accent = AppLayout.AppStyle?.ColorAccentAlternativ.ToArgb() ?? unchecked((int)0xFF3F51B5);
            drawable.SetColor(selected ? accent : Android.Graphics.Color.Transparent.ToArgb());
            int strokeWidth = (int)(1 * density);
            drawable.SetStroke(strokeWidth, new Android.Graphics.Color(accent));
            dayView.Background = drawable;
            dayView.SetTextColor(selected
                ? Android.Graphics.Color.White
                : new Android.Graphics.Color(AppLayout.AppStyle?.ColorText.ToArgb() ?? unchecked((int)0xFF000000)));
        }
    }
}
