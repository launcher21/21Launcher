using Android.Content;
using Android.OS;
using Launcher21.Models.Devices;

namespace Launcher21;

/// <summary>
/// Dialog for configuring which items are shown in the overview status tile.
/// Can be opened from SettingsDevices or from the tile's settings button.
/// </summary>
public sealed class DevicesStatusTileConfigDialog
{
    public event EventHandler? ConfigChanged;
    public event EventHandler? Closed;
    
    private readonly Context _context;
    private readonly SimpleStorage _storage;
    private StatusTileConfig _config;
    
    public DevicesStatusTileConfigDialog(Context context, SimpleStorage overviewStorage)
    {
        _context = context;
        _storage = overviewStorage;
        _config = LoadConfig();
    }
    
    public async void ShowDialog()
    {
        try
        {
            // Note: Closed is fired in the finally block regardless of outcome
            var allItems = BuildAvailableItems();
            MergeWithConfig(allItems);

            var titles = allItems.Select(i => i.DisplayName).ToArray();
            var subLabels = allItems.Select(i => i.SubLabel).ToArray();
            var checkedItems = allItems.Select(i => i.Enabled).ToArray();

            string title = _context.Resources?.GetString(Resource.String.StatusTileConfigTitle) ?? "Status-Kachel konfigurieren";
            string ok = _context.Resources?.GetString(Resource.String.OK) ?? "OK";

            var result = await new Dialogs(_context).MultiSelectBox(title, ok, titles, checkedItems, subLabels);
            if (result is null) return;

            _config.Items.Clear();
            for (int i = 0; i < allItems.Count; i++)
            {
                allItems[i].Enabled = result[i];
                _config.Items.Add(allItems[i]);
            }
            SaveConfig();
            ConfigChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("StatusTileConfigDialog", $"ShowDialog failed: {ex}");
        }
        finally
        {
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    private List<StatusTileItem> BuildAvailableItems()
    {
        var items = new List<StatusTileItem>();
        
        // Default built-in items
        string sOpenWindows = _context.Resources?.GetString(Resource.String.StatusTileOpenWindows) ?? "Open Windows/Doors";
        string sMotion = _context.Resources?.GetString(Resource.String.StatusTileMotion) ?? "Motion";
        string sAlarms = _context.Resources?.GetString(Resource.String.StatusTileAlarms) ?? "Alarms";
        string sSensorWarnings = _context.Resources?.GetString(Resource.String.StatusTileSensorWarnings) ?? "Warnings";
        string sBattery = _context.Resources?.GetString(Resource.String.StatusTileBatteryLow) ?? "Battery Alarms";
        string sLights = _context.Resources?.GetString(Resource.String.StatusTileLightsOn) ?? "Lights On";
        string sSwitches = _context.Resources?.GetString(Resource.String.StatusTileSwitchesOn) ?? "Switches On";
        string sOffline = _context.Resources?.GetString(Resource.String.StatusTileDevicesOffline) ?? "Devices Offline";

        items.Add(new StatusTileItem { Key = "SensorWarnings", DisplayName = sSensorWarnings, Enabled = true });
        items.Add(new StatusTileItem { Key = "Alarms", DisplayName = sAlarms, Enabled = true });
        items.Add(new StatusTileItem { Key = "BatteryAlarms", DisplayName = sBattery, Enabled = true });
        items.Add(new StatusTileItem { Key = "OpenWindows", DisplayName = sOpenWindows, Enabled = true });
        items.Add(new StatusTileItem { Key = "Motion", DisplayName = sMotion, Enabled = true });
        items.Add(new StatusTileItem { Key = "LightsOn", DisplayName = sLights, Enabled = true });
        items.Add(new StatusTileItem { Key = "SwitchesOn", DisplayName = sSwitches, Enabled = true });
        items.Add(new StatusTileItem { Key = "DevicesOffline", DisplayName = sOffline, Enabled = true });

        // All sensors
        var devices = DataPoolDevices.Devices;
        foreach (var device in devices.OrderBy(d => d.Label))
        {
            if (device.Sensors == null || device.Sensors.Count == 0) continue;
            foreach (var sensor in device.Sensors)
            {
                string key = StatusTileConfig.GetSensorKey(device, sensor);
                if (items.Any(x => x.Key == key)) continue;
                string displayName = device.Label;
                string subLabel = sensor.DisplayName;
                items.Add(new StatusTileItem { Key = key, DisplayName = displayName, SubLabel = subLabel, Enabled = false });
            }
        }
        
        return items;
    }
    
    private void MergeWithConfig(List<StatusTileItem> allItems)
    {
        if (_config.Items == null || _config.Items.Count == 0) return;

        // Use last-wins for duplicate keys to avoid ArgumentException from ToDictionary
        var savedLookup = new Dictionary<string, bool>();
        foreach (var item in _config.Items)
        {
            if (!string.IsNullOrEmpty(item.Key))
                savedLookup[item.Key] = item.Enabled;
        }

        for (int i = 0; i < allItems.Count; i++)
        {
            if (savedLookup.TryGetValue(allItems[i].Key, out bool enabled))
            {
                allItems[i].Enabled = enabled;
            }
            else if (!StatusTileConfig.DefaultKeys.Contains(allItems[i].Key))
            {
                // New sensor not in saved config → disabled by default
                allItems[i].Enabled = false;
            }
        }
    }
    
    public StatusTileConfig LoadConfig()
    {
        try
        {
            var config = new StatusTileConfig();
            var json = _storage.Get("StatusTileConfig", "");
            if (!string.IsNullOrEmpty(json))
            {
                var options = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                config = System.Text.Json.JsonSerializer.Deserialize<StatusTileConfig>(json, options) ?? new();
            }
            // Ensure Items is never null (JSON deserialization can set it to null)
            config.Items ??= StatusTileConfig.GetDefaultItems();
            // Override Enabled and Position from dedicated keys (reliable simple-type storage)
            config.Enabled = _storage.Get("StatusTileEnabled", true);
            config.Position = (StatusTilePosition)_storage.Get("StatusTilePosition", (int)StatusTilePosition.TopLeft);
            return config;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("StatusTileConfigDialog", $"LoadConfig failed: {ex}");
        }
        return new StatusTileConfig();
    }
    
    private void SaveConfig()
    {
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(_config);
            _storage.Put("StatusTileConfig", json);
            // Persist Enabled and Position as dedicated keys (reliable simple-type storage)
            _storage.Put("StatusTileEnabled", _config.Enabled);
            _storage.Put("StatusTilePosition", (int)_config.Position);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("StatusTileConfigDialog", $"SaveConfig failed: {ex}");
        }
    }
}
