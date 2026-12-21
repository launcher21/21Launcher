using Android.Graphics;
using Android.OS;
using Android.Views;
using AndroidX.RecyclerView.Widget;
using Android.Widget;
using Microsoft.Maui.ApplicationModel;
using Launcher21.Helpers;

namespace Launcher21
{
    public sealed class PhotoAlbum
    {
        /// <summary>
        /// Maximum number of photos bound to the RecyclerView.
        /// Keeps memory, DiffUtil and layout work manageable even when the
        /// device contains tens of thousands of images.
        /// The limit is applied AFTER filtering and sorting so the user always
        /// sees the most relevant photos (newest-first or randomised).
        /// </summary>
        private const int MaxDisplayPhotos = 2000;
        private const int MaxLocalToInternetRatio = 10;

        public event EventHandler<bool>? DataLoaded;
        public event EventHandler<int>? DataCleared;
        public event EventHandler<int>? ElementRemoved;
        public event EventHandler<int>? ElementChanged;
        public event EventHandler<string>? ShowMessage;
        public event EventHandler<bool>? FavoritesChanged;

        private readonly object _listLock = new();

        private readonly SimpleStorage _settings;
        private List<Photo> _listItems = [];
        private readonly List<int> _listFavorites = [];
        private readonly bool _favoritesModeFixed;
        private readonly bool _favoritesToggleEnabled;
        private readonly bool _internetImagesEnabledDefault;
        
        private bool _favoritesPresent;
        private bool _userInteraction;
        private int _messageCount;
        private DateTime _dataLastUpdate = DateTime.MinValue;
        private bool _dataRequested;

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

        public Photo? this[int i]
        {
            get
            {
                lock (_listLock)
                {
                    return i >= 0 && i < _listItems.Count ? _listItems[i] : null;
                }
            }
        }

        public PhotoAlbum(SimpleStorage settings, bool fixedFavoriteMode = false, bool internetImagesEnabledDefault = false, bool favoritesToggleEnabled = true)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _favoritesModeFixed = fixedFavoriteMode;
            _favoritesToggleEnabled = favoritesToggleEnabled;
            _internetImagesEnabledDefault = internetImagesEnabledDefault;
            
            // Ensure to do first DataGet after dataRequested is set to true
            _dataLastUpdate = DateTime.Now.AddYears(1);

            DataPoolPhoto.InitFinished -= PhotoDataPool_InitFinished;
            DataPoolPhoto.InitFinished += PhotoDataPool_InitFinished;
        }

        public void Dispose()
        {
            try
            {
                DataPoolPhoto.InitFinished -= PhotoDataPool_InitFinished;
                
                lock (_listLock)
                {
                    _listItems.Clear();
                    _listFavorites.Clear();
                }
            }
            catch (Exception ex)
            {
                LogError("Dispose", ex);
            }
        }

