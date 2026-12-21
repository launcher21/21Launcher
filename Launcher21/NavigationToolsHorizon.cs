using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using Microsoft.Maui.Devices.Sensors;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Fragment for horizon and leveler navigation tools with accelerometer integration.
    /// </summary>
    public sealed class NavigationToolsHorizon : AndroidX.Fragment.App.Fragment
    {
        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;

        private View? _view;
        private Size _viewSize;
        private Handler? _mainHandler;

        // Cached sensor-update view references — avoids FindViewById at 10–50 Hz sensor rate
        private Android.Widget.ImageView? _ivHorizon;
        private Android.Widget.ImageView? _ivHorizonScale;
        private Android.Widget.ImageView? _ivLevelerCrosshair;
        private Android.Widget.ImageView? _ivLevelerScale;
        
        private bool _viewIsDrawn;
        private bool _isDisposed;
        
        public bool VisibleToUser { get; private set; }
        public bool ShowHorizon { get; set; } = true;
        public bool ShowLeveler { get; set; } = true;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public NavigationToolsHorizon() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.single; }

        public NavigationToolsHorizon(ModuleParentPageInfo parentPage, 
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
                _view = inflater.Inflate(Resource.Layout.NavigationToolsHorizon, null);
                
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

        public override void OnDestroy()
        {
            try
            {
                _isDisposed = true;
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

                _mainHandler        = null;
                _ivHorizon          = null;
                _ivHorizonScale     = null;
                _ivLevelerCrosshair = null;
                _ivLevelerScale     = null;
                _view = null;
            }
            catch (Exception ex)
            {
                LogError("CleanupResources", ex);
            }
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

        private void Init()
        {
            if (!ShowHorizon && !ShowLeveler)
            {
                ShowLeveler = true;
            }

            // Cache view references once — avoids repeated JNI wrapper creation in sensor callbacks
            if (_view is not null)
            {
                _ivHorizon          = _view.FindViewById<Android.Widget.ImageView>(Resource.Id.imageViewLocationHorizon1);
                _ivHorizonScale     = _view.FindViewById<Android.Widget.ImageView>(Resource.Id.imageViewLocationHorizon3);
                _ivLevelerCrosshair = _view.FindViewById<Android.Widget.ImageView>(Resource.Id.imageViewLocationLevelerCrosshair);
                _ivLevelerScale     = _view.FindViewById<Android.Widget.ImageView>(Resource.Id.imageViewLocationLevelerScale);
            }
        }

        public void Reload()
        {
            // Reserved for future functionality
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
                var moduleLayout = new ModuleLayout();
                var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

                var mainLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintlayoutLocationHorizonMain);
                var subLayout1 = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutLocationHorizonBox1); // Horizon
                var subLayout2 = _view.FindViewById<CoordinatorLayout>(Resource.Id.frameLayoutLocationHorizonBox2); // Leveler

                if (mainLayout is null || subLayout1 is null || subLayout2 is null) return;

                if (!ShowHorizon)
                {
                    ConfigureLevelerOnly(mainLayout, subLayout1, subLayout2, moduleLayout, viewInnerMargin);
                }
                else if (!ShowLeveler)
                {
                    ConfigureHorizonOnly(mainLayout, subLayout1, subLayout2, moduleLayout, viewInnerMargin);
                }
                else
                {
                    ConfigureBothViews(mainLayout, subLayout1, subLayout2, moduleLayout, viewInnerMargin);
                }

                SetPadding();
                AppLayout.AppLayoutApply(mainLayout);
            }
            catch (Exception ex)
            {
                LogError("SetLayout", ex);
            }
        }

        private void ConfigureLevelerOnly(ConstraintLayout mainLayout, ConstraintLayout subLayout1, 
            CoordinatorLayout subLayout2, ModuleLayout moduleLayout, ModuleMargin viewInnerMargin)
        {
            var orientation = moduleLayout.SetModuleLayout(mainLayout, _viewFrameStyle, viewInnerMargin);
            
            subLayout2.Visibility = ViewStates.Visible;
            subLayout1.Visibility = ViewStates.Gone;

            var layoutParams = new ConstraintLayout.LayoutParams(subLayout2.LayoutParameters!);
            layoutParams.TopToTop = mainLayout.Id;
            layoutParams.LeftToLeft = mainLayout.Id;
            layoutParams.RightToRight = mainLayout.Id;
            layoutParams.BottomToBottom = mainLayout.Id;
            
            if (orientation == Android.Content.Res.Orientation.Portrait)
            {
                layoutParams.MatchConstraintPercentWidth = 0.9f;
            }
            else
            {
                layoutParams.MatchConstraintPercentHeight = 0.9f;
            }
            
            layoutParams.DimensionRatio = "1:1";
            subLayout2.LayoutParameters = layoutParams;
        }

        private void ConfigureHorizonOnly(ConstraintLayout mainLayout, ConstraintLayout subLayout1, 
            CoordinatorLayout subLayout2, ModuleLayout moduleLayout, ModuleMargin viewInnerMargin)
        {
            var orientation = moduleLayout.SetModuleLayout(mainLayout, _viewFrameStyle, viewInnerMargin);
            
            subLayout1.Visibility = ViewStates.Visible;
            subLayout2.Visibility = ViewStates.Gone;

            var layoutParams = new ConstraintLayout.LayoutParams(subLayout1.LayoutParameters!);
            layoutParams.TopToTop = mainLayout.Id;
            layoutParams.LeftToLeft = mainLayout.Id;
            layoutParams.RightToRight = mainLayout.Id;
            layoutParams.BottomToBottom = mainLayout.Id;
            
            if (orientation == Android.Content.Res.Orientation.Portrait)
            {
                layoutParams.MatchConstraintPercentWidth = 0.9f;
            }
            else
            {
                layoutParams.MatchConstraintPercentHeight = 0.9f;
            }
            
            layoutParams.DimensionRatio = "1:1";
            subLayout1.LayoutParameters = layoutParams;
        }

        private void ConfigureBothViews(ConstraintLayout mainLayout, ConstraintLayout subLayout1, 
            CoordinatorLayout subLayout2, ModuleLayout moduleLayout, ModuleMargin viewInnerMargin)
        {
            subLayout1.Visibility = ViewStates.Visible;
            subLayout2.Visibility = ViewStates.Visible;
            
            moduleLayout.SetModuleLayout(mainLayout, subLayout1, subLayout2, _viewFrameStyle, 
                viewInnerMargin, false, true);
        }

        private void SetPadding()
        {
            var crosshair = _ivLevelerCrosshair ?? _view?.FindViewById<ImageView>(Resource.Id.imageViewLocationLevelerCrosshair);
            var scale     = _ivLevelerScale     ?? _view?.FindViewById<ImageView>(Resource.Id.imageViewLocationLevelerScale);

            int padding = AppLayout.AppStyle!.CardMargin;
            crosshair?.SetPadding(padding, padding, padding, padding);
            scale?.SetPadding(padding, padding, padding, padding);
        }

        public void SetHorizon(double xAngle, double yAngle)
        {
            if (Activity is null || _view is null || !VisibleToUser || _isDisposed) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var horizon      = _ivHorizon;
                    var horizonScale = _ivHorizonScale;

                    if (horizon is null || horizonScale is null) return;

                    float size = horizon.Width > horizon.Height ? horizon.Height : horizon.Width;

                    // Clamp angles
                    xAngle = Math.Clamp(xAngle, -90, 90);
                    yAngle = Math.Clamp(yAngle, -90, 90);

                    horizonScale.Rotation = (float)xAngle;
                    horizon.Rotation = (float)xAngle;
                    horizon.TranslationY = (float)((size / 2.75) * (yAngle * 0.01));
                }
                catch (Exception ex)
                {
                    LogError("SetHorizon", ex);
                }
            });
        }

        public void SetLeveler(double xAngle, double yAngle)
        {
            if (Activity is null || _view is null || !VisibleToUser || _isDisposed) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var crosshair    = _ivLevelerCrosshair;
                    var levelerScale = _ivLevelerScale;

                    if (crosshair is null || levelerScale is null) return;

                    float size = levelerScale.Width > levelerScale.Height 
                        ? levelerScale.Height - AppLayout.DpToPixel(20) 
                        : levelerScale.Width;

                    // Clamp angles
                    xAngle = Math.Clamp(xAngle, -90, 90);
                    yAngle = Math.Clamp(yAngle, -90, 90);

                    crosshair.TranslationX = (float)((xAngle * 0.011) * (size / 2));
                    crosshair.TranslationY = (float)((yAngle * -0.011) * (size / 2));
                }
                catch (Exception ex)
                {
                    LogError("SetLeveler", ex);
                }
            });
        }

        public bool BackButtonHandle() => false;

        private void LogError(string methodName, Exception ex)
        {
        }
    }
}
