using System.Collections.Concurrent;

namespace Launcher21.Models.Devices
{
    /// <summary>Provider-neutral semantic function of a device, used by the UI instead of source-specific domains.</summary>
    public enum DeviceFunction
    {
        Generic,
        Fan,
        Humidifier,
        Climate,
        WaterHeater,
        Valve,
        MediaPlayer,
        Vacuum,
        LawnMower,
        AlarmPanel,
        Scene,
        Script,
        PushButton,
        Lock,
        Geofence
    }

    /// <summary>Provider-neutral one-shot device actions.</summary>
    public enum DeviceAction
    {
        MediaPrevious,
        MediaNext,
        VacuumStart,
        VacuumPause,
        VacuumStop,
        VacuumReturnToBase,
        VacuumLocate,
        VacuumSpot,
        AlarmArmHome,
        AlarmArmAway,
        AlarmArmNight,
        AlarmDisarm,
        MediaPlayPause,
        MediaMute,
        MediaVolumeUp,
        MediaVolumeDown,
        LockOpen
    }

    /// <summary>
    /// Segment layout of a light strip: native segment ids (one virtual light each) and the
    /// pixel count used to split a single-segment strip into software sections.
    /// </summary>
    public sealed record EffectSegmentLayout(List<int> SegmentIds, int PixelCount);

    public static partial class DataPoolDevices
    {
        /// <summary>
        /// Source-specific
        /// New sources (e.g. SwitchBot, SmartThings) derive from this class and register via <see cref="RegisterCapabilityProvider"/>.
        /// Every member has a neutral default, so a provider only overrides what its devices support.
        /// </summary>
        internal abstract class DeviceCapabilityProvider
        {
            public virtual DeviceFunction GetFunction(DeviceItem device) => device.Type switch
            {
                DeviceType.Climate => DeviceFunction.Climate,
                DeviceType.WaterHeater => DeviceFunction.WaterHeater,
                DeviceType.Valve => DeviceFunction.Valve,
                DeviceType.MediaPlayer or DeviceType.TV or DeviceType.Speaker => DeviceFunction.MediaPlayer,
                DeviceType.Vacuum => DeviceFunction.Vacuum,
                DeviceType.LawnMower => DeviceFunction.LawnMower,
                DeviceType.Lock => DeviceFunction.Lock,
                DeviceType.Fan => DeviceFunction.Fan,
                DeviceType.Geofence => DeviceFunction.Geofence,
                _ => DeviceFunction.Generic
            };

            public virtual (int Value, int Min, int Max)? GetLevel(DeviceItem device) => null;
            public virtual void SetLevel(DeviceItem device, int value) { }
            public virtual (string Current, string[] Modes)? GetModes(DeviceItem device) => null;
            public virtual void SetMode(DeviceItem device, string mode) { }
            public virtual bool? GetOscillating(DeviceItem device) => null;
            public virtual void SetOscillating(DeviceItem device, bool value) { }

            public virtual int? GetVolume(DeviceItem device) => null;
            public virtual void SetVolume(DeviceItem device, int percent) { }
            public virtual int? GetValvePosition(DeviceItem device) => null;
            public virtual void SetValvePosition(DeviceItem device, int percent) { }

            public virtual bool CanStopCover(DeviceItem device) => false;
            public virtual void StopCover(DeviceItem device) { }

            public virtual (float Min, float Max)? GetTargetTemperatureRange(DeviceItem device) => null;

            public virtual bool SupportsAction(DeviceItem device, DeviceAction action) => false;
            public virtual bool ActionRequiresCode(DeviceItem device, DeviceAction action) => false;
            public virtual void RunAction(DeviceItem device, DeviceAction action, string? code = null) { }

            public virtual bool IsAlarmArmedHome(DeviceItem device) => false;
            public virtual DeviceAction GetAlarmLastArmAction(DeviceItem device) => DeviceAction.AlarmArmAway;

            /// <summary>False if the device can only be switched off at the source (e.g. TV without wake-up support).</summary>
            public virtual bool CanTurnOn(DeviceItem device) => true;
            public virtual bool? IsMuted(DeviceItem device) => null;

