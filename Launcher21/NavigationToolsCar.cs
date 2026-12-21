using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Fragment for car leveling visualization in navigation tools.
    /// </summary>
    public sealed class NavigationToolsCar : AndroidX.Fragment.App.Fragment
    {
        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;

        private SimpleStorage? _settings;
        private View? _view;
        private Size _viewSize;
        private Handler? _mainHandler;
        
        private string _displayPositionInCar = "front";
        private bool _viewIsDrawn;
        private bool _isDisposed;
        
        public bool VisibleToUser { get; private set; }

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public NavigationToolsCar() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.single; }

        public NavigationToolsCar(ModuleParentPageInfo parentPage, 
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
                _view = inflater.Inflate(Resource.Layout.NavigationToolsCar, null);
                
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

                _mainHandler = null;
                _settings = null;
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
            if (_view is null || _isDisposed) return;

            try
            {
                _settings = new SimpleStorage($"SettingsNavigation{_parentPage.ModuleID}");
                _displayPositionInCar = _settings.Get("NavigationDisplayPositionInCar", "front");
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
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
                
                var mainLayout = _view.FindViewById<LinearLayout>(Resource.Id.linearLayoutLocationCarMain);
                var box1 = _view.FindViewById<LinearLayout>(Resource.Id.linearLayoutLocationCarBox1);
                var box2 = _view.FindViewById<LinearLayout>(Resource.Id.linearLayoutLocationCarBox2);

                if (mainLayout is not null && box1 is not null && box2 is not null)
                {
                    moduleLayout.SetModuleLayout(mainLayout, box1, box2, _viewFrameStyle, viewInnerMargin);
                    AppLayout.AppLayoutApply(mainLayout);
                }

                // Mirror car side view if position is right
                if (_displayPositionInCar == "right")
                {
                    var carSide = _view.FindViewById<ImageView>(Resource.Id.imageViewLocCarSide);
                    if (carSide is not null)
                    {
                        carSide.ScaleX = -1;
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("SetLayout", ex);
            }
        }

        public void SetCar(double xAngle, double yAngle)
        {
            if (Activity is null || _view is null || !VisibleToUser || _isDisposed) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                try
                {
                    var rearRotationText = _view.FindViewById<TextView>(Resource.Id.textViewLocCarRearRotationValue);
                    var sidePitchText = _view.FindViewById<TextView>(Resource.Id.textViewLocCarSidePitchValue);
                    var carSide = _view.FindViewById<ImageView>(Resource.Id.imageViewLocCarSide);
                    var carRear = _view.FindViewById<ImageView>(Resource.Id.imageViewLocCarRear);

                    if (rearRotationText is not null && sidePitchText is not null && 
                        carSide is not null && carRear is not null)
                    {
                        rearRotationText.Text = $"{Math.Round(xAngle * -1, 0)}°";
                        sidePitchText.Text = $"{Math.Round(yAngle, 0)}°";

                        // Clamp angles
                        xAngle = Math.Clamp(xAngle, -45, 45);
                        yAngle = Math.Clamp(yAngle, -30, 30);

                        // Apply rotation based on car position
                        switch (_displayPositionInCar)
                        {
                            case "front":
                                carSide.Rotation = (float)(yAngle * -1);
                                carRear.Rotation = (float)(xAngle * -1);
                                break;
                            case "left":
                                carSide.Rotation = (float)(xAngle * -1);
                                carRear.Rotation = (float)yAngle;
                                break;
                            case "right":
                                carSide.Rotation = (float)(xAngle * -1);
                                carRear.Rotation = (float)(yAngle * -1);
                                break;
                            case "rear":
                                carSide.Rotation = (float)yAngle;
                                carRear.Rotation = (float)xAngle;
                                break;
                            default:
                                carSide.Rotation = (float)(yAngle * -1);
                                carRear.Rotation = (float)(xAngle * -1);
                                break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogError("SetCar", ex);
                }
            });
        }

        public bool BackButtonHandle() => false;

        private void LogError(string methodName, Exception ex)
        {
        }
    }
}
