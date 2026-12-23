using Android.OS;
using Android.Views;
using Android.Views.Animations;
using AndroidX.CardView.Widget;
using AndroidX.RecyclerView.Widget;
using Launcher21.Helpers; // ADD THIS IMPORT

namespace Launcher21.Models.Calendar
{
    public sealed class CalendarEventAlbum : IDisposable
    {
        public event EventHandler<bool>? DataLoaded;
#pragma warning disable CS0067 // Event is never used
        public event EventHandler<bool>? DataAddLoaded;
#pragma warning restore CS0067
        public event EventHandler<int>? DataCleared;
        
        // ? RACE CONDITION FIX: Lock für thread-sichere List-Zugriffe
        private readonly Lock _listLock = new();
        
        // ? RACE CONDITION FIX: Thread-sicherer ItemCount
        public int ItemCount
        {
            get
            {
                lock (_listLock)
                {
                    return _items.Count;
                }
            }
        }

        private List<CalendarEvent> _items = [];  // ? FIX: readonly entfernt für atomare Ersetzung
        private DateTime _dataLastUpdate = DateTime.MinValue;
        private bool _dataRequested;
        private bool _isDisposed;
        private int _monthPast = 3;
        private int _monthFuture = 12;

        public CalendarEventAlbum()
        {
            DataPoolCalendarEvents.InitFinished += OnDataPoolInitFinished;
        }

        public void Dispose()
        {
            if (_isDisposed) return;

            DataPoolCalendarEvents.InitFinished -= OnDataPoolInitFinished;
            
            lock (_listLock)
            {
                _items.Clear();
            }
            
            _isDisposed = true;
            
            GC.SuppressFinalize(this);
        }

        public void DataLoad(bool forceReload = false, int monthPast = 3, int monthFuture = 12)
        {
            try
            {
                _dataRequested = false;

                // Reset invalid update time
                if (_dataLastUpdate > DateTime.Now)
                {
                    _dataLastUpdate = DateTime.MinValue;
                }

                // Check if month range changed
                if (monthPast != _monthPast || monthFuture != _monthFuture)
                {
                    _monthPast = monthPast;
                    _monthFuture = monthFuture;
                    forceReload = true;
                }

                if (forceReload)
                {
                    _dataRequested = true;

                    DataPoolHelper.InitOnBackgroundThread(
                        () => DataPoolCalendarEvents.Init(true, monthPast, monthFuture),
                        poolName: "CalendarPool"
                    );
                }
                else if (DataPoolCalendarEvents.IsInitialized)
                {
                    LoadData();
                }
                else
                {
                    DataLoaded?.Invoke(this, true);
                }
            }
            catch (Exception)
            {
                DataLoaded?.Invoke(this, false);
            }
        }

        private void OnDataPoolInitFinished(object? sender, DataPoolInitEventArgs e)
        {
            if (!_dataRequested) return;

            _dataRequested = false;
            if (e.Success && e.LastUpdate > _dataLastUpdate)
            {
                _dataLastUpdate = DateTime.Now;
                LoadData();
            }
            else
            {
                DataLoaded?.Invoke(this, true);
            }
        }

        private void LoadData()
        {
            try
            {
                var newItems = DataPoolCalendarEvents.GetEvents();

                if (newItems.Count == 0)
                {
                    int itemsToRemoveEmpty;
                    lock (_listLock)
                    {
                        itemsToRemoveEmpty = _items.Count;
                        _items = [];
                    }

                    if (itemsToRemoveEmpty > 0)
                    {
                        DataCleared?.Invoke(this, itemsToRemoveEmpty);
                    }

                    DataLoaded?.Invoke(this, true);
                    return;
                }

                // Atomare List-Ersetzung unter Lock
                int itemsToRemove;
                lock (_listLock)
                {
                    itemsToRemove = _items.Count;
                    _items = [.. newItems];
                }

                if (itemsToRemove > 0)
                {
                    DataCleared?.Invoke(this, itemsToRemove);
                }

                DataLoaded?.Invoke(this, true);
            }
            catch (Exception)
            {
                DataLoaded?.Invoke(this, false);
            }
        }

        public List<CalendarEvent> GetItems()
        {
            lock (_listLock)
            {
                return [.. _items];
            }
        }

