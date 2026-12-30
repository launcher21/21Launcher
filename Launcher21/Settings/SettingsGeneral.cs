using Android.App;
using Android.Content;
using Android.OS;
using Android.Transitions;
using Android.Util;
using Android.Views;
using Android.Widget;
using AndroidX.ConstraintLayout.Widget;
using Launcher21.AndroidAuto;
using Launcher21.Layout;
using Launcher21.Models.Apps;

namespace Launcher21
{
    public partial class SettingsGeneral : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler? LayoutReloadRequest;
        public event EventHandler? DialogRefreshRequest;
        public event EventHandler? KeepScreenOnTimesChanged;
        public event EventHandler? RestartRequest;
        public event EventHandler? CloseRequest;
        public event EventHandler<AppLayout.AppModeValue>? ThemeEditorRequest;

        public AppLayout.AppModeSettingsValue appModeOnOpen { get; private set; }
        public bool modeChangedBySettingDialog { get; private set; } = false;
        public bool isDirty { get; private set; } = false;
        public bool needsLayoutRefresh { get; private set; } = false;
        public bool isRestartRequired { get; private set; } = false;

        private View myView = null!;
        private string curMode = "";
        private Context myContext;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public SettingsGeneral() { myContext = Android.App.Application.Context; }

        public SettingsGeneral(Context context)
        {
            myContext = context;
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            myView = inflater.Inflate(Resource.Layout.SettingsGeneral, null)!;
            Init();
            return myView;
        }

        public override void OnResume()
        {
            base.OnResume();
            UpdateSummaries();
        }

