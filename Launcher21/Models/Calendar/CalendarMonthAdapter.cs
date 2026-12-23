using Android.OS;
using Android.Views;
using Android.Views.Animations;
using AndroidX.CardView.Widget;
using AndroidX.RecyclerView.Widget;
using Launcher21.Helpers;

namespace Launcher21.Models.Calendar
{
    public sealed class CalendarMonth(int year, int month, int firstWeekDay, int numDays)
    {
        // Adjust Sunday from 0 to 7 to match Monday=1...Sunday=7
        public int Year { get; } = year;
        public int Month { get; } = month;
        public int FirstWeekDay { get; } = firstWeekDay == 0 ? 7 : firstWeekDay;
        public int NumDays { get; } = numDays;

        public bool Equals(CalendarMonth? other) =>
            other is not null &&
            Year == other.Year &&
            Month == other.Month &&
            FirstWeekDay == other.FirstWeekDay &&
            NumDays == other.NumDays;
    }

    public sealed class CalendarMonthAlbum : IDisposable
    {
        public event EventHandler<bool>? DataLoaded;
        public event EventHandler<int>? DataCleared;
        
        // ? RACE CONDITION FIX: Lock für thread-sichere List-Zugriffe
        private readonly Lock _listLock = new();
        
        private List<CalendarMonth> _items = [];  // ? FIX: readonly entfernt für atomare Ersetzung
        private bool _isDisposed;

        public async Task DataLoad(int monthToPast = 3, int monthToFuture = 12)
        {
            await Task.Run(() =>
            {
                try
                {
                    var newItems = GenerateMonths(-monthToPast, monthToFuture);
                    
                    // ? RACE CONDITION FIX: Atomare List-Ersetzung unter Lock
                    int itemsToRemove;
                    lock (_listLock)
                    {
                        itemsToRemove = _items.Count;
                        
                        // Atomare Ersetzung statt ClearItems + Add
                        _items = newItems;
                    }
                    
                    // Events NACH dem Lock feuern
                    if (itemsToRemove > 0)
                    {
                        DataCleared?.Invoke(this, itemsToRemove);
                    }
                    
                    DataLoaded?.Invoke(this, _items.Count > 0);
                }
                catch (Exception)
                {
                    DataLoaded?.Invoke(this, false);
                }
            });
        }

        private static List<CalendarMonth> GenerateMonths(int startOffset, int endOffset)
        {
            int capacity = endOffset - startOffset + 1;
            var months = new List<CalendarMonth>(capacity);
            var today = DateTime.Now;
            
            for (int i = startOffset; i <= endOffset; i++)
            {
                var date = today.AddMonths(i);
                int year = date.Year;
                int month = date.Month;
                var firstOfMonth = new DateTime(year, month, 1);
                
                months.Add(new CalendarMonth(
                    year,
                    month,
                    (int)firstOfMonth.DayOfWeek,
                    DateTime.DaysInMonth(year, month)));
            }

            return months;
        }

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
        
        public List<CalendarMonth> GetItems()
        {
            lock (_listLock)
            {
                return [.. _items];
            }
        }

        public DateTime DateStart()
        {
            lock (_listLock)
            {
                return _items.Count > 0 ? new DateTime(_items[0].Year, _items[0].Month, 1) : DateTime.MinValue;
            }
        }

        public DateTime DateEnd()
        {
            lock (_listLock)
            {
                return _items.Count > 0 
                    ? new DateTime(_items[^1].Year, _items[^1].Month, _items[^1].NumDays) 
                    : DateTime.MaxValue;
            }
        }

        public int GetPositionForDate(DateTime date)
        {
            lock (_listLock)
            {
                int year = date.Year;
                int month = date.Month;
                
                for (int i = 0; i < _items.Count; i++)
                {
                    var item = _items[i];
                    if (item.Year == year && item.Month == month)
                        return i;
                }
                return 0;
            }
        }

        public DateTime GetDateForPosition(int position)
        {
            lock (_listLock)
            {
                return (uint)position < (uint)_items.Count 
                    ? new DateTime(_items[position].Year, _items[position].Month, 1) 
                    : DateTime.MinValue;
            }
        }