            // Lights
            public virtual bool SupportsColor(DeviceItem device) => device.IsColorLight;
            public virtual bool SupportsEffects(DeviceItem device) => false;
            public virtual bool SupportsGroupEffects(DeviceItem device) => device.Category == "light";
            public virtual bool SupportsSegments(DeviceItem device) => false;
            public virtual int GetEffectSegmentCount(DeviceItem device) => 1;
            public virtual bool SupportsLightTypeSelection(DeviceItem device) => false;
            public virtual bool HasOwnPresetList(DeviceItem device) => false;
            /// <summary>Display name of the source used for preset/scene tabs.</summary>
            public virtual string GetPresetSourceName(DeviceItem device) => device.SourceType.ToString();
            /// <summary>Source-specific preset loader; null = default preset handling.</summary>
            public virtual Task<List<DevicePreset>>? LoadPresets(DeviceItem device, bool forceRefresh) => null;
            /// <summary>Preset/scene applies to this device (e.g. scene contains the light).</summary>
            public virtual bool IsPresetForDevice(DeviceItem device, DevicePreset preset) => true;
            /// <summary>Presets can be filtered by "dynamic" (animated scenes).</summary>
            public virtual bool SupportsDynamicPresets(DeviceItem device) => false;
            /// <summary>Mapping preset group id -> room/zone name.</summary>
            public virtual Task<Dictionary<string, string>> GetPresetGroupNamesAsync(DeviceItem device) => Task.FromResult(new Dictionary<string, string>());
            /// <summary>Virtual effect zones built from linked endpoints; null = use the segment count.</summary>
            public virtual List<DeviceItem>? GetEffectZones(DeviceItem device) => null;
            /// <summary>Queries the device for its segment layout (e.g. LED strip segments); null = no dynamic layout.</summary>
            public virtual Task<EffectSegmentLayout?> GetEffectSegmentLayoutAsync(DeviceItem device) => Task.FromResult<EffectSegmentLayout?>(null);
            public virtual void StopNativeEffect(DeviceItem device) { }
            /// <summary>Software-rendered custom effects are available for this device.</summary>
            public virtual bool SupportsCustomEffects(DeviceItem device) => SupportsEffects(device);
            /// <summary>Device-native effects/scenes offered in the effect picker (tab = source name).</summary>
            public virtual List<global::Launcher21.SimpleSelectionBoxItem> GetNativeEffects(DeviceItem device) => [];
            /// <summary>Starts a native effect; returns true if the device now runs a native effect that must be stopped later.</summary>
            public virtual bool ApplyNativeEffect(DeviceItem device, global::Launcher21.SimpleSelectionBoxItem effect) => false;
            /// <summary>Native effect is explicitly reset when all effects are stopped.</summary>
            public virtual bool ResetNativeEffectOnStop(DeviceItem device) => false;
            /// <summary>Native effect list must be reloaded before the effect picker opens.</summary>
            public virtual bool NeedsEffectRefresh(DeviceItem device) => false;
            /// <summary>Device can be controlled even if it is reported offline (e.g. Bluetooth).</summary>
            public virtual bool CanControlOffline(DeviceItem device) => false;
            /// <summary>Display name of the platform the device is connected through.</summary>
            public virtual string GetSourceDisplayName(DeviceItem device) => device.SourceType == DeviceSourceType.Unknown ? "-" : device.SourceType.ToString();
            /// <summary>Device can be shared with another controller/app (e.g. Matter multi-admin).</summary>
            public virtual bool CanShareDevice(DeviceItem device) => false;
            /// <summary>Static device presets are offered as a tab in the color picker.</summary>
            public virtual bool SupportsColorPresets(DeviceItem device) => false;

            /// <summary>Sets an additional function (switch: "on"/"off", button: "press", number/select: value).</summary>
            public virtual void SetFunctionValue(DeviceItem device, DeviceFunctionItem function, string value) { }
        }

        private sealed class GenericCapabilities : DeviceCapabilityProvider { }

        private static readonly DeviceCapabilityProvider _noCapabilities = new GenericCapabilities();

        private static readonly ConcurrentDictionary<DeviceSourceType, DeviceCapabilityProvider> _capabilityProviders = new()
        {
            [DeviceSourceType.HomeAssistant] = new HomeAssistantCapabilities(),
            [DeviceSourceType.Matter] = new MatterCapabilities(),
            [DeviceSourceType.Shelly] = new ShellyCapabilities(),
            [DeviceSourceType.ShellyBluetooth] = new ShellyCapabilities(),
            [DeviceSourceType.WLED] = new WledCapabilities(),
            [DeviceSourceType.Wiz] = new WizCapabilities(),
            [DeviceSourceType.Govee] = new GoveeCapabilities(lan: true),
            [DeviceSourceType.GoveeBle] = new GoveeCapabilities(lan: false),
            [DeviceSourceType.PhilipsHue] = new HueCapabilities(),
            [DeviceSourceType.ShellyCloud] = new ShellyCloudCapabilities(),
            [DeviceSourceType.GoveeCloud] = new GoveeCloudCapabilities(),
            [DeviceSourceType.SwitchBot] = new SwitchBotCapabilities(),
            [DeviceSourceType.Tado] = new TadoCapabilities()
        };

