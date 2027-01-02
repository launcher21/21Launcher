using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.RecyclerView.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Snackbar;
using Google.Android.Material.Tabs;
using System.Drawing;

namespace Launcher21
{
    public class Info : AndroidX.Fragment.App.Fragment
    {
        public event EventHandler<double>? DisableViewPager;
        public int WeatherTab { get; private set; } = -1;
        public int CalendarTab { get; private set; } = -1;

        private ModuleParentPageInfo _parentPage = null!;
        private SimpleStorage _settings = null!;

        private const string ArgPageId = "page_id";
        private const string ArgModuleId = "module_id";
        private const string ArgPageStyle = "page_style";
        private const string ArgPageModuleNum = "page_module_num";

        // Parameterless constructor required by Android Fragment system for state restoration
        public Info() { }

        public static Info NewInstance(ModuleParentPageInfo parentPage)
        {
            ArgumentNullException.ThrowIfNull(parentPage);
            var fragment = new Info();
            var args = new Bundle();
            args.PutInt(ArgPageId, parentPage.PageID);
            args.PutInt(ArgModuleId, parentPage.ModuleID);
            args.PutInt(ArgPageStyle, parentPage.PageStyle);
            args.PutInt(ArgPageModuleNum, parentPage.PageModuleNum);
            fragment.Arguments = args;
            return fragment;
        }

        private View? _view;
        private Size _viewSize;
        private bool _viewIsDrawn;
        private bool _showTabs = true;

        private InfoWeather? _infoWeather;
        private InfoNews? _infoNews;
        private InfoCalendar? _infoCalendar;
        private InfoNotes? _infoNotes;
        private TabLayoutMediator? _tabLayoutMediator;
        private ViewPagerPageChangeCallBack? _pageChangeCallback;

        private bool _visibleToUser;
        private bool _tabRecalled;

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);

            var pageId = Arguments?.GetInt(ArgPageId) ?? 0;
            var moduleId = Arguments?.GetInt(ArgModuleId) ?? 0;
            var pageStyle = Arguments?.GetInt(ArgPageStyle) ?? 1;
            var pageModuleNum = Arguments?.GetInt(ArgPageModuleNum) ?? 1;
            _parentPage = new ModuleParentPageInfo(pageId, moduleId, pageStyle, pageModuleNum);
            _settings = new SimpleStorage($"SettingsInfo{_parentPage.ModuleID}");
            _settings.Delete("LastSelectedTab");

