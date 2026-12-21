using Android.App.Admin;
using Android.Content;
using Android.Media;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.ViewPager2.Widget;

namespace Launcher21;

public partial class MainActivity
{
    /// <summary>
    /// Media player prepared listener for video playback (currently not in use).
    /// </summary>
    public class VideoLoop : Java.Lang.Object, MediaPlayer.IOnPreparedListener
    {
        /// <summary>
        /// Called when the media file is ready for playback.
        /// </summary>
        public void OnPrepared(MediaPlayer? mp)
        {
            // Video scaling logic disabled - can be re-enabled if needed
        }
    }

    /// <summary>
    /// Handles fullscreen video requests and manages screen orientation.
    /// </summary>
    /// <param name="sender">The event sender.</param>
    /// <param name="args">Fullscreen request data including orientation preferences.</param>
    private void VideoRequestFullScreen(object? sender, VideoFullScreenRequestData args)
    {
        try
        {
            RunOnUiThread(() =>
            {
                try
                {
                    if (args.FullScreen)
                    {
                        EnterFullScreenMode(args.RotateToLandscape);
                    }
                    else
                    {
                        ExitFullScreenMode(args.RotateToLandscape);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Enters fullscreen mode by hiding UI elements and adjusting screen settings.
    /// </summary>
    /// <param name="rotateToLandscape">True to rotate to landscape orientation.</param>
    private void EnterFullScreenMode(bool rotateToLandscape)
    {
        var viewPager = MainViewPager;
        var topHeader = FindViewById<FrameLayout>(Resource.Id.topHeaderRow);
        var bottomNav = FindViewById<LinearLayout>(Resource.Id.linearLayoutBottomNavigation);

        if (viewPager is not null)
        {
            viewPager.Tag = 1;
        }

        if (topHeader is not null)
        {
            topHeader.Visibility = ViewStates.Gone;
        }

        if (bottomNav is not null)
        {
            bottomNav.Visibility = ViewStates.Gone;
        }

        if (viewPager is not null)
        {
            AppLayout.SetMainViewPagerMargin(viewPager);
        }

        // Keep screen on during video playback if not already set.
        // Use DecorView.KeepScreenOn instead of Window.AddFlags to avoid
        // triggering onWindowAttributesChanged → requestLayout on every view.
        if (!CheckKeepScreenOn())
        {
            try
            {
                if (Window?.DecorView is Android.Views.View dv) dv.KeepScreenOn = true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        SaveCurrentOrientation();

        if (rotateToLandscape)
        {
            RotateToLandscape();
        }

        // Lock the screen orientation for the duration of fullscreen.
        // RotateToLandscape() already restricts to landscape via SensorLandscape when
        // a rotation was triggered; in all other cases lock to the current physical rotation.
        if (!IsInMultiWindowMode && RequestedOrientation != Android.Content.PM.ScreenOrientation.SensorLandscape)
        {
            RequestedOrientation = Android.Content.PM.ScreenOrientation.Locked;
        }
    }

    /// <summary>
    /// Exits fullscreen mode by showing UI elements and restoring screen settings.
    /// </summary>
    /// <param name="rotateToLandscape">True if device was rotated to landscape during fullscreen.</param>
    private void ExitFullScreenMode(bool rotateToLandscape)
    {
        var viewPager = MainViewPager;
        var topHeader = FindViewById<FrameLayout>(Resource.Id.topHeaderRow);
        var bottomNav = FindViewById<LinearLayout>(Resource.Id.linearLayoutBottomNavigation);

        if (viewPager is not null)
        {
            viewPager.Tag = 0;
        }

        if (topHeader is not null)
        {
            topHeader.Visibility = ViewStates.Visible;
        }

        if (bottomNav is not null)
        {
            bottomNav.Visibility = ViewStates.Visible;
        }

        if (viewPager is not null)
        {
            AppLayout.SetMainViewPagerMargin(viewPager);
        }

        // Capture current physical orientation BEFORE HandleOrientationRestore changes it.
        // During fullscreen, OnConfigurationChanged is suppressed (VideoShowingFullScreen=true),
        // so any manual rotation by the user was silently ignored. We detect it here and
        // schedule a layout refresh once VideoShowingFullScreen is cleared (~500ms later).
        // When rotateToLandscape=true the orientation difference (Portrait→Landscape) was
        // intentional; RestoreOrientationWithDelay() handles the return and the normal
        // OnConfigurationChanged flow updates the layout — no extra refresh needed.
        var orientationAtExit = AppLayout.GetCurrentAppOrientation();
        bool orientationChangedDuringFullscreen = !rotateToLandscape && orientationAtExit != fullScreenOriginalAppOrientation;

        HandleOrientationRestore(rotateToLandscape, orientationChangedDuringFullscreen);
        CheckKeepScreenOn();

        if (orientationChangedDuringFullscreen)
        {
            // VideoShowingFullScreen is cleared ~500ms after ConfigureNormalMode() via PostDelayed.
            // Wait 700ms to ensure it is false before refreshing, so OnConfigurationChanged
            // processing is no longer suppressed. SetAppLayout is lighter than SoftRestart:
            // it updates AppLayout.AppSize with current dimensions and redraws all containers
            // without tearing down and recreating fragments.
            new Handler(Looper.MainLooper!).PostDelayed(() =>
            {
                try
                {
                    if (!AppLayout.VideoShowingFullScreen)
                        SetAppLayout(isReset: true, SettingsChange: true);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, 700);
        }
    }

    /// <summary>
    /// Saves the current screen orientation before entering fullscreen.
    /// </summary>
    private void SaveCurrentOrientation()
    {
        fullScreenOriginalOrientation = RequestedOrientation;

        // Resources.Configuration.Orientation is always available in an Activity and
        // reflects the actual physical orientation reliably. AppLayout.AppSize can be
        // null early in the lifecycle, which would store Undefined and prevent
        // RestoreOrientationWithDelay from forcing portrait on exit.
        var configOrientation = (Android.Content.Res.Orientation?)Resources?.Configuration?.Orientation;
        fullScreenOriginalAppOrientation = configOrientation
            ?? AppLayout.AppSize?.Orientation
            ?? Android.Content.Res.Orientation.Undefined;
    }

    /// <summary>
    /// Rotates the device to landscape orientation if not already in landscape.
    /// </summary>
    private void RotateToLandscape()
    {
        try
        {
            // Check the actual physical orientation, not just RequestedOrientation.
            // On tablets that are already in landscape (natural orientation), RequestedOrientation
            // may be Unspecified or Nosensor — neither equals SensorLandscape — so we would
            // redundantly set SensorLandscape. More importantly, if a previous restore timer
            // left RequestedOrientation as SensorLandscape, the old guard would skip the call
            // entirely on a quick re-entry. Using the actual app orientation avoids both issues.
            //
            // Android ignores RequestedOrientation in multi-window (split-screen) mode, so skip.
            bool alreadyLandscape = fullScreenOriginalAppOrientation == Android.Content.Res.Orientation.Landscape;
            bool inMultiWindow = IsInMultiWindowMode;
            if (!alreadyLandscape && !inMultiWindow)
            {
                RequestedOrientation = Android.Content.PM.ScreenOrientation.SensorLandscape;
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Handles orientation restoration after exiting fullscreen mode.
    /// </summary>
    /// <param name="wasRotatedToLandscape">True if device was rotated to landscape during fullscreen.</param>
    /// <param name="orientationChangedDuringFullscreen">True if the user manually rotated during fullscreen.</param>
    private void HandleOrientationRestore(bool wasRotatedToLandscape, bool orientationChangedDuringFullscreen = false)
    {
        if (wasRotatedToLandscape)
        {
            RestoreOrientationWithDelay();
        }
        else
        {
            // Restore the orientation that was locked in EnterFullScreenMode.
            try { RequestedOrientation = fullScreenOriginalOrientation; }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    /// <summary>
    /// Restores the original orientation with a delay.
    /// </summary>
    private void RestoreOrientationWithDelay()
    {
        // Force portrait immediately if the device was in portrait (or orientation was
        // unknown – since RotateToLandscape only fires when the device is NOT already
        // landscape, Undefined effectively means portrait at that point).
        if (fullScreenOriginalAppOrientation is Android.Content.Res.Orientation.Portrait
                                              or Android.Content.Res.Orientation.Undefined)
        {
            RequestedOrientation = Android.Content.PM.ScreenOrientation.Portrait;
        }

        // After the transition animation, release the activity-level orientation constraint
        // entirely so the system (rotation lock setting or sensor) takes over again.
        //
        // Always use Unspecified here, NOT the saved fullScreenOriginalOrientation.
        // Reason: the immediate Portrait set above can be captured as "original" if the
        // user re-enters fullscreen within these 5 seconds. Using that captured Portrait
        // value would permanently lock the activity to portrait even with auto-rotate ON.
        // Unspecified is always the correct release value:
        //   - system portrait lock active  → stays portrait  ✓
        //   - auto-rotate active           → sensor decides  ✓
        new Handler(Looper.MainLooper!).PostDelayed(() =>
        {
            try
            {
                ConfigureScreenOrientation();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }, 5000);
    }

    /// <summary>
    /// Determines if the app orientation changed since entering fullscreen.
    /// </summary>
    /// <returns>True if the current orientation differs from the pre-fullscreen orientation.</returns>
    private bool ShouldRestartApp() =>
        fullScreenOriginalAppOrientation != AppLayout.GetCurrentAppOrientation();

    /// <summary>
    /// Checks and applies the "Keep Screen On" setting based on current time.
    /// </summary>
    /// <returns>True if screen should be kept on.</returns>
    private bool CheckKeepScreenOn()
    {
        try
        {
            SettingKeepScreenOnLastCheck = DateTime.Now;

            bool shouldKeepOn = DetermineKeepScreenOnState();

            ApplyKeepScreenOnFlag(shouldKeepOn);

            // On first call after (re)start: check whether we missed a Von or Bis
            // boundary while the app/device was off and correct the screen state.
            if (!_scheduledScreenStartupCheckDone)
            {
                _scheduledScreenStartupCheckDone = true;
                CheckScheduledScreenStateOnStartup();
            }

            return shouldKeepOn;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Determines if the screen should be kept on based on current settings and time.
    /// Von-Bis defines the window when the screen IS kept on.
    /// INSIDE this window = keep screen on. OUTSIDE = allow normal timeout.
    /// </summary>
    /// <returns>True if screen should remain on.</returns>
    private bool DetermineKeepScreenOnState()
    {
        if (!SettingKeepScreenOn)
            return false;

        if (!global::Launcher21.Helpers.ScreenTimeScheduler.IsPowerConditionMet(this))
            return false;

        int currentHour = DateTime.Now.Hour;

        return (SettingKeepScreenOnFrom, SettingKeepScreenOnTo) switch
        {
            (0, 0) => true, // Always on (no time window configured)

            // Von-Bis = the window when the screen IS on
            // INSIDE window = keep on, OUTSIDE window = allow timeout
            var (from, to) when from < to =>
                currentHour >= from && currentHour < to,   // e.g. 14-22: ON between 14:xx and 21:xx
            var (from, to) when from > to =>
                currentHour >= from || currentHour < to,   // e.g. 22-06: ON from 22:xx and before 06:xx (overnight)
            _ => false
        };
    }

    /// <summary>
    /// Applies or clears the KeepScreenOn window flag.
    /// </summary>
    /// <param name="shouldKeepOn">True to keep screen on, false to allow screen off.</param>
    private void ApplyKeepScreenOnFlag(bool shouldKeepOn)
    {
        if (Looper.MyLooper() != Looper.MainLooper)
        {
            RunOnUiThread(() => ApplyKeepScreenOnFlag(shouldKeepOn));
            return;
        }

        try
        {
            if (Window?.DecorView is Android.Views.View decorView)
                {
                    decorView.KeepScreenOn = shouldKeepOn;
                }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Turns off / locks the screen via DevicePolicyManager.LockNow().
    /// Requires Launcher21 to be registered as a Device Administrator.
    /// Falls back to removing KeepScreenOn if Device Admin is not active.
    /// </summary>
    internal void TurnOffScreen()
    {
        try
        {
            RunOnUiThread(() =>
            {
                try
                {
                    // Ensure KeepScreenOn is cleared so the system can dim/sleep
                    ApplyKeepScreenOnFlag(false);

                    // Try DevicePolicyManager.LockNow() for immediate screen-off
                    _devicePolicyManager ??=
                        (DevicePolicyManager?)GetSystemService(DevicePolicyService);

                    if (_devicePolicyManager is not null)
                    {
                        var adminComponent = new ComponentName(this,
                            Java.Lang.Class.FromType(typeof(Launcher21AdminReceiver)));

                        if (_devicePolicyManager.IsAdminActive(adminComponent))
                        {
                            _devicePolicyManager.LockNow();
                            return;
                        }
                    }

                    // Device Admin not active – KeepScreenOn was already cleared,
                    // the system will apply its own screen timeout.
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}
