using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// User-defined location (Standort) like Home, Camper, holiday home. Devices, floor plans
    /// and switch presets are bound to a location; optionally linked to a WLAN SSID for auto-switching.
    /// </summary>
    public sealed class DeviceLocation
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Ssid { get; set; }
    }

    /// <summary>
    /// Manages the list of locations and the globally active location.
    /// </summary>
    public static class DeviceLocations
    {
        public const string HomeId = "home";
        private const string StorageGroup = "DeviceLocations";
        private const string ListKey = "Locations";
        private const string ActiveKey = "ActiveLocationId";

        private static readonly object _lock = new();
        private static List<DeviceLocation>? _locations;

        /// <summary>Fired (on the caller thread) after the active location changed. Parameter: new location id.</summary>
        public static event EventHandler<string>? ActiveLocationChanged;

        public static IReadOnlyList<DeviceLocation> GetAll()
        {
            lock (_lock)
            {
                EnsureLoaded();
                return _locations!.Select(l => new DeviceLocation { Id = l.Id, Name = l.Name, Ssid = l.Ssid }).ToList();
            }
        }

        public static DeviceLocation? Get(string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return GetAll().FirstOrDefault(l => l.Id == id);
        }

        public static string GetName(string? id) => Get(NormalizeId(id))?.Name ?? id ?? string.Empty;

        /// <summary>Devices without location belong to Home.</summary>
        public static string NormalizeId(string? id) => string.IsNullOrEmpty(id) ? HomeId : id;

        public static string ActiveLocationId
        {
            get
            {
                var id = new SimpleStorage("UserSettings").Get(ActiveKey, HomeId);
                return Get(id) is null ? HomeId : id;
            }
        }

        public static DeviceLocation ActiveLocation => Get(ActiveLocationId) ?? GetAll()[0];

        /// <summary>Storage group of the overview (floor plans, tile positions) for a location.</summary>
        public static string GetOverviewStorageName(string? locationId) => $"DevicesOverview_{NormalizeId(locationId)}";

        public static void SetActive(string id, bool raiseEvent = true)
        {
            if (Get(id) is null || id == ActiveLocationId) return;
            new SimpleStorage("UserSettings").Put(ActiveKey, id);
            if (raiseEvent)
                ActiveLocationChanged?.Invoke(null, id);
        }

        public static DeviceLocation Add(string name, string? ssid = null)
        {
            var location = new DeviceLocation
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = name.Trim(),
                Ssid = string.IsNullOrWhiteSpace(ssid) ? null : ssid.Trim()
            };
            lock (_lock)
            {
                EnsureLoaded();
                _locations!.Add(location);
                Save();
            }
            return location;
        }

        public static void Update(string id, string name, string? ssid)
        {
            lock (_lock)
            {
                EnsureLoaded();
                var location = _locations!.FirstOrDefault(l => l.Id == id);
                if (location is null) return;
                location.Name = name.Trim();
                location.Ssid = string.IsNullOrWhiteSpace(ssid) ? null : ssid.Trim();
                // An SSID can only trigger one location
                if (location.Ssid is not null)
                {
                    foreach (var other in _locations!.Where(l => l.Id != id && string.Equals(l.Ssid, location.Ssid, StringComparison.OrdinalIgnoreCase)))
                        other.Ssid = null;
                }
                Save();
            }
        }

        /// <summary>Deletes a location. Home cannot be deleted. Devices of the location are moved to Home or deleted.</summary>
        public static bool Delete(string id, bool deleteDevices = false)
        {
            if (id == HomeId) return false;
            lock (_lock)
            {
                EnsureLoaded();
                if (_locations!.RemoveAll(l => l.Id == id) == 0) return false;
                Save();
            }

            var identifiers = DevicesPersistence.LoadDeviceInfo()
                .Where(d => d.LocationId == id)
                .Select(d => d.Identifier).ToList();
            if (deleteDevices)
                DataPoolDevices.RemoveDevicesBatch(identifiers);
            else
                DevicesPersistence.SetDeviceLocations(identifiers.ToDictionary(i => i, _ => HomeId));
            new SimpleStorage(GetOverviewStorageName(id)).Delete("FloorPlans");

            if (new SimpleStorage("UserSettings").Get(ActiveKey, HomeId) == id)
            {
                new SimpleStorage("UserSettings").Put(ActiveKey, HomeId);
                ActiveLocationChanged?.Invoke(null, HomeId);
            }
            return true;
        }

        public static DeviceLocation? FindBySsid(string? ssid)
        {
            if (string.IsNullOrEmpty(ssid)) return null;
            return GetAll().FirstOrDefault(l => string.Equals(l.Ssid, ssid, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Links the current WLAN to a location that receives its first device, unless the location
        /// already has a WLAN or the WLAN already belongs to another location.
        /// </summary>
        public static void AssignSsidIfUnset(string? locationId, string? ssid)
        {
            if (string.IsNullOrWhiteSpace(ssid)) return;
            ssid = ssid.Trim();
            lock (_lock)
            {
                EnsureLoaded();
                var location = _locations!.FirstOrDefault(l => l.Id == NormalizeId(locationId));
                if (location is null || location.Ssid is not null) return;
                if (_locations!.Any(l => string.Equals(l.Ssid, ssid, StringComparison.OrdinalIgnoreCase))) return;
                location.Ssid = ssid;
                Save();
            }
        }

        private static void EnsureLoaded()
        {
            if (_locations is not null) return;
            try
            {
                var json = new SimpleStorage(StorageGroup).Get(ListKey, string.Empty);
                _locations = string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<List<DeviceLocation>>(json) ?? [];
            }
            catch (Exception exSwallowed)
            {
                global::Launcher21.AppLog.Swallowed(exSwallowed);
                _locations = [];
            }

            if (!_locations.Any(l => l.Id == HomeId))
            {
                _locations.Insert(0, new DeviceLocation { Id = HomeId, Name = "Home" });
                Save();
            }
        }

        private static void Save() =>
            new SimpleStorage(StorageGroup).Put(ListKey, JsonSerializer.Serialize(_locations));
    }
}
