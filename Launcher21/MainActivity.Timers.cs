using Android.Animation;
using Android.OS;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using AndroidX.ViewPager2.Widget;
using Launcher21.Models;
using Launcher21.Models.Apps;
using Launcher21.Models.Devices;

namespace Launcher21;

public partial class MainActivity
{
    /// <summary>
    /// Initializes the main timers for clock updates and periodic tasks.
    /// </summary>
    private void TimersInit()
    {
        try
        {
            InitializeClockTimer();
            InitializeMainTimer();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Initializes the clock timer that updates every second.
    /// </summary>
    private void InitializeClockTimer()
    {
        timerClock?.Dispose();
        timerClock = new System.Timers.Timer(1000);
        timerClock.Elapsed -= TimerClockEvent;
        timerClock.Elapsed += TimerClockEvent;
        timerClock.Enabled = true;
    }

    /// <summary>
    /// Initializes the main timer that runs periodic tasks every 5 seconds.
    /// </summary>
    private void InitializeMainTimer()
    {
        timerMain?.Dispose();
        timerMain = new System.Timers.Timer(5000);
        timerMain.Elapsed -= TimerMainEvent;
        timerMain.Elapsed += TimerMainEvent;
        timerMain.Enabled = true;
    }

    /// <summary>
    /// Starts or stops both timers.
    /// </summary>
    /// <param name="start">True to start timers, false to stop them.</param>
    private void TimersStartStop(bool start)
    {
        try
        {
            if (start)
            {
                // Replace the CTS before disposing the old one so that background tasks
                // holding a reference to the old CTS never see a disposed-then-reused object.
                // Cancel first, then swap, then dispose — avoids ObjectDisposedException
                // when RefreshDataPoolsAsync accesses the captured Token on another thread.
                var oldCts = _backgroundTasksCancellation;
                _backgroundTasksCancellation = new CancellationTokenSource();
                try { oldCts?.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { oldCts?.Dispose(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // Force-reset the reentrancy guard. A previous handler may still
                // be stuck awaiting cancelled DataPool tasks; without this reset
                // the timer would never fire again after a restart.
                Interlocked.Exchange(ref _timerMainBusy, 0);
                Interlocked.Exchange(ref _dataPoolRefreshBusy, 0);

                // Invalidate style-state caches so the first tick after a restart /
                // mode-switch re-applies bottom-nav styling and visibility even if
                // the page number has not changed.
                BottomNavLastStyledPage = -1;
                SetVisibleToUserLastPage = -1;

                timerClock?.Start();

                if (timerMain is not null)
                {
                    timerMain.Start();
                }
            }
            else
            {
                // Cancel all running background tasks
                try
                {
                    _backgroundTasksCancellation?.Cancel();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                timerClock?.Stop();
                timerMain?.Stop();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Event handler for the clock timer's Elapsed event.
    /// Updates the UI clock display and checks for automatic mode switching.
    /// </summary>
    private void TimerClockEvent(object? sender, System.Timers.ElapsedEventArgs? e)
    {
        try
        {
            // Skip while restarting or not yet initialized — the UI state
            // is being torn down / rebuilt and must not be touched.
            if (_isRestarting || !IsInitialized)
                return;

            RunOnUiThread(() =>
            {
                try
                {
                    // Double-check inside the UI-thread action because the
                    // restart may have started between the post and execution.
                    if (_isRestarting || !IsInitialized || myPageContainers is null)
                        return;

                    UpdateClockVisibility();
                    UpdateClockTime();
                    CheckAutoLightSwitch();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Updates clock visibility based on whether the current page shows a clock.
    /// </summary>
    private void UpdateClockVisibility()
    {
        bool myClockVisible = false;
        if (myPageContainers is not null)
        {
            var containerInfo = myPageContainers.Find(x => x.ViewPagerPosition == currentViewPagerPage);
            myClockVisible = containerInfo?.Container?.ClockIsVisisble() ?? false;
        }

        // Use cached wrapper — FindViewById allocates a new JNI handle every call.
        _clockViewCached ??= FindViewById<TextView>(Resource.Id.textViewTopClock);
        var clockView = _clockViewCached;
        if (clockView is null || clockView.Handle == IntPtr.Zero)
        {
            _clockViewCached = null;
            return;
        }

        if (myClockVisible && ClockVisible)
        {
            ClockVisible = false;
            AnimateClockVisibility(clockView, 0f);
        }
        else if (!myClockVisible && !ClockVisible)
        {
            ClockVisible = true;
            AnimateClockVisibility(clockView, 1f);
        }
    }

    /// <summary>
    /// Animates clock visibility with fade in/out effect.
    /// </summary>
    private static void AnimateClockVisibility(TextView clockView, float targetAlpha)
    {
        using var animation = ObjectAnimator.OfFloat(clockView, "alpha", targetAlpha);
        if (animation is null) return;
        animation.SetDuration(1000);
        animation.StartDelay = 0;
        animation.Start();
        // 'using' disposes the C# wrapper after Start() — the underlying Java
        // Animator keeps running; only the JNI peer object is released early.
    }

    /// <summary>
    /// Updates the clock time display.
    /// </summary>
    private void UpdateClockTime()
    {
        // Reuse the same cached wrapper as UpdateClockVisibility.
        _clockViewCached ??= FindViewById<TextView>(Resource.Id.textViewTopClock);
        var clockView = _clockViewCached;
        if (clockView is null || clockView.Handle == IntPtr.Zero)
        {
            _clockViewCached = null;
            return;
        }
        clockView.Text = DateTime.Now.ToShortTimeString();
    }

    /// <summary>
    /// Checks and performs automatic light/dark mode switching based on ambient light.
    /// </summary>
    private void CheckAutoLightSwitch()
    {
        if (AppLayout.AppModeSettings != AppLayout.AppModeSettingsValue.autolight)
            return;

        if (ModeAutoLightSwitchLastCheck.AddSeconds(5) >= DateTime.Now || ModeAutoLightSwitchLightCount <= 0)
            return;

        double averageLight = ModeAutoLightSwitchLightVal / ModeAutoLightSwitchLightCount;
        AppLayout.AppModeValue targetMode = averageLight < AppLayout.AppModeBrightnessSensitivity
            ? AppLayout.AppModeValue.dark
            : AppLayout.AppModeValue.light;

        SwitchMode(targetMode);

        ModeAutoLightSwitchLastCheck = DateTime.Now;
        ModeAutoLightSwitchLightVal = 0;
        ModeAutoLightSwitchLightCount = 1;
    }

    /// <summary>
    /// Handles main timer tick event - manages periodic tasks and data pool refreshes.
    /// Uses an Interlocked reentrancy guard because System.Timers.Timer (AutoReset=true)
    /// can dispatch a new Elapsed event on a different ThreadPool thread while the
    /// previous handler is still running, flooding the UI thread with RunOnUiThread actions.
    ///
    /// IMPORTANT: PerformPeriodicTasks() must run on EVERY tick, independent of whether
    /// a DataPool refresh is in flight. Otherwise the ViewPager compositor wake-up
    /// (CheckViewPagerScrollState → WakeUpViewPagerCompositor) and BottomNavigation
    /// re-sync (CheckBottomNavigationMatch) get starved during the up-to-5-minute
    /// refresh window, which is exactly the reported "after a few minutes the
    /// BottomNav stops switching pages and the StatusTile goes blank" symptom.
    /// </summary>
    private void TimerMainEvent(object? sender, System.Timers.ElapsedEventArgs? e)
    {
        // ─── Long-tail self-heal ────────────────────────────────────────────
        // If PerformPeriodicTasks() has not produced a successful tick for
        // more than 30 s, periodic UI maintenance is silently dead — that is
        // exactly the "after some time the BottomNav stops switching pages
        // and the StatusTile goes blank" symptom. Force-reset both busy
        // guards before checking reentrancy so the next call path can run.
        try
        {
            long lastTick = Interlocked.Read(ref _lastPeriodicTickTicks);
            if (lastTick != 0)
            {
                var sinceLast = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - lastTick);
                if (sinceLast > TimeSpan.FromSeconds(30))
                {
                    Interlocked.Exchange(ref _timerMainBusy, 0);
                    Interlocked.Exchange(ref _timerMainBusySinceTicks, 0);
                    Interlocked.Exchange(ref _dataPoolRefreshBusy, 0);
                    Interlocked.Exchange(ref _lastPeriodicTickTicks, DateTime.UtcNow.Ticks);
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        // Reentrancy guard — only one handler at a time.
        if (Interlocked.CompareExchange(ref _timerMainBusy, 1, 0) != 0)
        {
            // Watchdog: PerformPeriodicTasks itself is short-lived (UI thread posts
            // only). If the guard has been held for more than 30 s something has
            // gone wrong (swallowed exception bypassing finally, ThreadPool
            // starvation, ...). Force-release so periodic work can resume.
            try
            {
                long sinceTicks = Interlocked.Read(ref _timerMainBusySinceTicks);
                if (sinceTicks != 0)
                {
                    var heldFor = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - sinceTicks);
                    if (heldFor > TimeSpan.FromSeconds(30))
                    {
                        Interlocked.Exchange(ref _timerMainBusy, 0);
                        Interlocked.Exchange(ref _timerMainBusySinceTicks, 0);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return;
        }

        Interlocked.Exchange(ref _timerMainBusySinceTicks, DateTime.UtcNow.Ticks);

        try
        {
            if (_isRestarting || !IsInitialized || AppLayout.PopUpShowing)
                return;

            // Use 'using' to dispose the JNI wrapper immediately — Runtime.GetRuntime()
            // returns a new peer object on every call and leaks if not disposed.
            long freeMemMb;
            using (var runtime = Java.Lang.Runtime.GetRuntime())
                freeMemMb = (runtime?.FreeMemory() ?? 0) / 1024 / 1024;

            Launcher21.Helpers.CrashLogger.Heartbeat(
                $"TimerTick page={currentViewPagerPage} " +
                $"restart={_isRestarting} init={IsInitialized} " +
                $"dataPoolBusy={Volatile.Read(ref _dataPoolRefreshBusy)} " +
                $"player={AppLayout.AppModeSettings} " +
                $"media={MPlayer.PlayingSource}/{MPlayer.PlayerCurrentStatus}#{MPlayer.PlayingStationID}" +
                $"{(AppLayout.VideoShowingFullScreen ? "/fullscreen" : string.Empty)} " +
                $"mem={freeMemMb}MB-free {Launcher21.Helpers.CrashLogger.MemorySnapshot()}");

            Launcher21.Helpers.BackgroundUnloader.CollectIfJavaHeapGrew();

            // Always run the lightweight periodic tasks every tick. They are
            // UI-thread posts (CheckViewPagerScrollState, CheckBottomNavigationMatch,
            // CheckVisibleToUser, ...) and must NOT be gated behind the DataPool
            // refresh — otherwise a slow refresh blocks BottomNav recovery and the
            // ViewPager compositor wake-up for minutes.
            PerformPeriodicTasks();

            // Mark this tick as successful for the long-tail self-heal watchdog.
            Interlocked.Exchange(ref _lastPeriodicTickTicks, DateTime.UtcNow.Ticks);

            // Keep device status current in the background (throttled/guarded inside PollAllDevices).
            if (DataPoolDevices.IsInitialized)
                Launcher21.Helpers.TaskTracker.RunAsync(DataPoolDevices.PollAllDevices, "TimerMain.DevicesPoll");

            // Daily automatic backup (checks itself whether it is due)
            if (Launcher21.Helpers.DataBackup.Enabled && DateTime.Now - Launcher21.Helpers.DataBackup.LastBackup >= TimeSpan.FromDays(1))
                Launcher21.Helpers.TaskTracker.RunAsync(Launcher21.Helpers.DataBackup.RunIfDueAsync, "TimerMain.DataBackup");

            // Kick off a DataPool refresh fire-and-forget if due, with its own
            // independent busy guard. Do not await — TimerMainEvent must return
            // promptly so the next 5 s tick can fire even while a refresh is
            // still running in the background.
            if (ShouldRefreshDataPools() &&
                Interlocked.CompareExchange(ref _dataPoolRefreshBusy, 1, 0) == 0)
            {
                // Mark the refresh as started NOW so a hang/timeout/cancellation
                // cannot put us into a "ShouldRefreshDataPools() == true on every
                // tick" loop that would re-spawn refreshes endlessly.
                DataInitLastStart = DateTime.Now;

                _ = Task.Run(async () =>
                {
                    Launcher21.Helpers.CrashLogger.Heartbeat("DataPoolRefresh START");
                    try { await RefreshDataPoolsAsync().ConfigureAwait(false); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    finally
                    {
                        Launcher21.Helpers.CrashLogger.Heartbeat("DataPoolRefresh END");
                        Interlocked.Exchange(ref _dataPoolRefreshBusy, 0);
                    }
                });
            }
        }
        catch (Exception ex)
        {
            // A recurring exception building up over hours is a prime suspect for
            // the "crashes after a while" report — record it instead of swallowing.
            Launcher21.Helpers.CrashLogger.LogNonFatal("TimerMainEvent", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _timerMainBusySinceTicks, 0);
            Interlocked.Exchange(ref _timerMainBusy, 0);
        }
    }

    /// <summary>
    /// Checks if it's time to refresh the data pools.
    /// </summary>
    private bool ShouldRefreshDataPools() =>
        DataInitLastStart.AddMinutes(DataInitInterval) < DateTime.Now;

    /// <summary>
    /// Refreshes all enabled data pools asynchronously. Caller (TimerMainEvent)
    /// guarantees only one refresh is in flight via <c>_dataPoolRefreshBusy</c>
    /// and has already advanced <c>DataInitLastStart</c>, so this method does
    /// NOT need to stop the main timer or update DataInitLastStart on success —
    /// doing either would risk a permanent stall if the refresh hangs/times out.
    /// </summary>
    private async Task RefreshDataPoolsAsync()
    {
        // Capture a local reference to the current CTS to avoid race conditions
        // if _backgroundTasksCancellation is replaced by a new CTS during the refresh
        var localCts = _backgroundTasksCancellation;

        // ? NEW: Acquire WakeLock before starting background refresh
        AcquireWakeLock();

        try
        {
            // Use cancellation token for background tasks
            var cancellationToken = localCts?.Token ?? CancellationToken.None;

            await Task.Run(async () =>
            {
                var refreshTasks = new List<Task>();

                AddDataPoolRefreshTasks(refreshTasks);

                // Wait for all tasks with a hard timeout. The outer fire-and-forget
                // task plus _dataPoolRefreshBusy guarantee that even if a single
                // refresh hangs forever, the next refresh window simply opens
                // again after DataInitInterval — without ever blocking the 5 s
                // periodic tasks.
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromMinutes(5));
                try
                {
                    await Task.WhenAll(refreshTasks).WaitAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (System.OperationCanceledException) { }

            }, cancellationToken).ConfigureAwait(false);
        }
        catch (System.OperationCanceledException)
        {
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        finally
        {
            // ? NEW: Always release WakeLock after refresh completes/fails
            ReleaseWakeLock();
        }
    }

    /// <summary>
    /// Adds data pool refresh tasks to the task list based on what's enabled.
    /// </summary>
    private void AddDataPoolRefreshTasks(List<Task> refreshTasks)
    {
        if (CheckDataPoolRequired(DataPoolType.Apps))
        {
            refreshTasks.Add(DataPoolApps.Init(true));
        }

        if (CheckDataPoolRequired(DataPoolType.Weather))
        {
            refreshTasks.Add(DataPoolWeather.Init(true));
        }

        if (CheckDataPoolRequired(DataPoolType.News))
        {
            refreshTasks.Add(DataPoolNews.Init(true));
        }

        if (CheckDataPoolRequired(DataPoolType.Photos))
        {
            refreshTasks.Add(DataPoolPhoto.Init(true));
        }

        // Media and Devices always refresh
        refreshTasks.Add(DataPoolMedia.Init(true));
        refreshTasks.Add(DataPoolDevices.Init(true));
    }

    /// <summary>
    /// Performs periodic maintenance tasks.
    /// </summary>
    private void PerformPeriodicTasks()
    {
        if (_isRestarting || !IsInitialized)
            return;

        CheckVisibleToUser();
        CheckScreenOn();
        CheckAutoSwitch();
        CheckHomeOnInactivity();
        SaveDataPools();
        CheckBottomNavigationMatch();
        CheckViewPagerScrollState();
    }

    /// <summary>
    /// Detects a truly stuck ViewPager2 and snaps it back to the current page.
    ///
    /// Only two conditions are treated as "stuck":
    ///   1. IsFakeDragging = true — SetCurrentItem throws while this flag is set,
    ///      so the pager is permanently frozen until something calls EndFakeDrag.
    ///   2. RecyclerView scroll state is IDLE but the physically visible page
    ///      does not match currentViewPagerPage — the animation ended but landed
    ///      on the wrong page (e.g. SetCurrentItem was silently dropped).
    ///
    /// Deliberately NOT treating actualPos == -1 or scroll-state DRAGGING/SETTLING
    /// as stuck: those are transient, normal animation states. Interrupting them
    /// via StopScroll would cancel every user-initiated swipe gesture, making
    /// pages appear to refuse to switch.
    /// </summary>
    private void CheckViewPagerScrollState()
    {
        try
        {
            RunOnUiThread(() =>
            {
                try
                {
                    var viewPager = MainViewPager;
                    if (viewPager is null) return;

                    // Wake-up only once per inactivity period (≥ 30 s without user interaction).
                    // The layer-toggle forces a full dispatchDraw on the entire ViewPager2
                    // fragment tree — calling it on every 5-second tick creates the persistent
                    // "dispatchDraw: sajjad1" redraw storm visible in the runtime log.
                    // _lastViewPagerWakeUp tracks the last execution; we only fire again once
                    // the user has been active again in between (UserLastAction > _lastViewPagerWakeUp).
                    var userLastAction = AppLayout.UserLastAction;
                    if ((DateTime.Now - userLastAction).TotalSeconds >= 30
                        && userLastAction > _lastViewPagerWakeUp)
                    {
                        _lastViewPagerWakeUp = DateTime.Now;
                        WakeUpViewPagerCompositor(viewPager);
                    }

                    // IsFakeDragging is the definitively stuck state: unrecoverable without EndFakeDrag.
                    if (viewPager.IsFakeDragging)
                    {
                        StopViewPagerScroll(viewPager);
                        viewPager.UserInputEnabled = true;
                        viewPager.SetCurrentItem(currentViewPagerPage, false);
                        return;
                    }

                    // Only inspect physical position when the RecyclerView is idle.
                    // During DRAGGING or SETTLING the position is legitimately -1 or
                    // mid-transition; stopping the scroll here would cancel the user's swipe.
                    if (viewPager.GetChildAt(0) is not RecyclerView rv) return;
                    if (rv.ScrollState != RecyclerView.ScrollStateIdle) return;

                    int actualPos = GetViewPagerActualPosition(viewPager);
                    if (actualPos >= 0 && actualPos != currentViewPagerPage)
                    {
                        // Scroll state is idle but we are visually on the wrong page →
                        // SetCurrentItem was silently dropped; correct it now.
                        StopViewPagerScroll(viewPager);
                        viewPager.UserInputEnabled = true;
                        viewPager.SetCurrentItem(currentViewPagerPage, false);

                        // Track consecutive identical mismatches. If SetCurrentItem keeps being
                        // silently dropped on the same wrong physical position the inner RecyclerView /
                        // FragmentStateAdapter is in an unrecoverable state — only a fresh adapter
                        // attach forces ViewPager2 to rebuild its layout and honour CurrentItem again.
                        if (actualPos == _lastStuckActualPos)
                        {
                            _stuckResyncCount++;
                        }
                        else
                        {
                            _stuckResyncCount = 1;
                            _lastStuckActualPos = actualPos;
                        }

                        if (_stuckResyncCount >= 2 && (DateTime.Now - _lastAdapterReattach).TotalSeconds > 30)
                        {
                            _lastAdapterReattach = DateTime.Now;
                            int restoreTarget = currentViewPagerPage;
                            try
                            {
                                // Den bekannten "ViewPager2 + WebView page stuck"-Fall gezielt aufbrechen.
                                // Auf Position 4 sitzt die NavigationMap mit eigener WebView (Leaflet/OSM).
                                // Wenn die App lange läuft, hängt sich Chromiums Surface/Choreographer-Pfad
                                // im Pager fest, und der innere RecyclerView ignoriert SetCurrentItem.
                                // 1) Touch-Intercept-Sperre der WebView am Pager UND innerem RecyclerView lösen.
                                // 2) Alle WebViews der aktuell falschen Page pausieren + verstecken,
                                //    damit Chromium die Render-Schleife wirklich stoppt.
                                try
                                {
                                    viewPager.RequestDisallowInterceptTouchEvent(false);
                                    if (viewPager.GetChildAt(0) is RecyclerView preRv)
                                        ((ViewGroup)preRv).RequestDisallowInterceptTouchEvent(false);
                                }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                                try { PauseAllWebViewsIn(viewPager); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                                // SCHRITT 1: Fake-Drag.
                                // Das Logmuster (CurrentItem aktualisiert, RecyclerView bleibt
                                // auf pos=4 stehen, alle Retries wirkungslos) ist exakt der
                                // bekannte ViewPager2-Bug, bei dem ScrollEventAdapter in einem
                                // halben Drag-State festsitzt und SetCurrentItem dadurch
                                // stillschweigend gedroppt wird. Ein vollständiger Fake-Drag-
                                // Zyklus zwingt die State-Machine zurueck nach IDLE - ohne
                                // Fragmente zu zerstoeren - und macht SetCurrentItem danach
                                // wieder wirksam. Wir machen das VOR dem Orientation-Toggle,
                                // weil es der nicht-invasive Pfad ist.
                                try
                                {
                                    if (viewPager.IsFakeDragging)
                                    {
                                        viewPager.EndFakeDrag();
                                    }
                                    if (viewPager.BeginFakeDrag())
                                    {
                                        // 1px hin und zurueck reicht, um den internen
                                        // ScrollEventAdapter durch DRAGGING -> SETTLING -> IDLE
                                        // zu zwingen.
                                        viewPager.FakeDragBy(1f);
                                        viewPager.FakeDragBy(-1f);
                                        viewPager.EndFakeDrag();
                                    }
                                }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                                // SCHRITT 2: Non-destruktive ViewPager2-Wiederbelebung.
                                // KEIN Adapter-Reset (das würde die FragmentStateAdapter-Bindung
                                // der bereits im FragmentManager liegenden Fragmente kappen und
                                // leere Seiten zeigen). Stattdessen die innere RecyclerView
                                // zwingen, ihr Layout neu zu berechnen.
                                int orig = viewPager.Orientation;
                                int toggled = orig == ViewPager2.OrientationHorizontal
                                    ? ViewPager2.OrientationVertical
                                    : ViewPager2.OrientationHorizontal;
                                viewPager.Orientation = toggled;
                                viewPager.Orientation = orig;

                                if (viewPager.GetChildAt(0) is RecyclerView innerRv)
                                {
                                    innerRv.StopScroll();
                                    innerRv.GetLayoutManager()?.RequestLayout();
                                    innerRv.RequestLayout();
                                    innerRv.Invalidate();
                                }
                                viewPager.RequestLayout();
                                viewPager.Invalidate();

                                viewPager.UserInputEnabled = true;

                                // SCHRITT 3: SetCurrentItem NICHT synchron in derselben
                                // Layout-Pipeline aufrufen - der Orientation-Toggle hat eine
                                // asynchrone Re-Measure angetrigert, und ein synchrones
                                // SetCurrentItem davor wird wieder gedroppt. Auf den naechsten
                                // Frame posten, damit das Re-Measure abgeschlossen ist.
                                int target = restoreTarget;
                                var pagerRef = viewPager;
                                viewPager.Post(() =>
                                {
                                    try
                                    {
                                        pagerRef.SetCurrentItem(target, false);
                                        ForceScrollLayoutManager(pagerRef, target);
                                    }
                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                });
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                            _hardRecoverAttempts++;
                            _stuckResyncCount = 0;
                            _lastStuckActualPos = -1;

                            // Letzte Eskalationsstufe: wenn auch der gezielte Hard-Recover nach
                            // mehreren Versuchen den physischen Page-Pin nicht löst, bleibt nur
                            // ein vollständiger SoftRestart auf der gewünschten Zielseite.
                            if (_hardRecoverAttempts >= 3)
                            {
                                _hardRecoverAttempts = 0;
                                try { SoftRestart(restoreTarget); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }
                        }
                    }
                    else
                    {
                        _stuckResyncCount = 0;
                        _lastStuckActualPos = -1;
                        _hardRecoverAttempts = 0;
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Checks and updates visible user state if needed.
    /// Only fires when the current page has changed since the last call so that the
    /// cascade of RunOnUiThread lambdas across all PageContainer children is not
    /// re-dispatched on every 10 s tick when the user is idle on the same page.
    /// </summary>
    private void CheckVisibleToUser()
    {
        if (SetVisibleToUserLastCall.AddSeconds(10) < DateTime.Now)
        {
            // Skip the expensive per-module cascade when the visible page has not
            // changed — this is the most common idle case and previously produced
            // a sustained flood of RunOnUiThread messages (dispatchDraw storm).
            if (currentViewPagerPage == SetVisibleToUserLastPage)
                return;

            SetVisibleToUserLastCall = DateTime.Now;
            SetVisibleToUserLastPage = currentViewPagerPage;
            _ = SetVisibleToUser(); // Fire and forget, we don't need to await
        }
    }

    /// <summary>
    /// Periodically checks keep screen on setting.
    /// </summary>
    private void CheckScreenOn()
    {
        if (SettingKeepScreenOnLastCheck.AddMinutes(5) < DateTime.Now)
        {
            var previousKeepOn = CheckKeepScreenOn();

            // Check if we just exited the timeout window and need to wake the screen
            CheckTimeWindowBoundary(previousKeepOn);
        }

        // Scheduled wake (Von) and screen-off (Bis) – checked every timer tick
        // so we react within the 5-second timer interval.
        if (SettingKeepScreenOn)
        {
            bool powerOk = global::Launcher21.Helpers.ScreenTimeScheduler.IsPowerConditionMet(this);
            if (powerOk != _lastKeepScreenOnPowerOk)
            {
                _lastKeepScreenOnPowerOk = powerOk;
                CheckKeepScreenOn();
            }

            CheckScheduledScreenWake();
            CheckScheduledScreenOff();
        }
    }
    
    /// <summary>
    /// Called every 5 minutes: wakes the screen if we just entered the Von→Bis keep-on window.
    /// CheckScheduledScreenWake handles the exact-hour trigger;
    /// this is a safety net for the 5-minute polling cycle.
    /// </summary>
    private void CheckTimeWindowBoundary(bool wasScreenKeptOn)
    {
        try
        {
            if (!SettingKeepScreenOn)
                return;
            if (SettingKeepScreenOnFrom == 0 && SettingKeepScreenOnTo == 0)
                return;

            int currentHour   = DateTime.Now.Hour;
            int currentMinute = DateTime.Now.Minute;

            // We just entered the keep-on window (Von time) → wake the screen.
            // Allow a 9-minute grace period after the hour boundary.
            bool justEnteredOnWindow = currentHour == SettingKeepScreenOnFrom && currentMinute < 10;

            if (justEnteredOnWindow && !wasScreenKeptOn)
                WakeScreen();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Wakes the screen automatically at the "Von" hour (SettingKeepScreenOnFrom).
    /// Fires once per hour to avoid repeated triggers within the same hour.
    /// </summary>
    private void CheckScheduledScreenWake()
    {
        try
        {
            if (SettingKeepScreenOnFrom == 0 && SettingKeepScreenOnTo == 0)
                return; // No time window configured – always-on mode, nothing to do

            int currentHour = DateTime.Now.Hour;

            if (currentHour != SettingKeepScreenOnFrom)
            {
                // Reset so it can fire again next time this hour comes around
                if (_lastScheduledScreenWakeHour == SettingKeepScreenOnFrom)
                    _lastScheduledScreenWakeHour = -1;
                return;
            }

            if (_lastScheduledScreenWakeHour == currentHour)
                return; // Already fired this hour

            _lastScheduledScreenWakeHour = currentHour;
            WakeScreen();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Turns off the screen automatically at the "Bis" hour (SettingKeepScreenOnTo)
    /// when the user has been inactive. Fires once per hour.
    /// </summary>
    private void CheckScheduledScreenOff()
    {
        try
        {
            if (SettingKeepScreenOnFrom == 0 && SettingKeepScreenOnTo == 0)
                return; // No time window configured – always-on mode, nothing to do

            int currentHour = DateTime.Now.Hour;

            if (currentHour != SettingKeepScreenOnTo)
            {
                // Reset so it can fire again next time this hour comes around
                if (_lastScheduledScreenOffHour == SettingKeepScreenOnTo)
                    _lastScheduledScreenOffHour = -1;
                return;
            }

            if (_lastScheduledScreenOffHour == currentHour)
                return; // Already fired this hour

            // Only turn off if user has been inactive for at least 60 seconds
            if (AppLayout.UserLastAction.AddSeconds(60) >= DateTime.Now)
                return;

            _lastScheduledScreenOffHour = currentHour;
            TurnOffScreen();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Called once per app session (on first CheckKeepScreenOn) to handle
    /// the case where the device was off during a Von or Bis boundary.
    ///
    /// Only wakes the screen when it is confirmed to be OFF (PowerManager.IsInteractive == false).
    /// If the app started normally with the screen already on, no action is taken –
    /// CheckScheduledScreenWake/Off handle the scheduled transitions during runtime.
    /// </summary>
    private void CheckScheduledScreenStateOnStartup()
    {
        try
        {
            if (!SettingKeepScreenOn)
                return;
            if (SettingKeepScreenOnFrom == 0 && SettingKeepScreenOnTo == 0)
                return; // Always-on, nothing to do

            // Only act if the screen is actually off – avoids SetShowWhenLocked
            // side-effects when the app starts normally with the screen already on.
            _powerManager ??= (PowerManager?)GetSystemService(PowerService);
            if (_powerManager?.IsInteractive != false)
                return; // Screen is on → nothing to do at startup

            int h    = DateTime.Now.Hour;
            int from = SettingKeepScreenOnFrom;
            int to   = SettingKeepScreenOnTo;

            // Determine whether we are currently inside the Von→Bis "on" window
            bool inOnWindow = from < to
                ? h >= from && h < to          // e.g. 14:xx – 21:xx
                : h >= from || h < to;         // overnight e.g. 22:xx – 05:xx

            if (inOnWindow)
            {
                // Screen is off but we are inside the "on" window (missed Von boundary)
                // → wake the screen now.
                _lastScheduledScreenWakeHour = from;
                WakeScreen();
            }
            // Outside window: screen is off and should stay off → no action needed.
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Wakes the screen by turning it on and ensuring it stays on.
    /// </summary>
    private void WakeScreen()
    {
        try
        {
            if (!global::Launcher21.Helpers.ScreenTimeScheduler.IsPowerConditionMet(this))
                return;

            RunOnUiThread(() =>
            {
                try
                {
                    if (Build.VERSION.SdkInt >= (BuildVersionCodes)27)
                    {
                        // API 27+: use Activity methods — do NOT touch Window flags.
                        // Window.AddFlags(ShowWhenLocked | TurnScreenOn) triggers
                        // onWindowAttributesChanged → updateViewLayout → requestLayout
                        // on every View in the hierarchy, causing ~42 skipped frames
                        // and a brief onPause that stops the StatusTile refresh timer.
                        SetShowWhenLocked(true);
                        SetTurnScreenOn(true);
                        new Handler(Looper.MainLooper!).PostDelayed(() =>
                        {
                            try
                            {
                                SetShowWhenLocked(false);
                                SetTurnScreenOn(false);
                                CheckKeepScreenOn();
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }, 1000);
                    }
                    else
                    {
                        // API < 27 fallback: Window flags are the only option here.
#pragma warning disable CA1416
                        Window?.AddFlags(WindowManagerFlags.TurnScreenOn |
                                        WindowManagerFlags.ShowWhenLocked |
                                        WindowManagerFlags.DismissKeyguard);
#pragma warning restore CA1416
                        new Handler(Looper.MainLooper!).PostDelayed(() =>
                        {
                            try
                            {
#pragma warning disable CA1416
                                Window?.ClearFlags(WindowManagerFlags.TurnScreenOn |
                                                  WindowManagerFlags.ShowWhenLocked |
                                                  WindowManagerFlags.DismissKeyguard);
#pragma warning restore CA1416
                                CheckKeepScreenOn();
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }, 1000);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles automatic page switching based on inactivity.
    /// </summary>
    private void CheckAutoSwitch()
    {
        if (AppLayout.UserLastAction.AddSeconds(60) >= DateTime.Now)
            return;

        if (AppLayout.SwitchSpeed > 0 && TimerLastSwitch.AddSeconds(AppLayout.SwitchSpeed) < DateTime.Now)
        {
            TimerLastSwitch = DateTime.Now;
            TimerSwitchTick();
        }
    }

    /// <summary>
    /// Returns to home page after prolonged inactivity.
    /// </summary>
    private void CheckHomeOnInactivity()
    {
        if (!SettingHomeOnInactivity || currentViewPagerPage == 0)
            return;

        if (AppLayout.UserLastAction.AddMinutes(5) >= DateTime.Now)
            return;

        // Don't switch if TV or Video is playing or buffering
        if (MPlayer.PlayingSource is MediaCategory.TV or MediaCategory.Video &&
            MPlayer.PlayerCurrentStatus is MediaPlayerStatus.playing or MediaPlayerStatus.loading)
            return;

        SwitchToFirstActivity();
    }

    /// <summary>
    /// Triggers save operations for data pools that need persistence.
    /// </summary>
    private static void SaveDataPools()
    {
        DataPoolApps.CheckToSave();
        _ = DataPoolMedia.CheckToSave(); // Fire-and-forget pattern
        DataPoolDevices.CheckToSave();
    }

    /// <summary>
    /// Triggers automatic content switching on the current page.
    /// </summary>
    private void TimerSwitchTick()
    {
        try
        {
            RunOnUiThread(() =>
            {
                try
                {
                    var viewPager = MainViewPager;
                    if (viewPager?.Adapter is not ViewPagerPageAdapter adapter)
                        return;

                    int currentItem = viewPager.CurrentItem;
                    if (currentItem >= adapter.AdapterFragments.Count)
                        return;

                    int containerIndex = adapter.AdapterFragments[currentItem].Name.ToLower() switch
                    {
                        "page100" => 0,
                        "page200" => 1,
                        "page300" => 2,
                        "page400" => 3,
                        "page500" => 4,
                        "page600" => 5,
                        _ => -1
                    };

                    if (containerIndex >= 0 && myPageContainers is not null && containerIndex < myPageContainers.Count)
                    {
                        var container = myPageContainers[containerIndex];
                        container?.Container?.TimerSwitchTick();
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Walks the view tree under <paramref name="root"/> and pauses every Android
    /// <see cref="Android.Webkit.WebView"/>: clears RequestDisallowInterceptTouchEvent,
    /// hides the WebView and calls OnPause(). Used by the ViewPager hard-recover path
    /// to break the known "ViewPager2 + WebView page stuck" lock where Chromium's
    /// Surface keeps the inner RecyclerView pinned to the WebView page.
    /// </summary>
    private static void PauseAllWebViewsIn(View? root)
    {
        if (root is null) return;
        try
        {
            if (root is Android.Webkit.WebView wv && wv.Handle != IntPtr.Zero)
            {
                try { wv.RequestDisallowInterceptTouchEvent(false); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { wv.Visibility = ViewStates.Invisible; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { wv.OnPause(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                return;
            }
            if (root is ViewGroup vg)
            {
                int count = vg.ChildCount;
                for (int i = 0; i < count; i++)
                {
                    PauseAllWebViewsIn(vg.GetChildAt(i));
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}
