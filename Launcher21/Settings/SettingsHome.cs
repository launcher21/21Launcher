using Android.Content;
using Android.Transitions;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using Google.Android.Material.TextField;
using Launcher21.Models.Apps;
using static Launcher21.AppDimension;

namespace Launcher21
{
    public class HomeSettingsDialog
    {
        public event EventHandler<SettingResult>? Closed;
        public event EventHandler<int>? RemoveRequest;

        private readonly SimpleStorage mySettings;
        private readonly int myModuleID;
        private Android.App.Dialog popupDialog = null!;
        private bool isDirty = false;
        private readonly Context myContext;
#pragma warning disable CS0414 // Field is assigned but never used
        private SortableListAlbumAdapter mySortAlbumAdapter = null!;
#pragma warning restore CS0414

        public HomeSettingsDialog(Context context, int moduleID)
        {
            myContext = context;
            myModuleID = moduleID;
            mySettings = new SimpleStorage($"SettingsHome{myModuleID}");
        }

        public void ShowDialog()
        {
            popupDialog = new Android.App.Dialog(myContext);
            popupDialog.SetContentView(Resource.Layout.SettingsHome);
            AppLayout.SetPopUpLayout(popupDialog, AppLayout.AppSize?.Orientation == Android.Content.Res.Orientation.Landscape ? PopUpDialogSize.MediumSquare : PopUpDialogSize.Medium);
            popupDialog.DismissEvent += (s, e) => Closed?.Invoke(this, new SettingResult(myModuleID, isDirty));
            popupDialog.Show();

            AppLayout.AppLayoutApply(popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainSettingsHome)!);
            popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsHomeHeader)?.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);

            if (popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsHomeClose) is { } closeBtn) closeBtn.Click += (s, e) => popupDialog.Dismiss();
            if (popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsHomeRemove) is { } removeBtn) removeBtn.Click += RemoveClick;

            AppLayout.SetTextInputEditTextStyle(popupDialog.FindViewById<TextInputEditText>(Resource.Id.SettingNavTargetsDestination1TextInputEdit)!);
            AppLayout.SetTextInputEditTextStyle(popupDialog.FindViewById<TextInputEditText>(Resource.Id.SettingNavTargetsDestination2TextInputEdit)!);
            AppLayout.SetTextInputEditTextStyle(popupDialog.FindViewById<TextInputEditText>(Resource.Id.SettingNavTargetsDestination3TextInputEdit)!);

            if (popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsHomeClockStateHeader) is { } clockStateHeader) clockStateHeader.Click += ClockStateExpandEvent;
            if (popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsHomeClockStateCollapse) is { } clockStateBtn) clockStateBtn.Click += ClockStateExpandEvent;
            if (popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsHomeAppsHeader) is { } appsHeader) appsHeader.Click += AppsExpandEvent;
            if (popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsHomeAppsCollapse) is { } appsBtn) appsBtn.Click += AppsExpandEvent;
            if (popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsHomeNewsHeader) is { } newsHeader) newsHeader.Click += NewsExpandEvent;
            if (popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsHomeNewsCollapse) is { } newsBtn) newsBtn.Click += NewsExpandEvent;
            if (popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsHomePhotoHeader) is { } photoHeader) photoHeader.Click += PhotoExpandEvent;
            if (popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsHomePhotoCollapse) is { } photoBtn) photoBtn.Click += PhotoExpandEvent;
            if (popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsHomeNotesHeader) is { } notesHeader) notesHeader.Click += NotesExpandEvent;
            if (popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsHomeNotesCollapse) is { } notesBtn) notesBtn.Click += NotesExpandEvent;

            HomeClockStateInit();
            HomeDisplayInit();
            ApplicationsAppDisplayInit();
            ApplicationsAppsInitResetButtons();
            ApplicationsAppDisplayItemsInit();
            ApplicationsAppItemsResizeInit();
            NewsDisplayInit();
            MediaPhotosDisplayInit();
            MediaPhotosDisplayItemsInit();
            MediaPhotosSourceInit();
            popupDialog.FindViewById<Button>(Resource.Id.buttonSettingsDialogFooterClose)?.Click += (_, _) => popupDialog.Dismiss();
            popupDialog.FindViewById<Button>(Resource.Id.buttonHomeRestoreDefaults)?.Click += HomeRestoreDefaultsClick;
            popupDialog.FindViewById<Button>(Resource.Id.buttonHomeRestoreDefaults)?.Click += SettingsFeedback.DefaultsRestored;
            UpdateSummaries();
        }

        private void UpdateSummaries()
        {
            try
            {
                var res = myContext.Resources;
                if (res is null)
                    return;

                string S(int id) => res.GetString(id) ?? string.Empty;
                string OnOff(bool v) => S(v ? Resource.String.On : Resource.String.Off);
                string Join(IEnumerable<string> parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));

                string clockType = mySettings.Get(HomeStartClock.ClockTypeKey, HomeStartClock.ClockTypeDefault) switch
                {
                    1 => S(Resource.String.SettingsHomeClockAnalog),
                    2 => S(Resource.String.SettingsHomeClockRandom),
                    _ => S(Resource.String.SettingsHomeClockDigital)
                };
                var clockParts = new List<string>();
                if (mySettings.Get("HomeDisplayTime", true)) clockParts.Add($"{S(Resource.String.Clock)} ({clockType})");
                if (mySettings.Get("HomeDisplayEvents", true)) clockParts.Add(S(Resource.String.Appointments));
                if (mySettings.Get("HomeDisplayWeather", true)) clockParts.Add(S(Resource.String.Weather));
                SetSummary(Resource.Id.textViewSettingsHomeClockStateSummary, Join(clockParts));

                string sort = mySettings.Get("ApplicationAppsSort", 2) switch
                {
                    0 => S(Resource.String.SettingsHomeSortAlpha),
                    1 => S(Resource.String.SettingsHomeSortUsage),
                    _ => S(Resource.String.SettingsHomeSortUser)
                };
                SetSummary(Resource.Id.textViewSettingsHomeAppsSummary, Join([sort, $"{S(Resource.String.CardSize)}: {SizeLabel(mySettings.Get("ApplicationAppsCardsItemSize", 3))}"]));

                var news = new List<string>();
                if (mySettings.Get("HomeNewsTop", true)) news.Add(S(Resource.String.NewsTop));
                if (mySettings.Get("HomeNewsSport", false)) news.Add(S(Resource.String.NewsSport));
                if (mySettings.Get("HomeNewsPolitics", false)) news.Add(S(Resource.String.NewsPolitics));
                if (mySettings.Get("HomeNewsEconomy", false)) news.Add(S(Resource.String.NewsEconomy));
                if (mySettings.Get("HomeNewsTechnology", false)) news.Add(S(Resource.String.NewsTechnology));
                if (mySettings.Get("HomeNewsPanorama", false)) news.Add(S(Resource.String.NewsPanorama));
                if (mySettings.Get("HomeNewsCulture", false)) news.Add(S(Resource.String.NewsCulture));
                SetSummary(Resource.Id.textViewSettingsHomeNewsSummary, Join(news));

                var photos = new List<string> { S(mySettings.Get("MediaPhotoOrderRandom", true) ? Resource.String.SortRandom : Resource.String.SortByDate) };
                if (mySettings.Get("MediaPhotoCamera", true)) photos.Add(S(Resource.String.PhotoFromCamera));
                if (mySettings.Get("MediaPhotoOther", false)) photos.Add(S(Resource.String.PhotoFromOther));
                if (mySettings.Get("MediaPhotoInternet", true)) photos.Add(S(Resource.String.PhotoFromPexels));
                SetSummary(Resource.Id.textViewSettingsHomePhotoSummary, Join(photos));

                SetSummary(Resource.Id.textViewSettingsHomeNotesSummary, $"{S(Resource.String.HomeNotesForceSingle)}: {OnOff(mySettings.Get("HomeNotesForceSingle", false))}");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private string SizeLabel(int size) => myContext.Resources?.GetString(size switch
        {
            1 => Resource.String.VerySmall,
            2 => Resource.String.Small,
            4 => Resource.String.Large,
            5 => Resource.String.VeryLarge,
            6 => Resource.String.ExtraLarge,
            _ => Resource.String.Medium
        }) ?? string.Empty;

        private void SetSummary(int id, string text)
        {
            if (popupDialog.FindViewById<TextView>(id) is not { } tv)
                return;
            tv.Text = text;
            if (AppLayout.AppStyle is not null)
                tv.SetTextColor(AppLayout.AppStyle.ColorSubText);
        }

        private void HomeRestoreDefaultsClick(object? sender, EventArgs e)
        {
            try
            {
                foreach (var (_, setting) in HomeDisplayCheckBoxes)
                    mySettings.Put(setting.Key, setting.Default);
                mySettings.Put(HomeStartClock.ClockTypeKey, HomeStartClock.ClockTypeDefault);
                for (int slot = 1; slot <= HomeDevicesSlots.SlotCount; slot++) HomeDevicesSlots.SaveSlot(mySettings, slot, string.Empty);
                mySettings.Put(HomeDevicesSlots.AutoAssignedKey, false);
                mySettings.Put("ApplicationAppsSort", 2);
                mySettings.Put("ApplicationAppsCardsItemSize", 3);
                mySettings.Put("ApplicationAppsCardsItemsResize", false);
                mySettings.Put("HomeNewsTop", true);
                foreach (string key in new[] { "HomeNewsSport", "HomeNewsPolitics", "HomeNewsEconomy", "HomeNewsTechnology", "HomeNewsPanorama", "HomeNewsCulture" })
                    mySettings.Put(key, false);
                mySettings.Put("MediaPhotoOrderRandom", true);
                mySettings.Put("MediaPhotoCardsItemSize", 3);
                mySettings.Put("MediaPhotoCamera", true);
                mySettings.Put("MediaPhotoOther", false);
                mySettings.Put("MediaPhotoInternet", true);
                mySettings.Put("MediaPhotoOnlyFavorites", false);

                HomeDisplayInit();
                ApplicationsAppDisplayInit();
                ApplicationsAppDisplayItemsInit();
                ApplicationsAppItemsResizeInit();
                NewsDisplayInit();
                MediaPhotosDisplayInit();
                MediaPhotosDisplayItemsInit();
                MediaPhotosSourceInit();
                UpdateSummaries();
                isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void RemoveClick(object? sender, EventArgs args)
        {
            var myDialogs = new Dialogs(myContext);
            string? myResponse = await myDialogs.QuestionBox(
                myContext.Resources?.GetString(Resource.String.SettingsModule) ?? "",
                myContext.Resources?.GetString(Resource.String.ModuleRemoveQuestion) ?? "",
                myContext.Resources?.GetString(Resource.String.Yes) ?? "",
                myContext.Resources?.GetString(Resource.String.No) ?? "");

            if (myResponse?.Equals(Android.App.Application.Context.Resources?.GetString(Resource.String.Yes), StringComparison.OrdinalIgnoreCase) == true)
            {
                RemoveRequest?.Invoke(this, myModuleID);
                popupDialog.Dismiss();
            }
        }

        private void ClockStateExpandEvent(object? sender, EventArgs args) => ToggleExpandable(
            Resource.Id.linearLayoutSettingsHomeClockStateExpandable,
            Resource.Id.imageButtonSettingsHomeClockStateCollapse);
        private void AppsExpandEvent(object? sender, EventArgs args) => ToggleExpandable(
            Resource.Id.linearLayoutSettingsHomeAppsExpandable,
            Resource.Id.imageButtonSettingsHomeAppsCollapse);
        private void NewsExpandEvent(object? sender, EventArgs args) => ToggleExpandable(
            Resource.Id.linearLayoutSettingsHomeNewsExpandable,
            Resource.Id.imageButtonSettingsHomeNewsCollapse);
        private void PhotoExpandEvent(object? sender, EventArgs args) => ToggleExpandable(
            Resource.Id.linearLayoutSettingsHomePhotoExpandable,
            Resource.Id.imageButtonSettingsHomePhotoCollapse);
        private void NotesExpandEvent(object? sender, EventArgs args) => ToggleExpandable(
            Resource.Id.linearLayoutSettingsHomeNotesExpandable,
            Resource.Id.imageButtonSettingsHomeNotesCollapse);

        private void ToggleExpandable(int layoutId, int buttonId)
        {
            var collapseView = popupDialog.FindViewById<LinearLayout>(layoutId);
            if (collapseView is null) return;
            TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
            if (collapseView.Visibility == ViewStates.Visible)
            {
                collapseView.Visibility = ViewStates.Gone;
                popupDialog.FindViewById<ImageButton>(buttonId)?.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
            }
            else
            {
                collapseView.Visibility = ViewStates.Visible;
                popupDialog.FindViewById<ImageButton>(buttonId)?.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
            }
        }

        private void HomeClockStateInit()
        {
            try
            {
                InitVisibilityButton(Resource.Id.imageButtonSettingsHomeClockStateVisible, "HomeClockState");
                InitVisibilityButton(Resource.Id.imageButtonSettingsHomeAppsVisible, "HomeDisplayApps");
                InitVisibilityButton(Resource.Id.imageButtonSettingsHomeNewsVisible, "HomeDisplayNews");
                InitVisibilityButton(Resource.Id.imageButtonSettingsHomePhotosVisible, "HomeDisplayPhotos");
                InitVisibilityButton(Resource.Id.imageButtonSettingsHomeNotesVisible, "HomeDisplayNotes");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitVisibilityButton(int buttonId, string key)
        {
            if (popupDialog.FindViewById<ImageButton>(buttonId) is not { } button) return;

            UpdateVisibilityButton(button, mySettings.Get(key, true));
            button.Click += (_, _) =>
            {
                var visible = !mySettings.Get(key, true);
                mySettings.Put(key, visible);
                UpdateVisibilityButton(button, visible);
                UpdateSummaries(); isDirty = true;
            };
        }

        private static void UpdateVisibilityButton(ImageButton button, bool visible) =>
            button.SetImageResource(visible ? Resource.Drawable.devicevisible : Resource.Drawable.devicevisibleoff);
        private static readonly Dictionary<int, (string Key, bool Default)> HomeDisplayCheckBoxes = new()
        {
            [Resource.Id.checkBoxHomeDisplayTime] = ("HomeDisplayTime", true),
            [Resource.Id.checkBoxHomeDisplayEvents] = ("HomeDisplayEvents", true),
            [Resource.Id.checkBoxHomeDisplayWeather] = ("HomeDisplayWeather", true),
            [Resource.Id.checkBoxHomeDisplaySunMoon] = ("HomeDisplaySunMoon", true),
            [Resource.Id.checkBoxHomeDisplayNotifications] = ("HomeDisplayNotifications", true),
            [Resource.Id.checkBoxHomeDisplayConnectivity] = ("HomeDisplayConnectivity", true),
            [Resource.Id.checkBoxHomeDisplayHouse] = ("HomeDisplayHouse", false),
            [Resource.Id.checkBoxHomeDisplayDevices] = ("HomeDisplayDevices", false),
            [Resource.Id.checkBoxHomeClockClickStartStandardAlarm] = ("HomeClockClickStartStandardAlarm", false),
            [Resource.Id.checkBoxHomeClockAnalogTicks] = ("HomeClockAnalogTicks", true),
            [Resource.Id.checkBoxHomeNotesForceSingle] = ("HomeNotesForceSingle", false),
        };

        private void HomeDisplayInit()
        {
            try
            {
                foreach (var (id, setting) in HomeDisplayCheckBoxes)
                    SetCheckBox(id, mySettings.Get(setting.Key, setting.Default));

                if (popupDialog.FindViewById<RadioGroup>(Resource.Id.radioGroupHomeClockType) is { } clockType)
                {
                    clockType.Check(mySettings.Get(HomeStartClock.ClockTypeKey, HomeStartClock.ClockTypeDefault) switch
                    {
                        1 => Resource.Id.radioButtonHomeClockAnalog,
                        2 => Resource.Id.radioButtonHomeClockRandom,
                        _ => Resource.Id.radioButtonHomeClockDigital,
                    });
                    clockType.CheckedChange -= HomeClockTypeChanged;
                    clockType.CheckedChange += HomeClockTypeChanged;
                }

                UpdateClockOptionsEnabled();
                HomeDevicesSlotsInit();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static readonly int[] HomeDevicesSlotButtonIds =
        [
            Resource.Id.buttonSettingsHomeDevicesSlot1,
            Resource.Id.buttonSettingsHomeDevicesSlot2,
            Resource.Id.buttonSettingsHomeDevicesSlot3,
        ];

        private void HomeDevicesSlotsInit()
        {
            for (int i = 0; i < HomeDevicesSlotButtonIds.Length; i++)
            {
                if (popupDialog.FindViewById<Button>(HomeDevicesSlotButtonIds[i]) is not { } button) continue;
                button.Click -= HomeDevicesSlotClick;
                button.Click += HomeDevicesSlotClick;
                UpdateHomeDevicesSlotButton(i + 1);
            }
            UpdateHomeDevicesSlotsEnabled();
        }

        private void UpdateHomeDevicesSlotButton(int slot)
        {
            if (popupDialog.FindViewById<Button>(HomeDevicesSlotButtonIds[slot - 1]) is not { } button) return;
            string name = HomeDevicesSlots.GetDisplayName(myContext, mySettings, slot);
            button.Text = string.Format(myContext.GetString(Resource.String.HomeDevicesSlotLabel), slot, name);
        }

        private void UpdateHomeDevicesSlotsEnabled()
        {
            bool on = mySettings.Get("HomeDisplayDevices", false);
            SetEnabled(Resource.Id.textViewSettingsHomeDevicesSlots, on);
            foreach (int id in HomeDevicesSlotButtonIds) SetEnabled(id, on);
        }

        private async void HomeDevicesSlotClick(object? sender, EventArgs e)
        {
            try
            {
                if (sender is not View view) return;
                int slot = Array.IndexOf(HomeDevicesSlotButtonIds, view.Id) + 1;
                if (slot < 1) return;

                if (!await HomeDevicesSlots.PickAsync(myContext, mySettings, slot)) return;
                UpdateHomeDevicesSlotButton(slot);
                isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void HomeClockTypeChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
        {
            try
            {
                mySettings.Put(HomeStartClock.ClockTypeKey,
                    e.CheckedId == Resource.Id.radioButtonHomeClockAnalog ? 1 :
                    e.CheckedId == Resource.Id.radioButtonHomeClockRandom ? 2 : 0);
                UpdateSummaries(); isDirty = true;
                UpdateClockOptionsEnabled();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void UpdateClockOptionsEnabled()
        {
            bool clockOn = mySettings.Get("HomeDisplayTime", true);
            bool analog = mySettings.Get(HomeStartClock.ClockTypeKey, HomeStartClock.ClockTypeDefault) != 0;
            SetEnabled(Resource.Id.radioButtonHomeClockDigital, clockOn);
            SetEnabled(Resource.Id.radioButtonHomeClockAnalog, clockOn);
            SetEnabled(Resource.Id.radioButtonHomeClockRandom, clockOn);
            SetEnabled(Resource.Id.checkBoxHomeClockAnalogTicks, clockOn && analog);
            SetEnabled(Resource.Id.checkBoxHomeClockClickStartStandardAlarm, clockOn);
        }

        private void SetEnabled(int resourceId, bool enabled)
        {
            if (popupDialog.FindViewById(resourceId) is not { } view) return;
            view.Enabled = enabled;
            view.Alpha = enabled ? 1f : 0.4f;
        }

        private void SetCheckBox(int resourceId, bool value)
        {
            if (popupDialog.FindViewById<CheckBox>(resourceId) is not { } cb) return;
            cb.Checked = value;
            cb.CheckedChange -= HomeDisplayChanged;
            cb.CheckedChange += HomeDisplayChanged;
        }

        private void HomeDisplayChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            try
            {
                if (sender is not CheckBox myBox) return;
                if (!HomeDisplayCheckBoxes.TryGetValue(myBox.Id, out var setting)) return;
                mySettings.Put(setting.Key, e.IsChecked);
                UpdateSummaries(); isDirty = true;
                if (myBox.Id == Resource.Id.checkBoxHomeDisplayTime) UpdateClockOptionsEnabled();
                if (myBox.Id == Resource.Id.checkBoxHomeDisplayDevices) UpdateHomeDevicesSlotsEnabled();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ApplicationsAppDisplayInit()
        {
            try
            {
                int mySort = mySettings.Get("ApplicationAppsSort", 2); //0=alphabelical, 1=Usage, 2=user defined
                RadioGroup myGroup = popupDialog.FindViewById<RadioGroup>(Resource.Id.HomeAppsDisplayOptionGroup)!;
                switch (mySort)
                {
                    case 0: myGroup.Check(Resource.Id.HomeAppsDisplayOption1); break;
                    case 1: myGroup.Check(Resource.Id.HomeAppsDisplayOption2); break;
                    default: myGroup.Check(Resource.Id.HomeAppsDisplayOption3); break;
                }
                UpdateAppsSortOptionsEnabled(myGroup.CheckedRadioButtonId);

                //RemoveItem event
                try { myGroup.CheckedChange -= ApplicationsAppDisplayChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                //Add event
                try { myGroup.CheckedChange += ApplicationsAppDisplayChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ApplicationsAppDisplayChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
        {
            try
            {
                switch (e.CheckedId)
                {
                    case Resource.Id.HomeAppsDisplayOption1: mySettings.Put("ApplicationAppsSort", 0); break;
                    case Resource.Id.HomeAppsDisplayOption2: mySettings.Put("ApplicationAppsSort", 1); break;
                    case Resource.Id.HomeAppsDisplayOption3: mySettings.Put("ApplicationAppsSort", 2); break;
                }
                UpdateAppsSortOptionsEnabled(e.CheckedId);
                UpdateSummaries(); isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void UpdateAppsSortOptionsEnabled(int checkedId)
        {
            SetEnabled(Resource.Id.checkBoxAppsSortFavoritesFirst, checkedId == Resource.Id.HomeAppsDisplayOption1);
            SetEnabled(Resource.Id.buttonHomeAppsResetAppsSorting, checkedId == Resource.Id.HomeAppsDisplayOption3);
            SetEnabled(Resource.Id.buttonHomeAppsResetAppsUsage, checkedId == Resource.Id.HomeAppsDisplayOption2);
        }
        private void ApplicationsAppsInitResetButtons()
        {
            try
            {
                popupDialog.FindViewById<Button>(Resource.Id.buttonHomeAppsResetAppsUsage)!.Click += delegate { DataPoolApps.CallsReset(); UpdateSummaries(); isDirty = true; };
                popupDialog.FindViewById<Button>(Resource.Id.buttonHomeAppsResetAppsSorting)!.Click += delegate { DataPoolApps.SortOrderReset(); UpdateSummaries(); isDirty = true; };
                popupDialog.FindViewById<Button>(Resource.Id.buttonHomeAppsResetAppsUsage)!.Click += SettingsFeedback.ResetDone;
                popupDialog.FindViewById<Button>(Resource.Id.buttonHomeAppsResetAppsSorting)!.Click += SettingsFeedback.ResetDone;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ApplicationsAppDisplayItemsInit()
        {
            try
            {
                int mySize = mySettings.Get("ApplicationAppsCardsItemSize", 3);

                SeekBar mySeekShort = popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarHomeAppsItems)!;
                mySeekShort.Progress = mySize;

                string myLabel = "";
                switch (mySize)
                {
                    case 1: myLabel = myContext.Resources!.GetString(Resource.String.VerySmall); break;
                    case 2: myLabel = myContext.Resources!.GetString(Resource.String.Small); break;
                    case 3: myLabel = myContext.Resources!.GetString(Resource.String.Medium); break;
                    case 4: myLabel = myContext.Resources!.GetString(Resource.String.Large); break;
                    case 5: myLabel = myContext.Resources!.GetString(Resource.String.VeryLarge); break;
                    default: myLabel = myContext.Resources!.GetString(Resource.String.Medium); break;
                }

                popupDialog.FindViewById<TextView>(Resource.Id.textViewHomeAppsItems)!.Text = myLabel;

                //RemoveItem event
                try { mySeekShort.ProgressChanged -= ApplicationsAppDisplayItemsChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                //Add event
                try { mySeekShort.ProgressChanged += ApplicationsAppDisplayItemsChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ApplicationsAppDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
        {
            try
            {
                int mySize = e.Progress;
                mySettings.Put("ApplicationAppsCardsItemSize", mySize);

                string myLabel = "";
                switch (mySize)
                {
                    case 1: myLabel = myContext.Resources!.GetString(Resource.String.VerySmall); break;
                    case 2: myLabel = myContext.Resources!.GetString(Resource.String.Small); break;
                    case 3: myLabel = myContext.Resources!.GetString(Resource.String.Medium); break;
                    case 4: myLabel = myContext.Resources!.GetString(Resource.String.Large); break;
                    case 5: myLabel = myContext.Resources!.GetString(Resource.String.VeryLarge); break;
                    default: myLabel = myContext.Resources!.GetString(Resource.String.Medium); break;
                }

                popupDialog.FindViewById<TextView>(Resource.Id.textViewHomeAppsItems)!.Text = myLabel;
                UpdateSummaries(); isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ApplicationsAppItemsResizeInit()
        {
            try
            {
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeAppsItemsResize)!.Checked = mySettings.Get("ApplicationAppsCardsItemsResize", false);
                //RemoveItem event
                try { popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeAppsItemsResize)!.CheckedChange -= ApplicationsAppItemsResizeChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                //Add event
                try { popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeAppsItemsResize)!.CheckedChange += ApplicationsAppItemsResizeChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void ApplicationsAppItemsResizeChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            try
            {
                mySettings.Put("ApplicationAppsCardsItemsResize", e.IsChecked);
                UpdateSummaries(); isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void NewsDisplayInit()
        {
            try
            {
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsTop)!.Checked = mySettings.Get("HomeNewsTop", true);
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsSport)!.Checked = mySettings.Get("HomeNewsSport", false);
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsPolitics)!.Checked = mySettings.Get("HomeNewsPolitics", false);
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsEconomy)!.Checked = mySettings.Get("HomeNewsEconomy", false);
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsTech)!.Checked = mySettings.Get("HomeNewsTechnology", false);
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsPanorama)!.Checked = mySettings.Get("HomeNewsPanorama", false);
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsCulture)!.Checked = mySettings.Get("HomeNewsCulture", false);

                //RemoveItem event
                try
                {
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsTop)!.CheckedChange -= NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsSport)!.CheckedChange -= NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsPolitics)!.CheckedChange -= NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsEconomy)!.CheckedChange -= NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsTech)!.CheckedChange -= NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsPanorama)!.CheckedChange -= NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsCulture)!.CheckedChange -= NewsDisplayChanged;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                //Add event
                try
                {
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsTop)!.CheckedChange += NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsSport)!.CheckedChange += NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsPolitics)!.CheckedChange += NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsEconomy)!.CheckedChange += NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsTech)!.CheckedChange += NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsPanorama)!.CheckedChange += NewsDisplayChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomeNewsCulture)!.CheckedChange += NewsDisplayChanged;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void NewsDisplayChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            try
            {
                if (sender is not CheckBox myBox) return;
                switch (myBox.Id)
                {
                    case Resource.Id.checkBoxHomeNewsTop: mySettings.Put("HomeNewsTop", e.IsChecked); break;
                    case Resource.Id.checkBoxHomeNewsSport: mySettings.Put("HomeNewsSport", e.IsChecked); break;
                    case Resource.Id.checkBoxHomeNewsPolitics: mySettings.Put("HomeNewsPolitics", e.IsChecked); break;
                    case Resource.Id.checkBoxHomeNewsEconomy: mySettings.Put("HomeNewsEconomy", e.IsChecked); break;
                    case Resource.Id.checkBoxHomeNewsTech: mySettings.Put("HomeNewsTechnology", e.IsChecked); break;
                    case Resource.Id.checkBoxHomeNewsPanorama: mySettings.Put("HomeNewsPanorama", e.IsChecked); break;
                    case Resource.Id.checkBoxHomeNewsCulture: mySettings.Put("HomeNewsCulture", e.IsChecked); break;
                }
                UpdateSummaries(); isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }


        //********************** PHOTOS *********************************

        private void MediaPhotosDisplayInit()
        {
            try
            {
                bool mySort = mySettings.Get("MediaPhotoOrderRandom", true);
                RadioGroup myGroup = popupDialog.FindViewById<RadioGroup>(Resource.Id.HomePhotosDisplayOptionGroup)!;
                switch (mySort)
                {
                    case false: myGroup.Check(Resource.Id.HomePhotosDisplayOption1); break;
                    case true: myGroup.Check(Resource.Id.HomePhotosDisplayOption2); break;
                }

                //RemoveItem event
                try { myGroup.CheckedChange -= MediaPhotosDisplayChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                //Add event
                try { myGroup.CheckedChange += MediaPhotosDisplayChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void MediaPhotosDisplayChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
        {
            try
            {
                switch (e.CheckedId)
                {
                    case Resource.Id.HomePhotosDisplayOption1: mySettings.Put("MediaPhotoOrderRandom", false); break;
                    case Resource.Id.HomePhotosDisplayOption2: mySettings.Put("MediaPhotoOrderRandom", true); break;
                }
                UpdateSummaries(); isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void MediaPhotosDisplayItemsInit()
        {
            try
            {
                int mySize = mySettings.Get("MediaPhotoCardsItemSize", 3);

                SeekBar mySeekShort = popupDialog.FindViewById<SeekBar>(Resource.Id.seekBarHomePhotosItems)!;
                mySeekShort.Progress = mySize;

                string myLabel = "";
                switch (mySize)
                {
                    case 1: myLabel = myContext.Resources!.GetString(Resource.String.VerySmall); break;
                    case 2: myLabel = myContext.GetString(Resource.String.Small); break;
                    case 3: myLabel = myContext.GetString(Resource.String.Medium); break;
                    case 4: myLabel = myContext.GetString(Resource.String.Large); break;
                    case 5: myLabel = myContext.GetString(Resource.String.VeryLarge); break;
                    case 6: myLabel = myContext.GetString(Resource.String.ExtraLarge); break;
                    default: myLabel = myContext.GetString(Resource.String.Medium); break;
                }

                popupDialog.FindViewById<TextView>(Resource.Id.textViewHomePhotosItems)!.Text = myLabel;

                try { mySeekShort.ProgressChanged -= MediaPhotosDisplayItemsChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { mySeekShort.ProgressChanged += MediaPhotosDisplayItemsChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void MediaPhotosDisplayItemsChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
        {
            try
            {
                int mySize = e.Progress;
                mySettings.Put("MediaPhotoCardsItemSize", mySize);

                string myLabel = "";
                switch (mySize)
                {
                    case 1: myLabel = myContext.Resources!.GetString(Resource.String.VerySmall); break;
                    case 2: myLabel = myContext.Resources!.GetString(Resource.String.Small); break;
                    case 3: myLabel = myContext.Resources!.GetString(Resource.String.Medium); break;
                    case 4: myLabel = myContext.Resources!.GetString(Resource.String.Large); break;
                    case 5: myLabel = myContext.Resources!.GetString(Resource.String.VeryLarge); break;
                    case 6: myLabel = myContext.Resources!.GetString(Resource.String.ExtraLarge); break;
                    default: myLabel = myContext.Resources!.GetString(Resource.String.Medium); break;
                }

                popupDialog.FindViewById<TextView>(Resource.Id.textViewHomePhotosItems)!.Text = myLabel;
                UpdateSummaries(); isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void MediaPhotosSourceInit()
        {
            try
            {
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosCamera)!.Checked = mySettings.Get("MediaPhotoCamera", true);
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosOther)!.Checked = mySettings.Get("MediaPhotoOther", false);
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosBing)!.Checked = mySettings.Get("MediaPhotoInternet", true);
                popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosOnlyFavorites)!.Checked = mySettings.Get("MediaPhotoOnlyFavorites", false);

                //RemoveItem event
                try
                {
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosCamera)!.CheckedChange -= MediaPhotosSourceChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosOther)!.CheckedChange -= MediaPhotosSourceChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosBing)!.CheckedChange -= MediaPhotosSourceChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosOnlyFavorites)!.CheckedChange -= MediaPhotosSourceChanged;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                //Add event
                try
                {
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosCamera)!.CheckedChange += MediaPhotosSourceChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosOther)!.CheckedChange += MediaPhotosSourceChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosBing)!.CheckedChange += MediaPhotosSourceChanged;
                    popupDialog.FindViewById<CheckBox>(Resource.Id.checkBoxHomePhotosOnlyFavorites)!.CheckedChange += MediaPhotosSourceChanged;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void MediaPhotosSourceChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            try
            {
                if (sender is not CheckBox myBox) return;
                switch (myBox.Id)
                {
                    case Resource.Id.checkBoxHomePhotosCamera: mySettings.Put("MediaPhotoCamera", e.IsChecked); break;
                    case Resource.Id.checkBoxHomePhotosOther: mySettings.Put("MediaPhotoOther", e.IsChecked); break;
                    case Resource.Id.checkBoxHomePhotosBing: mySettings.Put("MediaPhotoInternet", e.IsChecked); break;
                    case Resource.Id.checkBoxHomePhotosOnlyFavorites: mySettings.Put("MediaPhotoOnlyFavorites", e.IsChecked); break;
                }
                UpdateSummaries(); isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

    }
}