namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        private sealed class HomeAssistantCapabilities : DeviceCapabilityProvider
        {
            public override string GetSourceDisplayName(DeviceItem device) => "Home Assistant";

            public override void SetFunctionValue(DeviceItem device, DeviceFunctionItem function, string value) =>
                CallHomeAssistantFunction(device, function, value);
            private static readonly Dictionary<DeviceAction, (string Service, long Feature)> Actions = new()
            {
                [DeviceAction.MediaPrevious] = ("media_previous_track", 16),
                [DeviceAction.MediaNext] = ("media_next_track", 32),
                [DeviceAction.VacuumStart] = ("start", 8192),
                [DeviceAction.VacuumPause] = ("pause", 4),
                [DeviceAction.VacuumStop] = ("stop", 8),
                [DeviceAction.VacuumReturnToBase] = ("return_to_base", 16),
                [DeviceAction.VacuumLocate] = ("locate", 512),
                [DeviceAction.VacuumSpot] = ("clean_spot", 1024),
                [DeviceAction.AlarmArmHome] = ("alarm_arm_home", 1),
                [DeviceAction.AlarmArmAway] = ("alarm_arm_away", 2),
                [DeviceAction.AlarmArmNight] = ("alarm_arm_night", 4),
                [DeviceAction.AlarmDisarm] = ("alarm_disarm", 0),
                [DeviceAction.MediaPlayPause] = ("media_play_pause", 1 | 16384),
                [DeviceAction.MediaMute] = ("volume_mute", 8),
                [DeviceAction.MediaVolumeUp] = ("volume_up", 1024),
                [DeviceAction.MediaVolumeDown] = ("volume_down", 1024),
                [DeviceAction.LockOpen] = ("open", 1)
            };

            private static readonly Dictionary<DeviceAction, (string Service, long Feature)> MowerActions = new()
            {
                [DeviceAction.VacuumStart] = ("start_mowing", 1),
                [DeviceAction.VacuumPause] = ("pause", 2),
                [DeviceAction.VacuumReturnToBase] = ("dock", 4)
            };

            private bool TryGetAction(DeviceItem device, DeviceAction action, out (string Service, long Feature) a) =>
                (GetFunction(device) == DeviceFunction.LawnMower ? MowerActions : Actions).TryGetValue(action, out a);

            public override bool CanTurnOn(DeviceItem device) =>
                GetFunction(device) != DeviceFunction.MediaPlayer || HasFeature(device.ID, 128);

            public override bool? IsMuted(DeviceItem device) =>
                GetFunction(device) == DeviceFunction.MediaPlayer && HasFeature(device.ID, 8) ? _haMuted.TryGetValue(device.ID, out var m) && m : null;

            public override DeviceFunction GetFunction(DeviceItem device) => GetHaDomain(device) switch
            {
                "fan" => DeviceFunction.Fan,
                "humidifier" => DeviceFunction.Humidifier,
                "climate" => DeviceFunction.Climate,
                "water_heater" => DeviceFunction.WaterHeater,
                "valve" => DeviceFunction.Valve,
                "media_player" => DeviceFunction.MediaPlayer,
                "vacuum" => DeviceFunction.Vacuum,
                "lawn_mower" => DeviceFunction.LawnMower,
                "alarm_control_panel" => DeviceFunction.AlarmPanel,
                "scene" => DeviceFunction.Scene,
                "script" => DeviceFunction.Script,
                "button" or "input_button" or "event" => DeviceFunction.PushButton,
                "lock" => DeviceFunction.Lock,
                _ => base.GetFunction(device)
            };

            public override (int Value, int Min, int Max)? GetLevel(DeviceItem device) =>
                _haLevel.TryGetValue(device.ID, out var l) && l.Max > l.Min ? (l.Value, l.Min, l.Max) : null;

            public override void SetLevel(DeviceItem device, int value)
            {
                if (!_haLevel.TryGetValue(device.ID, out var l)) return;
                _haLevel[device.ID] = (value, l.Min, l.Max, l.Service, l.Key);
                CallHomeAssistantAction(device.ID, l.Service, new Dictionary<string, object> { [l.Key] = value });
            }

            public override (string Current, string[] Modes)? GetModes(DeviceItem device) =>
                _haOperationModes.TryGetValue(device.ID, out var m) && m.Modes.Length > 1 ? (m.Current, m.Modes) : null;

            public override void SetMode(DeviceItem device, string mode)
            {
                if (!_haOperationModes.TryGetValue(device.ID, out var m)) return;
                _haOperationModes[device.ID] = (mode, m.Modes, m.Service, m.Key);
                CallHomeAssistantAction(device.ID, m.Service, new Dictionary<string, object> { [m.Key] = mode });
            }

            public override bool? GetOscillating(DeviceItem device) =>
                _haOscillating.TryGetValue(device.ID, out var o) ? o : null;

            public override void SetOscillating(DeviceItem device, bool value)
            {
                _haOscillating[device.ID] = value;
                CallHomeAssistantAction(device.ID, "oscillate", new Dictionary<string, object> { ["oscillating"] = value });
            }

            public override int? GetVolume(DeviceItem device) =>
                GetFunction(device) == DeviceFunction.MediaPlayer && HasFeature(device.ID, 4)
                    ? _haVolume.TryGetValue(device.ID, out var v) ? v : 50 : null;

            public override void SetVolume(DeviceItem device, int percent)
            {
                _haVolume[device.ID] = percent;
                CallHomeAssistantAction(device.ID, "volume_set", new Dictionary<string, object> { ["volume_level"] = Math.Round(percent / 100.0, 2) });
            }

            public override int? GetValvePosition(DeviceItem device) =>
                GetFunction(device) != DeviceFunction.Valve ? null
                : _haValvePosition.TryGetValue(device.ID, out var p) ? p : device.On ? 100 : 0;

            public override void SetValvePosition(DeviceItem device, int percent)
            {
                _haValvePosition[device.ID] = percent;
                CallHomeAssistantAction(device.ID, "set_valve_position", new Dictionary<string, object> { ["position"] = percent });
            }

            public override bool CanStopCover(DeviceItem device) => true;
            public override void StopCover(DeviceItem device) => CallHomeAssistantAction(device.ID, "stop_cover");

            public override (float Min, float Max)? GetTargetTemperatureRange(DeviceItem device) =>
                _haTempRange.TryGetValue(device.ID, out var r) ? r : null;

            public override bool SupportsAction(DeviceItem device, DeviceAction action)
            {
                if (!TryGetAction(device, action, out var a)) return false;
                var function = GetFunction(device);
                bool matches = action switch
                {
                    DeviceAction.MediaPrevious or DeviceAction.MediaNext or (>= DeviceAction.MediaPlayPause and <= DeviceAction.MediaVolumeDown) => function == DeviceFunction.MediaPlayer,
                    >= DeviceAction.VacuumStart and <= DeviceAction.VacuumSpot => IsRobot(function),
                    DeviceAction.LockOpen => function == DeviceFunction.Lock,
                    _ => function == DeviceFunction.AlarmPanel
                };
                return matches && (a.Feature == 0 || HasFeature(device.ID, a.Feature));
            }

            public override bool ActionRequiresCode(DeviceItem device, DeviceAction action) =>
                TryGetAction(device, action, out var a) && AlarmRequiresCode(device.ID, a.Service);

            public override void RunAction(DeviceItem device, DeviceAction action, string? code = null)
            {
                if (!TryGetAction(device, action, out var a)) return;
                if (action == DeviceAction.MediaMute)
                {
                    bool mute = !(_haMuted.TryGetValue(device.ID, out var m) && m);
                    _haMuted[device.ID] = mute;
                    CallHomeAssistantAction(device.ID, a.Service, new Dictionary<string, object> { ["is_volume_muted"] = mute });
                    return;
                }
                CallHomeAssistantAction(device.ID, a.Service,
                    string.IsNullOrEmpty(code) ? null : new Dictionary<string, object> { ["code"] = code });
            }

            public override bool IsAlarmArmedHome(DeviceItem device) =>
                _haLastState.TryGetValue(device.ID, out var s) && s == "armed_home";

            public override DeviceAction GetAlarmLastArmAction(DeviceItem device) =>
                _haAlarmLastArm.TryGetValue(device.ID, out var svc)
                    ? Actions.FirstOrDefault(x => x.Value.Service == svc, new(DeviceAction.AlarmArmAway, default)).Key
                    : DeviceAction.AlarmArmAway;

            public override bool SupportsEffects(DeviceItem device) =>
                device.IsColorOrCtLight || device.SourceMetadata.ContainsKey(SourceMetadataKeys.EffectList);
            public override bool SupportsCustomEffects(DeviceItem device) => device.IsColorOrCtLight;
            public override string GetPresetSourceName(DeviceItem device) => "Home Assistant";

            private static string[] GetEffectList(DeviceItem d) =>
                d.SourceMetadata.GetValue(SourceMetadataKeys.EffectList)?
                    .Split('|', StringSplitOptions.RemoveEmptyEntries) ?? [];

            public override List<SimpleSelectionBoxItem> GetNativeEffects(DeviceItem device) =>
                GetEffectList(device).Select((n, i) => new SimpleSelectionBoxItem(i, n, key: n)).ToList();

            public override bool ApplyNativeEffect(DeviceItem device, SimpleSelectionBoxItem effect)
            {
                if (!GetEffectList(device).Contains(effect.Title, StringComparer.OrdinalIgnoreCase)) return false;
                SetHomeAssistantEffect(device, effect.Title);
                NotifyItemUpdated(device.ID);
                return false;
            }
        }

        private sealed class MatterCapabilities : DeviceCapabilityProvider
        {
            public override string GetSourceDisplayName(DeviceItem device) => "Matter";
            public override bool CanShareDevice(DeviceItem device) => true;
            public override DeviceFunction GetFunction(DeviceItem device) =>
                IsMatterFan(device) ? DeviceFunction.Fan
                : device.Type == DeviceType.TRV && _matterModes.ContainsKey(device.ID) ? DeviceFunction.Climate
                : base.GetFunction(device);

            public override (int Value, int Min, int Max)? GetLevel(DeviceItem device) =>
                IsMatterFan(device) ? (GetMatterFanPercent(device.ID), 0, 100) : null;

            public override void SetLevel(DeviceItem device, int value)
            {
                if (IsMatterFan(device)) SetMatterFanPercent(device.ID, value);
            }

            public override (string Current, string[] Modes)? GetModes(DeviceItem device) =>
                _matterModes.TryGetValue(device.ID, out var m) && m.Modes.Length > 1 ? m : null;

            public override void SetMode(DeviceItem device, string mode)
            {
                if (!_matterModes.TryGetValue(device.ID, out var m)) return;
                _matterModes[device.ID] = (mode, m.Modes);
                SetMatterSystemMode(device, mode);
            }

            public override bool CanStopCover(DeviceItem device) => true;

            public override void StopCover(DeviceItem device) => RunDetached(async () =>
            {
                var address = MatterAddress(device);
                if (address is null) return;
                foreach (var epId in MatterEndpointIds(device))
                    await Matter.MatterService.Controller.ExecuteAsync(device.MatterNodeId, address, epId, async ep =>
                    {
                        await ep.StopCoverAsync().ConfigureAwait(false);
                        return true;
                    }).ConfigureAwait(false);
            });

            public override (float Min, float Max)? GetTargetTemperatureRange(DeviceItem device) =>
                _matterTempRange.TryGetValue(device.ID, out var r) ? r : null;

            public override bool SupportsEffects(DeviceItem device) => device.Type is DeviceType.LightRGB or DeviceType.LightRGBCT;
            public override bool SupportsCustomEffects(DeviceItem device) => true;

            public override List<DeviceItem>? GetEffectZones(DeviceItem device)
            {
                if (string.IsNullOrEmpty(device.MatterLinkedEndpoints)) return null;
                var result = new List<DeviceItem>();
                int zone = 0;
                foreach (var epId in MatterEndpointIds(device))
                {
                    result.Add(new DeviceItem(device.Identifier + "#seg" + zone, device.NetworkName, device.NetworkAddress, device.MACAddress, device.Label, device.Category,
                        zone, false, 0, false, 0, false, false, true, device.LightColor, device.LightBrightness)
                    {
                        SourceType = device.SourceType,
                        Type = device.Type,
                        SegmentIndex = zone,
                        ParentId = device.ID,
                        Parent = device,
                        MatterNodeId = device.MatterNodeId,
                        MatterFabricId = device.MatterFabricId,
                        MatterPort = device.MatterPort,
                        MatterEndpointId = epId,
                        MatterColorCapabilities = device.MatterColorCapabilities
                    });
                    zone++;
                }
                return result;
            }
        }

        private sealed class ShellyCapabilities : DeviceCapabilityProvider
        {
            public override bool CanStopCover(DeviceItem device) => true;

            public override void StopCover(DeviceItem device) => RunDetached(async () =>
            {
                int id = device.ShellyOutputChannel >= 0 ? device.ShellyOutputChannel : 0;
                string url = device.ShellyGen >= 2
                    ? $"{device.NetworkAddress}rpc/Cover.Stop?id={id}"
                    : $"{device.NetworkAddress}roller/{id}?go=stop";
                using var resp = await _sharedHttpClient.GetAsync(url).ConfigureAwait(false);
            });

            public override bool SupportsGroupEffects(DeviceItem device) => false;
            public override string GetSourceDisplayName(DeviceItem device) =>
                device.SourceType == DeviceSourceType.ShellyBluetooth ? "Shelly (Bluetooth)" : "Shelly";
        }

        private sealed class WledCapabilities : DeviceCapabilityProvider
        {
            public override bool SupportsColor(DeviceItem device) => true;
            public override bool SupportsEffects(DeviceItem device) => true;
            public override bool SupportsGroupEffects(DeviceItem device) => true;
            public override bool SupportsSegments(DeviceItem device) => true;
            public override string GetSourceDisplayName(DeviceItem device) => "WLED";
            public override bool SupportsColorPresets(DeviceItem device) => true;
            public override bool HasOwnPresetList(DeviceItem device) => true;
            public override string GetPresetSourceName(DeviceItem device) => "WLED";
            public override void StopNativeEffect(DeviceItem device) => SetEffect(device.ID, 0);
            public override bool ResetNativeEffectOnStop(DeviceItem device) => true;
            public override List<SimpleSelectionBoxItem> GetNativeEffects(DeviceItem device) =>
                new Launcher21.Layout.AppSettingValues().GetWLEDEffectSelectionBoxList();
            public override bool ApplyNativeEffect(DeviceItem device, SimpleSelectionBoxItem effect)
            {
                SetEffect(device.ID, effect.ID);
                return effect.ID != 0;
            }

            public override async Task<EffectSegmentLayout?> GetEffectSegmentLayoutAsync(DeviceItem device)
            {
                string baseUrl = device.NetworkAddress.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? device.NetworkAddress.TrimEnd('/')
                    : $"http://{device.NetworkAddress}";
                var ids = new List<int>();
                try
                {
                    string text = await _sharedHttpClient.GetStringAsync($"{baseUrl}/json/state").ConfigureAwait(false);
                    using var doc = System.Text.Json.JsonDocument.Parse(text);
                    if (doc.RootElement.TryGetProperty("seg", out var segs) && segs.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        int index = 0;
                        foreach (var seg in segs.EnumerateArray())
                        {
                            int id = seg.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out var v) ? v : index;
                            index++;
                            bool hasLength = seg.TryGetProperty("start", out var st) && seg.TryGetProperty("stop", out var sp)
                                ? sp.GetInt32() > st.GetInt32()
                                : true;
                            if (hasLength) ids.Add(id);
                        }
                    }
                }
                catch (Exception) { return null; }

                int pixels = 0;
                if (ids.Count <= 1)
                {
                    try
                    {
                        string text = await _sharedHttpClient.GetStringAsync($"{baseUrl}/json/info").ConfigureAwait(false);
                        using var doc = System.Text.Json.JsonDocument.Parse(text);
                        if (doc.RootElement.TryGetProperty("leds", out var leds) && leds.TryGetProperty("count", out var c) && c.TryGetInt32(out var n))
                            pixels = n;
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                return new EffectSegmentLayout(ids, pixels);
            }
        }

        private sealed class WizCapabilities : DeviceCapabilityProvider
        {
            public override string GetSourceDisplayName(DeviceItem device) => "WiZ";
            public override bool SupportsEffects(DeviceItem device) => true;
            public override void StopNativeEffect(DeviceItem device) => StopWizScene(device);
            public override string GetPresetSourceName(DeviceItem device) => "WiZ";
            public override List<SimpleSelectionBoxItem> GetNativeEffects(DeviceItem device) =>
                WizScenes.Where(s => SupportsWizScene(device, s.Id))
                    .Select(s => new SimpleSelectionBoxItem(s.Id, s.Name, key: s.Id.ToString())).ToList();
            public override bool ApplyNativeEffect(DeviceItem device, SimpleSelectionBoxItem effect)
            {
                SetWizScene(device, effect.ID);
                return true;
            }
        }

        private sealed class GoveeCapabilities(bool lan) : DeviceCapabilityProvider
        {
            public override string GetSourceDisplayName(DeviceItem device) => lan ? "Govee (LAN)" : "Govee (Bluetooth)";
            public override bool SupportsEffects(DeviceItem device) => true;
            public override bool SupportsSegments(DeviceItem device) => true;
            public override int GetEffectSegmentCount(DeviceItem device) => GoveeBle.GetSegmentCount(device);
            public override bool SupportsLightTypeSelection(DeviceItem device) => lan;
            public override bool CanControlOffline(DeviceItem device) => true;
        }

        private sealed class HueCapabilities : DeviceCapabilityProvider
        {
            public override string GetSourceDisplayName(DeviceItem device) => "Philips Hue";
            public override bool SupportsColorPresets(DeviceItem device) => true;
            public override bool SupportsEffects(DeviceItem device) => device.IsColorOrCtLight;
            public override bool SupportsGroupEffects(DeviceItem device) => false;
            public override Task<List<DevicePreset>>? LoadPresets(DeviceItem device, bool forceRefresh) =>
                GetHueScenesAsPresets(device, forceRefresh);
            public override bool IsPresetForDevice(DeviceItem device, DevicePreset preset) =>
                preset.MemberIds.Count == 0 || string.IsNullOrEmpty(device.HueLightId) || preset.MemberIds.Contains(device.HueLightId);
            public override bool SupportsDynamicPresets(DeviceItem device) => true;
            public override string GetPresetSourceName(DeviceItem device) => "Hue";
            public override Task<Dictionary<string, string>> GetPresetGroupNamesAsync(DeviceItem device) => GetHueGroupNamesAsync(device);
            public override bool SupportsCustomEffects(DeviceItem device) => true;
            public override bool NeedsEffectRefresh(DeviceItem device) =>
                device.Presets.Count == 0 || device.Presets.All(p => p.MemberIds.Count == 0);

            private bool IsDynamicScene(DeviceItem device, DevicePreset p) => p.IsDynamic && IsPresetForDevice(device, p);

            public override List<SimpleSelectionBoxItem> GetNativeEffects(DeviceItem device) =>
                device.Presets.Where(p => IsDynamicScene(device, p))
                    .Select((p, i) => new SimpleSelectionBoxItem(i, p.Name, key: p.Name)).ToList();

            public override bool ApplyNativeEffect(DeviceItem device, SimpleSelectionBoxItem effect)
            {
                var preset = device.Presets.FirstOrDefault(p => IsDynamicScene(device, p)
                    && string.Equals(p.Name, effect.Title, StringComparison.OrdinalIgnoreCase));
                if (preset == null) return false;
                SetPreset(device.ID, preset.Id);
                return true;
            }

            public override void StopNativeEffect(DeviceItem device)
            {
                var preset = device.Presets.FirstOrDefault(p => p.Id == device.LightPreset && p.IsDynamic && p.SceneId is not null);
                if (preset?.SceneId is null) return;
                _ = DevicesDataPhilipsHue.StopDynamicScene(device, preset.SceneId);
                device.LightPreset = -1;
                NotifyItemUpdated(device.ID);
            }

            public override bool ResetNativeEffectOnStop(DeviceItem device) => true;
        }
    }
}
