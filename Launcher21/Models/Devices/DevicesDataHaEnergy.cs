using System.Collections.Concurrent;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Home Assistant energy dashboard: one synthetic device per HA instance showing today's energy distribution
    /// (grid, solar, battery, CO2-neutral share, home) from the HA long-term statistics.
    /// </summary>
    public static partial class DataPoolDevices
    {
        private const string HaEnergySourceId = "energy.home";
        private static readonly TimeSpan HaEnergyVisibleInterval = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan HaEnergyHiddenInterval = TimeSpan.FromMinutes(10);

        private static readonly ConcurrentDictionary<string, EnergyFlowData> _energyFlows = new(StringComparer.Ordinal);
        // connectionId -> fossil fuel percentage sensor (null = none), looked up once per import
        private static readonly ConcurrentDictionary<string, string?> _haCo2Entities = new(StringComparer.OrdinalIgnoreCase);

        public static EnergyFlowData? GetEnergyFlow(string deviceId) => _energyFlows.GetValueOrDefault(deviceId);

        /// <summary>
        /// Creates/updates the energy device during import. Returns its identifier, or null when HA has no energy
        /// dashboard. If HA cannot be queried, the identifier of an already known device is returned to keep it.
        /// </summary>
        private static async Task<string?> ImportHaEnergyAsync(string connectionId, string baseUrl, string token, CancellationToken ct)
        {
            string identifier = DeviceIdentifiers.Build(DeviceSourceType.HomeAssistant, HaEnergySourceId, connectionId);
            HaEnergySnapshot? snapshot;
            try
            {
                snapshot = await HomeAssistantClient.GetEnergySnapshotAsync(baseUrl, token, null, true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                lock (_lockObject)
                    return _devicesInfo.Exists(x => x.Identifier == identifier) ? identifier : null;
            }
            if (snapshot is null) return null;
            _haCo2Entities[connectionId] = snapshot.Co2EntityId;

            string label = Android.App.Application.Context.GetString(Resource.String.EnergyFlowToday);
            var entity = new HaEntity(HaEnergySourceId, "energy", DeviceType.EnergyFlow, label, default, null, null, null, null);
            var item = CreateHaDeviceItem(connectionId, baseUrl, entity, label, [], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            ApplyHaEnergy(item, snapshot);
            AddDeviceItem(item);
            // AddDeviceItem keeps an existing instance: apply the data to it as well
            DeviceItem? known;
            lock (_lockObject) known = _devices.FirstOrDefault(d => d.Identifier == item.Identifier);
            if (known is not null && !ReferenceEquals(known, item) && ApplyHaEnergy(known, snapshot))
                PostItemUpdates([known.ID]);
            return item.Identifier;
        }

        private static bool ApplyHaEnergy(DeviceItem device, HaEnergySnapshot snapshot)
        {
            var data = EnergyFlowData.FromHourly(snapshot.Config, snapshot.Hourly, snapshot.FossilEnergy);
            bool changed = false;
            if (!device.IsOnline) { device.IsOnline = true; changed = true; }
            changed |= device.SetSensorText(EnergyFlowData.Format(data.Home));
            if (!_energyFlows.TryGetValue(device.ID, out var old) || old != data) { _energyFlows[device.ID] = data; changed = true; }
            return changed;
        }

        /// <summary>Hourly statistics change once per hour: query rarely, more often while the tile is on screen.</summary>
        private static async Task PollHaEnergyAsync(DeviceItem device, string baseUrl, string token, CancellationToken ct)
        {
            bool loaded = _haInitialStateLoaded.ContainsKey(device.ID);
            if (loaded && !IsCloudPollDue(device, IsDeviceVisible(device.ID) ? HaEnergyVisibleInterval : HaEnergyHiddenInterval))
                return;
            if (!loaded) _cloudLastPoll[device.ID] = DateTime.UtcNow;

            string connectionId = device.SourceConnectionId!;
            bool lookup = !_haCo2Entities.TryGetValue(connectionId, out string? co2);
            HaEnergySnapshot? snapshot;
            try
            {
                snapshot = await HomeAssistantClient.GetEnergySnapshotAsync(baseUrl, token, co2, lookup, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Retry with the normal poll cycle instead of waiting for the full interval
                _cloudLastPoll.TryRemove(device.ID, out _);
                global::Launcher21.AppLog.Swallowed(ex);
                throw new TimeoutException("Home Assistant not reachable", ex);
            }
            if (lookup && snapshot is not null) _haCo2Entities[connectionId] = snapshot.Co2EntityId;
            _haInitialStateLoaded[device.ID] = 1;

            bool changed;
            lock (_lockObject)
            {
                if (snapshot is null)
                {
                    // Energy dashboard was removed in HA
                    changed = device.IsOnline || _energyFlows.ContainsKey(device.ID);
                    device.IsOnline = false;
                    _energyFlows.TryRemove(device.ID, out _);
                }
                else changed = ApplyHaEnergy(device, snapshot);
            }
            if (changed) PostItemUpdates([device.ID]);
        }

        /// <summary>Tile came on screen: refresh if the last query is older than the visible interval.</summary>
        private static void OnHaEnergyBecameVisible(DeviceItem device)
        {
            if (_cloudLastPoll.TryGetValue(device.ID, out var last) && DateTime.UtcNow - last > HaEnergyVisibleInterval)
                _cloudLastPoll.TryRemove(device.ID, out _);
        }
    }
}
