using Android.OS;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using Launcher21.Helpers; // ADD THIS IMPORT

namespace Launcher21
{
    /// <summary>
    /// Manages weather data collection and filtering for RecyclerView adapters.
    /// </summary>
    public sealed class WeatherAlbum : IDisposable
    {
        private const int MaxCacheAge = 60; // ? FIX: Changed from 5 to 60 minutes to match DataPoolWeather hourly updates
        
        public event EventHandler<bool>? DataLoaded;
        public event EventHandler<int>? DataCleared;
        public event EventHandler<int>? ElementRemoved;
#pragma warning disable CS0067 // Event is never used
        public event EventHandler<int>? ElementChanged;
#pragma warning restore CS0067

        private List<Weather> _listItems = [];
        private int _weatherDay = -1;
        private DateTime _dataLastUpdate = DateTime.MinValue;
        private bool _dataRequested;
        private bool _disposed;

        public WeatherAlbum()
        {
            DataPoolWeather.InitFinished += WeatherDataPool_InitFinished;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            try
            {
                DataPoolWeather.InitFinished -= WeatherDataPool_InitFinished;
                _listItems.Clear();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                _disposed = true;
            }
        }

        /// <summary>
        /// Loads weather data with optional filtering by day.
        /// </summary>
        /// <param name="forceReload">Force reload from API</param>
        /// <param name="weatherDay">
        /// -3: current weather only, -2: all except current, -1: all, 
        /// 0+: specific day details (1=today, 2=tomorrow, etc.)
        /// </param>
        public void DataLoad(bool forceReload = false, int weatherDay = -1)
        {
            if (_disposed)
            {
                DataLoaded?.Invoke(this, false);
                return;
            }

            try
            {
                _dataRequested = false;
                _weatherDay = weatherDay;

                // Check if DataPool has newer data than our cache
                bool dataPoolHasNewerData = DataPoolWeather.UpdateLastTime > _dataLastUpdate;

                bool needsRefresh = forceReload ||
                                  _listItems.Count == 0 ||
                                  dataPoolHasNewerData ||
                                  _dataLastUpdate.AddMinutes(MaxCacheAge) < DateTime.Now;

                if (needsRefresh)
                {
                    _dataRequested = true;

                    DataPoolHelper.InitOnBackgroundThread(
                        forceInit => DataPoolWeather.Init(forceInit),
                        forceInit: forceReload,
                        poolName: "WeatherPool"
                    );
                }
                else if (DataPoolWeather.IsInitialized)
                {
                    DataGet(_weatherDay);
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

        public int ItemCount => _disposed ? 0 : _listItems.Count;

        private void WeatherDataPool_InitFinished(object? sender, DataPoolInitEventArgs e)
        {
            if (_disposed || !_dataRequested)
                return;

            try
            {
                if (e.Success)
                {
                    _dataRequested = false;
                    if (e.DataChanged || e.LastUpdate > _dataLastUpdate)
                    {
                        _dataLastUpdate = DateTime.Now;
                        DataGet(_weatherDay);
                    }
                    else if (DataPoolWeather.IsInitialized)
                    {
                        // Pool already has data from a previous run – fetch it directly.
                        DataGet(_weatherDay);
                    }
                    else
                    {
                        DataLoaded?.Invoke(this, false);
                    }
                }
                // else: Init() was blocked by semaphore (another Init still running).
                // Keep _dataRequested = true so the next InitFinished event is processed.
            }
            catch (Exception)
            {
                _dataRequested = false;
                DataLoaded?.Invoke(this, false);
            }
        }

        private void DataGet(int weatherDay = -1)
        {
            if (_disposed)
            {
                DataLoaded?.Invoke(this, false);
                return;
            }

            try
            {
                var newListItems = DataPoolWeather.GetWeather();

                // Filterte Liste berechnen, dann atomar ersetzen
                var filteredItems = newListItems.Count > 0
                    ? FilterWeatherData(newListItems, weatherDay).ToList()
                    : [];

                int itemsToRemove = _listItems.Count;
                _listItems = filteredItems;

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

        private static IEnumerable<Weather> FilterWeatherData(List<Weather> items, int weatherDay)
        {
            return weatherDay switch
            {
                >= 0 => GetDetailsForDay(items, weatherDay),
                -2 => items.Where(x => !x.IsCurrentWeather),
                -3 => GetCurrentWeatherOnly(items),
                _ => items
            };
        }

        private static IEnumerable<Weather> GetDetailsForDay(List<Weather> items, int weatherDay)
        {
            var dayWeather = items.FirstOrDefault(x => x.WeatherDay == weatherDay && !x.IsCurrentWeather);
            return dayWeather?.Details ?? [];
        }

        private static IEnumerable<Weather> GetCurrentWeatherOnly(List<Weather> items)
        {
            var current = items.FirstOrDefault(x => x.IsCurrentWeather);
            return current != null ? [current] : [];
        }

        public List<Weather> GetItems() => _disposed ? [] : [.. _listItems];

        public void RemoveItem(int position)
        {
            if (_disposed || position < 0 || position >= _listItems.Count)
                return;

            try
            {
                _listItems.RemoveAt(position);
                ElementRemoved?.Invoke(this, position);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public Weather? this[int i] => !_disposed && i >= 0 && i < _listItems.Count ? _listItems[i] : null;
    }

    /// <summary>
    /// Base adapter with common functionality for weather RecyclerViews.
    /// </summary>
    public abstract class WeatherAdapterBase : RecyclerView.Adapter, IDisposable
    {
        protected const int RecyclerViewCacheSize = 10;
        protected const int ExpectedMaxSecondsForDataLoad = 5;

        protected static void ApplyTileStyle(FrameLayout tile, NeoRectView shape, int tileSize)
        {
            int halfGap = AppLayout.AppStyle!.CardMargin / 2;
            tile.SetPadding(halfGap, halfGap, halfGap, halfGap);
            AppLayout.SetNeoShapeStyle(shape, AppLayout.AppStyle.CardColorBackground, false, tileSize);
        }
        
        public event EventHandler<bool>? DataSet;
        public event EventHandler<int>? ItemClick;

        protected readonly RecyclerViewDataManager _recyclerViewDataManager;
        protected readonly WeatherAlbum _dataAlbum;
        protected CardSize _cardSize = new();
        protected List<Weather> _dataListLastSet = [];
        protected bool _disposed;

        protected WeatherAdapterBase(Activity contextActivity, RecyclerView recyclerView)
        {
            _dataAlbum = new WeatherAlbum();
            HasStableIds = true;
            _recyclerViewDataManager = new RecyclerViewDataManager(
                contextActivity, recyclerView, this, RecyclerViewCacheSize, ExpectedMaxSecondsForDataLoad);

            SubscribeToEvents();
        }

        private void SubscribeToEvents()
        {
            _recyclerViewDataManager.DataSet += DataManagerDataSet;
            _dataAlbum.DataLoaded += DataLoadFinished;
            _dataAlbum.DataCleared += DataCleared;
            _dataAlbum.ElementChanged += ItemChanged;
            _dataAlbum.ElementRemoved += ItemRemoved;
        }

        public new virtual void Dispose()
        {
            if (_disposed)
                return;

            try
            {
                UnsubscribeFromEvents();
                _recyclerViewDataManager.Dispose();
                _dataAlbum.Dispose();
                _dataListLastSet.Clear();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                _disposed = true;
            }
        }

        private void UnsubscribeFromEvents()
        {
            _recyclerViewDataManager.DataSet -= DataManagerDataSet;
            _dataAlbum.DataLoaded -= DataLoadFinished;
            _dataAlbum.DataCleared -= DataCleared;
            _dataAlbum.ElementChanged -= ItemChanged;
            _dataAlbum.ElementRemoved -= ItemRemoved;
        }

        public override int ItemCount => _disposed ? 0 : _dataAlbum?.ItemCount ?? 0;

        public override long GetItemId(int position)
            => _dataAlbum?[position]?.WeatherID ?? RecyclerView.NoId;

        public Weather? GetItem(int position) => _dataAlbum?[position];

        protected void DataLoadFinished(object? sender, bool success)
        {
            if (_disposed)
                return;

            TaskTracker.RunOnUiThread(() =>
            {
                try
                {
                    if (success)
                    {
                        CheckDataDiff();

                        _recyclerViewDataManager.WhenLayoutReady(() =>
                        {
                            _cardSize = GetCardSize();
                            _recyclerViewDataManager.SetData(_cardSize, success);
                        });
                    }
                    else
                    {
                        DataSet?.Invoke(this, false);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, "WeatherAdapterBase.DataLoadFinished");
        }

        protected void DataCleared(object? sender, int removedItems)
        {
            if (_disposed)
                return;

            TaskTracker.RunOnUiThread(() =>
            {
                try
                {
                    _recyclerViewDataManager.ClearViewPool();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }, "WeatherAdapterBase.DataCleared");
        }

        protected void ItemChanged(object? sender, int changedItem)
        {
            if (_disposed)
                return;

            _recyclerViewDataManager.RecyclerView.Post(() =>
            {
                try
                {
                    NotifyItemChanged(changedItem);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        protected void ItemRemoved(object? sender, int removedItem)
        {
            if (_disposed)
                return;

            _recyclerViewDataManager.RecyclerView.Post(() =>
            {
                try
                {
                    NotifyItemRemoved(removedItem);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        protected void DataManagerDataSet(object? sender, bool success)
        {
            if (_disposed)
                return;

            DataSet?.Invoke(this, success);
        }

        protected void CheckDataDiff()
        {
            if (_disposed)
                return;

            try
            {
                var items = _dataAlbum.GetItems();
                int count = Math.Min(items.Count, RecyclerViewCacheSize * 2);
                List<Weather> currentList = items.Take(count).ToList();
                
                var diffResult = DiffUtil.CalculateDiff(new WeatherDiffCallback(_dataListLastSet, currentList));
                _dataListLastSet = currentList;
                diffResult.DispatchUpdatesTo(this);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void RecyclerViewReload(bool dataChanged = false, int jumpToPosition = -1)
        {
            if (_disposed)
                return;

            try
            {
                _cardSize = GetCardSize();
                _recyclerViewDataManager.Reload(_cardSize, dataChanged, jumpToPosition);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Erzwingt Re-Layout der RecyclerView wenn der View wieder sichtbar wird.
        /// </summary>
        public void EnsureItemsVisible()
        {
            if (_disposed) return;
            _recyclerViewDataManager.RecyclerView.Post(() => _recyclerViewDataManager.ForceRecyclerViewRefresh());
        }

        protected abstract CardSize GetCardSize();

        protected void OnClick(int position)
        {
            if (!_disposed)
                ItemClick?.Invoke(this, position);
        }
    }

    /// <summary>
    /// Adapter for detailed hourly weather forecast.
    /// </summary>
    public sealed class WeatherDayDetailsAlbumAdapter : WeatherAdapterBase
    {
        private readonly int _weatherDay;
        private readonly bool _showCondition;
        private readonly bool _showRainWind;
        
        private static readonly Lazy<string> _noRainText = new(() => 
            Android.App.Application.Context?.Resources?.GetString(Resource.String.NoRain) ?? "No Rain");

        public WeatherDayDetailsAlbumAdapter(
            Activity contextActivity, 
            RecyclerView recyclerView, 
            int weatherDay = -1, 
            bool showCondition = false, 
            bool showRainWind = false)
            : base(contextActivity, recyclerView)
        {
            _weatherDay = weatherDay;
            _showCondition = showCondition;
            _showRainWind = showRainWind;
        }

        public void DataLoad()
        {
            if (_disposed)
                return;

            try
            {
                _recyclerViewDataManager.StartDataLoad();
                
                if (_dataAlbum.ItemCount > 0)
                {
                    var items = _dataAlbum.GetItems();
                    _dataListLastSet = items.Take(RecyclerViewCacheSize * 2).ToList();
                }

                _dataAlbum.DataLoad(false, _weatherDay);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        protected override CardSize GetCardSize()
        {
            try
            {
                var recyclerView = _recyclerViewDataManager.RecyclerView;
                if (recyclerView is null)
                    return new CardSize();

                var size = new System.Drawing.Size(recyclerView.Width, recyclerView.Height);

                if (size.Width == 0 || size.Height == 0)
                {
                    if (AppLayout.AppSize is not null)
                    {
                    size = AppDimension.GetReferenceRecyclerViewSize();
                    }
                }

                return new CardSize(
                    new Android.Util.Size(recyclerView.Width, recyclerView.Height),
                    _dataAlbum.ItemCount, 3, false, 2, 4, 2, new Android.Util.Size(2, 4));
            }
            catch (Exception)
            {
                return new CardSize();
            }
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            try
            {
                var itemView = LayoutInflater.From(parent.Context)!
                    .Inflate(Resource.Layout.InfoWeatherCard, parent, false)!;
                return new WeatherViewHolder(itemView, OnClick);
            }
            catch (Exception)
            {
                return null!;
            }
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (_disposed || holder is not WeatherViewHolder vh || _dataAlbum[position] is not { } item)
                return;

            try
            {
                BindWeatherCard(vh, item);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void BindWeatherCard(WeatherViewHolder vh, Weather item)
        {
            // Set card dimensions
            if (_cardSize.CardHeight > 0)
            {
                vh.WeatherCard.LayoutParameters!.Height = _cardSize.CardHeight;
            }

            // Apply styles
            ApplyStyles(vh, Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));

            // Set basic weather data
            vh.HeaderTime.Text = item.WeatherDateTextShort;
            vh.ImageMain.SetImageResource(DataPoolWeather.GetWeatherIconResource(
                item.WeatherNumber, item.IsDaylightTime));
            vh.Temp.Text = $"{item.Temp}{item.TempUnit}";

            // Optional condition display
            vh.Condition.Visibility = _showCondition ? ViewStates.Visible : ViewStates.Gone;
            if (_showCondition)
            {
                vh.Condition.Text = item.Description;
            }

            // Without condition the icon uses the full height of the upper area
            if (vh.ImageMain.LayoutParameters is AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams lp)
            {
                int topToBottom = _showCondition ? Resource.Id.guideWeatherCardRow : AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.Unset;
                int topToTop = _showCondition ? AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.Unset : AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams.ParentId;
                if (lp.TopToBottom != topToBottom || lp.TopToTop != topToTop)
                {
                    lp.TopToBottom = topToBottom;
                    lp.TopToTop = topToTop;
                    vh.ImageMain.LayoutParameters = lp;
                }
            }

            // Optional rain/wind display
            vh.LinearLayoutRainWind.Visibility = _showRainWind ? ViewStates.Visible : ViewStates.Gone;
            if (_showRainWind)
            {
                BindRainWindData(vh, item);
            }
        }

        private static void ApplyStyles(WeatherViewHolder vh, int tileSize = 0)
        {
            ApplyTileStyle(vh.WeatherCard, vh.WeatherShape, tileSize);
            AppLayout.SetTextViewStyle(vh.HeaderTime);
            AppLayout.SetTextViewStyle(vh.Temp);
            AppLayout.SetTextViewStyle(vh.Condition);
            AppLayout.SetTextViewStyle(vh.TextRainDrop);
            AppLayout.SetTextViewStyle(vh.TextWind);

            if (AppLayout.AppStyle is not null)
            {
            var textColor = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
            vh.ImageRainDrop.ImageTintList = textColor;
            vh.ImageWind.ImageTintList = textColor;
            }
        }

        private void BindRainWindData(WeatherViewHolder vh, Weather item)
        {
            vh.TextRainDrop.Text = item.Rain == 0
                ? _noRainText.Value
                : $"{WeatherValueFormatter.Rain(item.Rain, System.Globalization.CultureInfo.CurrentCulture)} {item.RainUnit}";

            SetRaindropImage(vh.ImageRainDrop, item.Rain);
            vh.TextWind.Text = $"{item.Wind} {item.WindUnit}";
            SetWindImage(vh.ImageWind, item.Wind);
        }

        public static void SetRaindropImage(ImageView? view, double rainVolume)
        {
            if (view is null)
                return;

            try
            {
                double mmPerHour = UnitsService.GetUnitSystem() == UnitsService.UnitSystemImperial
                    ? rainVolume / 0.0393701
                    : rainVolume;

                int resourceId = mmPerHour switch
                {
                    <= 0 => Resource.Drawable.rain000,
                    < 0.1 => Resource.Drawable.rain010,
                    < 0.3 => Resource.Drawable.rain020,
                    < 0.5 => Resource.Drawable.rain030,
                    < 0.7 => Resource.Drawable.rain040,
                    < 1 => Resource.Drawable.rain050,
                    < 2.5 => Resource.Drawable.rain060,
                    < 5 => Resource.Drawable.rain070,
                    < 15 => Resource.Drawable.rain080,
                    < 25 => Resource.Drawable.rain090,
                    _ => Resource.Drawable.rain100
                };
                
                view.SetImageResource(resourceId);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static void SetWindImage(ImageView? view, double windSpeed)
        {
            if (view is not null)
            {
                try
                {
                    view.SetImageResource(Resource.Drawable.wind);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }
    }

    /// <summary>
    /// Adapter for daily weather forecast overview.
    /// </summary>
    public sealed class WeatherDayAlbumAdapter : WeatherAdapterBase
    {
        public WeatherDayAlbumAdapter(Activity contextActivity, RecyclerView recyclerView)
            : base(contextActivity, recyclerView)
        {
        }

        public void DataLoad(bool forceReload = false, bool userInteraction = false)
        {
            if (_disposed)
                return;

            try
            {
                _recyclerViewDataManager.StartDataLoad();
                
                if (_dataAlbum.ItemCount > 0)
                {
                    var items = _dataAlbum.GetItems();
                    _dataListLastSet = items.Take(RecyclerViewCacheSize * 2).ToList();
                }

                _dataAlbum.DataLoad(forceReload, -2);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        protected override CardSize GetCardSize()
        {
            try
            {
                var recyclerView = _recyclerViewDataManager.RecyclerView;
                if (recyclerView is null)
                    return new CardSize();

                var size = new System.Drawing.Size(recyclerView.Width, recyclerView.Height);

                if (size.Width == 0 || size.Height == 0)
                {
                    if (AppLayout.AppSize is null)
                        return new CardSize();

                    size = AppDimension.GetReferenceRecyclerViewSize();
                }

                return new CardSize(
                    new Android.Util.Size(recyclerView.Width, recyclerView.Height),
                    _dataAlbum.ItemCount, 3, false, 4, 1, 4, new Android.Util.Size(4, 1));
            }
            catch (Exception)
            {
                return new CardSize();
            }
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            try
            {
                var itemView = LayoutInflater.From(parent.Context)!
                    .Inflate(Resource.Layout.InfoWeatherCardDay, parent, false)!;
                return new WeatherDayViewHolder(itemView, OnClick);
            }
            catch (Exception)
            {
                return null!;
            }
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (_disposed || holder is not WeatherDayViewHolder vh || _dataAlbum[position] is not { } item)
                return;

            try
            {
                if (_cardSize.CardHeight > 0)
                {
                    vh.WeatherCard.LayoutParameters!.Height = _cardSize.CardHeight;
                }

                ApplyDayCardStyles(vh, Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));

                vh.HeaderTime.Text = item.WeatherDateTextShort;
                
                // ? Show actual weather icon + log WeatherNumber for debugging
                
                vh.ImageMain.SetImageResource(DataPoolWeather.GetWeatherIconResource(
                    item.WeatherNumber, item.IsDaylightTime, monochrome: true));
                
                vh.TempMax.Text = $"{item.TempMax}{item.TempUnit}";
                vh.TempMin.Text = $"{item.TempMin}{item.TempUnit}";
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ApplyDayCardStyles(WeatherDayViewHolder vh, int tileSize = 0)
        {
            ApplyTileStyle(vh.WeatherCard, vh.WeatherShape, tileSize);
            AppLayout.SetTextViewStyle(vh.HeaderTime);
            AppLayout.SetTextViewStyle(vh.TempMax);
            AppLayout.SetTextViewStyle(vh.TempMin);
            AppLayout.SetImageViewStyle(vh.ImageTempSeperator);

            // ? Use AppLayout.SetImageViewStyle() instead of direct color assignment
            AppLayout.SetImageViewStyle(vh.ImageMain);

            if (AppLayout.AppStyle is not null)
            {
            vh.TempMin.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
            }
        }

        public void Refresh()
        {
            if (_disposed)
                return;

            _recyclerViewDataManager.RecyclerView.Post(() =>
            {
                try
                {
                    CheckDataDiff();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }
    }

    /// <summary>
    /// ViewHolder for hourly weather forecast items.
    /// </summary>
    public sealed class WeatherViewHolder : RecyclerView.ViewHolder
    {
        public FrameLayout WeatherCard { get; }
        public NeoRectView WeatherShape { get; }
        public TextView HeaderTime { get; }
        public ImageView ImageMain { get; }
        public TextView Temp { get; }
        public TextView Condition { get; }
        public LinearLayout LinearLayoutRainWind { get; }
        public ImageView ImageRainDrop { get; }
        public TextView TextRainDrop { get; }
        public ImageView ImageWind { get; }
        public TextView TextWind { get; }

        public WeatherViewHolder(View itemView, Action<int> listener) : base(itemView)
        {
            WeatherCard = itemView.FindViewById<FrameLayout>(Resource.Id.WeatherCard)!;
            WeatherShape = itemView.FindViewById<NeoRectView>(Resource.Id.neoFrameWeatherCard)!;
            HeaderTime = itemView.FindViewById<TextView>(Resource.Id.textViewWeatherCardHeaderTime)!;
            ImageMain = itemView.FindViewById<ImageView>(Resource.Id.imageViewWeatherCardMain)!;
            Temp = itemView.FindViewById<TextView>(Resource.Id.textViewWeatherCardTemp)!;
            Condition = itemView.FindViewById<TextView>(Resource.Id.textViewWeatherCardCondition)!;
            LinearLayoutRainWind = itemView.FindViewById<LinearLayout>(Resource.Id.linearLayoutWeatherCardRainWind)!;
            ImageRainDrop = itemView.FindViewById<ImageView>(Resource.Id.imageViewWeatherCardRaindrop)!;
            TextRainDrop = itemView.FindViewById<TextView>(Resource.Id.textViewWeatherCardRaindrop)!;
            ImageWind = itemView.FindViewById<ImageView>(Resource.Id.imageViewWeatherCardWind)!;
            TextWind = itemView.FindViewById<TextView>(Resource.Id.textViewWeatherCardWind)!;

            itemView.Click += (sender, e) => listener(LayoutPosition);
        }
    }

    /// <summary>
    /// ViewHolder for daily weather forecast items.
    /// </summary>
    public sealed class WeatherDayViewHolder : RecyclerView.ViewHolder
    {
        public FrameLayout WeatherCard { get; }
        public NeoRectView WeatherShape { get; }
        public TextView HeaderTime { get; }
        public ImageView ImageMain { get; }
        public TextView TempMax { get; }
        public TextView TempMin { get; }
        public ImageView ImageTempSeperator { get; }

        public WeatherDayViewHolder(View itemView, Action<int> listener) : base(itemView)
        {
            WeatherCard = itemView.FindViewById<FrameLayout>(Resource.Id.WeatherCardDay)!;
            WeatherShape = itemView.FindViewById<NeoRectView>(Resource.Id.neoRectWeatherCardDay)!;
            HeaderTime = itemView.FindViewById<TextView>(Resource.Id.textViewWeatherCardDayHeaderTime)!;
            ImageMain = itemView.FindViewById<ImageView>(Resource.Id.imageViewWeatherCardDayMain)!;
            TempMax = itemView.FindViewById<TextView>(Resource.Id.textViewWeatherCardDayTempMax)!;
            TempMin = itemView.FindViewById<TextView>(Resource.Id.textViewWeatherCardDayTempMin)!;
            ImageTempSeperator = itemView.FindViewById<ImageView>(Resource.Id.imageViewWeatherCardDayTempSeperator)!;

            itemView.Click += (sender, e) => listener(LayoutPosition);
        }
    }

    /// <summary>
    /// Efficient diff callback for RecyclerView updates.
    /// </summary>
    public sealed class WeatherDiffCallback : DiffUtil.Callback
    {
        private readonly List<Weather>? _oldList;
        private readonly List<Weather>? _newList;

        public WeatherDiffCallback(List<Weather>? oldList, List<Weather>? newList)
        {
            _oldList = oldList;
            _newList = newList;
        }

        public override int OldListSize => _oldList?.Count ?? 0;
        public override int NewListSize => _newList?.Count ?? 0;

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                if (_oldList is null || _newList is null || 
                    oldItemPosition >= _oldList.Count || newItemPosition >= _newList.Count)
                    return true;

                var oldItem = _oldList[oldItemPosition];
                var newItem = _newList[newItemPosition];

                return oldItem.WeatherID == newItem.WeatherID &&
                       oldItem.WeatherDateTime == newItem.WeatherDateTime;
            }
            catch
            {
                return true;
            }
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                if (_oldList is null || _newList is null ||
                    oldItemPosition >= _oldList.Count || newItemPosition >= _newList.Count)
                    return true;

                var oldItem = _oldList[oldItemPosition];
                var newItem = _newList[newItemPosition];

                // Compare relevant display properties
                return oldItem.WeatherNumber == newItem.WeatherNumber &&
                       oldItem.Temp == newItem.Temp &&
                       oldItem.TempMax == newItem.TempMax &&
                       oldItem.TempMin == newItem.TempMin &&
                       Math.Abs(oldItem.Rain - newItem.Rain) < 0.1 &&
                       Math.Abs(oldItem.Wind - newItem.Wind) < 1 &&
                       oldItem.Description == newItem.Description;
            }
            catch
            {
                return true;
            }
        }
    }
}
