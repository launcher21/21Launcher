using Android.Views;
using AndroidX.RecyclerView.Widget;
using Android.Widget;
using Launcher21.Helpers; // ADD THIS IMPORT
using System.Runtime.InteropServices;

namespace Launcher21
{
    public sealed class NewsAlbum
    {
        public event EventHandler<bool>? DataLoaded;
        public event EventHandler<int>? DataCleared;
        public event EventHandler<int>? ElementRemoved;
#pragma warning disable CS0067 // Event is never used
        public event EventHandler<int>? ElementChanged;
#pragma warning restore CS0067
        
        // ? RACE CONDITION FIX: Lock für thread-sichere List-Zugriffe
        private readonly object _listLock = new();
        private List<News> _listItems = [];
        private List<string>? _filterCategories;
        private DateTime _dataLastUpdate = DateTime.MinValue;
        private bool _dataRequested;

        // ? RACE CONDITION FIX: Thread-sicherer ItemCount
        public int ItemCount
        {
            get
            {
                lock (_listLock)
                {
                    return _listItems.Count;
                }
            }
        }
        
        // ? RACE CONDITION FIX: Thread-sicherer Indexer
        public News? this[int i]
        {
            get
            {
                lock (_listLock)
                {
                    return i >= 0 && i < _listItems.Count ? _listItems[i] : null;
                }
            }
        }

        public NewsAlbum()
        {
            _dataLastUpdate = DateTime.Now.AddYears(1);
            DataPoolNews.InitFinished += NewsDataPool_InitFinished;
        }

        public void Dispose()
        {
            DataPoolNews.InitFinished -= NewsDataPool_InitFinished;
            
            lock (_listLock)
            {
                _listItems.Clear();
            }
        }

        public async Task DataLoad(bool forceReload, List<string>? filterCategories)
        {
            await Task.Run(async () =>
            {
                try
                {
                    _dataRequested = false;
                    if (_dataLastUpdate > DateTime.Now) 
                        _dataLastUpdate = DateTime.MinValue;
                    
                    _filterCategories = filterCategories;
                    
                    if (forceReload) 
                    { 
                        _dataRequested = true;
                        
                        // ? MINIMAL FIX: Only background thread execution, no debouncing
                        DataPoolHelper.InitOnBackgroundThread(
                            forceInit => DataPoolNews.Init(forceInit),
                            forceInit: true,
                            poolName: "NewsPool"
                        );
                    }
                    else if (DataPoolNews.IsInitialized) 
                    { 
                        await DataGet(); 
                    }
                    else 
                    { 
                        DataLoaded?.Invoke(this, true); 
                    }
                }
                catch 
                { 
                    DataLoaded?.Invoke(this, false); 
                }
            });
        }

        private async void NewsDataPool_InitFinished(object? sender, DataPoolInitEventArgs e)
        {
            if (!_dataRequested) 
                return;

            _dataRequested = false;
            
            if (e.Success && e.LastUpdate > _dataLastUpdate) 
            { 
                _dataLastUpdate = DateTime.Now; 
                await DataGet(); 
            }
            else 
            { 
                DataLoaded?.Invoke(this, true); 
            }
        }

        private async Task DataGet()
        {
            await Task.Run(() =>
            {
                try
                {
                    var newListItems = DataPoolNews.GetNews();
                    
                    if (newListItems.Count == 0)
                    {
                        int itemsToRemoveEmpty;
                        lock (_listLock)
                        {
                            itemsToRemoveEmpty = _listItems.Count;
                            _listItems = [];
                        }

                        if (itemsToRemoveEmpty > 0)
                        {
                            DataCleared?.Invoke(this, itemsToRemoveEmpty);
                        }

                        DataLoaded?.Invoke(this, true);
                        return;
                    }

                    var filter = _filterCategories;
                    var newListItemsToAdd = filter is not null
                        ? newListItems.Where(news => filter.Contains(news.Category)).ToList()
                        : newListItems;

                    // ? RACE CONDITION FIX: Atomare List-Ersetzung unter Lock
                    int itemsToRemove;
                    lock (_listLock)
                    {
                        itemsToRemove = _listItems.Count;
                        
                        // Atomare Ersetzung statt Clear+AddRange
                        _listItems = new List<News>(newListItemsToAdd);
                    }

                    // Events NACH dem Lock feuern (kurze Lock-Dauer)
                    if (itemsToRemove > 0)
                    {
                        DataCleared?.Invoke(this, itemsToRemove);
                    }
                    
                    DataLoaded?.Invoke(this, true);
                }
                catch 
                { 
                    DataLoaded?.Invoke(this, false); 
                }
            });
        }