        public async Task DataLoad(bool forceReload, bool userInteraction = false)
        {
            try
            {
                await Task.Run(async () =>
                {
                    try
                    {
                        _dataRequested = false;

                        // Ensure to take all updates from now on (after initial call of DataLoad)
                        if (_dataLastUpdate > DateTime.Now)
                        {
                            _dataLastUpdate = DateTime.MinValue;
                        }

                        _userInteraction = userInteraction;

                        if (forceReload)
                        {
                            _dataRequested = true;
                            
                            // ✅ MINIMAL FIX: Only background thread execution, no debouncing
                            DataPoolHelper.InitOnBackgroundThread(
                                forceInit => DataPoolPhoto.Init(forceInit),
                                forceInit: true,
                                poolName: "PhotoPool"
                            );
                        }
                        else if (DataPoolPhoto.IsInitialized)
                        {
                            await DataGet();
                        }
                        else
                        {
                            // Pool not yet initialized (e.g. app start / layout reload) - request
                            // the data so PhotoDataPool_InitFinished fills the album once ready.
                            _dataRequested = true;
                            DataLoaded?.Invoke(this, true);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError("DataLoad inner", ex);
                        DataLoaded?.Invoke(this, false);
                    }
                });
            }
            catch (Exception ex)
            {
                LogError("DataLoad", ex);
            }
        }

        private async void PhotoDataPool_InitFinished(object? sender, DataPoolInitEventArgs e)
        {
            try
            {
                // Do not react on every update, just if this Album asked for it
                if (!_dataRequested) return;

                _dataRequested = false;

                bool needsDataGet = _settings.Get("MediaPhotoOrderRandom", true) || 
                                   (e.Success && e.LastUpdate > _dataLastUpdate);

                if (needsDataGet)
                {
                    _dataLastUpdate = DateTime.Now;
                    await DataGet();
                }
                else
                {
                    DataLoaded?.Invoke(this, true);
                }
            }
            catch (Exception ex)
            {
                LogError("PhotoDataPool_InitFinished", ex);
                DataLoaded?.Invoke(this, false);
            }
        }

        private async Task DataGet()
        {
            try
            {
                bool retval = false;
                bool favoritesModeFixed = _favoritesModeFixed;
                bool onlyFavorites = false;
                
                bool cameraPhotos = _settings.Get("MediaPhotoCamera", true);
                bool otherPhotos = _settings.Get("MediaPhotoOther", true);
                bool internetPhotos = _settings.Get("MediaPhotoInternet", _internetImagesEnabledDefault);
                bool randomOrder = _settings.Get("MediaPhotoOrderRandom", true);
                bool favoritesFirst = _settings.Get("MediaPhotoOrderFavoritesFirst", true);

                if (!InitFavorites())
                {
                    if (_favoritesToggleEnabled && _settings.Get("MediaPhotoFavoritesMode", false))
                    {
                        favoritesModeFixed = true;
                        if (_userInteraction && _messageCount < 2)
                        {
                            _messageCount++;
                            ShowMessage?.Invoke(this, Android.App.Application.Context.Resources!
                                .GetString(Resource.String.MsgNoFavorites)!);
                        }
                    }
                    onlyFavorites = false;
                }
                else if (favoritesModeFixed && !_favoritesPresent)
                {
                    onlyFavorites = false;
                }
                else if (favoritesModeFixed)
                {
                    onlyFavorites = true;
                }
                else
                {
                    onlyFavorites = _favoritesToggleEnabled && GetFavoritesMode();
                    if (onlyFavorites && !_favoritesPresent)
                    {
                        onlyFavorites = false;
                    }
                }

                List<Photo> newListItems = DataPoolPhoto.GetPhotos();

                // Favorites may reference photos that no longer exist (deleted) -
                // fall back to all photos instead of showing an empty album.
                if (onlyFavorites && !newListItems.Exists(x => _listFavorites.Contains(x.PhotoID)))
                {
                    onlyFavorites = false;
                }

                // If no local images, enable internet photos
                if (!newListItems.Exists(x => !x.SourceInternet))
                {
                    internetPhotos = true;
                }

                var processedPhotos = BuildProcessedPhotoList(newListItems, onlyFavorites, internetPhotos,
                    cameraPhotos, otherPhotos, randomOrder, favoritesFirst, favoritesModeFixed);

                int itemsToRemove;
                lock (_listLock)
                {
                    itemsToRemove = _listItems.Count;
                    _listItems = processedPhotos;
                }

                if (itemsToRemove > 0)
                {
                    DataCleared?.Invoke(this, itemsToRemove);
                }

                retval = true;
                
                DataLoaded?.Invoke(this, retval);
            }
            catch (Exception ex)
            {
                LogError("DataGet", ex);
                DataLoaded?.Invoke(this, false);
            }
        }

        private List<Photo> BuildProcessedPhotoList(List<Photo> newListItems, bool onlyFavorites, bool internetPhotos, 
            bool cameraPhotos, bool otherPhotos, bool randomOrder, bool favoritesFirst, bool favoritesModeFixed)
        {
            var processedList = new List<Photo>();

            try
            {
                if (DataPoolPhoto.PhotoCountLocal == 0)
                {
                    internetPhotos = true;
                }

                Random? rnd = randomOrder ? new Random() : null;

                var localPhotos = new List<Photo>();
                var internetPhotoList = new List<Photo>();

                foreach (Photo photo in newListItems)
                {
                    bool isFavorite = _listFavorites.Contains(photo.PhotoID);

                    if (!ShouldIncludePhoto(photo, onlyFavorites, isFavorite, internetPhotos, cameraPhotos, otherPhotos))
                        continue;

                    var photoToAdd = new Photo(
                        photo.PhotoID, 
                        photo.Source, 
                        photo.SourceInternet, 
                        photo.FileUri, 
                        photo.Caption, 
                        photo.CreationDate, 
                        isFavorite, 
                        !favoritesModeFixed && !photo.SourceInternet,
                        photo.Photographer,
                        photo.PhotographerUrl,
                        photo.DateIsEstimated);

                    if (photo.SourceInternet)
                        internetPhotoList.Add(photoToAdd);
                    else
                        localPhotos.Add(photoToAdd);
                }

                // Balance: cap local photos for a more even mix in random mode.
                // Without this, local photos dominate heavily when they outnumber
                // internet photos (e.g. 3000 local vs 400 Pexels → only ~12% Pexels).
                if (randomOrder && rnd is not null && internetPhotoList.Count > 0 && localPhotos.Count > 0)
                {
                    int maxLocal = internetPhotoList.Count * MaxLocalToInternetRatio;
                    if (localPhotos.Count > maxLocal)
                    {
                        ShuffleList(localPhotos, rnd);
                        localPhotos.RemoveRange(maxLocal, localPhotos.Count - maxLocal);
                    }
                }

                // Combine and build processedList
                var allFiltered = new List<Photo>(localPhotos.Count + internetPhotoList.Count);
                allFiltered.AddRange(localPhotos);
                allFiltered.AddRange(internetPhotoList);

                foreach (var photoToAdd in allFiltered)
                {
                    if (randomOrder && rnd is not null)
                    {
                        int newIndex = rnd.Next(0, processedList.Count + 1);
                        processedList.Insert(Math.Min(newIndex, processedList.Count), photoToAdd);
                    }
                    else
                    {
                        processedList.Add(photoToAdd);
                    }
                }

                if (processedList.Count > 0)
                {
                    SortPhotosList(processedList, randomOrder, favoritesFirst);
                }

                // Limit to MaxDisplayPhotos after sorting so the RecyclerView only
                // binds a manageable number of items.  The sort guarantees we keep
                // the most relevant photos (favourites first, then newest).
                if (processedList.Count > MaxDisplayPhotos)
                {
                    processedList.RemoveRange(MaxDisplayPhotos, processedList.Count - MaxDisplayPhotos);
                }
            }
            catch (Exception ex)
            {
                LogError("BuildProcessedPhotoList", ex);
            }

            return processedList;
        }

        private static void SortPhotosList(List<Photo> photos, bool randomOrder, bool favoritesFirst)
        {
            try
            {
                if (!randomOrder && !favoritesFirst)
                {
                    // Sort by date descending
                    photos.Sort((x, y) => DateTime.Compare(y.CreationDate, x.CreationDate));
                }
                else if (!randomOrder && favoritesFirst)
                {
                    // Sort by favorite first, then by date
                    photos.Sort((x, y) =>
                    {
                        int result = y.Favorite.CompareTo(x.Favorite);
                        return result != 0 ? result : DateTime.Compare(y.CreationDate, x.CreationDate);
                    });
                }
                else if (randomOrder && favoritesFirst)
                {
                    // Sort by favorite only
                    photos.Sort((x, y) => y.Favorite.CompareTo(x.Favorite));
                }
                // If randomOrder && !favoritesFirst, list is already randomized
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void ShuffleList<T>(List<T> list, Random rnd)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rnd.Next(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private static bool ShouldIncludePhoto(Photo photo, bool onlyFavorites, bool isFavorite, 
            bool internetPhotos, bool cameraPhotos, bool otherPhotos)
        {
            if (onlyFavorites && !isFavorite) return false;
            if (!internetPhotos && photo.Source == "pexels") return false;
            if (!cameraPhotos && photo.Source == "camera") return false;
            if (!otherPhotos && photo.Source == "other") return false;

            return true;
        }

        public List<Photo> GetItems(bool onlyFavs = false)
        {
            lock (_listLock)
            {
                return onlyFavs 
                    ? _listItems.FindAll(x => x.Favorite) 
                    : new List<Photo>(_listItems);
            }
        }

        public void RemoveItem(int position)
        {
            lock (_listLock)
            {
                if (position >= 0 && position < _listItems.Count)
                {
                    _listItems.RemoveAt(position);
                }
            }
            
            ElementRemoved?.Invoke(this, position);
        }

        public void RemoveItemByID(int photoId)
        {
            int removedIndex = -1;
            
            lock (_listLock)
            {
                for (int i = 0; i < _listItems.Count; i++)
                {
                    if (_listItems[i].PhotoID == photoId)
                    {
                        _listItems.RemoveAt(i);
                        removedIndex = i;
                        break;
                    }
                }
            }
            
            if (removedIndex >= 0)
            {
                ElementRemoved?.Invoke(this, removedIndex);
            }
        }

        public Photo? GetItem(int position)
        {
            lock (_listLock)
            {
                return position >= 0 && position < _listItems.Count ? _listItems[position] : null;
            }
        }

        public void SetFavorite(int position, bool isFavorite)
        {
            bool changed = false;
            int photoID = -1;
            
            lock (_listLock)
            {
                if (position < 0 || position >= _listItems.Count) return;

                if (_listItems[position].Favorite != isFavorite)
                {
                    _listItems[position].Favorite = isFavorite;
                    photoID = _listItems[position].PhotoID;
                    changed = true;
                }
            }
            
            if (changed && photoID >= 0)
            {
                SetFavoriteToFavoriteList(photoID, isFavorite);
                ElementChanged?.Invoke(this, position);
            }
        }

        private void SetFavoriteToFavoriteList(int photoNumber, bool isFavorite)
        {
            bool changed = false;

            if (_listFavorites.Contains(photoNumber))
            {
                if (!isFavorite)
                {
                    _listFavorites.Remove(photoNumber);
                    changed = true;
                }
            }
            else if (isFavorite)
            {
                _listFavorites.Add(photoNumber);
                changed = true;
            }

            if (changed)
            {
                FavoritesSave();
                FavoritesChanged?.Invoke(this, true);
            }
        }

        private void FavoritesSave()
        {
            try
            {
                SimpleStorage storagePhotosSettings = new("Photos");
                storagePhotosSettings.Put("Favorites", string.Join("|", _listFavorites));
            }
            catch (Exception ex)
            {
                LogError("FavoritesSave", ex);
            }
        }

        private bool InitFavorites()
        {
            try
            {
                _favoritesPresent = false;
                _listFavorites.Clear();
                
                SimpleStorage storagePhotosSettings = new("Photos");
                string favoriteList = storagePhotosSettings.Get("Favorites", "");
                
                if (string.IsNullOrEmpty(favoriteList)) return false;

                _listFavorites.AddRange(Array.ConvertAll(favoriteList.Split('|'), int.Parse));
                _favoritesPresent = _listFavorites.Count > 0;
                
                return _favoritesPresent;
            }
            catch (Exception ex)
            {
                LogError("InitFavorites", ex);
                return false;
            }
        }

        public void SetSelected(int position, bool isSelected)
        {
            bool changed = false;
            
            lock (_listLock)
            {
                if (position < 0 || position >= _listItems.Count) return;

                if (_listItems[position].IsSelected != isSelected)
                {
                    _listItems[position].IsSelected = isSelected;
                    changed = true;
                }
            }
            
            if (changed)
            {
                ElementChanged?.Invoke(this, position);
            }
        }

        public void SetSelectedByID(int photoId, bool isSelected)
        {
            int changedIndex = -1;
            
            lock (_listLock)
            {
                for (int i = 0; i < _listItems.Count; i++)
                {
                    if (_listItems[i].PhotoID == photoId)
                    {
                        _listItems[i].IsSelected = isSelected;
                        changedIndex = i;
                        break;
                    }
                }
            }
            
            if (changedIndex >= 0)
            {
                ElementChanged?.Invoke(this, changedIndex);
            }
        }

        public int GetItemsSelectedCount()
        {
            lock (_listLock)
            {
                return _listItems.Count(item => item.IsSelected);
            }
        }

        private bool GetFavoritesMode() => _settings.Get("MediaPhotoFavoritesMode", false);

        private static void LogError(string methodName, Exception ex)
        {
        }
    }

    public sealed class PhotoAlbumAdapter : RecyclerView.Adapter
    {
        private const int RecyclerViewCacheSize = 25;
        private const int ExpectedMaxSecondsForDataLoad = 10;

        public event EventHandler<bool>? DataSet;
        public event EventHandler<int>? ItemClick;
        public event EventHandler<int>? ItemLongClick;

        public bool JustFavorites { get; set; }
        public bool SinglePhoto { get; set; }
        public bool FullScreen { get; set; }
        public bool FavoriteButtonAllowed { get; set; } = true;

        private readonly RecyclerViewDataManager _recyclerViewDataManager;
        private readonly SimpleStorage _settings;
        private readonly PhotoAlbum _dataAlbum;
        private readonly List<Photo> _dataListLastSet = [];
        
        private CardSize _cardSize = new();

        public override int ItemCount => _dataAlbum?.ItemCount ?? 0;

        public override long GetItemId(int position)
            => _dataAlbum?[position]?.PhotoID ?? RecyclerView.NoId;

        public PhotoAlbumAdapter(Activity contextActivity, RecyclerView recyclerView, SimpleStorage settings, 
            bool fixedFavoriteMode = false, bool internetImagesEnabledDefault = false, bool favoritesToggleEnabled = true)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _dataAlbum = new PhotoAlbum(settings, fixedFavoriteMode, internetImagesEnabledDefault, favoritesToggleEnabled);
            HasStableIds = true;

            _recyclerViewDataManager = new RecyclerViewDataManager(
                contextActivity, 
                recyclerView, 
                this, 
                RecyclerViewCacheSize, 
                ExpectedMaxSecondsForDataLoad,
                enableShowHideAnimation: true,
                enableSnap: true,
                allowAnimationForLargeData: true);

            SubscribeToEvents();
        }

        private void SubscribeToEvents()
        {
            _recyclerViewDataManager.DataSet += DataMangerDataSet;
            _dataAlbum.DataLoaded += DataLoadFinished;
            _dataAlbum.DataCleared += DataCleared;
            _dataAlbum.ElementChanged += ItemChanged;
            _dataAlbum.ElementRemoved += ItemRemoved;
            _dataAlbum.ShowMessage += ShowMessage;
        }

        private void UnsubscribeFromEvents()
        {
            _recyclerViewDataManager.DataSet -= DataMangerDataSet;
            _dataAlbum.DataLoaded -= DataLoadFinished;
            _dataAlbum.DataCleared -= DataCleared;
            _dataAlbum.ElementChanged -= ItemChanged;
            _dataAlbum.ElementRemoved -= ItemRemoved;
            _dataAlbum.ShowMessage -= ShowMessage;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                UnsubscribeFromEvents();
                _recyclerViewDataManager.Dispose();
                _dataAlbum.Dispose();
                _dataListLastSet.Clear();
            }
            base.Dispose(disposing);
        }

        public void DataLoad(bool forceReload = false, bool userInteraction = false)
        {
            if (!userInteraction || forceReload)
            {
                _recyclerViewDataManager.StartDataLoad();
            }
            
            if (_dataAlbum.ItemCount > 0)
            {
                _dataListLastSet.Clear();
                // Just compare the RecyclerViewCacheSize otherwise it takes too long
                _dataListLastSet.AddRange(_dataAlbum.GetItems().Take(RecyclerViewCacheSize * 2));
            }

            _ = Task.Run(() => _dataAlbum.DataLoad(forceReload, userInteraction));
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
            }, "PhotoAlbumAdapter.DataLoadFinished");
        }

