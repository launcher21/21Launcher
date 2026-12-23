using Android.App;
using Android.Views;
using Android.Widget;

namespace Launcher21
{
    /// <summary>
    /// Builds and shows the create/edit dialog for a calendar event stored in the
    /// Android calendar provider (styled like <see cref="InfoNotesEditDialog"/>).
    /// </summary>
    internal static class InfoCalendarEditDialog
    {
        private const string StorageGroup = "CalendarEditDialog";
        private const string LastCalendarKey = "LastCalendarId";

        /// <summary>
        /// Shows the editor. Pass <paramref name="existing"/> = <c>null</c> to create a new event
        /// starting at <paramref name="defaultStart"/>. <paramref name="onChanged"/> is invoked
        /// after a successful save or delete.
        /// </summary>
        public static void Show(Activity activity, CalendarEventDetails? existing, DateTime defaultStart, Action<DateTime> onChanged)
        {
            ArgumentNullException.ThrowIfNull(activity);

            bool isNew = existing is null;
            var details = existing ?? new CalendarEventDetails
            {
                Start = defaultStart,
                End = defaultStart.AddHours(1)
            };

            var view = activity.LayoutInflater.Inflate(Resource.Layout.InfoCalendarEditDialog, null);
            if (view is null) return;

            var titleEdit = view.FindViewById<EditText>(Resource.Id.editTextCalendarTitle);
            var locationEdit = view.FindViewById<EditText>(Resource.Id.editTextCalendarLocation);
            var descriptionEdit = view.FindViewById<EditText>(Resource.Id.editTextCalendarDescription);
            var allDayCheck = view.FindViewById<CompoundButton>(Resource.Id.checkBoxCalendarAllDay);
            var startDateText = view.FindViewById<TextView>(Resource.Id.textViewCalendarStartDate);
            var startTimeText = view.FindViewById<TextView>(Resource.Id.textViewCalendarStartTime);
            var endDateText = view.FindViewById<TextView>(Resource.Id.textViewCalendarEndDate);
            var endTimeText = view.FindViewById<TextView>(Resource.Id.textViewCalendarEndTime);
            var startDateButton = view.FindViewById<ImageButton>(Resource.Id.buttonCalendarStartDate);
            var startTimeButton = view.FindViewById<ImageButton>(Resource.Id.buttonCalendarStartTime);
            var endDateButton = view.FindViewById<ImageButton>(Resource.Id.buttonCalendarEndDate);
            var endTimeButton = view.FindViewById<ImageButton>(Resource.Id.buttonCalendarEndTime);

            if (titleEdit is null || locationEdit is null || descriptionEdit is null || allDayCheck is null ||
                startDateText is null || startTimeText is null || endDateText is null || endTimeText is null ||
                startDateButton is null || startTimeButton is null || endDateButton is null || endTimeButton is null)
            {
                return;
            }

            var start = details.Start;
            var end = details.End;
            bool allDay = details.AllDay;

            titleEdit.Text = details.Title;
            locationEdit.Text = details.Location;
            descriptionEdit.Text = details.Description;

            var calendarRow = view.FindViewById<LinearLayout>(Resource.Id.linearLayoutCalendarSelect);
            var calendars = CalendarEventEditor.GetWritableCalendars();
            if (isNew && calendars.Count == 0 && CalendarEventEditor.CreateLocalCalendar())
            {
                calendars = CalendarEventEditor.GetWritableCalendars();
            }
            SelectionField? calendarField = null;
            {
                long preferredId = isNew
                    ? (long.TryParse(new SimpleStorage(StorageGroup).Get(LastCalendarKey, string.Empty), out var lastId) ? lastId : 0)
                    : details.CalendarId;
                int selectedIndex = calendars.FindIndex(c => c.Id == preferredId);

                calendarField = SelectionField.Bind(activity, view, Resource.Id.spinnerCalendarSelect, Resource.Id.spinnerCalendarSelectButton,
                    activity.GetString(Resource.String.Calendar) ?? string.Empty, calendars.Select(c => c.ToString() ?? string.Empty).ToArray(), Math.Max(0, selectedIndex), _ => { });

                if (calendarRow is not null && (calendars.Count == 0 || (!isNew && selectedIndex < 0)))
                {
                    calendarRow.Visibility = ViewStates.Gone;
                }
            }

            string[] repeatRules = [string.Empty, "FREQ=DAILY", "FREQ=WEEKLY", "FREQ=MONTHLY", "FREQ=YEARLY"];
            var repeatLabels = new List<string>
            {
                activity.GetString(Resource.String.CalendarRepeatNone) ?? string.Empty,
                activity.GetString(Resource.String.CalendarRepeatDaily) ?? string.Empty,
                activity.GetString(Resource.String.CalendarRepeatWeekly) ?? string.Empty,
                activity.GetString(Resource.String.CalendarRepeatMonthly) ?? string.Empty,
                activity.GetString(Resource.String.CalendarRepeatYearly) ?? string.Empty
            };
            int repeatIndex = GetSimpleRepeatIndex(details.RRule, repeatRules);
            bool hasCustomRule = repeatIndex < 0;
            if (hasCustomRule)
            {
                repeatLabels.Add(activity.GetString(Resource.String.CalendarRepeatCustom) ?? string.Empty);
                repeatIndex = repeatLabels.Count - 1;
            }
            int originalRepeatIndex = repeatIndex;
            var repeatField = SelectionField.Bind(activity, view, Resource.Id.spinnerCalendarRepeat, Resource.Id.spinnerCalendarRepeatButton,
                activity.GetString(Resource.String.CalendarRepeat) ?? string.Empty, [.. repeatLabels], repeatIndex, _ => { });

            void UpdateUi()
            {
                startDateText.Text = $"{start:ddd}, {start:d}";
                endDateText.Text = $"{end:ddd}, {end:d}";
                var timeFormat = Android.Text.Format.DateFormat.GetTimeFormat(activity);
                startTimeText.Text = timeFormat.Format(new Java.Util.Date(new DateTimeOffset(start).ToUnixTimeMilliseconds()));
                endTimeText.Text = timeFormat.Format(new Java.Util.Date(new DateTimeOffset(end).ToUnixTimeMilliseconds()));
                var timeVisibility = allDay ? ViewStates.Gone : ViewStates.Visible;
                startTimeText.Visibility = timeVisibility;
                endTimeText.Visibility = timeVisibility;
                startTimeButton.Visibility = timeVisibility;
                endTimeButton.Visibility = timeVisibility;
            }

            void SetStart(DateTime newStart)
            {
                var duration = end - start;
                start = newStart;
                end = start + duration;
                UpdateUi();
            }

            void SetEnd(DateTime newEnd)
            {
                end = newEnd < start ? start : newEnd;
                UpdateUi();
            }

            allDayCheck.Checked = allDay;
            UpdateUi();

            allDayCheck.CheckedChange += (s, e) =>
            {
                allDay = allDayCheck.Checked;
                UpdateUi();
            };

            startDateText.Click += (s, e) => startDateButton.PerformClick();
            endDateText.Click += (s, e) => endDateButton.PerformClick();
            startTimeText.Click += (s, e) => startTimeButton.PerformClick();
            endTimeText.Click += (s, e) => endTimeButton.PerformClick();
            startDateButton.Click += (s, e) => PickDate(activity, start, d => SetStart(d.Date + start.TimeOfDay));
            endDateButton.Click += (s, e) => PickDate(activity, end, d => SetEnd(d.Date + end.TimeOfDay));
            startTimeButton.Click += (s, e) => PickTime(activity, start, t => SetStart(start.Date + t));
            endTimeButton.Click += (s, e) => PickTime(activity, end, t => SetEnd(end.Date + t));

            var dialog = new Dialog(activity);
            dialog.SetContentView(view);
            dialog.Show();
            AppLayout.SetPopUpLayout(dialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape
                ? AppDimension.PopUpDialogSize.MediumSquare
                : AppDimension.PopUpDialogSize.Medium);
            AppLayout.FitPopUpHeightToContent(dialog, view);

            var headerBar = view.FindViewById<AndroidX.ConstraintLayout.Widget.ConstraintLayout>(Resource.Id.constraintLayoutCalendarEditHeader);
            headerBar?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

            var headerText = view.FindViewById<TextView>(Resource.Id.textViewCalendarEditHeader);
            if (headerText is not null)
            {
                headerText.Text = activity.GetString(isNew ? Resource.String.CalendarEventNew : Resource.String.CalendarEventEdit);
            }

            view.FindViewById<ImageButton>(Resource.Id.imageButtonCalendarEditClose)!.Click += (s, e) => dialog.Dismiss();
            view.FindViewById<Button>(Resource.Id.buttonCalendarCancel)!.Click += (s, e) => dialog.Dismiss();

            view.FindViewById<Button>(Resource.Id.buttonCalendarSave)!.Click += async (s, e) =>
            {
                var titleText = titleEdit.Text?.Trim() ?? string.Empty;
                var dialogs = new Dialogs(activity);
                var okLabel = activity.GetString(Resource.String.OK);

                if (string.IsNullOrWhiteSpace(titleText))
                {
                    await dialogs.MessageBox(activity.GetString(isNew ? Resource.String.CalendarEventNew : Resource.String.CalendarEventEdit),
                        activity.GetString(Resource.String.CalendarEventTitleRequired), okLabel);
                    return;
                }

                details.Title = titleText;
                details.Location = locationEdit.Text?.Trim() ?? string.Empty;
                details.Description = descriptionEdit.Text?.Trim() ?? string.Empty;
                details.AllDay = allDay;
                details.Start = allDay ? start.Date : start;
                details.End = allDay ? end.Date : (end > start ? end : start.AddHours(1));

                int selectedRepeat = repeatField?.SelectedIndex ?? repeatIndex;
                if (selectedRepeat != originalRepeatIndex && selectedRepeat >= 0 && selectedRepeat < repeatRules.Length)
                {
                    details.RRule = repeatRules[selectedRepeat];
                }

                if (calendarField is not null && calendars.Count > 0 && calendarRow?.Visibility != ViewStates.Gone)
                {
                    details.CalendarId = calendars[Math.Max(0, calendarField.SelectedIndex)].Id;
                }

                if (CalendarEventEditor.Save(details))
                {
                    if (isNew && details.CalendarId > 0)
                    {
                        new SimpleStorage(StorageGroup).Put(LastCalendarKey, details.CalendarId.ToString());
                    }
                    onChanged?.Invoke(details.Start.Date);
                    dialog.Dismiss();
                }
                else
                {
                    await dialogs.MessageBox(activity.GetString(Resource.String.Calendar),
                        activity.GetString(Resource.String.CalendarSaveFail), okLabel);
                }
            };

            var deleteButton = view.FindViewById<ImageButton>(Resource.Id.imageButtonCalendarEditDelete);
            if (!isNew && deleteButton is not null)
            {
                deleteButton.Visibility = ViewStates.Visible;
                deleteButton.Click += async (s, e) =>
                {
                    var dialogs = new Dialogs(activity);
                    var deleteLabel = activity.GetString(Resource.String.NotesDelete);
                    var cancelLabel = activity.GetString(Resource.String.NotesCancel);

                    var result = await dialogs.QuestionBox(deleteLabel,
                        activity.GetString(Resource.String.CalendarEventDeleteConfirm), deleteLabel, cancelLabel);
                    if (result != deleteLabel) return;

                    if (CalendarEventEditor.Delete(details.EventId))
                    {
                        onChanged?.Invoke(details.Start.Date);
                        dialog.Dismiss();
                    }
                    else
                    {
                        await dialogs.MessageBox(activity.GetString(Resource.String.Calendar),
                            activity.GetString(Resource.String.CalendarDeleteFail), activity.GetString(Resource.String.OK));
                    }
                };
            }
        }

