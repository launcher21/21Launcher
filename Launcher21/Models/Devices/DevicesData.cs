using Android.Content;
using Android.OS;
using Kevsoft.WLED;
using Launcher21.Helpers;
using Microsoft.Maui.Networking;
using System.Collections.Concurrent;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Tracks which device properties have been changed locally and need to be sent to the device API.
    /// Only the flagged properties will be included in the API request, preventing unintended overrides.
    /// </summary>
    [Flags]
    internal enum DeviceChangeFlags
    {
        None = 0,
        Power = 1 << 0,
        Brightness = 1 << 1,
        Color = 1 << 2,
        Effect = 1 << 3,
        Preset = 1 << 4,
        ColorTemperature = 1 << 5,
        TargetTemperature = 1 << 6,
        CoverPosition = 1 << 7
    }

    public static partial class DataPoolDevices
    {
        public static event EventHandler<DataPoolInitEventArgs>? InitFinished;
        public static event EventHandler<string>? ItemUpdated;
        public static event EventHandler<string>? ItemRemoved;
        public static event EventHandler<string>? ItemAdded;
        public static event EventHandler<string>? ItemCategoryChanged;
        public static event EventHandler? ItemsBulkUpdated;

        /// <summary>
        /// Fired when rooms/groups or their device membership change.
        /// </summary>
        public static event EventHandler? CustomGroupsChanged;

        public static void NotifyCustomGroupsChanged() => CustomGroupsChanged?.Invoke(null, EventArgs.Empty);
        
        /// <summary>
        /// Fired once after a complete polling cycle finishes (all devices polled).
        /// UI components should use this to refresh their display reliably.
        /// </summary>
        public static event EventHandler? PollCycleCompleted;
        
        /// <summary>
        /// Fired when SSID changes or network connectivity changes significantly.
        /// Parameter contains the new SSID (or null if disconnected).
        /// </summary>
        public static event EventHandler<string?>? NetworkChanged;

        private const int UpdateIntervalMinMinutes = 1;
        private const int UpdateIntervalMaxSeconds = 30;  // Increased for battery devices like TRV
        private const int ReconnectionDelayMs = 2000;
        private const int PoolID = 64;

        private const int StatusPollingIntervalSeconds = 5;
        private const int StatusPollingTimeoutMs = 3000;
        private const int CloudPollingTimeoutMs = 15000;
        private const int DiscoveryIntervalSeconds = 30;

        private static readonly SemaphoreSlim _lock = new(1, 1);
        private static List<DeviceItem> _devices = [];
        private static List<DeviceInfo> _devicesInfo = [];

        /// <summary>Re-formats all device main values from their raw values (e.g. after a unit system change).</summary>
        public static void RefreshSensorDisplays()
        {
            lock (_lockObject)
            {
                foreach (var device in _devices)
                    device.RefreshSensorDisplay();
            }
        }

        private static DateTime _updateLastTime = DateTime.MinValue;
        private static DateTime _updateLastTry = DateTime.MinValue;
        private static bool _isInitialized;
#pragma warning disable CS0414
        private static bool _isInitializing;
#pragma warning restore CS0414
        private static bool _isDataChanged;
        private static bool _saveRequired;
        private static Context? _context;
        private static readonly Handler _mainHandler = new(Looper.MainLooper!);
        private static readonly object _lockObject = new();
        private static string? _lastKnownSSID; // ? NEW: Track SSID for network changes
        
        // ? NEW: Track WLAN connection state for graceful handling of disconnections
        private static string? _displayedDevicesSSID; // SSID of devices currently displayed
        private static DateTime _wifiDisconnectedTime = DateTime.MaxValue; // When WLAN connection was lost
        private const int WifiDisconnectGracePeriodHours = 1; // Keep showing devices for 1 hour after disconnect

        private static bool _isDevicesPageVisible;
        private static readonly object _visibilityLock = new();
        private static CancellationTokenSource? _pendingDiscoveryCts;

        private static readonly Dictionary<string, SemaphoreSlim> _deviceLocks = new();
        private static readonly object _deviceLocksLock = new();
        
        // ? NEW: Flag to pause polling when user is interacting with SeekBars
        private static volatile bool _userIsInteracting;
        private static DateTime _userInteractionEndTime = DateTime.MinValue;
        private static DateTime _userInteractionStartTime = DateTime.MinValue;
        private const int PostInteractionPauseMs = 500; // Extra pause after user stops interacting
        private const int MaxInteractionDurationMs = 5000; // Safety: auto-reset after 5 s if Up/Cancel was missed
        
        /// <summary>
        /// Set to true when user starts dragging a SeekBar, false when they release.
        /// Polling will be paused while this is true (and for a short time after).
        /// </summary>
        public static bool UserIsInteracting
        {
            get
            {
                if (_userIsInteracting)
                {
                    // Safety: auto-reset if the Up/Cancel touch event was missed and interaction is stuck
                    if (DateTime.UtcNow > _userInteractionStartTime.AddMilliseconds(MaxInteractionDurationMs))
                    {
                        _userIsInteracting = false;
                        _userInteractionEndTime = DateTime.UtcNow.AddMilliseconds(PostInteractionPauseMs);
                        return false;
                    }
                    return true;
                }
                return DateTime.UtcNow < _userInteractionEndTime;
            }
            set
            {
                if (value)
                {
                    _userInteractionStartTime = DateTime.UtcNow;
                }
                _userIsInteracting = value;
                if (!value)
                {
                    // Add a small delay after interaction ends before resuming polling
                    _userInteractionEndTime = DateTime.UtcNow.AddMilliseconds(PostInteractionPauseMs);
                }
            }
        }

        private static bool GetDisableSsidFilter()
        {
            try
            {
                var settings = new SimpleStorage("UserSettings");
                return settings.Get("DevicesDisableSsidFilter", false);
            }
            catch (Exception)
            {
                return false;
            }
        }


        // ? NEW: Coalescing update mechanism
        private static readonly ConcurrentDictionary<string, bool> _updateRunning = new();
        private static readonly ConcurrentDictionary<string, bool> _updatePending = new();
        private static readonly object _updateLock = new();

        // ? NEW: Tracks which properties changed per device, so only those are sent to the API
        private static readonly ConcurrentDictionary<string, DeviceChangeFlags> _pendingChangeFlags = new();

        /// <summary>
        /// Accumulates change flags for a device. Multiple rapid changes are OR-combined
        /// so that a single coalesced API call sends all changed properties.
        /// </summary>
        internal static void MarkChanged(string deviceId, DeviceChangeFlags flags)
        {
            _pendingChangeFlags.AddOrUpdate(deviceId, flags, (_, existing) => existing | flags);
        }

        /// <summary>
        /// Atomically reads and clears the accumulated change flags for a device.
        /// Returns <see cref="DeviceChangeFlags.None"/> if no flags were recorded.
        /// </summary>
        private static DeviceChangeFlags ConsumeChangeFlags(string deviceId)
        {
            return _pendingChangeFlags.TryRemove(deviceId, out var flags) ? flags : DeviceChangeFlags.None;
        }

        // ? NEW: Pending commands for battery-powered devices (TRV, etc.)
        private static readonly ConcurrentDictionary<string, PendingCommand> _pendingCommands = new();

        // ? NEW: Custom user-defined groups
        private static List<string> _customGroups = [];
        private const string CustomGroupsKey = "DevicesCustomGroups";

        /// <summary>
        /// Gets the list of custom user-defined groups
        /// </summary>
        public static IReadOnlyList<string> CustomGroups => _customGroups.AsReadOnly();

        /// <summary>
        /// Adds a custom group if it doesn't already exist
        /// </summary>
        public static bool AddCustomGroup(string groupName)
        {
            if (string.IsNullOrWhiteSpace(groupName)) return false;
            
            var trimmed = groupName.Trim();
            if (_customGroups.Contains(trimmed, StringComparer.OrdinalIgnoreCase)) return false;
            
            _customGroups.Add(trimmed);
            SaveCustomGroups();
            return true;
        }

        /// <summary>
        /// Removes a custom group
        /// </summary>
        public static bool RemoveCustomGroup(string groupName)
        {
            var removed = _customGroups.RemoveAll(g => g.Equals(groupName, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                SaveCustomGroups();
                if (_groupTemperatureSensors.Remove(groupName))
                    SaveGroupTemperatureSensors();
                if (_groupDefaultTemperatures.Remove(groupName))
                    SaveGroupDefaultTemperatures();
                if (_hiddenCustomGroups.Remove(groupName))
                    SaveHiddenCustomGroups();
                NotifyCustomGroupsChanged();
            }
            return removed;
        }

        /// <summary>
        /// Moves a custom group one position up (-1) or down (+1).
        /// </summary>
        public static bool MoveCustomGroup(string groupName, int direction)
        {
            int index = _customGroups.FindIndex(g => g.Equals(groupName, StringComparison.OrdinalIgnoreCase));
            int target = index + direction;
            if (index < 0 || target < 0 || target >= _customGroups.Count) return false;
            (_customGroups[index], _customGroups[target]) = (_customGroups[target], _customGroups[index]);
            _context?.GetSharedPreferences("DevicesPrefs", FileCreationMode.Private)?.Edit()?.PutBoolean(CustomGroupsManualOrderKey, true)?.Commit();
            SaveCustomGroups();
            NotifyCustomGroupsChanged();
            return true;
        }

        /// <summary>
        /// Renames a custom group and moves all loaded devices to the new name.
        /// </summary>
        public static bool RenameCustomGroup(string oldName, string newName)
        {
            if (string.IsNullOrWhiteSpace(newName)) return false;
            var trimmed = newName.Trim();
            int index = _customGroups.FindIndex(g => g.Equals(oldName, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;
            if (!trimmed.Equals(oldName, StringComparison.OrdinalIgnoreCase)
                && _customGroups.Contains(trimmed, StringComparer.OrdinalIgnoreCase)) return false;

            _customGroups[index] = trimmed;
            SaveCustomGroups();
            if (_groupTemperatureSensors.Remove(oldName, out var tempSensorId))
            {
                _groupTemperatureSensors[trimmed] = tempSensorId;
                SaveGroupTemperatureSensors();
            }
            if (_groupDefaultTemperatures.Remove(oldName, out var defaultTemp))
            {
                _groupDefaultTemperatures[trimmed] = defaultTemp;
                SaveGroupDefaultTemperatures();
            }
            if (_hiddenCustomGroups.Remove(oldName))
            {
                _hiddenCustomGroups.Add(trimmed);
                SaveHiddenCustomGroups();
            }
            lock (_lockObject)
            {
                foreach (var d in _devices.Where(d => string.Equals(d.CustomGroupName, oldName, StringComparison.OrdinalIgnoreCase)))
                    d.CustomGroupName = trimmed;
                foreach (var s in _devices.SelectMany(d => d.Sensors ?? []).Where(s => string.Equals(s.TileGroupName, oldName, StringComparison.OrdinalIgnoreCase)))
                    s.TileGroupName = trimmed;
                _saveRequired = true;
            }
            NotifyCustomGroupsChanged();
            return true;
        }

        /// <summary>
        /// Sets the members of a custom group (loaded devices of the active location).
        /// </summary>
        public static void SetCustomGroupMembers(string groupName, IReadOnlyCollection<string> deviceIds)
        {
            lock (_lockObject)
            {
                foreach (var d in _devices)
                {
                    bool member = deviceIds.Contains(d.ID);
                    bool isMember = string.Equals(d.CustomGroupName, groupName, StringComparison.OrdinalIgnoreCase);
                    if (member && !isMember)
                    {
                        d.CustomGroupName = groupName;
                        d.Group = DeviceGroup.Other;
                    }
                    else if (!member && isMember)
                    {
                        d.CustomGroupName = null;
                        d.Group = DeviceGroup.None;
                    }
                }
                _saveRequired = true;
            }
            NotifyCustomGroupsChanged();
        }
        /// <summary>Persists the custom group assignments.</summary>
        private static void SaveCustomGroups()
        {
            if (_context == null) return;
            try
            {
                var prefs = _context.GetSharedPreferences("DevicesPrefs", FileCreationMode.Private);
                if (!(prefs?.GetBoolean(CustomGroupsManualOrderKey, false) ?? false))
                    _customGroups.Sort((a, b) => System.Globalization.CultureInfo.CurrentCulture.CompareInfo.Compare(a, b,
                        System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.NumericOrdering));
                var editor = prefs?.Edit();
                var json = JsonSerializer.Serialize(_customGroups);
                editor?.PutString(CustomGroupsStorageKey, json);
                editor?.Apply();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static HashSet<string> _hiddenCustomGroups = new(StringComparer.OrdinalIgnoreCase);
        private static string HiddenCustomGroupsStorageKey => $"{CustomGroupsKey}Hidden_{DeviceLocations.ActiveLocationId}";

        public static bool IsCustomGroupHidden(string? groupName) =>
            !string.IsNullOrEmpty(groupName) && _hiddenCustomGroups.Contains(groupName);

        public static void SetCustomGroupHidden(string groupName, bool hidden)
        {
            bool changed = hidden ? _hiddenCustomGroups.Add(groupName) : _hiddenCustomGroups.Remove(groupName);
            if (!changed) return;
            SaveHiddenCustomGroups();
            NotifyCustomGroupsChanged();
        }

        private static void SaveHiddenCustomGroups()
        {
            try
            {
                _context?.GetSharedPreferences("DevicesPrefs", FileCreationMode.Private)?.Edit()?
                    .PutString(HiddenCustomGroupsStorageKey, JsonSerializer.Serialize(_hiddenCustomGroups.ToList()))?.Apply();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static string CustomGroupsStorageKey => $"{CustomGroupsKey}_{DeviceLocations.ActiveLocationId}";
        private static string CustomGroupsManualOrderKey => $"{CustomGroupsKey}Manual_{DeviceLocations.ActiveLocationId}";

        // Optional temperature sensor per group (group name -> device ID), shown in the group header
        private static Dictionary<string, string> _groupTemperatureSensors = new(StringComparer.OrdinalIgnoreCase);
        private const string GroupTemperatureSensorsKey = "DevicesGroupTemperatureSensors";
        private static string GroupTemperatureSensorsStorageKey => $"{GroupTemperatureSensorsKey}_{DeviceLocations.ActiveLocationId}";

        public static string? GetGroupTemperatureSensor(string? groupName) =>
            !string.IsNullOrEmpty(groupName) && _groupTemperatureSensors.TryGetValue(groupName, out var id) ? id : null;

        public static void SetGroupTemperatureSensor(string groupName, string? deviceId)
        {
            if (string.IsNullOrEmpty(deviceId))
                _groupTemperatureSensors.Remove(groupName);
            else
                _groupTemperatureSensors[groupName] = deviceId;
            SaveGroupTemperatureSensors();
        }

        private static Dictionary<string, int> _groupDefaultTemperatures = new(StringComparer.OrdinalIgnoreCase);
        private static string GroupDefaultTemperaturesStorageKey => $"DevicesGroupDefaultTemperatures_{DeviceLocations.ActiveLocationId}";

        /// <summary>Room-specific heating default temperature (°C); null if the global default applies.</summary>
        public static int? GetGroupDefaultTemperatureOverride(string? groupName) =>
            !string.IsNullOrEmpty(groupName) && _groupDefaultTemperatures.TryGetValue(groupName, out var t) ? t : null;

        /// <summary>Heating default temperature (°C) for a room, falling back to the global setting.</summary>
        public static int GetGroupDefaultTemperature(string? groupName) =>
            GetGroupDefaultTemperatureOverride(groupName) ?? new SimpleStorage("SettingsDevices").Get("TRVDefaultTemperature", 21);

        public static void SetGroupDefaultTemperature(string groupName, int? celsius)
        {
            if (celsius is null)
                _groupDefaultTemperatures.Remove(groupName);
            else
                _groupDefaultTemperatures[groupName] = celsius.Value;
            SaveGroupDefaultTemperatures();
        }

        private static void SaveGroupDefaultTemperatures()
        {
            if (_context == null) return;
            try
            {
                _context.GetSharedPreferences("DevicesPrefs", FileCreationMode.Private)?.Edit()?
                    .PutString(GroupDefaultTemperaturesStorageKey, JsonSerializer.Serialize(_groupDefaultTemperatures))?.Apply();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void LoadGroupDefaultTemperatures()
        {
            _groupDefaultTemperatures = new(StringComparer.OrdinalIgnoreCase);
            if (_context == null) return;
            try
            {
                var json = _context.GetSharedPreferences("DevicesPrefs", FileCreationMode.Private)?.GetString(GroupDefaultTemperaturesStorageKey, null);
                if (json is not null && JsonSerializer.Deserialize<Dictionary<string, int>>(json) is { } loaded)
                    _groupDefaultTemperatures = new(loaded, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public static bool IsGroupTemperatureSensor(string deviceId) =>
            _groupTemperatureSensors.Values.Contains(deviceId);

        /// <summary>Device reports a temperature (temperature sensor entry or temperature main value).</summary>
        public static bool HasTemperature(DeviceItem device) => GetTemperatureCelsius(device) is not null;

        /// <summary>
        /// Assigns a newly added device with a room temperature as group temperature sensor,
        /// if its room has none yet. Switches/relays/plugs/lights are excluded (internal device temperature).
        /// </summary>
        private static void TryAutoAssignGroupTemperatureSensor(DeviceItem device)
        {
            if (string.IsNullOrEmpty(device.CustomGroupName)) return;
            if (GetGroupTemperatureSensor(device.CustomGroupName) is not null) return;
            bool roomTemperature = device.Type is DeviceType.TemperatureSensor or DeviceType.HumiditySensor
                    or DeviceType.TRV or DeviceType.Climate
                || (device.Type is DeviceType.GenericSensor or DeviceType.Unknown
                    && device.Sensors?.Any(s => s != null && s.Type == SensorTypes.Temperature) == true);
            if (!roomTemperature) return;
            SetGroupTemperatureSensor(device.CustomGroupName, device.ID);
        }

        private static double? GetTemperatureCelsius(DeviceItem device)
        {
            var sensor = device.Sensors?.FirstOrDefault(s => s.Type == SensorTypes.Temperature && s.NumericValue is not null);
            if (sensor?.NumericValue is { } value)
                return UnitsService.ToCelsius(value, sensor.Unit);
            if (device.SensorRawValue is { } raw && UnitsService.IsTemperatureUnit(device.SensorUnit))
                return UnitsService.ToCelsius(raw, device.SensorUnit);
            return null;
        }

        /// <summary>Formatted temperature of the group's temperature sensor; null if none is set or available.</summary>
        public static string? GetGroupTemperatureText(string? groupName)
        {
            if (GetGroupTemperatureSensor(groupName) is not { } id) return null;
            DeviceItem? device;
            lock (_lockObject)
                device = _devices.Find(d => d.ID == id);
            return GetTemperatureText(device);
        }

        /// <summary>Formatted temperature of a device; null if offline or without temperature.</summary>
        public static string? GetTemperatureText(DeviceItem? device)
        {
            if (device is null || !device.IsOnline) return null;
            return GetTemperatureCelsius(device) is { } celsius
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Round(UnitsService.ToDisplayTemp(celsius), MidpointRounding.AwayFromZero):0} {UnitsService.GetTempUnit()}")
                : null;
        }

        private static void SaveGroupTemperatureSensors()
        {
            if (_context == null) return;
            try
            {
                var prefs = _context.GetSharedPreferences("DevicesPrefs", FileCreationMode.Private);
                var editor = prefs?.Edit();
                editor?.PutString(GroupTemperatureSensorsStorageKey, JsonSerializer.Serialize(_groupTemperatureSensors));
                editor?.Apply();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static void LoadGroupTemperatureSensors()
        {
            _groupTemperatureSensors = new(StringComparer.OrdinalIgnoreCase);
            if (_context == null) return;
            try
            {
                var prefs = _context.GetSharedPreferences("DevicesPrefs", FileCreationMode.Private);
                var json = prefs?.GetString(GroupTemperatureSensorsStorageKey, null);
                if (json is not null && JsonSerializer.Deserialize<Dictionary<string, string>>(json) is { } loaded)
                    _groupTemperatureSensors = new(loaded, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static readonly DeviceGroup[] DefaultRooms =
        [
            DeviceGroup.LivingRoom, DeviceGroup.Kitchen, DeviceGroup.DiningRoom, DeviceGroup.Bedroom,
            DeviceGroup.Childroom, DeviceGroup.Bathroom, DeviceGroup.Hallway, DeviceGroup.Office, DeviceGroup.Outside
        ];

        /// <summary>
        /// Loads the rooms/groups of the active location; seeds default rooms on first use.
        /// </summary>
        private static void LoadCustomGroups()
        {
            if (_context == null) return;
            try
            {
                var prefs = _context.GetSharedPreferences("DevicesPrefs", FileCreationMode.Private);
                var json = prefs?.GetString(CustomGroupsStorageKey, null);
                if (json is null)
                {
                    _customGroups = DefaultRooms.Select(DeviceGroupMapper.GetLocalizedName).ToList();
                    SaveCustomGroups();
                }
                else
                {
                    _customGroups = JsonSerializer.Deserialize<List<string>>(json) ?? [];
                    _customGroups.RemoveAll(g => g == DeviceAlbumAdapter.UnassignedRoomFilter);
                    if (!(prefs?.GetBoolean(CustomGroupsManualOrderKey, false) ?? false)) SaveCustomGroups();
                }
            }
            catch (Exception)
            {
                _customGroups = [];
            }
            try
            {
                var hiddenJson = _context.GetSharedPreferences("DevicesPrefs", FileCreationMode.Private)?.GetString(HiddenCustomGroupsStorageKey, null);
                _hiddenCustomGroups = new(hiddenJson is null ? [] : JsonSerializer.Deserialize<List<string>>(hiddenJson) ?? [], StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                _hiddenCustomGroups = new(StringComparer.OrdinalIgnoreCase);
            }
            LoadGroupTemperatureSensors();
            LoadGroupDefaultTemperatures();
        }

        /// <summary>
        /// Converts a built-in group
        /// </summary>
        internal static void NormalizeGroup(DeviceItem device)
        {
            if (device.CustomGroupName == DeviceAlbumAdapter.UnassignedRoomFilter)
                device.CustomGroupName = null;
            if (string.IsNullOrEmpty(device.CustomGroupName))
            {
                if (device.Group is DeviceGroup.None or DeviceGroup.Other) { device.Group = DeviceGroup.None; return; }
                device.CustomGroupName = DeviceGroupMapper.GetLocalizedName(device.Group);
            }
            device.Group = DeviceGroup.Other;
            if (!_customGroups.Contains(device.CustomGroupName!, StringComparer.OrdinalIgnoreCase))
            {
                _customGroups.Add(device.CustomGroupName!);
                SaveCustomGroups();
            }
        }

        /// <summary>
        /// ? NEW: Check if a device has a pending command
        /// </summary>
        public static bool HasPendingCommand(string deviceId)
        {
            return _pendingCommands.TryGetValue(deviceId, out var cmd) && cmd != null && !cmd.IsExpired;
        }

        /// <summary>
        /// ? NEW: Get pending command for a device
        /// </summary>
        public static PendingCommand? GetPendingCommand(string deviceId)
        {
            if (_pendingCommands.TryGetValue(deviceId, out var cmd) && cmd != null && !cmd.IsExpired)
                return cmd;
            return null;
        }

        /// <summary>
        /// ? NEW: Queue a command for a battery-powered device
        /// </summary>
        public static void QueueCommand(PendingCommand command)
        {
            // Replace any existing command for this device (only latest matters)
            _pendingCommands[command.DeviceId] = command;
        }

        /// <summary>
        /// ? NEW: Remove a pending command (after successful delivery)
        /// </summary>
        public static void RemovePendingCommand(string deviceId)
        {
            if (_pendingCommands.TryRemove(deviceId, out var cmd))
            {
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _failedCommands = new();

        /// <summary>Remembers a failed send so the tile can show a short error feedback.</summary>
        internal static void ReportCommandFailed(string deviceId) => _failedCommands[deviceId] = DateTime.UtcNow;

        /// <summary>Returns true once for a recently failed command of the device.</summary>
        public static bool ConsumeCommandFailed(string deviceId) =>
            _failedCommands.TryRemove(deviceId, out var time) && (DateTime.UtcNow - time).TotalSeconds < 10;



        public static bool IsDeviceUpdating(string deviceId)
        {
            // Check if we recently sent an update (within the throttle window)
            if (_lastUpdateTime.TryGetValue(deviceId, out var lastTime))
            {
                return (DateTime.UtcNow - lastTime).TotalMilliseconds < StalePollProtectionMs;
            }
            return false;
        }

        // Hue/other bridges report intermediate values during transitions; ignore polls shortly after a send
        private const int StalePollProtectionMs = 3000;

        // Timestamp tracking for last update per device
        private static readonly ConcurrentDictionary<string, DateTime> _lastUpdateTime = new();
        private const int MinUpdateIntervalMs = 100; // Minimum time between updates

        // Coalesce per-device update scheduling: at most ONE outstanding worker
        // task per deviceId. If a new update arrives while a worker is in flight,
        // we just set a "rerun" flag so the worker picks it up after finishing,
        // instead of spawning another Task.Run. This was a major source of
        // ThreadPool pressure: every slider tick / fast UI action scheduled a
        // fresh Task.Run, which could flood the ThreadPool and stall periodic
        // timers (System.Timers.Timer.Elapsed runs on the same pool).
        // 0 = idle, 1 = worker running, 2 = worker running + rerun requested
        private static readonly ConcurrentDictionary<string, int> _updateState = new();

        internal static void ScheduleDeviceUpdate(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return;

            // Try to claim the worker slot. If a worker is already running,
            // just request a rerun and exit - no new Task.Run needed.
            while (true)
            {
                var current = _updateState.GetOrAdd(deviceId, 0);
                if (current == 0)
                {
                    if (_updateState.TryUpdate(deviceId, 1, 0))
                    {
                        _ = Task.Run(() => DeviceUpdateWorker(deviceId));
                        return;
                    }
                }
                else
                {
                    // Worker already running; mark rerun (state 2) and bail out.
                    if (current == 2 || _updateState.TryUpdate(deviceId, 2, 1))
                    {
                        return;
                    }
                }
            }
        }

        private static async Task DeviceUpdateWorker(string deviceId)
        {
            try
            {
                while (true)
                {
                    // Throttle: respect MinUpdateIntervalMs since last send.
                    if (_lastUpdateTime.TryGetValue(deviceId, out var lastTime))
                    {
                        var elapsed = (DateTime.UtcNow - lastTime).TotalMilliseconds;
                        if (elapsed < MinUpdateIntervalMs)
                        {
                            await Task.Delay((int)(MinUpdateIntervalMs - elapsed)).ConfigureAwait(false);
                        }
                    }

                    await ExecuteDeviceUpdate(deviceId).ConfigureAwait(false);

                    // If a rerun was requested while we were working, loop once more;
                    // otherwise release the slot.
                    if (_updateState.TryUpdate(deviceId, 0, 1))
                    {
                        return;
                    }
                    // State must be 2 (rerun requested) - go back to 1 and loop.
                    _updateState[deviceId] = 1;
                }
            }
            catch (Exception)
            {
                // Always release the slot on failure so the device is not stuck.
                _updateState[deviceId] = 0;
            }
        }

        private static async Task ExecuteDeviceUpdate(string deviceId)
        {
            try
            {
                _lastUpdateTime[deviceId] = DateTime.UtcNow;
                ResetPollBackoff(deviceId);
                var changeFlags = ConsumeChangeFlags(deviceId);
                if (changeFlags == DeviceChangeFlags.None) return;
                await SetDeviceValues(deviceId, changeFlags);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static readonly ConcurrentDictionary<string, WLedClient> _wledClients = new();
        
        // ? FIX: Create HttpClient with explicit handler to disable ALL caching (client + server)
        private static readonly HttpClient _sharedHttpClient = CreateNoCacheHttpClient();

        private static HttpClient CreateNoCacheHttpClient()
        {
            var handler = new System.Net.Http.HttpClientHandler
            {
                // ? CRITICAL: Disable automatic decompression to prevent Android from caching
                AutomaticDecompression = System.Net.DecompressionMethods.None,
                // Disable any client-side caching
                UseCookies = false
            };
            
            var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(5)
            };
            
            // Set headers to prevent server-side caching
            client.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true,
                MaxAge = TimeSpan.Zero
            };
            client.DefaultRequestHeaders.Pragma.Add(new System.Net.Http.Headers.NameValueHeaderValue("no-cache"));
            
            return client;
        }

        private static readonly object _pollingLock = new();
        private static bool _pollingRunning;
        private static DateTime _lastPollTime = DateTime.MinValue;
        private static DateTime _lastSuccessfulPoll = DateTime.MinValue;
        private static int _consecutiveFailures;
        
        // ? NEW: Discovery flag to pause polling during device discovery
        private static bool _discoveryRunning;
        private static readonly object _discoveryLock = new();
        
        // ? NEW: Polling pause flag for dialogs (settings, device config, etc.)
        private static bool _pollingPaused;
        private static readonly object _pollingPauseLock = new();

        public static bool IsPollingPaused
        {
            get { lock (_pollingPauseLock) return _pollingPaused; }
        }

        /// <summary>
        /// Pause polling (e.g., when showing settings dialogs)
        /// </summary>
        public static void PausePolling()
        {
            lock (_pollingPauseLock)
            {
                _pollingPaused = true;
            }
        }

        /// <summary>
        /// Resume polling after being paused
        /// </summary>
        public static void ResumePolling()
        {
            lock (_pollingPauseLock)
            {
                _pollingPaused = false;
            }
            ResetAllPollBackoff();
        }

        /// <summary>
        /// App went to background / screen off: close all push channels (WebSockets, event streams, WiZ
        /// registration) so no network traffic happens while invisible. They are re-established lazily by
        /// the next poll cycle; all push-related skip state is cleared so every device is polled once first.
        /// </summary>
        public static void SuspendBackgroundConnections()
        {
            StopShellyWebSockets();
            StopPushConnections();
            _haInitialStateLoaded.Clear();
            _lastPushSafetyPoll.Clear();
            ResetAllPollBackoff();
        }

        private static WLedClient GetWLedClient(string networkAddress) =>
            _wledClients.GetOrAdd(networkAddress, WledClientFactory.Create);

        public static DateTime UpdateLastTime
        {
            get { lock (_lockObject) { return _updateLastTime; } }
            private set { lock (_lockObject) { _updateLastTime = value; } }
        }

        public static bool IsInitialized
        {
            get { lock (_lockObject) { return _isInitialized; } }
            private set { lock (_lockObject) { _isInitialized = value; } }
        }

        public static List<DeviceItem> Devices
        {
            get { lock (_lockObject) { return new List<DeviceItem>(_devices); } }
        }

        public static void SetDevicesPageVisible(bool visible)
        {
            lock (_visibilityLock)
            {
                _isDevicesPageVisible = visible;
            }

            // Returning to the page: poll every device promptly instead of waiting for grown intervals
            if (visible)
                ResetAllPollBackoff();

            // WS connections are kept alive across page-hide/show transitions so that
            // event-driven BT sensor updates (e.g. SBDW-002 door/window) arrive without
            // a reconnect gap.  Connections are only torn down by StopShellyWebSockets on
            // network/SSID changes; EnsureShellyWebSocket in PollShellyDevice handles the
            // lazy reconnect within the next poll cycle (? 5 s).
        }

        // ? NEW: Public method to trigger targeted discovery
        public static async Task DiscoverDevices(DiscoveryTarget target = DiscoveryTarget.All)
        {
            // ? NEW: Set discovery flag BEFORE acquiring lock to immediately pause polling
            lock (_discoveryLock)
            {
                _discoveryRunning = true;
            }
            ResetAllPollBackoff();

            await _lock.WaitAsync().ConfigureAwait(false);
            try
            {
                // Ensure we are initialized
                if (_devices.Count == 0 && !_isInitialized)
                {
                    LoadSavedDevices();
                }

                if (!IsLocalNetworkAvailable())
                {
                    
                    // Reset flag if we're not actually discovering
                    lock (_discoveryLock)
                    {
                        _discoveryRunning = false;
                    }
                    return;
                }
                
                    await LoadDevices(target).ConfigureAwait(false);

                    // Ensure polling usually, but discovery might not finish immediately.
                }
                catch (Exception)
                {

                    // Ensure flag is reset on error
                    lock (_discoveryLock)
                {
                    _discoveryRunning = false;
                }
                throw;
            }
            finally
            {
                _lock.Release();
            }
        }
        
        private static bool _wifiHooked;
        private static int _wifiRecheckRunning;
        private static string? _autoSwitchSsid;
        private static bool _autoSwitchInitialized;
        private static readonly object _autoSwitchLock = new();

        /// <summary>
        /// Switches to the location linked with the SSID, but only once per WLAN change,
        /// so a manual location switch is not overridden while staying in the same WLAN.
        /// </summary>
        private static bool TryAutoSwitchLocation(string? ssid, bool raiseEvent)
        {
            lock (_autoSwitchLock)
            {
                if (_autoSwitchInitialized && string.Equals(_autoSwitchSsid, ssid, StringComparison.OrdinalIgnoreCase))
                    return false;
                _autoSwitchInitialized = true;
                _autoSwitchSsid = ssid;
            }
            var linked = DeviceLocations.FindBySsid(ssid);
            if (linked is null || linked.Id == DeviceLocations.ActiveLocationId) return false;
            DeviceLocations.SetActive(linked.Id, raiseEvent);
            return true;
        }

        private static void HookWifiChanges()
        {
            if (_wifiHooked) return;
            _wifiHooked = true;
            WifiHelper.SsidChanged += OnWifiSsidChanged;
            WifiHelper.EnsureRegistered();
            DeviceLocations.ActiveLocationChanged += OnActiveLocationChanged;
        }

        /// <summary>
        /// Reloads the devices of the newly active location.
        /// </summary>
        private static void OnActiveLocationChanged(object? sender, string locationId)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await ForceSave().ConfigureAwait(false);
                    ClearAllDevicesForSSIDChange();
                    await Init(true).ConfigureAwait(false);
                    NotifyItemsBulkUpdated();
                    TaskTracker.RunAsync(async () =>
                    {
                        // Give the UI time to build the tiles; a poll of the previous location would swallow the forced poll
                        await Task.Delay(300).ConfigureAwait(false);
                        for (int i = 0; i < 40 && IsPollingRunning(); i++)
                            await Task.Delay(250).ConfigureAwait(false);
                        await PollAllDevices(true).ConfigureAwait(false);
                    }, "DataPoolDevices.LocationChangedPoll");
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        // Polling is the only place that detects SSID changes, but it silently skips (throttle,
        // running poll, pause). So force polls until the change has been picked up.
        private static void OnWifiSsidChanged(string? ssid)
        {
            if (Interlocked.Exchange(ref _wifiRecheckRunning, 1) == 1) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(1000).ConfigureAwait(false);
                    for (int i = 0; i < 5; i++)
                    {
                        await PollAllDevices(true).ConfigureAwait(false);
                        var current = GetCurrentSSID();
                        if (string.Equals(_lastKnownSSID, current, StringComparison.OrdinalIgnoreCase)) break;
                        await Task.Delay(2000).ConfigureAwait(false);
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                finally { Interlocked.Exchange(ref _wifiRecheckRunning, 0); }
            });
        }

        public static async Task Init(bool forceInit = false)
        {
            // ? FIX: Offload heavy initialization (file I/O, system calls) to background thread
            // to prevent UI freeze during startup
            await Task.Run(async () =>
            {
                await _lock.WaitAsync();
                try
                {
                    _context = Android.App.Application.Context;

                    HookWifiChanges();

                    // Load custom user-defined groups
                    LoadCustomGroups();

                    int deviceCount;
                    lock (_lockObject) { deviceCount = _devices.Count; }

                    if (deviceCount == 0 || forceInit)
                    {
                        lock (_lockObject) { _updateLastTry = DateTime.Now; }
                        LoadSavedDevices();
                    }

                    // ? FIX: Only start polling if a devices view is visible
                    // Polling will be triggered by the views themselves when they become visible
                    InitDone();
                    TaskTracker.RunAsync(PollAllDevices, "DataPoolDevices.InitialPoll");
                }
                catch (Exception)
                {
                    InitDone();
                }
                finally
                {
                    _lock.Release();
                }
            });
        }

        /// <summary>
        /// ? NEW: Reloads devices from persistent storage for current SSID.
        /// This ensures devices are correctly loaded after WLAN reconnection or long inactivity.
        /// </summary>
        public static async Task ReloadDevicesFromStorage()
        {
            await Task.Run(async () =>
            {
                await _lock.WaitAsync();
                try
                {
                    string? currentSSID = GetCurrentSSID();
                    
                    // Remember online state so a refresh does not reset all devices to offline
                    Dictionary<string, bool> previousOnline;
                    Dictionary<string, DeviceItem> previousDevices;
                    lock (_lockObject)
                    {
                        previousOnline = _devices
                            .Where(d => !string.IsNullOrEmpty(d.Identifier))
                            .GroupBy(d => d.Identifier)
                            .ToDictionary(g => g.Key, g => g.First().IsOnline);
                        previousDevices = _devices
                            .Where(d => !string.IsNullOrEmpty(d.Identifier))
                            .GroupBy(d => d.Identifier)
                            .ToDictionary(g => g.Key, g => g.First());
                        _devices.Clear();
                        _devicesInfo.Clear();
                    }

                    // Individual ItemRemoved events are skipped here - the
                    // ItemsBulkUpdated at the end triggers a full reload which
                    // is far more efficient than N individual DiffUtil runs.
                    
                    // Reload from persistent storage
                    LoadSavedDevices();
                    // Rebuilt devices carry no live state: HA devices must be polled once again
                    _haInitialStateLoaded.Clear();
                    ResetAllPollBackoff();

                    int loadedCount;
                    lock (_lockObject)
                    {
                        foreach (var d in _devices)
                        {
                            if (previousOnline.TryGetValue(d.Identifier, out bool wasOnline) && wasOnline)
                                d.IsOnline = true;
                            // A reload within the session is no restart: keep confirmed live values instead of "unknown"
                            if (previousDevices.TryGetValue(d.Identifier, out var prev))
                                TakeOverLiveState(d, prev);
                        }
                        loadedCount = _devices.Count;
                    }
                    
                    
                    // Notify UI about bulk update
                    _mainHandler.Post(() => ItemsBulkUpdated?.Invoke(null, EventArgs.Empty));
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                finally
                {
                    _lock.Release();
                }
            });
        }

        /// <summary>Transfers the confirmed runtime state of a device instance to its rebuilt instance.</summary>
        private static void TakeOverLiveState(DeviceItem device, DeviceItem previous)
        {
            if (previous.IsStateConfirmed) device.IsStateConfirmed = true;
            if (previous.LastReport > device.LastReport) device.LastReport = previous.LastReport;
            foreach (var s in device.Sensors ?? [])
            {
                if (s is null) continue;
                var old = previous.Sensors?.FirstOrDefault(o => o is not null && o.Id == s.Id && o.Type == s.Type);
                if (old is null || old.IsUnknown) continue;
                s.Value = old.Value;
                if (UnitsService.IsTemperatureUnit(old.Unit)) s.Unit = old.Unit;
                s.LastUpdated = old.LastUpdated;
                s.IsUnknown = false;
            }
        }

        private static int CalculateReconnectionDelay()
        {
            try
            {
                var mainActivity = MainActivity.Instance;
                if (mainActivity is null)
                {
                    return -1;
                }

                var localNetworkLastAvailable = mainActivity.LocalNetworkLastAvailable;

                if (localNetworkLastAvailable == DateTime.MaxValue)
                {
                    return -1;
                }

                var timeSinceWifi = DateTime.Now - localNetworkLastAvailable;

                if (timeSinceWifi.TotalSeconds < 1)
                {
                    return 0;
                }

                if (timeSinceWifi.TotalSeconds < 5)
                {
                    return 500;
                }

                if (timeSinceWifi.TotalSeconds < 15)
                {
                    return 1000;
                }

                return ReconnectionDelayMs;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static void InitDone()
        {
            bool initResult;
            bool dataChanged;
            DateTime lastUpdate;

            lock (_lockObject)
            {
                _isInitializing = false;
                _isInitialized = _devices != null;
                initResult = _isInitialized;
                dataChanged = _isDataChanged;
                lastUpdate = _updateLastTime;
                _isDataChanged = false;
            }

            _mainHandler.Post(() =>
            {
                try
                {
                    InitFinished?.Invoke(Android.App.Application.Context, new DataPoolInitEventArgs(PoolID, "devices", initResult, dataChanged, lastUpdate));
                    
                    // ? NEW: Trigger background preset refresh after initialization
                    if (initResult)
                    {
                        TaskTracker.RunAsync(RefreshPresetsInBackground, "DataPoolDevices.RefreshPresets");
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
        }

        // ? NEW: Background task to refresh presets for online devices
        private static async Task RefreshPresetsInBackground()
        {
            try
            {
                List<DeviceItem> devicesToUpdate;
                lock (_lockObject)
                {
                    // Filter devices that are online and have stale presets (> 24h)
                    devicesToUpdate = _devices
                        .Where(d => d.IsOnline && d.Category == "light" &&
                                   (DateTime.Now - d.PresetsLastUpdate).TotalHours > 24)
                        .ToList();
                }

                if (devicesToUpdate.Count == 0) return;


                foreach (var device in devicesToUpdate)
                {
                    await GetDevicePresets(device.ID, forceRefresh: true);
                    await Task.Delay(1000); // Gentle pacing
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        internal static bool IsLocalNetworkAvailable()
        {
            try
            {
                var profiles = Connectivity.ConnectionProfiles;
                if (profiles.Contains(ConnectionProfile.WiFi) ||
                    profiles.Contains(ConnectionProfile.Ethernet))
                {
                    return true;
                }

                var mainActivity = MainActivity.Instance;
                if (mainActivity is null)
                {
                    return false;
                }

                var localNetworkLastAvailable = mainActivity.LocalNetworkLastAvailable;

                if (localNetworkLastAvailable == DateTime.MaxValue)
                {
                    return false;
                }

                var timeSinceWifi = DateTime.Now - localNetworkLastAvailable;
                if (timeSinceWifi.TotalSeconds > 120)
                {
                    return false;
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Checks if the specified SSID has saved devices.
        /// </summary>
        private static bool HasSavedDevicesForSSID(string? ssid)
        {
            if (string.IsNullOrEmpty(ssid)) return false;
            
            try
            {
                var allSavedDevices = DevicesPersistence.LoadDeviceInfo();
                return allSavedDevices.Any(d => IsTaggedWithSsid(d.SourceType, d.WifiSSID, ssid));
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Marks all currently displayed devices as offline.
        /// Called when WLAN connection is lost.
        /// </summary>
        private static void MarkAllDevicesOffline()
        {
            List<string> updatedDeviceIds = [];
            
            lock (_lockObject)
            {
                // SSID-independent sources (remote-capable) stay reachable without the home WLAN
                foreach (var device in _devices.Where(d => d.IsOnline && !IsRemoteReachable(d)))
                {
                    device.IsOnline = false;
                    updatedDeviceIds.Add(device.ID);
                }
            }
            
            if (updatedDeviceIds.Count > 0)
            {
                
                _mainHandler.Post(() =>
                {
                    foreach (var deviceId in updatedDeviceIds)
                    {
                        ItemUpdated?.Invoke(null, deviceId);
                    }
                });
            }
        }

        /// <summary>
        /// Checks if the grace period for showing devices from a disconnected WLAN has expired.
        /// </summary>
        private static bool IsWifiGracePeriodExpired()
        {
            if (_wifiDisconnectedTime == DateTime.MaxValue) return false;
            
            var timeSinceDisconnect = DateTime.Now - _wifiDisconnectedTime;
            return timeSinceDisconnect.TotalHours >= WifiDisconnectGracePeriodHours;
        }

        /// <summary>
        /// Clears all devices and triggers UI update to show "Geräte suchen" button.
        /// Called when grace period expires or switching to new WLAN with devices.
        /// </summary>
        private static void ClearAllDevicesForSSIDChange()
        {
            // Drop all WebSocket connections - they belong to the old network/devices
            StopShellyWebSockets();
            StopPushConnections();
            StopMatterSubscriptions();
            LightEffectEngine.StopEffect();
            ResetAllPollBackoff();

            List<string> removedIds = [];

            lock (_lockObject)
            {
                removedIds = _devices.Select(d => d.ID).ToList();
                _devices.Clear();
                // Drop the info of the old location too, otherwise a save before the reload would
                // treat all devices of the old location as deleted
                _devicesInfo = [];
                _isDataChanged = true;
            }
            
            
            _mainHandler.Post(() =>
            {
                foreach (var id in removedIds)
                {
                    ItemRemoved?.Invoke(null, id);
                }
                ItemsBulkUpdated?.Invoke(null, EventArgs.Empty);
            });
        }

        public static void Dispose()
        {
            try
            {
                _pendingDiscoveryCts?.Cancel();
                _pendingDiscoveryCts?.Dispose();
                _pendingDiscoveryCts = null;

                StopMatterSubscriptions();

                CheckToSave();

                lock (_lockObject)
                {
                    _devices.Clear();
                    _devicesInfo.Clear();
                    _isInitialized = false;
                    _updateLastTime = DateTime.MinValue;
                    _updateLastTry = DateTime.MinValue;
                    _isDataChanged = false;
                    _saveRequired = false;
                }

                lock (_visibilityLock)
                {
                    _isDevicesPageVisible = false;
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static string NormalizeMac(string? mac) =>
            string.IsNullOrEmpty(mac) ? string.Empty : new string(mac.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();

        /// <summary>
        /// True for a battery-powered sensor that is only listed by the Shelly Cloud account or a gateway, but without
        /// any sensor data (removed, spare or out of range). It gets no tile until a later search finds its sensors.
        /// </summary>
        private static bool IsNewShellySensorWithoutData(DeviceItem item)
        {
            if (item.SourceType is not (DeviceSourceType.ShellyCloud or DeviceSourceType.ShellyBluetooth)
                || item.Category != DeviceCategoryNames.Sensor || !DeviceCategoryNames.IsBatteryPowered(item)
                || item.Sensors is { Count: > 0 })
                return false;
            lock (_lockObject)
                return GetDeviceInfo(item.Identifier) is null && !_devices.Exists(d => d.Identifier == item.Identifier);
        }

        private static void AddDeviceItem(DeviceItem deviceItem)
        {
            lock (_lockObject)
            {
                if (_devices.Find(x => x.Identifier == deviceItem.Identifier) is { } known)
                {
                    // Known device that turns out to duplicate a higher-priority source (e.g. a cloud
                    // entry of a BLE device that is also reachable locally via its gateway): drop it
                    if (FindHigherPriorityDuplicate(deviceItem) is { } preferred)
                    {
                        RecordAlternateSource(preferred, known);
                        _devices.Remove(known);
                        _devicesInfo.RemoveAll(i => i.Identifier == known.Identifier);
                        _isDataChanged = true;
                        _saveRequired = true;
                        NotifyItemsBulkUpdated();
                        return;
                    }

                    RecordDiscoveredDevice(deviceItem.Identifier, isNewDevice: false);
                    DeviceAlbumAdapter.EnsureBuiltinFunctions(known);
                    EnsureFunctionTiles(known);
                    if (SyncFromSource(known, deviceItem))
                        NotifyItemUpdated(known.ID);
                    return;
                }

                if (FindHigherPriorityDuplicate(deviceItem) is { } higher)
                {
                    string previousLabel = higher.Label;
                    RecordAlternateSource(higher, deviceItem);
                    if (higher.Label != previousLabel)
                        NotifyItemUpdated(higher.ID);
                    return;
                }

                if (IsNewShellySensorWithoutData(deviceItem))
                    return;

                if (RemoveLowerPriorityDuplicates(deviceItem))
                    NotifyItemsBulkUpdated();

                var info = GetDeviceInfo(deviceItem.Identifier);
                if (!RecordDiscoveredDevice(deviceItem.Identifier, isNewDevice: info is null))
                    return;

                if (info is not null)
                {
                    // Save discovery-time properties before the device is rebuilt from saved info
                    var discoverySourceType = deviceItem.SourceType;
                    var discoveryType       = deviceItem.Type;
                    var discoveryMetadata          = deviceItem.SourceMetadata;
                    var discoveryIsOnline          = deviceItem.IsOnline;
                    var discoverySourceId          = deviceItem.SourceId;
                    var discoverySourceConnectionId = deviceItem.SourceConnectionId;

                    // ? FIX: Preserve WifiSSID (prefer new if available, else keep old)
                    string? wifiSSID = !string.IsNullOrEmpty(deviceItem.WifiSSID) ? deviceItem.WifiSSID : info.WifiSSID;

                    // ? FIX: Preserve Group from incoming device before recreating
                    var incomingGroup = deviceItem.Group;
                    var incomingCustomGroupName = deviceItem.CustomGroupName;

                    deviceItem = new DeviceItem(deviceItem.Identifier, deviceItem.NetworkName,
                        deviceItem.NetworkAddress, deviceItem.MACAddress,
                        info.IsNameCustomized && !string.IsNullOrEmpty(info.Label) ? info.Label : deviceItem.Label,
                        deviceItem.Category, info.SortPosition, info.Favorite, info.FavoriteSortPosition,
                        favoriteButtonShow: true, info.Calls, info.Hide, isSelected: true, deviceItem.On,
                        deviceItem.LightColor, deviceItem.LightBrightness, lightWhiteIntensity: deviceItem.LightWhiteIntensity,
                        wifiSSID: wifiSSID);

                    // ? FIX: Restore discovery-time properties that the DeviceItem constructor resets to defaults
                    deviceItem.SourceType         = discoverySourceType;
                    deviceItem.Type               = discoveryType != DeviceType.Unknown ? discoveryType : info.Type;
                    var mergedMetadata = new Dictionary<string, string>(info.SourceMetadata ?? []);
                    foreach (var kv in discoveryMetadata) mergedMetadata[kv.Key] = kv.Value;
                    deviceItem.SourceMetadata     = mergedMetadata;
                    deviceItem.IsOnline           = discoveryIsOnline;
                    deviceItem.SourceId           = discoverySourceId ?? info.SourceId;
                    deviceItem.SourceConnectionId = discoverySourceConnectionId ?? info.SourceConnectionId;
                    deviceItem.IsNameCustomized   = info.IsNameCustomized;
                    deviceItem.SegmentCount       = info.SegmentCount;
                    deviceItem.Usage              = info.Usage;
                    deviceItem.CustomIcon         = info.CustomIcon ?? string.Empty;
                    deviceItem.Sensors            = info.Sensors;
                    deviceItem.LocationId         = info.LocationId;
                    deviceItem.IgnoreConnectionStatus = info.IgnoreConnectionStatus;
                    if (IsIgnoreConnectionStatusActive(deviceItem))
                        deviceItem.IsOnline = true;

                    // ? NEW: Restore user's DisplayCategory preference
                    if (!string.IsNullOrEmpty(info.DisplayCategory))
                    {
                        deviceItem.DisplayCategory = info.DisplayCategory;
                    }

                    // ? FIX: Restore Group and CustomGroupName - prioritize saved info, fall back to incoming
                    var savedGroup = DevicesPersistence.ParseDeviceGroup(info.DeviceGroup);
                    if (savedGroup != DeviceGroup.None)
                    {
                        deviceItem.Group = savedGroup;
                    }
                    else if (incomingGroup != DeviceGroup.None)
                    {
                        deviceItem.Group = incomingGroup;
                    }
                    // else: keep default None

                    // Same logic for CustomGroupName - prioritize saved info
                    if (!string.IsNullOrEmpty(info.CustomGroupName))
                    {
                        deviceItem.CustomGroupName = info.CustomGroupName;
                    }
                    else if (!string.IsNullOrEmpty(incomingCustomGroupName))
                    {
                        deviceItem.CustomGroupName = incomingCustomGroupName;
                    }
                    NormalizeGroup(deviceItem);
                    deviceItem.RoomSortPosition = info.RoomSortPosition;
                    deviceItem.RoomFavoriteSortPosition = info.RoomFavoriteSortPosition;

                }
                else
                {
                    // ? FIX: Immediately create DeviceInfo for new devices
                    // This ensures RestoreMissingDevices can restore them if discovery is cancelled
                    deviceItem.LocationId ??= DeviceLocations.ActiveLocationId;
                    string newLocationId = DeviceLocations.NormalizeId(deviceItem.LocationId);
                    // Devices of a running discovery get their location in the assignment dialog (WLAN is linked there)
                    if (!IsPendingDiscovery(deviceItem.Identifier)
                        && !_devicesInfo.Exists(i => DeviceLocations.NormalizeId(i.LocationId) == newLocationId))
                        DeviceLocations.AssignSsidIfUnset(newLocationId, GetCurrentSSID());
                    NormalizeGroup(deviceItem);
                    DeviceTypeClassifier.ClassifyNewDevice(deviceItem);
                    if (string.IsNullOrEmpty(deviceItem.CustomIcon) && SupportsCustomIcon(deviceItem))
                        deviceItem.CustomIcon = GetDefaultIconName(deviceItem);
                    var newInfo = DevicesPersistence.CreateDeviceInfoFromDevice(deviceItem);
                    _devicesInfo.Add(newInfo);
                    TryAutoAssignGroupTemperatureSensor(deviceItem);
                }

                DeviceAlbumAdapter.EnsureBuiltinFunctions(deviceItem);
                _devices.Add(deviceItem);
                _isDataChanged = true;
                _saveRequired = true;
            }

            if (IsPendingDiscovery(deviceItem.Identifier))
                return;

            _mainHandler.Post(() =>
            {
                ItemAdded?.Invoke(null, deviceItem.ID);
            });
            EnsureFunctionTiles(deviceItem);
        }

        /// <summary>
        /// Applies source-side changes (name, source id) of a rediscovered device to the known one.
        /// Caller holds _lockObject. Returns true when something visible changed.
        /// </summary>
        private static bool SyncFromSource(DeviceItem known, DeviceItem discovered)
        {
            bool changed = false;
            if (known.IsMissingAtSource)
            {
                known.IsMissingAtSource = false;
                changed = true;
            }
            if (!known.IsNameCustomized && !string.IsNullOrWhiteSpace(discovered.Label) && known.Label != discovered.Label)
            {
                known.Label = discovered.Label;
                if (_devicesInfo.Find(x => x.Identifier == known.Identifier) is { } info) info.Label = discovered.Label;
                _saveRequired = true;
                changed = true;
            }
            // Hue: a device imported via the cloud gets the local bridge address as soon as the bridge is found locally
            if (known.SourceType == DeviceSourceType.PhilipsHue && !string.IsNullOrEmpty(discovered.NetworkAddress) &&
                known.NetworkAddress != discovered.NetworkAddress && !DevicesDataHueCloud.IsCloudAddress(discovered.NetworkAddress))
            {
                known.NetworkAddress = discovered.NetworkAddress;
                _saveRequired = true;
                changed = true;
            }
            if (!string.IsNullOrEmpty(discovered.SourceId) && known.SourceId != discovered.SourceId)
            {
                known.SourceId = discovered.SourceId;
                if (_devicesInfo.Find(x => x.Identifier == known.Identifier) is { } info) info.SourceId = discovered.SourceId;
                _saveRequired = true;
            }
            // Newly recognized device class (e.g. smartphone/tablet instead of battery sensor)
            if (discovered.Type == DeviceType.MobileDevice && (known.Type != DeviceType.MobileDevice
                || (discovered.Sensors?.Count ?? 0) != (known.Sensors?.Count ?? 0)))
            {
                known.Type = discovered.Type;
                known.Category = discovered.Category;
                known.Sensors = discovered.Sensors;
                foreach (var kv in discovered.SourceMetadata)
                    known.SourceMetadata[kv.Key] = kv.Value;
                if (_devicesInfo.Find(x => x.Identifier == known.Identifier) is { } info)
                    info.Type = discovered.Type;
                _saveRequired = true;
                changed = true;
            }
            return changed;
        }

        public static int GetMissingAtSourceCount()
        {
            lock (_lockObject) return _devices.Count(d => d.IsMissingAtSource);
        }

        /// <summary>
        /// Marks devices of a source connection
        /// Only call after the inventory was fetched successfully.
        /// </summary>
        private static void MarkMissingAtSource(DeviceSourceType sourceType, string connectionId, ISet<string> presentIdentifiers)
        {
            bool changed = false;
            lock (_lockObject)
            {
                foreach (var device in _devices)
                {
                    if (device.SourceType != sourceType || device.SourceConnectionId != connectionId || IsFunctionTile(device)) continue;
                    bool missing = !presentIdentifiers.Contains(device.Identifier);
                    if (device.IsMissingAtSource == missing) continue;
                    device.IsMissingAtSource = missing;
                    changed = true;
                }
            }
            if (changed) NotifyItemsBulkUpdated();
        }

        public static void RemoveVirtualSensor(string virtualDeviceId)
        {
            if (string.IsNullOrEmpty(virtualDeviceId)) return;

            string? parentId = null;
            string? sensorType = null;
            int sensorId = -1;

            if (virtualDeviceId.Contains("_S_", StringComparison.Ordinal))
            {
                string[] parts = virtualDeviceId.Split(new[] { "_S_" }, 2, StringSplitOptions.None);
                if (parts.Length != 2) return;

                parentId = parts[0];
                string sensorInfo = parts[1]; // Type_Id

                int lastUnderscore = sensorInfo.LastIndexOf('_');
                if (lastUnderscore == -1) return;

                sensorType = sensorInfo.Substring(0, lastUnderscore);
                if (!int.TryParse(sensorInfo.Substring(lastUnderscore + 1), out sensorId)) return;
            }
            else if (virtualDeviceId.Contains('_'))
            {
                var parts = virtualDeviceId.Split('_');
                if (parts.Length < 3) return;

                parentId = parts[0];
                if (!int.TryParse(parts[^1], out sensorId)) return;
                sensorType = string.Join("_", parts.Skip(1).Take(parts.Length - 2));
            }

            if (string.IsNullOrEmpty(parentId) || string.IsNullOrEmpty(sensorType) || sensorId < 0) return;

            bool foundAndRemoved = false;

            lock (_lockObject)
            {
                var parentDevice = _devices.Find(x => x.ID == parentId);
                if (parentDevice != null && parentDevice.Sensors != null)
                {
                    var sensor = parentDevice.Sensors.Find(s => s.Id == sensorId && s.Type == sensorType);
                    if (sensor != null)
                    {
                        sensor.ShowAsTile = false;
                        _saveRequired = true;
                        foundAndRemoved = true;
                    }
                }
            }

            if (foundAndRemoved)
            {
                _mainHandler.Post(() => ItemRemoved?.Invoke(null, virtualDeviceId));
                CheckToSave();
            }
        }


        public static void SetVirtualSensorName(string virtualDeviceId, string newName)
        {
            if (string.IsNullOrEmpty(virtualDeviceId)) return;

            if (TryGetParentAndSensorInfo(virtualDeviceId, out string parentId, out string sensorType, out int sensorId))
            {
                bool changed = false;

                lock (_lockObject)
                {
                    var parentDevice = _devices.Find(x => x.ID == parentId);
                    if (parentDevice != null && parentDevice.Sensors != null)
                    {
                        var sensor = parentDevice.Sensors.Find(s => s.Id == sensorId && s.Type == sensorType);
                        if (sensor != null)
                        {
                            if (sensor.UserName != newName)
                            {
                                sensor.UserName = newName;
                                _saveRequired = true;
                                changed = true;
                            }
                        }
                    }
                }

                if (changed)
                {
                    CheckToSave();
                }
            }
        }

        // Helper to parse virtual device ID
        private static bool TryGetParentAndSensorInfo(string virtualDeviceId, out string parentId, out string sensorType, out int sensorId)
        {
            parentId = string.Empty;
            sensorType = string.Empty;
            sensorId = -1;

            if (virtualDeviceId.Contains("_S_", StringComparison.Ordinal))
            {
                // Format: MAC_S_Type_Id
                string[] parts = virtualDeviceId.Split(new[] { "_S_" }, 2, StringSplitOptions.None);
                if (parts.Length != 2) return false;

                parentId = parts[0];
                string sensorInfo = parts[1]; // Type_Id

                int lastUnderscore = sensorInfo.LastIndexOf('_');
                if (lastUnderscore == -1) return false;

                sensorType = sensorInfo.Substring(0, lastUnderscore);
                return int.TryParse(sensorInfo.Substring(lastUnderscore + 1), out sensorId);
            }
            else if (virtualDeviceId.Contains('_'))
            {
                // Generalized fallback: MAC_Type_Id (Shelly style)
                // Assuming last part is ID, second to last is Type, rest is MAC
                var parts = virtualDeviceId.Split('_');
                if (parts.Length < 3) return false;

                if (!int.TryParse(parts[^1], out sensorId)) return false;
                
                sensorType = parts[^2]; // Type is second to last
                
                // Reconstruct parent ID (everything before _Type_Id)
                parentId = string.Join("_", parts.Take(parts.Length - 2));
                return true;
            }
            return false;
        }

        public static void SetVirtualSensorCategory(string virtualDeviceId, string newCategory)
        {
            if (string.IsNullOrEmpty(virtualDeviceId)) return;

            lock (_lockObject)
            {
                var virtualDevice = _devices.Find(x => x.ID == virtualDeviceId);
                if (virtualDevice != null)
                {
                    bool changed = virtualDevice.Category != newCategory;
                    virtualDevice.Category = newCategory;
                    
                    if (changed)
                    {
                    }
                    
                    _saveRequired = true;
                }

                if (TryGetParentAndSensorInfo(virtualDeviceId, out string parentId, out string sensorType, out int sensorId))
                {
                    var parentDevice = _devices.Find(x => x.ID == parentId);
                    if (parentDevice != null && parentDevice.Sensors != null)
                    {
                        var sensor = parentDevice.Sensors.Find(s => s.Id == sensorId && s.Type == sensorType);
                        if (sensor != null && sensor.DeviceCategory != newCategory)
                        {
                            sensor.DeviceCategory = newCategory;
                            _saveRequired = true;
                        }
                    }
                }

                CheckToSave();
            }
        }

        public static void SetVirtualSensorGroup(string virtualDeviceId, DeviceGroup newGroup, string? customGroupName)
        {
            if (string.IsNullOrEmpty(virtualDeviceId)) return;

            lock (_lockObject)
            {
                var virtualDevice = _devices.Find(x => x.ID == virtualDeviceId);
                if (virtualDevice != null)
                {
                    bool changed = virtualDevice.Group != newGroup;
                    virtualDevice.Group = newGroup;

                    if (changed)
                    {
                    }

                    _saveRequired = true;
                }

                if (TryGetParentAndSensorInfo(virtualDeviceId, out string parentId, out string sensorType, out int sensorId))
                {
                    var parentDevice = _devices.Find(x => x.ID == parentId);
                    if (parentDevice != null && parentDevice.Sensors != null)
                    {
                        var sensor = parentDevice.Sensors.Find(s => s.Id == sensorId && s.Type == sensorType);
                        if (sensor != null)
                        {
                            sensor.DeviceGroup = newGroup;
                            sensor.TileGroupName = customGroupName ?? string.Empty;
                            _saveRequired = true;
                        }
                    }
                }

                CheckToSave();
            }
        }

        public static void SetVirtualSensorDisplayCategory(string virtualDeviceId, string newDisplayCategory)
        {
            if (string.IsNullOrEmpty(virtualDeviceId)) return;

            lock (_lockObject)
            {
                var virtualDevice = _devices.Find(x => x.ID == virtualDeviceId);
                if (virtualDevice != null)
                {
                    bool changed = virtualDevice.DisplayCategory != newDisplayCategory;
                    virtualDevice.DisplayCategory = newDisplayCategory;

                    if (changed)
                    {
                    }

                    _saveRequired = true;
                }

                CheckToSave();
            }
        }

        public static void HideDevice(string deviceType, string deviceID)
        {
            lock (_lockObject)
            {
                var device = _devices.Find(x => x.Category == deviceType && x.ID == deviceID);
                if (device is not null)
                {
                    device.Hide = true;
                    _saveRequired = true;
                }
            }

            var deviceForEvent = _devices.Find(x => x.Category == deviceType && x.ID == deviceID);
            if (deviceForEvent is not null)
            {
                var deviceId = deviceForEvent.ID;
                _mainHandler.Post(() => ItemUpdated?.Invoke(null, deviceId));
            }

            CheckToSave();
        }

        public static void UnHideAllDevices(string deviceType)
        {
            lock (_lockObject)
            {
                foreach (var device in _devices.Where(x => x.Category == deviceType))
                {
                    device.Hide = false;
                }
            }
        }

        public static int DeviceCount
        {
            get { lock (_lockObject) return _devices.Count; }
        }
        
        /// <summary>
        /// Gets a list of all device identifiers currently in the device pool
        /// </summary>
        public static List<string> GetAllDeviceIdentifiers()
        {
            lock (_lockObject)
            {
                return _devices.Select(d => d.Identifier).ToList();
            }
        }

        public static void CheckToSave()
        {
            bool isInitialized;
            bool saveRequired;
            lock (_lockObject)
            {
                isInitialized = _isInitialized;
                saveRequired = _saveRequired;
            }

            if (isInitialized && saveRequired)
            {
                _ = SaveInfoData();
            }
        }

        public static async Task ForceSave()
        {
            lock (_lockObject) { _saveRequired = true; }
            await SaveInfoData();
        }

        private static async Task SaveInfoData()
        {
            List<DeviceItem> devices;
            List<DeviceInfo> devicesInfo;
            List<DeviceInfo> sourceInfo;
            lock (_lockObject)
            {
                devices = [.. _devices];
                sourceInfo = _devicesInfo;
                devicesInfo = [.. sourceInfo];
            }
            await DevicesPersistence.SaveDeviceInfo(devices, devicesInfo);
            lock (_lockObject)
            {
                // Keep infos created during the save in memory (only if the list was not replaced meanwhile)
                if (ReferenceEquals(sourceInfo, _devicesInfo))
                {
                    var known = new HashSet<string>(_devicesInfo.Select(i => i.Identifier));
                    _devicesInfo.AddRange(devicesInfo.Where(i => known.Add(i.Identifier)
                        && _devices.Exists(d => d.Identifier == i.Identifier)));
                }
            }
            _saveRequired = false;
        }

        /// <summary>
        /// Battery sensors (sleeping between reports) show "unknown" after a restart instead of the last
        /// persisted state until their source reports again - regardless of how they are reachable.
        /// </summary>
        private static void MarkRestoredStateUnknown(DeviceItem device)
        {
            if (!DeviceCategoryNames.IsBatteryPowered(device)) return;
            device.IsStateConfirmed = false;
            foreach (var s in device.Sensors ?? [])
                if (s is not null) s.IsUnknown = true;
        }

        private static void LoadSavedDevices()
        {
            try
            {
                var allInfo = DevicesPersistence.LoadDeviceInfo();

                string? currentSSID = GetCurrentSSID();
                if (!string.IsNullOrEmpty(currentSSID))
                {
                    _lastKnownSSID = currentSSID;
                    // Auto-switch to the location linked with the current WLAN
                    TryAutoSwitchLocation(currentSSID, raiseEvent: false);
                }

                // Only devices of the active location are loaded (devices without location belong to Home)
                string activeLocationId = DeviceLocations.ActiveLocationId;
                LoadCustomGroups();
                SetOtherLocationIdentifiers(allInfo
                    .Where(d => DeviceLocations.NormalizeId(d.LocationId) != activeLocationId)
                    .Select(d => d.Identifier));
                var activeInfo = allInfo
                    .Where(d => DeviceLocations.NormalizeId(d.LocationId) == activeLocationId)
                    .ToList();
                lock (_lockObject) { _devicesInfo = activeInfo; }
                string? targetSSID = currentSSID;

                // Check + add atomically: discovery/polling may add devices concurrently after a WLAN change
                bool added = false;
                lock (_lockObject)
                {
                    var existingIds = new HashSet<string>(_devices.Select(d => d.Identifier));
                    var restoredDevices = DevicesPersistence.CreateDevicesFromInfo(_devicesInfo, existingIds)
                        .Where(d => existingIds.Add(d.Identifier))
                        .ToList();

                    if (restoredDevices.Count > 0)
                    {
                        foreach (var d in restoredDevices) NormalizeGroup(d);
                        foreach (var d in restoredDevices) MarkRestoredStateUnknown(d);
                        _devices.AddRange(restoredDevices);
                        added = true;
                    }
                }
                if (added) _isDataChanged = true;

                AddDebugTestDevices(targetSSID);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>Schalter für Debug-Testgeräte (TRV, Licht). Nur in DEBUG-Builds wirksam.</summary>
        public static bool DebugTestDevicesEnabled { get; set; } = false;

        private const string DebugTrvTestId = "DEBUG-TRV-TEST";
        private const string DebugLightTestId = "DEBUG-LIGHT-TEST";

        private static void AddDebugTestDevices(string? ssid)
        {
#if DEBUG
            AddTestLocationDevices(ssid);
            if (!DebugTestDevicesEnabled)
            {
                lock (_lockObject)
                {
                    _devices.RemoveAll(d => d.Identifier is DebugTrvTestId or DebugLightTestId);
                }
                return;
            }

            const string testId = DebugTrvTestId;
            lock (_lockObject)
            {
                if (!_devices.Any(d => d.Identifier == testId))
                _devices.Add(new DeviceItem(testId, "Test TRV", "127.0.0.1", testId, "Test TRV", "climate", 9999, false, 0, false, 0, false, false, false, Android.Graphics.Color.Transparent, 0, 0, ssid)
                {
                    SourceType = DeviceSourceType.Shelly,
                    Type = DeviceType.TRV,
                    Group = DeviceGroup.LivingRoom,
                    IsOnline = true,
                    IgnoreConnectionStatus = true,
                    TargetTemperature = 21f
                });
            }

            const string lightId = DebugLightTestId;
            lock (_lockObject)
            {
                if (_devices.Any(d => d.Identifier == lightId)) return;
                _devices.Add(new DeviceItem(lightId, "Test Licht", "127.0.0.1", lightId, "Test Licht", "light", 9998, false, 0, false, 0, false, false, false, Android.Graphics.Color.Transparent, 0, 0, ssid)
                {
                    SourceType = DeviceSourceType.WLED,
                    Type = DeviceType.LightRGB,
                    Group = DeviceGroup.LivingRoom,
                    IsOnline = true,
                    IgnoreConnectionStatus = true,
                    On = true,
                    LightBrightness = 128,
                    LightColor = new Android.Graphics.Color(255, 140, 0)
                });
            }
#endif
        }
        
        /// <summary>
        /// Gets all saved device info from persistence for display in settings.
        /// </summary>
        public static async Task<List<DeviceInfo>> GetAllSavedDevicesAsync()
        {
            try
            {
                return await DevicesPersistence.LoadDeviceInfoAsync();
            }
            catch (Exception)
            {
                return [];
            }
        }
        
        /// <summary>
        /// Sets the hidden state of a device by ID.
        /// Updates both in-memory device and persistence.
        /// </summary>
        public static void SetDeviceHidden(string deviceId, bool hidden)
        {
            try
            {
                lock (_lockObject)
                {
                    // Update in-memory device
                    var device = _devices.FirstOrDefault(d => d.ID == deviceId || d.Identifier == deviceId);
                    if (device != null)
                    {
                        device.Hide = hidden;
                    }
                    
                    // Update in devicesInfo
                    var info = _devicesInfo.FirstOrDefault(i => i.Identifier == deviceId);
                    if (info != null)
                    {
                        info.Hide = hidden;
                    }
                }
                
                // Also update directly in persistence for devices from other SSIDs
                DevicesPersistence.SetDeviceHiddenInPersistence(deviceId, hidden);
                
                // Trigger save
                _saveRequired = true;
                CheckToSave();
                
                // Notify listeners
                _mainHandler.Post(() => ItemsBulkUpdated?.Invoke(null, EventArgs.Empty));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
        
        /// <summary>
        /// Removes a device by ID from both memory and persistent storage.
        /// Also removes related devices (same MAC) and devices that are only in persistence (e.g., from other SSIDs).
        /// </summary>
        public static bool RemoveDevice(string deviceId)
        {
            try
            {
                List<string> removedIds = [];
                
                lock (_lockObject)
                {
                    var device = _devices.FirstOrDefault(d => d.ID == deviceId || d.Identifier == deviceId);
                    if (device != null)
                    {
                        // ? UNIFIED: Cascade delete for related devices (same MAC)
                        var devicesToRemove = new List<DeviceItem> { device };
                        
                        if (!string.IsNullOrEmpty(device.MACAddress))
                        {
                            var related = _devices.Where(x => x.MACAddress == device.MACAddress && x != device).ToList();
                            if (related.Count > 0)
                            {
                                devicesToRemove.AddRange(related);
                            }
                        }
                        
                        // Remove all collected devices
                        foreach (var item in devicesToRemove)
                        {
                            if (_devices.Remove(item))
                            {
                                removedIds.Add(item.ID);
                                _isDataChanged = true;
                                if (item.Type == DeviceType.Camera) SetCameraAccess(item, null);

                                // Function tile removed: the function returns to the parent device's popup
                                if (item.SourceMetadata.GetValue(FunctionOfKey) is { } parentIdentifier
                                    && _devices.Find(d => d.Identifier == parentIdentifier)?.Functions?.Find(f => f.Key == (item.SourceMetadata.GetValue(FunctionTileKey) ?? item.SourceId)) is { } fn)
                                    fn.ShowAsTile = false;

                                // Also remove from devicesInfo
                                var info = _devicesInfo.FirstOrDefault(i => i.Identifier == item.Identifier);
                                if (info != null)
                                {
                                    _devicesInfo.Remove(info);
                                }
                            }
                        }
                    }
                }
                
                // ? FIX: Also remove from persistence directly (for devices from other SSIDs or related devices)
                if (removedIds.Count == 0)
                {
                    // Device not in memory - try removing directly from persistence
                    bool removed = DevicesPersistence.RemoveDeviceFromPersistence(deviceId);
                    if (removed)
                    {
                        removedIds.Add(deviceId);
                    }
                }
                else
                {
                    // Remove all collected devices from persistence
                    foreach (var id in removedIds)
                    {
                        DevicesPersistence.RemoveDeviceFromPersistence(id);
                    }
                }
                
                if (removedIds.Count > 0)
                {
                    // Trigger save
                    _saveRequired = true;
                    CheckToSave();

                    _mainHandler.Post(() => DevicesOverview.RemovePointsForDevices(removedIds));
                    
                    // Notify listeners for each removed device
                    foreach (var id in removedIds)
                    {
                        var removeId = id;
                        _mainHandler.Post(() => ItemRemoved?.Invoke(null, removeId));
                    }
                }
                
                return removedIds.Count > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }
        
        /// <summary>
        /// ? NEW: Batch removal of multiple devices - more efficient than calling RemoveDevice in a loop.
        /// Removes all devices at once without triggering individual events.
        /// </summary>
        /// <param name="deviceIds">List of device IDs to remove</param>
        /// <returns>Number of devices actually removed</returns>
        public static int RemoveDevicesBatch(List<string> deviceIds)
        {
            try
            {
                if (deviceIds == null || deviceIds.Count == 0) return 0;
                
                List<string> removedIds = [];
                List<string> removedIdentifiers = [];
                HashSet<string> idsToRemove = new(deviceIds);
                
                lock (_lockObject)
                {
                    // Collect all devices to remove (including cascade deletes)
                    List<DeviceItem> devicesToRemove = [];
                    HashSet<string> processedMacs = new();
                    
                    foreach (var deviceId in idsToRemove)
                    {
                        var device = _devices.FirstOrDefault(d => d.ID == deviceId || d.Identifier == deviceId);
                        if (device != null && !devicesToRemove.Contains(device))
                        {
                            devicesToRemove.Add(device);
                            
                            // ? Cascade delete: Add related devices with same MAC (only once per MAC)
                            if (!string.IsNullOrEmpty(device.MACAddress) && !processedMacs.Contains(device.MACAddress))
                            {
                                processedMacs.Add(device.MACAddress);
                                var related = _devices.Where(x => x.MACAddress == device.MACAddress && x != device && !devicesToRemove.Contains(x)).ToList();
                                if (related.Count > 0)
                                {
                                    devicesToRemove.AddRange(related);
                                }
                            }
                        }
                    }
                    
                    // Remove all collected devices
                    foreach (var item in devicesToRemove)
                    {
                        if (_devices.Remove(item))
                        {
                            removedIds.Add(item.ID);
                            removedIdentifiers.Add(item.Identifier);
                            _isDataChanged = true;

                            // Also remove from devicesInfo
                            var info = _devicesInfo.FirstOrDefault(i => i.Identifier == item.Identifier);
                            if (info != null)
                            {
                                _devicesInfo.Remove(info);
                            }
                        }
                    }

                }

                // Remove from persistence (outside lock to avoid long lock times)
                foreach (var identifier in removedIdentifiers)
                {
                    DevicesPersistence.RemoveDeviceFromPersistence(identifier);
                }

                // Devices not loaded into memory (e.g. other locations) only exist in persistence
                foreach (var deviceId in idsToRemove.Where(id => !removedIds.Contains(id) && !removedIdentifiers.Contains(id)))
                {
                    if (DevicesPersistence.RemoveDeviceFromPersistence(deviceId))
                        removedIds.Add(deviceId);
                }
                
                if (removedIds.Count > 0)
                {
                    // Trigger save once
                    _saveRequired = true;
                    CheckToSave();

                    var pointIds = removedIds.Concat(removedIdentifiers).ToList();
                    _mainHandler.Post(() => DevicesOverview.RemovePointsForDevices(pointIds));
                    
                    // ? Fire a single bulk update event instead of individual events
                    _mainHandler.Post(() => ItemsBulkUpdated?.Invoke(null, EventArgs.Empty));
                    
                }
                
                return removedIds.Count;
            }
            catch (Exception)
            {
                return 0;
            }
        }
        
        private static string? GetCurrentSSID() => WifiHelper.GetCurrentSSID();

        public static DeviceSourceType GetDeviceSourceType(string deviceID)
        {
            lock (_lockObject)
            {
                var device = _devices.Find(x => x.ID == deviceID);
                return device?.SourceType ?? DeviceSourceType.Unknown;
            }
        }

        /// <summary>
        /// Gets the count of devices by source type
        /// </summary>
        public static int GetDeviceCountBySourceType(DeviceSourceType sourceType)
        {
            lock (_lockObject)
            {
                return _devices.Count(x => x.SourceType == sourceType);
            }
        }

        public static bool FavoriteSet(DeviceSourceType sourceType, string deviceID, bool isFavorite)
        {
            lock (_lockObject)
            {
                var device = _devices.Find(x => x.ID == deviceID);
                if (device != null)
                {
                    device.Favorite = isFavorite;
                    _saveRequired = true;
                    _mainHandler.Post(() => ItemUpdated?.Invoke(null, deviceID));
                    CheckToSave();
                    return device.Favorite;
                }
            }
            return false;
        }

        public static int CallsIncrement(DeviceSourceType sourceType, string deviceID, bool checkInfluence, ref bool changeToSortOrderByUsage)
        {
            lock (_lockObject)
            {
                var device = _devices.Find(x => x.ID == deviceID);
                if (device != null)
                {
                    device.Calls++;
                    _saveRequired = true;
                    CheckToSave();
                    return device.Calls;
                }
            }
            return 0;
        }

        public static void SortOrderSet(List<DeviceCategory> sourceTypes, List<string> sortOrder, bool favoritesMode, bool roomMode = false)
        {
            lock (_lockObject)
            {
                for (int i = 0; i < sortOrder.Count; i++)
                {
                    var id = sortOrder[i];
                    var device = _devices.Find(x => x.ID == id);
                    if (device != null)
                    {
                        if (roomMode)
                        {
                            if (favoritesMode) device.RoomFavoriteSortPosition = i;
                            else device.RoomSortPosition = i;
                        }
                        else if (favoritesMode) device.FavoriteSortPosition = i;
                        else device.SortPosition = i;
                    }
                    else if (TryGetParentAndSensorInfo(id, out string parentId, out string sensorType, out int sensorId)
                        && _devices.Find(x => x.ID == parentId)?.Sensors?.Find(s => s.Id == sensorId && s.Type == sensorType) is { } sensor)
                    {
                        if (roomMode)
                        {
                            if (favoritesMode) sensor.TileRoomFavoriteSortPosition = i;
                            else sensor.TileRoomSortPosition = i;
                        }
                        else if (favoritesMode) sensor.TileFavoriteSortPosition = i;
                        else sensor.TileSortPosition = i;
                    }
                }
                _saveRequired = true;
            }
            CheckToSave();
        }

        private static DeviceInfo? GetDeviceInfo(string identifier)
        {
            return DevicesPersistence.GetDeviceInfo(identifier, _devicesInfo);
        }

        private static DeviceType DetermineShellyDeviceType(string modelType)
        {
            if (string.IsNullOrEmpty(modelType)) return DeviceType.Unknown;
            return DevicesShellyDiscovery.GetDeviceType(modelType);
        }

        private static async Task SetDeviceValues(string deviceId, DeviceChangeFlags changeFlags)
        {
            DeviceItem? device;
            lock (_lockObject)
            {
                device = _devices.Find(x => x.ID == deviceId);
            }

            if (device is null) return;

            var provider = GetProvider(device);
            if (provider is not null)
            {
                await provider.ApplyChangesAsync(device, changeFlags);
            }
        }
        
        
        // Removed duplicate SetWLEDDeviceValues and broken TryAddWLEDDeviceByIP


        public static void NotifyItemCategoryChanged(string deviceId) => _mainHandler.Post(() => ItemCategoryChanged?.Invoke(null, deviceId));

        public static void NotifyItemsBulkUpdated() => _mainHandler.Post(() => ItemsBulkUpdated?.Invoke(null, EventArgs.Empty));

        public static void NotifyItemUpdated(string deviceId)
        {
            var device = GetDevice(deviceId);
            device?.TrackBinaryEvents();
            _mainHandler.Post(() => ItemUpdated?.Invoke(null, deviceId));
            if (device is not null) UpdateFunctionTiles(device);
        }

        // Helper to determine DeviceType from a sensor string type (virtual sensor tiles)
        private static DeviceType GetDeviceTypeForSensor(string sensorType)
        {
            if (string.IsNullOrEmpty(sensorType)) return DeviceType.Unknown;
            if (sensorType.Trim().Equals(SensorTypes.Opening, StringComparison.OrdinalIgnoreCase)) return DeviceType.OpeningSensor;
            return SensorTypes.ToDeviceType(sensorType);
        }

        /// <summary>
        /// Looks up a single visible device by ID without copying the whole device list.
        /// Falls back to the filtered list (e.g. virtual sensor tiles).
        /// </summary>
        public static DeviceItem? GetDevice(string? deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return null;
            lock (_lockObject)
            {
                var direct = _devices.Find(x => x.ID == deviceId && !x.Hide);
                if (direct != null && PassesSsidFilter(direct)) return direct;
            }
            return GetDevices().FirstOrDefault(x => x.ID == deviceId);
        }

        // Only devices of the active location are loaded into _devices; caller must hold _lockObject.
        private static bool PassesSsidFilter(DeviceItem device) => true;

        public static List<DeviceItem> GetDevices(List<DeviceCategory>? sourceTypes = null)
        {
            lock (_lockObject)
            {
                var result = new List<DeviceItem>();

                // Only devices of the active location are loaded into _devices
                IEnumerable<DeviceItem> filteredDevices = _devices.Where(d => !IsPendingDiscovery(d.Identifier));

                List<string>? stringCategories = null;
                if (sourceTypes == null || sourceTypes.Count == 0)
                {
                    result.AddRange(filteredDevices);
                }
                else
                {
                    // ? NEW: Use DisplayCategory for filtering (user's tab preference)
                    stringCategories = sourceTypes.Select(t => t.ToString().ToLower()).ToList();
                    result.AddRange(filteredDevices.Where(x => !string.IsNullOrEmpty(x.DisplayCategory) && stringCategories.Contains(x.DisplayCategory.ToLower())));
                }
                
                // ? NEW: Filter out hidden devices
                result = result.Where(x => !x.Hide).ToList();

                // ? FIX: Expand sensors into virtual devices
                if (stringCategories == null || stringCategories.Count > 0)
                {
                    // Look through ALL devices for sensors that want to be tiles
                    foreach (var device in filteredDevices)
                    {
                        if (device.Sensors != null && device.Sensors.Count > 0)
                        {
                            foreach (var sensor in device.Sensors)
                            {
                                if (sensor.ShowAsTile)
                                {
                                    string virtualId = $"{device.ID}_S_{sensor.Type}_{sensor.Id}";
                                    
                                    // Avoid duplicates in case it was already added (unlikely but safe)
                                    if (result.Any(x => x.ID == virtualId)) continue;
                                    
                                    // Generate default name
                                    string sensorName;
                                    
                                    // Use centralized logic to get sensor display name (localized)
                                    string displayName = GetSensorDisplayName(sensor);
                                    
                                    if (!string.IsNullOrEmpty(sensor.UserName))
                                    {
                                        // User set custom name (which is returned by GetSensorDisplayName) -> use it as is
                                        sensorName = displayName;
                                    }
                                    else
                                    {
                                        // No custom name -> combine device label + localized sensor type
                                        // This ensures tiles like "Living Room Temperature" instead of just "Temperature"
                                        sensorName = $"{device.Label} {displayName}";
                                    }
                                    
                                    string virtualCategory = string.IsNullOrWhiteSpace(sensor.DeviceCategory) ? "sensor" : sensor.DeviceCategory;
                                    if (stringCategories != null && !stringCategories.Contains(virtualCategory))
                                    {
                                        continue;
                                    }

                                    // A room that no longer exists falls back to the room of the device
                                    string? virtualRoom = sensor.TileGroupName == string.Empty
                                        || _customGroups.Contains(sensor.TileGroupName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                                        ? sensor.TileGroupName : device.CustomGroupName;
                                    if (string.IsNullOrEmpty(virtualRoom)) virtualRoom = null;

                                    var virtualDevice = new DeviceItem(
                                        identifier: virtualId,
                                        networkName: device.NetworkName,
                                        networkAddress: device.NetworkAddress,
                                        macAddress: device.MACAddress,
                                        label: sensorName,
                                        category: virtualCategory,
                                        sortPosition: sensor.TileSortPosition ?? device.SortPosition,
                                        favorite: device.Favorite, 
                                        favoriteSortPosition: sensor.TileFavoriteSortPosition ?? device.FavoriteSortPosition,
                                        favoriteButtonShow: false, // Virtual devices cannot be favorited independently (yet)
                                        calls: 0,
                                        hide: false,
                                        isSelected: true,
                                        on: true,
                                        lightColor: Android.Graphics.Color.Transparent,
                                        lightBrightness: 0,
                                        wifiSSID: device.WifiSSID
                                    );
                                    
                                    virtualDevice.SourceType = device.SourceType;
                                    virtualDevice.ShellyModelType = device.ShellyModelType;
                                    virtualDevice.ApplyMainSensor(sensor);
                                    virtualDevice.Group = virtualRoom is null ? DeviceGroup.None : DeviceGroup.Other;
                                    virtualDevice.CustomGroupName = virtualRoom;
                                    virtualDevice.RoomSortPosition = sensor.TileRoomSortPosition ?? device.RoomSortPosition;
                                    virtualDevice.RoomFavoriteSortPosition = sensor.TileRoomFavoriteSortPosition ?? device.RoomFavoriteSortPosition;
                                    virtualDevice.IsOnline = device.IsOnline;
                                    
                                    // ? FIX: Add the original sensor to the virtual device's Sensors list
                                    // This ensures HasActiveWarning works correctly for virtual sensors
                                    virtualDevice.Sensors.Add(sensor);
                                    
                                    // ? FIX: Assign correct DeviceType for virtual sensor tile (safely)
                                    try 
                                    {
                                        virtualDevice.Type = GetDeviceTypeForSensor(sensor.Type);
                                    }
                                    catch 
                                    {
                                        virtualDevice.Type = DeviceType.Unknown;
                                    }
                                    
                                    result.Add(virtualDevice);
                                }
                            }
                        }
                    }
                }
                
                
                return result;
            }
        }
        
        /// <summary>
        /// Returns all non-hidden real devices of the active location.
        /// Sensor virtual-device expansion is intentionally omitted here because callers
        /// (e.g. floor-plan point coloring) only need real devices.
        /// </summary>
        public static List<DeviceItem> GetLocationDevices()
        {
            lock (_lockObject)
            {
                return _devices.Where(x => !x.Hide).ToList();
            }
        }

        /// <summary>
        /// Gets all hidden devices that can be made visible again
        /// </summary>
        public static List<DeviceItem> GetHiddenDevices()
        {
            lock (_lockObject)
            {
                return _devices.Where(x => x.Hide).ToList();
            }
        }
        
        /// <summary>
        /// Makes a hidden device visible again
        /// </summary>
        public static void UnhideDevice(string deviceId)
        {
            lock (_lockObject)
            {
                var device = _devices.FirstOrDefault(x => x.ID == deviceId);
                if (device != null)
                {
                    device.Hide = false;
                    _saveRequired = true;

                    // Notify UI to refresh
                    NotifyItemsBulkUpdated();
                }
            }
        }

        /// <summary>
        /// Sets whether a device (and its sensors) is excluded from the Status Tile.
        /// </summary>
        public static void SetDeviceExcludeFromStatusTile(string deviceId, bool exclude)
        {
            try
            {
                lock (_lockObject)
                {
                    var device = _devices.FirstOrDefault(d => d.ID == deviceId || d.Identifier == deviceId);
                    if (device != null)
                        device.ExcludeFromStatusTile = exclude;

                    var info = _devicesInfo.FirstOrDefault(i => i.Identifier == deviceId);
                    if (info != null)
                        info.ExcludeFromStatusTile = exclude;
                }
                _saveRequired = true;
                CheckToSave();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    // ShellyStatus moved to DevicesModels.cs
}
