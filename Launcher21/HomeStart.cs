using Android.Content.Res;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.Fragment.App;
using System.Drawing;

namespace Launcher21
{
    public class HomeStart : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<string>? AppStart;
        public event EventHandler<int>? JumpToWeather;
        public event EventHandler<DateTime>? JumpToCalendar;
        public event EventHandler<string>? JumpToAppsWithNotifications;

        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private SimpleStorage? _settings;

        private View? _view;
        private Size _viewSize;
        private bool _viewIsDrawn;

        private HomeStartClock? _homeStartClock;
        private HomeStartSlideshow? _homeStartSlideshow;

        private bool _hasClock = true;
        private bool _hasSlideshow = true;
        private int _clockViewID;
        private int _slideshowViewID;
        private bool _visibleToUser;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public HomeStart() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.each; }

        public HomeStart(ModuleParentPageInfo parentPage, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.each)
        {
            _parentPage = parentPage;
            _viewFrameStyle = frameStyle;
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);

            // _visibleToUser is kept: the host may set it before the fragment is created
            _viewIsDrawn = false;
            _hasClock = true;
            _hasSlideshow = true;
            _clockViewID = 0;
            _slideshowViewID = 0;
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            _view = inflater.Inflate(Resource.Layout.HomeStart, null);
            
            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            Init();
            return _view;
        }

        public override void OnDestroyView()
        {
            if (_view?.ViewTreeObserver is not null && _view.ViewTreeObserver.IsAlive)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            // Children
            // they accumulate and bloat the saved state (TransactionTooLargeException).
            RemoveChildFragments();

            _view = null;
            base.OnDestroyView();
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            
            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(0, 0);
            }
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null || _view.Handle == IntPtr.Zero) return;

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
            var mainLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutHomeStartMain);

            if (_clockViewID > 0 && _slideshowViewID > 0)
            {
                var clockContainer = _view.FindViewById<FragmentContainerView>(_clockViewID);
                var slideshowContainer = _view.FindViewById<FragmentContainerView>(_slideshowViewID);
                if (mainLayout is not null && clockContainer is not null && slideshowContainer is not null)
                {
                    moduleLayout.SetModuleLayout(mainLayout, clockContainer, slideshowContainer, _viewFrameStyle, viewInnerMargin);
                }
            }
            else if (_clockViewID > 0)
            {
                var clockContainer = _view.FindViewById<FragmentContainerView>(_clockViewID);
                if (clockContainer is not null)
                {
                    moduleLayout.SetModuleLayout(clockContainer, _viewFrameStyle, viewInnerMargin);
                }
            }
            else if (_slideshowViewID > 0)
            {
                var slideshowContainer = _view.FindViewById<FragmentContainerView>(_slideshowViewID);
                if (slideshowContainer is not null)
                {
                    moduleLayout.SetModuleLayout(slideshowContainer, _viewFrameStyle, viewInnerMargin);
                }
            }

            if (mainLayout is not null)
            {
                AppLayout.AppLayoutApply(mainLayout);
            }
        }

        private void Init()
        {
            if (_view is null || Activity is null) return;

            _settings = new SimpleStorage($"SettingsHome{_parentPage.ModuleID}");

            RemoveChildFragments();
            _clockViewID = 0;
            _slideshowViewID = 0;

            var clockContainer = _view.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerStartClock);
            if (clockContainer is not null)
            {
                clockContainer.Tag = 12;
            }

            _hasClock = _settings.Get("HomeClockState", true);
            _hasSlideshow = _settings.Get("HomeDisplayApps", true) 
                         || _settings.Get("HomeDisplayNews", true) 
                         || _settings.Get("HomeDisplayPhotos", true);

            if (_hasClock && _hasSlideshow)
            {
                InitBothModules();
            }
            else if (_hasClock)
            {
                InitClockOnly();
            }
            else if (_hasSlideshow)
            {
                InitSlideshowOnly();
            }
        }

        private void InitBothModules()
        {
            if (_view is null || Activity is null) return;

            var clockContainer = _view.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerStartClock);
            var slideshowContainer = _view.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerStartSlideshow);
            
            if (clockContainer is null || slideshowContainer is null) return;

            clockContainer.Visibility = ViewStates.Visible;
            _clockViewID = Resource.Id.fragmentContainerStartClock;

            slideshowContainer.Visibility = ViewStates.Visible;
            _slideshowViewID = Resource.Id.fragmentContainerStartSlideshow;

            _homeStartClock = new HomeStartClock(_parentPage);
            _homeStartClock.SetVisibleToUser(_visibleToUser);
            
            _homeStartSlideshow = new HomeStartSlideshow(_parentPage) { ParentFrameStyle = _viewFrameStyle };
            _homeStartSlideshow.SetVisibleToUser(_visibleToUser);

            ChildFragmentManager.BeginTransaction()
                .Add(_clockViewID, _homeStartClock, "myHomeStartClock")
                .Add(_slideshowViewID, _homeStartSlideshow, "myHomeStartSlideshow")
                .Commit();

            SubscribeClockEvents();
            SubscribeSlideshowEvents();
        }

        private void InitClockOnly()
        {
            if (_view is null || Activity is null) return;

            var slideshowContainer = _view.FindViewById(Resource.Id.fragmentContainerStartSlideshow);
            if (slideshowContainer is not null)
            {
                slideshowContainer.Visibility = ViewStates.Gone;
            }
            
            var clockContainer = _view.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerStartClock);
            if (clockContainer is null) return;

            clockContainer.Visibility = ViewStates.Visible;
            _clockViewID = Resource.Id.fragmentContainerStartClock;

            _homeStartClock = new HomeStartClock(_parentPage);
            _homeStartClock.SetVisibleToUser(_visibleToUser);

            ChildFragmentManager.BeginTransaction()
                .Add(_clockViewID, _homeStartClock, "myHomeStartClock")
                .Commit();

            SubscribeClockEvents();
        }

        private void InitSlideshowOnly()
        {
            if (_view is null || Activity is null) return;

            var clockContainer = _view.FindViewById(Resource.Id.fragmentContainerStartClock);
            if (clockContainer is not null)
            {
                clockContainer.Visibility = ViewStates.Gone;
            }
            
            var slideshowContainer = _view.FindViewById<FragmentContainerView>(Resource.Id.fragmentContainerStartSlideshow);
            if (slideshowContainer is null) return;

            slideshowContainer.Visibility = ViewStates.Visible;
            _slideshowViewID = Resource.Id.fragmentContainerStartSlideshow;

            _homeStartSlideshow = new HomeStartSlideshow(_parentPage) { ParentFrameStyle = _viewFrameStyle };
            _homeStartSlideshow.SetVisibleToUser(_visibleToUser);

            ChildFragmentManager.BeginTransaction()
                .Add(_slideshowViewID, _homeStartSlideshow, "myHomeStartSlideshow")
                .Commit();

            SubscribeSlideshowEvents();
        }

        private void SubscribeClockEvents()
        {
            if (_homeStartClock is null) return;

            _homeStartClock.JumpToWeather -= OnJumpToWeather;
            _homeStartClock.JumpToCalendar -= OnJumpToCalendar;
            _homeStartClock.JumpToAppsWithNotifications -= OnJumpToAppsWithNotifications;

            _homeStartClock.JumpToWeather += OnJumpToWeather;
            _homeStartClock.JumpToCalendar += OnJumpToCalendar;
            _homeStartClock.JumpToAppsWithNotifications += OnJumpToAppsWithNotifications;
        }

        private void UnsubscribeClockEvents()
        {
            if (_homeStartClock is null) return;

            _homeStartClock.JumpToWeather -= OnJumpToWeather;
            _homeStartClock.JumpToCalendar -= OnJumpToCalendar;
            _homeStartClock.JumpToAppsWithNotifications -= OnJumpToAppsWithNotifications;
        }

        private void SubscribeSlideshowEvents()
        {
            if (_homeStartSlideshow is null) return;

            _homeStartSlideshow.AppStart -= OnAppStart;
            _homeStartSlideshow.AppStart += OnAppStart;
        }

        private void UnsubscribeSlideshowEvents()
        {
            if (_homeStartSlideshow is null) return;

            _homeStartSlideshow.AppStart -= OnAppStart;
        }

        public void SetVisibleToUser(bool visible)
        {
            _visibleToUser = visible;
            if (Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                _homeStartClock?.SetVisibleToUser(_visibleToUser);
                _homeStartSlideshow?.SetVisibleToUser(_visibleToUser);
            });
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null) return;

            SetLayout();

            if (settingsChange)
            {
                // Init removes existing child fragments before re-adding them.
                Init();
            }
            else
            {
                _homeStartClock?.Redraw(settingsChange);
                _homeStartSlideshow?.Redraw(settingsChange);
            }
        }

        /// <summary>
        /// Removes clock/slideshow children (including ones restored by the FragmentManager)
        /// to avoid stacked duplicates.
        /// </summary>
        private void RemoveChildFragments()
        {
            UnsubscribeClockEvents();
            UnsubscribeSlideshowEvents();
            try
            {
                if (IsAdded)
                {
                    var fm = ChildFragmentManager;
                    if (!fm.IsDestroyed)
                    {
                        var tx = fm.BeginTransaction();
                        bool any = false;
                        foreach (var tag in new[] { "myHomeStartClock", "myHomeStartSlideshow" })
                        {
                            if (fm.FindFragmentByTag(tag) is { } existing) { tx.Remove(existing); any = true; }
                        }
                        if (_homeStartClock is { IsAdded: true }) { tx.Remove(_homeStartClock); any = true; }
                        if (_homeStartSlideshow is { IsAdded: true }) { tx.Remove(_homeStartSlideshow); any = true; }
                        if (any)
                        {
                            // Synchronous: SoftRestart disposes all fragments right after removal.
                            tx.CommitAllowingStateLoss();
                            fm.ExecutePendingTransactions();
                        }
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            _homeStartClock = null;
            _homeStartSlideshow = null;
        }

        public async Task Reload()
        {
            try
            {
                
                //Run both reloads in parallel and WAIT for completion (3 second timeout)
                var tasks = new List<Task>();
                
                if (_homeStartSlideshow is not null)
                {
                    tasks.Add(_homeStartSlideshow.Reload());
                }
                    
                if (_homeStartClock is not null)
                {
                    tasks.Add(_homeStartClock.Reload());
                }
                    
                if (tasks.Count > 0)
                {
                    var timeoutTask = Task.Delay(3000); 
                    var completedTask = await Task.WhenAny(Task.WhenAll(tasks), timeoutTask);
                    
                    if (completedTask == timeoutTask)
                    {
                    }
                }
                
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public bool BackButtonHandle()
            => _homeStartClock?.BackButtonHandle() ?? _homeStartSlideshow?.BackButtonHandle() ?? false;

        public void SwitchToFirstModule()
        {
            _homeStartClock?.SwitchToFirstModule();
            _homeStartSlideshow?.SwitchToFirstModule();
        }

        private void OnJumpToWeather(object? sender, int itemId) 
            => JumpToWeather?.Invoke(this, itemId);

        private void OnJumpToCalendar(object? sender, DateTime jumpDate) 
            => JumpToCalendar?.Invoke(this, jumpDate);

        private void OnJumpToAppsWithNotifications(object? sender, string noteCategory) 
            => JumpToAppsWithNotifications?.Invoke(this, noteCategory);

        private void OnAppStart(object? sender, string appInfo) 
            => AppStart?.Invoke(this, appInfo);

        public bool IsClockVisible() => _hasClock;

        public void AppsCheckNotifications()
        {
            _homeStartClock?.AppsCheckNotifications();
            _homeStartSlideshow?.AppsCheckNotifications();
        }

        public bool SwitchRequest(bool reverse = false)
        {
            if (Activity is null || _view is null || !_visibleToUser) return false;

            // Fix: Do not call RunOnUiThread and read result afterwards – the lambda
            // may not have executed yet, so result would always be false.
            // SwitchRequest is already called from the UI thread via TimerSwitchTick.
            return _homeStartClock?.SwitchRequest(reverse)
                ?? _homeStartSlideshow?.SwitchRequest(reverse)
                ?? false;
        }

        public void TimerSwitchTick()
        {
            if (Activity is null || _view is null || !_visibleToUser) return;

            Activity.RunOnUiThread(() =>
            {
                _homeStartClock?.TimerSwitchTick();
                _homeStartSlideshow?.TimerSwitchTick();
            });
        }
    }
}
