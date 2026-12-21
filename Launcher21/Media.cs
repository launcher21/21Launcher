using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Tabs;
using System.Drawing;

namespace Launcher21
{
    public class Media : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<VideoFullScreenRequestData>? VideoFullScreenRequest;
        public event EventHandler<double>? DisableViewPager;

        private ModuleParentPageInfo _parentPage = null!;
        private bool _favoritesPrefered;
        private SimpleStorage _settings = null!;

        private View? _view;
        private Size _viewSize;
        private MediaRadio? _mediaRadio;
        private MediaSpotify? _mediaSpotify;
        private MediaTV? _mediaTV;
        private MediaPhotos? _mediaPhotos;
        private TabLayoutMediator? _tabLayoutMediator;
        private ViewPagerPageChangeCallBack? _pageChangeCallback;

        private bool _viewIsDrawn;
        private bool _viewShowTabs = true;
        private bool _mediaPhotosVisible;
        private bool _isFullScreen;
        private bool _visibleToUser;
        private bool _permissionChecked;
        private bool _tabRecalled;
        private bool _isDisposed;

        /// <summary>
        /// Parameterloser Standardkonstruktor – wird vom Android-Framework für die
        /// Fragment-Wiederherstellung (z. B. nach Rotation) benötigt.
        /// Nicht direkt verwenden – stattdessen <see cref="NewInstance"/> nutzen.
        /// </summary>
        private const string ArgPageId        = "page_id";
        private const string ArgModuleId       = "module_id";
        private const string ArgPageStyle      = "page_style";
        private const string ArgPageModuleNum  = "page_module_num";
        private const string ArgFavoritesPref  = "favorites_prefered";

        public Media() { }

        /// <summary>
        /// Factory-Methode zur Erstellung einer <see cref="Media"/>-Instanz mit den erforderlichen Parametern.
        /// </summary>
        public static Media NewInstance(ModuleParentPageInfo parentPage, bool favoritesPrefered = false)
        {
            ArgumentNullException.ThrowIfNull(parentPage);
            var fragment = new Media();
            var args = new Bundle();
            args.PutInt(ArgPageId,       parentPage.PageID);
            args.PutInt(ArgModuleId,     parentPage.ModuleID);
            args.PutInt(ArgPageStyle,    parentPage.PageStyle);
            args.PutInt(ArgPageModuleNum, parentPage.PageModuleNum);
            args.PutBoolean(ArgFavoritesPref, favoritesPrefered);
            fragment.Arguments = args;
            return fragment;
        }

        public Media(ModuleParentPageInfo parentPage, bool favoritesPrefered = false)
        {
            _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
            _favoritesPrefered = favoritesPrefered;
            _settings = new SimpleStorage($"SettingsMedia{_parentPage.ModuleID}");
            _settings.Delete("LastSelectedTab");
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);

            // Restore from Bundle (needed after system-kill recreation via parameterless ctor)
            if (_parentPage is null || _settings is null)
            {
                var pageId       = Arguments?.GetInt(ArgPageId)       ?? 0;
                var moduleId     = Arguments?.GetInt(ArgModuleId)     ?? 0;
                var pageStyle    = Arguments?.GetInt(ArgPageStyle)    ?? 1;
                var pageModuleNum = Arguments?.GetInt(ArgPageModuleNum) ?? 1;
                _parentPage      = new ModuleParentPageInfo(pageId, moduleId, pageStyle, pageModuleNum);
                _favoritesPrefered = Arguments?.GetBoolean(ArgFavoritesPref) ?? false;
                _settings        = new SimpleStorage($"SettingsMedia{_parentPage.ModuleID}");
                _settings.Delete("LastSelectedTab");
            }

            ResetState();
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            try
            {
                _view = inflater.Inflate(Resource.Layout.Media, null);
                
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
                }

