using Launcher21.Models;
using Launcher21.Models.Apps;
using Launcher21.Models.Devices;

namespace Launcher21;

/// <summary>
/// Partial class for MainActivity containing data initialization and pool management logic.
/// </summary>
public partial class MainActivity
{
    /// <summary>
    /// Represents the types of data pools available in the application.
    /// </summary>
    private enum DataPoolType
    {
        Weather,
        News,
        Apps,
        Photos
    }

    /// <summary>
    /// Initializes all data pools in parallel.
    /// </summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    private async Task InitData()
    {
        try
        {
            DataInitLastStart = DateTime.Now;
            
            var storageUserSettings = new SimpleStorage("UserSettings");
            int monthPast = storageUserSettings.Get("CalendarPeriodMonthPast", 3);
            int monthFuture = storageUserSettings.Get("CalendarPeriodMonthFuture", 12);

            // Start weather first so the longer Open-Meteo request gets a head start.
            var weatherTask = DataPoolWeather.Init();

            // Initialize all remaining data pools in parallel.
            var appsTask = DataPoolApps.Init();
            var calendarTask = DataPoolCalendarEvents.Init(true, monthPast, monthFuture);
            var mediaTask = DataPoolMedia.Init();
            var devicesTask = DataPoolDevices.Init();

            // Local pools are enough to show the launcher; network pools (weather, news, photos)
            // keep loading in the background and refresh the UI when they finish.
            _ = Task.WhenAll(appsTask, calendarTask, mediaTask, devicesTask)
                .ContinueWith(_ => _localPoolsReady.TrySetResult(), TaskScheduler.Default);

            _ = ReportLoadingProgressAsync(
                (appsTask, Resource.String.loading_data_apps),
                (calendarTask, Resource.String.loading_data_calendar),
                (mediaTask, Resource.String.loading_data_media),
                (devicesTask, Resource.String.loading_data_devices));

            Task[] initializationTasks =
            [
                weatherTask,
                appsTask,
                calendarTask,
                DataPoolPhoto.Init(),
                DataPoolNews.Init(),
                mediaTask,
                devicesTask
            ];

            await Task.WhenAll(initializationTasks).ConfigureAwait(false);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>Names the data still being loaded on the cover screen.</summary>
    private async Task ReportLoadingProgressAsync(params (Task Task, int StatusId)[] pools)
    {
        foreach (var (task, statusId) in pools)
        {
            if (task.IsCompleted) continue;

            RunOnUiThread(() =>
            {
                if (coverScreenVisible) UpdateLoadingStatus(statusId);
            });
            await Task.WhenAny(task).ConfigureAwait(false);
        }
    }

    // Cache for SimpleStorage instances in CheckDataPoolRequired.
    // Avoids allocating up to 50+ new SimpleStorage objects on every periodic tick.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SimpleStorage>
        _settingsCache = new();

    private static SimpleStorage GetCachedStorage(string name)
        => _settingsCache.GetOrAdd(name, static n => new SimpleStorage(n));

    /// <summary>
    /// Checks if a specific data pool is required based on module settings.
    /// </summary>
    /// <param name="datapool">The type of data pool to check.</param>
    /// <returns>True if the data pool is required; otherwise, false.</returns>
    private bool CheckDataPoolRequired(DataPoolType datapool)
    {
        (string, string)[] settingsToCheck = datapool switch
        {
            DataPoolType.Apps =>
            [
                ("SettingsHome", "HomeDisplayApps"),
                ("SettingsApplications", "ApplicationApps")
            ],
            DataPoolType.Weather =>
            [
                ("SettingsHome", "HomeDisplayWeather"),
                ("SettingsHome", "HomeDisplaySunMoon"),
                ("SettingsInfo", "InfoWeather")
            ],
            DataPoolType.News =>
            [
                ("SettingsHome", "HomeDisplayNews"),
                ("SettingsInfo", "InfoNews")
            ],
            DataPoolType.Photos =>
            [
                ("SettingsHome", "HomeDisplayPhotos"),
                ("SettingsMedia", "MediaPhoto")
            ],
            _ => []
        };

        // Check all pages (1-5) and modules (1-5)
        for (int page = 1; page <= 5; page++)
        {
            for (int module = 1; module <= 5; module++)
            {
                int settingId = (page * 100) + (module * 10);

                foreach (var (settingsPrefix, settingKey) in settingsToCheck)
                {
                    var settings = GetCachedStorage($"{settingsPrefix}{settingId}");
                    if (settings.Get(settingKey, false))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Handles the data pool initialization completed event.
    /// </summary>
    /// <param name="sender">The event sender.</param>
    /// <param name="e">The event arguments containing initialization details.</param>
    private void DataPoolInitilized(object? sender, DataPoolInitEventArgs e)
    {
        try
        {
            // Skip UI refresh when the pool reports no data change (e.g. background
            // refresh after inactivity) to avoid a visible reload of the launcher.
            if (IsInitialized && !e.DataChanged)
                return;

            if (e is { PoolID: 1 })
            {
                InitQuickLaunchApps(true);
            }

            if (e.Success)
            {
                RequestUiRefresh();
            }
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    private readonly TaskCompletionSource _localPoolsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _uiRefreshPending;
    private Android.OS.Handler? _uiRefreshHandler;
    private const int UiRefreshDelayMs = 150;

    /// <summary>
    /// Coalesces UI refresh requests from data pools into a single SetVisibleToUser call.
    /// While the cover screen is visible the refresh is postponed until it is hidden.
    /// </summary>
    private void RequestUiRefresh()
    {
        if (Interlocked.Exchange(ref _uiRefreshPending, 1) == 1)
            return;

        _uiRefreshHandler ??= new Android.OS.Handler(Android.OS.Looper.MainLooper!);
        _uiRefreshHandler.PostDelayed(RunUiRefresh, UiRefreshDelayMs);
    }

    private void RunUiRefresh()
    {
        try
        {
            if (coverScreenVisible)
            {
                _uiRefreshHandler?.PostDelayed(RunUiRefresh, UiRefreshDelayMs);
                return;
            }

            Interlocked.Exchange(ref _uiRefreshPending, 0);
            _ = SetVisibleToUser();
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    /// <summary>
    /// Checks if internet connectivity is available and updates the last available timestamp.
    /// Also tracks local network (WiFi) availability for WLED device discovery.
    /// </summary>
    /// <returns>True if internet is available; otherwise, false.</returns>
    public bool CheckInternetAvailable()
    {
        try
        {
            bool isAvailable = Microsoft.Maui.Networking.Connectivity.NetworkAccess 
                == Microsoft.Maui.Networking.NetworkAccess.Internet;
            
            if (isAvailable)
            {
                InternetLastAvailable = DateTime.Now;
            }
            else if (!_internetWasOffline)
            {
                _internetWasOffline = true;
                RunOnUiThread(() =>
                {
                    try { Android.Widget.Toast.MakeText(this, Resource.String.NoInternetConnection, Android.Widget.ToastLength.Long)?.Show(); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }

            // ? FIX: Check local network independently of internet access
            var connectionProfiles = Microsoft.Maui.Networking.Connectivity.ConnectionProfiles;
            if (connectionProfiles.Contains(Microsoft.Maui.Networking.ConnectionProfile.WiFi) ||
                connectionProfiles.Contains(Microsoft.Maui.Networking.ConnectionProfile.Ethernet))
            {
                LocalNetworkLastAvailable = DateTime.Now;
            }
            else
            {
                // No local network -> Set to MaxValue (or keep old value if we want to be lenient)
                // But DevicesData logic expects it to be recent.
                // If we set it to MaxValue, DevicesData fallback logic returns FALSE (unavailable).
                LocalNetworkLastAvailable = DateTime.MaxValue;
            }
            
            return isAvailable;
        }
        catch (Exception)
        {
            LocalNetworkLastAvailable = DateTime.MaxValue;
            return false;
        }
    }
}
