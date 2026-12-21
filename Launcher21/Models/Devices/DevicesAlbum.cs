using Android.Content;
using Android.Net.Wifi;
using Android.OS;
namespace Launcher21.Models.Devices
{
    public sealed class DeviceAlbum : IDisposable
    {
        public event EventHandler<bool>? DataLoaded;
#pragma warning disable CS0067 // Event is never used
        public event EventHandler<string>? DataCleared;
#pragma warning restore CS0067
        public event EventHandler<DeviceRemovedEventArgs>? ElementRemoved;
        public event EventHandler<DeviceAddedEventArgs>? ElementAdded;
        public event EventHandler<string>? ElementChanged;
        public event EventHandler<string>? ShowMessage;
#pragma warning disable CS0067
        public event EventHandler? BulkUpdate;
#pragma warning restore CS0067
        
        // ? RACE CONDITION FIX: Lock für thread-sichere List-Zugriffe
        private readonly Lock _listLock = new();
        
        public DevicesView DevicesViewType { get; }
        public bool FavoritesMode { get; private set; }
        public bool FavoritesModeFixed { get; }
        public int SortOrder { get; private set; }
        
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

        private readonly List<DeviceCategory> _sourceTypes;
        private readonly SimpleStorage _settings;
        private List<DeviceItem> _items = [];  // ? FIX: readonly entfernt für atomare Ersetzung
        private readonly Handler _mainHandler;
        
        private DateTime _dataLastUpdate = DateTime.MinValue;
        private bool _dataRequested;
        private int _pendingInitRequestId;
        private int _messageCount;
        private bool _isDisposed;
        private int _loadRequestId;

        public DeviceAlbum(DevicesView devicesViewType, List<DeviceCategory> sourceTypes, SimpleStorage settings, bool fixedFavoriteMode = false)
        {
            DevicesViewType = devicesViewType;
            _sourceTypes = sourceTypes ?? throw new ArgumentNullException(nameof(sourceTypes));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            FavoritesModeFixed = fixedFavoriteMode;
            _mainHandler = new Handler(Looper.MainLooper!);

            // ? FIX: Initialize SortOrder and FavoritesMode from saved settings
            SortOrder = GetSortOrder();
            FavoritesMode = fixedFavoriteMode || GetFavoritesMode();

            DataPoolDevices.InitFinished += OnDataPoolInitFinished;
            DataPoolDevices.ItemUpdated += OnDataPoolItemUpdated;
            DataPoolDevices.ItemRemoved += OnDataPoolItemRemoved;
            DataPoolDevices.ItemAdded += OnDataPoolItemAdded;
            DataPoolDevices.ItemCategoryChanged += OnDataPoolItemCategoryChanged;
            DataPoolDevices.ItemsBulkUpdated += OnDataPoolItemsBulkUpdated;
        }

        public void Dispose()
        {
            if (_isDisposed) return;

            DataPoolDevices.InitFinished -= OnDataPoolInitFinished;
            DataPoolDevices.ItemUpdated -= OnDataPoolItemUpdated;
            DataPoolDevices.ItemRemoved -= OnDataPoolItemRemoved;
            DataPoolDevices.ItemAdded -= OnDataPoolItemAdded;
            DataPoolDevices.ItemCategoryChanged -= OnDataPoolItemCategoryChanged;
            DataPoolDevices.ItemsBulkUpdated -= OnDataPoolItemsBulkUpdated;
            
            lock (_listLock)
            {
                _items.Clear();
            }
            
            _isDisposed = true;
            
            GC.SuppressFinalize(this);
        }

