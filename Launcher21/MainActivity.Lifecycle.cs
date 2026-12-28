using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Runtime;
using Android.Views;
using AndroidX.Activity.Result.Contract;
using AndroidX.Core.View;
using AndroidX.DrawerLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Launcher21.Models.Apps;
using Launcher21.Models;
using Launcher21.Models.Devices;
using Microsoft.Maui.ApplicationModel;

namespace Launcher21;

public partial class MainActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

            OnBackPressedDispatcher.AddCallback(this, new MainBackPressedCallback(this));

            // Cache a shared
            if (Android.OS.Looper.MainLooper is { } looper)
                _mainHandler = new Android.OS.Handler(looper);

            // Install the crash logger as early as possible so that any exception
            // that occurs during startup is also captured in the log file.
            Launcher21.Helpers.CrashLogger.Install(this);

            // Suppress AutofillManager log spam for the entire window.
            // The manifest-level android:importantForAutofill on <application> is ignored
            // by the framework at runtime; the flag must be set on the actual DecorView.
            if (Window?.DecorView is Android.Views.View decorView)
                decorView.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;

            // Raise .NET ThreadPool minimum worker/IO threads to avoid starvation.
            // Default min == ProcessorCount; once exceeded, the ThreadPool only adds
            // ~1 thread / 0.5 s. With many fire-and-forget Task.Run calls (device
            // updates, polling, persistence) and a few blocking sync-over-async
            // hops in DevicesPersistence (Task.Run(...).GetAwaiter().GetResult(),
            // SemaphoreSlim.Wait()), workers can stall, which serializes
            // System.Timers.Timer ticks and Handler.Post continuations - matching
            // the "after a few minutes nothing periodic happens" symptom.
            try
            {
                System.Threading.ThreadPool.GetMinThreads(out var curWorker, out var curIo);
                int targetWorker = System.Math.Max(curWorker, 32);
                int targetIo = System.Math.Max(curIo, 32);
                if (targetWorker != curWorker || targetIo != curIo)
                {
                    System.Threading.ThreadPool.SetMinThreads(targetWorker, targetIo);
                }
            }
            catch (System.Exception) { }

            // Initialize fullscreen orientation tracking
            fullScreenOriginalOrientation = ScreenOrientation.Unspecified;
            fullScreenOriginalAppOrientation = Android.Content.Res.Orientation.Undefined;

            // Initialize Platform
            TryExecute(() => Platform.Init(this, savedInstanceState), "Platform.Init");

            ReplacePreviousInstance();

            _activityResultCallback = new ActivityResultCallback();
            _activityResultLauncher = RegisterForActivityResult(
                new ActivityResultContracts.StartActivityForResult(), 
                _activityResultCallback);

            // Register DataPool event handlers
            RegisterDataPoolEvents();

            // MAUI Connectivity query is thread-safe - run off the UI thread.
            _ = Task.Run(() => CheckInternetAvailable());

            // Initialize AppLayout
            TryExecute(() => AppLayout.Init(IsInMultiWindowMode), "AppLayout.Init");

            // Register app install listener
            TryExecute(() =>
            {
                appInstallListener = new AppInstallListener();
                IntentFilter intentFilter = new(Intent.ActionPackageAdded);
                intentFilter.AddDataScheme("package");
                intentFilter.AddAction(Intent.ActionPackageRemoved);
                RegisterReceiver(appInstallListener, intentFilter);
            }, "AppInstallListener registration");

            // Starte den gesamten Initialisierungs-Flow (Start() wird von OnResume ausgelöst)
            _startFlow = new PermissionCheck.AppStartFlow(this, () => CheckPermissionsFinished(this, true));
    }

    /// <summary>True once a newer MainActivity has taken over (see <see cref="ReplacePreviousInstance"/>).</summary>
    private bool IsReplaced => Instance is not null && Instance != this;

    /// <summary>
    /// When the app becomes the default launcher, Android starts it again in the separate home task although
    /// it is already running. Only one instance may remain, so the older one is removed including the
    /// welcome and settings pages opened from it.
    /// </summary>
    private void ReplacePreviousInstance()
    {
        var previous = Instance;
        Instance = this;

        // The previous instance may have scheduled an unload in OnStop that only its own OnRestart would cancel
        Launcher21.Helpers.BackgroundUnloader.Cancel();

        if (previous is null || previous == this || previous.IsDestroyed) return;
        TryExecute(() =>
        {
            if (previous.TaskId == TaskId)
                previous.Finish();
            else
                previous.FinishAndRemoveTask();
        }, "ReplacePreviousInstance");
    }

    /// <summary>
    /// Die Seiten/Fragmente werden bei jedem Start vollständig neu aufgebaut. Der von AndroidX
    /// gesicherte Fragment-/ActivityResult-Zustand ist daher nutzlos, kann aber bei vielen
    /// verschachtelten ViewPager-Fragmenten das Binder-Limit (~1 MB) überschreiten und beim
    /// Stoppen der Activity eine TransactionTooLargeException auslösen (App startet neu).
    /// </summary>
    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.Clear();
    }

    /// <summary>
    /// Registers event handlers for all DataPool initialization events.
    /// </summary>
    private void RegisterDataPoolEvents()
    {
        DataPoolApps.InitFinished -= DataPoolInitilized;
        DataPoolApps.InitFinished += DataPoolInitilized;
        
        DataPoolNews.InitFinished -= DataPoolInitilized;
        DataPoolNews.InitFinished += DataPoolInitilized;
        
        DataPoolPhoto.InitFinished -= DataPoolInitilized;
        DataPoolPhoto.InitFinished += DataPoolInitilized;
        
        DataPoolWeather.InitFinished -= DataPoolInitilized;
        DataPoolWeather.InitFinished += DataPoolInitilized;
        
        DataPoolMedia.InitFinished -= DataPoolInitilized;
        DataPoolMedia.InitFinished += DataPoolInitilized;
        
        Microsoft.Maui.Networking.Connectivity.ConnectivityChanged -= OnConnectivityChanged;
        Microsoft.Maui.Networking.Connectivity.ConnectivityChanged += OnConnectivityChanged;
    }
    
    /// <summary>
    /// Handles connectivity changes and updates network availability tracking.
    /// </summary>
    private void OnConnectivityChanged(object? sender, Microsoft.Maui.Networking.ConnectivityChangedEventArgs e)
    {
        try
        {
            CheckInternetAvailable();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Executes an action with error handling and logging.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    /// <param name="operationName">The name of the operation for logging purposes.</param>
    private static void TryExecute(Action action, string operationName)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("MainActivity", $"TryExecute failed [{operationName}]: {ex.Message}");
        }
    }

    protected override void OnPause()
    {
        try
        {
            Launcher21.Helpers.CrashLogger.Heartbeat("MainActivity.OnPause");
            _startFlow?.OnActivityPaused();
            // ? NEW: Track when app becomes inactive
            _appLastActiveTime = DateTime.Now;

            // Persist current device/sensor state so it survives app restarts
            _ = DataPoolDevices.ForceSave();

            TimersStartStop(false);
            mySensorManager?.UnregisterListener(this);

            // Exit fullscreen on all pages when app goes to background
            if (AppLayout.VideoShowingFullScreen && myPageContainers is not null)
            {
                foreach (PageContainerInfo myContainer in myPageContainers)
                {
                    try
                    {
                        myContainer.Container.MediaExitFullScreen();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                // Reset orientation tracking to prevent restore on resume
                fullScreenOriginalOrientation = ScreenOrientation.Unspecified;
                fullScreenOriginalAppOrientation = Android.Content.Res.Orientation.Undefined;

                AppLayout.VideoShowingFullScreen = false;
            }

            // Drop Glide's bitmap cache while we are in the background.
            Launcher21.Helpers.GlideImageLoader.ClearMemoryCaches();

            base.OnPause();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
    
    /// <summary>
    /// Wird gefeuert wenn das Window den Fokus gewinnt oder verliert - auch ohne
    /// Background/Foreground-Wechsel (z.B. nach einem Dialog oder nach langer Idle-Zeit).
    /// Nach längerer Inaktivität drosselt Android den Choreographer für dieses Window,
    /// was dazu führt dass ViewPager2-Animationen (SmoothScroll) in Zeitlupe laufen.
    /// Ein Layer-Toggle auf dem ViewPager + PostInvalidateOnAnimation zwingt den
    /// Choreographer, sofort wieder mit voller Frame-Rate zu schedulen.
    /// </summary>
    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);

        if (!hasFocus) return;

        try
        {
            var viewPager = MainViewPager;
            if (viewPager is not null)
            {
                // Update the wakeup timestamp so the 5-second timer does not
                // immediately repeat the compositor wake-up that just ran here.
                _lastViewPagerWakeUp = DateTime.Now;
                WakeUpViewPagerCompositor(viewPager);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        try
        {
            base.OnActivityResult(requestCode, resultCode, data);
            
            // Forward to LocationConfigDialog for floor plan image picker
            Settings.LocationConfigDialog.HandleActivityResult(requestCode, resultCode, data);
            ThemeEditorDialog.HandleActivityResult(requestCode, resultCode, data);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    protected override void OnResume()
    {
        try
        {
            base.OnResume();
            Launcher21.Helpers.CrashLogger.Heartbeat("MainActivity.OnResume");

            if (_turnOffScreenAfterDeviceAdminSettings)
            {
                _turnOffScreenAfterDeviceAdminSettings = false;
                if (SettingsGeneral.IsDeviceAdminActive(this))
                    TurnOffScreen();
            }

            // Re-run start flow when returning from launcher/notification settings
            if (!IsInitialized)
            {
                _startFlow?.Start();
                return;
            }

            // ? NEW: Check inactivity duration and update DataPools if needed
            var inactivityDuration = DateTime.Now - _appLastActiveTime;
            
            if (inactivityDuration.TotalMinutes >= InactivityThresholdMinutes)
            {
                
                // ? Check and update DataPools asynchronously
                Task.Run(async () =>
                {
                    try
                    {
                        await CheckAndUpdateDataPoolsAfterInactivity();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            
            // ? Reset last active time for next check
            _appLastActiveTime = DateTime.Now;

            // Restore orientation if coming back from fullscreen.
            // Always release to Unspecified so the system/sensor takes over -
            // using the saved value risks perpetual portrait-lock if it captured
            // the intermediate Portrait value from a prior RestoreOrientationWithDelay.
            if (fullScreenOriginalOrientation != ScreenOrientation.Unspecified)
            {
                try
                {
                    ConfigureScreenOrientation();
                    fullScreenOriginalOrientation = ScreenOrientation.Unspecified;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            AppLayout.UserLastAction = DateTime.Now;

            if (SettingHomeToHome && _wasStoppedSinceResume && !SuppressHomeToHomeOnce)
            {
                SwitchToFirstActivity();
            }
            SuppressHomeToHomeOnce = false;
            _wasStoppedSinceResume = false;

            if (Looper.MainLooper is not null)
            {
                (_mainHandler ?? new Handler(Looper.MainLooper)).PostDelayed(() =>
                {
                    try
                    {
                                            TimersStartStop(true);
                                                                    ActivateLightSensor();
                                                                    CheckKeepScreenOn();
                                                                    NavigateToPage(currentViewPagerPage);
                                                                    CheckBottomNavigationMatch(forceRefresh: true);
                                        }
                                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                    }, 500);
                                }
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }
    
    /// <summary>
    /// Checks all DataPools and updates them if necessary after a period of inactivity.
    /// Views will automatically update through existing InitFinished event handlers.
    /// </summary>
    private async Task CheckAndUpdateDataPoolsAfterInactivity()
    {
        try
        {
            var updateTasks = new List<Task>();
            var now = DateTime.Now;
            
            // ? Check DataPoolApps (Update every 30 minutes or if data changed)
            if (DataPoolApps.UpdateLastTime.AddMinutes(30) < now)
            {
                updateTasks.Add(DataPoolApps.Init(forceInit: false));
            }
            
            // ? Check DataPoolWeather (Update every 60 minutes)
            if (DataPoolWeather.UpdateLastTime.AddMinutes(60) < now)
            {
                updateTasks.Add(DataPoolWeather.Init(forceInit: false));
            }
            
            // ? Check DataPoolNews (Update every 30 minutes)
            if (DataPoolNews.UpdateLastTime.AddMinutes(30) < now)
            {
                updateTasks.Add(DataPoolNews.Init(forceInit: false));
            }
            
            // ? Check DataPoolCalendarEvents (Update every 60 minutes)
            if (DataPoolCalendarEvents.UpdateLastTime.AddMinutes(60) < now)
            {
                var storageUserSettings = new SimpleStorage("UserSettings");
                int monthPast = storageUserSettings.Get("CalendarPeriodMonthPast", 3);
                int monthFuture = storageUserSettings.Get("CalendarPeriodMonthFuture", 12);
                updateTasks.Add(DataPoolCalendarEvents.Init(forceInit: false, monthPast, monthFuture));
            }
            
            // ? Check DataPoolMedia (Update every 240 minutes = 4 hours)
            if (DataPoolMedia.UpdateLastTime.AddMinutes(240) < now)
            {
                updateTasks.Add(DataPoolMedia.Init(forceInit: false));
            }
            
            // ? Check DataPoolDevices (Update every 5 minutes)
            if (DataPoolDevices.UpdateLastTime.AddMinutes(5) < now)
            {
                // ? CHANGED: Use forceInit: false to prevent auto-discovery. 
                // This ensures we only load saved devices or keep existing ones, but don't scan for new ones automatically.
                updateTasks.Add(DataPoolDevices.Init(forceInit: false));
            }
            
            // ? Check DataPoolPhoto (Update every 60 minutes)
            if (DataPoolPhoto.UpdateLastTime.AddMinutes(60) < now)
            {
                updateTasks.Add(DataPoolPhoto.Init(forceInit: false));
            }
            
            if (updateTasks.Count > 0)
            {
                await Task.WhenAll(updateTasks);
                
                // ? Views update automatically through InitFinished events:
                // - InfoWeather listens to DataPoolWeather.InitFinished
                // - InfoNews listens to DataPoolNews.InitFinished
                // - ApplicationApps listens to DataPoolApps.InitFinished
                // - MediaRadio/TV/Photos listen to DataPoolMedia.InitFinished
                // - DevicesLights listens to DataPoolDevices.InitFinished
                // - etc.
            }
            else
            {
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        try
        {
            base.OnNewIntent(intent);
            // TODO: Handle app opened from notification tap.
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    protected override void OnStop()
    {
        try
        {
            TimersStartStop(false);
            _wasStoppedSinceResume = true;
            if (!IsReplaced)
            {
                DataPoolDevices.SuspendBackgroundConnections();
                Launcher21.Helpers.BackgroundUnloader.Schedule();
            }
            base.OnStop();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    protected override void OnRestart()
    {
        try
        {
            base.OnRestart();
            Launcher21.Helpers.BackgroundUnloader.Cancel();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Forwarded by Android when system-wide memory is tight.
    /// </summary>
    public override void OnTrimMemory(TrimMemory level)
    {
        try
        {
            // Memory-pressure warnings are frequently the last breadcrumb before
            // Android kills the app for running low on heap - record every one.
            Launcher21.Helpers.CrashLogger.Heartbeat(
                $"OnTrimMemory level={level} {Launcher21.Helpers.CrashLogger.MemorySnapshot()}");
            base.OnTrimMemory(level);
            Launcher21.Helpers.GlideImageLoader.OnTrimMemory(level);

            if (level == TrimMemory.RunningLow || level == TrimMemory.RunningCritical || level >= TrimMemory.Moderate)
                Launcher21.Helpers.DevicePerformance.MemoryPressure = true;

            // In the background and the system is reclaiming memory: unload right away
            // instead of waiting for the inactivity timeout.
            if (level >= TrimMemory.Background)
                Launcher21.Helpers.BackgroundUnloader.UnloadNow($"trim {level}");
            else if (level == TrimMemory.UiHidden || level == TrimMemory.RunningLow || level == TrimMemory.RunningCritical)
                Launcher21.Helpers.BackgroundUnloader.FullCollect();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public override void OnLowMemory()
    {
        try
        {
            Launcher21.Helpers.CrashLogger.Heartbeat(
                $"OnLowMemory {Launcher21.Helpers.CrashLogger.MemorySnapshot()}");
            base.OnLowMemory();
            Launcher21.Helpers.GlideImageLoader.ClearMemoryCaches();
            Launcher21.Helpers.BackgroundUnloader.FullCollect(force: true);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    protected override void OnDestroy()
    {
        try
        {
            bool isReplaced = IsReplaced;
            TimersStartStop(false);
            _startFlow?.Dispose();

            // Dispose timers so ThreadPool threads holding Elapsed references are released
            try { timerClock?.Dispose(); timerClock = null; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try { timerMain?.Dispose();  timerMain  = null; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Release cached view reference so the JNI handle is not kept alive
            _clockViewCached = null;

            // Unsubscribe DataPool events to prevent dead-object callbacks
            DataPoolApps.InitFinished    -= DataPoolInitilized;
            DataPoolNews.InitFinished    -= DataPoolInitilized;
            DataPoolPhoto.InitFinished   -= DataPoolInitilized;
            DataPoolWeather.InitFinished -= DataPoolInitilized;
            DataPoolMedia.InitFinished   -= DataPoolInitilized;

            // Unsubscribe from connectivity events
            Microsoft.Maui.Networking.Connectivity.ConnectivityChanged -= OnConnectivityChanged;
            Microsoft.Maui.Networking.Connectivity.ConnectivityChanged -= Connectivity_ConnectivityChanged!;

            // Fix 5: Clear static Instance to avoid memory leak on activity re-creation
            if (Instance == this)
                Instance = null;

            // CancellationToken aufräumen
            _backgroundTasksCancellation?.Cancel();
            _backgroundTasksCancellation?.Dispose();
            _backgroundTasksCancellation = null;

            // Release WakeLock on destroy
            ReleaseWakeLock();

            // Players and process are already used by the newer instance
            if (isReplaced)
            {
                mySensorManager?.UnregisterListener(this);
                if (appInstallListener is not null)
                {
                    UnregisterReceiver(appInstallListener);
                    appInstallListener = null;
                }
                base.OnDestroy();
                return;
            }

            // ? KRITISCH: Media Player Timer disposal
            try
            {
                MPlayer.Dispose();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // ? KRITISCH: Spotify Player Timer disposal
            try
            {
                SpotifyPlayer.Dispose();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            base.OnDestroy();

            Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        // Requires parameter "ConfigurationChanges = Android.Content.PM.ConfigChanges.AppOrientation | Android.Content.PM.ConfigChanges.ScreenSize" for activity (at top)
        // means App will handle orientation changes on their own
        // The layout is built afterwards with the new configuration
        if (_isDrawingStartupCover)
        {
            base.OnConfigurationChanged(newConfig);
            return;
        }

        try
        {
            TimersStartStop(false);
            base.OnConfigurationChanged(newConfig);

            if (!AppLayout.VideoShowingFullScreen)
            {
                bool isHandled = false;

                AppLayout.UserLastAction = DateTime.Now;

                int height = 0;
                int width = 0;

                if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                {
                    if (Platform.CurrentActivity?.Window?.WindowManager?.CurrentWindowMetrics is not { } metrics)
                        return;

                    height = metrics.Bounds.Height();
                    width = metrics.Bounds.Width();
                }
                else
                {
                    var display = Platform.CurrentActivity?.WindowManager?.DefaultDisplay;
                    var displayMetrics = new Android.Util.DisplayMetrics();
                    display?.GetRealMetrics(displayMetrics);
                    height = displayMetrics?.HeightPixels ?? 0;
                    width = displayMetrics?.WidthPixels ?? 0;
                }

                if (height == 0 || width == 0)
                    return;

                Android.Content.Res.Orientation orientation = height > width 
                    ? Android.Content.Res.Orientation.Portrait 
                    : Android.Content.Res.Orientation.Landscape;

                if (AppLayout.AppSize is not null && orientation == AppLayout.AppSize.Orientation
                    && height == AppLayout.AppSize.Height 
                    && width == AppLayout.AppSize.Width)
                {
                    var uiModeFlags = newConfig.UiMode & UiMode.NightMask;
                    
                    isHandled = (uiModeFlags, AppLayout.AppModeCurrent) switch
                    {
                        (UiMode.NightNo, AppLayout.AppModeValue.dark) => SwitchModeAndReturn(AppLayout.AppModeValue.light),
                        (UiMode.NightYes, AppLayout.AppModeValue.light) => SwitchModeAndReturn(AppLayout.AppModeValue.dark),
                        _ => false
                    };
                }
                else
                {
                    SoftRestart(currentViewPagerPage);
                    isHandled = true;
                }
                
                if (!isHandled)
                {
                    SetAppLayoutSmooth(true);
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        finally
        {
            TimersStartStop(true);
        }
    }

    /// <summary>
    /// Switches the app mode and returns true for use in switch expressions.
    /// </summary>
    /// <param name="mode">The target app mode.</param>
    /// <returns>Always returns true.</returns>
    private bool SwitchModeAndReturn(AppLayout.AppModeValue mode)
    {
        SwitchMode(mode);
        return true;
    }

    public override void OnUserInteraction()
    {
        try
        {
            AppLayout.UserLastAction = DateTime.Now;
            base.OnUserInteraction();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private sealed class MainBackPressedCallback(MainActivity activity) : AndroidX.Activity.OnBackPressedCallback(true)
    {
        public override void HandleOnBackPressed() => activity.HandleBackNavigation();
    }

#pragma warning disable CA1422
    public override void OnBackPressed() => HandleBackNavigation();
#pragma warning restore CA1422

    private void HandleBackNavigation()
    {
        try
        {
            DrawerLayout? drawer = FindViewById<DrawerLayout>(Resource.Id.drawerLayoutMain);
            if (drawer?.IsDrawerOpen(GravityCompat.Start) == true)
            {
                drawer.CloseDrawer(GravityCompat.Start);
                return;
            }

            ViewPager2? viewPager = MainViewPager;
            ViewPagerPageAdapter? adapter = viewPager?.Adapter as ViewPagerPageAdapter;

            if (adapter is null)
            {
                MoveToBackIfNotDefaultLauncher();
                return;
            }

            int containerIndex = -1;
            var fragments = adapter.AdapterFragments;
            if (fragments is not null && viewPager!.CurrentItem >= 0 && viewPager.CurrentItem < fragments.Count)
            {
                var fragment = fragments[viewPager.CurrentItem];
                if (fragment is not null && fragment.Name is not null)
                {
                    containerIndex = fragment.Name.ToLower() switch
                    {
                        "page100" => 0,
                        "page200" => 1,
                        "page300" => 2,
                        "page400" => 3,
                        "page500" => 4,
                        "page600" => 5,
                        _ => -1
                    };
                }
            }

            bool backHandled = false;
            if (containerIndex >= 0 && containerIndex < (myPageContainers?.Count ?? 0))
            {
                var container = myPageContainers?[containerIndex];
                if (container?.Container is not null)
                {
                    backHandled = container.Container.BackButtonHandle();
                }
            }

            if (!backHandled && viewPager?.CurrentItem > 0)
            {
                NavigateToPage(viewPager.CurrentItem - 1);
                backHandled = true;
            }

            if (!backHandled)
                MoveToBackIfNotDefaultLauncher();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void MoveToBackIfNotDefaultLauncher()
    {
        if (!IsDefaultLauncher())
            MoveTaskToBack(true);
    }

    private bool IsDefaultLauncher()
    {
        try
        {
            var home = new Intent(Intent.ActionMain).AddCategory(Intent.CategoryHome);
            var info = PackageManager?.ResolveActivity(home, PackageInfoFlags.MatchDefaultOnly);
            return info?.ActivityInfo?.PackageName == PackageName;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return true; }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, [GeneratedEnum] Android.Content.PM.Permission[] grantResults)
    {
        try
        {
            Platform.OnRequestPermissionsResult(requestCode, permissions, grantResults);
            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);

            // Forward to PermissionManager
            _startFlow?.PermissionManager?.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}
