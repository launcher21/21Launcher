using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.FloatingActionButton;
using Microsoft.Maui.Devices.Sensors;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Fragment container for navigation tool sub-modules (Compass, Horizon, Leveler, Car).
    /// Manages accelerometer data and distributes it to child fragments.
    /// </summary>
    public sealed class NavigationTools : AndroidX.Fragment.App.Fragment
    {
        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;

        private LocationFunctions? _locationFunctions;
        private SimpleStorage? _settings;
        private View? _view;
        private ViewPagerPageChangeCallBack? _pageChangeCallback;
        // Observer the ScrollChanged handler was registered on (window observer while attached)
        private ViewTreeObserver? _scrollObserver;
        private Size _viewSize;
        private Handler? _mainHandler;

        private NavigationToolsCompass? _locationCompass;
        private NavigationToolsHorizon? _locationHorizon;
        private NavigationToolsHorizon? _locationLeveler;
        private NavigationToolsCar? _locationCar;

        #pragma warning disable CS0649
                private SensorSpeed _detectorSpeed;
        #pragma warning restore CS0649
        private double _levelerAngleX;
        private double _levelerAngleY;
        private double _levelerAngleZ;

        private bool _fabVisible = true;
        private bool _compassAdded;
        private bool _viewIsDrawn;
        private bool _isInitialized;
        private bool _isSquare;
        private bool _isDisposed;

        public bool VisibleToUser { get; private set; }
        private int _selectedFragment;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public NavigationTools() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.each; }

        public NavigationTools(ModuleParentPageInfo parentPage, 
            AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.each)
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
            try
            {
                _view = inflater.Inflate(Resource.Layout.NavigationTools, null);
                
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                InitializeMainHandler();
                Init();

                return _view;
            }
            catch (Exception ex)
            {
                LogError("OnCreateView", ex);
                return null;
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

        public override void OnPause()
        {
            try
            {
                LocationStartStopMonitoring(false);
            }
            catch (Exception ex)
            {
                LogError("OnPause", ex);
            }
            finally
            {
                base.OnPause();
            }
        }

        public override void OnStop()
        {
            try
            {
                LocationStartStopMonitoring(false);
            }
            catch (Exception ex)
            {
                LogError("OnStop", ex);
            }
            finally
            {
                base.OnStop();
            }
        }

        public override void OnResume()
        {
            base.OnResume();
            
            try
            {
                LocationStartStopMonitoring(true);
            }
            catch (Exception ex)
            {
                LogError("OnResume", ex);
            }
        }

        public override void OnDestroy()
        {
            try
            {
                _isDisposed = true;
                LocationStartStopMonitoring(false);
                CleanupResources();
            }
            catch (Exception ex)
            {
                LogError("OnDestroy", ex);
            }
            finally
            {
                base.OnDestroy();
            }
        }

        private void InitializeMainHandler()
        {
            if (Looper.MainLooper is not null)
            {
                _mainHandler = new Handler(Looper.MainLooper);
            }
        }

        private void ResetState()
        {
            _viewIsDrawn = false;
            VisibleToUser = false;
            _levelerAngleX = 0;
            _levelerAngleY = 0;
            _levelerAngleZ = 0;
            _fabVisible = true;
            _compassAdded = false;
            _isInitialized = false;
            _selectedFragment = 0;
            _isSquare = false;
            _isDisposed = false;
        }

        private void CleanupResources()
        {
            try
            {
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                UnsubscribeScroll();

                Accelerometer.ReadingChanged -= AccelerometerReadingChanged;

                var fabCalibrate = _view?.FindViewById<FloatingActionButton>(Resource.Id.fabActionLocationCalibrate);
                if (fabCalibrate is not null)
                {
                    fabCalibrate.Click -= LocationLevelerDoCalibrate;
                }

                _mainHandler = null;
                _settings = null;
                _locationFunctions = null;
                _view = null;
            }
            catch (Exception ex)
            {
                LogError("CleanupResources", ex);
            }
        }

        private void UnsubscribeScroll()
        {
            try
            {
                if (_scrollObserver is not null && _scrollObserver.IsAlive)
                    _scrollObserver.ScrollChanged -= ViewPagerScroll;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            _scrollObserver = null;
        }

        public override void OnDestroyView()
        {
            UnsubscribeScroll();
            try { _view?.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            try { Accelerometer.ReadingChanged -= AccelerometerReadingChanged; } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            base.OnDestroyView();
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
                    InitViews();
                }
                else if (ShouldUpdateLayout(currentSize))
                {
                    _viewSize = currentSize;
                    SetLayout();
                }
            }
            catch (Exception ex)
            {
                LogError("ViewTreeObserver_GlobalLayout", ex);
            }
        }

        private bool ShouldUpdateLayout(Size newSize) =>
            !AppLayout.VideoShowingFullScreen &&
            (newSize.Width != _viewSize.Width || newSize.Height != _viewSize.Height);

        private void Init()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                if (Activity is null)
                    return;

                _settings = new SimpleStorage($"SettingsNavigation{_parentPage.ModuleID}");
                _locationFunctions = new LocationFunctions(Activity, _parentPage.ModuleID);
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
            }
        }

        private void InitViews()
        {
            if (_view is null || _isDisposed || Activity is null) return;

            try
            {
                int moduleCount = 0;
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigationLocation);
                if (viewPager is null) return;

                viewPager.OffscreenPageLimit = Helpers.DevicePerformance.RecommendedOffscreenPageLimit;
                viewPager.NestedScrollingEnabled = false;

                if (_pageChangeCallback is not null)
                {
                    viewPager.UnregisterOnPageChangeCallback(_pageChangeCallback);
                    _pageChangeCallback.PageSelected -= ViewPagerPageSelected;
                    _pageChangeCallback.Dispose();
                    _pageChangeCallback = null;
                }

                if (viewPager.Adapter is ViewPagerPageAdapter existingAdapter)
                {
                    existingAdapter.RemoveAllFragments();
                    viewPager.Adapter = null;
                    existingAdapter.Dispose();
                }

                var adapter = new ViewPagerPageAdapter(this);

                bool showHorizon = _settings?.Get("NavigationHorizon", false) ?? false;
                bool showLeveler = _settings?.Get("NavigationLeveler", true) ?? true;

                // Add Compass
                if (_settings?.Get("NavigationCompass", true) ?? true)
                {
                    _locationCompass = new NavigationToolsCompass(_parentPage);
                    _locationCompass.SetVisibleToUser(VisibleToUser);
                    adapter.AddFragment(_locationCompass, "LocationCompass");
                    _compassAdded = true;
                    moduleCount++;
                }

                // Add Horizon/Leveler
                if (showHorizon || showLeveler)
                {
                    if (AppLayout.AppStyle is not null && (_isSquare || AppLayout.AppStyle.ModuleFixedSquareFormat))
                    {
                        if (showHorizon)
                        {
                            _locationHorizon = new NavigationToolsHorizon(_parentPage)
                            {
                                ShowHorizon = true,
                                ShowLeveler = false
                            };
                            _locationHorizon.SetVisibleToUser(VisibleToUser);
                            adapter.AddFragment(_locationHorizon, "LocationHorizon");
                            moduleCount++;
                        }
                        
                        if (showLeveler)
                        {
                            _locationLeveler = new NavigationToolsHorizon(_parentPage)
                            {
                                ShowHorizon = false,
                                ShowLeveler = true
                            };
                            _locationLeveler.SetVisibleToUser(VisibleToUser);
                            adapter.AddFragment(_locationLeveler, "LocationLeveler");
                            moduleCount++;
                        }
                    }
                    else
                    {
                        _locationHorizon = new NavigationToolsHorizon(_parentPage)
                        {
                            ShowHorizon = showHorizon,
                            ShowLeveler = showLeveler
                        };
                        _locationHorizon.SetVisibleToUser(VisibleToUser);
                        adapter.AddFragment(_locationHorizon, "LocationHorizon");
                        moduleCount++;
                    }
                }

                // Add Car
                if (_settings?.Get("NavigationCar", false) ?? false)
                {
                    _locationCar = new NavigationToolsCar(_parentPage);
                    _locationCar.SetVisibleToUser(VisibleToUser);
                    adapter.AddFragment(_locationCar, "LocationCar");
                    moduleCount++;
                }

                viewPager.Adapter = adapter;

                SubscribeToEvents(viewPager, moduleCount);
            }
            catch (Exception ex)
            {
                LogError("InitViews", ex);
            }
            finally
            {
                _isInitialized = true;
            }
        }

        private void SubscribeToEvents(ViewPager2 viewPager, int moduleCount)
        {
            UnsubscribeScroll();
            _scrollObserver = viewPager.ViewTreeObserver;
            if (_scrollObserver is not null) _scrollObserver.ScrollChanged += ViewPagerScroll;

            Accelerometer.ReadingChanged -= AccelerometerReadingChanged;
            Accelerometer.ReadingChanged += AccelerometerReadingChanged;

            var fabCalibrate = _view?.FindViewById<FloatingActionButton>(Resource.Id.fabActionLocationCalibrate);
            if (fabCalibrate is not null)
            {
                fabCalibrate.Click -= LocationLevelerDoCalibrate;
                fabCalibrate.Click += LocationLevelerDoCalibrate;
            }

            _pageChangeCallback = new ViewPagerPageChangeCallBack(moduleCount);
            _pageChangeCallback.PageSelected += ViewPagerPageSelected;
            viewPager.RegisterOnPageChangeCallback(_pageChangeCallback);
        }

        private void ViewPagerPageSelected(object? sender, int position)
        {
            if (_isDisposed) return;

            try
            {
                _selectedFragment = position;
                
                if (VisibleToUser)
                {
                    SetVisibleToUserForChilds(GetVisibleFragment());
                }
                else
                {
                    SetVisibleToUserForChilds(string.Empty);
                }
            }
            catch (Exception ex)
            {
                LogError("ViewPagerPageSelected", ex);
            }
        }

        public string GetVisibleFragment()
        {
            if (_view is null || !VisibleToUser || _isDisposed) return string.Empty;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigationLocation);
                if (viewPager?.Adapter is not ViewPagerPageAdapter adapter)
                {
                    return string.Empty;
                }

                int idx = viewPager.CurrentItem;
                return idx >= 0 && idx < adapter.AdapterFragments.Count
                    ? adapter.AdapterFragments[idx].Name
                    : string.Empty;
            }
            catch (Exception ex)
            {
                LogError("GetVisibleFragment", ex);
                return string.Empty;
            }
        }

        private void SetVisibleToUserForChilds(string visibleFragment)
        {
            if (_isDisposed) return;

            try
            {
                bool isCompass = visibleFragment == "LocationCompass";
                bool isHorizon = visibleFragment == "LocationHorizon";
                bool isLeveler = visibleFragment == "LocationLeveler";
                bool isCar = visibleFragment == "LocationCar";

                _locationCompass?.SetVisibleToUser(isCompass);
                _locationHorizon?.SetVisibleToUser(isHorizon);
                _locationLeveler?.SetVisibleToUser(isLeveler);
                _locationCar?.SetVisibleToUser(isCar);
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUserForChilds", ex);
            }
        }

        private void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                _isSquare = AppLayout.IsViewNearlySquare(_view.Width, _view.Height) || 
                           (AppLayout.AppStyle?.ModuleFixedSquareFormat ?? false);

                var frameLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutNavigationLocation);
                if (frameLayout is not null)
                {
                    AppLayout.AppLayoutApply(frameLayout);
                }
            }
            catch (Exception ex)
            {
                LogError("SetLayout", ex);
            }
        }

        private void ViewPagerScroll(object? sender, EventArgs args)
        {
            if (!_compassAdded || _isDisposed) return;

            try
            {
                var viewPager = _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigationLocation);
                if (viewPager is null) return;

                ShowHideCalibrateButton(viewPager.CurrentItem != 0);
            }
            catch (Exception ex)
            {
                LogError("ViewPagerScroll", ex);
            }
        }

        private void LocationStartStopMonitoring(bool start)
        {
            try
            {
                if (start && !Accelerometer.IsMonitoring)
                {
                    Accelerometer.Start(_detectorSpeed);
                }
                else if (!start && Accelerometer.IsMonitoring)
                {
                    Accelerometer.Stop();
                }
            }
            catch (Exception ex)
            {
                LogError("LocationStartStopMonitoring", ex);
            }
        }

        private void AccelerometerReadingChanged(object? sender, AccelerometerChangedEventArgs e)
        {
            if (!_isInitialized || !VisibleToUser || Activity is null || _view is null || _isDisposed) return;

            // Calculate angles on the sensor thread to keep the UI thread free
            CalculateAngles(e.Reading.Acceleration);

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed) return;

                try
                {
                    UpdateChildFragments();
                }
                catch (Exception ex)
                {
                    LogError("AccelerometerReadingChanged", ex);
                }
            });
        }

        private void CalculateAngles(System.Numerics.Vector3 acceleration)
        {
            const double RadiansToDegree = 57.2957795;
            
            double divider = Math.Sqrt(
                acceleration.X * acceleration.X + 
                acceleration.Y * acceleration.Y + 
                acceleration.Z * acceleration.Z);

            // Low-pass filter (15% weight – balance between smoothness and responsiveness)
            _levelerAngleX += (Math.Acos(acceleration.X / divider) * RadiansToDegree - 90 - _levelerAngleX) * 0.15;
            _levelerAngleY += (Math.Acos(acceleration.Y / divider) * RadiansToDegree - 90 - _levelerAngleY) * 0.15;
            _levelerAngleZ += (Math.Acos(acceleration.Z / divider) * RadiansToDegree - 90 - _levelerAngleZ) * 0.15;
        }

        private void UpdateChildFragments()
        {
            if (_locationFunctions is null) return;

            double angleX = _locationFunctions.CalibrationIgnoreAxis switch
            {
                "x" => _levelerAngleY,
                "y" => _levelerAngleX,
                "z" => _levelerAngleX,
                _ => _levelerAngleX
            };

            double angleY = _locationFunctions.CalibrationIgnoreAxis switch
            {
                "x" => _levelerAngleZ,
                "y" => _levelerAngleZ,
                "z" => _levelerAngleY,
                _ => _levelerAngleY
            };

            angleX = _locationFunctions.GetAngleDistance(_locationFunctions.CalibrationFactorX, angleX);
            angleY = _locationFunctions.GetAngleDistance(_locationFunctions.CalibrationFactorY, angleY);

            ApplyRotationTransforms(ref angleX, ref angleY);

            UpdateFragmentViews(angleX, angleY);
        }

        private void ApplyRotationTransforms(ref double angleX, ref double angleY)
        {
            if (_locationFunctions is null) return;

            // Match screen rotation
            var rotation = Microsoft.Maui.Devices.DeviceDisplay.MainDisplayInfo.Rotation;
            
            if (_locationFunctions.CalibrationIgnoreAxis == "y")
            {
                (angleX, angleY) = rotation switch
                {
                    Microsoft.Maui.Devices.DisplayRotation.Rotation0 => (angleX, angleY * -1),
                    Microsoft.Maui.Devices.DisplayRotation.Rotation90 => (angleX * -1, angleY),
                    Microsoft.Maui.Devices.DisplayRotation.Rotation180 => (angleX * -1, angleY * -1),
                    Microsoft.Maui.Devices.DisplayRotation.Rotation270 => (angleX * -1, angleY * -1),
                    _ => (angleX, angleY)
                };
            }
            else if (_locationFunctions.CalibrationIgnoreAxis == "x")
            {
                (angleX, angleY) = rotation switch
                {
                    Microsoft.Maui.Devices.DisplayRotation.Rotation0 => (angleX, angleY * -1),
                    Microsoft.Maui.Devices.DisplayRotation.Rotation90 => (angleX * -1, angleY * -1),
                    Microsoft.Maui.Devices.DisplayRotation.Rotation180 => (angleX, angleY * -1),
                    Microsoft.Maui.Devices.DisplayRotation.Rotation270 => (angleX, angleY * -1),
                    _ => (angleX, angleY)
                };
            }
            else // z-axis
            {
                (angleX, angleY) = rotation switch
                {
                    Microsoft.Maui.Devices.DisplayRotation.Rotation90 => (angleY * -1, angleX),
                    Microsoft.Maui.Devices.DisplayRotation.Rotation180 => (angleX * -1, angleY * -1),
                    Microsoft.Maui.Devices.DisplayRotation.Rotation270 => (angleY, angleX * -1),
                    _ => (angleX, angleY)
                };
            }

            // Apply user-defined transforms
            if (_locationFunctions.SwitchXY)
            {
                (angleX, angleY) = (angleY, angleX * -1);
            }
            
            if (_locationFunctions.SwitchLeftRight)
            {
                angleX *= -1;
            }
            
            if (_locationFunctions.SwitchTopBottom)
            {
                angleY *= -1;
            }
        }

        private void UpdateFragmentViews(double angleX, double angleY)
        {
            if (_locationHorizon?.VisibleToUser ?? false)
            {
                _locationHorizon.SetHorizon(angleX, angleY);
                _locationHorizon.SetLeveler(angleX, angleY);
            }

            if (_locationLeveler?.VisibleToUser ?? false)
            {
                _locationLeveler.SetHorizon(angleX, angleY);
                _locationLeveler.SetLeveler(angleX, angleY);
            }

            if (_locationCar?.VisibleToUser ?? false)
            {
                _locationCar.SetCar(angleX, angleY);
            }
        }

        private void ShowHideCalibrateButton(bool show)
        {
            if (_view is null || _isDisposed || Activity is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var actionButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionLocationCalibrate);
                    if (actionButton is null) return;

                    if (show && !_fabVisible)
                    {
                        actionButton.Animate()
                            ?.Alpha(1f)
                            ?.SetDuration(500)
                            ?.WithStartAction(new Java.Lang.Runnable(() => actionButton.Visibility = ViewStates.Visible))
                            ?.Start();
                        _fabVisible = true;
                    }
                    else if (!show && _fabVisible)
                    {
                        actionButton.Animate()
                            ?.Alpha(0f)
                            ?.SetDuration(500)
                            ?.WithEndAction(new Java.Lang.Runnable(() => actionButton.Visibility = ViewStates.Gone))
                            ?.Start();
                        _fabVisible = false;
                    }
                }
                catch (Exception ex)
                {
                    LogError("ShowHideCalibrateButton", ex);
                }
            });
        }

        private void LocationLevelerDoCalibrate(object? sender, EventArgs args)
        {
            if (_locationFunctions is null) return;

            try
            {
                _locationFunctions.Calibrate(_levelerAngleX, _levelerAngleY, _levelerAngleZ);
            }
            catch (Exception ex)
            {
                LogError("LocationLevelerDoCalibrate", ex);
            }
        }

        public bool BackButtonHandle()
        {
            if (_view is null || _isDisposed) return false;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigationLocation);
                if (viewPager?.Adapter is not ViewPagerPageAdapter adapter) return false;

                string visibleFragment = GetVisibleFragment();
                bool handled = visibleFragment switch
                {
                    "LocationCompass" => _locationCompass?.BackButtonHandle() ?? false,
                    "LocationHorizon" => _locationHorizon?.BackButtonHandle() ?? false,
                    "LocationLeveler" => _locationLeveler?.BackButtonHandle() ?? false,
                    "LocationCar" => _locationCar?.BackButtonHandle() ?? false,
                    _ => false
                };

                if (!handled && viewPager.CurrentItem > 0)
                {
                    viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                    handled = true;
                }

                return handled;
            }
            catch (Exception ex)
            {
                LogError("BackButtonHandle", ex);
                return false;
            }
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                SetLayout();
                
                if (settingsChange)
                {
                    VisibleToUser = false;
                    InitViews();
                }
                else
                {
                    _locationCompass?.Redraw(settingsChange);
                    _locationHorizon?.Redraw(settingsChange);
                    _locationLeveler?.Redraw(settingsChange);
                    _locationCar?.Redraw(settingsChange);
                }
            }
            catch (Exception ex)
            {
                LogError("Redraw", ex);
            }
        }

        public void Reload()
        {
            try
            {
                _locationCompass?.Reload();
                _locationHorizon?.Reload();
                _locationLeveler?.Reload();
                _locationCar?.Reload();
            }
            catch (Exception ex)
            {
                LogError("Reload", ex);
            }
        }

        public void SetVisibleToUser(bool visible)
        {
            if (Activity is null || _view is null || _isDisposed) return;

            try
            {
                VisibleToUser = visible;
                LocationStartStopMonitoring(VisibleToUser);

                if (VisibleToUser)
                {
                    SetVisibleToUserForChilds(GetVisibleFragment());
                }
                else
                {
                    SetVisibleToUserForChilds(string.Empty);
                }
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUser", ex);
            }
        }

        public bool SwitchRequest(bool reverse = false)
        {
            if (Activity is null || _view is null || !VisibleToUser || _isDisposed) return false;

            bool handled = false;
            
            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerNavigationLocation);
                    if (viewPager?.Adapter is not ViewPagerPageAdapter adapter || adapter.ItemCount <= 1)
                    {
                        return;
                    }

                    if (!reverse && viewPager.CurrentItem < adapter.ItemCount - 1)
                    {
                        viewPager.SetCurrentItem(viewPager.CurrentItem + 1, true);
                        handled = true;
                    }
                    else if (reverse && viewPager.CurrentItem > 0)
                    {
                        viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                        handled = true;
                    }
                }
                catch (Exception ex)
                {
                    LogError("SwitchRequest", ex);
                }
            });

            return handled;
        }

        public void TimerSwitchTick()
        {
            // Reserved for future timer-based functionality
        }

        private void LogError(string methodName, Exception ex)
        {
        }
    }
}