        // ? RACE CONDITION FIX: Thread-sicherer Indexer
        public CalendarMonth? this[int i]
        {
            get
            {
                lock (_listLock)
                {
                    return (uint)i < (uint)_items.Count ? _items[i] : null;
                }
            }
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            
            lock (_listLock)
            {
                _items.Clear();
            }
            
            _isDisposed = true;
            
            GC.SuppressFinalize(this);
        }
    }

    public sealed class CalendarMonthAlbumAdapter : RecyclerView.Adapter, IDisposable
    {
        private const int RecyclerViewCacheSize = 10;
        private const int ExpectedMaxSecondsForDataLoad = 1;
        private const int DaysInCalendarGrid = 42; // 6 weeks * 7 days
        private const int ColorResetDelayMs = 4000;

        public event EventHandler<bool>? DataSet;
        public event EventHandler<DateTime>? DateSelected;

        private readonly RecyclerViewDataManager _dataManager;
        private readonly CalendarMonthAlbum _dataAlbum;
        private readonly List<CalendarMonth> _dataListLastSet = [];
        private readonly int _numCards;
        private readonly Handler _mainHandler;
        
        private CalendarEventAlbum? _eventAlbum;
        private CardSize _cardSize = new();
        private HashSet<DateTime>? _eventDatesCache;
        private bool _isDisposed;

        public CalendarMonthAlbumAdapter(Activity contextActivity, RecyclerView recyclerView, int numCards = 1)
        {
            _numCards = numCards;
            _dataAlbum = new CalendarMonthAlbum();
            HasStableIds = true;
            _dataManager = new RecyclerViewDataManager(
                contextActivity, 
                recyclerView, 
                this, 
                RecyclerViewCacheSize, 
                ExpectedMaxSecondsForDataLoad);
            _mainHandler = new Handler(Looper.MainLooper!);

            SubscribeToEvents();
        }

        private void SubscribeToEvents()
        {
            _dataManager.DataSet += OnDataManagerDataSet;
            _dataAlbum.DataLoaded += OnDataLoadFinished;
            _dataAlbum.DataCleared += OnDataCleared;
        }

        private void UnsubscribeFromEvents()
        {
            _dataManager.DataSet -= OnDataManagerDataSet;
            _dataAlbum.DataLoaded -= OnDataLoadFinished;
            _dataAlbum.DataCleared -= OnDataCleared;
        }

        public new void Dispose()
        {
            if (_isDisposed) return;

            UnsubscribeFromEvents();
            _dataManager.Dispose();
            _dataAlbum.Dispose();
            _dataListLastSet.Clear();
            _eventDatesCache?.Clear();
            
            _isDisposed = true;
            base.Dispose();
            
            GC.SuppressFinalize(this);
        }

        public override int ItemCount => _dataAlbum.ItemCount;

        public override long GetItemId(int position)
        {
            var month = _dataAlbum[position];
            return month is not null ? month.Year * 100L + month.Month : RecyclerView.NoId;
        }

        public async void DataLoad(CalendarEventAlbum eventAlbum, int monthToPast = 3, int monthToFuture = 12)
        {
            _dataManager.StartDataLoad();
            _eventAlbum = eventAlbum;
            BuildEventCache();
            
            if (_dataAlbum.ItemCount > 0)
            {
                _dataListLastSet.Clear();
                _dataListLastSet.AddRange(_dataAlbum.GetItems());
            }
            
            await _dataAlbum.DataLoad(monthToPast, monthToFuture);
        }

