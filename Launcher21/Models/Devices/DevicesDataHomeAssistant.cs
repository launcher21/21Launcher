using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Home Assistant integration: connection storage, entity import, control (REST services)
    /// and state push via the WebSocket API (subscribe_events state_changed).
    /// SourceConnectionId = HA instance id, SourceId = entity_id.
    /// </summary>
    public static partial class DataPoolDevices
    {
        private const string HaStorageName = "DeviceConnections";
        private const string HaConnectionsKey = "HaConnections";

        private static readonly ConcurrentDictionary<string, PushConnection> _haSockets = new(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] HaImportDomains = ["light", "switch", "sensor", "binary_sensor", "climate", "cover", "fan", "input_boolean", "lock", "valve", "siren", "humidifier", "button", "input_button", "scene", "script", "water_heater", "media_player", "vacuum", "lawn_mower", "alarm_control_panel", "camera",
            "number", "input_number", "select", "input_select", "update", "event"];

        /// <summary>Domains that are only imported as additional functions of a device, never as own tile.</summary>
        private static readonly string[] HaFunctionOnlyDomains = ["number", "input_number", "select", "input_select", "update"];

        public static string? GetHomeAssistantBaseUrl(string? connectionId) =>
            string.IsNullOrEmpty(connectionId) ? null : NullIfEmpty(new SimpleStorage(HaStorageName).Get($"HaUrl_{connectionId}", string.Empty));

        private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

        /// <summary>
        /// Display name of the HA instance (location_name). Fetched once from HA and cached; falls back to the URL.
        /// </summary>
        public static async Task<string?> GetHomeAssistantNameAsync(string connectionId)
        {
            var storage = new SimpleStorage(HaStorageName);
            string? name = NullIfEmpty(storage.Get($"HaName_{connectionId}", string.Empty));
            if (name is not null) return name;
            var creds = GetHaCredentials(connectionId);
            if (creds is null) return GetHomeAssistantBaseUrl(connectionId);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { name = await HomeAssistantClient.GetLocationNameAsync(creds.Value.BaseUrl, creds.Value.Token, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { name = null; }
            if (string.IsNullOrEmpty(name)) return creds.Value.BaseUrl;
            storage.Put($"HaName_{connectionId}", name);
            return name;
        }

        public static IReadOnlyList<string> GetHomeAssistantConnections()
        {
            string raw = new SimpleStorage(HaStorageName).Get(HaConnectionsKey, string.Empty);
            return raw.Split(';', StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>Stores URL and token of a Home Assistant instance and returns the connection id.</summary>
        public static string SaveHomeAssistantConnection(string baseUrl, string token)
        {
            string id = HomeAssistantClient.BuildConnectionId(baseUrl);
            var storage = new SimpleStorage(HaStorageName);
            storage.Put($"HaUrl_{id}", baseUrl);
            // Remember the home WLAN for local connections; used to switch to the external URL when away
            if (IsLocalNetworkAvailable() && NormalizeSsid(GetCurrentSSID()) is { } ssid && IsLocalHaUrl(baseUrl))
                storage.Put($"HaSsid_{id}", ssid);
            DeviceConnectionStore.SetSecret(id, token);

            var list = GetHomeAssistantConnections().ToList();
            if (!list.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(id);
                storage.Put(HaConnectionsKey, string.Join(';', list));
            }

            // Restart push connection with the new credentials
            if (_haSockets.TryRemove(id, out var conn))
            {
                try { conn.Cts.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            return id;
        }

        private static (string BaseUrl, string Token)? GetHaCredentials(string? connectionId)
        {
            string? url = GetHomeAssistantBaseUrl(connectionId);
            string? token = DeviceConnectionStore.GetSecret(connectionId);
            if (url is null || string.IsNullOrEmpty(token)) return null;
            if (GetHomeAssistantExternalUrl(connectionId) is { } external && IsHomeAssistantRemote(connectionId))
                url = external;
            return (url, token);
        }

        /// <summary>Optional external URL (Nabu Casa / reverse proxy) used outside the home WLAN.</summary>
        public static string? GetHomeAssistantExternalUrl(string? connectionId) =>
            string.IsNullOrEmpty(connectionId) ? null : NullIfEmpty(new SimpleStorage(HaStorageName).Get($"HaExtUrl_{connectionId}", string.Empty));

        public static bool HasHomeAssistantHomeWlan(string connectionId) =>
            !string.IsNullOrEmpty(new SimpleStorage(HaStorageName).Get($"HaSsid_{connectionId}", string.Empty));

        /// <summary>True if the connection only has a local URL and therefore is not reachable outside the home WLAN.</summary>
        internal static bool IsHomeAssistantLocalOnly(string? connectionId) =>
            GetHomeAssistantExternalUrl(connectionId) is null && GetHomeAssistantBaseUrl(connectionId) is { } url && IsLocalHaUrl(url);

        /// <summary>Removes a Home Assistant connection including credentials; devices are kept.</summary>
        public static void RemoveHomeAssistantConnection(string connectionId)
        {
            var storage = new SimpleStorage(HaStorageName);
            var list = GetHomeAssistantConnections().Where(x => !string.Equals(x, connectionId, StringComparison.OrdinalIgnoreCase)).ToList();
            storage.Put(HaConnectionsKey, string.Join(';', list));
            foreach (var key in new[] { "HaUrl_", "HaExtUrl_", "HaSsid_", "HaName_" })
                storage.Put(key + connectionId, string.Empty);
            DeviceConnectionStore.RemoveSecret(connectionId);
            _haLastRemote.TryRemove(connectionId, out _);
            if (_haSockets.TryRemove(connectionId, out var conn))
            {
                try { conn.Cts.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        /// <summary>True if the connection is currently used via its external URL.</summary>
        public static bool IsHomeAssistantUsingExternal(string connectionId) =>
            GetHomeAssistantExternalUrl(connectionId) is not null && IsHomeAssistantRemote(connectionId);

        public static void SetHomeAssistantBaseUrl(string connectionId, string baseUrl)
        {
            new SimpleStorage(HaStorageName).Put($"HaUrl_{connectionId}", baseUrl);
            RestartHaPush(connectionId);
        }

        public static void SetHomeAssistantToken(string connectionId, string token)
        {
            DeviceConnectionStore.SetSecret(connectionId, token);
            RestartHaPush(connectionId);
        }

        public static void SetHomeAssistantHomeWlan(string connectionId, string? ssid) =>
            new SimpleStorage(HaStorageName).Put($"HaSsid_{connectionId}", NormalizeSsid(ssid) ?? string.Empty);

        public static string? GetHomeAssistantHomeWlan(string connectionId) =>
            NullIfEmpty(new SimpleStorage(HaStorageName).Get($"HaSsid_{connectionId}", string.Empty));

        public static void SetHomeAssistantExternalUrl(string connectionId, string? externalUrl)
        {
            new SimpleStorage(HaStorageName).Put($"HaExtUrl_{connectionId}", externalUrl ?? string.Empty);
            RestartHaPush(connectionId);
        }

        /// <summary>True if the home WLAN of the connection is not available (mobile data or another WLAN).</summary>
        private static bool IsHomeAssistantRemote(string? connectionId)
        {
            if (!IsLocalNetworkAvailable()) return true;
            string? home = NormalizeSsid(new SimpleStorage(HaStorageName).Get($"HaSsid_{connectionId}", string.Empty));
            string? current = NormalizeSsid(GetCurrentSSID());
            bool remote = home is not null && current is not null && !string.Equals(home, current, StringComparison.OrdinalIgnoreCase);
            if (connectionId is not null && _haLastRemote.TryGetValue(connectionId, out bool last) && last != remote)
                RestartHaPush(connectionId);
            if (connectionId is not null) _haLastRemote[connectionId] = remote;
            return remote;
        }

        private static readonly ConcurrentDictionary<string, bool> _haLastRemote = new(StringComparer.OrdinalIgnoreCase);

        private static bool IsLocalHaUrl(string url)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var uri) && HomeAssistantClient.IsLocalHost(uri.Host);
        }

        private static void RestartHaPush(string connectionId)
        {
            if (_haSockets.TryRemove(connectionId, out var conn))
            {
                try { conn.Cts.Cancel(); } catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        // -----------------------------------------------------------------------------------------
        // Import
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// Imports all supported entities of the Home Assistant instance as devices.
        /// Must run inside a discovery session (BeginDiscoverySession) so the location assignment is offered afterwards.
        /// Returns the number of imported entities or -1 on error.
        /// </summary>
        public static async Task<int> ImportHomeAssistantEntitiesAsync(string connectionId, CancellationToken ct)
        {
            var creds = GetHaCredentials(connectionId);
            if (creds is null) return -1;

            List<JsonElement> states;
            try
            {
                await EnsureHaTempUnitAsync(connectionId, creds.Value.BaseUrl, creds.Value.Token, ct).ConfigureAwait(false);
                states = await HomeAssistantClient.GetStatesAsync(creds.Value.BaseUrl, creds.Value.Token, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                return -1;
            }

            var deviceMap = await HomeAssistantClient.GetEntityDeviceMapAsync(creds.Value.BaseUrl, creds.Value.Token, ct).ConfigureAwait(false);

            var entities = new List<HaEntity>();
            foreach (var state in states)
            {
                string? entityId = state.TryGetProperty("entity_id", out var e) ? e.GetString() : null;
                if (string.IsNullOrEmpty(entityId) || !entityId.Contains('.')) continue;
                string domain = entityId[..entityId.IndexOf('.')];
                if (!HaImportDomains.Contains(domain)) continue;
                // HA system entities (backup integration) are no smart home devices
                if (entityId.AsSpan(domain.Length + 1).StartsWith("backup", StringComparison.OrdinalIgnoreCase)) continue;

                var attributes = state.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
                deviceMap.TryGetValue(entityId, out var dev);
                bool functionOnly = HaFunctionOnlyDomains.Contains(domain);
                // Number/select/update entities only make sense as function of a HA device
                if (functionOnly && dev.DeviceId is null) continue;
                var type = functionOnly ? DeviceType.Unknown : MapHaDeviceType(domain, attributes, entityId);
                if (type is null) continue;

                string friendly = attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty("friendly_name", out var fn) && fn.GetString() is { Length: > 0 } f
                    ? f
                    : entityId;
                // Entities hidden in HA are not taken over
                if (dev.Hidden) continue;
                entities.Add(new HaEntity(entityId, domain, type.Value, friendly, state,
                    dev.DeviceId, dev.DeviceName, dev.AreaName, dev.Manufacturer, dev.Mac,
                    dev.EntityCategory == "config"
                    || (dev.EntityCategory == "diagnostic" && domain is not ("sensor" or "binary_sensor")), dev.IsMobile));
            }

            var currentEntityIds = new HashSet<string>(entities.Select(x => x.EntityId), StringComparer.OrdinalIgnoreCase);
            var presentIdentifiers = new HashSet<string>(StringComparer.Ordinal);
            int count = 0;
            foreach (var group in entities.GroupBy(x => x.DeviceId ?? x.EntityId, StringComparer.OrdinalIgnoreCase))
            {
                var members = group.ToList();
                bool grouped = members[0].DeviceId is not null;
                if (grouped)
                {
                    count += ImportHaDeviceGroup(connectionId, creds.Value.BaseUrl, members, currentEntityIds, presentIdentifiers);
                    continue;
                }

                // Entity without HA device: own device
                var main = members[0];
                var item = CreateHaDeviceItem(connectionId, creds.Value.BaseUrl, main, main.FriendlyName, [], currentEntityIds);
                item.Manufacturer = main.Manufacturer;
                if (!string.IsNullOrWhiteSpace(main.AreaName))
                    DeviceGroupMapper.Apply(item, main.AreaName);
                ApplyHaState(item, main.State);
                AddDeviceItem(item);
                presentIdentifiers.Add(item.Identifier);
                count++;
            }

            if (ImportHaGeofence(connectionId, creds.Value.BaseUrl, states) is { } geofenceId)
            {
                presentIdentifiers.Add(geofenceId);
                count++;
            }

            if (await ImportHaEnergyAsync(connectionId, creds.Value.BaseUrl, creds.Value.Token, ct).ConfigureAwait(false) is { } energyId)
            {
                presentIdentifiers.Add(energyId);
                count++;
            }

            if (await ImportHaConsumptionAsync(connectionId, creds.Value.BaseUrl, creds.Value.Token, ct).ConfigureAwait(false) is { } consumptionId)
            {
                presentIdentifiers.Add(consumptionId);
                count++;
            }

            MarkMissingAtSource(DeviceSourceType.HomeAssistant, connectionId, presentIdentifiers);

            _saveRequired = true;
            CheckToSave();
            NotifyItemsBulkUpdated();
            return count;
        }

        /// <summary>
        /// Re-reads all sources (HA connections of known devices + network discovery) to sync names
        /// and detect devices missing at their source. Must run inside a discovery session.
        /// </summary>
        public static async Task RefreshAllSourcesAsync(CancellationToken ct)
        {
            List<string> haConnections;
            List<DiscoveryTarget> targets;
            lock (_lockObject)
            {
                haConnections = _devices.Where(d => d.SourceType == DeviceSourceType.HomeAssistant && !string.IsNullOrEmpty(d.SourceConnectionId))
                    .Select(d => d.SourceConnectionId!).Distinct().ToList();
                // Only query sources already used at this location to avoid duplicates via other sources
                targets = _devices.Select(d => MapSourceToDiscoveryTarget(d.SourceType))
                    .OfType<DiscoveryTarget>().Distinct().ToList();
            }
            foreach (var connectionId in haConnections)
            {
                try { await ImportHomeAssistantEntitiesAsync(connectionId, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); }
            }
            foreach (var target in targets)
            {
                ct.ThrowIfCancellationRequested();
                await DiscoverDevices(target).ConfigureAwait(false);
            }
        }

        private static DiscoveryTarget? MapSourceToDiscoveryTarget(DeviceSourceType source) => source switch
        {
            DeviceSourceType.WLED => DiscoveryTarget.WLED,
            DeviceSourceType.Shelly or DeviceSourceType.ShellyBluetooth => DiscoveryTarget.Shelly,
            DeviceSourceType.PhilipsHue => DiscoveryTarget.PhilipsHue,
            DeviceSourceType.Govee or DeviceSourceType.GoveeBle => DiscoveryTarget.Govee,
            DeviceSourceType.Matter => DiscoveryTarget.Matter,
            DeviceSourceType.Wiz => DiscoveryTarget.Wiz,
            DeviceSourceType.Solarman => DiscoveryTarget.Solarman,
            _ => null
        };

        private sealed record HaEntity(string EntityId, string Domain, DeviceType Type, string FriendlyName, JsonElement State,
            string? DeviceId, string? DeviceName, string? AreaName, string? Manufacturer, string? Mac = null, bool IsConfig = false, bool IsMobile = false);

        /// <summary>Metadata key: identifier of the device a function tile was split off from.</summary>
        internal const string FunctionOfKey = "function_of";

        /// <summary>Main function ranking within a HA device (lower = better).</summary>
        private static int HaGroupMainPriority(HaEntity e) => e.Domain switch
        {
            "camera" => -1,
            "media_player" or "vacuum" or "lawn_mower" => 0,
            "light" => 1,
            "climate" or "water_heater" or "humidifier" => 2,
            "cover" or "valve" or "lock" or "alarm_control_panel" => 3,
            "fan" => 4,
            "switch" or "input_boolean" or "siren" => 5,
            _ => 6
        };

        /// <summary>
        /// Imports one HA device as a single tile: the main entity controls the tile, all further controllable
        /// entities become functions (popup or own tile), sensors are attached as sensors. Returns the number of tiles.
        /// </summary>
        private static int ImportHaDeviceGroup(string connectionId, string baseUrl, List<HaEntity> members, ISet<string> currentEntityIds, ISet<string> presentIdentifiers)
        {
            var first = members[0];
            string parentIdentifier = DeviceIdentifiers.Build(DeviceSourceType.HomeAssistant, "device." + first.DeviceId, connectionId);
            var (savedFunctions, savedMainKey) = GetSavedFunctions(parentIdentifier);

            var sensorEntities = members.Where(x => IsHaSensorDomain(x.Domain)).OrderBy(x => HaMainPriority(x.Type)).ToList();
            // Event entities (physical buttons) only define the device if it has no real sensor besides battery
            // (e.g. contact sensors also report events but must stay contact sensors)
            bool hasPrimarySensor = sensorEntities.Exists(x => !x.IsConfig && x.Type != DeviceType.BatterySensor);
            var functionEntities = members.Where(x => !IsHaSensorDomain(x.Domain) && !(x.Domain == "event" && hasPrimarySensor)).ToList();
            var mainCandidates = functionEntities.Where(x => x.Type != DeviceType.Unknown).ToList();
            var main = mainCandidates.FirstOrDefault(x => string.Equals(x.EntityId, savedMainKey, StringComparison.OrdinalIgnoreCase))
                ?? mainCandidates.Where(x => !x.IsConfig).OrderBy(HaGroupMainPriority).ThenBy(x => x.EntityId, StringComparer.Ordinal).FirstOrDefault()
                ?? sensorEntities.FirstOrDefault(x => !x.IsConfig);
            // Devices with only diagnostic/config entities (e.g. Z-Wave node ping, controller statistics) are not imported
            if (main is null) return 0;

            var attached = sensorEntities.Where(x => x != main && !x.IsConfig).ToList();
            var functions = new List<DeviceFunctionItem>();
            var newButtons = new List<DeviceFunctionItem>();
            foreach (var e in functionEntities.Where(x => x != main).OrderBy(HaGroupMainPriority).ThenBy(x => x.FriendlyName, StringComparer.CurrentCultureIgnoreCase))
            {
                // Second cover entity of a cover device (e.g. Z-Wave endpoint 2 of a shutter): slat position
                bool isSlatCover = e.Domain == "cover" && main.Domain == "cover";
                var fn = new DeviceFunctionItem
                {
                    Key = isSlatCover ? e.EntityId + HaCoverPositionSuffix : e.EntityId,
                    Name = HaFunctionName(e),
                    Kind = HaFunctionKind(e.Domain),
                    Type = e.Type,
                    IsConfig = e.IsConfig,
                    CanBeMain = e.Type != DeviceType.Unknown && !e.IsConfig,
                    Slot = (e.IsConfig && e.Domain != "button") || !IsDirectFunction(new DeviceFunctionItem { Kind = HaFunctionKind(e.Domain) })
                        ? DeviceFunctionSlot.None : DeviceFunctionSlot.Right
                };
                if (isSlatCover)
                {
                    fn.Name = Android.App.Application.Context.GetString(Resource.String.CoverTilt) ?? "Tilt";
                    fn.Kind = DeviceFunctionKind.Number;
                    fn.Type = DeviceType.Unknown;
                    fn.CanBeMain = false;
                    fn.Min = 0; fn.Max = 100; fn.Step = 1; fn.Unit = "%";
                    // Endpoint without function (shutter not in venetian blind mode) reports no state: hide.
                    // Cover that can stop keeps Stop on the right button (slat position stays selectable)
                    string coverState = e.State.TryGetProperty("state", out var cs) ? cs.GetString() ?? string.Empty : string.Empty;
                    long mainFeatures = main.State.TryGetProperty("attributes", out var ma) && ma.ValueKind == JsonValueKind.Object
                        && ma.TryGetProperty("supported_features", out var mf) && mf.TryGetInt64(out var mfv) ? mfv : 0;
                    fn.Slot = coverState is "unknown" or "unavailable" or "" || (mainFeatures & 8) != 0 ? DeviceFunctionSlot.None : DeviceFunctionSlot.Right;
                }
                if (savedFunctions.FirstOrDefault(s => string.Equals(s.Key, fn.Key, StringComparison.OrdinalIgnoreCase)) is { } saved)
                {
                    fn.UserName = saved.UserName;
                    fn.Slot = saved.Slot;
                    fn.ShowAsTile = saved.ShowAsTile;
                }
                else if (e.Domain == "button")
                    newButtons.Add(fn);
                ApplyHaFunctionState(fn, e.State);
                functions.Add(fn);
            }
            functions.InsertRange(0, savedFunctions.Where(f => f.Builtin is not null));
            // Venetian blinds: slat angle as own function (right button if the cover cannot stop, else selectable)
            if (main.Domain == "cover" && main.State.TryGetProperty("attributes", out var coverAttr) && coverAttr.ValueKind == JsonValueKind.Object
                && coverAttr.TryGetProperty("current_tilt_position", out _))
            {
                long features = coverAttr.TryGetProperty("supported_features", out var cf) && cf.TryGetInt64(out var cfv) ? cfv : 0;
                var tilt = new DeviceFunctionItem
                {
                    Key = main.EntityId + HaTiltSuffix,
                    Name = Android.App.Application.Context.GetString(Resource.String.CoverTilt) ?? "Tilt",
                    Kind = DeviceFunctionKind.Number, Type = DeviceType.Unknown, Min = 0, Max = 100, Step = 1, Unit = "%",
                    Slot = (features & 8) != 0 ? DeviceFunctionSlot.None : DeviceFunctionSlot.Right
                };
                if (savedFunctions.FirstOrDefault(s => string.Equals(s.Key, tilt.Key, StringComparison.OrdinalIgnoreCase)) is { } savedTilt)
                {
                    tilt.UserName = savedTilt.UserName;
                    tilt.Slot = savedTilt.Slot;
                }
                ApplyHaFunctionState(tilt, main.State);
                functions.Add(tilt);
            }
            DeviceTypeClassifier.AssignFunctionSlots(functions, newButtons);

            string name = !string.IsNullOrEmpty(main.DeviceName) ? main.DeviceName! : main.FriendlyName;
            var item = CreateHaDeviceItem(connectionId, baseUrl, main, name, attached, currentEntityIds, parentIdentifier,
                IsHaRouter(main, members) ? DeviceType.Router
                    : members.Any(m => m.IsMobile) ? DeviceType.MobileDevice
                    : GetHaEnergyDeviceType(main, members));
            item.Manufacturer = main.Manufacturer;
            item.Functions = functions;
            NormalizeFunctionSlots(item);
            item.MainFunctionKey = savedMainKey;
            if (!string.IsNullOrWhiteSpace(main.AreaName))
                DeviceGroupMapper.Apply(item, main.AreaName);
            ApplyHaState(item, main.State);
            foreach (var sub in attached)
                ApplyHaSubSensorState(item, sub.EntityId, sub.State);
            MergeNewHaSensors(item, currentEntityIds);
            AddDeviceItem(item);
            ApplyImportedFunctions(item);
            presentIdentifiers.Add(item.Identifier);
            int count = 1;

            // Own function tiles are created generically as live views (EnsureFunctionTiles)
            return count;
        }

        private static bool ContainsAny(string text, params string[] keywords) =>
            keywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

        private static readonly string[] HaRouterNameKeywords = ["fritz!box", "fritzbox", "router", "speedport", "openwrt", "easybox", "vodafone station"];
        private static readonly string[] HaRouterEntityKeywords = ["external_ip", "reconnect", "wan_status", "connection_uptime", "kbyte_received", "kbyte_sent"];


        /// <summary>Wallbox, battery storage or PV inverter detection (name, manufacturer, entity ids); null otherwise.</summary>
        private static DeviceType? GetHaEnergyDeviceType(HaEntity main, List<HaEntity> members)
        {
            var sensorTypes = members.Select(m => SensorTypes.FromDeviceType(m.Type)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool solar = IsHaSensorDomain(main.Domain) && IsHaSolarDevice(main, main.DeviceName ?? main.FriendlyName, members);
            var type = IsHaSensorDomain(main.Domain) && main.Type is not DeviceType.Unknown ? DeviceType.GenericSensor : main.Type;
            return DeviceTypeClassifier.Classify(type, [main.DeviceName, main.Manufacturer, main.EntityId], sensorTypes, solar);
        }

        /// <summary>Router detection by device name, model, manufacturer or member entity ids.</summary>
        private static bool IsHaRouter(HaEntity main, List<HaEntity> members)
        {
            static bool Match(string? text, string[] keywords) =>
                !string.IsNullOrEmpty(text) && Array.Exists(keywords, k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
            return Match(main.DeviceName, HaRouterNameKeywords)
                || members.Exists(m => Match(m.EntityId, HaRouterEntityKeywords));
        }

        /// <summary>User settings of the functions of an already known device (live device first, then saved info).</summary>
        private static (List<DeviceFunctionItem> Functions, string? MainKey) GetSavedFunctions(string identifier)
        {
            lock (_lockObject)
            {
                if (_devices.Find(d => d.Identifier == identifier) is { } live)
                    return (live.Functions ?? [], live.MainFunctionKey);
                if (_devicesInfo.Find(d => d.Identifier == identifier) is { } info)
                    return (info.Functions ?? [], info.MainFunctionKey);
            }
            return ([], null);
        }

        /// <summary>Transfers functions and main entity of an imported device to the stored device (also when the main entity changed).</summary>
        private static void ApplyImportedFunctions(DeviceItem imported)
        {
            bool changed = false;
            lock (_lockObject)
            {
                var existing = _devices.Find(d => d.Identifier == imported.Identifier);
                if (existing is null) return;
                existing.Functions = imported.Functions;
                existing.MainFunctionKey = imported.MainFunctionKey;
                if (existing.Type != imported.Type || existing.SourceId != imported.SourceId)
                {
                    existing.Type = imported.Type;
                    existing.SourceId = imported.SourceId;
                    existing.Category = imported.Category;
                    existing.On = imported.On;
                    existing.SensorValue = imported.SensorValue;
                    changed = true;
                }
                if (_devicesInfo.Find(i => i.Identifier == existing.Identifier) is { } info)
                {
                    info.Functions = existing.Functions;
                    info.MainFunctionKey = existing.MainFunctionKey;
                    info.Type = existing.Type;
                    info.SourceId = existing.SourceId;
                    info.DeviceCategory = existing.Category;
                }
                _saveRequired = true;
            }
            if (changed) NotifyItemUpdated(imported.Identifier);
        }

        private static DeviceFunctionKind HaFunctionKind(string domain) => domain switch
        {
            "button" or "input_button" or "scene" or "script" => DeviceFunctionKind.Button,
            "number" or "input_number" => DeviceFunctionKind.Number,
            "select" or "input_select" => DeviceFunctionKind.Select,
            "update" or "event" => DeviceFunctionKind.Value,
            _ => DeviceFunctionKind.Switch
        };

        /// <summary>Friendly name without the leading device name (HA prefixes entity names with the device name).</summary>
        private static string HaFunctionName(HaEntity e)
        {
            string n = e.FriendlyName;
            if (!string.IsNullOrEmpty(e.DeviceName) && n.StartsWith(e.DeviceName, StringComparison.OrdinalIgnoreCase) && n.Length > e.DeviceName.Length)
                { string rest = n[e.DeviceName.Length..].TrimStart(' ', '-', ':', '_'); n = rest.Any(char.IsLetter) ? rest : e.EntityId; }
            return n.Length > 0 ? char.ToUpper(n[0], CultureInfo.CurrentCulture) + n[1..] : e.EntityId;
        }

        /// <summary>Applies a HA state object to a function. Returns true if changed.</summary>
        private static bool ApplyHaFunctionState(DeviceFunctionItem fn, JsonElement state)
        {
            string s = state.TryGetProperty("state", out var st) ? st.GetString() ?? string.Empty : string.Empty;
            var attr = state.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
            if (fn.Key.EndsWith(HaCoverPositionSuffix, StringComparison.Ordinal))
            {
                string pv = attr.ValueKind == JsonValueKind.Object && attr.TryGetProperty("current_position", out var cp) && cp.ValueKind == JsonValueKind.Number
                    ? cp.GetInt32().ToString(CultureInfo.InvariantCulture) : fn.State;
                bool pc = fn.State != pv;
                fn.State = pv;
                return pc;
            }
            if (fn.Key.EndsWith(HaTiltSuffix, StringComparison.Ordinal))
            {
                string v = attr.ValueKind == JsonValueKind.Object && attr.TryGetProperty("current_tilt_position", out var tp) && tp.ValueKind == JsonValueKind.Number
                    ? tp.GetInt32().ToString(CultureInfo.InvariantCulture) : fn.State;
                bool c = fn.State != v;
                fn.State = v;
                return c;
            }
            if (fn.Key.EndsWith(HaVolumeSuffix, StringComparison.Ordinal) || fn.Key.EndsWith(HaMuteSuffix, StringComparison.Ordinal))
            {
                string v = fn.State;
                if (attr.ValueKind == JsonValueKind.Object)
                {
                    if (fn.Kind == DeviceFunctionKind.Number && attr.TryGetProperty("volume_level", out var vl) && vl.ValueKind == JsonValueKind.Number)
                        v = ((int)Math.Round(vl.GetDouble() * 100)).ToString(CultureInfo.InvariantCulture);
                    else if (fn.Kind == DeviceFunctionKind.Switch && attr.TryGetProperty("is_volume_muted", out var m) && m.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        v = m.GetBoolean() ? "on" : "off";
                }
                if (fn.Kind == DeviceFunctionKind.Switch && s is "off" or "unavailable" or "unknown") v = "off";
                bool c = fn.State != v;
                fn.State = v;
                return c;
            }
            bool changed = fn.State != s;
            fn.State = s;
            if (attr.ValueKind != JsonValueKind.Object) return changed;
            static double? Num(JsonElement o, string key) =>
                o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            switch (fn.Kind)
            {
                case DeviceFunctionKind.Number:
                    fn.Min = Num(attr, "min") ?? fn.Min;
                    fn.Max = Num(attr, "max") ?? fn.Max;
                    fn.Step = Num(attr, "step") ?? fn.Step;
                    fn.Unit = attr.TryGetProperty("unit_of_measurement", out var u) ? u.GetString() ?? string.Empty : string.Empty;
                    break;
                case DeviceFunctionKind.Select:
                    if (attr.TryGetProperty("options", out var o) && o.ValueKind == JsonValueKind.Array)
                        fn.Options = o.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToList();
                    break;
            }
            return changed;
        }

        private const string HaVolumeSuffix = "#volume";
        private const string HaMuteSuffix = "#mute";
        private const string HaTiltSuffix = "#tilt";
        private const string HaCoverPositionSuffix = "#position";

        /// <summary>HA entity id behind a function key (virtual media functions use "entity#volume" / "entity#mute").</summary>
        private static string HaFunctionEntityId(string key) => key.Contains('#') ? key[..key.IndexOf('#')] : key;

        /// <summary>Volume and mute of a media player as own selectable functions.</summary>
        private static IEnumerable<DeviceFunctionItem> CreateHaMediaSubFunctions(HaEntity mp, string? prefix, List<DeviceFunctionItem> saved)
        {
            var ctx = Android.App.Application.Context;
            string Name(int res, string fallback) => (prefix is null ? string.Empty : prefix + " ") + (ctx.GetString(res) ?? fallback);
            var items = new[]
            {
                new DeviceFunctionItem { Key = mp.EntityId + HaVolumeSuffix, Name = Name(Resource.String.MediaVolume, "Volume"), Kind = DeviceFunctionKind.Number, Type = DeviceType.Unknown, Min = 0, Max = 100, Step = 1, Unit = "%", Slot = prefix is null ? DeviceFunctionSlot.Icon : DeviceFunctionSlot.Right },
                new DeviceFunctionItem { Key = mp.EntityId + HaMuteSuffix, Name = Name(Resource.String.MediaMute, "Mute"), Kind = DeviceFunctionKind.Switch, Type = DeviceType.Unknown, Slot = prefix is null ? DeviceFunctionSlot.Left : DeviceFunctionSlot.Right }
            };
            foreach (var fn in items)
            {
                if (saved.FirstOrDefault(s => string.Equals(s.Key, fn.Key, StringComparison.OrdinalIgnoreCase)) is { } s)
                {
                    fn.UserName = s.UserName;
                    fn.Slot = s.Slot;
                }
                ApplyHaFunctionState(fn, mp.State);
                yield return fn;
            }
        }

        /// <summary>Updates the functions of the device that belong to the given entity. Returns true if changed.</summary>
        private static bool ApplyHaFunctionEntityState(DeviceItem device, string entityId, JsonElement state)
        {
            bool changed = false;
            foreach (var fn in device.Functions?.Where(f => string.Equals(HaFunctionEntityId(f.Key), entityId, StringComparison.OrdinalIgnoreCase)) ?? [])
                changed |= ApplyHaFunctionState(fn, state);
            return changed;
        }

        /// <summary>Calls the HA service matching a function change (switch on/off, button press, number/select value).</summary>
        private static void CallHomeAssistantFunction(DeviceItem device, DeviceFunctionItem function, string value)
        {
            string entityId = HaFunctionEntityId(function.Key);
            if (!entityId.Contains('.')) return;
            var creds = GetHaCredentials(device.SourceConnectionId);
            if (creds is null) return;
            string domain = entityId[..entityId.IndexOf('.')];
            bool on = value == "on";
            var data = new Dictionary<string, object> { ["entity_id"] = entityId };
            string service;
            if (function.Key.EndsWith(HaCoverPositionSuffix, StringComparison.Ordinal))
            {
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var posValue)) return;
                service = "set_cover_position";
                data["position"] = (int)Math.Clamp(Math.Round(posValue), 0, 100);
            }
            else if (function.Key.EndsWith(HaTiltSuffix, StringComparison.Ordinal))
            {
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var tiltValue)) return;
                service = "set_cover_tilt_position";
                data["tilt_position"] = (int)Math.Clamp(Math.Round(tiltValue), 0, 100);
            }
            else if (function.Key.EndsWith(HaVolumeSuffix, StringComparison.Ordinal))
            {
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var vol)) return;
                service = "volume_set";
                data["volume_level"] = Math.Clamp(vol / 100.0, 0, 1);
            }
            else if (function.Key.EndsWith(HaMuteSuffix, StringComparison.Ordinal))
            {
                service = "volume_mute";
                data["is_volume_muted"] = on;
            }
            else switch (function.Kind)
            {
                case DeviceFunctionKind.Button:
                    service = domain is "scene" or "script" ? "turn_on" : "press";
                    break;
                case DeviceFunctionKind.Number:
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return;
                    service = "set_value";
                    data["value"] = number;
                    break;
                case DeviceFunctionKind.Select:
                    service = "select_option";
                    data["option"] = value;
                    break;
                case DeviceFunctionKind.Switch:
                    service = domain switch
                    {
                        "cover" => on ? "open_cover" : "close_cover",
                        "valve" => on ? "open_valve" : "close_valve",
                        "lock" => on ? "lock" : "unlock",
                        "vacuum" => on ? "start" : "return_to_base",
                        "lawn_mower" => on ? "start_mowing" : "dock",
                        "alarm_control_panel" => on ? "alarm_arm_away" : "alarm_disarm",
                        _ => on ? "turn_on" : "turn_off"
                    };
                    break;
                default:
                    return;
            }
            _ = Task.Run(async () =>
            {
                try { await HomeAssistantClient.CallServiceAsync(creds.Value.BaseUrl, creds.Value.Token, domain, service, data).ConfigureAwait(false); }
                catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            });
        }

        private const string HaSensorEntityKeyPrefix = "ha.sensor.";

        /// <summary>HA entity id behind a function (builtins act on the main entity), null for other sources.</summary>
        public static string? GetHaEntityId(DeviceItem device, DeviceFunctionItem function)
        {
            if (device.SourceType != DeviceSourceType.HomeAssistant) return null;
            if (function.Builtin is not null) return string.IsNullOrEmpty(device.SourceId) ? null : device.SourceId;
            // Internal suffixes (#volume, #tilt ...) are not part of the entity id
            int suffix = function.Key.IndexOf('#');
            return suffix > 0 ? function.Key[..suffix] : function.Key;
        }

        /// <summary>HA entity id behind a sensor, null for other sources or derived sensors.</summary>
        public static string? GetHaEntityId(DeviceItem device, SensorItem sensor) =>
            device.SourceType != DeviceSourceType.HomeAssistant ? null
            : device.SourceMetadata.GetValue(HaSensorEntityKeyPrefix + sensor.Id.ToString(CultureInfo.InvariantCulture)) is { Length: > 0 } eid ? eid : null;

        private static bool IsHaSensorDomain(string domain) => domain is "sensor" or "binary_sensor";

        /// <summary>Lower value = better candidate for the main entity of a Home Assistant device.</summary>
        private static int HaMainPriority(DeviceType type) => type switch
        {
            DeviceType.Light or DeviceType.LightWhite or DeviceType.LightRGB or DeviceType.LightCT or DeviceType.LightRGBCT => 0,
            DeviceType.Switch or DeviceType.Plug or DeviceType.Fan => 1,
            DeviceType.Cover => 2,
            DeviceType.TRV or DeviceType.Climate or DeviceType.WaterHeater => 3,
            DeviceType.MotionSensor or DeviceType.PresenceSensor => 4,
            DeviceType.DoorWindowSensor or DeviceType.OpeningSensor => 5,
            DeviceType.FloodSensor or DeviceType.SmokeSensor => 6,
            DeviceType.TemperatureSensor => 7,
            DeviceType.HumiditySensor => 8,
            DeviceType.PressureSensor or DeviceType.IlluminanceSensor => 9,
            DeviceType.PowerMeter =>  10,
            DeviceType.EnergyMeter or DeviceType.VoltageSensor or DeviceType.DistanceSensor => 11,
            DeviceType.InputDigital => 11,
            DeviceType.CO2Sensor or DeviceType.PM25Sensor or DeviceType.PM10Sensor or DeviceType.VOCSensor => 10,
            DeviceType.ProblemSensor => 12,
            DeviceType.TamperSensor => 12,
            DeviceType.ConnectivitySensor => 12,
            DeviceType.BatterySensor => 13,
            _ => 20
        };

        private static string? HaSensorTypeName(DeviceType type) => SensorTypes.FromDeviceType(type);

        /// <summary>Remaining program time in whole minutes from a HA duration (s/min/h) or finish timestamp sensor.</summary>
        private static string HaRemainingMinutes(string s, JsonElement state)
        {
            if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var finish) && s.Contains('-'))
                return Math.Max(0, (int)Math.Ceiling((finish - DateTimeOffset.UtcNow).TotalMinutes)).ToString(CultureInfo.InvariantCulture);
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var num)) return string.Empty;
            string unit = HaUnit(state).Trim();
            double minutes = unit switch { "h" => num * 60, "s" => num / 60, "d" => num * 1440, _ => num };
            return Math.Max(0, (int)Math.Round(minutes)).ToString(CultureInfo.InvariantCulture);
        }

        private static string HaUnit(JsonElement state)
        {
            string unit = state.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object
                && a.TryGetProperty("unit_of_measurement", out var u) ? u.GetString() ?? string.Empty : string.Empty;
            return unit.Length == 0 || unit is "%" or "°C" or "°F" ? unit : " " + unit;
        }

        private const string HaDeviceIdKey = "ha.device_id";

        /// <summary>Entity name without the leading device name ("Bridge Verbindungszustand" -> "Verbindungszustand").</summary>
        private static string? HaSensorName(HaEntity entity, string? deviceName)
        {
            string n = entity.FriendlyName?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(deviceName) && n.StartsWith(deviceName, StringComparison.OrdinalIgnoreCase))
                n = n[deviceName.Length..].Trim(' ', '-', ':', '_');
            return n.Length == 0 ? null : n;
        }

        private static DeviceItem CreateHaDeviceItem(string connectionId, string baseUrl, HaEntity main, string name, List<HaEntity> subSensors, ISet<string> currentEntityIds, string? identifier = null, DeviceType? typeOverride = null)
        {
            var deviceType = typeOverride ?? main.Type;
            string id = identifier ?? DeviceIdentifiers.Build(DeviceSourceType.HomeAssistant, main.EntityId, connectionId);
            DeviceItem item;
            lock (_lockObject)
            {
                // Entity id renamed in HA: reuse the existing device of the same HA device whose entity vanished
                if (identifier is null && !_devicesInfo.Exists(x => x.Identifier == id) && !string.IsNullOrEmpty(main.DeviceId))
                {
                    var renamed = _devicesInfo.Find(x => x.SourceType == DeviceSourceType.HomeAssistant
                        && x.SourceConnectionId == connectionId
                        && x.Type == main.Type
                        && x.SourceMetadata?.GetValueOrDefault(HaDeviceIdKey) == main.DeviceId
                        && !string.IsNullOrEmpty(x.SourceId) && !currentEntityIds.Contains(x.SourceId));
                    if (renamed is not null) id = renamed.Identifier;
                }
                var savedInfo = _devicesInfo.Find(x => x.Identifier == id);
                string label = savedInfo is { IsNameCustomized: true } && !string.IsNullOrEmpty(savedInfo.Label) ? savedInfo.Label : name;
                item = new DeviceItem(id, main.EntityId, baseUrl, id, label, DevicesPersistence.MapDeviceTypeToCategory(deviceType),
                    savedInfo?.SortPosition ?? _devices.Count + 1, savedInfo?.Favorite ?? false,
                    savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                    true, savedInfo?.Calls ?? 0, savedInfo?.Hide ?? false, true, false,
                    Android.Graphics.Color.White, 254)
                {
                    SourceType = DeviceSourceType.HomeAssistant,
                    SourceId = main.EntityId,
                    SourceConnectionId = connectionId,
                    Type = deviceType,
                    IsOnline = true,
                    IsNameCustomized = savedInfo?.IsNameCustomized ?? false
                };
                if (!string.IsNullOrEmpty(main.DeviceId))
                    item.SourceMetadata.SetValue(HaDeviceIdKey, main.DeviceId);
                // Physical MAC from the HA device registry: lets duplicate detection match directly discovered devices
                if (!string.IsNullOrEmpty(main.Mac))
                    item.MACAddress = main.Mac;

                // Sensor list: main sensor (for sensor devices) + attached sub-sensor entities
                var sensorSources = new List<HaEntity>();
                if (IsHaSensorDomain(main.Domain)) sensorSources.Add(main);
                sensorSources.AddRange(subSensors);

                // Device temperature (CPU, router, plug): ambient limits do not apply
                bool isTechnicalDevice = SensorWarningDefaults.IsTechnicalDeviceType(deviceType);
                var saved = savedInfo?.Sensors ?? [];
                var sensors = new List<SensorItem>();
                int nextId = 1;
                foreach (var src in sensorSources)
                {
                    string? typeName = HaSensorTypeName(src.Type);
                    if (typeName is null) continue;
                    int sensorId = nextId++;
                    var sensor = saved.FirstOrDefault(s => s.Id == sensorId && s.Type == typeName);
                    if (sensor is null)
                    {
                        sensor = new SensorItem { Id = sensorId, Type = typeName, Value = string.Empty, ShowOnDeviceTile = SensorTypes.ShowAsBadgeByDefault(typeName, deviceType) };
                        SensorWarningDefaults.ApplyDefaults(sensor, isTechnicalDevice);
                    }
                    else if (isTechnicalDevice)
                        SensorWarningDefaults.ApplyDefaults(sensor, true);
                    sensor.Unit = typeName == SensorTypes.Remaining ? " min" : HaUnit(src.State);
                    sensor.SourceName = HaSensorName(src, main.DeviceName ?? name);
                    sensors.Add(sensor);
                    item.SourceMetadata.SetValue(HaSensorEntityKeyPrefix + sensorId.ToString(CultureInfo.InvariantCulture), src.EntityId);
                }
                // Router without HA connectivity entity: derive online/offline from the device availability
                if (deviceType == DeviceType.Router && !sensors.Exists(s => s.Type == SensorTypes.Connectivity))
                {
                    int sensorId = nextId++;
                    var sensor = saved.FirstOrDefault(s => s.Id == sensorId && s.Type == SensorTypes.Connectivity)
                        ?? new SensorItem { Id = sensorId, Type = SensorTypes.Connectivity, ShowOnDeviceTile = true };
                    sensor.Unit = string.Empty;
                    sensor.SourceName = main.DeviceName ?? name;
                    sensor.Value = item.IsOnline ? "1" : "0";
                    sensors.Add(sensor);
                }
                if (item.IsLight)
                    foreach (var s in sensors) s.IsDefaultSensor = false;
                else if (sensors.Count > 0 && (!sensors.Any(s => s.IsDefaultSensor)
                    // Device became a router: connection state replaces the previous main value once
                    || (deviceType == DeviceType.Router && savedInfo?.Type != DeviceType.Router)))
                {
                    foreach (var s in sensors) s.IsDefaultSensor = false;
                    if (SensorTypes.ResolveMainSensor(sensors, item.Type) is { } mainSensor)
                        mainSensor.IsDefaultSensor = true;
                }

                // Solar producer: saved choice wins; HA-specific hint (entity ids) for new devices,
                // group and sensor defaults are applied centrally (DeviceTypeClassifier.ClassifyNewDevice)
                item.IsSolarProducer = savedInfo?.IsSolarProducer
                    ?? (sensors.Any(s => s.Type == SensorTypes.Power) && IsHaSolarDevice(main, name, subSensors));
                if (savedInfo is not null)
                    item.SolarPeakPower = savedInfo.SolarPeakPower;
                item.Sensors = sensors;
            }
            return item;
        }

        private static bool IsHaSolarDevice(HaEntity main, string name, List<HaEntity> subSensors)
        {
            static bool Match(string? text) => DeviceTypeClassifier.Matches(text, DeviceTypeClassifier.SolarKeywords);
            static bool MatchPv(string? entityId) =>
                !string.IsNullOrEmpty(entityId) && (entityId.Contains("_pv", StringComparison.OrdinalIgnoreCase) || entityId.Contains(".pv", StringComparison.OrdinalIgnoreCase));
            return Match(name) || Match(main.DeviceName) || Match(main.Manufacturer) || Match(main.EntityId) || MatchPv(main.EntityId)
                || subSensors.Exists(s => Match(s.EntityId) || MatchPv(s.EntityId));
        }

        /// <summary>
        /// Adds sensor entities that are new in HA to an already taken over device (e.g. after a firmware update).
        /// </summary>
        private static void MergeNewHaSensors(DeviceItem imported, ISet<string> currentEntityIds)
        {
            lock (_lockObject)
            {
                var existing = _devices.Find(d => d.Identifier == imported.Identifier);
                if (existing is null) return;
                if (imported.SourceMetadata.GetValue(HaDeviceIdKey) is { } haDeviceId)
                    existing.SourceMetadata.SetValue(HaDeviceIdKey, haDeviceId);
                var known = new HashSet<string>(GetHaSensorEntities(existing).Select(x => x.EntityId), StringComparer.OrdinalIgnoreCase);
                // Sensors whose entity no longer exists in HA (entity id renamed) can be reassigned
                var stale = GetHaSensorEntities(existing).Where(x => !currentEntityIds.Contains(x.EntityId)).Select(x => x.Sensor).ToList();
                var sensors = existing.Sensors?.ToList() ?? [];
                // Derived router connectivity (no entity) is taken over by a real HA connectivity entity
                stale.AddRange(sensors.Where(s => s.Type == SensorTypes.Connectivity
                    && string.IsNullOrEmpty(existing.SourceMetadata.GetValue(HaSensorEntityKeyPrefix + s.Id.ToString(CultureInfo.InvariantCulture)))));
                int nextId = sensors.Count > 0 ? sensors.Max(s => s.Id) + 1 : 1;
                bool added = false;
                foreach (var (sensor, entityId) in GetHaSensorEntities(imported))
                {
                    if (known.Contains(entityId)) continue;
                    if (stale.FirstOrDefault(s => s.Type == sensor.Type) is { } reuse)
                    {
                        stale.Remove(reuse);
                        existing.SourceMetadata.SetValue(HaSensorEntityKeyPrefix + reuse.Id.ToString(CultureInfo.InvariantCulture), entityId);
                        _saveRequired = true;
                        continue;
                    }
                    var copy = new SensorItem { Id = nextId++, Type = sensor.Type, Value = sensor.Value, Unit = sensor.Unit, ShowOnDeviceTile = true };
                    SensorWarningDefaults.ApplyDefaults(copy, SensorWarningDefaults.IsTechnicalDeviceType(existing.Type));
                    sensors.Add(copy);
                    existing.SourceMetadata.SetValue(HaSensorEntityKeyPrefix + copy.Id.ToString(CultureInfo.InvariantCulture), entityId);
                    added = true;
                }
                if (!added) return;
                if (!existing.IsLight && !sensors.Any(s => s.IsDefaultSensor) && SensorTypes.ResolveMainSensor(sensors, existing.Type) is { } newMain) newMain.IsDefaultSensor = true;
                existing.Sensors = sensors;
                _saveRequired = true;
            }
        }

        /// <summary>Entity ids of all sensors attached to the device (sensor id → entity id).</summary>
        private static IEnumerable<(SensorItem Sensor, string EntityId)> GetHaSensorEntities(DeviceItem device)
        {
            var sensors = device.Sensors;
            if (sensors is null) yield break;
            foreach (var sensor in sensors.ToList())
            {
                string? eid = device.SourceMetadata.GetValue(HaSensorEntityKeyPrefix + sensor.Id.ToString(CultureInfo.InvariantCulture));
                if (!string.IsNullOrEmpty(eid)) yield return (sensor, eid);
            }
        }

        /// <summary>Updates the sensor(s) of the device that belong to the given entity. Returns true if changed.</summary>
        private static bool ApplyHaSubSensorState(DeviceItem device, string entityId, JsonElement state)
        {
            bool changed = false;
            string s = state.TryGetProperty("state", out var st) ? st.GetString() ?? string.Empty : string.Empty;
            foreach (var (sensor, eid) in GetHaSensorEntities(device))
            {
                if (!string.Equals(eid, entityId, StringComparison.OrdinalIgnoreCase)) continue;
                string value;
                if (s is "unavailable" or "unknown")
                    value = string.Empty;
                else if (sensor.Type == SensorTypes.Connectivity && entityId.EndsWith("_wifi_connection", StringComparison.OrdinalIgnoreCase))
                    value = s.Length > 0 && !s.Contains("not connected", StringComparison.OrdinalIgnoreCase) ? "1" : "0";
                else if (sensor.IsBinarySensor)
                    value = s.ToLowerInvariant() is "on" or "open" or "detected" or "home" or "alarm" or "smoke" or "emergency" or "triggered" ? "1" : "0";
                else if (sensor.Type == SensorTypes.Remaining)
                    value = HaRemainingMinutes(s, state);
                else
                    value = double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var num)
                        ? num.ToString("0.##", CultureInfo.InvariantCulture)
                        : s;
                if (HaUnit(state) is var unit && UnitsService.IsTemperatureUnit(unit) && sensor.Unit != unit)
                {
                    sensor.Unit = unit;
                    changed = true;
                }
                if (DeviceItem.ReportSensorValue(sensor, value, HaReportTime(state))) changed = true;
            }
            device.Log(() => $"Home Assistant {entityId}: {s}");
            return changed;
        }

        /// <summary>Time HA last received a report of the entity (last_reported, else last_updated).</summary>
        private static DateTime? HaReportTime(JsonElement state) =>
            (state.TryGetProperty("last_reported", out var lr) || state.TryGetProperty("last_updated", out lr))
            && lr.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(lr.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto)
                ? dto.UtcDateTime : null;

        private static DeviceType? MapHaDeviceType(string domain, JsonElement attributes, string? entityId = null)
        {
            string? deviceClass = attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty("device_class", out var dc) ? dc.GetString() : null;
            string friendlyName = attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty("friendly_name", out var fnm) ? fnm.GetString() ?? string.Empty : string.Empty;
            // Smoke detectors without a matching device_class (e.g. enum sensors or binary sensors without class)
            bool looksLikeSmoke = $"{entityId} {friendlyName}".ToLowerInvariant() is var n
                && (n.Contains("smoke") || n.Contains("rauch"));
            switch (domain)
            {
                case "light":
                    var modes = attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty("supported_color_modes", out var m) && m.ValueKind == JsonValueKind.Array
                        ? m.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToHashSet()
                        : [];
                    bool color = modes.Overlaps(["hs", "rgb", "rgbw", "rgbww", "xy"]);
                    bool ct = modes.Contains("color_temp") || modes.Contains("rgbww");
                    if (color) return ct ? DeviceType.LightRGBCT : DeviceType.LightRGB;
                    if (ct) return DeviceType.LightCT;
                    if (modes.Contains("brightness")) return DeviceType.LightWhite;
                    return DeviceType.Light;
                case "fan":
                    return DeviceType.Fan;
                case "switch":
                case "input_boolean":
                case "siren":
                case "humidifier":
                    return deviceClass == "outlet" ? DeviceType.Plug : DeviceType.Switch;
                case "lock":
                case "alarm_control_panel":
                    return DeviceType.Lock;
                case "button":
                case "input_button":
                case "scene":
                case "script":
                    return DeviceType.Button;
                case "event":
                    // Physical buttons/remotes report presses as event entities (read-only)
                    return deviceClass is null or "button" or "doorbell" ? DeviceType.Button : null;
                case "valve":
                    return DeviceType.Valve;
                case "cover":
                    return DeviceType.Cover;
                case "climate":
                    return DeviceType.Climate;
                case "water_heater":
                    return DeviceType.WaterHeater;
                case "media_player":
                    return (deviceClass ?? "") switch
                    {
                        "tv" => DeviceType.TV,
                        "speaker" or "receiver" => DeviceType.Speaker,
                        _ => DeviceType.MediaPlayer
                    };
                case "vacuum":
                    return DeviceType.Vacuum;
                case "lawn_mower":
                    return DeviceType.LawnMower;
                case "camera":
                    return DeviceType.Camera;
                case "binary_sensor":
                    return deviceClass switch
                    {
                        "motion" or "occupancy" or "presence" => DeviceType.MotionSensor,
                        "door" or "window" or "opening" or "garage_door" => DeviceType.DoorWindowSensor,
                        "moisture" => DeviceType.FloodSensor,
                        "smoke" or "gas" or "carbon_monoxide" => DeviceType.SmokeSensor,
                        "tamper" or "vibration" => DeviceType.TamperSensor,
                        "problem" or "safety" or "battery" => DeviceType.ProblemSensor,
                        "battery_charging" => DeviceType.ChargingSensor,
                        "plug" when entityId?.EndsWith("_is_charging", StringComparison.OrdinalIgnoreCase) == true => DeviceType.ChargingSensor,
                        "connectivity" => DeviceType.ConnectivitySensor,
                        _ when looksLikeSmoke => DeviceType.SmokeSensor,
                        _ => DeviceType.InputDigital
                    };
                case "sensor":
                    return deviceClass switch
                    {
                        "temperature" => DeviceType.TemperatureSensor,
                        "humidity" => DeviceType.HumiditySensor,
                        "pressure" or "atmospheric_pressure" => DeviceType.PressureSensor,
                        "illuminance" => DeviceType.IlluminanceSensor,
                        "battery" => DeviceType.BatterySensor,
                        "voltage" => DeviceType.VoltageSensor,
                        "power" => DeviceType.PowerMeter,
                        "energy" => DeviceType.EnergyMeter,
                        "distance" => DeviceType.DistanceSensor,
                        "carbon_dioxide" => DeviceType.CO2Sensor,
                        "pm25" => DeviceType.PM25Sensor,
                        "pm10" => DeviceType.PM10Sensor,
                        "volatile_organic_compounds" or "volatile_organic_compounds_parts" => DeviceType.VOCSensor,
                        "duration" when DeviceTypeClassifier.Matches($"{entityId} {friendlyName}", DeviceTypeClassifier.RemainingTimeKeywords) => DeviceType.RemainingSensor,
                        "timestamp" when DeviceTypeClassifier.Matches($"{entityId} {friendlyName}", DeviceTypeClassifier.FinishTimeKeywords) => DeviceType.RemainingSensor,
                        // HA Companion app: WLAN name, "<not connected>" without WLAN
                        null when entityId?.EndsWith("_wifi_connection", StringComparison.OrdinalIgnoreCase) == true => DeviceType.ConnectivitySensor,
                        _ when looksLikeSmoke => DeviceType.SmokeSensor,
                        _ => null
                    };
                default:
                    return null;
            }
        }

        /// <summary>Updates the derived connectivity sensor of a router (no HA entity) from its online state.</summary>
        private static bool SyncHaRouterConnectivity(DeviceItem device)
        {
            if (device.Type != DeviceType.Router || device.Sensors is null) return false;
            bool changed = false;
            bool HasEntity(SensorItem s) => device.SourceMetadata.GetValue(HaSensorEntityKeyPrefix + s.Id.ToString(CultureInfo.InvariantCulture)) is { Length: > 0 };
            // A real HA connectivity entity exists: drop derived duplicates
            if (device.Sensors.Any(s => s.Type == SensorTypes.Connectivity && HasEntity(s))
                && device.Sensors.Any(s => s.Type == SensorTypes.Connectivity && !HasEntity(s)))
            {
                var remaining = device.Sensors.Where(s => s.Type != SensorTypes.Connectivity || HasEntity(s)).ToList();
                if (!remaining.Any(s => s.IsDefaultSensor) && SensorTypes.ResolveMainSensor(remaining, device.Type) is { } newMain)
                    newMain.IsDefaultSensor = true;
                device.Sensors = remaining;
                _saveRequired = true;
                return true;
            }
            string value = device.IsOnline ? "1" : "0";
            foreach (var sensor in device.Sensors.ToList())
            {
                if (sensor.Type != SensorTypes.Connectivity) continue;
                if (device.SourceMetadata.GetValue(HaSensorEntityKeyPrefix + sensor.Id.ToString(CultureInfo.InvariantCulture)) is { Length: > 0 }) continue;
                if (DeviceItem.ReportSensorValue(sensor, value, DateTime.Now)) changed = true;
            }
            return changed;
        }

        /// <summary>Applies a Home Assistant state object to the device. Returns true if something changed.</summary>
        private static bool ApplyHaState(DeviceItem device, JsonElement state)
        {
            bool changed = false;
            string s = state.TryGetProperty("state", out var st) ? st.GetString() ?? string.Empty : string.Empty;
            var attr = state.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
            bool hasAttr = attr.ValueKind == JsonValueKind.Object;
            if (hasAttr && attr.TryGetProperty("supported_features", out var sf) && sf.ValueKind == JsonValueKind.Number && sf.TryGetInt64(out var sfv))
                _haFeatures[device.ID] = sfv;

            bool unavailable = s is "unavailable";
            if (unavailable)
            {
                bool offlineChanged = SetOfflineUnlessIgnored(device);
                return SyncHaRouterConnectivity(device) | offlineChanged;
            }
            if (!device.IsOnline) { device.IsOnline = true; changed = true; }
            if (SyncHaRouterConnectivity(device)) changed = true;

            string domain = device.SourceId is { } eid && eid.Contains('.') ? eid[..eid.IndexOf('.')] : string.Empty;
            _haLastState[device.ID] = s;
            bool on = domain switch
            {
                "cover" => s is "open" or "opening",
                "valve" => s is "open" or "opening",
                "lock" => s is "locked" or "locking",
                "climate" => s is not "off",
                "water_heater" => s is not "off",
                "media_player" => s is "playing" or "buffering",
                "vacuum" => s is "cleaning",
                "lawn_mower" => s is "mowing",
                "camera" => s is "recording" or "streaming",
                "alarm_control_panel" => s.StartsWith("armed", StringComparison.Ordinal) || s is "arming" or "pending" or "triggered",
                _ => s.ToLowerInvariant() is "on" or "open" or "home" or "detected" or "alarm" or "smoke" or "emergency" or "triggered"
            };
            if (device.On != on)
            {
                device.On = on;
                changed = true;
                if (!on) LightEffectEngine.StopEffect(new List<DeviceItem> { device });
            }

            if (domain == "light" && hasAttr)
            {
                if (attr.TryGetProperty("brightness", out var b) && b.ValueKind == JsonValueKind.Number)
                {
                    byte bri = (byte)Math.Clamp(b.GetInt32(), 1, 254);
                    if (device.LightBrightness != bri && !LightEffectEngine.IsEffectActiveFor(device)) { device.LightBrightness = bri; changed = true; }
                }
                string? colorMode = attr.TryGetProperty("color_mode", out var cm) ? cm.GetString() : null;
                if (colorMode == "color_temp" && attr.TryGetProperty("color_temp", out var ct) && ct.ValueKind == JsonValueKind.Number)
                {
                    changed |= ApplyReportedColorTemperature(device, ct.GetInt32());
                }
                else if (attr.TryGetProperty("rgb_color", out var rgb) && rgb.ValueKind == JsonValueKind.Array && rgb.GetArrayLength() >= 3)
                {
                    var color = Android.Graphics.Color.Rgb(rgb[0].GetInt32(), rgb[1].GetInt32(), rgb[2].GetInt32());
                    if (device.LightColor.ToArgb() != color.ToArgb()) { device.LightColor = color; changed = true; }
                    if (colorMode is not null && colorMode != "color_temp" && device.LightColorTemperature != 0 && device.Type == DeviceType.LightRGBCT)
                    {
                        device.LightColorTemperature = 0;
                        changed = true;
                    }
                }
                if (attr.TryGetProperty("effect_list", out var fx) && fx.ValueKind == JsonValueKind.Array)
                {
                    string list = string.Join('|', fx.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrEmpty(x)));
                    if (device.SourceMetadata.GetValue(SourceMetadataKeys.EffectList) != NullIfEmpty(list))
                    {
                        device.SourceMetadata.SetValue(SourceMetadataKeys.EffectList, list);
                        changed = true;
                    }
                }
            }

            string? sensorValue = null;
            (double Value, string Unit, string Format)? reading = null;
            switch (domain)
            {
                case "sensor" when device.Type == DeviceType.SmokeSensor:
                    sensorValue = s is "unavailable" or "unknown" ? string.Empty : GetLocalizedSensorValue(device.Type, on ? "1" : "0");
                    break;
                case "sensor":
                    string unit = hasAttr && attr.TryGetProperty("unit_of_measurement", out var u) ? u.GetString() ?? string.Empty : string.Empty;
                    if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
                        reading = UnitsService.IsTemperatureUnit(unit)
                            ? (UnitsService.ToCelsius(num, unit), SensorTypes.GetCanonicalUnit(SensorTypes.Temperature), "0.#")
                            : (num, unit, "0.#");
                    else
                        sensorValue = $"{s} {unit}".Trim();
                    break;
                case "binary_sensor":
                    sensorValue = GetLocalizedSensorValue(device.Type, on ? "1" : "0");
                    break;
                case "event":
                    if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var pressed))
                    {
                        var local = pressed.ToLocalTime();
                        if (device.LastTriggered != local) { device.LastTriggered = local; changed = true; }
                    }
                    break;
                case "lock":
                    sensorValue = Android.App.Application.Context.GetString(s switch
                    {
                        "locked" or "locking" => Resource.String.LockLocked,
                        "jammed" => Resource.String.LockJammed,
                        _ => Resource.String.LockUnlocked
                    });
                    break;
                case "valve":
                    if (hasAttr && attr.TryGetProperty("current_position", out var vpos) && vpos.ValueKind == JsonValueKind.Number)
                        _haValvePosition[device.ID] = Math.Clamp(vpos.GetInt32(), 0, 100);
                    sensorValue = _haValvePosition.TryGetValue(device.ID, out var vp) && on
                        ? string.Create(CultureInfo.InvariantCulture, $"{vp} %")
                        : Android.App.Application.Context.GetString(on ? Resource.String.Open : Resource.String.Closed);
                    break;
                case "cover":
                    if (hasAttr && attr.TryGetProperty("device_class", out var cdc) && cdc.ValueKind == JsonValueKind.String
                        && device.SourceMetadata.GetValue(SourceMetadataKeys.CoverClass) != cdc.GetString())
                    {
                        device.SourceMetadata.SetValue(SourceMetadataKeys.CoverClass, cdc.GetString());
                        changed = true;
                    }
                    if (hasAttr && attr.TryGetProperty("current_position", out var pos) && pos.ValueKind == JsonValueKind.Number)
                    {
                        int p = Math.Clamp(pos.GetInt32(), 0, 100);
                        if (device.CoverPosition != p) { device.CoverPosition = p; changed = true; }
                        reading = (p, "%", "0");
                    }
                    break;
                case "media_player":
                    {
                        if (hasAttr && attr.TryGetProperty("volume_level", out var vl) && vl.ValueKind == JsonValueKind.Number)
                            _haVolume[device.ID] = (int)Math.Round(vl.GetDouble() * 100);
                        if (hasAttr && attr.TryGetProperty("is_volume_muted", out var muted) && muted.ValueKind is JsonValueKind.True or JsonValueKind.False)
                            _haMuted[device.ID] = muted.GetBoolean();
                        if (hasAttr && attr.TryGetProperty("source_list", out var sl) && sl.ValueKind == JsonValueKind.Array)
                        {
                            var sources = sl.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToArray();
                            string current = attr.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.String ? src.GetString() ?? string.Empty : string.Empty;
                            _haOperationModes[device.ID] = (current, sources, "select_source", "source");
                        }
                        string? title = hasAttr && attr.TryGetProperty("media_title", out var mt) ? mt.GetString() : null;
                        sensorValue = !string.IsNullOrEmpty(title)
                            ? title
                            : Android.App.Application.Context.GetString(s switch
                            {
                                "playing" or "buffering" => Resource.String.MediaPlaying,
                                "paused" => Resource.String.MediaPaused,
                                "off" or "standby" => Resource.String.Off,
                                _ => Resource.String.MediaIdle
                            });
                    }
                    break;
                case "camera":
                    sensorValue = Android.App.Application.Context.GetString(s switch
                    {
                        "recording" => Resource.String.CameraRecording,
                        "streaming" => Resource.String.CameraStreaming,
                        _ => Resource.String.CameraIdle
                    });
                    break;
                case "vacuum":
                case "lawn_mower":
                    sensorValue = Android.App.Application.Context.GetString(s switch
                    {
                        "cleaning" => Resource.String.VacuumCleaning,
                        "mowing" => Resource.String.LawnMowerMowing,
                        "returning" => Resource.String.VacuumReturning,
                        "docked" => Resource.String.VacuumDocked,
                        "paused" => Resource.String.MediaPaused,
                        "error" => Resource.String.VacuumError,
                        _ => Resource.String.VacuumIdle
                    });
                    if (hasAttr && attr.TryGetProperty("battery_level", out var vb) && vb.ValueKind == JsonValueKind.Number)
                        sensorValue = string.Create(CultureInfo.InvariantCulture, $"{sensorValue} · {vb.GetInt32()} %");
                    break;
                case "fan":
                    changed |= StoreHaModes(device.ID, attr, "preset_modes", "preset_mode", null, "set_preset_mode");
                    if (hasAttr && attr.TryGetProperty("percentage", out var fp) && fp.ValueKind == JsonValueKind.Number)
                    {
                        _haLevel[device.ID] = (fp.GetInt32(), 0, 100, "set_percentage", "percentage");
                        sensorValue = on ? string.Create(CultureInfo.InvariantCulture, $"{fp.GetInt32()} %") : Android.App.Application.Context.GetString(Resource.String.Off);
                    }
                    if (hasAttr && attr.TryGetProperty("oscillating", out var osc) && osc.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        _haOscillating[device.ID] = osc.GetBoolean();
                    break;
                case "humidifier":
                    changed |= StoreHaModes(device.ID, attr, "available_modes", "mode", null, "set_mode");
                    if (hasAttr && attr.TryGetProperty("humidity", out var hum) && hum.ValueKind == JsonValueKind.Number)
                    {
                        int hmin = attr.TryGetProperty("min_humidity", out var hmn) && hmn.ValueKind == JsonValueKind.Number ? (int)hmn.GetDouble() : 0;
                        int hmax = attr.TryGetProperty("max_humidity", out var hmx) && hmx.ValueKind == JsonValueKind.Number ? (int)hmx.GetDouble() : 100;
                        _haLevel[device.ID] = ((int)hum.GetDouble(), hmin, hmax, "set_humidity", "humidity");
                        string curHum = attr.TryGetProperty("current_humidity", out var ch) && ch.ValueKind == JsonValueKind.Number
                            ? string.Create(CultureInfo.InvariantCulture, $"{ch.GetDouble():0} % \u2192 ") : string.Empty;
                        sensorValue = string.Create(CultureInfo.InvariantCulture, $"{curHum}{(int)hum.GetDouble()} %");
                    }
                    break;
                case "alarm_control_panel":
                    if (s is "armed_home" or "armed_away" or "armed_night")
                        _haAlarmLastArm[device.ID] = "alarm_arm_" + s[6..];
                    if (hasAttr)
                    {
                        bool needsCode = attr.TryGetProperty("code_format", out var cf) && cf.ValueKind == JsonValueKind.String;
                        bool armNeedsCode = needsCode && (!attr.TryGetProperty("code_arm_required", out var car) || car.ValueKind != JsonValueKind.False);
                        _haAlarmCode[device.ID] = (needsCode, armNeedsCode);
                    }
                    sensorValue = Android.App.Application.Context.GetString(s switch
                    {
                        "armed_away" => Resource.String.AlarmArmedAway,
                        "armed_home" => Resource.String.AlarmArmedHome,
                        "armed_night" or "armed_vacation" or "armed_custom_bypass" => Resource.String.AlarmArmedNight,
                        "arming" or "pending" => Resource.String.AlarmArming,
                        "triggered" => Resource.String.AlarmTriggered,
                        _ => Resource.String.AlarmDisarmed
                    });
                    break;
                case "climate":
                case "water_heater":
                    if (hasAttr && attr.TryGetProperty("min_temp", out var mnT) && mnT.ValueKind == JsonValueKind.Number
                        && attr.TryGetProperty("max_temp", out var mxT) && mxT.ValueKind == JsonValueKind.Number)
                        _haTempRange[device.ID] = ((float)HaToCelsius(device, mnT.GetDouble()), (float)HaToCelsius(device, mxT.GetDouble()));
                    if (domain == "water_heater")
                        changed |= StoreHaModes(device.ID, attr, "operation_list", "operation_mode", s, "set_operation_mode");
                    else
                        changed |= StoreHaModes(device.ID, attr, "hvac_modes", null, s, "set_hvac_mode");
                    if (hasAttr && attr.TryGetProperty("current_temperature", out var cur) && cur.ValueKind == JsonValueKind.Number)
                        reading = (HaToCelsius(device, cur.GetDouble()), SensorTypes.GetCanonicalUnit(SensorTypes.Temperature), "0.#");
                    if (hasAttr && attr.TryGetProperty("temperature", out var target) && target.ValueKind == JsonValueKind.Number)
                    {
                        float t = (float)Math.Round(HaToCelsius(device, target.GetDouble()), 1);
                        if (Math.Abs(device.TargetTemperature - t) > 0.01f) { device.TargetTemperature = t; changed = true; }
                        if (t > 5f) device.LastTargetTemperature = t;
                    }
                    break;
            }
            if (reading is { } r) changed |= device.SetSensorReading(r.Value, r.Unit, r.Format);
            else if (sensorValue is not null) changed |= device.SetSensorText(sensorValue);
            if (!unavailable)
                changed |= device.RegisterReport(() => $"Home Assistant {device.SourceId}: {s}", HaReportTime(state));

            return changed;
        }

        // -----------------------------------------------------------------------------------------
        // Poll / control
        // -----------------------------------------------------------------------------------------

        private static async Task PollHomeAssistantDevice(DeviceItem device, CancellationToken token)
        {
            var creds = GetHaCredentials(device.SourceConnectionId);
            if (creds is null || string.IsNullOrEmpty(device.SourceId)) return;

            // Energy statistics are not pushed via state_changed: always polled (throttled)
            if (device.SourceId == HaEnergySourceId)
            {
                await PollHaEnergyAsync(device, creds.Value.BaseUrl, creds.Value.Token, token).ConfigureAwait(false);
                return;
            }
            if (device.SourceId == HaConsumptionSourceId)
            {
                await PollHaConsumptionAsync(device, creds.Value.BaseUrl, creds.Value.Token, token).ConfigureAwait(false);
                return;
            }

            // State changes arrive via WebSocket; HTTP polling only as fallback while the socket is down
            // Sensors are restored as "online" from persistence, so at least one HTTP poll is required to learn the real state
            if (_haSockets.TryGetValue(device.SourceConnectionId!, out var conn) && conn.LoopTask is { IsCompleted: false } && device.IsOnline
                && _haInitialStateLoaded.ContainsKey(device.ID))
                return;

            await EnsureHaTempUnitAsync(device.SourceConnectionId, creds.Value.BaseUrl, creds.Value.Token, token).ConfigureAwait(false);
            if (device.SourceId == HaGeofenceSourceId)
            {
                await PollHaGeofenceAsync(device, creds.Value.BaseUrl, creds.Value.Token, token).ConfigureAwait(false);
                return;
            }
            var state = await HomeAssistantClient.GetStateAsync(creds.Value.BaseUrl, creds.Value.Token, device.SourceId, token).ConfigureAwait(false);
            if (state is null)
                throw new TimeoutException("Home Assistant not reachable");

            if (IsDeviceUpdating(device.ID)) return;

            var subStates = new List<(string EntityId, JsonElement State)>();
            foreach (var eid in GetHaSensorEntities(device).Select(x => x.EntityId).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (eid == device.SourceId) { subStates.Add((eid, state.Value)); continue; }
                var sub = await HomeAssistantClient.GetStateAsync(creds.Value.BaseUrl, creds.Value.Token, eid, token).ConfigureAwait(false);
                if (sub is not null) subStates.Add((eid, sub.Value));
            }

            var functionStates = new List<(string EntityId, JsonElement State)>();
            foreach (var fn in (device.Functions ?? []).Where(f => f.Slot != DeviceFunctionSlot.None && !f.ShowAsTile && f.Builtin is null))
            {
                string fnEntity = HaFunctionEntityId(fn.Key);
                if (fnEntity == device.SourceId || functionStates.Any(x => x.EntityId == fnEntity)) continue;
                var fs = await HomeAssistantClient.GetStateAsync(creds.Value.BaseUrl, creds.Value.Token, fnEntity, token).ConfigureAwait(false);
                if (fs is not null) functionStates.Add((fnEntity, fs.Value));
            }

            bool changed;
            lock (_lockObject)
            {
                changed = ApplyHaState(device, state.Value);
                foreach (var (eid, st) in subStates)
                    changed |= ApplyHaSubSensorState(device, eid, st);
                foreach (var (eid, st) in functionStates)
                    changed |= ApplyHaFunctionEntityState(device, eid, st);
                changed |= ApplyHaFunctionEntityState(device, device.SourceId ?? string.Empty, state.Value);
            }
            _haInitialStateLoaded[device.ID] = 0;
            if (changed) NotifyItemUpdated(device.ID);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _haInitialStateLoaded = new();
        private static readonly ConcurrentDictionary<string, string> _haLastState = new();
        private static readonly ConcurrentDictionary<string, string> _haAlarmLastArm = new();
        private static readonly ConcurrentDictionary<string, (bool Disarm, bool Arm)> _haAlarmCode = new();

        /// <summary>True if the given alarm service requires a PIN code.</summary>
        private static bool AlarmRequiresCode(string deviceId, string service) =>
            _haAlarmCode.TryGetValue(deviceId, out var c) && (service == "alarm_disarm" ? c.Disarm : c.Arm);
        private static readonly ConcurrentDictionary<string, (float Min, float Max)> _haTempRange = new();
        /// <summary>Temperature unit of each Home Assistant instance (connection id -> "°C"/"°F").</summary>
        private static readonly ConcurrentDictionary<string, string> _haTempUnit = new(StringComparer.OrdinalIgnoreCase);

        private static bool HaUsesFahrenheit(DeviceItem device) =>
            device.SourceConnectionId is { } c && _haTempUnit.TryGetValue(c, out var u) && u == "°F";

        /// <summary>Converts a climate temperature reported by HA (instance unit) to Celsius.</summary>
        private static double HaToCelsius(DeviceItem device, double value) =>
            HaUsesFahrenheit(device) ? UnitsService.FahrenheitToCelsius(value) : value;

        /// <summary>Converts an internal Celsius value to the HA instance unit.</summary>
        private static double CelsiusToHa(DeviceItem device, double celsius) =>
            HaUsesFahrenheit(device) ? UnitsService.CelsiusToFahrenheit(celsius) : celsius;

        private static async Task EnsureHaTempUnitAsync(string? connectionId, string baseUrl, string token, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(connectionId) || _haTempUnit.ContainsKey(connectionId)) return;
            if (await HomeAssistantClient.GetTemperatureUnitAsync(baseUrl, token, ct).ConfigureAwait(false) is { } unit)
                _haTempUnit[connectionId] = unit;
        }
        private static readonly ConcurrentDictionary<string, int> _haVolume = new();
        private static readonly ConcurrentDictionary<string, bool> _haMuted = new();
        private static readonly ConcurrentDictionary<string, long> _haFeatures = new();

        /// <summary>True if HA reports the feature flag, or if no supported_features are known.</summary>
        private static bool HasFeature(string deviceId, long flag) =>
            !_haFeatures.TryGetValue(deviceId, out var f) || (f & flag) != 0;

        public static bool IsWaterHeater(DeviceItem device) =>
            device.SourceId?.StartsWith("water_heater.", StringComparison.Ordinal) == true;

        private static readonly ConcurrentDictionary<string, (string Current, string[] Modes, string Service, string Key)> _haOperationModes = new();
        private static readonly ConcurrentDictionary<string, (int Value, int Min, int Max, string Service, string Key)> _haLevel = new();
        private static readonly ConcurrentDictionary<string, bool> _haOscillating = new();

        private static bool StoreHaModes(string deviceId, JsonElement attr, string listKey, string? currentKey, string? fallbackCurrent, string service)
        {
            if (attr.ValueKind != JsonValueKind.Object || !attr.TryGetProperty(listKey, out var list) || list.ValueKind != JsonValueKind.Array) return false;
            string current = currentKey is not null && attr.TryGetProperty(currentKey, out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString() ?? string.Empty : fallbackCurrent ?? string.Empty;
            string key = service["set_".Length..];
            var modes = list.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToArray();
            bool changed = !_haOperationModes.TryGetValue(deviceId, out var old) || old.Current != current || !old.Modes.SequenceEqual(modes);
            _haOperationModes[deviceId] = (current, modes, service, key);
            return changed;
        }

        private static string GetHaDomain(DeviceItem device) =>
            device.SourceType == DeviceSourceType.HomeAssistant && device.SourceId is { } eid && eid.Contains('.') ? eid[..eid.IndexOf('.')]
            : string.Empty;

        private static readonly ConcurrentDictionary<string, int> _haValvePosition = new();

        /// <summary>Calls a Home Assistant service on the device's entity (media/vacuum actions).</summary>
        private static void CallHomeAssistantAction(string deviceId, string service, Dictionary<string, object>? extra = null)
        {
            var device = GetDevice(deviceId);
            if (device is null || device.SourceType != DeviceSourceType.HomeAssistant || device.SourceId is not { } entityId || !entityId.Contains('.')) return;
            var creds = GetHaCredentials(device.SourceConnectionId);
            if (creds is null)
            {
#if DEBUG
                if (device.Identifier.StartsWith(TestDevicePrefix, StringComparison.Ordinal))
                    SimulateHaAction(device, service, extra);
#endif
                return;
            }
            var data = new Dictionary<string, object> { ["entity_id"] = entityId };
            if (extra is not null)
                foreach (var kv in extra) data[kv.Key] = kv.Value;
            if (service == "volume_set" && extra?.TryGetValue("volume_level", out var lvl) == true && lvl is double d)
                _haVolume[deviceId] = (int)Math.Round(d * 100);
            string domain = entityId[..entityId.IndexOf('.')];
            _ = Task.Run(async () =>
            {
                try { await HomeAssistantClient.CallServiceAsync(creds.Value.BaseUrl, creds.Value.Token, domain, service, data).ConfigureAwait(false); }
                catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            });
        }

        /// <summary>Sends a color/brightness frame of a custom light effect to a Home Assistant light.</summary>
        internal static async Task SendHomeAssistantEffectColorAsync(DeviceItem device, int? hue, byte? saturation, int? brightness, int transitionTime)
        {
            var creds = GetHaCredentials(device.SourceConnectionId);
            if (creds is null || device.SourceId is not { } entityId || !entityId.StartsWith("light.", StringComparison.Ordinal)) return;
            var data = new Dictionary<string, object>
            {
                ["entity_id"] = entityId,
                ["transition"] = Math.Round(Math.Max(0, transitionTime) / 10.0, 1)
            };
            if (hue is { } h && saturation is { } s)
                data["hs_color"] = new[] { Math.Round(h / 65535.0 * 360.0, 1), Math.Round(s / 254.0 * 100.0, 1) };
            if (brightness is { } b)
                data["brightness"] = Math.Clamp(b, 1, 255);
            await HomeAssistantClient.CallServiceAsync(creds.Value.BaseUrl, creds.Value.Token, "light", "turn_on", data).ConfigureAwait(false);
        }

        private static async Task SetHomeAssistantDeviceValues(DeviceItem device, DeviceChangeFlags changeFlags)
        {
            var creds = GetHaCredentials(device.SourceConnectionId);
            if (creds is null || string.IsNullOrEmpty(device.SourceId)) return;

            string entityId = device.SourceId;
            string domain = entityId[..entityId.IndexOf('.')];
            var data = new Dictionary<string, object> { ["entity_id"] = entityId };
            string serviceDomain = domain;
            string service;

            try
            {
                switch (domain)
                {
                    case "light":
                        if (!device.On)
                        {
                            service = "turn_off";
                            break;
                        }
                        service = "turn_on";
                        if (changeFlags.HasFlag(DeviceChangeFlags.Brightness) || changeFlags.HasFlag(DeviceChangeFlags.Power))
                            data["brightness"] = Math.Clamp((int)device.LightBrightness, 1, 255);
                        if (changeFlags.HasFlag(DeviceChangeFlags.ColorTemperature) && device.LightColorTemperature > 0)
                            data["color_temp_kelvin"] = 1_000_000 / device.LightColorTemperature;
                        else if (changeFlags.HasFlag(DeviceChangeFlags.Color) && device.IsColorLight)
                            data["rgb_color"] = new[] { (int)device.LightColor.R, device.LightColor.G, device.LightColor.B };
                        break;
                    case "cover":
                        if (changeFlags.HasFlag(DeviceChangeFlags.CoverPosition))
                        {
                            service = "set_cover_position";
                            data["position"] = Math.Clamp(device.CoverPosition, 0, 100);
                        }
                        else
                        {
                            service = device.On ? "open_cover" : "close_cover";
                        }
                        break;
                    case "climate":
                        if (changeFlags.HasFlag(DeviceChangeFlags.TargetTemperature))
                        {
                            service = "set_temperature";
                            data["temperature"] = Math.Round(CelsiusToHa(device, device.TargetTemperature), 1);
                        }
                        else
                        {
                            service = device.On ? "turn_on" : "turn_off";
                        }
                        break;
                    case "switch":
                    case "input_boolean":
                    case "fan":
                    case "siren":
                    case "humidifier":
                        service = device.On ? "turn_on" : "turn_off";
                        break;
                    case "lock":
                        service = device.On ? "lock" : "unlock";
                        break;
                    case "alarm_control_panel":
                        service = device.On ? "alarm_arm_away" : "alarm_disarm";
                        break;
                    case "button":
                    case "input_button":
                        service = "press";
                        break;
                    case "scene":
                    case "script":
                        service = "turn_on";
                        break;
                    case "valve":
                        service = device.On ? "open_valve" : "close_valve";
                        break;
                    case "media_player":
                        {
                            string last = _haLastState.TryGetValue(device.ID, out var ls) ? ls : string.Empty;
                            service = device.On
                                ? (last is "off" or "standby" ? "turn_on" : "media_play")
                                : "media_pause";
                        }
                        break;
                    case "vacuum":
                        service = device.On ? "start" : "pause";
                        break;
                    case "lawn_mower":
                        service = device.On ? "start_mowing" : "pause";
                        break;
                    case "water_heater":
                        if (device.TargetTemperature <= 5f)
                        {
                            service = "turn_off";
                        }
                        else if (changeFlags.HasFlag(DeviceChangeFlags.TargetTemperature))
                        {
                            if (_haLastState.TryGetValue(device.ID, out var wl) && wl == "off")
                                await HomeAssistantClient.CallServiceAsync(creds.Value.BaseUrl, creds.Value.Token, serviceDomain, "turn_on", new Dictionary<string, object> { ["entity_id"] = entityId }).ConfigureAwait(false);
                            service = "set_temperature";
                            data["temperature"] = Math.Round(CelsiusToHa(device, device.TargetTemperature), 1);
                        }
                        else
                        {
                            service = device.On ? "turn_on" : "turn_off";
                        }
                        break;
                    default:
                        return;
                }

                await HomeAssistantClient.CallServiceAsync(creds.Value.BaseUrl, creds.Value.Token, serviceDomain, service, data).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                global::Launcher21.AppLog.Swallowed(ex);
                MarkDeviceOffline(device, "Send failed");
            }
        }

        /// <summary>Starts a native Home Assistant light effect.</summary>
        internal static void SetHomeAssistantEffect(DeviceItem device, string effect)
        {
            var creds = GetHaCredentials(device.SourceConnectionId);
            if (creds is null || string.IsNullOrEmpty(device.SourceId)) return;
            device.On = true;
            string entityId = device.SourceId;
            _ = Task.Run(async () =>
            {
                try
                {
                    await HomeAssistantClient.CallServiceAsync(creds.Value.BaseUrl, creds.Value.Token, "light", "turn_on",
                        new Dictionary<string, object> { ["entity_id"] = entityId, ["effect"] = effect }).ConfigureAwait(false);
                }
                catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
            });
        }

        // -----------------------------------------------------------------------------------------
        // WebSocket push
        // -----------------------------------------------------------------------------------------

        private static void EnsureHomeAssistantWebSocket(string? connectionId)
        {
            if (string.IsNullOrEmpty(connectionId) || GetHaCredentials(connectionId) is null) return;
            EnsurePushConnection(_haSockets, connectionId, conn => RunHomeAssistantWebSocketLoopAsync(connectionId, conn));
        }

        private static async Task RunHomeAssistantWebSocketLoopAsync(string connectionId, PushConnection conn)
        {
            int attempts = 0;
            while (!conn.Cts.Token.IsCancellationRequested)
            {
                var creds = GetHaCredentials(connectionId);
                if (creds is null) return;

                using var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                try
                {
                    await ws.ConnectAsync(HomeAssistantClient.BuildWebSocketUri(creds.Value.BaseUrl), conn.Cts.Token).ConfigureAwait(false);
                    if (!await HomeAssistantClient.AuthenticateWebSocketAsync(ws, creds.Value.Token, conn.Cts.Token).ConfigureAwait(false))
                        throw new InvalidOperationException("Home Assistant auth failed");

                    await EnsureHaTempUnitAsync(connectionId, creds.Value.BaseUrl, creds.Value.Token, conn.Cts.Token).ConfigureAwait(false);
                    await HomeAssistantClient.SendJsonAsync(ws, new { id = 1, type = "subscribe_events", event_type = "state_changed" }, conn.Cts.Token).ConfigureAwait(false);
                    attempts = 0;

                    while (ws.State == WebSocketState.Open && !conn.Cts.Token.IsCancellationRequested)
                    {
                        string? json = await HomeAssistantClient.ReceiveTextAsync(ws, conn.Cts.Token).ConfigureAwait(false);
                        if (json is null) break;
                        ProcessHomeAssistantEvent(connectionId, json);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                finally
                {
                    try
                    {
                        if (ws.State == WebSocketState.Open)
                            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, string.Empty, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                attempts++;
                if (!await PushBackoffAsync(attempts, conn.Cts.Token).ConfigureAwait(false)) break;
            }
        }

        private static void ProcessHomeAssistantEvent(string connectionId, string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var t) || t.GetString() != "event") return;
                if (!root.TryGetProperty("event", out var ev) || !ev.TryGetProperty("data", out var data)) return;
                if (!data.TryGetProperty("entity_id", out var eid) || eid.GetString() is not { } entityId) return;
                if (!data.TryGetProperty("new_state", out var newState) || newState.ValueKind != JsonValueKind.Object) return;

                var updatedIds = new List<string>();
                lock (_lockObject)
                {
                    if (ProcessHaGeofenceEvent(connectionId, entityId, newState) is { } geofenceId)
                        updatedIds.Add(geofenceId);
                    foreach (var device in _devices.Where(d =>
                        d.SourceType == DeviceSourceType.HomeAssistant &&
                        string.Equals(d.SourceConnectionId, connectionId, StringComparison.OrdinalIgnoreCase)))
                    {
                        bool isMain = device.SourceId == entityId;
                        bool isSub = GetHaSensorEntities(device).Any(x => string.Equals(x.EntityId, entityId, StringComparison.OrdinalIgnoreCase));
                        bool isFunction = device.Functions?.Any(f => string.Equals(HaFunctionEntityId(f.Key), entityId, StringComparison.OrdinalIgnoreCase)) == true;
                        if (!isMain && !isSub && !isFunction) continue;
                        if (IsDeviceUpdating(device.ID)) continue;
                        bool changed = isMain && ApplyHaState(device, newState);
                        if (isSub) changed |= ApplyHaSubSensorState(device, entityId, newState);
                        if (isFunction) changed |= ApplyHaFunctionEntityState(device, entityId, newState);
                        if (changed) updatedIds.Add(device.ID);
                    }
                }
                PostItemUpdates(updatedIds);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private sealed class HomeAssistantProvider : IDeviceProvider, ICameraProvider
        {
            public CameraCapabilities GetCameraCapabilities(DeviceItem device)
            {
                // supported_features bit 2 = STREAM
                var caps = CameraCapabilities.Snapshot;
                if (_haFeatures.TryGetValue(device.ID, out var f) && (f & 2) != 0) caps |= CameraCapabilities.Stream;
                return caps;
            }

            public Task<byte[]?> GetSnapshotAsync(DeviceItem device, CancellationToken token) =>
                GetHaCredentials(device.SourceConnectionId) is { } c && !string.IsNullOrEmpty(device.SourceId)
                    ? HomeAssistantClient.GetCameraSnapshotAsync(c.BaseUrl, c.Token, device.SourceId, token)
                    : Task.FromResult<byte[]?>(null);

            public async Task<CameraStream?> GetStreamAsync(DeviceItem device, CancellationToken token)
            {
                if (GetHaCredentials(device.SourceConnectionId) is not { } c || string.IsNullOrEmpty(device.SourceId)) return null;
                string? url = await HomeAssistantClient.GetCameraStreamUrlAsync(c.BaseUrl, c.Token, device.SourceId, token).ConfigureAwait(false);
                return url is null ? null : new CameraStream(url, CameraStreamProtocol.Hls);
            }

            public DeviceSourceType SourceType => DeviceSourceType.HomeAssistant;
            public int Priority => GetPriority(DeviceSourceType.HomeAssistant);
            public bool RequiresLocalNetwork => false;
            public bool SupportsPush => true;

            public Task StartPushAsync(DeviceItem device, CancellationToken token)
            {
                EnsureHomeAssistantWebSocket(device.SourceConnectionId);
                return Task.CompletedTask;
            }

            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollHomeAssistantDevice(device, token);

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                SetHomeAssistantDeviceValues(device, changeFlags);
        }
    }
}
