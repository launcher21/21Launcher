using Launcher21.Helpers;

namespace Launcher21.Models.Apps
{
    public sealed class AppsAlbum : IDisposable
    {
        public event EventHandler<bool>? DataLoaded;
        public event EventHandler<int>? DataCleared;
#pragma warning disable CS0067 // Event is never used
        public event EventHandler<int>? ElementRemoved;
#pragma warning restore CS0067
        public event EventHandler<int>? ElementChanged;
#pragma warning disable CS0067 // Event is never used
        public event EventHandler<string>? ShowMessage;
#pragma warning restore CS0067
        
        // ? RACE CONDITION FIX: Lock für thread-sichere List-Zugriffe
        private readonly object _listLock = new();
        
        public bool FavoritesMode { get; private set; }
        public bool FavoritesModeFixed { get; }
        public int SortOrder { get; private set; } // 0=alphabetical, 1=usage, 2=user defined
        public string SearchQuery { get; private set; } = string.Empty;
        public string FilterCategory { get; private set; } = string.Empty;
        public string FilterNotificationCategory { get; private set; } = string.Empty;
        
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

        private readonly SimpleStorage _settings;
        private List<AppItem> _items = [];  // ? FIX: readonly entfernt für atomare Ersetzung
        private readonly bool _sortFavsFirst;
        private DateTime _dataLastUpdate = DateTime.MinValue;
        private bool _dataRequested;
        private bool _isDisposed;

        public AppsAlbum(SimpleStorage settings, bool fixedFavoriteMode = false)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            FavoritesModeFixed = fixedFavoriteMode;
            _sortFavsFirst = _settings.Get("ApplicationAppsOrderFavoritesFirst", true);
            
            DataPoolApps.InitFinished += OnDataPoolInitFinished;
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            
            DataPoolApps.InitFinished -= OnDataPoolInitFinished;
            
            lock (_listLock)
            {
                _items.Clear();
            }
            
            _isDisposed = true;
            
            GC.SuppressFinalize(this);
        }