        /// <summary>Registers (or replaces) the capability provider of a device source.</summary>
        internal static void RegisterCapabilityProvider(DeviceSourceType source, DeviceCapabilityProvider provider) =>
            _capabilityProviders[source] = provider;

        private static DeviceCapabilityProvider Capabilities(DeviceItem device) =>
            _capabilityProviders.TryGetValue(device.SourceType, out var p) ? p : _noCapabilities;

        private static void WithDevice(string deviceId, Action<DeviceCapabilityProvider, DeviceItem> action)
        {
            if (GetDevice(deviceId) is { } d) action(Capabilities(d), d);
        }

        public static DeviceFunction GetDeviceFunction(DeviceItem device) => Capabilities(device).GetFunction(device);

        /// <summary>Additional functions shown in the function popup of the device tile.</summary>
        public static List<DeviceFunctionItem> GetPopupFunctions(DeviceItem device) =>
            device.Functions?.Where(f => f.Slot == DeviceFunctionSlot.Menu && !f.ShowAsTile).ToList() ?? [];

        /// <summary>All functions on a tile button (Main/Left/Icon/Right), in list order.</summary>
        public static List<DeviceFunctionItem> GetSlotFunctions(DeviceItem device, DeviceFunctionSlot slot) =>
            slot is DeviceFunctionSlot.Menu or DeviceFunctionSlot.None ? []
                : device.Functions?.Where(f => (f.Slot == slot || (slot == DeviceFunctionSlot.Right && f.Slot == DeviceFunctionSlot.Menu)) && !f.ShowAsTile).ToList() ?? [];

        /// <summary>The function of a tile button if it is the only one there, otherwise null.</summary>
        public static DeviceFunctionItem? GetSlotFunction(DeviceItem device, DeviceFunctionSlot slot) =>
            GetSlotFunctions(device, slot) is [var single] ? single : null;

        /// <summary>Every function can be placed on every button (several functions open a popup).</summary>
        public static bool CanUseSlot(DeviceItem device, DeviceFunctionItem function, DeviceFunctionSlot slot) =>
            slot != DeviceFunctionSlot.Menu
            // Camera/geofence tiles have no button row and no icon button: only the corner menu (right button)
            && !(slot is DeviceFunctionSlot.Main or DeviceFunctionSlot.Left or DeviceFunctionSlot.Icon && HasCornerButtonOnly(device));

        /// <summary>Tile with a single corner button instead of the button row (camera, geofence): functions can only be shown or hidden.</summary>
        public static bool HasCornerButtonOnly(DeviceItem device) => device.Type == DeviceType.Geofence || IsCamera(device);

        /// <summary>Assigns a button; a button can hold several functions.</summary>
        public static void AssignFunctionSlot(DeviceItem device, DeviceFunctionItem function, DeviceFunctionSlot slot) =>
            function.Slot = slot == DeviceFunctionSlot.Menu ? DeviceFunctionSlot.Right : slot;

        /// <summary>Moves functions of the former menu and of places the device cannot use onto the right button.</summary>
        public static void NormalizeFunctionSlots(DeviceItem device)
        {
            if (device.Functions is not { } all) return;
            foreach (var f in all)
                if (f.Slot != DeviceFunctionSlot.None && !CanUseSlot(device, f, f.Slot)) f.Slot = DeviceFunctionSlot.Right;
        }

        /// <summary>Executes a function from a tile button: switch/button directly, number/select opens its control.</summary>
        public static bool IsDirectFunction(DeviceFunctionItem f) =>
            f.Kind is DeviceFunctionKind.Switch or DeviceFunctionKind.Button;

        /// <summary>Toggles a switch function or presses a button function.</summary>
        public static void TriggerDeviceFunction(DeviceItem device, DeviceFunctionItem function) =>
            SetDeviceFunctionValue(device, function, function.Kind == DeviceFunctionKind.Button ? string.Empty : function.IsOn ? "off" : "on");