        public void Clear()
        {
            int itemsToRemove;
            lock (_listLock)
            {
                itemsToRemove = _items.Count;
                if (itemsToRemove > 0)
                {
                    _items = [];  // Atomare Ersetzung
                }
            }
            
            if (itemsToRemove > 0)
            {
                DataCleared?.Invoke(this, itemsToRemove);
            }
        }

        // ? RACE CONDITION FIX: Thread-sicherer Indexer
        public CalendarEvent? this[int i]
        {
            get
            {
                lock (_listLock)
                {
                    return (uint)i < (uint)_items.Count ? _items[i] : null;
                }
            }
        }
    }

    public sealed class CalendarEventAlbumAdapter : RecyclerView.Adapter, IDisposable
    {
        private const int RecyclerViewCacheSize = 25;
        private const int ExpectedMaxSecondsForDataLoad = 4;

        public event EventHandler<bool>? DataSet;
#pragma warning disable CS0067 // Event is never used
        public event EventHandler<bool>? DataAddSet;
#pragma warning restore CS0067
        public event EventHandler<int>? ItemClick;

        private readonly RecyclerViewDataManager _dataManager;
        private readonly SimpleStorage _settings;
        private readonly CalendarEventAlbum _album;
        private readonly List<CalendarEvent> _lastDataSet = [];
        private readonly Dictionary<string, int> _iconSearchDict = new(StringComparer.OrdinalIgnoreCase);
        private Android.Content.Res.Resources? _germanCalendarResources;

        private CardSize _cardSize = new();
        private bool _isDisposed;
        
        // Cached resources
        private static Android.Content.Res.Resources? _cachedResources;
        private static string? _cachedFromString;
        private static string? _cachedUntilString;

        public CalendarEventAlbumAdapter(Activity contextActivity, RecyclerView recyclerView, SimpleStorage settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _album = new CalendarEventAlbum();
            HasStableIds = true;

            // ? WICHTIG: enableSnap=false für CalendarEvents - kein Snap-Verhalten, freies flüssiges Scrolling!
            _dataManager = new RecyclerViewDataManager(
                contextActivity, 
                recyclerView, 
                this, 
                RecyclerViewCacheSize, 
                ExpectedMaxSecondsForDataLoad,
                enableShowHideAnimation: true,
                enableSnap: false);  // ? SNAP DEAKTIVIERT für flüssiges Scrolling

            InitializeCache();
            SubscribeToEvents();
            LoadIconSearchDict();
        }

        private static void InitializeCache()
        {
            _cachedResources ??= Android.App.Application.Context.Resources;
            _cachedFromString ??= _cachedResources?.GetString(Resource.String.From);
            _cachedUntilString ??= _cachedResources?.GetString(Resource.String.Until);
        }

        private void SubscribeToEvents()
        {
            _dataManager.DataSet += OnDataManagerDataSet;
            _album.DataLoaded += OnDataLoadFinished;
            _album.DataAddLoaded += OnDataAddLoadFinished;
            _album.DataCleared += OnDataCleared;
        }

        private void UnsubscribeFromEvents()
        {
            _dataManager.DataSet -= OnDataManagerDataSet;
            _album.DataLoaded -= OnDataLoadFinished;
            _album.DataAddLoaded -= OnDataAddLoadFinished;
            _album.DataCleared -= OnDataCleared;
        }

        public new void Dispose()
        {
            if (_isDisposed) return;

            UnsubscribeFromEvents();
            _dataManager.Dispose();
            _album.Dispose();
            _lastDataSet.Clear();
            
            _isDisposed = true;
            base.Dispose();
            
            GC.SuppressFinalize(this);
        }

        public override int ItemCount => _album.ItemCount;

        public override long GetItemId(int position)
        {
            // Combine EventID and EventStartDate into a single stable ID.
            //
            // Recurring calendar events share the same EventID across all occurrences
            // (Android's CalendarProvider returns the parent EventID for every instance),
            // so returning EventID alone collides between recurring instances. RecyclerView
            // then throws "Two different ViewHolders have the same stable ID" during the
            // pre/post layout diff that runs after a configuration-driven rebind such as
            // the second light/dark mode switch on a tablet (where the relayout is forced).
            //
            // We mix EventID into the upper bits and StartDate.Ticks into the lower bits
            // so each occurrence gets a unique long while still being stable across
            // rebinds of the same item (StartDate of an occurrence does not change).
            var calEvent = _album[position];
            if (calEvent is null) return RecyclerView.NoId;
            unchecked
            {
                long id = ((long)calEvent.EventID * 397) ^ calEvent.EventStartDate.Ticks;
                return id == RecyclerView.NoId ? id ^ 1L : id;
            }
        }

