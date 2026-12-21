namespace Launcher21.Models.Devices
{
    public static partial class DataPoolDevices
    {
        public static void SetSelectedAll(bool isSelected, bool onlyFavorites = false)
        {
            List<string> updatedDeviceIds;

            lock (_lockObject)
            {
                bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
                bool useAllDevices = onlyFavorites && !hasFavorites;

                updatedDeviceIds = new List<string>(_devices.Count);

                foreach (var device in _devices)
                {
                    if (!useAllDevices && onlyFavorites && !device.Favorite)
                        continue;

                    // Offline devices cannot be selected
                    if (!device.IsOnline && isSelected)
                        continue;

                    device.IsSelected = isSelected;
                    updatedDeviceIds.Add(device.ID);
                }
            }

            // Fire events immediately (synchronously) for instant UI feedback
            if (updatedDeviceIds.Count > 1)
            {
                try
                {
                    ItemsBulkUpdated?.Invoke(null, EventArgs.Empty);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
            else if (updatedDeviceIds.Count == 1)
            {
                try 
                { 
                    ItemUpdated?.Invoke(null, updatedDeviceIds[0]); 
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        public static void SetSelectedBulk(IEnumerable<string> deviceIds, bool isSelected)
        {
            List<string> updatedDeviceIds = new List<string>();

            lock (_lockObject)
            {
                foreach (var id in deviceIds)
                {
                    var device = _devices.Find(x => x.ID == id);
                    if (device != null && device.IsSelected != isSelected)
                    {
                        device.IsSelected = isSelected;
                        updatedDeviceIds.Add(device.ID);
                    }
                }
            }

            if (updatedDeviceIds.Count > 0)
            {
                // Trigger bulk update event if multiple items changed, or single event if just one
                if (updatedDeviceIds.Count > 1)
                {
                    try
                    {
                        ItemsBulkUpdated?.Invoke(null, EventArgs.Empty);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
                else
                {
                    try
                    {
                        ItemUpdated?.Invoke(null, updatedDeviceIds[0]);
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                }
            }
        }

        public static bool GetSelected(string deviceID)
        {
            lock (_lockObject)
                return _devices.Find(x => x.ID == deviceID)?.IsSelected ?? false;
        }

        public static void SetSelected(string deviceID, bool isSelected, bool raiseEvent = false)
        {
            string? deviceIdForEvent = null;

            lock (_lockObject)
            {
                var device = _devices.Find(x => x.ID == deviceID);
                if (device is null)
                    return;

                device.IsSelected = isSelected;
                if (raiseEvent)
                    deviceIdForEvent = device.ID;
            }

            // Fire event immediately (synchronously) for instant UI feedback
            if (deviceIdForEvent is not null)
            {
                try 
                { 
                    ItemUpdated?.Invoke(null, deviceIdForEvent); 
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            }
        }

        public static bool GetPowerStateOfSelectedDevicesMostSet()
        {
            int countOn = 0;
            int countOff = 0;

            lock (_lockObject)
            {
                foreach (var d in _devices)
                {
                    if (!d.IsSelected)
                        continue;

                    if (d.On) countOn++; else countOff++;
                }
            }

            return countOn >= countOff;
        }

        public static void SwitchPowerForSelected(bool onlyFavorites = false)
        {
            if (GetSelectedCount() == 0)
                SetSelectedAll(true, onlyFavorites);

            bool newValue = !GetPowerStateOfSelectedDevicesMostSet();

            List<string> deviceIds;
            lock (_lockObject)
            {
                bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
                bool useAllDevices = onlyFavorites && !hasFavorites;

                deviceIds = _devices
                    .Where(x => x.IsSelected && x.IsOnline && (useAllDevices || !onlyFavorites || x.Favorite))
                    .Select(x => x.ID)
                    .ToList();
            }

            foreach (var id in deviceIds)
                SetPower(id, newValue);
        }

        public static bool GetPower(string deviceID)
        {
            lock (_lockObject)
                return _devices.Find(x => x.ID == deviceID)?.On ?? false;
        }

        public static void SetPower(string deviceID, bool isOn)
        {
            string? deviceIdForEvent = null;
            bool trvTargetChanged = false;

            lock (_lockObject)
            {
                var device = _devices.Find(x => x.ID == deviceID);
                if (device is null)
                    return;

                if (device.Type == DeviceType.Cover)
                {
                    SetCoverPosition(deviceID, isOn ? 100 : 0);
                    return;
                }

                device.On = isOn;
                deviceIdForEvent = device.ID;

                if (device.Type == DeviceType.TRV)
                {
                    if (isOn)
                    {
                        device.TargetTemperature = device.LastTargetTemperature > TrvMinTemperature
                            ? device.LastTargetTemperature : TrvDefaultOnTemperature;
                    }
                    else
                    {
                        if (device.TargetTemperature > TrvMinTemperature)
                            device.LastTargetTemperature = device.TargetTemperature;
                        device.TargetTemperature = TrvMinTemperature;
                    }
                    trvTargetChanged = true;
                }
            }

            if (!isOn)
            {
                var offDevice = _devices.Find(x => x.ID == deviceID);
                if (offDevice is not null)
                    LightEffectEngine.StopEffect(new List<DeviceItem> { offDevice });
            }

            if (deviceIdForEvent is not null)
            {
                // Fire event immediately (synchronously) for instant UI feedback
                // The adapter will handle thread-safety with its own Post() calls
                try 
                { 
                    ItemUpdated?.Invoke(null, deviceIdForEvent); 
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // Only flag Power so the API call does not resend color/brightness
                MarkChanged(deviceIdForEvent, trvTargetChanged ? DeviceChangeFlags.TargetTemperature : DeviceChangeFlags.Power);
                ScheduleDeviceUpdate(deviceIdForEvent);
            }
        }

        private const float TrvMinTemperature = 5f;
        private const float TrvDefaultOnTemperature = 20f;

        public static int GetSelectedCount()
        {
            lock (_lockObject)
                return _devices.Count(x => x.IsSelected);
        }

        public static bool GetSelectedIncludesRGBW(bool onlyFavorites = false) =>
            _devices.Any(x => x.IsSelected && x.Type == DeviceType.LightRGBW && (!onlyFavorites || x.Favorite));

        public static bool GetIsRGBW(string deviceID) =>
            _devices.Find(x => x.ID == deviceID)?.Type == DeviceType.LightRGBW;

        public static bool GetSelectedIncludesActiveEffect(bool onlyFavorites = false)
        {
            bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
            bool useAllDevices = onlyFavorites && !hasFavorites;

            return _devices.Any(x => x.IsSelected && x.HasActiveEffect && (useAllDevices || !onlyFavorites || x.Favorite));
        }

        public static int GetWhiteIntensityAverageForSelected(bool onlyFavorites = false)
        {
            bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
            bool useAllDevices = onlyFavorites && !hasFavorites;

            var selected = _devices
                .Where(x => x.IsSelected && x.Type == DeviceType.LightRGBW &&
                           x.LightWhiteIntensity >= 0 && (useAllDevices || !onlyFavorites || x.Favorite))
                .ToList();

            return selected.Count == 0 ? -1 : (int)selected.Average(x => x.LightWhiteIntensity);
        }

        public static int GetWhiteIntensity(string deviceID) =>
            _devices.Find(x => x.ID == deviceID)?.LightWhiteIntensity ?? 0;

        public static int GetBrightnessAverageForSelected(bool onlyFavorites = false)
        {
            bool ignoreSelected = GetSelectedCount() == 0;

            bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
            bool useAllDevices = onlyFavorites && !hasFavorites;

            var relevant = _devices.Where(x => ((x.IsSelected && (useAllDevices || !onlyFavorites || x.Favorite)) || ignoreSelected)).ToList();
            return relevant.Count > 0 ? (int)relevant.Average(x => x.LightBrightness) : 0;
        }

        public static void SetBrightnessForSelected(byte brightness, bool onlyFavorites = false)
        {
            bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
            bool useAllDevices = onlyFavorites && !hasFavorites;

            // Get selected devices (or all if none selected)
            var selectedDevices = _devices.Where(x => x.IsSelected && x.IsOnline && (useAllDevices || !onlyFavorites || x.Favorite)).ToList();

            // If no devices are selected, use all online devices
            if (selectedDevices.Count == 0)
            {
                selectedDevices = _devices.Where(x => x.IsOnline && (useAllDevices || !onlyFavorites || x.Favorite)).ToList();
            }
            
            foreach (var device in selectedDevices)
            {
                // Turn on the device if it's off and we're setting brightness > 0
                if (!device.On && brightness > 0)
                {
                    device.On = true;
                }
                
                SetBrightness(device.ID, brightness);
            }
        }

        public static int GetBrightness(string deviceID) =>
            _devices.Find(x => x.ID == deviceID)?.LightBrightness ?? 0;

        public static void SetBrightness(string deviceID, byte brightness)
        {
            var device = _devices.Find(x => x.ID == deviceID);
            if (device is not null)
            {
                if (!device.On)
                    device.On = true;

                // ? FIX: Clamp to valid range (1-254) to match SeekBar Max
                device.LightBrightness = (byte)System.Math.Clamp((int)brightness, 1, 254);
                LightEffectEngine.SetEffectMaxBrightness(device.ID, device.LightBrightness);

                var deviceId = device.ID;

                // Fire event immediately (synchronously) for instant UI feedback
                try
                {
                    ItemUpdated?.Invoke(null, deviceId);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // Only flag Brightness so color/effect are not resent
                MarkChanged(device.ID, DeviceChangeFlags.Brightness);
                ScheduleDeviceUpdate(device.ID);
            }
        }

        // ? NEW: Set TRV target temperature
        public static void SetTargetTemperature(string deviceID, float temperature)
        {
            var device = _devices.Find(x => x.ID == deviceID);
            if (device is not null && device.HasTargetTemperature)
            {
                var range = GetTargetTemperatureRange(device);
                if (temperature > TrvMinTemperature && temperature < range.Min)
                    temperature = range.Min;
                device.TargetTemperature = System.Math.Clamp(temperature, 0f, range.Max);
                if (device.TargetTemperature > TrvMinTemperature)
                    device.LastTargetTemperature = device.TargetTemperature;
                device.On = device.TargetTemperature > TrvMinTemperature;

                var deviceId = device.ID;

                // Fire event immediately (synchronously) for instant UI feedback
                try
                {
                    ItemUpdated?.Invoke(null, deviceId);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                MarkChanged(device.ID, DeviceChangeFlags.TargetTemperature);
                ScheduleDeviceUpdate(device.ID);
                
            }
        }

        public static void SetCoverPosition(string deviceID, int position)
        {
            var device = _devices.Find(x => x.ID == deviceID);
            if (device is null || device.Type != DeviceType.Cover) return;

            device.CoverPosition = System.Math.Clamp(position, 0, 100);
            device.On = device.CoverPosition > 0;
            try { ItemUpdated?.Invoke(null, device.ID); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            MarkChanged(device.ID, DeviceChangeFlags.CoverPosition);
            ScheduleDeviceUpdate(device.ID);
        }

        public static void SetColorForSelected(ColorRGBW newColor, bool onlyFavorites = false)
        {
            bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
            bool useAllDevices = onlyFavorites && !hasFavorites;

            foreach (var device in _devices.Where(x => x.IsSelected && x.IsOnline && (useAllDevices || !onlyFavorites || x.Favorite)))
            {
                SetColor(device.ID, newColor);
            }
        }

        public static void SetColorTemperature(string deviceID, int mireds)
        {
            var device = _devices.Find(x => x.ID == deviceID);
            if (device is null || device.Type is not (DeviceType.LightCT or DeviceType.LightRGBCT)) return;

            if (!device.On)
                device.On = true;

            device.LightColorTemperature = Math.Clamp(mireds, 153, 500);

            var deviceId = device.ID;

            try { ItemUpdated?.Invoke(null, deviceId); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            MarkChanged(device.ID, DeviceChangeFlags.ColorTemperature);
            ScheduleDeviceUpdate(device.ID);
        }

        public static void SetColorTemperatureForSelected(int mireds, bool onlyFavorites = false)
        {
            bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
            bool useAllDevices = onlyFavorites && !hasFavorites;

            foreach (var device in _devices.Where(x => x.IsSelected && x.IsOnline && x.Type is (DeviceType.LightCT or DeviceType.LightRGBCT) && (useAllDevices || !onlyFavorites || x.Favorite)))
            {
                SetColorTemperature(device.ID, mireds);
            }
        }

        public static ColorRGBW GetColor(string deviceID)
        {
            var device = _devices.Find(x => x.ID == deviceID);
            return device is not null
                ? new ColorRGBW(device.LightColor, device.LightWhiteIntensity)
                : new ColorRGBW(Android.Graphics.Color.Black, 128);
        }

        private static readonly (int Rgb, int Mireds)[] WhiteTonePresets =
        [
            (0xFFFFFF, 153),  // Cool White
            (0xFFF4E5, 200),  // Daylight White
            (0xFFE8CC, 250),  // Neutral White
            (0xFFD1A0, 333),  // Warm White
            (0xFFBE7A, 370),  // Soft White
            (0xFFA852, 454),  // Ultra Warm White
        ];

        internal static int GetWhiteToneMireds(Android.Graphics.Color color)
        {
            int rgb = (color.R << 16) | (color.G << 8) | color.B;
            foreach (var (preset, mireds) in WhiteTonePresets)
            {
                if (preset == rgb) return mireds;
            }
            return -1;
        }

        internal static Android.Graphics.Color GetNearestWhiteToneColor(int mireds)
        {
            var best = WhiteTonePresets[0];
            foreach (var preset in WhiteTonePresets)
            {
                if (Math.Abs(preset.Mireds - mireds) < Math.Abs(best.Mireds - mireds))
                    best = preset;
            }
            return new Android.Graphics.Color((0xFF << 24) | best.Rgb);
        }

        internal static bool ApplyReportedColorTemperature(DeviceItem device, int mireds)
        {
            if (mireds <= 0) return false;
            mireds = Math.Clamp(mireds, 153, 500);
            bool changed = false;
            if (device.LightColorTemperature != mireds)
            {
                device.LightColorTemperature = mireds;
                changed = true;
            }
            if (GetWhiteToneMireds(device.LightColor) <= 0)
            {
                device.LightColor = GetNearestWhiteToneColor(mireds);
                changed = true;
            }
            return changed;
        }

        public static void SetColor(string deviceID, ColorRGBW newColor)
        {
            var device = _devices.Find(x => x.ID == deviceID);
            if (device is null) return;

            // RGB+CT lights: the 6 white tones use the real white channel instead of mixed RGB
            if ((device.Type == DeviceType.LightRGBCT || device.Type == DeviceType.LightCT) && GetWhiteToneMireds(newColor.RGB) is int whiteMireds and > 0)
            {
                device.LightColor = newColor.RGB;
                device.LightEffect = 0;
                device.LightPreset = -1;
                LightEffectEngine.StopEffect(new List<DeviceItem> { device });
                SetColorTemperature(deviceID, whiteMireds);
                return;
            }

            LightEffectEngine.StopEffect(new List<DeviceItem> { device });

            bool wasOff = !device.On;
            if (wasOff)
            {
                device.On = true;
                device.LightEffect = 0;
                device.LightPreset = -1;
            }

            switch (device.Type)
            {
                case DeviceType.LightRGB:
                case DeviceType.LightRGBCT:
                    device.LightColor = newColor.RGB;
                    if (newColor.SecondaryRGB != null)
                    {
                        device.LightSecondaryColor = newColor.SecondaryRGB.Value;
                    }
                    break;
                case DeviceType.LightRGBW:
                    device.LightColor = newColor.RGB;
                    device.LightWhiteIntensity = newColor.WhiteIntensity;
                    if (newColor.SecondaryRGB != null)
                    {
                        device.LightSecondaryColor = newColor.SecondaryRGB.Value;
                        device.LightSecondaryWhiteIntensity = newColor.SecondaryWhiteIntensity;
                    }
                    break;
            }

            if (!wasOff)
            {
                device.LightPreset = -1;
            }

            var deviceId = device.ID;

            // Fire event immediately (synchronously) for instant UI feedback
            try
            {
                ItemUpdated?.Invoke(null, deviceId);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            // Only flag Color so brightness/effect are not resent
            MarkChanged(device.ID, DeviceChangeFlags.Color);
            ScheduleDeviceUpdate(device.ID);
        }

        public static void SetPresetForSelected(int newPreset, bool onlyFavorites)
        {
            bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
            bool useAllDevices = onlyFavorites && !hasFavorites;

            foreach (var device in _devices.Where(x => x.IsSelected && x.IsOnline && (useAllDevices || !onlyFavorites || x.Favorite)))
            {
                SetPreset(device.ID, newPreset);
            }
        }

        public static int GetPreset(string deviceID) =>
            _devices.Find(x => x.ID == deviceID)?.LightPreset ?? -1;

        public static void SetPreset(string deviceID, int newPreset)
        {
            var device = _devices.Find(x => x.ID == deviceID);
            if (device is not null)
            {
                if (!device.On)
                    device.On = true;

                device.LightPreset = newPreset;

                var deviceId = device.ID;

                // Fire event immediately (synchronously) for instant UI feedback
                try
                {
                    ItemUpdated?.Invoke(null, deviceId);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // Only flag Preset so other properties are not resent
                MarkChanged(device.ID, DeviceChangeFlags.Preset);
                ScheduleDeviceUpdate(device.ID);
            }
        }

        public static void SetEffectForSelected(int newEffect, bool onlyFavorites)
        {
            bool hasFavorites = onlyFavorites && _devices.Any(x => x.Favorite);
            bool useAllDevices = onlyFavorites && !hasFavorites;

            foreach (var device in _devices.Where(x => x.IsSelected && x.IsOnline && (useAllDevices || !onlyFavorites || x.Favorite)))
            {
                SetEffect(device.ID, newEffect);
            }
        }

        public static int GetEffect(string deviceID) =>
            _devices.Find(x => x.ID == deviceID)?.LightEffect ?? 0;

        public static void SetEffect(string deviceID, int newEffect)
        {
            var device = _devices.Find(x => x.ID == deviceID);
            if (device is not null)
            {
                bool wasOff = !device.On;
                if (wasOff)
                {
                    device.On = true;
                }

                device.LightPreset = -1;
                device.LightEffect = newEffect;

                var deviceId = device.ID;

                // Fire event immediately (synchronously) for instant UI feedback
                try
                {
                    ItemUpdated?.Invoke(null, deviceId);
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // Only flag Effect so brightness/color are not resent
                MarkChanged(device.ID, DeviceChangeFlags.Effect);
                ScheduleDeviceUpdate(device.ID);
            }
        }
    }
}
