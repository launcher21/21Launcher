using Launcher21.Models;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Represents a single device state within a switch preset.
    /// Stores the target state to apply when the preset is activated.
    /// </summary>
    public sealed class SwitchPresetDeviceState
    {
        /// <summary>
        /// The device ID (MAC address or unique identifier)
        /// </summary>
        public string DeviceId { get; set; } = string.Empty;
        
        /// <summary>
        /// Whether the device should be included in this preset
        /// </summary>
        public bool IsIncluded { get; set; } = true;
        
        /// <summary>
        /// Target power state (on/off)
        /// </summary>
        public bool PowerOn { get; set; }
        
        /// <summary>
        /// Target brightness (0-255, null if not applicable)
        /// </summary>
        public byte? Brightness { get; set; }
        
        /// <summary>
        /// Target temperature for TRVs (°C, null if not applicable)
        /// </summary>
        public float? TargetTemperature { get; set; }
        
        /// <summary>
        /// Target color as ARGB integer (null if not applicable)
        /// </summary>
        public int? ColorArgb { get; set; }
        
        /// <summary>
        /// Gets the color as Android.Graphics.Color (null if not set)
        /// </summary>
        [JsonIgnore]
        public Android.Graphics.Color? Color => ColorArgb.HasValue 
            ? new Android.Graphics.Color(ColorArgb.Value) 
            : null;
        
        /// <summary>
        /// Sets the color from Android.Graphics.Color
        /// </summary>
        public void SetColor(Android.Graphics.Color color)
        {
            ColorArgb = color.ToArgb();
        }
    }
    
    /// <summary>
    /// Represents a user-defined switch preset containing multiple device states.
    /// </summary>
    public sealed class SwitchPreset
    {
        /// <summary>
        /// Preset slot number (1, 2, or 3)
        /// </summary>
        public int SlotNumber { get; set; }
        
        /// <summary>
        /// User-defined name for this preset
        /// </summary>
        public string Name { get; set; } = string.Empty;
        
        /// <summary>
        /// List of device states to apply when this preset is activated
        /// </summary>
        public List<SwitchPresetDeviceState> DeviceStates { get; set; } = [];
        
        /// <summary>
        /// Checks if this preset has been configured
        /// </summary>
        [JsonIgnore]
        public bool IsDefined => !string.IsNullOrEmpty(Name) && DeviceStates.Count > 0;
    }
    
    /// <summary>
    /// Container for all switch presets associated with a specific context.
    /// Stored per WLAN SSID and DevicesList instance.
    /// </summary>
    public sealed class SwitchPresetContainer
    {
        /// <summary>
        /// Total number of available preset slots.
        /// </summary>
        public const int MaxPresets = 9;
        /// <summary>
        /// The WiFi SSID this preset container is associated with
        /// </summary>
        public string WifiSSID { get; set; } = string.Empty;
        
        /// <summary>
        /// The DevicesView type (Lights, Switches, Sensors, Climate)
        /// </summary>
        public DevicesView ViewType { get; set; } = DevicesView.Switches;
        
        /// <summary>
        /// The module ID (for page-specific presets)
        /// </summary>
        public string ModuleId { get; set; } = string.Empty;
        
        /// <summary>
        /// Optional group filter for group-specific presets
        /// </summary>
        public DeviceGroup GroupFilter { get; set; } = DeviceGroup.None;
        
        /// <summary>
        /// The nine preset slots
        /// </summary>
        public SwitchPreset[] Presets { get; set; } = Enumerable.Range(1, MaxPresets)
            .Select(i => new SwitchPreset { SlotNumber = i })
            .ToArray();

        /// <summary>
        /// Gets a preset by slot number (1-9)
        /// </summary>
        public SwitchPreset? GetPreset(int slotNumber)
        {
            if (slotNumber < 1 || slotNumber > MaxPresets) return null;
            return Presets[slotNumber - 1];
        }

        /// <summary>
        /// Sets a preset at the specified slot (1-9)
        /// </summary>
        public void SetPreset(int slotNumber, SwitchPreset preset)
        {
            if (slotNumber < 1 || slotNumber > MaxPresets) return;
            preset.SlotNumber = slotNumber;
            Presets[slotNumber - 1] = preset;
        }
        
        /// <summary>
        /// Generates a unique storage key for this container.
        /// Keyed only by SSID so presets are shared across all views, groups and modules.
        /// </summary>
        public string GetStorageKey()
        {
            return $"SwitchPresets_{DeviceLocations.ActiveLocationId}";
        }
    }
    
    /// <summary>
    /// Static helper class for loading and saving switch presets.
    /// </summary>
    public static class SwitchPresetStorage
    {
        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = false
        };

        // Shared in-memory cache so all DevicesList fragments see the same container instance.
        private static readonly Dictionary<string, SwitchPresetContainer> _cache = [];

        /// <summary>
        /// Returns the shared container for the given key, or null if not yet loaded.
        /// </summary>
        private static SwitchPresetContainer? GetCached(string key)
        {
            _cache.TryGetValue(key, out var cached);
            return cached;
        }

        /// <summary>
        /// Stores the container in the shared cache.
        /// </summary>
        private static void SetCached(string key, SwitchPresetContainer container)
        {
            _cache[key] = container;
        }
        
        /// <summary>
        /// Loads a preset container from storage.
        /// Returns the shared in-memory instance so all fragments see the same object.
        /// </summary>
        public static SwitchPresetContainer? Load(string wifiSSID, DevicesView viewType, string moduleId, DeviceGroup groupFilter = DeviceGroup.None)
        {
            try
            {
                var temp = new SwitchPresetContainer
                {
                    WifiSSID = wifiSSID,
                    ViewType = viewType,
                    ModuleId = moduleId,
                    GroupFilter = groupFilter
                };

                string key = temp.GetStorageKey();

                // Return cached instance if available - all fragments share one object.
                var cached = GetCached(key);
                if (cached != null) return cached;

                string? json = Microsoft.Maui.Storage.Preferences.Get(key, string.Empty);

                SwitchPresetContainer result;

                if (!string.IsNullOrEmpty(json))
                {
                    var loaded = JsonSerializer.Deserialize<SwitchPresetContainer>(json, _jsonOptions);
                    if (loaded != null)
                    {
                        // Always align WifiSSID with the key used to load,
                        // so Save() writes back to the same key.
                        loaded.WifiSSID = wifiSSID;

                        // Migrate: expand if stored container has fewer than MaxPresets slots
                        if (loaded.Presets.Length < SwitchPresetContainer.MaxPresets)
                        {
                            var expanded = Enumerable.Range(1, SwitchPresetContainer.MaxPresets)
                                .Select(i => new SwitchPreset { SlotNumber = i })
                                .ToArray();
                            for (int i = 0; i < loaded.Presets.Length; i++)
                                expanded[i] = loaded.Presets[i];
                            loaded.Presets = expanded;
                        }
                        result = loaded;
                    }
                    else
                    {
                        result = temp;
                    }
                }
                else
                {
                    result = temp;
                }

                SetCached(key, result);
                return result;
            }
            catch (Exception)
            {
                return new SwitchPresetContainer
                {
                    WifiSSID = wifiSSID,
                    ViewType = viewType,
                    ModuleId = moduleId,
                    GroupFilter = groupFilter
                };
            }
        }

        /// <summary>
        /// Saves a preset container to storage and refreshes the shared cache.
        /// </summary>
        public static bool Save(SwitchPresetContainer container)
        {
            try
            {
                string key = container.GetStorageKey();
                string json = JsonSerializer.Serialize(container, _jsonOptions);
                Microsoft.Maui.Storage.Preferences.Set(key, json);
                SetCached(key, container);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
        
        /// <summary>
        /// Deletes a specific preset slot.
        /// </summary>
        public static bool DeletePreset(SwitchPresetContainer container, int slotNumber)
        {
            try
            {
                var preset = container.GetPreset(slotNumber);
                if (preset != null)
                {
                    preset.Name = string.Empty;
                    preset.DeviceStates.Clear();
                    return Save(container);
                }
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }
        
        /// <summary>
        /// Clears the in-memory cache (call on WLAN/SSID change so the new SSID's presets are loaded fresh).
        /// </summary>
        public static void ClearCache()
        {
            _cache.Clear();
        }

        /// <summary>
        /// Cleans up device states that reference non-existent devices.
        /// </summary>
        public static void CleanupOrphanedDevices(SwitchPresetContainer container, IEnumerable<string> validDeviceIds)
        {
            var validIds = new HashSet<string>(validDeviceIds);
            
            foreach (var preset in container.Presets)
            {
                int removed = preset.DeviceStates.RemoveAll(ds => !validIds.Contains(ds.DeviceId));
                if (removed > 0)
                {
                }
            }
        }
    }
}
