namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Abstraction for a device source (Shelly, WLED, Hue, Govee, Matter, ...).
    /// New integrations (e.g. Home Assistant) only need to implement this interface
    /// and register themselves in <see cref="DataPoolDevices"/> provider registry.
    /// </summary>
    internal interface IDeviceProvider
    {
        DeviceSourceType SourceType { get; }
        /// <summary>
        /// Higher value wins when the same physical device is reported by several sources.
        /// </summary>
        int Priority { get; }
        Task PollAsync(DeviceItem device, CancellationToken token);
        Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags);
        /// <summary>
        /// True if the source is only reachable inside the WLAN it was discovered in.
        /// Remote-capable sources (e.g. Home Assistant via Nabu Casa / external URL) return false
        /// and are therefore never filtered by SSID.
        /// </summary>
        bool RequiresLocalNetwork => true;
        /// <summary>
        /// Discovers devices of this source. Sources still using the central discovery return an empty list.
        /// </summary>
        Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DiscoveredDevice>>([]);
        /// <summary>True if the source delivers state changes via push (WebSocket, event stream, subscription).</summary>
        bool SupportsPush => false;
        /// <summary>Starts/ensures the push connection for the device. Called before polling.</summary>
        Task StartPushAsync(DeviceItem device, CancellationToken token) => Task.CompletedTask;
    }

    public static partial class DataPoolDevices
    {
        private static readonly Dictionary<DeviceSourceType, IDeviceProvider> _providers = new IDeviceProvider[]
        {
            new WledProvider(),
            new ShellyProvider(),
            new ShellyBluetoothProvider(),
            new PhilipsHueProvider(),
            new GoveeProvider(),
            new GoveeBleProvider(),
            new WizProvider(),
            new SolarmanProvider(),
            new MatterProvider(),
            new HomeAssistantProvider(),
            new ShellyCloudProvider(),
            new CloudProvider(DeviceSourceType.GoveeCloud, PollGoveeCloudDevice, SetGoveeCloudDeviceValues),
            new SwitchBotProvider(),
            new CloudProvider(DeviceSourceType.Tado, PollTadoDevice, SetTadoDeviceValues)
        }.ToDictionary(p => p.SourceType);

        /// <summary>
        /// Resolves the provider for a device. Devices without a known source are ignored.
        /// </summary>
        private static IDeviceProvider? GetProvider(DeviceItem device) =>
            _providers.TryGetValue(device.SourceType, out var provider) ? provider : null;

        /// <summary>
        /// True if devices of this source are independent of the current WLAN (no SSID filtering, no WLAN offline handling).
        /// </summary>
        internal static bool IsSsidIndependent(DeviceSourceType sourceType) =>
            _providers.TryGetValue(sourceType, out var provider) && !provider.RequiresLocalNetwork;

        /// <summary>
        /// True if the device belongs to the given SSID. SSID-independent sources never count as SSID-tagged.
        /// </summary>
        private static bool IsTaggedWithSsid(DeviceSourceType sourceType, string? deviceSsid, string? ssid) =>
            !IsSsidIndependent(sourceType) && string.Equals(deviceSsid, ssid, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Common SSID filter rule: SSID-independent sources always pass; otherwise only devices of the SSID,
        /// or untagged devices if no device is tagged with that SSID.
        /// </summary>
        private static bool PassesSsidRule(DeviceSourceType sourceType, string? deviceSsid, string? ssid, bool hasTaggedDevices) =>
            IsSsidIndependent(sourceType)
            || (hasTaggedDevices
                ? string.Equals(deviceSsid, ssid, StringComparison.OrdinalIgnoreCase)
                : string.IsNullOrEmpty(deviceSsid));

        private const int PriorityDirect = 50;
        private const int PriorityMatter = 100;

        /// <summary>
        /// User choice how duplicates between Home Assistant and directly discovered devices are resolved.
        /// Null = not asked yet (the HA setup must ask the user and set it).
        /// </summary>
        public enum DuplicatePreference { PreferDirect, PreferHomeAssistant }

        private const string DuplicatePreferenceKey = "HaDuplicatePreference";

        public static DuplicatePreference? HomeAssistantDuplicatePreference
        {
            get
            {
                var raw = new SimpleStorage("UserSettings").Get(DuplicatePreferenceKey, string.Empty);
                return Enum.TryParse<DuplicatePreference>(raw, out var v) ? v : null;
            }
            set => new SimpleStorage("UserSettings").Put(DuplicatePreferenceKey, value?.ToString() ?? string.Empty);
        }

        private static int GetPriority(DeviceSourceType sourceType)
        {
            if (sourceType == DeviceSourceType.HomeAssistant)
                return HomeAssistantDuplicatePreference == DuplicatePreference.PreferHomeAssistant ? PriorityMatter + 50 : PriorityDirect - 10;
            return _providers.TryGetValue(sourceType, out var provider) ? provider.Priority : 0;
        }

        private const string ChannelSuffix = "_Channel_";

        /// <summary>
        /// Splits a MAC key like "AA:BB:..._Channel_1" into the normalized MAC and the optional channel number.
        /// </summary>
        private static (string Mac, int? Channel) ParseMacKey(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return (string.Empty, null);
            int idx = raw.IndexOf(ChannelSuffix, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return (NormalizeMac(raw), null);
            int? channel = int.TryParse(raw.AsSpan(idx + ChannelSuffix.Length), out int c) ? c : null;
            return (NormalizeMac(raw[..idx]), channel);
        }

        private static List<(string Mac, int? Channel)> GetNormalizedMacs(DeviceItem device)
        {
            string raw = device.SourceType == DeviceSourceType.Matter ? device.MatterMac ?? string.Empty : device.MACAddress ?? string.Empty;
            return raw.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(ParseMacKey).Where(k => k.Mac.Length >= 12).ToList();
        }

        /// <summary>
        /// True if both items describe the same physical device (MAC preferred, otherwise IP).
        /// A channel only has to match if both sides carry one; a device-level MAC matches all channels.
        /// </summary>
        private static bool IsSamePhysicalDevice(DeviceItem existing, DeviceItem incoming)
        {
            if (IsLinkedShellyCloudDevice(existing, incoming) || IsLinkedShellyCloudDevice(incoming, existing))
                return true;

            var existingMacs = GetNormalizedMacs(existing);
            var incomingKey = ParseMacKey(incoming.MACAddress);
            if (existingMacs.Count > 0 && incomingKey.Mac.Length >= 12)
                return existingMacs.Any(x => (incomingKey.Mac.Contains(x.Mac) || x.Mac.Contains(incomingKey.Mac))
                    && (x.Channel is null || incomingKey.Channel is null || x.Channel == incomingKey.Channel));

            return !string.IsNullOrEmpty(incoming.NetworkAddress)
                && string.Equals(existing.NetworkAddress, incoming.NetworkAddress, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Local BLU device whose name was taken from Shelly Cloud and the matching cloud entry (cloud BLU entries
        /// often carry no MAC, so the shared cloud name links both).
        /// </summary>
        private static bool IsLinkedShellyCloudDevice(DeviceItem local, DeviceItem cloud) =>
            local.SourceType == DeviceSourceType.ShellyBluetooth
            && cloud.SourceType == DeviceSourceType.ShellyCloud
            && local.SourceMetadata.GetValueOrDefault(SourceMetadataKeys.ShellyCloudName) is { Length: > 0 } cloudName
            && (string.Equals(cloud.Label, cloudName, StringComparison.Ordinal)
                || string.Equals(cloud.NetworkName?.Split('/')[0], local.SourceMetadata.GetValueOrDefault(SourceMetadataKeys.ShellyCloudId), StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Returns an existing device from a source with higher priority that represents the same physical device.
        /// Must be called while holding _lockObject.
        /// </summary>
        private static DeviceItem? FindHigherPriorityDuplicate(DeviceItem incoming)
        {
            int incomingPriority = GetPriority(incoming.SourceType);
            foreach (var existing in _devices)
            {
                if (existing.SourceType == incoming.SourceType) continue;
                if (GetPriority(existing.SourceType) <= incomingPriority) continue;
                if (IsSamePhysicalDevice(existing, incoming))
                    return existing;
            }
            return null;
        }

        /// <summary>
        /// Removes existing devices from lower-priority sources that represent the same physical device as the incoming one.
        /// Must be called while holding _lockObject.
        /// </summary>
        private static bool RemoveLowerPriorityDuplicates(DeviceItem incoming)
        {
            int incomingPriority = GetPriority(incoming.SourceType);
            var obsolete = _devices.Where(existing => existing.SourceType != incoming.SourceType
                && GetPriority(existing.SourceType) < incomingPriority
                && IsSamePhysicalDevice(existing, incoming)).ToList();
            foreach (var item in obsolete)
            {
                RecordAlternateSource(incoming, item);
                _devices.Remove(item);
                _devicesInfo.RemoveAll(i => i.Identifier == item.Identifier);
                _isDataChanged = true;
            }
            return obsolete.Count > 0;
        }

        /// <summary>
        /// Remembers that the surviving device is also reachable via another (dropped) source, e.g. Shelly Cloud.
        /// </summary>
        private static void RecordAlternateSource(DeviceItem survivor, DeviceItem dropped)
        {
            MergeSensorsFromAlternateSource(survivor, dropped);
            AdoptNameFromAlternateSource(survivor, dropped);
            string name = GetSourceDisplayName(dropped);
            if (string.IsNullOrEmpty(name) || name == GetSourceDisplayName(survivor)) return;
            var list = (survivor.SourceMetadata.GetValueOrDefault(SourceMetadataKeys.AlsoConnectedVia) ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (list.Contains(name)) return;
            list.Add(name);
            survivor.SourceMetadata[SourceMetadataKeys.AlsoConnectedVia] = string.Join(';', list);
        }

        /// <summary>
        /// Takes over the name maintained at the alternate source (e.g. Shelly Cloud) unless the user renamed the device in the app.
        /// </summary>
        private static void AdoptNameFromAlternateSource(DeviceItem survivor, DeviceItem dropped)
        {
            if (survivor.IsNameCustomized || string.IsNullOrWhiteSpace(dropped.Label) || survivor.Label == dropped.Label) return;
            survivor.Label = dropped.Label;
            if (_devicesInfo.Find(x => x.Identifier == survivor.Identifier) is { } info) info.Label = dropped.Label;
            _isDataChanged = true;
            _saveRequired = true;
        }

        /// <summary>
        /// Completes the surviving device with sensors
        /// e.g. a local BLU device that gets its Shelly Cloud counterpart later. Own sensors always win.
        /// </summary>
        private static void MergeSensorsFromAlternateSource(DeviceItem survivor, DeviceItem dropped)
        {
            // Merge only once when the link is created - repeated cloud imports must not add sensors again
            if (survivor.SourceMetadata.GetValueOrDefault(SourceMetadataKeys.AlsoConnectedVia)?
                    .Split(';').Contains(GetSourceDisplayName(dropped)) == true)
                return;
            if (dropped.SourceType == DeviceSourceType.ShellyCloud && !string.IsNullOrEmpty(dropped.SourceId))
                survivor.SourceMetadata.SetValue(SourceMetadataKeys.ShellyCloudId, dropped.SourceId.Split('/')[0]);
            if (survivor.Type is DeviceType.Unknown or DeviceType.GenericSensor
                && dropped.Type is not (DeviceType.Unknown or DeviceType.GenericSensor))
            {
                survivor.Type = dropped.Type;
                survivor.Category = DevicesPersistence.MapDeviceTypeToCategory(dropped.Type);
            }
            if (MergeMissingSensors(survivor, dropped.Sensors))
                _saveRequired = true;
        }

        /// <summary>Adds sensors whose type the device does not have yet. Returns true if something was added.</summary>
        private static bool MergeMissingSensors(DeviceItem device, List<SensorItem>? additional)
        {
            if (additional is not { Count: > 0 }) return false;
            var sensors = (device.Sensors ?? []).GroupBy(s => s.Type).Select(g => g.First()).ToList();
            int nextId = sensors.Count > 0 ? sensors.Max(s => s.Id) + 1 : 1;
            bool added = false;
            foreach (var s in additional)
            {
                if (sensors.Any(x => x.Type == s.Type)) continue;
                sensors.Add(new SensorItem { Id = nextId++, Type = s.Type, Value = s.Value, Unit = s.Unit, ShowOnDeviceTile = s.ShowOnDeviceTile && SensorTypes.ShowAsBadgeByDefault(s.Type, device.Type) });
                added = true;
            }
            if (added)
            {
                MergeSensorConfigs(sensors, device.Sensors ?? [], device.Type);
                device.Sensors = sensors;
            }
            return added;
        }

        private sealed class WledProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.WLED;
            public int Priority => PriorityDirect;
            public bool SupportsPush => true;

            public Task StartPushAsync(DeviceItem device, CancellationToken token)
            {
                EnsureWledWebSocket(device.NetworkAddress);
                return Task.CompletedTask;
            }

            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollWLEDDevice(device, token);

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                SetWLEDDeviceValues(device, changeFlags);
        }

        private sealed class ShellyProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.Shelly;
            public int Priority => PriorityDirect;

            // Outside the home WLAN, devices are reached via a configured Shelly Cloud connection
            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollShellyWithCloudFallbackAsync(device, token);

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                ApplyShellyWithCloudFallbackAsync(device, changeFlags);
        }

        private sealed class ShellyBluetoothProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.ShellyBluetooth;
            public int Priority => PriorityDirect;

            // BT sensors are polled via their gateway device, via Shelly Cloud if the gateway is not reachable
            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollBluetoothWithCloudFallbackAsync(device, token);

            // BT sensors are read-only
            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                Task.CompletedTask;
        }

        private sealed class PhilipsHueProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.PhilipsHue;
            public int Priority => PriorityDirect;
            public bool SupportsPush => true;

            public Task StartPushAsync(DeviceItem device, CancellationToken token)
            {
                EnsureHueEventStream(device.NetworkAddress, device.HueApiKey);
                return Task.CompletedTask;
            }

            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollPhilipsHueDevice(device, token);

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                SetPhilipsHueDeviceValues(device, changeFlags);
        }

        private sealed class GoveeProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.Govee;
            public int Priority => PriorityDirect;

            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollGoveeDevice(device, token);

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                SetGoveeDeviceValues(device, changeFlags);
        }

        private sealed class GoveeBleProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.GoveeBle;
            public int Priority => PriorityDirect;

            public Task PollAsync(DeviceItem device, CancellationToken token)
            {
                PollGoveeBleDevice(device);
                return Task.CompletedTask;
            }

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                SetGoveeBleDeviceValues(device, changeFlags);
        }

        private sealed class WizProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.Wiz;
            public int Priority => PriorityDirect;

            public bool SupportsPush => true;

            public Task StartPushAsync(DeviceItem device, CancellationToken token)
            {
                EnsureWizPushListener();
                return Task.CompletedTask;
            }

            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollWizDevice(device, token);

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                SetWizDeviceValues(device, changeFlags);
        }

        private sealed class MatterProvider : IDeviceProvider
        {
            public DeviceSourceType SourceType => DeviceSourceType.Matter;
            public int Priority => PriorityMatter;

            public Task PollAsync(DeviceItem device, CancellationToken token) =>
                PollMatterDevice(device, token);

            public Task ApplyChangesAsync(DeviceItem device, DeviceChangeFlags changeFlags) =>
                SetMatterDeviceValues(device, changeFlags);
        }
    }
}
