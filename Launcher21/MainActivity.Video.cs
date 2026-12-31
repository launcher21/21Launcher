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

    private const int VideoFullScreenSettleMs = 500;
    private const int VideoOrientationReleaseMs = 5000;
    private bool _videoFullScreenActive;
    private int _videoFullScreenSession;
    private bool _configurationChangeSuppressed;

    /// <summary>
    /// Prepares the window for the fullscreen video view (see <see cref="VideoFullScreenView"/>) or restores it.
    /// The orientation is only frozen meanwhile, the launcher itself is never rotated for a video.
    /// </summary>
    /// <param name="fullScreen">True when the video covers the window.</param>
    /// <param name="wasRotated">On exit: the video was shown rotated, so the device is probably still held sideways.</param>
    internal void SetVideoFullScreen(bool fullScreen, bool wasRotated = false)
    {
        try
        {
            int session = ++_videoFullScreenSession;
            _videoFullScreenActive = fullScreen;

            if (fullScreen)
            {
                AppLayout.VideoShowingFullScreen = true;
                if (!IsInMultiWindowMode)
                    RequestedOrientation = Android.Content.PM.ScreenOrientation.Locked;
                SetSystemBarsLayout();
                return;
            }

            SetSystemBarsLayout();

            // Give the user time to turn the device back before auto-rotation takes over again
            if (!wasRotated) ConfigureScreenOrientation();

            var handler = _mainHandler ?? new Handler(Looper.MainLooper!);
            handler.PostDelayed(() =>
            {
                if (session != _videoFullScreenSession) return;

                AppLayout.VideoShowingFullScreen = false;
                if (!_configurationChangeSuppressed) return;

                _configurationChangeSuppressed = false;
                if (Resources?.Configuration is { } configuration && !IsDestroyed)
                    TryExecute(() => HandleConfigurationChanged(configuration, onlyIfChanged: true), "HandleConfigurationChanged");
            }, VideoFullScreenSettleMs);

            if (wasRotated)
            {
                handler.PostDelayed(() =>
                {
                    if (session == _videoFullScreenSession && !IsDestroyed)
                        TryExecute(ConfigureScreenOrientation, "ConfigureScreenOrientation");
                }, VideoOrientationReleaseMs);
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private void ExitVideoFullScreen()
    {
        if (myPageContainers is null) return;

        foreach (PageContainerInfo container in myPageContainers)
            container.Container?.MediaExitFullScreen();
    }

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

                    if (!SettingsGeneral.IsDeviceAdminActive(this))
                    {
                        _turnOffScreenAfterDeviceAdminSettings =
                            SettingsGeneral.OpenDeviceAdminSettings(this);
                        return;
                    }

                    _devicePolicyManager ??=
                        (DevicePolicyManager?)GetSystemService(DevicePolicyService);
                    _devicePolicyManager?.LockNow();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }
}
