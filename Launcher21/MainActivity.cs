using Android.Animation;
using Android.Appwidget;
using Android.Content;
using Android.Content.PM;
using Android.Hardware;
using Android.OS;
using AndroidX.Activity.Result;
using AndroidX.AppCompat.App;
using Launcher21.Models;

namespace Launcher21;

//[Application(UsesCleartextTraffic = true, SupportsRtl = true, ResizeableActivity = true)]
[Activity(
    Label = "@string/app_name",
    Theme = "@style/AppThemeLauncher",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode,
    ShowForAllUsers = true,
    SupportsPictureInPicture = true)]
[IntentFilter([Intent.ActionMain], Categories = [Intent.CategoryHome, Intent.CategoryDefault, Intent.CategoryLauncher])]
public partial class MainActivity : AppCompatActivity, 
    ISensorEventListener, Google.Android.Material.Navigation.NavigationView.IOnNavigationItemSelectedListener
{
    #region Constants
    private const int DataInitIntervalMinutes = 30;
    #endregion

    #region Static Properties
    public static MainActivity? Instance { get; set; }
    #endregion

    // ? NEW: PowerManager and WakeLock for background tasks
    #region PowerManager Properties
    private PowerManager? _powerManager;
    private PowerManager.WakeLock? _wakeLock;
    private readonly object _wakeLockLock = new();
    #endregion

    // Screen scheduler: tracks last hour for which wake/off was triggered
    #region Screen Scheduler Properties
    private Android.App.Admin.DevicePolicyManager? _devicePolicyManager;
    private bool _turnOffScreenAfterDeviceAdminSettings;
    private int _lastScheduledScreenWakeHour = -1;
    private int _lastScheduledScreenOffHour  = -1;
    /// <summary>
    /// True after the first CheckKeepScreenOn() call. Ensures the startup
    /// catch-up check (missed Von/Bis boundary) runs exactly once per session.
    /// Resets when settings change so a new Von/Bis value is evaluated immediately.
    /// </summary>
    private bool _scheduledScreenStartupCheckDone;
    #endregion

    #region Page and Navigation Properties
    protected List<PageContainerInfo>? myPageContainers { get; set; }
    protected int currentViewPagerPage { get; set; }
    protected int currentBottomNavigationSelectedButton { get; set; }

    protected Dictionary<int, DateTime> _lastPageReloadTimes { get; set; } = new();

    // Cached reference to the main ViewPager2. FindViewById walks the entire view
    // tree (incl. WebViews and all already-instantiated pages) which empirically
    // takes 1–4 s after some uptime and is the single biggest source of UI stalls
    // on tap. The cache is invalidated whenever the layout is rebuilt (soft restart).
    private AndroidX.ViewPager2.Widget.ViewPager2? _mainViewPagerCached;
    protected AndroidX.ViewPager2.Widget.ViewPager2? MainViewPager
    {
        get
        {
            var vp = _mainViewPagerCached;
            // Only invalidate when the underlying Java peer is actually gone.
            // IsAttachedToWindow can momentarily be false during recovery toggles
            // (orientation flip, layout flush) — using it as an invalidation
            // criterion would re-trigger the full FindViewById tree-traversal we
            // are explicitly trying to avoid.
            if (vp is not null && vp.Handle != IntPtr.Zero)
                return vp;
            _mainViewPagerCached = FindViewById<AndroidX.ViewPager2.Widget.ViewPager2>(Resource.Id.viewpagerMain);
            return _mainViewPagerCached;
        }
    }
    protected void InvalidateMainViewPagerCache() => _mainViewPagerCached = null;
    #endregion

    #region Restart Guard Properties
    private bool _isRestarting;
    private bool _softRestartPosted;
    private bool _softRestartPending;
    private int _softRestartPendingPage;
    private Handler? _restartHandler;
    private ViewPagerPageChangeCallBack? _currentPageChangeCallback;
    #endregion

    /// <summary>Shared main-looper handler for all partials — avoids a new JNI wrapper per PostDelayed call.</summary>
    private Handler? _mainHandler;

    #region Navigation Fallback Properties
    /// <summary>
    /// Zeitstempel des letzten tatsächlichen ViewPager-Seitenwechsels (gefeuert via PageSelected-Callback).
    /// Wird verwendet um zu entscheiden, ob bei BottomNav-Tap SmoothScroll (nach längerer Inaktivität)
    /// oder direkter Sprung (bei aktiver Nutzung) verwendet werden soll.
    /// </summary>
    private DateTime _lastViewPagerPageChange = DateTime.MinValue;

    // Timestamp of the last WakeUpViewPagerCompositor call.
    // Compared against AppLayout.UserLastAction to ensure the compositor
    // wake-up fires at most once per inactivity period instead of on every
    // 5-second timer tick (which caused the "dispatchDraw: sajjad1" flood).
    private DateTime _lastViewPagerWakeUp = DateTime.MinValue;

    private Handler? _navigateFallbackHandler;
    private Java.Lang.Runnable? _navigateFallbackRunnable;
    private readonly List<Java.Lang.Runnable> _navigateFallbackRunnables = new();
    // Tracks consecutive periodic resyncs that observed the same wrong physical position.
    // After 2 consecutive identical mismatches we trigger a hard adapter-reattach because
    // SetCurrentItem is provably being silently dropped by the inner RecyclerView.
    private int _lastStuckActualPos = -1;
    private int _stuckResyncCount;
    private DateTime _lastAdapterReattach = DateTime.MinValue;
    private int _hardRecoverAttempts;
    #endregion

    #region Timer Properties
    protected System.Timers.Timer? timerClock { get; set; }
    protected System.Timers.Timer? timerMain { get; set; }
    protected bool ClockVisible { get; set; } = true;
    protected DateTime TimerLastSwitch { get; set; } = DateTime.MinValue;
    // Cached view reference — FindViewById creates a new JNI wrapper on every call;
    // caching it here avoids ~120 leaked wrappers/minute from the 1-Hz clock timer.
    private TextView? _clockViewCached;
    #endregion

    #region Light Mode Properties
    protected DateTime ModeAutoLightSwitchLastCheck { get; set; } = DateTime.Now.AddSeconds(-30);
    protected int ModeAutoLightSwitchLightVal { get; set; }
    protected int ModeAutoLightSwitchLightCount { get; set; } = 1;
    #endregion

    #region Sensor Properties
    protected SensorManager? mySensorManager { get; set; }
    protected Sensor? mySensorLight { get; set; }
    #endregion

    #region Initialization and Data Properties
    protected bool IsInitialized { get; set; }
    protected DateTime DataInitLastStart { get; set; } = DateTime.MinValue;
    protected int DataInitInterval { get; set; } = DataInitIntervalMinutes;
    protected DateTime InternetLastAvailable { get; set; } = DateTime.Now;
    private volatile bool _internetWasOffline;
    public DateTime LocalNetworkLastAvailable { get; set; } = DateTime.Now;
    protected DateTime SetVisibleToUserLastCall { get; set; } = DateTime.MinValue;
    protected int SetVisibleToUserLastPage { get; set; } = -1;
    protected int BottomNavLastStyledPage { get; set; } = -1;
    #endregion

    #region Activity Result Properties
    protected ActivityResultCallback? _activityResultCallback { get; set; }
    protected ActivityResultLauncher? _activityResultLauncher { get; set; }
    #endregion

    #region App Install and Launch Properties
    protected AppInstallListener? appInstallListener { get; set; }
    protected ApplicationApps? myAppsToLaunchInside { get; set; }
    protected bool coverScreenVisible { get; set; }
    private bool _isDrawingStartupCover;
    private const long AfterBootHintPeriodMs = 5 * 60 * 1000;
    #endregion

    #region Widget Properties
    protected AppWidgetManager? mAppWidgetManager { get; set; }
    protected AppWidgetHost? mAppWidgetHost { get; set; }
    protected AppWidgetHostView? hostView { get; set; }
    #endregion

    #region Screen Orientation Properties
    protected ScreenOrientation fullScreenOriginalOrientation { get; set; }
    protected Android.Content.Res.Orientation fullScreenOriginalAppOrientation { get; set; }
    #endregion

    #region Settings Properties
    protected bool SettingDoRotate { get; set; } = true;
    protected bool SettingHomeToHome { get; set; }

    /// <summary>
    /// Set before launching a system UI from within the app (e.g. delete confirmation),
    /// so the next OnResume does not trigger HomeToHome.
    /// </summary>
    internal static bool SuppressHomeToHomeOnce { get; set; }

    /// <summary>
    /// True once the activity was fully stopped (another app/screen in front).
    /// System dialogs and overlays (delete/permission confirmations, share sheet)
    /// only pause the activity and must not trigger HomeToHome.
    /// </summary>
    private bool _wasStoppedSinceResume;
    protected bool SettingHomeOnInactivity { get; set; }
    protected bool SettingKeepScreenOn { get; set; }
    protected int SettingKeepScreenOnFrom { get; set; }
    protected int SettingKeepScreenOnTo { get; set; }
    private bool _lastKeepScreenOnPowerOk = true;
    protected DateTime SettingKeepScreenOnLastCheck { get; set; } = DateTime.MinValue;
    #endregion

    #region CancellationTokenSource
    private CancellationTokenSource? _backgroundTasksCancellation;
    #endregion

    #region AppStartFlow
    private Launcher21.PermissionCheck.AppStartFlow? _startFlow;
    #endregion

    #region Timer Reentrancy Guard
    /// <summary>
    /// Reentrancy guard for TimerMainEvent. 0 = idle, 1 = busy.
    /// Prevents concurrent execution when System.Timers.Timer fires
    /// while the previous handler is still running (AutoReset = true).
    /// </summary>
    private int _timerMainBusy;

    /// <summary>
    /// Timestamp (UTC ticks) when _timerMainBusy was last acquired.
    /// Used by the watchdog in TimerMainEvent to force-reset a stuck guard:
    /// a hung DataPool refresh, a swallowed exception that bypasses the finally,
    /// or a ThreadPool starvation can otherwise leave _timerMainBusy = 1 forever
    /// — which silently disables ALL periodic work (CheckViewPagerScrollState,
    /// CheckVisibleToUser, ...) and explains the "after a few minutes nothing
    /// works any more" symptom.
    /// </summary>
    private long _timerMainBusySinceTicks;

    /// <summary>
    /// Reentrancy guard for the (potentially long-running) DataPool refresh
    /// fired off by TimerMainEvent. 0 = no refresh in flight, 1 = busy.
    /// Decoupled from <see cref="_timerMainBusy"/> so that a slow or hung
    /// refresh cannot block the lightweight periodic tasks
    /// (CheckViewPagerScrollState, CheckBottomNavigationMatch, status tile
    /// poll, ...) which must continue to fire every 5 s — otherwise the
    /// BottomNavigation page-switch recovery and the StatusTile refresh
    /// silently die together after a few minutes.
    /// </summary>
    private int _dataPoolRefreshBusy;

    /// <summary>
    /// UTC ticks of the last successful PerformPeriodicTasks() invocation.
    /// Used by TimerMainEvent's self-heal path: if more than ~30 s pass without
    /// a periodic tick (e.g. _timerMainBusy or _dataPoolRefreshBusy stuck at 1
    /// because of a hung refresh, a thread-pool starvation, or a crash that
    /// bypassed the finally block), force-reset both guards so periodic work
    /// can resume — this is the long-tail fix for the "after some time the
    /// BottomNav stops switching and the StatusTile goes blank" symptom.
    /// </summary>
    private long _lastPeriodicTickTicks = DateTime.UtcNow.Ticks;
    #endregion
    
    // ? NEW: WakeLock management methods
    
    /// <summary>
    /// Acquires a partial wake lock to keep CPU running during background tasks.
    /// Prevents the device from going into deep sleep during critical operations.
    /// </summary>
    private void AcquireWakeLock()
    {
        lock (_wakeLockLock)
        {
            try
            {
                if (_powerManager is null)
                {
                    _powerManager = (PowerManager?)GetSystemService(PowerService);
                }
                
                if (_powerManager is not null && (_wakeLock is null || !_wakeLock.IsHeld))
                {
                    _wakeLock = _powerManager.NewWakeLock(WakeLockFlags.Partial, "Launcher21::BackgroundTask");
                    _wakeLock?.Acquire(10 * 60 * 1000L); // Max 10 minutes
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
    
    /// <summary>
    /// Releases the wake lock if currently held.
    /// Should be called after background tasks complete or on error.
    /// </summary>
    private void ReleaseWakeLock()
    {
        lock (_wakeLockLock)
        {
            try
            {
                if (_wakeLock?.IsHeld == true)
                {
                    _wakeLock.Release();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                _wakeLock?.Dispose();
                _wakeLock = null;
            }
        }
    }

    // ? NEW: Inactivity tracking for DataPool updates
    #region Inactivity Tracking
    private DateTime _appLastActiveTime = DateTime.Now;
    private const int InactivityThresholdMinutes = 30; // Threshold for "longer inactivity"
    #endregion

    #region Cover Screen Animation
    /// <summary>
    /// Tracks the running cover-screen fade-out ObjectAnimator so it can be
    /// cancelled before a new restart starts a fresh animation.
    /// Without cancellation, two animators fight over coverView.Alpha and the
    /// old AnimationEnd callback can set coverView to Gone at the wrong time.
    /// </summary>
    private ObjectAnimator? _coverScreenAnimator;
    #endregion
}
