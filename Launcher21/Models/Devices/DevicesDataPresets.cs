using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.OS;
using Kevsoft.WLED;
using Launcher21.Helpers;
using Launcher21.Models;
using System.Text.Json;
using Timer = System.Timers.Timer;
using Microsoft.Maui.Networking;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        public static async Task<List<DevicePreset>> GetDevicePresets(string deviceID, bool forceRefresh = false)
        {
            var device = _devices.Find(x => x.ID == deviceID);
            if (device is null)
            {
                return [];
            }

            if (LoadSourcePresets(device, forceRefresh) is { } sourcePresets)
                return await sourcePresets;

            if (!forceRefresh && device.Presets.Count > 0 && (DateTime.Now - device.PresetsLastUpdate).TotalHours < 24)
            {
                return device.Presets;
            }

            int maxRetries = 1;
            int currentTry = 0;

            while (currentTry <= maxRetries)
            {
                try
                {
                    currentTry++;

                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

                    var url = $"{device.NetworkAddress}presets.json";

                    var response = await _sharedHttpClient.GetStringAsync(url, cts.Token);

                    var presetsJson = JsonDocument.Parse(response);
                    var presets = new List<DevicePreset>();

                    foreach (var property in presetsJson.RootElement.EnumerateObject())
                    {
                        if (int.TryParse(property.Name, out int presetId) && presetId > 0)
                        {
                            string presetName;
                            bool quickLoad = false;

                            if (property.Value.ValueKind == JsonValueKind.String)
                            {
                                presetName = property.Value.GetString() ?? $"Preset {presetId}";
                            }
                            else if (property.Value.ValueKind == JsonValueKind.Object)
                            {
                                if (property.Value.TryGetProperty("n", out var nameProperty))
                                {
                                    presetName = nameProperty.GetString() ?? $"Preset {presetId}";
                                }
                                else
                                {
                                    presetName = $"Preset {presetId}";
                                }

                                if (property.Value.TryGetProperty("ql", out var qlValue))
                                {
                                    quickLoad = qlValue.ValueKind switch
                                    {
                                        JsonValueKind.True => true,
                                        JsonValueKind.False => false,
                                        JsonValueKind.String => qlValue.GetString() == "1" || qlValue.GetString()?.ToLower() == "true",
                                        JsonValueKind.Number => qlValue.GetInt32() != 0,
                                        _ => false
                                    };
                                }
                            }
                            else
                            {
                                continue;
                            }

                            presets.Add(new DevicePreset(presetId, presetName, quickLoad));
                        }
                    }

                    var sortedPresets = presets.OrderBy(p => p.Id).ToList();

                    lock (_lockObject)
                    {
                        device.Presets = sortedPresets;
                        device.PresetsLastUpdate = DateTime.Now;
                        _saveRequired = true;
                    }
                    CheckToSave();

                    return sortedPresets;
                }
                catch (Exception)
                {

                    if (currentTry <= maxRetries)
                    {
                        await Task.Delay(500);
                    }
                }
            }


            return device.Presets;
        }

        /// <summary>
        /// Fetches Philips Hue scenes from the bridge and returns them as DevicePreset objects.
        /// Scene string IDs (e.g. "ABcdEF") are stored in DevicePreset.SceneId.
        /// </summary>
        private static async Task<List<DevicePreset>> GetHueScenesAsPresets(DeviceItem device, bool forceRefresh)
        {
            if (!forceRefresh && device.Presets.Count > 0 && device.Presets.Any(p => p.MemberIds.Count > 0) && (DateTime.Now - device.PresetsLastUpdate).TotalHours < 24)
            {
                return device.Presets;
            }

            if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey))
            {
                return device.Presets;
            }

            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var data = await DevicesDataPhilipsHue.GetData(device.NetworkAddress, device.HueApiKey, "resource/scene", cts.Token);
                if (data is null) return device.Presets;

                var presets = new List<DevicePreset>();
                int idx = 1;

                foreach (var scene in data.Value.EnumerateArray())
                {
                    string sceneId = scene.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                    if (string.IsNullOrEmpty(sceneId)) continue;

                    string name = scene.TryGetProperty("metadata", out var meta) && meta.TryGetProperty("name", out var n)
                        ? n.GetString() ?? sceneId
                        : sceneId;

                    string? groupId = scene.TryGetProperty("group", out var g) && g.TryGetProperty("rid", out var gRid)
                        ? gRid.GetString()
                        : null;

                    bool isDynamic = DevicesDataPhilipsHue.IsDynamicScene(scene);

                    presets.Add(new DevicePreset(idx++, name) { SceneId = sceneId, GroupId = groupId, IsDynamic = isDynamic, MemberIds = DevicesDataPhilipsHue.GetSceneLightIds(scene) });
                }

                var sorted = presets.OrderBy(p => p.Name).ToList();

                lock (_lockObject)
                {
                    device.Presets = sorted;
                    device.PresetsLastUpdate = DateTime.Now;
                    _saveRequired = true;
                }
                CheckToSave();

                return sorted;
            }
            catch (Exception)
            {
                return device.Presets;
            }
        }

        /// <summary>
        /// Fetches group/room names from a Hue bridge and caches them.
        /// Returns a mapping from GroupId to room name.
        /// </summary>
        public static async Task<Dictionary<string, string>> GetHueGroupNamesAsync(DeviceItem device)
        {
            if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey))
                return new Dictionary<string, string>();

            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var groupNames = new Dictionary<string, string>();

                foreach (var resource in new[] { "resource/room", "resource/zone" })
                {
                    var data = await DevicesDataPhilipsHue.GetData(device.NetworkAddress, device.HueApiKey, resource, cts.Token);
                    if (data is null) continue;

                    foreach (var group in data.Value.EnumerateArray())
                    {
                        string? groupId = group.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        string? name = group.TryGetProperty("metadata", out var meta) && meta.TryGetProperty("name", out var nameElement)
                            ? nameElement.GetString()
                            : null;
                        if (!string.IsNullOrEmpty(groupId) && !string.IsNullOrEmpty(name))
                            groupNames[groupId] = name;
                    }
                }

                return groupNames;
            }
            catch (Exception)
            {
                return new Dictionary<string, string>();
            }
        }

        /// <summary>
        /// Clears the cached presets for all devices so they are re-fetched on the next access.
        /// </summary>
        public static void ClearAllPresets()
        {
            lock (_lockObject)
            {
                foreach (var device in _devices)
                {
                    device.Presets = [];
                    device.PresetsLastUpdate = DateTime.MinValue;
                }
                _saveRequired = true;
            }
            CheckToSave();
        }

        /// <summary>
        /// Returns all Hue scenes across all Hue devices, grouped by name with group labels.
        /// </summary>
        public static async Task<List<(string Name, List<string> GroupLabels)>> GetHueScenesGroupedAsync()
        {
            var hueDevices = _devices
                .Where(d => d.SourceType == DeviceSourceType.PhilipsHue)
                .ToList();

            var nameToGroups = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var device in hueDevices)
            {
                var presets = await GetHueScenesAsPresets(device, false);
                string groupLabel = device.GroupDisplayName;
                bool hasLabel = !string.IsNullOrEmpty(groupLabel) && groupLabel != "None";

                foreach (var preset in presets)
                {
                    if (!nameToGroups.ContainsKey(preset.Name))
                        nameToGroups[preset.Name] = new HashSet<string>();
                    if (hasLabel)
                        nameToGroups[preset.Name].Add(groupLabel);
                }
            }

            return nameToGroups
                .OrderBy(kvp => kvp.Key)
                .Select(kvp => (kvp.Key, kvp.Value.ToList()))
                .ToList();
        }

        /// <summary>
        /// Deletes a Hue scene by name from all Hue devices that have it.
        /// </summary>
        public static async Task DeleteHueSceneByNameAsync(string sceneName)
        {
            var hueDevices = _devices
                .Where(d => d.SourceType == DeviceSourceType.PhilipsHue)
                .ToList();

            foreach (var device in hueDevices)
            {
                if (string.IsNullOrEmpty(device.NetworkAddress) || string.IsNullOrEmpty(device.HueApiKey))
                    continue;

                var scene = device.Presets.FirstOrDefault(p =>
                    string.Equals(p.Name, sceneName, StringComparison.OrdinalIgnoreCase));
                if (scene?.SceneId == null) continue;

                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    using var response = await DevicesDataPhilipsHue.SendAsync(device.NetworkAddress, device.HueApiKey,
                        HttpMethod.Delete, $"resource/scene/{scene.SceneId}", null, cts.Token);
                    if (!response.IsSuccessStatusCode) continue;

                    lock (_lockObject)
                    {
                        device.Presets.Remove(scene);
                        _saveRequired = true;
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }

            CheckToSave();
        }

        public static async Task<List<DevicePreset>> GetPresetsForSelected(bool onlyFavorites = false)
        {
            List<DevicePreset> groupedPresets = new();

            var selectedDevices = _devices.Where(x => x.IsSelected && (!onlyFavorites || x.Favorite)).ToList();
            if (selectedDevices.Count == 0)
            {
                return groupedPresets;
            }

            foreach (var device in selectedDevices)
            {
                var presets = await GetDevicePresets(device.ID);
                if (presets.Count > 0)
                {
                    groupedPresets.AddRange(presets);
                }
            }

            groupedPresets = groupedPresets
                .GroupBy(x => x.Id)
                .Select(g => g.First())
                .OrderBy(x => x.Id)
                .ToList();

            return groupedPresets;
        }
    }
}
