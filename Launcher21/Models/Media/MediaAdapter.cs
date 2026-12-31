using Android.Content.Res;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using AndroidX.RecyclerView.Widget;
using Microsoft.Maui.ApplicationModel;
using Launcher21.Helpers;
using AG = Android.Graphics;

namespace Launcher21
{
    public class MediaAlbum
    {
        public event EventHandler<bool>? DataLoaded;
        public event EventHandler<int>? DataCleared;
        public event EventHandler<string>? ShowMessage;
        
        private readonly object _listLock = new();
        
        public MediaView MediaViewType { get; private set; } 
        public bool FavoritesMode { get; private set; }
        public bool FavoritesModeFixed { get; private set; }
        public int SortOrder { get; private set; } // 0=alphabetical, 1=usage, 2=user defined
        
        private readonly List<MediaCategory> _sourceTypes;
        private readonly SimpleStorage _settings;
        private List<MediaStation> _listItems = [];
        private DateTime _dataLastUpdate = DateTime.MinValue;
        private volatile bool _dataRequested;
        private int _messageCount;

        public MediaAlbum(MediaView mediaViewType, List<MediaCategory> sourceTypes, SimpleStorage settings, bool fixedFavoriteMode = false)
        {
            MediaViewType = mediaViewType;
            _sourceTypes = sourceTypes ?? throw new ArgumentNullException(nameof(sourceTypes));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            FavoritesModeFixed = fixedFavoriteMode;

            DataPoolMedia.InitFinished -= MediaDataPool_InitFinished;
            DataPoolMedia.InitFinished += MediaDataPool_InitFinished;
        }

        public void Dispose()
        {
            try
            {
                DataPoolMedia.InitFinished -= MediaDataPool_InitFinished;
                
                lock (_listLock)
                {
                    _listItems.Clear();
                }
            }
            catch (Exception ex)
            {
                LogError("Dispose", ex);
            }
        }