        public async Task DataLoad(bool forceReload = false, string searchQuery = "", 
            string filterCategory = "", string filterNotificationCategory = "")
        {
            try
            {
                
                InitializeFilters(searchQuery, filterCategory, filterNotificationCategory);
                FavoritesMode = FavoritesModeFixed || _settings.Get("ApplicationAppsFavoritesMode", false);
                SortOrder = _settings.Get("ApplicationAppsSort", 2);

                _dataRequested = false;
                
                // Reset invalid timestamp
                if (_dataLastUpdate > DateTime.Now) 
                    _dataLastUpdate = DateTime.MinValue;
                
                // ? FIX: Initialize DataPool if not initialized OR if force reload requested
                if (!DataPoolApps.IsInitialized || ShouldForceReload(forceReload, filterCategory, filterNotificationCategory))
                {
                    _dataRequested = true;
                    
                    DataPoolHelper.InitOnBackgroundThread(
                        forceInit => DataPoolApps.Init(forceInit),
                        forceInit: true,
                        poolName: "AppsPool"
                    );
                }
                else if (DataPoolApps.IsInitialized)
                {
                    await LoadAndProcessData();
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

        private void InitializeFilters(string searchQuery, string filterCategory, string filterNotificationCategory)
        {
            SearchQuery = searchQuery.Trim().ToLower();
            FilterCategory = filterCategory.Trim().ToLower();
            if (FilterCategory == "all") 
                FilterCategory = string.Empty;
            FilterNotificationCategory = filterNotificationCategory.Trim().ToLower();
        }

        private static bool ShouldForceReload(bool forceReload, string filterCategory, string filterNotificationCategory) =>
            forceReload && string.IsNullOrEmpty(filterCategory) && string.IsNullOrEmpty(filterNotificationCategory);

        private async void OnDataPoolInitFinished(object? sender, DataPoolInitEventArgs e)
        {
            try
            {
                if (!_dataRequested) return;

                _dataRequested = false;
                if (e.Success && e.LastUpdate > _dataLastUpdate)
                {
                    _dataLastUpdate = DateTime.Now;
                    await LoadAndProcessData();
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

        private async Task LoadAndProcessData()
        {
            try
            {
                
                var notificationFilterApps = GetNotificationFilterApps();
                bool onlyFavorites = FavoritesMode;
                var newItems = await GetFilteredApps(onlyFavorites, SearchQuery, FilterCategory, notificationFilterApps);


                if (newItems is null)
                {
                    DataLoaded?.Invoke(this, false);
                    return;
                }

                // ? RACE CONDITION FIX: Atomare List-Ersetzung unter Lock
                int itemsToRemove;
                lock (_listLock)
                {
                    itemsToRemove = _items.Count;
                    _items = new List<AppItem>(newItems);
                }

                SortData();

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

        private List<string>? GetNotificationFilterApps()
        {
            if (string.IsNullOrEmpty(FilterNotificationCategory)) 
                return null;

            var notifications = new AppNotifications();
            var apps = notifications.GetAppNamesWithNotifications(FilterNotificationCategory);
            
            if (apps.Count == 0)
            {
                FilterNotificationCategory = string.Empty;
                return null;
            }
            
            return apps;
        }

        private bool HasActiveFilters() => 
            !string.IsNullOrEmpty(SearchQuery) || !string.IsNullOrEmpty(FilterCategory);

        public void SortData()
        {
            lock (_listLock)
            {
                var comparer = GetSortComparer();
                _items.Sort(comparer);
            }
        }

        private Comparison<AppItem> GetSortComparer() => SortOrder switch
        {
            1 => CompareByUsage,
            2 => GetUserDefinedComparer(),
            _ => _sortFavsFirst ? CompareByFavoriteThenLabel : CompareByLabel
        };

        private static AppItem SortKey(AppItem item) => item.FolderAnchor ?? item;

        private static int CompareByUsage(AppItem x, AppItem y)
        {
            int result = SortKey(y).Calls.CompareTo(SortKey(x).Calls);
            return result != 0 ? result : CompareByLabel(x, y);
        }

        private Comparison<AppItem> GetUserDefinedComparer()
        {
            var packageOrder = GetPackageOrder(FilterCategory);
            if (packageOrder is null && FavoritesMode) return CompareFavoriteSortPosition;
            if (packageOrder is not null)
            {
                var positions = packageOrder.Select((package, index) => (package, index))
                    .ToDictionary(x => x.package, x => x.index, StringComparer.OrdinalIgnoreCase);
                return (x, y) =>
                {
                    int result = positions.GetValueOrDefault(SortKey(x).PackageName, int.MaxValue)
                        .CompareTo(positions.GetValueOrDefault(SortKey(y).PackageName, int.MaxValue));
                    return result != 0 ? result : CompareByLabel(x, y);
                };
            }
            return string.IsNullOrEmpty(FilterCategory) ? CompareSortPosition : CompareCategorySortPosition;
        }

        /// <summary>Own package order of an open folder or (outside favorites mode) a custom group; otherwise null.</summary>
        private List<string>? GetPackageOrder(string filterCategory)
        {
            if (AppFolders.IsFolder(filterCategory))
                return AppFolders.Load().FirstOrDefault(f => f.Key == filterCategory)?.Packages ?? [];
            if (!FavoritesMode && AppGroups.IsGroup(filterCategory))
                return AppGroups.Load().FirstOrDefault(g => g.Key == filterCategory)?.Packages ?? [];
            return null;
        }

        private static int CompareFavoriteSortPosition(AppItem x, AppItem y)
        {
            int result = x.FavoriteSortPosition.CompareTo(y.FavoriteSortPosition);
            return result != 0 ? result : CompareByLabel(x, y);
        }

        private static int CompareSortPosition(AppItem x, AppItem y)
        {
            int result = x.SortPosition.CompareTo(y.SortPosition);
            return result != 0 ? result : CompareByLabel(x, y);
        }

        private static int CompareCategorySortPosition(AppItem x, AppItem y)
        {
            int result = x.CategorySortPosition.CompareTo(y.CategorySortPosition);
            return result != 0 ? result : CompareByLabel(x, y);
        }

        private static int CompareByFavoriteThenLabel(AppItem x, AppItem y)
        {
            int result = SortKey(y).Favorite.CompareTo(SortKey(x).Favorite);
            return result != 0 ? result : CompareByLabel(x, y);
        }

        private static int CompareByLabel(AppItem x, AppItem y) 
            => string.Compare(SortKey(x).Label, SortKey(y).Label, StringComparison.OrdinalIgnoreCase);

        public List<AppItem> GetItems(bool onlyFavs = false)
        {
            lock (_listLock)
            {
                return onlyFavs 
                    ? _items.FindAll(x => x.Favorite) 
                    : new List<AppItem>(_items);
            }
        }

        public void RemoveItem(int position)
        {
            lock (_listLock)
            {
                if ((uint)position >= (uint)_items.Count) return;
                
                _items.RemoveAt(position);
            }
            
            ElementChanged?.Invoke(this, position);
        }

        public void MoveItem(int fromPosition, int toPosition, bool save = true)
        {
            lock (_listLock)
            {
                if (fromPosition == toPosition || 
                    (uint)fromPosition >= (uint)_items.Count || 
                    (uint)toPosition >= (uint)_items.Count) 
                    return;

                if (SortOrder != 2)
                {
                    _settings.Put("ApplicationAppsSort", 2); // User defined
                    SortOrder = 2;
                }

                var item = _items[fromPosition];
                _items.RemoveAt(fromPosition);
                _items.Insert(toPosition, item);
            }

            if (save) SaveSortOrder();
        }

        /// <summary>Persists the current item order (used after a drag with deferred saving).</summary>
        public void CommitSortOrder() => SaveSortOrder();

        public bool SetCategoryForSelectedApps(string newCategory)
        {
            bool hasChanges = false;
            
            lock (_listLock)
            {
                foreach (var app in _items.Where(app => app.IsSelected && !app.IsFolder && app.Category != newCategory))
                {
                    app.Category = newCategory;
                    DataPoolApps.CategorySet(app.ID, newCategory);
                    hasChanges = true;
                }
            }
            
            return hasChanges;
        }

        private static Task<List<AppItem>?> GetFilteredApps(bool onlyFavorites = false, string searchFor = "", 
            string filterCategory = "", List<string>? filterAppList = null)
        {
            try
            {
                var allApps = DataPoolApps.GetApps();
                if (allApps is not { Count: > 0 }) 
                    return Task.FromResult<List<AppItem>?>(null);

                if (AppFolders.IsFolder(filterCategory))
                {
                    var openFolder = AppFolders.Load().FirstOrDefault(f => f.Key == filterCategory);
                    var inFolder = (openFolder?.Packages ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    // A favorite folder shows all of its apps, otherwise the favorites filter applies.
                    bool filterFavorites = onlyFavorites && openFolder?.Favorite != true;
                    var folderApps = allApps
                        .Where(app => inFolder.Contains(app.PackageName) && (!filterFavorites || app.Favorite))
                        .ToList();
                    foreach (var app in folderApps) app.FavoriteButtonShow = !filterFavorites;
                    return Task.FromResult<List<AppItem>?>(folderApps);
                }

                var groupPackages = AppGroups.IsGroup(filterCategory)
                    ? (AppGroups.Load().FirstOrDefault(g => g.Key == filterCategory)?.Packages ?? [])
                        .ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                var matching = allApps
                    .Where(app => MatchesFilters(app, false, searchFor, filterCategory, filterAppList, groupPackages))
                    .ToList();
                // In the favorites only favorite folders are shown as folder; the favorite apps of other folders appear on their own.
                var folders = AppFolders.Load().Where(folder => !onlyFavorites || folder.Favorite).ToList();
                var folderPackages = folders.SelectMany(folder => folder.Packages).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var result = matching
                    .Where(app => !folderPackages.Contains(app.PackageName) && (!onlyFavorites || app.Favorite))
                    .ToList();
                foreach (var app in result) app.FavoriteButtonShow = !onlyFavorites;
                var matchingByPackage = matching.ToDictionary(app => app.PackageName, StringComparer.OrdinalIgnoreCase);
                foreach (var folder in folders)
                {
                    var members = AppFolders.MatchingPackages(folder, matchingByPackage.Keys)
                        .Select(package => matchingByPackage[package]).ToList();
                    if (members.Count == 0) continue;
                    // The anchor is the app the folder was created on, so the folder keeps its place.
                    var anchor = members.FirstOrDefault(a => string.Equals(a.PackageName, folder.Anchor, StringComparison.OrdinalIgnoreCase))
                        ?? members[0];
                    var favoriteMembers = members.Where(a => a.Favorite).ToList();
                    int favoritePosition = onlyFavorites && favoriteMembers.Count > 0
                        ? favoriteMembers.Min(a => a.FavoriteSortPosition) : anchor.FavoriteSortPosition;
                    var tile = new AppItem(-folder.Id - 1, folder.Name, folder.Key, "", anchor.SortPosition,
                        0, folder.Favorite, false, favoritePosition, 0,
                        !onlyFavorites, anchor.CategorySortPosition, members.Max(a => a.Calls),
                        members.Sum(a => a.Notifications), false)
                    {
                        FolderKey = folder.Key,
                        FolderMembers = members,
                        FolderAnchor = anchor
                    };
                    result.Add(tile);
                }
                return Task.FromResult<List<AppItem>?>(result);
            }
            catch (Exception ex)
            {
                AppLog.Swallowed(ex);
                return Task.FromResult<List<AppItem>?>(null);
            }
        }

        private static bool MatchesFilters(AppItem app, bool onlyFavorites, string searchFor, 
            string filterCategory, List<string>? filterAppList, HashSet<string>? groupPackages) =>
            (onlyFavorites is false || app.Favorite) &&
            (string.IsNullOrEmpty(searchFor) || app.Label.Contains(searchFor, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrEmpty(filterCategory) || (groupPackages is not null
                ? groupPackages.Contains(app.PackageName) : filterCategory == app.Category)) &&
            (filterAppList is null || filterAppList.Contains(app.PackageName));

        public void SetSelected(int position, bool isSelected)
        {
            lock (_listLock)
            {
                if ((uint)position >= (uint)_items.Count || _items[position].IsSelected == isSelected) 
                    return;
                
                _items[position].IsSelected = isSelected;
            }
            
            ElementChanged?.Invoke(this, position);
        }

        public void SetFavorite(int appID, bool isFavorite)
        {
            lock (_listLock)
            {
                var app = _items.Find(x => x.ID == appID);
                if (app is not null)
                {
                    app.Favorite = DataPoolApps.FavoriteSet(appID, isFavorite);
                }
            }
        }

        public void IncrementCalls(int appID, bool checkInfluence, ref bool changeToUsageSort)
        {
            lock (_listLock)
            {
                var app = _items.Find(x => x.ID == appID);
                if (app is not null)
                {
                    app.Calls = DataPoolApps.CallsIncrement(appID, checkInfluence, ref changeToUsageSort);
                }
            }
        }

        private void SaveSortOrder()
        {
            List<int> sortOrder;
            List<string> packages;
            lock (_listLock)
            {
                sortOrder = _items.SelectMany(item => item.IsFolder
                    ? item.FolderMembers.Select(member => member.ID) : [item.ID]).ToList();
                packages = _items.SelectMany(item => item.IsFolder
                    ? item.FolderMembers.Select(member => member.PackageName) : [item.PackageName]).ToList();
            }
            if (AppFolders.IsFolder(FilterCategory))
            {
                AppFolders.SetOrder(FilterCategory, packages);
                return;
            }
            if (!FavoritesMode && AppGroups.IsGroup(FilterCategory))
            {
                AppGroups.SetOrder(FilterCategory, packages);
                return;
            }

            var allApps = DataPoolApps.GetApps().AsEnumerable();
            if (!FavoritesMode && !string.IsNullOrEmpty(FilterCategory))
                allApps = allApps.Where(app => string.Equals(app.Category, FilterCategory, StringComparison.OrdinalIgnoreCase));
            var currentOrder = allApps
                .OrderBy(app => FavoritesMode ? app.FavoriteSortPosition :
                    string.IsNullOrEmpty(FilterCategory) ? app.SortPosition : app.CategorySortPosition)
                .ThenBy(app => app.Label, StringComparer.OrdinalIgnoreCase)
                .Select(app => app.ID);
            DataPoolApps.SortOrderSet(AppFolders.MergeSortOrder(currentOrder, sortOrder), FavoritesMode, FilterCategory);
        }

        public int GetSelectedCount()
        {
            lock (_listLock)
            {
                return _items.Count(x => x.IsSelected);
            }
        }

        // ? RACE CONDITION FIX: Thread-sicherer Indexer
        public AppItem? this[int i]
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

    public sealed class AppsViewHolder : AndroidX.RecyclerView.Widget.RecyclerView.ViewHolder
    {
        public Android.Widget.FrameLayout AppCardView { get; }
        public NeoRectView AppShape { get; }
        public Android.Widget.Button ClickButton { get; }
        public Android.Widget.ImageButton AppImageButton { get; }
        public Android.Widget.TextView Name { get; }
        public Android.Widget.TextView NotificationCount { get; }
        public Android.Widget.ImageButton FavoriteButton { get; }

        public AppsViewHolder(Android.Views.View itemView, Action<Android.Widget.Button, int> clickListener, 
            Action<Android.Widget.ImageButton, int> favoriteListener) : base(itemView)
        {
            AppCardView = itemView.FindViewById<Android.Widget.FrameLayout>(Resource.Id.cardViewApp)!;
            AppShape = itemView.FindViewById<NeoRectView>(Resource.Id.roundRectViewApp)!;
            AppImageButton = itemView.FindViewById<Android.Widget.ImageButton>(Resource.Id.imageButtonApp)!;
            Name = itemView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewAppName)!;
            NotificationCount = itemView.FindViewById<Android.Widget.TextView>(Resource.Id.textViewAppNotifications)!;
            ClickButton = itemView.FindViewById<Android.Widget.Button>(Resource.Id.buttonClickApp)!;
            FavoriteButton = itemView.FindViewById<Android.Widget.ImageButton>(Resource.Id.imageButtonAppFavorite)!;

            ClickButton.Click += (_, _) => clickListener(ClickButton, LayoutPosition);
            FavoriteButton.Click += (_, _) => favoriteListener(FavoriteButton, LayoutPosition);
        }
    }
}
