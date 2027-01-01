using Android.Views;
using Android.Views.Animations;
using AndroidX.ConstraintLayout.Widget;
using AndroidX.RecyclerView.Widget;
using Launcher21;
using Launcher21.Models;
using Launcher21.Models.Devices;
using Microsoft.Maui.ApplicationModel;

namespace Launcher21.Models.Devices
{
    public sealed class DeviceAlbumAdapter : RecyclerView.Adapter, ItemTouchHelperAdapter, IItemDropAdapter, IDisposable
    {
        private const int RecyclerViewCacheSize = 30;
        private const int ExpectedMaxSecondsForDataLoad = 3;

        private const double PowerButtonScale = 1.7;
        private const double GroupControlScale = 1.3;
        private const int GroupButtonVerticalGapDp = 5;
        private const int CardSizeDefault = 5;
        private const int CardSizeMin = 4;
        private const int CardSizeMax = 6;

        private static readonly System.Text.RegularExpressions.Regex SensorTypeSuffixRegex =
            new(@"[\s_:]*\d+\s*$", System.Text.RegularExpressions.RegexOptions.Compiled);

        public event EventHandler<bool>? DataSet;
        public event EventHandler<bool>? DataUpdated;
        public event EventHandler? ItemsChanged;
        public event EventHandler? SelectionChanged;
        public event EventHandler<DeviceItem>? ItemClick;
        public event EventHandler<RecyclerView>? RecyclerViewAttached;
        public event EventHandler<double>? DisableViewPager;
        /// <summary>
        /// Fired whenever the calculated card height changes.
        /// The event argument is the new card height in pixels.
        /// Subscribers (e.g. the group list adapter) can react immediately so
        /// both panes always show the same tile height.
        /// </summary>
        public event EventHandler<int>? CardHeightChanged;

        private readonly DevicesView _devicesViewType;
        private readonly List<DeviceCategory> _sourceTypes;
        private readonly RecyclerViewDataManager _dataManager;
        private readonly SimpleStorage _settings;
        private readonly DeviceAlbum _album;
        private readonly List<object> _displayItems = [];
        private readonly List<object> _lastDataSet = [];
        // Groups are collapsed by default, this set tracks which ones are expanded
        private readonly HashSet<DeviceGroup> _expandedGroups = [];
        private readonly HashSet<string> _expandedCustomGroups = [];
        
        private CardSize _cardSize = new();
        private ItemTouchHelper? _itemTouchHelper;
        private bool _fastRefreshPending;

        /// <summary>
        /// Assigns a new card size and fires <see cref="CardHeightChanged"/> when the height differs.
        /// Use this instead of assigning _cardSize directly.
        /// </summary>
        private void ApplyCardSize(CardSize newSize)
        {
            bool heightChanged = newSize.CardHeight != _cardSize.CardHeight;
            _cardSize = newSize;
            if (heightChanged && newSize.CardHeight > 0)
                CardHeightChanged?.Invoke(this, newSize.CardHeight);
        }
        private bool _isDisposed;
        private bool _isSettingsDialogOpen;

        public bool IsInteractiveControlBeingTouched => false;

        /// <summary>
        /// Current card height in pixels, as calculated by GetCardSize.
        /// Used by the group list adapter in dual-pane mode to match card heights.
        /// </summary>
        public int CurrentCardHeight => _cardSize.CardHeight;

        // New property for filtering by group
        private DeviceGroup? _groupFilter;
        public DeviceGroup? GroupFilter
        {
            get => _groupFilter;
            set
            {
                if (_groupFilter != value)
                {
                    _groupFilter = value;
                    // Force recalculation of card size when group filter changes
                    ApplyCardSize(GetCardSize());
                    UpdateView();
                }
            }
        }

        /// <summary>
        /// Filter by custom group name. When set, only devices matching this custom group are shown.
        /// </summary>
        public const string UnassignedRoomFilter = "__UNASSIGNED_DEVICES__";

        private bool MatchesRoom(DeviceItem x) => _customGroupFilterName == UnassignedRoomFilter
            ? string.IsNullOrWhiteSpace(x.CustomGroupName)
            : x.CustomGroupName == _customGroupFilterName;

        private string? _customGroupFilterName;
        public string? CustomGroupFilterName
        {
            get => _customGroupFilterName;
            set
            {
                if (_customGroupFilterName != value)
                {
                    _customGroupFilterName = value;
                    _album.RoomMode = !string.IsNullOrEmpty(value);
                    ApplyCardSize(GetCardSize());
                    UpdateView();
                }
            }
        }

        private string GetGroupExpandedKey(DeviceGroup group, string? customGroupName)
            => $"DevicesGroupExpanded_{_devicesViewType}_{(string.IsNullOrEmpty(customGroupName) ? group.ToString() : customGroupName)}";

        private string GetGroupExpandedKey(GroupItem groupItem) => !string.IsNullOrEmpty(groupItem.Category)
            ? $"DevicesGroupExpanded_Rooms_{groupItem.Category}"
            : GetGroupExpandedKey(groupItem.Group, groupItem.CustomGroupName);

        private bool IsRoomList => !string.IsNullOrEmpty(_customGroupFilterName);

        private static readonly string[] RoomCategoryOrder = [DeviceCategoryNames.Light, DeviceCategoryNames.Switch, DeviceCategoryNames.Climate, DeviceCategoryNames.Sensor];

        // Category groups in room lists follow the tab order from the settings (FunctionsOrder ids 2-5).
        private int GetRoomCategoryIndex(string category)
        {
            int id = Array.IndexOf(RoomCategoryOrder, category) + 2;
            if (id < 2) return int.MaxValue;
            int index = Array.IndexOf(_settings.Get("FunctionsOrder", "1,2,3,4,5").Split(','), id.ToString());
            return index >= 0 ? index : 100 + id;
        }

        private string? GetCategoryTemperatureText(GroupItem header)
        {
            if (!IsRoomList) return null;
            var items = _album.GetItems().Where(x => MatchesRoom(x) && GroupMatches(header, x)).ToList();
            string? sensorId = DataPoolDevices.GetGroupTemperatureSensor(_customGroupFilterName);
            var preferred = items.Find(x => x.ID == sensorId);
            return DataPoolDevices.GetTemperatureText(preferred)
                ?? items.Where(DataPoolDevices.HasTemperature).Select(DataPoolDevices.GetTemperatureText).FirstOrDefault(t => t is not null);
        }

