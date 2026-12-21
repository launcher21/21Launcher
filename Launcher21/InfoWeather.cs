using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.SwipeRefreshLayout.Widget;
using AndroidX.ViewPager2.Widget;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Main weather fragment managing multiple weather day groups with ViewPager2 navigation.
    /// </summary>
    public class InfoWeather : AndroidX.Fragment.App.Fragment
    {
        private const int MaxWeatherDaysOwm = 5;
        private const int MaxWeatherDaysOpenMeteo = 7; // Open-Meteo liefert bis zu 8 Tage (Tag 1 = heute)
        private const int DataRefreshIntervalSeconds = 30;

        private static int MaxWeatherDays =>
            WeatherProviderService.IsOpenMeteo ? MaxWeatherDaysOpenMeteo : MaxWeatherDaysOwm;
        private const int SwipeRefreshDebounceMilliseconds = 1000;
        
        public event EventHandler? SwitchEndReached;

        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private readonly object _initLock = new();
        
        private View? _view;
        private Size _viewSize;
        private List<InfoWeatherGroup>? _weatherGroups;
        private WeatherAlbum? _weatherAlbum;
        private Android.Content.Res.Orientation _orientation = AppLayout.AppSize?.Orientation ?? Android.Content.Res.Orientation.Undefined;
        
        private DateTime _updateLastTime = DateTime.MinValue;
        private DateTime _updateLastTry = DateTime.MinValue;
        private DateTime _lastSwipeRefreshTime = DateTime.MinValue;
        private DateTime _lastVisibleTime = DateTime.MinValue;
        
        private bool _viewIsDrawn;
        private bool _isVisibleToUser;
        private bool _isInitializing;
        private bool _isInitialized;
        private bool _isDisposed;

        /// <summary>
        /// Parameterless constructor required by Android/Mono for Fragment recreation after process restore.
        /// Do not use directly — use the overload with parameters instead.
        /// </summary>
        public InfoWeather()
        {
            _parentPage     = new ModuleParentPageInfo(0, 0, 0, 0);
            _viewFrameStyle = AppLayout.AppModuleFrameStyle.single;
        }

        public InfoWeather(ModuleParentPageInfo parentPage, 
            AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.single)
        {
            _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
            _viewFrameStyle = frameStyle;
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            ResetState();
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            _view = inflater.Inflate(Resource.Layout.InfoWeather, null);

            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            base.OnCreateView(inflater, container, savedInstanceState);
            return _view;
        }

        public override void OnDestroy()
        {
            _isDisposed = true;
            CleanupResources();
            base.OnDestroy();
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            
            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(0, 0); // Force reload
            }
        }

        private void ResetState()
        {
            _viewIsDrawn = false;
            _isVisibleToUser = false;
            _isInitialized = false;
            _isInitializing = false;
            _isDisposed = false;
            _updateLastTime = DateTime.MinValue;
            _lastSwipeRefreshTime = DateTime.MinValue;
        }

        private void CleanupResources()
        {
            // Unsubscribe from view observer
            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            // Unsubscribe from swipe refresh
            var swipeContainer = _view?.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerWeather);
            if (swipeContainer is not null)
            {
                swipeContainer.Refresh -= RefreshSwipeEvent;
            }

            // Unsubscribe from data pool
            DataPoolWeather.InitFinished -= DataPoolUpdated;

            // Cleanup weather groups
            if (_weatherGroups is not null)
            {
                foreach (var group in _weatherGroups)
                {
                    group.LayoutFinished -= WeatherGroupLayoutFinished;
                    group.DataSetFinished -= WeatherGroupDataSetFinished;
                }
                _weatherGroups.Clear();
            }

            // Cleanup weather album
            if (_weatherAlbum is not null)
            {
                _weatherAlbum.DataLoaded -= WeatherLoaded;
                _weatherAlbum.Dispose();
                _weatherAlbum = null;
            }

            _view = null;
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null || _isDisposed) return;

            var currentSize = new Size(_view.Width, _view.Height);

            if (!_viewIsDrawn)
            {
                _viewIsDrawn = true;
                _viewSize = currentSize;
                SetLayout();
                Init();
                
                // Start loading data automatically on first draw if not already initialized
                lock (_initLock)
                {
                    if (!_isInitialized && !_isInitializing)
                    {
                        InitData();
                    }
                }
            }
            else if (ShouldUpdateLayout(currentSize))
            {
                _viewSize = currentSize;
                SetLayout();
            }
        }

        private bool ShouldUpdateLayout(Size newSize) =>
            !AppLayout.VideoShowingFullScreen && 
            (newSize.Width != _viewSize.Width || newSize.Height != _viewSize.Height);

        private void Init()
        {
            if (_view is null || _isDisposed) return;

            var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerWeather);
            if (swipeContainer is not null)
            {
                swipeContainer.Refresh -= RefreshSwipeEvent;
                swipeContainer.Refresh += RefreshSwipeEvent;
            }

            DataPoolWeather.InitFinished -= DataPoolUpdated;
            DataPoolWeather.InitFinished += DataPoolUpdated;

            WeatherGroupsInit();
        }

        private void DataPoolUpdated(object? sender, DataPoolInitEventArgs args)
        {
            if (_isDisposed || !args.Success) return;

            try
            {
                bool hasNewerData = args.DataChanged || args.LastUpdate > _updateLastTime;
                if (!hasNewerData) return;

                if (_isInitializing)
                {
                    // Update arrived during active initialization - mark stale so
                    // SetVisibleToUser or the next DataPoolUpdated will trigger a reload.
                    lock (_initLock)
                    {
                        _isInitialized = false;
                    }
                    return;
                }

                lock (_initLock)
                {
                    _isInitialized = false;
                }

                if (_isVisibleToUser)
                {
                    InitData();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void RefreshSwipeEvent(object? sender, EventArgs args)
        {
            if (_isDisposed || _view is null) return;

            try
            {
                // ? FIX: Debouncing-Check für SwipeRefresh
                var timeSinceLastRefresh = DateTime.Now - _lastSwipeRefreshTime;
                if (timeSinceLastRefresh.TotalMilliseconds < SwipeRefreshDebounceMilliseconds)
                {
                    // ? FIX: Loading View UND SwipeRefresh zurücksetzen
                    Activity?.RunOnUiThread(() =>
                    {
                        if (_isDisposed || _view is null) return;
                        
                        var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingWeather);
                        if (loadingView is not null)
                        {
                            loadingView.Visibility = ViewStates.Invisible;
                        }
                        
                        var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerWeather);
                        if (swipeContainer is not null)
                        {
                            swipeContainer.Refreshing = false;
                        }
                    });
                    return;
                }

                // ? Prüfen ob bereits Initialisierung läuft
                lock (_initLock)
                {
                    if (_isInitializing)
                    {
                        // ? FIX: Loading View UND SwipeRefresh zurücksetzen
                        Activity?.RunOnUiThread(() =>
                        {
                            if (_isDisposed || _view is null) return;
                            
                            var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingWeather);
                            if (loadingView is not null)
                            {
                                loadingView.Visibility = ViewStates.Invisible;
                            }
                            
                            var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerWeather);
                            if (swipeContainer is not null)
                            {
                                swipeContainer.Refreshing = false;
                            }
                        });
                        return;
                    }
                }

                _lastSwipeRefreshTime = DateTime.Now;
                
                // ? FIX: SwipeRefresh NICHT sofort zurücksetzen
                // Wird erst in DataSet-Event nach erfolgreichem Load auf false gesetzt

                // Daten im Hintergrund laden - SwipeRefresh-Indikator reicht als UI-Feedback
                lock (_initLock)
                {
                    _isInitialized = false;
                }
                
                InitData(swipeRefresh: true);
            }
            catch (Exception)
            {

                // ? Bei Fehler: BEIDE Views zurücksetzen
                Activity?.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;
                    
                    var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingWeather);
                    if (loadingView is not null)
                    {
                        loadingView.Visibility = ViewStates.Invisible;
                    }
                    
                    var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerWeather);
                    if (swipeContainer is not null)
                    {
                        swipeContainer.Refreshing = false;
                    }
                });
            }
        }

        private void SetLayout()
        {
            if (_view is null || _isDisposed || Activity is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;
                
                var moduleLayout = new ModuleLayout();
                var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);
                
                var frameLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutInfoWeather);
                if (frameLayout is not null)
                {
                    _orientation = moduleLayout.SetModuleLayout(frameLayout, _viewFrameStyle, viewInnerMargin);
                    AppLayout.AppLayoutApply(frameLayout);
                }

                var cityTextView = _view.FindViewById<TextView>(Resource.Id.textViewWeatherMainCity);
                if (cityTextView is not null)
                {
                    AppLayout.SetTextViewStyle(cityTextView);
                    cityTextView.Visibility = _orientation == Android.Content.Res.Orientation.Portrait 
                        ? ViewStates.Visible 
                        : ViewStates.Gone;
                }
            });
        }

        private void InitData(bool swipeRefresh = false, bool forceRefresh = false)
        {
            lock (_initLock)
            {
                if (_isDisposed || _isInitializing) return;
                
                if (Activity is null || _view is null)
                {
                    return;
                }

                // For SwipeRefresh, we need to be visible to user
                if (swipeRefresh && !_isVisibleToUser)
                {
                    return;
                }
                
                _updateLastTry = DateTime.Now;
                _isInitializing = true;

                if (!swipeRefresh)
                {
                    Activity?.RunOnUiThread(() =>
                    {
                        if (_isDisposed || _view is null) return;
                        var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingWeather);
                        if (loadingView is not null)
                            loadingView.Visibility = ViewStates.Visible;
                    });
                }

                if (_weatherAlbum is null)
                {
                    _weatherAlbum = new WeatherAlbum();
                    _weatherAlbum.DataLoaded -= WeatherLoaded;
                    _weatherAlbum.DataLoaded += WeatherLoaded;
                }

                _weatherAlbum.DataLoad(swipeRefresh);
            }
        }

        private void WeatherLoaded(object? sender, bool success)
        {
            if (_isDisposed) return;

            lock (_initLock)
            {
                _isInitializing = false;
                _isInitialized = success;
                
                // ? FIX: Set _updateLastTime ONLY after successful data load
                if (success)
                {
                    var dataPoolLastUpdate = DataPoolWeather.UpdateLastTime;
                    _updateLastTime = dataPoolLastUpdate != DateTime.MinValue ? dataPoolLastUpdate : DateTime.Now;
                }
            }

            if (!success)
            {
                _updateLastTry = DateTime.MinValue;
            }

            if (Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null || _weatherAlbum is null) return;

                if (success && _weatherAlbum.ItemCount > 0)
                {
                    var cityTextView = _view.FindViewById<TextView>(Resource.Id.textViewWeatherMainCity);
                    if (cityTextView is not null && _weatherAlbum[0] is not null)
                    {
                        cityTextView.Text = _weatherAlbum[0]!.City;
                    }

                    int actualDays = Math.Min(MaxWeatherDays, Math.Max(0, _weatherAlbum.ItemCount - 1));
                    if (_weatherGroups is null || _weatherGroups.Count == 0 || _weatherGroups.Count != actualDays)
                    {
                        // Groups not yet created or day count changed (e.g. provider fallback) - rebuild.
                        WeatherGroupsInit(applyDataAfterInit: true);
                    }
                    else
                    {
                        WeatherGroupsInitData();
                    }
                }
                else
                {
                    // Hide loading view when there is nothing to show.
                    var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingWeather);
                    if (loadingView is not null)
                        loadingView.Visibility = ViewStates.Invisible;
                }

                // ? FIX: SwipeRefresh JETZT zurücksetzen (NACH DataLoad)
                var swipeContainer = _view.FindViewById<SwipeRefreshLayout>(Resource.Id.swipeContainerWeather);
                if (swipeContainer is not null)
                {
                    swipeContainer.Refreshing = false;
                }
            });
        }

        private void WeatherGroupsInitData()
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerWeatherNavigation);
                    if (viewPager?.Adapter is null)
                    {
                        WeatherGroupsInit(applyDataAfterInit: true);
                        return;
                    }

                    if (_weatherGroups is null || _weatherAlbum is null)
                    {
                        return;
                    }

                    // ? FIX: Reset IsInitialized flags before setting new data
                    foreach (var weatherGroup in _weatherGroups)
                    {
                        weatherGroup.ResetInitialization();
                    }

                    for (int i = 1; i < _weatherAlbum.ItemCount && i <= MaxWeatherDays && i <= _weatherGroups.Count; i++)
                    {
                        var weatherGroup = _weatherGroups[i - 1];
                        var weatherData = _weatherAlbum[i];
                        
                        if (weatherData is null)
                        {
                            continue;
                        }

                        // ? FIX: Explicitly check for initialization before setting data
                        if (!weatherGroup.IsInitialized)
                        {
                            weatherGroup.SetData(weatherData, _orientation);
                        }
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void WeatherGroupLayoutFinished(object? sender, int weatherDay)
        {
            if (_isDisposed || _weatherGroups is null || _weatherAlbum is null || Activity is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _weatherGroups is null || _weatherAlbum is null) return;

                int albumIndex = weatherDay;
                int groupIndex = weatherDay - 1;

                if (albumIndex > 0 && albumIndex < _weatherAlbum.ItemCount && 
                    groupIndex >= 0 && groupIndex < _weatherGroups.Count)
                {
                    var weatherGroup = _weatherGroups[groupIndex];
                    var weatherData = _weatherAlbum[albumIndex];
                    
                    if (weatherData is null)
                    {
                        return;
                    }

                    // ? FIX: Always set data when layout finishes, regardless of initialization state
                    // This ensures that delayed layouts (e.g., after configuration changes) get updated
                    if (!weatherGroup.IsInitialized)
                    {
                        weatherGroup.SetData(weatherData, _orientation);
                    }
                }
            });
        }

        // ? FIX: Add missing WeatherGroupsInit method
        private void WeatherGroupsInit(bool applyDataAfterInit = false)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null || Activity is null) return;

                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerWeatherNavigation);
                if (viewPager is null) return;

                // Use actual data day count when available to avoid empty trailing pages
                // (e.g. Open-Meteo selected but OWM fallback active delivering fewer days).
                int actualDataDays = _weatherAlbum?.ItemCount > 1 ? _weatherAlbum.ItemCount - 1 : 0;
                int expectedDays = actualDataDays > 0
                    ? Math.Min(MaxWeatherDays, actualDataDays)
                    : MaxWeatherDays;
                viewPager.OffscreenPageLimit = Helpers.DevicePerformance.LimitInnerOffscreen(expectedDays);

                // Adapter neu aufbauen wenn Seitenanzahl sich geändert hat (z.B. nach Providerwechsel)
                bool needsRebuild = viewPager.Adapter is null ||
                    (_weatherGroups is not null && _weatherGroups.Count != expectedDays);

                if (needsRebuild)
                {
                    if (viewPager.Adapter is not null)
                    {
                        if (_weatherGroups is not null)
                        {
                            foreach (var g in _weatherGroups)
                            {
                                g.LayoutFinished -= WeatherGroupLayoutFinished;
                                g.DataSetFinished -= WeatherGroupDataSetFinished;
                            }
                            _weatherGroups.Clear();
                        }

                        // Detach the old fragments from the FragmentManager before dropping the
                        // adapter reference. Otherwise they stay attached forever, accumulating
                        // on every weather-days rebuild until Android throws
                        // TransactionTooLargeException on activityStopped (large saved-state bundle).
                        if (viewPager.Adapter is ViewPagerPageAdapter oldWeatherAdapter)
                        {
                            oldWeatherAdapter.RemoveAllFragments();
                            viewPager.Adapter = null;
                            oldWeatherAdapter.Dispose();
                        }
                        viewPager.Adapter = null;
                    }

                    var weatherDaysAdapter = new ViewPagerPageAdapter(this);
                    viewPager.Adapter = weatherDaysAdapter;

                    _weatherGroups ??= new List<InfoWeatherGroup>();
                    _weatherGroups.Clear();

                    for (int i = 1; i <= expectedDays; i++)
                    {
                        var weatherGroup = new InfoWeatherGroup(_parentPage, i, _orientation);
                        weatherGroup.LayoutFinished += WeatherGroupLayoutFinished;
                        weatherGroup.DataSetFinished += WeatherGroupDataSetFinished;
                        weatherDaysAdapter.AddFragment(weatherGroup, $"Weathergroup{i}");
                        _weatherGroups.Add(weatherGroup);
                    }

                    var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingWeather);
                    if (loadingView is not null)
                    {
                        loadingView.Visibility = ViewStates.Visible;
                    }

                    if (applyDataAfterInit && _weatherAlbum is not null && _weatherAlbum.ItemCount > 0)
                    {
                        WeatherGroupsInitData();
                    }
                }
            });
        }

        private void WeatherGroupDataSetFinished(object? sender, int weatherDay)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingWeather);
                if (loadingView is not null)
                {
                    loadingView.Visibility = ViewStates.Invisible;
                }

                var mainDataView = _view.FindViewById<LinearLayout>(Resource.Id.linearLayoutWeatherMainData);
                if (mainDataView is not null)
                {
                    mainDataView.Visibility = ViewStates.Visible;
                }

                lock (_initLock)
                {
                    _isInitialized = true;
                }
            });
        }

        public void SwitchToNext(bool sendEndReachedEvent = true)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerWeatherNavigation);
                if (viewPager?.Adapter is null) return;

                if (viewPager.CurrentItem < viewPager.Adapter.ItemCount - 1)
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem + 1, true);
                }
                else
                {
                    viewPager.SetCurrentItem(0, true);
                    if (sendEndReachedEvent)
                    {
                        SwitchEndReached?.Invoke(this, EventArgs.Empty);
                    }
                }
            });
        }

        public void SwitchToPrevious()
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerWeatherNavigation);
                if (viewPager?.Adapter is null) return;

                if (viewPager.CurrentItem <= 0)
                {
                    viewPager.SetCurrentItem(viewPager.Adapter.ItemCount - 1, true);
                }
                else
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                }
            });
        }

        public void SwitchToDay(int day)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || Looper.MainLooper is null) return;

                int delay = _isInitializing ? 2500 : 0;
                
                new Handler(Looper.MainLooper).PostDelayed(() =>
                {
                    if (_isDisposed || _view is null) return;

                    var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerWeatherNavigation);
                    if (viewPager is not null && day >= 0 && day < MaxWeatherDays)
                    {
                        viewPager.SetCurrentItem(day, true);
                    }
                }, delay);
            });
        }

        public void Reload()
        {
            if (_isDisposed || _view is null || !_isVisibleToUser) return;

            lock (_initLock)
            {
                // ? FIX: Prüfen ob bereits Initialisierung läuft
                if (_isInitializing)
                {
                    return;
                }
                
                _isInitialized = false;
            }
            
            InitData(forceRefresh: true);
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_isDisposed || _view is null) return;

            SetLayout();
            
            if (settingsChange)
            {
                lock (_initLock)
                {
                    _isInitialized = false;
                }
                InitData();
            }

            if (_weatherGroups is not null)
            {
                foreach (var weatherGroup in _weatherGroups)
                {
                    weatherGroup.Orientation = _orientation;
                    weatherGroup.Redraw(settingsChange);
                }
            }
        }

        public void SetVisibleToUser(bool visible)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            bool wasVisible = _isVisibleToUser;
            _isVisibleToUser = visible;

            if (_isVisibleToUser)
            {
                SetLayout();

                // ? FIX: Explicitly check if DataPool has newer data
                bool dataPoolHasNewerData = DataPoolWeather.UpdateLastTime > _updateLastTime;
                bool refreshIntervalElapsed = _updateLastTry.AddSeconds(DataRefreshIntervalSeconds) < DateTime.Now;

                bool shouldInitialize = !_isInitialized || (refreshIntervalElapsed && dataPoolHasNewerData);

                bool longAbsence = !wasVisible && _lastVisibleTime != DateTime.MinValue &&
                                   _lastVisibleTime.AddMinutes(15) < DateTime.Now;

                if (shouldInitialize)
                {
                    InitData();
                }
                else if (!wasVisible && _isInitialized && _weatherGroups is not null)
                {
                    Activity?.RunOnUiThread(() =>
                    {
                        if (_isDisposed) return;
                        foreach (var group in _weatherGroups)
                        {
                            group.EnsureItemsVisible();
                        }
                    });
                }

                if (longAbsence)
                {
                    SwitchToDay(0);
                }

                _lastVisibleTime = DateTime.Now;
            }

            // Reset stuck initialization state
            if (_isInitializing && 
                _updateLastTry > DateTime.MinValue && 
                _updateLastTry.AddSeconds(DataRefreshIntervalSeconds) < DateTime.Now)
            {
                lock (_initLock)
                {
                    _isInitializing = false;
                }
            }
        }

        public bool BackButtonHandle()
        {
            if (_isDisposed || _view is null) return false;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerWeatherNavigation);
            if (viewPager is not null && viewPager.CurrentItem > 0)
            {
                viewPager.SetCurrentItem(0, true);
                return true;
            }

            return false;
        }

        public bool SwitchRequest(bool reverse = false)
        {
            if (_isDisposed || Activity is null || _view is null || !_isVisibleToUser) 
                return false;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed) return;

                if (reverse)
                {
                    SwitchToPrevious();
                }
                else
                {
                    SwitchToNext(sendEndReachedEvent: false);
                }
            });
            
            return true;
        }

        public void TimerSwitchTick()
        {
            if (_isDisposed || Activity is null || _view is null || !_isVisibleToUser) 
                return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed) return;
                SwitchToNext();
            });
        }
    }
}