        public List<News> GetItems()
        {
            lock (_listLock)
            {
                return new List<News>(_listItems);
            }
        }

        public void RemoveItem(int position)
        {
            lock (_listLock)
            {
                if (position < 0 || position >= _listItems.Count) 
                    return;
                    
                _listItems.RemoveAt(position);
            }
            
            ElementRemoved?.Invoke(this, position);
        }

        public News? GetItem(int position)
        {
            lock (_listLock)
            {
                return position >= 0 && position < _listItems.Count ? _listItems[position] : null;
            }
        }

        public void Clear()
        {
            int itemsToRemove;
            lock (_listLock)
            {
                itemsToRemove = _listItems.Count;
                if (itemsToRemove > 0)
                {
                    _listItems = new List<News>();  // Atomare Ersetzung
                }
            }
            
            if (itemsToRemove > 0)
            {
                DataCleared?.Invoke(this, itemsToRemove);
            }
        }
    }

    public sealed class NewsAlbumAdapter : RecyclerView.Adapter
    {
        private const int RecyclerViewCacheSize = 25;
        private const int ExpectedMaxSecondsForDataLoad = 10;

        public event EventHandler<bool>? DataSet;
        public event EventHandler<News>? ItemClick;

        private readonly RecyclerViewDataManager _recyclerViewDataManager;
        private CardSize _cardSize = new();
        private readonly SimpleStorage _settings;
        public readonly NewsAlbum myDataAlbum = new();

        public bool SingleItemMode { get; set; }
        public bool JustImageHeader { get; set; }
        public override int ItemCount => myDataAlbum.ItemCount;

        public override long GetItemId(int position)
            => myDataAlbum[position]?.NewsID ?? RecyclerView.NoId;

        public NewsAlbumAdapter(Activity contextActivity, RecyclerView recyclerView, SimpleStorage settings, 
            bool justImageHeader = false, bool singleItemMode = false)
        {
            SingleItemMode = singleItemMode;
            JustImageHeader = justImageHeader;
            _settings = settings;
            HasStableIds = true;

            _recyclerViewDataManager = new RecyclerViewDataManager(
                contextActivity, recyclerView, this, RecyclerViewCacheSize, ExpectedMaxSecondsForDataLoad);
            
            SubscribeToEvents();
        }

        private void SubscribeToEvents()
        {
            _recyclerViewDataManager.DataSet += DataManagerDataSet;
            myDataAlbum.DataLoaded += DataLoadFinished;
            myDataAlbum.DataCleared += DataCleared;
            myDataAlbum.ElementChanged += ItemChanged;
            myDataAlbum.ElementRemoved += ItemRemoved;
        }

        private void UnsubscribeFromEvents()
        {
            _recyclerViewDataManager.DataSet -= DataManagerDataSet;
            myDataAlbum.DataLoaded -= DataLoadFinished;
            myDataAlbum.DataCleared -= DataCleared;
            myDataAlbum.ElementChanged -= ItemChanged;
            myDataAlbum.ElementRemoved -= ItemRemoved;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                UnsubscribeFromEvents();
                _recyclerViewDataManager.Dispose();
                myDataAlbum.Dispose();
            }
            base.Dispose(disposing);
        }

