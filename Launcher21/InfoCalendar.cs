using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.FloatingActionButton;
using Launcher21.Models;
using Launcher21.Models.Calendar;
using System.Drawing;

namespace Launcher21
{
    /// <summary>
    /// Fragment displaying calendar events and monthly calendar view with optional bottom sheet.
    /// </summary>
    public class InfoCalendar : AndroidX.Fragment.App.Fragment
    {
        private const int MonthPastDefault = 3;
        private const int MonthFutureDefault = 12;
        private const int DataRefreshIntervalSeconds = 30;
        
        private readonly ModuleParentPageInfo _parentPage;
        private readonly AppLayout.AppModuleFrameStyle _viewFrameStyle;
        private readonly object _initLock = new();
        
        private SimpleStorage? _settings;
        private View? _view;
        private Size _viewSize;
        private RecyclerView? _eventsRecyclerView;
        private RecyclerView? _monthRecyclerView;
        private CalendarEventAlbumAdapter? _calendarEventAdapter;
        private CalendarMonthAlbumAdapter? _calendarMonthAdapter;
        private ButtomSheetBehaviorCallback? _bottomSheetCallback;
        private ActivityResultCallback? _activityResultCallback;
        private ActivityResultLauncher? _activityResultLauncher;
        
        private DateTime _updateLastTime = DateTime.MinValue;
        private DateTime _updateLastTry = DateTime.MinValue;
        private DateTime _calendarMonthLastDateSelected = DateTime.Now.Date;
        private DateTime _lastTodayDate = DateTime.Now.Date;
        private DateTime _lastVisibleToUserTime = DateTime.MinValue;

        private int _monthPast = MonthPastDefault;
        private int _monthFuture = MonthFutureDefault;

        private bool _viewIsDrawn;
        private bool _hasMonthCalendar;
        private bool _hasEventsCalendar;
        private bool _visibleToUser;
        private bool _isSquare;
        private bool _isInitialized;
        private bool _isLoadingEvents;
        private bool _isLoadingMonth;
        private bool _isMonthInitialized;
        private bool _isDisposed;
        private bool _calendarLaunched;
        private DateTime? _pendingJumpDate;
        private DateTime _pendingJumpDateSet;

        /// <summary>Parameterless constructor required by Android/Mono for Fragment recreation.</summary>
        public InfoCalendar() { _parentPage = new ModuleParentPageInfo(0, 0, 0, 0); _viewFrameStyle = AppLayout.AppModuleFrameStyle.each; }

        public InfoCalendar(ModuleParentPageInfo parentPage, 
            AppLayout.AppModuleFrameStyle frameStyle = AppLayout.AppModuleFrameStyle.each)
        {
            _parentPage = parentPage ?? throw new ArgumentNullException(nameof(parentPage));
            _viewFrameStyle = frameStyle;
        }

        public override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            ResetState();

            _activityResultCallback = new ActivityResultCallback();
            _activityResultLauncher = RegisterForActivityResult(
                new ActivityResultContracts.StartActivityForResult(), 
                _activityResultCallback);
        }

        public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            _view = inflater.Inflate(Resource.Layout.InfoCalendar, null);

            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
                _view.AddGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            // Early safe initialization (without data loading)
            if (_view is not null)
            {
                _settings = new SimpleStorage($"SettingsInfo{_parentPage.ModuleID}");
                
                _monthPast = AppLayout.storageUserSettings!.Get("CalendarPeriodMonthPast", MonthPastDefault);
                _monthFuture = AppLayout.storageUserSettings!.Get("CalendarPeriodMonthFuture", MonthFutureDefault);
            }

