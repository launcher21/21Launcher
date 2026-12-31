using Launcher21.Helpers;
using Launcher21.Models;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        public static void StopDiscovery()
        {
            try
            {
                if (_pendingDiscoveryCts != null && !_pendingDiscoveryCts.IsCancellationRequested)
                {
                    _pendingDiscoveryCts.Cancel();
                    
                    // Also force stop underlying services to be sure
                    DevicesWLEDDiscovery.GetInstance()?.StopDiscovery();
                    DevicesShellyDiscovery.GetInstance()?.StopDiscovery();
                    // PhilipsHue discovery doesn't have a continuous service to stop (mDNS-based)
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        #region LoadDevices - Main Entry Point

        private static async Task LoadDevices(DiscoveryTarget target = DiscoveryTarget.All)
        {
            try
            {

                PrepareDiscovery();

                var devicesBeforeDiscovery = GetCurrentDeviceIdentifiers();

                if (!IsLocalNetworkAvailable())
                {
                    return;
                }

                var (wledDiscovery, shellyDiscovery) = GetDiscoveryServices();
                if (wledDiscovery is null && shellyDiscovery is null)
                {
                    return;
                }

                _pendingDiscoveryCts?.Cancel();
                _pendingDiscoveryCts = new CancellationTokenSource(TimeSpan.FromSeconds(UpdateIntervalMaxSeconds));

                try
                {
                    await StartDiscoveryServices(target, wledDiscovery, shellyDiscovery);
                    await ScanKnownDevices(target);
                    await WaitForDiscoveryCompletion(wledDiscovery, shellyDiscovery);
                }
                catch (OperationCanceledException)
                {
                    await StopDiscoveryServicesGracefully(wledDiscovery, shellyDiscovery);
                }
                finally
                {
                    // ? FIX: Always restore missing devices, even if discovery was cancelled
                    // This prevents devices from disappearing during endless discovery
                    RestoreMissingDevices(devicesBeforeDiscovery);
                    FinalizeDiscovery(wledDiscovery, shellyDiscovery);
                }
            }
            catch (Exception)
            {
                ResetDiscoveryFlag();
            }
        }

        #endregion

        #region LoadDevices - Helper Methods

        private static void PrepareDiscovery()
        {
            lock (_lockObject)
            {
                _updateLastTime = DateTime.Now;
            }

            UnHideAllDevices(DeviceCategoryNames.Light);
            UnHideAllDevices(DeviceCategoryNames.Switch);
            UnHideAllDevices(DeviceCategoryNames.Sensor);
        }

        private static List<string> GetCurrentDeviceIdentifiers()
        {
            lock (_lockObject)
            {
                return _devices.Select(d => d.Identifier).ToList();
            }
        }

        private static (DevicesWLEDDiscovery?, DevicesShellyDiscovery?) GetDiscoveryServices()
        {
            return (DevicesWLEDDiscovery.GetInstance(), DevicesShellyDiscovery.GetInstance());
        }

        private static async Task StartDiscoveryServices(
            DiscoveryTarget target, 
            DevicesWLEDDiscovery? wledDiscovery, 
            DevicesShellyDiscovery? shellyDiscovery)
        {
            if (wledDiscovery is not null && (target == DiscoveryTarget.All || target == DiscoveryTarget.WLED))
            {
                wledDiscovery.WLEDDeviceFound -= WLEDDeviceFound;
                wledDiscovery.WLEDDeviceFound += WLEDDeviceFound;
                await wledDiscovery.StartDiscovery().ConfigureAwait(false);
            }

            if (shellyDiscovery is not null && (target == DiscoveryTarget.All || target == DiscoveryTarget.Shelly))
            {
                shellyDiscovery.ShellyDeviceFound -= ShellyDeviceFound;
                shellyDiscovery.ShellyDeviceFound += ShellyDeviceFound;
                shellyDiscovery.ShellyBluetoothDeviceFound -= ShellyBluetoothDeviceFound;
                shellyDiscovery.ShellyBluetoothDeviceFound += ShellyBluetoothDeviceFound;
                await shellyDiscovery.StartDiscovery().ConfigureAwait(false);
            }
            
            if (target == DiscoveryTarget.All || target == DiscoveryTarget.Govee)
            {
                _ = Task.Run(DiscoverGoveeDevices);
                _ = Task.Run(DiscoverGoveeBleDevices);
            }

            if (target == DiscoveryTarget.All || target == DiscoveryTarget.Wiz)
            {
                _ = Task.Run(DiscoverWizDevices);
            }

            if (target == DiscoveryTarget.All || target == DiscoveryTarget.Solarman)
            {
                _ = Task.Run(DiscoverSolarmanDevices);
            }

            // ? NEW: Philips Hue Bridge Discovery
            if (target == DiscoveryTarget.All || target == DiscoveryTarget.PhilipsHue)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await DiscoverPhilipsHueBridges().ConfigureAwait(false);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }

        }

        private static async Task ScanKnownDevices(DiscoveryTarget target)
        {
            if (target != DiscoveryTarget.All && target != DiscoveryTarget.Shelly)
                return;

            List<DeviceItem> knownShellys;
            lock (_lockObject)
            {
                knownShellys = _devices
                    .Where(d => d.SourceType == DeviceSourceType.Shelly && !string.IsNullOrEmpty(d.NetworkAddress)
                                && d.ShellyOutputChannel < 0  // Skip channel sub-devices; parent device handles them
                                && d.ShellyGen > 0)           // Skip sensor tiles (ShellyGen not set = 0)
                    .ToList();
            }

            if (knownShellys.Count == 0)
                return;


            foreach (var d in knownShellys)
            {
                var sd = new DiscoveredDevice(
                    networkName: d.NetworkName,
                    networkAddress: d.NetworkAddress,
                    macAddress: d.MACAddress,
                    sourceType: DeviceSourceType.Shelly,
                    deviceName: d.Label,
                    deviceType: d.ShellyModelType,
                    generation: d.ShellyGen,
                    numOutputs: d.ShellyNumOutputs,
                    wifiSSID: d.WifiSSID);

                TaskTracker.RunAsync(() => ReadShellyDeviceValuesAsync(sd), $"DevicesData.RescanShelly.{d.Identifier}");

                // Also check for new BT sensors on Gen2+ gateways
                if (d.Type == DeviceType.Gateway)
                {
                    // Gateways: let the gateway scan for new Shelly BLU devices and pair them first
                    var pairingToken = _pendingDiscoveryCts?.Token ?? CancellationToken.None;
                    TaskTracker.RunAsync(() => PairNewBluDevicesAsync(d, pairingToken), $"DevicesData.PairBLU.{d.Identifier}");
                }
                else if (d.ShellyGen >= 2)
                {
                    TaskTracker.RunAsync(() => ScanGatewayForNewBluetoothDevicesAsync(d), $"DevicesData.ScanBT.{d.Identifier}");
                }
            }
        }

        private static async Task WaitForDiscoveryCompletion(
            DevicesWLEDDiscovery? wledDiscovery, 
            DevicesShellyDiscovery? shellyDiscovery)
        {
            // Wait for timeout
            await Task.Delay(UpdateIntervalMaxSeconds * 1000, _pendingDiscoveryCts!.Token).ConfigureAwait(false);

            // Stop discovery services
            wledDiscovery?.StopDiscovery();
            shellyDiscovery?.StopDiscovery();

            // Give a short grace period for cleanup
            await Task.Delay(200).ConfigureAwait(false);

        }

        private static void RestoreMissingDevices(List<string> devicesBeforeDiscovery)
        {
            lock (_lockObject)
            {
                var devicesAfterDiscovery = _devices.Select(d => d.Identifier).ToList();
                var missingDevices = devicesBeforeDiscovery.Except(devicesAfterDiscovery).ToList();

                if (missingDevices.Count == 0)
                {
                    return;
                }


                int restoredCount = 0;
                foreach (var identifier in missingDevices)
                {
                    // ? FIX: First check if device still exists in _devices (shouldn't happen, but safety check)
                    if (_devices.Any(d => d.Identifier == identifier))
                    {
                        continue;
                    }
                    
                    var info = _devicesInfo.Find(x => x.Identifier == identifier);
                    if (info is null)
                    {
                        continue;
                    }
                    
                    // ? FIX: Relax requirements - only need identifier to restore
                    // NetworkAddress and Label can be empty for sleeping devices
                    var device = DeviceItemFactory.CreateOfflineFromInfo(info);
                    
                    // ? FIX: Ensure device has at least a basic label
                    if (string.IsNullOrEmpty(device.Label))
                    {
                        device.Label = device.NetworkName ?? $"Device {identifier.Substring(0, Math.Min(8, identifier.Length))}";
                    }
                    
                    _devices.Add(device);
                    restoredCount++;
                }

            }
        }

        private static async Task StopDiscoveryServicesGracefully(
            DevicesWLEDDiscovery? wledDiscovery, 
            DevicesShellyDiscovery? shellyDiscovery)
        {
            try
            {
                wledDiscovery?.StopDiscovery();
                shellyDiscovery?.StopDiscovery();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Give services time to clean up
            await Task.Delay(200).ConfigureAwait(false);
        }

        private static void FinalizeDiscovery(
            DevicesWLEDDiscovery? wledDiscovery, 
            DevicesShellyDiscovery? shellyDiscovery)
        {
            if (wledDiscovery is not null)
            {
                wledDiscovery.WLEDDeviceFound -= WLEDDeviceFound;
            }
            if (shellyDiscovery is not null)
            {
                shellyDiscovery.ShellyDeviceFound -= ShellyDeviceFound;
                shellyDiscovery.ShellyBluetoothDeviceFound -= ShellyBluetoothDeviceFound;
            }

            _pendingDiscoveryCts?.Dispose();
            _pendingDiscoveryCts = null;

            ResetDiscoveryFlag();
        }

        private static void ResetDiscoveryFlag()
        {
            lock (_discoveryLock)
            {
                _discoveryRunning = false;
            }
        }

        #endregion

        #region Device Found Event Handlers

        private static void WLEDDeviceFound(object? sender, DiscoveredDevice device)
        {
            TaskTracker.RunAsync(() => ReadWLEDDeviceValuesAsync(device), "DevicesData.ReadWLEDDeviceValues");
        }

        private static void ShellyDeviceFound(object? sender, DiscoveredDevice device)
        {
            TaskTracker.RunAsync(() => ReadShellyDeviceValuesAsync(device), "DataPoolDevices.ReadShellyDeviceValues");
        }

        private static void ShellyBluetoothDeviceFound(object? sender, DiscoveredDevice device)
        {
            TaskTracker.RunAsync(() => ProcessBluetoothSensorAsync(device), "DataPoolDevices.ProcessBluetoothSensor");
        }

        #endregion

        #region Bluetooth Sensor Processing

        /// <summary>
        /// Process a discovered Bluetooth sensor as an independent device
        /// </summary>
        private static async Task ProcessBluetoothSensorAsync(DiscoveredDevice device)
        {
            try
            {

                // Get device type from model code
                var deviceType = DevicesShellyDiscovery.GetDeviceType(device.DeviceType);
                string category = DevicesPersistence.MapDeviceTypeToCategory(deviceType);

                DeviceItem? existingDevice;
                DeviceInfo? savedInfo;
                int deviceCount;

                lock (_lockObject)
                {
                    existingDevice = _devices.Find(d => d.Identifier == device.MACAddress);
                    savedInfo = _devicesInfo.Find(d => d.Identifier == device.MACAddress);
                    deviceCount = _devices.Count;
                }

                if (existingDevice is null)
                {
                    await CreateNewBluetoothSensor(device, savedInfo, deviceType, deviceCount);
                }
                else
                {
                    await UpdateExistingBluetoothSensor(existingDevice, device);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static async Task CreateNewBluetoothSensor(
            DiscoveredDevice device, 
            DeviceInfo? savedInfo, 
            DeviceType deviceType,
            int defaultSortPosition)
        {
            var cloudInfo = await GetShellyCloudBluInfoAsync(device.MACAddress);
            if (cloudInfo.Model is { } cloudModel && DevicesShellyDiscovery.GetDeviceType(cloudModel) is var cloudType
                && cloudType != DeviceType.GenericSensor && cloudType != DeviceType.Unknown)
            {
                deviceType = cloudType;
                device.DeviceType = cloudModel;
            }

            var newDevice = DeviceItemFactory.CreateBluetoothSensor(device, savedInfo, deviceType, defaultSortPosition + 1);

            if (!newDevice.IsNameCustomized && cloudInfo.Name is { } cloudName)
            {
                newDevice.Label = cloudName;
            }
            LinkShellyCloudEntry(newDevice, cloudInfo.Name);
            if (newDevice.Group == DeviceGroup.None && cloudInfo.Room is { } cloudRoom)
            {
                DeviceGroupMapper.Apply(newDevice, cloudRoom);
            }

            // Fetch sensor values for this BT device
            var sensors = await GetBluetoothDeviceSensorsAsync(device.NetworkAddress, device.MACAddress, includeUnknown: true);
            if (sensors.All(s => s.IsUnknown) && cloudInfo.Name is not null)
            {
                var (cloudSensors, cloudSensorType) = await GetShellyCloudSensorsForLocalAsync(newDevice);
                if (cloudSensors.Count > 0) sensors = cloudSensors;
                if (deviceType is DeviceType.Unknown or DeviceType.GenericSensor && cloudSensorType != DeviceType.Unknown)
                {
                    deviceType = cloudSensorType;
                    newDevice.Type = cloudSensorType;
                    newDevice.Category = DevicesPersistence.MapDeviceTypeToCategory(cloudSensorType);
                }
            }

            // Apply sensor corrections
            DevicesShellyBTParser.CorrectSensorTypesForDevice(sensors, deviceType);
            
            // ? FIX: Use MergeSensorConfigs to set IsDefaultSensor
            MergeSensorConfigs(sensors, savedInfo?.Sensors ?? [], deviceType);
            
            DevicesShellyBTParser.ApplyPrimarySensor(newDevice, deviceType, sensors, GetLocalizedSensorValue);
            // NOTE: Don't call FilterPrimarySensorForBadges - filtering is done in BindSensors using IsDefaultSensor
            newDevice.Sensors = sensors;

            AddDeviceItem(newDevice);
            _saveRequired = true;

        }

        private static readonly SemaphoreSlim _bluCloudNamesLock = new(1, 1);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _bluCloudIds = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Links a local BLU device to its Shelly Cloud entry (name/id) and removes the cloud duplicate.
        /// </summary>
        private static bool LinkShellyCloudEntry(DeviceItem device, string? cloudName)
        {
            string macKey = device.MACAddress.Replace(":", "").ToLowerInvariant();
            string? cloudId = _bluCloudIds.GetValueOrDefault(macKey);
            if (cloudName is null && cloudId is null) return false;
            device.SourceMetadata.SetValue(SourceMetadataKeys.ShellyCloudName, cloudName);
            device.SourceMetadata.SetValue(SourceMetadataKeys.ShellyCloudId, cloudId);
            return true;
        }

        private static void RemoveLinkedCloudDuplicates(DeviceItem device)
        {
            bool removed;
            lock (_lockObject)
            {
                removed = RemoveLowerPriorityDuplicates(device);
                if (removed) _saveRequired = true;
            }
            if (removed) NotifyItemsBulkUpdated();
        }
        private static (DateTime Time, Dictionary<string, string> Names, Dictionary<string, string> Rooms, Dictionary<string, string> Models)? _bluCloudNames;

        /// <summary>
        /// Name, room and model given to a Shelly BLU device in the Shelly app. Older gateways (e.g. SNGW-BT01) do not
        /// provide names locally, so they are read from configured Shelly Cloud connections (cloud id = MAC).
        /// </summary>
        private static async Task<(string? Name, string? Room, string? Model)> GetShellyCloudBluInfoAsync(string mac)
        {
            var connections = GetShellyCloudConnections();
            if (connections.Count == 0)
                return (null, null, null);

            await _bluCloudNamesLock.WaitAsync();
            try
            {
                if (_bluCloudNames is not { } cache || DateTime.UtcNow - cache.Time > TimeSpan.FromMinutes(2))
                {
                    var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var rooms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var models = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    _bluCloudNames = (DateTime.UtcNow, names, rooms, models); // also caches failures, so sensors don't retry one after another
                    foreach (var connectionId in connections)
                    {
                        var macs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        var listed = new Dictionary<string, (string Model, HashSet<int> Channels)>(StringComparer.OrdinalIgnoreCase);
                        foreach (var (key, value) in await FetchShellyCloudNamesAsync(connectionId, cts.Token, listed, rooms, macs))
                        {
                            names.TryAdd(key, value);
                            if ((GetShellyCloudMac(null, key) ?? macs.GetValueOrDefault(key)) is { } keyMac)
                                names.TryAdd(keyMac.ToLowerInvariant(), value);
                        }
                        foreach (var (key, value) in rooms.ToList())
                        {
                            if (macs.GetValueOrDefault(key) is { } roomMac)
                                rooms.TryAdd(roomMac.ToLowerInvariant(), value);
                        }
                        foreach (var (key, (model, _)) in listed)
                        {
                            if ((GetShellyCloudMac(null, key) ?? macs.GetValueOrDefault(key)) is not { } modelMac) continue;
                            _bluCloudIds[modelMac.ToLowerInvariant()] = key;
                            if (!string.IsNullOrEmpty(model))
                                models.TryAdd(modelMac.ToLowerInvariant(), model);
                        }
                    }
                    foreach (var (key, value) in rooms.ToList())
                    {
                        if (GetShellyCloudMac(null, key) is { } keyMac)
                            rooms.TryAdd(keyMac.ToLowerInvariant(), value);
                    }
                    _bluCloudNames = cache = (DateTime.UtcNow, names, rooms, models);
                }

                string id = mac.Replace(":", "").ToLowerInvariant();
                return (cache.Names.GetValueOrDefault(id), cache.Rooms.GetValueOrDefault(id), cache.Models.GetValueOrDefault(id));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { global::Launcher21.AppLog.Swallowed(ex); return (null, null, null); }
            catch (OperationCanceledException) { return (null, null, null); }
            finally
            {
                _bluCloudNamesLock.Release();
            }
        }

        private static async Task UpdateExistingBluetoothSensor(DeviceItem existingDevice, DiscoveredDevice device)
        {
            bool changed = false;

            // Update gateway reference if changed
            if (existingDevice.ConnectedViaDeviceId != device.ConnectedViaDeviceId)
            {
                existingDevice.ConnectedViaDeviceId = device.ConnectedViaDeviceId;
                existingDevice.NetworkAddress = device.NetworkAddress;
                changed = true;
            }

            if (!existingDevice.IsOnline)
            {
                existingDevice.IsOnline = true;
                changed = true;
            }

            var cloudInfo = await GetShellyCloudBluInfoAsync(device.MACAddress);
            if (!existingDevice.IsNameCustomized &&
                cloudInfo.Name is { } cloudName &&
                existingDevice.Label != cloudName)
            {
                existingDevice.Label = cloudName;
                changed = true;
            }

            if (LinkShellyCloudEntry(existingDevice, cloudInfo.Name))
                RemoveLinkedCloudDuplicates(existingDevice);

            if (existingDevice.Group == DeviceGroup.None && cloudInfo.Room is { } cloudRoom)
            {
                DeviceGroupMapper.Apply(existingDevice, cloudRoom);
                changed = true;
            }

            if (existingDevice.SourceType != DeviceSourceType.ShellyBluetooth)
            {
                existingDevice.SourceType = DeviceSourceType.ShellyBluetooth;
                changed = true;
            }

            var detectedType = DevicesShellyDiscovery.GetDeviceType(device.DeviceType);
            string detectedModel = device.DeviceType;
            if (cloudInfo.Model is { } cloudModel && DevicesShellyDiscovery.GetDeviceType(cloudModel) is var cloudType
                && cloudType != DeviceType.GenericSensor && cloudType != DeviceType.Unknown)
            {
                detectedType = cloudType;
                detectedModel = cloudModel;
            }
            if (detectedType != DeviceType.GenericSensor && detectedType != DeviceType.Unknown
                && (existingDevice.Type is DeviceType.GenericSensor or DeviceType.Unknown || cloudInfo.Model is not null) && existingDevice.Type != detectedType)
            {
                existingDevice.Type = detectedType;
                existingDevice.ShellyModelType = detectedModel;
                existingDevice.Category = DevicesPersistence.MapDeviceTypeToCategory(detectedType);
                changed = true;
            }

            // Update sensor values
            var sensors = await GetBluetoothDeviceSensorsAsync(device.NetworkAddress, device.MACAddress);
            if (sensors.Count == 0 && cloudInfo.Name is not null)
            {
                var (cloudSensors, cloudSensorType) = await GetShellyCloudSensorsForLocalAsync(existingDevice);
                sensors = cloudSensors;
                if (existingDevice.Type is DeviceType.Unknown or DeviceType.GenericSensor && cloudSensorType != DeviceType.Unknown)
                {
                    existingDevice.Type = cloudSensorType;
                    existingDevice.Category = DevicesPersistence.MapDeviceTypeToCategory(cloudSensorType);
                    changed = true;
                }
            }
            if (sensors.Count > 0)
            {
                DevicesShellyBTParser.CorrectSensorTypesForDevice(sensors, existingDevice.Type);
                
                // ? FIX: Merge to preserve IsDefaultSensor and other settings
                MergeSensorConfigs(sensors, existingDevice.Sensors ?? [], existingDevice.Type);
                
                DevicesShellyBTParser.ApplyPrimarySensor(existingDevice, existingDevice.Type, sensors, GetLocalizedSensorValue);
                // NOTE: Don't call FilterPrimarySensorForBadges - filtering is done in BindSensors using IsDefaultSensor
                existingDevice.Sensors = sensors;
                changed = true;
            }

            if (changed)
            {
                _saveRequired = true;
                string deviceId = existingDevice.ID;
                _mainHandler.Post(() =>
                {
                    try
                    {
                        ItemUpdated?.Invoke(null, deviceId);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }

        }

        #endregion

        #region Gateway Scanning

        /// <summary>
        /// Scans an existing Shelly gateway for new Bluetooth devices that haven't been discovered yet.
        /// This is called during device discovery to find newly paired BT sensors.
        /// </summary>
        private static async Task ScanGatewayForNewBluetoothDevicesAsync(DeviceItem gateway)
        {
            try
            {

                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

                // Get existing BT device MACs to avoid duplicates
                HashSet<string> existingBtMacs;
                HashSet<string> btMacsWithoutSensors;
                lock (_lockObject)
                {
                    var btDevices = _devices.Where(d => d.SourceType == DeviceSourceType.ShellyBluetooth).ToList();
                    existingBtMacs = btDevices
                        .Select(d => d.MACAddress.ToUpperInvariant())
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    btMacsWithoutSensors = btDevices
                        .Where(d => d.Sensors is not { Count: > 0 })
                        .Select(d => d.MACAddress.ToUpperInvariant())
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                }

                int newDevicesFound = 0;
                int offset = 0;
                int total = int.MaxValue;

                // Fetch all pages of components
                while (offset < total)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

                    string url = $"{gateway.NetworkAddress}rpc/Shelly.GetComponents?offset={offset}";
                    using var response = await client.GetAsync(new Uri(url), cts.Token);

                    if (!response.IsSuccessStatusCode)
                    {
                        break;
                    }

                    var json = await response.Content.ReadAsStringAsync();
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    
                    // Get total count for pagination
                    if (doc.RootElement.TryGetProperty("total", out var totalProp) && totalProp.TryGetInt32(out int t))
                    {
                        total = t;
                    }
                    
                    if (!doc.RootElement.TryGetProperty("components", out var componentsArray))
                    {
                        break;
                    }
                    
                    int componentsInPage = 0;
                    foreach (var comp in componentsArray.EnumerateArray())
                    {
                        componentsInPage++;
                        
                        if (!comp.TryGetProperty("key", out var keyProp))
                            continue;
                        
                        string key = keyProp.GetString() ?? "";
                        
                        // Only look for bthomedevice:* (the actual BT device entries)
                        if (!key.StartsWith("bthomedevice:", StringComparison.OrdinalIgnoreCase))
                            continue;
                        
                        // Get config.addr for MAC address
                        if (!comp.TryGetProperty("config", out var configProp))
                            continue;
                        
                        if (!configProp.TryGetProperty("addr", out var addrProp))
                            continue;
                        
                        string? btAddress = addrProp.GetString();
                        if (string.IsNullOrEmpty(btAddress))
                            continue;
                        
                        // Normalize MAC address
                        string btMac = btAddress.Replace(":", "").ToUpperInvariant();
                        
                        // Paired while the device was silent: its sensors are still missing on the gateway
                        if (gateway.Type == DeviceType.Gateway && (!existingBtMacs.Contains(btMac) || btMacsWithoutSensors.Contains(btMac)))
                            await AddBluDeviceSensorsAsync(client, gateway.NetworkAddress, btAddress, GetIdFromComponentKey(key), CancellationToken.None, completeOnly: true);

                        // Skip if we already have this BT device
                        if (existingBtMacs.Contains(btMac))
                            continue;
                        
                        // NEW BT device found! Get device info
                        string? btName = null;
                        if (configProp.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == System.Text.Json.JsonValueKind.String)
                        {
                            btName = nameProp.GetString();
                        }
                        
                        // Get model_id from attrs
                        string modelCode = "Unknown";
                        DeviceType deviceType = DeviceType.GenericSensor;
                        
                        if (comp.TryGetProperty("attrs", out var attrsProp) &&
                            attrsProp.TryGetProperty("model_id", out var modelIdProp) &&
                            modelIdProp.TryGetInt32(out int modelId))
                        {
                            (modelCode, deviceType) = DevicesShellyBTParser.MapModelId(modelId);
                        }
                        
                        string friendlyName = btName ?? DevicesShellyDiscovery.GetShellyModel(modelCode);
                        if (modelCode != "Unknown" && string.IsNullOrEmpty(btName))
                        {
                            friendlyName = DevicesShellyDiscovery.GetShellyModel(modelCode);
                            deviceType = DevicesShellyDiscovery.GetDeviceType(modelCode);
                        }
                        
                        
                        // Create DiscoveredDevice and process it
                        var discoveredDevice = new DiscoveredDevice(
                            networkName: btAddress,
                            networkAddress: gateway.NetworkAddress,
                            macAddress: btMac,
                            sourceType: DeviceSourceType.ShellyBluetooth,
                            deviceName: friendlyName,
                            deviceType: modelCode,
                            generation: 0,
                            numOutputs: 0,
                            wifiSSID: gateway.WifiSSID,
                            connectedViaDeviceId: gateway.MACAddress
                        );
                        
                        await ProcessBluetoothSensorAsync(discoveredDevice);
                        newDevicesFound++;
                        existingBtMacs.Add(btMac); // Prevent duplicates in this scan
                    }
                    
                    // Move to next page
                    offset += componentsInPage;
                    
                    // Safety check to avoid infinite loop
                    if (componentsInPage == 0)
                        break;
                }

                // Older gateways (e.g. SNGW-BT01) list their BLU devices only via BLE.CloudRelay
                using (var relayCts = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                {
                    foreach (var relay in await DevicesShellyBTParser.GetCloudRelayDevicesAsync(client, gateway.NetworkAddress, relayCts.Token))
                    {
                        if (existingBtMacs.Contains(relay.Mac))
                            continue;

                        var (modelCode, _) = DevicesShellyBTParser.InferModel(relay);
                        if (modelCode == "Unknown" && relay.Values.Count == 0)
                            continue;

                        string friendlyName = !string.IsNullOrEmpty(relay.Name)
                            ? relay.Name
                            : $"{DevicesShellyDiscovery.GetShellyModel(modelCode)} {relay.Mac[^4..]}";

                        await ProcessBluetoothSensorAsync(new DiscoveredDevice(
                            networkName: relay.Mac,
                            networkAddress: gateway.NetworkAddress,
                            macAddress: relay.Mac,
                            sourceType: DeviceSourceType.ShellyBluetooth,
                            deviceName: friendlyName,
                            deviceType: modelCode,
                            generation: 0,
                            numOutputs: 0,
                            wifiSSID: gateway.WifiSSID,
                            connectedViaDeviceId: gateway.MACAddress));
                        newDevicesFound++;
                        existingBtMacs.Add(relay.Mac);
                    }
                }

                if (newDevicesFound > 0)
                {
                }
                else
                {
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        #endregion

        #region BTHome Sensor API


        /// <summary>
        /// Fetches sensor values for a Bluetooth device from the gateway's GetComponents API
        /// Handles pagination to retrieve all components.
        /// With <paramref name="includeUnknown"/> sensors without a value yet (e.g. just paired) are returned as unknown.
        /// </summary>
        private static async Task<List<SensorItem>> GetBluetoothDeviceSensorsAsync(string gatewayAddress, string btMacAddress, bool includeUnknown = false)
        {
            var sensors = new List<SensorItem>();
            
            try
            {
                // Normalize MAC for comparison (uppercase, no colons)
                string normalizedMac = btMacAddress.Replace(":", "").ToUpperInvariant();
                
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                
                int offset = 0;
                int total = int.MaxValue;
                
                // Fetch all pages of components
                while (offset < total)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    
                    string url = $"{gatewayAddress}rpc/Shelly.GetComponents?offset={offset}";
                    using var response = await client.GetAsync(new Uri(url), cts.Token);
                    
                    if (!response.IsSuccessStatusCode)
                    {
                        break;
                    }
                    
                    var json = await response.Content.ReadAsStringAsync();
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    
                    // Get total count for pagination
                    if (doc.RootElement.TryGetProperty("total", out var totalProp) && totalProp.TryGetInt32(out int t))
                    {
                        total = t;
                    }
                    
                    if (!doc.RootElement.TryGetProperty("components", out var componentsArray))
                    {
                        break;
                    }
                    
                    int componentsInPage = 0;
                    foreach (var comp in componentsArray.EnumerateArray())
                    {
                        componentsInPage++;
                        
                        if (!comp.TryGetProperty("key", out var keyProp))
                            continue;
                        
                        string key = keyProp.GetString() ?? "";
                        
                        // Only process bthomesensor:* components
                        if (!key.StartsWith("bthomesensor:", StringComparison.OrdinalIgnoreCase))
                            continue;
                        
                        // Check if this sensor belongs to our BT device (by MAC address in config)
                        if (!comp.TryGetProperty("config", out var configProp))
                            continue;
                        
                        if (!configProp.TryGetProperty("addr", out var addrProp))
                            continue;
                        
                        string? sensorAddr = addrProp.GetString();
                        if (string.IsNullOrEmpty(sensorAddr))
                            continue;
                        
                        // Compare normalized MAC addresses
                        string normalizedSensorAddr = sensorAddr.Replace(":", "").ToUpperInvariant();
                        if (normalizedSensorAddr != normalizedMac)
                            continue;
                        
                        // This sensor belongs to our BT device - extract the value
                        if (!comp.TryGetProperty("status", out var statusProp))
                            continue;
                        
                        // Get obj_id for sensor type
                        int? objId = null;
                        if (configProp.TryGetProperty("obj_id", out var objIdProp) && objIdProp.TryGetInt32(out int oid))
                        {
                            objId = oid;
                        }
                        
                        // Get value
                        double? value = null;
                        if (statusProp.TryGetProperty("value", out var valueProp))
                        {
                            if (valueProp.ValueKind == System.Text.Json.JsonValueKind.Number)
                            {
                                value = valueProp.GetDouble();
                            }
                            else if (valueProp.ValueKind == System.Text.Json.JsonValueKind.True)
                            {
                                value = 1;
                            }
                            else if (valueProp.ValueKind == System.Text.Json.JsonValueKind.False)
                            {
                                value = 0;
                            }
                        }
                        
                        if (!objId.HasValue)
                            continue;
                        if (!value.HasValue)
                        {
                            var (unknownType, unknownUnit) = DevicesShellyBTParser.MapObjectId(objId.Value);
                            if (includeUnknown && unknownType != "Unknown" && !sensors.Any(s => s.Type == unknownType))
                                sensors.Add(new SensorItem { Id = GetIdFromComponentKey(key), Type = unknownType, Value = string.Empty, Unit = unknownUnit, IsUnknown = true });
                            continue;
                        }
                        
                        // Get name from config
                        string? sensorName = null;
                        if (configProp.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == System.Text.Json.JsonValueKind.String)
                        {
                            sensorName = nameProp.GetString();
                        }
                        
                        // Map obj_id to sensor type and unit
                        var mapped = DevicesShellyBTParser.MapObjectId(objId.Value);
                        string sensorType = mapped.Type;
                        string sensorUnit = mapped.Unit;
                        
                        // Format value based on type
                        string formattedValue = sensorType switch
                        {
                            "Temperature" or "Dewpoint" => value.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                            "Humidity" or "Moisture" or "Battery" => value.Value.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                            "Illuminance" => value.Value.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                            "Voltage" => value.Value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                            "Rotation" or "Tilt" => value.Value.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                            "Motion" or "Opening" or "DoorWindow" or "Flood" or "Smoke" => 
                                value.Value.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                            _ => value.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
                        };
                        
                        
                        
                        // ? FIX: Use the unique ID from the component key (e.g., "bthomesensor:200" -> 200)
                        // This is already unique per sensor and consistent across all polling cycles
                        int componentId = GetIdFromComponentKey(key);
                        
                        var sensor = new SensorItem
                        {
                            Id = componentId,
                            Type = sensorType,
                            Value = formattedValue,
                            Unit = sensorUnit,
                            UserName = sensorName,
                            LastUpdated = statusProp.TryGetProperty("last_updated_ts", out var tsProp) && tsProp.ValueKind == System.Text.Json.JsonValueKind.Number && tsProp.GetDouble() > 0
                                ? DateTimeOffset.FromUnixTimeSeconds((long)tsProp.GetDouble()).UtcDateTime : null
                        };
                        
                        // ? FIX: Deduplicate by Type - Shelly BLU D/W sends both 0x1A and 0x2D as "DoorWindow"
                        // Only keep the first one for each type
                        sensors.RemoveAll(s => s.IsUnknown && s.Type == sensorType);
                        if (!sensors.Any(s => s.Type == sensorType))
                        {
                            sensors.Add(sensor);
                        }
                        else
                        {
                        }
                    }
                    
                    // Move to next page
                    offset += componentsInPage;
                    
                    // Safety check to avoid infinite loop
                    if (componentsInPage == 0)
                        break;
                }

                // Fallback for gateways without bthomesensor components (e.g. SNGW-BT01)
                if (sensors.Count == 0)
                {
                    using var relayCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    var relay = (await DevicesShellyBTParser.GetCloudRelayDevicesAsync(client, gatewayAddress, relayCts.Token))
                        .Find(d => d.Mac == normalizedMac);
                    if (relay is not null)
                        sensors = DevicesShellyBTParser.ToSensorItems(relay);
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return sensors;
        }

        /// <summary>
        /// Extracts the numeric ID from a component key (e.g., "bthomesensor:200" -> 200)
        /// </summary>
        private static int GetIdFromComponentKey(string key)
        {
            int colonIndex = key.LastIndexOf(':');
            if (colonIndex >= 0 && colonIndex < key.Length - 1)
            {
                if (int.TryParse(key.AsSpan(colonIndex + 1), out int id))
                    return id;
            }
            return 0;
        }

        #endregion

        #region Device Value Reading

        private static async Task ReadWLEDDeviceValuesAsync(DiscoveredDevice device)
        {
            // ? NEW: Inject valid SSID if missing
            if (string.IsNullOrEmpty(device.WifiSSID))
            {
                device.WifiSSID = GetCurrentSSID();
            }

            if (string.IsNullOrEmpty(device.NetworkAddress))
            {
                return;
            }


            try
            {
                if (!IsLocalNetworkAvailable())
                {
                    return;
                }

                var client = GetWLedClient(device.NetworkAddress);

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var data = await client.Get().WaitAsync(cts.Token);

                var deviceType = (int)data.Information.Leds.LightCapabilities switch
                {
                    0 => DeviceType.LightWhite,
                    1 => DeviceType.LightRGB,
                    2 => DeviceType.LightCT,      // CCT strip: adjustable color temperature
                    3 => DeviceType.LightRGBW,
                    _ => DeviceType.Light
                };

                // ? FIX: Map WLED brightness (0-255) to our 1-254 range
                byte wledBrightness = data.State.Brightness;
                byte currentBrightness = wledBrightness == 0 ? (byte)1 : (byte)Math.Min((int)wledBrightness, 254);
                var mycolor   = data.State.Segments[data.State.MainSegment].Colors;
                // SegmentColors.Primary/Secondary are Kevsoft.WLED.Color structs (R,G,B,W)
                var wledPrimary   = mycolor.Primary;
                var wledSecondary = mycolor.Secondary;
                var currentColor = new Android.Graphics.Color(wledPrimary.R, wledPrimary.G, wledPrimary.B);
                int currentWhiteIntensity = deviceType == DeviceType.LightRGBW ? (wledPrimary.W ?? 0) : 0;

                Android.Graphics.Color secondaryColor = Android.Graphics.Color.Transparent;
                int secondaryWhiteIntensity = 0;
                if (wledSecondary.HasValue)
                {
                    secondaryColor = new Android.Graphics.Color(wledSecondary.Value.R, wledSecondary.Value.G, wledSecondary.Value.B);
                    secondaryWhiteIntensity = deviceType == DeviceType.LightRGBW ? (wledSecondary.Value.W ?? 0) : 0;
                }

                int currentEffect = data.State.Segments[data.State.MainSegment].EffectId;


                bool deviceUpdated = false;
                string deviceIdForEvent = "";

                lock (_lockObject)
                {
                    var existingDevice = _devices.Find(x => x.Identifier == device.MACAddress);
                    if (existingDevice is null)
                    {

                        var savedInfo = _devicesInfo.Find(x => x.Identifier == device.MACAddress);
                        string category = "light";
                        DeviceGroup group = DeviceGroup.None;
                        
                        // ? FIX: Use saved user-defined name if available
                        string deviceName = data.Information.Name;

                        if (savedInfo is not null)
                        {
                            category = !string.IsNullOrEmpty(savedInfo.DeviceCategory) ? savedInfo.DeviceCategory : "light";
                            if (!string.IsNullOrEmpty(savedInfo.DeviceGroup) && Enum.TryParse<DeviceGroup>(savedInfo.DeviceGroup, out var parsedGroup))
                            {
                                group = parsedGroup;
                            }
                            
                            // ? FIX: Restore user-customized name
                            if (savedInfo.IsNameCustomized && !string.IsNullOrEmpty(savedInfo.Label))
                            {
                                deviceName = savedInfo.Label;
                            }
                            
                        }

                        var newDevice = new DeviceItem(data.Information.MacAddress, device.NetworkName,
                             device.NetworkAddress, data.Information.MacAddress, deviceName, category,
                             savedInfo?.SortPosition ?? _devices.Count + 1, savedInfo?.Favorite ?? false,
                             savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                             true, savedInfo?.Calls ?? 0, savedInfo?.Hide ?? false, true, data.State.On,
                             currentColor, currentBrightness, currentWhiteIntensity, device.WifiSSID);

                        newDevice.SourceType = DeviceSourceType.WLED;
                        newDevice.Type = deviceType;
                        
                        newDevice.LightSecondaryColor = secondaryColor;
                        newDevice.LightSecondaryWhiteIntensity = secondaryWhiteIntensity;
                        newDevice.LightEffect = currentEffect;
                        newDevice.IsOnline = true;
                        newDevice.IsNameCustomized = savedInfo?.IsNameCustomized ?? false; // ? NEW

                        AddDeviceItem(newDevice);
                        _saveRequired = true;
                    }
                    else
                    {

                        if (existingDevice.SourceType == DeviceSourceType.Unknown)
                        {
                            existingDevice.SourceType = DeviceSourceType.WLED;
                        }

                        // Update WifiSSID if discovered again
                        if (!string.IsNullOrEmpty(device.WifiSSID))
                        {
                             existingDevice.WifiSSID = device.WifiSSID;
                        }

                        bool wasOffline = !existingDevice.IsOnline;

                        bool changed = wasOffline ||
                                       existingDevice.NetworkAddress != device.NetworkAddress ||
                                       existingDevice.On != data.State.On ||
                                       existingDevice.Type != deviceType ||
                                       existingDevice.LightColor.ToArgb() != currentColor.ToArgb() ||
                                       existingDevice.LightBrightness != currentBrightness ||
                                       existingDevice.LightEffect != currentEffect;

                        if (changed)
                        {
                            existingDevice.NetworkAddress = device.NetworkAddress;

                            // ? FIX: Only sync name from WLED if user hasn't customized it
                            if (!existingDevice.IsNameCustomized)
                            {
                                existingDevice.Label = data.Information.Name;
                            }
                            else if (string.IsNullOrEmpty(existingDevice.Label))
                            {
                                existingDevice.Label = data.Information.Name;
                            }

                            existingDevice.On = data.State.On;
                            existingDevice.Type = deviceType;
                            
                            existingDevice.LightColor = currentColor;
                            existingDevice.LightBrightness = currentBrightness;
                            existingDevice.LightWhiteIntensity = currentWhiteIntensity;
                            existingDevice.CommunicationRunning = false;
                            existingDevice.NetworkName = device.NetworkName;
                            existingDevice.IsOnline = true;

                            existingDevice.LightSecondaryColor = secondaryColor;
                            existingDevice.LightSecondaryWhiteIntensity = secondaryWhiteIntensity;
                            existingDevice.LightEffect = currentEffect;

                            deviceUpdated = true;
                            _saveRequired = true;
                            deviceIdForEvent = existingDevice.ID;
                        }
                    }

                }

                if (deviceUpdated && !string.IsNullOrEmpty(deviceIdForEvent))
                {
                    _mainHandler.Post(() =>
                    {
                        try
                        {
                            ItemUpdated?.Invoke(null, deviceIdForEvent);
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (System.OperationCanceledException)
            {
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Try to add a WLED device by manually entering IP address
        /// </summary>
        public static async Task<bool> TryAddWLEDDeviceByIP(string ipAddress, CancellationToken cancellationToken = default)
        {
            try
            {
                // Ensure IP address has http:// prefix
                if (!ipAddress.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && 
                    !ipAddress.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    ipAddress = $"http://{ipAddress}";
                }

                // Ensure trailing slash
                if (!ipAddress.EndsWith("/"))
                {
                    ipAddress += "/";
                }


                // Check if it's a WLED device
                bool isWled = await DevicesWLEDDiscovery.IsWLEDDevice(ipAddress, cancellationToken);
                if (!isWled)
                {
                    return false;
                }

                // Get device info
                var client = GetWLedClient(ipAddress);
                var response = await client.Get().WaitAsync(cancellationToken);

                string? ssid = GetCurrentSSID();

                // Create discovered device object
                var discoveredDevice = new DiscoveredDevice(
                    networkName: response.Information.Name ?? "WLED",
                    networkAddress: ipAddress,
                    macAddress: response.Information.MacAddress,
                    sourceType: DeviceSourceType.WLED,
                    deviceName: response.Information.Name ?? "WLED",
                    wifiSSID: ssid);

                // Add device
                await ReadWLEDDeviceValuesAsync(discoveredDevice);

                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Try to add a Shelly device by manually entering IP address
        /// </summary>
        public static async Task<bool> TryAddShellyDeviceByIP(string ipAddress, CancellationToken cancellationToken = default)
        {
            try
            {
                // Ensure IP address has http:// prefix
                if (!ipAddress.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && 
                    !ipAddress.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    ipAddress = $"http://{ipAddress}";
                }

                // Ensure trailing slash
                if (!ipAddress.EndsWith("/"))
                {
                    ipAddress += "/";
                }


                // Check if it's a Shelly device
                var shellyDiscovery = DevicesShellyDiscovery.GetInstance();
                if (shellyDiscovery == null)
                {
                    return false;
                }

                var shellyInfo = await shellyDiscovery.IsShellyDevice(ipAddress, cancellationToken);
                if (shellyInfo == null)
                {
                    return false;
                }

                string? ssid = GetCurrentSSID();

                // Create discovered device object
                var discoveredDevice = new DiscoveredDevice(
                    networkName: shellyInfo.Name,
                    networkAddress: ipAddress,
                    macAddress: shellyInfo.Mac,
                    sourceType: DeviceSourceType.Shelly,
                    deviceName: shellyInfo.Name,
                    deviceType: shellyInfo.Type,
                    generation: shellyInfo.Gen,
                    numOutputs: shellyInfo.NumOutputs,
                    wifiSSID: ssid);

                // Add device
                await ReadShellyDeviceValuesAsync(discoveredDevice);

                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// ? NEW: Add a sleeping Shelly device as an offline placeholder.
        /// The device will be fully initialized when it wakes up and responds during polling.
        /// </summary>
        public static Task<bool> TryAddSleepingShellyDeviceByIP(string ipAddress)
        {
            try
            {
                // Ensure IP address has http:// prefix
                if (!ipAddress.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && 
                    !ipAddress.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    ipAddress = $"http://{ipAddress}";
                }

                // Ensure trailing slash
                if (!ipAddress.EndsWith("/"))
                {
                    ipAddress += "/";
                }

                // Extract IP for MAC generation (we don't have real MAC, so generate placeholder)
                string ipOnly = ipAddress.Replace("http://", "").Replace("https://", "").TrimEnd('/');
                string placeholderMac = $"SLEEP_{ipOnly.Replace(".", "_")}";
                
                string? ssid = GetCurrentSSID();

                lock (_lockObject)
                {
                    // Check if device already exists
                    if (_devices.Any(d => d.NetworkAddress == ipAddress || d.Identifier == placeholderMac))
                    {
                        return Task.FromResult(false);
                    }
                    
                    // Check if we have saved info for this IP (from previous session)
                    var savedInfo = _devicesInfo.FirstOrDefault(i => i.NetworkAddress == ipAddress);
                    
                    // Create placeholder device
                    var sleepingDevice = new DeviceItem(
                        identifier: savedInfo?.Identifier ?? placeholderMac,
                        networkName: savedInfo?.NetworkName ?? $"Shelly @ {ipOnly}",
                        networkAddress: ipAddress,
                        macAddress: savedInfo?.Identifier ?? placeholderMac,
                        label: savedInfo?.Label ?? $"Shelly @ {ipOnly}",
                        category: savedInfo?.DeviceCategory ?? DeviceCategoryNames.Climate, // Default to climate for TRVs
                        sortPosition: savedInfo?.SortPosition ?? _devices.Count + 1,
                        favorite: savedInfo?.Favorite ?? false,
                        favoriteSortPosition: savedInfo?.FavoriteSortPosition ?? _devices.Count + 1,
                        favoriteButtonShow: true,
                        calls: savedInfo?.Calls ?? 0,
                        hide: savedInfo?.Hide ?? false,
                        isSelected: true,
                        on: false,
                        lightColor: Android.Graphics.Color.Transparent,
                        lightBrightness: 0,
                        wifiSSID: ssid);

                    sleepingDevice.SourceType = DeviceSourceType.Shelly;
                    sleepingDevice.Type = savedInfo?.Type ?? DeviceType.TRV; // Default to TRV (most common sleeping device)
                    sleepingDevice.IsOnline = false; // Mark as offline/sleeping
                    sleepingDevice.IsNameCustomized = savedInfo?.IsNameCustomized ?? false;
                    
                    // Restore group if saved
                    if (!string.IsNullOrEmpty(savedInfo?.DeviceGroup) && 
                        Enum.TryParse<DeviceGroup>(savedInfo.DeviceGroup, out var group))
                    {
                        sleepingDevice.Group = group;
                    }
                    
                    // ? FIX: Restore CustomGroupName from saved info
                    if (!string.IsNullOrEmpty(savedInfo?.CustomGroupName))
                    {
                        sleepingDevice.CustomGroupName = savedInfo.CustomGroupName;
                    }

                    AddDeviceItem(sleepingDevice);
                    _saveRequired = true;
                    
                }
                
                // Save immediately so device persists across app restarts
                CheckToSave();
                
                return Task.FromResult(true);
            }
            catch (Exception)
            {
                return Task.FromResult(false);
            }
        }
        
        /// <summary>
        /// ? NEW: Discovers Philips Hue Bridges and their lights
        /// </summary>
        private static async Task DiscoverPhilipsHueBridges()
        {
            try
            {
                
                // Step 1: Discover bridges via mDNS
                var bridges = await DevicesDataPhilipsHue.DiscoverBridges();
                
                if (bridges.Count == 0)
                {
                    return;
                }
                
                
                // Step 2: For each bridge, check if we have an API key or need authentication
                foreach (var bridge in bridges)
                {
                    try
                    {
                        string bridgeIP = bridge.NetworkAddress;
                        string bridgeId = !string.IsNullOrEmpty(bridge.MACAddress) && bridge.MACAddress != "unknown"
                            ? bridge.MACAddress.ToLowerInvariant()
                            : bridgeIP;
                        string? apiKey = DevicesDataPhilipsHue.GetStoredApiKey(bridgeId);
                        
                        if (string.IsNullOrEmpty(apiKey))
                        {
                            
                            // Try to authenticate (user must press button on bridge!)
                            apiKey = await DevicesDataPhilipsHue.AuthenticateBridge(bridgeIP);
                            
                            if (string.IsNullOrEmpty(apiKey))
                            {
                                // TODO: Show notification to user: "Press button on Hue Bridge to connect"
                                continue;
                            }
                            
                            // Store API key for future use
                            DevicesDataPhilipsHue.StoreApiKey(bridgeId, apiKey);
                        }
                        else
                        {
                        }
                        
                        await ImportHueBridgeDevices(bridgeIP, bridgeId, apiKey);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                _saveRequired = true;
                CheckToSave();
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Imports lights and sensors of one Hue bridge. bridgeIP may be a local address or a cloud address
        /// (DevicesDataHueCloud.CloudAddress); the identifiers only depend on bridgeId, so a bridge imported via the
        /// cloud is taken over by the local discovery later on (and vice versa).
        /// </summary>
        internal static async Task<int> ImportHueBridgeDevices(string bridgeIP, string bridgeId, string apiKey)
        {
                        // Step 3: Discover lights on this bridge
                        var lights = await DevicesDataPhilipsHue.DiscoverLights(bridgeIP, apiKey);
                        lights.AddRange(await DevicesDataPhilipsHue.DiscoverSensors(bridgeIP, apiKey));

                        if (lights.Count == 0)
                        {
                            return 0;
                        }


                        // Step 3b: Fetch room/group mapping (lightId ? DeviceGroup)
                        var roomGroupMap = await DevicesDataPhilipsHue.GetRoomGroupMap(bridgeIP, apiKey);
                        
                        // Step 4: Add/update each light
                        string? currentSSID = GetCurrentSSID();
                        var hueIdentifiers = new HashSet<string>(lights.Select(l => DeviceIdentifiers.Build(DeviceSourceType.PhilipsHue, l.SourceId ?? l.MACAddress, bridgeId)), StringComparer.Ordinal);
                        MarkMissingAtSource(DeviceSourceType.PhilipsHue, bridgeId, hueIdentifiers);

                        foreach (var light in lights)
                        {
                            try
                            {
                                // Create DeviceItem from DiscoveredDevice
                                var deviceItem = new DeviceItem(
                                    identifier: DeviceIdentifiers.Build(DeviceSourceType.PhilipsHue, light.SourceId ?? light.MACAddress, bridgeId),
                                    networkName: light.DeviceName,
                                    networkAddress: bridgeIP,
                                    macAddress: light.MACAddress,
                                    label: light.DeviceName,
                                    category: DeviceCategoryNames.Light,
                                    sortPosition: 0,
                                    favorite: false,
                                    favoriteSortPosition: 0,
                                    favoriteButtonShow: true,
                                    calls: 0,
                                    hide: false,
                                    isSelected: true,
                                    on: false,
                                    lightColor: Android.Graphics.Color.White,
                                    lightBrightness: 128,
                                    wifiSSID: currentSSID
                                );
                                
                                deviceItem.SourceType = DeviceSourceType.PhilipsHue;
                                deviceItem.Type = DetermineHueLightType(light.DeviceType);
                                deviceItem.SourceConnectionId = bridgeId;
                                deviceItem.SourceId = light.SourceId;

                                if (light.DeviceType is "motion" or "contact")
                                {
                                    deviceItem.Type = light.DeviceType == "motion" ? DeviceType.MotionSensor : DeviceType.DoorWindowSensor;
                                    deviceItem.Category = DeviceCategoryNames.Sensor;
                                    if (light.SourceId is not null && roomGroupMap.TryGetValue(light.SourceId, out var sensorRoom))
                                    {
                                        string? sensorRoomName = sensorRoom.Group != DeviceGroup.None
                                            ? DeviceGroupMapper.GetLocalizedName(sensorRoom.Group)
                                            : sensorRoom.CustomGroupName;
                                        if (!string.IsNullOrEmpty(sensorRoomName))
                                        {
                                            AddCustomGroup(sensorRoomName);
                                            deviceItem.CustomGroupName = sensorRoomName;
                                            deviceItem.Group = DeviceGroup.Other;
                                        }
                                    }
                                    try { await PollHueSensorDevice(deviceItem, CancellationToken.None); }
                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                    AddDeviceItem(deviceItem);
                                    string sensorAddedId = deviceItem.ID;
                                    _mainHandler.Post(() =>
                                    {
                                        try { ItemAdded?.Invoke(null, sensorAddedId); }
                                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                    });
                                    continue;
                                }

                                // Apply room/group from Hue bridge groups
                                if (light.SourceId is not null &&
                                    roomGroupMap.TryGetValue(light.SourceId, out var roomInfo))
                                {
                                    string? roomName = roomInfo.Group != DeviceGroup.None
                                        ? DeviceGroupMapper.GetLocalizedName(roomInfo.Group)
                                        : roomInfo.CustomGroupName;
                                    if (!string.IsNullOrEmpty(roomName))
                                    {
                                        AddCustomGroup(roomName);
                                        deviceItem.CustomGroupName = roomName;
                                        deviceItem.Group = DeviceGroup.Other;
                                    }
                                }
                                
                                // Get initial status (including color)
                                var status = await DevicesDataPhilipsHue.GetStatus(deviceItem);
                                if (status != null)
                                {
                                    deviceItem.On = status.IsOn;
                                    // ? FIX: Clamp to valid range (1-254) to match SeekBar Max
                                    deviceItem.LightBrightness = (byte)System.Math.Clamp((int)status.Brightness, 1, 254);

                                    // ? NEW: Set color from status
                                    if (status.Color.HasValue)
                                    {
                                        deviceItem.LightColor = status.Color.Value;
                                    }

                                    // ? NEW: Set color temperature for CT lights
                                    if (status.ColorTemperature.HasValue && status.ColorTemperature.Value > 0)
                                    {
                                        deviceItem.LightColorTemperature = status.ColorTemperature.Value;
                                    }

                                    if (!string.IsNullOrEmpty(status.Name))
                                    {
                                        deviceItem.Label = status.Name;
                                    }
                                }
                                
                                AddDeviceItem(deviceItem);
                                
                                string addedId = deviceItem.ID;
                                _mainHandler.Post(() =>
                                {
                                    try
                                    {
                                        ItemAdded?.Invoke(null, addedId);
                                    }
                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                });
                                
                            }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        }
            return lights.Count;
        }

        /// <summary>
        /// Imports all lights/sensors of the bridge behind a Hue cloud connection (cloud-only until the bridge is found locally).
        /// Returns the number of devices or -1 if the bridge is not reachable via the cloud.
        /// </summary>
        public static async Task<int> ImportHueCloudDevicesAsync(string connectionId)
        {
            try
            {
                if (DevicesDataHueCloud.PrepareImport(connectionId) is not { } target) return -1;
                if (await DevicesDataPhilipsHue.GetData(target.Address, target.ApiKey, "resource/bridge") is null) return -1;
                int count = await ImportHueBridgeDevices(target.Address, target.BridgeId, target.ApiKey);
                _saveRequired = true;
                CheckToSave();
                return count;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return -1; }
        }

        /// <summary>
        /// ? NEW: Determines DeviceType
        /// Most Philips Hue lights are RGB-based (not RGBW) - they mix RGB to create white
        /// </summary>
        private static DeviceType DetermineHueLightType(string? hueType)
        {
            if (string.IsNullOrEmpty(hueType))
                return DeviceType.Light;
            
            return hueType.ToLowerInvariant() switch
            {
                // "Extended color light" = RGB color lights (e.g., Hue Color, Hue Color GU10)
                var t when t.Contains("extended color") => DeviceType.LightRGB,
                // "Color temperature light" = Adjustable white with warm/cool tone (e.g., Hue Ambiance, White Ambiance GU10)
                // IMPORTANT: Must be checked BEFORE the generic "color" case because the string contains "color"!
                var t when t.Contains("temperature") => DeviceType.LightCT,
                // Generic "color light" = RGB (no color temperature in name)
                var t when t.Contains("color") => DeviceType.LightRGB,
                // "Dimmable light" = Brightness only (no color temperature control)
                var t when t.Contains("dimmable") => DeviceType.LightWhite,
                // "On/Off light" = Simple on/off (no dimming)
                var t when t.Contains("on/off") => DeviceType.Light,
                _ => DeviceType.Light
            };
        }

        #endregion
    }
}