        public void DataLoad(bool forceReload = false, List<string>? filterCategories = null)
        {
            _recyclerViewDataManager.StartDataLoad();
            _ = Task.Run(() => myDataAlbum.DataLoad(forceReload, filterCategories));
        }

        private void DataLoadFinished(object? sender, bool success)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                if (!success)
                {
                    DataSet?.Invoke(this, false);
                    return;
                }

                _recyclerViewDataManager.WhenLayoutReady(() =>
                {
                    _cardSize = GetCardSize();
                    _recyclerViewDataManager.SetData(_cardSize, success);
                });
            }, "NewsAlbumAdapter.DataLoadFinished");
        }

        private void DataCleared(object? sender, int removedItems)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                _recyclerViewDataManager.ClearViewPool();
            }, "NewsAlbumAdapter.DataCleared");
        }

        private void ItemChanged(object? sender, int changedItem)
        {
            _recyclerViewDataManager.RecyclerView.Post(() =>
            {
                try
                {
                    NotifyItemChanged(changedItem);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void ItemRemoved(object? sender, int removedItem)
        {
            _recyclerViewDataManager.RecyclerView.Post(() =>
            {
                try
                {
                    NotifyItemRemoved(removedItem);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void DataManagerDataSet(object? sender, bool success)
            => DataSet?.Invoke(this, success);
        
        public void RecyclerViewReload(bool dataChanged = false, int jumpToPosition = -1)
        {
            _cardSize = GetCardSize();
            _recyclerViewDataManager.Reload(_cardSize, dataChanged, jumpToPosition);
        }

        /// <summary>
        /// Erzwingt Re-Layout der RecyclerView wenn der View wieder sichtbar wird.
        /// </summary>
        public void EnsureItemsVisible()
        {
            _recyclerViewDataManager.RecyclerView.Post(() => _recyclerViewDataManager.ForceRecyclerViewRefresh());
        }

        private CardSize GetCardSize()
        {
            try
            {
                var recyclerViewSize = new System.Drawing.Size(
                    _recyclerViewDataManager.RecyclerView.Width, 
                    _recyclerViewDataManager.RecyclerView.Height);
                
                if (recyclerViewSize.Width == 0 || recyclerViewSize.Height == 0)
                    recyclerViewSize = AppDimension.GetReferenceRecyclerViewSize();

                int maxItems = SingleItemMode ? 1 : _settings.Get("InfoNewsCardsItemsMax", 1);
                SingleItemMode = maxItems == 1;
                
                return new CardSize(
                    new Android.Util.Size(recyclerViewSize.Width, recyclerViewSize.Height), 
                    maxItems, 3, true);
            }
            catch { return new CardSize(); }
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var itemView = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.InfoNewsCard, parent, false)!;
            return new NewsViewHolder(itemView, OnClick);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not NewsViewHolder vh)
                return;

            var newsItem = myDataAlbum[position];
            if (newsItem is null) 
                return;

            ConfigureCardView(vh);
            ConfigureHeader(vh, newsItem);
            ConfigureContent(vh, newsItem);
            ConfigureAttribution(vh, newsItem);
            ConfigureImage(vh, newsItem);
        }

        public override void OnViewRecycled(Java.Lang.Object holder)
        {
            if (holder is NewsViewHolder vh)
                Launcher21.Helpers.GlideImageLoader.ClearImage(vh.Image);
            base.OnViewRecycled(holder);
        }

        private void ConfigureCardView(NewsViewHolder vh)
        {
            vh.NewsCardView.LayoutParameters!.Height = _cardSize.CardHeight;
            vh.Image.SetImageResource(Resource.Drawable.Blank);

            var backColor = SingleItemMode 
                ? Android.Graphics.Color.Transparent 
                : AppLayout.AppStyle?.CardColorBackground ?? Android.Graphics.Color.White;
            
            AppLayout.SetCardViewStyle(vh.NewsCardView, true, false, backColor, Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));
            vh.NewsCardView.SetCardBackgroundColor(Android.Graphics.Color.Transparent);

            // A single full-page news item is not a tile, so it must not cast a tile shadow
            if (SingleItemMode)
            {
                vh.NewsCardView.CardElevation = 0;
                if (vh.NewsCardView.GetChildAt(0) is AndroidX.CardView.Widget.CardView innerCard)
                    innerCard.CardElevation = 0;
            }
        }

        private void ConfigureHeader(NewsViewHolder vh, News newsItem)
        {
            AppLayout.SetTextViewStyle(vh.Header);
            int padding = AppLayout.AppSize?.LayoutBaseSize ?? 10;
            vh.Header.SetPadding(padding, padding, padding, padding);
            vh.Header.Text = newsItem.Header;
        }

        private void ConfigureContent(NewsViewHolder vh, News newsItem)
        {
            if (JustImageHeader)
            {
                vh.FrameText.Visibility = ViewStates.Gone;
                return;
            }

            AppLayout.SetTextViewStyle(vh.Info);
            SetOrientation(vh);
            vh.FrameText.Visibility = ViewStates.Visible;

            if (string.IsNullOrWhiteSpace(newsItem.Content))
            {
                vh.Content.Visibility = ViewStates.Gone;
            }
            else
            {
                AppLayout.SetTextViewStyle(vh.Content);
                vh.Content.Visibility = ViewStates.Visible;
                vh.Content.Text = newsItem.Content;
            }

            vh.Info.Text = string.IsNullOrWhiteSpace(newsItem.Source)
                ? $"{newsItem.PubDate:d} {newsItem.PubDate:t}"
                : $"{newsItem.Source} - {newsItem.PubDate:d} {newsItem.PubDate:t}";
            vh.Info.SetPadding(0, 0, (AppLayout.AppSize?.LayoutBaseSize ?? 10) / 2, 0);
        }

        private void ConfigureAttribution(NewsViewHolder vh, News newsItem)
        {
            // With the text area visible, the info line already names the source
            if (!JustImageHeader || string.IsNullOrWhiteSpace(newsItem.Source))
            {
                vh.Attribution.Visibility = ViewStates.Gone;
                return;
            }

            var context = vh.Attribution.Context!;
            vh.Attribution.Text = string.Format(context.GetString(Resource.String.NewsAttribution) ?? "Source: {0}", newsItem.Source);
            vh.Attribution.LayoutParameters!.Height = (int)(_cardSize.CardHeight * 0.05);
            vh.Attribution.Visibility = ViewStates.Visible;
        }

        private void ConfigureImage(NewsViewHolder vh, News newsItem)
        {
            if (string.IsNullOrEmpty(newsItem.ImageLink))
            {
                Launcher21.Helpers.GlideImageLoader.ClearImage(vh.Image);
                vh.HeaderSpace.Visibility = ViewStates.Gone;
            }
            else
            {
                vh.HeaderSpace.Visibility = ViewStates.Visible;

                // Decode at the image-frame size (GlideImageLoader caps the longest edge);
                // news photos have no alpha, so RGB565 halves the pixel memory like on photo cards.
                int targetW = vh.ImageFrameLayout.Width;
                int targetH = vh.ImageFrameLayout.Height;
                if (targetW <= 0) targetW = _cardSize.CardWidth;
                if (targetH <= 0) targetH = _cardSize.CardHeight;

                Launcher21.Helpers.GlideImageLoader.LoadImage(vh.Image, newsItem.ImageLink, targetW, targetH, preferRgb565: true);
            }
        }

        private void SetOrientation(NewsViewHolder vh)
        {
            var isLandscape = _cardSize.CardWidth > _cardSize.CardHeight * 1.50;
            int baseSize = AppLayout.AppSize?.LayoutBaseSize ?? 10;

            if (isLandscape)
            {
                vh.MainFrame.Orientation = Android.Widget.Orientation.Horizontal;
                
                vh.ImageFrameLayout.LayoutParameters = new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MatchParent)
                {
                    Weight = 1,
                    RightMargin = baseSize / 2
                };

                vh.FrameText.LayoutParameters = new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MatchParent)
                {
                    Weight = 1,
                    LeftMargin = baseSize / 2
                };
            }
            else
            {
                vh.MainFrame.Orientation = Android.Widget.Orientation.Vertical;
                
                vh.ImageFrameLayout.LayoutParameters = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, 0)
                {
                    Weight = 1
                };

                vh.FrameText.LayoutParameters = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, 0)
                {
                    Weight = 1
                };
            }
        }

        private void OnClick(int position)
        {
            var newsItem = myDataAlbum[position];
            if (newsItem is not null)
                ItemClick?.Invoke(this, newsItem);
        }

        public string GetLink(int position) => myDataAlbum[position]?.Link ?? string.Empty;
        
        public News? GetNewsItem(int position) => 
            myDataAlbum.ItemCount > position ? myDataAlbum[position] : null;
    }

    public sealed class NewsDiffCallback(List<News> oldList, List<News> newList) : DiffUtil.Callback
    {
        private readonly List<News> _oldList = oldList;
        private readonly List<News> _newList = newList;
        private readonly bool _doNotReallyCompare = Math.Abs(oldList.Count - newList.Count) > 100;

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                var oldSpan = CollectionsMarshal.AsSpan(_oldList);
                var newSpan = CollectionsMarshal.AsSpan(_newList);
                
                return oldItemPosition < oldSpan.Length && 
                       newItemPosition < newSpan.Length &&
                       oldSpan[oldItemPosition].Header == newSpan[newItemPosition].Header && 
                       oldSpan[oldItemPosition].PubDate == newSpan[newItemPosition].PubDate;
            }
            catch { return true; }
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            if (_doNotReallyCompare) 
                return false;
            
            try
            {
                return Newtonsoft.Json.JsonConvert.SerializeObject(_oldList[oldItemPosition])
                    .Equals(Newtonsoft.Json.JsonConvert.SerializeObject(_newList[newItemPosition]), 
                        StringComparison.Ordinal);
            }
            catch { return true; }
        }

        public override Java.Lang.Object? GetChangePayload(int oldItemPosition, int newItemPosition) => 
            base.GetChangePayload(oldItemPosition, newItemPosition);
    }

    public sealed class NewsViewHolder : RecyclerView.ViewHolder
    {
        public AndroidX.CardView.Widget.CardView NewsCardView { get; }
        public LinearLayout MainFrame { get; }
        public FrameLayout ImageFrameLayout { get; }
        public LinearLayout FrameText { get; }
        public ImageView Image { get; }
        public Space HeaderSpace { get; }
        public TextView Header { get; }
        public TextView Content { get; }
        public TextView Info { get; }
        public TextView Attribution { get; }

        public NewsViewHolder(View itemView, Action<int> listener) : base(itemView)
        {
            NewsCardView = itemView.FindViewById<AndroidX.CardView.Widget.CardView>(Resource.Id.cardViewNews)!;
            MainFrame = itemView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNews)!;
            ImageFrameLayout = itemView.FindViewById<FrameLayout>(Resource.Id.frameLayouNewsImage)!;
            FrameText = itemView.FindViewById<LinearLayout>(Resource.Id.linearLayoutNewsText)!;
            Image = itemView.FindViewById<ImageView>(Resource.Id.imageViewNews)!;
            HeaderSpace = itemView.FindViewById<Space>(Resource.Id.spaceNewsHeaderTop)!;
            Header = itemView.FindViewById<TextView>(Resource.Id.textViewNewsHeader)!;
            Content = itemView.FindViewById<TextView>(Resource.Id.textViewNewsContent)!;
            Info = itemView.FindViewById<TextView>(Resource.Id.textViewNewsInfo)!;
            Attribution = itemView.FindViewById<TextView>(Resource.Id.textViewNewsAttribution)!;

            itemView.Click += (sender, e) => listener(LayoutPosition);
        }
    }
}