using Launcher21.Models;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Handles persistence (loading/saving) of device data to/from JSON storage.
    /// Separated from DevicesData for better separation of concerns.
    /// Thread-safe for concurrent access.
    /// </summary>
    internal static class DevicesPersistence
    {
        private const string DataFileName = "Devices.json";
        
        // ? NEW: Thread-safety for file access
        private static readonly SemaphoreSlim _fileLock = new(1, 1);
        
        // ? NEW: Reusable JSON options
        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            Converters = { new FlexibleBooleanConverter() }
        };

        private const bool VerboseLogging = false;

        private sealed class FlexibleBooleanConverter : JsonConverter<bool>
        {
            public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                return reader.TokenType switch
                {
                    JsonTokenType.True => true,
                    JsonTokenType.False => false,
                    JsonTokenType.Number when reader.TryGetInt32(out int number) => number != 0,
                    JsonTokenType.String when TryParse(reader.GetString(), out bool value) => value,
                    _ => throw new JsonException($"Expected a boolean value, got {reader.TokenType}.")
                };
            }

            public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options)
            {
                writer.WriteBooleanValue(value);
            }

            private static bool TryParse(string? value, out bool result)
            {
                if (bool.TryParse(value, out result))
                {
                    return true;
                }

                if (value is "1" or "yes" or "on")
                {
                    result = true;
                    return true;
                }

                if (value is "0" or "no" or "off")
                {
                    result = false;
                    return true;
                }

                result = false;
                return false;
            }
        }


        /// <summary>
        /// Loads device information from JSON file.
        /// </summary>
        /// <returns>List of saved DeviceInfo, or empty list if file doesn't exist or is empty</returns>
        public static async Task<List<DeviceInfo>> LoadDeviceInfoAsync()
        {
            await _fileLock.WaitAsync();
            try
            {
                return await LoadDeviceInfoInternalAsync();
            }
            finally
            {
                _fileLock.Release();
            }
        }
        
        /// <summary>
        /// Internal version without lock - for use when caller already holds the lock.
        /// </summary>
        private static async Task<List<DeviceInfo>> LoadDeviceInfoInternalAsync()
        {
            try
            {
                string filePath = GetFilePath();
                if (!File.Exists(filePath))
                {
                    return [];
                }

                string json = await File.ReadAllTextAsync(filePath);
                var savedDevices = JsonSerializer.Deserialize<List<DeviceInfo>>(json, _jsonOptions);

                if (savedDevices is null || savedDevices.Count == 0)
                {
                    return [];
                }

                return savedDevices;
            }
            catch (Exception)
            {
                return [];
            }
        }

        /// <summary>
        /// Synchronous version of LoadDeviceInfo for backward compatibility.
        /// Implemented with fully synchronous I/O so it does NOT hop through
        /// Task.Run(...).GetAwaiter().GetResult(). That pattern consumed two
        /// ThreadPool threads per call (one to host the async state machine,
        /// one blocked waiting for it) and was a major contributor to
        /// ThreadPool starvation, which manifested as periodic timers and
        /// Handler.Post continuations stalling after a few minutes of runtime.
        /// </summary>
        public static List<DeviceInfo> LoadDeviceInfo()
        {
            if (!_fileLock.Wait(5000))
                return [];
            try
            {
                string filePath = GetFilePath();
                if (!File.Exists(filePath))
                {
                    return [];
                }

                string json = File.ReadAllText(filePath);
                var savedDevices = JsonSerializer.Deserialize<List<DeviceInfo>>(json, _jsonOptions);

                if (savedDevices is null || savedDevices.Count == 0)
                {
                    return [];
                }

                return savedDevices;
            }
            catch (Exception)
            {
                return [];
            }
            finally
            {
                _fileLock.Release();
            }
        }

        /// <summary>
        /// Creates DeviceItem instances from saved DeviceInfo records.
        /// Only creates items for devices with complete data (NetworkAddress + Label).
        /// </summary>
        /// <param name="savedDeviceInfo">List of DeviceInfo to convert</param>
        /// <param name="existingDeviceIds">IDs of devices that already exist (to skip duplicates)</param>
        /// <returns>List of DeviceItem instances created from saved data</returns>
        public static List<DeviceItem> CreateDevicesFromInfo(List<DeviceInfo> savedDeviceInfo, HashSet<string> existingDeviceIds)
        {
            // ? NEW: Input validation
            if (savedDeviceInfo is null || savedDeviceInfo.Count == 0)
            {
                return [];
            }

            existingDeviceIds ??= [];

            var devices = new List<DeviceItem>(savedDeviceInfo.Count);

            foreach (var info in savedDeviceInfo)
            {
                // Skip if device already exists (from discovery)
                if (existingDeviceIds.Contains(info.Identifier))
                    continue;

                // Skip if essential data is missing (device was never fully discovered)
                if (string.IsNullOrEmpty(info.NetworkAddress) || string.IsNullOrEmpty(info.Label))
                    continue;

                try
                {
                    var device = CreateDeviceFromInfo(info);
                    devices.Add(device);

                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            if (devices.Count > 0)
            {
            }

            return devices;
        }

        /// <summary>
        /// Creates a single DeviceItem from DeviceInfo.
        /// Extracted for better testability and maintainability.
        /// </summary>
        private static DeviceItem CreateDeviceFromInfo(DeviceInfo info)
        {
            // ? UNIFIED: Use saved DeviceCategory if available, otherwise infer from SourceType/SwitchType
            string category = DetermineCategoryFromInfo(info);
            
            // ? FIX: Parse saved DeviceGroup string to enum
            DeviceGroup group = ParseDeviceGroup(info.DeviceGroup);

            // Create device item from saved info - initially offline
            var device = new DeviceItem(
                identifier: info.Identifier,
                networkName: info.NetworkName,
                networkAddress: info.NetworkAddress,
                macAddress: info.Identifier,
                label: info.Label,
                category: category,
                sortPosition: info.SortPosition,
                favorite: info.Favorite,
                favoriteSortPosition: info.FavoriteSortPosition,
                favoriteButtonShow: true,
                calls: info.Calls,
                hide: info.Hide,
                isSelected: true,
                on: false, // Offline devices shown as off
                lightColor: Android.Graphics.Color.Transparent,
                lightBrightness: 128
            );

            // ? UNIFIED: Restore all device properties
            device.RoomSortPosition = info.RoomSortPosition;
            device.RoomFavoriteSortPosition = info.RoomFavoriteSortPosition;
            device.SourceType = info.SourceType;
            device.Type = info.Type; // ? Restore DeviceType
            device.IsOnline = false;
            
            // ? FIX: For sensor tiles with Unknown type, try to infer from identifier
            // Sensor MAC format: {parentMAC}_{sensorType}_{sensorId}
            if (device.Type == DeviceType.Unknown && device.Identifier.Contains("_"))
            {
                var parts = device.Identifier.Split('_');
                if (parts.Length >= 2)
                {
                    string sensorType = parts[^2]; // Second-to-last part is the sensor type
                    var inferredType = sensorType == "Channel" ? DeviceType.Switch : SensorTypes.ToDeviceType(sensorType, DeviceType.Unknown);
                    
                    if (inferredType != DeviceType.Unknown)
                    {
                        device.Type = inferredType;
                    }
                }
            }
            
            // Restore sensor configuration
            device.Sensors = info.Sensors;
            device.Functions = info.Functions ?? [];
            device.MainFunctionKey = info.MainFunctionKey;
            device.SecondaryFunctionKey = info.SecondaryFunctionKey;

            device.Presets = info.Presets;
            device.PresetsLastUpdate = info.PresetsLastUpdate;

            // ? NEW: Restore IsNameCustomized
            device.IsNameCustomized = info.IsNameCustomized;
            device.SegmentCount = info.SegmentCount;

            // ? FIX: Restore Shelly-specific
            // ? Load Type property
            device.Type = info.Type;
            
            device.SourceMetadata = new Dictionary<string, string>(info.SourceMetadata ?? []);
            device.ShellyOutputChannel = info.ShellyOutputChannel;

            // ? NEW: Restore Philips Hue specific properties
            device.MatterMac = info.MatterMac;
            device.MatterPort = info.MatterPort;
            device.MatterColorCapabilities = info.MatterColorCapabilities;
            device.MatterLinkedEndpoints = info.MatterLinkedEndpoints;
            device.SourceId = info.SourceId;
            device.SourceConnectionId = info.SourceConnectionId;

            // Restore user-configurable group
            device.Group = group;
            device.CustomGroupName = info.CustomGroupName == DeviceAlbumAdapter.UnassignedRoomFilter ? null : info.CustomGroupName;
            
            // ? NEW: Restore DisplayCategory (user's tab preference)
            if (!string.IsNullOrEmpty(info.DisplayCategory))
            {
                device.DisplayCategory = info.DisplayCategory;
            }


            // ? NEW: Map SensorValue + Normalize for binary sensors (Motion, Opening, etc.)
            device.RestoreSensorValue(info.SensorValue, info.SensorRawValue, info.SensorUnit);
            device.LastTriggered = info.LastTriggered;
            device.RestoredMainValue = info.LastMainValue;
            device.MainValueChanged = info.MainValueChanged;

            // ? FIX: Normalize
            if (!string.IsNullOrEmpty(device.SensorValue) && 
                (device.Type == DeviceType.FloodSensor ||
                 device.Type == DeviceType.SmokeSensor))
            {
                // Try to parse and re-localize the value to ensure correct format
                string cleanValue = device.SensorValue.Replace(",", ".").Trim();
                if (double.TryParse(cleanValue, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double numVal))
                {
                    // Re-localize binary values through GetLocalizedSensorValue
                    var context = Android.App.Application.Context;
                    device.SetSensorText(device.Type switch
                    {
                        DeviceType.FloodSensor =>
                            (numVal > 0) ? (context.Resources?.GetString(Resource.String.Wet) ?? "Wet") : (context.Resources?.GetString(Resource.String.Dry) ?? "Dry"),
                        DeviceType.SmokeSensor =>
                            (numVal > 0) ? (context.Resources?.GetString(Resource.String.Smoke) ?? "Smoke") : (context.Resources?.GetString(Resource.String.Clear) ?? "Clear"),
                        _ => device.SensorValue
                    });
                    device.LastMainValue = null;
                }
            }

            // ? NEW: Restore WifiSSID
            device.WifiSSID = info.WifiSSID;
            device.LocationId = info.LocationId;

            // ? NEW: Restore IgnoreConnectionStatus
            device.IgnoreConnectionStatus = info.IgnoreConnectionStatus;

            // ? NEW: Restore HideBrightnessSlider
            device.HideBrightnessSlider = info.HideBrightnessSlider;
            device.Usage = info.Usage;
            device.CustomIcon = info.CustomIcon ?? string.Empty;
            device.IncludeInSelection = info.IncludeInSelection;
            device.IncludeInAllPower = info.IncludeInAllPower;
            device.IncludeInAllCover = info.IncludeInAllCover;
            device.IncludeInAllTemperature = info.IncludeInAllTemperature;
            device.InvertGroupSwitching = info.InvertGroupSwitching;
            device.ConfirmSwitching = info.ConfirmSwitching;
            device.IsSolarProducer = info.IsSolarProducer;
            device.SolarPeakPower = info.SolarPeakPower;
            if (info.LastTargetTemperature > 5f)
                device.LastTargetTemperature = info.LastTargetTemperature;

            // Restore ExcludeFromStatusTile
            device.ExcludeFromStatusTile = info.ExcludeFromStatusTile;

            // ? FIX: Assume sensors and climate devices are online (sleeping) to show value
            if (category == "sensor" || category == "climate")
            {
                device.IsOnline = true;
            }

            // ? NEW: If IgnoreConnectionStatus is active (cloud device or WiFi matches), start as online
            if (DataPoolDevices.IsIgnoreConnectionStatusActive(device))
                device.IsOnline = true;

            return device;
        }

        /// <summary>
        /// Determines device category from DeviceInfo, with fallback logic.
        /// Priority: 1) Saved DeviceCategory, 2) Type property, 3) SourceType default
        /// </summary>
        private static string DetermineCategoryFromInfo(DeviceInfo info)
        {
            if (VerboseLogging)
            {
            }

            // ? PRIORITY 1: Use explicitly saved DeviceCategory if available
            if (!string.IsNullOrEmpty(info.DeviceCategory))
            {
                return info.DeviceCategory;
            }

            // ? PRIORITY 2: Check new Type property (most specific)
#pragma warning disable CS0618
            if (info.Type != DeviceType.Unknown)
            {
                string category = MapDeviceTypeToCategory(info.Type);

                return category;
            }
            
            // ? PRIORITY 3: Fallback to SourceType-based inference
            string result = info.SourceType switch
            {
                DeviceSourceType.WLED => "light",
                DeviceSourceType.Shelly => "switch", // Default Shelly to switch
                _ => "light" // Default fallback for unknown types
            };
            
            return result;
        }
        
        /// <summary>
        /// Maps DeviceType enum to category string for backward compatibility
        /// </summary>
        public static string MapDeviceTypeToCategory(DeviceType type)
        {
            return type switch
            {
                // ? DeviceCategory "light"
                DeviceType.LightRGBW or DeviceType.Bulb or DeviceType.Dimmer => "light",
                DeviceType.Light or DeviceType.LightWhite or DeviceType.LightRGB or DeviceType.LightCT or DeviceType.LightRGBCT => "light", // Other light types
                
                // ? DeviceCategory "climate"
                DeviceType.TRV or DeviceType.Climate or DeviceType.WaterHeater => "climate",
                DeviceType.TemperatureSensor or DeviceType.HumiditySensor or DeviceType.PressureSensor => "sensor", // Climate sensors go to "sensor"
                
                // ? DeviceCategory "sensor"
                DeviceType.EnergyMeter or DeviceType.PowerMeter =>"sensor",
                DeviceType.VoltageSensor or DeviceType.BatterySensor or DeviceType.ValveSensor => "sensor",
                DeviceType.DoorWindowSensor or DeviceType.OpeningSensor => "sensor",
                DeviceType.FloodSensor or DeviceType.SmokeSensor or DeviceType.TamperSensor => "sensor",
                DeviceType.MotionSensor or DeviceType.PresenceSensor or DeviceType.Geofence or DeviceType.EnergyFlow or DeviceType.EnergyConsumption => "sensor",
                DeviceType.DistanceSensor or DeviceType.IlluminanceSensor => "sensor",
                DeviceType.GenericSensor => "sensor",
                DeviceType.CO2Sensor or DeviceType.PM25Sensor or DeviceType.PM10Sensor or DeviceType.VOCSensor or DeviceType.ProblemSensor or DeviceType.ConnectivitySensor => "sensor",
                DeviceType.InputDigital or DeviceType.InputAnalog => "sensor",

                // ? DeviceCategory "switch"
                DeviceType.Switch or DeviceType.Relay or DeviceType.Plug or DeviceType.Cover => "switch",
                DeviceType.Lock or DeviceType.Valve or DeviceType.MediaPlayer or DeviceType.TV or DeviceType.Speaker or DeviceType.Vacuum or DeviceType.LawnMower or DeviceType.Fan => "switch",
                DeviceType.Button or DeviceType.Universal or DeviceType.Gateway or DeviceType.Router =>  "switch",
                DeviceType.Wallbox or DeviceType.Appliance => "switch",
                DeviceType.RemainingSensor => "sensor",
                DeviceType.SolarInverter or DeviceType.BatteryStorage => "sensor",
                DeviceType.MobileDevice or DeviceType.ChargingSensor => "sensor",
                DeviceType.Unknown => "switch",

                
                _ => "switch" // Default fallback
            };
        }

        /// <summary>
        /// Parses DeviceGroup string to enum, with error handling.
        /// </summary>
        public static DeviceGroup ParseDeviceGroup(string? groupString)
        {
            if (string.IsNullOrEmpty(groupString))
                return DeviceGroup.None;

            if (Enum.TryParse<DeviceGroup>(groupString, out var parsedGroup))
                return parsedGroup;

            return DeviceGroup.None;
        }

        /// <summary>
        /// Saves device information to JSON file.
        /// Updates existing DeviceInfo entries and creates new ones as needed.
        /// Thread-safe for concurrent access.
        /// </summary>
        /// <param name="devices">Current list of all devices</param>
        /// <param name="devicesInfo">Current list of DeviceInfo (will be modified in place)</param>
        /// <returns>True if save was successful</returns>
        public static async Task<bool> SaveDeviceInfo(List<DeviceItem> devices, List<DeviceInfo> devicesInfo)
        {
            // ? NEW: Input validation
            if (devices is null)
            {
                return false;
            }

            if (devicesInfo is null)
            {
                return false;
            }

            await _fileLock.WaitAsync();
            try
            {
                // ? FIX: Load ALL saved devices first, then merge
                // This prevents losing devices from other SSIDs when saving
                // ? FIX: Use internal version to avoid deadlock (we already hold the lock)
                var allSavedDevices = await LoadDeviceInfoInternalAsync();
                
                // Build set of current identifiers
                var currentIdentifiers = new HashSet<string>();
                foreach (var d in devices)
                {
                    if (!string.IsNullOrEmpty(d.Identifier))
                        currentIdentifiers.Add(d.Identifier);
                }
                
                // ? FIX: Only remove devices that are in devicesInfo (current SSID's devices)
                // Keep devices from other SSIDs in allSavedDevices
                var devicesInfoIdentifiers = new HashSet<string>(devicesInfo.Select(d => d.Identifier));
                
                // Update or create DeviceInfo for each current device
                foreach (var item in devices)
                {
                    var infoItem = devicesInfo.Find(x => x.Identifier == item.Identifier);
                    if (infoItem is not null)
                    {
                        // Update existing info with all device data
                        UpdateDeviceInfo(infoItem, item);
                    }
                    else
                    {
                        // Create new info with full device data
                        var newInfo = CreateDeviceInfo(item);
                        devicesInfo.Add(newInfo);
                    }
                }
                
                // ? FIX: Merge with devices from OTHER SSIDs
                // Start with devices that are NOT in current devicesInfo (other SSIDs)
                var mergedDevices = allSavedDevices
                    .Where(d => !devicesInfoIdentifiers.Contains(d.Identifier))
                    .ToList();
                
                // Add the updated current devices
                mergedDevices.AddRange(devicesInfo);
                
                // Remove any devices that were explicitly deleted (in devicesInfo but not in current devices)
                mergedDevices.RemoveAll(d => 
                    devicesInfoIdentifiers.Contains(d.Identifier) && 
                    !currentIdentifiers.Contains(d.Identifier));

                if (mergedDevices.Count == 0)
                {
                    
                    string filePath = GetFilePath();
                    await File.WriteAllTextAsync(filePath, "[]");
                    return true;
                }

                // Serialize and save to file
                string filePath2 = GetFilePath();
                string json = JsonSerializer.Serialize(mergedDevices, _jsonOptions);
                await File.WriteAllTextAsync(filePath2, json);

                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                _fileLock.Release();
            }
        }

        /// <summary>
        /// Sets the location of devices directly in the persistence file (also for devices not loaded into memory).
        /// </summary>
        public static void SetDeviceLocations(IReadOnlyDictionary<string, string> locationByIdentifier)
        {
            if (locationByIdentifier.Count == 0 || !_fileLock.Wait(5000))
                return;
            try
            {
                string filePath = GetFilePath();
                if (!File.Exists(filePath))
                    return;

                var allDevices = JsonSerializer.Deserialize<List<DeviceInfo>>(File.ReadAllText(filePath), _jsonOptions);
                if (allDevices is null || allDevices.Count == 0)
                    return;

                foreach (var info in allDevices)
                {
                    if (locationByIdentifier.TryGetValue(info.Identifier, out var locationId))
                        info.LocationId = locationId;
                }

                File.WriteAllText(filePath, JsonSerializer.Serialize(allDevices, _jsonOptions));
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                _fileLock.Release();
            }
        }

        /// <summary>
        /// Removes a device directly from persistence file.
        /// Used for devices that are not loaded into memory (e.g., from other SSIDs).
        /// </summary>
        public static bool RemoveDeviceFromPersistence(string deviceId)
        {
            if (!_fileLock.Wait(5000))
                return false;
            try
            {
                string filePath = GetFilePath();
                if (!File.Exists(filePath))
                {
                    return false;
                }
                
                string json = File.ReadAllText(filePath);
                var allDevices = JsonSerializer.Deserialize<List<DeviceInfo>>(json, _jsonOptions);
                
                if (allDevices is null || allDevices.Count == 0)
                {
                    return false;
                }
                
                // Find and remove the device
                var deviceToRemove = allDevices.FirstOrDefault(d => d.Identifier == deviceId);
                if (deviceToRemove is null)
                {
                    return false;
                }
                
                allDevices.Remove(deviceToRemove);

                // Save back to file
                string updatedJson = JsonSerializer.Serialize(allDevices, _jsonOptions);
                File.WriteAllText(filePath, updatedJson);

                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                _fileLock.Release();
            }
        }


        /// <summary>
        /// Sets the hidden state of a device directly in the persistence file.
        /// Used for devices from other SSIDs that are not loaded into memory.
        /// </summary>
        public static void SetDeviceHiddenInPersistence(string deviceId, bool hidden)
        {
            if (!_fileLock.Wait(5000))
                return;
            try
            {
                string filePath = GetFilePath();
                if (!File.Exists(filePath))
                {
                    return;
                }
                
                string json = File.ReadAllText(filePath);
                var allDevices = JsonSerializer.Deserialize<List<DeviceInfo>>(json, _jsonOptions);
                
                if (allDevices is null || allDevices.Count == 0)
                {
                    return;
                }
                
                // Find and update the device
                var device = allDevices.FirstOrDefault(d => d.Identifier == deviceId);
                if (device is null)
                {
                    return;
                }
                
                device.Hide = hidden;
                
                // Save back to file
                string updatedJson = JsonSerializer.Serialize(allDevices, _jsonOptions);
                File.WriteAllText(filePath, updatedJson);
                
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            finally
            {
                _fileLock.Release();
            }
        }

        /// <summary>
        /// Creates a detached DeviceItem from saved DeviceInfo (e.g. for editing devices of other locations).
        /// </summary>
        public static DeviceItem CreateDetachedDevice(DeviceInfo info) => CreateDeviceFromInfo(info);

        /// <summary>
        /// Writes the data of a device directly into the persistence file.
        /// Used for devices that are not loaded into memory (e.g., from other locations).
        /// </summary>
        public static async Task<bool> UpdateDeviceInPersistenceAsync(DeviceItem device)
        {
            await _fileLock.WaitAsync();
            try
            {
                var allDevices = await LoadDeviceInfoInternalAsync();
                var info = allDevices.FirstOrDefault(d => d.Identifier == device.Identifier);
                if (info is null)
                    return false;

                UpdateDeviceInfo(info, device);
                await File.WriteAllTextAsync(GetFilePath(), JsonSerializer.Serialize(allDevices, _jsonOptions));
                return true;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); return false; }
            finally
            {
                _fileLock.Release();
            }
        }

        /// <summary>
        /// Updates an existing DeviceInfo with current DeviceItem data.
        /// </summary>
        private static void UpdateDeviceInfo(DeviceInfo info, DeviceItem device)
        {
            info.SourceType = device.SourceType;
            info.SortPosition = device.SortPosition;
            info.Favorite = device.Favorite;
            info.FavoriteSortPosition = device.FavoriteSortPosition;
            info.RoomSortPosition = device.RoomSortPosition;
            info.RoomFavoriteSortPosition = device.RoomFavoriteSortPosition;
            info.Calls = device.Calls;
            info.Hide = device.Hide;
            info.NetworkAddress = device.NetworkAddress;
            info.NetworkName = device.NetworkName;
            info.Label = device.Label;
            info.IsNameCustomized = device.IsNameCustomized; // ? NEW
            info.SegmentCount = device.SegmentCount;
            info.Presets = device.Presets;

            info.PresetsLastUpdate = device.PresetsLastUpdate;

            // ? UNIFIED: Save new Type property
            info.Type = device.Type;
            
            // Shelly-specific properties
            info.SourceMetadata = new Dictionary<string, string>(device.SourceMetadata);
            info.ShellyOutputChannel = device.ShellyOutputChannel;

            // ? NEW: Save Philips Hue specific properties
            info.MatterMac = device.MatterMac;
            info.MatterPort = device.MatterPort;
            info.MatterColorCapabilities = device.MatterColorCapabilities;
            info.MatterLinkedEndpoints = device.MatterLinkedEndpoints;
            info.SourceId = device.SourceId;
            info.SourceConnectionId = device.SourceConnectionId;

            // User-configurable settings (Category + Group)
            info.DeviceCategory = device.Category;
            info.DisplayCategory = device.DisplayCategory; // ? NEW: Save user's tab preference
            info.DeviceGroup = device.Group.ToString();
            info.CustomGroupName = device.CustomGroupName; // ? NEW: Save custom group name
            
            // ? NEW
            info.SensorValue = device.SensorValue;
            info.SensorRawValue = device.SensorRawValue;
            info.SensorUnit = device.SensorUnit;
            info.LastTriggered = device.LastTriggered;
            info.LastMainValue = device.LastMainValue ?? device.RestoredMainValue;
            info.MainValueChanged = device.MainValueChanged;

            // ? FIX: Save WifiSSID only if valid
            // Preserve existing valid SSID if new one is invalid
            string? newSSID = device.WifiSSID;
            if (!string.IsNullOrEmpty(newSSID) && newSSID != "<unknown ssid>")
            {
                info.WifiSSID = newSSID;
            }
            // else: keep existing info.WifiSSID

            if (!string.IsNullOrEmpty(device.LocationId))
                info.LocationId = device.LocationId;
            
            // ? NEW: Save sensor configuration
            info.Sensors = device.Sensors;
            info.Functions = device.Functions;
            info.MainFunctionKey = device.MainFunctionKey;
            info.SecondaryFunctionKey = device.SecondaryFunctionKey;

            info.IgnoreConnectionStatus = device.IgnoreConnectionStatus;
            info.HideBrightnessSlider = device.HideBrightnessSlider;
            info.Usage = device.Usage;
            info.CustomIcon = device.CustomIcon;
            info.LastTargetTemperature = device.LastTargetTemperature;
            info.ExcludeFromStatusTile = device.ExcludeFromStatusTile;
            info.IncludeInSelection = device.IncludeInSelection;
            info.IncludeInAllPower = device.IncludeInAllPower;
            info.IncludeInAllCover = device.IncludeInAllCover;
            info.IncludeInAllTemperature = device.IncludeInAllTemperature;
            info.InvertGroupSwitching = device.InvertGroupSwitching;
            info.ConfirmSwitching = device.ConfirmSwitching;
            info.IsSolarProducer = device.IsSolarProducer;
            info.SolarPeakPower = device.SolarPeakPower;
        }

        /// <summary>
        /// Creates a new DeviceInfo from a DeviceItem.
        /// ? PUBLIC: Also used by AddDeviceItem to immediately store new devices in _devicesInfo
        /// </summary>
        public static DeviceInfo CreateDeviceInfoFromDevice(DeviceItem device)
        {
            // ? FIX: Validate SSID before saving
            string? validSSID = device.WifiSSID;
            if (string.IsNullOrEmpty(validSSID) || validSSID == "<unknown ssid>")
            {
                validSSID = null;
            }
            
            var newInfo = new DeviceInfo(
                device.Identifier,
                device.SortPosition,
                device.Favorite,
                device.FavoriteSortPosition,
                device.Calls,
                device.Hide,
                device.NetworkAddress,
                device.NetworkName,
                device.Label,
                device.Presets,
                device.PresetsLastUpdate,
                validSSID
            );

            // Set additional properties
            newInfo.RoomSortPosition = device.RoomSortPosition;
            newInfo.RoomFavoriteSortPosition = device.RoomFavoriteSortPosition;
            newInfo.SourceType = device.SourceType;
            newInfo.IsNameCustomized = device.IsNameCustomized;
            newInfo.SegmentCount = device.SegmentCount;
            newInfo.Type = device.Type;
            newInfo.SourceMetadata = new Dictionary<string, string>(device.SourceMetadata);
            newInfo.ShellyOutputChannel = device.ShellyOutputChannel;

            // ? NEW: Save Philips Hue specific properties
            newInfo.MatterMac = device.MatterMac;
            newInfo.MatterPort = device.MatterPort;
            newInfo.MatterColorCapabilities = device.MatterColorCapabilities;
            newInfo.MatterLinkedEndpoints = device.MatterLinkedEndpoints;
            newInfo.SourceId = device.SourceId;
            newInfo.SourceConnectionId = device.SourceConnectionId;

            newInfo.DeviceCategory = device.Category;
            newInfo.DisplayCategory = device.DisplayCategory;
            newInfo.DeviceGroup = device.Group.ToString();
            newInfo.CustomGroupName = device.CustomGroupName;
            newInfo.SensorValue = device.SensorValue;
            newInfo.SensorRawValue = device.SensorRawValue;
            newInfo.SensorUnit = device.SensorUnit;
            newInfo.LastTriggered = device.LastTriggered;
            newInfo.LastMainValue = device.LastMainValue ?? device.RestoredMainValue;
            newInfo.MainValueChanged = device.MainValueChanged;
            newInfo.Sensors = device.Sensors;
            newInfo.Functions = device.Functions;
            newInfo.MainFunctionKey = device.MainFunctionKey;
            newInfo.SecondaryFunctionKey = device.SecondaryFunctionKey;
            newInfo.IgnoreConnectionStatus = device.IgnoreConnectionStatus;
            newInfo.HideBrightnessSlider = device.HideBrightnessSlider;
            newInfo.Usage = device.Usage;
            newInfo.CustomIcon = device.CustomIcon;
            newInfo.LastTargetTemperature = device.LastTargetTemperature;
            newInfo.ExcludeFromStatusTile = device.ExcludeFromStatusTile;
            newInfo.IncludeInSelection = device.IncludeInSelection;
            newInfo.IncludeInAllPower = device.IncludeInAllPower;
            newInfo.IncludeInAllCover = device.IncludeInAllCover;
            newInfo.IncludeInAllTemperature = device.IncludeInAllTemperature;
            newInfo.InvertGroupSwitching = device.InvertGroupSwitching;
            newInfo.ConfirmSwitching = device.ConfirmSwitching;
            newInfo.IsSolarProducer = device.IsSolarProducer;
            newInfo.SolarPeakPower = device.SolarPeakPower;
            newInfo.LocationId = device.LocationId;

            return newInfo;
        }
        
        /// <summary>
        /// Creates a new DeviceInfo from a DeviceItem (internal wrapper).
        /// </summary>
        private static DeviceInfo CreateDeviceInfo(DeviceItem device) => CreateDeviceInfoFromDevice(device);

        /// <summary>
        /// Gets a single DeviceInfo by identifier from the provided list.
        /// ?? Use this method instead of reading from file for better performance!
        /// </summary>
        /// <param name="identifier">Device identifier (MAC address)</param>
        /// <param name="devicesInfo">Pre-loaded DeviceInfo list</param>
        /// <returns>DeviceInfo if found, null otherwise</returns>
        public static DeviceInfo? GetDeviceInfo(string identifier, List<DeviceInfo> devicesInfo)
        {
            if (devicesInfo is null || string.IsNullOrEmpty(identifier))
                return null;

            return devicesInfo.Find(x => x.Identifier == identifier);
        }

        /// <summary>
        /// Gets the full file path for the devices JSON file.
        /// </summary>
        private static string GetFilePath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), DataFileName);
        }

        /// <summary>
        /// Deletes the devices JSON file (for testing/reset purposes).
        /// Thread-safe.
        /// </summary>
        public static async Task<bool> DeleteDeviceDataAsync()
        {
            await _fileLock.WaitAsync();
            try
            {
                string filePath = GetFilePath();
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                    return true;
                }
                return false;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                _fileLock.Release();
            }
        }

        /// <summary>
        /// Synchronous version for backward compatibility.
        /// Fully synchronous to avoid the ThreadPool double-thread cost of
        /// Task.Run(...).GetAwaiter().GetResult() (see LoadDeviceInfo).
        /// </summary>
        public static bool DeleteDeviceData()
        {
            if (!_fileLock.Wait(5000))
                return false;
            try
            {
                string filePath = GetFilePath();
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                    return true;
                }
                return false;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                _fileLock.Release();
            }
        }
    }
}