        internal const string FunctionTileKey = "function_key";

        /// <summary>True for an own function tile (live view of a function of its parent device).</summary>
        public static bool IsFunctionTile(DeviceItem device) =>
            device.SourceMetadata.GetValue(FunctionTileKey) is not null;

        /// <summary>Resolves parent device and function of an own function tile.</summary>
        public static (DeviceItem Parent, DeviceFunctionItem Function)? ResolveFunctionTile(DeviceItem tile)
        {
            if (tile.SourceMetadata.GetValue(FunctionTileKey) is not { } key
                || tile.SourceMetadata.GetValue(FunctionOfKey) is not { } parentId) return null;
            lock (_lockObject)
                return _devices.Find(d => d.Identifier == parentId) is { } parent
                    && parent.Functions?.Find(f => f.Key == key) is { } fn ? (parent, fn) : null;
        }

        private static string FunctionTileIdentifier(DeviceItem parent, DeviceFunctionItem fn) =>
            $"{parent.Identifier}#fn#{fn.Key}";

        /// <summary>Creates missing own tiles for all functions marked ShowAsTile and syncs their live state.</summary>
        internal static void EnsureFunctionTiles(DeviceItem parent)
        {
            if (IsFunctionTile(parent) || parent.Functions is not { } all) return;
            foreach (var fn in all.Where(f => f.ShowAsTile).ToList())
            {
                string id = FunctionTileIdentifier(parent, fn);
                DeviceItem? existing;
                lock (_lockObject) existing = _devices.Find(d => d.Identifier == id);
                if (existing is not null) { SyncFunctionTile(parent, fn, existing); continue; }

                var tile = new DeviceItem(
                    identifier: id,
                    networkName: parent.NetworkName,
                    networkAddress: parent.NetworkAddress,
                    macAddress: id,
                    label: $"{parent.Label} {fn.DisplayName}",
                    category: DevicesPersistence.MapDeviceTypeToCategory(fn.Builtin is null ? fn.Type : parent.Type),
                    sortPosition: parent.SortPosition,
                    favorite: false,
                    favoriteSortPosition: parent.FavoriteSortPosition,
                    favoriteButtonShow: true,
                    calls: 0,
                    hide: false,
                    isSelected: true,
                    on: false,
                    lightColor: Android.Graphics.Color.Transparent,
                    lightBrightness: 0,
                    wifiSSID: parent.WifiSSID)
                {
                    SourceType = parent.SourceType,
                    SourceConnectionId = parent.SourceConnectionId,
                    Type = fn.Builtin is null ? fn.Type : parent.Type,
                    IsOnline = parent.IsOnline,
                    Group = parent.Group,
                    CustomGroupName = parent.CustomGroupName
                };
                tile.SourceMetadata.SetValue(FunctionOfKey, parent.Identifier);
                tile.SourceMetadata.SetValue(FunctionTileKey, fn.Key);
                SyncFunctionTile(parent, fn, tile);
                AddDeviceItem(tile);
            }
        }

        /// <summary>Copies the live state of the parent function onto its own tile; true if changed.</summary>
        private static bool SyncFunctionTile(DeviceItem parent, DeviceFunctionItem fn, DeviceItem tile)
        {
            bool on = fn.Builtin is null ? fn.IsOn : parent.On;
            bool changed = tile.On != on || tile.IsOnline != parent.IsOnline;
            tile.On = on;
            tile.IsOnline = parent.IsOnline;
            tile.LightBrightness = parent.LightBrightness;
            tile.LightColor = parent.LightColor;
            return changed;
        }

        /// <summary>Updates all own function tiles of a parent after a state change.</summary>
        internal static void UpdateFunctionTiles(DeviceItem parent)
        {
            if (IsFunctionTile(parent) || parent.Functions?.Exists(f => f.ShowAsTile) != true) return;
            List<string> changed = [];
            lock (_lockObject)
                foreach (var fn in parent.Functions.Where(f => f.ShowAsTile))
                    if (_devices.Find(d => d.Identifier == FunctionTileIdentifier(parent, fn)) is { } tile)
                    {
                        SyncFunctionTile(parent, fn, tile);
                        changed.Add(tile.ID);
                    }
            foreach (var id in changed)
                _mainHandler.Post(() => ItemUpdated?.Invoke(null, id));
        }