        private void BuildEventCache()
        {
            var events = _eventAlbum?.GetItems();
            if (events is not { Count: > 0 })
            {
                _eventDatesCache = null;
                return;
            }

            _eventDatesCache = [.. events.Select(e => e.EventStartDate.Date)];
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
            }, "CalendarMonthAlbumAdapter.OnDataLoadFinished");
        }

        private void OnDataCleared(object? sender, int removedItems)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                _dataManager.ClearViewPool();
            }, "CalendarMonthAlbumAdapter.OnDataCleared");
        }

        private void OnDataManagerDataSet(object? sender, bool success)
            => DataSet?.Invoke(this, success);

        private void CheckDataDiff()
        {
            var diffResult = DiffUtil.CalculateDiff(
                new MonthCalenderDiffCallback(_dataListLastSet, _dataAlbum.GetItems()));
            
            _dataListLastSet.Clear();
            _dataListLastSet.AddRange(_dataAlbum.GetItems());
            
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
            // Only re-layout/redraw - do NOT scroll. ForceRecyclerViewRefresh would call
            // ScrollBy on the month grid which triggers MonthScrolled and consequently
            // shifts the events list to a stale past date.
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
                int width = _dataManager.RecyclerView.Width;
                int height = _dataManager.RecyclerView.Height;
                
                if (width == 0 || height == 0)
                {
                    var refSize = AppDimension.GetReferenceRecyclerViewSize();
                    width = refSize.Width;
                    height = refSize.Height;
                }

                return new CardSize(
                    new Android.Util.Size(width, height),
                    _numCards,
                    cardStyleNumber: 3,
                    resizeAllowed: true);
            }
            catch (Exception)
            {
                return new CardSize();
            }
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var itemView = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.InfoCalendarMonthCard, parent, false)!;
            return new CalendarMonthViewHolder(itemView, OnDayClick);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not CalendarMonthViewHolder vh || _dataAlbum[position] is not { } month)
                return;

            vh.CalendarMonthCardView.LayoutParameters!.Height = _cardSize.CardHeight;
            AppLayout.AppLayoutApply(vh.CalendarMonthCardView);
            AppLayout.SetCardViewStyle(vh.CalendarMonthCardView, tileSize: Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));

            var culture = System.Globalization.CultureInfo.CurrentCulture;
            BindMonthHeader(vh, month);
            BindWeekdays(vh, culture);
            BindDays(vh, month, culture);
        }

        private static void BindMonthHeader(CalendarMonthViewHolder vh, CalendarMonth month)
        {
            var date = new DateTime(month.Year, month.Month, 1);
            vh.MonthName.Text = $"{date:MMMM} {month.Year}";
            AppLayout.SetTextViewStyle(vh.MonthName);
        }

        private static void BindWeekdays(CalendarMonthViewHolder vh, System.Globalization.CultureInfo culture)
        {
            var names = CalendarWeekLayout.WeekdayNames(culture);
            for (int i = 0; i < vh.WeekDaysTextViews.Count; i++)
            {
                var weekdayView = vh.WeekDaysTextViews[i];
                weekdayView.Text = names[i];
                AppLayout.SetTextViewStyle(weekdayView);
            }
        }

        private void BindDays(CalendarMonthViewHolder vh, CalendarMonth month, System.Globalization.CultureInfo culture)
        {
            int dayIndex = 0;
            int year = month.Year;
            int monthNum = month.Month;
            var today = DateTime.Now.Date;
            var daysViews = vh.DaysTextViews;

            // Hide days before the first day of month
            int firstWeekDay = CalendarWeekLayout.FirstDayOffset(new DateTime(year, monthNum, 1), culture);
            for (int i = 0; i < firstWeekDay; i++)
            {
                SetDayInvisible(daysViews[dayIndex++]);
            }

            // Show actual days of the month
            for (int day = 1; day <= month.NumDays; day++)
            {
                var date = new DateTime(year, monthNum, day);
                bool hasEvent = _eventDatesCache?.Contains(date) ?? false;
                bool isToday = date == today;
                
                SetDayVisible(daysViews[dayIndex++], day, date, hasEvent, isToday);
            }

            // Hide remaining cells
            while (dayIndex < DaysInCalendarGrid)
            {
                SetDayInvisible(daysViews[dayIndex++]);
            }
        }

        private static void SetDayInvisible(TextView dayView)
        {
            dayView.Visibility = ViewStates.Invisible;
            dayView.Tag = string.Empty;
        }

        private static void SetDayVisible(TextView dayView, int dayNumber, DateTime date, bool hasEvent, bool isToday)
        {
            dayView.Visibility = ViewStates.Visible;
            dayView.Text = dayNumber.ToString();
            AppLayout.SetTextViewStyle(dayView);

            if (isToday)
            {
                dayView.SetBackgroundResource(Resource.Drawable.circle);
                dayView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorAccent);
            }
            else
            {
                dayView.SetBackgroundResource(0);
                dayView.SetTextColor(hasEvent ? AppLayout.AppStyle!.ColorText : AppLayout.AppStyle!.ColorSubText);
            }

            dayView.Tag = $"{(hasEvent ? '1' : '0')}|{date:yyyy-MM-dd}";
        }

        private void OnDayClick(TextView dayView, int position)
        {
            var tag = dayView.Tag?.ToString();
            if (string.IsNullOrEmpty(tag))
                return;

            try
            {
                int separatorIndex = tag.IndexOf('|');
                if (separatorIndex <= 0) return;

                var selectedDate = DateTime.Parse(tag.AsSpan(separatorIndex + 1));
                DateSelected?.Invoke(this, selectedDate);

                bool hasEvent = tag[0] == '1';
                AnimateDaySelection(dayView, selectedDate, hasEvent);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void AnimateDaySelection(TextView dayView, DateTime selectedDate, bool hasEvent)
        {
            bool isToday = selectedDate == DateTime.Now.Date;

            // Set temporary color
            dayView.SetTextColor(isToday 
                ? AppLayout.AppStyle!.ColorBackground 
                : AppLayout.AppStyle!.ColorAccent);

            // Reset to default color after delay
            var defaultColor = (hasEvent || isToday) 
                ? AppLayout.AppStyle!.ColorText 
                : AppLayout.AppStyle!.ColorSubText;
            
            _mainHandler.PostDelayed(() =>
            {
                try
                {
                    dayView.SetTextColor(defaultColor);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, ColorResetDelayMs);

            PlayClickAnimation(dayView);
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

        public DateTime DateStart() => _dataAlbum.DateStart();
        public DateTime DateEnd() => _dataAlbum.DateEnd();
        public int GetPositionForDate(DateTime date) => _dataAlbum.GetPositionForDate(date);
        public DateTime GetDateForPosition(int position) => _dataAlbum.GetDateForPosition(position);
        public CalendarMonth? GetItem(int i) => _dataAlbum[i];
    }

    public sealed class MonthCalenderDiffCallback(List<CalendarMonth> oldList, List<CalendarMonth> newList) : DiffUtil.Callback
    {
        private readonly List<CalendarMonth> _oldList = oldList ?? [];
        private readonly List<CalendarMonth> _newList = newList ?? [];

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            if ((uint)oldItemPosition >= (uint)_oldList.Count || (uint)newItemPosition >= (uint)_newList.Count)
                return false;

            try
            {
                var oldItem = _oldList[oldItemPosition];
                var newItem = _newList[newItemPosition];
                
                return oldItem.Year == newItem.Year && oldItem.Month == newItem.Month;
            }
            catch (Exception)
            {
                return true;
            }
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            if ((uint)oldItemPosition >= (uint)_oldList.Count || (uint)newItemPosition >= (uint)_newList.Count)
                return false;

            try
            {
                return _oldList[oldItemPosition].Equals(_newList[newItemPosition]);
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    public sealed class CalendarMonthViewHolder : RecyclerView.ViewHolder
    {
        public CardView CalendarMonthCardView { get; }
        public TextView MonthName { get; }
        public List<TextView> WeekDaysTextViews { get; }
        public List<TextView> DaysTextViews { get; }

        public CalendarMonthViewHolder(View itemView, Action<TextView, int> listener) : base(itemView)
        {
            CalendarMonthCardView = itemView.FindViewById<CardView>(Resource.Id.cardViewCalendarMonth)!;
            MonthName = itemView.FindViewById<TextView>(Resource.Id.textViewCalendarMonthMonth)!;

            WeekDaysTextViews = LoadTextViews(itemView, "textViewCalendarMonthWeekday", 7);
            DaysTextViews = LoadTextViews(itemView, "textViewCalendarMonthDay", 42);

            foreach (var dayView in DaysTextViews)
            {
                dayView.Click += (_, _) => listener(dayView, LayoutPosition);
            }
        }

        private static List<TextView> LoadTextViews(View itemView, string baseId, int count)
        {
            var views = new List<TextView>(count);
            var context = itemView.Context!;
            var resources = context.Resources!;
            var packageName = context.PackageName;
            
            for (int i = 1; i <= count; i++)
            {
                int resourceId = resources.GetIdentifier($"{baseId}{i}", "id", packageName);
                
                if (resourceId != 0 && itemView.FindViewById<TextView>(resourceId) is { } textView)
                {
                    views.Add(textView);
                }
            }

            return views;
        }
    }
}