                return _view;
            }
            catch (Exception ex)
            {
                LogError("OnCreateView", ex);
                return null;
            }
        }

        public override void OnDestroy()
        {
            try
            {
                _isDisposed = true;
                // Note: CleanupResources now called in OnDestroyView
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

        // ? FIX: Add OnDestroyView to clean up ViewTreeObserver listener earlier
        public override void OnDestroyView()
        {
            try
            {
                CleanupResources();
            }
            catch (Exception ex)
            {
                LogError("OnDestroyView", ex);
            }
            base.OnDestroyView();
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
            _visibleToUser = false;
            _viewShowTabs = true;
            _tabRecalled = false;
            _permissionChecked = false;
            _mediaPhotosVisible = false;
            _isFullScreen = false;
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

                if (_mediaTV is not null)
                {
                    _mediaTV.VideoFullScreenRequest -= VideoRequestFullScreen;
                    _mediaTV.DisableViewPager -= DisableViewPagerEvent;
                }

                _tabLayoutMediator?.Detach();
                _tabLayoutMediator = null;
                if (_pageChangeCallback is not null)
                {
                    _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerMedia)?.UnregisterOnPageChangeCallback(_pageChangeCallback);
                    _pageChangeCallback.PageSelected -= ViewPagerPageSelected;
                    _pageChangeCallback = null;
                }

                try
                {
                    var pager = _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerMedia);
                    if (pager is not null) pager.Adapter = null;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                _mediaTV = null;
                _mediaRadio = null;
                _mediaSpotify = null;
                _mediaPhotos = null;
                _view = null;
                _viewIsDrawn = false;
                _tabRecalled = false;
                _permissionChecked = false;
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
                    Init();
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

        private void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var mainLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMainMedia);
                if (mainLayout is not null)
                {
                    AppLayout.AppLayoutApply(mainLayout);
                }
            }
            catch (Exception ex)
            {
                LogError("SetLayout", ex);
            }
        }

        private void InitTabPosition()
        {
            if (!_visibleToUser || !_viewShowTabs || _view is null || _tabRecalled || _isDisposed) return;

            try
            {
                var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutMediaNavigation);
                if (tabLayout is null) return;

                _tabRecalled = true;
                int jumpPosition = _settings.Get("LastSelectedTab", 0);

                if (jumpPosition > tabLayout.TabCount - 1)
                {
                    jumpPosition = 0;
                }

                if (tabLayout.TabCount > 0)
                {
                    tabLayout.GetTabAt(jumpPosition)?.Select();
                }
            }
            catch (Exception ex)
            {
                LogError("InitTabPosition", ex);
            }
        }

        private void Init()
        {
            if (_view is null || Activity is null || _isDisposed) return;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerMedia);
                if (viewPager is null) return;

                viewPager.OffscreenPageLimit = Helpers.DevicePerformance.RecommendedOffscreenPageLimit;
                viewPager.NestedScrollingEnabled = false;

                ReleasePagerResources(viewPager);

                _mediaRadio = null;
                _mediaSpotify = null;
                _mediaTV = null;
                _mediaPhotos = null;

                var adapter = new ViewPagerPageAdapter(this);
                var tabItems = new List<TabLayoutItem>();

                var functionsOrder = MediaSpotify.GetFunctionsOrder(_settings);
                foreach (string function in functionsOrder)
                {
                    switch (function)
                    {
                        case "1" when _settings.Get("MediaRadio", true):
                            AddRadioModule(adapter, tabItems);
                            break;
                        case "4" when MediaSpotify.IsAvailable(_settings):
                            AddSpotifyModule(adapter, tabItems);
                            break;
                        case "2" when _settings.Get("MediaTV", true):
                            AddTVModule(adapter, tabItems);
                            break;
                        case "3" when _settings.Get("MediaPhoto", true):
                            AddPhotoModule(adapter, tabItems);
                            break;
                    }
                }

                viewPager.Adapter = adapter;

                ConfigureTabLayout(viewPager, tabItems);
                RegisterPageChangeCallback(viewPager, tabItems.Count);

                // Delayed layout application
                if (Looper.MainLooper is not null)
                {
                    new Handler(Looper.MainLooper).PostDelayed(() =>
                    {
                        if (!_isDisposed)
                        {
                            SetLayout();
                        }
                    }, 500);
                }
            }
            catch (Exception ex)
            {
                LogError("Init", ex);
            }
        }

        private void AddRadioModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _mediaRadio = new MediaRadio(_parentPage, _favoritesPrefered);
            adapter.AddFragment(_mediaRadio, "MediaRadio");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Radio) ?? "Radio", "MediaRadio"));
        }

        private void AddSpotifyModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _mediaSpotify = new MediaSpotify(_parentPage, _favoritesPrefered);
            adapter.AddFragment(_mediaSpotify, "MediaSpotify");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Spotify) ?? "Spotify", "MediaSpotify"));
        }

        private void AddTVModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _mediaTV = new MediaTV(_parentPage, _favoritesPrefered);
            _mediaTV.VideoFullScreenRequest -= VideoRequestFullScreen;
            _mediaTV.VideoFullScreenRequest += VideoRequestFullScreen;
            _mediaTV.DisableViewPager -= DisableViewPagerEvent;
            _mediaTV.DisableViewPager += DisableViewPagerEvent;
            adapter.AddFragment(_mediaTV, "MediaTV");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.TV) ?? "TV", "MediaTV"));
        }

        private void AddPhotoModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _mediaPhotos = new MediaPhotos(_parentPage, _favoritesPrefered);
            adapter.AddFragment(_mediaPhotos, "MediaPhoto");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Images) ?? "Images", "MediaPhoto"));
        }

        private void ConfigureTabLayout(ViewPager2 viewPager, List<TabLayoutItem> tabItems)
        {
            if (_view is null) return;

            var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutMediaNavigation);
            if (tabLayout is null) return;

            if (TabSettings.ShowTabs(tabItems.Count))
            {
                _viewShowTabs = true;
                _tabLayoutMediator = new TabLayoutMediator(tabLayout, viewPager, true, true,
                    new TabLayoutConfigurationStrategy(tabItems));
                _tabLayoutMediator.Attach();
                tabLayout.Visibility = ViewStates.Visible;
            }
            else
            {
                _viewShowTabs = false;
                tabLayout.Visibility = ViewStates.Gone;
            }

            TabHint.Attach(viewPager, tabItems);
        }

        private void RegisterPageChangeCallback(ViewPager2 viewPager, int pageCount)
        {
            _pageChangeCallback = new ViewPagerPageChangeCallBack(pageCount);
            _pageChangeCallback.PageSelected += ViewPagerPageSelected;
            viewPager.RegisterOnPageChangeCallback(_pageChangeCallback);
        }

        private void ReleasePagerResources(ViewPager2? viewPager)
        {
            try
            {
                _tabLayoutMediator?.Detach();
                _tabLayoutMediator?.Dispose();
                _tabLayoutMediator = null;

                if (_pageChangeCallback is not null)
                {
                    viewPager?.UnregisterOnPageChangeCallback(_pageChangeCallback);
                    _pageChangeCallback.PageSelected -= ViewPagerPageSelected;
                    _pageChangeCallback.Dispose();
                    _pageChangeCallback = null;
                }

                if (viewPager?.Adapter is ViewPagerPageAdapter existingAdapter)
                {
                    if (_mediaTV is not null)
                    {
                        _mediaTV.VideoFullScreenRequest -= VideoRequestFullScreen;
                        _mediaTV.DisableViewPager -= DisableViewPagerEvent;
                    }
                    existingAdapter.RemoveAllFragments();
                    viewPager.Adapter = null;
                    existingAdapter.Dispose();
                }
            }
            catch (Exception ex)
            {
                LogError("ReleasePagerResources", ex);
            }
        }

        private void ViewPagerPageSelected(object? sender, int position)
        {
            if (_isDisposed) return;

            try
            {
                if (_visibleToUser)
                {
                    SetVisibleToUserForChilds(GetVisibleFragment());
                    _settings.Put("LastSelectedTab", position);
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
            if (_view is null || !_visibleToUser || _isDisposed) return string.Empty;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerMedia);
                if (viewPager?.Adapter is not ViewPagerPageAdapter adapter) return string.Empty;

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
                bool radioVisible = false;
                bool tvVisible = false;

                var (radio, spotify, tv, photo) = visibleFragment switch
                {
                    "MediaRadio" => (true, false, false, false),
                    "MediaSpotify" => (false, true, false, false),
                    "MediaTV" => (false, false, true, false),
                    "MediaPhoto" => (false, false, false, true),
                    _ => (false, false, false, false)
                };

                _mediaRadio?.SetVisibleToUser(radio);
                _mediaSpotify?.SetVisibleToUser(spotify);
                _mediaTV?.SetVisibleToUser(tv);
                _mediaPhotos?.SetVisibleToUser(photo);

                radioVisible = radio || spotify;
                tvVisible = tv;

                // Manage status monitoring
                if (radioVisible)
                {
                    MPlayer.StatusMonitoringEnDisable(true);
                    SpotifyPlayer.StatusMonitoringEnDisable(true);
                }
                else if (tvVisible)
                {
                    MPlayer.StatusMonitoringEnDisable(true);
                    SpotifyPlayer.StatusMonitoringEnDisable(true);
                }
                else
                {
                    MPlayer.StatusMonitoringEnDisable(false);
                    SpotifyPlayer.StatusMonitoringEnDisable(false);
                }
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUserForChilds", ex);
            }
        }

        public void SetVisibleToUser(bool visible)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed) return;

                    _visibleToUser = visible;

                    if (_visibleToUser)
                    {
                        CheckPermissions();
                        SetVisibleToUserForChilds(GetVisibleFragment());
                        InitTabPosition();
                    }
                    else
                    {
                        SetVisibleToUserForChilds(string.Empty);
                        _tabRecalled = false;
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("SetVisibleToUser", ex);
            }
        }

        private async void CheckPermissions()
        {
            if (_permissionChecked || _isDisposed || Activity is null) return;

            // Never re-prompt if the user already denied the permission.
            if (!PermissionCheck.PermissionManager.HasPhotoPermission()) return;

            try
            {
                _permissionChecked = true;
                var permissionManager = new PermissionCheck.PermissionManager(Activity!);
                await permissionManager.RequestMediaPermissionsAsync();
            }
            catch (Exception ex)
            {
                LogError("CheckPermissions", ex);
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
                    bool wasVisible = _visibleToUser;
                    _visibleToUser = false;
                    Init();
                    _tabRecalled = false;

                    // Recreated fragments must be told they are visible again, otherwise
                    // they stay unloaded until the next external visibility change.
                    if (wasVisible)
                    {
                        _view.PostDelayed(() =>
                        {
                            if (!_isDisposed) SetVisibleToUser(true);
                        }, 200);
                    }
                }
                else
                {
                    _mediaRadio?.Redraw(settingsChange);
                    _mediaSpotify?.Redraw(settingsChange);
                    _mediaTV?.Redraw(settingsChange);
                    _mediaPhotos?.Redraw(settingsChange);
                }
            }
            catch (Exception ex)
            {
                LogError("Redraw", ex);
            }
        }

        public void Reload()
        {
            if (_isDisposed) return;

            try
            {
                _mediaRadio?.Reload();
                _mediaSpotify?.Reload();
                _mediaTV?.Reload();
                _mediaPhotos?.Reload();
            }
            catch (Exception ex)
            {
                LogError("Reload", ex);
            }
        }

        public void SwitchToFirstModule()
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerMedia);
                if (viewPager is not null && viewPager.CurrentItem > 0)
                {
                    viewPager.SetCurrentItem(0, true);
                }
            }
            catch (Exception ex)
            {
                LogError("SwitchToFirstModule", ex);
            }
        }

        public bool BackButtonHandle()
        {
            if (_view is null || _isDisposed) return false;

            try
            {
                string currentFragment = GetVisibleFragment();
                bool result = currentFragment switch
                {
                    "MediaRadio" => _mediaRadio?.BackButtonHandle() ?? false,
                    "MediaSpotify" => _mediaSpotify?.BackButtonHandle() ?? false,
                    "MediaTV" => _mediaTV?.BackButtonHandle() ?? false,
                    "MediaPhoto" => _mediaPhotos?.BackButtonHandle() ?? false,
                    _ => false
                };

                if (!result)
                {
                    var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerMedia);
                    if (viewPager is not null && viewPager.CurrentItem > 0)
                    {
                        viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                        result = true;
                    }
                }

                var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutMediaNavigation);
                if (tabLayout is not null)
                {
                    tabLayout.Visibility = ViewStates.Visible;
                }

                return result;
            }
            catch (Exception ex)
            {
                LogError("BackButtonHandle", ex);
                return false;
            }
        }

        public bool SwitchModule(bool reverse = false)
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return false;

            bool isHandled = false;
            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerMedia);
                    if (viewPager?.Adapter is not ViewPagerPageAdapter adapter) return;

                    if (adapter.ItemCount <= 1) return;

                    if (!reverse && viewPager.CurrentItem < adapter.ItemCount - 1)
                    {
                        viewPager.SetCurrentItem(viewPager.CurrentItem + 1, true);
                        isHandled = true;
                    }
                    else if (reverse && viewPager.CurrentItem > 0)
                    {
                        viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                        isHandled = true;
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("SwitchModule", ex);
            }
            return isHandled;
        }

        public bool MediaTryPlay(bool tryRadioStartAnyway = false)
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return false;

            bool isHandled = false;
            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed) return;

                    string visibleFragment = GetVisibleFragment();
                    isHandled = visibleFragment switch
                    {
                        "MediaRadio" => _mediaRadio?.RadioTryPlay() ?? false,
                        "MediaSpotify" => _mediaSpotify?.RadioTryPlay() ?? false,
                        "MediaTV" => _mediaTV?.TVTryPlay() ?? false,
                        _ => false
                    };
                });

                if (!isHandled && tryRadioStartAnyway)
                {
                    isHandled = _mediaRadio?.RadioTryPlay() ?? false;
                }
            }
            catch (Exception ex)
            {
                LogError("MediaTryPlay", ex);
            }
            return isHandled;
        }

        public bool SwitchRequest(bool reverse = false)
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return false;

            bool isHandled = false;
            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed) return;

                    string visibleFragment = GetVisibleFragment();
                    isHandled = visibleFragment switch
                    {
                        "MediaRadio" => reverse 
                            ? _mediaRadio?.SkipPrevious(true) ?? false 
                            : _mediaRadio?.SkipNext(true) ?? false,
                        "MediaSpotify" => reverse 
                            ? _mediaSpotify?.SkipPrevious(true) ?? false 
                            : _mediaSpotify?.SkipNext(true) ?? false,
                        "MediaTV" => reverse 
                            ? _mediaTV?.SkipPrevious(true) ?? false 
                            : _mediaTV?.SkipNext(true) ?? false,
                        "MediaPhoto" => reverse 
                            ? _mediaPhotos?.SkipPrevious() ?? false 
                            : _mediaPhotos?.SkipNext() ?? false,
                        _ => false
                    };
                });
            }
            catch (Exception ex)
            {
                LogError("SwitchRequest", ex);
            }
            return isHandled;
        }

        public bool SkipNext()
        {
            if (_isDisposed) return false;

            try
            {
                bool isHandled = SpotifyPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing && (_mediaSpotify?.SkipNext(false) ?? false);
                if (!isHandled) isHandled = _mediaRadio?.SkipNext() ?? false;
                if (!isHandled) isHandled = _mediaTV?.SkipNext() ?? false;
                if (!isHandled && _mediaPhotosVisible) isHandled = _mediaPhotos?.SkipNext() ?? false;
                return isHandled;
            }
            catch (Exception ex)
            {
                LogError("SkipNext", ex);
                return false;
            }
        }

        public bool SkipPrevious()
        {
            if (_isDisposed) return false;

            try
            {
                bool isHandled = SpotifyPlayer.PlayerCurrentStatus == MediaPlayerStatus.playing && (_mediaSpotify?.SkipPrevious(false) ?? false);
                if (!isHandled) isHandled = _mediaRadio?.SkipPrevious() ?? false;
                if (!isHandled) isHandled = _mediaTV?.SkipPrevious() ?? false;
                if (!isHandled && _mediaPhotosVisible) isHandled = _mediaPhotos?.SkipPrevious() ?? false;
                return isHandled;
            }
            catch (Exception ex)
            {
                LogError("SkipPrevious", ex);
                return false;
            }
        }

        public bool MediaSwitchFullscreen()
        {
            if (_isDisposed) return false;

            try
            {
                return _mediaTV?.MediaSwitchFullscreen() ?? false;
            }
            catch (Exception ex)
            {
                LogError("MediaSwitchFullscreen", ex);
                return false;
            }
        }

        private void VideoRequestFullScreen(object? sender, VideoFullScreenRequestData args)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutMediaNavigation);
                if (tabLayout is null) return;

                if (args.FullScreen)
                {
                    tabLayout.Visibility = ViewStates.Gone;
                }
                else if (_viewShowTabs && 
                         AppLayout.ApplicationApperence != AppLayout.AppApperenceValues.collage)
                {
                    tabLayout.Visibility = ViewStates.Visible;
                }

                _isFullScreen = args.FullScreen;
                VideoFullScreenRequest?.Invoke(this, args);
            }
            catch (Exception ex)
            {
                LogError("VideoRequestFullScreen", ex);
            }
        }

        public void StopFullScreen()
        {
            if (!_isFullScreen || _isDisposed) return;

            try
            {
                // SwitchFullScreen(true) calls ConfigureNormalMode which already fires
                // VideoFullScreenRequest(false, rotateToLandscape) with the correct value.
                // A second manual Invoke with rotateToLandscape=false would trigger
                // ShouldRestartApp() in HandleOrientationRestore and cause a full app reload.
                _mediaTV?.SwitchFullScreen(true);
                _isFullScreen = false;
            }
            catch (Exception ex)
            {
                LogError("StopFullScreen", ex);
            }
        }

        public void TimerSwitchTick()
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) return;

            try
            {
                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed) return;

                    string visibleFragment = GetVisibleFragment();
                    switch (visibleFragment)
                    {
                        case "MediaRadio": _mediaRadio?.TimerSwitchTick(); break;
                        case "MediaSpotify": _mediaSpotify?.TimerSwitchTick(); break;
                        case "MediaTV": _mediaTV?.TimerSwitchTick(); break;
                        case "MediaPhoto": _mediaPhotos?.TimerSwitchTick(); break;
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("TimerSwitchTick", ex);
            }
        }

        private void DisableViewPagerEvent(object? sender, double forSeconds)
        {
            if (_view is null || _isDisposed) return;

            try
            {
                DisableViewPager?.Invoke(this, forSeconds);

                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerMedia);
                if (viewPager is null) return;

                bool enable = forSeconds == 0;
                viewPager.UserInputEnabled = enable;

                if (forSeconds > 0 && Looper.MainLooper is not null)
                {
                    new Handler(Looper.MainLooper).PostDelayed(() =>
                    {
                        if (!_isDisposed && _view is not null)
                        {
                            var vp = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerMedia);
                            if (vp is not null)
                            {
                                vp.UserInputEnabled = true;
                            }
                        }
                    }, (int)(forSeconds * 1000));
                }
            }
            catch (Exception ex)
            {
                LogError("DisableViewPagerEvent", ex);
            }
        }

        private void LogError(string methodName, Exception ex)
        {
        }
    }
}