        private async void OnDataPoolItemsBulkUpdated(object? sender, EventArgs e)
        {
            try
            {
                // Reload data to reflect structural changes (e.g., hidden/unhidden devices, group changes)
                // This re-fetches from DataPoolDevices.GetDevices() which filters out hidden devices
                await LoadData();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnDataPoolItemAdded(object? sender, string deviceID)
        {
            int index = -1;
            lock (_listLock)
            {
                // Check if already exists
                if (_items.Any(x => x.ID == deviceID)) return;

                var newItem = DataPoolDevices.GetDevices(_sourceTypes).Find(x => x.ID == deviceID);
                if (newItem != null)
                {
                    // Apply current filter logic
                    bool showAllBecauseNoFavorites = FavoritesMode && !_items.Exists(x => x.Favorite);
                    bool showFavButton = !FavoritesModeFixed && !FavoritesMode;
                    
                    if (!FavoritesMode || newItem.Favorite || showAllBecauseNoFavorites)
                    {
                        newItem.FavoriteButtonShow = showFavButton;
                        _items.Add(newItem);
                        
                        // Re-sort to find correct position
                        SortData();
                        index = _items.IndexOf(newItem);
                    }
                }
            }

            if (index >= 0)
            {
                ElementAdded?.Invoke(sender, new DeviceAddedEventArgs(deviceID, index));
            }
        }

        private void OnDataPoolItemRemoved(object? sender, string deviceID)
        {
            int index = -1;
            lock (_listLock)
            {
                index = _items.FindIndex(x => x.ID == deviceID);
                if (index >= 0)
                {
                    _items.RemoveAt(index);
                }
            }

            if (index >= 0)
            {
                ElementRemoved?.Invoke(sender, new DeviceRemovedEventArgs(deviceID, index));
            }
        }
        
        private void OnDataPoolItemUpdated(object? sender, string deviceID)
        {
            try
            {
                // ? FIX: Ensure we have the latest data from DevicesData
                // Even though DeviceItem is a class, if the object was replaced in DevicesData (e.g. during discovery),
                // we need to update our reference.
                
                var itemsToUpdate = new List<string>();

                lock (_listLock)
                {
                    // ? FIX: Also check for virtual devices that depend on this deviceID (e.g. Sensors as Tiles)
                    // We need to fetch the potentially updated list including virtual items
                    var allDevices = DataPoolDevices.GetDevices(_sourceTypes);

                    for (int i = 0; i < _items.Count; i++)
                    {
                        // Check exact match OR virtual device match (starts with ID + "_S_")
                        if (_items[i].ID == deviceID || _items[i].ID.StartsWith(deviceID + "_S_"))
                        {
                            var targetId = _items[i].ID;
                            var updatedItem = allDevices.Find(x => x.ID == targetId);

                            if (updatedItem != null)
                            {
                                if (!ReferenceEquals(_items[i], updatedItem))
                                {
                                    _items[i] = updatedItem;
                                }
                                itemsToUpdate.Add(targetId);
                            }
                        }
                    }
                }

                foreach (var id in itemsToUpdate)
                {
                    ElementChanged?.Invoke(sender, id);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Handle category changes: If device category changed, remove it from this list if it no longer matches,
        /// or add it if it now matches. This allows devices to move between Lights and Switches tabs.
        /// </summary>
        private void OnDataPoolItemCategoryChanged(object? sender, string deviceID)
        {
            int removedIndex = -1;
            int addedIndex = -1;

            lock (_listLock)
            {
                // Check if device is currently in our filtered list
                removedIndex = _items.FindIndex(x => x.ID == deviceID);
                
                // Get updated device from DevicesData
                var updatedDevice = DataPoolDevices.GetDevices(_sourceTypes).Find(x => x.ID == deviceID);
                
                if (removedIndex >= 0 && updatedDevice is null)
                {
                    // Device was in our list but no longer matches our filter ? remove it
                    _items.RemoveAt(removedIndex);
                }
                else if (removedIndex < 0 && updatedDevice is not null)
                {
                    // Device wasn't in our list but now matches our filter ? add it
                    bool showAllBecauseNoFavorites = FavoritesMode && !_items.Exists(x => x.Favorite);
                    bool showFavButton = !FavoritesModeFixed && !FavoritesMode;

                    if (!FavoritesMode || updatedDevice.Favorite || showAllBecauseNoFavorites)
                    {
                        updatedDevice.FavoriteButtonShow = showFavButton;
                        _items.Add(updatedDevice);
                        SortData();
                        addedIndex = _items.IndexOf(updatedDevice);
                    }
                }
                else if (removedIndex >= 0 && updatedDevice is not null)
                {
                    // Device is still in our list after category change ? just update reference
                    if (!ReferenceEquals(_items[removedIndex], updatedDevice))
                    {
                        _items[removedIndex] = updatedDevice;
                    }
                }
            }

            // Fire events outside lock
            if (removedIndex >= 0 && addedIndex < 0)
            {
                ElementRemoved?.Invoke(sender, new DeviceRemovedEventArgs(deviceID, removedIndex));
            }
            else if (addedIndex >= 0)
            {
                ElementAdded?.Invoke(sender, new DeviceAddedEventArgs(deviceID, addedIndex));
            }
            else if (removedIndex >= 0)
            {
                // Device was updated in place
                ElementChanged?.Invoke(sender, deviceID);
            }
        }

        public async void DataLoad(bool forceReload = false, bool userInteraction = false)
        {
            try
            {
                int requestId = Interlocked.Increment(ref _loadRequestId);
                _dataRequested = true;
                Volatile.Write(ref _pendingInitRequestId, 0);
                
                // ? NEW: Load existing data immediately if available (e.g. from saved file)
                // This prevents waiting for the full Init (which might include 15s discovery)
                // before showing the cached devices.
                // Skip pre-load when forceReload=true - the forceReload block below already
                // calls LoadData, so doing it here too would fire DataLoaded twice.
                if (!forceReload && DataPoolDevices.Devices.Count > 0)
                {
                    await LoadData(userInteraction, requestId);
                }
                
                // ? FIX: forceReload should only reload data, NOT trigger new discovery
                // The device is already in _devices, we just need to refresh the list
                if (forceReload)
                {
                    // Just reload from current _devices without starting discovery
                    await LoadData(userInteraction, requestId);
                    _dataRequested = false;
                }
                else if (!DataPoolDevices.IsInitialized)
                {
                    Volatile.Write(ref _pendingInitRequestId, requestId);
                    await DataPoolDevices.Init(forceInit: false);
                    await LoadData(userInteraction, requestId); // Reload again after init
                    _dataRequested = false;
                    Volatile.Write(ref _pendingInitRequestId, 0);
                }
                else if (DataPoolDevices.Devices.Count == 0)
                {
                    // If initialized but empty (and we didn't load above), try loading now
                    await LoadData(userInteraction, requestId);
                    _dataRequested = false;
                }
                else
                {
                    _dataRequested = false;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnDataPoolInitFinished(object? sender, DataPoolInitEventArgs e)
        {
            if (!_dataRequested) return;

            _dataRequested = false;
            int pendingRequestId = Volatile.Read(ref _pendingInitRequestId);
            if (pendingRequestId == 0)
            {
                return;
            }

            if (e.Success && e.LastUpdate > _dataLastUpdate)
            {
                _dataLastUpdate = DateTime.Now;
                
                // Load data on background thread, but invoke event on UI thread
                await Task.Run(async () =>
                {
                    await LoadData(false, pendingRequestId);
                }).ConfigureAwait(false);
            }
            else
            {
                if (pendingRequestId == Volatile.Read(ref _loadRequestId))
                {
                    DataLoaded?.Invoke(this, DataPoolDevices.IsInitialized);
                }
            }

            Volatile.Write(ref _pendingInitRequestId, 0);
        }

        private async Task LoadData(bool userInteraction = false, int requestId = 0)
        {
            try
            {
                var (filteredItems, dataChanged) = await GetDevicesFiltered(userInteraction, FavoritesMode, FavoritesModeFixed);

                if (requestId != 0 && requestId != Volatile.Read(ref _loadRequestId))
                {
                    return;
                }

                lock (_listLock)
                {
                    _items = filteredItems;
                    SortOrder = GetSortOrder();
                    SortData();
                }

                _mainHandler.Post(() =>
                {
                            DataLoaded?.Invoke(this, true);
                        });
                    }
                    catch (Exception)
                    {
                        _mainHandler.Post(() =>
                {
                    DataLoaded?.Invoke(this, false);
                });
            }
        }

        // ? FIX: Rückgabe geändert: (Liste, hasFavorites)
        private async Task<(List<DeviceItem>, bool)> GetDevicesFiltered(bool userInteraction = false, bool onlyFavorites = false, bool fixedFavoriteMode = false)
        {
            try
            {
                var allDevices = DataPoolDevices.GetDevices(_sourceTypes);

                // ? NEW: Get current Wifi SSID for filtering
                string? currentSSID = null;
                try
                {
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
                    {
                        var connectivityManager = (Android.Net.ConnectivityManager?)Android.App.Application.Context.GetSystemService(Context.ConnectivityService);
                        var networkCapabilities = connectivityManager?.GetNetworkCapabilities(connectivityManager.ActiveNetwork);
                        var wifiInfo = (Android.Net.Wifi.WifiInfo?)networkCapabilities?.TransportInfo;
                        currentSSID = wifiInfo?.SSID?.Replace("\"", "")?.Trim();
                    }
                    else
                    {
#pragma warning disable CA1422
                        var wifiManager = (WifiManager?)Android.App.Application.Context.GetSystemService(Context.WifiService);
                        currentSSID = wifiManager?.ConnectionInfo?.SSID?.Replace("\"", "")?.Trim();
#pragma warning restore CA1422
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // ? FIX: If SSID is unknown (e.g. no permission) or null, treat as valid to avoid hiding all devices
                bool isSSIDKnown = !string.IsNullOrEmpty(currentSSID) && !string.Equals(currentSSID, "<unknown ssid>", StringComparison.OrdinalIgnoreCase);

                bool hasFavorites = allDevices.Exists(x => x.Favorite);

                // ? FIX: Wenn Favorites-Modus aktiv ABER keine Favorites existieren ? zeige ALLE Gerte mit Favorite-Button
                // Der Modus bleibt aktiviert, aber es werden alle Gerte angezeigt
                bool showAllBecauseNoFavorites = onlyFavorites && allDevices.Count > 0 && !hasFavorites;
                
                if (showAllBecauseNoFavorites && userInteraction && _messageCount < 2)
                {
                    _messageCount++;
                    ShowMessage?.Invoke(this, Android.App.Application.Context.Resources?.GetString(Resource.String.MsgNoFavorites) ?? string.Empty);
                }

                // ? FIX: Favorite-Button wird NUR angezeigt wenn:
                // - Nicht im fixedFavoriteMode UND
                // - Nicht im Favorites-Modus (onlyFavorites=false)
                // Wenn wir im Favorites-Modus sind (auch wenn wir alle anzeigen weil keine Favoriten da sind),
                // sollen die Sterne ausgeblendet sein.
                bool showFavButton = !fixedFavoriteMode && !onlyFavorites;
                

                bool hideHiddenGroups = _settings.Get("DevicesTabMode", 0) == 0;
                var filteredList = allDevices
                    .Where(item => !hideHiddenGroups || !DataPoolDevices.IsCustomGroupHidden(item.CustomGroupName))
                    .Where(item => 
                        (!onlyFavorites || item.Favorite || showAllBecauseNoFavorites)) // Zeige alle wenn keine Favoriten
                        // ? FIX: Don't filter by SSID here. DevicesData already handles loading the correct devices.
                        // If we filter again here, we might hide devices that DevicesData loaded (e.g. if one context got SSID and the other didn't).
                        // (!isSSIDKnown || string.IsNullOrEmpty(item.WifiSSID) || item.WifiSSID == currentSSID)) 
                    .Select(item =>
                    {
                        // Debug log for potential mismatches
                        if (isSSIDKnown && !string.IsNullOrEmpty(item.WifiSSID) && item.WifiSSID != currentSSID)
                        {
                        }

                        return item;
                    })
                                .ToList();


                            return (filteredList, hasFavorites);
                        }
                        catch (Exception)
                        {
                            return ([], false);
                        }
                    }

        public void SortData()
        {
            // Re-evaluate FavoriteButtonShow status for all items as filter mode or favorite status might have changed
            bool showFavButton = !FavoritesModeFixed && !FavoritesMode;

            lock (_listLock)
            {
                foreach (var item in _items)
                {
                    item.FavoriteButtonShow = showFavButton;
                }

                // List.Sort is unstable: every comparison ends with the unique ID so equal keys
                // (same label/position/calls) keep a deterministic order across reloads.
                _items.Sort(SortOrder switch
                {
                    1 => (x, y) => // By usage
                    {
                        int result = y.Calls.CompareTo(x.Calls);
                        if (result == 0) result = CompareLabels(x.Label, y.Label);
                        return result != 0 ? result : string.CompareOrdinal(x.ID, y.ID);
                    },
                    2 => (x, y) => // User defined
                    {
                        int sortPosX = _roomMode ? (FavoritesMode ? x.RoomFavoriteSortPosition : x.RoomSortPosition) : FavoritesMode ? x.FavoriteSortPosition : x.SortPosition;
                        int sortPosY = _roomMode ? (FavoritesMode ? y.RoomFavoriteSortPosition : y.RoomSortPosition) : FavoritesMode ? y.FavoriteSortPosition : y.SortPosition;
                        int result = sortPosX.CompareTo(sortPosY);
                        if (result == 0) result = CompareLabels(x.Label, y.Label);
                        return result != 0 ? result : string.CompareOrdinal(x.ID, y.ID);
                    },
                    _ => (x, y) => // Alphabetical
                    {
                        int result = CompareLabels(x.Label, y.Label);
                        return result != 0 ? result : string.CompareOrdinal(x.ID, y.ID);
                    }
                });
            }
        }

        private static int CompareLabels(string? x, string? y)
            => System.Globalization.CultureInfo.CurrentCulture.CompareInfo.Compare(x?.Trim(), y?.Trim(),
                System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.NumericOrdering);

        public List<DeviceItem> GetItems(bool onlyFavs = false)
        {
            lock (_listLock)
            {
                return onlyFavs 
                    ? [.. _items.Where(x => x.Favorite)] 
                    : [.. _items];
            }
        }

        public void HideItem(int position)
        {
            lock (_listLock)
            {
                if ((uint)position >= (uint)_items.Count) return;
                
                var item = _items[position];
                DataPoolDevices.HideDevice(item.Category, item.ID);
                _items.RemoveAt(position);
            }
        }

        public void RemoveItem(int position)
        {
            lock (_listLock)
            {
                if ((uint)position >= (uint)_items.Count) return;
                
                var item = _items[position];
                DataPoolDevices.RemoveDevice(item.ID);
                _items.RemoveAt(position);
            }
        }

        public void MoveItem(int fromPosition, int toPosition, bool save = true)
        {
            lock (_listLock)
            {
                if (fromPosition == toPosition || (uint)fromPosition >= (uint)_items.Count || (uint)toPosition >= (uint)_items.Count)
                    return;

                SetSortOrder(2); // User defined
                var item = _items[fromPosition];
                _items.RemoveAt(fromPosition);
                _items.Insert(toPosition, item);
            }
            if (save) SaveSortOrder();
        }

        /// <summary>Persists the current item order (used after a drag with deferred saving).</summary>
        public void CommitSortOrder() => SaveSortOrder();

        public void MoveGroup(DeviceGroup fromGroup, DeviceGroup toGroup, bool movingDown)
        {
            lock (_listLock)
            {
                var fromItems = _items.Where(x => x.Group == fromGroup).ToList();
                var toItems = _items.Where(x => x.Group == toGroup).ToList();

                if (fromItems.Count == 0 || toItems.Count == 0) return;

                // Remove source items from list
                _items.RemoveAll(x => x.Group == fromGroup);

                // Find index of first target item (since we modified list, find dynamic)
                int targetIndex = _items.FindIndex(x => x.Group == toGroup);
                
                if (targetIndex < 0) 
                {
                    // Should not happen if filtered list is consistent
                    // Fallback: append
                    _items.AddRange(fromItems);
                }
                else
                {
                    // If moving down, we want to be AFTER the target group
                    if (movingDown)
                    {
                        // Insert after the last item of toGroup
                        // Since _items contains mixed items if we inserted? No, targetIndex is start of block.
                        // We need to skip all items of toGroup.
                        // Assuming contiguous blocks (which display list enforces, but internal list might be mixed until we sort!)
                        // Since we are forcing manual order, we consolidate.
                        
                        int count = _items.Count(x => x.Group == toGroup);
                        _items.InsertRange(targetIndex + count, fromItems);
                    }
                    else
                    {
                        // Moving up: Insert BEFORE the target group start
                        _items.InsertRange(targetIndex, fromItems);
                    }
                }
                
                SetSortOrder(2); 
            }
            SaveSortOrder();
        }

        private void SaveSortOrder()
        {
            List<string> sortOrder;
            lock (_listLock)
            {
                sortOrder = [.. _items.Select(item => item.ID)];
            }
            DataPoolDevices.SortOrderSet(_sourceTypes, sortOrder, FavoritesMode, _roomMode);
        }

        public void SetFavorite(string deviceID, bool isFavorite)
        {
            lock (_listLock)
            {
                var item = _items.Find(x => x.ID == deviceID);
                if (item is { })
                {
                    item.Favorite = DataPoolDevices.FavoriteSet(DataPoolDevices.GetDeviceSourceType(deviceID), deviceID, isFavorite);
                }
            }
        }

        public void CallsIncrement(string deviceID, bool checkInfluence, ref bool changeToSortOrderByUsage)
        {
            lock (_listLock)
            {
                var item = _items.Find(x => x.ID == deviceID);
                if (item is { })
                {
                    item.Calls = DataPoolDevices.CallsIncrement(DataPoolDevices.GetDeviceSourceType(deviceID), deviceID, checkInfluence, ref changeToSortOrderByUsage);
                }
            }
        }

        private bool _roomMode;
        public bool RoomMode
        {
            get => _roomMode;
            set
            {
                if (_roomMode == value) return;
                _roomMode = value;
                FavoritesMode = FavoritesModeFixed || GetFavoritesMode();
                SortOrder = GetSortOrder();
                SortData();
            }
        }

        public int GetSortOrder() => _roomMode ? _settings.Get("DevicesRoomsSort", 0) : DevicesViewType switch
        {
            DevicesView.Lights => _settings.Get("DevicesLightsSort", 0),
            DevicesView.Switches => _settings.Get("DevicesSwitchesSort", 0),
            DevicesView.Sensors => _settings.Get("DevicesSensorsSort", 0),
            DevicesView.Climate => _settings.Get("DevicesClimateSort", 0),
            _ => 2 // Default to user-defined sorting
        };

        public void SetSortOrder(int sortOrder)
        {
            SortOrder = sortOrder;
            var key = _roomMode ? "DevicesRoomsSort" : DevicesViewType switch
            {
                DevicesView.Lights => "DevicesLightsSort",
                DevicesView.Switches => "DevicesSwitchesSort",
                DevicesView.Sensors => "DevicesSensorsSort",
                DevicesView.Climate => "DevicesClimateSort",
                _ => null
            };
            
            if (key is not null)
            {
                _settings.Put(key, sortOrder);
            }
        }

        public bool GetFavoritesMode() => _roomMode ? _settings.Get("DevicesRoomsFavoritesMode", true) : DevicesViewType switch
        {
            DevicesView.Lights => _settings.Get("DevicesLightsFavoritesMode", true),
            DevicesView.Switches => _settings.Get("DevicesSwitchesFavoritesMode", true),
            DevicesView.Sensors => _settings.Get("DevicesSensorsFavoritesMode", true),
            DevicesView.Climate => _settings.Get("DevicesClimateFavoritesMode", true),
            _ => false
        };

        public void SetFavoritesMode(bool favoritesMode)
        {
            FavoritesMode = favoritesMode;
            var key = _roomMode ? "DevicesRoomsFavoritesMode" : DevicesViewType switch
            {
                DevicesView.Lights => "DevicesLightsFavoritesMode",
                DevicesView.Switches => "DevicesSwitchesFavoritesMode",
                DevicesView.Sensors => "DevicesSensorsFavoritesMode",
                DevicesView.Climate => "DevicesClimateFavoritesMode",
                _ => null
            };
            
            if (key is not null)
            {
                _settings.Put(key, favoritesMode);
            }
        }

        // Pass-through methods to DataPoolDevices        
        public bool GetSelected(string deviceID) => DataPoolDevices.GetSelected(deviceID);
        public void SetSelected(string deviceID, bool isSelected, bool raiseEvent = false) 
            => DataPoolDevices.SetSelected(deviceID, isSelected, raiseEvent);
        public void SetSelectedAll(bool isSelected, bool onlyFavorites = false) 
        {
            List<string> idsToUpdate = [];
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;

                foreach (var item in _items)
                {
                    if (!useAll && onlyFavorites && !item.Favorite) continue;
                    idsToUpdate.Add(item.ID);
                }
            }
            
            if (idsToUpdate.Count > 0)
            {
                DataPoolDevices.SetSelectedBulk(idsToUpdate, isSelected);
            }
        }

        public bool GetPower(String deviceID) => DataPoolDevices.GetPower(deviceID);
        public void SetPower(String deviceID, bool isOn) => DataPoolDevices.SetPower(deviceID, isOn);

        public void SwitchPowerForSelected(bool onlyFavorites = false) 
        {
            lock (_listLock)
            {
                // Auto-select all if nothing selected in this view
                if (!_items.Exists(x => x.IsSelected))
                {
                    SetSelectedAll(true, onlyFavorites);
                }

                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;

                var selectedItems = _items.Where(x => x.IsSelected && (useAll || !onlyFavorites || x.Favorite)).ToList();
                if (selectedItems.Count == 0) return;

                // Determine target state (logic from DevicesData: if more ON than OFF => Turn OFF)
                int countOn = selectedItems.Count(x => x.On);
                int countOff = selectedItems.Count - countOn;
                bool newValue = !(countOn >= countOff);

                foreach (var item in selectedItems)
                {
                    DataPoolDevices.SetPower(item.ID, newValue);
                }
            }
        }

        public int GetBrightness(string deviceID) => DataPoolDevices.GetBrightness(deviceID);
        public void SetBrightness(string deviceID, byte brightness) 
            => DataPoolDevices.SetBrightness(deviceID, brightness);

        public int GetBrightnessAverageForSelected(bool onlyFavorites = false) 
        {
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;


                var selectedItems = _items.Where(x => x.IsSelected && x.SupportsBrightness && (useAll || !onlyFavorites || x.Favorite)).ToList();
                if (selectedItems.Count == 0) return 0;

                return (int)selectedItems.Average(x => x.LightBrightness);
            }
        }

        public void SetBrightnessForSelected(byte brightness, bool onlyFavorites = false) 
        {
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;

                foreach (var item in _items)
                {
                    if (item.IsSelected && item.SupportsBrightness && (useAll || !onlyFavorites || item.Favorite))
                    {
                        // If device is OFF, turn it ON first so the brightness command is actually sent
                        if (!item.On)
                        {
                            DataPoolDevices.SetPower(item.ID, true);
                        }
                        DataPoolDevices.SetBrightness(item.ID, brightness);
                    }
                }
            }
        }

        public ColorRGBW GetColor(string deviceID) => DataPoolDevices.GetColor(deviceID);
        public void SetColor(string deviceID, ColorRGBW newColor) 
            => DataPoolDevices.SetColor(deviceID, newColor);

        public void SetColorForSelected(ColorRGBW newColor, bool onlyFavorites = false) 
        {
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;

                foreach (var item in _items)
                {
                    if (item.IsSelected && (useAll || !onlyFavorites || item.Favorite))
                    {
                        DataPoolDevices.SetColor(item.ID, newColor);
                    }
                }
            }
        }

        public int GetPreset(string deviceID) => DataPoolDevices.GetPreset(deviceID);
        public void SetPreset(string deviceID, int newPreset) 
            => DataPoolDevices.SetPreset(deviceID, newPreset);

        public void SetPresetForSelected(int newPreset, bool onlyFavorites) 
        {
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;

                foreach (var item in _items)
                {
                    if (item.IsSelected && (useAll || !onlyFavorites || item.Favorite))
                    {
                        DataPoolDevices.SetPreset(item.ID, newPreset);
                    }
                }
            }
        }

        public void SetColorTemperature(string deviceID, int mireds)
            => DataPoolDevices.SetColorTemperature(deviceID, mireds);

        public void SetColorTemperatureForSelected(int mireds, bool onlyFavorites = false)
        {
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;

                foreach (var item in _items)
                {
                    if (item.IsSelected && item.Type == DeviceType.LightCT && (useAll || !onlyFavorites || item.Favorite))
                    {
                        DataPoolDevices.SetColorTemperature(item.ID, mireds);
                    }
                }
            }
        }

        // Restore missing methods (Corrected implementation for DeviceAlbum)
        public bool GetIsRGBW(string deviceID) => DataPoolDevices.GetIsRGBW(deviceID);

        public bool GetSelectedIncludesRGBW(bool onlyFavorites = false) 
        {
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;
                
                return _items.Exists(x => x.IsSelected && x.Type == DeviceType.LightRGBW && (useAll || !onlyFavorites || x.Favorite));
            }
        }

        public int GetWhiteIntensity(string deviceID) => DataPoolDevices.GetWhiteIntensity(deviceID);

        public int GetWhiteIntensityAverageForSelected(bool onlyFavorites = false) 
        {
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;

                var selectedItems = _items.Where(x => x.IsSelected && x.Type == DeviceType.LightRGBW && x.LightWhiteIntensity >= 0 && (useAll || !onlyFavorites || x.Favorite)).ToList();
                
                return selectedItems.Count == 0 ? -1 : (int)selectedItems.Average(x => x.LightWhiteIntensity);
            }
        }

        public int GetEffect(string deviceID) => DataPoolDevices.GetEffect(deviceID);
        
        public void SetEffectForSelected(int newEffect, bool onlyFavorites) 
        {
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;

                foreach (var item in _items)
                {
                    if (item.IsSelected && (useAll || !onlyFavorites || item.Favorite))
                    {
                        DataPoolDevices.SetEffect(item.ID, newEffect);
                    }
                }
            }
        }
        
        // ? NEW: TRV Target Temperature
        public void SetTargetTemperature(string deviceID, float temperature) 
            => DataPoolDevices.SetTargetTemperature(deviceID, temperature);
        
        public bool GetSelectedIncludesActiveEffect(bool onlyFavorites = false)
        {
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;

                return _items.Exists(x => x.IsSelected && x.HasActiveEffect && (useAll || !onlyFavorites || x.Favorite));
            }
        }

        public Task<List<DevicePreset>> GetDevicePresets(string deviceID)
            => DataPoolDevices.GetDevicePresets(deviceID);
        
        public async Task<List<DevicePreset>> GetPresetsForSelected(bool onlyFavorites = false)
        {
            List<string> deviceIds = [];
            lock (_listLock)
            {
                bool hasFavorites = onlyFavorites && _items.Exists(x => x.Favorite);
                bool useAll = onlyFavorites && !hasFavorites;
                
                deviceIds = [.. _items
                    .Where(x => x.IsSelected && (useAll || !onlyFavorites || x.Favorite))
                    .Select(x => x.ID)];
            }

            if (deviceIds.Count == 0) return [];
            
            var allPresets = new List<DevicePreset>();
            foreach(var id in deviceIds)
            {
                var presets = await DataPoolDevices.GetDevicePresets(id);
                foreach(var p in presets)
                {
                    if (!allPresets.Any(existing => existing.Id == p.Id))
                        allPresets.Add(p);
                }
            }
            return [.. allPresets.OrderBy(p => p.Id)];
        }
    }
}