        public async void DataLoad(bool forceReload = false, bool userInteraction = false)
        {
            try
            {
                await Task.Run(async () =>
                {
                    try
                    {
                        FavoritesMode = FavoritesModeFixed || GetFavoritesMode();
                        SortOrder = GetSortOrder();

                        _dataRequested = false;
                        
                        // Ensure to take all updates from now on (after initial call of DataLoad)
                        if (_dataLastUpdate > DateTime.Now) 
                        { 
                            _dataLastUpdate = DateTime.MinValue; 
                        }
                        
                        if (forceReload) 
                        { 
                            _dataRequested = true; 
                            
                            // Call Init directly (serialized by DataPoolMedia's own lock): the helper's
                            // throttling would drop this request and leave the view waiting forever
                            // for an InitFinished event that has already fired.
                            _ = Task.Run(() => DataPoolMedia.Init(true));
                        }
                        else if (DataPoolMedia.IsInitialized) 
                        { 
                            await DataGet(userInteraction); 
                        }
                        else 
                        { 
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

        private async void MediaDataPool_InitFinished(object? sender, DataPoolInitEventArgs e)
        {
            try
            {
                // React if this Album explicitly requested a reload, OR if data changed externally
                // (e.g. radio source toggle from settings) — whichever triggered the init.
                bool shouldReact = _dataRequested || e.DataChanged;

                if (shouldReact)
                {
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
            }
            catch (Exception ex)
            {
                LogError("MediaDataPool_InitFinished", ex);
            }
        }

        private async Task DataGet(bool userInteraction = false)
        {
            bool retval = false;
            try
            {
                var newListItems = await GetStations(FavoritesMode, FavoritesModeFixed, userInteraction);

                int itemsToRemove;
                lock (_listLock)
                {
                    itemsToRemove = _listItems.Count;
                    _listItems = new List<MediaStation>(newListItems);
                }

                // Apply persisted sort order for dynamic stations before sorting
                if (SortOrder == 2)
                {
                    ApplySavedSortOrder();
                }

                SortData();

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
                DataLoaded?.Invoke(this, retval);
            }
        }

        public void SortData()
        {
            try
            {
                // ✅ RACE CONDITION FIX: Sort unter Lock
                lock (_listLock)
                {
                    // 0=alphabetical, 1=usage, 2=user defined
                    switch (SortOrder)
                    {
                        case 1: // Usage
                            _listItems.Sort((x, y) =>
                            {
                                int result = y.Calls.CompareTo(x.Calls);
                                return result != 0 ? result : string.Compare(x.Label, y.Label, StringComparison.OrdinalIgnoreCase);
                            });
                            break;

                        case 2: // User defined
                            if (FavoritesMode)
                            {
                                _listItems.Sort((x, y) =>
                                {
                                    // Group by category first (tv before video) so Relax Videos appear after TV stations
                                    int catResult = GetCategorySortOrder(x.Category).CompareTo(GetCategorySortOrder(y.Category));
                                    if (catResult != 0) return catResult;
                                    int result = x.FavoriteSortPosition.CompareTo(y.FavoriteSortPosition);
                                    return result != 0 ? result : string.Compare(x.Label, y.Label, StringComparison.OrdinalIgnoreCase);
                                });
                            }
                            else
                            {
                                _listItems.Sort((x, y) =>
                                {
                                    // Group by category first (tv before video) so Relax Videos appear after TV stations
                                    int catResult = GetCategorySortOrder(x.Category).CompareTo(GetCategorySortOrder(y.Category));
                                    if (catResult != 0) return catResult;
                                    int result = x.SortPosition.CompareTo(y.SortPosition);
                                    return result != 0 ? result : string.Compare(x.Label, y.Label, StringComparison.OrdinalIgnoreCase);
                                });
                            }
                            break;

                        default: // Alphabetical
                                _listItems.Sort((x, y) =>
                                {
                                    // Group by category first (tv before video) so Relax Videos appear after TV stations
                                    int catResult = GetCategorySortOrder(x.Category).CompareTo(GetCategorySortOrder(y.Category));
                                    return catResult != 0 ? catResult : string.Compare(x.Label, y.Label, StringComparison.OrdinalIgnoreCase);
                                });
                                break;
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("SortData", ex);
            }
        }

        private static int GetCategorySortOrder(string category) => category switch
        {
            "tv" => 0,
            "radio" => 0,
            "spotify" => 1,
            "video" => 2,
            _ => 3
        };

        public List<MediaStation>? GetItems(bool onlyFavs = false)
        {
            try
            {
                // ✅ RACE CONDITION FIX: Kopie unter Lock
                lock (_listLock)
                {
                    return onlyFavs 
                        ? new List<MediaStation>(_listItems.FindAll(x => x.Favorite))
                        : new List<MediaStation>(_listItems);
                }
            }
            catch (Exception ex)
            {
                LogError("GetItems", ex);
                return null;
            }
        }

        public void RemoveItem(int position)
        {
            try
            {
                lock (_listLock)
                {
                    if (position >= 0 && position < _listItems.Count)
                    {
                        _listItems.RemoveAt(position);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("RemoveItem", ex);
            }
        }

        public void MoveItem(int fromPosition, int toPosition, bool save = true)
        {
            try
            {
                List<int> sortOrder;
                lock (_listLock)
                {
                    if (fromPosition == toPosition) return;
                    if (fromPosition < 0 || fromPosition >= _listItems.Count) return;
                    if (toPosition < 0 || toPosition >= _listItems.Count) return;

                    SetSortOrder(2); // 2=user defined
                    var item = _listItems[fromPosition];
                    _listItems.RemoveAt(fromPosition);
                    _listItems.Insert(toPosition, item);

                    // Capture sort order under the same lock to prevent DataGet
                    // from replacing _listItems before SaveSortOrder reads it
                    sortOrder = _listItems.Select(item => item.ID).ToList();
                }
                if (save) SaveSortOrder(sortOrder);
            }
            catch (Exception ex)
            {
                LogError("MoveItem", ex);
            }
        }

        /// <summary>Persists the current item order (used after a drag with deferred saving).</summary>
        public void CommitSortOrder()
        {
            List<int> sortOrder;
            lock (_listLock)
            {
                sortOrder = _listItems.Select(item => item.ID).ToList();
            }
            SaveSortOrder(sortOrder);
        }

        private void SaveSortOrder(List<int> sortOrder)
        {
            try
            {
                DataPoolMedia.SortOrderSet(_sourceTypes, sortOrder, FavoritesMode);

                // Persist sort order IDs to SharedPreferences for cross-session survival
                // (dynamic stations with ID >= 5000 are not saved to the main data file)
                string settingsKey = GetSortOrderSettingsKey();
                if (!string.IsNullOrEmpty(settingsKey))
                {
                    _settings.Put(settingsKey, string.Join(",", sortOrder));
                }
            }
            catch (Exception ex)
            {
                LogError("SaveSortOrder", ex);
            }
        }

        private string GetSortOrderSettingsKey()
        {
            string suffix = FavoritesMode ? "Fav" : "";
            return MediaViewType switch
            {
                MediaView.Radio => $"MediaRadioSortOrderIDs{suffix}",
                MediaView.Spotify => $"MediaSpotifySortOrderIDs{suffix}",
                MediaView.TV => $"MediaTVSortOrderIDs{suffix}",
                _ => string.Empty
            };
        }

        private void ApplySavedSortOrder()
        {
            try
            {
                string settingsKey = GetSortOrderSettingsKey();
                if (string.IsNullOrEmpty(settingsKey)) return;

                string? savedIds = _settings.Get(settingsKey, string.Empty);
                if (string.IsNullOrEmpty(savedIds)) return;

                var idOrder = savedIds.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => int.TryParse(s, out int id) ? id : -1)
                    .Where(id => id >= 0)
                    .ToList();

                if (idOrder.Count == 0) return;

                lock (_listLock)
                {
                    // Build a position map from saved order
                    var positionMap = new Dictionary<int, int>();
                    for (int i = 0; i < idOrder.Count; i++)
                    {
                        positionMap[idOrder[i]] = i;
                    }

                    // Apply sort positions from saved order
                    int maxPos = idOrder.Count;
                    foreach (var item in _listItems)
                    {
                        if (positionMap.TryGetValue(item.ID, out int pos))
                        {
                            if (FavoritesMode)
                                item.FavoriteSortPosition = pos;
                            else
                                item.SortPosition = pos;
                        }
                        else
                        {
                            // New items not in saved order go to the end
                            if (FavoritesMode)
                                item.FavoriteSortPosition = maxPos++;
                            else
                                item.SortPosition = maxPos++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("ApplySavedSortOrder", ex);
            }
        }

        public void ClearSavedSortOrder()
        {
            try
            {
                // Clear both normal and favorites sort order keys
                string normalKey = MediaViewType switch
                {
                    MediaView.Radio => "MediaRadioSortOrderIDs",
                    MediaView.Spotify => "MediaSpotifySortOrderIDs",
                    MediaView.TV => "MediaTVSortOrderIDs",
                    _ => string.Empty
                };
                string favKey = MediaViewType switch
                {
                    MediaView.Radio => "MediaRadioSortOrderIDsFav",
                    MediaView.Spotify => "MediaSpotifySortOrderIDsFav",
                    MediaView.TV => "MediaTVSortOrderIDsFav",
                    _ => string.Empty
                };

                if (!string.IsNullOrEmpty(normalKey))
                    _settings.Put(normalKey, string.Empty);
                if (!string.IsNullOrEmpty(favKey))
                    _settings.Put(favKey, string.Empty);
            }
            catch (Exception ex)
            {
                LogError("ClearSavedSortOrder", ex);
            }
        }

        private async Task<List<MediaStation>> GetStations(bool onlyFavorites = false, bool fixedFavoriteMode = false, bool userInteraction = false)
        {
            try
            {
                List<MediaStation> newListItems = DataPoolMedia.GetStations(_sourceTypes);

                bool hasFavorites = newListItems.Exists(x => x.Favorite);
                bool showAllBecauseNoFavorites = onlyFavorites && newListItems.Count > 0 && !hasFavorites;

                if (showAllBecauseNoFavorites && userInteraction && _messageCount < 2)
                {
                    _messageCount++;
                    ShowMessage?.Invoke(this, Android.App.Application.Context.Resources?.GetString(Resource.String.MsgNoFavorites) ?? string.Empty);
                }

                bool showFavButton = !fixedFavoriteMode && !onlyFavorites;

                var retList = new List<MediaStation>();
                foreach (MediaStation item in newListItems)
                {
                    if (!onlyFavorites || item.Favorite || showAllBecauseNoFavorites)
                    {
                        // Ersetzen Sie die Initialisierung von MediaStation in GetStations durch die Konstruktor-Parameter
                        var itemCopy = new MediaStation(
                            item.ID,
                            item.Label,
                            item.Description,
                            item.Category,
                            item.Icon,
                            item.IconLink,
                            item.StreamLink,
                            item.MediaLink,
                            item.MediaLinkLastCheck,
                            item.SortPosition,
                            item.SortPositionDefault,
                            item.Favorite,
                            item.FavoriteDefault,
                            item.FavoriteSortPosition,
                            item.FavoriteSortPositionDefault,
                            showFavButton, // FavoriteButtonShow
                            item.Calls,
                            item.RepeatMode,
                            item.IsPlaying
                        );
                        retList.Add(itemCopy);
                    }
                }
                
                return retList;
            }
            catch (Exception ex)
            {
                LogError("GetStations", ex);
                return [];
            }
        }

        public void SetPlaying(int stationID, bool isPlaying)
        {
            try
            {
                lock (_listLock)
                {
                    var station = _listItems.Find(x => x.ID == stationID);
                    if (station is not null)
                    {
                        station.IsPlaying = DataPoolMedia.PlayingSet(
                            DataPoolMedia.GetStationSourceType(stationID), 
                            stationID, 
                            isPlaying);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("SetPlaying", ex);
            }
        }

        public void SetFavorite(int stationID, bool isFavorite)
        {
            try
            {
                lock (_listLock)
                {
                    var station = _listItems.Find(x => x.ID == stationID);
                    if (station is not null)
                    {
                        station.Favorite = DataPoolMedia.FavoriteSet(
                            DataPoolMedia.GetStationSourceType(stationID), 
                            stationID, 
                            isFavorite);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("SetFavorite", ex);
            }
        }

        public void CallsIncrement(int stationID, bool checkInfluenceOnSortOrder, ref bool changeToSortOrderByUsage)
        {
            try
            {
                lock (_listLock)
                {
                    var station = _listItems.Find(x => x.ID == stationID);
                    if (station is not null)
                    {
                        station.Calls = DataPoolMedia.CallsIncrement(
                            DataPoolMedia.GetStationSourceType(stationID), 
                            stationID, 
                            checkInfluenceOnSortOrder, 
                            ref changeToSortOrderByUsage);
                    }
                }
            }
            catch (Exception ex)
            {
                LogError("CallsIncrement", ex);
            }
        }

        public int GetSortOrder() // 0=alphabetical, 1=Usage, 2=user defined
        {
            try
            {
                return MediaViewType switch
                {
                    MediaView.Radio => _settings.Get("MediaRadioSort", 0),
                    MediaView.Spotify => _settings.Get("MediaSpotifySort", 0),
                    MediaView.TV => _settings.Get("MediaTVSort", 2),
                    _ => 0
                };
            }
            catch (Exception ex)
            {
                LogError("GetSortOrder", ex);
                return 2;
            }
        }

        public void SetSortOrder(int sortOrder) // 0=alphabetical, 1=Usage, 2=user defined
        {
            try
            {
                SortOrder = sortOrder;

                // Clear persisted custom sort order when switching away from user-defined
                if (sortOrder != 2)
                {
                    ClearSavedSortOrder();
                }

                switch (MediaViewType)
                {
                    case MediaView.Radio:
                        _settings.Put("MediaRadioSort", sortOrder);
                        break;
                    case MediaView.Spotify:
                        _settings.Put("MediaSpotifySort", sortOrder);
                        break;
                    case MediaView.TV:
                        _settings.Put("MediaTVSort", sortOrder);
                        break;
                }
            }
            catch (Exception ex)
            {
                LogError("SetSortOrder", ex);
            }
        }

        public bool GetFavoritesMode()
        {
            try
            {
                return MediaViewType switch
                {
                    MediaView.Radio => _settings.Get("MediaRadioFavoritesMode", false),
                    MediaView.Spotify => _settings.Get("MediaSpotifyFavoritesMode", false),
                    MediaView.TV => _settings.Get("MediaTVFavoritesMode", true),
                    _ => false
                };
            }
            catch (Exception ex)
            {
                LogError("GetFavoritesMode", ex);
                return false;
            }
        }

        public void SetFavoritesMode(bool favoritesMode)
        {
            try
            {
                FavoritesMode = favoritesMode;
                
                switch (MediaViewType)
                {
                    case MediaView.Radio:
                        _settings.Put("MediaRadioFavoritesMode", favoritesMode);
                        break;
                    case MediaView.Spotify:
                        _settings.Put("MediaSpotifyFavoritesMode", favoritesMode);
                        break;
                    case MediaView.TV:
                        _settings.Put("MediaTVFavoritesMode", favoritesMode);
                        break;
                }
            }
            catch (Exception ex)
            {
                LogError("SetFavoritesMode", ex);
            }
        }

        public int ItemCount
        {
            get
            {
                // ✅ RACE CONDITION FIX: Thread-sicherer Zugriff
                lock (_listLock)
                {
                    try { return _listItems.Count; }
                    catch (Exception ex)
                    {
                        LogError("ItemCount", ex);
                        return 0;
                    }
                }
            }
        }

        public MediaStation? this[int i]
        {
            get
            {
                // ✅ RACE CONDITION FIX: Thread-sicherer Zugriff
                lock (_listLock)
                {
                    try
                    {
                        return i >= 0 && i < _listItems.Count ? _listItems[i] : null;
                    }
                    catch (Exception ex)
                    {
                        LogError("Indexer", ex);
                        return null;
                    }
                }
            }
        }

        private void LogError(string methodName, Exception ex)
        {
        }
    }

    public class MediaAlbumAdapter : RecyclerView.Adapter, ItemTouchHelperAdapter, IItemDropAdapter
    {
        private const int RecyclerViewCacheSize = 30;
        private const int ExpectedMaxSecondsForDataLoad = 3;

        public event EventHandler<bool>? DataSet;
        public event EventHandler<MediaStation>? ItemClick;
        public event EventHandler<RecyclerView>? RecyclerViewAttached;

        private readonly MediaView _mediaViewType;
        private readonly List<MediaCategory> _sourceTypes;
        private readonly RecyclerViewDataManager _recyclerViewDataManager;
        private readonly SimpleStorage _settings;
        private readonly MediaAlbum _dataAlbum;
        private readonly List<MediaStation> _dataListLastSet = [];
        
        private CardSize _cardSize = new();
        private ItemTouchHelper? _recyclerViewItemTouchHelper;
        private int _playingStationID = -1;

        // Delayed usage counting: only count a station as "played" once it has been
        // listened to for at least this long, so quickly zapping through stations
        // (Radio and TV) does not inflate the usage statistics.
        private const long CountAfterMs = 10_000;
        private Handler? _countHandler;
        private Java.Lang.IRunnable? _pendingCountRunnable;
        private int _pendingCountStationID = -1;

        public MediaAlbumAdapter(Activity contextActivity, MediaView mediaViewType, List<MediaCategory> sourceTypes, 
            SimpleStorage settings, RecyclerView recyclerView, bool fixedFavoriteMode = false)
        {
            _mediaViewType = mediaViewType;
            _sourceTypes = sourceTypes ?? throw new ArgumentNullException(nameof(sourceTypes));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _dataAlbum = new MediaAlbum(mediaViewType, sourceTypes, settings, fixedFavoriteMode);
            HasStableIds = true;

            _recyclerViewDataManager = new RecyclerViewDataManager(
                contextActivity, 
                recyclerView, 
                this, 
                RecyclerViewCacheSize, 
                ExpectedMaxSecondsForDataLoad);

            // Subscribe to events
            _recyclerViewDataManager.DataSet -= DataMangerDataSet;
            _recyclerViewDataManager.DataSet += DataMangerDataSet;

            _dataAlbum.DataLoaded -= DataLoadFinished;
            _dataAlbum.DataLoaded += DataLoadFinished;
            _dataAlbum.DataCleared -= DataCleared;
            _dataAlbum.DataCleared += DataCleared;
            _dataAlbum.ShowMessage -= ShowMessage;
            _dataAlbum.ShowMessage += ShowMessage;
        }

        public new void Dispose()
        {
            try
            {
                // Unsubscribe from events
                _recyclerViewDataManager.DataSet -= DataMangerDataSet;
                _dataAlbum.DataLoaded -= DataLoadFinished;
                _dataAlbum.DataCleared -= DataCleared;
                _dataAlbum.ShowMessage -= ShowMessage;

                CancelPendingStationCount();

                // Dispose RecyclerViewDataManager first to cancel pending handler
                // callbacks that could access disposed views after restart teardown
                _recyclerViewDataManager.Dispose();
                _dataAlbum.Dispose();
                _dataListLastSet.Clear();

                base.Dispose();
            }
            catch (Exception ex)
            {
                LogError("Dispose", ex);
            }
        }

        public override int ItemCount
        {
            get
            {
                try
                {
                    return _dataAlbum?.ItemCount ?? 0;
                }
                catch (Exception ex)
                {
                    LogError("ItemCount", ex);
                    return 0;
                }
            }
        }

        public override long GetItemId(int position)
            => _dataAlbum?[position]?.ID ?? RecyclerView.NoId;

        /// <summary>
        /// Generates a stable, vibrant text color from a station label.
        /// Uses FNV-1a hash → HSV with high saturation and brightness for readable colored text.
        /// </summary>
        private static AG.Color GenerateStationColor(string label)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char c in label)
                {
                    hash ^= c;
                    hash *= 16777619;
                }

                float hue = hash % 360;
                float saturation = 0.65f + (hash % 15) / 100f;  // 0.65 – 0.79
                float value = 0.75f + (hash % 15) / 100f;       // 0.75 – 0.89
                return AG.Color.HSVToColor([hue, saturation, value]);
            }
        }

        public void DataLoad(bool forceReload = false, bool userInteraction = false)
        {
            try
            {
                if (!userInteraction || forceReload)
                {
                    _recyclerViewDataManager.StartDataLoad();
                }
                
                if (_dataAlbum.ItemCount > 0)
                {
                    _dataListLastSet.Clear();
                    try
                    {
                        // Just compare the RecyclerViewCacheSize otherwise it takes too long
                        _dataListLastSet.AddRange(_dataAlbum.GetItems()?.Take(RecyclerViewCacheSize * 2) ?? []);
                    }
                    catch (Exception ex)
                    {
                        LogError("DataLoad cache", ex);
                    }
                }
                
                _dataAlbum.DataLoad(forceReload, userInteraction);
            }
            catch (Exception ex)
            {
                LogError("DataLoad", ex);
            }
        }

        private void DataLoadFinished(object? sender, bool success)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                try
                {
                    if (success)
                    {
                        if (_playingStationID >= 0)
                        {
                            _dataAlbum.SetPlaying(_playingStationID, true);
                        }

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
                catch (Exception ex)
                {
                    LogError("DataLoadFinished", ex);
                }
            }, "MediaAlbumAdapter.DataLoadFinished");
        }

        private void DataCleared(object? sender, int removedItems)
        {
            TaskTracker.RunOnUiThread(() =>
            {
                try
                {
                    _recyclerViewDataManager.ClearViewPool();
                }
                catch (Exception ex)
                {
                    LogError("DataCleared", ex);
                }
            }, "MediaAlbumAdapter.DataCleared");
        }

        private void DataMangerDataSet(object? sender, bool success)
            => DataSet?.Invoke(this, success);

        private void CheckDataDiff()
        {
            try
            {
                // Just compare the RecyclerViewCacheSize otherwise it takes too long
                List<MediaStation> currentList = [];
                currentList.AddRange(_dataAlbum.GetItems()?.Take(RecyclerViewCacheSize * 2) ?? []);
                
                DiffUtil.DiffResult diffResult = DiffUtil.CalculateDiff(
                    new MediaDiffCallback(_dataListLastSet, currentList));
                
                _dataListLastSet.Clear();
                _dataListLastSet.AddRange(currentList);
                diffResult.DispatchUpdatesTo(this);
            }
            catch (Exception ex)
            {
                LogError("CheckDataDiff", ex);
            }
        }

        public void RecyclerViewReload(bool dataChanged = false, int jumpToPosition = -1)
        {
            try
            {
                _cardSize = GetCardSize();
                _recyclerViewDataManager.Reload(_cardSize, dataChanged, jumpToPosition);
            }
            catch (Exception ex)
            {
                LogError("RecyclerViewReload", ex);
            }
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
                System.Drawing.Size recyclerViewSize = new(
                    _recyclerViewDataManager.RecyclerView.Width, 
                    _recyclerViewDataManager.RecyclerView.Height);

                if (recyclerViewSize.Width == 0 || recyclerViewSize.Height == 0)
                {
                    recyclerViewSize = AppDimension.GetReferenceRecyclerViewSize();
                }

                int cardSize = 3;
                bool doResize = false;

                if (_settings is null)
                    return new CardSize();

                switch (_mediaViewType)
                {
                    case MediaView.Radio:
                        cardSize = _settings.Get("MediaRadioCardsItemSize", 3);
                        doResize = _settings.Get("MediaRadioCardsItemsResize", false);
                        break;
                    case MediaView.Spotify:
                        cardSize = _settings.Get("MediaSpotifyCardsItemSize", 3);
                        doResize = _settings.Get("MediaSpotifyCardsItemsResize", false);
                        break;
                    case MediaView.TV:
                        cardSize = _settings.Get("MediaTVCardsItemSize", 3);
                        doResize = _settings.Get("MediaTVCardsItemsResize", false);
                        break;
                }

                return new CardSize(
                    new Android.Util.Size(recyclerViewSize.Width, recyclerViewSize.Height), 
                    _dataAlbum.ItemCount, 
                    cardSize, 
                    doResize);
            }
            catch (Exception ex)
            {
                LogError("GetCardSize", ex);
                return new CardSize();
            }
        }

        private void ShowMessage(object? sender, string message)
        {
            try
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
            catch (Exception ex)
            {
                LogError("ShowMessage", ex);
            }
        }

        public override void OnAttachedToRecyclerView(RecyclerView recyclerView)
        {
            try
            {
                base.OnAttachedToRecyclerView(recyclerView);
                
                if (_recyclerViewItemTouchHelper is null)
                {
                    ItemTouchHelper.Callback itemTouchCallback = new SimpleItemTouchHelperCallback(this);
                    _recyclerViewItemTouchHelper = new ItemTouchHelper(itemTouchCallback);
                    _recyclerViewItemTouchHelper.AttachToRecyclerView(recyclerView);
                }
                
                RecyclerViewAttached?.Invoke(this, recyclerView);
            }
            catch (Exception ex)
            {
                LogError("OnAttachedToRecyclerView", ex);
            }
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            View itemView = LayoutInflater.From(parent.Context)!.Inflate(Resource.Layout.MediaStationCard, parent, false)!;
            return new MediaViewHolder(itemView, OnClick, FavoriteOnClick);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            try
            {
                if (holder is not MediaViewHolder vh) return;
                if (_dataAlbum[position] is not MediaStation station) return;

                // Set playing state — use adapter-managed IsPlaying directly so the
                // pressed visual appears immediately on click, before the deferred
                // MPlayer.PlayStation() call updates MPlayer.PlayingStationID.
                bool isPlaying = station.IsPlaying;
                bool wasPlaying = (int)(vh.MediaTile.Tag ?? 0) == 1;
                vh.MediaTile.Tag = isPlaying ? 1 : 0;

                if (vh.MediaTile.LayoutParameters!.Height != _cardSize.CardHeight)
                    vh.MediaTile.LayoutParameters.Height = _cardSize.CardHeight;

                // The tile gap: half as padding of the root, half as margin of the shape
                int halfGap = AppLayout.AppStyle!.CardMargin / 2;
                vh.MediaTile.SetPadding(halfGap, halfGap, halfGap, halfGap);
                if (vh.Overlay.LayoutParameters is ViewGroup.MarginLayoutParams overlayParams)
                {
                    overlayParams.SetMargins(halfGap, halfGap, halfGap, halfGap);
                    vh.Overlay.LayoutParameters = overlayParams;
                }
                AppLayout.SetNeoShapeStyle(vh.MediaShape, AppLayout.AppStyle.CardColorBackground, isPlaying,
                    Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));

                vh.StationDescription.Tag = isPlaying && AppLayout.AppStyle?.CardElevation == true ? "coloraccent" : null;
                AppLayout.SetTextViewStyle(vh.StationDescription);
                vh.StationDescription.Text = !string.IsNullOrEmpty(station.Description) 
                    ? station.Description 
                    : station.Label;

                // Configure favorite button
                vh.FavoriteButton.ImageTintList = ColorStateList.ValueOf(AppLayout.AppStyle!.ColorAccent);
                vh.FavoriteButton.LayoutParameters!.Width = _cardSize.FavoriteButtonSize;
                vh.FavoriteButton.LayoutParameters!.Height = _cardSize.FavoriteButtonSize;
                
                if (station.FavoriteButtonShow)
                {
                    vh.FavoriteButton.Visibility = ViewStates.Visible;
                    vh.FavoriteButton.SetImageResource(station.Favorite 
                        ? Resource.Drawable.FavoriteOn 
                        : Resource.Drawable.FavoriteOff);
                }
                else
                {
                    vh.FavoriteButton.Visibility = ViewStates.Gone;
                }

                // ✅ FIX: Set station image
                bool imageSet = false;
                bool isSystemIcon = false;
                
                // Try IconLink first for Spotify (has both Icon="spotify" AND IconLink URL)
                if (!string.IsNullOrEmpty(station.IconLink))
                {
                    imageSet = TrySetStationIconFromUrl(vh.StationButton, station);
                }
                
                // Fallback to system icon if URL loading failed or no URL
                if (!imageSet && !string.IsNullOrEmpty(station.Icon))
                {
                    imageSet = TrySetStationIcon(vh.StationButton, station, out isSystemIcon);
                }

                if (!imageSet)
                {
                    SetDefaultStationIcon(vh.StationButton);
                    isSystemIcon = true;
                }

                // Show title text instead of icon when no image is available
                if (!imageSet || isSystemIcon)
                {
                    string titleText = station.Label ?? "";
                    if (titleText.Length > 25)
                        titleText = titleText[..25];
                    vh.StationTitle.Text = titleText;
                    vh.StationTitle.SetMaxLines(titleText.Contains(' ') ? 2 : 1);
                    vh.StationTitle.Visibility = ViewStates.Visible;
                    vh.StationButton.Visibility = ViewStates.Gone;
                    var titleLp = (LinearLayout.LayoutParams)vh.StationTitle.LayoutParameters!;
                    titleLp.Weight = 7;
                    vh.StationTitle.LayoutParameters = titleLp;
                    var imgLp = (LinearLayout.LayoutParams)vh.StationButton.LayoutParameters!;
                    imgLp.Weight = 0;
                    vh.StationButton.LayoutParameters = imgLp;

                    // Apply unique vibrant text color and persist as hex tag for layout updates
                    var stationColor = GenerateStationColor(station.Label ?? station.ID.ToString());
                    string hexColor = $"#{stationColor.R:X2}{stationColor.G:X2}{stationColor.B:X2}";
                    vh.StationTitle.Tag = hexColor;
                    AppLayout.SetTextViewStyle(vh.StationTitle);
                }
                else
                {
                    vh.StationTitle.Visibility = ViewStates.Gone;
                    vh.StationButton.Visibility = ViewStates.Visible;
                    var titleLp = (LinearLayout.LayoutParams)vh.StationTitle.LayoutParameters!;
                    titleLp.Weight = 0;
                    vh.StationTitle.LayoutParameters = titleLp;
                    var imgLp = (LinearLayout.LayoutParams)vh.StationButton.LayoutParameters!;
                    imgLp.Weight = 7;
                    vh.StationButton.LayoutParameters = imgLp;

                    // Reset tag for recycled views
                    vh.StationTitle.Tag = null;
                }

                // Configure image tint
                if (isSystemIcon)
                {
                    vh.StationButton.ImageTintList = ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                    vh.StationButton.Tag = "colorforeground";
                }
                else if (station.Icon.StartsWith("video_"))
                {
                    vh.StationButton.ImageTintList = ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                    vh.StationButton.Tag = "colortext";
                }
                else
                {
                    vh.StationButton.ImageTintList = null;
                    vh.StationButton.ClearColorFilter();
                    vh.StationButton.Tag = "";
                }

                if (isPlaying && !wasPlaying)
                {
                    ClickAnimation(vh.StationButton);
                }
            }
            catch (Exception ex)
            {
                LogError("OnBindViewHolder", ex);
            }
        }

        private bool TrySetStationIcon(ImageButton button, MediaStation station, out bool isSystemIcon)
        {
            isSystemIcon = false;
            try
            {
                string imageName = "";
                
                if (station.Icon.Length >= 6 && station.Icon.StartsWith("video_"))
                {
                    imageName = station.Icon;
                }
                else
                {
                    string imagePrefix = _mediaViewType is MediaView.Radio or MediaView.Spotify ? "radio_" : "tv_";
                    string lightDark = AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark ? "dark_" : "light_";
                    imageName = imagePrefix + lightDark + station.Icon;
                }

                int resID;
                lock (ResourceIdCache)
                {
                    if (!ResourceIdCache.TryGetValue(imageName, out resID))
                    {
                        resID = Android.App.Application.Context.Resources!.GetIdentifier(
                            imageName, "drawable", AppInfo.PackageName);
                        ResourceIdCache[imageName] = resID;
                    }
                }

                if (resID > 0)
                {
                    _pendingIconKeys.Remove(button);
                    button.SetImageResource(resID);
                    return true;
                }
            }
            catch (Exception ex)
            {
                LogError("TrySetStationIcon", ex);
            }
            
            return false;
        }

        private const int StationIconCacheMax = 150;
        private static readonly Dictionary<string, Android.Graphics.Bitmap> StationIconCache = [];
        private static readonly Dictionary<string, int> ResourceIdCache = [];
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageButton, string> _pendingIconKeys = new();

        private bool TrySetStationIconFromUrl(ImageButton button, MediaStation station)
        {
            try
            {
                string imageName = GraphicFunctions.GetSaveFileName($"{station.Label}{station.Description}");
                int width = button.Width > 0 ? button.Width : _cardSize.CardWidth;
                int height = button.Height > 0 ? button.Height : _cardSize.CardHeight;
                // Spotify covers bring their own background
                int? logoBackground = _mediaViewType == MediaView.Spotify ? null : AppLayout.GetTileBackgroundColor();
                string cacheKey = $"{imageName}|{width}x{height}|{logoBackground:X8}";

                // Memory cache first: avoids decoding/scaling from disk on every bind while scrolling
                Android.Graphics.Bitmap? bitmap;
                lock (StationIconCache)
                {
                    StationIconCache.TryGetValue(cacheKey, out bitmap);
                }
                if (bitmap is { IsRecycled: false })
                {
                    _pendingIconKeys.Remove(button);
                    button.SetImageBitmap(bitmap);
                    return true;
                }

                // Try local cache (disk) in the background so scrolling stays smooth
                if (GraphicFunctions.BitmapPoolContains(imageName))
                {
                    _pendingIconKeys.AddOrUpdate(button, cacheKey);
                    button.SetImageResource(GetDefaultStationIconId());
                    _ = LoadStationIconFromDiskAsync(button, imageName, cacheKey, width, height, logoBackground);
                    return true;
                }
                _pendingIconKeys.Remove(button);

                // Cache miss: load directly via Glide so the card shows the logo immediately
                // without waiting for PreloadFavicons to finish
                if (!string.IsNullOrEmpty(station.IconLink))
                {
                    int size = button.Width > 0 ? button.Width : 256;
                    Launcher21.Helpers.GlideImageLoader.LoadImage(button, station.IconLink, size, size, GetDefaultStationIconId(),
                        logoBackground: logoBackground);
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                LogError("TrySetStationIconFromUrl", ex);
                return false;
            }
        }

        private async Task LoadStationIconFromDiskAsync(ImageButton button, string imageName, string cacheKey, int width, int height, int? logoBackground)
        {
            try
            {
                var bitmap = await Task.Run(() =>
                {
                    var bm = GraphicFunctions.LoadBitmapFromPool(imageName, Math.Max(width, height));
                    var scaled = bm is null ? null : GraphicFunctions.BitmapScale(bm, new Android.Util.Size(width, height));
                    return scaled is not null && logoBackground is { } background
                        ? GraphicFunctions.AdjustLogoContrast(scaled, background)
                        : scaled;
                });
                if (bitmap is null) return;

                lock (StationIconCache)
                {
                    if (StationIconCache.Count >= StationIconCacheMax)
                        StationIconCache.Clear();
                    StationIconCache[cacheKey] = bitmap;
                }

                button.Post(() =>
                {
                    try
                    {
                        // Skip if the view was recycled for another station meanwhile
                        if (_pendingIconKeys.TryGetValue(button, out var key) && key == cacheKey)
                        {
                            _pendingIconKeys.Remove(button);
                            button.SetImageBitmap(bitmap);
                        }
                    }
                    catch (Exception ex) { LogError("LoadStationIconFromDiskAsync UI", ex); }
                });
            }
            catch (Exception ex)
            {
                LogError("LoadStationIconFromDiskAsync", ex);
            }
        }

        private int GetDefaultStationIconId()
        {
            bool isDark = AppLayout.AppModeCurrent == AppLayout.AppModeValue.dark;
            return _mediaViewType switch
            {
                MediaView.Radio or MediaView.Spotify => isDark ? Resource.Drawable.radio_dark_default : Resource.Drawable.radio_light_default,
                MediaView.TV => isDark ? Resource.Drawable.tv_dark_default : Resource.Drawable.tv_light_default,
                _ => Resource.Drawable.Blank
            };
        }

        private void SetDefaultStationIcon(ImageButton button)
        {
            try
            {
                button.SetImageResource(GetDefaultStationIconId());
            }
            catch (Exception ex)
            {
                LogError("SetDefaultStationIcon", ex);
            }
        }

        private void ButtonClickedEvent(object? sender, EventArgs args)
        {
            try
            {
                if (sender is ImageButton button)
                {
                    ClickAnimation(button);
                }
            }
            catch (Exception ex)
            {
                LogError("ButtonClickedEvent", ex);
            }
        }

        // Schedules a usage count for the given station after CountAfterMs. Any
        // previously scheduled (but not yet fired) count is cancelled first, so
        // quickly switching stations does not count the skipped ones.
        private void ScheduleStationCount(int stationID)
        {
            try
            {
                var looper = Looper.MainLooper ?? Looper.MyLooper();
                if (looper is null) return;

                _countHandler ??= new Handler(looper);
                CancelPendingStationCount();

                _pendingCountStationID = stationID;
                _pendingCountRunnable = new Java.Lang.Runnable(() =>
                {
                    _pendingCountRunnable = null;
                    _pendingCountStationID = -1;
                    IncrementStationCallsNow(stationID);
                });
                _countHandler.PostDelayed(_pendingCountRunnable, CountAfterMs);
            }
            catch (Exception ex)
            {
                LogError("ScheduleStationCount", ex);
            }
        }

        // Cancels a pending (scheduled but not yet counted) station usage count.
        private void CancelPendingStationCount()
        {
            try
            {
                if (_pendingCountRunnable is not null)
                {
                    _countHandler?.RemoveCallbacks(_pendingCountRunnable);
                    _pendingCountRunnable = null;
                    _pendingCountStationID = -1;
                }
            }
            catch (Exception ex)
            {
                LogError("CancelPendingStationCount", ex);
            }
        }

        // Actually increments the usage counter and re-sorts if the sort order
        // is usage-based. Only runs once the station has been playing long enough.
        private void IncrementStationCallsNow(int stationID)
        {
            try
            {
                int position = GetPositionForStation(stationID);
                if (position < 0) return;

                var station = _dataAlbum[position];
                if (station is null || !station.IsPlaying) return;

                bool changeToSortOrderByUsage = false;

                // SortOrder: 0=alphabetical, 1=usage, 2=user defined
                if (_dataAlbum.SortOrder == 1)
                {
                    _dataAlbum.CallsIncrement(stationID, true, ref changeToSortOrderByUsage);
                    if (changeToSortOrderByUsage)
                    {
                        _dataAlbum.SortData();
                    }
                }
                else
                {
                    _dataAlbum.CallsIncrement(stationID, false, ref changeToSortOrderByUsage);
                }
            }
            catch (Exception ex)
            {
                LogError("IncrementStationCallsNow", ex);
            }
        }

        private int GetPositionForStation(int stationID)
        {
            for (int i = 0; i < _dataAlbum.ItemCount; i++)
            {
                if (_dataAlbum[i]?.ID == stationID) return i;
            }
            return -1;
        }

        private void OnClick(int position)
        {
            try
            {
                var station = _dataAlbum[position];
                if (station is null) return;

                bool wasPlaying = station.IsPlaying;
                ItemClick?.Invoke(this, station);

                if (!wasPlaying && station.IsPlaying &&
                    _recyclerViewDataManager.RecyclerView.FindViewHolderForAdapterPosition(position) is MediaViewHolder clickedVh)
                {
                    clickedVh.MediaTile.Tag = 1;
                    ClickAnimation(clickedVh.StationButton);
                }

                if (station.IsPlaying)
                {
                    // Only count the station once it has actually been listened to for
                    // a while; quickly switching stations cancels the pending count.
                    ScheduleStationCount(station.ID);
                }
            }
            catch (Exception ex)
            {
                LogError("OnClick", ex);
            }
        }

        private void FavoriteOnClick(ImageButton favoriteButton, int position)
        {
            try
            {
                var station = _dataAlbum[position];
                if (station is null) return;

                _dataAlbum.SetFavorite(station.ID, !station.Favorite);
                favoriteButton.SetImageResource(station.Favorite 
                    ? Resource.Drawable.FavoriteOn 
                    : Resource.Drawable.FavoriteOff);
            }
            catch (Exception ex)
            {
                LogError("FavoriteOnClick", ex);
            }
        }

        public void ClickAnimation(ImageButton imageButton)
        {
            try
            {
                Animation? animation = AnimationUtils.LoadAnimation(
                    Android.App.Application.Context, 
                    Resource.Animation.bounce);
                
                if (imageButton.Animation is not null)
                {
                    try { imageButton.Animation.Reset(); }
                    catch (Exception ex) { LogError("ClickAnimation reset", ex); }
                }
                
                imageButton.StartAnimation(animation);
            }
            catch (Exception ex)
            {
                LogError("ClickAnimation", ex);
            }
        }

        public void SetPlayingStation(int stationID)
        {
            try
            {
                _playingStationID = stationID;
                var changedPositions = new List<int>();

                // If a pending usage count belongs to a station that is no longer
                // the active one, cancel it so only the truly played station counts.
                if (_pendingCountStationID >= 0 && _pendingCountStationID != stationID)
                {
                    CancelPendingStationCount();
                }

                if (stationID < 0)
                {
                    for (int i = 0; i < _dataAlbum.ItemCount; i++)
                    {
                        var station = _dataAlbum[i];
                        if (station?.IsPlaying == true)
                        {
                            _dataAlbum.SetPlaying(station.ID, false);
                            changedPositions.Add(i);
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < _dataAlbum.ItemCount; i++)
                    {
                        var station = _dataAlbum[i];
                        if (station is not null && station.ID != stationID && station.IsPlaying)
                        {
                            _dataAlbum.SetPlaying(station.ID, false);
                            changedPositions.Add(i);
                        }
                    }

                    for (int i = 0; i < _dataAlbum.ItemCount; i++)
                    {
                        var station = _dataAlbum[i];
                        if (station?.ID == stationID)
                        {
                            if (!station.IsPlaying)
                            {
                                _dataAlbum.SetPlaying(station.ID, true);
                                changedPositions.Add(i);
                            }
                            break;
                        }
                    }
                }

                _recyclerViewDataManager.RecyclerView.Post(() =>
                {
                    try
                    {
                        int currentCount = ItemCount; // Snapshot der aktuellen Itemanzahl
                        foreach (int pos in changedPositions)
                        {
                            if (pos < currentCount) // Positionsvalidierung vor NotifyItemChanged
                                NotifyItemChanged(pos);
                        }
                        _recyclerViewDataManager.RefreshLayout();  // ✅ Ensure playing channel changes become visible immediately
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });

                _recyclerViewDataManager.Refresh();
            }
            catch (Exception ex)
            {
                LogError("SetPlayingStation", ex);
            }
        }

        public int GetPlayingStationID()
        {
            try
            {
                return _playingStationID;
            }
            catch (Exception ex)
            {
                LogError("GetPlayingStationID", ex);
                return -1;
            }
        }

        public string GetStationLink(int position)
        {
            try
            {
                return _dataAlbum[position]?.MediaLink ?? "";
            }
            catch (Exception ex)
            {
                LogError("GetStationLink", ex);
                return "";
            }
        }

        public MediaStation? GetStation(int position)
        {
            try
            {
                return _dataAlbum[position];
            }
            catch (Exception ex)
            {
                LogError("GetStation", ex);
                return null;
            }
        }

        public MediaStation? GetStationByID(int stationID)
        {
            try
            {
                return _dataAlbum.GetItems()?.Find(x => x.ID == stationID);
            }
            catch (Exception ex)
            {
                LogError("GetStationByID", ex);
                return null;
            }
        }

        public List<MediaStation>? GetPlaylist()
        {
            try
            {
                return _dataAlbum.GetItems();
            }
            catch (Exception ex)
            {
                LogError("GetPlaylist", ex);
                return null;
            }
        }

        public List<MediaStation>? GetPlaylist(List<MediaCategory> forCategories)
        {
            try
            {
                List<MediaStation> retList = [];
                var allItems = _dataAlbum.GetItems();
                
                if (allItems is null) return retList;

                foreach (MediaCategory category in forCategories)
                {
                    string categoryString = DataPoolMedia.GetMediaCategoryString(category);
                    retList.AddRange(allItems.FindAll(x => x.Category == categoryString));
                }
                
                return retList;
            }
            catch (Exception ex)
            {
                LogError("GetPlaylist by categories", ex);
                return null;
            }
        }

        public MediaStation? GetNextStationByID(int stationID)
        {
            try
            {
                for (int i = 0; i < _dataAlbum.ItemCount; i++)
                {
                    if (_dataAlbum[i]?.ID == stationID)
                    {
                        return i < _dataAlbum.ItemCount - 1 
                            ? _dataAlbum[i + 1] 
                            : _dataAlbum[0];
                    }
                }
                return null;
            }
            catch (Exception ex)
            {
                LogError("GetNextStationByID", ex);
                return null;
            }
        }

        public MediaStation? GetPreviousStationByID(int stationID)
        {
            try
            {
                for (int i = 0; i < _dataAlbum.ItemCount; i++)
                {
                    if (_dataAlbum[i]?.ID == stationID)
                    {
                        return i > 0 
                            ? _dataAlbum[i - 1] 
                            : _dataAlbum[_dataAlbum.ItemCount - 1];
                    }
                }
                return null;
            }
            catch (Exception ex)
            {
                LogError("GetPreviousStationByID", ex);
                return null;
            }
        }

        // SimpleItemTouchHelper interface
        public void OnLongClick(int position)
        {
            // Reserved for drag & drop functionality
        }

        public void OnItemDismiss(int position)
        {
            try
            {
                _dataAlbum.RemoveItem(position);
                _recyclerViewDataManager.RecyclerView.Post(() =>
                {
                    try { NotifyItemRemoved(position); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            catch (Exception ex)
            {
                LogError("OnItemDismiss", ex);
            }
        }

        public void OnItemMove(int fromPosition, int toPosition)
        {
            try
            {
                // Saving is deferred to the end of the drag (OnDragFinished)
                _dataAlbum.MoveItem(fromPosition, toPosition, save: false);
                _dragOrderChanged = true;
                NotifyItemMoved(fromPosition, toPosition);
            }
            catch (Exception ex)
            {
                LogError("OnItemMove", ex);
            }
        }

        private bool _dragOrderChanged;

        public bool CanMove(int fromPosition, int toPosition) => true;

        public void OnDragFinished(RecyclerView recyclerView, RecyclerView.ViewHolder draggedHolder, float x, float y)
        {
            if (!_dragOrderChanged) return;
            _dragOrderChanged = false;
            _dataAlbum.CommitSortOrder();
        }

        public void OnItemMoved(int fromPosition, int toPosition)
        {
            // Data already moved and UI notified in OnItemMove
        }
        
        /// <summary>
        /// MediaAdapter has no interactive controls that need special handling.
        /// </summary>
        public bool IsInteractiveControlBeingTouched => false;

        public int GetSortOrder() // 0=alphabetical, 1=Usage, 2=user defined
        {
            try
            {
                return _dataAlbum.SortOrder;
            }
            catch (Exception ex)
            {
                LogError("GetSortOrder", ex);
                return 2;
            }
        }

        public void SetSortOrder(int sortOrder) // 0=alphabetical, 1=Usage, 2=user defined
        {
            try
            {
                _dataAlbum.SetSortOrder(sortOrder);
            }
            catch (Exception ex)
            {
                LogError("SetSortOrder", ex);
            }
        }

        public bool GetFavoritesMode()
        {
            try
            {
                return _dataAlbum.FavoritesMode;
            }
            catch (Exception ex)
            {
                LogError("GetFavoritesMode", ex);
                return false;
            }
        }

        public void SetFavoritesMode(bool favoritesMode)
        {
            try
            {
                _dataAlbum.SetFavoritesMode(favoritesMode);
            }
            catch (Exception ex)
            {
                LogError("SetFavoritesMode", ex);
            }
        }

        private void LogError(string methodName, Exception ex)
        {
        }
    }

    public class MediaDiffCallback : DiffUtil.Callback
    {
        private readonly List<MediaStation> _oldList;
        private readonly List<MediaStation> _newList;

        public MediaDiffCallback(List<MediaStation> oldList, List<MediaStation> newList)
        {
            _oldList = oldList ?? [];
            _newList = newList ?? [];
        }

        public override int OldListSize => GetOldListSize();
        public override int NewListSize => GetNewListSize();

        private int GetOldListSize()
        {
            try
            {
                return _oldList.Count;
            }
            catch (Exception ex)
            {
                LogError("GetOldListSize", ex);
                return 0;
            }
        }

        private int GetNewListSize()
        {
            try
            {
                return _newList.Count;
            }
            catch (Exception ex)
            {
                LogError("GetNewListSize", ex);
                return 0;
            }
        }

        public override bool AreItemsTheSame(int oldItemPosition, int newItemPosition)
        {
            try
            {
                if (oldItemPosition < 0 || oldItemPosition >= _oldList.Count) return false;
                if (newItemPosition < 0 || newItemPosition >= _newList.Count) return false;

                var oldItem = _oldList[oldItemPosition];
                var newItem = _newList[newItemPosition];

                return oldItem.ID == newItem.ID && 
                       oldItem.FavoriteButtonShow == newItem.FavoriteButtonShow && 
                       oldItem.IsPlaying == newItem.IsPlaying;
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

                // Using JsonConvert is an easy way to compare the full contents of a data model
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

        public override Java.Lang.Object? GetChangePayload(int oldItemPosition, int newItemPosition)
        {
            try
            {
                return base.GetChangePayload(oldItemPosition, newItemPosition);
            }
            catch (Exception ex)
            {
                LogError("GetChangePayload", ex);
                return null;
            }
        }

        private void LogError(string methodName, Exception ex)
        {
        }
    }

    public class MediaViewHolder : RecyclerView.ViewHolder
    {
        public FrameLayout MediaTile { get; private set; } = default!;
        public NeoRectView MediaShape { get; private set; } = default!;
        public View Overlay { get; private set; } = default!;
        public ImageButton StationButton { get; private set; } = default!;
        public TextView StationTitle { get; private set; } = default!;
        public TextView StationDescription { get; private set; } = default!;
        public ImageButton FavoriteButton { get; private set; } = default!;

        public MediaViewHolder(View itemView, Action<int> clickListener, Action<ImageButton, int> favoriteListener) 
            : base(itemView)
        {
            try
            {
                MediaTile = (FrameLayout)itemView;
                MediaShape = itemView.FindViewById<NeoRectView>(Resource.Id.neoRectMedia)!;
                Overlay = itemView.FindViewById<View>(Resource.Id.constraintLayoutMediaOverlay)!;
                StationButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonMediaStation)!;
                StationTitle = itemView.FindViewById<TextView>(Resource.Id.textViewMediaStationTitle)!;
                StationDescription = itemView.FindViewById<TextView>(Resource.Id.textViewMediaDescription)!;
                FavoriteButton = itemView.FindViewById<ImageButton>(Resource.Id.imageButtonMediaFavorite)!;

                StationButton.Click += (sender, e) => clickListener(LayoutPosition);
                itemView.Click += (sender, e) => clickListener(LayoutPosition);
                FavoriteButton.Click += (sender, e) => favoriteListener(FavoriteButton, LayoutPosition);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}