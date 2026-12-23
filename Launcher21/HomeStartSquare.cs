using Android.Content.Res;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.Fragment.App;
using System.Drawing;

namespace Launcher21
{
    public class HomeStartSquare : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<string>? AppStart;
        public event EventHandler<int>? JumpToWeather;
        public event EventHandler<string>? JumpToAppsWithNotifications;

        private readonly ModuleParentPageInfo _parentPage;
        private SimpleStorage? _settings;

        private View? _view;
        private Size _viewSize;
        private bool _viewIsDrawn;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;

        private HomeStartSlideshow? _slideshow;
        private bool _hasSlideshow = true;
        private int _slideshowViewID;

        private bool _visibleToUser;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public HomeStartSquare() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.each; }

        public HomeStartSquare(ModuleParentPageInfo parentPage, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.each)
        {
            _parentPage = parentPage;
            _viewFrameStyle = frameStyle;
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            
            // _visibleToUser is kept: the host may set it before the fragment is created
            _viewIsDrawn = false;
            _hasSlideshow = true;
            _slideshowViewID = 0;
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            _view = inflater.Inflate(Resource.Layout.HomeSlideshow, null);
            
            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            Init();
            return _view;
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);

            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(0, 0);
            }
        }

        public override void OnDestroyView()
        {
            // Fix: Unsubscribe ViewTreeObserver and child events to prevent memory leaks
            if (_view?.ViewTreeObserver is not null && _view.ViewTreeObserver.IsAlive)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
            }
            UnsubscribeEvents();

            // Child lives in the Activity's FragmentManager and is re-created on every
            // OnCreateView - remove it here to avoid accumulating orphaned fragments.
            try
            {
                var fm = Activity?.SupportFragmentManager;
                if (fm is not null && !fm.IsDestroyed && _slideshow is { IsAdded: true })
                    fm.BeginTransaction().Remove(_slideshow).CommitAllowingStateLoss();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            _slideshow = null;

            _view = null;
            base.OnDestroyView();
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null) return;

            if (!_viewIsDrawn)
            {
                _viewIsDrawn = true;
                _viewSize = new Size(_view.Width, _view.Height);
                SetLayout();
            }
            else if (_viewSize.Width != _view.Width || _viewSize.Height != _view.Height)
            {
                if (!AppLayout.VideoShowingFullScreen)
                {
                    _viewSize = new Size(_view.Width, _view.Height);
                    SetLayout();
                }
            }
        }

        private void SetLayout()
        {
            if (_view is null) return;

            var moduleLayout = new ModuleLayout();
            var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

            if (_slideshowViewID > 0)
            {
                var fragmentContainer = _view.FindViewById<FragmentContainerView>(_slideshowViewID);
                if (fragmentContainer is not null)
                {
                    moduleLayout.SetModuleLayout(fragmentContainer, _viewFrameStyle, viewInnerMargin);
                }
            }

            var mainLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutSlideshowMain);
            if (mainLayout is not null)
            {
                AppLayout.AppLayoutApply(mainLayout);
            }
        }

        private void Init()
        {
            if (_view is null || Activity is null) return;

            _settings = new SimpleStorage($"SettingsHome{_parentPage.ModuleID}");
            _hasSlideshow = _settings.Get("HomeDisplayApps", true) 
                         || _settings.Get("HomeDisplayNews", true) 
                         || _settings.Get("HomeDisplayPhotos", true);

            if (!_hasSlideshow) return;

            var fragContainer = _view.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerSlideshowSlideshow);
            if (fragContainer is null) return;

            fragContainer.Visibility = ViewStates.Visible;
            _slideshowViewID = View.GenerateViewId();
            fragContainer.Id = _slideshowViewID;

            _slideshow = new HomeStartSlideshow(_parentPage)
            {
                ClockShowAllowed = true,
                AppsShowAllowed = false,
                ParentFrameStyle = _viewFrameStyle
            };

            _slideshow.SetVisibleToUser(_visibleToUser);

            Activity.SupportFragmentManager.BeginTransaction()
                .Add(_slideshowViewID, _slideshow, "mySlideshow")
                .Commit();

            UnsubscribeEvents();
            SubscribeEvents();
        }

        private void SubscribeEvents()
        {
            if (_slideshow is null) return;

            _slideshow.AppStart += OnAppStart;
            _slideshow.JumpToWeather += OnJumpToWeather;
            _slideshow.JumpToAppsWithNotifications += OnJumpToAppsWithNotifications;
        }

        private void UnsubscribeEvents()
        {
            if (_slideshow is null) return;

            _slideshow.AppStart -= OnAppStart;
            _slideshow.JumpToWeather -= OnJumpToWeather;
            _slideshow.JumpToAppsWithNotifications -= OnJumpToAppsWithNotifications;
        }

        private void OnJumpToWeather(object? sender, int itemId) 
            => JumpToWeather?.Invoke(this, itemId);

        private void OnJumpToAppsWithNotifications(object? sender, string noteCategory) 
            => JumpToAppsWithNotifications?.Invoke(this, noteCategory);

        private void OnAppStart(object? sender, string appInfo) 
            => AppStart?.Invoke(this, appInfo);

        public bool IsClockVisible() 
            => _slideshow?.IsClockVisible() ?? false;

        public void SetVisibleToUser(bool visible)
        {
            _visibleToUser = visible;
            if (Activity is null || _view is null) return;

            Activity.RunOnUiThread(() => _slideshow?.SetVisibleToUser(_visibleToUser));
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null) return;

            SetLayout();

            if (settingsChange)
            {
                // Fix: Remove existing child fragment before re-initializing
                if (Activity is not null && _slideshow is not null)
                {
                    Activity.SupportFragmentManager.BeginTransaction()
                        .Remove(_slideshow)
                        .CommitAllowingStateLoss();
                    _slideshow = null;
                }
                Init();
            }
            else
            {
                _slideshow?.Redraw(settingsChange);
            }
        }

        public async Task Reload()
        {
            try
            {
                
                if (_slideshow is not null)
                {
                    var timeoutTask = Task.Delay(5000); // 5 second timeout
                    var reloadTask = _slideshow.Reload();
                    var completedTask = await Task.WhenAny(reloadTask, timeoutTask);
                    
                    if (completedTask == timeoutTask)
                    {
                    }
                }
                
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public bool BackButtonHandle() 
            => _slideshow?.BackButtonHandle() ?? false;

        public void SwitchToFirstModule()
            => _slideshow?.SwitchToFirstModule();

        public bool SwitchRequest(bool reverse = false)
        {
            if (Activity is null || _view is null || !_visibleToUser || _slideshow is null)
                return false;

            // Fix: Do not use RunOnUiThread + read result – lambda may not have run yet.
            return _slideshow.SwitchRequest(reverse);
        }

        public void TimerSwitchTick()
        {
            if (Activity is null || _view is null || !_visibleToUser || _slideshow is null)
                return;

            Activity.RunOnUiThread(() => _slideshow.TimerSwitchTick());
        }
    }
}
