using Android.Content;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using Google.Android.Material.FloatingActionButton;
using Microsoft.Maui.ApplicationModel;
using static Launcher21.AppDimension;

namespace Launcher21
{
    public class HomeTimer
    {
        public event EventHandler<bool>? Closed;
        private SimpleStorage mySettings = null!;

        private Android.App.Dialog popupDialog = null!;
        private Context myContext = null!;

        private bool TimerRunning = false;
        private DateTime TimerStart = DateTime.MinValue;
        private DateTime TimerValue = DateTime.MinValue;

        private bool StopwatchRunning = false;
        private DateTime StopwatchStart = DateTime.MinValue;
        private TimeSpan StopwatchValue = TimeSpan.Zero;

        private int alarmToSet = 1;

        private System.Timers.Timer ClockTimer = null!;

        // Cached view references for 50ms timer path
        private Android.Widget.TextView? _tvStopwatch;
        private Android.Widget.TextView? _tvTimer;

        private bool isDirty = false;

        public HomeTimer(Context context)
        {
            try
            {
                myContext = context;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void ShowDialog()
        {
            try
            {
                popupDialog = new Android.App.Dialog(myContext);
                popupDialog.SetContentView(Resource.Layout.HomeTimer);
                AppLayout.SetPopUpLayout(popupDialog, PopUpDialogSize.Small);
                popupDialog.DismissEvent += OnCloseEvent;
                popupDialog.Show();
                
                Init();
                OnResume();
                SetLayout();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnCloseEvent(Object? sender, EventArgs args)
        {
            try
            {
                OnStop();
                Closed?.Invoke(this, isDirty);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public void OnStop()
        {
            try
            {
                if (StopwatchRunning)
                {
                    mySettings.Put("TimeStopwatchStart", StopwatchStart);
                }
                else
                {
                    mySettings.Put("TimeStopwatchStart", DateTime.MinValue);
                }
                if (TimerRunning)
                {
                    mySettings.Put("TimeTimerStart", TimerStart);
                }
                else
                {
                    mySettings.Put("TimeTimerStart", DateTime.MinValue);
                }

                // Fix: Dispose timer completely (stop called only once)
                try
                {
                    if (ClockTimer is not null)
                    {
                        ClockTimer.Stop();
                        ClockTimer.Elapsed -= TimerClockEvent;
                        ClockTimer.Dispose();
                        ClockTimer = null!;
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void OnResume()
        {
            try
            {
                AlarmSetValues();

                DateTime curStopwatch = mySettings.Get("TimeStopwatchStart", DateTime.MinValue);
                if (curStopwatch > DateTime.MinValue)
                {
                    StopwatchStart = curStopwatch;
                    StopwatchRunning = true;
                    popupDialog.FindViewById<ImageButton>(Resource.Id.imageTimeStopwatchStart)!.SetImageResource(Resource.Drawable.MediaStop);
                }
                StopwatchSetValues();
                TimeStopwatchTick();


                DateTime curTimer = mySettings.Get("TimeTimerStart", DateTime.MinValue);
                if (curTimer > DateTime.MinValue)
                {
                    DateTime timerDuration = GetTimerDuration();
                    if (curTimer.AddHours(timerDuration.Hour).AddMinutes(timerDuration.Minute).AddSeconds(timerDuration.Second) >= DateTime.Now)
                    {
                        TimerStart = curTimer;
                        TimerRunning = true;
                        popupDialog.FindViewById<ImageButton>(Resource.Id.imageTimeTimerStart)!.SetImageResource(Resource.Drawable.MediaStop);
                    }
                    else
                    {
                        //TimerReset();
                    }
                    
                }
                TimerSetValues();
                TimerTick();

                if (ClockTimer is not null) { ClockTimer.Start(); };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Init()
        {
            try
            {
                mySettings = new SimpleStorage("UserSettings");

                _tvStopwatch = popupDialog.FindViewById<Android.Widget.TextView>(Resource.Id.textViewTimeStopwatch);
                _tvTimer     = popupDialog.FindViewById<Android.Widget.TextView>(Resource.Id.textViewTimeTimer);

                popupDialog.FindViewById<ImageButton>(Resource.Id.imageButtonTimeClose)!.Click += delegate { popupDialog.Dismiss(); };

                AlarmInit();
                StopwatchInit();
                TimerInit();
                TimerClockInit();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetLayout()
        {
            try
            {
                popupDialog.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutTimeHeader)!.SetBackgroundColor(AppLayout.AppStyle!.ColorAccentAlternativ);
                popupDialog.FindViewById<LinearLayout>(Resource.Id.viewLoadingTimer)!.Visibility = ViewStates.Gone;
                //myView.FindViewById<Space>(Resource.Id.spaceTimerBottom).LayoutParameters.Height = AppLayout.AppStyle.FAButtonSize;
                
                ModuleLayout myModuleLayout = new ModuleLayout();
                ModuleMargin myViewInnerMargin = myModuleLayout.GetModuleMargins(0, 0);
                //SetOrientation();
                AppLayout.AppLayoutApply(popupDialog.FindViewById<FrameLayout>(Resource.Id.frameLayoutMainTimer)!);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetOrientation()
        {
            try
            {
                LinearLayout mainLayout = popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutMainTimer)!;
                LinearLayout topLeftLayout = popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutTimeAlarm)!;
                LinearLayout bottomRightLayout = popupDialog.FindViewById<LinearLayout>(Resource.Id.linearLayoutTimeTimer)!;

                if (AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Portrait)
                {
                    mainLayout.Orientation = Android.Widget.Orientation.Vertical;
                    LinearLayout.LayoutParams tileLayoutParams1 = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, LinearLayout.LayoutParams.WrapContent);
                    tileLayoutParams1.Height = 0;
                    tileLayoutParams1.Weight = 1;

                    LinearLayout.LayoutParams tileLayoutParams2 = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, LinearLayout.LayoutParams.WrapContent);
                    tileLayoutParams2.Height = 0;
                    tileLayoutParams2.Weight = 1;

                    topLeftLayout.LayoutParameters = tileLayoutParams1;
                    bottomRightLayout.LayoutParameters = tileLayoutParams2;
                }
                else
                {
                    mainLayout.Orientation = Android.Widget.Orientation.Horizontal;
                    LinearLayout.LayoutParams tileLayoutParams1 = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WrapContent, LinearLayout.LayoutParams.MatchParent);
                    tileLayoutParams1.Width = 0;
                    tileLayoutParams1.Weight = 1;

                    LinearLayout.LayoutParams tileLayoutParams2 = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WrapContent, LinearLayout.LayoutParams.MatchParent);
                    tileLayoutParams2.Width = 0;
                    tileLayoutParams2.Weight = 1;

                    topLeftLayout.LayoutParameters = tileLayoutParams1;
                    bottomRightLayout.LayoutParameters = tileLayoutParams2;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        }
        
        #region TimerClock
        //****************************************************************************************************************
        //********************************** S T A R T   T I M E R C L O C K *********************************************
        //****************************************************************************************************************

        private void TimerClockInit()
        {
            try
            {
                if (ClockTimer is not null)
                {
                    ClockTimer.Stop();
                    ClockTimer.Elapsed -= TimerClockEvent;
                    ClockTimer.Dispose();
                }
                ClockTimer = new System.Timers.Timer();
                
                // ? OPTIMIERTE FREQUENZ:
                // Für Hundertstelsekunden-Anzeige: 50ms Intervall (= 20 Updates/Sekunde)
                // Das ist flüssig genug ohne die Performance zu belasten
                ClockTimer.Interval = 50;
                
                try { ClockTimer.Elapsed -= TimerClockEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { ClockTimer.Elapsed += TimerClockEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                ClockTimer.Enabled = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerClockEvent(object? sender, System.Timers.ElapsedEventArgs e)
        {
            try
            {
                if (StopwatchRunning) { TimeStopwatchTick(); }
                if (TimerRunning) { TimerTick(); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        //****************************************************************************************************************
        //********************************** S T A R T   T I M E R C L O C K *********************************************
        //****************************************************************************************************************
        #endregion TimerClock


        #region Alarm
        //****************************************************************************************************************
        //************************************* S T A R T   A L A R M ****************************************************
        //****************************************************************************************************************
        private void AlarmInit()
        {
            try
            {
                {
                    AlarmSetValues(); //!!!!! First set values without events!!!!!

                    // remove events
                    try { popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeAlarmTime1)!.Click -= AlarmSelectTime1ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeAlarmTime2)!.Click -= AlarmSelectTime2ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeAlarmTime3)!.Click -= AlarmSelectTime3ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    // add events
                    try { popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeAlarmTime1)!.Click += AlarmSelectTime1ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeAlarmTime2)!.Click += AlarmSelectTime2ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeAlarmTime3)!.Click += AlarmSelectTime3ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    SetAlarmOnOffButtonsEvents(true);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetAlarmOnOffButtonsEvents(bool switchOn)
        {
            try
            {
                // remove events
                try { popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff1)!.CheckedChange -= AlarmSwitchOnOff1ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff2)!.CheckedChange -= AlarmSwitchOnOff2ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff3)!.CheckedChange -= AlarmSwitchOnOff3ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                if (switchOn)
                {
                    // add events
                    try { popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff1)!.CheckedChange += AlarmSwitchOnOff1ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff2)!.CheckedChange += AlarmSwitchOnOff2ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff3)!.CheckedChange += AlarmSwitchOnOff3ClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void AlarmSelectTime1ClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                AlarmSelectTime(1);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void AlarmSelectTime2ClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                AlarmSelectTime(2);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void AlarmSelectTime3ClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                AlarmSelectTime(3);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void AlarmSwitchOnOff1ClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                AlarmSwitchOnOff(1);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void AlarmSwitchOnOff2ClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                AlarmSwitchOnOff(2);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void AlarmSwitchOnOff3ClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                AlarmSwitchOnOff(3);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void AlarmSetValues()
        {
            try
            {
                {
                    TextView alarmTime1 = popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeAlarmTime1)!;
                    alarmTime1.Text = GetAlarmTime(1).ToString("t");

                    TextView alarmTime2 = popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeAlarmTime2)!;
                    alarmTime2.Text = GetAlarmTime(2).ToString("t");

                    TextView alarmTime3 = popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeAlarmTime3)!;
                    alarmTime3.Text = GetAlarmTime(3).ToString("t");

                    Switch alarm1On = popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff1)!;
                    alarm1On.Checked = GetAlarmTimeOnOff(1);

                    Switch alarm2On = popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff2)!;
                    alarm2On.Checked = GetAlarmTimeOnOff(2);

                    Switch alarm3On = popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff3)!;
                    alarm3On.Checked = GetAlarmTimeOnOff(3);

                    //Refresh alarms on system
                    SystemAlarm mySystemAlarm = new SystemAlarm();
                    bool anyAlarmOn = GetAlarmTimeOnOff(1) || GetAlarmTimeOnOff(2) || GetAlarmTimeOnOff(3);
                    if (!mySystemAlarm.SetNextAlarm(myContext) && anyAlarmOn)
                    {
                        Toast.MakeText(myContext, myContext.Resources!.GetString(Resource.String.AlarmPermissionAlarmMissingMessage), ToastLength.Long)?.Show();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void AlarmSelectTime(int alarmNum)
        {
            try
            {
                alarmToSet = alarmNum;
                TimePickerDialog myTimePicker = new TimePickerDialog(myContext, AlarmTimeSelected, GetAlarmTime(alarmNum).Hour, GetAlarmTime(alarmNum).Minute, Android.Text.Format.DateFormat.Is24HourFormat(myContext));
                myTimePicker.Window!.SetGravity(AppDimension.PopUpWindowGetGravity());
                AppLayout.StylePickerDialog(myTimePicker);
                myTimePicker.Show();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void AlarmTimeSelected(object? sender, TimePickerDialog.TimeSetEventArgs e)
        {
            try
            {
                DateTime myAlarmTime = DateTime.MinValue.AddHours(e.HourOfDay).AddMinutes(e.Minute);
                SetAlarmTime(alarmToSet, myAlarmTime);
                AlarmSetValues();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void AlarmSwitchOnOff(int alarmNum)
        {
            try
            {
                bool curVal = false;
                switch (alarmNum)
                {
                    case 1: curVal = popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff1)!.Checked; break;
                    case 2: curVal = popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff2)!.Checked; break;
                    case 3: curVal = popupDialog.FindViewById<Switch>(Resource.Id.switchTimeAlarmOnOff3)!.Checked; break;
                }

                if (curVal) // Switch on
                {
                    PermissionStatus status = await PermissionCheck.PermissionManager.RequestNotificationCreateAsync();
                    if (status != PermissionStatus.Granted)
                    {
                        await AlarmPermissionDenied(alarmNum, Resource.String.AlarmPermissionNotificationMissingMessage);
                        return;
                    }

                    status = await PermissionCheck.PermissionManager.RequestAlarmAsync();
                    if (status != PermissionStatus.Granted)
                    {
                        await AlarmPermissionDenied(alarmNum, Resource.String.AlarmPermissionAlarmMissingMessage);
                        return;
                    }

                    // Without it (Android 14+) the alarm only shows as notification instead of opening the alarm screen on the lock screen.
                    PermissionCheck.PermissionManager.RequestFullScreenIntent();
                }

                SetAlarmTimeOnOff(alarmNum, curVal);
                AlarmSetValues();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task AlarmPermissionDenied(int alarmNum, int messageResId)
        {
            Dialogs myDialogs = new Dialogs(myContext);
            await myDialogs.MessageBox(myContext.Resources!.GetString(Resource.String.Timer), myContext.Resources!.GetString(messageResId), myContext.Resources!.GetString(Resource.String.OK));

            int switchId = alarmNum switch
            {
                1 => Resource.Id.switchTimeAlarmOnOff1,
                2 => Resource.Id.switchTimeAlarmOnOff2,
                _ => Resource.Id.switchTimeAlarmOnOff3
            };

            SetAlarmOnOffButtonsEvents(false);
            popupDialog.FindViewById<Switch>(switchId)!.Checked = false;
            SetAlarmTimeOnOff(alarmNum, false);
            SetAlarmOnOffButtonsEvents(true);
        }

        private void SetAlarmTime(int alarmNum, DateTime alarmTime)
        {
            try
            {

                mySettings.Put("TimeAlarm" + alarmNum, alarmTime);
                isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private DateTime GetAlarmTime(int alarmNum)
        {
            try
            {
                return mySettings.Get("TimeAlarm" + alarmNum, DateTime.MinValue.AddHours(8));
            }
            catch (Exception) { return DateTime.MinValue; }
        }

        private void SetAlarmTimeOnOff(int alarmNum, bool on)
        {
            try
            {
                mySettings.Put("TimeAlarmOn" + alarmNum, on);
                isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private bool GetAlarmTimeOnOff(int alarmNum)
        {
            try
            {
                return mySettings.Get("TimeAlarmOn" + alarmNum, false);
            }
            catch (Exception) { return false; }
        }


        //****************************************************************************************************************
        //*************************************** E N D  A L A R M *******************************************************
        //****************************************************************************************************************
        #endregion ALARM

        #region TIMER
        //****************************************************************************************************************
        //************************************* S T A R T   T I M E R ****************************************************
        //****************************************************************************************************************

        private void TimerInit()
        {
            try
            {
                TimerSetValues();

                // remove events
                try { popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeTimer)!.Click -= TimerOnClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { popupDialog.FindViewById<ConstraintLayout>(Resource.Id.buttonTimeTimerStart)!.Click -= TimerStartStopClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { popupDialog.FindViewById<ConstraintLayout>(Resource.Id.buttonTimeTimerReset)!.Click -= TimerResetClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // add events
                try { popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeTimer)!.Click += TimerOnClick; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { popupDialog.FindViewById<ConstraintLayout>(Resource.Id.buttonTimeTimerStart)!.Click += TimerStartStopClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { popupDialog.FindViewById<ConstraintLayout>(Resource.Id.buttonTimeTimerReset)!.Click += TimerResetClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerStartStopClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                TimerStartStop();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerResetClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                TimerReset();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerSetValues()
        {
            try
            {
                TimerValue = GetTimerDuration();
                popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeTimer)!.Text = TimerValue.Hour.ToString("00") + ":" + TimerValue.Minute.ToString("00") + ":" + TimerValue.Second.ToString("00");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerTick()
        {
            try
            {
                if (TimerRunning)
                {
                    if (TimerValue.Ticks <= 0 | (TimerValue.Hour == 0 & TimerValue.Minute == 0 & TimerValue.Second == 0))
                    {
                        TimerRunning = false;
                        TimerStartStop(true);
                    }
                    else
                    {
                        TimeSpan myDif = DateTime.Now - TimerStart;
                        DateTime myNewValue = DateTime.MinValue;
                        if (TimerValue.Ticks > myDif.Ticks) { myNewValue = TimerValue.AddTicks(myDif.Ticks * -1); }
                        if (myNewValue.Ticks <= 0 | (myNewValue.Hour == 0 & myNewValue.Minute == 0 & myNewValue.Second == 0))
                        {
                            TimerRunning = false;
                            if (_tvTimer is not null) _tvTimer.Text = "00:00:00";
                        }
                        else
                        {
                            if (_tvTimer is not null)
                                _tvTimer.Text = myNewValue.Hour.ToString("00") + ":" + myNewValue.Minute.ToString("00") + ":" + myNewValue.Second.ToString("00");
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerOnClick(object? sender, EventArgs eventArgs)
        {
            try
            {
                if (!TimerRunning)
                {
                    TimePickerDialog myTimePicker = new TimePickerDialog(myContext, TimerTimeSelected, GetTimerDuration().Hour, GetTimerDuration().Minute, true);
                    AppLayout.StylePickerDialog(myTimePicker);
                    myTimePicker.Show();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerTimeSelected(object? sender, TimePickerDialog.TimeSetEventArgs e)
        {
            try
            {
                SetTimerDuration(DateTime.MinValue.AddHours(e.HourOfDay).AddMinutes(e.Minute));
                TimerValue = GetTimerDuration();
                TimerSetValues();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerStartStop(bool doStopAnyway = false)
        {
            try
            {
                if (popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeTimer)!.Text == "00:00:00" & TimerRunning == false)
                {
                    TimerReset();
                }
                else if (TimerRunning | doStopAnyway == true)
                {
                    TimerRunning = false;
                    if (!StopwatchRunning & !TimerRunning) { ClockTimer.Stop(); }
                    SystemAlarm mySystemAlarm = new SystemAlarm();
                    mySystemAlarm.CancelTimer(myContext);
                    if (TimerValue.Hour == 0 & TimerValue.Minute == 0 & TimerValue.Second == 0)
                    {
                        //do nothing
                    }
                    else
                    {
                        TimeSpan myDif = DateTime.Now - TimerStart;
                        DateTime myNewValue = DateTime.MinValue;
                        if (TimerValue.Ticks > myDif.Ticks) { myNewValue = TimerValue.AddTicks(myDif.Ticks * -1); }
                        TimerValue = myNewValue;
                    }
                    popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeTimer)!.Text = TimerValue.Hour.ToString("00") + ":" + TimerValue.Minute.ToString("00") + ":" + TimerValue.Second.ToString("00");
                    popupDialog.FindViewById<ImageButton>(Resource.Id.imageTimeTimerStart)!.SetImageResource(Resource.Drawable.MediaPlay);
                    mySettings.Put("TimeTimerStart", DateTime.MinValue);
                    isDirty = true;
                }
                else if (!PermissionCheck.PermissionManager.HasExactAlarmPermission())
                {
                    RequestTimerPermission();
                }
                else
                {
                    TimerStart = DateTime.Now;
                    TimerRunning = true;
                    ClockTimer.Start();
                    DateTime myDuration = GetTimerDuration();
                    SystemAlarm mySystemAlarm = new SystemAlarm();
                    mySystemAlarm.SetTimer(myContext);
                    popupDialog.FindViewById<ImageButton>(Resource.Id.imageTimeTimerStart)!.SetImageResource(Resource.Drawable.MediaStop);
                    mySettings.Put("TimeTimerStart", TimerStart);
                    isDirty = true;
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void RequestTimerPermission()
        {
            try
            {
                await PermissionCheck.PermissionManager.RequestAlarmAsync();
                await new Dialogs(myContext).MessageBox(myContext.Resources!.GetString(Resource.String.Timer),
                    myContext.Resources!.GetString(Resource.String.AlarmPermissionAlarmMissingMessage), myContext.Resources!.GetString(Resource.String.OK));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerReset()
        {
            try
            {
                TimerRunning = false;
                SystemAlarm mySystemAlarm = new SystemAlarm();
                mySystemAlarm.CancelTimer(myContext);
                TimerValue = GetTimerDuration();
                if (TimerValue.Hour == 0 & TimerValue.Minute == 0 & TimerValue.Second == 0)
                {
                    TimerValue = DateTime.MinValue.AddMinutes(10);
                    SetTimerDuration(TimerValue);
                }
                popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeTimer)!.Text = TimerValue.Hour.ToString("00") + ":" + TimerValue.Minute.ToString("00") + ":" + TimerValue.Second.ToString("00");
                popupDialog.FindViewById<ImageButton>(Resource.Id.imageTimeTimerStart)!.SetImageResource(Resource.Drawable.MediaPlay);
                mySettings.Put("TimeTimerStart", DateTime.MinValue);
                isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetTimerDuration(DateTime duration)
        {
            try
            {
                mySettings.Put("TimeTimerDuration", duration);
                isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private DateTime GetTimerDuration()
        {
            try
            {
                return mySettings.Get("TimeTimerDuration", DateTime.MinValue.AddMinutes(10));
            }
            catch (Exception) { return DateTime.MinValue.AddMinutes(10); }
        }

        //****************************************************************************************************************
        //*************************************** E N D  T I M E R *******************************************************
        //****************************************************************************************************************
        #endregion TIMER

        #region Stopwatch
        //****************************************************************************************************************
        //*********************************** S T A R T   S T O P W A T C H ** *******************************************
        //****************************************************************************************************************
        private void StopwatchInit()
        {
            try
            {
                StopwatchSetValues();

                // remove events
                try { popupDialog.FindViewById<ConstraintLayout>(Resource.Id.buttonTimeStopwatchStart)!.Click -= StopWatchStartStopClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { popupDialog.FindViewById<ConstraintLayout>(Resource.Id.buttonTimeStopwatchReset)!.Click -= StopWatchResetClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // add events
                try { popupDialog.FindViewById<ConstraintLayout>(Resource.Id.buttonTimeStopwatchStart)!.Click += StopWatchStartStopClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { popupDialog.FindViewById<ConstraintLayout>(Resource.Id.buttonTimeStopwatchReset)!.Click += StopWatchResetClickedEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void StopWatchStartStopClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                TimeStopWatchStartStop();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void StopWatchResetClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                TimeStopWatchReset();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void StopwatchSetValues()
        {
            try
            {
                popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeStopwatch)!.Text = "00:00:00";
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimeStopwatchTick()
        {
            try
            {
                if (StopwatchRunning)
                {
                    StopwatchValue = DateTime.Now - StopwatchStart;
                    
                    // ? DYNAMISCHE ANZEIGE:
                    // Wenn < 1 Stunde: MM:SS:hh (Minuten:Sekunden:Hundertstel)
                    // Wenn >= 1 Stunde: HH:MM:SS (Stunden:Minuten:Sekunden)
                    
                    if (StopwatchValue.TotalHours < 1)
                    {
                        // Unter 1 Stunde: Zeige Hundertstelsekunden
                        int minutes = StopwatchValue.Minutes;
                        int seconds = StopwatchValue.Seconds;
                        int hundredths = StopwatchValue.Milliseconds / 10; // Millisekunden -> Hundertstel (0-99)

                        if (_tvStopwatch is not null)
                            _tvStopwatch.Text = 
                                minutes.ToString("00") + ":" + 
                                seconds.ToString("00") + ":" + 
                                hundredths.ToString("00");
                    }
                    else
                    {
                        // Ab 1 Stunde: Zeige volle Stunden:Minuten:Sekunden
                        int hours = (int)StopwatchValue.TotalHours;
                        int minutes = StopwatchValue.Minutes;
                        int seconds = StopwatchValue.Seconds;

                        if (_tvStopwatch is not null)
                            _tvStopwatch.Text =
                                hours.ToString("00") + ":" + 
                                minutes.ToString("00") + ":" + 
                                seconds.ToString("00");
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimeStopWatchStartStop()
        {
            try
            {
                if (StopwatchRunning)
                {
                    StopwatchRunning = false;
                    if (!StopwatchRunning & !TimerRunning) { ClockTimer.Stop(); }
                    StopwatchValue = DateTime.Now - StopwatchStart;
                    
                    // ? Zeige gestoppte Zeit im korrekten Format
                    if (StopwatchValue.TotalHours < 1)
                    {
                        // Unter 1 Stunde: MM:SS:hh
                        int minutes = StopwatchValue.Minutes;
                        int seconds = StopwatchValue.Seconds;
                        int hundredths = StopwatchValue.Milliseconds / 10;
                        
                        popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeStopwatch)!.Text = 
                            minutes.ToString("00") + ":" + 
                            seconds.ToString("00") + ":" + 
                            hundredths.ToString("00");
                    }
                    else
                    {
                        // Ab 1 Stunde: HH:MM:SS
                        int hours = (int)StopwatchValue.TotalHours;
                        int minutes = StopwatchValue.Minutes;
                        int seconds = StopwatchValue.Seconds;

                        popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeStopwatch)!.Text =
                            hours.ToString("00") + ":" + 
                            minutes.ToString("00") + ":" + 
                            seconds.ToString("00");
                    }
                    
                    popupDialog.FindViewById<ImageButton>(Resource.Id.imageTimeStopwatchStart)!.SetImageResource(Resource.Drawable.MediaPlay);
                    mySettings.Put("TimeStopwatchStart", DateTime.MinValue);
                    isDirty = true;
                }
                else
                {
                    bool setValue = false;
                    if (StopwatchStart == DateTime.MinValue) { StopwatchStart = DateTime.Now; setValue = true; }
                    else { StopwatchStart = DateTime.Now - StopwatchValue; }
                    StopwatchRunning = true;
                    ClockTimer.Start();
                    popupDialog.FindViewById<ImageButton>(Resource.Id.imageTimeStopwatchStart)!.SetImageResource(Resource.Drawable.MediaStop);
                    if (setValue) { mySettings.Put("TimeStopwatchStart", StopwatchStart); }
                    isDirty = true;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimeStopWatchReset()
        {
            try
            {
                StopwatchRunning = false;
                StopwatchValue = TimeSpan.Zero;
                StopwatchStart = DateTime.MinValue;
                
                // ? Reset zeigt immer MM:SS:hh Format (da bei 0 keine Stunden)
                popupDialog.FindViewById<TextView>(Resource.Id.textViewTimeStopwatch)!.Text = "00:00:00";

                popupDialog.FindViewById<ImageButton>(Resource.Id.imageTimeStopwatchStart)!.SetImageResource(Resource.Drawable.MediaPlay);
                mySettings.Put("TimeStopwatchStart", StopwatchStart);
                isDirty = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        //****************************************************************************************************************
        //************************************* E N D   S T O P W A T C H ** *********************************************
        //****************************************************************************************************************
        #endregion Stopwatch
    }
}
