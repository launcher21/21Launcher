using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.BottomSheet;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Fragment displaying detailed weather information for a specific day with bottom sheet support.
    /// Optimized for .NET 10 with proper disposal, thread-safety, and memory management.
    /// </summary>
    public sealed class InfoWeatherGroup : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<int>? LayoutFinished;
        public event EventHandler<int>? DataSetFinished;
        
        public Android.Content.Res.Orientation Orientation { get; set; }
        public bool IsInitialized { get; private set; }
        
        private readonly ModuleParentPageInfo _parentPage;
        private readonly int _weatherDay;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private readonly object _initLock = new();
        
        private SimpleStorage? _settings;
        private View? _view;
        private Size _viewSize;
        private Weather? _weatherData;
        private WeatherDayDetailsAlbumAdapter? _dataAdapter;
        private ButtomSheetBehaviorCallback? _bottomSheetCallback;
        
        private bool _viewIsDrawn;
        private bool _isSquare;
        private bool _isInitializing;
        private bool _isDisposed;
        private bool _hasLayoutFinishedEventFired;

        /// <summary>
        /// Parameterless constructor required by Android/Mono for Fragment recreation after process restore.
        /// Do not use directly — use the overload with parameters instead.
        /// </summary>
        public InfoWeatherGroup()
        {
            _parentPage     = new ModuleParentPageInfo(0, 0, 0, 0);
            _weatherDay     = 0;
            Orientation     = Android.Content.Res.Orientation.Portrait;
            _viewFrameStyle = AppLayout.AppModuleFrameStyle.none;
        }

        public InfoWeatherGroup(ModuleParentPageInfo parentPage, int weatherDay, 
            Android.Content.Res.Orientation orientation, 
            AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.none)
        {
            _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
            _weatherDay = weatherDay;
            Orientation = orientation;
            _viewFrameStyle = frameStyle;
        }

        /// <summary>
        /// ? NEW: Resets initialization state to allow re-initialization
        /// </summary>
        public void ResetInitialization()
        {
            lock (_initLock)
            {
                IsInitialized = false;
                _isInitializing = false;
            }
        }

        public void SetData(Weather weatherData, Android.Content.Res.Orientation orientation)
        {
            ArgumentNullException.ThrowIfNull(weatherData);
            
            lock (_initLock)
            {
                if (_isDisposed || _isInitializing) 
                {
                    return;
                }
                
                _weatherData = weatherData;
                Orientation = orientation;
                
                // Don't call InitData if view is not ready yet
                if (_view is null)
                {
                    return;
                }
                
                InitData();
            }
        }

        public void EnsureItemsVisible()
        {
            if (_isDisposed) return;

            try
            {
                _dataAdapter?.EnsureItemsVisible();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            ResetState();
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            
            try
            {
                _view = inflater.Inflate(Resource.Layout.InfoWeatherGroup, null);

                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                Init();
                
                // Only initialize if data is already available AND we're not already initializing
                lock (_initLock)
                {
                    if (!IsInitialized && _weatherData is not null && !_isInitializing)
                    {
                        InitData();
                    }
                }

                base.OnCreateView(inflater, container, savedInstanceState);
                return _view;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public override void OnDestroy()
        {
            try
            {
                _isDisposed = true;
                CleanupResources();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                base.OnDestroy();
            }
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
            _isSquare = false;
            IsInitialized = false;
            _isInitializing = false;
            _isDisposed = false;
            _hasLayoutFinishedEventFired = false;
        }

        private void CleanupResources()
        {
            try
            {
                // ? Unsubscribe from view observer
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                // Cleanup chart click handlers
                UnregisterClickHandler(Resource.Id.circleViewWeatherMainImage, WeatherOverviewClicked);
                UnregisterClickHandler(Resource.Id.circleViewWeatherTemperature, TemperatureCircleClicked);
                UnregisterClickHandler(Resource.Id.roundRectViewWeatherDetailsRain, RainDetailClicked);
                UnregisterClickHandler(Resource.Id.roundRectViewWeatherDetailsWind, WindDetailClicked);
                UnregisterClickHandler(Resource.Id.roundRectViewWeatherDetailsHumidity, HumidityDetailClicked);
                UnregisterClickHandler(Resource.Id.roundRectViewWeatherDetailsPressure, PressureDetailClicked);

                // ? Cleanup bottom sheet
                CleanupBottomSheet();

                // ? Cleanup data adapter
                if (_dataAdapter is not null)
                {
                    _dataAdapter.ItemClick -= HourlyCardClicked;
                    _dataAdapter.DataSet -= DataSet;
                    _dataAdapter.Dispose();
                    _dataAdapter = null;
                }

                // ? Clear events
                LayoutFinished = null;
                DataSetFinished = null;

                // ? Clear references
                _view = null;
                _weatherData = null;
                _settings = null;
                
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void CleanupBottomSheet()
        {
            try
            {
                var bottomSheetContainer = _view?.FindViewById<ConstraintLayout>(
                    Resource.Id.constraintLayoutBottomSheetContainerWeather);
                
                if (bottomSheetContainer is null) return;

                bottomSheetContainer.Touch -= DragHandleTouch;

                if (_bottomSheetCallback is not null)
                {
                    _bottomSheetCallback.StateChange -= BottomSheetStateChanged;
                    var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheetContainer);
                    bottomSheetBehavior.RemoveBottomSheetCallback(_bottomSheetCallback);
                    _bottomSheetCallback = null;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var currentSize = new Size(_view.Width, _view.Height);

                if (!_viewIsDrawn)
                {
                    _viewIsDrawn = true;
                    _viewSize = currentSize;
                    SetLayout();
                    ShowHideContent(false);
                    ScheduleLayoutFinishedEvent();
                }
                else if (ShouldUpdateLayout(currentSize))
                {
                    _viewSize = currentSize;
                    SetLayout();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private bool ShouldUpdateLayout(Size newSize) =>
            !AppLayout.VideoShowingFullScreen && 
            (newSize.Width != _viewSize.Width || newSize.Height != _viewSize.Height);

        private void ScheduleLayoutFinishedEvent()
        {
            // Prevent duplicate event firing
            if (_hasLayoutFinishedEventFired || Looper.MainLooper is null || _isDisposed) 
                return;

            _hasLayoutFinishedEventFired = true;

            new Handler(Looper.MainLooper).PostDelayed(() =>
            {
                if (!_isDisposed)
                {
                    LayoutFinished?.Invoke(this, _weatherDay);
                }
            }, 500);
        }

        private void Init()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                _settings = new SimpleStorage($"SettingsInfo{_parentPage.ModuleID}");
                InitializeBottomSheet();
                InitChartClickHandlers();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitChartClickHandlers()
        {
            RegisterClickHandler(Resource.Id.circleViewWeatherMainImage, WeatherOverviewClicked);
            RegisterClickHandler(Resource.Id.circleViewWeatherTemperature, TemperatureCircleClicked);
            RegisterClickHandler(Resource.Id.roundRectViewWeatherDetailsRain, RainDetailClicked);
            RegisterClickHandler(Resource.Id.roundRectViewWeatherDetailsWind, WindDetailClicked);
            RegisterClickHandler(Resource.Id.roundRectViewWeatherDetailsHumidity, HumidityDetailClicked);
            RegisterClickHandler(Resource.Id.roundRectViewWeatherDetailsPressure, PressureDetailClicked);
        }

        private void RegisterClickHandler(int viewId, EventHandler handler)
        {
            var view = _view?.FindViewById(viewId);
            if (view is null) return;
            view.Click -= handler;
            view.Click += handler;
        }

        private void UnregisterClickHandler(int viewId, EventHandler handler)
        {
            var view = _view?.FindViewById(viewId);
            if (view is not null)
                view.Click -= handler;
        }

        private void InitializeBottomSheet()
        {
            try
            {
                var bottomSheetContainer = _view?.FindViewById<ConstraintLayout>(
                    Resource.Id.constraintLayoutBottomSheetContainerWeather);
                
                if (bottomSheetContainer is null) return;

                bottomSheetContainer.Touch -= DragHandleTouch;
                bottomSheetContainer.Touch += DragHandleTouch;

                if (_bottomSheetCallback is null)
                {
                    var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheetContainer);
                    _bottomSheetCallback = new ButtomSheetBehaviorCallback();
                    _bottomSheetCallback.StateChange += BottomSheetStateChanged;
                    bottomSheetBehavior.AddBottomSheetCallback(_bottomSheetCallback);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                _isSquare = AppLayout.IsViewNearlySquare(_view.Width, _view.Height) || 
                           AppLayout.AppStyle!.ModuleFixedSquareFormat;

                var views = GetLayoutViews();
                if (!ValidateLayoutViews(views)) return;

                var moduleLayout = new ModuleLayout();
                var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);
                
                AppLayout.AppLayoutApply(views.MainView!);

                ConfigureBottomSheet(views, moduleLayout, viewInnerMargin);
                ConfigureTextViews(views.CityText, views.DateText);
                ConfigureBottomSheetSwitch(views.BottomSheetSwitch);
                ConfigureRecyclerView(views.RecyclerView);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private (ConstraintLayout? MainView, ConstraintLayout? BottomSheetDrag, 
                 ConstraintLayout? BottomSheet, CoordinatorLayout? CoordinatorLayout, 
                 ConstraintLayout? WeatherOverview, TextView? CityText, TextView? DateText,
                 ImageView? BottomSheetSwitch, RecyclerView? RecyclerView) GetLayoutViews()
        {
            return (
                _view?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutWeatherGroup),
                _view?.FindViewById<ConstraintLayout>(Resource.Id.constraintlayoutBottomSheetWeatherHeader),
                _view?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerWeather),
                _view?.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerWeather),
                _view?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutWeatherOverview),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherCity),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherDate),
                _view?.FindViewById<ImageView>(Resource.Id.imageViewBottomSheetSwitchWeather),
                _view?.FindViewById<RecyclerView>(Resource.Id.recyclerViewWeatherDetail)
            );
        }

        private static bool ValidateLayoutViews((ConstraintLayout? MainView, ConstraintLayout? BottomSheetDrag, 
            ConstraintLayout? BottomSheet, CoordinatorLayout? CoordinatorLayout, 
            ConstraintLayout? WeatherOverview, TextView?, TextView?, ImageView?, RecyclerView?) views)
        {
            return views.MainView is not null && 
                   views.BottomSheetDrag is not null && 
                   views.BottomSheet is not null && 
                   views.CoordinatorLayout is not null && 
                   views.WeatherOverview is not null;
        }

        private void ConfigureBottomSheet(
            (ConstraintLayout? MainView, ConstraintLayout? BottomSheetDrag, 
             ConstraintLayout? BottomSheet, CoordinatorLayout? CoordinatorLayout, 
             ConstraintLayout? WeatherOverview, TextView?, TextView?, ImageView?, RecyclerView?) views,
            ModuleLayout moduleLayout, 
            ModuleMargin viewInnerMargin)
        {
            if (_isSquare)
            {
                ConfigureSquareLayout(views, moduleLayout, viewInnerMargin);
            }
            else
            {
                ConfigureNonSquareLayout(views, moduleLayout, viewInnerMargin);
            }
        }

        private void ConfigureSquareLayout(
            (ConstraintLayout? MainView, ConstraintLayout? BottomSheetDrag, 
             ConstraintLayout? BottomSheet, CoordinatorLayout? CoordinatorLayout, 
             ConstraintLayout? WeatherOverview, TextView?, TextView?, ImageView?, RecyclerView?) views,
            ModuleLayout moduleLayout,
            ModuleMargin viewInnerMargin)
        {
            views.BottomSheetDrag!.Visibility = ViewStates.Visible;
            views.BottomSheetDrag.LayoutParameters!.Height = AppLayout.AppStyle!.BottomSheetPeekHeight;
            views.BottomSheetDrag.SetPadding(AppLayout.AppSize!.LayoutBaseSize, 0, 
                AppLayout.AppSize.LayoutBaseSize, 0);
            
            BottomSheetCollapse(true);
            viewInnerMargin.Bottom = AppLayout.AppStyle.BottomSheetPeekHeight;
            
            Orientation = moduleLayout.SetModuleLayout(views.MainView!, views.WeatherOverview!, 
                views.CoordinatorLayout!, _viewFrameStyle, viewInnerMargin, _isSquare);
            
            views.BottomSheet!.LayoutParameters!.Height = (int)(views.MainView!.Height * 0.9);
            views.BottomSheet.Tag = "bottomsheet";
            AppLayout.SetBottomSheetStyle(views.BottomSheet);
        }

        private void ConfigureNonSquareLayout(
            (ConstraintLayout? MainView, ConstraintLayout? BottomSheetDrag, 
             ConstraintLayout? BottomSheet, CoordinatorLayout? CoordinatorLayout, 
             ConstraintLayout? WeatherOverview, TextView?, TextView?, ImageView?, RecyclerView?) views,
            ModuleLayout moduleLayout,
            ModuleMargin viewInnerMargin)
        {
            views.BottomSheet!.Tag = "bottomsheetoptional";
            AppLayout.SetBottomSheetStyle(views.BottomSheet);
            views.BottomSheetDrag!.Visibility = ViewStates.Gone;
            BottomSheetCollapse(false);
            
            Orientation = moduleLayout.SetModuleLayout(views.MainView!, views.WeatherOverview!, 
                views.CoordinatorLayout!, _viewFrameStyle, viewInnerMargin, _isSquare);
        }

        private static void ConfigureTextViews(TextView? cityText, TextView? dateText)
        {
            if (cityText is null || dateText is null) return;

            if (Android.App.Application.Context?.Resources?.Configuration?.Orientation == Android.Content.Res.Orientation.Portrait)
            {
                cityText.Visibility = ViewStates.Gone;
                dateText.TextAlignment = TextAlignment.Center;
            }
            else
            {
                cityText.Visibility = ViewStates.Visible;
                dateText.TextAlignment = TextAlignment.TextEnd;
            }
        }

        private static void ConfigureBottomSheetSwitch(ImageView? bottomSheetSwitch)
        {
            if (bottomSheetSwitch?.LayoutParameters is null) return;

            int size = (int)(AppLayout.AppStyle!.FAButtonSize * 0.6);
            bottomSheetSwitch.LayoutParameters.Height = size;
            bottomSheetSwitch.LayoutParameters.Width = size;
        }

        private static void ConfigureRecyclerView(RecyclerView? recyclerView)
        {
            if (recyclerView is not null)
            {
                recyclerView.NestedScrollingEnabled = false;
            }
        }

        private void DragHandleTouch(object? sender, View.TouchEventArgs args)
        {
            if (_view is null || _isDisposed || args.Event?.Action != MotionEventActions.Down) 
                return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerWeather);
            
            if (bottomSheet is null) return;
            
            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
            bool shouldCollapse = bottomSheetBehavior.State == BottomSheetBehavior.StateExpanded;
            BottomSheetCollapse(shouldCollapse);
        }

        private void BottomSheetStateChanged(object? sender, int state)
        {
            if (_view is null || _isDisposed) return;

            var switchView = _view.FindViewById<ImageView>(
                Resource.Id.imageViewBottomSheetSwitchWeather);
            
            if (switchView is not null)
            {
                float rotation = state == BottomSheetBehavior.StateExpanded ? 180f : 0f;
                switchView.Animate()!.Rotation(rotation).SetDuration(500).Start();
            }
        }

        private void BottomSheetCollapse(bool collapse)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var bottomSheet = _view.FindViewById<ConstraintLayout>(
                    Resource.Id.constraintLayoutBottomSheetContainerWeather);
                
                if (bottomSheet is null) return;
                
                var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                bottomSheetBehavior.State = collapse 
                    ? BottomSheetBehavior.StateCollapsed 
                    : BottomSheetBehavior.StateExpanded;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ShowHideContent(bool show)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var visibility = show ? ViewStates.Visible : ViewStates.Invisible;
                
                var weatherData = _view.FindViewById<LinearLayout>(Resource.Id.linearLayoutWeatherGroupData);
                if (weatherData is not null)
                    weatherData.Visibility = visibility;
                
                var coordinator = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerWeather);
                if (coordinator is not null)
                    coordinator.Visibility = visibility;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void InitData()
        {
            lock (_initLock)
            {
                if (_isDisposed || _isInitializing || _view is null) return;
                
                _isInitializing = true;
                DataBind();
            }
        }

        private void DataBind()
        {
            if (_isDisposed)
            {
                lock (_initLock) { _isInitializing = false; }
                return;
            }
            
            if (Activity is null || _view is null || _weatherData is null)
            {
                lock (_initLock) { _isInitializing = false; }
                return;
            }

            var recyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewWeatherDetail);
            if (recyclerView is null)
            {
                lock (_initLock) { _isInitializing = false; }
                return;
            }
            
            if (_dataAdapter is null)
            {
                _dataAdapter = new WeatherDayDetailsAlbumAdapter(
                    Activity,
                    recyclerView,
                    _weatherData.WeatherDay,
                    GetWeatherShowDetailCondition(),
                    GetWeatherShowDetailRainWind());
                
                // Ensure single subscription
                _dataAdapter.DataSet -= DataSet;
                _dataAdapter.DataSet += DataSet;
                _dataAdapter.ItemClick -= HourlyCardClicked;
                _dataAdapter.ItemClick += HourlyCardClicked;
            }
            
            _dataAdapter.DataLoad();
        }

        private void DataSet(object? sender, bool success)
        {
            if (_isDisposed)
            {
                return;
            }
            
            
            lock (_initLock)
            {
                _isInitializing = false;
                IsInitialized = success;
            }
            
            if (IsInitialized)
            {
                if (_view is null || _isDisposed)
                {
                    return;
                }
                
                SetLayout();
                SetGroupData();
            }

            ShowHideContent(true);
            
            // Use Post to avoid "requestLayout() improperly called" warning
            if (_view is not null && Looper.MainLooper is not null && !_isDisposed)
            {
                new Handler(Looper.MainLooper).Post(() =>
                {
                    if (!_isDisposed && _view is not null)
                    {
                        _view.RequestLayout();
                        _dataAdapter?.EnsureItemsVisible();
                    }
                });
            }
            
            if (!_isDisposed)
            {
                DataSetFinished?.Invoke(this, _weatherDay);
            }
        }
       
        private void SetGroupData()
        {
            if (_isDisposed || Activity is null || _view is null || _weatherData is null)
            {
                return;
            }

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null || _weatherData is null) 
                {
                    return;
                }
                
                try
                {
                    var views = GetWeatherViews();
                    if (!ValidateWeatherViews(views))
                    {
                        return;
                    }

                    UpdateBasicWeatherData(views);
                    UpdateWeatherDetails(views);
                    ShowWeatherOverview();
                    
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private (TextView? City, TextView? Date, ImageView? MainImage, TextView? Description,
                 TextView? TempMax, TextView? TempMin, ImageView? RainImage, TextView? RainText,
                 ImageView? WindImage, TextView? WindText, TextView? HumidityText, 
                 ImageView? HumidityImage, TextView? PressureText) GetWeatherViews()
        {
            return (
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherCity),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherDate),
                _view?.FindViewById<ImageView>(Resource.Id.imageViewWeatherMain),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherDescrip),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherTempMax),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherTempMin),
                _view?.FindViewById<ImageView>(Resource.Id.imageViewWeatherRaindrop),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherRaindrop),
                _view?.FindViewById<ImageView>(Resource.Id.imageViewWeatherWind),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherWind),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherHumidity),
                _view?.FindViewById<ImageView>(Resource.Id.imageViewWeatherHumidity),
                _view?.FindViewById<TextView>(Resource.Id.textViewWeatherPressure)
            );
        }

        private static bool ValidateWeatherViews((TextView?, TextView?, ImageView?, TextView?,
            TextView?, TextView?, ImageView?, TextView?, ImageView?, 
            TextView?, TextView?, ImageView?, TextView?) views) =>
            views.Item1 is not null && views.Item2 is not null && 
            views.Item3 is not null && views.Item4 is not null &&
            views.Item5 is not null && views.Item6 is not null && 
            views.Item7 is not null && views.Item8 is not null &&
            views.Item9 is not null && views.Item10 is not null && 
            views.Item11 is not null && views.Item12 is not null &&
            views.Item13 is not null;

        private void UpdateBasicWeatherData((TextView? City, TextView? Date, ImageView? MainImage, 
            TextView? Description, TextView? TempMax, TextView? TempMin, ImageView?, TextView?,
            ImageView?, TextView?, TextView?, ImageView?, TextView?) views)
        {
            var w = _weatherData;
            if (w is null) return;

            if (!string.IsNullOrEmpty(w.WeatherDateText))
                views.Date!.Text = w.WeatherDateText;
            
            if (!string.IsNullOrEmpty(w.City))
                views.City!.Text = w.City;
            
            int iconResource = DataPoolWeather.GetWeatherIconResource(
                w.WeatherNumber, w.IsDaylightTime, monochrome: false);
            if (iconResource > 0)
                views.MainImage!.SetImageResource(iconResource);
            
            views.TempMax!.Text = $"{w.TempMax}{w.TempUnit}";
            views.TempMin!.Text = $"{w.TempMin}{w.TempUnit}";
            
            if (!string.IsNullOrEmpty(w.Description))
                views.Description!.Text = w.Description;
        }

        private void UpdateWeatherDetails((TextView?, TextView?, ImageView?, TextView?,
            TextView?, TextView?, ImageView? RainImage, TextView? RainText, ImageView? WindImage, 
            TextView? WindText, TextView? HumidityText, ImageView? HumidityImage, 
            TextView? PressureText) views)
        {
            var w = _weatherData;
            if (w is null) return;

            SetRainData(views.RainImage, views.RainText);
            SetWindData(views.WindImage, views.WindText);

            // Humidity data
            if (!string.IsNullOrEmpty(w.HumidityUnit))
            {
                views.HumidityText!.Text = $"{w.Humidity}{w.HumidityUnit}\n{views.HumidityText!.Context?.Resources?.GetString(Resource.String.HumidityShort) ?? "rF"}";
                bool humidityWarning = w.IsMuggy;
                views.HumidityImage!.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(humidityWarning 
                    ? AppLayout.AppStyle!.ColorAlert 
                    : AppLayout.AppStyle!.ColorText);
                views.HumidityImage.Tag = humidityWarning ? "coloralert" : "colorforeground";
            }

            // Pressure data
            if (!string.IsNullOrEmpty(w.PressureUnit))
            {
                views.PressureText!.Text = $"{WeatherValueFormatter.Pressure(w.Pressure, System.Globalization.CultureInfo.CurrentCulture)}\n{w.PressureUnit}";
            }

            SetDetailLayoutPadding();
        }

        private void SetRainData(ImageView? rainImage, TextView? rainText)
        {
            var w = _weatherData;
            if (w is null || rainImage is null || rainText is null) return;

            WeatherDayDetailsAlbumAdapter.SetRaindropImage(rainImage, w.RainMax);
            
            rainText.Text = (w.RainMin, w.RainMax) switch
            {
                (0, 0) => Android.App.Application.Context?.Resources?.GetString(Resource.String.NoRain) ?? "No Rain",
                var (min, max) when min == max => $"{WeatherValueFormatter.Rain(min, System.Globalization.CultureInfo.CurrentCulture)}\n{w.RainUnit}",
                (0, var max) => $"{Android.App.Application.Context?.Resources?.GetString(Resource.String.RainUpTo) ?? "Up to"} \n{WeatherValueFormatter.Rain(max, System.Globalization.CultureInfo.CurrentCulture)} {w.RainUnit}",
                var (min, max) => $"{WeatherValueFormatter.Rain(min, System.Globalization.CultureInfo.CurrentCulture)}-{WeatherValueFormatter.Rain(max, System.Globalization.CultureInfo.CurrentCulture)}\n{w.RainUnit}"
            };

            double rainMaxMm = UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial
                ? w.RainMax / 0.0393701
                : w.RainMax;
            bool rainWarning = rainMaxMm > 2;
            rainImage.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(rainWarning
                ? AppLayout.AppStyle!.ColorAlert 
                : AppLayout.AppStyle!.ColorText);
            rainImage.Tag = rainWarning ? "coloralert" : "colorforeground";
        }

        private void SetWindData(ImageView? windImage, TextView? windText)
        {
            var w = _weatherData;
            if (w is null || windImage is null || windText is null) return;

            WeatherDayDetailsAlbumAdapter.SetWindImage(windImage, w.WindMax);
            
            windText.Text = w.WindMin == w.WindMax
                ? $"{w.WindMin}\n{w.WindUnit}"
                : $"{w.WindMin}-{w.WindMax}\n{w.WindUnit}";

            // Convert to km/h for threshold comparison (39 km/h ≈ Bft 6)
            double windMaxKmh = UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial
                ? w.WindMax * 1.60934
                : w.WindMax;
            bool windWarning = windMaxKmh > 39;
            windImage.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(windWarning
                ? AppLayout.AppStyle!.ColorAlert 
                : AppLayout.AppStyle!.ColorText);
            windImage.Tag = windWarning ? "coloralert" : "colorforeground";
        }

        private void SetDetailLayoutPadding()
        {
            if (_view is null) return;

            var margin = AppLayout.AppStyle!.CardMargin;
            var layoutIds = new[]
            {
                Resource.Id.linearLayoutWeatherGroupDetailsRain,
                Resource.Id.linearLayoutWeatherGroupDetailsWind,
                Resource.Id.linearLayoutWeatherGroupDetailsHumidity,
                Resource.Id.linearLayoutWeatherGroupDetailsPressure
            };

            foreach (var layoutId in layoutIds)
            {
                _view.FindViewById<LinearLayout>(layoutId)?.SetPadding(margin, margin, margin, margin);
            }
        }

        private void ShowWeatherOverview()
        {
            var weatherOverview = _view?.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutWeatherOverview);
            
            if (weatherOverview is not null)
            {
                weatherOverview.Visibility = ViewStates.Visible;
            }
        }

        public void Reload()
        {
            if (_view is not null && !_isDisposed)
            {
                lock (_initLock)
                {
                    IsInitialized = false;
                    InitData();
                }
            }
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is not null && !_isDisposed)
            {
                SetLayout();
                SetGroupData();
            }
        }
        
        private bool GetWeatherShowDetailCondition() => _settings?.Get("InfoWeatherShowDetailCondition", false) ?? false;

        private bool GetWeatherShowDetailRainWind() => _settings?.Get("InfoWeatherShowDetailRainWind", false) ?? false;

        private void WeatherOverviewClicked(object? sender, EventArgs e)
        {
            if (_isDisposed || Activity is null || _dataAdapter is null) return;

            try
            {
                int count = _dataAdapter.ItemCount;
                if (count < 2) return;

                var dataPoints = new List<WeatherChartView.DataPoint>(count);

                for (int i = 0; i < count; i++)
                {
                    var item = _dataAdapter.GetItem(i);
                    if (item is null) continue;

                    dataPoints.Add(new WeatherChartView.DataPoint
                    {
                        TimeLabel = item.WeatherDateTextShort ?? "",
                        Time = item.WeatherDateTime,
                        Value1 = item.Clouds,
                        Value2 = item.RainProbability
                    });
                }

                if (dataPoints.Count < 2) return;

                string cloudsLabel = Activity?.Resources?.GetString(Resource.String.WeatherClouds) ?? "Cloudiness";
                string rainProbLabel = Activity?.Resources?.GetString(Resource.String.WeatherRainProbability) ?? "Rain Probability";
                ShowWeatherChart(dataPoints, "%", Resource.String.WeatherOverviewChart, cloudsLabel, rainProbLabel,
                    yMinFloor: 0, yMaxCeil: 100);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TemperatureCircleClicked(object? sender, EventArgs e)
        {
            if (_isDisposed || Activity is null || _dataAdapter is null) return;

            try
            {
                int count = _dataAdapter.ItemCount;
                if (count < 2) return;

                var dataPoints = new List<WeatherChartView.DataPoint>(count);
                string unit = "";

                for (int i = 0; i < count; i++)
                {
                    var item = _dataAdapter.GetItem(i);
                    if (item is null) continue;

                    if (string.IsNullOrEmpty(unit))
                        unit = item.TempUnit ?? "";

                    dataPoints.Add(new WeatherChartView.DataPoint
                    {
                        TimeLabel = item.WeatherDateTextShort ?? "",
                        Time = item.WeatherDateTime,
                        Value1 = item.Temp,
                        Value2 = item.TempFeelsLike
                    });
                }

                if (dataPoints.Count < 2) return;

                string tempLabel = Activity?.Resources?.GetString(Resource.String.WeatherTemp) ?? "Temperature";
                string feelsLikeLabel = Activity?.Resources?.GetString(Resource.String.WeatherFeelsLike) ?? "Feels Like";
                ShowWeatherChart(dataPoints, unit, Resource.String.WeatherTempChart, tempLabel, feelsLikeLabel);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void RainDetailClicked(object? sender, EventArgs e)
        {
            if (_isDisposed || Activity is null || _dataAdapter is null) return;

            try
            {
                int count = _dataAdapter.ItemCount;
                if (count < 2) return;

                var dataPoints = new List<WeatherChartView.DataPoint>(count);
                string unit = "";

                for (int i = 0; i < count; i++)
                {
                    var item = _dataAdapter.GetItem(i);
                    if (item is null) continue;

                    if (string.IsNullOrEmpty(unit))
                        unit = item.RainUnit ?? "";

                    dataPoints.Add(new WeatherChartView.DataPoint
                    {
                        TimeLabel = item.WeatherDateTextShort ?? "",
                        Time = item.WeatherDateTime,
                        Value1 = item.Rain
                    });
                }

                if (dataPoints.Count < 2) return;

                string rainLabel = Activity?.Resources?.GetString(Resource.String.WeatherRain) ?? "Regen";
                ShowWeatherChart(dataPoints, unit, Resource.String.WeatherRainChart, rainLabel, valueFormat: "0.#", yMinFloor: 0);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void WindDetailClicked(object? sender, EventArgs e)
        {
            if (_isDisposed || Activity is null || _dataAdapter is null) return;

            try
            {
                int count = _dataAdapter.ItemCount;
                if (count < 2) return;

                var dataPoints = new List<WeatherChartView.DataPoint>(count);
                string unit = "";

                for (int i = 0; i < count; i++)
                {
                    var item = _dataAdapter.GetItem(i);
                    if (item is null) continue;

                    if (string.IsNullOrEmpty(unit))
                        unit = item.WindUnit ?? "";

                    dataPoints.Add(new WeatherChartView.DataPoint
                    {
                        TimeLabel = item.WeatherDateTextShort ?? "",
                        Time = item.WeatherDateTime,
                        Value1 = item.Wind,
                        Value2 = item.WindMax > item.Wind ? item.WindMax : null
                    });
                }

                if (dataPoints.Count < 2) return;

                string windLabel = Activity?.Resources?.GetString(Resource.String.Wind) ?? "Wind";
                bool hasGusts = dataPoints.Exists(dp => dp.Value2.HasValue);
                if (hasGusts)
                    ShowWeatherChart(dataPoints, unit, Resource.String.WeatherWindChart, windLabel, "Max", yMinFloor: 0);
                else
                    ShowWeatherChart(dataPoints, unit, Resource.String.WeatherWindChart, windLabel, yMinFloor: 0);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void HumidityDetailClicked(object? sender, EventArgs e)
        {
            if (_isDisposed || Activity is null || _dataAdapter is null) return;

            try
            {
                int count = _dataAdapter.ItemCount;
                if (count < 2) return;

                var dataPoints = new List<WeatherChartView.DataPoint>(count);
                string unit = "";

                for (int i = 0; i < count; i++)
                {
                    var item = _dataAdapter.GetItem(i);
                    if (item is null) continue;

                    if (string.IsNullOrEmpty(unit))
                        unit = item.HumidityUnit ?? "%";

                    dataPoints.Add(new WeatherChartView.DataPoint
                    {
                        TimeLabel = item.WeatherDateTextShort ?? "",
                        Time = item.WeatherDateTime,
                        Value1 = item.Humidity
                    });
                }

                if (dataPoints.Count < 2) return;

                string humidityLabel = Activity?.Resources?.GetString(Resource.String.Humidity) ?? "Luftfeuchtigkeit";
                ShowWeatherChart(dataPoints, unit, Resource.String.WeatherHumidityChart, humidityLabel);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void PressureDetailClicked(object? sender, EventArgs e)
        {
            if (_isDisposed || Activity is null || _dataAdapter is null) return;

            try
            {
                int count = _dataAdapter.ItemCount;
                if (count < 2) return;

                var dataPoints = new List<WeatherChartView.DataPoint>(count);
                string unit = "";

                for (int i = 0; i < count; i++)
                {
                    var item = _dataAdapter.GetItem(i);
                    if (item is null) continue;

                    if (string.IsNullOrEmpty(unit))
                        unit = item.PressureUnit ?? "hPa";

                    dataPoints.Add(new WeatherChartView.DataPoint
                    {
                        TimeLabel = item.WeatherDateTextShort ?? "",
                        Time = item.WeatherDateTime,
                        Value1 = item.Pressure
                    });
                }

                if (dataPoints.Count < 2) return;

                string pressureLabel = Activity?.Resources?.GetString(Resource.String.Pressure) ?? "Luftdruck";
                ShowWeatherChart(dataPoints, unit, Resource.String.WeatherPressureChart, pressureLabel, valueFormat: "0.0");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void ShowWeatherChart(List<WeatherChartView.DataPoint> dataPoints, string unit,
            int titleStringId, string series1Label, string? series2Label = null, string valueFormat = "0",
            double? yMinFloor = null, double? yMaxCeil = null,
            AppDimension.PopUpDialogSize dialogSize = AppDimension.PopUpDialogSize.SmallSquare)
        {
            if (Activity is null || _isDisposed) return;

            Activity.RunOnUiThread(() =>
            {
                try
                {
                    var res = Activity?.Resources;
                    var inflater = LayoutInflater.From(Activity)!;

                    // Header
                    var headerView = inflater.Inflate(Resource.Layout.SettingsDialogHeader, null)!;
                    if (headerView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsDialogHeader) is { } headerLayout
                        && AppLayout.AppStyle is not null)
                        headerLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);

                    string title = res?.GetString(titleStringId) ?? "";
                    if (!string.IsNullOrEmpty(_weatherData?.WeatherDateText))
                        title = $"{_weatherData.WeatherDateText}  —  {title}";
                    headerView.FindViewById<TextView>(Resource.Id.textViewSettingsDialogHeader)!.Text = title;

                    var closeButton = headerView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsDialogClose)!;

                    // Chart view
                    var chartView = new WeatherChartView(Activity!);
                    chartView.LayoutParameters = new ViewGroup.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);

                    if (AppLayout.AppStyle is not null)
                    {
                        chartView.ApplyColors(
                            primaryColor: AppLayout.AppStyle.ColorAccent,
                            secondaryColor: AppLayout.AppStyle.ColorAccentAlternativTwo,
                            textColor: AppLayout.AppStyle.ColorText,
                            gridColor: AppLayout.AppStyle.ColorSubText);
                    }

                    if (!string.IsNullOrEmpty(series2Label))
                        chartView.SetData(dataPoints, unit, series1Label, series2Label, valueFormat, yMinFloor, yMaxCeil);
                    else
                        chartView.SetData(dataPoints, unit, series1Label, valueFormat, yMinFloor, yMaxCeil);

                    var alertDialog = new AndroidX.AppCompat.App.AlertDialog.Builder(Activity!, Resource.Style.AlertDialogTheme)
                        .SetCustomTitle(headerView)!
                        .SetView(chartView)!
                        .Create()!;

                    closeButton.Click += (_, _) => alertDialog.Dismiss();
                    alertDialog.Show();
                    AppLayout.SetPopUpLayout(alertDialog, dialogSize);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void HourlyCardClicked(object? sender, int position)
        {
            if (_isDisposed || Activity is null || _dataAdapter is null) return;

            try
            {
                var item = _dataAdapter.GetItem(position);
                if (item is null) return;

                Activity.RunOnUiThread(() =>
                {
                    try
                    {
                        var inflater = LayoutInflater.From(Activity)!;

                        var headerView = inflater.Inflate(Resource.Layout.SettingsDialogHeader, null)!;
                        if (headerView.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSettingsDialogHeader) is { } headerLayout
                            && AppLayout.AppStyle is not null)
                            headerLayout.SetBackgroundColor(AppLayout.AppStyle.ColorAccentAlternativ);

                        string titleText = !string.IsNullOrEmpty(item.Description)
                            ? $"{item.WeatherDateTextShort}  —  {item.Description}"
                            : item.WeatherDateTextShort ?? string.Empty;
                        headerView.FindViewById<TextView>(Resource.Id.textViewSettingsDialogHeader)!.Text = titleText;

                        var closeButton = headerView.FindViewById<ImageButton>(Resource.Id.imageButtonSettingsDialogClose)!;

                        var contentView = inflater.Inflate(Resource.Layout.InfoWeatherHourlyDetail, null)!;
                        BindHourlyDetailView(contentView, item);
                        if (contentView is ViewGroup contentViewGroup)
                            AppLayout.AppLayoutApply(contentViewGroup);

                        var alertDialog = new AndroidX.AppCompat.App.AlertDialog.Builder(Activity!, Resource.Style.AlertDialogTheme)
                            .SetCustomTitle(headerView)!
                            .SetView(contentView)!
                            .Create()!;

                        closeButton.Click += (_, _) => alertDialog.Dismiss();
                        alertDialog.Show();
                        AppLayout.SetPopUpLayout(alertDialog, AppDimension.PopUpDialogSize.SmallSquare);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void BindHourlyDetailView(View view, Weather item)
        {
            var res = Activity?.Resources;
            string feelsLikeLabel = res?.GetString(Resource.String.WeatherFeelsLike) ?? "Gef.";
            string noRainLabel = res?.GetString(Resource.String.NoRain) ?? "–";
            string rainUpToLabel = res?.GetString(Resource.String.RainUpTo) ?? "bis";
            string probabilityLabel = res?.GetString(Resource.String.WeatherProbability) ?? "Wahrscheinlichkeit";

            if (view.FindViewById<TextView>(Resource.Id.textViewWeatherDetailTemp) is { } tempView)
                tempView.Text = $"{item.Temp}{item.TempUnit}\n{feelsLikeLabel}: {item.TempFeelsLike}{item.TempUnit}";

            if (view.FindViewById<TextView>(Resource.Id.textViewWeatherDetailClouds) is { } cloudsText)
                cloudsText.Text = $"{item.Clouds}%";

            if (view.FindViewById<ImageView>(Resource.Id.imageViewWeatherDetailRain) is { } rainImage)
                WeatherDayDetailsAlbumAdapter.SetRaindropImage(rainImage, item.Rain);
            if (view.FindViewById<TextView>(Resource.Id.textViewWeatherDetailRain) is { } rainText)
            {
                string rainAmount = (item.RainMin, item.RainMax) switch
                {
                    (0, 0) => noRainLabel,
                    var (mn, mx) when mn == mx => $"{WeatherValueFormatter.Rain(mn, System.Globalization.CultureInfo.CurrentCulture)} {item.RainUnit}",
                    (0, var mx) => $"{rainUpToLabel} {WeatherValueFormatter.Rain(mx, System.Globalization.CultureInfo.CurrentCulture)} {item.RainUnit}",
                    var (mn, mx) => $"{WeatherValueFormatter.Rain(mn, System.Globalization.CultureInfo.CurrentCulture)}\u2013{WeatherValueFormatter.Rain(mx, System.Globalization.CultureInfo.CurrentCulture)} {item.RainUnit}"
                };
                rainText.Text = item.RainProbability > 0
                    ? $"{rainAmount}\n{probabilityLabel}: {item.RainProbability}%"
                    : rainAmount;
            }

            if (view.FindViewById<ImageView>(Resource.Id.imageViewWeatherDetailWind) is { } windImage)
                WeatherDayDetailsAlbumAdapter.SetWindImage(windImage, item.Wind);
            if (view.FindViewById<TextView>(Resource.Id.textViewWeatherDetailWind) is { } windText)
                windText.Text = item.WindMin == item.WindMax
                    ? $"{item.Wind} {item.WindUnit}"
                    : $"{item.WindMin}\u2013{item.WindMax} {item.WindUnit}";

            if (view.FindViewById<TextView>(Resource.Id.textViewWeatherDetailHumidity) is { } humidityText)
            {
                humidityText.Text = $"{(int)item.Humidity}%";
                if (AppLayout.AppStyle is not null)
                    humidityText.SetTextColor(item.IsMuggy
                        ? AppLayout.AppStyle.ColorAlert
                        : AppLayout.AppStyle.ColorText);
            }

            if (view.FindViewById<TextView>(Resource.Id.textViewWeatherDetailPressure) is { } pressureText)
                pressureText.Text = $"{WeatherValueFormatter.Pressure(item.Pressure, System.Globalization.CultureInfo.CurrentCulture)} {item.PressureUnit}";
        }
    }
}
