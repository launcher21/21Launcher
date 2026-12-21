using Launcher21.Models;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Factory for creating DeviceItem instances from various sources.
    /// Centralizes device creation logic for consistency and maintainability.
    /// </summary>
    internal static class DeviceItemFactory
    {
        /// <summary>
        /// Creates a DeviceItem from a discovered device, optionally merging with saved info.
        /// </summary>
        public static DeviceItem CreateFromDiscoveredDevice(
            DiscoveredDevice discovered,
            DeviceInfo? savedInfo,
            DeviceType deviceType,
            string category,
            int defaultSortPosition)
        {
            // Determine device name (prefer saved customized name)
            string deviceName = discovered.DeviceName;
            if (savedInfo?.IsNameCustomized == true && !string.IsNullOrEmpty(savedInfo.Label))
            {
                deviceName = savedInfo.Label;
            }

            // Determine group from saved info
            DeviceGroup group = DeviceGroup.None;
            if (!string.IsNullOrEmpty(savedInfo?.DeviceGroup) && 
                Enum.TryParse<DeviceGroup>(savedInfo.DeviceGroup, out var parsedGroup))
            {
                group = parsedGroup;
            }

            // Override category from saved info if available
            if (!string.IsNullOrEmpty(savedInfo?.DeviceCategory))
            {
                category = savedInfo.DeviceCategory;
            }

            var device = new DeviceItem(
                identifier: discovered.MACAddress,
                networkName: discovered.NetworkName,
                networkAddress: discovered.NetworkAddress,
                macAddress: discovered.MACAddress,
                label: deviceName,
                category: category,
                sortPosition: savedInfo?.SortPosition ?? defaultSortPosition,
                favorite: savedInfo?.Favorite ?? false,
                favoriteSortPosition: savedInfo?.FavoriteSortPosition ?? defaultSortPosition,
                favoriteButtonShow: true,
                calls: savedInfo?.Calls ?? 0,
                hide: savedInfo?.Hide ?? false,
                isSelected: true,
                on: false,
                lightColor: Android.Graphics.Color.Transparent,
                lightBrightness: 128,
                wifiSSID: discovered.WifiSSID);

            // Set additional properties
            device.IsNameCustomized = savedInfo?.IsNameCustomized ?? false;
            device.SegmentCount = savedInfo?.SegmentCount ?? 0;
            device.SourceType = discovered.SourceType;
            device.Type = deviceType;
            device.ShellyModelType = discovered.DeviceType;
            device.ShellyGen = discovered.ShellyGeneration;
            device.ShellyNumOutputs = discovered.ShellyNumOutputs;
            device.Group = group;
            device.CustomGroupName = savedInfo?.CustomGroupName; // ? FIX: Restore custom group name
            device.IsOnline = true;
            device.ConnectedViaDeviceId = discovered.ConnectedViaDeviceId;

            return device;
        }

        /// <summary>
        /// Creates a DeviceItem from a WLED discovery response.
        /// </summary>
        public static DeviceItem CreateFromWLED(
            Kevsoft.WLED.WLedRootResponse wledData,
            DiscoveredDevice discovered,
            DeviceInfo? savedInfo,
            int defaultSortPosition)
        {
            var deviceType = (int)wledData.Information.Leds.LightCapabilities switch
            {
                0 or 2 => DeviceType.LightWhite,
                1 => DeviceType.LightRGB,
                3 => DeviceType.LightRGBW,
                _ => DeviceType.Light
            };

            string category = savedInfo?.DeviceCategory ?? DeviceCategoryNames.Light;
            DeviceGroup group = DeviceGroup.None;
            if (!string.IsNullOrEmpty(savedInfo?.DeviceGroup) && 
                Enum.TryParse<DeviceGroup>(savedInfo.DeviceGroup, out var parsedGroup))
            {
                group = parsedGroup;
            }

            // Extract color information – SegmentColors uses Kevsoft.WLED.Color structs (R,G,B,W)
            var mycolor     = wledData.State.Segments[wledData.State.MainSegment].Colors;
            var wledPrimary = mycolor.Primary;
            var currentColor = new Android.Graphics.Color(wledPrimary.R, wledPrimary.G, wledPrimary.B);
            int currentWhiteIntensity = deviceType == DeviceType.LightRGBW ? (wledPrimary.W ?? 0) : 0;

            var device = new DeviceItem(
                identifier: wledData.Information.MacAddress,
                networkName: discovered.NetworkName,
                networkAddress: discovered.NetworkAddress,
                macAddress: wledData.Information.MacAddress,
                label: wledData.Information.Name,
                category: category,
                sortPosition: savedInfo?.SortPosition ?? defaultSortPosition,
                favorite: savedInfo?.Favorite ?? false,
                favoriteSortPosition: savedInfo?.FavoriteSortPosition ?? defaultSortPosition,
                favoriteButtonShow: true,
                calls: savedInfo?.Calls ?? 0,
                hide: savedInfo?.Hide ?? false,
                isSelected: true,
                on: wledData.State.On,
                lightColor: currentColor,
                lightBrightness: wledData.State.Brightness,
                lightWhiteIntensity: currentWhiteIntensity,
                wifiSSID: discovered.WifiSSID);

            device.SourceType = DeviceSourceType.WLED;
            device.Type = deviceType;
            device.Group = group;
            device.CustomGroupName = savedInfo?.CustomGroupName; // ? FIX: Restore custom group name
            device.IsOnline = true;

            // Set secondary color if available
            var wledSecondary = mycolor.Secondary;
            if (wledSecondary.HasValue)
            {
                device.LightSecondaryColor = new Android.Graphics.Color(wledSecondary.Value.R, wledSecondary.Value.G, wledSecondary.Value.B);
                device.LightSecondaryWhiteIntensity = deviceType == DeviceType.LightRGBW ? (wledSecondary.Value.W ?? 0) : 0;
            }

            device.LightEffect = wledData.State.Segments[wledData.State.MainSegment].EffectId;

            return device;
        }


        /// <summary>
        /// Creates a DeviceItem from saved DeviceInfo for offline display.
        /// </summary>
        public static DeviceItem CreateOfflineFromInfo(DeviceInfo info)
        {
            // Determine category
            string category = !string.IsNullOrEmpty(info.DeviceCategory)
                ? info.DeviceCategory
                : DevicesPersistence.MapDeviceTypeToCategory(info.Type);

            // Parse group
            DeviceGroup group = DeviceGroup.None;
            if (!string.IsNullOrEmpty(info.DeviceGroup) && 
                Enum.TryParse<DeviceGroup>(info.DeviceGroup, out var parsedGroup))
            {
                group = parsedGroup;
            }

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
                on: false,
                lightColor: Android.Graphics.Color.Transparent,
                lightBrightness: 128,
                wifiSSID: info.WifiSSID);

            // Set device properties
            device.SourceType = info.SourceType;
            device.Type = info.Type;
            device.IsOnline = DeviceCategoryNames.IsBatteryPoweredCategory(category); // Sensors/Climate shown as online (sleeping)
            device.Presets = info.Presets ?? [];
            device.PresetsLastUpdate = info.PresetsLastUpdate;
            device.SourceMetadata = new Dictionary<string, string>(info.SourceMetadata ?? []);
            device.Group = group;
            device.CustomGroupName = info.CustomGroupName; // Restore custom group name
            device.RestoreSensorValue(info.SensorValue, info.SensorRawValue, info.SensorUnit);
            device.IsNameCustomized = info.IsNameCustomized;
            device.SegmentCount = info.SegmentCount;

            // Restore DisplayCategory if set
            if (!string.IsNullOrEmpty(info.DisplayCategory))
            {
                device.DisplayCategory = info.DisplayCategory;
            }

            return device;
        }


        /// <summary>
        /// Creates a Bluetooth sensor DeviceItem from a discovered device.
        /// </summary>
        public static DeviceItem CreateBluetoothSensor(
            DiscoveredDevice discovered,
            DeviceInfo? savedInfo,
            DeviceType deviceType,
            int defaultSortPosition)
        {
            string category = !string.IsNullOrEmpty(savedInfo?.DeviceCategory)
                ? savedInfo.DeviceCategory
                : DevicesPersistence.MapDeviceTypeToCategory(deviceType);

            var device = CreateFromDiscoveredDevice(discovered, savedInfo, deviceType, category, defaultSortPosition);

            // Override specific BT sensor properties
            device.SourceType = DeviceSourceType.ShellyBluetooth;
            device.ShellyGen = 0;  // BT sensors don't have generation
            device.ShellyNumOutputs = 0;

            return device;
        }
    }
}
