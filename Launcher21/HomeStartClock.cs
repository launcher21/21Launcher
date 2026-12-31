using Android.Animation;
using Android.Content;
using Android.Content.Res;
using Android.Provider;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.Core.App;
using AndroidX.ViewPager2.Widget;
using System.Drawing;

namespace Launcher21
{
    public class HomeStartClock : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<int>? JumpToWeather;
        public event EventHandler<DateTime>? JumpToCalendar;
        public event EventHandler<string>? JumpToAppsWithNotifications;

        private ModuleParentPageInfo myParentPage = null!;
        public SimpleStorage mySettings { get; set; } = null!;

        private View myView = null!;
        private ViewPagerPageChangeCallBack? _pageChangeCallback;
        private Size myViewSize;
        private bool myViewIsDrawn = false;
        private AppLayout.AppModuleFrameStyle myViewFrameStyle = AppLayout.AppModuleFrameStyle.single;

        private HomeStartClockWeather myHomeStartWeather = null!;
        private HomeStartClockSunMoon myHomeStartSunMoon = null!;
        private HomeStartClockNotifications myHomeStartNotifications = null!;
        private HomeStartClockConnectivity myHomeStartConnectivity = null!;
        private HomeStartClockHouse myHomeStartHouse = null!;
        private HomeStartClockDevices myHomeStartDevices = null!;
        private List<CalendarEvent> CalendarTodayEvents = null!;
        private int TodayEventsNextItem = -1;

        private bool hasClock = true;
        private bool hasEvents = true;
        private bool hasInfos = true;

        //private CalendarEventAlbum myCalendarEventAlbum;

        private System.Timers.Timer ClockTimer = null!;

        private const int UpdateInterval = 30; //Minutes
        private DateTime UpdateLastTime = DateTime.MinValue;
        private DateTime UpdateLastTry = DateTime.MinValue;

        private DateTime EventsUpdateLastTime = DateTime.MinValue;
        private DateTime _lastClockDate = DateTime.MinValue;

        private bool VisibleToUser = false;
        private bool isInitilized = false;
        
        private readonly object _reloadLock = new();
        private bool _isReloading;

        // Cached view references for TimeSetTime() — FindViewById creates a new JNI wrapper
        // on every call. At 1 Hz with 8 calls per tick that is 480 leaked wrappers/minute.
        private ProgressBar?     _cachedProgressSeconds1;
        private ProgressBar?     _cachedProgressSeconds2;
        private TextView?        _cachedTextTime;
        private TextView?        _cachedTextMinute;
        private TextView?        _cachedTextOnlyDate;
        private TextView?        _cachedTextOnlyDateDay;
        private TextView?        _cachedTextTimeDate;
        private TextView?        _cachedTextTimeDateDay;
        private AnalogClockView? _cachedAnalogClock;
        private bool _inflatedAnalog;

        /// <summary>0 = digital, 1 = analog, 2 = randomly chosen per day.</summary>
        public const string ClockTypeKey = "HomeClockType";
        public const int ClockTypeDefault = 2;

        private bool IsAnalogClock()
        {
            return mySettings.Get(ClockTypeKey, ClockTypeDefault) switch
            {
                1 => true,
                2 => new Random(DateOnly.FromDateTime(DateTime.Today).DayNumber + myParentPage.ModuleID).Next(2) == 1,
                _ => false,
            };
        }

