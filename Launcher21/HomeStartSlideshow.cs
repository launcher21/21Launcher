using Android.Animation;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.ViewPager2.Widget;
using Launcher21.Models.Notes;
using System.Drawing;

namespace Launcher21
{
    public class HomeStartSlideshow : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<string>? AppStart;
        public event EventHandler<int>? JumpToWeather;
        public event EventHandler<string>? JumpToAppsWithNotifications;
        
        public bool ClockShowAllowed { get; set; }
        public bool AppsShowAllowed { get; set; } = true;

        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private SimpleStorage? _settings;

        private View? _view;
        private ViewPagerPageChangeCallBack? _pageChangeCallback;
        private Size _viewSize;
        private bool _viewIsDrawn;

        private HomeStartClock? _clock;
        private ApplicationApps? _apps;
        private InfoNews? _infoNews;
        private MediaPhotos? _mediaPhotos;
        private InfoNotes? _notes;

        private int _slideshowItems;
        private int _slideshowCurrentItem = -1;
        private int _slideshowClockItem = -1;
        private int _slideshowNewsItem = -1;
        private int _slideshowPhotosItem = -1;
        private int _slideshowNotesItem = -1;

        private bool _visibleToUser;
        private bool _notesHadItemsAtLastInit;
        private bool _notesHadPinnedAtLastInit;
        private Handler? _mainHandler;  // cached - avoids a new JNI wrapper per PostDelayed call

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public HomeStartSlideshow() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.none; }

        /// <summary>Frame style of the page module hosting this slideshow; determines the extra frame around the pages.</summary>
        public AppLayout.AppModuleFrameStyle ParentFrameStyle { get; set; } = AppLayout.AppModuleFrameStyle.each;

        public HomeStartSlideshow(ModuleParentPageInfo parentPage, AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.none)
        {
            _parentPage = parentPage;
            _viewFrameStyle = frameStyle;
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);

            // _visibleToUser is kept: the host may set it before the fragment is created
            _viewIsDrawn = false;
            _slideshowItems = 0;
            _slideshowCurrentItem = -1;
            _slideshowClockItem = -1;
            _slideshowNewsItem = -1;
            _slideshowPhotosItem = -1;
            _slideshowNotesItem = -1;
        }

        public override void OnDestroy()
        {
            try
            {
                
                // ? KRITISCH: ViewTreeObserver cleanup
                try
                {
                    if (_view?.ViewTreeObserver is not null)
                    {
                        _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                
                // ? KRITISCH: Event Subscriptions aufräumen
                UnsubscribeEvents();
                DataPoolStickyNotes.NotesChanged -= OnNotesChanged;

                // Cleanup child fragments
                _clock = null;
                _apps = null;
                _infoNews = null;
                _mediaPhotos = null;
                _notes = null;

                base.OnDestroy();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public override void OnDestroyView()
        {
            try { UnsubscribeViewTreeObserver(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // The pager fragments are registered in the Activity's FragmentManager and are
            // re-created on every OnCreateView - remove them to avoid orphaned fragments.
            try
            {
                var viewPager = _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeSlideshow);
                if (_pageChangeCallback is not null)
                {
                    viewPager?.UnregisterOnPageChangeCallback(_pageChangeCallback);
                    _pageChangeCallback.PageSelected -= ViewPagerPageSelected;
                    _pageChangeCallback = null;
                }
                if (viewPager?.Adapter is ViewPagerPageAdapter oldAdapter)
                {
                    UnsubscribeEvents();
                    oldAdapter.RemoveAllFragments(executePending: false);
                    viewPager.Adapter = null;
                    oldAdapter.Dispose();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            _view = null;
            base.OnDestroyView();
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            _view = inflater.Inflate(Resource.Layout.HomeStartSlideshow, null);

            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            if (Looper.MainLooper is { } looper)
                _mainHandler = new Handler(looper);

            DataPoolStickyNotes.NotesChanged -= OnNotesChanged;
            DataPoolStickyNotes.NotesChanged += OnNotesChanged;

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

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null || _view.Handle == IntPtr.Zero) return;

            if (!_viewIsDrawn)
            {
                _viewIsDrawn = true;
                _viewSize = new Size(_view.Width, _view.Height);
                SetLayout();
                InitData();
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

        private void Init()
        {
            _settings = new SimpleStorage($"SettingsHome{_parentPage.ModuleID}");
        }

        private void InitData()
        {
            if (Activity is null || _view is null) return;
            Activity.RunOnUiThread(InitSlideshow);
        }

        private void SetLayout()
        {
            if (_view is null) return;

            var moduleLayout = new ModuleLayout();
            var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);
            
            var mainLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutHomeStartSlideshowMain);
            if (mainLayout is not null)
            {
                moduleLayout.SetModuleLayout(mainLayout, _viewFrameStyle, viewInnerMargin);
            }

            // The hosting container already carries the module frame, so the pages' FABs move outwards by that frame.
            AppLayout.SetFabOuterInsetRight(_view, ParentFrameStyle == AppLayout.AppModuleFrameStyle.none ? 0 : viewInnerMargin.Right);
        }

        private void ViewPagerPageSelected(object? sender, int position)
        {
            SetVisibleToUserForChilds(_visibleToUser ? GetVisibleFragment() : string.Empty);
        }

        private void SetVisibleToUserForChilds(string visibleFragment)
        {
            var isClock = visibleFragment == "TimeClock";
            var isApps = visibleFragment == "TimeApps";
            var isNews = visibleFragment == "TimeNews";
            var isPhotos = visibleFragment == "TimePhotos";
            var isNotes = visibleFragment == "TimeNotes";

            _clock?.SetVisibleToUser(isClock);
            _apps?.SetVisibleToUser(isApps);
            _infoNews?.SetVisibleToUser(isNews);
            _mediaPhotos?.SetVisibleToUser(isPhotos);
            _notes?.SetVisibleToUser(isNotes);
        }

        public string GetVisibleFragment()
        {
            if (_view is null || !_visibleToUser) return string.Empty;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeSlideshow);
            var adapter = viewPager?.Adapter as ViewPagerPageAdapter;
            
            if (adapter is null) return string.Empty;
            int idx = viewPager!.CurrentItem;
            return idx >= 0 && idx < adapter.AdapterFragments.Count
                ? adapter.AdapterFragments[idx].Name
                : string.Empty;
        }

        public bool IsClockVisible() 
            => GetVisibleFragment() == "TimeClock";

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null) return;

            SetLayout();
            _clock?.Redraw(settingsChange);
            _apps?.Redraw(settingsChange);
            _infoNews?.Redraw(settingsChange);
            _mediaPhotos?.Redraw(settingsChange);
        }

        public async Task Reload()
        {
            try
            {
                
                // ? FIX: Run reloads in PARALLEL (not sequential) with 3-second timeout
                var tasks = new List<Task>();
                
                if (_clock is not null)
                {
                    tasks.Add(Task.Run(async () =>
                    {
                        try 
                        { 
                            await _clock.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                }
                
                if (_apps is not null)
                {
                    tasks.Add(Task.Run(() =>
                    {
                        try 
                        { 
                            _apps.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                }
                
                if (_infoNews is not null)
                {
                    tasks.Add(Task.Run(() =>
                    {
                        try 
                        { 
                            _infoNews.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                }
                
                if (_mediaPhotos is not null)
                {
                    tasks.Add(Task.Run(() =>
                    {
                        try 
                        { 
                            _mediaPhotos.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                }

                if (_notes is not null)
                {
                    tasks.Add(Task.Run(() =>
                    {
                        try
                        {
                            _notes.Reload();
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    }));
                }

                // ? Wait for ALL tasks in PARALLEL with 3-second timeout
                if (tasks.Count > 0)
                {
                    var timeoutTask = Task.Delay(3000);
                    var completedTask = await Task.WhenAny(Task.WhenAll(tasks), timeoutTask);
                    
                    if (completedTask == timeoutTask)
                    {
                    }
                    else
                    {
                    }
                }
                
                SwitchToFirstModule();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void SwitchToFirstModule()
        {
            if (_view is null) return;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeSlideshow);
            if (viewPager?.CurrentItem > 0)
            {
                viewPager.SetCurrentItem(0, true);
            }
        }

        public void SetVisibleToUser(bool visible)
        {
            _visibleToUser = visible;
            if (Activity is null || _view is null) return;

            Activity.RunOnUiThread(() => 
                SetVisibleToUserForChilds(_visibleToUser ? GetVisibleFragment() : string.Empty));
        }

        public bool BackButtonHandle() => false;

        private void InitSlideshow()
        {
            if (Activity is null || _view is null || _settings is null) return;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeSlideshow);
            if (viewPager is null) return;

            // ? FIX: Alte Fragments ordentlich aufräumen BEVOR neue erstellt werden
            try
            {
                if (_pageChangeCallback is not null)
                {
                    viewPager.UnregisterOnPageChangeCallback(_pageChangeCallback);
                    _pageChangeCallback.PageSelected -= ViewPagerPageSelected;
                    _pageChangeCallback.Dispose();
                    _pageChangeCallback = null;
                }

                if (viewPager.Adapter is ViewPagerPageAdapter oldAdapter)
                {

                    // Unsubscribe events von alten Fragments
                    UnsubscribeEvents();

                    // Clear adapter und nullify references
                    oldAdapter.RemoveAllFragments();
                    viewPager.Adapter = null;
                    oldAdapter.Dispose();
                    
                    // Cleanup old fragment references
                    _clock = null;
                    _apps = null;
                    _infoNews = null;
                    _mediaPhotos = null;
                    _notes = null;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            viewPager.OffscreenPageLimit = Helpers.DevicePerformance.RecommendedOffscreenPageLimit;
            viewPager.NestedScrollingEnabled = false;

            var adapter = new ViewPagerPageAdapter(this);
            _slideshowItems = 0;

            InitClockModule(adapter);
            InitAppsModule(adapter);
            InitNewsModule(adapter);
            InitPhotosModule(adapter);
            InitNotesModule(adapter);

            viewPager.Adapter = adapter;

            _pageChangeCallback = new ViewPagerPageChangeCallBack(_slideshowItems);
            _pageChangeCallback.PageSelected += ViewPagerPageSelected;
            viewPager.RegisterOnPageChangeCallback(_pageChangeCallback);
            
            // ? FIX: Nach Adapter-Setup - setze Child-Fragment-Sichtbarkeit korrekt
            // Wichtig: Dies MUSS nach viewPager.Adapter = adapter passieren!
            if (_visibleToUser && Activity is not null)
            {
                // Verzögert aufrufen, damit ViewPager Zeit hat sich zu initialisieren
                Activity.RunOnUiThread(() =>
                {
                    try
                    {
                        SetVisibleToUserForChilds(GetVisibleFragment());
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }

        private void InitClockModule(ViewPagerPageAdapter adapter)
        {
            if (!ClockShowAllowed || _settings?.Get("HomeDisplayTime", true) != true) return;

            _clock = new HomeStartClock(_parentPage) { mySettings = _settings };
            adapter.AddFragment(_clock, "TimeClock");
            
            _clock.JumpToWeather -= OnJumpToWeather;
            _clock.JumpToWeather += OnJumpToWeather;
            _clock.JumpToAppsWithNotifications -= OnJumpToAppsWithNotifications;
            _clock.JumpToAppsWithNotifications += OnJumpToAppsWithNotifications;

            _slideshowClockItem = _slideshowItems++;
        }

        private void InitAppsModule(ViewPagerPageAdapter adapter)
        {
            if (!AppsShowAllowed || _settings?.Get("HomeDisplayApps", true) != true) return;

            _apps = new ApplicationApps(_parentPage, true, false, false, AppLayout.AppModuleFrameStyle.none)
            {
                MySettings = _settings
            };
            adapter.AddFragment(_apps, "TimeApps");
            
            _apps.AppStart -= OnAppStart;
            _apps.AppStart += OnAppStart;

            _slideshowItems++;
        }

        private void InitNewsModule(ViewPagerPageAdapter adapter)
        {
            if (_settings?.Get("HomeDisplayNews", true) != true) return;

            var newsCategories = new List<string>();
            AddNewsCategoryIfEnabled(newsCategories, "HomeNewsTop", "topnews", true);
            AddNewsCategoryIfEnabled(newsCategories, "HomeNewsSport", "sport", false);
            AddNewsCategoryIfEnabled(newsCategories, "HomeNewsPolitics", "politics", false);
            AddNewsCategoryIfEnabled(newsCategories, "HomeNewsEconomy", "economy", false);
            AddNewsCategoryIfEnabled(newsCategories, "HomeNewsTechnology", "technology", false);
            AddNewsCategoryIfEnabled(newsCategories, "HomeNewsPanorama", "panorama", false);
            AddNewsCategoryIfEnabled(newsCategories, "HomeNewsCulture", "culture", false);

            _infoNews = new InfoNews(_parentPage, newsCategories, AppLayout.AppModuleFrameStyle.none, true, true);
            adapter.AddFragment(_infoNews, "TimeNews");

            _slideshowNewsItem = _slideshowItems++;
        }

        private void AddNewsCategoryIfEnabled(List<string> categories, string settingKey, string categoryName, bool defaultValue)
        {
            if (_settings?.Get(settingKey, defaultValue) == true)
            {
                categories.Add(categoryName);
            }
        }

        private void InitPhotosModule(ViewPagerPageAdapter adapter)
        {
            if (_settings?.Get("HomeDisplayPhotos", true) != true) return;

            var onlyFavorites = _settings.Get("MediaPhotoOnlyFavorites", false);
            _mediaPhotos = new MediaPhotos(_parentPage, onlyFavorites, true, AppLayout.AppModuleFrameStyle.none, true, true)
            {
                MySettings = _settings
            };
            adapter.AddFragment(_mediaPhotos, "TimePhotos");

            _slideshowPhotosItem = _slideshowItems++;
        }

        private void InitNotesModule(ViewPagerPageAdapter adapter)
        {
            bool hasItems = Models.Notes.DataPoolStickyNotes.GetVisibleNotes().Count > 0;
            bool hasPinned = Models.Notes.DataPoolStickyNotes.HasPinnedVisibleNote();
            _notesHadItemsAtLastInit = hasItems;
            _notesHadPinnedAtLastInit = hasPinned;

            // Pinned notes are always shown, even if the notes module is disabled for the slideshow.
            if (_settings?.Get("HomeDisplayNotes", true) != true && !hasPinned) return;
            if (!hasItems) return;

            bool forceSingle = _settings?.Get("HomeNotesForceSingle", false) == true;
            _notes = new InfoNotes(_parentPage, AppLayout.AppModuleFrameStyle.none, forceSingle);
            adapter.AddFragment(_notes, "TimeNotes");

            _slideshowNotesItem = _slideshowItems++;
        }

        private void OnNotesChanged(object? sender, EventArgs e)
        {
            if (Activity is null || _view is null || _settings is null) return;

            bool hasItems = Models.Notes.DataPoolStickyNotes.GetVisibleNotes().Count > 0;
            bool hasPinned = Models.Notes.DataPoolStickyNotes.HasPinnedVisibleNote();
            bool notesEnabled = _settings.Get("HomeDisplayNotes", true);
            bool pinChangesPresence = !notesEnabled && hasPinned != _notesHadPinnedAtLastInit;
            if (hasItems == _notesHadItemsAtLastInit && !pinChangesPresence && (_notes is not null || !hasPinned))
            {
                // Notes module presence does not change; it refreshes its own content.
                _notesHadPinnedAtLastInit = hasPinned;
                // A note was pinned while the notes module is present: show it right away.
                if (hasPinned) Activity.RunOnUiThread(ShowPinnedNotes);
                return;
            }

            // The notes module needs to be added to or removed from the slideshow: rebuild it.
            Activity.RunOnUiThread(InitSlideshow);
        }

        private void UnsubscribeViewTreeObserver()
        {
            if (_view is null || _view.Handle == IntPtr.Zero) return;
            try
            {
                if (_view.ViewTreeObserver is not null)
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // ? FIX: UnsubscribeEvents Methode korrigiert - nur für existierende Fragments
        private void UnsubscribeEvents()
        {
            try
            {
                if (_clock is not null)
                {
                    _clock.JumpToWeather -= OnJumpToWeather;
                    _clock.JumpToAppsWithNotifications -= OnJumpToAppsWithNotifications;
                }
                
                if (_apps is not null)
                {
                    _apps.AppStart -= OnAppStart;
                }
                
                // Note: InfoNews and MediaPhotos have no events to unsubscribe
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnJumpToWeather(object? sender, int itemId) 
            => JumpToWeather?.Invoke(this, itemId);

        private void OnJumpToAppsWithNotifications(object? sender, string noteCategory) 
            => JumpToAppsWithNotifications?.Invoke(this, noteCategory);

        private void OnAppStart(object? sender, string appInfo) 
            => AppStart?.Invoke(this, appInfo);

        public void AppsCheckNotifications()
        {
            _apps?.AppsCheckNotifications(true);
        }

        private bool SwitchSlideshow(bool reverse = false)
        {
            if (_slideshowClockItem < 0 && _slideshowNewsItem < 0 && _slideshowPhotosItem < 0 && _slideshowNotesItem < 0)
                return false;

            if (Activity is null || _view is null) return false;

            Activity.RunOnUiThread(() => ExecuteSlideshowSwitch(reverse));
            return true;
        }

        private void ExecuteSlideshowSwitch(bool reverse)
        {
            var viewPager = _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeSlideshow);
            if (viewPager is null) return;

            if (_notes is null)
            {
                if (_clock is not null && _infoNews is not null && _mediaPhotos is not null)
                {
                    SwitchWithAllModules(viewPager, reverse);
                }
                else if (_infoNews is not null && _mediaPhotos is not null)
                {
                    SwitchWithNewsAndPhotos(viewPager, reverse);
                }
                else if (_infoNews is not null)
                {
                    SwitchToNews(viewPager, reverse);
                }
                else if (_mediaPhotos is not null)
                {
                    SwitchToPhotos(viewPager, reverse);
                }
                return;
            }

            // Notes module present: build a weighted candidate list and pick randomly,
            // reusing the existing per-module tick behavior.
            var candidates = new List<(int item, Action<bool> tick, int tickDelay)>();
            if (_mediaPhotos is not null) candidates.Add((_slideshowPhotosItem, r => _mediaPhotos.SwitchTick(r), 500));
            if (_infoNews is not null) candidates.Add((_slideshowNewsItem, r => _infoNews.SwitchTick(r), 500));
            if (_clock is not null) candidates.Add((_slideshowClockItem, r => _clock.SwitchRequest(r), 250));
            candidates.Add((_slideshowNotesItem, r => _notes.SwitchTick(r), 500));

            if (candidates.Count == 0) return;

            var random = new Random();
            var (item, tick, tickDelay) = candidates[random.Next(candidates.Count)];

            AnimateSwitchTo(viewPager, 500, () =>
            {
                _slideshowCurrentItem = item;
                viewPager.SetCurrentItem(item, true);
                _mainHandler?.PostDelayed(() => tick(reverse), tickDelay);
            }, 1500);
        }

        private void SwitchWithAllModules(ViewPager2 viewPager, bool reverse)
        {
            var random = new Random();
            var num = random.Next(1, 5);
            var animDuration = _slideshowCurrentItem == _slideshowClockItem && num > 2 ? 0 : 500;

            AnimateSwitchTo(viewPager, animDuration, () =>
            {
                if (num == 1)
                {
                    _slideshowCurrentItem = _slideshowPhotosItem;
                    viewPager.SetCurrentItem(_slideshowPhotosItem, true);
                    _mainHandler?.PostDelayed(() => _mediaPhotos?.SwitchTick(reverse), 500);
                }
                else if (num == 2)
                {
                    _slideshowCurrentItem = _slideshowNewsItem;
                    viewPager.SetCurrentItem(_slideshowNewsItem, true);
                    _mainHandler?.PostDelayed(() => _infoNews?.SwitchTick(reverse), 500);
                }
                else
                {
                    _slideshowCurrentItem = _slideshowClockItem;
                    viewPager.SetCurrentItem(_slideshowClockItem, true);
                    _mainHandler?.PostDelayed(() => _clock?.SwitchRequest(reverse), 250);
                }
            }, animDuration * 3);
        }

        private void SwitchWithNewsAndPhotos(ViewPager2 viewPager, bool reverse)
        {
            var random = new Random();
            var num = random.Next(1, 3);

            AnimateSwitchTo(viewPager, 500, () =>
            {
                if (num == 1)
                {
                    _slideshowCurrentItem = _slideshowPhotosItem;
                    viewPager.SetCurrentItem(_slideshowPhotosItem, true);
                    _mainHandler?.PostDelayed(() => _mediaPhotos?.SwitchTick(reverse), 500);
                }
                else
                {
                    _slideshowCurrentItem = _slideshowNewsItem;
                    viewPager.SetCurrentItem(_slideshowNewsItem, true);
                    _mainHandler?.PostDelayed(() => _infoNews?.SwitchTick(reverse), 500);
                }
            }, 1500);
        }

        private void SwitchToNews(ViewPager2 viewPager, bool reverse)
        {
            AnimateSwitchTo(viewPager, 500, () =>
            {
                _slideshowCurrentItem = _slideshowNewsItem;
                viewPager.SetCurrentItem(_slideshowNewsItem, true);
                _mainHandler?.PostDelayed(() => _infoNews?.SwitchTick(reverse), 500);
            }, 1500);
        }

        private void SwitchToPhotos(ViewPager2 viewPager, bool reverse)
        {
            AnimateSwitchTo(viewPager, 500, () =>
            {
                _slideshowCurrentItem = _slideshowPhotosItem;
                viewPager.SetCurrentItem(_slideshowPhotosItem, true);
                _mainHandler?.PostDelayed(() => _mediaPhotos?.SwitchTick(reverse), 500);
            }, 1500);
        }

        private static void AnimateSwitchTo(ViewPager2 viewPager, int fadeOutDuration, Action onFadeOutComplete, int fadeInDuration)
        {
            var fadeOut = ObjectAnimator.OfFloat(viewPager, "alpha", 0f)!;
            fadeOut.SetDuration(fadeOutDuration);
            fadeOut.StartDelay = 0;

            fadeOut.AnimationEnd += (s, e) =>
            {
                fadeOut.Dispose();

                onFadeOutComplete();

                var fadeIn = ObjectAnimator.OfFloat(viewPager, "alpha", 1f)!;
                fadeIn.SetDuration(fadeInDuration);
                fadeIn.StartDelay = 500;
                fadeIn.AnimationEnd += (s2, e2) => fadeIn.Dispose();
                fadeIn.Start();
            };

            fadeOut.Start();
        }

        public bool SwitchRequest(bool reverse = false)
        {
            if (Activity is null || _view is null || !_visibleToUser) return false;
            
            var result = false;
            Activity.RunOnUiThread(() => result = SwitchSlideshow(reverse));
            return result;
        }

        public void TimerSwitchTick()
        {
            if (Activity is null || _view is null || !_visibleToUser) return;
            Activity.RunOnUiThread(() =>
            {
                if (_notes is not null && Models.Notes.DataPoolStickyNotes.HasPinnedVisibleNote())
                {
                    ShowPinnedNotes();
                    return;
                }
                SwitchSlideshow();
            });
        }

        /// <summary>
        /// Keeps the slideshow on the notes page (pinned notes are sorted first) instead of switching.
        /// </summary>
        private void ShowPinnedNotes()
        {
            if (_notes is null || _slideshowNotesItem < 0) return;
            var viewPager = _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerTimeSlideshow);
            if (viewPager is null) return;

            if (_slideshowCurrentItem == _slideshowNotesItem && viewPager.CurrentItem == _slideshowNotesItem)
            {
                _notes.ScrollToTop();
                return;
            }

            AnimateSwitchTo(viewPager, 500, () =>
            {
                _slideshowCurrentItem = _slideshowNotesItem;
                viewPager.SetCurrentItem(_slideshowNotesItem, true);
                _mainHandler?.PostDelayed(() => _notes?.ScrollToTop(), 500);
            }, 1500);
        }
    }
}
