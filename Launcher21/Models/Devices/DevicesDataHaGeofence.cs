using System.Collections.Concurrent;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Home Assistant geofencing: one synthetic radar device per HA instance built from all person.* entities,
    /// positioned relative to zone.home (distance + bearing from coordinates).
    /// </summary>
    public static partial class DataPoolDevices
    {
        private const string HaGeofenceSourceId = "geofence.home";

        // connectionId -> entity_id -> last state (person.* and zone.home)
        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, JsonElement>> _haGeofenceStates = new(StringComparer.OrdinalIgnoreCase);

        private static bool IsHaGeofenceEntity(string entityId) =>
            entityId.StartsWith("person.", StringComparison.OrdinalIgnoreCase)
            || entityId.StartsWith("device_tracker.", StringComparison.OrdinalIgnoreCase)
            || string.Equals(entityId, "zone.home", StringComparison.OrdinalIgnoreCase);

        private static string? HaGeofenceState(JsonElement state) =>
            state.TryGetProperty("state", out var s) && s.GetString() is { } v && v is not ("unknown" or "unavailable") ? v : null;

        private static JsonElement HaAttributes(JsonElement state) =>
            state.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;

        /// <summary>
        /// Entities shown on the radar: persons with a known state, plus GPS trackers (e.g. HA companion app)
        /// that are not assigned to such a person.
        /// </summary>
        private static List<(string Id, JsonElement State)> GetHaGeofenceTargets(ConcurrentDictionary<string, JsonElement> cache)
        {
            var targets = new List<(string, JsonElement)>();
            var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, state) in cache.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!id.StartsWith("person.", StringComparison.OrdinalIgnoreCase) || HaGeofenceState(state) is null) continue;
                targets.Add((id, state));
                if (HaAttributes(state) is { ValueKind: JsonValueKind.Object } a && a.TryGetProperty("device_trackers", out var dt) && dt.ValueKind == JsonValueKind.Array)
                    foreach (var t in dt.EnumerateArray())
                        if (t.GetString() is { } tid) covered.Add(tid);
            }
            foreach (var (id, state) in cache.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!id.StartsWith("device_tracker.", StringComparison.OrdinalIgnoreCase) || covered.Contains(id) || HaGeofenceState(state) is null) continue;
                if (HaAttributes(state) is not { ValueKind: JsonValueKind.Object } a
                    || !a.TryGetProperty("source_type", out var st) || st.GetString() != "gps") continue;
                targets.Add((id, state));
            }
            return targets;
        }

        /// <summary>Creates/updates the geofence device during import. Returns its identifier or null when HA has no persons.</summary>
        private static string? ImportHaGeofence(string connectionId, string baseUrl, IEnumerable<JsonElement> states)
        {
            var cache = new ConcurrentDictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var state in states)
                if (state.TryGetProperty("entity_id", out var e) && e.GetString() is { } id && IsHaGeofenceEntity(id))
                    cache[id] = state.Clone();
            _haGeofenceStates[connectionId] = cache;
            if (GetHaGeofenceTargets(cache).Count == 0) return null;

            var entity = new HaEntity(HaGeofenceSourceId, "geofence", DeviceType.Geofence, "Geofencing", default, null, null, null, null);
            var item = CreateHaDeviceItem(connectionId, baseUrl, entity, "Geofencing", [], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            ApplyHaGeofence(item, connectionId);
            AddDeviceItem(item);
            return item.Identifier;
        }

        /// <summary>Handles a state_changed event for person.* / zone.home. Returns the updated device id, if any.</summary>
        private static string? ProcessHaGeofenceEvent(string connectionId, string entityId, JsonElement newState)
        {
            if (!IsHaGeofenceEntity(entityId)) return null;
            _haGeofenceStates.GetOrAdd(connectionId, _ => new(StringComparer.OrdinalIgnoreCase))[entityId] = newState.Clone();
            var device = _devices.FirstOrDefault(d => d.SourceType == DeviceSourceType.HomeAssistant
                && d.SourceId == HaGeofenceSourceId
                && string.Equals(d.SourceConnectionId, connectionId, StringComparison.OrdinalIgnoreCase));
            return device is not null && ApplyHaGeofence(device, connectionId) ? device.ID : null;
        }

        private static bool ApplyHaGeofence(DeviceItem device, string connectionId)
        {
            if (!_haGeofenceStates.TryGetValue(connectionId, out var cache)) return false;
            (double Lat, double Lon)? home = cache.TryGetValue("zone.home", out var z) ? HaCoordinates(z) : null;

            var blips = new List<GeofenceRadarView.Blip>();
            foreach (var (id, state) in GetHaGeofenceTargets(cache))
            {
                string value = HaGeofenceState(state)!;
                bool atHome = value == "home";
                string name = HaAttributes(state) is { ValueKind: JsonValueKind.Object } a
                    && a.TryGetProperty("friendly_name", out var fn) && fn.GetString() is { Length: > 0 } f ? f : id[(id.IndexOf('.') + 1)..];

                double distance = 1;
                double? bearing = null;
                if (!atHome && home is { } h && HaCoordinates(state) is { } p)
                {
                    double km = HaDistanceKm(h.Lat, h.Lon, p.Lat, p.Lon);
                    // Logarithmic scale: ~1 km near the home ring, ~100 km at the outer ring
                    distance = Math.Clamp(Math.Log10(1 + km) / 2.0, 0, 1);
                    bearing = HaBearing(h.Lat, h.Lon, p.Lat, p.Lon);
                }
                blips.Add(new(name, atHome, distance, bearing));
            }

            bool changed = false;
            if (!device.IsOnline) { device.IsOnline = true; changed = true; }
            bool anyoneHome = blips.Any(b => b.AtHome);
            if (device.On != anyoneHome) { device.On = anyoneHome; changed = true; }
            var ctx = Android.App.Application.Context;
            changed |= device.SetSensorText($"{blips.Count(b => b.AtHome)}/{blips.Count} {ctx.GetString(Resource.String.GeofenceHome)}");
            if (!_geofenceBlips.TryGetValue(device.ID, out var old) || !old.SequenceEqual(blips)) { _geofenceBlips[device.ID] = blips; changed = true; }
            return changed;
        }

        /// <summary>HTTP fallback (socket down / first start after restore): reload persons and zone.home.</summary>
        private static async Task PollHaGeofenceAsync(DeviceItem device, string baseUrl, string token, CancellationToken ct)
        {
            var states = await HomeAssistantClient.GetStatesAsync(baseUrl, token, ct).ConfigureAwait(false);
            var cache = new ConcurrentDictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var state in states)
                if (state.TryGetProperty("entity_id", out var e) && e.GetString() is { } id && IsHaGeofenceEntity(id))
                    cache[id] = state.Clone();
            _haGeofenceStates[device.SourceConnectionId!] = cache;
            _haInitialStateLoaded[device.ID] = 1;
            bool changed;
            lock (_lockObject) changed = ApplyHaGeofence(device, device.SourceConnectionId!);
            if (changed) PostItemUpdates([device.ID]);
        }

        private static (double Lat, double Lon)? HaCoordinates(JsonElement state)
        {
            if (!state.TryGetProperty("attributes", out var a) || a.ValueKind != JsonValueKind.Object) return null;
            if (a.TryGetProperty("latitude", out var la) && la.ValueKind == JsonValueKind.Number
                && a.TryGetProperty("longitude", out var lo) && lo.ValueKind == JsonValueKind.Number)
                return (la.GetDouble(), lo.GetDouble());
            return null;
        }

        private static double HaDistanceKm(double lat1, double lon1, double lat2, double lon2)
        {
            const double r = 6371.0;
            double dLat = (lat2 - lat1) * Math.PI / 180, dLon = (lon2 - lon1) * Math.PI / 180;
            double x = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * r * Math.Atan2(Math.Sqrt(x), Math.Sqrt(1 - x));
        }

        /// <summary>Compass bearing from point 1 to point 2 in degrees (0 = north, clockwise).</summary>
        private static double HaBearing(double lat1, double lon1, double lat2, double lon2)
        {
            double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180, dl = (lon2 - lon1) * Math.PI / 180;
            double y = Math.Sin(dl) * Math.Cos(p2);
            double x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
            return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
        }
    }
}