        private void ResetViewState()
        {
            try
            {
                if (ClockTimer is not null)
                {
                    ClockTimer.Stop();
                    ClockTimer.Elapsed -= TimerClockEvent;
                    ClockTimer.Dispose();
                    ClockTimer = null!;
                }
                try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                myViewIsDrawn = false;
                _cachedProgressSeconds1 = null;
                _cachedProgressSeconds2 = null;
                _cachedTextTime         = null;
                _cachedTextMinute       = null;
                _cachedTextOnlyDate     = null;
                _cachedTextOnlyDateDay  = null;
                _cachedTextTimeDate     = null;
                _cachedTextTimeDateDay  = null;
                _cachedAnalogClock      = null;
                _cachedCalEventLine1    = null;
                _cachedCalEventLine2    = null;
                _cachedCalCount         = null;
                _cachedLayoutDateOnly   = null;
                _cachedLayoutDateEvents = null;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Rebuilds the view if the daily random clock type changed (called at midnight).</summary>
        private void CheckDailyClockTypeSwitch()
        {
            try
            {
                if (mySettings.Get(ClockTypeKey, ClockTypeDefault) != 2 || IsAnalogClock() == _inflatedAnalog) return;
                Activity?.RunOnUiThread(() =>
                {
                    try
                    {
                        if (!IsAdded) return;
                        ParentFragmentManager.BeginTransaction().Detach(this).CommitNowAllowingStateLoss();
                        ParentFragmentManager.BeginTransaction().Attach(this).CommitNowAllowingStateLoss();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Cached view references for the calendar event display path (fired periodically)
        private TextView?        _cachedCalEventLine1;
        private TextView?        _cachedCalEventLine2;
        private TextView?        _cachedCalCount;
        private LinearLayout?    _cachedLayoutDateOnly;
        private LinearLayout?    _cachedLayoutDateEvents;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public HomeStartClock() { myParentPage = new ModuleParentPageInfo(0, 0, 0, 0); myViewFrameStyle = AppLayout.AppModuleFrameStyle.none; }

        public HomeStartClock(ModuleParentPageInfo parentPage, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.none)
        {
            try
            {
                myParentPage = parentPage;
                myViewFrameStyle = frameStyle;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override void OnCreate(Bundle? savedInstanceState)
        {
            try
            {
                base.OnCreate(savedInstanceState);

                // VisibleToUser is kept: the host may set it before the fragment is created
                myViewIsDrawn = false;
                UpdateLastTime = DateTime.MinValue;
                EventsUpdateLastTime = DateTime.MinValue;

                hasClock = true;
                hasEvents = true;
                hasInfos = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                //base.OnCreateView(inflater, container, savedInstanceState);

                if (myView is not null) ResetViewState();
                if (mySettings == null) { mySettings = new SimpleStorage("SettingsHome" + myParentPage.ModuleID); }
                _inflatedAnalog = IsAnalogClock();
                int layoutId = _inflatedAnalog ? Resource.Layout.HomeStartClockLayoutStandard : Resource.Layout.HomeStartClockLayoutModern;
                myView = inflater.Inflate(layoutId, null)!;
                if (myView.FindViewById<AnalogClockView>(Resource.Id.analogClockViewTime) is { } analogClock) analogClock.ShowTicks = mySettings.Get("HomeClockAnalogTicks", true);
                try { myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myView.AddGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                Init();

                return myView;
            }
            catch (Exception) { return null; }
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            try
            {
                base.OnConfigurationChanged(newConfig);
                if (!AppLayout.VideoShowingFullScreen) { myViewSize = new Size(0, 0); } //force reload in ViewTreeObserver_GlobalLayout
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            try
            {
                if (!myViewIsDrawn)
                {
                    myViewIsDrawn = true;
                    myViewSize = new Size(myView.Width, myView.Height);
                    SetLayout();
                    LoadEvents();
                    TimerClockInit();
                    // ? FIX: ViewPager sofort initialisieren, damit er auf langsamen Ger?ten sichtbar ist
                    InitData();
                }
                else if (myViewSize.Width != myView.Width || myViewSize.Height != myView.Height)
                {
                    if (!AppLayout.VideoShowingFullScreen)
                    {
                        myViewSize = new Size(myView.Width, myView.Height);
                        SetLayout();
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnPause()
        {
            try
            {
                if (ClockTimer is not null) { ClockTimer.Stop(); };
                base.OnPause();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnStop()
        {
            try
            {
                if (ClockTimer is not null) { ClockTimer.Stop(); };
                base.OnStop();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        }
        public override void OnResume()
        {
            try
            {
                base.OnResume();
                RefreshClockAndDay();
                if (ClockTimer is not null) { ClockTimer.Start(); };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // ? FIX: OnDestroy hinzugef?gt f?r komplettes Cleanup
        public override void OnDestroy()
        {
            try
            {
                
                // ? KRITISCH: Timer SOFORT stoppen, Event entfernen UND disposen
                if (ClockTimer is not null)
                {
                    try
                    {
                            ClockTimer.Stop();
                                ClockTimer.Elapsed -= TimerClockEvent;
                                ClockTimer.Dispose();
                                ClockTimer = null!;
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }

                        // ? KRITISCH: Event Subscriptions aufr?umen
                        try
                        {
                            DataPoolCalendarEvents.InitFinished -= CalendarLoaded;
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        // ? KRITISCH: ViewTreeObserver aufr?umen
                        try
                        {
                            if (myView?.ViewTreeObserver is not null)
                            {
                                myView.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        // Cleanup child fragments
                        myHomeStartWeather = null!;
                        myHomeStartSunMoon = null!;
                        myHomeStartNotifications = null!;
                        myHomeStartConnectivity = null!;
                        myHomeStartHouse = null!;
                        myHomeStartDevices = null!;

                        // Clear cached view references so stale JNI handles are not reused
                        // if the Fragment is recreated by the Android framework.
                        _cachedProgressSeconds1 = null;
                        _cachedProgressSeconds2 = null;
                        _cachedTextTime         = null;
                        _cachedTextMinute       = null;
                        _cachedTextOnlyDate     = null;
                        _cachedTextOnlyDateDay  = null;
                        _cachedTextTimeDate     = null;
                        _cachedTextTimeDateDay  = null;
                        _cachedCalEventLine1    = null;
                        _cachedCalEventLine2    = null;
                        _cachedCalCount         = null;
                        _cachedLayoutDateOnly   = null;
                        _cachedLayoutDateEvents = null;

                base.OnDestroy();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void Init()
        {
            try
            {
                var calLine1 = myView.FindViewById<TextView>(Resource.Id.textViewTimeCalendarEventLine1);
                var calLine2 = myView.FindViewById<TextView>(Resource.Id.textViewTimeCalendarEventLine2);
                var calCount = myView.FindViewById<TextView>(Resource.Id.textViewTimeCalendarCount);
                var clockCircle = myView.FindViewById<NeoCircleView>(Resource.Id.circleViewClock);
                var onlyDate = myView.FindViewById<TextView>(Resource.Id.textViewOnlyTimeDate);
                var onlyDateDay = myView.FindViewById<TextView>(Resource.Id.textViewOnlyTimeDateDay);
                var timeDate = myView.FindViewById<TextView>(Resource.Id.textViewTimeDate);
                var timeDateDay = myView.FindViewById<TextView>(Resource.Id.textViewTimeDateDay);

                //RemoveItem events
                if (calLine1 is not null)
                { calLine1.Click -= TextViewTimeCalendarClickedEvent; calLine1.LongClick -= TextViewTimeCalendarLongClickedEvent; }
                if (calLine2 is not null)
                { calLine2.Click -= TextViewTimeCalendarClickedEvent; calLine2.LongClick -= TextViewTimeCalendarLongClickedEvent; }
                if (calCount is not null)
                { calCount.Click -= TextViewTimeCalendarCountClickedEvent; }
                if (clockCircle is not null)
                    clockCircle.Click -= CircleViewClockClickedEvent;
                if (onlyDate is not null)
                    onlyDate.Click -= HomeJumpToCalendarTodayEvent;
                if (onlyDateDay is not null)
                    onlyDateDay.Click -= HomeJumpToCalendarTodayEvent;
                if (timeDate is not null)
                    timeDate.Click -= HomeJumpToCalendarTodayEvent;
                if (timeDateDay is not null)
                    timeDateDay.Click -= HomeJumpToCalendarTodayEvent;

                //Add events
                if (calLine1 is not null)
                { calLine1.Click += TextViewTimeCalendarClickedEvent; calLine1.LongClick += TextViewTimeCalendarLongClickedEvent; }
                if (calLine2 is not null)
                { calLine2.Click += TextViewTimeCalendarClickedEvent; calLine2.LongClick += TextViewTimeCalendarLongClickedEvent; }
                if (calCount is not null)
                { calCount.Click += TextViewTimeCalendarCountClickedEvent; }
                if (clockCircle is not null) clockCircle.Click += CircleViewClockClickedEvent;
                if (onlyDate is not null) onlyDate.Click += HomeJumpToCalendarTodayEvent;
                if (onlyDateDay is not null) onlyDateDay.Click += HomeJumpToCalendarTodayEvent;
                if (timeDate is not null) timeDate.Click += HomeJumpToCalendarTodayEvent;
                if (timeDateDay is not null) timeDateDay.Click += HomeJumpToCalendarTodayEvent;

                if (mySettings == null) { mySettings = new SimpleStorage("SettingsHome" + myParentPage.ModuleID); }
                if (!mySettings.Get("HomeDisplayTime", true)) { hasClock = false; if (myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutClockArea) is { } clockArea) clockArea.Visibility = ViewStates.Gone; }
                if (!mySettings.Get("HomeDisplayEvents", true)) { hasEvents = false; }
                if (!mySettings.Get("HomeDisplayWeather", true) & !mySettings.Get("HomeDisplaySunMoon", true) & !mySettings.Get("HomeDisplayNotifications", true) & !mySettings.Get("HomeDisplayConnectivity", true) & !mySettings.Get("HomeDisplayRoute", true) & !mySettings.Get("HomeDisplayHouse", false) & !mySettings.Get("HomeDisplayDevices", false)) { hasInfos = false; if (myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutTimeInfo) is { } layoutInfo) layoutInfo.Visibility = ViewStates.Gone; }

                try { DataPoolCalendarEvents.InitFinished -= CalendarLoaded; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { DataPoolCalendarEvents.InitFinished += CalendarLoaded; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CalendarLoaded(object? sender, DataPoolInitEventArgs args)
        {
            try
            {
                if ((args.Success && args.DataChanged) || (args.Success && EventsUpdateLastTime < args.LastUpdate))
                {
                    LoadEvents();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void LoadEvents()
        {
            try
            {
                EventsUpdateLastTime = DateTime.Now;
                CalendarTodayEvents = hasEvents ? DataPoolCalendarEvents.GetEventsForNext25h() : new List<CalendarEvent>();
                SwitchEventNextEntry(true);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CircleViewClockClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                if (mySettings.Get("HomeClockClickStartStandardAlarm", false))
                {
                    Intent mClockIntent = new Intent(AlarmClock.ActionShowAlarms);
                    mClockIntent.SetFlags(ActivityFlags.NewTask);
                    StartActivity(mClockIntent);
                }
                else
                {
                    ShowPopUpTimer();
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ShowPopUpTimer()
        {
            try
            {
                if (AppLayout.PopUpShowing) return;
                AppLayout.PopUpShowing = true;
                HomeTimer myPopUp = new HomeTimer(Activity!);
                try { myPopUp.Closed -= TimerPopUpClosed; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { myPopUp.Closed += TimerPopUpClosed; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                myPopUp.ShowDialog();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerPopUpClosed(object? sender, bool dirty)
        {
            try
            {
                AppLayout.PopUpShowing = false;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TextViewTimeCalendarClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                if (CalendarTodayEvents.Count > 0 && TodayEventsNextItem >= 0 && TodayEventsNextItem < CalendarTodayEvents.Count)
                {
                    JumpToCalendar?.Invoke(this, CalendarTodayEvents[TodayEventsNextItem].EventStartDate.Date);
                }
                else
                {
                    JumpToCalendar?.Invoke(this, DateTime.Now.Date);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TextViewTimeCalendarLongClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                TodayEventsNextItem = -1;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TextViewTimeCalendarCountClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                if (CalendarTodayEvents.Count > 1)
                {
                    SwitchEventNextEntry(true);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitData()
        {
            try
            {
                if (Activity != null && myView != null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            UpdateLastTry = DateTime.Now;
                            UpdateLastTime = DateTime.Now;
                            InitInformation();
                            isInitilized = true;
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetLayout()
        {
            try
            {
                ModuleLayout myModuleLayout = new ModuleLayout();
                ModuleMargin myViewInnerMargin = myModuleLayout.GetModuleMargins(myParentPage.PageStyle, myParentPage.PageModuleNum);
                myModuleLayout.SetModuleLayout(myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutTimeClock)!, myViewFrameStyle, myViewInnerMargin);
                AppLayout.AppLayoutApply(myView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutTimeClock)!);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void Redraw(bool SettingsChange = false)
        {
            try
            {
                if (myView != null)
                {
                    SetLayout();
                    if (SettingsChange) { UpdateLastTime = DateTime.MinValue; Init(); InitData(); }
                    else
                    {
                        if (myHomeStartWeather is not null) { myHomeStartWeather.Redraw(SettingsChange); }
                        if (myHomeStartSunMoon is not null) { myHomeStartSunMoon.Redraw(SettingsChange); }
                        if (myHomeStartNotifications is not null) { myHomeStartNotifications.Redraw(SettingsChange); }
                        if (myHomeStartConnectivity is not null) { myHomeStartConnectivity.Redraw(SettingsChange); }
                        if (myHomeStartHouse is not null) { myHomeStartHouse.Redraw(SettingsChange); }
                        if (myHomeStartDevices is not null) { myHomeStartDevices.Redraw(SettingsChange); }
                    }
                    LoadEvents();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        public async Task Reload()
        {
            lock (_reloadLock)
            {
                // ? FIX: Pr?fen ob bereits Reload l?uft
                if (_isReloading)
                {
                    return;
                }
                
                _isReloading = true;
            }

            try
            {
                if (myView != null)
                {
                    await Task.Run(() =>
                    {
                        try
                        {
                            if (myHomeStartWeather is not null) { myHomeStartWeather.Reload(); }
                            if (myHomeStartSunMoon is not null) { myHomeStartSunMoon.Reload(); }
                            if (myHomeStartNotifications is not null) { myHomeStartNotifications.Reload(); }
                            if (myHomeStartConnectivity is not null) { myHomeStartConnectivity.Reload(); }
                            if (myHomeStartHouse is not null) { myHomeStartHouse.Reload(); }
                            if (myHomeStartDevices is not null) { myHomeStartDevices.Reload(); }
                            SwitchToFirstModule();
                            LoadEvents();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            finally
            {
                lock (_reloadLock)
                {
                    _isReloading = false;
                }
            }
        }

        public void SwitchToFirstModule()
        {
            try
            {
                ViewPager2 viewPager = myView.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeInfo)!;
                if (viewPager.CurrentItem > 0)
                {
                    viewPager.SetCurrentItem(0, true);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetVisibleToUser(bool visible)
        {
            try
            {
                VisibleToUser = visible;
                if (Activity != null && myView != null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (VisibleToUser)
                            {
                                RefreshClockAndDay();
                                SetLayout();
                                if (VisibleToUser && UpdateLastTry.AddMinutes(1) < DateTime.Now && !isInitilized) { InitData(); }
                                //if (VisibleToUser && UpdateLastTry.AddMinutes(1) < DateTime.Now && (!isInitilized || UpdateLastTime.AddMinutes(UpdateInterval) < DateTime.Now)) { InitData(); }
                                SetVisibleToUserForChilds(GetVisibleFragment());
                            }
                            else
                            {
                                SetVisibleToUserForChilds("");
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public bool BackButtonHandle()
        {
            try
            {
                return false;
            }
            catch (Exception) { return false; }
        }

        public bool IsClockVisible()
        {
            try
            {
                return hasClock;
            }
            catch (Exception) { return false; }
        }

        public void AppsCheckNotifications()
        {
            try
            {
                if (myHomeStartNotifications != null) { myHomeStartNotifications.CheckNotifications(); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public bool SwitchRequest(bool reverse = false)
        {
            try
            {
                bool retVal = false;
                if (Activity is not null && myView is not null && VisibleToUser)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (hasEvents) { retVal = true; SwitchEventNextEntry(); }
                            if (hasInfos) { retVal = true; SwitchInformation(reverse); }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
                return retVal;
            }
            catch (Exception) { return false; }
        }

        public void TimerSwitchTick()
        {
            try
            {
                if (Activity is not null && myView is not null && VisibleToUser)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (myHomeStartWeather is not null) { myHomeStartWeather.TimerSwitchTick(); }
                            if (myHomeStartSunMoon is not null) { myHomeStartSunMoon.TimerSwitchTick(); }
                            if (myHomeStartNotifications is not null) { myHomeStartNotifications.TimerSwitchTick(); }
                            if (myHomeStartConnectivity is not null) { myHomeStartConnectivity.TimerSwitchTick(); }
                            if (myHomeStartHouse is not null) { myHomeStartHouse.TimerSwitchTick(); }
                            if (myHomeStartDevices is not null) { myHomeStartDevices.TimerSwitchTick(); }

                            if (UpdateLastTime.AddMinutes(UpdateInterval) < DateTime.Now)
                            {
                                LoadEvents();
                            }
                            else
                            {
                                if (hasEvents) { SwitchEventNextEntry(); }
                                if (hasInfos) { SwitchInformation(); }
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        #region TIME
        //****************************************************************************************************************
        //************************************** S T A R T   T I M E *****************************************************
        //****************************************************************************************************************

        private void TimerClockInit()
        {
            try
            {
                if (hasClock)
                {
                    if (ClockTimer is not null)
                    {
                        ClockTimer.Stop();
                        ClockTimer.Elapsed -= TimerClockEvent;
                        ClockTimer.Dispose();
                    }
                    ClockTimer = new System.Timers.Timer();
                    ClockTimer.Interval = 1000;
                    try { ClockTimer.Elapsed -= TimerClockEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { ClockTimer.Elapsed += TimerClockEvent; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    _lastClockDate = DateTime.Now.Date;
                    ClockTimer.Enabled = true;
                    ClockTimer.Start();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimerClockEvent(object? sender, System.Timers.ElapsedEventArgs e)
        {
            try
            {
                TimeSetTime();

                var today = DateTime.Now.Date;
                if (_lastClockDate != today)
                {
                    _lastClockDate = today;
                    LoadEvents();
                    CheckDailyClockTypeSwitch();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Updates clock, date and today's events immediately (e.g. after the app was inactive overnight).</summary>
        private void RefreshClockAndDay()
        {
            try
            {
                TimeSetTime();
                var today = DateTime.Now.Date;
                bool dayChanged = _lastClockDate != DateTime.MinValue && _lastClockDate != today;
                if (dayChanged || EventsUpdateLastTime.AddMinutes(UpdateInterval) < DateTime.Now)
                {
                    _lastClockDate = today;
                    LoadEvents();
                    if (dayChanged) { CheckDailyClockTypeSwitch(); }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TimeSetTime()
        {
            try
            {
                if (Activity is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (myView is null) return;

                            // Populate cache on first call after view creation.
                            _cachedProgressSeconds1 ??= myView.FindViewById<ProgressBar>(Resource.Id.progressBarTimeSeconds1);
                            _cachedProgressSeconds2 ??= myView.FindViewById<ProgressBar>(Resource.Id.progressBarTimeSeconds2);
                            _cachedTextTime         ??= myView.FindViewById<TextView>(Resource.Id.textViewTime);
                            _cachedTextMinute       ??= myView.FindViewById<TextView>(Resource.Id.textViewTimeMinute);
                            _cachedTextOnlyDate     ??= myView.FindViewById<TextView>(Resource.Id.textViewOnlyTimeDate);
                            _cachedTextOnlyDateDay  ??= myView.FindViewById<TextView>(Resource.Id.textViewOnlyTimeDateDay);
                            _cachedTextTimeDate     ??= myView.FindViewById<TextView>(Resource.Id.textViewTimeDate);
                            _cachedTextTimeDateDay  ??= myView.FindViewById<TextView>(Resource.Id.textViewTimeDateDay);
                            _cachedAnalogClock      ??= myView.FindViewById<AnalogClockView>(Resource.Id.analogClockViewTime);

                            var now = DateTime.Now;
                            if (_cachedProgressSeconds1 is not null) _cachedProgressSeconds1.Progress = now.Second;
                            if (_cachedProgressSeconds2 is not null) _cachedProgressSeconds2.Progress = now.Second;
                            // Only set text when it changed: every SetText on an autoSize TextView
                            // re-runs the auto-size search and allocates native Paint/StaticLayout objects.
                            bool is24Hour = Android.Text.Format.DateFormat.Is24HourFormat(myView.Context);
                            SetTextIfChanged(_cachedTextTime,        now.ToString(is24Hour ? "HH" : "%h"));
                            SetTextIfChanged(_cachedTextMinute,      now.Minute.ToString("00"));
                            SetTextIfChanged(_cachedTextOnlyDate,    now.ToShortDateString());
                            SetTextIfChanged(_cachedTextOnlyDateDay, GetDateWeekDay(now));
                            SetTextIfChanged(_cachedTextTimeDate,    now.ToShortDateString());
                            SetTextIfChanged(_cachedTextTimeDateDay, GetDateWeekDay(now));
                            _cachedAnalogClock?.SetTime(now);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void SetTextIfChanged(TextView? textView, string text)
        {
            if (textView is not null && textView.Text != text) textView.Text = text;
        }

        private void HomeJumpToCalendarTodayEvent(object? sender, EventArgs e)
        {
            try
            {
                JumpToCalendar?.Invoke(this, DateTime.Now);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static string GetDateWeekDay(DateTime CondDate)
        {
            string retval = CondDate.ToString("D");
            try
            {
                switch (CondDate.DayOfWeek)
                {
                    case DayOfWeek.Sunday: retval = Android.App.Application.Context.Resources!.GetString(Resource.String.Sunday); break;
                    case DayOfWeek.Monday: retval = Android.App.Application.Context.Resources!.GetString(Resource.String.Monday); break;
                    case DayOfWeek.Tuesday: retval = Android.App.Application.Context.Resources!.GetString(Resource.String.Tuesday); break;
                    case DayOfWeek.Wednesday: retval = Android.App.Application.Context.Resources!.GetString(Resource.String.Wednesday); break;
                    case DayOfWeek.Thursday: retval = Android.App.Application.Context.Resources!.GetString(Resource.String.Thursday); break;
                    case DayOfWeek.Friday: retval = Android.App.Application.Context.Resources!.GetString(Resource.String.Friday); break;
                    case DayOfWeek.Saturday: retval = Android.App.Application.Context.Resources!.GetString(Resource.String.Saturday); break;
                }

                return retval;
            }
            catch (Exception) { return retval; }
        }

        private void CheckToRemoveTodayPastEvents()
        {
            try
            {
                if (CalendarTodayEvents is not null)
                {
                    if (CalendarTodayEvents.Count > 0)
                    {
                        for (int i = CalendarTodayEvents.Count - 1; i > -1; i--)
                        {
                            if (CalendarTodayEvents[i].EventEndDate < DateTime.Now)
                            {
                                CalendarTodayEvents.RemoveAt(i);
                            }
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SwitchEventNextEntry(bool immediately = false)
        {
            try
            {
                if (Activity is not null && CalendarTodayEvents is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            CheckToRemoveTodayPastEvents();

                            string myCalVal1 = "";
                            string myCalVal2 = "";
                            string myCalTitle = "";
                            string myCalCountStr = "";

                            if (CalendarTodayEvents.Count > 0)
                            {
                                (_cachedLayoutDateOnly  ??= myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutDateOnly))!.Visibility  = ViewStates.Gone;
                                (_cachedLayoutDateEvents ??= myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutDateEvents))!.Visibility = ViewStates.Visible;

                                TodayEventsNextItem += 1;
                                if (TodayEventsNextItem >= CalendarTodayEvents.Count) { TodayEventsNextItem = 0; }

                                myCalVal1 = "";
                                myCalVal2 = "";

                                if (CalendarTodayEvents[TodayEventsNextItem].EventStartDate.Date == DateTime.Now.Date.AddDays(1))
                                {
                                    myCalVal1 = Resources.GetString(Resource.String.Tomorrow) + ": ";
                                }

                                myCalTitle = CalendarTodayEvents[TodayEventsNextItem].EventTitle;
                                if (myCalTitle.Trim() == "") { myCalTitle = GetText(Resource.String.Appointment); }
                                if ((CalendarTodayEvents[TodayEventsNextItem].EventStartDate.Hour == 0 & CalendarTodayEvents[TodayEventsNextItem].EventStartDate.Minute == 0) | (CalendarTodayEvents[TodayEventsNextItem].EventStartDate.Date < DateTime.Now.Date))
                                {
                                    myCalVal2 = myCalTitle;
                                }
                                else
                                {
                                    myCalVal1 = myCalVal1 + CalendarTodayEvents[TodayEventsNextItem].EventStartDate.ToString("t");
                                    myCalVal2 = myCalTitle;
                                }

                                for (int i = 0; i <= CalendarTodayEvents.Count - 1; i++)
                                {
                                    if (i == TodayEventsNextItem) { myCalCountStr = myCalCountStr + "\u25CF "; } // ? filled circle (current event)
                                    else { myCalCountStr = myCalCountStr + "\u25CB "; } // ? empty circle (other events)
                                }

                                TextView myDescTextView1 = (_cachedCalEventLine1 ??= myView.FindViewById<TextView>(Resource.Id.textViewTimeCalendarEventLine1))!;
                                TextView myDescTextView2 = (_cachedCalEventLine2 ??= myView.FindViewById<TextView>(Resource.Id.textViewTimeCalendarEventLine2))!;
                                TextView myCountTextView = (_cachedCalCount       ??= myView.FindViewById<TextView>(Resource.Id.textViewTimeCalendarCount))!;
                                int AnimDuration = 1000;
                                if (immediately) { AnimDuration = 200; }

                                if (CalendarTodayEvents.Count > 1)
                                {
                                    ObjectAnimator myFadeOut1 = ObjectAnimator.OfFloat(myDescTextView1, "alpha", 0f)!;
                                    myFadeOut1.SetDuration(AnimDuration);
                                    myFadeOut1.StartDelay = 0;
                                    myFadeOut1.AnimationEnd += delegate
                                    {
                                        myCountTextView.Text = myCalCountStr.Trim();
                                        if (myCalVal1 != "" && myCalVal2 != "")
                                        {
                                            myDescTextView1.Text = myCalVal1;
                                            ObjectAnimator myFadeOut2 = ObjectAnimator.OfFloat(myDescTextView2, "alpha", 0f)!;
                                            myFadeOut2.SetDuration(AnimDuration);
                                            myFadeOut2.StartDelay = 0;
                                            myFadeOut2.AnimationEnd += delegate
                                            {
                                                myDescTextView2.Text = myCalVal2;
                                                ObjectAnimator myFadeIn2 = ObjectAnimator.OfFloat(myDescTextView2, "alpha", 1f)!;
                                                myFadeIn2.SetDuration(AnimDuration);
                                                myFadeIn2.Start();
                                            };
                                            myFadeOut2.Start();
                                        }
                                        else
                                        {
                                            myDescTextView1.Text = myCalVal2;
                                            myDescTextView2.Text = "";
                                        }
                                        ObjectAnimator myFadeIn1 = ObjectAnimator.OfFloat(myDescTextView1, "alpha", 1f)!;
                                        myFadeIn1.SetDuration(AnimDuration);
                                        myFadeIn1.Start();
                                    };
                                    myFadeOut1.Start();
                                }
                                else
                                {
                                    myCountTextView.Text = myCalCountStr.Trim();
                                    if (myCalVal1 != "" && myCalVal2 != "")
                                    {
                                        myDescTextView1.Text = myCalVal1;
                                        myDescTextView2.Text = myCalVal2;
                                    }
                                    else
                                    {
                                        myDescTextView1.Text = myCalVal2;
                                        myDescTextView2.Text = "";
                                    }
                                }
                            }
                            else
                            {
                                (_cachedLayoutDateOnly  ??= myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutDateOnly))!.Visibility  = ViewStates.Visible;
                                (_cachedLayoutDateEvents ??= myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutDateEvents))!.Visibility = ViewStates.Gone;
                                (_cachedCalCount         ??= myView.FindViewById<TextView>(Resource.Id.textViewTimeCalendarCount))!.Text        = "";
                                (_cachedCalEventLine1    ??= myView.FindViewById<TextView>(Resource.Id.textViewTimeCalendarEventLine1))!.Text    = "";
                                (_cachedCalEventLine2    ??= myView.FindViewById<TextView>(Resource.Id.textViewTimeCalendarEventLine2))!.Text    = "";
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        //****************************************************************************************************************
        //*************************************** E N D  T I M E *********************************************************
        //****************************************************************************************************************
        #endregion TIME

        #region Information
        //****************************************************************************************************************
        //******************************** S T A R T   I N F O R M A T I O N**********************************************
        //****************************************************************************************************************
        private void InitInformation()
        {
            try
            {
                if (myView is not null && Activity is not null)
                {
                    int modAdded = 0;
                    ViewPager2 viewPager = myView.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeInfo)!;
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            viewPager.OffscreenPageLimit = 1;
                            viewPager.NestedScrollingEnabled = false;

                            if (_pageChangeCallback is not null)
                            {
                                viewPager.UnregisterOnPageChangeCallback(_pageChangeCallback);
                                _pageChangeCallback.PageSelected -= ViewPagerPageSelected;
                                _pageChangeCallback.Dispose();
                                _pageChangeCallback = null;
                            }
                            if (viewPager.Adapter is ViewPagerPageAdapter oldClockAdapter)
                            {
                                oldClockAdapter.RemoveAllFragments();
                                viewPager.Adapter = null;
                                oldClockAdapter.Dispose();
                            }
                            ViewPagerPageAdapter viewPagerAdapter = new ViewPagerPageAdapter(this);

                            //if (viewPagerAdapter == null)
                            //{
                            //    viewPagerAdapter = new ViewPagerPageAdapter(Activity);
                            //}
                            //else
                            //{
                            //    viewPagerAdapter.Clear();
                            //    viewPager.ClearDisappearingChildren();
                            //}

                            if (mySettings.Get("HomeDisplayWeather", true))
                            {
                                myHomeStartWeather = new HomeStartClockWeather();
                                //myHomeStartWeather.SetVisibleToUser(VisibleToUser);
                                viewPagerAdapter.AddFragment(myHomeStartWeather, "HomeWeather");
                                modAdded += 1;
                                try { myHomeStartWeather.JumpToWeather -= HomeWeatherItemClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myHomeStartWeather.JumpToWeather += HomeWeatherItemClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }

                            if (mySettings.Get("HomeDisplayNotifications", true) && NotificationManagerCompat.GetEnabledListenerPackages(Android.App.Application.Context)!.Contains(Android.App.Application.Context.PackageName!))
                            {
                                myHomeStartNotifications = new HomeStartClockNotifications();
                                //myHomeStartNotifications.SetVisibleToUser(VisibleToUser);
                                viewPagerAdapter.AddFragment(myHomeStartNotifications, "HomeNotifications");
                                modAdded += 1;
                                try { myHomeStartNotifications.JumpToAppsWithNotifications -= JumpToNotificationApps; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myHomeStartNotifications.JumpToAppsWithNotifications += JumpToNotificationApps; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }

                            if (mySettings.Get("HomeDisplaySunMoon", true))
                            {
                                myHomeStartSunMoon = new HomeStartClockSunMoon();
                                //myHomeStartSunMoon.SetVisibleToUser(VisibleToUser);
                                viewPagerAdapter.AddFragment(myHomeStartSunMoon, "HomeSunMoon");
                                modAdded += 1;
                                try { myHomeStartSunMoon.JumpToWeather -= HomeWeatherItemClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                try { myHomeStartSunMoon.JumpToWeather += HomeWeatherItemClicked; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }

                            if (mySettings.Get("HomeDisplayHouse", false))
                            {
                                myHomeStartHouse = new HomeStartClockHouse();
                                viewPagerAdapter.AddFragment(myHomeStartHouse, "HomeHouse");
                                modAdded += 1;
                            }

                            if (mySettings.Get("HomeDisplayDevices", false))
                            {
                                myHomeStartDevices = new HomeStartClockDevices { Settings = mySettings };
                                viewPagerAdapter.AddFragment(myHomeStartDevices, "HomeDevices");
                                modAdded += 1;
                            }

                            if (mySettings.Get("HomeDisplayConnectivity", true))
                            {
                                myHomeStartConnectivity = new HomeStartClockConnectivity();
                                //myHomeStartConnectivity.SetVisibleToUser(VisibleToUser);
                                viewPagerAdapter.AddFragment(myHomeStartConnectivity, "HomeConnectiviity");
                                modAdded += 1;
                            }

                            if (modAdded > 0)
                            {
                                myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutTimeInfo)!.Visibility = ViewStates.Visible;

                                _pageChangeCallback = new ViewPagerPageChangeCallBack(modAdded);
                                _pageChangeCallback.PageSelected += ViewPagerPageSelected;
                                viewPager.RegisterOnPageChangeCallback(_pageChangeCallback);
                            }
                            else
                            {
                                myView.FindViewById<LinearLayout>(Resource.Id.linearLayoutTimeInfo)!.Visibility = ViewStates.Gone;
                            }

                            viewPager.Adapter = viewPagerAdapter;
                            viewPager.OffscreenPageLimit = Helpers.DevicePerformance.LimitInnerOffscreen(modAdded);
                            myView.RequestLayout();

                            // ? FIX: Post mit Delay, damit ViewPager Zeit hat, das erste Fragment zu erstellen
                            myView.PostDelayed(() =>
                            {
                                try
                                {
                                    SetVisibleToUserForChilds(VisibleToUser ? GetVisibleFragment() : "");
                                }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }, 50);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void HomeWeatherItemClicked(object? sender, int itemId)
        {
            try
            {
                JumpToWeather?.Invoke(this, itemId);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void JumpToNotificationApps(object? sender, string noteCategory)
        {
            try
            {
                JumpToAppsWithNotifications?.Invoke(this, noteCategory);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ViewPagerPageSelected(object? sender, int position)
        {
            try
            {
                if (VisibleToUser)
                {
                    SetVisibleToUserForChilds(GetVisibleFragment());
                }
                else
                {
                    SetVisibleToUserForChilds("");
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void SetVisibleToUserForChilds(string visibleFragment)
        {
            try
            {
                // Only the page named by visibleFragment is visible; "" hides all pages
                if (myHomeStartWeather is not null) { myHomeStartWeather.SetVisibleToUser(visibleFragment == "HomeWeather"); }
                if (myHomeStartSunMoon is not null) { myHomeStartSunMoon.SetVisibleToUser(visibleFragment == "HomeSunMoon"); }
                if (myHomeStartNotifications is not null) { myHomeStartNotifications.SetVisibleToUser(visibleFragment == "HomeNotifications"); }
                if (myHomeStartConnectivity is not null) { myHomeStartConnectivity.SetVisibleToUser(visibleFragment == "HomeConnectiviity"); }
                if (myHomeStartHouse is not null) { myHomeStartHouse.SetVisibleToUser(visibleFragment == "HomeHouse"); }
                if (myHomeStartDevices is not null) { myHomeStartDevices.SetVisibleToUser(visibleFragment == "HomeDevices"); }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public string GetVisibleFragment()
        {
            try
            {
                if (myView != null)
                {
                    ViewPager2 viewPager = myView.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeInfo)!;
                    ViewPagerPageAdapter adapter = (ViewPagerPageAdapter)viewPager!.Adapter!;
                    if (adapter is not null && adapter.AdapterFragments.Count > 0)
                    {
                        int idx = viewPager.CurrentItem;
                        return idx >= 0 && idx < adapter.AdapterFragments.Count
                            ? adapter.AdapterFragments[idx].Name
                            : string.Empty;
                    }
                }
                return "";
            }
            catch (Exception) { return ""; }
        }

        private void SwitchInformation(bool reverse = false)
        {
            try
            {
                if (Activity is not null)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            ViewPager2 viewPager = myView.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeInfo)!;
                            if (viewPager!.Adapter is not null && viewPager.Adapter.ItemCount > 1)
                            {
                                if (!reverse)
                                {
                                    if (viewPager.CurrentItem < viewPager.Adapter.ItemCount - 1)
                                    {
                                        viewPager.SetCurrentItem(viewPager.CurrentItem + 1, true);
                                    }
                                    else
                                    {
                                        viewPager.SetCurrentItem(0, true);
                                    }
                                }
                                else
                                {
                                    if (viewPager.CurrentItem > 0)
                                    {
                                        viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                                    }
                                    else
                                    {
                                        viewPager.SetCurrentItem(viewPager.Adapter.ItemCount - 1, true);
                                    }
                                }
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        #endregion Information
        //****************************************************************************************************************
        //********************************** E N D   I N F O R M A T I O N************************************************
        //****************************************************************************************************************

    }
}
