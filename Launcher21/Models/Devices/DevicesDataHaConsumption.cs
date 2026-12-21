using System.Collections.Concurrent;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Home Assistant consumption: one synthetic device per HA instance showing the daily consumption of the last
    /// 30 days and today for electricity, gas, water and heat (meters of the HA energy dashboard).
    /// </summary>
    public static partial class DataPoolDevices
    {
        private const string HaConsumptionSourceId = "energy.consumption";
        private static readonly TimeSpan HaConsumptionVisibleInterval = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan HaConsumptionHiddenInterval = TimeSpan.FromMinutes(30);

        private static readonly ConcurrentDictionary<string, ConsumptionData> _consumptions = new(StringComparer.Ordinal);

        public static ConsumptionData? GetConsumption(string deviceId) => _consumptions.GetValueOrDefault(deviceId);

        /// <summary>
        /// Creates/updates the consumption device during import. Returns its identifier, or null when HA has no meters
        /// in the energy dashboard. If HA cannot be queried, the identifier of an already known device is returned to keep it.
        /// </summary>
        private static async Task<string?> ImportHaConsumptionAsync(string connectionId, string baseUrl, string token, CancellationToken ct)
        {
            string identifier = DeviceIdentifiers.Build(DeviceSourceType.HomeAssistant, HaConsumptionSourceId, connectionId);
            HaConsumptionSnapshot? snapshot;
            try
            {
                snapshot = await HomeAssistantClient.GetConsumptionSnapshotAsync(baseUrl, token, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                lock (_lockObject)
                    return _devicesInfo.Exists(x => x.Identifier == identifier) ? identifier : null;
            }
            if (snapshot is null) return null;

            string label = Android.App.Application.Context.GetString(Resource.String.ConsumptionTitle);
            var entity = new HaEntity(HaConsumptionSourceId, "energy", DeviceType.EnergyConsumption, label, default, null, null, null, null);
            var item = CreateHaDeviceItem(connectionId, baseUrl, entity, label, [], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            ApplyHaConsumption(item, snapshot);
            AddDeviceItem(item);
            // AddDeviceItem keeps an existing instance: apply the data to it as well
            DeviceItem? known;
            lock (_lockObject) known = _devices.FirstOrDefault(d => d.Identifier == item.Identifier);
            if (known is not null && !ReferenceEquals(known, item) && ApplyHaConsumption(known, snapshot))
                PostItemUpdates([known.ID]);
            return item.Identifier;
        }

        private static bool ApplyHaConsumption(DeviceItem device, HaConsumptionSnapshot snapshot)
        {
            var data = ConsumptionData.Build(snapshot.Config, snapshot.Units, snapshot.Stats, snapshot.AutoCosts, snapshot.Currency,
                DateTime.Today, TimeZoneInfo.Local);
            bool changed = false;
            if (!device.IsOnline) { device.IsOnline = true; changed = true; }
            if (data.Series.FirstOrDefault() is { } first)
                changed |= device.SetSensorText(ConsumptionData.FormatValue(first.Today ?? 0, first.Unit));
            if (!_consumptions.TryGetValue(device.ID, out var old) || !old.ContentEquals(data)) { _consumptions[device.ID] = data; changed = true; }
            return changed;
        }

        /// <summary>Statistics change once per hour: query rarely, more often while the tile is on screen and after midnight.</summary>
        private static async Task PollHaConsumptionAsync(DeviceItem device, string baseUrl, string token, CancellationToken ct)
        {
            bool loaded = _haInitialStateLoaded.ContainsKey(device.ID);
            bool newDay = _consumptions.TryGetValue(device.ID, out var current) && current.Today != DateTime.Today;
            if (loaded && !newDay && !IsCloudPollDue(device, IsDeviceVisible(device.ID) ? HaConsumptionVisibleInterval : HaConsumptionHiddenInterval))
                return;
            _cloudLastPoll[device.ID] = DateTime.UtcNow;

            HaConsumptionSnapshot? snapshot;
            try
            {
                snapshot = await HomeAssistantClient.GetConsumptionSnapshotAsync(baseUrl, token, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Retry with the normal poll cycle instead of waiting for the full interval
                _cloudLastPoll.TryRemove(device.ID, out _);
                global::Launcher21.AppLog.Swallowed(ex);
                throw new TimeoutException("Home Assistant not reachable", ex);
            }
            _haInitialStateLoaded[device.ID] = 1;

            bool changed;
            lock (_lockObject)
            {
                if (snapshot is null)
                {
                    // Meters were removed from the HA energy dashboard
                    changed = device.IsOnline || _consumptions.ContainsKey(device.ID);
                    device.IsOnline = false;
                    _consumptions.TryRemove(device.ID, out _);
                }
                else changed = ApplyHaConsumption(device, snapshot);
            }
            if (changed) PostItemUpdates([device.ID]);
        }

        /// <summary>Tile came on screen: refresh if the last query is older than the visible interval.</summary>
        private static void OnHaConsumptionBecameVisible(DeviceItem device)
        {
            if (_cloudLastPoll.TryGetValue(device.ID, out var last) && DateTime.UtcNow - last > HaConsumptionVisibleInterval)
                _cloudLastPoll.TryRemove(device.ID, out _);
        }
    }
}