        private void DataCleared(object? sender, int removedItems)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                _recyclerViewDataManager.ClearViewPool();
            }, "PhotoAlbumAdapter.DataCleared");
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

        private void DataMangerDataSet(object? sender, bool success)
            => DataSet?.Invoke(this, success);

        private void ShowMessage(object? sender, string message)
        {
            if (Platform.CurrentActivity is null) return;

            Platform.CurrentActivity.RunOnUiThread(() =>
            {
                try
                {
                    Toast.MakeText(Android.App.Application.Context, message, ToastLength.Short)?.Show();
                }
                catch (Exception ex)
                {
                    LogError("ShowMessage UI", ex);
                }
            });
        }

        private void CheckDataDiff()
        {
            // Just compare the RecyclerViewCacheSize otherwise it takes too long
            var currentList = _dataAlbum.GetItems().Take(RecyclerViewCacheSize * 2).ToList();
            var diffResult = DiffUtil.CalculateDiff(new PhotosDiffCallback(_dataListLastSet, currentList));
            
            _dataListLastSet.Clear();
            _dataListLastSet.AddRange(currentList);
            diffResult.DispatchUpdatesTo(this);
        }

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
                {
                    recyclerViewSize = AppDimension.GetReferenceRecyclerViewSize();
                }

                int maxItems = 1;
                bool resizeAllowed = true;
                
                if (!FullScreen && !SinglePhoto)
                {
                    maxItems = _dataAlbum.ItemCount;
                    resizeAllowed = _settings.Get("MediaPhotoCardsItemsResize", false);
                }

                return new CardSize(
                    new Android.Util.Size(recyclerViewSize.Width, recyclerViewSize.Height), 
                    maxItems, 
                    _settings.Get("MediaPhotoCardsItemSize", 3) * 10, 
                    resizeAllowed);
            }
            catch (Exception ex)
            {
                LogError("GetCardSize", ex);
                return new CardSize();
            }
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var itemView = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.MediaPhotoCard, parent, false)!;
            return new PhotoViewHolder(itemView, OnClick, OnLongClick, FavoriteOnClick);
        }

        public override void OnViewRecycled(Java.Lang.Object holder)
        {
            if (holder is PhotoViewHolder vh)
            {
                try
                {
                    vh.Image.Tag = null;
                    Launcher21.Helpers.GlideImageLoader.ClearImage(vh.Image);
                    vh.Image.SetImageDrawable(null);
                }
                catch (Exception ex) { LogError("OnViewRecycled", ex); }
            }
            base.OnViewRecycled(holder);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            if (holder is not PhotoViewHolder vh) return;
            if (_dataAlbum[position] is not Photo photo) return;

            vh.PhotoCardView.LayoutParameters!.Height = _cardSize.CardHeight;
            AppLayout.SetCardViewStyle(vh.PhotoCardView, true, false, Color.Transparent, Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));
            vh.PhotoCardView.SetCardBackgroundColor(Color.Transparent);

            // Configure checkbox
            vh.ImageCheckBox.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle!.ColorAccent);
            vh.ImageCheckBox.SetImageResource(photo.IsSelected
                ? Resource.Drawable.CheckBox 
                : Resource.Drawable.Blank);

            // Configure favorite button
            vh.FavoriteButton.LayoutParameters!.Width = _cardSize.FavoriteButtonSize;
            vh.FavoriteButton.LayoutParameters!.Height = _cardSize.FavoriteButtonSize;
            vh.FavoriteButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);

            if (FavoriteButtonAllowed && photo.ShowFavoriteButton)
            {
                vh.FavoriteButton.Visibility = ViewStates.Visible;
                vh.FavoriteButton.SetImageResource(photo.Favorite 
                    ? Resource.Drawable.FavoriteOn 
                    : Resource.Drawable.FavoriteOff);
                
                var layoutParams = (ViewGroup.MarginLayoutParams)vh.ImageClickButton.LayoutParameters!;
                layoutParams.SetMargins(_cardSize.CardButtonSize, 0, 0, 0);
                vh.ImageClickButton.LayoutParameters = layoutParams;
            }
            else
            {
                vh.FavoriteButton.Visibility = ViewStates.Gone;
                var layoutParams = (ViewGroup.MarginLayoutParams)vh.ImageClickButton.LayoutParameters!;
                layoutParams.SetMargins(0, 0, 0, 0);
                vh.ImageClickButton.LayoutParameters = layoutParams;
            }

            SetImageAsync(vh.Image, photo.PhotoID, photo.FileUri, photo.SourceInternet);

            // Pexels attribution
            if (photo.Source == "pexels" && !string.IsNullOrEmpty(photo.Photographer))
            {
                vh.Attribution.Text = string.Format(vh.Attribution.Context?.Resources?.GetString(Resource.String.PhotoAttribution) ?? "Photo by {0} / Pexels", photo.Photographer);
                vh.Attribution.Visibility = ViewStates.Visible;
                vh.Attribution.BringToFront();
            }
            else
            {
                vh.Attribution.Visibility = ViewStates.Gone;
            }
        }

        private static readonly Handler _mainHandler = new(Looper.MainLooper!);
        private void SetImageAsync(ImageView imageToSet, int imageID, Android.Net.Uri fileUri, bool sourceInternet)
        {
            if (imageToSet is null || fileUri is null) return;

            imageToSet.Tag = null;
            try
            {
                if (!sourceInternet)
                {
                    // Glide: downsampling to card size, EXIF rotation, bitmap pool reuse and memory cache
                    GlideImageLoader.LoadLocalImage(
                        imageToSet,
                        fileUri,
                        _cardSize.CardWidth,
                        _cardSize.CardHeight,
                        Resource.Drawable.Blank,
                        // Error: Image deleted?
                        () => _mainHandler.Post(() => RemoveItem(imageID)),
                        preferRgb565: true);
                }
                else
                {
                    GlideImageLoader.LoadImage(
                        imageToSet,
                        fileUri.ToString(),
                        _cardSize.CardWidth,
                        _cardSize.CardHeight,
                        Resource.Drawable.Blank,
                        preferRgb565: true);
                }
            }
            catch (Exception ex)
            {
                LogError("SetImageAsync", ex);
            }
        }

        public int ItemCountSelected() => _dataAlbum.GetItemsSelectedCount();

        public List<Photo> GetSelectedPhotos() => _dataAlbum.GetItems().Where(p => p.IsSelected).ToList();

        public Photo? GetPhoto(int position) => _dataAlbum.GetItem(position);

        public void ToggleFavorites(List<Photo> photos)
        {
            photos = photos.Where(p => !p.SourceInternet).ToList();
            if (photos.Count == 0) return;
            bool newState = !photos.All(p => p.Favorite);
            var items = _dataAlbum.GetItems();
            foreach (var photo in photos)
            {
                int index = items.FindIndex(p => p.PhotoID == photo.PhotoID);
                if (index >= 0) _dataAlbum.SetFavorite(index, newState);
            }
        }

        public void DeselectAllItems()
        {
            for (int i = 0; i < _dataAlbum.ItemCount; i++)
            {
                if (_dataAlbum[i]?.IsSelected == true)
                {
                    _dataAlbum.SetSelected(i, false);
                    NotifyItemChanged(i);
                }
            }
        }

        public void SelectItem(int photoId) => _dataAlbum.SetSelectedByID(photoId, true);

        public void RemoveItem(int photoId) => _dataAlbum.RemoveItemByID(photoId);

        private void OnClick(int position)
        {
            ItemClick?.Invoke(this, position);
            DeselectAllItems();
        }

        private void OnLongClick(RecyclerView.ViewHolder vh, int position)
        {
            var photo = _dataAlbum[position];
            if (photo is null) return;

            if (SinglePhoto)
            {
                photo.ZoomEnabled = !photo.ZoomEnabled;
            }
            else
            {
                // Toggle selection: deselect if already selected, select otherwise
                bool newState = !photo.IsSelected;
                _dataAlbum.SetSelectedByID(photo.PhotoID, newState);
                NotifyItemChanged(position);
            }

            ItemLongClick?.Invoke(this, position);
        }

        private void FavoriteOnClick(ImageButton favoriteButton, int position)
        {
            var photo = _dataAlbum[position];
            if (photo is null) return;

            _dataAlbum.SetFavorite(position, !photo.Favorite);
            favoriteButton.SetImageResource(photo.Favorite 
                ? Resource.Drawable.FavoriteOn 
                : Resource.Drawable.FavoriteOff);
        }

        private static void LogError(string methodName, Exception ex)
        {
        }
    }

    public sealed class PhotosDiffCallback : DiffUtil.Callback
    {
        private readonly List<Photo> _oldList;
        private readonly List<Photo> _newList;

        public override int OldListSize => _oldList.Count;
        public override int NewListSize => _newList.Count;

        public PhotosDiffCallback(List<Photo> oldList, List<Photo> newList)
        {
            _oldList = oldList ?? [];
            _newList = newList ?? [];
        }

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                if (oldItemPosition < 0 || oldItemPosition >= _oldList.Count) return false;
                if (newItemPosition < 0 || newItemPosition >= _newList.Count) return false;

                var oldItem = _oldList[oldItemPosition];
                var newItem = _newList[newItemPosition];

                return oldItem.FileUriString == newItem.FileUriString && 
                       oldItem.ShowFavoriteButton == newItem.ShowFavoriteButton && 
                       oldItem.IsSelected == newItem.IsSelected;
            }
            catch (Exception ex)
            {
                LogError("AreItemsTheSame", ex);
                return true;
            }
        }

        public override bool AreContentsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                if (oldItemPosition < 0 || oldItemPosition >= _oldList.Count) return false;
                if (newItemPosition < 0 || newItemPosition >= _newList.Count) return false;

                string oldJson = Newtonsoft.Json.JsonConvert.SerializeObject(_oldList[oldItemPosition]);
                string newJson = Newtonsoft.Json.JsonConvert.SerializeObject(_newList[newItemPosition]);
                
                return oldJson.Equals(newJson, StringComparison.Ordinal);
            }
            catch (Exception ex)
            {
                LogError("AreContentsTheSame", ex);
                return true;
            }
        }

        public override Java.Lang.Object? GetChangePayload(int oldItemPosition, int newItemPosition) =>
            base.GetChangePayload(oldItemPosition, newItemPosition);

        private static void LogError(string methodName, Exception ex)
        {
        }
    }

    public sealed class PhotoViewHolder : RecyclerView.ViewHolder
    {
        public AndroidX.CardView.Widget.CardView PhotoCardView { get; }
        public ImageView Image { get; }
        public Button ImageClickButton { get; }
        public ImageButton FavoriteButton { get; }
        public ImageView ImageCheckBox { get; }
        public TextView Attribution { get; }

        public PhotoViewHolder(View itemView, Action<int> clickListener, 
            Action<RecyclerView.ViewHolder, int> longClickListener, 
            Action<ImageButton, int> favoriteListener) : base(itemView)
        {
            PhotoCardView = itemView.FindViewById<AndroidX.CardView.Widget.CardView>(Resource.Id.cardViewPhoto)!;
            Image = itemView.FindViewById<ImageView>(Resource.Id.simpleDraweeViewPhotoImage)!;
            ImageClickButton = itemView.FindViewById<Button>(Resource.Id.buttonPhotoCardImage)!;
            ImageCheckBox = itemView.FindViewById<ImageView>(Resource.Id.imageViewImageCheckBox)!;
            FavoriteButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonPhotoFavorite)!;
            Attribution = itemView.FindViewById<TextView>(Resource.Id.textViewPhotoAttribution)!;

            ImageClickButton.Click += (sender, e) => clickListener(LayoutPosition);
            ImageClickButton.LongClick += (sender, e) => longClickListener(this, LayoutPosition);
            FavoriteButton.Click += (sender, e) => favoriteListener(FavoriteButton, LayoutPosition);
        }
    }
}