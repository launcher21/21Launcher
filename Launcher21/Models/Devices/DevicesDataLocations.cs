namespace Launcher21.Models.Devices
{
    /// <summary>Device found during a discovery session, offered to the user for location assignment.</summary>
    public sealed class DiscoveryCandidate
    {
        public string Identifier { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public DeviceSourceType SourceType { get; init; }
        /// <summary>Current location; null for devices that were not taken over before.</summary>
        public string? LocationId { get; init; }
        public bool IsNew { get; init; }
    }

    public static partial class DataPoolDevices
    {
        private static readonly object _sessionLock = new();
        private static HashSet<string>? _sessionFound;
        private static HashSet<string>? _sessionNew;
        private static HashSet<string>? _pendingNew;
        private static Dictionary<string, DeviceInfo>? _sessionOtherLocations;
        private static HashSet<string>? _sessionKnown;

        /// <summary>
        /// Starts recording found devices. New devices are temporarily added to the active location
        /// until the user decides in <see cref="ApplyDiscoverySelection"/>.
        /// </summary>
        public static void BeginDiscoverySession()
        {
            lock (_sessionLock)
            {
                if (_sessionFound is not null) return;
            }
            string active = DeviceLocations.ActiveLocationId;
            var saved = DevicesPersistence.LoadDeviceInfo();
            var others = saved.Where(d => DeviceLocations.NormalizeId(d.LocationId) != active).GroupBy(d => d.Identifier).ToDictionary(g => g.Key, g => g.First());
            var known = new HashSet<string>(saved.Select(d => d.Identifier));
            lock (_sessionLock)
            {
                _sessionFound = [];
                _sessionNew = [];
                _sessionOtherLocations = others;
                _sessionKnown = known;
            }
        }

        /// <summary>Ends the session and returns all devices found (new and already known ones).</summary>
        public static List<DiscoveryCandidate> EndDiscoverySession()
        {
            HashSet<string> found, isNew;
            Dictionary<string, DeviceInfo> others;
            lock (_sessionLock)
            {
                if (_sessionFound is null) return [];
                found = _sessionFound;
                isNew = _sessionNew!;
                others = _sessionOtherLocations!;
                _pendingNew = _sessionNew;
                _sessionFound = null;
                _sessionNew = null;
                _sessionOtherLocations = null;
                _sessionKnown = null;
            }

            var result = new List<DiscoveryCandidate>();
            lock (_lockObject)
            {
                foreach (var id in found)
                {
                    var device = _devices.FirstOrDefault(d => d.Identifier == id);
                    if (device is not null)
                    {
                        // Already taken over devices of the active location are not offered again
                        if (!isNew.Contains(id))
                            continue;
                        result.Add(new DiscoveryCandidate
                        {
                            Identifier = id,
                            Label = device.Label,
                            Category = device.DisplayCategory,
                            SourceType = device.SourceType,
                            LocationId = null,
                            IsNew = true
                        });
                    }
                    else if (others.TryGetValue(id, out var info))
                    {
                        result.Add(new DiscoveryCandidate
                        {
                            Identifier = id,
                            Label = string.IsNullOrEmpty(info.Label) ? info.NetworkName ?? id : info.Label,
                            Category = info.DisplayCategory ?? info.DeviceCategory ?? string.Empty,
                            SourceType = info.SourceType,
                            LocationId = DeviceLocations.NormalizeId(info.LocationId),
                            IsNew = false
                        });
                    }
                }
            }
            return result.OrderByDescending(c => c.IsNew).ThenBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Number of devices found / new devices in the running session.</summary>
        public static (int Found, int New) GetDiscoverySessionCounts()
        {
            lock (_sessionLock)
            {
                return _sessionFound is null ? (0, 0) : (_sessionFound.Count, _sessionNew!.Count);
            }
        }

        /// <summary>True if the running session found new devices or devices of another location.</summary>
        public static bool HasDiscoveryCandidates()
        {
            lock (_sessionLock)
            {
                if (_sessionFound is null) return false;
                return _sessionNew!.Count > 0 || _sessionFound.Any(id => _sessionOtherLocations!.ContainsKey(id));
            }
        }

        /// <summary>True while a new device waits for the user's location decision.</summary>
        internal static bool IsPendingDiscovery(string identifier)
        {
            lock (_sessionLock)
            {
                return (_sessionNew is not null && _sessionNew.Contains(identifier))
                    || (_pendingNew is not null && _pendingNew.Contains(identifier));
            }
        }

        /// <summary>
        /// Called by AddDeviceItem
        /// because it already belongs to another location.
        /// </summary>
        private static HashSet<string> _otherLocationIds = [];

        private static void SetOtherLocationIdentifiers(IEnumerable<string> ids)
        {
            lock (_sessionLock) { _otherLocationIds = new HashSet<string>(ids); }
        }

        private static bool RecordDiscoveredDevice(string identifier, bool isNewDevice)
        {
            lock (_sessionLock)
            {
                if (_sessionFound is null) return !_otherLocationIds.Contains(identifier);
                _sessionFound.Add(identifier);
                if (_sessionOtherLocations!.ContainsKey(identifier))
                    return false;
                // Already saved devices are never "new" (would be deleted when rejected)
                if (isNewDevice && !_sessionKnown!.Contains(identifier))
                    _sessionNew!.Add(identifier);
                return true;
            }
        }

        /// <summary>
        /// Applies the user's choice: assigned devices get the location, rejected new devices are removed.
        /// Afterwards the active location is reloaded.
        /// </summary>
        public static async Task ApplyDiscoverySelection(IReadOnlyDictionary<string, string> locationByIdentifier, IReadOnlyCollection<string> rejectedNewIdentifiers)
        {
            var rejected = new HashSet<string>(rejectedNewIdentifiers);
            List<string> removedIds = [];
            lock (_lockObject)
            {
                foreach (var device in _devices.Where(d => rejected.Contains(d.Identifier)).ToList())
                {
                    _devices.Remove(device);
                    removedIds.Add(device.ID);
                }
                _devicesInfo.RemoveAll(i => rejected.Contains(i.Identifier));

                foreach (var device in _devices)
                {
                    if (locationByIdentifier.TryGetValue(device.Identifier, out var loc))
                        device.LocationId = loc;
                }
                foreach (var info in _devicesInfo)
                {
                    if (locationByIdentifier.TryGetValue(info.Identifier, out var loc))
                        info.LocationId = loc;
                }
                _isDataChanged = true;
            }

            foreach (var id in rejected)
                DevicesPersistence.RemoveDeviceFromPersistence(id);

            if (removedIds.Count > 0)
                _mainHandler.Post(() => { foreach (var id in removedIds) ItemRemoved?.Invoke(null, id); });

            await ForceSave().ConfigureAwait(false);
            DevicesPersistence.SetDeviceLocations(locationByIdentifier);
            lock (_sessionLock) { _pendingNew = null; }
            await ReloadDevicesFromStorage().ConfigureAwait(false);
            _ = PollAllDevices(true);
        }
    }
}
