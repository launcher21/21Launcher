using Android.Animation;
using Android.Graphics;
using Android.Media;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;
using AndroidX.DrawerLayout.Widget;
using AndroidX.ViewPager2.Widget;

namespace Launcher21;

public partial class MainActivity
{
    /// <summary>
    /// Initializes the main content and UI components of the activity.
    /// When isReset is true, the existing view hierarchy is reused instead of
    /// calling SetContentView again. This prevents creating ~10,000+ new Java
    /// objects/GREFs which would push the GREF count over the ~46,800 limit.
    /// </summary>
    /// <param name="isReset">True if this is a reset operation.</param>
    private async Task InitContent(bool isReset = false)
    {
        try
        {

            TimersStartStop(false);

            // Guard: prevent timer events from operating on incomplete state
            if (isReset)
            {
                IsInitialized = false;
                // SetContentView creates ~10,000+ new Java objects. Skipping it keeps
                // the GREF count stable across restarts.
                UpdateLoadingStatus(Resource.String.loading_settings);
                SettingsInit();
                // manageTimers: false - timers are managed by InitContent itself
                // to prevent premature restart before InitializePages completes
                UpdateLoadingStatus(Resource.String.loading_layout);
                SetAppLayout(isReset: true, SettingsChange: true, manageTimers: false);
            }
            else
            {
                ShowStartupCover();

                // The setup below blocks the UI thread for seconds after a reboot, so draw the status texts first
                _isDrawingStartupCover = true;
                await WaitForNextFrameAsync();
                _isDrawingStartupCover = false;
                if (IsDestroyed || IsReplaced)
                    return;

                InitializeBasicUI();
            }

            UpdateLoadingStatus(Resource.String.loading_pages);
            InitializePages();

            if (!isReset)
            {
                InitializeFirstTimeComponents();
            }
            else
            {
                IsInitialized = true;
            }

            await SetVisibleToUser();

            TimersStartStop(true);

        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Creates the view hierarchy and shows the cover screen with the startup information.
    /// </summary>
    private void ShowStartupCover()
    {
        SetContentView(Resource.Layout.App_ActivityMain);
        InvalidateMainViewPagerCache();

        // Start decoding the background photo right away so it is already visible
        // behind the loading spinner (the cover screen itself is transparent).
        ApplyBackgroundPhoto();

        // ? Verstecke Haupt-UI und zeige nur schwarzen Cover-Screen
        var mainFrame = FindViewById<View>(Resource.Id.constraintLayoutMainInner);
        if (mainFrame is not null)
        {
            mainFrame.Visibility = ViewStates.Invisible;
        }

        // ? Stelle sicher, dass Cover-Screen initial sichtbar ist (schwarz)
        var coverView = FindViewById<LinearLayout>(Resource.Id.LayoutMainLayoutCover);
        if (coverView is not null)
        {
            coverView.Visibility = ViewStates.Visible;
            coverView.Alpha = 1f;
            coverScreenVisible = true;
        }

        UpdateLoadingStatus(Resource.String.loading_layout);

        var hintText = FindViewById<TextView>(Resource.Id.textViewCoverScreenHint);
        if (hintText is not null && SystemClock.ElapsedRealtime() < AfterBootHintPeriodMs)
        {
            hintText.Visibility = ViewStates.Visible;
        }
    }

    /// <summary>Completes after the pending view changes have been drawn.</summary>
    private Task WaitForNextFrameAsync()
    {
        if (Window?.DecorView is not { } decorView)
            return Task.CompletedTask;

        var frameDrawn = new TaskCompletionSource();
        // The animation callback runs right before drawing, the message posted from it right after
        decorView.PostOnAnimation(new Java.Lang.Runnable(() => decorView.Post(() => frameDrawn.TrySetResult())));
        return Task.WhenAny(frameDrawn.Task, Task.Delay(500));
    }

    /// <summary>
    /// Initializes basic UI components and layout.
    /// </summary>
    private void InitializeBasicUI()
    {
        SettingsInit();
        Launcher21.Helpers.ScreenTimeScheduler.Reschedule(this);

        SetAppLayout(isReset: true, SettingsChange: true, isInitilize: true);
    }

    /// <summary>
    /// Initializes page navigation and bottom navigation.
    /// </summary>
    private void InitializePages()
    {
        PagesInit();

        SwitchToFirstActivity();

        InitBottomNavigationView();

        InitMenuButtons();
    }

    /// <summary>
    /// Initializes components that should only run on first app start (not on reset).
    /// </summary>
    private void InitializeFirstTimeComponents()
    {

        MPlayer.Init(this);

        CreateNotificationChannel();

        // A force-stop (user, OEM task killer) wipes all pending alarms without any broadcast, so re-arm on start.
        new SystemAlarm().SetNextAlarm(this);

        TimersInit();

        RegisterConnectivityEvents();
        ConfigureScreenOrientation();

        IsInitialized = true;
    }
    /// <summary>Subscribes to connectivity changes.</summary>
    private void RegisterConnectivityEvents()
    {
        Microsoft.Maui.Networking.Connectivity.ConnectivityChanged -= Connectivity_ConnectivityChanged!;
        Microsoft.Maui.Networking.Connectivity.ConnectivityChanged += Connectivity_ConnectivityChanged!;
    }

    /// <summary>
    /// Configures screen orientation based on settings.
    /// /// </summary>
    private void ConfigureScreenOrientation()
    {
        RequestedOrientation = SettingDoRotate
            ? Android.Content.PM.ScreenOrientation.FullUser
            : Android.Content.PM.ScreenOrientation.Nosensor;
        
    }

    /// <summary>
    /// Configures system bars (status bar and navigation bar) appearance.
    /// /// </summary>
    private void SetSystemBarsLayout()
    {
        try
        {
            if (_videoFullScreenActive || AppLayout.AppStyle?.SystembarsHide == true)
            {
                HideSystemBars();
            }
            else
            {
                ShowSystemBars();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Hides system bars for immersive fullscreen experience.
    /// /// </summary>
    private void HideSystemBars()
    {
        if (Window?.DecorView is null)
            return;

        #pragma warning disable CS0618 // SystemUiVisibility is deprecated
        Window.DecorView.SystemUiVisibility = (StatusBarVisibility)(
            SystemUiFlags.ImmersiveSticky |
            SystemUiFlags.Fullscreen |
            SystemUiFlags.HideNavigation |
            SystemUiFlags.LayoutStable |
            SystemUiFlags.LayoutHideNavigation |
            SystemUiFlags.LayoutFullscreen);
        #pragma warning restore CS0618
    }

    /// <summary>
    /// Shows system bars and configures light/dark appearance based on current mode.
    /// /// </summary>
    private void ShowSystemBars()
    {
        if (Window?.DecorView is null)
            return;

        #pragma warning disable CS0618 // SystemUiVisibility is deprecated
        Window.DecorView.SystemUiVisibility = (StatusBarVisibility)(
            SystemUiFlags.LayoutStable |
            SystemUiFlags.LayoutFullscreen);
        #pragma warning restore CS0618

        ConfigureSystemBarsAppearance();
        SetSystemBarsColors();
    }

    /// <summary>
    /// Configures light or dark appearance for system bars based on app mode.
    /// /// </summary>
    private void ConfigureSystemBarsAppearance()
    {
        if (Window?.DecorView is null)
            return;

        bool useLightAppearance = AppLayout.AppModeCurrent != AppLayout.AppModeValue.dark;

        var insetsController = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (insetsController is not null)
        {
            insetsController.AppearanceLightStatusBars = useLightAppearance;
            insetsController.AppearanceLightNavigationBars = useLightAppearance;
        }
    }

    /// <summary>
    /// Sets the colors for status bar and navigation bar.
    /// /// </summary>
    private void SetSystemBarsColors()
    {
        if (Window is null || AppLayout.AppStyle is null)
            return;

        if (Build.VERSION.SdkInt < BuildVersionCodes.VanillaIceCream)
        {
#pragma warning disable CA1422
            Window.SetStatusBarColor(AppLayout.AppStyle.ColorBackground);
            Window.SetNavigationBarColor(AppLayout.AppStyle.ColorBackground);
#pragma warning restore CA1422
        }
        else
        {
            // Android 35+: System bars color APIs are deprecated
            // The system now handles these colors automatically based on WindowInsetsController
        }
    }

    /// <summary>
    /// Sets the application layout and applies styling.
    /// /// </summary>
    /// <param name="isReset">True if this is a reset operation.</param>
    /// <param name="SettingsChange">True if settings have changed.</param>
    /// <param name="isInitilize">True if this is initial setup.</param>
    /// <param name="isModeSwitch">True if this is a mode switch (requires force rebind).</param>
    /// <param name="manageTimers">True to stop/start timers around layout work. False when caller manages timer lifecycle (e.g. InitContent).</param>
    private void SetAppLayout(bool isReset = false, bool SettingsChange = false, bool isInitilize = false, bool isModeSwitch = false, bool manageTimers = true)
    {
        try
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            RunOnUiThread(() =>
            {
                try
                {
                    if (manageTimers) TimersStartStop(false);

                    var step1 = stopwatch.ElapsedMilliseconds;
                    ApplyLayoutConfiguration(isInitilize);

                    var step2 = stopwatch.ElapsedMilliseconds;
                    ApplyLayoutStyling(isModeSwitch);
                    ApplyBackgroundPhoto();
                    DialogMinimizer.RefreshChips(this);

                    var step3 = stopwatch.ElapsedMilliseconds;
                    CheckKeepScreenOn();

                    var step4 = stopwatch.ElapsedMilliseconds;
                    ActivateLightSensor();

                    // ? FIX: Trigger module refresh when settings have changed
                    if (SettingsChange)
                    {
                        var step5 = stopwatch.ElapsedMilliseconds;
                        RefreshPageContainers(SettingsChange);
                    }
                    else if (isModeSwitch)
                    {
                        // Redraw all modules without settings reset so e.g. map tile styles update
                        RefreshPageContainers(false);
                    }

                    stopwatch.Stop();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                finally
                {
                    if (manageTimers) TimersStartStop(true);
                }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Applies layout configuration including initialization and system bars.
    /// OPTIMIZED: Skip unnecessary operations during mode switch
    /// /// </summary>
    private void ApplyLayoutConfiguration(bool isInitilize)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        
        var step1 = stopwatch.ElapsedMilliseconds;
        AppLayout.Init(IsInMultiWindowMode);
        
        // OPTIMIZATION: Only reload apps and quick launch on initial setup, not during mode switches
        if (isInitilize)
        {
            var step2 = stopwatch.ElapsedMilliseconds;
            AddFavoriteAppsToPage();
            
            var step3 = stopwatch.ElapsedMilliseconds;
            InitQuickLaunchApps();
        }
        
        var step4 = stopwatch.ElapsedMilliseconds;
        SetSystemBarsLayout();
        
        stopwatch.Stop();
    }

    /// <summary>
    /// Applies styling to the drawer layout and main views.
    /// OPTIMIZED: Clear all RecyclerView caches before styling for immediate mode switch
    /// /// </summary>
    /// <param name="isModeSwitch">True if this is a mode switch (requires force rebind)</param>
    private void ApplyLayoutStyling(bool isModeSwitch = false)
    {
        var drawerLayout = FindViewById<DrawerLayout>(Resource.Id.drawerLayoutMain);
        if (drawerLayout is null)
            return;

        // On app startup the cover screen is visible but has a transparent background, which
        // would let the drawerLayout background animation show through. Set it to the correct
        // background color directly so the animation is fully hidden behind the cover screen.
        // Skip this during mode switches - SwitchMode() manages the cover color itself.
        if (coverScreenVisible && !isModeSwitch && AppLayout.AppStyle is not null && coverPhotoView is null)
        {
            var coverView = FindViewById<LinearLayout>(Resource.Id.LayoutMainLayoutCover);
            coverView?.SetBackgroundColor(AppLayout.AppStyle.ColorBackground);
        }

        // ? CRITICAL: Clear ALL RecyclerView caches BEFORE styling
        // This ensures that ALL cached items (visible and non-visible) are re-created with new mode's colors
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        ClearAllRecyclerViewCaches(drawerLayout, forceRebind: isModeSwitch); // Force rebind ONLY during mode switch

        AppLayout.SetAppBackgroundStyle(drawerLayout, AppLayout.AppModeCurrent, withCorners: false, skipAnimation: isModeSwitch);
        AppLayout.AppLayoutApplyToFixedElements(drawerLayout);
        AppLayout.AppLayoutApply(drawerLayout);
    }

    /// <summary>
    /// Recursively clears RecycledViewPool for ALL RecyclerViews in the view hierarchy
    /// AND optionally forces them to rebind all items for immediate style updates.
    /// This ensures that cached items outside the viewport are re-created with new styling.
    /// 
    /// ? FIX: Also handles NavigationMenuView (Drawer Menu) which is a special RecyclerView
    /// </summary>
    /// <param name="rootView">The root view to start searching from</param>
    /// <param name="forceRebind">True to force immediate rebind (use only during mode switch, not initial layout)</param>
    private void ClearAllRecyclerViewCaches(View rootView, bool forceRebind = false)
    {
        if (rootView is null)
            return;

        try
        {
            // If this view is a RecyclerView, clear its cache
            if (rootView is AndroidX.RecyclerView.Widget.RecyclerView recyclerView)
            {
                try
                {
                    // Step 1: Clear the RecycledViewPool (safe, always works)
                    recyclerView.GetRecycledViewPool()?.Clear();
                    
                    // Step 2: ONLY force rebind if explicitly requested (e.g., during mode switch)
                    // DO NOT rebind during initial layout as RecyclerView is not ready yet
                    if (forceRebind)
                    {
                        // Defer rebind using Post() to avoid nested UI thread issues
                        // This ensures we're not modifying the adapter during a layout pass
                        recyclerView.Post(() =>
                        {
                            try
                            {
                                // Triple-check: RecyclerView still exists, has adapter, adapter has items
                                if (recyclerView?.GetAdapter() is { } adapter && adapter.ItemCount > 0)
                                {
                                    // NotifyItemRangeChanged forces rebinding of ALL items
                                    adapter.NotifyItemRangeChanged(0, adapter.ItemCount);
                                }
                            }
                            catch (Exception)
                            {
                                // Silently catch - adapter might be disposed or in inconsistent state during mode switch
                            }
                        });
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            // ? CRITICAL FIX: Handle NavigationMenuView (Drawer Menu) separately
            // NavigationMenuView is a RecyclerView but needs special handling to avoid crashes
#pragma warning disable XAOBS001 // Google internal API - use at own risk
            if (rootView is Google.Android.Material.Internal.NavigationMenuView navigationMenuView)
#pragma warning restore XAOBS001
            {
                try
                {
                    // Step 1: Clear RecycledViewPool (safe)
                    navigationMenuView.GetRecycledViewPool()?.Clear();

                    // Step 2: Force adapter to refresh during mode switch
                    if (forceRebind)
                    {
                        navigationMenuView.Post(() =>
                        {
                            try
                            {
                                // NavigationMenuView uses a special adapter - safe to notify change
                                if (navigationMenuView?.GetAdapter() is { } adapter && adapter.ItemCount > 0)
                                {
                                    adapter.NotifyDataSetChanged(); // Use NotifyDataSetChanged for NavigationMenuView
                                }
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        });
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            // If this view is a ViewGroup, recursively check all children
            if (rootView is ViewGroup viewGroup)
            {
                for (int i = 0; i < viewGroup.ChildCount; i++)
                {
                    var child = viewGroup.GetChildAt(i);
                    if (child is not null)
                    {
                        ClearAllRecyclerViewCaches(child, forceRebind);
                    }
                }
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Sets the application layout with smooth transition.
    /// /// </summary>
    /// <param name="isReset">True if this is a reset operation.</param>
    /// <param name="SettingsChange">True if settings have changed.</param>
    private void SetAppLayoutSmooth(bool isReset = false, bool SettingsChange = false)
    {
        try
        {
            SetAppLayout(isReset, SettingsChange);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Updates the loading status text on the cover screen.
    /// Safe to call from any thread.
    /// </summary>
    /// <param name="stringResId">The string resource ID to display.</param>
    private void UpdateLoadingStatus(int stringResId)
    {
        try
        {
            RunOnUiThread(() =>
            {
                try
                {
                    var statusText = FindViewById<Android.Widget.TextView>(Resource.Id.textViewCoverScreenStatus);
                    if (statusText is not null)
                    {
                        if (stringResId == 0)
                        {
                            statusText.Text = string.Empty;
                            var hintText = FindViewById<TextView>(Resource.Id.textViewCoverScreenHint);
                            if (hintText is not null)
                                hintText.Visibility = ViewStates.Gone;
                            return;
                        }
                        statusText.SetText(stringResId);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Shows or hides the cover screen with optional animation.
    /// /// </summary>
    /// <param name="show">True to show, false to hide.</param>
    /// <param name="smoothSpeedSeconds">Animation duration in seconds (0 for instant).</param>
    /// <param name="withProgressBar">True to show progress bar.</param>
    private void ShowHideCoverScreen(bool show, double smoothSpeedSeconds = 0, bool withProgressBar = true)
    {
        try
        {
            RunOnUiThread(() =>
            {
                try
                {
                    var coverView = FindViewById<LinearLayout>(Resource.Id.LayoutMainLayoutCover);
                    if (coverView is null || !ShouldUpdateCoverScreen(show, coverView))
                        return;

                    coverScreenVisible = show;
                    
                    ConfigureCoverScreenComponents(withProgressBar);
                    
                    if (show)
                    {
                        ShowCoverScreen(coverView, smoothSpeedSeconds);
                    }
                    else
                    {
                        HideCoverScreen(coverView, smoothSpeedSeconds);
                    }

                    coverView.RequestLayout();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Checks if the cover screen state needs to be updated.
    /// /// </summary>
    private bool ShouldUpdateCoverScreen(bool show, LinearLayout coverView)
    {
        return coverScreenVisible != show || 
               (show && coverView.Visibility == ViewStates.Gone) || 
               (!show && coverView.Alpha == 0f);
    }

    /// <summary>
    /// Configures cover screen components (progress bar and main frame).
    /// /// </summary>
    private void ConfigureCoverScreenComponents(bool withProgressBar)
    {
        var progCircle = FindViewById<ProgressBar>(Resource.Id.progressBarMainCoverScreen);
        if (progCircle is not null)
        {
            progCircle.Visibility = withProgressBar ? ViewStates.Visible : ViewStates.Invisible;
        }
    }

    /// <summary>
    /// Shows the cover screen with optional fade-in animation.
    /// /// </summary>
    private void ShowCoverScreen(LinearLayout coverView, double smoothSpeedSeconds)
    {
        var mainFrame = FindViewById<View>(Resource.Id.constraintLayoutMainInner);
        if (mainFrame is not null)
        {
            mainFrame.Visibility = ViewStates.Invisible;
            mainFrame.Invalidate();
        }

        coverView.Visibility = ViewStates.Visible;

        // ? OPTIMIZED: Modern rotation animation using ObjectAnimator for smoother performance
        try
        {
            var loaderImageView = FindViewById<ImageView>(Resource.Id.imageViewMainCoverScreenLoader);
            if (loaderImageView is not null)
            {
                // ? Enable hardware acceleration
                loaderImageView.SetLayerType(LayerType.Hardware, null);

                // ? Use ultra-simple drawable for maximum performance (no multi-layer complexity)
                loaderImageView.SetImageResource(Resource.Drawable.loading_ring_fast);

                // ? Create buttery-smooth infinite rotation with ObjectAnimator
                var rotationAnimator = ObjectAnimator.OfFloat(loaderImageView, "rotation", 0f, 360f);
                if (rotationAnimator is not null)
                {
                    rotationAnimator.SetDuration(2000); // 2 seconds = smooth and not too slow
                    rotationAnimator.RepeatCount = Android.Animation.ValueAnimator.Infinite;
                    rotationAnimator.RepeatMode = Android.Animation.ValueAnimatorRepeatMode.Restart;
                    rotationAnimator.SetInterpolator(new Android.Views.Animations.LinearInterpolator());

                    // ? CRITICAL: Start animation immediately for instant smoothness
                    try { rotationAnimator.Start(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    // Store animator to stop it later
                    try { loaderImageView.Tag = rotationAnimator; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                loaderImageView.Visibility = ViewStates.Visible;
            }
        }
        catch (Exception)
        {
            // Fallback: Zeige Standard-ProgressBar
            try
            {
                var progressBar = FindViewById<ProgressBar>(Resource.Id.progressBarMainCoverScreen);
                if (progressBar is not null)
                {
                    progressBar.Visibility = ViewStates.Visible;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        if (smoothSpeedSeconds > 0)
        {
            AnimateCoverScreen(coverView, 0f, 1f, (int)(smoothSpeedSeconds * 1000));
        }
        else
        {
            coverView.Alpha = 1f;
        }
    }

    /// <summary>
    /// Hides the cover screen with optional fade-out animation.
    /// /// </summary>
    private void HideCoverScreen(LinearLayout coverView, double smoothSpeedSeconds)
    {
        var mainFrame = FindViewById<View>(Resource.Id.constraintLayoutMainInner);
        RemovePhotoBehindCover();
        UpdateLoadingStatus(0);

        // Cancel any previous cover-screen fade-out animator so two animators
        // don't fight over coverView.Alpha and the old AnimationEnd callback
        // can't set coverView.Visibility = Gone at the wrong time.
        try
        {
            if (_coverScreenAnimator is not null)
            {
                _coverScreenAnimator.Cancel();
                _coverScreenAnimator.Dispose();
                _coverScreenAnimator = null;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        // ? OPTIMIZED: Stop ObjectAnimator rotation cleanly
        try
        {
            var loaderImageView = FindViewById<ImageView>(Resource.Id.imageViewMainCoverScreenLoader);
            if (loaderImageView is not null)
            {
                // Stop ObjectAnimator rotation
                if (loaderImageView.Tag is ObjectAnimator rotationAnimator)
                {
                    try
                    {
                        rotationAnimator.Cancel();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try
                    {
                        rotationAnimator.Dispose();
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    loaderImageView.Tag = null;
                }

                loaderImageView.Visibility = ViewStates.Gone;

                // ? Reset layer type to save GPU memory
                loaderImageView.SetLayerType(LayerType.None, null);

            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        // Always make the main frame visible - this is the primary purpose
        // of HideCoverScreen. Must happen even if animation setup fails.
        if (mainFrame is not null)
        {
            mainFrame.Visibility = ViewStates.Visible;
        }

        if (smoothSpeedSeconds > 0)
        {
            _coverScreenAnimator = ObjectAnimator.OfFloat(coverView, "alpha", 1f, 0f);
            if (_coverScreenAnimator is not null)
            {
                try { _coverScreenAnimator.SetDuration((int)(smoothSpeedSeconds * 1000)); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                try { _coverScreenAnimator.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator(1.5f)); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                _coverScreenAnimator.StartDelay = 0;
                _coverScreenAnimator.AnimationEnd += (s, e) =>
                {
                    try
                    {
                        coverView.Visibility = ViewStates.Gone;
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    try { _coverScreenAnimator.Dispose(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    _coverScreenAnimator = null;
                };
                try { _coverScreenAnimator.Start(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }
        else
        {
            coverView.Alpha = 0f;
            coverView.Visibility = ViewStates.Gone;
        }
    }

    /// <summary>
    /// Animates the cover screen alpha value.
    /// /// </summary>
    private static void AnimateCoverScreen(LinearLayout coverView, float fromAlpha, float toAlpha, int durationMs)
    {
        using var animation = ObjectAnimator.OfFloat(coverView, "alpha", fromAlpha, toAlpha);
        if (animation is null) return;
        animation.SetDuration(durationMs);
        animation.StartDelay = 0;
        animation.Start();
    }

    /// <summary>
    /// Shows the cover overlay in the CURRENT mode's background color immediately.
    /// Called by the menu handler as instant visual feedback so the user does not
    /// stare at an unchanged UI for ~2s while the drawer closes and SwitchMode
    /// starts up. SwitchMode() will then reuse the already-visible cover and start
    /// its color-morph animation from there.
    /// </summary>
    private void ShowModeSwitchCover()
    {
        try
        {
            var coverView = FindViewById<LinearLayout>(Resource.Id.LayoutMainLayoutCover);
            if (coverView is null) return;

            var sourceColor = AppLayout.AppStyle?.ColorBackground ?? Color.Black;
            coverView.SetBackgroundColor(sourceColor);
            coverView.Alpha = 1f;
            coverView.Visibility = ViewStates.Visible;

            var loaderImageView = FindViewById<ImageView>(Resource.Id.imageViewMainCoverScreenLoader);
            if (loaderImageView is not null)
                loaderImageView.Visibility = ViewStates.Gone;
            var progressBar = FindViewById<ProgressBar>(Resource.Id.progressBarMainCoverScreen);
            if (progressBar is not null)
                progressBar.Visibility = ViewStates.Visible;
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Switches between light and dark mode.
    /// OPTIMIZED: Removed unnecessary delays, added cache clearing for immediate UI update
    /// ? FIX: Close drawer menu before mode switch to prevent NavigationMenuView crashes
    /// ? NEW: Added smooth fade-out ? fade-in transition using cover screen overlay
    /// </summary>
    /// <param name="toMode">The target mode to switch to.</param>
    /// <param name="fixSwitch">True to persist the mode change.</param>
    /// <param name="delayed">True to apply with delay (DEPRECATED - kept for compatibility).</param>
    private void SwitchMode(AppLayout.AppModeValue toMode, bool fixSwitch = false, bool delayed = false)
    {
        try
        {
            if (toMode == AppLayout.AppModeCurrent)
                return;

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            TimersStartStop(false);

            try
            {
                // ? CRITICAL: Close drawer menu BEFORE mode switch to prevent NavigationMenuView crashes
                var step0 = stopwatch.ElapsedMilliseconds;
                CloseDrawerMenuSafely();

                // Capture source color (current mode) and target color (new mode) for smooth background transition
                var sourceColor = AppLayout.AppStyle?.ColorBackground ?? Color.Black;
                int targetDefaultId = toMode == AppLayout.AppModeValue.light
                    ? AppLayout.DefaultStyleIDLight
                    : AppLayout.DefaultStyleIDDark;
                int targetStyleId = AppLayout.storageUserSettings?.Get(
                    toMode == AppLayout.AppModeValue.light ? "LayoutStyleLight" : "LayoutStyleDark",
                    targetDefaultId) ?? targetDefaultId;
                var targetColor = StyleData.GetBackgroundColor(targetStyleId);

                // Fade-in cover (source color) ? color morph to target color ? fade-out (reveals new UI)
                RunOnUiThread(() =>
                {
                    try
                    {
                        var coverView = FindViewById<LinearLayout>(Resource.Id.LayoutMainLayoutCover);
                        if (coverView is not null)
                        {
                            // Snap instantly to source mode's color (same color as current UI = visually seamless, no fade-in flicker)
                            coverView.SetBackgroundColor(sourceColor);
                            coverView.Visibility = ViewStates.Visible;
                            coverView.Alpha = 1f;

                            // Hide progress bar/loader during mode switch (we just want a solid overlay)
                            var loaderImageView = FindViewById<ImageView>(Resource.Id.imageViewMainCoverScreenLoader);
                            if (loaderImageView is not null)
                                loaderImageView.Visibility = ViewStates.Gone;
                            var progressBar = FindViewById<ProgressBar>(Resource.Id.progressBarMainCoverScreen);
                            if (progressBar is not null)
                                progressBar.Visibility = ViewStates.Visible;

                            // Switch mode behind the opaque cover, then start color morph + fade-out
                            AppLayout.SetAppModeCurrent(toMode, fixSwitch);
                            AppLayout.ClearStyleCache();

                            RunOnUiThread(() =>
                            {
                                try
                                {
                                    SetAppLayout(isModeSwitch: true); // ? CRITICAL: Pass isModeSwitch=true for forced rebind

                                    // Color morph: source color ? target color (300ms, linear)
                                    var colorAnim = ValueAnimator.OfArgb(sourceColor.ToArgb(), targetColor.ToArgb());
                                    colorAnim?.SetDuration(300);
                                    colorAnim?.SetInterpolator(new Android.Views.Animations.LinearInterpolator());

                                    if (colorAnim is not null)
                                    {
                                        colorAnim.Update += (s2, e2) =>
                                        {
                                            try
                                            {
                                                if (e2.Animation?.AnimatedValue is Java.Lang.Integer colorValue)
                                                    coverView.SetBackgroundColor(new Color(colorValue.IntValue()));
                                            }
                                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                        };
                                        colorAnim.AnimationEnd += (s2, e2) =>
                                        {
                                            try
                                            {
                                                // Fade-out: reveal new UI (200ms)
                                                RunOnUiThread(() =>
                                                {
                                                    try
                                                    {
                                                        var fadeOut = ObjectAnimator.OfFloat(coverView, "alpha", 1f, 0f);
                                                        fadeOut?.SetDuration(200);
                                                        fadeOut?.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator(2f));

                                                        if (fadeOut is not null)
                                                        {
                                                            fadeOut.AnimationEnd += (s3, e3) =>
                                                            {
                                                                try
                                                                {
                                                                    coverView.Visibility = ViewStates.Gone;
                                                                    var pb = FindViewById<ProgressBar>(Resource.Id.progressBarMainCoverScreen);
                                                                    if (pb is not null)
                                                                        pb.Visibility = ViewStates.Gone;
                                                                    stopwatch.Stop();
                                                                }
                                                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                                            };
                                                            fadeOut.Start();
                                                        }
                                                    }
                                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                                });
                                            }
                                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                        };
                                        colorAnim.Start();
                                    }
                                }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            });
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            finally
            {
                TimersStartStop(true);
            }
        }
        catch (Exception)
        {
            TimersStartStop(true);
        }
    }

    /// <summary>
    /// Safely closes the drawer menu to prevent crashes during mode switch.
    /// ? FIX: Ensures NavigationMenuView is not in the middle of rendering during mode transition
    /// </summary>
    private void CloseDrawerMenuSafely()
    {
        try
        {
            var drawerLayout = FindViewById<DrawerLayout>(Resource.Id.drawerLayoutMain);
            if (drawerLayout is not null && drawerLayout.IsDrawerOpen(GravityCompat.Start))
            {
                drawerLayout.CloseDrawer(GravityCompat.Start, false); // Close without animation
                drawerLayout.RequestLayout(); // Force layout update
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Sets the visibility state for the current page container.
    /// /// </summary>
    /// <returns>True if successfully set visible to user.</returns>
    private Task<bool> SetVisibleToUser()
    {
        try
        {
            bool retVal = false;

            void Apply()
            {
                try
                {
                    if (myPageContainers is not null)
                    {
                        foreach (PageContainerInfo myContainer in myPageContainers)
                        {
                            bool isVisible = myContainer.ViewPagerPosition == currentViewPagerPage;

                            if (isVisible)
                            {
                                retVal = myContainer.Container.SetVisibleToUser(true);
                            }
                            else
                            {
                                myContainer.Container.SetVisibleToUser(false);
                            }
                        }
                    }

                    myAppsToLaunchInside?.SetVisibleToUser(true);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            // Wenn wir bereits auf dem UI-Thread sind, inline ausfuehren, statt
            // ueber RunOnUiThread eine zusaetzliche synchrone Lambda-Schachtelung
            // im selben Looper-Message-Stack zu erzeugen.
            if (Looper.MainLooper is not null && Looper.MainLooper.IsCurrentThread)
            {
                Apply();
            }
            else
            {
                RunOnUiThread(Apply);
            }

            return Task.FromResult(retVal);
        }
        catch (Exception)
        {
            return Task.FromResult(false);
        }
    }

    /// <summary>
    /// Temporarily disables or enables ViewPager user input.
    /// /// </summary>
    /// <param name="sender">The event sender.</param>
    /// <param name="forSeconds">Duration to disable (0 to enable, -1 to disable permanently).</param>
    private void DisableViewPagerEvent(object? sender, double forSeconds)
    {
        try
        {
            var viewPager = MainViewPager;
            if (viewPager is null)
                return;

            bool enable = forSeconds == 0;
            viewPager.UserInputEnabled = enable;

            // Re-enable after the given duration.
            // forSeconds == -1 (permanent disable, e.g. video fullscreen) uses a
            // safety-fallback timer so the main ViewPager is never permanently
            // unresponsive if the fragment that requested it is destroyed without
            // sending the re-enable (0) event. The callback itself skips re-enabling
            // while video fullscreen is still active.
            double reEnableAfter = forSeconds < 0 ? 2.0 : forSeconds;

            if (reEnableAfter > 0)
            {
                new Handler(Looper.MainLooper!).PostDelayed(() =>
                {
                    try
                    {
                        // Don't re-enable the ViewPager while video fullscreen is active;
                        // it will be re-enabled when SwitchFullScreen sends forSeconds == 0.
                        if (AppLayout.VideoShowingFullScreen)
                            return;

                        var vp = MainViewPager;
                        if (vp is not null)
                        {
                            vp.UserInputEnabled = true;
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }, (int)(reEnableAfter * 1000));
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Refreshes all PageContainers to apply settings changes.
    /// This triggers a Redraw on all modules with SettingsChange = true.
    /// </summary>
    /// <param name="settingsChange">True if settings have changed.</param>
    private void RefreshPageContainers(bool settingsChange)
    {
        try
        {
            if (myPageContainers is null) return;

            foreach (var pageContainer in myPageContainers)
            {
                pageContainer.Container?.Redraw(settingsChange);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Refreshes only modules of the specified type across all page containers.
    /// Calls Module.Redraw(settingsChange: true) without tearing down unrelated modules.
    /// </summary>
    private void RefreshModuleType(string moduleType)
    {
        try
        {
            if (myPageContainers is null) return;

            foreach (var pageContainer in myPageContainers)
            {
                pageContainer.Container?.RedrawModuleType(moduleType);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Clears and disposes all page containers.
    /// /// </summary>
    private void ClearAllPages()
    {
        try
        {
            TimersStartStop(false);
            
            var viewPager = MainViewPager;
            viewPager?.RemoveAllViews();

            if (myPageContainers is not null)
            {
                foreach (PageContainerInfo myContainer in myPageContainers)
                {
                    myContainer.Container.Dispose();
                }
                myPageContainers.Clear();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Creates a notification channel for alarms.
    /// </summary>
    private void CreateNotificationChannel() => SystemAlarm.EnsureNotificationChannel(this);
}