        public void DataLoad(bool forceReload = false, int monthToPast = 3, int monthToFuture = 12)
        {
            _dataManager.StartDataLoad();

            if (_album.ItemCount > 0)
            {
                _lastDataSet.Clear();
                _lastDataSet.AddRange(_album.GetItems());
            }

            _album.DataLoad(forceReload, monthToPast, monthToFuture);
        }

        public static void DataAddLoad(int _monthToPast = 3, int _monthToFuture = 12, bool _future = true)
        {
            // Currently disabled - reserved for future implementation
        }

        private void OnDataLoadFinished(object? sender, bool success)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                if (!success)
                {
                    DataSet?.Invoke(this, false);
                    return;
                }

                CheckDataDiff();

                _dataManager.WhenLayoutReady(() =>
                {
                    _cardSize = GetCardSize();
                    int todayPosition = GetPositionForDate(DateTime.Now.Date);
                    _dataManager.SetData(_cardSize, success, todayPosition);
                });
            }, "CalendarEventAlbumAdapter.OnDataLoadFinished");
        }

        private void OnDataAddLoadFinished(object? sender, bool success)
        {
            if (!success) return;

            new Handler(Looper.MainLooper!).PostDelayed(() =>
            {
                try
                {
                    NotifyItemRangeInserted(_lastDataSet.Count, _album.ItemCount - _lastDataSet.Count);
                    CheckDataDiff();
                    _cardSize = GetCardSize();
                    _dataManager.SetData(_cardSize, success, _lastDataSet.Count);
                    _dataManager.ForceRebindVisibleItems();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, 500);
        }

        private void OnDataCleared(object? sender, int removedItems)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                _dataManager.ClearViewPool();
            }, "CalendarEventAlbumAdapter.OnDataCleared");
        }

        private void OnDataManagerDataSet(object? sender, bool success)
            => DataSet?.Invoke(this, success);

        private void CheckDataDiff()
        {
            var currentList = _album.GetItems();
            var diffResult = DiffUtil.CalculateDiff(new CalendarDiffCallback(_lastDataSet, currentList));
            
            _lastDataSet.Clear();
            _lastDataSet.AddRange(currentList);
            
            diffResult.DispatchUpdatesTo(this);
        }

        public void RecyclerViewReload(bool dataChanged = false, int jumpToPosition = -1)
        {
            _cardSize = GetCardSize();
            _dataManager.Reload(_cardSize, dataChanged, jumpToPosition);
        }

        /// <summary>
        /// Erzwingt Re-Layout der RecyclerView wenn der View wieder sichtbar wird.
        /// </summary>
        public void EnsureItemsVisible()
        {
            // For the calendar events list we only need to re-layout/redraw so that
            // cards that became invisible while the fragment was hidden are re-bound.
            // ForceRecyclerViewRefresh calls SmoothScrollToPosition which causes a
            // visible unwanted scroll animation every time the user returns to the tab.
            _dataManager.RecyclerView.Post(() =>
            {
                _dataManager.RecyclerView.GetLayoutManager()?.RequestLayout();
                _dataManager.RecyclerView.Invalidate();
            });
        }

        private CardSize GetCardSize()
        {
            try
            {
                var width = _dataManager.RecyclerView.Width;
                var height = _dataManager.RecyclerView.Height;
                
                if (width == 0 || height == 0)
                {
                    var size = AppDimension.GetReferenceRecyclerViewSize();
                    width = size.Width;
                    height = size.Height;
                }

                return new CardSize(
                    new Android.Util.Size(width, height),
                    _album.ItemCount,
                    _settings.Get("InfoCalendarCardsItemSize", 3),
                    resizeAllowed: false,
                    minItemsPerRow: 1,
                    minItemsPerCol: 1,
                    maxItemsPerRow: 1);
            }
            catch (Exception)
            {
                return new CardSize();
            }
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var itemView = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.InfoCalendarCard, parent, false)!;
            return new CalendarEventViewHolder(itemView, OnClick);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not CalendarEventViewHolder vh || _album[position] is not { } calEvent)
                return;

            int cardHeight = (int)(_cardSize.CardHeight * 0.55);

            BindCard(vh, position, cardHeight, calEvent);
            BindDateInfo(vh, calEvent, cardHeight);
            BindImages(vh, calEvent);
            BindTimeInfo(vh, calEvent);
            BindEventDetails(vh, calEvent);
            
            AppLayout.AppLayoutApply(vh.CalendarCardView);
            AppLayout.SetCardViewStyle(vh.CalendarCardView, tileSize: Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));
        }

        private void BindCard(CalendarEventViewHolder vh, int position, int cardHeight, CalendarEvent calEvent)
        {
            bool isSameDay = position > 0 && calEvent.EventStartDate.Date == _album[position - 1]?.EventStartDate.Date;
            
            if (isSameDay)
            {
                vh.CalendarCardView.LayoutParameters!.Height = cardHeight;
                vh.CalendarEventRow.LayoutParameters!.Height = cardHeight;
                vh.CalendarDateRow.Visibility = ViewStates.Gone;
            }
            else
            {
                vh.CalendarCardView.LayoutParameters!.Height = _cardSize.CardHeight;
                vh.CalendarDateRow.Visibility = ViewStates.Visible;
                vh.CalendarDateRow.LayoutParameters!.Height = _cardSize.CardHeight - cardHeight;
                vh.CalendarEventRow.LayoutParameters!.Height = cardHeight;

                vh.Date.Text = GetDateWeekDay(calEvent.EventStartDate, false, false);
                vh.Date.SetTextColor(AppLayout.AppStyle!.ColorText);
                vh.Date.Typeface = AppLayout.AppStyle!.FontTypeFace;
            }
        }

        private static void BindDateInfo(CalendarEventViewHolder vh, CalendarEvent calEvent, int rowHeight)
        {
            // Quadratischer Icon-Bereich, damit nicht-quadratische Icons (z. B. Essen, Auto) die Spalte nicht verbreitern
            var imageParams = new LinearLayout.LayoutParams(vh.CalendarImageFrame.LayoutParameters!)
            {
                Width = rowHeight
            };
            imageParams.SetMargins(0, 0, AppLayout.AppSize!.LayoutBaseSize, 0);
            vh.CalendarImageFrame.LayoutParameters = imageParams;

            var timeParams = new LinearLayout.LayoutParams(vh.Time.LayoutParameters!)
            {
                Width = LinearLayout.LayoutParams.WrapContent
            };
            timeParams.SetMargins(0, 0, AppLayout.AppSize!.LayoutBaseSize, 0);
            vh.Time.LayoutParameters = timeParams;

            var today = DateTime.Now.Date;
            var eventDate = calEvent.EventStartDate.Date;

            if (eventDate == today || eventDate == today.AddDays(1))
            {
                vh.DateHint.Visibility = ViewStates.Visible;
                vh.DateHint.Text = GetDateWeekDay(calEvent.EventStartDate, true, true);
                vh.DateHint.SetTextColor(AppLayout.AppStyle!.ColorAccent);
                vh.DateHint.Typeface = AppLayout.AppStyle!.FontTypeFace;
            }
            else
            {
                vh.DateHint.Visibility = ViewStates.Gone;
            }
        }

        private void BindImages(CalendarEventViewHolder vh, CalendarEvent calEvent)
        {
            var accentTint = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorAccent);
            var textTint = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorText);

            vh.ImageTime.ImageTintList = accentTint;
            vh.ImageClock.ImageTintList = textTint;

            int padding = AppLayout.AppStyle!.CardMargin;
            vh.ImageTime.SetPadding(padding, padding, padding, padding);
            vh.ImageClock.SetPadding(padding, padding, padding, padding);

            var (iconId, isSymbol) = GetCalendarIcon(calEvent);

            if (!isSymbol)
            {
                vh.ImageTime.SetImageResource(iconId);
                vh.ImageTime.Rotation = CalculateClockRotation(calEvent.EventStartDate);
                vh.ImageClock.SetImageResource(Resource.Drawable.timeclock);
                vh.ImageTime.Visibility = ViewStates.Visible;
            }
            else
            {
                vh.ImageClock.SetImageResource(iconId);
                vh.ImageTime.Visibility = ViewStates.Invisible;
            }
        }

        private static int CalculateClockRotation(DateTime eventStart)
        {
            int hour = eventStart.Hour % 12;
            int rotation = hour * 30;
            
            return eventStart.Minute >= 30 ? rotation + 15 : rotation;
        }

        private static void BindTimeInfo(CalendarEventViewHolder vh, CalendarEvent calEvent)
        {
            string timeText = BuildTimeText(calEvent);

            if (!string.IsNullOrEmpty(timeText))
            {
                vh.Time.Visibility = ViewStates.Visible;
                vh.Time.SetTextColor(AppLayout.AppStyle!.ColorText);
                vh.Time.Typeface = AppLayout.AppStyle!.FontTypeFace;
                vh.Time.Text = timeText;
            }
            else
            {
                vh.Time.Visibility = ViewStates.Gone;
            }
        }

        private static string BuildTimeText(CalendarEvent calEvent)
        {
            bool hasStartTime = calEvent.EventStartDate.Hour != 0 || calEvent.EventStartDate.Minute != 0;
            bool hasEndTime = !((calEvent.EventEndDate.Hour == 23 && calEvent.EventEndDate.Minute == 59) || 
                               (calEvent.EventEndDate.Hour == 0 && calEvent.EventEndDate.Minute == 0));

            if (!hasStartTime && !hasEndTime)
                return string.Empty;

            if (hasStartTime && hasEndTime)
                return $"{calEvent.EventStartDate:t}\n{calEvent.EventEndDate:t}";

            if (hasStartTime)
                return $"{_cachedFromString}\n{calEvent.EventStartDate:t}";

            return $"{_cachedUntilString}\n{calEvent.EventEndDate:t}";
        }

        private static void BindEventDetails(CalendarEventViewHolder vh, CalendarEvent calEvent)
        {
            vh.Title.Text = calEvent.EventTitle;
            vh.Title.SetTextColor(AppLayout.AppStyle!.ColorText);
            vh.Title.Typeface = AppLayout.AppStyle!.FontTypeFace;

            if (!string.IsNullOrEmpty(calEvent.EventLocation))
            {
                vh.Location.Visibility = ViewStates.Visible;
                vh.Location.Text = calEvent.EventLocation;
                vh.Location.SetTextColor(AppLayout.AppStyle.ColorText);
                vh.Location.Typeface = AppLayout.AppStyle.FontTypeFace;
            }
            else
            {
                vh.Location.Visibility = ViewStates.Gone;
            }
        }

        private static string GetDateWeekDay(DateTime date, bool onlyWeekdays = false, bool useTodayTomorrow = true)
        {
            string result = date.ToString("D");

            try
            {
                if (onlyWeekdays)
                {
                    result = date.DayOfWeek switch
                    {
                        DayOfWeek.Sunday => _cachedResources?.GetString(Resource.String.Sunday),
                        DayOfWeek.Monday => _cachedResources?.GetString(Resource.String.Monday),
                        DayOfWeek.Tuesday => _cachedResources?.GetString(Resource.String.Tuesday),
                        DayOfWeek.Wednesday => _cachedResources?.GetString(Resource.String.Wednesday),
                        DayOfWeek.Thursday => _cachedResources?.GetString(Resource.String.Thursday),
                        DayOfWeek.Friday => _cachedResources?.GetString(Resource.String.Friday),
                        DayOfWeek.Saturday => _cachedResources?.GetString(Resource.String.Saturday),
                        _ => result
                    } ?? result;
                }

                if (useTodayTomorrow)
                {
                    var today = DateTime.Now.Date;
                    var checkDate = date.Date;
                    
                    if (checkDate == today)
                    {
                        string todayStr = _cachedResources?.GetString(Resource.String.Today) ?? "Today";
                        result = onlyWeekdays ? todayStr : $"{todayStr} - {result}";
                    }
                    else if (checkDate == today.AddDays(1))
                    {
                        string tomorrow = _cachedResources?.GetString(Resource.String.Tomorrow) ?? "Tomorrow";
                        result = onlyWeekdays ? tomorrow : $"{tomorrow} - {result}";
                    }
                }

                return result;
            }
            catch (Exception)
            {
                return result;
            }
        }

        private (int iconId, bool isSymbol) GetCalendarIcon(CalendarEvent calEvent)
        {
            // Check for specific event keywords
            foreach (var (key, value) in _iconSearchDict)
            {
                if (calEvent.EventTitle.Contains(key, StringComparison.OrdinalIgnoreCase))
                {
                    return (value, true);
                }
            }

            if (calEvent.EventAllDay)
                return (Resource.Drawable.timecalendar, true);

            // Duration-based icon selection
            double eventDuration = (calEvent.EventEndDate - calEvent.EventStartDate).TotalHours;
            int iconId = eventDuration switch
            {
                >= 11.75 => Resource.Drawable.time120,
                >= 11.25 => Resource.Drawable.time115,
                >= 10.75 => Resource.Drawable.time110,
                >= 10.25 => Resource.Drawable.time105,
                >= 9.75 => Resource.Drawable.time100,
                >= 9.25 => Resource.Drawable.time095,
                >= 8.75 => Resource.Drawable.time090,
                >= 8.25 => Resource.Drawable.time085,
                >= 7.75 => Resource.Drawable.time080,
                >= 7.25 => Resource.Drawable.time075,
                >= 6.75 => Resource.Drawable.time070,
                >= 6.25 => Resource.Drawable.time065,
                >= 5.75 => Resource.Drawable.time060,
                >= 5.25 => Resource.Drawable.time055,
                >= 4.75 => Resource.Drawable.time050,
                >= 4.25 => Resource.Drawable.time045,
                >= 3.75 => Resource.Drawable.time040,
                >= 3.25 => Resource.Drawable.time035,
                >= 2.75 => Resource.Drawable.time030,
                >= 2.25 => Resource.Drawable.time025,
                >= 1.75 => Resource.Drawable.time020,
                >= 1.25 => Resource.Drawable.time015,
                >= 0.75 => Resource.Drawable.time010,
                >= 0.25 => Resource.Drawable.time005,
                _ => Resource.Drawable.Blank
            };

            return (iconId, iconId == Resource.Drawable.Blank);
        }

        private void LoadIconSearchDict()
        {
            if (_cachedResources == null) return;

            try
            {
                var germanConfiguration = new Android.Content.Res.Configuration(_cachedResources.Configuration);
                germanConfiguration.SetLocale(Java.Util.Locale.German);
                _germanCalendarResources = Android.App.Application.Context.CreateConfigurationContext(germanConfiguration).Resources;
                AddIcon(Resource.String.eventBirthday, "birthday", Resource.Drawable.timebirthday);
                AddIcon(Resource.String.eventWedding, "wedding", Resource.Drawable.timemarriage);
                AddIcon(Resource.String.eventVacation, "vacation", Resource.Drawable.timevacation);
                AddIcon(Resource.String.eventLeave, "leave", Resource.Drawable.timevacation);
                AddIcon(Resource.String.eventTravel, "travel", Resource.Drawable.timetravel);
                AddIcon(Resource.String.eventAirport, "airport", Resource.Drawable.timeflight);
                AddIcon(Resource.String.eventWorkshop, "workshop", Resource.Drawable.timemaintenance);
                AddIcon(Resource.String.eventDoctor, "doctor", Resource.Drawable.timedoctor);
                AddIcon(Resource.String.eventHospital, "hospital", Resource.Drawable.timehospital);
                AddIcon(Resource.String.eventTraining, "training", Resource.Drawable.timetraining);
                AddIcon(Resource.String.eventEat, "eat", Resource.Drawable.timelunch);
                AddIcon(Resource.String.eventLunch, "lunch", Resource.Drawable.timelunch);
                AddIcon(Resource.String.eventSports, "sports", Resource.Drawable.timetraining);
                AddIcon(Resource.String.eventCinema, "cinema", Resource.Drawable.timecinema);
                AddIcon(Resource.String.eventTheatre, "theatre", Resource.Drawable.timetheater);
                AddIcon(Resource.String.eventConcert, "concert", Resource.Drawable.timeconcert);
                AddIcon(Resource.String.eventNicholas, "nicholas", Resource.Drawable.timesanta); // ? FIXED: Resource.Drawable statt ResourceDrawable
                AddIcon(Resource.String.eventChristmasEve, "christmas eve", Resource.Drawable.timechristmas);
                AddIcon(Resource.String.eventChristmasDay, "christmas", Resource.Drawable.timechristmas);
                AddIcon(Resource.String.eventNewYearEve, "new year eve", Resource.Drawable.timesylvester);
                AddIcon(Resource.String.eventNewYear, "new year", Resource.Drawable.timenewyear);
                AddIcon(Resource.String.eventThreeKings, "three kings", Resource.Drawable.timechrist);
                AddIcon(Resource.String.eventValentineDay, "valentine", Resource.Drawable.timevalentine);
                AddIcon(Resource.String.eventCarnival, "carnival", Resource.Drawable.timecarnival);
                AddIcon(Resource.String.eventRoseMonday, "rose monday", Resource.Drawable.timecarnival);
                AddIcon(Resource.String.eventMardiGras, "mardi gras", Resource.Drawable.timecarnival);
                AddIcon(Resource.String.eventAshWednesday, "ash wednesday", Resource.Drawable.timecarnival);
                AddIcon(Resource.String.eventPalmSunday, "palm sunday", Resource.Drawable.timechrist);
                AddIcon(Resource.String.eventMaundyThursday, "maundy thursday", Resource.Drawable.timeeaster);
                AddIcon(Resource.String.eventGoodFriday, "good friday", Resource.Drawable.timeeaster);
                AddIcon(Resource.String.eventEaster, "easter", Resource.Drawable.timeeaster);
                AddIcon(Resource.String.eventEasterMonday, "easter monday", Resource.Drawable.timeeaster);
                AddIcon(Resource.String.eventMothersDay, "mothers day", Resource.Drawable.timemother);
                AddIcon(Resource.String.eventFathersDay, "fathers day", Resource.Drawable.timefather);
                AddIcon(Resource.String.eventPentecost, "pentecost", Resource.Drawable.timechrist);
                AddIcon(Resource.String.eventWhitMonday, "whit monday", Resource.Drawable.timechrist);
                AddIcon(Resource.String.eventCorpusChristi, "corpus christi", Resource.Drawable.timechrist);
                AddIcon(Resource.String.eventAscension, "ascension", Resource.Drawable.timechrist);
                AddIcon(Resource.String.eventHalloween, "halloween", Resource.Drawable.timehalloween);
                AddIcon(Resource.String.eventAllSaints, "all saints", Resource.Drawable.timechrist);
                AddIcon(Resource.String.eventReformationDay, "reformation", Resource.Drawable.timechrist);
                AddIcon(Resource.String.eventStMartin, "st martin", Resource.Drawable.timemartin);
                AddIcon(Resource.String.eventDeadSunday, "dead sunday", Resource.Drawable.timechrist);
                AddIcon(Resource.String.eventHoliday, "holiday", Resource.Drawable.timeanniversary);
                AddIcon(Resource.String.eventAnniversary, "anniversary", Resource.Drawable.timeanniversary);
                AddIcon(Resource.String.eventFirstAdvent, "first advent", Resource.Drawable.timeadvent1);
                AddIcon(Resource.String.eventSecondAdvent, "second advent", Resource.Drawable.timeadvent2);
                AddIcon(Resource.String.eventThirdAdvent, "third advent", Resource.Drawable.timeadvent3);
                AddIcon(Resource.String.eventFourthAdvent, "fourth advent", Resource.Drawable.timeadvent4);
                
                // Numbered advent days
                string adventStr = _cachedResources.GetString(Resource.String.eventAdvent)?.ToLower() ?? "advent";
                _iconSearchDict[$"1.{adventStr}"] = Resource.Drawable.timeadvent1;
                _iconSearchDict[$"1. {adventStr}"] = Resource.Drawable.timeadvent1;
                _iconSearchDict[$"2.{adventStr}"] = Resource.Drawable.timeadvent2;
                _iconSearchDict[$"2. {adventStr}"] = Resource.Drawable.timeadvent2;
                _iconSearchDict[$"3.{adventStr}"] = Resource.Drawable.timeadvent3;
                _iconSearchDict[$"3. {adventStr}"] = Resource.Drawable.timeadvent3;
                _iconSearchDict[$"4.{adventStr}"] = Resource.Drawable.timeadvent4;
                _iconSearchDict[$"4. {adventStr}"] = Resource.Drawable.timeadvent4;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void AddIcon(int stringResourceId, string fallback, int iconResource)
        {
            string searchPhrase = _cachedResources?.GetString(stringResourceId) ?? fallback;
            string germanPhrase = _germanCalendarResources?.GetString(stringResourceId) ?? fallback;
            _iconSearchDict[searchPhrase] = iconResource;
            _iconSearchDict[germanPhrase] = iconResource;
            _iconSearchDict[fallback] = iconResource;
        }

        private static void PlayClickAnimation(TextView dayView)
        {
            try
            {
                var animation = AnimationUtils.LoadAnimation(Android.App.Application.Context, Resource.Animation.bounce);
                if (animation is not null)
                {
                    dayView.Animation?.Reset();
                    dayView.StartAnimation(animation);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public int GetNextEventItemPosition(ref int nextEventDay)
        {
            var today = DateTime.Now.Date;
            int count = _album.ItemCount;
            
            for (int i = 0; i < count; i++)
            {
                if (_album[i] is { } calEvent && calEvent.EventStartDate.Date >= today)
                {
                    nextEventDay = calEvent.EventStartDate.Date.Day;
                    return i;
                }
            }
            
            return -1;
        }

        public int GetPositionForDate(DateTime forDate)
        {
            var searchDate = forDate.Date;
            int count = _album.ItemCount;
            
            for (int i = 0; i < count; i++)
            {
                if (_album[i]?.EventStartDate.Date >= searchDate)
                {
                    return i;
                }
            }
            
            return -1;
        }

        public string GetCalendarEventID(int position) => _album[position]?.CalendarEventID ?? string.Empty;
        
        private void OnClick(int position) => ItemClick?.Invoke(this, position);

        public CalendarEventAlbum GetAlbum() => _album;
        
        public CalendarEvent? GetItem(int i) => _album[i];
    }

    public sealed class CalendarDiffCallback(List<CalendarEvent> oldList, List<CalendarEvent> newList) : DiffUtil.Callback
    {
        private readonly List<CalendarEvent> _oldList = oldList ?? [];
        private readonly List<CalendarEvent> _newList = newList ?? [];

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            if ((uint)oldItemPosition >= (uint)_oldList.Count || (uint)newItemPosition >= (uint)_newList.Count)
                return false;

            var oldItem = _oldList[oldItemPosition];
            var newItem = _newList[newItemPosition];

            return oldItem.EventStartDate == newItem.EventStartDate 
                && oldItem.EventEndDate == newItem.EventEndDate 
                && oldItem.EventTitle == newItem.EventTitle;
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            if ((uint)oldItemPosition >= (uint)_oldList.Count || (uint)newItemPosition >= (uint)_newList.Count)
                return false;

            var oldItem = _oldList[oldItemPosition];
            var newItem = _newList[newItemPosition];

            return oldItem.CalendarEventID == newItem.CalendarEventID
                && oldItem.EventStartDate == newItem.EventStartDate
                && oldItem.EventEndDate == newItem.EventEndDate
                && oldItem.EventTitle == newItem.EventTitle
                && oldItem.EventLocation == newItem.EventLocation
                && oldItem.EventDescription == newItem.EventDescription
                && oldItem.EventAllDay == newItem.EventAllDay;
        }
    }

    public sealed class CalendarEventViewHolder : RecyclerView.ViewHolder
    {
        public CardView CalendarCardView { get; }
        public FrameLayout CalendarImageFrame { get; }
        public LinearLayout CalendarDateRow { get; }
        public LinearLayout CalendarEventRow { get; }
        public TextView DateHint { get; }
        public TextView Date { get; }
        public TextView Time { get; }
        public TextView Title { get; }
        public TextView Location { get; }
        public ImageView ImageTime { get; }
        public ImageView ImageClock { get; }

        public CalendarEventViewHolder(View itemView, Action<int> listener) : base(itemView)
        {
            CalendarCardView = itemView.FindViewById<CardView>(Resource.Id.cardViewCalender)!;
            CalendarImageFrame = itemView.FindViewById<FrameLayout>(Resource.Id.frameLayoutCalendarImage)!;
            CalendarDateRow = itemView.FindViewById<LinearLayout>(Resource.Id.linearLayoutCalenderDateRow)!;
            CalendarEventRow = itemView.FindViewById<LinearLayout>(Resource.Id.linearLayoutCalenderEventRow)!;
            DateHint = itemView.FindViewById<TextView>(Resource.Id.CalendarDateHint)!;
            Date = itemView.FindViewById<TextView>(Resource.Id.CalendarDate)!;
            Time = itemView.FindViewById<TextView>(Resource.Id.textViewCalendarTime)!;
            Title = itemView.FindViewById<TextView>(Resource.Id.textViewCalendarTitle)!;
            Location = itemView.FindViewById<TextView>(Resource.Id.textViewCalendarLocation)!;
            ImageTime = itemView.FindViewById<ImageView>(Resource.Id.imageViewCalendarImageTime)!;
            ImageClock = itemView.FindViewById<ImageView>(Resource.Id.imageViewCalendarImageClock)!;
            
            itemView.Click += (_, _) => listener(LayoutPosition);
        }
    }
}