        private void RefreshCategoryHeader(DeviceItem device)
        {
            if (!IsRoomList) return;
            int pos = _displayItems.FindIndex(x => x is GroupItem g && !string.IsNullOrEmpty(g.Category)
                && string.Equals(g.Category, device.Category, StringComparison.OrdinalIgnoreCase));
            if (pos < 0 || _displayItems[pos] is not GroupItem header) return;
            var items = _album.GetItems().Where(x => MatchesRoom(x) && GroupMatches(header, x)).ToList();
            bool anyOn = ScopeToSelection(items).Any(x => x.IsOnline && DataPoolDevices.IncludeInGroupPower(x) && DataPoolDevices.IsGroupOn(x));
            bool anySelected = items.Any(x => x.IsSelected && IsSelectableDevice(x));
            bool anyOnline = items.Any(x => x.IsOnline);
            if (header.IsPowerOn == anyOn && header.IsSelected == anySelected && header.AnyOnline == anyOnline
                && !DataPoolDevices.HasTemperature(device)) return;
            header.IsPowerOn = anyOn;
            header.IsSelected = anySelected;
            header.AnyOnline = anyOnline;
            _dataManager.RecyclerView.Post(() =>
            {
                try { NotifyItemChanged(pos, "state"); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private static bool GroupMatches(GroupItem g, DeviceItem x) =>
            !string.IsNullOrEmpty(g.Category)
                ? string.Equals(x.Category, g.Category, StringComparison.OrdinalIgnoreCase)
                : !string.IsNullOrEmpty(g.CustomGroupName)
                    ? x.CustomGroupName == g.CustomGroupName
                    : x.Group == g.Group && string.IsNullOrEmpty(x.CustomGroupName);

        private static string GetCategoryTitle(string category)
        {
            var res = Android.App.Application.Context.Resources;
            return category switch
            {
                DeviceCategoryNames.Light => res?.GetString(Resource.String.Lights) ?? category,
                DeviceCategoryNames.Switch => res?.GetString(Resource.String.Switches) ?? category,
                DeviceCategoryNames.Sensor => res?.GetString(Resource.String.Sensors) ?? category,
                DeviceCategoryNames.Climate => res?.GetString(Resource.String.Climate) ?? category,
                _ => category
            };
        }

        public DeviceAlbumAdapter(Activity contextActivity, DevicesView devicesViewType, List<DeviceCategory> sourceTypes, 
            SimpleStorage settings, RecyclerView recyclerView, bool fixedFavoriteMode = false)
        {
            _devicesViewType = devicesViewType;
            _sourceTypes = sourceTypes ?? throw new ArgumentNullException(nameof(sourceTypes));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _album = new DeviceAlbum(devicesViewType, _sourceTypes, _settings, fixedFavoriteMode);
            HasStableIds = true;
            // ? TEST: Disable SnapHelper to improve scroll performance
            _dataManager = new RecyclerViewDataManager(contextActivity, recyclerView, this, RecyclerViewCacheSize, ExpectedMaxSecondsForDataLoad, enableSnap: false);

            SubscribeToEvents();
        }


        private void SubscribeToEvents()
        {
            _dataManager.DataSet += OnDataManagerDataSet;
            _album.DataLoaded += OnDataLoadFinished;
            _album.DataCleared += OnDataCleared;
            _album.ElementChanged += OnItemChanged;
            _album.ElementRemoved += OnItemRemoved;
            _album.ElementAdded += OnItemAdded;
            _album.BulkUpdate += OnBulkUpdate;
            _album.ShowMessage += OnShowMessage;
            DataPoolDevices.PollCycleCompleted += OnPollCycleCompleted;
        }

        private void UnsubscribeFromEvents()
        {
            _dataManager.DataSet -= OnDataManagerDataSet;
            _album.DataLoaded -= OnDataLoadFinished;
            _album.DataCleared -= OnDataCleared;
            _album.ElementChanged -= OnItemChanged;
            _album.ElementRemoved -= OnItemRemoved;
            _album.ElementAdded -= OnItemAdded;
            _album.BulkUpdate -= OnBulkUpdate;
            _album.ShowMessage -= OnShowMessage;
            DataPoolDevices.PollCycleCompleted -= OnPollCycleCompleted;
        }

        public new void Dispose()
        {
            if (_isDisposed) return;

            StopAllAnimations();
            if (DeviceActionPopup.RunBuiltin == _runBuiltinHandler) DeviceActionPopup.RunBuiltin = null;
            _runBuiltinHandler = null;
            UnsubscribeFromEvents();
            _dataManager.Dispose();
            _album.Dispose();
            _lastDataSet.Clear();
            
            _isDisposed = true;
            base.Dispose();
            
            GC.SuppressFinalize(this);
        }

        public override int ItemCount => _displayItems.Count;

        public override long GetItemId(int position)
        {
            if ((uint)position >= (uint)_displayItems.Count)
                return RecyclerView.NoId;

            return _displayItems[position] switch
            {
                DeviceItem d => d.ID.GetHashCode() & 0x7FFFFFFF,
                GroupItem g  => (long)(g.ID.GetHashCode() & 0x7FFFFFFF) | 0x1_0000_0000L,
                SpacerItem   => (long)position | unchecked((long)0x2_0000_0000L),
                _            => RecyclerView.NoId
            };
        }

        public override int GetItemViewType(int position)
        {
            return _displayItems[position] switch
            {
                GroupItem => 1,
                SpacerItem => 2,
                _ => 0
            };
        }

        public void DataLoad(bool forceReload = false, bool userInteraction = false)
        {
            _fastRefreshPending = userInteraction && !forceReload;

            if (!userInteraction || forceReload)
            {
                _dataManager.StartDataLoad();
            }
            
            if (_album.ItemCount > 0 && !_isDragging)
            {
                UpdateDisplayList();
                _lastDataSet.Clear();
                _lastDataSet.AddRange(_displayItems.Take(RecyclerViewCacheSize * 2));
            }
            
            _album.DataLoad(forceReload, userInteraction);
        }

        private void OnDataLoadFinished(object? sender, bool success)
        {
            _dataManager.RecyclerView.Post(() =>
            {
                try
                {
                    if (_isDragging && success)
                    {
                        _loadFinishedDuringDrag = true;
                        return;
                    }

                    if (!success)
                    {
                        _fastRefreshPending = false;
                        DataSet?.Invoke(this, false);
                        return;
                    }

                    if (_fastRefreshPending)
                    {
                        _fastRefreshPending = false;
                        ApplyCardSize(GetCardSize());
                        UpdateView();
                        _dataManager.Refresh(true);
                        DataUpdated?.Invoke(this, true);
                        DataSet?.Invoke(this, true);
                        return;
                    }

                    // Wait for RecyclerView to be measured before calculating card sizes
                    _dataManager.WhenLayoutReady(() =>
                    {
                        try
                        {
                            ApplyCardSize(GetCardSize());
                                    UpdateView();
                                    _dataManager.SetData(_cardSize, success);
                            DataUpdated?.Invoke(this, true);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void OnDataCleared(object? sender, string removedItemsStr)
        {
            _dataManager.RecyclerView.Post(() =>
            {
                if (int.TryParse(removedItemsStr, out int removedItems))
                {
                    UpdateView();
                    _dataManager.ClearViewPool();
                    ItemsChanged?.Invoke(this, EventArgs.Empty); 
                }
            });
        }

        private readonly object _pendingUpdatesLock = new();
        private readonly HashSet<string> _pendingManualUpdates = [];
        
        private void OnItemChanged(object? sender, string changedItemId)
        {
            _dataManager.RecyclerView.Post(() =>
            {
                try
                {
                     bool skipDeviceUpdate = false;
                     // Skip if we just manually updated this item
                     lock (_pendingUpdatesLock)
                     {
                         if (_pendingManualUpdates.Contains(changedItemId))
                         {
                             _pendingManualUpdates.Remove(changedItemId);
                             skipDeviceUpdate = true;
                         }
                     }

                     // Rebinding tiles during a drag makes them jump -> refresh after the drop
                     if (_isDragging)
                     {
                         _updatePendingAfterDrag = true;
                         DataUpdated?.Invoke(this, true);
                         return;
                     }

                     // Optimize: Update parent device AND any virtual sensors derived from it
                     var freshItems = _album.GetItems();
                     
                     // Find all items that match the ID or start with ID + "_S_" (virtual sensors)
                     var indicesToUpdate = _displayItems
                         .Select((item, index) => new { Item = item, Index = index })
                         .Where(x => x.Item is DeviceItem d &&
                             (d.ID == changedItemId ||
                              d.ID.StartsWith(changedItemId + "_S_", StringComparison.Ordinal) ||
                              d.ID.StartsWith(changedItemId + "_", StringComparison.Ordinal)))
                         .Select(x => x.Index)
                         .ToList();

                     // Check if we need to update group header as well
                     DeviceItem? changedDevice = freshItems.Find(x => x.ID == changedItemId);
                     
                     if (indicesToUpdate.Count > 0)
                     {
                         if (!skipDeviceUpdate)
                         {
                             foreach (int pos in indicesToUpdate)
                             {
                                 if (pos < _displayItems.Count && _displayItems[pos] is DeviceItem staleItem)
                                 {
                                     // ? FIX: Replace stale virtual item with fresh one from source
                                     // Virtual devices are recreated on GetDevices/GetItems, so references in _displayItems are stale.
                                     var freshItem = freshItems.FirstOrDefault(x => x.ID == staleItem.ID);
                                     if (freshItem != null)
                                     {
                                         _displayItems[pos] = freshItem;
                                     }
                                     NotifyItemChanged(pos, "state");
                                 }
                             }
                         }
                     }

                     if (changedDevice != null) RefreshCategoryHeader(changedDevice);

                     // Check if this device belongs to a specific group and update group header if needed
                     // Moves this check outside 'position >= 0' so group headers update even if the individual device is not currently visible (e.g. collapsed group)
                     if (changedDevice != null && (changedDevice.Group != DeviceGroup.None || !string.IsNullOrEmpty(changedDevice.CustomGroupName)))
                     {
                          // Find group by CustomGroupName (if set) OR by Group enum
                          int groupPos = _displayItems.FindIndex(x => x is GroupItem g && 
                              (!string.IsNullOrEmpty(changedDevice.CustomGroupName) 
                                  ? g.CustomGroupName == changedDevice.CustomGroupName 
                                  : g.Group == changedDevice.Group && string.IsNullOrEmpty(g.CustomGroupName)));
                          
                          if (groupPos >= 0 && _displayItems[groupPos] is GroupItem groupItem)
                          {
                                // Use already fetched fresh items for efficiency
                                // Filter by CustomGroupName (if set) OR by Group enum
                                var devicesInGroup = !string.IsNullOrEmpty(changedDevice.CustomGroupName)
                                    ? freshItems.Where(x => x.CustomGroupName == changedDevice.CustomGroupName)
                                    : freshItems.Where(x => x.Group == changedDevice.Group && string.IsNullOrEmpty(x.CustomGroupName));
                                
                                bool anyOn = ScopeToSelection(devicesInGroup).Any(x => x.IsOnline && DataPoolDevices.IncludeInGroupPower(x) && DataPoolDevices.IsGroupOn(x));
                                bool anySelected = devicesInGroup.Any(x => x.IsSelected && IsSelectableDevice(x));
                                bool anyOnline = devicesInGroup.Any(x => x.IsOnline);
                                
                                // ? FIX: Check HasActiveWarning property which handles both regular devices 
                                // and virtual sensor devices correctly
                                bool hasWarning = devicesInGroup.Any(x => x.IsOnline && x.Sensors.Any(s => s.IsWarningActive && s.WarningLevel == SensorWarningLevel.Alert));
                                bool hasToCheck = !hasWarning && devicesInGroup.Any(x => (x.IsOnline && (x.HasActiveWarning || x.HasActiveToCheck)) || (!x.IsOnline && !x.Hide));

                                bool stateChanged = false;

                                if (groupItem.IsPowerOn != anyOn)
                                {
                                     groupItem.IsPowerOn = anyOn;
                                     stateChanged = true;
                                }

                                if (groupItem.AnyOnline != anyOnline)
                                {
                                     groupItem.AnyOnline = anyOnline;
                                     stateChanged = true;
                                }

                                if (groupItem.IsSelected != anySelected)
                                {
                                     groupItem.IsSelected = anySelected;
                                     stateChanged = true;
                                }

                                // ? NEW: Update HasWarning state
                                if (groupItem.HasWarning != hasWarning)
                                {
                                     groupItem.HasWarning = hasWarning;
                                     stateChanged = true;
                                }

                                if (groupItem.HasToCheck != hasToCheck)
                                {
                                     groupItem.HasToCheck = hasToCheck;
                                     stateChanged = true;
                                }

                               if (stateChanged)
                                {
                                      NotifyItemChanged(groupPos, "state");
                                }
                           }
                     }
                     if (changedDevice != null && DataPoolDevices.IsGroupTemperatureSensor(changedDevice.ID))
                     {
                         for (int i = 0; i < _displayItems.Count; i++)
                         {
                             if (_displayItems[i] is GroupItem tempGroup
                                 && DataPoolDevices.GetGroupTemperatureSensor(tempGroup.CustomGroupName ?? tempGroup.Title) == changedDevice.ID)
                                 NotifyItemChanged(i, "state");
                         }
                     }
                     if (indicesToUpdate.Count == 0 && (changedDevice == null || (changedDevice.Group == DeviceGroup.None && string.IsNullOrEmpty(changedDevice.CustomGroupName))))
                     {
                         // Fallback: item not found in _displayItems and has no group header to update.
                         // Rebuild display list and use DiffUtil to detect structural changes.
                         UpdateView();
                     }

                     // Force RecyclerView to rebind visible items immediately after data changes
                     // Skip when caller handles notifications manually (via _pendingManualUpdates)
                     // to avoid full card rebind which causes brief padding/margin flicker
                     if (!skipDeviceUpdate)
                         _dataManager.ForceRebindVisibleItems(refreshLayout: true);
                     DataUpdated?.Invoke(this, true);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void OnItemRemoved(object? sender, DeviceRemovedEventArgs e)
        {
             _dataManager.RecyclerView.Post(() =>
             {
                 try
                 {
                     UpdateView();
                     ItemsChanged?.Invoke(this, EventArgs.Empty);
                     DataUpdated?.Invoke(this, true);
                 }
                 catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
             });
        }

        private void OnItemAdded(object? sender, DeviceAddedEventArgs e)
        {
            _dataManager.RecyclerView.Post(() =>
            {
                try
                {
                    UpdateView();
                    ItemsChanged?.Invoke(this, EventArgs.Empty);
                    DataUpdated?.Invoke(this, true);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void OnBulkUpdate(object? sender, EventArgs e)
        {
             _dataManager.RecyclerView.Post(() =>
             {
                 try
                 {
                     UpdateView();
                     DataUpdated?.Invoke(this, true);
                 }
                 catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
             });
        }

        /// <summary>
        /// Called once after a complete polling cycle finishes.
        /// Forces rebind of all visible items to ensure the UI reflects the latest device states.
        /// This is the reliable path - individual ItemUpdated events may get queued/delayed
        /// on the UI thread, but this single event fires after ALL polling is done.
        /// </summary>
        private void OnPollCycleCompleted(object? sender, EventArgs e)
        {
            if (_isDisposed) return;

            _dataManager.RecyclerView.Post(() =>
            {
                try
                {
                    if (_isDragging) _updatePendingAfterDrag = true;
                    else _dataManager.ForceRebindVisibleItems(refreshLayout: true);
                    DataUpdated?.Invoke(this, true);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        private void OnDataManagerDataSet(object? sender, bool success) => DataSet?.Invoke(this, success);

        private static void OnShowMessage(object? sender, string message)
        {
            Platform.CurrentActivity?.RunOnUiThread(() =>
            {
                Toast.MakeText(Android.App.Application.Context, message, ToastLength.Short)?.Show();
            });
        }

        private void UpdateDisplayList()
        {
             var allItems = _album.GetItems();
             _displayItems.Clear();

             // Filter by Custom Group Name if set (takes priority over Group enum filter)
             if (!string.IsNullOrEmpty(CustomGroupFilterName))
             {
                 allItems = allItems.Where(MatchesRoom).ToList();
             }
             // Filter by Group if set
             else if (GroupFilter.HasValue && GroupFilter.Value != DeviceGroup.None)
             {
                 allItems = allItems.Where(x => x.Group == GroupFilter.Value && string.IsNullOrEmpty(x.CustomGroupName)).ToList();
             }

             // Room lists: optionally group by device category
             if (IsRoomList)
             {
                 if (GetShowGroupsSetting())
                 {
                     var categories = allItems.Select(x => (x.Category ?? "").ToLowerInvariant()).Distinct()
                         .OrderBy(GetRoomCategoryIndex).ToList();
                     foreach (var category in categories)
                     {
                         var groupItems = allItems.Where(x => string.Equals(x.Category ?? "", category, StringComparison.OrdinalIgnoreCase)).ToList();
                         var header = GroupItem.ForCategory(category, GetCategoryTitle(category), false,
                             groupItems.Any(x => x.IsSelected && IsSelectableDevice(x)),
                             ScopeToSelection(groupItems).Any(x => x.IsOnline && DataPoolDevices.IncludeInGroupPower(x) && DataPoolDevices.IsGroupOn(x)),
                             groupItems.Any(x => x.IsOnline),
                             groupItems.Any(x => x.Category != "sensor" && (x.Category != "climate" || x.HasTargetTemperature)),
                             groupItems.Any(DataPoolDevices.IsControllerSelectable),
                             groupItems.Any(x => x.IsOnline && x.Sensors?.Any(s => s.IsWarningActive && s.WarningLevel == SensorWarningLevel.Alert) == true),
                             false);
                         header.HasToCheck = !header.HasWarning && groupItems.Any(x => (x.IsOnline && x.Sensors?.Any(s => s.IsWarningActive || s.IsToCheckActive) == true) || (!x.IsOnline && !x.Hide));
                         header.Expanded = _settings.Get(GetGroupExpandedKey(header), false);
                         var controlItems = ScopeToSelection(groupItems);
                         header.ControlsKey =
                             (controlItems.Any(GroupBrightnessSupported) ? 1 : 0) |
                             (controlItems.Any(GroupColorSupported) ? 2 : 0) |
                             (controlItems.Any(GroupEffectSupported) ? 4 : 0) |
                             (controlItems.Any(IsReachableDevice) ? 8 : 0) |
                             (controlItems.Any(GroupTemperatureSupported) ? 16 : 0);
                         _displayItems.Add(header);
                         if (header.Expanded) _displayItems.AddRange(groupItems);
                     }
                 }
                 else
                 {
                     _displayItems.AddRange(allItems);
                 }
                 return;
             }

             // Check if grouping is enabled in settings for this view type
             bool showGroupsSetting = GetShowGroupsSetting();

             // Check if any device has a group (including custom groups)
             bool useGrouping = showGroupsSetting && allItems.Any(x => x.Group != DeviceGroup.None || !string.IsNullOrEmpty(x.CustomGroupName));

             // Disable grouping logic if filtered by specific group, using custom group filter
             if (useGrouping && (!GroupFilter.HasValue || GroupFilter.Value == DeviceGroup.None) && string.IsNullOrEmpty(CustomGroupFilterName))
             {
                 // Devices with no group assignment (Group == None AND no CustomGroupName)
                 var noneGroupItems = allItems.Where(x => x.Group == DeviceGroup.None && string.IsNullOrEmpty(x.CustomGroupName));
                 _displayItems.AddRange(noneGroupItems);

                 // Group by effective group key: CustomGroupName if set, otherwise Group enum
                 var groups = allItems.Where(x => x.Group != DeviceGroup.None || !string.IsNullOrEmpty(x.CustomGroupName))
                                      .GroupBy(x => (x.Group, x.CustomGroupName ?? ""))
                                      .OrderBy(g => allItems.IndexOf(g.First()))
                                      .ToList();
                 if (_album.SortOrder != 2)
                 {
                     var titles = groups.ToDictionary(g => g.Key, g => new GroupItem(g.Key.Item1, g.First().CustomGroupName, false, false, false, false, false, false, false, false).Title ?? "");
                     groups = [.. groups.OrderBy(g => titles[g.Key], StringComparer.CurrentCultureIgnoreCase)];
                 }

                 foreach (var group in groups)
                 {
                     var groupKey = group.Key;
                     var groupItems = group.ToList();
                     var firstItem = groupItems.First();
                     
                     // Groups are collapsed by default, expanded only if in the set
                     bool isExpanded = _settings.Get(GetGroupExpandedKey(groupKey.Item1, groupKey.Item2), false);
                     
                     bool anyOn = ScopeToSelection(groupItems).Any(x => x.IsOnline && DataPoolDevices.IncludeInGroupPower(x) && DataPoolDevices.IsGroupOn(x));
                     bool anySelected = groupItems.Any(x => x.IsSelected && IsSelectableDevice(x));
                     bool anyOnline = groupItems.Any(x => x.IsOnline);
                     
                     // Check if group has devices that support power toggle (not pure sensors)
                     bool hasPowerDevices = groupItems.Any(x => x.Category != "sensor" && (x.Category != "climate" || x.HasTargetTemperature));
                     
                     // Check if group has devices that are selectable (same criteria as the device checkbox)
                     bool hasSelectableDevices = groupItems.Any(DataPoolDevices.IsControllerSelectable);
                     
                     // Check if any device in the group has an active warning
                     bool hasWarning = groupItems.Any(x => x.IsOnline && x.Sensors?.Any(s => s.IsWarningActive && s.WarningLevel == SensorWarningLevel.Alert) == true);
                     bool hasToCheck = !hasWarning && groupItems.Any(x => (x.IsOnline && x.Sensors?.Any(s => s.IsWarningActive || s.IsToCheckActive) == true) || (!x.IsOnline && !x.Hide));

                     // Pass CustomGroupName to GroupItem constructor
                     var newGroupItem = new GroupItem(groupKey.Item1, firstItem.CustomGroupName, isExpanded, anySelected, anyOn, anyOnline, hasPowerDevices, hasSelectableDevices, hasWarning, hasToCheck);
                     var controlItems = ScopeToSelection(groupItems);
                     newGroupItem.ControlsKey =
                         (controlItems.Any(GroupBrightnessSupported) ? 1 : 0) |
                         (controlItems.Any(GroupColorSupported) ? 2 : 0) |
                         (controlItems.Any(GroupEffectSupported) ? 4 : 0) |
                         (controlItems.Any(IsReachableDevice) ? 8 : 0) |
                         (controlItems.Any(GroupTemperatureSupported) ? 16 : 0);
                     _displayItems.Add(newGroupItem);
                      
                     if (isExpanded)
                     {
                         _displayItems.AddRange(groupItems);
                     }
                 }
             }
              else
              {
                  _displayItems.AddRange(allItems);
              }
              
              // Spacers are no longer needed: group headers span the full row (GroupHeaderSpanSizeLookup)
        }

        /// <summary>
        /// Inserts invisible SpacerItems so that GroupItem headers always start
        /// on the left column in multi-column grids.
        /// - Before a GroupItem: if it would land on a non-left column, insert spacer(s)
        /// - After a GroupItem: fill the remaining columns with spacers
        /// </summary>
        private void InsertGroupSpacers()
        {
            int cols = _cardSize.CardsPerRow;
            if (cols <= 1) return; // single column - nothing to do
            
            // Check if there are any GroupItems
            bool hasGroups = false;
            for (int i = 0; i < _displayItems.Count; i++)
            {
                if (_displayItems[i] is GroupItem) { hasGroups = true; break; }
            }
            if (!hasGroups) return;
            
            int col = 0; // current column position (0-based)
            
            for (int i = 0; i < _displayItems.Count; i++)
            {
                if (_displayItems[i] is SpacerItem)
                {
                    // Already a spacer - count it
                    col = (col + 1) % cols;
                    continue;
                }
                
                if (_displayItems[i] is GroupItem)
                {
                    // GroupItem must start at column 0
                    // If we're not at column 0, insert spacers before it
                    while (col != 0)
                    {
                        _displayItems.Insert(i, SpacerItem.Instance);
                        col = (col + 1) % cols;
                        i++; // skip the spacer we just inserted
                    }
                    
                    // The GroupItem itself occupies column 0
                    col = 1;
                    
                    // Fill remaining columns after the GroupItem with spacers
                    while (col < cols)
                    {
                        i++;
                        _displayItems.Insert(i, SpacerItem.Instance);
                        col++;
                    }
                    col = 0; // next item starts a new row
                }
                else
                {
                    // Regular DeviceItem
                    col = (col + 1) % cols;
                }
            }
        }

        private void UpdateView()
        {
            if (_isDisposed) return;

            // Rebuilding the list during a drag makes the dragged tile jump -> run after the drop
            if (_isDragging)
            {
                _updatePendingAfterDrag = true;
                return;
            }

            // DispatchUpdatesTo throws while RecyclerView is computing a layout or scrolling -> retry later
            if (_dataManager.RecyclerView.IsComputingLayout)
            {
                _dataManager.RecyclerView.Post(UpdateView);
                return;
            }

            var oldList = new List<object>(_displayItems);
            UpdateDisplayList();
            var diffResult = DiffUtil.CalculateDiff(new DeviceDiffCallback(oldList, _displayItems));
            _lastDataSet.Clear();
            _lastDataSet.AddRange(_displayItems);
            try
            {
                diffResult.DispatchUpdatesTo(this);
            }
            catch (Java.Lang.IllegalStateException)
            {
                _dataManager.RecyclerView.Post(() => { if (!_isDisposed) NotifyDataSetChanged(); });
            }

            // Post so ForceRebindVisibleItems runs AFTER RecyclerView has processed
            // the structural changes (inserts/removes) from DiffUtil.
            _dataManager.RecyclerView.Post(() => _dataManager.ForceRebindVisibleItems(refreshLayout: true));
        }

        public void RecyclerViewReload(bool dataChanged = false, int jumpToPosition = -1)
        {
            ApplyCardSize(GetCardSize());
            _dataManager.Reload(_cardSize, dataChanged, jumpToPosition);
        }

        /// <summary>
        /// Erzwingt ein vollständiges Re-Layout und Re-Draw der RecyclerView.
        /// Aufzurufen wenn der View wieder sichtbar wird (z.B. Tab-Wechsel)
        /// und Daten bereits geladen sind, um sicherzustellen dass alle Items
        /// korrekt gerendert werden (ohne dass der User erst scrollen muss).
        /// </summary>
        public void EnsureItemsVisible()
        {
            if (_isDisposed) return;

            _dataManager.RecyclerView.Post(() =>
            {
                if (_isDisposed) return;

                try
                {
                    _dataManager.ForceRecyclerViewRefresh();
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        /// <summary>
        /// Recalculates the card size after a layout change (e.g. controller visibility toggle).
        /// Waits for the pending layout pass to complete, then refreshes if dimensions changed.
        /// </summary>
        public void RefreshCardSize()
        {
            if (_isDisposed) return;

            _dataManager.WhenLayoutReady(() =>
            {
                try
                {
                    var newCardSize = GetCardSize();
                    if (newCardSize.CardHeight != _cardSize.CardHeight 
                        || newCardSize.CardWidth != _cardSize.CardWidth
                        || newCardSize.CardsPerRow != _cardSize.CardsPerRow)
                    {
                        ApplyCardSize(newCardSize);
                        _dataManager.RefreshWithLayout(newCardSize);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        /// <summary>
        /// Calculates the card height synchronously using the same logic as GetCardSize.
        /// Used by the group list adapter on first fill, before the device RecyclerView has been
        /// measured (i.e. when CurrentCardHeight is still 0).
        /// <para>
        /// Pass <paramref name="fallbackHeight"/> (e.g. the group RecyclerView's measured height,
        /// which shares the same LinearLayout container and is therefore the same height) so that
        /// the calculation matches the result of GetCardSize once the layout is complete -
        /// avoiding a visible resize when the device list finishes loading.
        /// </para>
        /// Updates _cardSize so that subsequent CurrentCardHeight reads are consistent.
        /// </summary>
        public int CalculateInitialCardHeight(int fallbackHeight = 0)
        {
            try
            {
                int width = _dataManager.RecyclerView.Width;
                int height = _dataManager.RecyclerView.Height;

                // Device RV already measured - normal path
                if (width > 0 && height > 0)
                {
                    var size = GetCardSize();
                    if (size.CardHeight > 0)
                        ApplyCardSize(size);
                    return size.CardHeight;
                }

                // Device RV not yet measured - try ConstraintLayout.Height (stable) first,
                // then the caller-supplied fallback, then the reference size.
                height = GetEffectiveRVHeight();

                if (width == 0 || height == 0)
                {
                    if (AppLayout.AppSize is null)
                        return 0;

                    var refSize = AppDimension.GetReferenceRecyclerViewSize();
                    if (width == 0) width = refSize.Width;
                    if (height == 0)
                    {
                        int controllerH = AppLayout.AppStyle?.ButtomControlHeight ?? 0;
                        int refHeight = fallbackHeight > 0 ? fallbackHeight : refSize.Height;
                        height = Math.Max(refHeight - controllerH, 100);
                    }
                }

                var (cardSize, doResize) = ReadCardSizeSettings();
                var calculated = new CardSize(new Android.Util.Size(width, height), Math.Max(1, ItemCount), cardSize, doResize, 1, 1, 100, null, CardType.NearSquare);
                
                if (calculated.CardHeight > 0)
                    ApplyCardSize(calculated);
                return calculated.CardHeight;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        public int? ForcedCardSize { get; set; }

        private (int CardSize, bool DoResize) ReadCardSizeSettings()
        {
            if (ForcedCardSize is int forced)
                return (Math.Clamp(forced, CardSizeMin, CardSizeMax), false);

            var (sizeKey, resizeKey) = IsRoomList ? ("DevicesRoomsCardsItemSize", "DevicesRoomsItemsResize") : _devicesViewType switch
            {
                DevicesView.Switches => ("DevicesSwitchesCardsItemSize", "DevicesSwitchesItemsResize"),
                DevicesView.Sensors  => ("DevicesSensorsCardsItemSize",  "DevicesSensorsItemsResize"),
                DevicesView.Climate  => ("DevicesClimateCardsItemSize",  "DevicesClimateItemsResize"),
                _                    => ("DevicesLightsCardsItemSize",   "DevicesLightsCardsItemsResize")
            };

            int size = Math.Clamp(_settings.Get(sizeKey, CardSizeDefault), CardSizeMin, CardSizeMax);
            return (size, _settings.Get(resizeKey, false));
        }

        private CardSize GetCardSize()
        {
            try
            {
                // Use GetEffectiveRVHeight() which reads ConstraintLayout.Height (stable) to avoid
                // stale RecyclerView.Height during layout passes triggered by visibility changes.
                int width = _dataManager.RecyclerView.Width;
                int height = GetEffectiveRVHeight();

                if (width == 0 || height == 0)
                {
                    if (AppLayout.AppSize is null)
                        return new CardSize();

                    var refSize = AppDimension.GetReferenceRecyclerViewSize();
                    if (width == 0) width = refSize.Width;
                    if (height == 0)
                    {
                        int controllerH = AppLayout.AppStyle?.ButtomControlHeight ?? 0;
                        height = Math.Max(refSize.Height - controllerH, 100);
                    }
                }

                var (cardSize, doResize) = ReadCardSizeSettings();
                return new CardSize(new Android.Util.Size(width, height), Math.Max(1, ItemCount), cardSize, doResize, 1, 1, 100, null, CardType.NearSquare);

            }
            catch (Exception)
            {
                return new CardSize();
            }
        }

        /// <summary>
        /// Gets the ShowGroups setting for the current view type.
        /// Returns true if device groups should be displayed, false otherwise.
        /// </summary>
        private bool GetShowGroupsSetting()
            => DevicesGroupingSettings.Get(_settings, _devicesViewType, IsRoomList ? _customGroupFilterName : null);

        /// <summary>
        /// Returns the effective height available for the RecyclerView, using the stable
        /// ConstraintLayout.Height as the base to avoid stale RV measurements that occur when
        /// GetCardSize() fires synchronously while a layout pass (controller / groupRV visibility
        /// change) is still pending.
        /// ButtomControlHeight is always subtracted: when the controller is shown this gives the
        /// exact usable height (?5 tiles); when hidden it produces a slightly smaller value,
        /// resulting in more tiles than the minimum - which is intentional and acceptable.
        /// </summary>
        private int GetEffectiveRVHeight()
        {
            try
            {
                // RecyclerView ? SwipeRefreshLayout ? constraintLayoutDeviceListContent.
                // The SwipeRefreshLayout ends at the controller and shrinks when the controller becomes
                // visible, so the stable ConstraintLayout ancestor has to be used here.
                var parent = _dataManager.RecyclerView.Parent;
                while (parent is not null and not AndroidX.ConstraintLayout.Widget.ConstraintLayout)
                    parent = parent.Parent;
                if (parent is Android.Views.ViewGroup constraintLayout)
                {
                    int containerHeight = constraintLayout.Height;
                    if (containerHeight > 0)
                    {
                        int controllerH = AppLayout.AppStyle?.ButtomControlHeight ?? 0;
                        return Math.Max(containerHeight - controllerH, 100);
                    }
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            return _dataManager.RecyclerView.Height; // fallback if ConstraintLayout not yet measured
        }

        public override void OnViewRecycled(Java.Lang.Object holder)
        {
            if (holder is DeviceViewHolder vh) StopHolderAnimations(vh);
            base.OnViewRecycled(holder);
        }

        private Action<DeviceItem, DeviceFunctionItem>? _runBuiltinHandler;
        private bool _animationsPaused;

        private static void StopHolderAnimations(DeviceViewHolder vh)
        {
            TileAnimator.Stop(vh);
            StopEffectAnimation(vh.Symbol);
        }

        private void StopAllAnimations()
        {
            var rv = _dataManager.RecyclerView;
            if (rv is null) return;
            for (int i = 0; i < rv.ChildCount; i++)
            {
                if (rv.GetChildAt(i) is { } child && rv.GetChildViewHolder(child) is DeviceViewHolder vh)
                    StopHolderAnimations(vh);
            }
        }

        /// <summary>Pauses all tile animations (incl. geofence radar, solar flow, sensor badges) while the page is hidden.</summary>
        public void SetAnimationsPaused(bool paused)
        {
            if (_isDisposed || _animationsPaused == paused) return;
            _animationsPaused = paused;
            var rv = _dataManager.RecyclerView;
            if (rv is null) return;
            for (int i = 0; i < rv.ChildCount; i++)
            {
                if (rv.GetChildAt(i) is not { } child || rv.GetChildViewHolder(child) is not DeviceViewHolder vh) continue;
                vh.AnimationsPaused = paused;
                vh.Radar?.SetPaused(paused);
                vh.SolarFlow?.SetPaused(paused);
                vh.EnergyFlow?.SetPaused(paused);
                vh.SensorsContainer?.SetPaused(paused);
                if (paused) StopHolderAnimations(vh);
                else if (vh.BindingAdapterPosition is int pos && pos >= 0)
                    NotifyItemChanged(pos, "power");
            }
        }

        public override void OnViewAttachedToWindow(Java.Lang.Object holder)
        {
            base.OnViewAttachedToWindow(holder);
            if (holder is not DeviceViewHolder vh) return;
            vh.AnimationsPaused = _animationsPaused;
            vh.Radar?.SetPaused(_animationsPaused);
            vh.SolarFlow?.SetPaused(_animationsPaused);
            vh.EnergyFlow?.SetPaused(_animationsPaused);
            vh.SensorsContainer?.SetPaused(_animationsPaused);
            if (_animationsPaused) StopHolderAnimations(vh);
        }

        public override void OnAttachedToRecyclerView(RecyclerView recyclerView)
        {
            base.OnAttachedToRecyclerView(recyclerView);
            
            _itemTouchHelper ??= new ItemTouchHelper(new SimpleItemTouchHelperCallback(this, true, false));
            _itemTouchHelper.AttachToRecyclerView(recyclerView);
            
            RecyclerViewAttached?.Invoke(this, recyclerView);
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            if (viewType == 1)
            {
                var itemView = LayoutInflater.From(parent.Context)!
                    .Inflate(Resource.Layout.DevicesGroupHeaderFlat, parent, false)!;
                return new DeviceGroupViewHolder(itemView, OnGroupExpandClick, OnGroupSelectedClick, OnGroupPowerClick, OnGroupBrightnessClick, OnGroupColorClick, OnGroupEffectClick, OnGroupTemperatureClick);
            }

            if (viewType == 2)
            {
                // Invisible spacer - zero-height view
                var spacer = new View(parent.Context)
                {
                    LayoutParameters = new ViewGroup.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, 0)
                };
                spacer.Visibility = ViewStates.Gone;
                return new SpacerViewHolder(spacer);
            }

            _runBuiltinHandler ??= (d, fn) =>
            {
                int pos = _displayItems.IndexOf(d);
                if (pos >= 0 && fn.Builtin is { } b) RunBuiltin(pos, b);
            };
            DeviceActionPopup.RunBuiltin = _runBuiltinHandler;
            var itemViewDevice = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.DevicesCard, parent, false)!;
            var deviceVh = new DeviceViewHolder(itemViewDevice, OnClick, OnPowerChange,
                OnBrightnessButtonClick, OnEffectButtonClick, OnSelectedChange, OnFavoriteClick, OnLabelClick);
            if (deviceVh.CameraSnapshot is { } snapshot)
                snapshot.ImageChanged += () => ApplyCameraChrome(deviceVh);
            return deviceVh;
        }

        private sealed class SpacerViewHolder(View itemView) : RecyclerView.ViewHolder(itemView);

        private void OnGroupExpandClick(int position)
        {
            if (position < 0 || position >= _displayItems.Count || _displayItems[position] is not GroupItem groupItem) return;

            // Snapshot BEFORE mutation so DiffUtil can detect the Expanded state change
            bool isExpanded = !groupItem.Expanded;
            groupItem.Expanded = isExpanded;

            _settings.Put(GetGroupExpandedKey(groupItem), isExpanded);

            // When expanded, add to set; when collapsed, remove from set
            if (!string.IsNullOrEmpty(groupItem.Category)) { }
            else if (!string.IsNullOrEmpty(groupItem.CustomGroupName))
            {
                if (isExpanded) _expandedCustomGroups.Add(groupItem.CustomGroupName);
                else _expandedCustomGroups.Remove(groupItem.CustomGroupName);
            }
            else
            {
                if (isExpanded) _expandedGroups.Add(groupItem.Group);
                else _expandedGroups.Remove(groupItem.Group);
            }

            var holder = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceGroupViewHolder;
            if (holder is not null)
            {
                float endRotation = isExpanded ? 0 : 180;
                holder.ExpandButton.Animate()?.Rotation(endRotation)?.SetDuration(200)?.Start();
            }

            _dataManager.RecyclerView.Post(() =>
            {
                UpdateView();
                if (isExpanded)
                    _dataManager.RecyclerView.PostDelayed(() => EnsureGroupContentVisible(groupItem), 350);
            });
        }

        private void EnsureGroupContentVisible(GroupItem groupItem)
        {
            try
            {
                int headerPos = _displayItems.FindIndex(x => x is GroupItem g && g.ID == groupItem.ID);
                if (headerPos < 0) return;

                int lastPos = headerPos;
                while (lastPos + 1 < _displayItems.Count && _displayItems[lastPos + 1] is DeviceItem)
                    lastPos++;
                if (lastPos == headerPos) return;

                var rv = _dataManager.RecyclerView;
                if (rv.GetLayoutManager() is not LinearLayoutManager) return;

                var lastView = rv.FindViewHolderForAdapterPosition(lastPos)?.ItemView;
                if (lastView is null)
                {
                    rv.SmoothScrollToPosition(Math.Min(lastPos, _displayItems.Count - 1));
                    return;
                }

                int visibleBottom = rv.Height - rv.PaddingBottom;
                int overflow = lastView.Bottom - visibleBottom;
                if (overflow > 0)
                {
                    var headerView = rv.FindViewHolderForAdapterPosition(headerPos)?.ItemView;
                    int maxScroll = headerView is null ? overflow : Math.Max(0, headerView.Top - rv.PaddingTop);
                    rv.SmoothScrollBy(0, Math.Min(overflow, maxScroll > 0 ? maxScroll : overflow));
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnEffectButtonClick(int position)
        {
            try
            {
                if (GetDevice(position) is not { } device)
                    return;
                if (IsCameraTile(device))
                {
                    ShowCameraMenu(position, device);
                    return;
                }
                if (ShowSlotPopup(position, device, DeviceFunctionSlot.Right, (_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.EffectCircle))
                    return;
                if ((_forceNative ? GetNativeRightIcon(device) : GetRightButtonIcon(device)) != 0)
                {
                    if (!device.IsOnline) return;
                    if (!_forceNative && DataPoolDevices.GetSlotFunction(device, DeviceFunctionSlot.Right) is { } slotFn
                        && RunSlotFunction(position, device, slotFn, (_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.EffectCircle, BuiltinRight))
                        return;
                    if (DataPoolDevices.IsRobot(device) && DataPoolDevices.SupportsAction(device, DeviceAction.VacuumStop))
                    {
                        PressFeedback((_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.EffectCircle);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.VacuumStop);
                        return;
                    }
                    if (device.Type == DeviceType.Cover && DataPoolDevices.CanStopCover(device))
                    {
                        PressFeedback((_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.EffectCircle);
                        DataPoolDevices.StopCover(device.ID);
                        return;
                    }
                    if (DataPoolDevices.GetDeviceFunction(device) == DeviceFunction.MediaPlayer && !IsTvOrSpeaker(device))
                    {
                        PressFeedback((_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.EffectCircle);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.MediaNext);
                        return;
                    }
                    var holder = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position);
                    var dvh = holder as DeviceViewHolder;
                    View? anchor = device.Type == DeviceType.Geofence ? dvh?.GeofenceModeCircle : dvh?.EffectCircle;
                    anchor ??= holder?.ItemView;
                    if (anchor is not null)
                        DeviceActionPopup.Show(anchor.Context, anchor, device.ID);
                    return;
                }
                if (LightEffectEngine.IsAnyEffectActive(device))
                {
                    LightEffectEngine.StopAllEffects(new[] { device });
                    return;
                }
                DeviceEffectPicker.Show(ResolveActivity(_dataManager.RecyclerView.Context), new List<DeviceItem> { device });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Camera corner button: functions of the right button plus a fixed settings entry; settings directly if there is nothing else.</summary>
        private void ShowCameraMenu(int position, DeviceItem device)
        {
            var anchor = (_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.GeofenceModeCircle;
            var functions = DataPoolDevices.GetSlotFunctions(device, DeviceFunctionSlot.Right);
            if (!device.IsOnline || functions.Count == 0 || anchor?.Context is not { } ctx)
            {
                OpenDeviceSettings(device);
                return;
            }
            DeviceActionPopup.ShowFunctions(ctx, anchor, device.ID, functions, (ctx.GetString(Resource.String.Settings)!, () => OpenDeviceSettings(device)));
        }

        /// <summary>Camera with live view: no button row, tap opens the live view, corner button opens menu/settings.</summary>
        private static bool IsCameraTile(DeviceItem device) => !device.IsMissingAtSource && DataPoolDevices.IsCamera(device);

        /// <summary>Icon of the camera corner button: menu if functions are reachable, otherwise settings.</summary>
        private static int GetCameraMenuIcon(DeviceItem device) =>
            device.IsOnline && DataPoolDevices.GetSlotFunctions(device, DeviceFunctionSlot.Right).Count > 0
                ? Resource.Drawable.FABDotsVertical : Resource.Drawable.FABSettings;

        private static Activity? ResolveActivity(Android.Content.Context? context)
        {
            while (context is Android.Content.ContextWrapper wrapper)
            {
                if (context is Activity activity) return activity;
                context = wrapper.BaseContext;
            }
            return context as Activity;
        }

        private void OnBrightnessButtonClick(int position)
        {
            try
            {
                if (GetDevice(position) is not { } device || !device.IsOnline)
                    return;

                var holder = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position);
                var anchor = (holder as DeviceViewHolder)?.BrightnessContainer ?? holder?.ItemView;
                if (anchor is null)
                    return;

                var function = DataPoolDevices.GetDeviceFunction(device);
                if (ShowSlotPopup(position, device, DeviceFunctionSlot.Left, anchor))
                    return;
                if (!_forceNative && GetLeftButtonFunction(device) is { } slotFn && RunSlotFunction(position, device, slotFn, anchor, BuiltinLeft))
                    return;
                if (DataPoolDevices.IsRobot(function))
                {
                    PressFeedback(anchor);
                    DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.VacuumReturnToBase);
                }
                else if (function == DeviceFunction.Lock && DataPoolDevices.SupportsAction(device, DeviceAction.LockOpen))
                {
                    PressFeedback(anchor);
                    DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.LockOpen);
                }
                else if (function == DeviceFunction.MediaPlayer)
                {
                    PressFeedback(anchor);
                    DataPoolDevices.RunDeviceAction(device.ID, IsTvOrSpeaker(device) ? DeviceAction.MediaMute : DeviceAction.MediaPrevious);
                    if (IsTvOrSpeaker(device)) NotifyItemChanged(position);
                }
                else if (function == DeviceFunction.AlarmPanel)
                {
                    PressFeedback(anchor);
                    DeviceActionPopup.RunAlarmAction(anchor.Context!, device.ID,
                        DataPoolDevices.IsAlarmArmedHome(device.ID) ? DeviceAction.AlarmDisarm : DeviceAction.AlarmArmHome);
                }
                else
                    DeviceControlPopup.Show(anchor.Context, anchor, device.ID);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Executes a function placed on a tile slot: switch/button directly, number/select opens its control.</summary>
        /// <returns>False if the function is the native action of the calling place (caller runs it itself).</returns>
        private bool RunSlotFunction(int position, DeviceItem device, DeviceFunctionItem fn, View? anchor, string? native = null)
        {
            if (fn.Builtin is { } builtin)
            {
                if (GetActionPlace(device, builtin) == native) return false;
                RunBuiltin(position, builtin);
                return true;
            }
            if (DataPoolDevices.IsDirectFunction(fn))
            {
                PressFeedback(anchor);
                DataPoolDevices.TriggerDeviceFunction(device, fn);
                NotifyItemChanged(position);
                return true;
            }
            anchor ??= _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position)?.ItemView;
            if (anchor?.Context is { } ctx)
                DeviceActionPopup.ShowFunction(ctx, anchor, device.ID, fn);
            return true;
        }

        /// <summary>Icon of a button holding several functions (dots; mode icon if only settings), null if 0/1 function.</summary>
        private static int? GetMultiIcon(DeviceItem device, DeviceFunctionSlot slot) =>
            DataPoolDevices.GetSlotFunctions(device, slot) is { Count: > 1 } list
                ? list.TrueForAll(f => f.IsConfig) ? Resource.Drawable.devicemode : Resource.Drawable.FABDotsVertical
                : null;

        /// <summary>Opens the popup of a button holding several functions; false if it holds 0/1.</summary>
        private bool ShowSlotPopup(int position, DeviceItem device, DeviceFunctionSlot slot, View? anchor)
        {
            if (_forceNative || DataPoolDevices.GetSlotFunctions(device, slot) is not { Count: > 1 } list) return false;
            anchor ??= _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position)?.ItemView;
            if (device.IsOnline && anchor?.Context is { } ctx)
                DeviceActionPopup.ShowFunctions(ctx, anchor, device.ID, list);
            return true;
        }

        /// <summary>Own function tile: runs the referenced function on the parent device. False for normal tiles.</summary>
        private bool RunFunctionTile(int position, View? anchor)
        {
            if (GetDevice(position) is not { } tile || !DataPoolDevices.IsFunctionTile(tile)) return false;
            if (DataPoolDevices.ResolveFunctionTile(tile) is not var (parent, fn) || !parent.IsOnline) return true;
            anchor ??= _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position)?.ItemView;
            int parentPos = _displayItems.IndexOf(parent);
            if (fn.Builtin is { } b && parentPos >= 0)
                RunBuiltin(parentPos, b);
            else if (fn.Builtin is null && DataPoolDevices.IsDirectFunction(fn))
            {
                PressFeedback(anchor);
                DataPoolDevices.TriggerDeviceFunction(parent, fn);
                DataPoolDevices.UpdateFunctionTiles(parent);
            }
            else if (anchor?.Context is { } ctx)
            {
                if (fn.Builtin is null) DeviceActionPopup.ShowFunction(ctx, anchor, parent.ID, fn);
                else if (fn.Builtin is "mode" or "menu") DeviceActionPopup.Show(ctx, anchor, parent.ID);
                else DeviceControlPopup.Show(ctx, anchor, parent.ID);
            }
            NotifyItemChanged(position);
            return true;
        }

        private bool _forceNative;

        /// <summary>Runs an action wherever the user placed it (independent of the tile place it originally sat on).</summary>
        private void RunBuiltin(int position, string action)
        {
            if (_forceNative || GetDevice(position) is not { } device || !device.IsOnline) return;
            var holder = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position);
            var dvh = holder as DeviceViewHolder;
            View? anchor = (View?)dvh?.BrightnessContainer ?? holder?.ItemView;
            _forceNative = true;
            try
            {
                switch (action)
                {
                    case "power":
                        OnPowerChange(position, !device.On);
                        break;
                    case "previous":
                        PressFeedback(anchor);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.MediaPrevious);
                        break;
                    case "next":
                        PressFeedback(anchor);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.MediaNext);
                        break;
                    case "stop" when device.Type == DeviceType.Cover:
                        PressFeedback(anchor);
                        DataPoolDevices.StopCover(device.ID);
                        break;
                    case "stop":
                        PressFeedback(anchor);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.VacuumStop);
                        break;
                    case "mute":
                        PressFeedback(anchor);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.MediaMute);
                        NotifyItemChanged(position);
                        break;
                    case "playpause":
                        PressFeedback(anchor);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.MediaPlayPause);
                        break;
                    case "volumeup":
                        PressFeedback(anchor);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.MediaVolumeUp);
                        break;
                    case "volumedown":
                        PressFeedback(anchor);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.MediaVolumeDown);
                        break;
                    case "home" when DataPoolDevices.GetDeviceFunction(device) == DeviceFunction.AlarmPanel:
                        if (anchor?.Context is { } alarmCtx)
                            DeviceActionPopup.RunAlarmAction(alarmCtx, device.ID,
                                DataPoolDevices.IsAlarmArmedHome(device.ID) ? DeviceAction.AlarmDisarm : DeviceAction.AlarmArmHome);
                        break;
                    case "home":
                        PressFeedback(anchor);
                        DataPoolDevices.RunDeviceAction(device.ID, DeviceAction.VacuumReturnToBase);
                        break;
                    case "mode":
                    case "menu":
                        if (anchor?.Context is { } modeCtx)
                            DeviceActionPopup.Show(modeCtx, anchor, device.ID);
                        break;
                    case "color":
                        OnClick(position);
                        break;
                    case "effect":
                        OnEffectButtonClick(position);
                        break;
                    default:
                        // Level controls: brightness, temperature, speed, humidity, valve, cover position, volume
                        if (anchor?.Context is { } ctx)
                            DeviceControlPopup.Show(ctx, anchor, device.ID);
                        break;
                }
            }
            finally { _forceNative = false; }
        }

        /// <summary>Visual + haptic feedback for tile buttons that trigger an action directly (no popup): pressed look for 2 seconds.</summary>
        private static void PressFeedback(View? view)
        {
            if (view is null) return;
            view.PerformHapticFeedback(FeedbackConstants.VirtualKey);
            if (FindNeoShape(view) is not { } shape || AppLayout.AppStyle is null) return;
            const int holdMs = 2000;
            shape.HoldPressedUntil = Environment.TickCount64 + holdMs;
            AppLayout.SetNeoShapeStyle(shape, AppLayout.AppStyle.CardColorBackground);
            shape.PostDelayed(() =>
            {
                if (AppLayout.AppStyle is null || shape.HoldPressedUntil > Environment.TickCount64) return;
                shape.HoldPressedUntil = 0;
                AppLayout.SetNeoShapeStyle(shape, AppLayout.AppStyle.CardColorBackground);
            }, holdMs + 20);
        }

        private static NeoShapeView? FindNeoShape(View view)
        {
            if (view is NeoShapeView shape) return shape;
            if (view is ViewGroup group)
                for (int i = 0; i < group.ChildCount; i++)
                    if (group.GetChildAt(i) is NeoShapeView child) return child;
            return null;
        }

        private static bool IsHeldPressed(NeoShapeView? shape) =>
            shape is not null && shape.HoldPressedUntil > Environment.TickCount64;

        private void OnGroupSelectedClick(int position, bool isSelected)
        {
            if (position < 0 || position >= _displayItems.Count || _displayItems[position] is not GroupItem groupItem) return;
            
            // Get devices matching both Group enum and CustomGroupName
            var devicesInGroup = _album.GetItems()
                .Where(x => GroupMatches(groupItem, x))
                .ToList();
            foreach(var device in devicesInGroup.Where(d => !isSelected || IsSelectableDevice(d)))
            {
                _album.SetSelected(device.ID, isSelected, false);
                device.IsSelected = isSelected; 
            }
            _dataManager.RecyclerView.Post(() =>
            {
                UpdateView();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            });
        }

        private List<DeviceItem> GetGroupDevices(GroupItem groupItem) =>
            _album.GetItems()
                .Where(x => GroupMatches(groupItem, x))
                .ToList();
        private static List<DeviceItem> ScopeToSelection(IEnumerable<DeviceItem> devices)
        {
            var all = devices.ToList();
            var selected = all.Where(x => x.IsSelected && IsSelectableDevice(x)).ToList();
            return selected.Count > 0 ? selected : all;
        }

        private List<DeviceItem> GetGroupControlDevices(GroupItem groupItem) =>
            ScopeToSelection(GetGroupDevices(groupItem));

        private static bool IsReachableDevice(DeviceItem d) => d.IsOnline || d.IgnoreConnectionStatus;

        // Pure sensors/climate devices have no power function (TRVs do: off = minimum temperature)
        private static bool IsPowerCapableDevice(DeviceItem d) =>
            d.HasTargetTemperature ||
            !(string.Equals(d.Category, DeviceCategoryNames.Sensor, StringComparison.OrdinalIgnoreCase)
              || string.Equals(d.Category, DeviceCategoryNames.Climate, StringComparison.OrdinalIgnoreCase));

        private static bool GroupBrightnessSupported(DeviceItem d) =>
            IsReachableDevice(d) && d.SupportsBrightness && !d.HideBrightnessSlider && d.Type != DeviceType.TRV;

        // All supporting devices of the group
        private List<DeviceItem> GetGroupBrightnessTargets(GroupItem groupItem) =>
            GetGroupControlDevices(groupItem).Where(GroupBrightnessSupported).ToList();

        private static bool GroupTemperatureSupported(DeviceItem d) =>
            IsReachableDevice(d) && DataPoolDevices.IncludeInAllTemperature(d);

        private void OnGroupTemperatureClick(int position)
        {
            try
            {
                if (position < 0 || position >= _displayItems.Count || _displayItems[position] is not GroupItem groupItem) return;
                var targets = GetGroupControlDevices(groupItem).Where(GroupTemperatureSupported).ToList();
                if (targets.Count == 0) return;
                var holder = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceGroupViewHolder;
                var context = _dataManager.RecyclerView.Context;
                if (holder?.TemperatureControl is not { } anchor || context is null) return;
                DeviceControlPopup.ShowForGroup(context, anchor, targets.Select(d => d.ID).ToList(), true, (float)targets.Average(d => (double)d.TargetTemperature));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static bool GroupColorSupported(DeviceItem d) =>
            IsReachableDevice(d) && d.IsColorLight;

        private static bool GroupEffectSupported(DeviceItem d) =>
            IsReachableDevice(d) && d.SupportsGroupEffects;

        private void OnGroupEffectClick(int position)
        {
            try
            {
                if (position < 0 || position >= _displayItems.Count || _displayItems[position] is not GroupItem groupItem) return;
                var targets = GetGroupControlDevices(groupItem).Where(GroupEffectSupported).ToList();
                if (targets.Count == 0) return;
                var activity = _dataManager.RecyclerView.Context as Activity;
                if (activity is null) return;

                var items = new Launcher21.Layout.AppSettingValues().GetWLEDEffectSelectionBoxList();
                var dialog = new SimpleSelectionBox(activity, activity.Resources!.GetString(Resource.String.MsgSelectEffect), items, dialogSize: AppDimension.PopUpDialogSize.Medium);
                dialog.ItemSelected += (s, item) =>
                {
                    if (item == null) return;
                    foreach (var d in targets)
                        DataPoolDevices.SetEffect(d.ID, item.ID);
                };
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnGroupColorClick(int position)
        {
            try
            {
                if (position < 0 || position >= _displayItems.Count || _displayItems[position] is not GroupItem groupItem) return;
                var targets = GetGroupControlDevices(groupItem).Where(GroupColorSupported).ToList();
                if (targets.Count == 0) return;
                var context = _dataManager.RecyclerView.Context;
                if (context is null) return;

                DeviceColorPicker.Show(context, targets, beforeApply: d =>
                {
                    lock (_pendingUpdatesLock) { _pendingManualUpdates.Add(d.ID); }
                    DataPoolDevices.SetEffect(d.ID, 0);
                });
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnGroupBrightnessClick(int position)
        {
            try
            {
                if (position < 0 || position >= _displayItems.Count || _displayItems[position] is not GroupItem groupItem) return;
                var targets = GetGroupBrightnessTargets(groupItem);
                if (targets.Count == 0) return;
                var holder = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceGroupViewHolder;
                var context = _dataManager.RecyclerView.Context;
                if (holder?.BrightnessControl is not { } anchor || context is null) return;
                DeviceControlPopup.ShowForGroup(context, anchor, targets.Select(d => d.ID).ToList(), false, (float)targets.Average(d => (double)d.LightBrightness));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnGroupPowerClick(int position, bool isOn)
        {
            if (position < 0 || position >= _displayItems.Count || _displayItems[position] is not GroupItem groupItem) return;

            // Get devices matching both Group enum and CustomGroupName
            var devicesInGroup = _album.GetItems()
                .Where(x => GroupMatches(groupItem, x))
                .Where(IsReachableDevice)
                .Where(IsPowerCapableDevice)
                .Where(DataPoolDevices.IncludeInGroupPower)
                .ToList();
            devicesInGroup = ScopeToSelection(devicesInGroup);

            // ? FIX: Use targeted
            var positionsToUpdate = new List<int>();

            foreach (var device in devicesInGroup)
            {
                lock (_pendingUpdatesLock)
                {
                    _pendingManualUpdates.Add(device.ID);
                }

                _album.SetPower(device.ID, DataPoolDevices.GroupPowerTarget(device, isOn));

                for (int i = 0; i < _displayItems.Count; i++)
                {
                    if (_displayItems[i] is DeviceItem displayDevice && displayDevice.ID == device.ID)
                    {
                        positionsToUpdate.Add(i);
                        break;
                    }
                }
            }

            // Update group header power state
            bool anyOn = devicesInGroup.Any(x => x.IsOnline && DataPoolDevices.IsGroupOn(x));
            if (groupItem.IsPowerOn != anyOn)
            {
                groupItem.IsPowerOn = anyOn;
            }

            // ? FIX: Use payload "power" for partial updates (avoids full card rebind + margin flicker)
            _dataManager.RecyclerView.Post(() => NotifyItemsChangedSafe(positionsToUpdate, position, "power"));
        }

        private void NotifyItemsChangedSafe(List<int> positions, int groupPosition, string payload)
        {
            if (_isDisposed) return;

            // NotifyItemChanged throws while RecyclerView is computing a layout or scrolling -> retry later
            if (_dataManager.RecyclerView.IsComputingLayout)
            {
                _dataManager.RecyclerView.Post(() => NotifyItemsChangedSafe(positions, groupPosition, payload));
                return;
            }

            try
            {
                foreach (int pos in positions)
                {
                    if (pos >= 0 && pos < ItemCount) NotifyItemChanged(pos, payload);
                }
                if (groupPosition >= 0 && groupPosition < ItemCount) NotifyItemChanged(groupPosition, payload);
            }
            catch (Java.Lang.IllegalStateException)
            {
                _dataManager.RecyclerView.Post(() => NotifyItemsChangedSafe(positions, groupPosition, payload));
            }
        }
        

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            OnBindViewHolder(holder, position, []);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position, IList<Java.Lang.Object> payloads)
        {
            // Spacer items need no binding
            if (holder is SpacerViewHolder) return;

            // ? Guard: Skip binding if AppStyle is not initialized yet
            if (AppLayout.AppStyle is null) return;

            if (holder is DeviceViewHolder pausedVh) pausedVh.AnimationsPaused = _animationsPaused;

            // Partial update support
            if (payloads != null && payloads.Count > 0)
            {
                var payloadObj = payloads[0];
                string? payload = payloadObj?.ToString();

                if (!string.IsNullOrEmpty(payload))
                {
                    if (holder is DeviceViewHolder vh && GetDevice(position) is { } device)
                    {
                        // RecyclerView may merge several payloads for the same position; handle all of them
                        bool handled = false;
                        foreach (var p in payloads)
                        {
                            switch (p?.ToString())
                            {
                                case "selection":
                                    // Same order as the full bind: BindDeviceStatus owns the final
                                    // visibility of the selection button (sensors/offline/TRV).
                                    BindSelectionCheckbox(vh, device);
                                    BindDeviceStatus(vh, device);
                                    handled = true;
                                    break;
                                case "power":
                                    BindPowerSwitch(vh, device);
                                    BindSymbol(vh, device);
                                    ApplyCameraChrome(vh);
                                    if (device.Type is not (DeviceType.Geofence or DeviceType.EnergyFlow or DeviceType.EnergyConsumption) && device.IsSolarProducer)
                                        ApplySolarContent(vh);
                                    AppLayout.SetViewColor(vh.Symbol);
                                    TileAnimator.Apply(vh, device, vh.AnimWarning);
                                    handled = true;
                                    break;
                                case "favorite":
                                    BindFavoriteButton(vh, device);
                                    handled = true;
                                    break;
                            }
                        }
                        if (handled) return;
                    }

                    if (payloads.Any(p => p?.ToString() == "selection")
                        && holder is DeviceGroupViewHolder groupVhPartial
                        && _displayItems[position] is GroupItem groupItemPartial)
                    {
                        groupVhPartial.IsGroupSelected = groupItemPartial.IsSelected;
                        groupVhPartial.Selected.SetImageResource(groupItemPartial.IsSelected
                            ? Resource.Drawable.FABCheckbox
                            : Resource.Drawable.FABCheckboxUnchecked);
                        if (AppLayout.AppStyle is not null)
                        {
                            groupVhPartial.Selected.ImageTintList =
                                Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                        }
                        return;
                    }

                    // ? FIX: Partial update for group header power state (avoids full group rebind + item animator)
                    if (payload == "power"
                        && holder is DeviceGroupViewHolder groupVhPower
                        && _displayItems[position] is GroupItem groupItemPower)
                    {
                        if (AppLayout.AppStyle is not null)
                        {
                            groupVhPower.IsOn = groupItemPower.IsPowerOn;
                            groupVhPower.PowerButton.Selected = groupItemPower.IsPowerOn;
                            AppLayout.SetNeoShapeStyle(groupVhPower.PowerButton, AppLayout.AppStyle.CardColorBackground);
                            var powerColor = groupItemPower.IsPowerOn ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText;
                            groupVhPower.PowerIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(powerColor);
                        }
                        return;
                    }
                }
            }

            // Full bind for initial load or when no payload
            if (holder is DeviceGroupViewHolder groupVh && _displayItems[position] is GroupItem groupItem)
            {
                groupVh.Name.Text = groupItem.Title;
                if (groupVh.Temperature is { } groupTemp)
                {
                    string? tempText = !string.IsNullOrEmpty(groupItem.Category)
                        ? GetCategoryTemperatureText(groupItem)
                        : DataPoolDevices.GetGroupTemperatureText(groupItem.CustomGroupName ?? groupItem.Title);
                    groupTemp.Text = tempText;
                    groupTemp.Visibility = tempText is null ? ViewStates.Gone : ViewStates.Visible;
                    if (AppLayout.AppStyle is not null)
                        groupTemp.SetTextColor(AppLayout.AppStyle.ColorText);
                }
                int selectedSize = _cardSize.CardButtonSize;
                if (selectedSize > 0 && groupVh.Selected.LayoutParameters is { } selectedParams
                    && (selectedParams.Width != selectedSize || selectedParams.Height != selectedSize))
                {
                    selectedParams.Width = selectedSize;
                    selectedParams.Height = selectedSize;
                    groupVh.Selected.LayoutParameters = selectedParams;
                }
                int powerSize = (int)(selectedSize * PowerButtonScale);
                if (powerSize > 0 && groupVh.PowerButton.LayoutParameters is { } powerParams
                    && (powerParams.Width != powerSize || powerParams.Height != powerSize))
                {
                    powerParams.Width = powerSize;
                    powerParams.Height = powerSize;
                    groupVh.PowerButton.LayoutParameters = powerParams;
                }
                if (selectedSize > 0)
                {
                    int controlSize = (int)(selectedSize * GroupControlScale);
                    if (groupVh.ExpandButton.LayoutParameters is { } expandParams
                        && (expandParams.Width != selectedSize || expandParams.Height != selectedSize))
                    {
                        expandParams.Width = selectedSize;
                        expandParams.Height = selectedSize;
                        groupVh.ExpandButton.LayoutParameters = expandParams;
                    }
                    foreach (var control in new[] { groupVh.BrightnessControl, groupVh.ColorControl, groupVh.EffectControl })
                    {
                        if (control?.LayoutParameters is { } controlParams
                            && (controlParams.Width != controlSize || controlParams.Height != controlSize))
                        {
                            controlParams.Width = controlSize;
                            controlParams.Height = controlSize;
                            control.LayoutParameters = controlParams;
                        }
                    }
                }
                if (selectedSize > 0 && groupVh.StatusIcon.LayoutParameters is { } statusSizeParams
                    && (statusSizeParams.Width != selectedSize || statusSizeParams.Height != selectedSize))
                {
                    statusSizeParams.Width = selectedSize;
                    statusSizeParams.Height = selectedSize;
                    groupVh.StatusIcon.LayoutParameters = statusSizeParams;
                }
                groupVh.IsGroupSelected = groupItem.IsSelected;
                groupVh.Selected.SetImageResource(groupItem.IsSelected 
                    ? Resource.Drawable.FABCheckbox 
                    : Resource.Drawable.FABCheckboxUnchecked);
                if (AppLayout.AppStyle is not null)
                {
                    groupVh.Selected.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                }
                
                // Hide Power Button if group has no power-capable devices (Invisible to keep spacing)
                if (!groupItem.HasPowerDevices)
                {
                    groupVh.PowerButton.Visibility = ViewStates.Invisible;
                }
                else
                {
                    groupVh.PowerButton.Visibility = ViewStates.Visible;
                }
                
                // Hide Select Button if group has no selectable devices (Invisible to keep spacing)
                if (!groupItem.HasSelectableDevices)
                {
                    groupVh.Selected.Visibility = ViewStates.Invisible;
                }
                
                // Update Group Power Button state and Status Icon
                if (!groupItem.AnyOnline)
                {
                    groupVh.PowerButton.Enabled = false;
                    groupVh.PowerButton.Alpha = 0.5f;
                    if (AppLayout.AppStyle is not null)
                    {
                        groupVh.PowerIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                    }
                    groupVh.IsOn = false;
                    groupVh.PowerButton.Selected = false;
                    if (AppLayout.AppStyle is not null)
                    {
                        AppLayout.SetNeoShapeStyle(groupVh.PowerButton, AppLayout.AppStyle.CardColorBackground);
                    }

                    // Hide checkbox (Gone to free its space), show offline status icon instead
                    groupVh.Selected.Visibility = ViewStates.Gone;
                    groupVh.StatusIcon.Visibility = ViewStates.Visible;
                    groupVh.StatusIcon.SetImageResource(Resource.Drawable.FABOffline);
                    if (AppLayout.AppStyle is not null)
                    {
                        groupVh.StatusIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                    }
                    groupVh.StatusIcon.Alpha = 0.5f;
                }
                else
                {
                    groupVh.PowerButton.Enabled = true;
                    groupVh.PowerButton.Alpha = 1.0f;
                    groupVh.IsOn = groupItem.IsPowerOn;
                    groupVh.PowerButton.Selected = groupItem.IsPowerOn;
                    if (AppLayout.AppStyle is not null)
                    {
                        AppLayout.SetNeoShapeStyle(groupVh.PowerButton, AppLayout.AppStyle.CardColorBackground);
                    }

                    // Visual feedback for Group Power Button Icon (active color or text color)
                    if (AppLayout.AppStyle is not null)
                    {
                        var color = groupItem.IsPowerOn ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText;
                        groupVh.PowerIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(color);
                    }
                    
                    // Checkbox only for groups with selectable devices; the status indicator is always shown
                    // (centered behind the checkbox, visible through its outline)
                    groupVh.Selected.Visibility = groupItem.HasSelectableDevices ? ViewStates.Visible : ViewStates.Gone;
                    if (AppLayout.AppStyle is not null)
                    {
                        groupVh.StatusIcon.Visibility = ViewStates.Visible;
                        groupVh.StatusIcon.Alpha = 1.0f;
                        groupVh.StatusIcon.SetImageResource(Resource.Drawable.FABStatusLarge);
                        if (groupItem.HasWarning)
                        {
                            groupVh.StatusIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAlert);
                            groupVh.StatusIcon.Tag = "coloralert";
                        }
                        else if (groupItem.HasToCheck)
                        {
                            groupVh.StatusIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorWarning);
                            groupVh.StatusIcon.Tag = "colorwarning";
                        }
                        else
                        {
                            groupVh.StatusIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorOk);
                            groupVh.StatusIcon.Tag = "colorperfect";
                            // Groups with checkbox only show the indicator when something needs attention
                            if (groupItem.HasSelectableDevices)
                                groupVh.StatusIcon.Visibility = ViewStates.Gone;
                        }
                    }
                    else
                    {
                        groupVh.StatusIcon.Visibility = ViewStates.Gone;
                    }
                }

                // Warnings are shown by the status indicator on the left; the separate warning icon is no longer used
                groupVh.GroupIcon.Visibility = ViewStates.Invisible;
                groupVh.GroupIcon.ClearColorFilter();
                groupVh.GroupIcon.Tag = "ColorForeground";
                
                groupVh.ExpandButton.Rotation = groupItem.Expanded ? 0 : 180;
                bool groupExtrasAllowed = AppLayout.AppSize?.IsTablet == true;
                var groupControlDevices = GetGroupControlDevices(groupItem);
                var groupPowerDevices = groupControlDevices.Where(IsPowerCapableDevice).ToList();
                // Group contains only TRVs/climate devices (plus sensors): show only the (large) temperature button instead of power, also on phones
                bool trvOnlyGroup = !groupExtrasAllowed && groupPowerDevices.Count > 0
                    && groupPowerDevices.All(d => d.Type is DeviceType.TRV or DeviceType.Climate or DeviceType.WaterHeater)
                    && groupControlDevices.Any(GroupTemperatureSupported);
                bool climateOnlyGroup = trvOnlyGroup;
                if (groupVh.BrightnessControl is { } brightnessControl)
                {
                    brightnessControl.Visibility = groupExtrasAllowed && GetGroupControlDevices(groupItem).Any(GroupBrightnessSupported) ? ViewStates.Visible : ViewStates.Gone;
                }
                if (groupVh.TemperatureControl is { } temperatureControl)
                {
                    temperatureControl.Visibility = (groupExtrasAllowed || climateOnlyGroup) && groupControlDevices.Any(GroupTemperatureSupported) ? ViewStates.Visible : ViewStates.Gone;
                    // Only temperature shown (instead of power): same size as the power button
                    int temperatureSize = (int)(_cardSize.CardButtonSize * (trvOnlyGroup ? PowerButtonScale : GroupControlScale));
                    if (temperatureSize > 0 && temperatureControl.LayoutParameters is { } temperatureParams
                        && (temperatureParams.Width != temperatureSize || temperatureParams.Height != temperatureSize))
                    {
                        temperatureParams.Width = temperatureSize;
                        temperatureParams.Height = temperatureSize;
                        temperatureControl.LayoutParameters = temperatureParams;
                    }
                }
                if (groupVh.EffectControl is { } effectControl)
                {
                    effectControl.Visibility = groupExtrasAllowed && GetGroupControlDevices(groupItem).Any(GroupEffectSupported) ? ViewStates.Visible : ViewStates.Gone;
                }
                if (groupVh.ColorControl is { } colorControl)
                {
                    colorControl.Visibility = groupExtrasAllowed && GetGroupControlDevices(groupItem).Any(GroupColorSupported) ? ViewStates.Visible : ViewStates.Gone;
                }
                groupVh.PowerButton.Visibility = trvOnlyGroup ? ViewStates.Gone
                    : groupItem.HasPowerDevices && groupControlDevices.Any(d => IsReachableDevice(d) && IsPowerCapableDevice(d)) ? ViewStates.Visible
                    : ViewStates.Invisible;
                // ? FIX: Only set Height when it actually changed to avoid unnecessary requestLayout()
                int headerHeight = _cardSize.CardHeight > 0
                    ? _cardSize.CardHeight / 3
                    : (int)(52 * _dataManager.RecyclerView.Context!.Resources!.DisplayMetrics!.Density);
                // Keep a gap above and below the large buttons (power / TRV temperature)
                if (powerSize > 0)
                {
                    headerHeight = Math.Max(headerHeight, powerSize + 2 * AppLayout.DpToPixel(GroupButtonVerticalGapDp));
                }
                if (groupVh.GroupCardView.LayoutParameters!.Height != headerHeight)
                {
                    groupVh.GroupCardView.LayoutParameters!.Height = headerHeight;
                }
                if (!groupVh.IsStyled || groupVh.StyledForMode != (int)AppLayout.AppModeCurrent)
                {
                    AppLayout.AppLayoutApply(groupVh.GroupCardView);
                    if (AppLayout.AppStyle is not null)
                    {
                        var card = AppLayout.AppStyle.CardColorBackground;
                        groupVh.GroupCardView.SetCardBackgroundColor(Android.Graphics.Color.Argb(card.A / 2, card.R, card.G, card.B));
                        groupVh.GroupCardView.Radius = 8 * groupVh.GroupCardView.Context!.Resources!.DisplayMetrics!.Density;
                    }
                    groupVh.IsStyled = true;
                    groupVh.StyledForMode = (int)AppLayout.AppModeCurrent;
                }
                return;
            }

            if (holder is not DeviceViewHolder vh2 || GetDevice(position) is not { } device2) return;

            EnsureBuiltinFunctions(device2);
            BindCardView(vh2, device2); BindCardButtonSizes(vh2);
            BindLabel(vh2, device2);
            BindBrightness(vh2, device2);
            BindFavoriteButton(vh2, device2);
            BindSelectionCheckbox(vh2, device2);
            BindDeviceStatus(vh2, device2);
            BindPowerSwitch(vh2, device2);
            // Before BindSymbol: clearing a recycled snapshot restores the normal tile content first
            vh2.CameraSnapshot?.Bind(device2);
            BindSymbol(vh2, device2);
            ApplyCameraChrome(vh2);
            BindSensors(vh2, device2);
            if (device2.Type is not (DeviceType.Geofence or DeviceType.EnergyFlow or DeviceType.EnergyConsumption) && device2.IsSolarProducer)
                ApplySolarContent(vh2);

            // ? FIX
            // Badge sensors show their own warnings via badge background color
            bool tileWarning = false;
            if (device2.IsOnline && device2.Sensors is { Count: > 0 })
            {
                var mainSensor = device2.Sensors.FirstOrDefault(s => s.IsDefaultSensor)
                    ?? device2.Sensors.FirstOrDefault();
                bool showWarning = mainSensor?.IsWarningActive == true;
                bool showToCheck = !showWarning && mainSensor?.IsToCheckActive == true;

                // Also check sensors that are not displayed anywhere (not main sensor, not badge)
                if (!showWarning && !showToCheck)
                {
                    var excludedFromBadges = GetSensorToExcludeFromBadges(device2);
                    var badgeSensors = device2.Sensors
                        .Where(s => s != null && s.ShowOnDeviceTile && s != excludedFromBadges)
                        .Take(MaxTileBadges)
                        .ToHashSet();
                    var hiddenSensors = device2.Sensors.Where(s => s != mainSensor && !badgeSensors.Contains(s));
                    showWarning = hiddenSensors.Any(s => s.IsWarningActive);
                    if (!showWarning)
                        showToCheck = hiddenSensors.Any(s => s.IsToCheckActive);
                }
                tileWarning = showWarning || device2.Sensors.Any(s => s.IsWarningActive);

                if (showWarning)
                {
                    // Use Alert color (red) only when the sensor is configured for Alert level
                    var warningSensor = device2.Sensors.FirstOrDefault(s => s.IsWarningActive);
                    bool isAlertLevel = warningSensor?.WarningLevel == SensorWarningLevel.Alert;
                    var warningColor = isAlertLevel ? AppLayout.AppStyle.ColorAlert : AppLayout.AppStyle.ColorWarning;
                    vh2.Symbol.Tag = isAlertLevel ? "coloralert" : "colorwarning";
                    vh2.Symbol.SetColorFilter(warningColor, Android.Graphics.PorterDuff.Mode.SrcAtop!);
                }
                else if (showToCheck)
                {
                    vh2.Symbol.Tag = "colorwarning";
                    vh2.Symbol.SetColorFilter(AppLayout.AppStyle.ColorWarning, Android.Graphics.PorterDuff.Mode.SrcAtop!);
                }
            }
            AppLayout.SetViewColor(vh2.Symbol);
            TileAnimator.Apply(vh2, device2, tileWarning);

            if (!vh2.IsStyled || vh2.StyledForMode != (int)AppLayout.AppModeCurrent)
            {
                AppLayout.AppLayoutApply(vh2.DeviceCardView);
                vh2.IsStyled = true;
                vh2.StyledForMode = (int)AppLayout.AppModeCurrent;
            }
            int halfGap = AppLayout.AppStyle!.CardMargin / 2;
            vh2.DeviceCardView.SetPadding(halfGap, halfGap, halfGap, halfGap);
            AppLayout.SetNeoShapeStyle(vh2.DeviceShape, AppLayout.AppStyle.CardColorBackground, false,
                Math.Min(_cardSize.CardWidth, _cardSize.CardHeight));

            if (position == ItemCount - 1)
            {
                DataUpdated?.Invoke(this, true);
            }
        }

        private void BindCardView(DeviceViewHolder vh, DeviceItem device)
        {
            var layoutParams = (RecyclerView.LayoutParams)vh.DeviceCardView.LayoutParameters!;

            // Calculate effective card height
            int cardHeight = _cardSize.CardHeight;

            // Only indent if:
            // 1. ShowGroups setting is enabled
            // 2. Device belongs to a group
            // 3. We are NOT in GroupFilter mode (popup showing single group)
            // 4. We are NOT in dual-pane mode (groups shown in separate pane)
            // 5. Single column layout (in multi-column grids, spacers handle visual grouping)
            bool showGroups = GetShowGroupsSetting();
            bool isGroupFilterActive = GroupFilter.HasValue && GroupFilter.Value != DeviceGroup.None;

            int baseSize = AppLayout.AppSize?.LayoutBaseSize ?? 0;
            int targetLeftMargin = (showGroups && device.Group != DeviceGroup.None && !isGroupFilterActive && _cardSize.CardsPerRow <= 1)
                ? baseSize * 2
                : 0;

            // ? FIX: Only set LayoutParameters when values actually changed to avoid
            // unnecessary requestLayout() calls which cause brief padding/margin flicker
            if (layoutParams.Height != cardHeight || layoutParams.LeftMargin != targetLeftMargin)
            {
                layoutParams.Height = cardHeight;
                layoutParams.LeftMargin = targetLeftMargin;
                vh.DeviceCardView.LayoutParameters = layoutParams;
            }
        }

        // Keeps power/brightness/effect circles inside the tile width (tall, narrow tiles, e.g. tablet landscape)
        private void BindCardButtonSizes(DeviceViewHolder vh)
        {
            // Without tile shadow the "on" state draws a border ring that needs room below the button
            if (vh.DeviceCardView.FindViewById<AndroidX.ConstraintLayout.Widget.Guideline>(Resource.Id.guideBtnBottom) is { } bottomGuide
                && bottomGuide.LayoutParameters is AndroidX.ConstraintLayout.Widget.ConstraintLayout.LayoutParams guideLp)
            {
                float percent = AppLayout.AppStyle is { CardShadow: false, CardShadow3D: false } ? 0.92f : 0.96f;
                if (Math.Abs(guideLp.GuidePercent - percent) > 0.001f)
                {
                    guideLp.GuidePercent = percent;
                    bottomGuide.LayoutParameters = guideLp;
                }
            }

            int cardHeight = vh.DeviceCardView.LayoutParameters?.Height ?? 0;
            int cardWidth = _cardSize.CardWidth;
            if (cardHeight <= 0 || cardWidth <= 0) return;

            double power = cardHeight * 0.36;
            double side = cardHeight * 0.27;
            double maxPower = cardWidth * 0.30;
            bool limited = power > maxPower;
            int powerPx = limited ? (int)maxPower : 0;
            int sidePx = limited ? (int)(maxPower * 0.75) : 0;

            SetCircleSize(vh.PowerButton, powerPx);
            if (vh.BrightnessContainer is { } brightness) SetCircleSize(brightness, sidePx);
            if (vh.EffectCircle is { } effect) SetCircleSize(effect, sidePx);
        }

        private static void SetCircleSize(View view, int sizePx)
        {
            if (view.LayoutParameters is { } lp && (lp.Width != sizePx || lp.Height != sizePx))
            {
                lp.Width = sizePx;
                lp.Height = sizePx;
                view.LayoutParameters = lp;
            }
        }

        private static void BindLabel(DeviceViewHolder vh, DeviceItem device)
        {
            AppLayout.SetTextViewStyle(vh.Label);
            vh.Label.Text = device.Label;
        }

        /// <summary>Icon of the small left tile button (0 = no button).</summary>
        internal static int GetLeftButtonIcon(DeviceItem device)
        {
            if (GetMultiIcon(device, DeviceFunctionSlot.Left) is int multi) return multi;
            if (GetLeftButtonFunction(device) is { } slotFn)
                return slotFn.Builtin is { } b ? GetBuiltinIcon(device, b) : GetFunctionIcon(slotFn);
            return IsBuiltinMoved(device, BuiltinLeft) ? 0 : GetNativeLeftIcon(device);
        }

        // Tile places (only used to find the action that originally sits on a place)
        private const string BuiltinPower = "power", BuiltinLeft = "left", BuiltinIcon = "icon", BuiltinRight = "right";

        /// <summary>Action id of the original action of a tile place (e.g. "temperature", "next"), null if the place is empty.</summary>
        private static string? GetPlaceAction(DeviceItem device, string place) => place switch
        {
            // Camera tiles have no button row; the live view opens via tile tap
            _ when IsCameraTile(device) => null,
            BuiltinPower => IsPowerButtonType(device.Type) && device.Type != DeviceType.TRV ? "power" : null,
            BuiltinIcon => OpensColorPickerFromIcon(device) ? "color" : OpensVolumeFromIcon(device) ? "volume" : null,
            BuiltinLeft => GetIconAction(device, GetNativeLeftIcon(device)),
            BuiltinRight => GetIconAction(device, GetNativeRightIcon(device))
                ?? (device.SupportsEffects && !device.HideBrightnessSlider ? "effect" : null),
            _ => null
        };

        private static string? GetIconAction(DeviceItem device, int icon)
        {
            if (icon == 0) return null;
            if (icon == Resource.Drawable.devicethermometer) return "temperature";
            if (icon == Resource.Drawable.devicespeedmedium) return "speed";
            if (icon == Resource.Drawable.weatherhumidity) return "humidity";
            if (icon == Resource.Drawable.devicevalve) return "valve";
            if (icon == Resource.Drawable.FABHome) return "home";
            if (icon == Resource.Drawable.MediaVolume || icon == Resource.Drawable.MediaVolumeOff) return "mute";
            if (icon == Resource.Drawable.MediaPrevious) return "previous";
            if (icon == Resource.Drawable.MediaNext) return "next";
            if (icon == Resource.Drawable.MediaStop) return "stop";
            if (icon == Resource.Drawable.deviceupdown) return "updown";
            if (icon == Resource.Drawable.devicemode || icon == Resource.Drawable.devicefan || icon == Resource.Drawable.devicehumidity) return "mode";
            if (icon == Resource.Drawable.FABDotsVertical) return "menu";
            return "brightness";
        }

        /// <summary>Tile place where an action sits by default.</summary>
        private static string? GetActionPlace(DeviceItem device, string action)
        {
            foreach (var place in new[] { BuiltinPower, BuiltinLeft, BuiltinIcon, BuiltinRight })
                if (GetPlaceAction(device, place) == action) return place;
            return null;
        }

        private static DeviceFunctionSlot PlaceSlot(string? place) => place switch
        {
            BuiltinPower => DeviceFunctionSlot.Main,
            BuiltinLeft => DeviceFunctionSlot.Left,
            BuiltinIcon => DeviceFunctionSlot.Icon,
            BuiltinRight => DeviceFunctionSlot.Right,
            _ => DeviceFunctionSlot.Right
        };

        /// <summary>The original action of a tile place was moved to another place (or hidden) by the user.</summary>
        private static bool IsBuiltinMoved(DeviceItem device, string place)
        {
            if (GetPlaceAction(device, place) is not { } action) return false;
            var fn = device.Functions?.Find(f => f.Builtin == action)
                ?? device.Functions?.Find(f => f.Builtin is null && f.Key.EndsWith("#" + action, StringComparison.OrdinalIgnoreCase));
            return fn is null || fn.Slot != PlaceSlot(place) || fn.ShowAsTile;
        }

        private static int GetBuiltinIcon(DeviceItem device, string action) => action switch
        {
            "effect" => Resource.Drawable.FABLightEffect,
            "playpause" => Resource.Drawable.MediaPlay,
            "previous" when GetActionPlace(device, action) is null => Resource.Drawable.MediaPrevious,
            "next" when GetActionPlace(device, action) is null => Resource.Drawable.MediaNext,
            _ => GetPlaceBuiltinIcon(device, action)
        };

        private static int GetPlaceBuiltinIcon(DeviceItem device, string action) => GetActionPlace(device, action) switch
        {
            BuiltinPower => GetPowerIcon(device),
            BuiltinLeft => GetNativeLeftIcon(device),
            BuiltinRight => GetNativeRightIcon(device),
            _ => action == "color" ? Resource.Drawable.FABColor : Resource.Drawable.MediaVolume
        };

        /// <summary>
        /// Registers the fixed tile actions (main, left, icon, right) as functions so they can be placed freely.
        /// Default place is the original place; existing functions keep a place they already hold.
        /// </summary>
        internal static void EnsureBuiltinFunctions(DeviceItem device)
        {
            if (device.IsMissingAtSource || DataPoolDevices.IsFunctionTile(device)) return;
            device.Functions ??= [];
            bool changed = false;
            var actions = new HashSet<string>();
            foreach (var place in new[] { BuiltinPower, BuiltinLeft, BuiltinIcon, BuiltinRight })
            {
                if (GetPlaceAction(device, place) is not { } action || action == "menu") continue;
                actions.Add(action);
                // A real function of the source for the same action (e.g. HA "#volume") replaces the standard function
                bool covered = device.Functions.Exists(f => f.Builtin is null && f.Key.EndsWith("#" + action, StringComparison.OrdinalIgnoreCase));
                var existing = device.Functions.Find(f => f.Builtin == action);
                if (covered)
                {
                    if (existing is not null) { device.Functions.Remove(existing); changed = true; }
                    continue;
                }
                if (existing is not null)
                {
                    existing.Name = GetActionName(device, action);
                    continue;
                }
                var slot = PlaceSlot(place);
                // Main/left/icon hold exactly one function by default: automatically placed functions make room
                if (slot != DeviceFunctionSlot.Right)
                    foreach (var other in device.Functions.Where(f => f.Builtin is null && f.Slot == slot))
                        other.Slot = DeviceFunctionSlot.Right;
                device.Functions.Add(new DeviceFunctionItem
                {
                    Key = "builtin:" + action,
                    Name = GetActionName(device, action),
                    Builtin = action,
                    Kind = DeviceFunctionKind.Button,
                    Type = DeviceType.Unknown,
                    Slot = slot
                });
                changed = true;
            }
            // Further media actions of the source (e.g. HA media_player) as own functions on the right button
            if (DataPoolDevices.GetDeviceFunction(device) == DeviceFunction.MediaPlayer)
            {
                foreach (var (action, deviceAction) in MediaBuiltinActions)
                {
                    if (actions.Contains(action) || !DataPoolDevices.SupportsAction(device, deviceAction)) continue;
                    actions.Add(action);
                    if (device.Functions.Exists(f => f.Builtin is null && f.Key.EndsWith("#" + action, StringComparison.OrdinalIgnoreCase))) continue;
                    if (device.Functions.Find(f => f.Builtin == action) is { } existing)
                    {
                        existing.Name = GetActionName(device, action);
                        continue;
                    }
                    device.Functions.Add(new DeviceFunctionItem
                    {
                        Key = "builtin:" + action,
                        Name = GetActionName(device, action),
                        Builtin = action,
                        Kind = DeviceFunctionKind.Button,
                        Type = DeviceType.Unknown,
                        Slot = DeviceFunctionSlot.Right
                    });
                    changed = true;
                }
            }
            // Actions the device no longer has
            if (device.Functions.RemoveAll(f => f.Builtin is not null && !actions.Contains(f.Builtin)) > 0) changed = true;
            DataPoolDevices.NormalizeFunctionSlots(device);
        }

        private static readonly (string Action, DeviceAction DeviceAction)[] MediaBuiltinActions =
        [
            ("previous", DeviceAction.MediaPrevious),
            ("playpause", DeviceAction.MediaPlayPause),
            ("next", DeviceAction.MediaNext),
            ("mute", DeviceAction.MediaMute),
            ("volumedown", DeviceAction.MediaVolumeDown),
            ("volumeup", DeviceAction.MediaVolumeUp)
        ];

        /// <summary>Display name of an action (e.g. "Temperatur").</summary>
        private static string GetActionName(DeviceItem device, string action)
        {
            int res = action switch
            {
                "power" => device.Type switch
                {
                    DeviceType.Cover or DeviceType.Valve => Resource.String.DeviceBuiltinOpenClose,
                    DeviceType.Lock => Resource.String.DeviceBuiltinLock,
                    _ => Resource.String.AnalogTypeOnOff
                },
                "color" => Resource.String.NotesColor,
                "volume" => Resource.String.MediaVolume,
                "mute" => Resource.String.MediaMute,
                "temperature" => Resource.String.Temperature,
                "speed" => Resource.String.DeviceBuiltinSpeed,
                "humidity" => Resource.String.Humidity,
                "valve" => Resource.String.DevicesValve,
                "home" => DataPoolDevices.IsRobot(device) ? Resource.String.VacuumReturnToBase : Resource.String.GeofenceHome,
                "previous" => Resource.String.DeviceBuiltinPrevious,
                "next" => Resource.String.DeviceBuiltinNext,
                "playpause" => Resource.String.DeviceBuiltinPlayPause,
                "volumeup" => Resource.String.DeviceBuiltinVolumeUp,
                "volumedown" => Resource.String.DeviceBuiltinVolumeDown,
                "stop" => Resource.String.VacuumStop,
                "updown" => Resource.String.DeviceBuiltinUpDown,
                "mode" => Resource.String.DeviceBuiltinMode,
                "effect" => Resource.String.DeviceBuiltinEffect,
                _ => Resource.String.Brightness
            };
            return Android.App.Application.Context.GetString(res) ?? action;
        }

        private static int GetNativeLeftIcon(DeviceItem device)
        {
            switch (DataPoolDevices.GetDeviceFunction(device))
            {
                case DeviceFunction.Climate:
                case DeviceFunction.WaterHeater:
                    return Resource.Drawable.devicethermometer;
                case DeviceFunction.Fan:
                    return DataPoolDevices.GetDeviceLevel(device.ID) is not null ? Resource.Drawable.devicespeedmedium : 0;
                case DeviceFunction.Humidifier:
                    return DataPoolDevices.GetDeviceLevel(device.ID) is not null ? Resource.Drawable.weatherhumidity : 0;
                case DeviceFunction.Valve:
                    return Resource.Drawable.devicevalve;
                case DeviceFunction.AlarmPanel:
                    return DataPoolDevices.SupportsAction(device, DeviceAction.AlarmArmHome) ? Resource.Drawable.FABHome : 0;
                case DeviceFunction.MediaPlayer:
                    if (IsTvOrSpeaker(device))
                        return DataPoolDevices.SupportsAction(device, DeviceAction.MediaMute)
                            ? DataPoolDevices.IsMuted(device) == true ? Resource.Drawable.MediaVolumeOff : Resource.Drawable.MediaVolume : 0;
                    return DataPoolDevices.SupportsAction(device, DeviceAction.MediaPrevious) ? Resource.Drawable.MediaPrevious : 0;
                case DeviceFunction.Vacuum:
                case DeviceFunction.LawnMower:
                    return DataPoolDevices.SupportsAction(device, DeviceAction.VacuumReturnToBase) ? Resource.Drawable.FABHome : 0;
                case DeviceFunction.Lock:
                    return DataPoolDevices.SupportsAction(device, DeviceAction.LockOpen) ? Resource.Drawable.devicedooropen : 0;
            }
            if (device.SupportsBrightness && !device.HideBrightnessSlider)
                return device.Type == DeviceType.TRV ? Resource.Drawable.devicethermometer
                    : DataPoolDevices.GetUsageIcon(device) is int usageIcon and not 0 ? usageIcon : Resource.Drawable.FABBrightness;
            return device.Type switch
            {
                DeviceType.Cover => SourceMetadataKeys.IsGateCover(device) ? 0 : Resource.Drawable.deviceupdown,
                _ => 0
            };
        }

        private static int GetFunctionIcon(DeviceFunctionItem function) => function.Kind switch
        {
            _ when function.Key.EndsWith("#tilt", StringComparison.OrdinalIgnoreCase) => Resource.Drawable.devicecover,
            _ when function.Key.EndsWith("#mute", StringComparison.OrdinalIgnoreCase) => function.IsOn ? Resource.Drawable.MediaVolumeOff : Resource.Drawable.MediaVolume,
            _ when function.Key.EndsWith("#volume", StringComparison.OrdinalIgnoreCase) => Resource.Drawable.MediaVolume,
            DeviceFunctionKind.Button when IsReconnectFunction(function) => Resource.Drawable.devicereconnect,
            DeviceFunctionKind.Button when IsRestartFunction(function) => Resource.Drawable.FABRefresh,
            DeviceFunctionKind.Button => Resource.Drawable.devicepushbutton,
            DeviceFunctionKind.Number => Resource.Drawable.FABBrightness,
            DeviceFunctionKind.Select => Resource.Drawable.devicemode,
            _ => function.IsOn ? Resource.Drawable.deviceswitchon : Resource.Drawable.deviceswitchoff
        };

        private static readonly string[] RestartKeywords = ["restart", "reboot", "reset", "neustart", "neu starten", "zurücksetzen"];
        private static readonly string[] ReconnectKeywords = ["reconnect", "neu verbinden"];

        private static bool IsReconnectFunction(DeviceFunctionItem function) =>
            Array.Exists(ReconnectKeywords, k => function.Key.Contains(k, StringComparison.OrdinalIgnoreCase)
                || (function.Name?.Contains(k, StringComparison.OrdinalIgnoreCase) ?? false));

        /// <summary>Restart/reboot/reset buttons, detected via entity key or name.</summary>
        private static bool IsRestartFunction(DeviceFunctionItem function) =>
            Array.Exists(RestartKeywords, k => function.Key.Contains(k, StringComparison.OrdinalIgnoreCase)
                || (function.Name?.Contains(k, StringComparison.OrdinalIgnoreCase) ?? false));

        /// <summary>Function assigned to the left tile button (overrides the fixed button of the device type).</summary>
        private static DeviceFunctionItem? GetLeftButtonFunction(DeviceItem device) =>
            DataPoolDevices.GetSlotFunction(device, DeviceFunctionSlot.Left);

        /// <summary>TRV with mode button: temperature control moves from the left button to the center button.</summary>
        internal static bool UsesCenterTemperatureButton(DeviceItem device) =>
            device.Type == DeviceType.TRV && GetLeftButtonIcon(device) == Resource.Drawable.devicethermometer && GetRightButtonIcon(device) != 0;

        /// <summary>Feeds the solar producer tile from the generic sensors (all sources).</summary>
        private static void BindSolarFlow(SolarFlowView view, DeviceItem device)
        {
            var sensors = device.Sensors ?? [];
            var powerSensor = sensors.FirstOrDefault(s => s.Type == SensorTypes.Power);
            double? power = powerSensor?.NumericValue
                ?? (string.Equals(device.SensorUnit?.Trim(), "W", StringComparison.OrdinalIgnoreCase) ? device.SensorRawValue : null);

            // Main value: sensor selected in the settings, otherwise current power
            var main = GetSelectedMainSensor(device);
            string powerText = main?.DisplayValue is { Length: > 0 } selected ? selected
                : power is { } p ? $"{p:F0} W" : "–";
            if (!device.IsOnline)
            {
                // Logger unreachable (e.g. at night): no stale values
                power = null;
                powerText = Android.App.Application.Context.GetString(Resource.String.DeviceInfoOffline);
            }

            view.SetData(power, device.SolarPeakPower, powerText, device.IsOnline);
        }

        private static readonly int[] OverlayIds = [Resource.Id.imageViewDeviceStatus, Resource.Id.imageViewDeviceSelected, Resource.Id.imageButtonDeviceFavorite];

        /// <summary>Solar mode: normal tile (solar icon, name, badges) with the energy flow below; buttons and value rows are hidden.</summary>
        private static void ApplySolarContent(DeviceViewHolder vh)
        {
            HideContentExcept(vh, [Resource.Id.imageViewDeviceIcon, Resource.Id.textViewDeviceLabel, Resource.Id.linearLayoutDeviceSensors, Resource.Id.solarFlowDevice]);
        }

        /// <summary>Hides all content children except the given ones and the status/selection/favorite icons (restored by RestoreSolarContent).</summary>
        private static void HideContentExcept(DeviceViewHolder vh, int[] keep)
        {
            if (vh.ContentLayout is not ConstraintLayout content) return;
            vh.SolarHiddenViews ??= [];
            for (int i = 0; i < content.ChildCount; i++)
            {
                var child = content.GetChildAt(i);
                if (child is null || child is Guideline || child is ViewStub || keep.Contains(child.Id) || OverlayIds.Contains(child.Id) || child.Visibility == ViewStates.Gone) continue;
                vh.SolarHiddenViews.Add((child, child.Visibility));
                child.Visibility = ViewStates.Gone;
            }
        }

        private static void RestoreSolarContent(DeviceViewHolder vh)
        {
            if (vh.SolarHiddenViews is not { Count: > 0 } hidden) return;
            foreach (var (view, state) in hidden) view.Visibility = state;
            hidden.Clear();
        }

        /// <summary>Trial: camera snapshot up to the tile frame without fading edges (false = small gap + fade).</summary>
        private const bool CameraSnapshotFullBleed = true;

        /// <summary>
        /// Camera tile with snapshot background: icon (incl. icon button) and name are hidden to show more of the image,
        /// the row-1 value moves to the text start. Restores the normal content once the snapshot is gone.
        /// </summary>
        private static void ApplyCameraChrome(DeviceViewHolder vh)
        {
            bool hide = vh.CameraSnapshot?.HasImage == true;
            if (hide)
            {
                if (AppLayout.AppStyle is not null)
                {
                    int border = vh.DeviceShape.Shape.BorderWidth;
                    if (CameraSnapshotFullBleed)
                    {
                        // Image directly up to the tile frame, no fade
                        vh.CameraSnapshot!.ClearScrim();
                        vh.CameraSnapshot.SetFrame(border, Math.Max(0, AppLayout.AppStyle.CardCorners - border));
                    }
                    else
                    {
                        vh.CameraSnapshot!.SetScrim(AppLayout.AppStyle.CardColorBackground);
                        // Small gap to the tile frame (border/shadow), corners follow the card radius
                        int inset = border + AppLayout.DpToPixel(1);
                        vh.CameraSnapshot.SetFrame(inset, Math.Max(AppLayout.DpToPixel(4), AppLayout.AppStyle.CardCorners - inset));
                    }
                }
                vh.Symbol.Visibility = ViewStates.Gone;
                if (vh.SymbolButton is { } symbolButton) symbolButton.Visibility = ViewStates.Gone;
                vh.Label.Visibility = ViewStates.Gone;
            }
            else if (vh.CameraChromeHidden)
            {
                vh.Symbol.Visibility = ViewStates.Visible;
                vh.Label.Visibility = ViewStates.Visible;
            }
            vh.CameraChromeHidden = hide;

            if (vh.SymbolValue is null) return;
            // Messages on top of the camera image get a semi-transparent backdrop for readability
            if (hide != vh.SymbolValue.Background is TextBackdropDrawable)
            {
                int pad = hide ? AppLayout.DpToPixel(6) : 0;
                vh.SymbolValue.Background = hide ? new TextBackdropDrawable() : null;
                vh.SymbolValue.SetPadding(pad, 0, pad, 0);
            }

            if (vh.SymbolValue.LayoutParameters is not ConstraintLayout.LayoutParams valueLp) return;
            int startToStart = hide ? Resource.Id.guideTextStart : ConstraintLayout.LayoutParams.Unset;
            int startToEnd = hide ? ConstraintLayout.LayoutParams.Unset : Resource.Id.imageViewDeviceIcon;
            if (valueLp.StartToStart == startToStart && valueLp.StartToEnd == startToEnd) return;
            valueLp.StartToStart = startToStart;
            valueLp.StartToEnd = startToEnd;
            vh.SymbolValue.LayoutParameters = valueLp;
        }

        /// <summary>Icon of the small right action button for non-light devices (0 = none / light effects).</summary>
        internal static int GetRightButtonIcon(DeviceItem device)
        {
            if (GetMultiIcon(device, DeviceFunctionSlot.Right) is int multi) return multi;
            if (DataPoolDevices.GetSlotFunction(device, DeviceFunctionSlot.Right) is { } slotFn)
            {
                // Effect on its own place: rendered by the effect branch (active state)
                if (slotFn.Builtin == "effect" && GetActionPlace(device, "effect") == BuiltinRight) return 0;
                return slotFn.Builtin is { } b ? GetBuiltinIcon(device, b) : GetFunctionIcon(slotFn);
            }
            if (!IsBuiltinMoved(device, BuiltinRight) && GetNativeRightIcon(device) is int native and not 0)
                return native;
            if ((!device.SupportsEffects || IsBuiltinMoved(device, BuiltinRight)) && DataPoolDevices.GetPopupFunctions(device).Count > 0)
                return Resource.Drawable.FABDotsVertical;
            return 0;
        }

        private static int GetNativeRightIcon(DeviceItem device)
        {
            switch (DataPoolDevices.GetDeviceFunction(device))
            {
                case DeviceFunction.Climate:
                case DeviceFunction.WaterHeater:
                case DeviceFunction.Geofence:
                    return DataPoolDevices.GetDeviceModes(device.ID) is not null ? Resource.Drawable.devicemode : 0;
                case DeviceFunction.Fan:
                    return DataPoolDevices.GetDeviceModes(device.ID) is not null || DataPoolDevices.GetDeviceOscillating(device.ID) is not null
                        ? Resource.Drawable.devicefan : 0;
                case DeviceFunction.Humidifier:
                    return DataPoolDevices.GetDeviceModes(device.ID) is not null ? Resource.Drawable.devicehumidity : 0;
                case DeviceFunction.AlarmPanel:
                    return Resource.Drawable.devicemode;
                case DeviceFunction.MediaPlayer:
                    if (IsTvOrSpeaker(device)) return Resource.Drawable.FABDotsVertical;
                    return DataPoolDevices.SupportsAction(device, DeviceAction.MediaNext) ? Resource.Drawable.MediaNext : 0;
                case DeviceFunction.Vacuum:
                case DeviceFunction.LawnMower:
                    return DataPoolDevices.SupportsAction(device, DeviceAction.VacuumStop) ? Resource.Drawable.MediaStop : 0;
            }
            if (device.Type == DeviceType.Cover && DataPoolDevices.CanStopCover(device))
                return Resource.Drawable.MediaStop;
            return 0;
        }

        private void BindBrightness(DeviceViewHolder vh, DeviceItem device)
        {
            int rightIcon = GetRightButtonIcon(device);
            if (vh.EffectCircle != null && rightIcon != 0)
            {
                vh.EffectCircle.Visibility = ViewStates.Visible;
                vh.EffectCircle.Enabled = device.IsOnline;
                vh.EffectCircle.Alpha = device.IsOnline ? 1.0f : 0.5f;
                vh.EffectCircle.Inset = IsHeldPressed(vh.EffectCircle);
                if (vh.EffectButton != null)
                {
                    vh.EffectButton.Enabled = device.IsOnline;
                    vh.EffectButton.SetImageResource(rightIcon);
                    vh.EffectButton.ScaleX = 1f;
                    vh.EffectButton.ScaleY = 1f;
                }
            }
            else if (vh.EffectCircle != null)
            {
                vh.EffectCircle.Visibility = device.SupportsEffects && !device.HideBrightnessSlider && !IsBuiltinMoved(device, BuiltinRight) ? ViewStates.Visible : ViewStates.Gone;
                vh.EffectCircle.Enabled = device.IsOnline;
                vh.EffectCircle.Alpha = device.IsOnline ? 1.0f : 0.5f;
                bool effectActive = LightEffectEngine.IsAnyEffectActive(device);
                vh.EffectCircle.Inset = effectActive;
                if (vh.EffectButton != null)
                {
                    vh.EffectButton.Enabled = device.IsOnline;
                    vh.EffectButton.SetImageResource(Resource.Drawable.FABLightEffect);
                    vh.EffectButton.ScaleX = effectActive ? 0.9f : 1f;
                    vh.EffectButton.ScaleY = effectActive ? 0.9f : 1f;
                }
            }
            int leftIcon = UsesCenterTemperatureButton(device) ? 0 : GetLeftButtonIcon(device);
            if (leftIcon != 0)
            {
                if (vh.BrightnessContainer != null)
                {
                    vh.BrightnessContainer.Visibility = ViewStates.Visible;
                }
                if (vh.BrightnessButton != null)
                {
                    vh.BrightnessButton.Visibility = ViewStates.Visible;
                    vh.BrightnessButton.SetImageResource(leftIcon);
                    if (vh.BrightnessButton.Parent is View brightnessCircle)
                        brightnessCircle.Visibility = vh.BrightnessButton.Visibility;
                    vh.BrightnessButton.Enabled = device.IsOnline;
                    vh.BrightnessButton.Alpha = device.IsOnline ? 1.0f : 0.5f;
                    if (AppLayout.AppStyle is not null && DataPoolDevices.GetDeviceFunction(device) == DeviceFunction.AlarmPanel)
                    {
                        bool homeActive = DataPoolDevices.IsAlarmArmedHome(device.ID);
                        vh.BrightnessButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(
                            homeActive ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText);
                    }
                }
            }
            else
            {
                // Hide the container (FrameLayout) that holds the SeekBar
                if (vh.BrightnessContainer != null)
                {
                    vh.BrightnessContainer.Visibility = ViewStates.Gone;
                }
                if (vh.BrightnessButton != null)
                {
                    vh.BrightnessButton.Visibility = ViewStates.Gone;
                    if (vh.BrightnessButton.Parent is View brightnessCircle)
                        brightnessCircle.Visibility = ViewStates.Gone;
                }
            }
        }
        private void BindFavoriteButton(DeviceViewHolder vh, DeviceItem device)
        {
            if (AppLayout.AppStyle is not null)
            {
                vh.FavoriteButton.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent);
            }
            int favSize = _cardSize.FavoriteButtonSize;
            if (vh.FavoriteButton.LayoutParameters is { } favParams && favSize > 0
                && (favParams.Width != favSize || favParams.Height != favSize))
            {
                favParams.Width = favSize;
                favParams.Height = favSize;
                vh.FavoriteButton.LayoutParameters = favParams;
            }
            if (vh.Selected.LayoutParameters is { } selParams && _cardSize.CardButtonSize > 0
                && (selParams.Width != _cardSize.CardButtonSize || selParams.Height != _cardSize.CardButtonSize))
            {
                selParams.Width = _cardSize.CardButtonSize;
                selParams.Height = _cardSize.CardButtonSize;
                vh.Selected.LayoutParameters = selParams;
            }
            if (vh.StatusIcon?.LayoutParameters is { } statusParams && _cardSize.CardButtonSize > 0
                && (statusParams.Width != _cardSize.CardButtonSize || statusParams.Height != _cardSize.CardButtonSize))
            {
                statusParams.Width = _cardSize.CardButtonSize;
                statusParams.Height = _cardSize.CardButtonSize;
                vh.StatusIcon.LayoutParameters = statusParams;
            }
            bool showFavoriteButton = !_album.FavoritesModeFixed && !_album.FavoritesMode;
            if (showFavoriteButton)
            {
                vh.FavoriteButton.Visibility = ViewStates.Visible;
                vh.FavoriteButton.SetImageResource(device.Favorite ? Resource.Drawable.FavoriteOn : Resource.Drawable.FavoriteOff);
            }
            else
            {
                vh.FavoriteButton.Visibility = ViewStates.Gone;
            }
        }

        private static void BindSelectionCheckbox(DeviceViewHolder vh, DeviceItem device)
        {
            // Offline devices never show a selection checkbox
            if (!device.IsOnline)
            {
                vh.Selected.Visibility = ViewStates.Gone;
                return;
            }

            // Set the selection state and update icon
            vh.IsSelected = device.IsSelected;
            vh.Selected.SetImageResource(device.IsSelected 
                ? Resource.Drawable.FABCheckbox 
                : Resource.Drawable.FABCheckboxUnchecked);

            // Apply color tint from AppStyle
            if (AppLayout.AppStyle is not null)
            {
                vh.Selected.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
            }

            // ? Hide checkbox for sensor and non-controllable devices (invisible, not gone to maintain layout)
            // TRVs are treated as controllable devices - show checkbox even with SensorValue
            bool isTRV = device.HasTargetTemperature;
            vh.Selected.Visibility = (!DataPoolDevices.IsControllerSelectable(device) || (!isTRV && !string.IsNullOrEmpty(device.SensorValue)))
                ? ViewStates.Invisible 
                : ViewStates.Visible;
        }

        private void BindDeviceStatus(DeviceViewHolder vh, DeviceItem device)
        {
            if (vh.StatusIcon is null) return;
            if (AppLayout.AppStyle is null) return;

            if (!device.IsOnline)
            {
                vh.StatusIcon.Visibility = ViewStates.Visible;
                vh.StatusIcon.SetImageResource(Resource.Drawable.FABOffline);
                vh.StatusIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAccent); // Fallback color
                vh.StatusIcon.Tag = "colortext"; // ? NEW: Requested Tag for Offline
                vh.Selected.Visibility = ViewStates.Gone;
                return;
            }

            // TRVs are treated as controllable devices (show checkbox, hide status icon)
            bool isTRV = device.HasTargetTemperature;
            bool isSensor = !isTRV && 
                            ((device.Category?.Equals("sensor", StringComparison.OrdinalIgnoreCase) == true) ||
                             (device.Category?.Equals("climate", StringComparison.OrdinalIgnoreCase) == true));

            if (!isSensor)
            {
                vh.Selected.Visibility = DataPoolDevices.IsControllerSelectable(device) ? ViewStates.Visible : ViewStates.Invisible;
                vh.StatusIcon.Visibility = ViewStates.Gone;
                return;
            }

            vh.Selected.Visibility = ViewStates.Gone;
            vh.StatusIcon.Visibility = ViewStates.Visible;

            // ? NEW: Check user-defined warning thresholds for the DEFAULT sensor only
            // Badge sensors show their own warnings via badge background color
            bool hasUserDefinedWarning = false;
            bool isUserWarningActive = false;
            SensorItem? mainSensor = null;

            if (device.Sensors != null && device.Sensors.Count > 0)
            {
                // Only check the sensor that provides the main tile value (DefaultSensor or primary fallback)
                mainSensor = SensorTypes.ResolveMainSensor(device.Sensors, device.Type, allowFallback: false);

                if (mainSensor != null && (mainSensor.WarningMinValue.HasValue || mainSensor.WarningMaxValue.HasValue 
                    || !string.IsNullOrEmpty(mainSensor.WarningOnState)
                    || SensorWarningDefaults.GetDefaultMinValueForAnalogType(mainSensor.AnalogType).HasValue))
                {
                    hasUserDefinedWarning = true;
                    isUserWarningActive = mainSensor.IsWarningActive;
                }
            }

            // Check status - Use localized string comparison for binary sensors
            string val = device.IsStateUnknown ? "" : device.SensorValue?.ToLowerInvariant() ?? "";

            bool isAlert = false;
            bool isCriticalAlert = false; // Red alert for critical sensors (Flood, Smoke)
            bool isToCheck = false;
            
            // ? If user has defined warning thresholds, use those instead of hardcoded logic
            if (hasUserDefinedWarning)
            {
                var warningLevel = mainSensor?.WarningLevel ?? SensorWarningLevel.Warning;
                if (isUserWarningActive && warningLevel == SensorWarningLevel.Alert)
                {
                    isAlert = true;
                    // Flood and Smoke are still critical even with user-defined thresholds
                    if (device.Type == DeviceType.FloodSensor || device.Type == DeviceType.SmokeSensor)
                        isCriticalAlert = true;
                }
                else if (isUserWarningActive && warningLevel == SensorWarningLevel.Warning)
                {
                    // Orange warning (isToCheck)
                    isToCheck = true;
                }
                // warningLevel == None: isUserWarningActive is already false due to WarningLevel.None check in SensorItem
            }
            else if (device.Type == DeviceType.MotionSensor || device.Type == DeviceType.PresenceSensor)
            {
                // Motion: Compare against localized "Motion" string
                var context = Android.App.Application.Context;
                string motionText = context.Resources?.GetString(Resource.String.Motion)?.ToLowerInvariant() ?? "motion";
                isAlert = val == motionText || val is "bewegung" or "motion";
            }
            else if (device.Type == DeviceType.DoorWindowSensor || device.Type == DeviceType.OpeningSensor)
            {
                // Door/Window: Alert if open
                var context = Android.App.Application.Context;
                string openText = context.Resources?.GetString(Resource.String.Open)?.ToLowerInvariant() ?? "open";
                isAlert = val == openText || val is "offen" or "open";
            }
            else if (device.Type == DeviceType.FloodSensor)
            {
                // Flood: CRITICAL red alert if wet
                var context = Android.App.Application.Context;
                string wetText = context.Resources?.GetString(Resource.String.Wet)?.ToLowerInvariant() ?? "wet";
                isAlert = val == wetText || val is "nass" or "wet";
                isCriticalAlert = isAlert; // Flood is critical!
            }
            else if (device.Type == DeviceType.SmokeSensor)
            {
                // Smoke: CRITICAL red alert if smoke detected
                var context = Android.App.Application.Context;
                string smokeText = context.Resources?.GetString(Resource.String.Smoke)?.ToLowerInvariant() ?? "smoke";
                isAlert = val == smokeText || val is "rauch" or "smoke";
                isCriticalAlert = isAlert; // Smoke is critical!
            }
            else
            {
                // Other sensors: Keep old logic for backward compatibility
                isAlert = val == "alarm" || val == "true" || val == "1" || val == "wet" || val == "open" || val == "detected";
            }
            
            // ? Pre-warning when sensor is within 10% of its threshold
            isToCheck = !isAlert && !isCriticalAlert && (isToCheck || mainSensor?.IsToCheckActive == true);

            // Motion/Presence and Door/Window default to warning (orange), never alert (red)
            // - unless the user has explicitly configured Alert for this sensor
            bool userConfiguredAlert = hasUserDefinedWarning && (mainSensor?.WarningLevel == SensorWarningLevel.Alert);
            if (!userConfiguredAlert && isAlert && (device.Type == DeviceType.MotionSensor
                         || device.Type == DeviceType.PresenceSensor
                         || device.Type == DeviceType.DoorWindowSensor
                         || device.Type == DeviceType.OpeningSensor))
            {
                isAlert = false;
                isToCheck = true;
            }

            if (isCriticalAlert)
            {
                vh.StatusIcon.SetImageResource(Resource.Drawable.FABAlert);
                vh.StatusIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAlert);
                vh.StatusIcon.Tag = "coloralert";
            }
            else if (isAlert)
            {
                vh.StatusIcon.SetImageResource(Resource.Drawable.FABStatus);
                vh.StatusIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorAlert);
                vh.StatusIcon.Tag = "coloralert";
            }
            else if (isToCheck)
            {
                vh.StatusIcon.SetImageResource(Resource.Drawable.FABStatus);
                vh.StatusIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorWarning);
                vh.StatusIcon.Tag = "colorwarning";
            }
            else
            {
                vh.StatusIcon.SetImageResource(Resource.Drawable.FABStatus);
                vh.StatusIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorOk);
                vh.StatusIcon.Tag = "colorperfect"; // ? NEW: Requested Tag for Perfect
            }

        }

        private static void BindPowerSwitch(DeviceViewHolder vh, DeviceItem device)
        {
            if (AppLayout.AppStyle is null) return;
            
            vh.IsOn = device.On; // Store state for toggle button

            bool isTRV = device.Type == DeviceType.TRV;
            vh.PowerOpensLeftAction = false;
            vh.PowerDeletes = device.IsMissingAtSource;

            if (device.IsMissingAtSource)
            {
                vh.Value.Visibility = ViewStates.Gone;
                vh.PowerButton.Visibility = ViewStates.Visible;
                vh.PowerIcon.SetImageResource(Resource.Drawable.FABDelete);
                vh.PowerIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                vh.PowerButton.Enabled = true;
                vh.PowerButton.Alpha = 1.0f;
                vh.PowerButton.Selected = false;
                AppLayout.SetNeoShapeStyle(vh.PowerButton, AppLayout.AppStyle.CardColorBackground);
                return;
            }

            // TRVs with a mode button: temperature button becomes the main (center) button
            if (UsesCenterTemperatureButton(device))
            {
                vh.PowerOpensLeftAction = true;
                vh.Value.Visibility = ViewStates.Gone;
                vh.PowerButton.Visibility = ViewStates.Visible;
                vh.PowerIcon.SetImageResource(Resource.Drawable.devicethermometer);
                vh.PowerIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                vh.PowerButton.Enabled = device.IsOnline;
                vh.PowerButton.Alpha = device.IsOnline ? 1.0f : 0.5f;
                vh.PowerButton.Selected = false;
                AppLayout.SetNeoShapeStyle(vh.PowerButton, AppLayout.AppStyle.CardColorBackground);
                return;
            }

            // Several functions on the main button: dots, click opens the popup
            if (GetMultiIcon(device, DeviceFunctionSlot.Main) is int multiIcon)
            {
                vh.Value.Visibility = ViewStates.Gone;
                vh.PowerButton.Visibility = ViewStates.Visible;
                vh.PowerIcon.SetImageResource(multiIcon);
                vh.PowerButton.Enabled = device.IsOnline;
                vh.PowerButton.Alpha = device.IsOnline ? 1.0f : 0.5f;
                vh.PowerButton.Selected = false;
                vh.PowerIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                AppLayout.SetNeoShapeStyle(vh.PowerButton, AppLayout.AppStyle.CardColorBackground);
                return;
            }

            // Function placed on the main button by the user
            var mainFn = DataPoolDevices.GetSlotFunction(device, DeviceFunctionSlot.Main);
            if (mainFn is not null && (mainFn.Builtin is null || GetActionPlace(device, mainFn.Builtin) != BuiltinPower))
            {
                int icon = mainFn.Builtin is { } b ? GetBuiltinIcon(device, b) : GetFunctionIcon(mainFn);
                bool fnOn = mainFn.Kind == DeviceFunctionKind.Switch && mainFn.IsOn && device.IsOnline;
                vh.Value.Visibility = ViewStates.Gone;
                vh.PowerButton.Visibility = icon != 0 ? ViewStates.Visible : ViewStates.Gone;
                if (icon != 0) vh.PowerIcon.SetImageResource(icon);
                vh.PowerButton.Enabled = device.IsOnline;
                vh.PowerButton.Alpha = device.IsOnline ? 1.0f : 0.5f;
                vh.PowerButton.Selected = fnOn;
                vh.PowerIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(fnOn ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText);
                AppLayout.SetNeoShapeStyle(vh.PowerButton, AppLayout.AppStyle.CardColorBackground);
                return;
            }
            if (mainFn is null && IsBuiltinMoved(device, BuiltinPower))
            {
                vh.PowerButton.Visibility = ViewStates.Gone;
                vh.Value.Visibility = ViewStates.Visible;
                TileAnimator.SetValueText(vh.Value, GetMainValueWithLastEvent(device), vh.AnimDeviceId == device.ID);
                AppLayout.SetTextViewStyle(vh.Value);
                return;
            }

            // TRVs show target temperature instead of power button
            if (isTRV)
            {
                vh.PowerButton.Visibility = ViewStates.Gone;
                vh.Value.Visibility = ViewStates.Visible;
                
                // Display target temperature with pending indicator if command is queued
                if (device.IsOnline)
                {
                    bool hasPending = DataPoolDevices.HasPendingCommand(device.ID);
                    int displayTemp = UnitsService.ToDisplayTemp((int)Math.Round(device.TargetTemperature));
                    string tempUnit = UnitsService.GetTempUnit();
                    TileAnimator.SetValueText(vh.Value, hasPending 
                        ? $"\u231B {displayTemp}{tempUnit}"
                        : $"{displayTemp}{tempUnit}", vh.AnimDeviceId == device.ID);
                }
                else
                {
                    TileAnimator.SetValueText(vh.Value, $"--{UnitsService.GetTempUnit()}", false);
                }
                
                AppLayout.SetTextViewStyle(vh.Value);
                return;
            }

            // ? NEW: Determine if Power Button should be shown based on DeviceType
            bool showPowerButton = IsPowerButtonType(device.Type);

            if (!showPowerButton)
            {
                vh.PowerButton.Visibility = ViewStates.Gone;
                vh.Value.Visibility = ViewStates.Visible;

                // Show sensor value even when offline (last known value)
                TileAnimator.SetValueText(vh.Value, GetMainValueWithLastEvent(device), vh.AnimDeviceId == device.ID);
                ApplySinceLine(vh.Value, device);
                vh.Value.Alpha = !device.IsOnline && !string.IsNullOrEmpty(device.SensorValue) ? 0.5f : 1.0f;
                AppLayout.SetTextViewStyle(vh.Value);
                return;
            }
            BindPowerButtonState(vh, device);
        }

        private static bool IsPowerButtonType(DeviceType type) => type switch
            {
                // Show Power Button for these types
                DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT or DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT or
                DeviceType.Dimmer or DeviceType.Bulb or
                DeviceType.Switch or DeviceType.Relay or DeviceType.Plug or 
                DeviceType.Button or DeviceType.Universal or DeviceType.Unknown or DeviceType.Cover or
                DeviceType.Lock or DeviceType.Valve or DeviceType.MediaPlayer or DeviceType.TV or DeviceType.Speaker or DeviceType.Vacuum or DeviceType.LawnMower or DeviceType.TRV or DeviceType.Climate or
                DeviceType.WaterHeater or DeviceType.Fan or DeviceType.Wallbox or DeviceType.Appliance or DeviceType.Camera => true,

                // Show Value for all sensor types
                _ => false
            };

        private static void BindPowerButtonState(DeviceViewHolder vh, DeviceItem device)
        {
            if (AppLayout.AppStyle is null) return;
            {
                vh.PowerButton.Visibility = ViewStates.Visible;
                vh.Value.Visibility = ViewStates.Gone;
                vh.PowerIcon.SetImageResource(GetPowerIcon(device));
                
                // ? FIX: Disable Power Button if Offline
                if (!device.IsOnline)
                {
                    vh.PowerButton.Enabled = false;
                    vh.PowerButton.Alpha = 0.5f; // Visual feedback for disabled state
                    vh.PowerIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(AppLayout.AppStyle.ColorText);
                    
                    // Force "off" visual state regardless of model state
                    vh.PowerButton.Selected = false; 
                    AppLayout.SetNeoShapeStyle(vh.PowerButton, AppLayout.AppStyle.CardColorBackground);
                }
                else
                {
                    vh.PowerButton.Enabled = true;
                    vh.PowerButton.Alpha = !device.On && !DataPoolDevices.CanTurnOn(device) ? 0.4f : 1.0f;
                    bool showOn = device.On && DataPoolDevices.GetDeviceFunction(device) is not (DeviceFunction.Script or DeviceFunction.Scene or DeviceFunction.PushButton);
                    vh.PowerButton.Selected = showOn;
                    AppLayout.SetNeoShapeStyle(vh.PowerButton, AppLayout.AppStyle.CardColorBackground);

                    // Visual feedback for Power Button Icon
                    var color = showOn ? AppLayout.AppStyle.ColorAccent : AppLayout.AppStyle.ColorText;
                    vh.PowerIcon.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(color);
                }
            }
        }

        private static bool IsTvOrSpeaker(DeviceItem device) => device.Type is DeviceType.TV or DeviceType.Speaker;

        private static int GetPowerIcon(DeviceItem device) => device.Type == DeviceType.Camera ? Resource.Drawable.MediaPlay : DataPoolDevices.GetDeviceFunction(device) switch
        {
            DeviceFunction.MediaPlayer when IsTvOrSpeaker(device) => Resource.Drawable.FABPower,
            DeviceFunction.MediaPlayer or DeviceFunction.Vacuum or DeviceFunction.LawnMower => device.On ? Resource.Drawable.MediaPause : Resource.Drawable.MediaPlay,
            DeviceFunction.Script or DeviceFunction.Scene => Resource.Drawable.MediaPlay,
            DeviceFunction.PushButton => Resource.Drawable.devicetap,
            DeviceFunction.AlarmPanel or DeviceFunction.Lock => device.On ? Resource.Drawable.devicelocklocked : Resource.Drawable.devicelockunlocked,
            _ => Resource.Drawable.FABPower
        };

        private const float IconButtonScale = 1.4f;

        private static void BindSymbol(DeviceViewHolder vh, DeviceItem device)
        {
            if (AppLayout.AppStyle is null) return;

            vh.Symbol.ClearAnimation();
            StopEffectAnimation(vh.Symbol);
            vh.Symbol.Tag = null;
            vh.Symbol.ClearColorFilter();
            vh.Symbol.ImageTintList = null;

            vh.Symbol.Visibility = ViewStates.Visible;

            // Disable symbol (device icon) when offline
            vh.Symbol.Enabled = device.IsOnline;
            vh.Symbol.Alpha = device.IsOnline ? 1.0f : 0.5f;

            // Color-capable lights: icon becomes a round button (like the power button) that opens the color picker
            bool iconButton = DataPoolDevices.GetSlotFunctions(device, DeviceFunctionSlot.Icon).Count > 0
                || (!IsBuiltinMoved(device, BuiltinIcon) && (OpensColorPickerFromIcon(device) || OpensVolumeFromIcon(device)));
            vh.Symbol.Clickable = false;
            const float iconButtonScale = IconButtonScale;
            vh.Symbol.ScaleX = vh.Symbol.ScaleY = iconButton ? 0.875f : 1f;
            if (vh.SymbolButton is { } symbolButton)
            {
                symbolButton.ScaleX = symbolButton.ScaleY = iconButton ? iconButtonScale : 1f;
                if (iconButton)
                {
                    // Top edge stays where the former 1.25 button ended; the extra size grows downwards (set directly to avoid flicker on rebinds)
                    void ApplyShift()
                    {
                        float shift = -symbolButton.Height * 0.25f / 2f + symbolButton.Height * (iconButtonScale - 1.25f) / 2f;
                        if (symbolButton.TranslationY != shift) symbolButton.TranslationY = shift;
                        if (vh.Symbol.TranslationY != shift) vh.Symbol.TranslationY = shift;
                    }
                    if (symbolButton.Height > 0) ApplyShift();
                    else symbolButton.Post(() => { if (symbolButton.Visibility == ViewStates.Visible) ApplyShift(); });
                }
                else
                {
                    symbolButton.TranslationY = 0f;
                    vh.Symbol.TranslationY = 0f;
                }
                symbolButton.Visibility = iconButton ? ViewStates.Visible : ViewStates.Gone;
                symbolButton.Enabled = iconButton && device.IsOnline;
                symbolButton.Alpha = device.IsOnline ? 1.0f : 0.5f;
                if (iconButton)
                    AppLayout.SetNeoShapeStyle(symbolButton, AppLayout.AppStyle.CardColorBackground);
            }

            bool isCameraTile = IsCameraTile(device);
            // Tiles without a button row: the whole tile opens the settings
            vh.WholeTileClick = isCameraTile || device.Type is DeviceType.EnergyFlow or DeviceType.EnergyConsumption;
            if (isCameraTile)
            {
                vh.PowerButton.Visibility = ViewStates.Gone;
                if (vh.BrightnessContainer is { } brightness) brightness.Visibility = ViewStates.Gone;
                if (vh.EffectCircle is { } effect) effect.Visibility = ViewStates.Gone;
            }

            ApplyTileRowLayout(vh, device);

            // Geofencing: radar across the whole tile, small mode button bottom right
            bool isGeofence = device.Type == DeviceType.Geofence;
            // Energy distribution: diagram across the whole tile
            bool isEnergy = device.Type == DeviceType.EnergyFlow;
            // Consumption of the last 30 days: bar charts across the whole tile
            bool isConsumption = device.Type == DeviceType.EnergyConsumption;
            bool isSolar = !isGeofence && !isEnergy && !isConsumption && device.IsSolarProducer;
            RestoreSolarContent(vh);
            if (isGeofence)
                HideContentExcept(vh, [Resource.Id.radarDeviceGeofence, Resource.Id.circleButtonDeviceGeofenceMode]);
            if (isEnergy)
                HideContentExcept(vh, [Resource.Id.energyFlowDevice]);
            if (isConsumption)
                HideContentExcept(vh, [Resource.Id.consumptionDevice]);
            if ((isEnergy ? vh.EnsureEnergyFlow() : vh.EnergyFlow) is { } energy)
            {
                energy.Visibility = isEnergy ? ViewStates.Visible : ViewStates.Gone;
                if (isEnergy)
                {
                    energy.Alpha = device.IsOnline ? 1.0f : 0.5f;
                    energy.SetAvoidViews(vh.StatusIcon, vh.Selected, vh.FavoriteButton);
                    energy.SetData(DataPoolDevices.GetEnergyFlow(device.ID), device.IsOnline);
                }
            }
            if ((isConsumption ? vh.EnsureConsumption() : vh.Consumption) is { } consumption)
            {
                consumption.Visibility = isConsumption ? ViewStates.Visible : ViewStates.Gone;
                if (isConsumption)
                {
                    consumption.Alpha = device.IsOnline ? 1.0f : 0.5f;
                    consumption.SetAvoidViews(vh.StatusIcon, vh.Selected, vh.FavoriteButton);
                    consumption.SetData(DataPoolDevices.GetConsumption(device.ID));
                }
            }
            if ((isSolar ? vh.EnsureSolarFlow() : vh.SolarFlow) is { } solar)
            {
                solar.Visibility = isSolar ? ViewStates.Visible : ViewStates.Gone;
                if (isSolar)
                {
                    solar.Alpha = device.IsOnline ? 1.0f : 0.5f;
                    BindSolarFlow(solar, device);
                }
            }
            if (isSolar)
            {
                vh.Symbol.SetImageResource(Resource.Drawable.devicesolarpanel);
                vh.Symbol.Tag = "colorforeground";
            }
            if (isSolar || isEnergy || isConsumption)
            {
                if (vh.Radar is { } r) r.Visibility = ViewStates.Gone;
                if (vh.GeofenceModeCircle is { } c) c.Visibility = ViewStates.Gone;
                return;
            }
            if ((isGeofence ? vh.EnsureRadar() : vh.Radar) is { } radar)
            {
                radar.Visibility = isGeofence ? ViewStates.Visible : ViewStates.Gone;
                if (isGeofence)
                {
                    radar.Alpha = device.IsOnline ? 1.0f : 0.5f;
                    radar.SetData(DataPoolDevices.GetGeofenceBlips(device.ID), device.On, device.IsOnline);
                }
            }
            // Cameras use the same corner button as menu/settings button (stays usable offline: settings)
            bool showMode = isCameraTile || (isGeofence && GetRightButtonIcon(device) != 0);
            if ((showMode ? vh.EnsureGeofenceMode() : vh.GeofenceModeCircle) is { } modeCircle)
            {
                modeCircle.Visibility = showMode ? ViewStates.Visible : ViewStates.Gone;
                if (showMode)
                {
                    bool usable = device.IsOnline || isCameraTile;
                    modeCircle.Alpha = usable ? 1.0f : 0.5f;
                    if (vh.GeofenceModeButton is { } modeButton)
                    {
                        modeButton.Enabled = usable;
                        modeButton.SetImageResource(isCameraTile ? GetCameraMenuIcon(device) : Resource.Drawable.devicemode);
                    }
                    AppLayout.SetNeoShapeStyle(modeCircle, AppLayout.AppStyle.CardColorBackground);
                }
            }
            if (isGeofence)
                return;

            // User-chosen icon (all sources), accent colored while on
            if (DataPoolDevices.GetCustomIconResource(device) is int customIcon and not 0)
            {
                vh.Symbol.SetImageResource(customIcon);
                if (device.On)
                {
                    var accent = AppLayout.AppStyle.ColorAccent;
                    vh.Symbol.Tag = $"#{accent.ToArgb():X}";
                    vh.Symbol.SetColorFilter(accent, Android.Graphics.PorterDuff.Mode.SrcAtop!);
                }
                else
                    vh.Symbol.Tag = "colorforeground";
                return;
            }

            // "On/off only" (all sources): render like a switch
            if (device.HideBrightnessSlider && device.Type != DeviceType.Cover && !device.HasTargetTemperature)
            {
                vh.Symbol.SetImageResource(device.On ? Resource.Drawable.deviceswitchon : Resource.Drawable.deviceswitchoff);
                vh.Symbol.Tag = "colorforeground";
                return;
            }

            // ? FIX
            var effectiveType = GetEffectiveDeviceType(device);

            // ? FIX: Resolve default sensor once and use raw sensor.Value for icon determination
            // This matches the same data source that BindSensors (badges) uses,
            // ensuring consistent behavior between main icon and badge icon.
            var defaultSensor = SensorTypes.ResolveMainSensor(device.Sensors, device.Type, allowFallback: false);
            // Unconfirmed restored state
            bool stateUnknown = defaultSensor?.IsUnknown == true || device.IsStateUnknown;
            var sensorValue = stateUnknown ? string.Empty : defaultSensor?.Value ?? device.SensorValue;

            // RGBW PM in Light-mode: Dimmer-type channels in "switch" category without a default sensor
            // ? treat as switch (invisible icon) rather than showing light icons
            if (effectiveType == DeviceType.Dimmer && device.Category == "switch")
                effectiveType = DeviceType.Switch;

            // Dimmer used for fan/heater/pump: usage icon, accent colored while running
            if (DataPoolDevices.GetUsageIcon(device) is int usageSymbol and not 0)
            {
                vh.Symbol.SetImageResource(usageSymbol);
                if (device.On)
                {
                    var accent = AppLayout.AppStyle.ColorAccent;
                    vh.Symbol.Tag = $"#{accent.ToArgb():X}";
                    vh.Symbol.SetColorFilter(accent, Android.Graphics.PorterDuff.Mode.SrcAtop!);
                }
                else
                    vh.Symbol.Tag = "colorforeground";
                return;
            }

            // ? PRIORITY 2: Handle devices by DeviceType (or effective type for sensors)
            switch (effectiveType)
            {
                // Lights & Dimmers - show Power Button
                case DeviceType.Light:
                case DeviceType.LightWhite:
                case DeviceType.LightCT:
                case DeviceType.LightRGB:
                case DeviceType.LightRGBW:
                case DeviceType.LightRGBCT:
                case DeviceType.Dimmer:
                case DeviceType.Bulb:
                    if (device.On)
                    {
                        var color = device.Type switch
                        {
                            DeviceType.LightRGB or DeviceType.LightRGBCT => KnownLightColorOrForeground(device.LightColor),
                            DeviceType.LightRGBW => CalculateRGBWColor(device),
                            DeviceType.LightCT => MiredsToColor(device.LightColorTemperature),
                            DeviceType.LightWhite => Android.Graphics.Color.White,
                            _ => AppLayout.AppStyle.ColorAccent
                        };
                        int iconResource = device.Type == DeviceType.LightRGBW ? Resource.Drawable.devicelightonwhite : Resource.Drawable.devicelighton;
                        vh.Symbol.SetImageResource(iconResource);
                        vh.Symbol.Tag = $"#{color.ToArgb():X}";

                        if (HasRunningLightEffect(device) && !vh.AnimationsPaused) StartEffectAnimation(vh.Symbol, color, IsUnknownLightColor(device.LightColor) && device.Type is DeviceType.LightRGB or DeviceType.LightRGBCT or DeviceType.LightRGBW);
                        else { StopEffectAnimation(vh.Symbol); vh.Symbol.SetColorFilter(color, Android.Graphics.PorterDuff.Mode.SrcAtop!); }
                    }
                    else
                    {
                        vh.Symbol.SetImageResource(Resource.Drawable.devicelightoff);
                        vh.Symbol.Tag = "colorforeground";
                    }
                    return;
                
                // Switches & Relays - hide symbol when no main sensor is defined;
                // the power button already visualises the on/off state.
                case DeviceType.Switch:
                case DeviceType.Relay:
                case DeviceType.Plug:
                case DeviceType.Universal:
                case DeviceType.Fan:
                    vh.Symbol.SetImageResource(DataPoolDevices.GetDeviceFunction(device) switch
                    {
                        DeviceFunction.Fan => Resource.Drawable.devicefan,
                        DeviceFunction.Humidifier => Resource.Drawable.devicehumidity,
                        _ => device.On ? Resource.Drawable.deviceswitchon : Resource.Drawable.deviceswitchoff
                    });
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.Button:
                    {
                        int buttonIcon = DataPoolDevices.GetDeviceFunction(device) switch
                        {
                            DeviceFunction.Scene => Resource.Drawable.devicescene,
                            DeviceFunction.Script => Resource.Drawable.devicescript,
                            DeviceFunction.PushButton => Resource.Drawable.devicepushbutton,
                            _ => device.On ? Resource.Drawable.deviceswitchon : Resource.Drawable.deviceswitchoff
                        };
                        vh.Symbol.SetImageResource(buttonIcon);
                        vh.Symbol.Tag = "colorforeground";
                    }
                    return;

                case DeviceType.Cover:
                    vh.Symbol.SetImageResource(SourceMetadataKeys.IsGateCover(device)
                        ? device.On ? Resource.Drawable.devicedooropen : Resource.Drawable.devicedoorclosed
                        : Resource.Drawable.devicecover);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.Lock:
                    vh.Symbol.SetImageResource(device.On ? Resource.Drawable.devicelocklocked : Resource.Drawable.devicelockunlocked);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.MediaPlayer:
                case DeviceType.TV:
                case DeviceType.Speaker:
                    vh.Symbol.SetImageResource(device.Type == DeviceType.TV ? Resource.Drawable.FABTV
                        : Resource.Drawable.devicemediaplayer);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.MobileDevice:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicemobile);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.Router:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicerouter);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.Wallbox:
                case DeviceType.SolarInverter:
                case DeviceType.BatteryStorage:
                case DeviceType.Appliance:
                case DeviceType.RemainingSensor:
                    vh.Symbol.SetImageResource(effectiveType switch
                    {
                        DeviceType.Wallbox => Resource.Drawable.AppCar,
                        DeviceType.SolarInverter => Resource.Drawable.devicesolarpanel,
                        DeviceType.Appliance or DeviceType.RemainingSensor => Resource.Drawable.timetimer,
                        _ => Resource.Drawable.FABBattery50
                    });
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.Vacuum:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicevacuum);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.LawnMower:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicelawnmower);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.Camera:
                    vh.Symbol.SetImageResource(Resource.Drawable.FABCamera);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.EnergyFlow:
                    vh.Symbol.SetImageResource(Resource.Drawable.deviceenergy);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.EnergyConsumption:
                    vh.Symbol.SetImageResource(Resource.Drawable.deviceconsumption);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                case DeviceType.Valve:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicevalve);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                // Energy Meters - show gauge icons based on value
                case DeviceType.EnergyMeter:
                case DeviceType.PowerMeter:
                    {
                        string sensorType = effectiveType == DeviceType.EnergyMeter ? "EnergyMeter" : "PowerMeter";
                        vh.Symbol.SetImageResource(GetDynamicSensorIcon(sensorType, sensorValue));
                        vh.Symbol.Tag = "colorforeground";
                    }
                    return;

                // Voltage Sensor - gauge always based on percentage (XPercent)
                case DeviceType.VoltageSensor:
                    {
                        var vSensor = defaultSensor
                            ?? device.Sensors?.FirstOrDefault(s => s.Type is "Voltage" or "Voltmeter");
                        string gaugeValue = vSensor?.XPercent.HasValue == true
                            ? $"{vSensor.XPercent.Value:F0}%" : sensorValue;
                        vh.Symbol.SetImageResource(GetDynamicSensorIcon("Voltage", gaugeValue));
                        vh.Symbol.Tag = "colorforeground";
                    }
                    return;
                
                // Temperature Sensor - show temp icons based on value
                case DeviceType.TemperatureSensor:
                    vh.Symbol.SetImageResource(IsSwitchingDeviceOrChild(device)
                        ? GetPlugTemperatureIcon(sensorValue)
                        : GetTemperatureSensorIcon(defaultSensor?.Type == SensorTypes.Temperature ? defaultSensor
                            : device.Sensors?.FirstOrDefault(s => s.Type == SensorTypes.Temperature), sensorValue));
                    vh.Symbol.Tag = "colorforeground";
                    return;

                // Humidity Sensor
                case DeviceType.HumiditySensor:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicehumidity);
                    vh.Symbol.Tag = "colorforeground";
                    return;
                
                // Pressure Sensor
                case DeviceType.PressureSensor:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicepressure);
                    vh.Symbol.Tag = "colorforeground";
                    return;
                
                
                // Illuminance Sensor
                case DeviceType.IlluminanceSensor:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicebrightness);
                    vh.Symbol.Tag = "colorforeground";
                    return;
                
                // Battery Sensor - show battery level icons
                case DeviceType.BatterySensor:
                    vh.Symbol.SetImageResource(GetDynamicSensorIcon("Battery", sensorValue));
                    vh.Symbol.Tag = "colorforeground";
                    return;
                
                
                // Door/Window Sensors
                case DeviceType.DoorWindowSensor:
                case DeviceType.OpeningSensor:
                    vh.Symbol.SetImageResource(GetDynamicSensorIcon("Opening", sensorValue));
                    vh.Symbol.Tag = "colorforeground";
                    return;

                // Flood Sensor
                case DeviceType.FloodSensor:
                    vh.Symbol.SetImageResource(GetDynamicSensorIcon("Flood", sensorValue));
                    vh.Symbol.Tag = "colorforeground";
                    return;

                // Smoke Sensor
                case DeviceType.SmokeSensor:
                    vh.Symbol.SetImageResource(GetDynamicSensorIcon("Smoke", sensorValue));
                    vh.Symbol.Tag = "colorforeground";
                    return;

                // Motion/Presence Sensors
                case DeviceType.MotionSensor:
                case DeviceType.PresenceSensor:
                    vh.Symbol.SetImageResource(GetDynamicSensorIcon("Motion", sensorValue));
                    vh.Symbol.Tag = "colorforeground";
                    return;
                
                // Tamper Sensor
                case DeviceType.TamperSensor:
                    vh.Symbol.SetImageResource(device.On ? Resource.Drawable.devicetamperalert : Resource.Drawable.devicethief);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                // Distance Sensor
                case DeviceType.DistanceSensor:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicedistancevertical);
                    vh.Symbol.Tag = "colorforeground";
                    return;
                
                // Input Devices - dynamic on/off icon based on sensor value
                case DeviceType.InputDigital:
                    vh.Symbol.SetImageResource(GetDynamicSensorIcon("InputDigital", sensorValue));
                    vh.Symbol.Tag = "colorforeground";
                    return;
                    
                case DeviceType.InputAnalog:
                    {
                        var aSensor = defaultSensor ?? device.Sensors?.FirstOrDefault();
                        vh.Symbol.SetImageResource(GetDynamicSensorIcon("InputAnalog", aSensor?.ConvertedAnalogValue ?? sensorValue));
                        vh.Symbol.Tag = "colorforeground";
                    }
                    return;
                
                // TRV (Thermostat)
                case DeviceType.TRV:
                case DeviceType.Climate:
                case DeviceType.WaterHeater:
                    vh.Symbol.SetImageResource(device.Type == DeviceType.WaterHeater
                        ? Resource.Drawable.devicewaterheater : Resource.Drawable.deviceradiator);
                    vh.Symbol.Tag = "colorforeground";
                    return;
                
                // Valve Sensor (TRV valve position %)
                case DeviceType.ValveSensor:
                    vh.Symbol.SetImageResource(Resource.Drawable.devicevalve);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                // Air quality
                case DeviceType.CO2Sensor:
                case DeviceType.PM25Sensor:
                case DeviceType.PM10Sensor:
                case DeviceType.VOCSensor:
                    vh.Symbol.SetImageResource(Resource.Drawable.deviceairquality);
                    vh.Symbol.Tag = "colorforeground";
                    return;

                // Problem / safety
                case DeviceType.ProblemSensor:
                    vh.Symbol.SetImageResource(GetDynamicSensorIcon("Problem", defaultSensor?.Value ?? (device.On ? "1" : "0")));
                    vh.Symbol.Tag = "colorforeground";
                    return;
                
                // Unknown or Generic Sensor - check if it's a light by other means
                case DeviceType.Unknown:
                default:
                    // Fallback: If it's a light type but somehow missed above, treat it as a light
                    if (device.Type is DeviceType.LightWhite or DeviceType.LightCT or DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT or DeviceType.Light)
                    {
                        if (device.On)
                            {
                                var color = device.Type switch
                                {
                                    DeviceType.LightRGB or DeviceType.LightRGBCT => KnownLightColorOrForeground(device.LightColor),
                                    DeviceType.LightRGBW => CalculateRGBWColor(device),
                                    DeviceType.LightCT => MiredsToColor(device.LightColorTemperature),
                                    DeviceType.LightWhite => Android.Graphics.Color.White,
                                    _ => AppLayout.AppStyle.ColorAccent
                                };
                            int iconResource = device.Type == DeviceType.LightRGBW ? Resource.Drawable.devicelightonwhite : Resource.Drawable.devicelighton;
                            vh.Symbol.SetImageResource(iconResource);
                            vh.Symbol.Tag = $"#{color.ToArgb():X}";

                            if (HasRunningLightEffect(device) && !vh.AnimationsPaused) StartEffectAnimation(vh.Symbol, color, IsUnknownLightColor(device.LightColor) && device.Type is DeviceType.LightRGB or DeviceType.LightRGBCT or DeviceType.LightRGBW);
                            else { StopEffectAnimation(vh.Symbol); vh.Symbol.SetColorFilter(color, Android.Graphics.PorterDuff.Mode.SrcAtop!); }
                        }
                        else
                        {
                            vh.Symbol.SetImageResource(Resource.Drawable.devicelightoff);
                            vh.Symbol.Tag = "colorforeground";
                        }
                    }
                    else
                    {
                        // True fallback - generic device icon
                        vh.Symbol.SetImageResource(Resource.Drawable.device);
                        vh.Symbol.Tag = "colorforeground";
                    }
                    return;
            }
        }

        private static bool IsSwitchingDeviceOrChild(DeviceItem device)
        {
            if (device.Type is DeviceType.Plug or DeviceType.Switch or DeviceType.Relay)
                return true;

            // Virtual sensor tiles carry the model code of their parent Shelly device
            return !string.IsNullOrEmpty(device.ShellyModelType)
                && DevicesShellyDiscovery.GetModelInfo(device.ShellyModelType)?.Category
                    is DeviceType.Plug or DeviceType.Switch or DeviceType.Relay;
        }

        /// <summary>
        /// Gets the effective DeviceType for display purposes.
        /// For sensor devices, returns the type based on the user-selected DefaultSensor if one is set.
        /// Note: TRV devices always keep their original type (they have sensors but should show radiator icon)
        /// </summary>
        private static DeviceType GetEffectiveDeviceType(DeviceItem device)
        {
            // TRV devices always keep their original type - they have temperature sensors
            // but should always display with the radiator icon
            if (device.Type is DeviceType.TRV or DeviceType.Climate or DeviceType.WaterHeater or DeviceType.Cover
                or DeviceType.Lock or DeviceType.Valve or DeviceType.MediaPlayer or DeviceType.TV or DeviceType.Speaker or DeviceType.Vacuum or DeviceType.LawnMower
                or DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT
                or DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT
                or DeviceType.Switch or DeviceType.Relay or DeviceType.Plug or DeviceType.Fan
                or DeviceType.Button or DeviceType.Universal or DeviceType.Dimmer or DeviceType.MobileDevice or DeviceType.Camera)
                return device.Type;
            
            // If no DefaultSensor is set or device is not a sensor type, use device.Type
            var defaultSensor = device.Sensors?.FirstOrDefault(s => s.IsDefaultSensor);
            
            if (defaultSensor == null)
                return device.Type;
            
            // Map sensor type string to DeviceType (keep original type for unknown sensor types)
            return SensorTypes.ToDeviceType(defaultSensor.Type, device.Type);
        }
        
        private sealed class EffectAnimState
        {
            public Android.Animation.ValueAnimator? Animator;
            public float R, G, B;
            public int Target;
            public bool CycleHue;
            public double Phase;
            public long StartMs;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageView, EffectAnimState> _effectAnimators = new();

        private static void StopEffectAnimation(ImageView symbolView)
        {
            if (_effectAnimators.TryGetValue(symbolView, out var state))
            {
                _effectAnimators.Remove(symbolView);
                state.Animator?.Cancel();
                state.Animator?.Dispose();
            }
        }

        private static bool HasRunningLightEffect(DeviceItem device) =>
            device.HasActiveEffect || LightEffectEngine.IsEffectActiveFor(device);

        // Calm effect indicator: breathes around the lamp's current color (individual phase per tile),
        // blends smoothly to new colors and keeps running across rebinds. Unknown colors cycle hue slowly.
        private static void StartEffectAnimation(ImageView symbolView, Android.Graphics.Color color, bool cycleHue)
        {
            try
            {
                int target = color.ToArgb();
                if (_effectAnimators.TryGetValue(symbolView, out var existing) && existing.Animator is { IsRunning: true })
                {
                    existing.Target = target;
                    existing.CycleHue = cycleHue;
                    return;
                }
                StopEffectAnimation(symbolView);

                var state = new EffectAnimState
                {
                    R = color.R, G = color.G, B = color.B,
                    Target = target,
                    CycleHue = cycleHue,
                    Phase = Random.Shared.NextDouble() * Math.PI * 2,
                    StartMs = Android.OS.SystemClock.UptimeMillis()
                };

                var animator = Android.Animation.ValueAnimator.OfFloat(0f, 1f);
                if (animator is null) return;
                animator.SetDuration(1000);
                animator.RepeatCount = Android.Animation.ValueAnimator.Infinite;
                animator.RepeatMode = Android.Animation.ValueAnimatorRepeatMode.Restart;
                animator.Update += (sender, e) =>
                {
                    double t = (Android.OS.SystemClock.UptimeMillis() - state.StartMs) / 1000.0;
                    int tr, tg, tb;
                    if (state.CycleHue)
                    {
                        float hue = (float)((t * 18.0 + state.Phase * 57.3) % 360.0);
                        int c = Android.Graphics.Color.HSVToColor(new[] { hue, 0.85f, 1f });
                        tr = (c >> 16) & 0xFF; tg = (c >> 8) & 0xFF; tb = c & 0xFF;
                    }
                    else
                    {
                        tr = (state.Target >> 16) & 0xFF; tg = (state.Target >> 8) & 0xFF; tb = state.Target & 0xFF;
                    }
                    const float blend = 0.06f;
                    state.R += (tr - state.R) * blend;
                    state.G += (tg - state.G) * blend;
                    state.B += (tb - state.B) * blend;

                    // Gentle breathing (~3.5 s period) between 60% and 100% brightness
                    double k = 0.8 + 0.2 * Math.Sin(t * 2 * Math.PI / 3.5 + state.Phase);
                    var c2 = Android.Graphics.Color.Argb(255,
                        (int)Math.Clamp(state.R * k, 0, 255),
                        (int)Math.Clamp(state.G * k, 0, 255),
                        (int)Math.Clamp(state.B * k, 0, 255));
                    symbolView.SetColorFilter(c2, Android.Graphics.PorterDuff.Mode.SrcAtop!);
                };
                state.Animator = animator;
                _effectAnimators.AddOrUpdate(symbolView, state);
                animator.Start();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Transparent is the placeholder used by all sources until the real light color is known
        internal static bool IsUnknownLightColor(Android.Graphics.Color color) => color.A == 0;

        private static Android.Graphics.Color KnownLightColorOrForeground(Android.Graphics.Color color) =>
            IsUnknownLightColor(color) ? AppLayout.AppStyle.ColorText : color;

        private static Android.Graphics.Color CalculateRGBWColor(DeviceItem device)
        {
            if (IsUnknownLightColor(device.LightColor)) return AppLayout.AppStyle.ColorText;
            var color = device.LightColor;
            color.A = (byte)Math.Max(10, 255 - device.LightWhiteIntensity + 1);
            return color;
        }

        /// <summary>
        /// Converts a Hue color temperature in Mireds to an approximate warm/cool white color.
        /// 153 mireds (6500 K) ? cool white #FFFFFF (Cool White)
        /// 500 mireds (2000 K) ? warm amber-white #FFA852 (Ultra Warm White)
        /// </summary>
        private static Android.Graphics.Color MiredsToColor(int mireds)
        {
            if (mireds <= 0) return Android.Graphics.Color.White;
            float t = (float)(Math.Clamp(mireds, 153, 500) - 153) / (500 - 153);
            int r = (int)(0xFF + t * (0xFF - 0xFF));
            int g = (int)(0xFF + t * (0xA8 - 0xFF));
            int b = (int)(0xFF + t * (0x52 - 0xFF));
            return Android.Graphics.Color.Rgb(r, g, b);
        }

        /// <summary>
        /// Without sensor badges the name label may use the (otherwise empty) info area below it.
        /// </summary>
        private static void SetLabelUsesInfoArea(DeviceViewHolder vh, bool useInfoArea)
        {
            if (vh.Label.LayoutParameters is not ConstraintLayout.LayoutParams lp) return;

            int targetGuide = useInfoArea ? Resource.Id.guideInfo : Resource.Id.guideLabel;
            if (lp.BottomToTop != targetGuide)
            {
                lp.BottomToTop = targetGuide;
                vh.Label.LayoutParameters = lp;
            }
            int targetLines = useInfoArea ? 2 : 1;
            if (vh.Label.MaxLines != targetLines)
                vh.Label.SetMaxLines(targetLines);
        }

        private static void DistributeButtonPair(View power, View side, bool sideLeft)
        {
            if (power.Parent is not View parent || power.LayoutParameters is not ConstraintLayout.LayoutParams lp) return;
            int w = parent.Width, p = power.Width, s = side.Width;
            if (w <= 0 || p <= 0 || s <= 0 || w <= p) return;
            float start = w * 0.04f, avail = w * 0.92f;
            float gap = (avail - p - s) / 3f;
            if (gap <= 0) return;
            float x = sideLeft ? start + 2 * gap + s : start + gap;
            float bias = Math.Clamp(x / (w - p), 0f, 1f);
            if (Math.Abs(lp.HorizontalBias - bias) > 0.001f)
            {
                lp.HorizontalBias = bias;
                power.LayoutParameters = lp;
            }
        }

        private const int MaxTileBadges = 6;
        private const int BadgesPerRow = 3;
        private const float ShiftedBias = 0.25f;

        /// <summary>
        /// Tile rows (all device sources):
        /// 1 icon (+ main value right of it when row 4 has 2+ buttons), 2 name, 3 badges,
        /// 4 buttons: small left / large center / small right. A single button is shown large in the center,
        /// shifted left with the main value next to it. Without buttons the main value is centered.
        /// </summary>
        private static void ApplyTileRowLayout(DeviceViewHolder vh, DeviceItem device)
        {
            bool left = vh.BrightnessContainer?.Visibility == ViewStates.Visible;
            bool center = vh.PowerButton.Visibility == ViewStates.Visible;
            bool right = vh.EffectCircle?.Visibility == ViewStates.Visible;
            int buttonCount = (left ? 1 : 0) + (center ? 1 : 0) + (right ? 1 : 0);
            bool isCamera = IsCameraTile(device);

            string? mainValue = isCamera ? GetCameraMainValue(device)
                : device.Type == DeviceType.TRV
                    ? (UsesCenterTemperatureButton(device) ? GetTrvMainSensor(device)?.DisplayValue : null) is { Length: > 0 } trvMain ? trvMain : vh.Value.Text
                : GetActiveAlarmValue(device) is { } alarmValue ? alarmValue
                : GetPositionMainValue(device) is { } positionValue ? positionValue
                : buttonCount == 0 ? GetSelectedMainSensor(device)?.DisplayValue is { Length: > 0 } selected ? selected : device.DisplaySensorValue
                : GetSensorToExcludeFromBadges(device)?.DisplayValue;
            // Sensors that have not reported anything yet must not look like a working tile without value
            bool sensorWithoutValue = string.IsNullOrEmpty(mainValue) && buttonCount == 0 && !isCamera
                && SensorTypes.FromDeviceType(device.Type) is not null && DeviceCategoryNames.IsBatteryPowered(device);
            // Unconfirmed state: full "unknown" text as main value (badges show the short "?")
            if (sensorWithoutValue || !string.IsNullOrEmpty(mainValue) && (device.IsStateUnknown
                || mainValue == Android.App.Application.Context.GetString(Resource.String.SensorStateUnknownShort)))
                mainValue = Android.App.Application.Context.GetString(Resource.String.SensorStateUnknown);
            bool hasValue = !string.IsNullOrEmpty(mainValue);
            float valueAlpha = device.IsOnline ? 1.0f : 0.5f;

            // Row 1
            bool valueInRow1 = (buttonCount >= 2 || isCamera) && hasValue;
            if (vh.SymbolValue != null)
            {
                vh.SymbolValue.Visibility = valueInRow1 ? ViewStates.Visible : ViewStates.Gone;
                if (valueInRow1)
                {
                    vh.SymbolValue.Text = mainValue;
                    vh.SymbolValue.Alpha = valueAlpha;
                    AppLayout.SetTextViewStyle(vh.SymbolValue);
                }
            }
            float bias = valueInRow1 ? 0f : 0.5f;
            if (vh.Symbol.LayoutParameters is ConstraintLayout.LayoutParams symbolParams && symbolParams.HorizontalBias != bias)
            {
                symbolParams.HorizontalBias = bias;
                vh.Symbol.LayoutParameters = symbolParams;
            }
            // Icon button background must follow the icon, otherwise it stays centered while the icon moves left
            if (vh.SymbolButton?.LayoutParameters is ConstraintLayout.LayoutParams symbolButtonParams && symbolButtonParams.HorizontalBias != bias)
            {
                symbolButtonParams.HorizontalBias = bias;
                vh.SymbolButton.LayoutParameters = symbolButtonParams;
            }
            if (valueInRow1 && vh.SymbolValue is { } symbolValue)
            {
                bool iconButton = vh.SymbolButton?.Visibility == ViewStates.Visible;
                // The enlarged button circle overhangs the icon bounds; keep the value clear of it
                void ApplyValueMargin()
                {
                    if (symbolValue.LayoutParameters is not ConstraintLayout.LayoutParams valueParams) return;
                    float density = symbolValue.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
                    int margin = (int)(6 * density) + (iconButton ? (int)(vh.Symbol.Height * (IconButtonScale - 1f) / 2f) : 0);
                    if (valueParams.MarginStart == margin) return;
                    valueParams.MarginStart = margin;
                    symbolValue.LayoutParameters = valueParams;
                }
                if (!iconButton || vh.Symbol.Height > 0) ApplyValueMargin();
                else symbolValue.Post(ApplyValueMargin);
            }

            // Row 4: a single side button takes the large center slot
            View? single = buttonCount != 1 ? null : center ? vh.PowerButton : left ? vh.BrightnessContainer : vh.EffectCircle;
            bool valueInRow4 = !isCamera && buttonCount <= 1 && hasValue;
            float buttonBias = valueInRow4 && single != null ? ShiftedBias : 0.5f;

            if (vh.PowerButton.LayoutParameters is ConstraintLayout.LayoutParams powerLp)
            {
                bool pairChain = buttonCount == 2 && center;
                if (!pairChain && powerLp.HorizontalBias != buttonBias)
                {
                    powerLp.HorizontalBias = buttonBias;
                    vh.PowerButton.LayoutParameters = powerLp;
                }
                // Two buttons (center + one side): even gaps, power keeps its size
                View? side = left ? vh.BrightnessContainer : vh.EffectCircle;
                if (pairChain && side != null)
                {
                    bool sideLeft = left;
                    if (vh.PowerButton.Width > 0 && side.Width > 0)
                        DistributeButtonPair(vh.PowerButton, side, sideLeft);
                    else
                        vh.PowerButton.Post(() => DistributeButtonPair(vh.PowerButton, side, sideLeft));
                }
                if (vh.BrightnessContainer is { } b)
                    PlaceSideButton(b, single == b, true, buttonBias, powerLp);
                if (vh.EffectCircle is { } e)
                    PlaceSideButton(e, single == e, false, buttonBias, powerLp);
            }

            vh.Value.Visibility = valueInRow4 ? ViewStates.Visible : ViewStates.Gone;
            if (valueInRow4)
            {
                if (vh.Value.Text != mainValue) vh.Value.Text = mainValue;
                vh.Value.Alpha = valueAlpha;
                AppLayout.SetTextViewStyle(vh.Value);
            }
            ApplySinceLine(vh.Value, device, buttonCount == 0 && !isCamera ? mainValue : string.Empty);
            if (vh.Value.LayoutParameters is ConstraintLayout.LayoutParams valueLp)
            {
                int startToEnd = single?.Id ?? ConstraintLayout.LayoutParams.Unset;
                int startToStart = single == null ? Resource.Id.guideTextStart : ConstraintLayout.LayoutParams.Unset;
                int endToEnd = single == null ? Resource.Id.guideTextEnd : Resource.Id.guideBtnEnd;
                if (valueLp.StartToEnd != startToEnd || valueLp.StartToStart != startToStart || valueLp.EndToEnd != endToEnd)
                {
                    valueLp.StartToEnd = startToEnd;
                    valueLp.StartToStart = startToStart;
                    valueLp.EndToEnd = endToEnd;
                    vh.Value.LayoutParameters = valueLp;
                }
            }
        }

        private static void PlaceSideButton(View view, bool asCenter, bool isLeft, float bias, ConstraintLayout.LayoutParams powerLp)
        {
            if (view.LayoutParameters is not ConstraintLayout.LayoutParams lp) return;
            const int unset = ConstraintLayout.LayoutParams.Unset;

            int startToStart, startToEnd, endToEnd, endToStart, topToTop, topToBottom, bottomToBottom;
            if (asCenter)
            {
                startToStart = Resource.Id.guideBtnStart; startToEnd = unset;
                endToEnd = Resource.Id.guideBtnEnd; endToStart = unset;
                topToTop = unset; topToBottom = Resource.Id.guidePower;
                bottomToBottom = Resource.Id.guideBtnBottom;
            }
            else
            {
                startToStart = isLeft ? Resource.Id.guideBtnStart : unset;
                startToEnd = isLeft ? unset : Resource.Id.circleButtonDevicePower;
                endToEnd = isLeft ? unset : Resource.Id.guideBtnEnd;
                endToStart = isLeft ? Resource.Id.circleButtonDevicePower : unset;
                topToTop = Resource.Id.circleButtonDevicePower; topToBottom = unset;
                bottomToBottom = Resource.Id.circleButtonDevicePower;
            }
            int defaultHeight = asCenter ? ConstraintLayout.LayoutParams.MatchConstraintSpread : ConstraintLayout.LayoutParams.MatchConstraintPercent;
            // Tablet: push the side buttons outwards for more space around the power button
            float sideBias = AppLayout.AppSize?.IsTablet == true ? (isLeft ? 0.2f : 0.8f) : 0.5f;
            float hBias = asCenter ? bias : sideBias;

            bool changed = lp.StartToStart != startToStart || lp.StartToEnd != startToEnd || lp.EndToEnd != endToEnd
                || lp.EndToStart != endToStart || lp.TopToTop != topToTop || lp.TopToBottom != topToBottom
                || lp.BottomToBottom != bottomToBottom || lp.MatchConstraintDefaultHeight != defaultHeight
                || lp.HorizontalBias != hBias
                || (asCenter && (lp.Width != powerLp.Width || lp.Height != powerLp.Height));
            if (!changed) return;

            lp.StartToStart = startToStart; lp.StartToEnd = startToEnd;
            lp.EndToEnd = endToEnd; lp.EndToStart = endToStart;
            lp.TopToTop = topToTop; lp.TopToBottom = topToBottom;
            lp.BottomToBottom = bottomToBottom;
            lp.MatchConstraintDefaultHeight = defaultHeight;
            lp.MatchConstraintPercentHeight = asCenter ? 1f : 0.27f;
            lp.HorizontalBias = hBias;
            if (asCenter)
            {
                lp.Width = powerLp.Width;
                lp.Height = powerLp.Height;
            }
            view.LayoutParameters = lp;
        }

        private static int _cachedTintColor;
        private static Android.Content.Res.ColorStateList? _cachedTint;

        private static Android.Content.Res.ColorStateList GetCachedTint(Android.Graphics.Color color)
        {
            int argb = color.ToArgb();
            if (_cachedTint is null || _cachedTintColor != argb)
            {
                _cachedTint = Android.Content.Res.ColorStateList.ValueOf(color);
                _cachedTintColor = argb;
            }
            return _cachedTint;
        }

		private static void BindSensors(DeviceViewHolder vh, DeviceItem device)
		{
			if (vh.SensorsContainer is null) return;
			if (AppLayout.AppStyle is null) return;

			// Show sensors even when offline (last known values) - they will be dimmed
			bool isOffline = !device.IsOnline;

			if (device.Sensors == null || device.Sensors.Count == 0)
			{
				vh.SensorsContainer.Visibility = ViewStates.Gone;
				SetLabelUsesInfoArea(vh, true);
				return;
			}

			// ? FIX: Filter sensors that should be shown on device tile
			// Exclude the sensor that is shown as the main value (either IsDefaultSensor or primary type fallback)
			var sensorToExclude = GetSensorToExcludeFromBadges(device);
			// Camera tiles keep the image free: only badges with an active warning
			bool warningsOnly = IsCameraTile(device);
			var relevantSensors = device.Sensors
				.Where(s => s != null && s.ShowOnDeviceTile && s != sensorToExclude && (!warningsOnly || s.IsWarningActive || s.IsToCheckActive))
				.Take(MaxTileBadges)
				.ToList();

			if (relevantSensors.Count == 0)
			{
				vh.SensorsContainer.Visibility = ViewStates.Gone;
				SetLabelUsesInfoArea(vh, true);
				return;
			}

			SetLabelUsesInfoArea(vh, false);
			vh.SensorsContainer.Visibility = ViewStates.Visible;

			// Max 3 badges per row, max 2 rows; a single badge in a row is centered (half width)
			// Too little room for two rows (phones): one row, further badges behind a "..." badge (popup)
			int cardHeight = vh.DeviceCardView.LayoutParameters?.Height ?? 0;
			int baseSize = AppLayout.AppSize?.LayoutBaseSize ?? 0;
			bool overflow = relevantSensors.Count > BadgesPerRow && cardHeight > 0 && baseSize > 0
				&& cardHeight * BadgeAreaHeightPercent / 2f < baseSize * MinBadgeRowBaseSizes;
			vh.OverflowSensors = overflow ? relevantSensors.Skip(BadgesPerRow - 1).ToList() : null;
			if (overflow) relevantSensors = relevantSensors.Take(BadgesPerRow - 1).ToList();

			int sensorCount = relevantSensors.Count;
			int row1Count = overflow ? BadgesPerRow - 1 : sensorCount <= BadgesPerRow ? sensorCount : (sensorCount + 1) / 2;

			var row1 = new List<SensorBadgesView.Badge>(BadgesPerRow);
			var row2 = new List<SensorBadgesView.Badge>(BadgesPerRow);
			for (int i = 0; i < sensorCount; i++)
			{
				var sensor = relevantSensors[i];
				if (SensorTypes.IsBinary(sensor.Type))
				{
					var (state, stamp) = SensorTypes.TrackTransition(sensor.Value, sensor.LastActiveState, sensor.LastTriggered);
					sensor.LastActiveState = state;
					sensor.LastTriggered = stamp;
				}

				// ? 3-tier badge color: warning (red) > to-check (orange) > normal (accent)
				var badgeColor = sensor.IsWarningActive
					? (sensor.WarningLevel == SensorWarningLevel.Alert ? AppLayout.AppStyle.ColorAlert : AppLayout.AppStyle.ColorWarning)
					: sensor.IsToCheckActive
						? AppLayout.AppStyle.ColorWarning
						: AppLayout.AppStyle.ColorAccent;

				string iconType = SensorTypeSuffixRegex.Replace(sensor.Type ?? string.Empty, string.Empty).Trim();
				string iconValue = iconType switch
				{
					"Voltage" or "Voltmeter" when sensor.XPercent.HasValue => $"{sensor.XPercent.Value:F0}%",
					"Temperature" => sensor.FullValue,
					"InputAnalog" => sensor.ConvertedAnalogValue,
					_ => sensor.Value
				};
				bool isSwitchingDevice = device.Type is DeviceType.Plug or DeviceType.Switch or DeviceType.Relay;
				int icon = iconType == "Temperature" && isSwitchingDevice
					? GetPlugTemperatureIcon(iconValue)
					: iconType == "Temperature" ? GetTemperatureSensorIcon(sensor, iconValue)
					: GetDynamicSensorIcon(iconType, iconValue);

				// Battery12V/24V: Show voltage on badge when it's the default sensor (main tile shows %)
				string text = (sensor.IsDefaultSensor && sensor.BatteryVoltageDisplay is not null)
					? sensor.BatteryVoltageDisplay
					: SensorTypes.ShortBadgeText(sensor.DisplayValue);

				var badge = new SensorBadgesView.Badge
				{
					IconResource = icon,
					Text = text,
					Background = badgeColor,
					Blink = !isOffline && TileAnimator.IsLowBattery(sensor)
				};
				(i < row1Count ? row1 : row2).Add(badge);
			}

			if (overflow)
			{
				row1.Add(new SensorBadgesView.Badge
				{
					IconResource = Resource.Drawable.badgedots,
					Background = AppLayout.AppStyle.ColorAccent,
					IsOverflow = true
				});
			}

			vh.SensorsContainer.SetBadges(row1, row2, AppLayout.AppStyle.ColorText, AppLayout.AppStyle.FontTypeFace,
				isOffline ? 0.5f : 1.0f);
		}

        /// <summary>Share of the card height used by the badge area (guideLabel..guideInfo).</summary>
        private const float BadgeAreaHeightPercent = 0.15f;
        /// <summary>Minimum badge row height in LayoutBaseSize units; below that badges overflow into a popup.</summary>
        private const float MinBadgeRowBaseSizes = 1.5f;

        /// <summary>Small popup listing the badges hidden behind the "..." badge.</summary>
        internal static void ShowSensorOverflowPopup(View anchor, IReadOnlyList<SensorItem> sensors, int xOffset = 0, int yOffset = 0)
        {
            var context = anchor.Context;
            if (context is null || AppLayout.AppStyle is null) return;
            float density = context.Resources?.DisplayMetrics?.Density ?? 1f;
            int Dp(float v) => (int)(v * density);

            var list = new LinearLayout(context) { Orientation = Orientation.Vertical };
            list.SetPadding(Dp(12), Dp(8), Dp(12), Dp(8));

            float textSize = context.Resources?.GetDimension(Resource.Dimension.fontSizeSmall) ?? 0f;
            foreach (var sensor in sensors)
            {
                var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(0, Dp(4), 0, Dp(4));

                string type = SensorTypeSuffixRegex.Replace(sensor.Type ?? string.Empty, string.Empty).Trim();
                var icon = new ImageView(context);
                icon.SetImageResource(type == "Temperature" ? GetTemperatureSensorIcon(sensor, sensor.Value) : GetDynamicSensorIcon(type, sensor.Value));
                icon.ImageTintList = GetCachedTint(AppLayout.AppStyle.ColorText);
                int iconSize = textSize > 0 ? (int)(textSize * 1.3f) : Dp(20);
                row.AddView(icon, new LinearLayout.LayoutParams(iconSize, iconSize) { RightMargin = Dp(8) });

                var text = new TextView(context) { Text = sensor.DisplayValue };
                text.SetTextColor(sensor.IsWarningActive ? AppLayout.AppStyle.ColorAlert : AppLayout.AppStyle.ColorText);
                if (textSize > 0)
                row.AddView(text);
                list.AddView(row);
            }

            var popup = new PopupWindow(list, ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, true)
            {
                OutsideTouchable = true
            };
            Helpers.PopupStyle.Apply(popup);
            popup.ShowAsDropDown(anchor, xOffset, yOffset);
        }

        private static int GetSensorIconResource(string sensorType) =>
             DataPoolDevices.GetSensorIconResource(sensorType);

        /// <summary>
        /// Returns the appropriate dynamic icon resource for a sensor based on its type and current value.
        /// Used by both BindSymbol (main tile icon) and BindSensors (badge icons).
        /// Falls back to the static icon from GetSensorIconResource when no dynamic mapping applies.
        /// </summary>
        internal static int GetPlugTemperatureIcon(string? value)
        {
            string clean = (value ?? "").Replace(",", ".").Trim();
            bool isF = clean.Contains("\u00B0F");
            string num = clean.Replace("\u00B0C", "").Replace("\u00B0F", "").Replace("\u00B0", "").Trim();
            if (!double.TryParse(num, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double temp))
                return Resource.Drawable.devicethermometer;
            if (isF) temp = (temp - 32) * 5 / 9;
            if (temp <= 60) return Resource.Drawable.devicethermometer;
            if (temp <= 80) return Resource.Drawable.devicethermometerhigh;
            return Resource.Drawable.devicetemphotalert;
        }

        /// <summary>
        /// Temperature icon derived from the sensor's own warning thresholds (Min/Max):
        /// below Min / above Max = alert icons, within 10% of the Min..Max span = cool/warm, otherwise normal.
        /// Falls back to fixed value bands when the sensor has no usable thresholds.
        /// </summary>
        internal static int GetTemperatureSensorIcon(SensorItem? sensor, string? fallbackValue)
        {
            if (sensor?.NumericValue is not double reading)
                return GetDynamicSensorIcon("Temperature", fallbackValue);
            float temp = SensorThresholdUnits.ToThresholdUnit(reading, sensor.Type, sensor.Unit);
            float? min = sensor.WarningMinValue ?? SensorWarningDefaults.GetDefaultMinValue(sensor.Type);
            float? max = sensor.WarningMaxValue ?? SensorWarningDefaults.GetDefaultMaxValue(sensor.Type);
            if (min is null && max is null)
                return GetDynamicSensorIcon("Temperature", fallbackValue);
            float? span = min.HasValue && max.HasValue && max.Value > min.Value ? max.Value - min.Value : null;
            if (min.HasValue && temp < min.Value) return Resource.Drawable.devicetempcoldalert;
            if (max.HasValue && temp > max.Value) return Resource.Drawable.devicetemphotalert;
            if (min.HasValue && temp < min.Value + (span ?? Math.Abs(min.Value)) * AppStyle.ToCheckProximityFactor)
                return Resource.Drawable.devicetemplow;
            if (max.HasValue && temp > max.Value - (span ?? Math.Abs(max.Value)) * AppStyle.ToCheckProximityFactor)
                return Resource.Drawable.devicetemphigh;
            return Resource.Drawable.devicetemp;
        }

        internal static int GetDynamicSensorIcon(string sensorType, string? value)
        {
            string cleanValue = (value ?? "").Replace(",", ".").Trim();

            switch (sensorType)
            {
                // Gauge: InputAnalog / Voltage / Voltmeter - always percentage-based (0-100)
                // Callers pass percentage value: raw "42", formatted "85%"
                case "InputAnalog":
                case "Voltage":
                case "Voltmeter":
                {
                    double percent = 0;
                    int pctIdx = cleanValue.IndexOf('%');
                    if (pctIdx > 0)
                        double.TryParse(cleanValue[..pctIdx].Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out percent);
                    else
                    {
                        string numStr = cleanValue.Replace("V", "").Trim();
                        double.TryParse(numStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out percent);
                    }
                    return percent switch
                    {
                        <= 10 => Resource.Drawable.devicegaugeempty,
                        <= 35 => Resource.Drawable.devicegaugelow,
                        <= 65 => Resource.Drawable.devicegauge,
                        _ => Resource.Drawable.devicegaugefull
                    };
                }

                // Gauge: Power (Watts)
                case "Power":
                case "PowerMeter":
                    string wStr = cleanValue.Replace("W", "").Replace("kWh", "").Trim();
                    if (double.TryParse(wStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double watts))
                        return watts switch
                        {
                            <= 10 => Resource.Drawable.devicegaugeempty,
                            <= 100 => Resource.Drawable.devicegaugelow,
                            <= 500 => Resource.Drawable.devicegauge,
                            _ => Resource.Drawable.devicegaugefull
                        };
                    return Resource.Drawable.devicegaugeempty;

                // Gauge: Energy (kWh)
                case "Energy":
                case "EnergyMeter":
                    string eStr = cleanValue.Replace("kWh", "").Replace("Wh", "").Trim();
                    if (double.TryParse(eStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double energy))
                        return energy switch
                        {
                            <= 10 => Resource.Drawable.devicegaugeempty,
                            <= 100 => Resource.Drawable.devicegaugelow,
                            <= 500 => Resource.Drawable.devicegauge,
                            _ => Resource.Drawable.devicegaugefull
                        };
                    return Resource.Drawable.devicegaugeempty;

                // Temperature (Fahrenheit-aware thresholds)
                case "Temperature":
                {
                    bool isFahrenheit = cleanValue.Contains("\u00B0F");
                    string tStr = cleanValue.Replace("\u00B0C", "").Replace("\u00B0F", "").Replace("\u00B0", "").Trim();
                    if (double.TryParse(tStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double temp))
                    {
                        // °C: 10 / 18 / 26 / 30   ?   °F: 50 / 64 / 79 / 86
                        double tCold = isFahrenheit ? 50 : 10;
                        double tCool = isFahrenheit ? 64 : 18;
                        double tWarm = isFahrenheit ? 79 : 26;
                        double tHot  = isFahrenheit ? 86 : 30;
                        if (temp < tCold) return Resource.Drawable.devicetempcoldalert;
                        if (temp < tCool) return Resource.Drawable.devicetemplow;
                        if (temp <= tWarm) return Resource.Drawable.devicetemp;
                        if (temp <= tHot) return Resource.Drawable.devicetemphigh;
                        return Resource.Drawable.devicetemphotalert;
                    }
                    return Resource.Drawable.devicetemp;
                }

                // Battery
                case "Battery":
                {
                    string bStr = cleanValue.Replace("%", "").Trim();
                    if (int.TryParse(bStr, out int level))
                    {
                        level = Math.Max(0, Math.Min(100, level));
                        return level switch
                        {
                            <= 5 => Resource.Drawable.FABBattery0,
                            <= 15 => Resource.Drawable.FABBattery10,
                            <= 25 => Resource.Drawable.FABBattery20,
                            <= 35 => Resource.Drawable.FABBattery30,
                            <= 45 => Resource.Drawable.FABBattery40,
                            <= 55 => Resource.Drawable.FABBattery50,
                            <= 65 => Resource.Drawable.FABBattery60,
                            <= 75 => Resource.Drawable.FABBattery70,
                            <= 85 => Resource.Drawable.FABBattery80,
                            <= 95 => Resource.Drawable.FABBattery90,
                            _ => Resource.Drawable.FABBattery100
                        };
                    }
                    return Resource.Drawable.FABBattery100;
                }

                // Door / Window / Opening
                case "Door":
                case "Window":
                case "Opening":
                case "DoorWindow":
                    return IsTrueState(cleanValue, "open", "offen")
                        ? Resource.Drawable.devicewindowopen
                        : Resource.Drawable.devicewindowclosed;

                // Flood
                case "Flood":
                    return IsTrueState(cleanValue, "alarm", "wet", "nass")
                        ? Resource.Drawable.devicewateralert
                        : Resource.Drawable.devicewaternone;

                // Smoke
                case "Smoke":
                    return IsTrueState(cleanValue, "alarm", "smoke", "rauch")
                        ? Resource.Drawable.devicesmokedetectalert
                        : Resource.Drawable.devicesmokedetect;

                // Tampering
                case "Tampering":
                    return IsTrueState(cleanValue, "alarm")
                        ? Resource.Drawable.devicetamperalert
                        : Resource.Drawable.devicethief;
                case "Problem":
                    return IsTrueState(cleanValue)
                        ? Resource.Drawable.devicetamperalert
                        : Resource.Drawable.devicetamper;

                // Motion
                case "Motion":
                    return IsMotionState(cleanValue)
                        ? Resource.Drawable.devicemotionon
                        : Resource.Drawable.devicemotionoff;

                // Presence
                case "Presence":
                    return IsMotionState(cleanValue)
                        ? Resource.Drawable.devicemotionon
                        : Resource.Drawable.devicemotionoff;

                // Connectivity
                case "Connectivity":
                    return IsTrueState(cleanValue, "on", "online")
                        ? Resource.Drawable.FABWifi
                        : Resource.Drawable.FABWifi0;

                // Switch / Relay / Plug / InputDigital
                case "Input":
                case "InputDigital":
                    return IsTrueState(cleanValue, "on", "ein")
                        ? Resource.Drawable.deviceswitchon
                        : Resource.Drawable.deviceswitchoff;

                default:
                    // Switch-type catch-all
                    if (sensorType.StartsWith("Input", StringComparison.OrdinalIgnoreCase) ||
                        sensorType.StartsWith("Switch", StringComparison.OrdinalIgnoreCase) ||
                        sensorType.StartsWith("Relay", StringComparison.OrdinalIgnoreCase) ||
                        sensorType.StartsWith("Plug", StringComparison.OrdinalIgnoreCase))
                    {
                        return IsTrueState(cleanValue, "on", "ein")
                            ? Resource.Drawable.deviceswitchon
                            : Resource.Drawable.deviceswitchoff;
                    }

                    // No dynamic mapping - return static icon
                    return GetSensorIconResource(sensorType);
            }
        }

        /// <summary>Checks if a sensor value represents a "true / on / alert" state.</summary>
        private static bool IsTrueState(string cleanValue, params string[] extraTrueWords)
        {
            if (cleanValue is "1" || cleanValue.Equals("true", StringComparison.OrdinalIgnoreCase))
                return true;
            foreach (var w in extraTrueWords)
                if (cleanValue.Equals(w, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>Checks if a sensor value represents motion (numeric >0 or truthy string).</summary>
        private static bool IsMotionState(string cleanValue)
        {
            if (double.TryParse(cleanValue, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out double num))
                return num > 0;
            string quiet = Android.App.Application.Context.GetString(Resource.String.Quiet);
            return !cleanValue.Equals("false", StringComparison.OrdinalIgnoreCase)
                && !cleanValue.Equals("off", StringComparison.OrdinalIgnoreCase)
                && !cleanValue.Equals("aus", StringComparison.OrdinalIgnoreCase)
                && !cleanValue.Equals("clear", StringComparison.OrdinalIgnoreCase)
                && !cleanValue.Equals("ruhe", StringComparison.OrdinalIgnoreCase)
                && !cleanValue.Equals("ruhig", StringComparison.OrdinalIgnoreCase)
                && !cleanValue.Equals("quiet", StringComparison.OrdinalIgnoreCase)
                && !cleanValue.Equals(quiet, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(cleanValue);
        }

        /// <summary>TRV with center temperature button: selected main sensor, otherwise current temperature.</summary>
        private static SensorItem? GetTrvMainSensor(DeviceItem device) =>
            device.Sensors?.FirstOrDefault(s => s != null && s.IsDefaultSensor)
            ?? device.Sensors?.FirstOrDefault(s => s != null && s.Type == SensorTypes.Temperature);

        /// <summary>Main sensor value as displayed on the tile.</summary>
        private static string GetMainValueWithLastEvent(DeviceItem device) => device.DisplaySensorValue;

        /// <summary>Shows the time since the last state change in row 5 below the main value (value moves up).</summary>
        private static void ApplySinceLine(TextView view, DeviceItem device, string? stateText = null)
        {
            string state = stateText ?? device.SensorValue;
            string? since = null;
            if (!string.IsNullOrEmpty(state) && view.Visibility == ViewStates.Visible)
            {
                var ctx = Android.App.Application.Context;
                if (device.IsStateUnknown || state == ctx.GetString(Resource.String.SensorStateUnknown))
                    since = ctx.GetString(Resource.String.WaitingForReport);
                else
                    since = SensorTypes.SinceText(device.MainValueChanged)
                        ?? (SensorTypes.SinceText(device.LastReport) is { } report ? ctx.GetString(Resource.String.LastReportSince, report) : null);
            }
            if (view.Parent is not View parent || parent.FindViewById<TextView>(Resource.Id.textViewDeviceSince) is not { } sinceView) return;

            if (since != null)
            {
                if (sinceView.Text != since) sinceView.Text = since;
                sinceView.Alpha = view.Alpha;
                if (AppLayout.AppStyle is not null) sinceView.SetTextColor(AppLayout.AppStyle.ColorAccent);
            }
            sinceView.Visibility = since != null ? ViewStates.Visible : ViewStates.Gone;

            if (view.LayoutParameters is ConstraintLayout.LayoutParams lp)
            {
                int bottomToTop = since != null ? Resource.Id.guideSince : ConstraintLayout.LayoutParams.Unset;
                int bottomToBottom = since != null ? ConstraintLayout.LayoutParams.Unset : Resource.Id.guideBtnBottom;
                if (lp.BottomToTop != bottomToTop || lp.BottomToBottom != bottomToBottom)
                {
                    lp.BottomToTop = bottomToTop;
                    lp.BottomToBottom = bottomToBottom;
                    view.LayoutParameters = lp;
                }
            }
        }

        /// <summary>Active smoke/CO/water alarm of any sensor of the device; always takes precedence over the main value.</summary>
        private static string? GetActiveAlarmValue(DeviceItem device) =>
            device.Sensors?.FirstOrDefault(s => s != null && s.Type is SensorTypes.Smoke or SensorTypes.Flood && SensorTypes.IsActiveState(s.Value))?.FullValue;

        /// <summary>Position of covers/valves as main value (all sources), unless the user selected a main sensor.</summary>
        private static string? GetPositionMainValue(DeviceItem device)
        {
            if (device.IsStateUnknown || device.Sensors?.Any(s => s != null && s.IsDefaultSensor) == true) return null;
            if (SourceMetadataKeys.IsGateCover(device))
                return Android.App.Application.Context.GetString(device.On ? Resource.String.Open : Resource.String.Closed);
            int? position = device.Type == DeviceType.Cover ? device.CoverPosition
                : DataPoolDevices.GetDeviceFunction(device) == DeviceFunction.Valve && DataPoolDevices.SupportsValvePosition(device) ? DataPoolDevices.GetValvePosition(device) : null;
            return position is int p ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Clamp(p, 0, 100)} %") : null;
        }

        /// <summary>Camera main value: only an active state (e.g. motion) or a warning; the idle state keeps the image free.</summary>
        private static string? GetCameraMainValue(DeviceItem device)
        {
            if (GetActiveAlarmValue(device) is { } alarm) return alarm;
            if (GetSensorToExcludeFromBadges(device) is not { } sensor) return null;
            bool active = device.IsOnline && SensorTypes.IsBinary(sensor.Type) && SensorTypes.IsActiveState(sensor.Value);
            return active || sensor.IsWarningActive || sensor.IsToCheckActive ? sensor.DisplayValue : null;
        }

        private static SensorItem? GetSelectedMainSensor(DeviceItem device) =>
            device.Type == DeviceType.TRV ? null : SensorTypes.ResolveMainSensor(device.Sensors, device.Type, allowFallback: false);

        /// <summary>
        /// Gets the sensor that should be excluded from badges (shown as main value)
        /// Returns the sensor with IsDefaultSensor=true, or falls back to primary sensor type for device
        /// Note: TRV is excluded because it shows TargetTemperature in the value field, not current temperature
        /// </summary>
        private static SensorItem? GetSensorToExcludeFromBadges(DeviceItem device)
        {
            if (device.Sensors == null || device.Sensors.Count == 0)
                return null;
            
            // TRV: Don't exclude any sensor - the value field shows TargetTemperature,
            // so current temperature should be shown as a badge
            if (device.Type == DeviceType.TRV)
                return UsesCenterTemperatureButton(device) ? GetTrvMainSensor(device) : null;

            // Lights: only an explicitly selected main sensor, no type-based fallback
            if (device.IsLight)
                return device.Sensors.FirstOrDefault(s => s != null && s.IsDefaultSensor);
            
            // First priority: User-selected default sensor
            var defaultSensor = device.Sensors.FirstOrDefault(s => s != null && s.IsDefaultSensor);
            if (defaultSensor != null)
            {
                // Battery12V/24V: Don't exclude when badge is enabled -
                // main tile shows percentage, badge shows voltage
                bool isBatteryWithBadge = defaultSensor.ShowOnDeviceTile &&
                    defaultSensor.AnalogType is AnalogInputType.Battery12V or AnalogInputType.Battery24V;
                return isBatteryWithBadge ? null : defaultSensor;
            }
            
            // Fallback: Primary sensor type based on device type
            return SensorTypes.ResolveMainSensor(device.Sensors, device.Type, allowFallback: false);
        }

        private static bool OpensColorPickerFromIcon(DeviceItem device) =>
            !device.HideBrightnessSlider
            && device.Type is DeviceType.LightCT or DeviceType.LightRGB or DeviceType.LightRGBW or DeviceType.LightRGBCT;

        private static bool OpensVolumeFromIcon(DeviceItem device) =>
            (DataPoolDevices.GetDeviceFunction(device) == DeviceFunction.MediaPlayer
                && DataPoolDevices.GetDeviceVolume(device.ID) is not null)
            || OpensControlFromIcon(device);

        /// <summary>Generic devices without fixed layout: the icon opens the level control if the device has one.</summary>
        private static bool OpensControlFromIcon(DeviceItem device) =>
            DataPoolDevices.GetDeviceFunction(device) == DeviceFunction.Generic && !device.SupportsBrightness
            && device.Type != DeviceType.Cover && DataPoolDevices.GetDeviceLevel(device.ID) is not null;

        private void OnClick(int position)
        {
            if (GetDevice(position) is not { } device) return;
            if (!_forceNative && RunFunctionTile(position, null)) return;
            if (ShowSlotPopup(position, device, DeviceFunctionSlot.Icon, (_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.SymbolButton)) return;
            if (!_forceNative && DataPoolDevices.GetSlotFunction(device, DeviceFunctionSlot.Icon) is { } iconFn && (iconFn.Builtin is null || GetActionPlace(device, iconFn.Builtin) != BuiltinIcon))
            {
                if (!device.IsOnline) return;
                var iconHolder = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position);
                RunSlotFunction(position, device, iconFn, (iconHolder as DeviceViewHolder)?.SymbolButton ?? iconHolder?.ItemView);
                return;
            }
            if (!_forceNative && IsBuiltinMoved(device, BuiltinIcon)) return;
            if (OpensVolumeFromIcon(device))
            {
                if (!device.IsOnline || (DataPoolDevices.GetDeviceVolume(device.ID) is null && !OpensControlFromIcon(device))) return;
                var holder = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position);
                View? anchor = (holder as DeviceViewHolder)?.SymbolButton ?? holder?.ItemView;
                if (anchor?.Context is { } ctx)
                    DeviceControlPopup.Show(ctx, anchor, device.ID);
                return;
            }
            if (!device.IsOnline || !OpensColorPickerFromIcon(device)) return;

            // Tapping the bulb on a CT light opens the white tone picker
            if (device.Type == DeviceType.LightCT)
            {
                if (Platform.CurrentActivity is { } pickerContext)
                    DeviceColorPicker.Show(pickerContext, device.ID);
                return;
            }

            ItemClick?.Invoke(this, device);
            
            if (device.On)
            {
                bool changeToUsageSort = false;
                if (_album.SortOrder == 1)
                {
                    _album.CallsIncrement(device.ID, checkInfluence: true, ref changeToUsageSort);
                    if (changeToUsageSort) _album.SortData();
                }
                else
                {
                    _album.CallsIncrement(device.ID, checkInfluence: false, ref changeToUsageSort);
                }
            }
        }

        private void OnSelectedChange(int position, bool isSelected)
        {
            if (GetDevice(position) is { } device)
            {
                _album.SetSelected(device.ID, isSelected, raiseEvent: false);
                
                // Post the update to avoid "RecyclerView is computing layout" exception
                _dataManager.RecyclerView.Post(() =>
                {
                    try
                    {
                        NotifyItemChanged(position, "selection");
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
                
                if (device.Group != DeviceGroup.None || !string.IsNullOrEmpty(device.CustomGroupName))
                    UpdateGroupHeaderSelection(device.Group, device.CustomGroupName);
                RefreshCategoryHeader(device);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void UpdateGroupHeaderSelection(DeviceGroup group, string? customGroupName = null)
        {
            var groupItemObj = _displayItems.FirstOrDefault(x => x is GroupItem g &&
                (!string.IsNullOrEmpty(customGroupName)
                    ? g.CustomGroupName == customGroupName
                    : g.Group == group && string.IsNullOrEmpty(g.CustomGroupName)));
            if (groupItemObj is GroupItem groupItem)
            {
                var devicesInGroup = _album.GetItems().Where(x =>
                    !string.IsNullOrEmpty(customGroupName)
                        ? x.CustomGroupName == customGroupName
                        : x.Group == group && string.IsNullOrEmpty(x.CustomGroupName)).ToList();
                bool anySelected = devicesInGroup.Any(x => x.IsSelected && IsSelectableDevice(x));
                if (groupItem.IsSelected != anySelected)
                {
                    groupItem.IsSelected = anySelected;
                    int index = _displayItems.IndexOf(groupItem);
                    if (index >= 0)
                    {
                        _dataManager.RecyclerView.Post(() =>
                        {
                            try { NotifyItemChanged(index, "selection"); }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        });
                    }
                }
            }
        }

        private async Task ConfirmDeleteMissingDevice(DeviceItem device)
        {
            try
            {
                var context = _dataManager.RecyclerView.Context;
                if (context is null) return;
                string deleteLabel = context.GetString(Resource.String.Delete);
                string cancelLabel = context.GetString(Resource.String.Cancel);
                string message = context.GetString(Resource.String.DeviceMissingAtSourceConfirm, device.Label);
                var result = await new Dialogs(context).QuestionBox(deleteLabel, message, deleteLabel, cancelLabel);
                if (result == deleteLabel)
                    DataPoolDevices.RemoveDevice(device.ID);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task ConfirmPowerChange(DeviceItem device, int position, bool isOn)
        {
            try
            {
                if (await PowerConfirm.ConfirmAsync(_dataManager.RecyclerView.Context, device, isOn))
                {
                    lock (_pendingUpdatesLock)
                    {
                        _pendingManualUpdates.Add(device.ID);
                    }
                    _album.SetPower(device.ID, isOn);
                }
                NotifyItemChanged(position, "power");
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnPowerChange(int position, bool isOn)
        {
            if (GetDevice(position) is { } device)
            {
                if (device.IsMissingAtSource)
                {
                    _ = ConfirmDeleteMissingDevice(device);
                    return;
                }

                if (!_forceNative && RunFunctionTile(position, (_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.PowerButton))
                    return;

                if (ShowSlotPopup(position, device, DeviceFunctionSlot.Main, (_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.PowerButton))
                {
                    NotifyItemChanged(position);
                    return;
                }

                if (!_forceNative && DataPoolDevices.GetSlotFunction(device, DeviceFunctionSlot.Main) is { } mainFn
                    && RunSlotFunction(position, device, mainFn, (_dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder)?.PowerButton, BuiltinPower))
                {
                    NotifyItemChanged(position);
                    return;
                }

                if (DataPoolDevices.IsCamera(device))
                {
                    if (_dataManager.RecyclerView.Context is { } camCtx)
                        CameraLiveDialog.Show(camCtx, device);
                    NotifyItemChanged(position);
                    return;
                }

                if (DataPoolDevices.GetDeviceFunction(device) == DeviceFunction.AlarmPanel)
                {
                    DeviceActionPopup.RunAlarmAction(_dataManager.RecyclerView.Context!, device.ID,
                        device.On ? DeviceAction.AlarmDisarm : DataPoolDevices.GetAlarmLastArmAction(device.ID));
                    NotifyItemChanged(position);
                    return;
                }

                if (isOn && !DataPoolDevices.CanTurnOn(device))
                {
                    var offVh = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder;
                    offVh?.PowerButton.PerformHapticFeedback(FeedbackConstants.Reject);
                    if (offVh?.PowerButton.Context is { } offCtx)
                        Toast.MakeText(offCtx, Resource.String.DeviceCannotTurnOn, ToastLength.Short)?.Show();
                    NotifyItemChanged(position);
                    return;
                }

                if (device.ConfirmSwitching)
                {
                    _ = ConfirmPowerChange(device, position, isOn);
                    return;
                }

                // One-shot actions (scene/script/push button): keep the button pressed briefly as feedback
                if (DataPoolDevices.GetDeviceFunction(device) is DeviceFunction.Scene or DeviceFunction.Script or DeviceFunction.PushButton)
                {
                    var triggerVh = _dataManager.RecyclerView.FindViewHolderForAdapterPosition(position) as DeviceViewHolder;
                    PressFeedback(triggerVh?.PowerButton);
                    if (triggerVh is not null) TileAnimator.Trigger(triggerVh);
                }

                // Mark as manually updated to suppress event-based update
                lock (_pendingUpdatesLock)
                {
                    _pendingManualUpdates.Add(device.ID);
                }

                _album.SetPower(device.ID, isOn);

                // Post the update to avoid
                _dataManager.RecyclerView.Post(() =>
                {
                    try
                    {
                        NotifyItemChanged(position, "power");
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }

        private void OnFavoriteClick(ImageButton favoriteButton, int position)
        {
            if (GetDevice(position) is not { } device) return;
            
            // Mark as manually updated to suppress event-based update
            lock (_pendingUpdatesLock)
            {
                _pendingManualUpdates.Add(device.ID);
            }

            _album.SetFavorite(device.ID, !device.Favorite);
            // Update button immediately - no need to wait for event callback
            favoriteButton.SetImageResource(device.Favorite ? Resource.Drawable.FavoriteOn : Resource.Drawable.FavoriteOff);
            PlayClickAnimation(favoriteButton);
        }

        private void OnLabelClick(int position)
        {
            if (_isSettingsDialogOpen) return;
            if (GetDevice(position) is not { } device) return;
            if (IsCameraTile(device) && device.IsOnline && _dataManager.RecyclerView.Context is { } camCtx)
            {
                CameraLiveDialog.Show(camCtx, device, () => OpenDeviceSettings(device));
                return;
            }
            OpenDeviceSettings(device);
        }

        private void OpenDeviceSettings(DeviceItem device)
        {
            if (_isSettingsDialogOpen) return;
            try
            {
                var context = Platform.CurrentActivity;
                if (context is not null)
                {
                    _isSettingsDialogOpen = true;
                    var dialog = new Launcher21.Settings.DeviceSettingsDialog(context, device);
                    dialog.Closed += (s, e) =>
                    {
                        _isSettingsDialogOpen = false;
                        _album.SortData();
                        _dataManager.RecyclerView.Post(() => UpdateView());
                    };
                    dialog.DeviceDeleted += (s, deviceId) =>
                    {
                        _isSettingsDialogOpen = false;
                    };
                    dialog.ShowDialog();
                }
            }
            catch (Exception)
            {
                _isSettingsDialogOpen = false;
            }
        }

        private static void PlayClickAnimation(ImageButton button)
        {
            try
            {
                var animation = AnimationUtils.LoadAnimation(Android.App.Application.Context, Resource.Animation.bounce);
                if (animation is not null)
                {
                    button.Animation?.Reset();
                    button.StartAnimation(animation);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public string GetDeviceIP(int position) => GetDevice(position)?.NetworkAddress ?? string.Empty;
        public DeviceItem? GetDevice(int position) 
        {
            if (position >= 0 && position < _displayItems.Count && _displayItems[position] is DeviceItem device) return device;
            return null;
        }
        public List<DeviceItem> GetDevices(bool onlyFavs = false) => _album.GetItems(onlyFavs);
        public DeviceItem? GetDeviceByID(string deviceID) => _album.GetItems().Find(x => x.ID == deviceID);

        /// <summary>
        /// Controller actions always operate on the devices of the current page only.
        /// </summary>
        private static bool IsPageFiltered => true;

        /// <summary>
        /// Devices belonging to the current page: visible cards plus members of collapsed group headers.
        /// </summary>
        public List<DeviceItem> GetPageDevices() => GetPageDevices(GetFavoritesMode());

        private List<DeviceItem> GetPageDevices(bool onlyFavorites)
        {
            var devices = GetVisibleDevices();
            var allItems = _album.GetItems();
            foreach (var group in _displayItems.OfType<GroupItem>().Where(g => !g.Expanded))
            {
                devices.AddRange(allItems.Where(x => GroupMatches(group, x)));
            }
            devices = devices.DistinctBy(x => x.ID).ToList();
            if (onlyFavorites && devices.Exists(x => x.Favorite))
                devices = devices.Where(x => x.Favorite).ToList();
            return devices;
        }

        public List<DeviceItem> GetVisibleDevices()
        {
            var devices = new List<DeviceItem>();
            foreach (var item in _displayItems)
            {
                if (item is DeviceItem device)
                {
                    devices.Add(device);
                }
            }
            return devices;
        }

        public void OnLongClick(int position)
        {
            _isDragging = true;
            _dragStartOrder = GetDisplayOrder();
        }

        public void OnItemDismiss(int position)
        {
            if (GetDevice(position) is { } device) _album.HideItem(_album.GetItems().IndexOf(device));
        }
        
        private bool _isDragging;
        private bool _updatePendingAfterDrag;
        private bool _loadFinishedDuringDrag;
        private List<string> _dragStartOrder = [];

        private List<string> GetDisplayOrder() =>
            [.. _displayItems.Select(x => x switch { DeviceItem d => d.ID, GroupItem g => g.ID, _ => string.Empty })];

        /// <summary>True if the devices are shown below group headers a device can be assigned to by dropping it.</summary>
        private bool ShowsDeviceGroups => !IsRoomList && _displayItems.Exists(x => x is GroupItem);

        // Matches GroupItem.ID; empty for devices without a header
        private string GetSectionKey(DeviceItem device)
        {
            if (!_displayItems.Exists(x => x is GroupItem)) return string.Empty;
            if (IsRoomList) return (device.Category ?? string.Empty).ToLowerInvariant();
            if (!string.IsNullOrEmpty(device.CustomGroupName)) return $"CustomGroup_{device.CustomGroupName}";
            return device.Group == DeviceGroup.None ? string.Empty : $"Group_{device.Group}";
        }

        public bool CanMove(int fromPosition, int toPosition)
        {
            if ((uint)fromPosition >= (uint)_displayItems.Count || (uint)toPosition >= (uint)_displayItems.Count) return false;
            return (_displayItems[fromPosition], _displayItems[toPosition]) switch
            {
                (GroupItem from, GroupItem to) => string.IsNullOrEmpty(from.Category) && string.IsNullOrEmpty(to.Category),
                (DeviceItem from, DeviceItem to) => GetSectionKey(from) == GetSectionKey(to),
                _ => false
            };
        }

        // Only the displayed order changes during the drag; OnDragFinished transfers it to the album
        public void OnItemMove(int fromPosition, int toPosition)
        {
            if (!CanMove(fromPosition, toPosition)) return;

            // Remove/insert semantics to match NotifyItemMoved (a swap breaks non-adjacent moves)
            var item = _displayItems[fromPosition];
            _displayItems.RemoveAt(fromPosition);
            _displayItems.Insert(toPosition, item);
            NotifyItemMoved(fromPosition, toPosition);
        }

        public void OnItemMoved(int fromPosition, int toPosition) { }

        private sealed record TileDrop(DeviceItem Device, DeviceGroup Group, string? CustomGroupName, DeviceItem? TargetDevice, bool InsertAfter, bool GroupChanged);

        private static View? FindTileAt(RecyclerView recyclerView, float x, float y)
        {
            for (int i = 0; i < recyclerView.ChildCount; i++)
            {
                var child = recyclerView.GetChildAt(i);
                if (child is null) continue;
                var margins = child.LayoutParameters as ViewGroup.MarginLayoutParams;
                if (x >= child.Left - (margins?.LeftMargin ?? 0) && x < child.Right + (margins?.RightMargin ?? 0)
                    && y >= child.Top - (margins?.TopMargin ?? 0) && y < child.Bottom + (margins?.BottomMargin ?? 0))
                    return child;
            }
            return null;
        }

        /// <summary>
        /// Resolves a drop that sorting alone cannot handle: onto a tile or header of another group, or onto a free
        /// grid cell (behind the nearest device to the left in the same row). Only the final position counts.
        /// </summary>
        private TileDrop? FindDrop(RecyclerView recyclerView, RecyclerView.ViewHolder draggedHolder, float x, float y)
        {
            int dragPos = draggedHolder.BindingAdapterPosition;
            if ((uint)dragPos >= (uint)_displayItems.Count || _displayItems[dragPos] is not DeviceItem dragged) return null;

            bool canChangeGroup = ShowsDeviceGroups;
            string section = GetSectionKey(dragged);

            if (FindTileAt(recyclerView, x, y) is { } under)
            {
                int pos = recyclerView.GetChildAdapterPosition(under);
                if (!canChangeGroup || pos == dragPos || (uint)pos >= (uint)_displayItems.Count) return null;
                return _displayItems[pos] switch
                {
                    GroupItem header when header.ID != section => new TileDrop(dragged, header.Group, header.CustomGroupName, null, true, true),
                    DeviceItem target when GetSectionKey(target) != section => new TileDrop(dragged, target.Group, target.CustomGroupName, target, false, true),
                    _ => null
                };
            }

            int bestPos = -1;
            int bestRight = int.MinValue;
            for (int i = 0; i < recyclerView.ChildCount; i++)
            {
                var child = recyclerView.GetChildAt(i);
                if (child is null || child == draggedHolder.ItemView || child.Right <= bestRight) continue;
                if (y < child.Top || y > child.Bottom || x < child.Right) continue;

                int pos = recyclerView.GetChildAdapterPosition(child);
                if ((uint)pos >= (uint)_displayItems.Count || _displayItems[pos] is not DeviceItem) continue;
                bestRight = child.Right;
                bestPos = pos;
            }

            if (bestPos < 0 || _displayItems[bestPos] is not DeviceItem best) return null;
            bool groupChanged = GetSectionKey(best) != section;
            if (groupChanged ? !canChangeGroup : bestPos == dragPos - 1) return null;
            return new TileDrop(dragged, best.Group, best.CustomGroupName, best, true, groupChanged);
        }

        public void OnDragFinished(RecyclerView recyclerView, RecyclerView.ViewHolder draggedHolder, float x, float y)
        {
            if (!_isDragging) return;
            _isDragging = false;

            try
            {
                var drop = FindDrop(recyclerView, draggedHolder, x, y);
                bool orderChanged = !GetDisplayOrder().SequenceEqual(_dragStartOrder);

                if (orderChanged || drop is not null)
                {
                    _album.ApplyTileOrder(GetSectionKey, [.. _displayItems.OfType<DeviceItem>().Select(d => d.ID)],
                        ShowsDeviceGroups ? [.. _displayItems.OfType<GroupItem>().Select(g => g.ID)] : null);
                    // The tiles of an expanded group follow their header only after a rebuild
                    _updatePendingAfterDrag |= drop is not null || draggedHolder is DeviceGroupViewHolder;
                }
                if (drop is not null) ApplyDrop(drop, draggedHolder.ItemView);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            bool updatePending = _updatePendingAfterDrag;
            bool loadFinished = _loadFinishedDuringDrag;
            _updatePendingAfterDrag = false;
            _loadFinishedDuringDrag = false;
            if (updatePending) recyclerView.Post(UpdateView);
            if (loadFinished) OnDataLoadFinished(this, true);
        }

        private void ApplyDrop(TileDrop drop, View droppedView)
        {
            // Hide the tile so it does not animate back to its old position before the rebuild
            droppedView.Animate()?.Cancel();
            droppedView.Alpha = 0f;
            droppedView.PostDelayed(() =>
            {
                droppedView.Alpha = 0f;
                droppedView.Animate()?.Alpha(1f)?.SetDuration(200)?.Start();
            }, 150);

            string id = drop.Device.ID;
            if (drop.GroupChanged)
            {
                // The displayed object may have been replaced by a reload during the drag
                foreach (var device in new[] { drop.Device, _album.GetItems().Find(d => d.ID == id), DataPoolDevices.GetDevice(id) })
                {
                    if (device is null) continue;
                    device.Group = drop.Group;
                    device.CustomGroupName = drop.CustomGroupName;
                }
                if (id.Contains('_'))
                    DataPoolDevices.SetVirtualSensorGroup(id, drop.Group, drop.CustomGroupName);
            }

            var albumItems = _album.GetItems();
            int fromIdx = albumItems.FindIndex(d => d.ID == id);
            int toIdx = drop.TargetDevice is not null
                ? albumItems.FindIndex(d => d.ID == drop.TargetDevice.ID)
                : albumItems.FindLastIndex(d => d.ID != id && d.Group == drop.Group && d.CustomGroupName == drop.CustomGroupName);
            if (fromIdx >= 0 && toIdx >= 0)
            {
                if (drop.InsertAfter && fromIdx > toIdx) toIdx++;
                _album.MoveItem(fromIdx, toIdx);
            }

            if (!drop.GroupChanged) return;
            if (drop.Group != DeviceGroup.None || !string.IsNullOrEmpty(drop.CustomGroupName))
                _settings.Put(GetGroupExpandedKey(drop.Group, drop.CustomGroupName), true);

            _ = DataPoolDevices.ForceSave();
            DataPoolDevices.NotifyItemsBulkUpdated();
        }

        public int GetSortOrder() => _album.SortOrder;
        public void SetSortOrder(int sortOrder) => _album.SetSortOrder(sortOrder);
        public bool GetFavoritesMode() => _album.FavoritesMode;
        public void SetFavoritesMode(bool favoritesMode) => _album.SetFavoritesMode(favoritesMode);
        public bool GetSelected(string deviceID) => _album.GetSelected(deviceID);
        public void SetSelected(string deviceID, bool isSelected, bool raiseEvent = false) => _album.SetSelected(deviceID, isSelected, raiseEvent);
        
        // Same criterion as BindDeviceStatus: online, and not a pure sensor/climate device (TRVs are selectable)
        private static bool IsSelectableDevice(DeviceItem d)
        {
            return d.IsOnline && DataPoolDevices.IsControllerSelectable(d);
        }

        // ? FIX: SetSelectedAll should only affect visible devices when GroupFilter is active
        public void SetSelectedAll(bool isSelected, bool onlyFavorites = false)
        {
            // ? FIX: Always use targeted NotifyItemChanged with payload to avoid full card rebind
            List<DeviceItem> devicesToSelect = GetPageDevices(onlyFavorites);

            // ? FIX: Filter out sensor devices
            // TRVs are selectable (they show checkbox), so keep them
            devicesToSelect = devicesToSelect
                .Where(d => !isSelected || IsSelectableDevice(d))
                .ToList();
            
            // Track positions that need UI update
            var positionsToUpdate = new List<int>();
            var affectedGroupKeys = new HashSet<(DeviceGroup, string)>();

            foreach (var device in devicesToSelect)
            {
                // Only update if state actually changes
                if (device.IsSelected != isSelected)
                {
                    device.IsSelected = isSelected;

                    // Track affected groups (devices in collapsed groups won't be in _displayItems)
                    if (device.Group != DeviceGroup.None || !string.IsNullOrEmpty(device.CustomGroupName))
                    {
                        affectedGroupKeys.Add((device.Group, device.CustomGroupName ?? ""));
                    }

                    // Find the device in _displayItems and track position
                    for (int i = 0; i < _displayItems.Count; i++)
                    {
                        if (_displayItems[i] is DeviceItem displayDevice && displayDevice.ID == device.ID)
                        {
                            positionsToUpdate.Add(i);
                            break;
                        }
                    }
                }
            }

            // Update ALL visible group headers (not only those with changed devices) and collect their positions
            var groupPositionsToUpdate = new List<int>();
            var allAlbumItems = _album.GetItems();
            for (int i = 0; i < _displayItems.Count; i++)
            {
                if (_displayItems[i] is not GroupItem groupItem) continue;

                var devicesInGroup = allAlbumItems.Where(x => GroupMatches(groupItem, x));

                // Only selectable devices count (offline devices and sensors have no checkbox)
                bool anySelected = devicesInGroup.Any(x => x.IsSelected && IsSelectableDevice(x));
                if (groupItem.IsSelected != anySelected)
                {
                    groupItem.IsSelected = anySelected;
                    groupPositionsToUpdate.Add(i);
                }
            }

            // ? FIX: Use payload "selection" for partial update (only checkbox, not full card rebind)
            if (positionsToUpdate.Count > 0 || groupPositionsToUpdate.Count > 0)
            {
                _dataManager.RecyclerView.Post(() =>
                {
                    try
                    {
                        foreach (int pos in positionsToUpdate)
                        {
                            NotifyItemChanged(pos, "selection");
                        }
                        foreach (int pos in groupPositionsToUpdate)
                        {
                            NotifyItemChanged(pos, "selection");
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    // Safety net: rebind visible items to catch edge cases
                    // where RecyclerView didn't process the targeted notifications
                    _dataManager.RecyclerView.Post(() => _dataManager.ForceRebindVisibleItems(refreshLayout: false));
                });
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        
        public bool GetPower(String deviceID) => _album.GetPower(deviceID);
        public void SetPower(String deviceID, bool isOn) => _album.SetPower(deviceID, isOn);
        
        // ? FIX: SwitchPowerForSelected should only affect visible devices when GroupFilter is active
        // ? NEW: Special handling for TRV devices - toggle between default and minimum temperature
        // ? FIX: Use targeted NotifyItemChanged with "power" payload to avoid full card rebind
        //         (same pattern as SetSelectedAll) - prevents brief padding/margin flicker in portrait group mode
        public void SwitchPowerForSelected(bool onlyFavorites = false)
        {
            bool isGroupFiltered = (IsPageFiltered)
                || !string.IsNullOrEmpty(CustomGroupFilterName);

            var visibleDevices = isGroupFiltered
                ? GetPageDevices(onlyFavorites)
                : _album.GetItems();

            // When any filter is active, ignore onlyFavorites
            bool useOnlyFavorites = onlyFavorites && !isGroupFiltered;

            // Auto-select all visible if nothing selected
            if (!visibleDevices.Exists(x => x.IsSelected))
            {
                foreach (var device in visibleDevices)
                {
                    if (!useOnlyFavorites || device.Favorite)
                    {
                        _album.SetSelected(device.ID, true, false);
                    }
                }
            }

            // ? NEW: Check if we have TRV devices selected
            bool hasFavorites = useOnlyFavorites && visibleDevices.Exists(x => x.Favorite);
            var selectedTRVs = visibleDevices
                .Where(x => x.IsSelected && x.Type == DeviceType.TRV && DataPoolDevices.IncludeInGroupPower(x) && (!useOnlyFavorites || !hasFavorites || x.Favorite))
                .ToList();

            if (selectedTRVs.Count > 0)
            {
                // Handle TRVs specially
                HandleTRVPowerToggle(selectedTRVs);
            }

            // Collect non-TRV devices to toggle power
            var devicesToToggle = selectedTRVs.Count > 0
                ? visibleDevices
                    .Where(x => x.IsSelected && x.Type != DeviceType.TRV && DataPoolDevices.IncludeInGroupPower(x) && (!useOnlyFavorites || !hasFavorites || x.Favorite))
                    .ToList()
                : visibleDevices
                    .Where(x => x.IsSelected && DataPoolDevices.IncludeInGroupPower(x) && (!useOnlyFavorites || !hasFavorites || x.Favorite))
                    .ToList();

            if (devicesToToggle.Count == 0) return;

            // Determine target state
            int onCount = devicesToToggle.Count(DataPoolDevices.IsGroupOn);
            int offCount = devicesToToggle.Count - onCount;
            bool targetState = offCount >= onCount;

            // Track positions for targeted notification
            var positionsToUpdate = new List<int>();
            var affectedGroupKeys = new HashSet<(DeviceGroup, string)>();

            foreach (var device in devicesToToggle)
            {
                // Mark as manually updated to suppress OnItemChanged full rebind
                lock (_pendingUpdatesLock)
                {
                    _pendingManualUpdates.Add(device.ID);
                }

                _album.SetPower(device.ID, DataPoolDevices.GroupPowerTarget(device, targetState));

                // Track position in display list
                for (int i = 0; i < _displayItems.Count; i++)
                {
                    if (_displayItems[i] is DeviceItem displayDevice && displayDevice.ID == device.ID)
                    {
                        positionsToUpdate.Add(i);
                        break;
                    }
                }

                // Track affected groups
                RefreshCategoryHeader(device);
                if (device.Group != DeviceGroup.None || !string.IsNullOrEmpty(device.CustomGroupName))
                {
                    affectedGroupKeys.Add((device.Group, device.CustomGroupName ?? ""));
                }
            }

            // Update affected group header power state and collect their positions
            var groupPositionsToUpdate = new List<int>();
            foreach (var (group, customGroupName) in affectedGroupKeys)
            {
                for (int i = 0; i < _displayItems.Count; i++)
                {
                    if (_displayItems[i] is GroupItem groupItem &&
                        (!string.IsNullOrEmpty(customGroupName)
                            ? groupItem.CustomGroupName == customGroupName
                            : groupItem.Group == group && string.IsNullOrEmpty(groupItem.CustomGroupName)))
                    {
                        var devicesInGroup = !string.IsNullOrEmpty(customGroupName)
                            ? _album.GetItems().Where(x => x.CustomGroupName == customGroupName).ToList()
                            : _album.GetItems().Where(x => x.Group == group && string.IsNullOrEmpty(x.CustomGroupName)).ToList();

                        bool anyOn = ScopeToSelection(devicesInGroup).Any(x => x.IsOnline && DataPoolDevices.IncludeInGroupPower(x) && DataPoolDevices.IsGroupOn(x));
                        if (groupItem.IsPowerOn != anyOn)
                        {
                            groupItem.IsPowerOn = anyOn;
                            groupPositionsToUpdate.Add(i);
                        }
                        break;
                    }
                }
            }

            // ? FIX: Use payload "power" for partial update (only power icon + symbol, not full card rebind)
            if (positionsToUpdate.Count > 0 || groupPositionsToUpdate.Count > 0)
            {
                _dataManager.RecyclerView.Post(() =>
                {
                    try
                    {
                        foreach (int pos in positionsToUpdate)
                        {
                            NotifyItemChanged(pos, "power");
                        }
                        foreach (int pos in groupPositionsToUpdate)
                        {
                            NotifyItemChanged(pos, "power");
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                    // Safety net: rebind visible items to catch edge cases
                    // where RecyclerView didn't process the targeted notifications
                    _dataManager.RecyclerView.Post(() => _dataManager.ForceRebindVisibleItems(refreshLayout: false));
                });
            }
        }
        
        /// <summary>
        /// ? NEW: Handle TRV power toggle - toggles between default and minimum temperature
        /// If average target temp &lt; 10°C ? Set to default temperature (comfort mode)
        /// If average target temp &gt;= 10°C ? Set to minimum temperature (eco/off mode)
        /// </summary>
        private void HandleTRVPowerToggle(List<DeviceItem> trvDevices)
        {
            try
            {
                if (trvDevices.Count == 0) return;
                
                // Load temperature settings
                var settings = new SimpleStorage("SettingsDevices");
                int minTemp = settings.Get("TRVMinTemperature", 5);

                // Calculate average target temperature of selected TRVs
                double avgTemp = trvDevices.Average(x => x.TargetTemperature);

                // Determine target temperature based on current state
                // Currently "off" (cold) -> heat up to the room's default temperature, otherwise turn down to minimum
                bool heatUp = avgTemp < 10;

                // Apply temperature to all selected TRVs
                foreach (var trv in trvDevices)
                {
                    float targetTemp = heatUp ? DataPoolDevices.GetGroupDefaultTemperature(trv.CustomGroupName) : minTemp;
                    DataPoolDevices.SetTargetTemperature(trv.ID, targetTemp);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// ? NEW: Set target temperature for all selected TRV devices
        /// Uses same logic as individual DeviceCard SeekBar
        /// </summary>
        public void SetTargetTemperatureForSelected(float temperature, bool onlyFavorites = false)
        {
            try
            {
                var visibleDevices = IsPageFiltered
                    ? GetPageDevices(onlyFavorites)
                    : _album.GetItems();
                
                // ? FIX: When GroupFilter is active, ignore onlyFavorites
                bool useOnlyFavorites = onlyFavorites && !(IsPageFiltered);
                bool hasFavorites = useOnlyFavorites && visibleDevices.Exists(x => x.Favorite);
                
                // Get selected TRVs (or all TRVs if none selected)
                var selectedTRVs = visibleDevices
                    .Where(x => x.IsSelected && DataPoolDevices.IncludeInAllTemperature(x) && (!useOnlyFavorites || !hasFavorites || x.Favorite))
                    .ToList();

                if (selectedTRVs.Count == 0)
                {
                    // Auto-select all TRVs if none selected
                    selectedTRVs = visibleDevices
                        .Where(x => DataPoolDevices.IncludeInAllTemperature(x) && (!useOnlyFavorites || !hasFavorites || x.Favorite))
                        .ToList();
                }
                
                if (selectedTRVs.Count == 0)
                {
                    return;
                }
                
                float clampedTemp = System.Math.Clamp(temperature, 0f, DataPoolDevices.GetTargetTemperatureMax(selectedTRVs));
                
                // Use same method as individual DeviceCard
                foreach (var trv in selectedTRVs)
                {
                    _album.SetTargetTemperature(trv.ID, clampedTemp);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        public int GetBrightness(string deviceID) => _album.GetBrightness(deviceID);
        public void SetBrightness(string deviceID, byte brightness) => _album.SetBrightness(deviceID, brightness);
        
        public int GetBrightnessAverageForSelected(bool onlyFavorites = false)
        {
            if (IsPageFiltered)
            {
                // When GroupFilter is active, ignore onlyFavorites (same pattern as
                // SetSelectedAll, SwitchPowerForSelected, SetBrightnessForSelected, etc.)
                var visibleDevices = GetPageDevices(onlyFavorites);
                var selectedWithBrightness = visibleDevices
                    .Where(x => x.IsSelected && x.IsOnline && x.SupportsBrightness)
                    .ToList();

                if (selectedWithBrightness.Count == 0)
                {
                    var allVisible = visibleDevices.Where(x => x.IsOnline && x.SupportsBrightness).ToList();
                    return allVisible.Count > 0 ? (int)allVisible.Average(x => x.LightBrightness) : 0;
                }
                return (int)selectedWithBrightness.Average(x => x.LightBrightness);
            }
            return _album.GetBrightnessAverageForSelected(onlyFavorites);
        }
        
        // ? FIX: SetBrightnessForSelected should only affect visible devices when GroupFilter is active
        public void SetBrightnessForSelected(byte brightness, bool onlyFavorites = false)
        {
            if (IsPageFiltered)
            {
                // ? FIX: When GroupFilter is active, ignore onlyFavorites - apply to ALL visible devices
                var visibleDevices = GetPageDevices(onlyFavorites);
                
                // Auto-select all visible if nothing selected
                if (!visibleDevices.Exists(x => x.IsSelected))
                {
                    foreach (var device in visibleDevices)
                    {
                        _album.SetSelected(device.ID, true, false);
                        device.IsSelected = true;
                    }
                }
                
                foreach (var device in visibleDevices.Where(d => d.IsSelected))
                {
                    // Turn on device if off
                    if (!device.On && brightness > 0)
                    {
                        device.On = true;
                    }
                    _album.SetBrightness(device.ID, brightness);
                }
            }
            else
            {
                _album.SetBrightnessForSelected(brightness, onlyFavorites);
            }
        }
        
        public ColorRGBW GetColor(string deviceID) => _album.GetColor(deviceID);
        public void SetColor(string deviceID, ColorRGBW newColor) => _album.SetColor(deviceID, newColor);
        
        // ? FIX: SetColorForSelected should only affect visible devices when GroupFilter is active
        public void SetColorForSelected(ColorRGBW newColor, bool onlyFavorites = false)
        {
            if (IsPageFiltered)
            {
                // ? FIX: When GroupFilter is active, ignore onlyFavorites - apply to ALL visible devices
                var visibleDevices = GetPageDevices(onlyFavorites);
                
                // Auto-select all visible if nothing selected
                if (!visibleDevices.Exists(x => x.IsSelected))
                {
                    foreach (var device in visibleDevices)
                    {
                        _album.SetSelected(device.ID, true, false);
                        device.IsSelected = true;
                    }
                }
                
                foreach (var device in visibleDevices.Where(d => d.IsSelected))
                {
                    _album.SetColor(device.ID, newColor);
                }
            }
            else
            {
                _album.SetColorForSelected(newColor, onlyFavorites);
            }
        }
        
        public int GetPreset(string deviceID) => _album.GetPreset(deviceID);
        public void SetPreset(string deviceID, int newPreset) => DataPoolDevices.SetPreset(deviceID, newPreset);
        
        // ? FIX: SetPresetForSelected should only affect visible devices when GroupFilter is active
        public void SetPresetForSelected(int newPreset, bool onlyFavorites)
        {
            if (IsPageFiltered)
            {
                // ? FIX: When GroupFilter is active, ignore onlyFavorites - apply to ALL visible devices
                var visibleDevices = GetPageDevices(onlyFavorites);
                
                // Auto-select all visible if nothing selected
                if (!visibleDevices.Exists(x => x.IsSelected))
                {
                    foreach (var device in visibleDevices)
                    {
                        _album.SetSelected(device.ID, true, false);
                        device.IsSelected = true;
                    }
                }
                
                foreach (var device in visibleDevices.Where(d => d.IsSelected))
                {
                    DataPoolDevices.SetPreset(device.ID, newPreset);
                }
            }
            else
            {
                _album.SetPresetForSelected(newPreset, onlyFavorites);
            }
        }

        /// <summary>
        /// Returns presets grouped by name across all visible selected devices.
        /// Each entry contains the preset name and the list of group labels it appears in.
        /// </summary>
        public async Task<List<(string Name, List<string> GroupLabels, bool IsDynamic)>> GetPresetsForSelectedGrouped(bool? dynamicOnly = null)
        {
            bool isFiltered = (IsPageFiltered);
            var allDevices = isFiltered ? GetPageDevices(GetFavoritesMode()) : _album.GetItems();
            var selectedDevices = allDevices.Where(x => x.IsSelected).ToList();

            // Only use fallback to first device if NOT in filtered mode
            if (selectedDevices.Count == 0)
            {
                if (isFiltered)
                    return new List<(string Name, List<string> GroupLabels, bool IsDynamic)>();
                selectedDevices = allDevices.Take(1).ToList();
            }

            var nameToGroups = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var nameToDynamic = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            // Load preset group (room/zone) names of all devices upfront
            var groupMaps = new Dictionary<string, Dictionary<string, string>>();
            foreach (var device in selectedDevices)
            {
                groupMaps[device.ID] = await DataPoolDevices.GetPresetGroupNamesAsync(device);
            }

            foreach (var device in selectedDevices)
            {
                // Sources with their own preset list are loaded into a separate filter tab
                if (DataPoolDevices.HasOwnPresetList(device)) continue;

                var presets = await _album.GetDevicePresets(device.ID);

                foreach (var preset in presets)
                {
                    if (!DataPoolDevices.IsPresetForDevice(device, preset, dynamicOnly))
                        continue;

                    if (!nameToGroups.ContainsKey(preset.Name))
                        nameToGroups[preset.Name] = new HashSet<string>();
                    nameToDynamic[preset.Name] = (nameToDynamic.TryGetValue(preset.Name, out var wasDyn) && wasDyn) || preset.IsDynamic;

                    if (!string.IsNullOrEmpty(preset.GroupId) &&
                        groupMaps.TryGetValue(device.ID, out var groupMap) &&
                        groupMap.TryGetValue(preset.GroupId, out var roomName))
                    {
                        nameToGroups[preset.Name].Add(roomName);
                    }
                    else
                    {
                        // Fallback: use device's app group
                        string groupLabel = device.GroupDisplayName;
                        bool hasLabel = !string.IsNullOrEmpty(groupLabel) && groupLabel != "None";
                        if (hasLabel)
                            nameToGroups[preset.Name].Add(groupLabel);
                    }
                }
            }

            return nameToGroups
                .OrderBy(kvp => kvp.Key)
                .Select(kvp => (kvp.Key, kvp.Value.ToList(), nameToDynamic.GetValueOrDefault(kvp.Key)))
                .ToList();
        }

        /// <summary>
        /// Applies a preset by name
        /// Each device uses its own matching preset ID for the given name.
        /// </summary>
        public void SetPresetByNameForSelected(string presetName, bool? dynamicOnly = null)
        {
            bool isFiltered = (IsPageFiltered);
            var allDevices = isFiltered ? GetPageDevices(GetFavoritesMode()) : _album.GetItems();
            var selectedDevices = allDevices.Where(x => x.IsSelected).ToList();
            if (selectedDevices.Count == 0)
                selectedDevices = allDevices.ToList();

            var recalledDynamicScenes = new HashSet<string>();
            foreach (var device in selectedDevices)
            {
                var preset = device.Presets.FirstOrDefault(p =>
                    string.Equals(p.Name, presetName, StringComparison.OrdinalIgnoreCase) &&
                    DataPoolDevices.IsPresetForDevice(device, p, dynamicOnly));
                if (preset == null) continue;
                if (preset.IsDynamic && preset.SceneId != null && !recalledDynamicScenes.Add(preset.SceneId))
                    continue;
                DataPoolDevices.SetPreset(device.ID, preset.Id);
            }
        }

        public bool GetIsRGBW(string deviceID) => _album.GetIsRGBW(deviceID);
        
        // ? FIX: GetSelectedIncludesRGBW should only consider visible devices when GroupFilter is active
        public bool GetSelectedIncludesRGBW(bool onlyFavorites = false)
        {
            if (IsPageFiltered)
            {
                return GetPageDevices(onlyFavorites).Any(x => x.IsSelected && _album.GetIsRGBW(x.ID) && (!onlyFavorites || x.Favorite));
            }
            return _album.GetSelectedIncludesRGBW(onlyFavorites);
        }
        
        public int GetWhiteIntensity(string deviceID) => _album.GetWhiteIntensity(deviceID);
        
        // ? FIX: GetWhiteIntensityAverageForSelected should only consider visible devices when GroupFilter is active
        public int GetWhiteIntensityAverageForSelected(bool onlyFavorites = false)
        {
            if (IsPageFiltered)
            {
                var visibleDevices = GetPageDevices(onlyFavorites);
                var selectedRGBW = visibleDevices
                    .Where(x => x.IsSelected && _album.GetIsRGBW(x.ID) && (!onlyFavorites || x.Favorite))
                    .ToList();
                
                if (selectedRGBW.Count == 0) return 0;
                return (int)selectedRGBW.Average(x => x.LightWhiteIntensity);
            }
            return _album.GetWhiteIntensityAverageForSelected(onlyFavorites);
        }
        
        public int GetEffect(string deviceID) => _album.GetEffect(deviceID);
        public void SetEffect(string deviceID, int newEffect) => DataPoolDevices.SetEffect(deviceID, newEffect);
        
        // ? FIX: SetEffectForSelected should only affect visible devices when GroupFilter is active
        public void SetEffectForSelected(int newEffect, bool onlyFavorites)
        {
            if (IsPageFiltered)
            {
                // ? FIX: When GroupFilter is active, ignore onlyFavorites - apply to ALL visible devices
                var visibleDevices = GetPageDevices(onlyFavorites);
                
                // Auto-select all visible if nothing selected
                if (!visibleDevices.Exists(x => x.IsSelected))
                {
                    foreach (var device in visibleDevices)
                    {
                        _album.SetSelected(device.ID, true, false);
                        device.IsSelected = true;
                    }
                }
                
                foreach (var device in visibleDevices.Where(d => d.IsSelected))
                {
                    DataPoolDevices.SetEffect(device.ID, newEffect);
                }
            }
            else
            {
                _album.SetEffectForSelected(newEffect, onlyFavorites);
            }
        }
        
        // ? FIX: GetSelectedIncludesActiveEffect should only consider visible devices when GroupFilter is active
        public bool GetSelectedIncludesActiveEffect(bool onlyFavorites = false)
        {
            if (IsPageFiltered)
            {
                return GetPageDevices(onlyFavorites).Any(x => x.IsSelected && x.HasActiveEffect && (!onlyFavorites || x.Favorite));
            }
            return _album.GetSelectedIncludesActiveEffect(onlyFavorites);
        }
        
        public Task<List<DevicePreset>> GetDevicePresets(string deviceID) => _album.GetDevicePresets(deviceID);
        
        // ? FIX: GetPresetsForSelected should only consider visible devices when GroupFilter or dual-pane filter is active
        public async Task<List<DevicePreset>> GetPresetsForSelected(bool onlyFavorites = false)
        {
            bool isGroupFiltered = IsPageFiltered;

            if (isGroupFiltered)
            {
                var visibleDevices = GetPageDevices(onlyFavorites);
                var selectedDevices = visibleDevices.Where(x => x.IsSelected).ToList();
                if (selectedDevices.Count == 0)
                    selectedDevices = visibleDevices.Take(1).ToList();

                var allPresets = new List<DevicePreset>();
                foreach (var device in selectedDevices)
                {
                    var presets = await _album.GetDevicePresets(device.ID);
                    foreach (var p in presets)
                    {
                        if (!allPresets.Any(existing => existing.Id == p.Id))
                            allPresets.Add(p);
                    }
                }
                return allPresets.OrderBy(p => p.Id).ToList();
            }
            return await _album.GetPresetsForSelected(onlyFavorites);
        }
        
        /// <summary>
        /// Sets target temperature for a specific TRV device
        /// </summary>
        public void SetTargetTemperature(string deviceID, float temperature) => _album.SetTargetTemperature(deviceID, temperature);
        
        /// <summary>
        /// Switches power for a specific device (turns on if off, off if on)
        /// </summary>
        public void SwitchPower(string deviceID, bool powerOn) => _album.SetPower(deviceID, powerOn);

        public void SetColorTemperatureForSelected(int mireds, bool onlyFavorites = false)
        {
            if (IsPageFiltered)
            {
                var visibleCTDevices = GetPageDevices(onlyFavorites).Where(d => d.Type is DeviceType.LightCT or DeviceType.LightRGBCT).ToList();
                if (!visibleCTDevices.Exists(d => d.IsSelected))
                {
                    foreach (var device in visibleCTDevices)
                    {
                        _album.SetSelected(device.ID, true, false);
                        device.IsSelected = true;
                    }
                }
                foreach (var device in visibleCTDevices.Where(d => d.IsSelected))
                {
                    _album.SetColorTemperature(device.ID, mireds);
                }
            }
            else
            {
                _album.SetColorTemperatureForSelected(mireds, onlyFavorites);
            }
        }
    }
}