        /// <summary>
        /// Maps an RRULE to a simple option index. Rules from e.g. Google ("FREQ=YEARLY;WKST=SU",
        /// "FREQ=YEARLY;BYMONTH=3;BYMONTHDAY=5") count as simple; INTERVAL/COUNT/UNTIL/multi-values are custom (-1).
        /// </summary>
        private static int GetSimpleRepeatIndex(string rrule, string[] repeatRules)
        {
            if (string.IsNullOrWhiteSpace(rrule)) return 0;

            string? freq = null;
            foreach (var part in rrule.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var kv = part.Split('=', 2);
                if (kv.Length != 2) return -1;
                var key = kv[0].ToUpperInvariant();
                var value = kv[1].ToUpperInvariant();

                switch (key)
                {
                    case "FREQ": freq = value; break;
                    case "WKST": break;
                    case "INTERVAL" when value == "1": break;
                    case "BYMONTH" or "BYMONTHDAY" when !value.Contains(','): break;
                    case "BYDAY" when !value.Contains(',') && value.Length == 2: break;
                    default: return -1;
                }
            }

            return freq is null ? -1 : Array.IndexOf(repeatRules, "FREQ=" + freq);
        }

        private static void PickDate(Android.Content.Context context, DateTime initial, Action<DateTime> onPicked)
        {
            var picker = new DatePickerDialog(context, (s, e) => onPicked(e.Date),
                initial.Year, initial.Month - 1, initial.Day);
            AppLayout.StylePickerDialog(picker);
            picker.Show();
        }

        private static void PickTime(Android.Content.Context context, DateTime initial, Action<TimeSpan> onPicked)
        {
            var picker = new TimePickerDialog(context,
                (s, e) => onPicked(new TimeSpan(e.HourOfDay, e.Minute, 0)),
                initial.Hour, initial.Minute, Android.Text.Format.DateFormat.Is24HourFormat(context));
            AppLayout.StylePickerDialog(picker);
            picker.Show();
        }
    }
}
