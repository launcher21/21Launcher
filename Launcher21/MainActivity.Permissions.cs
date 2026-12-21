using Android.Hardware;

namespace Launcher21;

public partial class MainActivity
{
    /// <summary>
    /// Handles completion of permission checks and initiates app initialization.
    /// </summary>
    /// <param name="sender">The event sender.</param>
    /// <param name="result">True if permissions were granted.</param>
    private async void CheckPermissionsFinished(object? sender, bool result)
    {
        try
        {
            LogPermissionsStart(result);

            // Initialize UI synchronously - this creates SetContentView and the cover screen
            // (LayoutMainLayoutCover) so the loading status text below has a TextView to write to.
            InitContent();

            // Yield once so the cover screen is rendered before we run the status loop.
            await Task.Yield();

            // Kick off data loading in the background so it can progress in parallel.
            var allDataTask = InitDataInBackgroundAsync();
            Task dataLoadTask = Task.WhenAny(allDataTask, _localPoolsReady.Task);

            // Ensure coverScreenVisible is true so ShowHideCoverScreen(false)
            // is never blocked by the ShouldUpdateCoverScreen guard.
            coverScreenVisible = true;

            // Reveal the first page as soon as the local pools (apps, calendar, media,
            // devices) are ready - on fast devices this takes only a few hundred ms, on
            // slow tablets it avoids revealing an empty page. Network pools keep loading
            // in the background. The cap guarantees the launcher never stays covered.
            UpdateLoadingStatus(0);
            await Task.WhenAny(dataLoadTask, Task.Delay(3000));

            // Reveal the first page together with its background photo (decoded in the
            // background since SetAppLayout); cap the wait so a slow decode never blocks.
            await Task.WhenAny(_backgroundPhotoReady.Task, Task.Delay(1000));
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        finally
        {
            // Always hide the cover screen - even if an exception interrupted the startup.
            // HideCoverScreen makes the main frame visible before the fade starts.
            ShowHideCoverScreen(false, 0.3, false);
            UpdateLoadingStatus(0);
        }
    }

    /// <summary>
    /// Logs the start of permission check processing.
    /// </summary>
    private static void LogPermissionsStart(bool result)
    {
    }

    /// <summary>
    /// Initializes data in the background without blocking the UI thread.
    /// </summary>
    private async Task InitDataInBackgroundAsync()
    {
        
        try
        {
            // Run InitData on background thread, but maintain UI context for continuation
            // NO ConfigureAwait(false) - event handler needs UI thread context
            await Task.Run(async () =>
            {
                try
                {
                    await InitData();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
            
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Activates or deactivates the light sensor based on app mode settings.
    /// </summary>
    private void ActivateLightSensor()
    {
        try
        {
            bool shouldActivate = AppLayout.AppModeSettings == AppLayout.AppModeSettingsValue.autolight;
            bool isActive = mySensorManager is not null;

            if (shouldActivate && !isActive)
            {
                ActivateSensor();
            }
            else if (!shouldActivate && isActive)
            {
                DeactivateSensor();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Activates the light sensor for automatic brightness adjustment.
    /// </summary>
    private void ActivateSensor()
    {
        mySensorManager = (SensorManager?)GetSystemService(SensorService);
        if (mySensorManager is null)
            return;

        mySensorLight = mySensorManager.GetDefaultSensor(SensorType.Light);
        if (mySensorLight is not null)
        {
            mySensorManager.RegisterListener(this, mySensorLight, SensorDelay.Normal);
        }
    }

    /// <summary>
    /// Deactivates the light sensor.
    /// </summary>
    private void DeactivateSensor()
    {
        if (mySensorManager is not null)
        {
            mySensorManager.UnregisterListener(this);
        }
        
        mySensorLight = null;
        mySensorManager = null;
    }
}