        private void Init()
        {
            SetLayout();
            if (myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsGeneralModeHeader) is { } modeHeader) modeHeader.Click += ModeExpandEvent;
            if (myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseMode) is { } modeBtn) modeBtn.Click += ModeExpandEvent;
            if (myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsGeneralDisplayHeader) is { } displayHeader) displayHeader.Click += DisplayExpandEvent;
            if (myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseDisplay) is { } displayBtn) displayBtn.Click += DisplayExpandEvent;
            if (myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsGeneralBehaviorHeader) is { } behaviorHeader) behaviorHeader.Click += SwitchSpeedExpandEvent;
            if (myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseBehavior) is { } behaviorBtn) behaviorBtn.Click += SwitchSpeedExpandEvent;
            if (myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsGeneralAppsLaunchHeader) is { } appsHeader) appsHeader.Click += AppsLaunchExpandEvent;
            if (myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseAppsLaunch) is { } appsBtn) appsBtn.Click += AppsLaunchExpandEvent;
            if (myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsGeneralAlarmHeader) is { } alarmHeader) alarmHeader.Click += AlarmExpandEvent;
            if (myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseAlarm) is { } alarmBtn) alarmBtn.Click += AlarmExpandEvent;
            if (myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsGeneralPermissionsHeader) is { } permHeader) permHeader.Click += PermissionsExpandEvent;
            if (myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapsePermissions) is { } permBtn) permBtn.Click += PermissionsExpandEvent;
            if (myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsGeneralTransferHeader) is { } transferHeader) transferHeader.Click += TransferExpandEvent;
            if (myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseTransfer) is { } transferBtn) transferBtn.Click += TransferExpandEvent;
            if (myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsGeneralResetHeader) is { } resetHeader) resetHeader.Click += ResetExpandEvent;
            if (myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseReset) is { } resetBtn) resetBtn.Click += ResetExpandEvent;

            string myMode = AppLayout.storageUserSettings!.Get("LayoutMode", "light").ToLower();
            switch (myMode)
            {
                case "light": appModeOnOpen = AppLayout.AppModeSettingsValue.light; break;
                case "dark": appModeOnOpen = AppLayout.AppModeSettingsValue.dark; break;
                case "autosystem": appModeOnOpen = AppLayout.AppModeSettingsValue.autosystem; break;
                case "autolight": appModeOnOpen = AppLayout.AppModeSettingsValue.autolight; break;
            }

            ThemeEditorButtonInit();
            ModeInit();
            GeneralBrightnessSensitivityInit();
            GeneralBehaviorChecksInit();
            GeneralTabsInit();
            GeneralKeepScreenOnInitTime();
            GeneralSpeedInit();
            GeneralUnitSystemInit();
            GeneralAppslaunchModeInit();
            GeneralQuickLaunchCountInit();
            GeneralAppSettingsInit();
            GeneralLauncherSettingInit();
            GeneralAlarmSnoozeInit();
            GeneralNotificationSettingInit();
            GeneralNotificationCreateSettingInit();
            GeneralBatteryOptimizationInit();
            TransferButtonsInit();
            ResetButtonsInit();
            UpdateSummaries();
        }

        /// <summary>
        /// Shows the current values of each section in its header so they are visible while collapsed.
        /// </summary>
        private void UpdateSummaries()
        {
            try
            {
                if (myView is null || AppLayout.storageUserSettings is null)
                    return;

                string CheckedText(int groupId)
                {
                    var group = myView.FindViewById<RadioGroup>(groupId);
                    return group is not null && myView.FindViewById<RadioButton>(group.CheckedRadioButtonId) is { } rb ? rb.Text ?? "" : "";
                }

                string unit = myView.FindViewById<TextView>(Resource.Id.spinnerGeneralUnitSystem)?.Text ?? "";
                int speed = AppLayout.storageUserSettings.Get("LayoutSwitchSpeed", 30);
                string speedText = speed == 0 ? myContext.Resources?.GetText(Resource.String.Off) ?? "0" : $"{speed} s";
                int snooze = AppLayout.storageUserSettings.Get("TimeAlarmSnooze", 3);

                string Label(int resId) => myContext.Resources?.GetText(resId) ?? "";

                SetSummary(Resource.Id.textViewSettingsGeneralModeSummary, CheckedText(Resource.Id.ModeOptionGroup));
                string tabsText = !TabSettings.Show
                    ? $"{Label(Resource.String.ShowTabs)}: {Label(Resource.String.Off)}"
                    : TabSettings.HideSingle
                        ? $"{Label(Resource.String.ShowTabs)} · {Label(Resource.String.TabsHideSingle)}"
                        : Label(Resource.String.ShowTabs);
                SetSummary(Resource.Id.textViewSettingsGeneralDisplaySummary, $"{tabsText} · {Label(Resource.String.WeatherUnitSystem)}: {unit}");
                SetSummary(Resource.Id.textViewSettingsGeneralBehaviorSummary, $"{Label(Resource.String.SettingsSwitchSpeed)}: {speedText}");
                bool isTabletDevice = AppLayout.AppSize is null || AppLayout.AppSize.IsTablet;
                string quickPortrait = myView.FindViewById<TextView>(Resource.Id.SettingGeneralTextViewQuickLaunchPortrait)?.Text ?? string.Empty;
                SetSummary(Resource.Id.textViewSettingsGeneralAppsLaunchSummary, isTabletDevice
                    ? CheckedText(Resource.Id.AppsLaunchModeOptionGroup)
                    : $"{Label(Resource.String.SettingsQuickLaunchAppsPortrait)}: {quickPortrait}");
                SetSummary(Resource.Id.textViewSettingsGeneralAlarmSummary, $"{Label(Resource.String.AlarmSnooze)} {snooze} {Label(Resource.String.Minutes)}");

                string YesNo(bool value) => Label(value ? Resource.String.Yes : Resource.String.No);
                bool isLauncher = AppLayout.isThisTheLauncher();
                bool notifications = PermissionCheck.NotificationAccessHelper.HasNotificationAccess(myContext);
                bool battery = PermissionCheck.PermissionManager.IsIgnoringBatteryOptimizations();
                SetSummary(Resource.Id.textViewSettingsGeneralPermissionsSummary,
                    $"{Label(Resource.String.SettingsPermissionsLauncher)}: {YesNo(isLauncher)} · {Label(Resource.String.SettingsPermissionsNotifications)}: {YesNo(notifications)} · {Label(Resource.String.SettingsPermissionsBattery)}: {Label(battery ? Resource.String.Off : Resource.String.On)}");
                SetSummary(Resource.Id.textViewSettingsGeneralTransferSummary, Label(Resource.String.TransferSummary));
                SetSummary(Resource.Id.textViewSettingsGeneralResetSummary, Label(Resource.String.SettingsResetSummary));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetSummary(int id, string text)
        {
            if (myView.FindViewById<TextView>(id) is not { } tv)
                return;
            tv.Text = text;
            if (AppLayout.AppStyle is not null)
                tv.SetTextColor(AppLayout.AppStyle.ColorSubText);
        }

        private void GeneralUnitSystemInit()
        {
            var displayNames = new[]
            {
                myContext.Resources?.GetString(Resource.String.WeatherUnitMetric)   ?? UnitsService.UnitSystemMetric,
                myContext.Resources?.GetString(Resource.String.WeatherUnitImperial) ?? UnitsService.UnitSystemImperial
            };

            int index = Array.IndexOf(UnitsService.UnitSystems, UnitsService.GetUnitSystem());

            SelectionField.Bind(myContext, myView, Resource.Id.spinnerGeneralUnitSystem, Resource.Id.spinnerGeneralUnitSystemButton,
                myContext.Resources?.GetString(Resource.String.WeatherUnitSystem) ?? "", displayNames, Math.Max(0, index), position =>
            {
                if (position < 0 || position >= UnitsService.UnitSystems.Length) return;
                var newUnit = UnitsService.UnitSystems[position];
                if (newUnit == UnitsService.GetUnitSystem()) return;
                UnitsService.SetUnitSystem(newUnit);
                Launcher21.Models.Devices.DataPoolDevices.RefreshSensorDisplays();
                DataPoolWeather.Invalidate();
                _ = DataPoolWeather.Init(forceInit: true);
                isDirty = true;
                needsLayoutRefresh = true;
                UpdateSummaries();
            });
        }

        private void ThemeEditorButtonInit()
        {
            try
            {
                if (myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneral) is not { } container)
                    return;

                var button = new Button(myContext) { Text = myContext.Resources?.GetString(Resource.String.ThemeEditor) ?? "Design" };
                button.Click += (_, _) =>
                {
                    var startMode = AppLayout.AppStyle?.StyleMode ?? AppLayout.AppModeValue.light;
                    ThemeEditorRequest?.Invoke(this, startMode);
                };
                AppLayout.SetButtonStyle(button);
                var frame = new AnimatedBorderFrame(myContext);
                frame.AddView(button, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                var frameLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                frameLp.SetMargins(0, AppLayout.DpToPixel(15), 0, AppLayout.DpToPixel(15));
                container.AddView(frame, 0, frameLp);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ModeExpandEvent(object? sender, EventArgs args)
        {
            try
            {
                LinearLayout collapseView = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneralModeExpandable)!;
                if (collapseView.Visibility == ViewStates.Visible)
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Gone;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseMode)?.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
                }
                else
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Visible;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseMode)?.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void DisplayExpandEvent(object? sender, EventArgs args)
        {
            try
            {
                LinearLayout collapseView = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneralDisplayExpandable)!;
                bool visible = collapseView.Visibility == ViewStates.Visible;
                TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                collapseView.Visibility = visible ? ViewStates.Gone : ViewStates.Visible;
                myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseDisplay)?.Animate()?.Rotation(visible ? 180f : 0f)?.SetDuration(500)?.Start();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralTabsInit()
        {
            try
            {
                if (myView.FindViewById<CheckBox>(Resource.Id.checkBoxGeneralTabsShow) is { } show)
                {
                    show.CheckedChange -= GeneralTabsChanged;
                    show.Checked = TabSettings.Show;
                    show.CheckedChange += GeneralTabsChanged;
                }
                if (myView.FindViewById<CheckBox>(Resource.Id.checkBoxGeneralTabsHideSingle) is { } single)
                {
                    single.CheckedChange -= GeneralTabsChanged;
                    single.Checked = TabSettings.HideSingle;
                    single.CheckedChange += GeneralTabsChanged;
                }
                if (myView.FindViewById<CheckBox>(Resource.Id.checkBoxGeneralTabsHint) is { } hint)
                {
                    hint.CheckedChange -= GeneralTabsChanged;
                    hint.Checked = TabSettings.Hint;
                    hint.CheckedChange += GeneralTabsChanged;
                }
                if (myView.FindViewById<CheckBox>(Resource.Id.checkBoxGeneralMenuQuickSettings) is { } quick)
                {
                    quick.CheckedChange -= GeneralTabsChanged;
                    quick.Checked = TabSettings.MenuQuickSettings;
                    quick.CheckedChange += GeneralTabsChanged;
                }
                UpdateTabsDependentState();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralTabsChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            try
            {
                if (sender is not CheckBox cb || AppLayout.storageUserSettings is null) return;
                string key = cb.Id == Resource.Id.checkBoxGeneralTabsShow ? TabSettings.ShowKey
                    : cb.Id == Resource.Id.checkBoxGeneralTabsHint ? TabSettings.HintKey
                    : cb.Id == Resource.Id.checkBoxGeneralMenuQuickSettings ? TabSettings.MenuQuickSettingsKey
                    : TabSettings.HideSingleKey;
                AppLayout.storageUserSettings.Put(key, e.IsChecked);
                UpdateTabsDependentState();
                UpdateSummaries();
                isDirty = true;
                needsLayoutRefresh = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void UpdateTabsDependentState()
        {
            if (myView.FindViewById<CheckBox>(Resource.Id.checkBoxGeneralTabsHideSingle) is { } single)
            {
                single.Enabled = TabSettings.Show;
                single.Alpha = TabSettings.Show ? 1f : 0.4f;
            }
            if (myView.FindViewById<CheckBox>(Resource.Id.checkBoxGeneralTabsHint) is { } hint)
            {
                hint.Enabled = !TabSettings.Show;
                hint.Alpha = !TabSettings.Show ? 1f : 0.4f;
            }
        }

        private void SwitchSpeedExpandEvent(object? sender, EventArgs args)
        {
            try
            {
                LinearLayout collapseView = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneralSwitchSpeedExpandable)!;
                if (collapseView.Visibility == ViewStates.Visible)
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Gone;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseBehavior)?.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
                }
                else
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Visible;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseBehavior)?.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void AppsLaunchExpandEvent(object? sender, EventArgs args)
        {
            try
            {
                LinearLayout collapseView = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneralAppsLaunchExpandable)!;
                if (collapseView.Visibility == ViewStates.Visible)
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Gone;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseAppsLaunch)?.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
                }
                else
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Visible;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseAppsLaunch)?.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void AlarmExpandEvent(object? sender, EventArgs args)
        {
            try
            {
                LinearLayout collapseView = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneralAlarmExpandable)!;
                if (collapseView.Visibility == ViewStates.Visible)
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Gone;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseAlarm)?.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
                }
                else
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Visible;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseAlarm)?.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void PermissionsExpandEvent(object? sender, EventArgs args)
        {
            try
            {
                LinearLayout collapseView = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneralPermissionsExpandable)!;
                if (collapseView.Visibility == ViewStates.Visible)
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Gone;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapsePermissions)?.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
                }
                else
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Visible;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapsePermissions)?.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void TransferExpandEvent(object? sender, EventArgs args)
        {
            try
            {
                LinearLayout collapseView = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneralTransferExpandable)!;
                bool collapse = collapseView.Visibility == ViewStates.Visible;
                TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                collapseView.Visibility = collapse ? ViewStates.Gone : ViewStates.Visible;
                myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseTransfer)?.Animate()?.Rotation(collapse ? 180f : 0f)?.SetDuration(500)?.Start();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void ResetExpandEvent(object? sender, EventArgs args)
        {
            try
            {
                LinearLayout collapseView = myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneralResetExpandable)!;
                if (collapseView.Visibility == ViewStates.Visible)
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Gone;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseReset)?.Animate()?.Rotation(180f)?.SetDuration(500)?.Start();
                }
                else
                {
                    TransitionManager.BeginDelayedTransition(collapseView, new AutoTransition());
                    collapseView.Visibility = ViewStates.Visible;
                    myView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsGeneralCollapseReset)?.Animate()?.Rotation(0f)?.SetDuration(500)?.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetLayout()
        {
            try
            {
                AppLayout.AppLayoutApply(myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutSettingsGeneralMain)!);
                //myView.Window.SetBackgroundDrawableResource(Resource.Icon.Blank);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ModeInit()
        {
            try
            {
                curMode = AppLayout.storageUserSettings!.Get("LayoutMode", "dark").ToLower();
                RadioGroup myGroup = myView.FindViewById<RadioGroup>(Resource.Id.ModeOptionGroup)!;

                //RemoveItem event
                try { myGroup.CheckedChange -= ModeSelectionChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                switch (curMode)
                {
                    case "light": myGroup.Check(Resource.Id.ModeOption1); break;
                    case "dark": myGroup.Check(Resource.Id.ModeOption2); break;
                    case "autosystem": myGroup.Check(Resource.Id.ModeOption3); break;
                    case "autolight": myGroup.Check(Resource.Id.ModeOption4); break;
                }

                //Add event
                try { myGroup.CheckedChange += ModeSelectionChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ModeSelectionChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
        {
            try
            {
                string newMode = "";
                switch (e.CheckedId)
                {
                    case Resource.Id.ModeOption1: newMode = "light"; break;
                    case Resource.Id.ModeOption2: newMode = "dark"; break;
                    case Resource.Id.ModeOption3: newMode = "autosystem"; break;
                    case Resource.Id.ModeOption4: newMode = "autolight"; break;
                }
                if (curMode != newMode)
                {
                    curMode = newMode;
                    AppLayout.storageUserSettings!.Put("LayoutMode", newMode);
                    modeChangedBySettingDialog = false;
                    UpdateSummaries();
                    LayoutReloadRequest?.Invoke(this, EventArgs.Empty);
                    //LayoutChange();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralBrightnessSensitivityInit()
        {
            try
            {
                SeekBar seekSensitivity = myView.FindViewById<SeekBar>(Resource.Id.SettingGeneralSeekBarModeAutoLightSensitivity)!;
                int mySensitivity = AppLayout.storageUserSettings!.Get("LayoutBrightnessSensitivity", 50);
                mySensitivity = mySensitivity / 10;
                seekSensitivity.Progress = mySensitivity;
                myView.FindViewById<TextView>(Resource.Id.SettingGeneralTextViewModeAutoLightSensitivity)!.Text = mySensitivity.ToString();

                //RemoveItem event
                try { seekSensitivity.ProgressChanged -= GeneralBrightnessSensitivityInitChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                //Add event
                try { seekSensitivity.ProgressChanged += GeneralBrightnessSensitivityInitChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralBrightnessSensitivityInitChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
        {
            try
            {
                switch (e.SeekBar!.Id)
                {
                    case Resource.Id.SettingGeneralSeekBarModeAutoLightSensitivity:
                        myView.FindViewById<TextView>(Resource.Id.SettingGeneralTextViewModeAutoLightSensitivity)!.Text = (e.Progress).ToString();
                        AppLayout.storageUserSettings!.Put("LayoutBrightnessSensitivity", e.Progress * 10);
                        break;
                }
                needsLayoutRefresh = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }


        private void RaiseLayoutChangeEvent()
        {
            try
            {
                AppLayout.ClearStyleCache();
                ModeInit();
                SetLayout();
                DialogRefreshRequest?.Invoke(this, EventArgs.Empty);
                needsLayoutRefresh = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralBehaviorChecksInit()
        {
            try
            {
                if (myView is null || AppLayout.storageUserSettings is null)
                    return;

                var checkBoxHomeToHome = myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxHomeToHome);
                if (checkBoxHomeToHome is not null)
                    checkBoxHomeToHome.Checked = AppLayout.storageUserSettings.Get("HomeToHome", false);

                var checkBoxHomeOnInactivity = myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxHomeOnInactivity);
                if (checkBoxHomeOnInactivity is not null)
                    checkBoxHomeOnInactivity.Checked = AppLayout.storageUserSettings.Get("HomeOnInactivity", false);

                var checkBoxKeepScreenOn = myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxKeepScreenOn);
                if (checkBoxKeepScreenOn is not null)
                    checkBoxKeepScreenOn.Checked = AppLayout.storageUserSettings.Get("KeepScreenOn", false);

                var checkBoxKeepScreenOnPlugged = myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxKeepScreenOnOnlyPlugged);
                if (checkBoxKeepScreenOnPlugged is not null)
                    checkBoxKeepScreenOnPlugged.Checked = AppLayout.storageUserSettings.Get("KeepScreenOnOnlyPlugged", true);

                var checkBoxDoRotate = myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxDoRotate);
                if (checkBoxDoRotate is not null)
                    checkBoxDoRotate.Checked = AppLayout.storageUserSettings.Get("DoRotate", true);

                //RemoveItem event
                try
                {
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxHomeToHome)?.CheckedChange -= GeneralBehaviorChecksChanged;
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxHomeOnInactivity)?.CheckedChange -= GeneralBehaviorChecksChanged;
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxDoRotate)?.CheckedChange -= GeneralBehaviorChecksChanged;
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxKeepScreenOn)?.CheckedChange -= GeneralBehaviorChecksChanged;
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxKeepScreenOnOnlyPlugged)?.CheckedChange -= GeneralBehaviorChecksChanged;
                    myView.FindViewById<ImageButton>(Resource.Id.buttonKeepScreenOnHint)?.Click -= OnKeepScreenOnHintClicked;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                //Add event
                try
                {
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxHomeToHome)?.CheckedChange += GeneralBehaviorChecksChanged;
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxHomeOnInactivity)?.CheckedChange += GeneralBehaviorChecksChanged;
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxDoRotate)?.CheckedChange += GeneralBehaviorChecksChanged;
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxKeepScreenOn)?.CheckedChange += GeneralBehaviorChecksChanged;
                    myView.FindViewById<CheckBox>(Resource.Id.SettingGeneralCheckBoxKeepScreenOnOnlyPlugged)?.CheckedChange += GeneralBehaviorChecksChanged;
                    myView.FindViewById<ImageButton>(Resource.Id.buttonKeepScreenOnHint)?.Click -= OnKeepScreenOnHintClicked;
                    myView.FindViewById<ImageButton>(Resource.Id.buttonKeepScreenOnHint)?.Click += OnKeepScreenOnHintClicked;
                    if (AppLayout.AppStyle is { } hintStyle)
                        myView.FindViewById<ImageButton>(Resource.Id.buttonKeepScreenOnHint)?.SetColorFilter(hintStyle.ColorText);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private async void OnKeepScreenOnHintClicked(object? sender, EventArgs e)
        {
            try
            {
                var ctx = myView?.Context;
                if (ctx is null) return;
                string openSettings = ctx.GetString(Resource.String.KeepScreenOnHintOpenSettings);
                string? response = await new Dialogs(ctx).QuestionBox(
                    ctx.GetString(Resource.String.KeepScreenOnHintTitle),
                    ctx.GetString(Resource.String.KeepScreenOnHintText),
                    ctx.GetString(Android.Resource.String.Ok),
                    null,
                    openSettings);
                if (response == openSettings)
                    OpenDeviceAdminSettings(ctx);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Opens the system's Device Admin settings screen so the user can enable
        /// Launcher21 as device administrator, which is required for the automatic
        /// screen-off feature (DevicePolicyManager.LockNow()) to work.
        /// </summary>
        /// <returns>True if a system settings screen was launched.</returns>
        internal static bool OpenDeviceAdminSettings(Context ctx)
        {
            // NOTE: Do NOT add ActivityFlags.NewTask when ctx is already an Activity.
            // Launcher21 itself is the device's Home app, and starting a system settings
            // activity as a NEW_TASK on top of a launcher/home task can cause Samsung/One UI
            // to immediately reorder/close the task, so the dialog never becomes visible.
            bool needsNewTaskFlag = ctx is not Android.App.Activity;

            // Stage 1: direct "add this app as device admin" dialog, pre-selecting
            // Launcher21AdminReceiver. This is the best UX when it works.
            try
            {
                var componentName = new ComponentName(ctx,
                    Java.Lang.Class.FromType(typeof(Launcher21AdminReceiver)));

                var intent = new Intent(Android.App.Admin.DevicePolicyManager.ActionAddDeviceAdmin);
                intent.PutExtra(Android.App.Admin.DevicePolicyManager.ExtraDeviceAdmin, componentName);
                intent.PutExtra(Android.App.Admin.DevicePolicyManager.ExtraAddExplanation,
                    ctx.Resources?.GetString(Resource.String.KeepScreenOnHintText));
                if (needsNewTaskFlag) intent.AddFlags(ActivityFlags.NewTask);

                if (IsResolvable(ctx, intent))
                {
                    ctx.StartActivity(intent);
                    return true;
                }
            }
            catch (Exception ex)
            {
                RadioBrowserServiceAA.LogError("OpenDeviceAdminSettings: ACTION_ADD_DEVICE_ADMIN failed", ex);
            }

            // Stage 2: the general "Device admin apps" list (no pre-selection, but at
            // least drops the user right onto the correct screen instead of the top-level
            // security settings). Supported on AOSP and Samsung One UI.
            try
            {
                var listIntent = new Intent("android.settings.ACTION_DEVICE_ADMIN_SETTINGS");
                if (needsNewTaskFlag) listIntent.AddFlags(ActivityFlags.NewTask);

                if (IsResolvable(ctx, listIntent))
                {
                    ctx.StartActivity(listIntent);
                    return true;
                }
            }
            catch (Exception ex)
            {
                RadioBrowserServiceAA.LogError("OpenDeviceAdminSettings: ACTION_DEVICE_ADMIN_SETTINGS failed", ex);
            }

            // Stage 3: last resort, the general security settings screen. The user has
            // to navigate to "Device admin apps" manually from here.
            try
            {
                var fallbackIntent = new Intent(Android.Provider.Settings.ActionSecuritySettings);
                if (needsNewTaskFlag) fallbackIntent.AddFlags(ActivityFlags.NewTask);
                ctx.StartActivity(fallbackIntent);
                return true;
            }
            catch (Exception ex)
            {
                RadioBrowserServiceAA.LogError("OpenDeviceAdminSettings: ACTION_SECURITY_SETTINGS fallback failed", ex);
            }

            return false;
        }

        internal static bool IsDeviceAdminActive(Context ctx)
        {
            try
            {
                var dpm = ctx.GetSystemService(Context.DevicePolicyService) as Android.App.Admin.DevicePolicyManager;
                if (dpm is null) return false;
                var componentName = new ComponentName(ctx,
                    Java.Lang.Class.FromType(typeof(Launcher21AdminReceiver)));
                return dpm.IsAdminActive(componentName);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // Checks whether the system has an activity that can handle the given intent,
        // so we can silently try progressively less specific fallbacks instead of
        // letting StartActivity throw an ActivityNotFoundException.
        private static bool IsResolvable(Context ctx, Intent intent)
        {
            try
            {
                return intent.ResolveActivity(ctx.PackageManager!) is not null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void GeneralBehaviorChecksChanged(object? sender, CheckBox.CheckedChangeEventArgs e)
        {
            try
            {
                if (sender is not CheckBox myBox || AppLayout.storageUserSettings is null)
                    return;

                switch (myBox.Id)
                {
                    case Resource.Id.SettingGeneralCheckBoxHomeToHome: AppLayout.storageUserSettings.Put("HomeToHome", e.IsChecked); break;
                    case Resource.Id.SettingGeneralCheckBoxHomeOnInactivity: AppLayout.storageUserSettings.Put("HomeOnInactivity", e.IsChecked); break;
                    case Resource.Id.SettingGeneralCheckBoxDoRotate: AppLayout.storageUserSettings.Put("DoRotate", e.IsChecked); isDirty = true; isRestartRequired = true; break;
                    case Resource.Id.SettingGeneralCheckBoxKeepScreenOn:
                        AppLayout.storageUserSettings.Put("KeepScreenOn", e.IsChecked);
                        if (e.IsChecked && myBox.Context is { } boxCtx && !IsDeviceAdminActive(boxCtx))
                            OpenDeviceAdminSettings(boxCtx);
                        break;
                    case Resource.Id.SettingGeneralCheckBoxKeepScreenOnOnlyPlugged:
                        AppLayout.storageUserSettings.Put("KeepScreenOnOnlyPlugged", e.IsChecked);
                        break;
                }
                UpdateDependentStates();
                isDirty = true;

                if (myBox.Id is Resource.Id.SettingGeneralCheckBoxKeepScreenOn or Resource.Id.SettingGeneralCheckBoxKeepScreenOnOnlyPlugged)
                    KeepScreenOnTimesChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void UpdateDependentStates()
        {
            if (myView is null || AppLayout.storageUserSettings is null) return;
            bool keepOn = AppLayout.storageUserSettings.Get("KeepScreenOn", false);
            bool onlyPlugged = AppLayout.storageUserSettings.Get("KeepScreenOnOnlyPlugged", true);
            bool autoLight = AppLayout.storageUserSettings.Get("LayoutMode", "dark").ToLower() == "autolight";
            SetViewEnabled(myView.FindViewById(Resource.Id.linearLayoutSettingsGeneralKeepScreenOnDependent), keepOn);
            if (keepOn)
                SetViewEnabled(myView.FindViewById(Resource.Id.linearLayoutSettingsGeneralKeepScreenOnBattery), !onlyPlugged);
            SetViewEnabled(myView.FindViewById(Resource.Id.linearLayoutSettingsGeneralBrightnessRow), autoLight);
        }

        private static void SetViewEnabled(View? view, bool enabled)
        {
            if (view is null) return;
            view.Alpha = enabled ? 1f : 0.4f;
            SetEnabledRecursive(view, enabled);
        }

        private static void SetEnabledRecursive(View view, bool enabled)
        {
            view.Enabled = enabled;
            if (view is ViewGroup group)
                for (int i = 0; i < group.ChildCount; i++)
                    if (group.GetChildAt(i) is View child)
                    {
                        if (child.Alpha != 1f) child.Alpha = 1f;
                        SetEnabledRecursive(child, enabled);
                    }
        }

        private void GeneralKeepScreenOnInitTime()
        {
            try
            {
                if (myView is null || AppLayout.storageUserSettings is null)
                    return;

                NumberPicker? pickerFrom = myView.FindViewById<NumberPicker>(Resource.Id.numberPickerKeepScreenOnFrom);
                if (pickerFrom is not null)
                {
                    pickerFrom.MinValue = 0;
                    pickerFrom.MaxValue = 23;
                    pickerFrom.Value = AppLayout.storageUserSettings.Get("KeepScreenOnFrom", 0);
                }

                NumberPicker? pickerTo = myView.FindViewById<NumberPicker>(Resource.Id.numberPickerKeepScreenOnTo);
                if (pickerTo is not null)
                {
                    pickerTo.MinValue = 0;
                    pickerTo.MaxValue = 23;
                    pickerTo.Value = AppLayout.storageUserSettings.Get("KeepScreenOnTo", 0);
                }

                NumberPicker? pickerBattery = myView.FindViewById<NumberPicker>(Resource.Id.numberPickerKeepScreenOnMinBattery);
                if (pickerBattery is not null)
                {
                    // 0..100 % in 5er-Schritten
                    pickerBattery.MinValue = 0;
                    pickerBattery.MaxValue = 20;
                    pickerBattery.SetDisplayedValues(Enumerable.Range(0, 21).Select(i => (i * 5).ToString()).ToArray());
                    pickerBattery.Value = Math.Clamp(AppLayout.storageUserSettings.Get("KeepScreenOnMinBattery", 30) / 5, 0, 20);
                UpdateDependentStates();
                }

                //RemoveItem event
                try
                {
                    myView.FindViewById<NumberPicker>(Resource.Id.numberPickerKeepScreenOnFrom)?.ValueChanged -= GeneralBehaviorKeepScreenOnTimeChanged;
                    myView.FindViewById<NumberPicker>(Resource.Id.numberPickerKeepScreenOnTo)?.ValueChanged -= GeneralBehaviorKeepScreenOnTimeChanged;
                    myView.FindViewById<NumberPicker>(Resource.Id.numberPickerKeepScreenOnMinBattery)?.ValueChanged -= GeneralBehaviorKeepScreenOnTimeChanged;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                //Add event
                try
                {
                    myView.FindViewById<NumberPicker>(Resource.Id.numberPickerKeepScreenOnFrom)?.ValueChanged += GeneralBehaviorKeepScreenOnTimeChanged;
                    myView.FindViewById<NumberPicker>(Resource.Id.numberPickerKeepScreenOnTo)?.ValueChanged += GeneralBehaviorKeepScreenOnTimeChanged;
                    myView.FindViewById<NumberPicker>(Resource.Id.numberPickerKeepScreenOnMinBattery)?.ValueChanged += GeneralBehaviorKeepScreenOnTimeChanged;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralBehaviorKeepScreenOnTimeChanged(object? sender, NumberPicker.ValueChangeEventArgs e)
        {
            try
            {
                if (sender is not NumberPicker myPicker || AppLayout.storageUserSettings is null)
                    return;

                switch (myPicker.Id)
                {
                    case Resource.Id.numberPickerKeepScreenOnFrom: AppLayout.storageUserSettings.Put("KeepScreenOnFrom", e.NewVal); break;
                    case Resource.Id.numberPickerKeepScreenOnTo: AppLayout.storageUserSettings.Put("KeepScreenOnTo", e.NewVal); break;
                    case Resource.Id.numberPickerKeepScreenOnMinBattery: AppLayout.storageUserSettings.Put("KeepScreenOnMinBattery", e.NewVal * 5); break;
                }
                isDirty = true;

                // Notify that keep screen on times have changed
                KeepScreenOnTimesChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralSpeedInit()
        {
            try
            {
                if (myView is null || AppLayout.storageUserSettings is null)
                    return;

                int SwitchSpeed = AppLayout.storageUserSettings.Get("LayoutSwitchSpeed", 30);

                SeekBar? seekEvents = myView.FindViewById<SeekBar>(Resource.Id.SettingGeneralSeekBarSwitchSpeed);
                if (seekEvents is not null)
                    seekEvents.Progress = SwitchSpeed / 10;

                var textView = myView.FindViewById<TextView>(Resource.Id.SettingGeneralTextViewSwitchSpeed);
                if (textView is not null)
                    textView.Text = SwitchSpeed.ToString() + " s";

                //RemoveItem event
                if (seekEvents is not null)
                    try { seekEvents.ProgressChanged -= GeneralSpeedChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                //Add event
                if (seekEvents is not null)
                    try { seekEvents.ProgressChanged += GeneralSpeedChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralSpeedChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
        {
            try
            {
                if (myView is null || myContext?.Resources is null || AppLayout.storageUserSettings is null)
                    return;

                switch (e.SeekBar?.Id)
                {
                    case Resource.Id.SettingGeneralSeekBarSwitchSpeed:
                        int SwitchSpeed = e.Progress * 10;
                        var textView = myView.FindViewById<TextView>(Resource.Id.SettingGeneralTextViewSwitchSpeed);
                        if (textView is not null)
                        {
                            if (SwitchSpeed == 0)
                                textView.Text = myContext.Resources.GetText(Resource.String.Off);
                            else
                                textView.Text = SwitchSpeed.ToString() + " s";
                        }
                        AppLayout.storageUserSettings.Put("LayoutSwitchSpeed", SwitchSpeed);
                        UpdateSummaries();
                        break;
                }
                needsLayoutRefresh = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralAppslaunchModeInit()
        {
            try
            {
                // Apps-Launch-Modus ist nur auf Tablets relevant (Side-by-Side, Inside etc.)
                if (AppLayout.AppSize is not null && !AppLayout.AppSize.IsTablet)
                {
                    var modeGroup = myView.FindViewById<RadioGroup>(Resource.Id.AppsLaunchModeOptionGroup);
                    var modeSpace = myView.FindViewById(Resource.Id.spaceSettingsGeneralAppsLaunchMode);
                    if (modeGroup is not null) modeGroup.Visibility = ViewStates.Gone;
                    if (modeSpace is not null) modeSpace.Visibility = ViewStates.Gone;
                    return;
                }

                if (AppLayout.storageUserSettings is null)
                    return;

                string myMode = AppLayout.storageUserSettings.Get("AppsLaunchMode", "normal").ToLower();
                RadioGroup? myGroup = myView.FindViewById<RadioGroup>(Resource.Id.AppsLaunchModeOptionGroup);
                if (myGroup is null || AppLayout.AppStyle is null)
                    return;

                switch (myMode)
                {
                    case "normal": myGroup.Check(Resource.Id.AppsLaunchModeOption1); break;
                    case "inside": myGroup.Check(Resource.Id.AppsLaunchModeOption2); break;
                    case "sidebyside": myGroup.Check(Resource.Id.AppsLaunchModeOption3); break;
                }

                //RemoveItem event
                try { myGroup.CheckedChange -= AppsLaunchModeSelectionChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                //Add event
                try { myGroup.CheckedChange += AppsLaunchModeSelectionChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                var option3 = myView.FindViewById<RadioButton>(Resource.Id.AppsLaunchModeOption3);
                if (option3 is not null)
                {
                if (AppLayout.isThisTheLauncher())
                {
                    option3.Enabled = false;
                    option3.SetTextColor(AppLayout.AppStyle.ColorSubText);
                }
                else
                {
                    option3.Enabled = true;
                    option3.SetTextColor(AppLayout.AppStyle.ColorText);
                }
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void AppsLaunchModeSelectionChanged(object? sender, RadioGroup.CheckedChangeEventArgs e)
        {
            try
            {
                if (AppLayout.storageUserSettings is null)
                    return;

                switch (e.CheckedId)
                {
                    case Resource.Id.AppsLaunchModeOption1: AppLayout.storageUserSettings.Put("AppsLaunchMode", "normal"); break;
                    case Resource.Id.AppsLaunchModeOption2: AppLayout.storageUserSettings.Put("AppsLaunchMode", "inside"); break;
                    case Resource.Id.AppsLaunchModeOption3: AppLayout.storageUserSettings.Put("AppsLaunchMode", "sidebyside"); break;
                }
                isDirty = true;
                isRestartRequired = true;
                UpdateSummaries();
                RestartRequest?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralQuickLaunchCountInit()
        {
            try
            {
                if (myView is null || AppLayout.storageUserSettings is null)
                    return;

                int countPortrait = AppLayout.storageUserSettings.Get("QuickLaunchCountPortrait", 2);
                int countLandscape = AppLayout.storageUserSettings.Get("QuickLaunchCountLandscape", 6);

                SeekBar? seekPortrait = myView.FindViewById<SeekBar>(Resource.Id.SettingGeneralSeekBarQuickLaunchPortrait);
                if (seekPortrait is not null)
                    seekPortrait.Progress = countPortrait;

                var textPortrait = myView.FindViewById<TextView>(Resource.Id.SettingGeneralTextViewQuickLaunchPortrait);
                if (textPortrait is not null)
                    textPortrait.Text = countPortrait.ToString();

                SeekBar? seekLandscape = myView.FindViewById<SeekBar>(Resource.Id.SettingGeneralSeekBarQuickLaunchLandscape);
                if (seekLandscape is not null)
                    seekLandscape.Progress = countLandscape;

                var textLandscape = myView.FindViewById<TextView>(Resource.Id.SettingGeneralTextViewQuickLaunchLandscape);
                if (textLandscape is not null)
                    textLandscape.Text = countLandscape.ToString();

                // Remove / add events
                if (seekPortrait is not null)
                {
                    try { seekPortrait.ProgressChanged -= GeneralQuickLaunchCountChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { seekPortrait.ProgressChanged += GeneralQuickLaunchCountChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                if (seekLandscape is not null)
                {
                    try { seekLandscape.ProgressChanged -= GeneralQuickLaunchCountChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { seekLandscape.ProgressChanged += GeneralQuickLaunchCountChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralQuickLaunchCountChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
        {
            try
            {
                if (myView is null || AppLayout.storageUserSettings is null)
                    return;

                switch (e.SeekBar?.Id)
                {
                    case Resource.Id.SettingGeneralSeekBarQuickLaunchPortrait:
                        var textPortrait = myView.FindViewById<TextView>(Resource.Id.SettingGeneralTextViewQuickLaunchPortrait);
                        if (textPortrait is not null)
                            textPortrait.Text = e.Progress.ToString();
                        AppLayout.storageUserSettings.Put("QuickLaunchCountPortrait", e.Progress);
                        break;
                    case Resource.Id.SettingGeneralSeekBarQuickLaunchLandscape:
                        var textLandscape = myView.FindViewById<TextView>(Resource.Id.SettingGeneralTextViewQuickLaunchLandscape);
                        if (textLandscape is not null)
                            textLandscape.Text = e.Progress.ToString();
                        AppLayout.storageUserSettings.Put("QuickLaunchCountLandscape", e.Progress);
                        break;
                }
                isDirty = true;
                needsLayoutRefresh = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralAlarmSnoozeInit()
        {
            try
            {
                if (AppLayout.storageUserSettings is null || myContext?.Resources is null)
                    return;

                int snoozeMinutes = AppLayout.storageUserSettings.Get("TimeAlarmSnooze", 3);

                SeekBar? seek1 = myView.FindViewById<SeekBar>(Resource.Id.seekBarSettingsGeneralAlarmSnooze);
                if (seek1 is null)
                    return;

                seek1.Progress = snoozeMinutes;
                var snoozeTextView = myView.FindViewById<TextView>(Resource.Id.textViewSettingsGeneralAlarmSnooze);
                if (snoozeTextView is not null)
                {
                    snoozeTextView.Text = snoozeMinutes.ToString() + " " + myContext.Resources.GetText(Resource.String.Minutes);
                }
                //RemoveItem event
                try
                {
                    seek1.ProgressChanged -= GeneralAlarmSnoozeChanged;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                //Add event
                try
                {
                    seek1.ProgressChanged += GeneralAlarmSnoozeChanged;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralAlarmSnoozeChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
        {
            try
            {
                if (AppLayout.storageUserSettings is null || myContext?.Resources is null || e.SeekBar is null)
                    return;

                switch (e.SeekBar.Id)
                {
                    case Resource.Id.seekBarSettingsGeneralAlarmSnooze:
                        var snoozeTextView = myView.FindViewById<TextView>(Resource.Id.textViewSettingsGeneralAlarmSnooze);
                        if (snoozeTextView is not null)
                        {
                            snoozeTextView.Text = e.Progress.ToString() + " " + myContext.Resources.GetText(Resource.String.Minutes);
                        }
                        AppLayout.storageUserSettings.Put("TimeAlarmSnooze", e.Progress);
                        UpdateSummaries();
                        break;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void GeneralAppSettingsInit()
        {
            try
            {
                var appSettingsButton = myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralAppSettings);
                appSettingsButton?.Click += delegate
                {
                    if (appSettingsButton is not null)
                        AppLayout.AnimateClickedView(appSettingsButton);
                    var intent = new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings, Android.Net.Uri.Parse("package:" + Android.App.Application.Context.PackageName));
                    intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);
                    myContext.StartActivity(intent);
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void GeneralLauncherSettingInit()
        {
            try
            {
                var setLauncherButton = myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralSetLauncher);
                setLauncherButton?.Click += delegate
                {
                    if (setLauncherButton is not null)
                        AppLayout.AnimateClickedView(setLauncherButton);

                    var looper = Looper.MainLooper;
                    if (looper is null)
                        return;

                    new Handler(looper).PostDelayed(delegate
                        {
                            try
                            {
                                Intent intent = new Intent("android.settings.HOME_SETTINGS");
                                myContext.StartActivity(intent);
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }, 250);
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralNotificationSettingInit()
        {
            try
            {
                var notifButton = myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralPermissionNotifications);
                notifButton?.Click += delegate
                {
                    if (notifButton is not null)
                        AppLayout.AnimateClickedView(notifButton);
                    Intent myIntent = new Intent(Android.Provider.Settings.ActionNotificationListenerSettings);
                    myIntent.PutExtra(Android.Provider.Settings.ExtraAppPackage, Android.App.Application.Context.PackageName);
                    //myIntent.PutExtra(Android.Provider.Settings.ExtraChannelId, Android.App.Application.Context.ApplicationInfo.Uid);

                    if (Activity is { } activity && !PermissionCheck.NotificationAccessHelper.HasNotificationAccess(activity))
                        PermissionCheck.NotificationAccessHelper.ShowDisclosure(activity, () => activity.StartActivity(myIntent), () => { });
                    else
                        myContext.StartActivity(myIntent);
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralNotificationCreateSettingInit()
        {
            try
            {
                var alarmButton = myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralAlarmSettings);
                alarmButton?.Click += delegate
                {
                    if (alarmButton is not null)
                        AppLayout.AnimateClickedView(alarmButton);
                    Intent myIntent = new Intent(Android.Provider.Settings.ActionAppNotificationSettings);
                    myIntent.PutExtra(Android.Provider.Settings.ExtraAppPackage, Android.App.Application.Context.PackageName);
                    //myIntent.PutExtra(Android.Provider.Settings.ExtraChannelId, Android.App.Application.Context.ApplicationInfo.Uid);

                    myContext.StartActivity(myIntent);
                };

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralBatteryOptimizationInit()
        {
            try
            {
                var batteryButton = myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralBatteryOptimization);
                batteryButton?.Click += delegate
                {
                    if (batteryButton is not null)
                        AppLayout.AnimateClickedView(batteryButton);
                    var ctx = myContext;
                    while (ctx is not Android.App.Activity && ctx is ContextWrapper wrapper && wrapper.BaseContext is not null && !ReferenceEquals(wrapper.BaseContext, ctx))
                        ctx = wrapper.BaseContext;
                    if (ctx is Android.App.Activity activity)
                        PermissionCheck.PermissionManager.RequestBatteryOptimization(activity);
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ResetButtonsInit()
        {
            try
            {
                myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralRestart)?.Click += RestartButtonClicked;
                myView.FindViewById<Button>(Resource.Id.buttonSettingsGeneralResetAll)?.Click += AppsSettingsReset;
                myView.FindViewById<Button>(Resource.Id.buttonGeneralRestoreDefaults)?.Click += GeneralRestoreDefaultsClick;
                myView.FindViewById<Button>(Resource.Id.buttonSettingsDialogFooterClose)?.Click += (_, _) => CloseRequest?.Invoke(this, EventArgs.Empty);

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void GeneralRestoreDefaultsClick(object? sender, EventArgs args)
        {
            try
            {
                if (AppLayout.storageUserSettings is not { } s)
                    return;
                if (sender is View view) AppLayout.AnimateClickedView(view);

                if (!s.Get("DoRotate", true) || s.Get("AppsLaunchMode", "normal").ToLower() != "normal")
                    isRestartRequired = true;

                s.Put("LayoutBrightnessSensitivity", 50);
                s.Put("HomeToHome", false);
                s.Put("HomeOnInactivity", false);
                s.Put("KeepScreenOn", false);
                s.Put("KeepScreenOnOnlyPlugged", true);
                s.Put("DoRotate", true);
                s.Put("KeepScreenOnFrom", 0);
                s.Put("KeepScreenOnTo", 0);
                s.Put("KeepScreenOnMinBattery", 30);
                s.Put("LayoutSwitchSpeed", 30);
                s.Put("AppsLaunchMode", "normal");
                s.Put("QuickLaunchCountPortrait", 2);
                s.Put("QuickLaunchCountLandscape", 6);
                s.Put("TimeAlarmSnooze", 3);
                s.Put(TabSettings.ShowKey, true);
                s.Put(TabSettings.HideSingleKey, true);
                s.Put(TabSettings.HintKey, true);

                GeneralTabsInit();
                GeneralBrightnessSensitivityInit();
                GeneralBehaviorChecksInit();
                GeneralKeepScreenOnInitTime();
                GeneralSpeedInit();
                GeneralAppslaunchModeInit();
                GeneralQuickLaunchCountInit();
                GeneralAlarmSnoozeInit();
                UpdateDependentStates();
                UpdateSummaries();
                isDirty = true;
                SettingsFeedback.Show(sender, Resource.String.SettingsRestoreDefaultsMessage, animate: false);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void RestartButtonClicked(object? sender, EventArgs args)
        {
            try
            {
                if (sender is View view) AppLayout.AnimateClickedView(view);
                isRestartRequired = true;
                isDirty = true;
                RestartRequest?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void AppsSettingsReset(object? sender, EventArgs args)
        {
            try
            {
                if (sender is not View view || myContext?.Resources is null || Android.App.Application.Context?.Resources is null)
                    return;

                AppLayout.AnimateClickedView(view);
                Dialogs myDialogs = new Dialogs(myContext);
                string? response = await myDialogs.QuestionBox(myContext.Resources.GetString(Resource.String.Settings), myContext.Resources.GetString(Resource.String.SettingsAskReset), myContext.Resources.GetString(Resource.String.Yes), myContext.Resources.GetString(Resource.String.No));
                string? yesText = Android.App.Application.Context.Resources.GetString(Resource.String.Yes);
                if (response?.Equals(yesText, StringComparison.OrdinalIgnoreCase) != true)
                    return;

                string? noText = myContext.Resources.GetString(Resource.String.No);
                string? responseFull = await myDialogs.QuestionBox(myContext.Resources.GetString(Resource.String.Settings), myContext.Resources.GetString(Resource.String.SettingsAskResetFull), myContext.Resources.GetString(Resource.String.Yes), myContext.Resources.GetString(Resource.String.Cancel), noText);
                if (responseFull?.Equals(yesText, StringComparison.OrdinalIgnoreCase) == true)
                {
                    Toast.MakeText(Android.App.Application.Context, Android.App.Application.Context.Resources.GetString(Resource.String.SettingsResetFullMessage), ToastLength.Long)?.Show();
                    if (myContext.GetSystemService(Android.Content.Context.ActivityService) is Android.App.ActivityManager am)
                        am.ClearApplicationUserData();
                    return;
                }
                if (responseFull?.Equals(noText, StringComparison.OrdinalIgnoreCase) != true)
                    return;

                SettingFunctions mySettingFunctions = new SettingFunctions();
                mySettingFunctions.DeleteAllSettings();
                AppLayout.ClearStyleCache();
                RaiseLayoutChangeEvent();
                LayoutReloadRequest?.Invoke(this, EventArgs.Empty);
                Toast.MakeText(Android.App.Application.Context, Android.App.Application.Context.Resources.GetString(Resource.String.SettingsResetAllMessage), ToastLength.Long)?.Show();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
