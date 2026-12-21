namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Source-independent refinement of generic device types (switch, plug, meter) by name, manufacturer
    /// and sensors: wallbox, PV inverter, battery storage and household appliances.
    /// </summary>
    public static class DeviceTypeClassifier
    {
        // Keywords are matched against user/vendor supplied names, not against UI texts. Therefore all languages
        // are always checked, independent of the current app locale. Native type information (HA device_class,
        // Matter device type IDs, ...) always takes precedence over keyword matching.
        // To support another language, add its terms to the language dictionary of the respective category.

        private static string[] Build(string[] neutral, Dictionary<string, string[]> languages) =>
            [.. neutral.Concat(languages.Values.SelectMany(v => v)).Distinct(StringComparer.OrdinalIgnoreCase)];

        public static readonly string[] WallboxKeywords = Build(
            ["wallbox", "go-e", "go_e", "goe", "easee", "openwb", "keba", "zappi", "wattpilot", "evcc", "ev_charg", "ev-charg"],
            new()
            {
                ["en"] = ["ev charg", "charging station", "charge point"],
                ["de"] = ["ladestation", "ladesäule", "ladesaeule"],
                ["fr"] = ["borne de recharge"],
                ["es"] = ["cargador ve", "punto de carga"],
                ["it"] = ["colonnina"],
                ["nl"] = ["laadpaal", "laadstation"],
            });

        public static readonly string[] BatteryStorageKeywords = Build(
            ["powerwall", "sonnenbatterie", "byd", "zendure", "solarflow", "ecoflow", "anker solix", "battery_storage"],
            new()
            {
                ["en"] = ["battery storage", "home battery"],
                ["de"] = ["batteriespeicher", "stromspeicher", "hausbatterie"],
                ["fr"] = ["batterie domestique", "stockage batterie"],
                ["es"] = ["batería doméstica", "almacenamiento"],
                ["it"] = ["accumulo"],
                ["nl"] = ["thuisbatterij"],
            });

        public static readonly string[] SolarKeywords = Build(
            ["solar", "photovolta", "fotovolta", "opendtu", "ahoy", "hoymiles", "deye", "solarman",
             "growatt", "fronius", "sungrow", "goodwe", "solax", "kostal", "enphase", "apsystems", "tsun"],
            new()
            {
                ["en"] = ["inverter"],
                ["de"] = ["wechselrichter", "balkonkraftwerk"],
                ["fr"] = ["onduleur", "panneau solaire"],
                ["es"] = ["inversor"],
                ["it"] = ["inverter"],
                ["nl"] = ["omvormer", "zonnepaneel"],
            });

        public static readonly string[] ApplianceKeywords = Build(
            ["home connect", "home_connect", "homeconnect"],
            new()
            {
                ["en"] = ["washing", "washer", "dryer", "dishwasher", "oven", "microwave", "cooktop"],
                ["de"] = ["waschmaschine", "trockner", "spülmaschine", "spuelmaschine", "geschirrspüler", "geschirrspueler", "backofen", "waschtrockner", "mikrowelle", "kochfeld"],
                ["fr"] = ["lave-linge", "lave-vaisselle", "sèche-linge", "micro-ondes", "plaque de cuisson"],
                ["es"] = ["lavadora", "secadora", "lavavajillas", "horno", "microondas", "placa de cocina"],
                ["it"] = ["lavatrice", "asciugatrice", "lavastoviglie", "forno", "microonde", "piano cottura"],
                ["nl"] = ["wasmachine", "droger", "vaatwasser", "oven", "magnetron", "kookplaat"],
            });

        public static readonly string[] RemainingTimeKeywords = Build(
            ["time_left", "remaining"],
            new()
            {
                ["en"] = ["time left"],
                ["de"] = ["restlaufzeit", "restzeit", "verbleibend"],
                ["fr"] = ["temps restant"],
                ["es"] = ["tiempo restante"],
                ["it"] = ["tempo residuo", "tempo rimanente"],
                ["nl"] = ["resterende tijd"],
            });

        public static readonly string[] FinishTimeKeywords = Build(
            ["program_end", "end_time", "ready_at"],
            new()
            {
                ["en"] = ["finish", "completion"],
                ["de"] = ["programm_ende", "endzeit", "fertig"],
                ["fr"] = ["heure de fin"],
                ["es"] = ["hora de fin"],
                ["it"] = ["ora di fine"],
                ["nl"] = ["eindtijd"],
            });

        public static readonly string[] MotionKeywords = Build(
            ["motion", "pir"],
            new()
            {
                ["de"] = ["bewegung"],
                ["fr"] = ["mouvement"],
                ["es"] = ["movimiento"],
                ["it"] = ["movimento"],
                ["nl"] = ["beweging"],
            });

        public static readonly string[] DoorWindowKeywords = Build(
            [],
            new()
            {
                ["en"] = ["door", "window"],
                ["de"] = ["tür", "tuer", "fenster"],
                ["fr"] = ["porte", "fenêtre", "fenetre"],
                ["es"] = ["puerta", "ventana"],
                ["it"] = ["porta", "finestra"],
                ["nl"] = ["deur", "raam"],
            });

        public static bool Matches(string? text, string[] keywords) =>
            !string.IsNullOrEmpty(text) && Array.Exists(keywords, k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

        /// <summary>Generic types that may be refined; lights, covers, climate etc. stay what they are.</summary>
        public static bool IsRefinable(DeviceType type) => type is DeviceType.Switch or DeviceType.Relay or DeviceType.Plug
            or DeviceType.PowerMeter or DeviceType.EnergyMeter or DeviceType.GenericSensor or DeviceType.Unknown;

        /// <summary>Refined type for the given texts and sensor types; null if nothing matches.</summary>
        public static DeviceType? Classify(DeviceType type, IEnumerable<string?> texts, ICollection<string> sensorTypes, bool isSolarProducer = false)
        {
            if (!IsRefinable(type)) return null;
            var list = texts.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
            bool Any(string[] keywords) => list.Exists(t => Matches(t, keywords));
            bool switching = type is DeviceType.Switch or DeviceType.Relay or DeviceType.Plug or DeviceType.Unknown;

            if (Any(WallboxKeywords)) return DeviceType.Wallbox;
            if (Any(ApplianceKeywords) && (switching || sensorTypes.Contains(SensorTypes.Remaining))) return DeviceType.Appliance;
            if (Any(BatteryStorageKeywords) && sensorTypes.Contains(SensorTypes.Battery)) return DeviceType.BatteryStorage;
            if (!switching && (isSolarProducer || Any(SolarKeywords)) && sensorTypes.Contains(SensorTypes.Power)) return DeviceType.SolarInverter;
            return null;
        }

        /// <summary>Applies <see cref="Classify"/> to a device of any source. Returns true if the type changed.</summary>
        public static bool Apply(DeviceItem device)
        {
            var sensorTypes = (device.Sensors ?? []).Where(s => s is not null).Select(s => s.Type).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var newType = Classify(device.Type, [device.Label, device.NetworkName, device.Manufacturer], sensorTypes, device.IsSolarProducer);
            if (newType is not { } t || t == device.Type) return false;
            device.Type = t;
            device.Category = DevicesPersistence.MapDeviceTypeToCategory(t);
            return true;
        }

        public static readonly string[] RestartKeywords = Build(
            ["restart", "reboot", "reset"],
            new()
            {
                ["de"] = ["neustart", "neu starten", "zurücksetzen"],
                ["fr"] = ["redémarrer", "redemarrer"],
                ["es"] = ["reiniciar"],
                ["it"] = ["riavvia"],
                ["nl"] = ["herstart", "opnieuw opstarten"],
            });

        public static readonly string[] ReconnectKeywords = Build(
            ["reconnect"],
            new()
            {
                ["de"] = ["neu verbinden"],
                ["fr"] = ["reconnecter"],
                ["es"] = ["reconectar"],
                ["it"] = ["riconnetti"],
                ["nl"] = ["opnieuw verbinden"],
            });

        public static bool IsRestartFunction(DeviceFunctionItem f) => Matches(f.Key + " " + f.Name, RestartKeywords) && !Matches(f.Key + " " + f.Name, MaintenanceKeywords);
        public static bool IsReconnectFunction(DeviceFunctionItem f) => Matches(f.Key + " " + f.Name, ReconnectKeywords);

        public static readonly string[] SnapshotKeywords = Build(
            ["snapshot"],
            new()
            {
                ["de"] = ["schnappschuss", "momentaufnahme"],
                ["fr"] = ["instantané", "instantane"],
                ["es"] = ["instantánea", "instantanea"],
                ["it"] = ["istantanea"],
                ["nl"] = ["momentopname"],
            });

        public static bool IsSnapshotFunction(DeviceFunctionItem f) => Matches(f.Key + " " + f.Name, SnapshotKeywords);

        public static readonly string[] MaintenanceKeywords = Build(
            ["identify", "ping", "idle", "reset_accumulated", "reset accumulated", "reset_meter", "reset meter", "over-current", "overcurrent", "statistics", "consumption", "reset_energy", "reset energy"],
            new()
            {
                ["de"] = ["identifizieren", "zähler zurücksetzen", "zaehler zuruecksetzen", "verbrauch zurücksetzen", "verbrauch"],
                ["fr"] = ["identifier", "réinitialiser compteur"],
                ["es"] = ["identificar", "restablecer contador"],
                ["it"] = ["identifica", "azzera contatore"],
                ["nl"] = ["identificeren", "teller resetten"],
            });

        /// <summary>
        /// Diagnostic/maintenance action that should not appear in the tile menu by default:
        /// configuration buttons of the source (e.g. HA entity_category) or known maintenance names.
        /// Restart and reconnect stay visible.
        /// </summary>
        public static bool IsMaintenanceFunction(DeviceFunctionItem f) =>
            Matches(f.Key + " " + f.Name, MaintenanceKeywords)
            || (f.IsConfig && !IsRestartFunction(f) && !IsReconnectFunction(f));

        /// <summary>Solar producer by name/manufacturer or device type (all sources).</summary>
        public static bool IsSolarDevice(DeviceItem device) =>
            device.Type == DeviceType.SolarInverter
            || (device.Sensors?.Exists(s => s?.Type == SensorTypes.Power) == true
                && new[] { device.Label, device.NetworkName, device.Manufacturer }.Any(t => Matches(t, SolarKeywords)));

        /// <summary>
        /// Spreads new button functions over free tile buttons: restart → main button, reconnect/others → left,
        /// snapshot → right button (menu). The icon button is never assigned automatically.
        /// </summary>
        public static void AssignFunctionSlots(List<DeviceFunctionItem> functions, IEnumerable<DeviceFunctionItem> newButtons)
        {
            foreach (var btn in newButtons.OrderBy(b => IsRestartFunction(b) ? 0 : IsReconnectFunction(b) ? 1 : 2))
            {
                // Maintenance actions (identify, ping, reset counters, idle notifications, ...) stay selectable
                // in the settings but are not shown in the tile menu by default
                if (IsMaintenanceFunction(btn))
                {
                    btn.Slot = DeviceFunctionSlot.None;
                    continue;
                }
                if (IsSnapshotFunction(btn))
                {
                    btn.Slot = DeviceFunctionSlot.Right;
                    continue;
                }
                DeviceFunctionSlot[] order = IsRestartFunction(btn)
                    ? [DeviceFunctionSlot.Main, DeviceFunctionSlot.Left]
                    : [DeviceFunctionSlot.Left];
                foreach (var slot in order)
                {
                    if (functions.Exists(f => f != btn && f.Slot == slot)) continue;
                    btn.Slot = slot;
                    break;
                }
            }
        }

        /// <summary>
        /// Common classification of a NEW device of any source (called once when the device is added).
        /// Sources only translate their native data; type refinement, solar, warnings, main value and
        /// selection defaults are decided here. User settings do not exist yet for new devices.
        /// </summary>
        public static void ClassifyNewDevice(DeviceItem device)
        {
            Apply(device);
            var sensors = device.Sensors?.Where(s => s is not null).ToList() ?? [];

            // Solar producer (all sources)
            if (!device.IsSolarProducer && IsSolarDevice(device))
                device.IsSolarProducer = true;
            if (device.IsSolarProducer)
            {
                if (device.Group == DeviceGroup.None) device.Group = DeviceGroup.Solar;
                DataPoolDevices.ApplySolarSensorDefaults(sensors);
            }

            // Technical devices: device temperature instead of room climate limits
            if (SensorWarningDefaults.IsTechnicalDeviceType(device.Type))
                foreach (var s in sensors) SensorWarningDefaults.ApplyDefaults(s, true);

            // Main value: light shows its state; typed devices get their fixed main sensor
            if (device.IsLight)
                foreach (var s in sensors) s.IsDefaultSensor = false;
            else if (!device.IsSolarProducer && sensors.Count > 0)
            {
                var typed = SensorTypes.GetMainSensorTypes(device.Type)
                    .Select(t => sensors.FirstOrDefault(s => s.Type == t)).FirstOrDefault(s => s is not null);
                var main = typed ?? sensors.FirstOrDefault(s => s.IsDefaultSensor) ?? SensorTypes.ResolveMainSensor(sensors, device.Type);
                foreach (var s in sensors) s.IsDefaultSensor = s == main;
            }

            // Gateways are excluded from multi-selection by default
            if (device.Type == DeviceType.Gateway)
                device.IncludeInSelection = false;
        }
    }
}