        /// <summary>Removes the own tile of a device function (the function returns to the popup).</summary>
        public static void RemoveFunctionTile(DeviceItem parent, string functionKey)
        {
            DeviceItem? tile;
            lock (_lockObject)
                tile = _devices.Find(d => d.SourceMetadata.GetValue(FunctionOfKey) == parent.Identifier
                    && (d.SourceMetadata.GetValue(FunctionTileKey) == functionKey
                        || string.Equals(d.SourceId, functionKey, StringComparison.OrdinalIgnoreCase)));
            if (tile is not null) RemoveDevice(tile.Identifier);
        }

        /// <summary>
        /// Makes the given function the main function of the device: the device takes over entity and type,
        /// the previous main entity becomes a function. Applied locally at once, the source re-import completes it.
        /// </summary>
        public static void SetMainFunction(DeviceItem device, string functionKey)
        {
            lock (_lockObject)
            {
                if (device.Functions?.Find(f => f.Key == functionKey) is not { } fn) return;
                device.Functions.Remove(fn);
                if (!string.IsNullOrEmpty(device.SourceId))
                    device.Functions.Insert(0, new DeviceFunctionItem
                    {
                        Key = device.SourceId,
                        Name = device.SourceId,
                        Type = device.Type,
                        Kind = DeviceFunctionKind.Switch,
                        CanBeMain = true,
                        State = device.On ? "on" : "off"
                    });
                device.MainFunctionKey = functionKey;
                device.SourceId = functionKey;
                device.Type = fn.Type;
                device.Category = DevicesPersistence.MapDeviceTypeToCategory(fn.Type);
                device.On = fn.IsOn;
                if (_devicesInfo.Find(i => i.Identifier == device.Identifier) is { } info)
                {
                    info.Functions = device.Functions;
                    info.MainFunctionKey = functionKey;
                    info.SourceId = functionKey;
                    info.Type = device.Type;
                    info.DeviceCategory = device.Category;
                }
                _saveRequired = true;
            }
        }