            // Init is deferred to ViewTreeObserver_GlobalLayout when the view is laid out
            base.OnCreateView(inflater, container, savedInstanceState);
            return _view;
        }

        public override void OnDestroy()
        {
            _isDisposed = true;
            CleanupResources();
            base.OnDestroy();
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
            _updateLastTime = DateTime.MinValue;
            _hasMonthCalendar = false;
            _hasEventsCalendar = false;
            _calendarMonthLastDateSelected = DateTime.Now.Date;
            _lastTodayDate = DateTime.Now.Date;
            _isSquare = false;
            _isInitialized = false;
            _isLoadingEvents = false;
            _isLoadingMonth = false;
            _isMonthInitialized = false;
            _isDisposed = false;
            _calendarLaunched = false;
        }

        private void CleanupResources()
        {
            // Unsubscribe from view observer
            if (_view?.ViewTreeObserver is not null)
            {
                _view.RemoveGlobalLayout(ViewTreeObserver_GlobalLayout);
            }

            // Cleanup bottom sheet
            CleanupBottomSheet();

            // Cleanup button events
            var todayButton = _view?.FindViewById<FloatingActionButton>(Resource.Id.calendarTodayButtton);
            todayButton?.Click -= CalendarTodayButtonClicked;

            var addButton = _view?.FindViewById<FloatingActionButton>(Resource.Id.fabActionCalendar);
            addButton?.Click -= CalendarAddButtonClicked;

            // Cleanup scroll events
            if (_eventsRecyclerView is not null)
            {
                _eventsRecyclerView.ScrollChange -= CalendarEventsScrolled;
            }

            if (_monthRecyclerView is not null)
            {
                _monthRecyclerView.ScrollChange -= MonthScrolled;
            }

            // Cleanup adapters
            if (_calendarEventAdapter is not null)
            {
                _calendarEventAdapter.ItemClick -= CalendarOpenItem;
                _calendarEventAdapter.DataSet -= EventsDataUpdated;
                _calendarEventAdapter.Dispose();
                _calendarEventAdapter = null;
            }

            if (_calendarMonthAdapter is not null)
            {
                _calendarMonthAdapter.DateSelected -= MonthDateSelected;
                _calendarMonthAdapter.DataSet -= MonthDataUpdated;
                _calendarMonthAdapter.Dispose();
                _calendarMonthAdapter = null;
            }

            // Unsubscribe activity result callback if used
            if (_activityResultCallback is not null)
            {
                _activityResultCallback.OnActivityResultCalled -= ActivityResultReceived;
            }

            // Clear references
            _view = null;
            _settings = null;
        }

        private void CleanupBottomSheet()
        {
            var bottomSheetContainer = _view?.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerInfoCalendarMonth);
            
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

        private void ViewTreeObserver_GlobalLayout(object? sender, EventArgs e)
        {
            if (_view is null || _isDisposed) return;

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

        private bool ShouldUpdateLayout(Size newSize) =>
            !AppLayout.VideoShowingFullScreen && 
            (newSize.Width != _viewSize.Width || newSize.Height != _viewSize.Height);

        private void Init()
        {
            if (_view is null || _isDisposed) return;

            _settings = new SimpleStorage($"SettingsInfo{_parentPage.ModuleID}");

            _monthPast = AppLayout.storageUserSettings!.Get("CalendarPeriodMonthPast", MonthPastDefault);
            _monthFuture = AppLayout.storageUserSettings!.Get("CalendarPeriodMonthFuture", MonthFutureDefault);

            ConfigureMonthCalendar();
            ConfigureEventsCalendar();

            var todayButton = _view.FindViewById<FloatingActionButton>(Resource.Id.calendarTodayButtton);
            if (todayButton is not null)
            {
                todayButton.Click -= CalendarTodayButtonClicked;
                todayButton.Click += CalendarTodayButtonClicked;
            }
        }

        private void ConfigureMonthCalendar()
        {
            if (_view is null) return;

            _hasMonthCalendar = _settings?.Get("InfoCalendarMonth", true) ?? true;
            var monthLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutInfoCalendarMonth);
            if (monthLayout is not null)
            {
                monthLayout.Visibility = _hasMonthCalendar ? ViewStates.Visible : ViewStates.Gone;
            }
        }

        private void ConfigureEventsCalendar()
        {
            if (_view is null) return;

            _hasEventsCalendar = _settings?.Get("InfoCalendarEvents", true) ?? true;
            var eventsLayout = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutInfoCalendarEvents);
            var addButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionCalendar);
            
            if (eventsLayout is not null && addButton is not null)
            {
                eventsLayout.Visibility = _hasEventsCalendar ? ViewStates.Visible : ViewStates.Gone;

                // Hide the add button when the user has not granted calendar permission –
                // in that case we only show read-only public holidays.
                bool canAddEvents = _hasEventsCalendar && PermissionCheck.PermissionManager.HasCalendarPermission();
                addButton.Visibility = canAddEvents ? ViewStates.Visible : ViewStates.Gone;

                if (_hasEventsCalendar)
                {
                    EventListInit();
                }
            }
        }

        private void EventListInit()
        {
            if (_view is null) return;

            var addButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionCalendar);
            if (addButton is not null)
            {
                addButton.Click -= CalendarAddButtonClicked;
                addButton.Click += CalendarAddButtonClicked;
            }
        }

        private void InitData(bool forceReload = false)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            lock (_initLock)
            {
                if (forceReload)
                {
                    _isMonthInitialized = false;
                }

                Activity.RunOnUiThread(() =>
                {
                    if (_isDisposed || _view is null) return;

                    _updateLastTry = DateTime.Now;
                    // ? FIX: Do NOT set _updateLastTime here - wait for successful data load in EventsDataUpdated

                    var todayButton = _view.FindViewById<FloatingActionButton>(Resource.Id.calendarTodayButtton);
                    if (todayButton is not null)
                    {
                        SetCalendarImage(todayButton, DateTime.Now.Day);
                    }

                    ShowLoading(true);

                    if (!_hasEventsCalendar && _hasMonthCalendar)
                    {
                        MonthDataInit();
                    }
                    else if (_hasEventsCalendar)
                    {
                        EventsDataInit(forceReload);
                    }

                    InitializeBottomSheet();
                });
            }
        }

        private void InitializeBottomSheet()
        {
            if (_view is null || _bottomSheetCallback is not null) return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerInfoCalendarMonth);
            
            if (bottomSheet is null) return;

            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
            _bottomSheetCallback = new ButtomSheetBehaviorCallback();
            _bottomSheetCallback.StateChange += BottomSheetStateChanged;
            bottomSheetBehavior.AddBottomSheetCallback(_bottomSheetCallback);
        }

        private void EventsDataInit(bool forceReload = false, bool userInteraction = false)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                // ? FIX: Do NOT set _updateLastTime here - wait for successful data load
                EventsDataBind(forceReload);
            });
        }

        private void EventsDataBind(bool forceReload = false)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                ShowLoading(true);
                
                if (_calendarEventAdapter is null)
                {
                    _eventsRecyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewCalendar);
                    if (_eventsRecyclerView is null || _settings is null) return;

                    _calendarEventAdapter = new CalendarEventAlbumAdapter(Activity, _eventsRecyclerView, _settings);
                    _calendarEventAdapter.ItemClick -= CalendarOpenItem;
                    _calendarEventAdapter.ItemClick += CalendarOpenItem;
                    _calendarEventAdapter.DataSet -= EventsDataUpdated;
                    _calendarEventAdapter.DataSet += EventsDataUpdated;

                    _eventsRecyclerView.ScrollChange -= CalendarEventsScrolled;
                    _eventsRecyclerView.ScrollChange += CalendarEventsScrolled;
                }
                
                _isLoadingEvents = true;
                _calendarEventAdapter.DataLoad(forceReload, _monthPast, _monthFuture);
            });
        }

        private void EventsDataUpdated(object? sender, bool success)
        {
            if (_isDisposed) return;

            _isInitialized = success;
            
            // ? FIX: Set _updateLastTime ONLY after successful data load
            if (success)
            {
                var dataPoolLastUpdate = DataPoolCalendarEvents.UpdateLastTime;
                _updateLastTime = dataPoolLastUpdate != DateTime.MinValue ? dataPoolLastUpdate : DateTime.Now;
            }
            
            if (_hasMonthCalendar)
            {
                MonthDataInit();
            }

            if (Looper.MainLooper is not null)
            {
                new Handler(Looper.MainLooper).PostDelayed(() =>
                {
                    if (_isDisposed || _view is null) return;

                    ShowLoading(false);

                    if (success)
                    {
                        CalendarEventsJumpToDate(GetReloadJumpDate());
                    }
                    else
                    {
                        _isLoadingEvents = false;
                    }
                }, 500);
            }
        }

        private void MonthDataInit()
        {
            if (_isDisposed || Activity is null || _view is null || _isMonthInitialized) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;
                MonthDataBind();
            });
        }

        private void MonthDataBind()
        {
            if (_isDisposed || Activity is null || _view is null) return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                if (_calendarMonthAdapter is not null)
                {
                    _isLoadingMonth = true;
                    _calendarMonthAdapter.DataLoad(_calendarEventAdapter?.GetAlbum()!, _monthPast, _monthFuture);
                    return;
                }

                int numCards = _hasEventsCalendar ? 1 : 2;
                
                _monthRecyclerView = _isSquare
                    ? _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewCalendarMonthBottom)
                    : _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewCalendarMonth);

                if (_monthRecyclerView is null) return;

                _calendarMonthAdapter = new CalendarMonthAlbumAdapter(Activity, _monthRecyclerView, numCards);
                _monthRecyclerView.ScrollChange -= MonthScrolled;
                _monthRecyclerView.ScrollChange += MonthScrolled;
                _calendarMonthAdapter.DateSelected -= MonthDateSelected;
                _calendarMonthAdapter.DateSelected += MonthDateSelected;
                _calendarMonthAdapter.DataSet -= MonthDataUpdated;
                _calendarMonthAdapter.DataSet += MonthDataUpdated;

                _isLoadingMonth = true;
                _calendarMonthAdapter.DataLoad(_calendarEventAdapter?.GetAlbum()!, _monthPast, _monthFuture);
            });
        }

        private void MonthDataUpdated(object? sender, bool success)
        {
            if (_isDisposed) return;

            _isInitialized = success;

            // ? FIX: Set _updateLastTime ONLY after successful data load
            if (success)
            {
                var dataPoolLastUpdate = DataPoolCalendarEvents.UpdateLastTime;
                _updateLastTime = dataPoolLastUpdate != DateTime.MinValue ? dataPoolLastUpdate : DateTime.Now;
                var jumpDate = GetReloadJumpDate();
                MonthJumpToDate(jumpDate);
                _calendarMonthAdapter?.EnsureItemsVisible();

                if (_hasEventsCalendar)
                {
                    CalendarEventsJumpToDate(jumpDate);
                }
            }

            _isLoadingMonth = false;
            _isMonthInitialized = true;
        }

        private void MonthDateSelected(object? sender, DateTime selectedDate)
        {
            _calendarMonthLastDateSelected = selectedDate;
            
            if (_hasEventsCalendar)
            {
                CalendarEventsJumpToDate(selectedDate);
            }
        }

        private void MonthJumpToDate(DateTime jumpDate, bool smoothScroll = false)
        {
            if (!_hasMonthCalendar || _isDisposed || Activity is null || _monthRecyclerView is null) 
                return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _monthRecyclerView is null || _calendarMonthAdapter is null) return;

                _monthRecyclerView.StopScroll();
                int newPosition = _calendarMonthAdapter.GetPositionForDate(jumpDate);
                
                if (_monthRecyclerView.GetLayoutManager() is not LinearLayoutManager layoutManager) 
                    return;

                int firstVisiblePosition = layoutManager.FindFirstVisibleItemPosition();
                
                if (firstVisiblePosition != newPosition)
                {
                    _monthRecyclerView.Post(new Java.Lang.Runnable(() =>
                    {
                        _monthRecyclerView?.ScrollToPosition(newPosition);
                        layoutManager.ScrollToPositionWithOffset(newPosition, 0);
                    }));
                }
            });
        }

        private void MonthScrolled(object? sender, View.ScrollChangeEventArgs e)
        {
            if (_isLoadingMonth || _monthRecyclerView is null || _monthRecyclerView.ScrollState <= 0) 
                return;

            if (_monthRecyclerView.GetLayoutManager() is not LinearLayoutManager layoutManager) 
                return;

            int firstVisiblePosition = layoutManager.FindFirstVisibleItemPosition();
            
            if (!_isLoadingEvents && _hasEventsCalendar && _calendarEventAdapter?.ItemCount > 0)
            {
                var date = _calendarMonthAdapter?.GetDateForPosition(firstVisiblePosition);
                if (date.HasValue)
                {
                    CalendarEventsJumpToDate(date.Value);
                }
            }
        }

        private void CalendarEventsScrolled(object? sender, EventArgs e)
        {
            if (_isLoadingEvents || _eventsRecyclerView is null || _eventsRecyclerView.ScrollState <= 0) 
                return;

            if (_eventsRecyclerView.GetLayoutManager() is not LinearLayoutManager layoutManager) 
                return;

            int firstVisiblePosition = layoutManager.FindFirstVisibleItemPosition();
            
            if (_hasMonthCalendar && _calendarEventAdapter is not null)
            {
                var eventItem = _calendarEventAdapter.GetItem(firstVisiblePosition);
                if (eventItem is not null)
                {
                    MonthJumpToDate(eventItem.EventStartDate, true);
                }
            }
        }

        private void CalendarEventsJumpToDate(DateTime toDate)
        {
            if (!_hasEventsCalendar || _calendarEventAdapter is null || _isDisposed || Activity is null) 
                return;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _eventsRecyclerView is null || _calendarEventAdapter is null) return;

                int newPosition = _calendarEventAdapter.GetPositionForDate(toDate);
                if (newPosition < 0)
                {
                    _isLoadingEvents = false;
                    return;
                }

                _eventsRecyclerView.StopScroll();

                if (_eventsRecyclerView.GetLayoutManager() is not LinearLayoutManager layoutManager)
                {
                    _isLoadingEvents = false;
                    return;
                }

                int firstVisiblePosition = layoutManager.FindFirstVisibleItemPosition();

                if (firstVisiblePosition != newPosition)
                {
                    layoutManager.ScrollToPositionWithOffset(newPosition, 0);
                    _eventsRecyclerView.PostDelayed(new Java.Lang.Runnable(() =>
                    {
                        if (_eventsRecyclerView?.GetLayoutManager() is LinearLayoutManager lm)
                            lm.ScrollToPositionWithOffset(newPosition, 0);
                        _isLoadingEvents = false;
                    }), 100);
                }
                else
                {
                    _isLoadingEvents = false;
                }
            });
        }

        private void SetLayout()
        {
            if (_view is null || _isDisposed) return;

            _isSquare = AppLayout.IsViewNearlySquare(_view.Width, _view.Height) || 
                       AppLayout.AppStyle!.ModuleFixedSquareFormat;

            var moduleLayout = new ModuleLayout();
            var viewInnerMargin = moduleLayout.GetModuleMargins(_parentPage.PageStyle, _parentPage.PageModuleNum);

            var mainView = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutInfoCalendarMain);
            if (mainView is null) return;

            var bottomSheetDrag = _view.FindViewById<ConstraintLayout>(
                Resource.Id.constraintlayoutBottomSheetInfoCalendarMonthHeader);
            var bottomSheet = _view.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerInfoCalendarMonth);
            var addButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionCalendar);

            if (bottomSheet is null || bottomSheetDrag is null || addButton is null) return;

            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
            _eventsRecyclerView = _view.FindViewById<RecyclerView>(Resource.Id.recyclerViewCalendar);

            if (_isSquare)
            {
                ConfigureSquareLayout(mainView, bottomSheetDrag, bottomSheet, addButton, 
                    bottomSheetBehavior, moduleLayout, viewInnerMargin);
            }
            else
            {
                ConfigureNonSquareLayout(mainView, bottomSheetDrag, bottomSheet, addButton, 
                    bottomSheetBehavior, moduleLayout, viewInnerMargin);
            }

            AppLayout.AppLayoutApply(mainView);
            SetFABTodayPosition();
        }

        private void ConfigureSquareLayout(
            ConstraintLayout mainView,
            ConstraintLayout bottomSheetDrag,
            ConstraintLayout bottomSheet,
            FloatingActionButton addButton,
            BottomSheetBehavior bottomSheetBehavior,
            ModuleLayout moduleLayout,
            ModuleMargin viewInnerMargin)
        {
            var monthLayout = _view?.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutInfoCalendarMonth);
            if (monthLayout is not null)
            {
                monthLayout.Visibility = ViewStates.Gone;
            }
            
            _monthRecyclerView = _view?.FindViewById<RecyclerView>(
                Resource.Id.recyclerViewCalendarMonthBottom);

            bottomSheetBehavior.Draggable = true;
            bottomSheetDrag.Visibility = ViewStates.Visible;
            bottomSheetDrag.LayoutParameters!.Height = AppLayout.AppStyle!.BottomSheetPeekHeight;
            bottomSheetDrag.SetPadding(AppLayout.AppSize!.LayoutBaseSize, 0, 
                AppLayout.AppSize.LayoutBaseSize, 0);
            
            BottomSheetCollapse(true);
            
            var eventsLayout = _view?.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutInfoCalendarEvents);
            var coordinator = _view?.FindViewById<CoordinatorLayout>(
                Resource.Id.coordinatorLayoutBottomSheetContainerInfoCalendar);

            if (eventsLayout is not null && coordinator is not null)
            {
                moduleLayout.SetModuleLayout(mainView, eventsLayout, coordinator, 
                    _viewFrameStyle, viewInnerMargin, _isSquare);
            }

            bottomSheet.LayoutParameters!.Height = (int)(mainView.Height * 0.9);
            bottomSheet.Tag = "bottomsheet";
            AppLayout.SetBottomSheetStyle(bottomSheet);
            addButton.Tag = "bottomsheet";

            bottomSheet.Touch -= DragHandleTouch;
            bottomSheet.Touch += DragHandleTouch;
        }

        private void ConfigureNonSquareLayout(
            ConstraintLayout mainView,
            ConstraintLayout bottomSheetDrag,
            ConstraintLayout bottomSheet,
            FloatingActionButton addButton,
            BottomSheetBehavior bottomSheetBehavior,
            ModuleLayout moduleLayout,
            ModuleMargin viewInnerMargin)
        {
            bottomSheet.Tag = "bottomsheetoptional";
            AppLayout.SetBottomSheetStyle(bottomSheet);
            
            var coordinator = _view?.FindViewById<CoordinatorLayout>(
                Resource.Id.coordinatorLayoutBottomSheetContainerInfoCalendar);
            if (coordinator is not null)
            {
                coordinator.Visibility = ViewStates.Gone;
            }
            
            _monthRecyclerView = _view?.FindViewById<RecyclerView>(
                Resource.Id.recyclerViewCalendarMonth);

            bottomSheetBehavior.Draggable = false;
            bottomSheetDrag.Visibility = ViewStates.Gone;
            bottomSheetDrag.Enabled = false;
            BottomSheetCollapse(false);

            var monthLayout = _view?.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutInfoCalendarMonth);
            var eventsLayout = _view?.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutInfoCalendarEvents);

            if (monthLayout is not null && eventsLayout is not null)
            {
                moduleLayout.SetModuleLayout(mainView, monthLayout, eventsLayout, 
                    _viewFrameStyle, viewInnerMargin);
            }

            addButton.Tag = "";
            bottomSheet.Touch -= DragHandleTouch;
        }

        private void BottomSheetStateChanged(object? sender, int state)
        {
            if (!_isSquare || _view is null || _isDisposed) return;

            var switchView = _view.FindViewById<ImageView>(
                Resource.Id.imageViewBottomSheetSwitchInfoCalendarMonth);
            var addButton = _view.FindViewById<FloatingActionButton>(Resource.Id.fabActionCalendar);

            if (state == BottomSheetBehavior.StateExpanded)
            {
                switchView?.Animate()!.Rotation(180f).SetDuration(500).Start();
                addButton?.Animate()!.TranslationY(AppLayout.AppStyle!.BottomSheetPeekHeight)
                    .SetDuration(500).Start();
            }
            else
            {
                switchView?.Animate()!.Rotation(0f).SetDuration(500).Start();
                addButton?.Animate()!.TranslationY(0).SetDuration(500).Start();
            }
        }

        private void BottomSheetCollapse(bool collapse)
        {
            if (_view is null || _isDisposed) return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerInfoCalendarMonth);
            
            if (bottomSheet is null) return;

            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
            bottomSheetBehavior.State = collapse 
                ? BottomSheetBehavior.StateCollapsed 
                : BottomSheetBehavior.StateExpanded;
        }

        private void DragHandleTouch(object? sender, View.TouchEventArgs args)
        {
            if (_view is null || _isDisposed || args.Event?.Action != MotionEventActions.Down) 
                return;

            var bottomSheet = _view.FindViewById<ConstraintLayout>(
                Resource.Id.constraintLayoutBottomSheetContainerInfoCalendarMonth);
            
            if (bottomSheet is null) return;

            var bottomSheetBehavior = BottomSheetBehavior.From(bottomSheet);
            bool shouldCollapse = bottomSheetBehavior.State == BottomSheetBehavior.StateExpanded;
            BottomSheetCollapse(shouldCollapse);
        }

        private void SetFABTodayPosition()
        {
            if (_view is null || _isDisposed) return;

            var mainView = _view.FindViewById<ConstraintLayout>(Resource.Id.constraintLayoutInfoCalendarMain);
            var todayButton = _view.FindViewById<FloatingActionButton>(Resource.Id.calendarTodayButtton);
            
            if (mainView is null || todayButton?.LayoutParameters is null) return;

            var layoutParams = new ConstraintLayout.LayoutParams(todayButton.LayoutParameters);

            bool shouldPositionTopRight = _isSquare || _viewSize.Width > _viewSize.Height || 
                                         !_hasMonthCalendar || !_hasEventsCalendar;

            if (shouldPositionTopRight)
            {
                layoutParams.TopToTop = mainView.Id;
                layoutParams.LeftToLeft = ConstraintLayout.LayoutParams.Unset;
                layoutParams.RightToRight = mainView.Id;
                layoutParams.BottomToBottom = ConstraintLayout.LayoutParams.Unset;
            }
            else
            {
                layoutParams.TopToTop = mainView.Id;
                layoutParams.RightToRight = mainView.Id;
                layoutParams.LeftToLeft = ConstraintLayout.LayoutParams.Unset;
                layoutParams.BottomToBottom = mainView.Id;
            }

            todayButton.LayoutParameters = layoutParams;
            AppLayout.SetFABStyle(todayButton);
        }

        private void ShowLoading(bool show)
        {
            if (_view is null || _isDisposed) return;

            var loadingView = _view.FindViewById<LinearLayout>(Resource.Id.viewLoadingCalendar);
            if (loadingView is not null)
            {
                loadingView.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
            }
        }

        private void CalendarTodayButtonClicked(object? sender, EventArgs e)
        {
            JumpToDate(DateTime.Now.Date);
        }

        private void CalendarAddButtonClicked(object? sender, EventArgs e)
        {
            CalendarAddItem();
        }

        // Platzhalter für spätere Einstellung: true = eigener Dialog, false = externe Kalender-App.
        private static bool UseBuiltInEventEditor() => true;

        private void CalendarOpenItem(object? sender, int position)
        {
            if (_calendarEventAdapter is null || Activity is null) return;

            var eventId = _calendarEventAdapter.GetCalendarEventID(position);

            if (UseBuiltInEventEditor())
            {
                // Schreibgeschützte Termine (z.B. Feiertage) bleiben in der externen App;
                // Serientermine werden als gesamte Serie bearbeitet.
                var details = CalendarEventEditor.Load(eventId);
                if (details is { IsEditable: true })
                {
                    InfoCalendarEditDialog.Show(Activity, details, details.Start, ReloadAndJumpTo);
                    return;
                }
            }

            var intent = new Intent(Intent.ActionView,
                Android.Net.Uri.Parse($"content://com.android.calendar/events/{eventId}"));
            intent.AddFlags(ActivityFlags.NewTask);

            _calendarLaunched = true;
            Activity.StartActivity(intent);
        }

        private void ReloadAndJumpTo(DateTime date)
        {
            _pendingJumpDate = date.Date;
            _pendingJumpDateSet = DateTime.Now;
            InitData(true);
        }

        private DateTime GetReloadJumpDate()
        {
            if (_pendingJumpDate.HasValue && _pendingJumpDateSet.AddSeconds(15) > DateTime.Now)
                return _pendingJumpDate.Value;

            _pendingJumpDate = null;
            return DateTime.Now.Date;
        }

        private void CalendarAddItem()
        {
            if (Activity is null) return;

            DateTime startDate = _calendarMonthLastDateSelected.Date.AddHours(DateTime.Now.Hour + 1);
            DateTime endDate = startDate.AddHours(1);

            if (UseBuiltInEventEditor())
            {
                InfoCalendarEditDialog.Show(Activity, null, startDate, ReloadAndJumpTo);
                return;
            }

            var intent = new Intent(Intent.ActionInsert);
            intent.AddFlags(ActivityFlags.NewTask);
            intent.SetType("vnd.android.cursor.item/event");

            if (startDate > DateTime.MinValue)
            {
                intent.PutExtra("beginTime", GetDateTimeMS(startDate.Year, startDate.Month,
                    startDate.Day, startDate.Hour, startDate.Minute));
                intent.PutExtra("endTime", GetDateTimeMS(endDate.Year, endDate.Month,
                    endDate.Day, endDate.Hour, endDate.Minute));
            }

            _calendarLaunched = true;
            Activity.StartActivity(intent);
        }

        public void ActivityResultReceived(object? sender, ActivityResult result)
        {
            if (_activityResultCallback is not null)
                _activityResultCallback.OnActivityResultCalled -= ActivityResultReceived;

            if (_view is null || _isDisposed) return;

            ShowLoading(true);

            if (Looper.MainLooper is not null)
            {
                new Handler(Looper.MainLooper).PostDelayed(() =>
                {
                    if (!_isDisposed)
                    {
                        InitData(true);
                    }
                }, 500);
            }
        }

        private static long GetDateTimeMS(int year, int month, int day, int hour, int min)
        {
            try
            {
                var calendar = Java.Util.Calendar.GetInstance(Java.Util.TimeZone.Default!);
                calendar.Set(Java.Util.CalendarField.Month, month - 1);
                calendar.Set(Java.Util.CalendarField.DayOfMonth, day);
                calendar.Set(Java.Util.CalendarField.Year, year);
                calendar.Set(Java.Util.CalendarField.HourOfDay, hour);
                calendar.Set(Java.Util.CalendarField.Minute, min);
                return calendar?.TimeInMillis ?? -1;
            }
            catch
            {
                return -1;
            }
        }

        private static void SetCalendarImage(FloatingActionButton button, int day)
        {
            int resourceId = day switch
            {
                >= 1 and <= 31 => Android.App.Application.Context?.Resources?
                    .GetIdentifier($"timecal{day:D2}", "drawable", 
                        Android.App.Application.Context.PackageName) ?? 0,
                _ => Resource.Drawable.timecal01
            };

            if (resourceId > 0)
            {
                button.SetImageResource(resourceId);
            }
        }

        public void Reload()
        {
            if (_view is null || _isDisposed || !_visibleToUser) return;

            lock (_initLock)
            {
                _isMonthInitialized = false;
                InitData(true);
            }
        }

        public void Redraw(bool settingsChange = false)
        {
            if (_view is null || _isDisposed) return;

            if (!settingsChange)
            {
                // Mode/theme switch only: skip SetLayout + InitData(true) here.
                // MainActivity.ApplyLayoutStyling(isModeSwitch:true) already posts a
                // NotifyItemRangeChanged on every RecyclerView, which rebinds all
                // items with the new theme colors. Running SetLayout()+InitData(true)
                // in parallel raced with that post and left the events RecyclerView
                // with a GridLayoutManager (tiles instead of list) until the user
                // triggered a manual reload.
                return;
            }

            lock (_initLock)
            {
                _updateLastTime = DateTime.MinValue;
                Init();
            }

            SetLayout();

            lock (_initLock)
            {
                _isMonthInitialized = false;
                InitData(true);
            }
        }

        private void CheckDayChange()
        {
            if (_isDisposed || Activity is null || _view is null) return;

            var todayDate = DateTime.Now.Date;
            if (todayDate == _lastTodayDate) return;

            _lastTodayDate = todayDate;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed || _view is null) return;

                var todayButton = _view.FindViewById<FloatingActionButton>(Resource.Id.calendarTodayButtton);
                if (todayButton is not null)
                {
                    SetCalendarImage(todayButton, todayDate.Day);
                }

                if (_monthRecyclerView is not null && _calendarMonthAdapter is not null)
                    _monthRecyclerView.Post(() => { try { _calendarMonthAdapter.NotifyDataSetChanged(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });

                // The today/tomorrow hints are set at bind time and an unchanged data reload does not rebind them.
                if (_eventsRecyclerView is not null && _calendarEventAdapter is not null)
                    _eventsRecyclerView.Post(() => { try { _calendarEventAdapter?.NotifyDataSetChanged(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); } });

                JumpToDate(todayDate);
            });
        }

        public void SetVisibleToUser(bool visible)
        {
            if (_isDisposed || Activity is null || _view is null) return;

            bool wasVisible = _visibleToUser;
            _visibleToUser = visible;

            if (_visibleToUser)
            {
                SetLayout();
                CheckDayChange();

                bool shouldJumpToToday = _lastVisibleToUserTime.AddMinutes(15) < DateTime.Now;
                _lastVisibleToUserTime = DateTime.Now;

                // ? FIX: Explicitly check if DataPool has newer data
                bool dataPoolHasNewerData = DataPoolCalendarEvents.UpdateLastTime > _updateLastTime;
                bool refreshIntervalElapsed = _updateLastTry.AddSeconds(DataRefreshIntervalSeconds) < DateTime.Now;

                bool wasCalendarLaunched = _calendarLaunched;
                _calendarLaunched = false;

                bool shouldInitialize = !_isInitialized || wasCalendarLaunched || (refreshIntervalElapsed && dataPoolHasNewerData);

                if (shouldInitialize)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        if (!_isDisposed)
                        {
                            InitData(wasCalendarLaunched);
                        }
                    });
                }
                else if (!wasVisible && _isInitialized)
                {
                    _calendarEventAdapter?.EnsureItemsVisible();
                    _calendarMonthAdapter?.EnsureItemsVisible();

                    // Only re-jump to today/next event when the user hasn't viewed the
                    // calendar for more than 15 minutes. This preserves a manually scrolled
                    // position when the user briefly switches pages and returns.
                    if (shouldJumpToToday)
                    {
                        Activity.RunOnUiThread(() =>
                        {
                            if (_isDisposed || _view is null) return;
                            _view.PostDelayed(new Java.Lang.Runnable(() =>
                            {
                                if (!_isDisposed) JumpToDate(DateTime.Now.Date);
                            }), 300);
                        });

                        shouldJumpToToday = false;
                    }
                }

                if (shouldJumpToToday && _isInitialized)
                {
                    Activity.RunOnUiThread(() =>
                    {
                        if (_isDisposed || _view is null) return;
                        _view.PostDelayed(new Java.Lang.Runnable(() =>
                        {
                            if (!_isDisposed) JumpToDate(DateTime.Now.Date);
                        }), 500);
                    });
                }
            }
        }

        public bool BackButtonHandle() => false;

        public bool SwitchRequest(bool reverse = false)
        {
            if (_isDisposed || Activity is null || _view is null || !_visibleToUser) 
                return false;

            bool result = false;

            Activity.RunOnUiThread(() =>
            {
                if (_isDisposed) return;

                if (_hasEventsCalendar && _eventsRecyclerView?.GetLayoutManager() is LinearLayoutManager eventLayoutManager)
                {
                    result = HandleEventsSwitch(eventLayoutManager, reverse);
                }
                else if (_hasMonthCalendar && _monthRecyclerView?.GetLayoutManager() is LinearLayoutManager monthLayoutManager)
                {
                    result = HandleMonthSwitch(monthLayoutManager, reverse);
                }
            });

            return result;
        }

        private bool HandleEventsSwitch(LinearLayoutManager layoutManager, bool reverse)
        {
            if (_eventsRecyclerView is null || _calendarEventAdapter is null) return false;

            _eventsRecyclerView.StopScroll();
            int firstVisiblePosition = layoutManager.FindFirstVisibleItemPosition();
            int newPosition = CalculateNewPosition(firstVisiblePosition, 
                _eventsRecyclerView.GetAdapter()?.ItemCount ?? 0, reverse);

            if (newPosition == firstVisiblePosition) return false;

            _eventsRecyclerView.Post(new Java.Lang.Runnable(() =>
            {
                _eventsRecyclerView?.ScrollToPosition(newPosition);
                layoutManager.ScrollToPositionWithOffset(newPosition, 0);
                
                if (_hasMonthCalendar)
                {
                    var eventItem = _calendarEventAdapter.GetItem(newPosition);
                    if (eventItem is not null)
                    {
                        MonthJumpToDate(eventItem.EventStartDate, true);
                    }
                }
            }));

            return true;
        }

        private bool HandleMonthSwitch(LinearLayoutManager layoutManager, bool reverse)
        {
            if (_monthRecyclerView is null) return false;

            _monthRecyclerView.StopScroll();
            int firstVisiblePosition = layoutManager.FindFirstVisibleItemPosition();
            int newPosition = CalculateNewPosition(firstVisiblePosition, 
                _monthRecyclerView.GetAdapter()?.ItemCount ?? 0, reverse);

            if (newPosition == firstVisiblePosition) return false;

            _monthRecyclerView.Post(new Java.Lang.Runnable(() =>
            {
                _monthRecyclerView?.ScrollToPosition(newPosition);
                layoutManager.ScrollToPositionWithOffset(newPosition, 0);
            }));

            return true;
        }

        private static int CalculateNewPosition(int currentPosition, int itemCount, bool reverse)
        {
            if (reverse)
            {
                return currentPosition > 0 ? currentPosition - 1 : currentPosition;
            }
            
            return currentPosition < itemCount - 1 ? currentPosition + 1 : currentPosition;
        }

        public void TimerSwitchTick()
        {
            if (_isDisposed || _view is null || !_visibleToUser) return;

            CheckDayChange();
        }

        public void JumpToDate(DateTime jumpDate)
        {
            if (_hasMonthCalendar)
            {
                MonthJumpToDate(jumpDate);
            }
            
            if (_hasEventsCalendar)
            {
                CalendarEventsJumpToDate(jumpDate);
            }
        }
    }
}