            _viewIsDrawn = false;
            _visibleToUser = false;
            _showTabs = true;
            _tabRecalled = false;
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            _view = inflater.Inflate(Resource.Layout.Info, null);

            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            // Init is deferred to ViewTreeObserver_GlobalLayout when the view is laid out
            return _view;
        }

        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);

            if (!AppLayout.VideoShowingFullScreen)
            {
                _viewSize = new Size(0, 0); // Force reload
            }
        }

        // ? FIX: Add OnDestroyView to clean up ViewTreeObserver listener
        public override void OnDestroyView()
        {
            try
            {
                // Remove ViewTreeObserver listener to prevent accumulation
                if (_view?.ViewTreeObserver is not null)
                {
                    _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                }
                
                // Unsubscribe from child fragment events
                if (_infoWeather is not null)
                {
                    _infoWeather.SwitchEndReached -= ChildSwitchEndReached;
                }
                
                if (_infoNews is not null)
                {
                    _infoNews.SwitchEndReached -= ChildSwitchEndReached;
                }
                
                if (_infoCalendar is not null)
                {
                    // No events to unsubscribe currently
                }
                
                var tabLayout = _view?.FindViewById<TabLayout>(Resource.Id.tablayoutInfoNavigation);
                if (tabLayout is not null)
                {
                    tabLayout.TabSelected -= TabSelected;
                }

                _tabLayoutMediator?.Detach();
                _tabLayoutMediator = null;
                if (_pageChangeCallback is not null)
                {
                    _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo)?.UnregisterOnPageChangeCallback(_pageChangeCallback);
                    _pageChangeCallback.PageSelected -= ViewPagerPageSelected;
                    _pageChangeCallback = null;
                }

                _infoWeather = null;
                _infoNews = null;
                _infoCalendar = null;
                _infoNotes = null;
                _view = null;
                _viewIsDrawn = false;
                _tabRecalled = false;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            base.OnDestroyView();
        }

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null) return;

            var newSize = new Size(_view.Width, _view.Height);

            if (!_viewIsDrawn)
            {
                _viewIsDrawn = true;
                _viewSize = newSize;
                SetLayout();
                Init();
            }
            else if (!AppLayout.VideoShowingFullScreen && (_viewSize.Width != newSize.Width || _viewSize.Height != newSize.Height))
            {
                _viewSize = newSize;
                SetLayout();
            }
        }

        private void SetLayout()
        {
            if (_view is null) return;

            var mainLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutMainInfo);
            if (mainLayout is not null)
            {
                AppLayout.AppLayoutApply(mainLayout);
            }
        }

        private void InitTabPosition()
        {
            if (!_visibleToUser || !_showTabs || _view is null) return;

            var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutInfoNavigation);
            if (tabLayout is null || _tabRecalled) return;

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

        private void Init()
        {
            try
            {
                if (_view is null || Activity is null) return;

                var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo);
                if (viewPager is null) return;

                viewPager.OffscreenPageLimit = Helpers.DevicePerformance.RecommendedOffscreenPageLimit;
                viewPager.NestedScrollingEnabled = false;

                // ViewPager2 hosts its pages inside its own internal RecyclerView, which clips
                // children/padding by default. That clipping cuts off shadows (e.g. the notes FAB
                // drop shadow) even though the ViewPager2/host layouts themselves have
                // clipChildren="false". Disable clipping on that internal RecyclerView as well.
                if (viewPager.GetChildAt(0) is RecyclerView viewPagerRecyclerView)
                {
                    viewPagerRecyclerView.SetClipChildren(false);
                    viewPagerRecyclerView.SetClipToPadding(false);
                }

                ReleasePagerResources(viewPager);

                if (viewPager.GetChildAt(0) is RecyclerView pagerRecycler)
                    pagerRecycler.GetRecycledViewPool().Clear();

                var adapter = new ViewPagerPageAdapter(this);
                var tabItems = new List<TabLayoutItem>();

                var functionsOrder = _settings.Get("FunctionsOrder", "1,2,3,4").Split(',').ToList();

                // Migration: ensure the "Notes" module (4) is part of the order for existing configs.
                if (!functionsOrder.Contains("4"))
                    functionsOrder.Add("4");

                foreach (var function in functionsOrder)
                {
                    switch (function)
                    {
                        case "1" when _settings.Get("InfoWeather", true):
                            AddWeatherModule(adapter, tabItems);
                            break;
                        case "2" when _settings.Get("InfoNews", true):
                            AddNewsModule(adapter, tabItems);
                            break;
                        case "3" when _settings.Get("InfoCalendar", true):
                            AddCalendarModule(adapter, tabItems);
                            break;
                        case "4" when _settings.Get("InfoNotes", true):
                            AddNotesModule(adapter, tabItems);
                            break;
                    }
                }

                viewPager.Adapter = adapter;
                Helpers.ViewPagerTouchGuard.Attach(viewPager);
                _view.RequestLayout();

                ConfigureTabLayout(viewPager, tabItems);
                RegisterPageChangeCallback(viewPager, tabItems.Count);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void AddWeatherModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _infoWeather = new InfoWeather(_parentPage);
            _infoWeather.SwitchEndReached -= ChildSwitchEndReached;
            _infoWeather.SwitchEndReached += ChildSwitchEndReached;

            adapter.AddFragment(_infoWeather, "InfoWeather");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Weather) ?? "Weather", "InfoWeather"));
            WeatherTab = tabItems.Count - 1;
        }

        private void AddNewsModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _infoNews = new InfoNews(_parentPage);
            _infoNews.DisableViewPager -= DisableViewPagerEvent;
            _infoNews.DisableViewPager += DisableViewPagerEvent;
            _infoNews.SwitchEndReached -= ChildSwitchEndReached;
            _infoNews.SwitchEndReached += ChildSwitchEndReached;

            adapter.AddFragment(_infoNews, "InfoNews");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.News) ?? "News", "InfoNews"));
        }

        private void AddCalendarModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _infoCalendar = new InfoCalendar(_parentPage);
            adapter.AddFragment(_infoCalendar, "InfoCalendar");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.Calendar) ?? "Calendar", "InfoCalendar"));
            CalendarTab = tabItems.Count - 1;
        }

        private void AddNotesModule(ViewPagerPageAdapter adapter, List<TabLayoutItem> tabItems)
        {
            _infoNotes = new InfoNotes(_parentPage);
            adapter.AddFragment(_infoNotes, "InfoNotes");
            tabItems.Add(new TabLayoutItem(tabItems.Count, Resources?.GetString(Resource.String.NotesTab) ?? "Notes", "InfoNotes"));
        }

        private void ConfigureTabLayout(ViewPager2 viewPager, List<TabLayoutItem> tabItems)
        {
            if (_view is null) return;

            var tabLayout = _view.FindViewById<TabLayout>(Resource.Id.tablayoutInfoNavigation);
            if (tabLayout is null) return;

            if (TabSettings.ShowTabs(tabItems.Count))
            {
                _showTabs = true;
                _tabLayoutMediator = new TabLayoutMediator(tabLayout, viewPager, true, true,
                    new TabLayoutConfigurationStrategy(tabItems));
                _tabLayoutMediator.Attach();
                tabLayout.Visibility = ViewStates.Visible;

                tabLayout.TabSelected -= TabSelected;
                tabLayout.TabSelected += TabSelected;
            }
            else
            {
                _showTabs = false;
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
                    if (_infoWeather is not null) _infoWeather.SwitchEndReached -= ChildSwitchEndReached;
                    if (_infoNews is not null)
                    {
                        _infoNews.SwitchEndReached -= ChildSwitchEndReached;
                        _infoNews.DisableViewPager -= DisableViewPagerEvent;
                    }
                    existingAdapter.RemoveAllFragments();
                    viewPager.Adapter = null;
                    existingAdapter.Dispose();
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void TabSelected(object? sender, EventArgs args)
        {
            // Reserved for future tab styling
        }

        public void WeatherJumpToDay(int day) => _infoWeather?.SwitchToDay(day);

        public void CalendarJumpToDate(DateTime jumpDate) => _infoCalendar?.JumpToDate(jumpDate);

        private void ChildSwitchEndReached(object? sender, EventArgs args)
        {
            if (_view is null) return;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo);
            if (viewPager?.Adapter is not ViewPagerPageAdapter adapter) return;

            int next = viewPager.CurrentItem == adapter.ItemCount - 1 ? 0 : viewPager.CurrentItem + 1;
            viewPager.SetCurrentItem(next, true);
        }

        private void ViewPagerPageSelected(object? sender, int position)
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

        private void ShowFragmentSnackbar()
        {
            if (_view is null) return;

            string label = GetVisibleFragmentLabel();
            if (string.IsNullOrEmpty(label)) return;

            var coordinatorLayout = _view.FindViewById<CoordinatorLayout>(Resource.Id.coordinatorLayoutInfoSnackbar);
            if (coordinatorLayout is null) return;

            var snackbar = Snackbar.Make(coordinatorLayout, label, Snackbar.LengthIndefinite);
            snackbar.SetDuration(1000);
            snackbar.SetBackgroundTint(AppLayout.AppStyle!.ColorBackground);
            snackbar.SetTextColor(AppLayout.AppStyle!.ColorText);

            snackbar.View.LayoutParameters = new CoordinatorLayout.LayoutParams(
                LinearLayout.LayoutParams.WrapContent,
                LinearLayout.LayoutParams.WrapContent)
            {
                Gravity = (int)(GravityFlags.Top | GravityFlags.CenterHorizontal)
            };

            snackbar.Show();
        }

        private void SetVisibleToUserForChilds(string visibleFragment)
        {
            var (weatherVisible, newsVisible, calendarVisible) = visibleFragment switch
            {
                "InfoWeather" => (true, false, false),
                "InfoNews" => (false, true, false),
                "InfoCalendar" => (false, false, true),
                _ => (false, false, false)
            };

            _infoWeather?.SetVisibleToUser(weatherVisible);
            _infoNews?.SetVisibleToUser(newsVisible);
            _infoCalendar?.SetVisibleToUser(calendarVisible);
            _infoNotes?.SetVisibleToUser(visibleFragment == "InfoNotes");

            CheckPermissionReminder(visibleFragment);
        }

        public void SetVisibleToUser(bool visible)
        {
            if (Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                _visibleToUser = visible;

                if (_visibleToUser)
                {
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

        private void CheckPermissionReminder(string visibleFragment)
        {
            if (visibleFragment == "InfoCalendar")
            {
                PermissionCheck.PermissionReminder.Check(Activity, PermissionCheck.ReminderPermission.Calendar,
                    () => _visibleToUser && GetVisibleFragment() == visibleFragment,
                    () => _infoCalendar?.Redraw(true));
            }
            else if (visibleFragment == "InfoWeather")
            {
                PermissionCheck.PermissionReminder.Check(Activity, PermissionCheck.ReminderPermission.Location,
                    () => _visibleToUser && GetVisibleFragment() == visibleFragment,
                    () =>
                    {
                        DataPoolWeather.Invalidate();
                        _infoWeather?.Reload();
                    });
            }
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null) return;

            SetLayout();

            if (settingsChange)
            {
                Init();
                _tabRecalled = false;
                InitTabPosition();
            }
            else
            {
                _infoWeather?.Redraw(settingsChange);
                _infoNews?.Redraw(settingsChange);
                _infoCalendar?.Redraw(settingsChange);
                _infoNotes?.Redraw(settingsChange);
            }
        }

        public void Reload()
        {
            if (!_visibleToUser) return;
            _infoWeather?.Reload();
            _infoNews?.Reload();
            _infoCalendar?.Reload();
            _infoNotes?.Reload();
        }

        public void SwitchToFirstModule()
        {
            if (_view is null) return;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo);
            if (viewPager is not null && viewPager.CurrentItem > 0)
            {
                viewPager.SetCurrentItem(0, true);
            }
        }

        public void SetVisibleFragment(int fragmentId)
        {
            if (_view is null) return;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo);
            if (viewPager is null || viewPager.CurrentItem == fragmentId) return;

            viewPager.SetCurrentItem(fragmentId, false);
            _settings.Put("LastSelectedTab", fragmentId);

            if (Looper.MainLooper is not null)
            {
                new Handler(Looper.MainLooper).PostDelayed(() => SetVisibleToUser(true), 200);
            }
        }

        public string GetVisibleFragment()
        {
            if (_view is null || !_visibleToUser) return string.Empty;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo);
            if (viewPager?.Adapter is not ViewPagerPageAdapter adapter) return string.Empty;

            int idx = viewPager.CurrentItem;
            return idx >= 0 && idx < adapter.AdapterFragments.Count
                ? adapter.AdapterFragments[idx].Name
                : string.Empty;
        }

        public string GetVisibleFragmentLabel() => GetVisibleFragment() switch
        {
            "InfoWeather" => Resources?.GetString(Resource.String.Weather) ?? "Weather",
            "InfoNews" => Resources?.GetString(Resource.String.News) ?? "News",
            "InfoCalendar" => Resources?.GetString(Resource.String.Calendar) ?? "Calendar",
            "InfoNotes" => Resources?.GetString(Resource.String.NotesTab) ?? "Notes",
            _ => string.Empty
        };

        public bool SwitchModule(bool reverse = false)
        {
            if (Activity is null || _view is null || !_visibleToUser) return false;

            bool isHandled = false;

            Activity.RunOnUiThread(() =>
            {
                var viewPager = _view?.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo);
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

            return isHandled;
        }

        public bool SwitchRequest(bool reverse = false)
        {
            if (Activity is null || _view is null || !_visibleToUser) return false;

            bool result = false;

            Activity.RunOnUiThread(() =>
            {
                result = GetVisibleFragment() switch
                {
                    "InfoWeather" => _infoWeather?.SwitchRequest(reverse) ?? false,
                    "InfoNews" => _infoNews?.SwitchRequest(reverse) ?? false,
                    "InfoCalendar" => _infoCalendar?.SwitchRequest(reverse) ?? false,
                    _ => false
                };
            });

            return result;
        }

        public void TimerSwitchTick()
        {
            if (Activity is null || _view is null || !_visibleToUser) return;

            Activity.RunOnUiThread(() =>
            {
                switch (GetVisibleFragment())
                {
                    case "InfoWeather": _infoWeather?.TimerSwitchTick(); break;
                    case "InfoNews": _infoNews?.TimerSwitchTick(); break;
                    case "InfoCalendar": _infoCalendar?.TimerSwitchTick(); break;
                }
            });
        }

        public bool BackButtonHandle()
        {
            if (_view is null) return false;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo);
            if (viewPager?.Adapter is not ViewPagerPageAdapter adapter) return false;

            int idx = viewPager.CurrentItem;
            if (idx < 0 || idx >= adapter.AdapterFragments.Count) return false;
            bool result = adapter.AdapterFragments[idx].Name switch
            {
                "InfoWeather" => _infoWeather?.BackButtonHandle() ?? false,
                "InfoNews" => _infoNews?.BackButtonHandle() ?? false,
                "InfoCalendar" => _infoCalendar?.BackButtonHandle() ?? false,
                _ => false
            };

            if (!result && viewPager.CurrentItem > 0)
            {
                viewPager.SetCurrentItem(viewPager.CurrentItem - 1, true);
                return true;
            }

            return result;
        }

        private void DisableViewPagerEvent(object? sender, double forSeconds)
        {
            DisableViewPager?.Invoke(this, forSeconds);

            if (_view is null) return;

            var viewPager = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo);
            if (viewPager is null) return;

            bool enable = forSeconds == 0;
            viewPager.UserInputEnabled = enable;

            if (forSeconds > 0 && Looper.MainLooper is not null)
            {
                new Handler(Looper.MainLooper).PostDelayed(() =>
                {
                    if (_view is not null)
                    {
                        var vp = _view.FindViewById<ViewPager2>(Resource.Id.viewpagerInfo);
                        if (vp is not null)
                        {
                            vp.UserInputEnabled = true;
                        }
                    }
                }, (int)(forSeconds * 1000));
            }
        }
    }
}