        /// <summary>Rebuilds main function / function tiles after settings changes (source re-import).</summary>
        public static void RefreshDeviceFunctions(DeviceItem device)
        {
            EnsureFunctionTiles(device);
            NotifyItemsBulkUpdated();
            if (device.SourceType == DeviceSourceType.HomeAssistant && !string.IsNullOrEmpty(device.SourceConnectionId))
            {
                string connectionId = device.SourceConnectionId;
                _ = Task.Run(async () =>
                {
                    try { await ImportHomeAssistantEntitiesAsync(connectionId, CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
                });
            }
        }

        /// <summary>Sets an additional function of a device and updates its local state optimistically.</summary>
        public static void SetDeviceFunctionValue(DeviceItem device, DeviceFunctionItem function, string value)
        {
            if (function.Kind != DeviceFunctionKind.Button) function.State = value;
            Capabilities(device).SetFunctionValue(device, function, value);
            if (function.Kind == DeviceFunctionKind.Button && IsCamera(device) && DeviceTypeClassifier.IsSnapshotFunction(function))
                CameraTileSnapshot.RequestRefreshAfterSnapshot(device.ID);
        }

        /// <summary>
        /// Device can be selected for the device list controller (shows the selection checkbox).
        /// Sensors, one-shot devices (scene/script/push button) and devices whose on/off does not fit
        /// a shared power toggle (lock, alarm panel, vacuum, media player, cover, camera) are excluded.
        /// </summary>
        public static bool IsControllerSelectable(DeviceItem device) =>
            device.IncludeInSelection && CanBeControllerSelectable(device);

        /// <summary>Technical capability for multi-selection, independent of the user flag.</summary>
        public static bool CanBeControllerSelectable(DeviceItem device)
        {
            if (device.Type is DeviceType.Button or DeviceType.InputDigital or DeviceType.Cover
                or DeviceType.Lock or DeviceType.Vacuum or DeviceType.LawnMower or DeviceType.MediaPlayer or DeviceType.TV or DeviceType.Speaker
                or DeviceType.Camera)
                return false;

            if (GetDeviceFunction(device) is DeviceFunction.Scene or DeviceFunction.Script or DeviceFunction.PushButton
                or DeviceFunction.AlarmPanel or DeviceFunction.Lock or DeviceFunction.Vacuum or DeviceFunction.LawnMower or DeviceFunction.MediaPlayer)
                return false;

            if (device.HasTargetTemperature)
                return true;

            return !(string.Equals(device.Category, "sensor", StringComparison.OrdinalIgnoreCase)
                  || string.Equals(device.Category, "climate", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Robots (vacuum, lawn mower) share start/pause/stop/return-to-base actions and UI.</summary>
        public static bool IsRobot(DeviceFunction function) => function is DeviceFunction.Vacuum or DeviceFunction.LawnMower;

        public static bool IsRobot(DeviceItem device) => IsRobot(GetDeviceFunction(device));

        /// <summary>Device fits "all on/off" (lights, switches, plugs).</summary>
        public static bool SupportsAllPower(DeviceItem device) =>
            device.Type is DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT or DeviceType.LightRGB
                or DeviceType.LightRGBW or DeviceType.LightRGBCT or DeviceType.Dimmer or DeviceType.Bulb
                or DeviceType.Switch or DeviceType.Relay or DeviceType.Plug or DeviceType.Fan or DeviceType.Valve
            || (device.Type is DeviceType.Unknown or DeviceType.Universal && CanBeControllerSelectable(device) && !device.HasTargetTemperature);

        /// <summary>Device fits "all open/close" (roller shutters, curtains).</summary>
        public static bool SupportsAllCover(DeviceItem device) => device.Type == DeviceType.Cover;

        /// <summary>Device fits "set temperature for all" (TRV, climate, water heater).</summary>
        public static bool SupportsAllTemperature(DeviceItem device) => device.HasTargetTemperature;

        public static bool IncludeInAllTemperature(DeviceItem device) =>
            SupportsAllTemperature(device) && device.IncludeInAllTemperature;

        /// <summary>Device takes part in group/"all" power commands, depending on its matching flag.</summary>
        public static bool IncludeInGroupPower(DeviceItem device)
        {
            if (SupportsAllCover(device)) return device.IncludeInAllCover;
            if (SupportsAllTemperature(device)) return device.IncludeInAllTemperature;
            return device.IncludeInAllPower;
        }

        /// <summary>Target power state for a group/"all" command (respects InvertGroupSwitching).</summary>
        public static bool GroupPowerTarget(DeviceItem device, bool on) => device.InvertGroupSwitching ? !on : on;

        /// <summary>On state as seen by group/"all" commands (respects InvertGroupSwitching).</summary>
        public static bool IsGroupOn(DeviceItem device) => device.InvertGroupSwitching ? !device.On : device.On;

        /// <summary>Icons offered for free selection of the main tile icon.</summary>
        public static readonly string[] SelectableIcons =
        [
            "devicelighton", "devicefan", "deviceradiator", "devicewater", "devicewaterheater", "devicevalve",
            "deviceswitchon", "devicepower", "deviceelectricity", "devicemediaplayer", "devicevacuum", "devicelawnmower", "devicecover",
            "devicelocklocked", "devicedoorclosed", "devicewindowclosed", "devicethermometer", "devicehumidity",
            "devicemotionon", "devicesun", "devicepushbutton", "devicescene", "devicerotate", "devicegauge"
        ];

        public static int GetDrawableId(string name) =>
            string.IsNullOrEmpty(name) ? 0
            : Android.App.Application.Context.Resources?.GetIdentifier(name, "drawable", Android.App.Application.Context.PackageName) ?? 0;

        /// <summary>Resource id of the user-chosen icon (0 = automatic).</summary>
        public static int GetCustomIconResource(DeviceItem device) =>
            SupportsCustomIcon(device) && device.CustomIcon != GetDefaultIconName(device) ? GetDrawableId(device.CustomIcon) : 0;

        /// <summary>Drawable name of the automatically determined icon of a switchable device.</summary>
        public static string GetDefaultIconName(DeviceItem device)
        {
            if (device.IsAlternativeUsage)
                return device.Usage switch
                {
                    DeviceUsage.Fan => "devicefan",
                    DeviceUsage.Heater => "deviceradiator",
                    DeviceUsage.Pump => "devicewater",
                    _ => "devicelighton"
                };
            if (device.HideBrightnessSlider) return "deviceswitchon";
            if (device.Type is DeviceType.Light or DeviceType.LightWhite or DeviceType.LightCT or DeviceType.LightRGB
                or DeviceType.LightRGBW or DeviceType.LightRGBCT or DeviceType.Dimmer or DeviceType.Bulb)
                return "devicelighton";
            if (GetDeviceFunction(device) == DeviceFunction.Fan) return "devicefan";
            return "deviceswitchon";
        }

        /// <summary>Free icon choice only for switchable devices; state-dependent icons (sensors, contacts, locks, covers) stay automatic.</summary>
        public static bool SupportsCustomIcon(DeviceItem device) => SupportsAllPower(device);

        /// <summary>Icon of an alternative dimmer usage (0 = light).</summary>
        public static int GetUsageIcon(DeviceItem device) => !device.IsAlternativeUsage ? 0 : device.Usage switch
        {
            DeviceUsage.Fan => Resource.Drawable.devicefan,
            DeviceUsage.Heater => Resource.Drawable.deviceradiator,
            DeviceUsage.Pump => Resource.Drawable.devicewater,
            _ => 0
        };

        /// <summary>Device offers a color picker.</summary>
        public static bool SupportsColor(DeviceItem device) => !device.IsAlternativeUsage && Capabilities(device).SupportsColor(device);
        /// <summary>Device offers effects/scenes.</summary>
        public static bool SupportsEffects(DeviceItem device) => !device.IsAlternativeUsage && Capabilities(device).SupportsEffects(device);
        /// <summary>Device can take part in group-wide effects.</summary>
        public static bool SupportsGroupEffects(DeviceItem device) => !device.IsAlternativeUsage && Capabilities(device).SupportsGroupEffects(device);
        /// <summary>Device has a configurable segment count.</summary>
        public static bool SupportsSegments(DeviceItem device) => Capabilities(device).SupportsSegments(device);
        /// <summary>Number of independently addressable zones used by the software effect engine.</summary>
        public static int GetEffectSegmentCount(DeviceItem device) => Capabilities(device).GetEffectSegmentCount(device);
        /// <summary>Light type cannot be detected automatically and must be chosen by the user.</summary>
        public static bool SupportsLightTypeSelection(DeviceItem device) => Capabilities(device).SupportsLightTypeSelection(device);
        /// <summary>Device presets are loaded into a dedicated list instead of the shared named presets.</summary>
        public static bool HasOwnPresetList(DeviceItem device) => Capabilities(device).HasOwnPresetList(device);
        public static string GetPresetSourceName(DeviceItem device) => Capabilities(device).GetPresetSourceName(device);
        internal static Task<List<DevicePreset>>? LoadSourcePresets(DeviceItem device, bool forceRefresh) => Capabilities(device).LoadPresets(device, forceRefresh);
        /// <summary>Preset applies to the device and matches the optional dynamic filter.</summary>
        public static bool IsPresetForDevice(DeviceItem device, DevicePreset preset, bool? dynamicOnly = null)
        {
            var p = Capabilities(device);
            if (dynamicOnly.HasValue && p.SupportsDynamicPresets(device) && preset.IsDynamic != dynamicOnly.Value) return false;
            return p.IsPresetForDevice(device, preset);
        }
        public static Task<Dictionary<string, string>> GetPresetGroupNamesAsync(DeviceItem device) => Capabilities(device).GetPresetGroupNamesAsync(device);
        /// <summary>Virtual effect zones of a device (e.g. linked endpoints); null if none.</summary>
        public static List<DeviceItem>? GetEffectZones(DeviceItem device) => Capabilities(device).GetEffectZones(device);
        public static Task<EffectSegmentLayout?> GetEffectSegmentLayoutAsync(DeviceItem device) => Capabilities(device).GetEffectSegmentLayoutAsync(device);
        /// <summary>Stops a device-native effect.</summary>
        public static void StopNativeEffect(DeviceItem device) => Capabilities(device).StopNativeEffect(device);
        public static bool SupportsCustomEffects(DeviceItem device) => Capabilities(device).SupportsCustomEffects(device);
        public static List<global::Launcher21.SimpleSelectionBoxItem> GetNativeEffects(DeviceItem device) => Capabilities(device).GetNativeEffects(device);
        public static bool ApplyNativeEffect(DeviceItem device, global::Launcher21.SimpleSelectionBoxItem effect) => Capabilities(device).ApplyNativeEffect(device, effect);
        public static bool ResetNativeEffectOnStop(DeviceItem device) => Capabilities(device).ResetNativeEffectOnStop(device);
        public static bool NeedsEffectRefresh(DeviceItem device) => Capabilities(device).NeedsEffectRefresh(device);
        public static bool CanControlOffline(DeviceItem device) => Capabilities(device).CanControlOffline(device);
        public static string GetSourceDisplayName(DeviceItem device) => Capabilities(device).GetSourceDisplayName(device);
        public static bool CanShareDevice(DeviceItem device) => Capabilities(device).CanShareDevice(device);
        public static bool SupportsColorPresets(DeviceItem device) => Capabilities(device).SupportsColorPresets(device);

        public static (int Value, int Min, int Max)? GetDeviceLevel(string deviceId) =>
            GetDevice(deviceId) is { } d ? Capabilities(d).GetLevel(d) : null;
        public static void SetDeviceLevel(string deviceId, int value) => WithDevice(deviceId, (p, d) => p.SetLevel(d, value));

        public static (string Current, string[] Modes)? GetDeviceModes(string deviceId) =>
            GetDevice(deviceId) is { } d ? Capabilities(d).GetModes(d) : null;
        public static void SetDeviceMode(string deviceId, string mode) => WithDevice(deviceId, (p, d) => p.SetMode(d, mode));

        public static bool? GetDeviceOscillating(string deviceId) =>
            GetDevice(deviceId) is { } d ? Capabilities(d).GetOscillating(d) : null;
        public static void SetDeviceOscillating(string deviceId, bool value) => WithDevice(deviceId, (p, d) => p.SetOscillating(d, value));

        public static int? GetDeviceVolume(string deviceId) =>
            GetDevice(deviceId) is { } d ? Capabilities(d).GetVolume(d) : null;
        public static void SetDeviceVolume(string deviceId, int percent) =>
            WithDevice(deviceId, (p, d) => p.SetVolume(d, Math.Clamp(percent, 0, 100)));

        public static int GetValvePosition(DeviceItem device) =>
            Capabilities(device).GetValvePosition(device) ?? (device.On ? 100 : 0);
        public static bool SupportsValvePosition(DeviceItem device) => Capabilities(device).GetValvePosition(device) is not null;
        public static void SetValvePosition(string deviceId, int percent) =>
            WithDevice(deviceId, (p, d) => p.SetValvePosition(d, Math.Clamp(percent, 0, 100)));

        public static bool CanStopCover(DeviceItem device) =>
            device.Type == DeviceType.Cover && Capabilities(device).CanStopCover(device);
        public static void StopCover(string deviceId) =>
            WithDevice(deviceId, (p, d) => { if (CanStopCover(d)) p.StopCover(d); });

        /// <summary>Allowed target temperature range of the device (default 0-30 °C).</summary>
        public static (float Min, float Max) GetTargetTemperatureRange(DeviceItem device) =>
            Capabilities(device).GetTargetTemperatureRange(device) is { } r && r.Max > r.Min ? r : (0f, 30f);

        /// <summary>Highest allowed target temperature of the given devices (at least 30 °C).</summary>
        public static int GetTargetTemperatureMax(IEnumerable<DeviceItem> devices) =>
            Math.Max(30, devices.Select(d => (int)Math.Round(GetTargetTemperatureRange(d).Max)).DefaultIfEmpty(30).Max());

        public static bool CanTurnOn(DeviceItem device) => Capabilities(device).CanTurnOn(device);
        public static bool? IsMuted(DeviceItem device) => Capabilities(device).IsMuted(device);

        public static bool SupportsAction(DeviceItem device, DeviceAction action) => Capabilities(device).SupportsAction(device, action);
        public static bool ActionRequiresCode(string deviceId, DeviceAction action) =>
            GetDevice(deviceId) is { } d && Capabilities(d).ActionRequiresCode(d, action);
        public static void RunDeviceAction(string deviceId, DeviceAction action, string? code = null) =>
            WithDevice(deviceId, (p, d) => p.RunAction(d, action, code));

        public static bool IsAlarmArmedHome(string deviceId) =>
            GetDevice(deviceId) is { } d && Capabilities(d).IsAlarmArmedHome(d);
        public static DeviceAction GetAlarmLastArmAction(string deviceId) =>
            GetDevice(deviceId) is { } d ? Capabilities(d).GetAlarmLastArmAction(d) : DeviceAction.AlarmArmAway;

        /// <summary>Runs an asynchronous provider command in the background and logs failures.</summary>
        private static void RunDetached(Func<Task> action) =>
            _ = Task.Run(async () =>
            {
                try { await action().ConfigureAwait(false); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            });
    }
}
