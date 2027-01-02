using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using Google.Android.Material.BottomSheet;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Devices.Sensors;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Fragment for compass navigation tool with location display and bottom sheet integration.
    /// </summary>
    public sealed class NavigationToolsCompass : AndroidX.Fragment.App.Fragment
    {
        private const int UpdateLocationMoves = 1000;

        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;

        private SimpleStorage? _settings;
        private View? _view;
        private Size _viewSize;
        private Handler? _mainHandler;
        private ButtomSheetBehaviorCallback? _bottomSheetCallback;

        private bool _showLocation = true;
        private bool _levelerSwitchXY;
        private bool _levelerSwitchLeftRight;
        private bool _levelerSwitchTopBottom;
        private SensorSpeed _detectorSpeed = SensorSpeed.UI;
        
        private int _compassMoves;
        private bool _compassIsRotating;
        private double _compassCurRotation;
        private bool _compassAvailable = true;
        private bool _compassActivated;
        
        private bool _viewIsDrawn;
        private bool _isInitialized;
        private bool _isSquare;
        private bool _isDisposed;

        public bool VisibleToUser { get; private set; }

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public NavigationToolsCompass() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.single; }

        public NavigationToolsCompass(ModuleParentPageInfo parentPage, 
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
            try
            {
                _view = inflater.Inflate(Resource.Layout.NavigationToolsCompass, null);
                
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                CheckCompassAvailability();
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
                CompassStartStopMonitoring(false);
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
                CompassStartStopMonitoring(false);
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
                CompassStartStopMonitoring(true);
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
                CompassStartStopMonitoring(false);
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
            _showLocation = true;
            _compassMoves = 0;
            _compassIsRotating = false;
            _compassCurRotation = 0;
            _compassAvailable = true;
            _compassActivated = false;
            _isInitialized = false;
            _isDisposed = false;
        }

        private void CheckCompassAvailability()
        {
            if (Android.App.Application.Context.PackageManager is PackageManager pm)
            {
                _compassAvailable = pm.HasSystemFeature(PackageManager.FeatureSensorCompass);
            }
        }

        private void CleanupResources()
        {
            try
            {
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                Compass.ReadingChanged -= Compass_ReadingChanged;

                CleanupBottomSheet();

                _mainHandler = null;
                _settings = null;
                _view = null;
            }
            catch (Exception ex)
            {
                LogError("CleanupResources", ex);
            }
        }

        private void CleanupBottomSheet()
        {
            if (_view is null) return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationLocationCompass);
            if (bottomSheet is not null && _bottomSheetCallback is not null)
            {
                _bottomSheetCallback.StateChange -= BottomSheetStateChanged;
                var behavior = BottomSheetBehavior.From(bottomSheet);
                behavior.RemoveBottomSheetCallback(_bottomSheetCallback);
                _bottomSheetCallback = null;
            }

            bottomSheet?.Touch -= DragHandleTouch;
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

        private void CompassStartStopMonitoring(bool start)
        {
            if (!_compassAvailable) return;

            try
            {
                if (start && !Compass.IsMonitoring)
                {
                    Compass.Start(_detectorSpeed, applyLowPassFilter: true);
                    _compassActivated = true;
                }
                else if (!start && _compassActivated && Compass.IsMonitoring)
                {
                    Compass.Stop();
                    _compassActivated = false;
                }
            }
            catch (Exception ex)
            {
                _compassAvailable = false;
                LogError("CompassStartStopMonitoring", ex);
            }
        }

        private void Init()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                _settings = new SimpleStorage($"SettingsNavigation{_parentPage.ModuleID}");

                _showLocation = _settings.Get("NavigationCompassLocationShow", true);
                _levelerSwitchXY = _settings.Get("NavigationLevelerSwitchXY", false);
                _levelerSwitchLeftRight = _settings.Get("NavigationLevelerSwitchLeftRight", false);
                _levelerSwitchTopBottom = _settings.Get("NavigationLevelerSwitchTopBottom", false);

                Compass.ReadingChanged -= Compass_ReadingChanged;
                Compass.ReadingChanged += Compass_ReadingChanged;

                InitializeBottomSheet();
                ShowLocation();
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
            }
            finally
            {
                _isInitialized = true;
            }
        }

        private void InitializeBottomSheet()
        {
            if (_view is null || _bottomSheetCallback is not null) return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationLocationCompass);
            if (bottomSheet is null) return;

            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
            _bottomSheetCallback = new ButtomSheetBehaviorCallback();
            _bottomSheetCallback.StateChange += BottomSheetStateChanged;
            bottomSheetBehavior.AddBottomSheetCallback(_bottomSheetCallback);
        }

        public void Reload()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                ShowLocation();
            }
            catch (Exception ex)
            {
                LogError("Reload", ex);
            }
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                if (settingsChange)
                {
                    Init();
                }
                SetLayout();
            }
            catch (Exception ex)
            {
                LogError("Redraw", ex);
            }
        }

        public void SetVisibleToUser(bool visible)
        {
            if (Activity is null || _view is null || _isDisposed) return;

            try
            {
                VisibleToUser = visible;
                CompassStartStopMonitoring(VisibleToUser);
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUser", ex);
            }
        }

        private void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                if (_view is null || AppLayout.AppStyle is null)
                    return;

                _isSquare = AppLayout.IsViewNearlySquare(_view.Width, _view.Height) || 
                           AppLayout.AppStyle.ModuleFixedSquareFormat;

                var moduleLayout = new ModuleLayout();
                var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

                var mainView = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutLocationCompassMain);
                if (mainView is null) return;

                AppLayout.AppLayoutApply(mainView);

                var bottomSheet = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationLocationCompass);
                var bottomSheetDrag = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintlayoutBottomSheetNavigationLocationCompassHeader);
                
                if (bottomSheet is null || bottomSheetDrag is null) return;

                if (_isSquare)
                {
                    ConfigureSquareLayout(mainView, bottomSheet, bottomSheetDrag, moduleLayout, viewInnerMargin);
                }
                else
                {
                    ConfigureNonSquareLayout(mainView, bottomSheet, bottomSheetDrag, moduleLayout, viewInnerMargin);
                }

                ConfigureBottomSheetSwitch();
            }
            catch (Exception ex)
            {
                LogError("SetLayout", ex);
            }
        }

        private void ConfigureSquareLayout(ConstraintLayout mainView, ConstraintLayout bottomSheet,
            ConstraintLayout bottomSheetDrag, ModuleLayout moduleLayout, ModuleMargin viewInnerMargin)
        {
            bottomSheetDrag.Visibility = ViewStates.Visible;
            if (bottomSheetDrag.LayoutParameters is not null && AppLayout.AppStyle is not null)
            {
                bottomSheetDrag.LayoutParameters.Height = AppLayout.AppStyle.BottomSheetPeekHeight;
            }
            if (AppLayout.AppSize is not null)
            {
                bottomSheetDrag.SetPadding(AppLayout.AppSize.LayoutBaseSize, 0, AppLayout.AppSize.LayoutBaseSize, 0);
            }
            
            BottomSheetCollapse(true);

            if (AppLayout.AppStyle is not null)
            {
            viewInnerMargin.Bottom = AppLayout.AppStyle.BottomSheetPeekHeight;
            }
            
            var compassView = _view!.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutCompassCompass);
            var coordinator = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerNavigationCompass);
            
            if (compassView is not null && coordinator is not null)
            {
                moduleLayout.SetModuleLayout(mainView, compassView, coordinator, _viewFrameStyle, viewInnerMargin, _isSquare);
            }

            if (bottomSheet.LayoutParameters is not null)
            {
                bottomSheet.LayoutParameters.Height = (int)(mainView.Height * 0.9);
            }
            bottomSheet.Tag = "bottomsheet";
            AppLayout.SetBottomSheetStyle(bottomSheet);

            bottomSheet.Touch -= DragHandleTouch;
            bottomSheet.Touch += DragHandleTouch;
        }

        private void ConfigureNonSquareLayout(ConstraintLayout mainView, ConstraintLayout bottomSheet,
            ConstraintLayout bottomSheetDrag, ModuleLayout moduleLayout, ModuleMargin viewInnerMargin)
        {
            bottomSheet.Tag = "bottomsheetoptional";
            AppLayout.SetBottomSheetStyle(bottomSheet);
            bottomSheetDrag.Visibility = ViewStates.Gone;
            
            BottomSheetCollapse(false);
            
            var compassView = _view!.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutCompassCompass);
            var coordinator = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutBottomSheetContainerNavigationCompass);
            
            if (compassView is not null && coordinator is not null)
            {
                moduleLayout.SetModuleLayout(mainView, compassView, coordinator, _viewFrameStyle, viewInnerMargin, _isSquare);
            }

            bottomSheet.Touch -= DragHandleTouch;
        }

        private void ConfigureBottomSheetSwitch()
        {
            var bottomSheetSwitch = _view?.FindViewById<ImageView>(Resource.Id.imageViewBottomSheetSwitchNavigationLocationCompass);
            if (bottomSheetSwitch?.LayoutParameters is not null && AppLayout.AppStyle is not null)
            {
                int size = (int)(AppLayout.AppStyle.FAButtonSize * 0.6);
                bottomSheetSwitch.LayoutParameters.Height = size;
                bottomSheetSwitch.LayoutParameters.Width = size;
            }
        }

        private void DragHandleTouch(object? sender, View.TouchEventArgs args)
        {
            if (args.Event?.Action != MotionEventActions.Down) return;

            try
            {
                var bottomSheet = _view?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationLocationCompass);
                if (bottomSheet is null) return;

                var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                bool shouldCollapse = bottomSheetBehavior.State == BottomSheetBehavior.StateExpanded;
                BottomSheetCollapse(shouldCollapse);
            }
            catch (Exception ex)
            {
                LogError("DragHandleTouch", ex);
            }
        }

        private void BottomSheetStateChanged(object? sender, int state)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var imageView = _view.FindViewById<ImageView>(Resource.Id.imageViewBottomSheetSwitchNavigationLocationCompass);
                if (imageView is null) return;

                float rotation = state == BottomSheetBehavior.StateExpanded ? 180f : 0f;
                imageView.Animate()?.Rotation(rotation)?.SetDuration(500)?.Start();
            }
            catch (Exception ex)
            {
                LogError("BottomSheetStateChanged", ex);
            }
        }

        private void BottomSheetCollapse(bool collapse)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var bottomSheet = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutBottomSheetContainerNavigationLocationCompass);
                if (bottomSheet is null) return;

                var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
                bottomSheetBehavior.State = collapse 
                    ? BottomSheetBehavior.StateCollapsed 
                    : BottomSheetBehavior.StateExpanded;
            }
            catch (Exception ex)
            {
                LogError("BottomSheetCollapse", ex);
            }
        }

        private void ShowLocation()
        {
            if (!_showLocation || _view is null || _isDisposed) return;

            try
            {
                InitLocation();
            }
            catch (Exception ex)
            {
                LogError("ShowLocation", ex);
            }
        }

        private async void InitLocation()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                // Do not call GetLocationAsync when permission is not granted -
                // MAUI internally requests the permission which causes an unexpected dialog.
                if (!PermissionCheck.PermissionManager.HasPreciseLocationPermission()) return;

                var location = await Geolocation.GetLocationAsync();
                if (location is null || _isDisposed || _view is null) return;

                var coordinatesText = _view.FindViewById<TextView>(Resource.Id.textViewLocCoordinatesVal);
                var latitudeText = _view.FindViewById<TextView>(Resource.Id.textViewLocLatitudeVal);
                var longitudeText = _view.FindViewById<TextView>(Resource.Id.textViewLocLongitudeVal);
                var altitudeText = _view.FindViewById<TextView>(Resource.Id.textViewLocAltitudeVal);

                if (coordinatesText is not null)
                {
                    coordinatesText.Text = GetCoordinatesString(location.Latitude, location.Longitude);
                }

                if (latitudeText is not null)
                {
                    latitudeText.Text = Math.Round(location.Latitude, 6).ToString();
                }

                if (longitudeText is not null)
                {
                    longitudeText.Text = Math.Round(location.Longitude, 6).ToString();
                }

                if (altitudeText is not null)
                {
                    altitudeText.Text = location.Altitude.HasValue
                        ? UnitsService.FormatValue(location.Altitude.Value, "m")
                        : "-";
                }
            }
            catch (Exception ex)
            {
                LogError("InitLocation", ex);
            }
        }

        private static string GetCoordinatesString(double lat, double lon)
        {
            try
            {
                string latDir = lat >= 0 ? "N" : "S";
                lat = Math.Abs(lat);
                double latMinPart = (lat - Math.Truncate(lat)) * 60;
                double latSecPart = (latMinPart - Math.Truncate(latMinPart)) * 60;

                string lonDir = lon >= 0 ? "E" : "W";
                lon = Math.Abs(lon);
                double lonMinPart = (lon - Math.Truncate(lon)) * 60;
                double lonSecPart = (lonMinPart - Math.Truncate(lonMinPart)) * 60;

                return $"{Math.Truncate(lat)}° {Math.Truncate(latMinPart)}' {Math.Truncate(latSecPart)}'' {latDir}\n" +
                       $"{Math.Truncate(lon)}° {Math.Truncate(lonMinPart)}' {Math.Truncate(lonSecPart)}'' {lonDir}";
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private void Compass_ReadingChanged(object? sender, CompassChangedEventArgs e)
        {
            if (!_isInitialized || !VisibleToUser || Activity is null || _view is null || _isDisposed) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    _compassMoves++;
                    if (_compassMoves >= UpdateLocationMoves)
                    {
                        _compassMoves = 0;
                        ShowLocation();
                    }

                    if (_compassIsRotating) return;

                    AnimateCompass(e.Reading.HeadingMagneticNorth);
                }
                catch (Exception ex)
                {
                    LogError("Compass_ReadingChanged", ex);
                }
            });
        }

        private void AnimateCompass(double heading)
        {
            var compassScale = _view?.FindViewById<ImageView>(Resource.Id.imageViewLocationCompassScale);
            var compassNeedle = _view?.FindViewById<ImageView>(Resource.Id.imageViewLocationCompassNeedle);

            if (compassScale is null || compassNeedle is null) return;

            _compassIsRotating = true;

            int offset = DeviceDisplay.MainDisplayInfo.Rotation switch
            {
                DisplayRotation.Rotation0 => 0,
                DisplayRotation.Rotation90 => 90,
                DisplayRotation.Rotation180 => 180,
                DisplayRotation.Rotation270 => 270,
                _ => 0
            };

            if (_levelerSwitchXY) offset += 90;
            if (_levelerSwitchLeftRight) offset -= 180;
            if (_levelerSwitchTopBottom) offset += 180;

            double newAngle = (360 - offset) - heading;

            // Calculate shortest rotation path
            float fromAngle = (float)_compassCurRotation;
            float toAngle = (float)newAngle;
            float min = Math.Min(fromAngle, toAngle);
            
            if (Math.Abs(toAngle - fromAngle) > 180)
            {
                if (min == fromAngle)
                {
                    fromAngle += 360;
                }
                else
                {
                    toAngle += 360;
                }
            }

            var rotate = new RotateAnimation(fromAngle, toAngle, Dimension.RelativeToSelf, 0.5f, Dimension.RelativeToSelf, 0.5f)
            {
                Duration = 1000,
                FillAfter = true,
                FillEnabled = true,
                Interpolator = new LinearInterpolator()
            };

            rotate.AnimationEnd += (s, e) => _compassIsRotating = false;

            compassScale.StartAnimation(rotate);
            compassNeedle.StartAnimation(rotate);
            
            _compassCurRotation = newAngle;
        }

        public bool BackButtonHandle() => false;

        public bool SwitchTick(bool reverse = false) => true;

        private void LogError(string methodName, Exception ex)
        {
        }
    }
}
