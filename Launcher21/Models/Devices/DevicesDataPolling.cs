using System.Net.Http;
using System.Net.Sockets;
using Launcher21.Models;

namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        // Coalesces in-flight pending-command sends per device so the same
        // device cannot spawn a new Task.Run every poll cycle while a previous
        // send is still running.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _pendingSendInFlight = new();

        // Minimum time between two completed polls. Even if multiple callers
        // (DevicesOverview timer, DevicesList timer, MainActivity timerMain) all
        // fire in quick succession, only one poll per interval actually runs.
        private const int MinPollIntervalSeconds = 3;

        // Device tiles currently on screen (reported by the device lists); used by rate limited cloud sources
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _visibleDevices = new(StringComparer.Ordinal);

        public static bool IsDeviceVisible(string deviceId) => _visibleDevices.ContainsKey(deviceId);

        /// <summary>Replaces the set of visible device tiles of one list (owner), e.g. after scrolling or a page change.</summary>
        public static void SetVisibleDevices(string owner, IEnumerable<string> deviceIds)
        {
            var ids = deviceIds.ToHashSet(StringComparer.Ordinal);
            lock (_visibleOwners)
            {
                _visibleOwners[owner] = ids;
                var all = _visibleOwners.Values.SelectMany(x => x).ToHashSet(StringComparer.Ordinal);
                var added = all.Where(id => !_visibleDevices.ContainsKey(id)).ToList();
                foreach (var id in _visibleDevices.Keys.Where(id => !all.Contains(id)).ToList()) _visibleDevices.TryRemove(id, out _);
                foreach (var id in added) _visibleDevices[id] = 0;
                if (added.Count > 0) OnDevicesBecameVisible(added);
            }
        }

        private static readonly Dictionary<string, HashSet<string>> _visibleOwners = new(StringComparer.Ordinal);

        public static Task PollAllDevices() => PollAllDevices(false);

        private static bool IsPollingRunning()
        {
            lock (_pollingLock) return _pollingRunning;
        }

        public static async Task PollAllDevices(bool force)
        {
            try
            {
                // Status is kept current in the background, independent of page visibility.
                if (!_isInitialized)
                {
                    return;
                }

                // ? NEW: Skip polling if user is interacting with SeekBars
                if (UserIsInteracting)
                {
                    return;
                }

                // ? NEW: Skip polling if paused by dialog
                lock (_pollingPauseLock)
                {
                    if (_pollingPaused)
                    {
                        return;
                    }
                }

                // ? NEW: Skip polling if discovery is running
                lock (_discoveryLock)
                {
                    if (_discoveryRunning)
                    {
                        return;
                    }
                }

                lock (_pollingLock)
                {
                    if (_pollingRunning)
                    {
                        // Watchdog: if the poll has been "running" for >30s something
                        // got stuck (swallowed exception bypassing finally). Force-reset.
                        var timeSinceLastPoll = DateTime.Now - _lastPollTime;
                        if (timeSinceLastPoll.TotalSeconds > 30)
                        {
                            _pollingRunning = false;
                        }
                        else
                        {
                            return;
                        }
                    }

                    // Throttle: don't start a new poll if the last one finished
                    // less than MinPollIntervalSeconds ago. Multiple callers
                    // (Overview 5s timer, List 10s timer, MainActivity 30min init)
                    // can all arrive here; we only let one through per interval.
                    if (!force && (DateTime.Now - _lastPollTime).TotalSeconds < MinPollIntervalSeconds)
                    {
                        return;
                    }

                    _pollingRunning = true;
                    _lastPollTime = DateTime.Now;
                }

                try
                {

                    string? currentSSID = GetCurrentSSID();
                    bool networkAvailable = IsLocalNetworkAvailable();

                    // ? FIX: If no network is available at all, abort polling
                    // BUT: If network IS available (e.g. Ethernet), continue even without SSID
                    if (!networkAvailable)
                    {
                        // Network completely lost - devices of the active location stay visible (offline)
                        if (_wifiDisconnectedTime == DateTime.MaxValue)
                        {
                            _wifiDisconnectedTime = DateTime.Now;
                            MarkAllDevicesOffline();
                            _mainHandler.Post(() => NetworkChanged?.Invoke(null, null));
                        }
                        // Remote-capable devices (cloud sources, Shelly via Shelly Cloud) keep being polled
                    }
                    else
                        _wifiDisconnectedTime = DateTime.MaxValue;

                    if (networkAvailable && !string.Equals(_lastKnownSSID, currentSSID, StringComparison.OrdinalIgnoreCase))
                    {
                        _lastKnownSSID = currentSSID;
                        _mainHandler.Post(() => NetworkChanged?.Invoke(null, currentSSID));

                        // Auto-switch to the location linked with the new WLAN (reload runs via ActiveLocationChanged)
                        if (TryAutoSwitchLocation(currentSSID, raiseEvent: true))
                            return;
                    }

                    List<DeviceItem> devicesToPoll;
                    lock (_lockObject)
                    {
                        // ? FIX: Poll ALL devices when network is available, regardless of SSID
                        // Reasons:
                        // - SSID matching can fail due to case sensitivity, whitespace, quotes, etc.
                        // - WiFi network might have been renamed but devices still work
                        // - User might have multiple SSIDs (2.4GHz, 5GHz) for same network
                        // - Devices with wrong/empty SSID should still be detected if reachable
                        // SSID filtering only happens when LOADING from persistence, not when polling
                        devicesToPoll = _devices
                            .Where(x => DeviceCategoryNames.IsValid(x.Category) && !x.Hide
                                && (networkAvailable || IsRemoteReachable(x)))
                            .ToList();
                    }

                    if (devicesToPoll.Count == 0)
                    {
                        return;
                    }


                    using var semaphore = new SemaphoreSlim(5, 5);
                    using var cts = new CancellationTokenSource(20000);

                    var tasks = devicesToPoll.Select(async device =>
                    {
                        if (cts.Token.IsCancellationRequested) return;

                        bool acquired = false;
                        try
                        {
                            await semaphore.WaitAsync(cts.Token).ConfigureAwait(false);
                            acquired = true;
                            await PollSingleDeviceStatus(device, cts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                        }
                        finally
                        {
                            if (acquired)
                            {
                                try
                                {
                                    semaphore.Release();
                                }
                                catch (ObjectDisposedException) { /* Safe to ignore if semaphore disposed */ }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            }
                        }
                    });

                    try
                    {
                        // ? FIX: Don't use WaitAsync on the WhenAll task.
                        // The CTS timeout will cancel the individual tasks via the token, 
                        // so WhenAll will complete naturally. 
                        // Using WaitAsync caused the method to exit and dispose 'semaphore' 
                        // while tasks were still running (and trying to Release it).
                        await Task.WhenAll(tasks).ConfigureAwait(false);

                        lock (_pollingLock)
                        {
                            _lastSuccessfulPoll = DateTime.Now;
                            _consecutiveFailures = 0;
                        }
                        
                        // Notify UI that a complete poll cycle finished
                        _mainHandler.Post(() => PollCycleCompleted?.Invoke(null, EventArgs.Empty));
                    }
                    catch (OperationCanceledException)
                    {
                        lock (_pollingLock)
                        {
                            _consecutiveFailures++;
                        }
                    }
                }
                catch (Exception)
                {
                    lock (_pollingLock)
                    {
                        _consecutiveFailures++;
                    }
                }
                finally
                {
                    lock (_pollingLock)
                    {
                        _pollingRunning = false;
                    }
                }
            }
            catch (Exception)
            {
                lock (_pollingLock)
                {
                    _pollingRunning = false;
                }
            }
        }

        /// <summary>
        /// Helper method to determine if a device should be marked offline on communication failure.
        /// Sensors and climate devices (TRV) are excluded because they may be sleeping (battery-powered).
        /// Devices with IgnoreConnectionStatus=true are kept online when matching WiFi is available.
        /// </summary>
        private static bool ShouldMarkDeviceOffline(DeviceItem device)
        {
            if (DeviceCategoryNames.IsBatteryPowered(device))
                return false;

            // ? NEW: If IgnoreConnectionStatus is set, keep device online when matching WiFi is available
            if (IsIgnoreConnectionStatusActive(device))
                return false;

            return true;
        }

        /// <summary>
        /// Sets a device offline (reported offline by its source) unless IgnoreConnectionStatus is active.
        /// Returns true if the online state changed. Caller must hold _lockObject.
        /// </summary>
        private static bool SetOfflineUnlessIgnored(DeviceItem device)
        {
            if (IsIgnoreConnectionStatusActive(device))
            {
                if (device.IsOnline) return false;
                device.IsOnline = true;
                return true;
            }
            bool changed = device.IsOnline;
            device.IsOnline = false;
            return changed;
        }

        /// <summary>
        /// Checks if device has IgnoreConnectionStatus enabled and current WiFi matches.
        /// </summary>
        internal static bool IsIgnoreConnectionStatusActive(DeviceItem device)
        {
            if (!device.IgnoreConnectionStatus)
                return false;

            // Cloud devices are reachable from everywhere; no WLAN binding needed
            if (string.IsNullOrEmpty(device.WifiSSID))
                return !string.IsNullOrEmpty(device.SourceConnectionId);

            var currentSSID = Helpers.WifiHelper.GetCurrentSSID();
            return string.Equals(currentSSID, device.WifiSSID, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Ensures a device with IgnoreConnectionStatus is marked online when WiFi matches.
        /// Call this after a failed poll to force the device online despite communication failure.
        /// </summary>
        private static void EnsureOnlineIfIgnored(DeviceItem device)
        {
            if (!IsIgnoreConnectionStatusActive(device) || device.IsOnline)
                return;

            bool stateChanged = false;
            string deviceId;

            lock (_lockObject)
            {
                stateChanged = MarkDeviceOnlineInternal(device);
                deviceId = device.ID;
            }

            if (stateChanged)
            {
                try { ItemUpdated?.Invoke(null, deviceId); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        /// <summary>
        /// Immediately applies the IgnoreConnectionStatus setting for a device:
        /// if the flag is set and the current WiFi matches, the device is marked online right away
        /// without waiting for the next poll cycle.
        /// </summary>
        public static void ApplyIgnoreConnectionStatusImmediate(string deviceId)
        {
            DeviceItem? device;
            lock (_lockObject)
            {
                device = _devices.Find(d => d.ID == deviceId);
            }
            if (device != null)
                EnsureOnlineIfIgnored(device);
        }

        /// <summary>
        /// Immediately reverts the IgnoreConnectionStatus removal for a device:
        /// marks the device offline right away so the UI reflects the change without waiting
        /// for the next poll cycle. PollAllDevices will restore online if the device is reachable.
        /// </summary>
        public static void RevertIgnoreConnectionStatusImmediate(string deviceId)
        {
            DeviceItem? device;
            lock (_lockObject)
            {
                device = _devices.Find(d => d.ID == deviceId);
            }
            if (device != null)
                MarkDeviceOffline(device, "IgnoreConnectionStatus disabled");
        }

        private static void MarkDeviceOffline(DeviceItem device, string reason)
        {
            bool stateChanged = false;
            string deviceId = "";
            List<string> dependentDeviceIds = [];
            bool sendFailed = reason.Contains("send failed", StringComparison.OrdinalIgnoreCase);
            if (sendFailed) ReportCommandFailed(device.ID);

            lock (_lockObject)
            {
                if (device.IsOnline)
                {
                    device.IsOnline = false;
                    stateChanged = true;
                    deviceId = device.ID;
                    
                    // Also mark dependent BT sensors as offline (sensors connected via this gateway)
                    // Match by ID or MACAddress (case-insensitive) since ConnectedViaDeviceId might be either
                    foreach (var dependentDevice in _devices.Where(d =>
                        !string.IsNullOrEmpty(d.ConnectedViaDeviceId) &&
                        d.IsOnline &&
                        (string.Equals(d.ConnectedViaDeviceId, device.ID, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(d.ConnectedViaDeviceId, device.MACAddress, StringComparison.OrdinalIgnoreCase))))
                    {
                        dependentDevice.IsOnline = false;
                        dependentDeviceIds.Add(dependentDevice.ID);
                    }
                }
            }

            if (stateChanged && !string.IsNullOrEmpty(deviceId))
            {
                _mainHandler.Post(() =>
                {
                    try
                    {
                        ItemUpdated?.Invoke(null, deviceId);
                        
                        // Fire events for dependent BT sensors
                        foreach (var depId in dependentDeviceIds)
                        {
                            ItemUpdated?.Invoke(null, depId);
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
            else if (sendFailed)
            {
                string failedId = device.ID;
                _mainHandler.Post(() =>
                {
                    try { ItemUpdated?.Invoke(null, failedId); }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }
        }

        /// <summary>
        /// Marks a device as online and also marks dependent BT sensors as online.
        /// Returns true if state changed (device was offline before).
        /// Must be called INSIDE _lockObject lock.
        /// </summary>
        private static bool MarkDeviceOnlineInternal(DeviceItem device, List<string>? dependentDeviceIds = null)
        {
            if (device.IsOnline) return false;
            
            device.IsOnline = true;
            
            // Also mark dependent BT sensors as online (sensors connected via this gateway)
            // Match by ID or MACAddress (case-insensitive) since ConnectedViaDeviceId might be either
            if (dependentDeviceIds != null)
            {
                foreach (var dependentDevice in _devices.Where(d => 
                    !string.IsNullOrEmpty(d.ConnectedViaDeviceId) && 
                    !d.IsOnline &&
                    (string.Equals(d.ConnectedViaDeviceId, device.ID, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(d.ConnectedViaDeviceId, device.MACAddress, StringComparison.OrdinalIgnoreCase))))
                {
                    dependentDevice.IsOnline = true;
                    dependentDeviceIds.Add(dependentDevice.ID);
                }
            }
            
            return true;
        }

        // Adaptive polling: unchanged online devices are polled less often, offline devices rarely
        private const int PollBackoffMaxSeconds = 60;
        private const int OfflinePollIntervalSeconds = 60;
        private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime NextDue, int IntervalSeconds)> _pollBackoff = new();

        private static bool IsPollDue(string deviceId) =>
            !_pollBackoff.TryGetValue(deviceId, out var entry) || DateTime.UtcNow >= entry.NextDue;

        /// <summary>Forces the device to be polled with the base interval again (e.g. after a user action).</summary>
        internal static void ResetPollBackoff(string deviceId) => _pollBackoff.TryRemove(deviceId, out _);

        private static void ResetAllPollBackoff() => _pollBackoff.Clear();

        private static void SchedulePollBackoff(DeviceItem device, bool changed)
        {
            int interval;
            if (!device.IsOnline)
                // Solar producers wake up in the morning: detect them quickly
                interval = device.IsSolarProducer ? 20 : OfflinePollIntervalSeconds;
            else if (changed || !_pollBackoff.TryGetValue(device.ID, out var prev))
                interval = StatusPollingIntervalSeconds;
            else
                interval = Math.Min(Math.Max(prev.IntervalSeconds, StatusPollingIntervalSeconds) * 2, PollBackoffMaxSeconds);

            // Subtract a little slack so the device is due in the poll cycle closest to the target time
            _pollBackoff[device.ID] = (DateTime.UtcNow.AddSeconds(interval - 1), interval);
        }

        private static string GetPollStateSignature(DeviceItem device)
        {
            lock (_lockObject)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append(device.IsOnline).Append('|').Append(device.On).Append('|')
                  .Append(device.LightBrightness).Append('|').Append(device.CoverPosition);
                if (device.Sensors != null)
                    foreach (var s in device.Sensors)
                        sb.Append('|').Append(s.Value);
                return sb.ToString();
            }
        }

        private static async Task PollSingleDeviceStatus(DeviceItem device, CancellationToken parentToken = default)
        {
            try
            {
                // ? NEW: Skip polling if an update (user action) is in progress for this device to avoid network contention
                if (_updateRunning.TryGetValue(device.ID, out bool updating) && updating)
                {
                    ResetPollBackoff(device.ID);
                    return;
                }

                if (device.CommunicationRunning)
                {
                    ResetPollBackoff(device.ID);
                    return;
                }

                if (!IsPollDue(device.ID))
                    return;

                var provider = GetProvider(device);
                using var localCts = new CancellationTokenSource(provider is { RequiresLocalNetwork: false } ? CloudPollingTimeoutMs : StatusPollingTimeoutMs);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(localCts.Token, parentToken);

                if (provider is not null)
                {
                    string before = GetPollStateSignature(device);
                    bool succeeded = false;
                    try
                    {
                        if (provider.SupportsPush)
                            await provider.StartPushAsync(device, linkedCts.Token);
                        await provider.PollAsync(device, linkedCts.Token);
                        succeeded = true;
                        device.Log(() =>
                        {
                            var context = Android.App.Application.Context;
                            string message = context.GetString(Resource.String.DeviceLogPoll, provider.SourceType.ToString(),
                                device.IsOnline ? "online" : "offline", device.On.ToString());
                            if (!string.IsNullOrEmpty(device.SensorValue))
                                message += ", " + context.GetString(Resource.String.DeviceLogPollValue, device.SensorValue);
                            if (device.IsStateUnknown)
                                message += " (" + context.GetString(Resource.String.DeviceLogUnconfirmed) + ")";
                            return message;
                        });
                    }
                    catch (Exception ex)
                    {
                        device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogPollFailed,
                            provider.SourceType.ToString(), ex.GetType().Name, ex.Message));
                        throw;
                    }
                    finally
                    {
                        // A failed poll of a still-online device must be retried quickly so outages are detected without delay
                        if (!succeeded && device.IsOnline)
                            ResetPollBackoff(device.ID);
                        else
                            SchedulePollBackoff(device, before != GetPollStateSignature(device));
                    }
                }
            }
            catch (OperationCanceledException) when (!parentToken.IsCancellationRequested)
            {
                // Local timeout (device did not respond in time) – not a parent cancellation.
                if (ShouldMarkDeviceOffline(device))
                    MarkDeviceOffline(device, "Timeout");
                else
                    EnsureOnlineIfIgnored(device);
            }
            catch (HttpRequestException ex)
            {
                if (ShouldMarkDeviceOffline(device))
                    MarkDeviceOffline(device, $"Network error: {ex.Message}");
                else
                    EnsureOnlineIfIgnored(device);
            }
            catch (SocketException ex)
            {
                if (ShouldMarkDeviceOffline(device))
                    MarkDeviceOffline(device, $"Socket error: {ex.Message}");
                else
                    EnsureOnlineIfIgnored(device);
            }
            catch (Exception ex)
            {
                if (ShouldMarkDeviceOffline(device))
                    MarkDeviceOffline(device, $"Error: {ex.Message}");
                else
                    EnsureOnlineIfIgnored(device);
            }
        }

        private static async Task PollWLEDDevice(DeviceItem device, CancellationToken token)
        {
            if (CanSkipPollForPush(_wledSockets, device.NetworkAddress, device)) return;
            var client = GetWLedClient(device.NetworkAddress);
            var response = await client.Get().WaitAsync(token);

            // Discard stale response if user update started during polling
            if (IsDeviceUpdating(device.ID))
            {
                return;
            }

            bool stateChanged = false;

            lock (_lockObject)
            {
                stateChanged = MarkDeviceOnlineInternal(device);

                // ? FIX: Update DeviceType when polling (in case it was loaded from persistence with Unknown type)
                if (device.Type == DeviceType.Unknown || device.Type == DeviceType.Light)
                {
                    var correctType = (int)response.Information.Leds.LightCapabilities switch
                    {
                        0 => DeviceType.LightWhite,
                        1 => DeviceType.LightRGB,
                        2 => DeviceType.LightCT,      // CCT strip: adjustable color temperature
                        3 => DeviceType.LightRGBW,
                        _ => DeviceType.Light
                    };
                    
                    if (device.Type != correctType)
                    {
                        device.Type = correctType;
                        stateChanged = true;
                    }
                }

                // ? FIX: Check again inside lock - update might have started while waiting for lock
                if (IsDeviceUpdating(device.ID))
                {
                    // Still fire event if type changed
                    if (stateChanged)
                    {
                        var deviceId = device.ID;
                        _mainHandler.Post(() =>
                        {
                            try { ItemUpdated?.Invoke(null, deviceId); }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        });
                    }
                    return;
                }

                if (device.On != response.State.On)
                {
                    device.On = response.State.On;
                    if (!device.On) LightEffectEngine.StopEffect(new List<DeviceItem> { device });
                    stateChanged = true;
                }


                if (device.LightBrightness != response.State.Brightness && !LightEffectEngine.IsEffectActiveFor(device))
                {
                    // Map WLED
                    // WLED 0 ? 1 (minimum), WLED 255 ? 254 (maximum)
                    byte wledBrightness = response.State.Brightness;
                    byte convertedBrightness = wledBrightness == 0 ? (byte)1 : (byte)Math.Min((int)wledBrightness, 254);
                    device.LightBrightness = convertedBrightness;
                    stateChanged = true;
                }

                if (device.LightPreset != (response.State.PresetId ?? -1))
                {
                    device.LightPreset = response.State.PresetId ?? -1;
                    stateChanged = true;
                }

                if ((response.State.PresetId ?? -1) <= 0 && response.State.Segments != null && response.State.Segments.Any())
                {
                    /* 
                       Existing code was inverted (writing to response instead of reading from it).
                       Now correctly reading state from the first segment to update the device.
                    */
                    var segment = response.State.Segments[0];

                    // Update Effect
                    if (device.LightEffect != segment.EffectId)
                    {
                        device.LightEffect = segment.EffectId;
                        stateChanged = true;
                    }

                    // Update Colors – SegmentColors uses Kevsoft.WLED.Color structs (R,G,B,W)
                    if (segment.Colors != null)
                    {
                        // Primary Color
                        var wledPrimary = segment.Colors.Primary;
                        var newColor = Android.Graphics.Color.Rgb(wledPrimary.R, wledPrimary.G, wledPrimary.B);
                        int w = wledPrimary.W ?? 0;

                        if (device.LightColor.ToArgb() != newColor.ToArgb())
                        {
                            device.LightColor = newColor;
                            stateChanged = true;
                        }
                        if (device.LightWhiteIntensity != w)
                        {
                            device.LightWhiteIntensity = w;
                            stateChanged = true;
                        }

                        // Secondary Color
                        var wledSecondary = segment.Colors.Secondary;
                        if (wledSecondary.HasValue)
                        {
                            var newSecColor = Android.Graphics.Color.Rgb(wledSecondary.Value.R, wledSecondary.Value.G, wledSecondary.Value.B);
                            int wSec = wledSecondary.Value.W ?? 0;

                            if (device.LightSecondaryColor.ToArgb() != newSecColor.ToArgb())
                            {
                                device.LightSecondaryColor = newSecColor;
                                stateChanged = true;
                            }
                            if (device.LightSecondaryWhiteIntensity != wSec)
                            {
                                device.LightSecondaryWhiteIntensity = wSec;
                                stateChanged = true;
                            }
                        }
                    }
                }
            }

            if (stateChanged)
            {
                var deviceId = device.ID;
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

        /// <summary>
        /// Polls a Bluetooth sensor device via its gateway Shelly device.
        /// Also handles gateway switching if the BT device is now connected via a different gateway.
        /// </summary>
        /// <summary>Compact snapshot of all sensor values/flags to detect tile-relevant changes.</summary>
        private static string SensorSignature(List<SensorItem>? sensors) =>
            sensors is null ? string.Empty
                : string.Join('|', sensors.Select(s => $"{s.Id}:{s.Type}={s.Value}{(s.IsUnknown ? "?" : "")}{(s.IsDefaultSensor ? "*" : "")}{(s.ShowOnDeviceTile ? "b" : "")}"));

        private static async Task PollBluetoothDevice(DeviceItem device, CancellationToken token)
        {
            // BT devices need a gateway to communicate - use the stored NetworkAddress (gateway IP)
            string gatewayAddress = device.NetworkAddress;
            
            if (string.IsNullOrEmpty(gatewayAddress))
            {
                return;
            }
            
            // Check if gateway is online first - if gateway is offline, mark BT sensor as offline too
            DeviceItem? gatewayDevice = null;
            lock (_lockObject)
            {
                gatewayDevice = _devices.Find(d => 
                    d.NetworkAddress == gatewayAddress && 
                    d.SourceType == DeviceSourceType.Shelly);
            }
            
            if (gatewayDevice != null && !gatewayDevice.IsOnline)
            {
                // Gateway is offline - mark BT sensor as offline too
                bool wasOnline;
                lock (_lockObject)
                {
                    wasOnline = device.IsOnline;
                    if (wasOnline)
                    {
                        device.IsOnline = false;
                    }
                }
                
                if (wasOnline)
                {
                    _mainHandler.Post(() =>
                    {
                        try { ItemUpdated?.Invoke(null, device.ID); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
                return;
            }

            // Skip HTTP poll if the WS connection already delivered a fresh update for this BLE device
            if (IsWebSocketFresh(device))
                return;

            try
            {
                // Fetch sensor values from the gateway
                var sensors = await GetBluetoothDeviceSensorsAsync(gatewayAddress, device.MACAddress);
                
                if (sensors.Count == 0)
                {
                    // BT device not found on this gateway - might have switched to another gateway
                    // Try to find it on other gateways
                    var newGateway = await TryFindBluetoothDeviceOnOtherGatewaysAsync(device.MACAddress, gatewayAddress, token);
                    
                    if (newGateway != null)
                    {
                        
                        // Fetch sensors from new gateway
                        sensors = await GetBluetoothDeviceSensorsAsync(newGateway, device.MACAddress);
                        
                        // Update device with new gateway
                        lock (_lockObject)
                        {
                            device.NetworkAddress = newGateway;
                            // Find the gateway device to get its MAC for ConnectedViaDeviceId
                            var newGatewayDevice = _devices.Find(d => d.NetworkAddress == newGateway && d.SourceType == DeviceSourceType.Shelly);
                            if (newGatewayDevice != null)
                            {
                                device.ConnectedViaDeviceId = newGatewayDevice.MACAddress;
                            }
                            _saveRequired = true;
                        }
                    }
                    else
                    {
                        // BT device not found on any gateway - it might be out of range or sleeping
                        device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogGatewayNotFound));
                        return;
                    }
                }
                
                if (sensors.Count == 0)
                    return;
                
                // Discard stale response if user update started during polling
                if (IsDeviceUpdating(device.ID))
                {
                    return;
                }
                
                bool stateChanged = false;
                
                lock (_lockObject)
                {
                    string sensorsBefore = SensorSignature(device.Sensors);
                    // Correct sensor types based on device type
                    DevicesShellyBTParser.CorrectSensorTypesForDevice(sensors, device.Type);
                    
                    // ? FIX: Merge sensor configs to preserve user settings (IsDefaultSensor, warnings, etc.)
                    MergeSensorConfigs(sensors, device.Sensors ?? [], device.Type);
                    
                    // An unknown gateway value must not discard a value already known (e.g. from Shelly Cloud)
                    for (int i = 0; i < sensors.Count; i++)
                    {
                        if (sensors[i].IsUnknown && device.Sensors?.Find(s => s.Type == sensors[i].Type && !s.IsUnknown) is { } knownSensor)
                            sensors[i] = knownSensor;
                    }

                    // Keep sensors the gateway currently doesn't report (e.g. added from Shelly Cloud), one per type
                    foreach (var old in device.Sensors ?? [])
                    {
                        if (!sensors.Any(s => s.Type == old.Type))
                            sensors.Add(old);
                    }
                    sensors = sensors.GroupBy(s => s.Type).Select(g => g.First()).ToList();
                    // Re-check the default after merging: a battery chosen while the main sensor was missing is replaced
                    EnsureDefaultSensorIsSet(sensors, device.Type);

                    // Update sensors
                    bool wasUnknown = device.HasUnknownValues;
                    device.Sensors = sensors;
                    device.Log(() =>
                    {
                        var context = Android.App.Application.Context;
                        string values = string.Join(", ", sensors.Select(s =>
                            $"{s.Type}={(s.IsUnknown ? "?" : s.Value)} (" +
                            (s.LastUpdated is { } t ? t.ToLocalTime().ToString("G") : context.GetString(Resource.String.DeviceLogNoTimestamp)) + ")"));
                        return context.GetString(Resource.String.DeviceLogGatewayValues, device.NetworkAddress, values);
                    });
                    if (sensors.Max(s => s.LastUpdated) is { } lastUpdated && device.LastReport != lastUpdated.ToLocalTime())
                    {
                        device.LastReport = lastUpdated.ToLocalTime();
                        stateChanged = true;
                    }
                    
                    // ? FIX: Use GetDefaultSensorValue to respect user's DefaultSensor selection
                    string newSensorValue = GetDefaultSensorValue(device, null, device.Type);
                    
                    // NOTE: Don't call FilterPrimarySensorForBadges here - it modifies the sensor list!
                    // The filtering is done in BindSensors() when displaying badges (using IsDefaultSensor flag)

                    // Check if values changed
                    if (device.SetSensorText(newSensorValue, keepRaw: true))
                        stateChanged = true;
                    // Unknown values confirmed with an unchanged text must still redraw the tile
                    if (wasUnknown != device.HasUnknownValues)
                        stateChanged = true;
                    // Badge values, new sensors or a changed main sensor must also redraw the tile
                    if (sensorsBefore != SensorSignature(sensors))
                        stateChanged = true;
                    
                    if (!device.IsOnline)
                    {
                        device.IsOnline = true;
                        stateChanged = true;
                    }
                }
                
                if (stateChanged)
                {
                    string deviceId = device.ID;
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
            catch (OperationCanceledException)
            {
                // Timeout or cancellation - check if gateway is still online
                bool gatewayOffline = false;
                lock (_lockObject)
                {
                    if (gatewayDevice != null)
                        gatewayOffline = !gatewayDevice.IsOnline;
                }
                
                if (gatewayOffline)
                {
                    bool wasOnline;
                    lock (_lockObject)
                    {
                        wasOnline = device.IsOnline;
                        if (wasOnline)
                        {
                            device.IsOnline = false;
                        }
                    }
                    
                    if (wasOnline)
                    {
                        _mainHandler.Post(() =>
                        {
                            try { ItemUpdated?.Invoke(null, device.ID); }
                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        });
                    }
                }
            }
            catch (System.Net.Http.HttpRequestException)
            {

                // Network error - mark BT sensor as offline
                bool wasOnline;
                lock (_lockObject)
                {
                    wasOnline = device.IsOnline;
                    if (wasOnline)
                    {
                        device.IsOnline = false;
                    }
                }
                
                if (wasOnline)
                {
                    _mainHandler.Post(() =>
                    {
                        try { ItemUpdated?.Invoke(null, device.ID); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        /// <summary>
        /// Tries to find a BT device on other Shelly gateways in the network.
        /// Returns the new gateway address if found, null otherwise.
        /// </summary>
        private static async Task<string?> TryFindBluetoothDeviceOnOtherGatewaysAsync(string btMacAddress, string excludeGateway, CancellationToken token)
        {
            List<DeviceItem> potentialGateways;
            
            lock (_lockObject)
            {
                // Find all Gen2+ Shelly devices that could be gateways (excluding the current one)
                potentialGateways = _devices
                    .Where(d => d.SourceType == DeviceSourceType.Shelly && 
                               d.ShellyGen >= 2 && 
                               d.NetworkAddress != excludeGateway &&
                               d.IsOnline)
                    .ToList();
            }
            
            if (potentialGateways.Count == 0)
                return null;
            
            
            foreach (var gateway in potentialGateways)
            {
                if (token.IsCancellationRequested)
                    return null;
                
                try
                {
                    var sensors = await GetBluetoothDeviceSensorsAsync(gateway.NetworkAddress, btMacAddress);
                    
                    if (sensors.Count > 0)
                    {
                        return gateway.NetworkAddress;
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            
            return null;
        }


        // Cache parent device full status during channel polling to avoid duplicate Shelly.GetStatus calls for sibling channels
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Timestamp, DeviceStatus? Status)> _channelParentStatusCache = new();

        /// <summary>
        /// Polls a single relay/switch output channel on a multi-channel Shelly device (e.g., Shelly Uni).
        /// Uses the per-channel Switch.GetStatus (Gen2+) or relay/{id} (Gen1) API.
        /// Also reads full device status (cached) to update sensor values (voltmeter, inputs, etc.).
        /// </summary>
        private static async Task PollShellyOutputChannelDevice(DeviceItem device, CancellationToken token)
        {
            try
            {
                int ch = device.ShellyOutputChannel;
                bool? isOn = null;
                byte? newBrightness = null;

                // Determine if this is a light channel (Dimmer/RGBW) or switch channel
                bool isLightChannel = device.Type == DeviceType.Dimmer || device.Type == DeviceType.LightRGBW || device.Type == DeviceType.Bulb;

                if (device.Type == DeviceType.Cover)
                {
                    var coverStatus = await GetShellyStatus(device.NetworkAddress, device.ShellyGen);
                    if (coverStatus is null || !coverStatus.CoverPositions.TryGetValue(ch, out var chPos))
                    {
                        if (ShouldMarkDeviceOffline(device))
                            MarkDeviceOffline(device, "No cover status response");
                        else
                            EnsureOnlineIfIgnored(device);
                        return;
                    }
                    if (IsDeviceUpdating(device.ID)) return;
                    bool coverChanged;
                    lock (_lockObject)
                    {
                        coverChanged = MarkDeviceOnlineInternal(device);
                        if (device.CoverPosition != chPos || device.On != chPos > 0)
                        {
                            device.CoverPosition = chPos;
                            device.On = chPos > 0;
                            coverChanged = true;
                        }
                    }
                    if (coverChanged) ItemUpdated?.Invoke(null, device.ID);
                    return;
                }

                if (device.ShellyGen >= 2)
                {
                    string method = isLightChannel ? "Light.GetStatus" : "Switch.GetStatus";
                    var url = $"{device.NetworkAddress}rpc/{method}?id={ch}";
                    using var response = await _sharedHttpClient.GetAsync(url, token);
                    if (response.IsSuccessStatusCode)
                    {
                        var json = await response.Content.ReadAsStringAsync(token);
                        using var doc = System.Text.Json.JsonDocument.Parse(json);
                        if (doc.RootElement.TryGetProperty("output", out var output))
                            isOn = output.GetBoolean();
                        else if (doc.RootElement.TryGetProperty("ison", out var ison))
                            isOn = ison.GetBoolean();

                        // Read brightness for light channels
                        if (isLightChannel && doc.RootElement.TryGetProperty("brightness", out var bri) && bri.ValueKind == System.Text.Json.JsonValueKind.Number)
                        {
                            double shellyBri = bri.GetDouble();
                            newBrightness = (byte)System.Math.Clamp((int)System.Math.Round(shellyBri / 100.0 * 253 + 1), 1, 254);
                        }
                    }
                    else if (isLightChannel && device.Type == DeviceType.Dimmer)
                    {
                        // Light.GetStatus failed for a Dimmer-typed channel — device may have been
                        // reconfigured to switch mode. Fall back to Switch.GetStatus and correct the type.
                        var switchUrl = $"{device.NetworkAddress}rpc/Switch.GetStatus?id={ch}";
                        using var switchResponse = await _sharedHttpClient.GetAsync(switchUrl, token);
                        if (switchResponse.IsSuccessStatusCode)
                        {
                            var json = await switchResponse.Content.ReadAsStringAsync(token);
                            using var doc = System.Text.Json.JsonDocument.Parse(json);
                            if (doc.RootElement.TryGetProperty("output", out var output))
                            {
                                isOn = output.GetBoolean();
                                lock (_lockObject)
                                {
                                    device.Type = DeviceType.Switch;
                                    device.Category = "switch";
                                }
                            }
                        }
                    }
                }
                else
                {
                    string endpoint = isLightChannel ? $"light/{ch}" : $"relay/{ch}";
                    var url = $"{device.NetworkAddress}{endpoint}";
                    using var response = await _sharedHttpClient.GetAsync(url, token);
                    if (response.IsSuccessStatusCode)
                    {
                        var json = await response.Content.ReadAsStringAsync(token);
                        using var doc = System.Text.Json.JsonDocument.Parse(json);
                        if (doc.RootElement.TryGetProperty("ison", out var ison))
                            isOn = ison.GetBoolean();

                        // Read brightness for light channels
                        if (isLightChannel && doc.RootElement.TryGetProperty("brightness", out var bri) && bri.ValueKind == System.Text.Json.JsonValueKind.Number)
                        {
                            double shellyBri = bri.GetInt32();
                            newBrightness = (byte)System.Math.Clamp((int)System.Math.Round(shellyBri / 100.0 * 253 + 1), 1, 254);
                        }
                    }
                }

                if (isOn == null)
                {
                    if (ShouldMarkDeviceOffline(device))
                        MarkDeviceOffline(device, "No channel status response");
                    else
                        EnsureOnlineIfIgnored(device);
                    return;
                }

                // ? FIX: Read full device status to update sensor values (voltmeter, inputs, temperature, etc.)
                // Without this, sensor badges on channel tiles become stale after initial discovery.
                DeviceStatus? fullStatus = null;
                if (device.Sensors != null && device.Sensors.Count > 0)
                {
                    try
                    {
                        string cacheKey = device.NetworkAddress;
                        if (_channelParentStatusCache.TryGetValue(cacheKey, out var cached) &&
                            (DateTime.Now - cached.Timestamp).TotalSeconds < 6)
                        {
                            fullStatus = cached.Status;
                        }
                        else
                        {
                            fullStatus = await GetShellyStatus(device.NetworkAddress, device.ShellyGen);
                            _channelParentStatusCache[cacheKey] = (DateTime.Now, fullStatus);
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }

                bool stateChanged = false;
                lock (_lockObject)
                {
                    stateChanged = MarkDeviceOnlineInternal(device);
                    if (device.On != isOn.Value)
                    {
                        device.On = isOn.Value;
                        stateChanged = true;
                    }
                    // ? NEW: Update brightness for light channels
                    if (newBrightness.HasValue && device.LightBrightness != newBrightness.Value)
                    {
                        device.LightBrightness = newBrightness.Value;
                        stateChanged = true;
                    }

                    // ? FIX: Update sensor values from full device status (voltmeter, inputs, temperature, etc.)
                    if (fullStatus?.Sensors != null && device.Sensors != null)
                    {
                        foreach (var existingSensor in device.Sensors)
                        {
                            var freshSensor = fullStatus.Sensors.FirstOrDefault(s => s.Id == existingSensor.Id && s.Type == existingSensor.Type);
                            if (freshSensor != null)
                            {
                                if (existingSensor.Value != freshSensor.Value)
                                {
                                    existingSensor.Value = freshSensor.Value;
                                    stateChanged = true;
                                }
                                if (existingSensor.Unit != freshSensor.Unit)
                                {
                                    existingSensor.Unit = freshSensor.Unit;
                                    stateChanged = true;
                                }
                            }
                        }
                    }

                    // Update SensorValue from default sensor so tile icon reflects current state
                    string newSensorValue = GetDefaultSensorValue(device, null, device.Type);
                    if (device.SetSensorText(newSensorValue, keepRaw: true))
                        stateChanged = true;
                }

                if (stateChanged)
                {
                    string deviceId = device.ID;
                    _mainHandler.Post(() =>
                    {
                        try { ItemUpdated?.Invoke(null, deviceId); }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    });
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (System.Net.Http.HttpRequestException)
            {
                if (ShouldMarkDeviceOffline(device))
                    MarkDeviceOffline(device, "Network error");
                else
                    EnsureOnlineIfIgnored(device);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static async Task PollShellyDevice(DeviceItem device, CancellationToken token)
        {
            // Handle virtual output channel devices (for multi-channel Shelly devices like Shelly Uni)
            if (device.ShellyOutputChannel >= 0)
            {
                // Gen2+ channel devices also benefit from WebSocket push updates
                if (device.ShellyGen >= 2)
                {
                    EnsureShellyWebSocket(device.NetworkAddress);
                    if (IsWebSocketFresh(device))
                        return;
                }
                await PollShellyOutputChannelDevice(device, token);
                return;
            }

            // Gen2+ devices: keep the WebSocket connection alive for real-time push updates.
            // If the WS delivered a fresh update recently, skip the HTTP poll entirely.
            if (device.ShellyGen >= 2)
            {
                EnsureShellyWebSocket(device.NetworkAddress);

                if (IsWebSocketFresh(device))
                    return;
            }

            var status = await GetShellyStatus(device.NetworkAddress, device.ShellyGen);

            if (status is null)
            {
                device.Log(() => Android.App.Application.Context.GetString(Resource.String.DeviceLogNoResponse));
                if (ShouldMarkDeviceOffline(device))
                    MarkDeviceOffline(device, "No status response");
                else
                    EnsureOnlineIfIgnored(device);
                return;
            }

            // ? Discard stale response if user update started during polling
            if (IsDeviceUpdating(device.ID))
            {
                return;
            }

            // ? FIX: Fetch BTHome sensor updates via GetComponents (BTHomeSensor.GetStatus returns empty!)
            // Performed BEFORE lock to allow async operations
            if (device.ShellyGen >= 2)
            {
                var idsToFetch = new HashSet<int>();
                
                // Read current sensors safely to identify ALL BTHome sensors (ID >= 200)
                lock(_lockObject)
                {
                    if (device.Sensors != null)
                    {
                        foreach (var s in device.Sensors)
                        {
                            // ? FIX: Fetch ALL BTHome sensors (ID >= 200) regardless of whether they're in status
                            // Shelly.GetStatus often doesn't return BTHome sensor data at all!
                            if (s.Id >= 200)
                            {
                                idsToFetch.Add(s.Id);
                            }
                        }
                    }
                }
                
                if (idsToFetch.Count > 0)
                {
                    
                    try
                    {
                        // ? FIX: Use GetComponents instead of BTHomeSensor.GetStatus (which returns empty responses)
                        var components = await GetShellyComponents(device.NetworkAddress);
                        
                        if (components != null && components.Count > 0)
                        {
                            foreach (int id in idsToFetch)
                            {
                                // Find the BTHome component with this ID
                                var btComp = components.FirstOrDefault(c => 
                                    (c.Type == "bthomesensor" || c.Key.StartsWith("bthomesensor:", StringComparison.OrdinalIgnoreCase)) 
                                    && GetIdFromKey(c.Key) == id);
                                
                                if (btComp != null && btComp.SensorValue.HasValue && btComp.ObjectId.HasValue)
                                {
                                    var sensorType = btComp.GetSensorType();
                                    var sensorUnit = btComp.GetSensorUnit();
                                    var sensorValue = btComp.SensorValue.Value;
                                    
                                    // Format value based on type
                                    string formattedValue = sensorType switch
                                    {
                                        "Temperature" or "Dewpoint" => sensorValue.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                                        "Humidity" or "Moisture" or "Battery" => sensorValue.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                                        "Voltage" => sensorValue.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                                        // ? FIX: Binary sensors should be formatted as integers (0 or 1)
                                        "Motion" or "Presence" or "Opening" or "DoorWindow" or "Flood" or "Smoke" => 
                                            sensorValue.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                                        _ => sensorValue.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
                                    };
                                    
                                    var item = new SensorItem
                                    {
                                        Id = id,
                                        Type = sensorType,
                                        Value = formattedValue,
                                        Unit = sensorUnit,
                                        UserName = btComp.Name
                                    };
                                    
                                    
                                    
                                    // Remove generic placeholder and add/update specific sensor
                                    status.Sensors.RemoveAll(x => x.Id == id && x.Type == "BTHome");
                                    status.Sensors.RemoveAll(x => x.Id == id && x.Type == sensorType); // Remove old value
                                    
                                    // ? FIX: For DoorWindow type, also remove any existing DoorWindow sensor
                                    // (Shelly BLU D/W sends both 0x1A and 0x2D which both map to DoorWindow)
                                    if (sensorType == "DoorWindow")
                                    {
                                        status.Sensors.RemoveAll(x => x.Type == global::Launcher21.Models.Devices.SensorTypes.DoorWindow);
                                    }
                                    
                                    status.Sensors.Add(item);
                                    
                                }
                                else if (btComp != null)
                                {
                                }
                                else
                                {
                                }
                            }
                        }
                        else
                        {
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }

            bool stateChanged = false;
            List<string> dependentDeviceIds = [];
            
            lock (_lockObject)
            {
                stateChanged = MarkDeviceOnlineInternal(device, dependentDeviceIds);


                if (device.On != status.IsOn)
                {
                    device.On = status.IsOn;
                    if (!device.On) LightEffectEngine.StopEffect(new List<DeviceItem> { device });
                    stateChanged = true;
                }

                if (device.Type == DeviceType.Cover && status.CoverPositions.TryGetValue(0, out var polledCoverPos)
                    && device.CoverPosition != polledCoverPos)
                {
                    device.CoverPosition = polledCoverPos;
                    stateChanged = true;
                }

                if (device.LightBrightness != status.Brightness)
                {
                    // ? FIX: Clamp to valid range (1-254) to match SeekBar Max
                    device.LightBrightness = (byte)System.Math.Clamp((int)status.Brightness, 1, 254);
                    stateChanged = true;
                }

                // ? FIX: Skip name update for sensors, but allow TRVs (climate category but controllable device)
                // TRVs should sync their name from Shelly configuration
                bool shouldSkipNameUpdate = device.Category == DeviceCategoryNames.Sensor || 
                    (device.Category == DeviceCategoryNames.Climate && device.Type != DeviceType.TRV);
                    
                if (!string.IsNullOrEmpty(status.Name) && device.Label != status.Name && !device.IsNameCustomized 
                    && !shouldSkipNameUpdate)
                {
                    device.Label = status.Name;
                    stateChanged = true;
                }



                // ? NEW: Update sensors (Gen2+ or Gen1 with sensors) safely without resetting config
                if (status.Sensors != null && status.Sensors.Count > 0)
                {
                    // 1. Sync names from virtual tiles first (in case user renamed tile directly)
                    SyncSensorTileNamesToParent(device);
                    
                    bool sensorsChanged = false;
                    var currentSensors = device.Sensors ?? new List<SensorItem>();
                    
                    // Create a lookup for status items
                    var statusLookup = status.Sensors.ToDictionary(k => $"{k.Id}_{k.Type}", v => v);
                    
                    // 2. Update existing sensors with new values
                    foreach (var existingItem in currentSensors)
                    {
                        string key = $"{existingItem.Id}_{existingItem.Type}";
                        if (existingItem.Type == global::Launcher21.Models.Devices.SensorTypes.Temperature
                            && (existingItem.WarningMaxValue is null || existingItem.WarningMaxValue == SensorWarningDefaults.GetDefaultMaxValue("Temperature"))
                            && SensorWarningDefaults.IsSwitchingModel(device.ShellyModelType))
                        {
                            existingItem.WarningMaxValue = SensorWarningDefaults.SwitchingDeviceTempMax;
                            sensorsChanged = true;
                        }
                        SensorItem? newItem = null;

                        // Try exact match first
                        if (!statusLookup.TryGetValue(key, out newItem))
                        {
                            // Fallback: Match by ID only for generic placeholders (e.g. existing "Motion" vs new "BTHome"/"Value").
                            // Never map a different concrete type (e.g. Battery onto Motion) - that would overwrite the main value
                            newItem = status.Sensors.FirstOrDefault(s => s.Id == existingItem.Id
                                && (s.Type is "BTHome" or "Value" || existingItem.Type is "BTHome" or "Value"));
                        }

                        if (newItem != null)
                        {
                            // An unchanged value still confirms a sensor restored as "unknown"
                            if (DeviceItem.ReportSensorValue(existingItem, newItem.Value))
                            {
                                sensorsChanged = true;
                            }
                            // Don't overwrite settings like Name/ShowOnTile, but update Units if changed
                            if (existingItem.Unit != newItem.Unit)
                            {
                                existingItem.Unit = newItem.Unit;
                                sensorsChanged = true;
                            }
                        }
                        else
                        {
                            // Item exists in config but NOT in status.
                            // DO NOT DELETE IT. It might be a persistent BTHome sensor that GetStatus missed.
                            // Just keep it.
                            if (existingItem.Id >= 200)
                            {
                            }
                        }
                    }
                    
                    // 3. Add new sensors that were not in config
                    foreach (var newItem in status.Sensors)
                    {
                         // Check if we already have it (match by ID and Type)
                         if (!currentSensors.Any(x => x.Id == newItem.Id && x.Type == newItem.Type))
                         {
                             // New sensor - apply default warning values
                             SensorWarningDefaults.ApplyDefaults(newItem, SensorWarningDefaults.IsSwitchingModel(device.ShellyModelType));
                             newItem.ShowOnDeviceTile = true;
                             currentSensors.Add(newItem);
                             sensorsChanged = true;
                         }
                    }

                    if (device.Sensors == null)
                    {
                        device.Sensors = currentSensors;
                        sensorsChanged = true;
                    }

                    // Repair a fallback default (e.g. battery) once the real main sensor reports
                    var defaultBefore = currentSensors.FirstOrDefault(s => s.IsDefaultSensor);
                    EnsureDefaultSensorIsSet(currentSensors, device.Type);
                    if (currentSensors.FirstOrDefault(s => s.IsDefaultSensor) != defaultBefore)
                        sensorsChanged = true;

                    if (sensorsChanged)
                    {
                        stateChanged = true;
                    }
                }
                // ? HEURISTIC: Periodic component scan for Gen 2 devices to detect new peripherals (e.g. BTHome)
                // If we haven't found any "external" sensors (ID >= 200) yet, we should check occasionally.
                else if (device.ShellyGen >= 2 && 
                        (device.Sensors == null || !device.Sensors.Any(x => x.Id >= 200)))
                {
                       // Use a probability to avoid constant spamming (e.g. 1 in 10 polls)
                       if (new Random().Next(0, 10) == 0)
                       {
                             _mainHandler.Post(async () => 
                             {
                                 try 
                                 {
                                     // We need to run this outside the lock and async
                                     await ReadShellyDeviceValuesAsync(new DiscoveredDevice(
                                         networkName: device.NetworkName ?? "",
                                         networkAddress: device.NetworkAddress,
                                         macAddress: device.Identifier, // Use Identifier which is MAC
                                         sourceType: DeviceSourceType.Shelly,
                                         deviceName: device.Label,
                                         deviceType: device.ShellyModelType ?? "Unknown",
                                         generation: device.ShellyGen,
                                         numOutputs: device.ShellyNumOutputs,
                                         wifiSSID: device.WifiSSID
                                     ));
                                 }
                                 catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                             });
                       }
                }
                
                // Update LightColor and LightWhiteIntensity for Shelly RGBW/RGB mode devices
                if (device.SourceType == DeviceSourceType.Shelly && (device.Type == DeviceType.LightRGBW || device.Type == DeviceType.LightRGB))
                {
                    var colorSensor = (status.Sensors ?? []).FirstOrDefault(s => s.Type == "RGBW" || s.Type == "RGB");
                    if (colorSensor != null && !string.IsNullOrEmpty(colorSensor.Unit))
                    {
                        var parts = colorSensor.Unit.Split(',');
                        if (parts.Length >= 3 &&
                            int.TryParse(parts[0], out int cr) &&
                            int.TryParse(parts[1], out int cg) &&
                            int.TryParse(parts[2], out int cb))
                        {
                            var newColor = Android.Graphics.Color.Rgb(cr, cg, cb);
                            if (device.LightColor.ToArgb() != newColor.ToArgb()) { device.LightColor = newColor; stateChanged = true; }
                            if (parts.Length >= 4 && int.TryParse(parts[3], out int cw) && device.LightWhiteIntensity != cw)
                            { device.LightWhiteIntensity = cw; stateChanged = true; }
                        }
                    }
                }
                // ? FIX: Update main SensorValue using DefaultSensor (user-configurable)
                // ? UNIFIED: Also update for switch/dimmer devices that have an explicit DefaultSensor
                // (e.g., InputDigital as Hauptsensor) so the tile icon reflects the sensor state
                string? newSensorValue = null;
                if (device.Category == "sensor" || device.Category == "climate"
                    || device.Sensors?.Any(s => s.IsDefaultSensor) == true)
                {
                    // ? FIX: Use GetDefaultSensorValue to respect user's DefaultSensor selection
                    newSensorValue = GetDefaultSensorValue(device, status.SensorValue, device.Type);
                }
                
                if (newSensorValue is null) { device.SensorRawValue = null; device.SensorUnit = null; }
                if (device.SetSensorText(newSensorValue, keepRaw: true))
                    stateChanged = true;
                
                // ? NEW: Update TRV TargetTemperature and clear pending command if temperatures match
                if (device.Type == DeviceType.TRV)
                {
                    float reportedTemp = status.TargetTemperature;
                    bool hadPendingCommand = HasPendingCommand(device.ID);
                    
                    // Check if pending command temperature matches what the device now reports
                    if (hadPendingCommand)
                    {
                        var pendingCmd = GetPendingCommand(device.ID);
                        if (pendingCmd != null && Math.Abs(pendingCmd.TargetTemperature - reportedTemp) < 0.5f)
                        {
                            // Device has accepted the temperature - remove pending command
                            RemovePendingCommand(device.ID);
                            stateChanged = true; // Trigger UI update to remove ?
                        }
                    }
                    
                    // Update stored target temperature if changed
                    if (Math.Abs(device.TargetTemperature - reportedTemp) >= 0.1f)
                    {
                        device.TargetTemperature = reportedTemp;
                        stateChanged = true;
                    }
                }
            }

            if (stateChanged)
            {
                var deviceId = device.ID;
                _mainHandler.Post(() =>
                {
                    try
                    {
                        ItemUpdated?.Invoke(null, deviceId);
                        
                        // Fire events for dependent BT sensors that came online with this gateway
                        foreach (var depId in dependentDeviceIds)
                        {
                            ItemUpdated?.Invoke(null, depId);
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                });
            }

            // ? NEW: Try to send pending commands now that device is online
            if (device.IsOnline && HasPendingCommand(device.ID))
            {
                // Coalesce: only one in-flight pending-command send per device.
                // Without this, every 5 s poll cycle could spawn another Task.Run
                // for the same device until the command finally lands, piling
                // ThreadPool work on top of the regular polling tasks.
                if (_pendingSendInFlight.TryAdd(device.ID, 1))
                {
                    var devSnapshot = device;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            bool success = await TrySendPendingCommandAsync(devSnapshot).ConfigureAwait(false);
                            if (success)
                            {
                                _mainHandler.Post(() =>
                                {
                                    try
                                    {
                                        ItemUpdated?.Invoke(null, devSnapshot.ID);
                                    }
                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                });
                            }
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                        finally
                        {
                            _pendingSendInFlight.TryRemove(devSnapshot.ID, out _);
                        }
                    });
                }
            }
        }
        
        /// <summary>
        /// ? NEW: Poll a Philips Hue light device
        /// </summary>
        private static async Task PollPhilipsHueDevice(DeviceItem device, CancellationToken token)
        {
            if (CanSkipPollForPush(_hueStreams, device.NetworkAddress, device)) return;
            if (IsHueSensor(device))
            {
                try { await PollHueSensorDevice(device, token).ConfigureAwait(false); }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                return;
            }

            try
            {
                var status = await DevicesDataPhilipsHue.GetStatus(device);

                if (status is null)
                {
                    if (ShouldMarkDeviceOffline(device))
                        MarkDeviceOffline(device, "No status response");
                    else
                        EnsureOnlineIfIgnored(device);
                    return;
                }

                // Bulb unreachable via Zigbee (e.g. switched off at the wall)
                if (!status.IsReachable)
                {
                    if (ShouldMarkDeviceOffline(device))
                        MarkDeviceOffline(device, "Not reachable (Zigbee)");
                    else
                        EnsureOnlineIfIgnored(device);
                    return;
                }

                // Discard stale response if user update started during polling
                if (IsDeviceUpdating(device.ID))
                {
                    return;
                }

                bool stateChanged = false;

                lock (_lockObject)
                {
                    stateChanged = MarkDeviceOnlineInternal(device);
                    
                    // Check again inside lock - update might have started while waiting for lock
                    if (IsDeviceUpdating(device.ID))
                    {
                        if (stateChanged)
                        {
                            var deviceId = device.ID;
                            _mainHandler.Post(() =>
                            {
                                try { ItemUpdated?.Invoke(null, deviceId); }
                                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                            });
                        }
                        return;
                    }
                    
                    if (device.On != status.IsOn)
                    {
                        device.On = status.IsOn;
                        if (!device.On) LightEffectEngine.StopEffect(new List<DeviceItem> { device });
                        stateChanged = true;
                    }

                    if (device.LightBrightness != status.Brightness)
                    {
                        // ? FIX: Clamp to valid range (1-254) to match SeekBar Max
                        device.LightBrightness = (byte)System.Math.Clamp((int)status.Brightness, 1, 254);
                        stateChanged = true;
                    }

                    // ? NEW: Update color temperature for CT lights
                    if (status.ColorTemperature.HasValue && !status.Color.HasValue)
                    {
                        stateChanged |= ApplyReportedColorTemperature(device, status.ColorTemperature.Value);
                    }
                    else if (status.ColorTemperature.HasValue && device.LightColorTemperature != status.ColorTemperature.Value)
                    {
                        device.LightColorTemperature = status.ColorTemperature.Value;
                        stateChanged = true;
                    }

                    // ? NEW: Auto-upgrade WhiteLight to CTLight if the device reports a color temperature
                    if (device.Type == DeviceType.LightWhite && status.ColorTemperature.HasValue && status.ColorTemperature.Value > 0)
                    {
                        device.Type = DeviceType.LightCT;
                        stateChanged = true;
                    }

                    // ? FIX: Auto-correct RGBLight that has no actual XY capability (CT-only light misidentified as RGB)
                    // This fixes devices already saved with the wrong type due to the ordering bug in DetermineHueLightType.
                    if (device.Type == DeviceType.LightRGB && !status.HasColorXY && status.ColorTemperature.HasValue && status.ColorTemperature.Value > 0)
                    {
                        device.Type = DeviceType.LightCT;
                        stateChanged = true;
                    }

                    // Hue lights with colour and white ambiance support both modes
                    if (device.Type == DeviceType.LightRGB && status.HasColorXY && status.HasColorTemperatureCapability)
                    {
                        device.Type = DeviceType.LightRGBCT;
                        stateChanged = true;
                    }

                    // ? FIX: Infer type from status when Unknown
                    if (device.Type == DeviceType.Unknown)
                    {
                        device.Type = status.HasColorXY ? DeviceType.LightRGB
                                    : status.ColorTemperature.HasValue && status.ColorTemperature.Value > 0 ? DeviceType.LightCT
                                    : DeviceType.LightWhite;
                        stateChanged = true;
                    }
                    
                    // ? NEW: Update color from status
                    if (status.Color.HasValue && device.LightColor.ToArgb() != status.Color.Value.ToArgb())
                    {
                        device.LightColor = status.Color.Value;
                        stateChanged = true;
                    }
                    
                    // Update name if it was renamed on the bridge and not customized by user
                    if (!device.IsNameCustomized && !string.IsNullOrEmpty(status.Name) && device.Label != status.Name)
                    {
                        device.Label = status.Name;
                        stateChanged = true;
                    }
                }
                
                if (stateChanged)
                {
                    var deviceId = device.ID;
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
            catch (Exception ex)
            {
                if (ShouldMarkDeviceOffline(device))
                    MarkDeviceOffline(device, $"Error: {ex.Message}");
                else
                    EnsureOnlineIfIgnored(device);
            }
        }
    }
}
