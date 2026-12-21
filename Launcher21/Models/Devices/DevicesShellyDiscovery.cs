using Android.Content;
using Android.Net.Wifi;
using Android.OS;
using Launcher21.Helpers;
using System.Text.Json;
using Tmds.MDns;

namespace Launcher21.Models.Devices
{
    public sealed class ShellyModelInfo(string friendlyName, DeviceType category, bool hasPowerMeter = false, int numOutputs = 1)
    {
        public string FriendlyName { get; init; } = friendlyName;
        public DeviceType Category { get; init; } = category;
        public bool HasPowerMeter { get; init; } = hasPowerMeter;
        public int NumOutputs { get; init; } = numOutputs;
    }

    public sealed class DevicesShellyDiscovery : IDisposable
    {
        private static DevicesShellyDiscovery? _instance;
        private static readonly Lock _instanceLock = new();
        private static readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

        private ServiceBrowser? _httpBrowser;
        private ServiceBrowser? _shellyBrowser;
        
        // ? FIX: Static dictionary with categorization for better device management
        // Prefix-based lookup: GetModelInfo() uses StartsWith with longest-match-wins,
        // so shortened keys match all regional (EU/UL) and hardware revision variants automatically.
        private static readonly Dictionary<string, ShellyModelInfo> _shellyModels = new(StringComparer.OrdinalIgnoreCase)
        {
            // -------------------------
            // GEN 1 - RELAYS & PLUGS
            // -------------------------
            { "SHSW-1", new("Shelly 1", DeviceType.Relay) },
            { "SHSW-PM", new("Shelly 1PM", DeviceType.Relay, hasPowerMeter: true) },
            { "SHSW-21", new("Shelly 2", DeviceType.Relay) },
            { "SHSW-25", new("Shelly 2.5", DeviceType.Relay, hasPowerMeter: true) },
            { "SHSW-44", new("Shelly 4Pro", DeviceType.Relay, hasPowerMeter: true) },
            { "SHSW-L", new("Shelly 1L", DeviceType.Relay) },
            { "SHPLG-S", new("Shelly Plug S", DeviceType.Plug) },
            { "SHPLG-U", new("Shelly Plug US", DeviceType.Plug) },
            { "SHPLG-EU", new("Shelly Plug EU", DeviceType.Plug) },
            { "SHPLG-PM", new("Shelly Plug PM", DeviceType.Plug, hasPowerMeter: true) },
            { "SHPLG-1", new("Shelly Plug", DeviceType.Plug) },
            { "SHPLG2-1", new("Shelly Plug", DeviceType.Plug) },
            { "SHPM", new("Shelly 1PM", DeviceType.Relay, hasPowerMeter: true) },
            { "SHRGBW2", new("Shelly RGBW2", DeviceType.Dimmer) },
            { "SHBDUO-1", new("Shelly Duo", DeviceType.Dimmer) },
            { "SHDM-1", new("Shelly Dimmer 1", DeviceType.Dimmer) },
            { "SHDM-2", new("Shelly Dimmer 2", DeviceType.Dimmer) },
            { "SHVIN-1", new("Shelly Vintage", DeviceType.Dimmer) },
            { "SHCB-1", new("Shelly Duo RGBW", DeviceType.Dimmer) },
            { "SHBLB-1", new("Shelly Bulb RGBW", DeviceType.Dimmer) },
            { "SHIX3-1", new("Shelly I3", DeviceType.Button) },
            { "SHBTN-1", new("Shelly Button 1", DeviceType.Button) },
            { "SHBTN-2", new("Shelly Button 2", DeviceType.Button) },

            // -------------------------
            // GEN 1 - ENERGY & SENSORS
            // -------------------------
            { "SHEM", new("Shelly EM", DeviceType.EnergyMeter, hasPowerMeter: true) },
            { "SHEM-3", new("Shelly 3EM", DeviceType.EnergyMeter, hasPowerMeter: true) },
            { "SHHT-1", new("Shelly H&T", DeviceType.TemperatureSensor) },
            { "SHDW-1", new("Shelly Door/Window 1", DeviceType.DoorWindowSensor) },
            { "SHDW-2", new("Shelly Door/Window 2", DeviceType.DoorWindowSensor) },
            { "SHWT-1", new("Shelly Flood", DeviceType.FloodSensor) },
            { "SHSM-01", new("Shelly Smoke", DeviceType.SmokeSensor) },
            { "SHGS-1", new("Shelly Gas", DeviceType.SmokeSensor) },
            { "SHMOS-01", new("Shelly Motion", DeviceType.MotionSensor) },
            { "SHMOS-02", new("Shelly Motion 2", DeviceType.MotionSensor) },
            { "SHUNI-1", new("Shelly UNI", DeviceType.Universal, numOutputs: 2) },
            { "SHSEN-1", new("Shelly Sense", DeviceType.GenericSensor, numOutputs: 0) },
            { "SHAIR-1", new("Shelly Air", DeviceType.Relay, hasPowerMeter: true) },
            { "SHHD-1", new("Shelly HD", DeviceType.Relay, hasPowerMeter: true, numOutputs: 2) },
            { "SHTRV-01", new("Shelly TRV", DeviceType.TRV) },

            // -------------------------
            // GEN 2 - SHELLY PLUS
            // -------------------------
            { "SNSW-001", new("Shelly Plus 1", DeviceType.Relay) },               // SNSW-001X16EU, SNSW-001X15UL, SNSW-001X8EU
            { "SNSW-001P", new("Shelly Plus 1PM", DeviceType.Relay, hasPowerMeter: true) },  // SNSW-001P16EU, SNSW-001P15UL
            { "SNSW-001P8", new("Shelly Plus 1PM Mini", DeviceType.Relay, hasPowerMeter: true) },  // SNSW-001P8EU (longer key wins)
            { "SNSW-002P", new("Shelly Plus 2PM", DeviceType.Relay, hasPowerMeter: true) },  // SNSW-002P16EU, SNSW-002P15UL
            { "SNSW-102P", new("Shelly Plus 2PM", DeviceType.Relay, hasPowerMeter: true) },  // SNSW-102P16EU
            { "SNSW-004P", new("Shelly Plus 4PM", DeviceType.Relay, hasPowerMeter: true) },  // SNSW-004P16EU, SNSW-004P15UL
            { "SNSW-003", new("Shelly Plus i4", DeviceType.InputDigital, numOutputs: 4) },    // SNSW-003X16EU, SNSW-003X15UL
            { "SNSW-003P", new("Shelly Plus i4 DC", DeviceType.InputDigital, numOutputs: 4) },// SNSW-003PEU
            { "SNSN-0D24", new("Shelly Plus i4 DC", DeviceType.InputDigital, numOutputs: 4) },
            { "SNSN-0013", new("Shelly Plus H&T", DeviceType.TemperatureSensor) },       // SNSN-0013A
            { "SNSN-0031", new("Shelly Plus 1PM", DeviceType.Relay, hasPowerMeter: true) },
            { "SNSN-0031Z", new("Shelly Plus Smoke", DeviceType.SmokeSensor) },             // longer key wins over SNSN-0031
            { "SNSN-0032", new("Shelly Plus 1", DeviceType.Relay) },
            { "SNSN-0033", new("Shelly Plus 2PM", DeviceType.Relay, hasPowerMeter: true) },
            { "SNSN-0034", new("Shelly Plus i4", DeviceType.InputDigital, numOutputs: 4) },
            { "SNSN-0046", new("Shelly RGBW PM", DeviceType.Dimmer, hasPowerMeter: true) },
            { "SNDC-0D4P", new("Shelly Plus RGBW PM", DeviceType.Dimmer, hasPowerMeter: true) },// SNDC-0D4P10WW
            { "SNDM-001", new("Shelly Plus Wall Dimmer", DeviceType.Dimmer) },               // SNDM-0013US
            { "SNDM-0010", new("Shelly Plus 0-10V Dimmer", DeviceType.Dimmer) },             // SNDM-00100WW
            { "SNSW-0EM", new("Shelly Plus EM", DeviceType.EnergyMeter, hasPowerMeter: true) },
            { "SNSW-0E3", new("Shelly Plus 3EM", DeviceType.EnergyMeter, hasPowerMeter: true) },
            { "SNPL-0011", new("Shelly Plus Plug S", DeviceType.Plug, hasPowerMeter: true) }, // SNPL-00110EU, SNPL-00112EU
            { "SNPM-001P", new("Shelly Plus PM Mini", DeviceType.Relay, hasPowerMeter: true) },// SNPM-001PCEU16
            { "S3SW-001P8", new("Shelly Plus 1PM Mini", DeviceType.Relay, hasPowerMeter: true) },// S3SW-001P8EU
            // -------------------------
            // GEN 2 - SHELLY PRO (DIN-Rail)
            // -------------------------
            { "SPSW-001", new("Shelly Pro 1", DeviceType.Relay) },                // SPSW-001X16EU, SPSW-001XE16EU, SPSW-001XE15UL
            { "SPSW-201", new("Shelly Pro 1", DeviceType.Relay) },                // SPSW-201XE16EU
            { "SPSW-001P", new("Shelly Pro 1PM", DeviceType.Relay, hasPowerMeter: true) },    // SPSW-001P16EU, SPSW-001PE16EU, SPSW-001PE15UL
            { "SPSW-201P", new("Shelly Pro 1PM", DeviceType.Relay, hasPowerMeter: true) },    // SPSW-201PE16EU, SPSW-201PE15UL
            { "SPSW-002P", new("Shelly Pro 2PM", DeviceType.Relay, hasPowerMeter: true) },    // SPSW-002P16EU, SPSW-002PE16EU
            { "SPSW-202P", new("Shelly Pro 2PM", DeviceType.Relay, hasPowerMeter: true) },    // SPSW-202PE16EU, SPSW-202PE15UL
            { "SPSW-002", new("Shelly Pro 2", DeviceType.Relay) },                // SPSW-002XE16EU, SPSW-002XE15UL
            { "SPSW-202", new("Shelly Pro 2", DeviceType.Relay) },                // SPSW-202XE16EU, SPSW-202XE12UL
            { "SPSW-003", new("Shelly Pro 3", DeviceType.Relay) },                // SPSW-003XE16EU, SPSW-003XE15UL
            { "SPSW-004P", new("Shelly Pro 4PM", DeviceType.Relay, hasPowerMeter: true) },    // SPSW-004P16EU, SPSW-004PE16EU, SPSW-004PE15UL
            { "SPSW-104P", new("Shelly Pro 4PM", DeviceType.Relay, hasPowerMeter: true) },    // SPSW-104PE16EU
            { "SPSW-0EM", new("Shelly Pro EM", DeviceType.EnergyMeter, hasPowerMeter: true) },
            { "SPEM-002C", new("Shelly Pro EM", DeviceType.EnergyMeter, hasPowerMeter: true) },// SPEM-002CEBEU50
            { "SPSW-0E3", new("Shelly Pro 3EM", DeviceType.EnergyMeter, hasPowerMeter: true) },
            { "SPEM-003C", new("Shelly Pro 3EM", DeviceType.EnergyMeter, hasPowerMeter: true) },// SPEM-003CEBEU, SPEM-003CEBEU63, SPEM-003CEBEU40, SPEM-003CEBEU400
            { "SPSW-101", new("Shelly Pro 1", DeviceType.Relay) },                 // SPSW-101XE16EU (v.0)
            { "SPSW-101P", new("Shelly Pro 1PM", DeviceType.Relay, hasPowerMeter: true) }, // SPSW-101PE16EU (v.0)
            { "SPSW-102P", new("Shelly Pro 2PM", DeviceType.Relay, hasPowerMeter: true) }, // SPSW-102PE16EU (v.0)
            { "SPSW-204P", new("Shelly Pro 4PM", DeviceType.Relay, hasPowerMeter: true) }, // SPSW-204PE16EU (V3)
            { "SPSH-002P", new("Shelly Pro Dual Cover PM", DeviceType.Cover) },             // SPSH-002PE16EU
            { "SPDM-001P", new("Shelly Pro Dimmer 1PM", DeviceType.Dimmer, hasPowerMeter: true) }, // SPDM-001PE01EU
            { "SPDM-002P", new("Shelly Pro Dimmer 2PM", DeviceType.Dimmer, hasPowerMeter: true) }, // SPDM-002PE01EU
            { "SPCC-001P", new("Shelly Pro Dimmer 0/1-10V PM", DeviceType.Dimmer, hasPowerMeter: true) }, // SPCC-001PE10EU
            { "SPDC-0D5P", new("Shelly Pro RGBWW PM", DeviceType.Dimmer, hasPowerMeter: true) },   // SPDC-0D5PE16EU
            { "SAWD-", new("Shelly Wall Display", DeviceType.Relay) },                     // SAWD-0A1XX10EU1, SAWD-2A1XX10EU1
            { "SNGW-BT", new("Shelly BLU Gateway", DeviceType.Gateway, numOutputs: 0) },   // SNGW-BT01
            { "SNSN-0024", new("Shelly Plus i4", DeviceType.InputDigital, numOutputs: 4) },// ? FIX: Was Pro 1, confirmed Plus i4 (SNSN-0024X)

            // -------------------------
            // GEN 3 / Mini DEVICES
            // -------------------------
            { "S3SW-001P", new("Shelly Plus 1PM Gen3", DeviceType.Relay, hasPowerMeter: true) },// S3SW-001P16EU (longer key S3SW-001P8 wins for Mini)
            { "S3PL-0011", new("Shelly Plus Plug S Gen3", DeviceType.Plug, hasPowerMeter: true) },// S3PL-00112EU
            { "S3PL-2011", new("Shelly Plus Plug S Gen3", DeviceType.Plug, hasPowerMeter: true) },// S3PL-20112EU
            { "S3PL-1011", new("Shelly Plus Plug S Gen3", DeviceType.Plug, hasPowerMeter: true) },// S3PL-10112EU
            { "S3EM-002C", new("Shelly EM Gen3", DeviceType.EnergyMeter, hasPowerMeter: true) },// S3EM-002CXCEU
            { "S3SW-001", new("Shelly 1 Gen3", DeviceType.Relay) },               // S3SW-001X16EU, S3SW-001X8EU
            { "S3EM-003C", new("Shelly 3EM Gen3", DeviceType.EnergyMeter, hasPowerMeter: true) },// S3EM-003CXCEU63
            { "S3PM-001P", new("Shelly Plus PM Mini Gen3", DeviceType.Relay, hasPowerMeter: true) },// S3PM-001PCEU16
            { "S3SW-002P", new("Shelly 2PM Gen3", DeviceType.Relay, hasPowerMeter: true) },// S3SW-002P16EU
            { "S3SN-0024", new("Shelly i4 Gen3", DeviceType.InputDigital, numOutputs: 4) },// S3SN-0024X
            { "S3SN-0U12", new("Shelly H&T Gen3", DeviceType.TemperatureSensor) },         // S3SN-0U12A
            { "S3DM-0A1", new("Shelly Dimmer Gen3", DeviceType.Dimmer) },                  // S3DM-0A101WWL, S3DM-0A1WW (DALI)
            { "S3DM-0010", new("Shelly Dimmer 0/1-10V PM Gen3", DeviceType.Dimmer) },       // S3DM-0010WW
            { "S3GW-", new("Shelly BLU Gateway Gen3", DeviceType.Gateway, numOutputs: 0) },// S3GW-1DBT001
            { "S3SH-", new("Shelly Shutter Gen3", DeviceType.Cover) },
            { "S3SW-0A2X", new("Shelly 2L Gen3", DeviceType.Relay) },                      // S3SW-0A2X4EUL
            { "S3SW-0A1X", new("Shelly 1L Gen3", DeviceType.Relay) },                      // S3SW-0A1X1EUL
            { "S3SN-0U53", new("Shelly The Pill Gen3", DeviceType.GenericSensor) },         // S3SN-0U53X
            { "S3PL-3011", new("Shelly Plug PM Gen3", DeviceType.Plug, hasPowerMeter: true) },// S3PL-30116EU, S3PL-30110EU
            { "S4PM-001P", new("Shelly 1PM Mini Gen3", DeviceType.Relay, hasPowerMeter: true) },// S4PM-001P16EU
            { "SNSN-0051", new("Shelly 1 Gen3", DeviceType.Relay) },
            { "SNSN-0052", new("Shelly 1PM Gen3", DeviceType.Relay, hasPowerMeter: true) },
            { "SNSN-0053", new("Shelly 2PM Gen3", DeviceType.Relay, hasPowerMeter: true) },
            { "SNSN-0054", new("Shelly i4 Gen3", DeviceType.InputDigital, numOutputs: 4) },

            // -------------------------
            // GEN 4 DEVICES
            // -------------------------
            { "SNSW-004", new("Shelly Plus 1 Gen 4", DeviceType.Relay) },
            { "SNSW-004PM", new("Shelly Plus 1PM Gen 4", DeviceType.Relay, hasPowerMeter: true) },
            { "SNSW-0042PM", new("Shelly Plus 2PM Gen 4", DeviceType.Relay, hasPowerMeter: true) },
            { "S4SW-001", new("Shelly 1 Gen 4", DeviceType.Relay) },              // S4SW-001X16EU, S4SW-001X8EU
            { "S4EM-001P", new("Shelly EM Gen 4", DeviceType.EnergyMeter, hasPowerMeter: true) },// S4EM-001PXCEU16
            { "S4SW-001P16", new("Shelly 1PM Gen 4", DeviceType.Relay, hasPowerMeter: true) },// S4SW-001P16EU
            { "S4SW-001P8", new("Shelly Plus 1PM Mini Gen 4", DeviceType.Relay, hasPowerMeter: true) },// S4SW-001P8EU
            { "S4SW-002P", new("Shelly 2PM Gen4", DeviceType.Relay, hasPowerMeter: true) }, // S4SW-002P16EU
            { "S4PL-004", new("Shelly Power Strip 4 Gen4", DeviceType.Plug, hasPowerMeter: true) },// S4PL-00416EU
            { "S4PL-001", new("Shelly Plug US Gen4", DeviceType.Plug) },                   // S4PL-00116US
            { "S4PL-00126", new("Shelly Plug S Gen4", DeviceType.Plug, hasPowerMeter: true) }, // S4PL-00126EU
            { "S4SN-0A24", new("Shelly i4 Gen4", DeviceType.InputDigital, numOutputs: 4) },  // S4SN-0A24X
            { "Shelly-X-MOD1", new("Shelly X MOD1", DeviceType.Relay) },                   // Shelly-X-MOD1-H8
            { "S4DM-", new("Shelly Dimmer Gen4", DeviceType.Dimmer) },                     // S4DM-0A101WWL

            { "SBDW-004", new("Shelly Door/Window Gen 4", DeviceType.DoorWindowSensor) },
            { "SFFL-004", new("Shelly Flood Gen 4", DeviceType.FloodSensor) },
            { "SDST-004", new("Shelly Distance Gen 4", DeviceType.DistanceSensor) },
            { "SHTH-004", new("Shelly H&T Gen 4", DeviceType.TemperatureSensor) },
            { "SBMS-004", new("Shelly Motion Gen 4", DeviceType.MotionSensor) },
            { "SPPL-001", new("Shelly The Pill", DeviceType.Relay) },

            // -------------------------
            // BLU - BLUETOOTH DEVICES
            // -------------------------
            { "SBBT-002", new("Shelly BLU Button 1", DeviceType.Button) },
            { "SBHT-003", new("Shelly BLU H&T", DeviceType.TemperatureSensor) },     // SBHT-003C
            { "SBDI-003", new("Shelly BLU Distance", DeviceType.DistanceSensor) },  // SBDI-003E
            { "SBFL-002", new("Shelly BLU Flood", DeviceType.FloodSensor) },
            { "SBBT-004CEU", new("Shelly BLU Wall Switch 4", DeviceType.Button) },
            { "SBBT-004CUS", new("Shelly BLU RC Button 4", DeviceType.Button) },
            { "SBDW-002", new("Shelly BLU Door/Window", DeviceType.DoorWindowSensor) },
            { "SBTH-002", new("Shelly BLU TH", DeviceType.TemperatureSensor) },
            { "SBMS-002", new("Shelly BLU Motion", DeviceType.MotionSensor) },
            { "SBMO-003", new("Shelly BLU Motion", DeviceType.MotionSensor) },      // SBMO-003Z
            { "SBTR-001", new("Shelly BLU TRV", DeviceType.TRV) },               // SBTR-001AEU
            { "BLU-HT", new("Shelly BLU H&T", DeviceType.TemperatureSensor) },
            { "BLU-DW", new("Shelly BLU Door/Window", DeviceType.DoorWindowSensor) },
            { "BLU-M", new("Shelly BLU Motion", DeviceType.MotionSensor) },
            { "BLU-BTN", new("Shelly BLU Button", DeviceType.Button) },

            // -------------------------
            // SENSORS (New Generation)
            // -------------------------
            { "S4SN-0071", new("Shelly Flood Gen4", DeviceType.FloodSensor) },    // S4SN-0071A

            // -------------------------
            // GEN 2 - SHELLY UNI
            // -------------------------
            { "SNSN-0043", new("Shelly Uni Gen2", DeviceType.Universal, numOutputs: 2) },
        };
        private bool _disposed;
        private bool _isDiscovering;
        private CancellationTokenSource? _discoveryCts;
        private WifiManager.MulticastLock? _multicastLock;
        private readonly HashSet<string> _discoveredMacs = new(StringComparer.OrdinalIgnoreCase);

        private const int DeviceCheckTimeoutMs = 15000;  // Increased to 15s for battery-powered devices (TRV, H&T, sensors)

        private static readonly HttpClient _httpClient = new()
        {
            Timeout = TimeSpan.FromMilliseconds(DeviceCheckTimeoutMs)
        };




        public event EventHandler<DiscoveredDevice>? ShellyDeviceFound;
        public event EventHandler<DiscoveredDevice>? ShellyDeviceChanged;
        public event EventHandler<DiscoveredDevice>? ShellyBluetoothDeviceFound;
        public event EventHandler<string>? ServiceRemoved;

        private DevicesShellyDiscovery()
        {
        }


        public static DevicesShellyDiscovery? GetInstance()
        {
            if (_instance is null)
            {
                lock (_instanceLock)
                {
                    _instance ??= new DevicesShellyDiscovery();
                }
            }
            return _instance;
        }

        public Task StartDiscovery()
        {
            try
            {
                if (_isDiscovering)
                {
                    return Task.CompletedTask;
                }

                // Create new cancellation token for this discovery session
                _discoveryCts?.Cancel();
                _discoveryCts?.Dispose();
                _discoveryCts = new CancellationTokenSource();

                _isDiscovering = true;
                _discoveredMacs.Clear();

                // ? FIX: Acquire MulticastLock for reliable mDNS on Android
                try
                {
                    var wifiManager = (WifiManager?)Android.App.Application.Context.GetSystemService(Context.WifiService);
                    if (wifiManager != null)
                    {
                        _multicastLock = wifiManager.CreateMulticastLock("ShellyDiscoveryLock");
                        _multicastLock?.SetReferenceCounted(true);
                        _multicastLock?.Acquire();
                    }
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                // ? FIX: Always stop and recreate browser to ensure fresh discovery
                // Reusing causes cached events to be missed
                if (_httpBrowser != null)
                {
                    try
                    {
                        _httpBrowser.StopBrowse();
                        _httpBrowser.ServiceAdded -= OnServiceAdded;
                        _httpBrowser.ServiceChanged -= OnServiceChanged;
                        _httpBrowser.ServiceRemoved -= OnServiceRemoved;
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    _httpBrowser = null;
                }

                if (_shellyBrowser != null)
                {
                    try
                    {
                        _shellyBrowser.StopBrowse();
                        _shellyBrowser.ServiceAdded -= OnServiceAdded;
                        _shellyBrowser.ServiceChanged -= OnServiceChanged;
                        _shellyBrowser.ServiceRemoved -= OnServiceRemoved;
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    _shellyBrowser = null;
                }
                
                // Create fresh browser
                _httpBrowser = new ServiceBrowser();
                _httpBrowser.ServiceAdded += OnServiceAdded;
                _httpBrowser.ServiceChanged += OnServiceChanged;
                _httpBrowser.ServiceRemoved += OnServiceRemoved;

                _shellyBrowser = new ServiceBrowser();
                _shellyBrowser.ServiceAdded += OnServiceAdded;
                _shellyBrowser.ServiceChanged += OnServiceChanged;
                _shellyBrowser.ServiceRemoved += OnServiceRemoved;
                
                
                bool anyServiceStarted = false;
                
                try
                        {
                            _httpBrowser.StartBrowse("_http._tcp");
                            anyServiceStarted = true;
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        try
                        {
                            _shellyBrowser.StartBrowse("_shelly._tcp");
                            anyServiceStarted = true;
                        }
                        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

                        if (!anyServiceStarted)
                        {
                        }


                        // Return a task that completes when discovery is actually running
                        return Task.CompletedTask;
                    }
                    catch (Exception)
                    {
                        _isDiscovering = false;
                        return Task.CompletedTask;
                    }
                }

        public void StopDiscovery()
        {
            try
            {
                if (!_isDiscovering)
                {
                    return;
                }

                
                // Cancel all ongoing operations
                _discoveryCts?.Cancel();
                
                // ? FIX: Release MulticastLock
                if (_multicastLock != null)
                {
                    try
                    {
                        if (_multicastLock.IsHeld)
                        {
                            _multicastLock.Release();
                        }
                    }
                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                    _multicastLock = null;
                }

                // Mark as not discovering to prevent new operations
                _isDiscovering = false;
                
                // Stop and dispose the browser to force fresh discovery next time
                if (_httpBrowser != null)
                {
                    _httpBrowser.StopBrowse();
                    _httpBrowser.ServiceAdded -= OnServiceAdded;
                    _httpBrowser.ServiceChanged -= OnServiceChanged;
                    _httpBrowser.ServiceRemoved -= OnServiceRemoved;
                    _httpBrowser = null;
                }

                if (_shellyBrowser != null)
                {
                    _shellyBrowser.StopBrowse();
                    _shellyBrowser.ServiceAdded -= OnServiceAdded;
                    _shellyBrowser.ServiceChanged -= OnServiceChanged;
                    _shellyBrowser.ServiceRemoved -= OnServiceRemoved;
                    _shellyBrowser = null;
                }


                }
                catch (Exception)
                {
                    _isDiscovering = false;
                }
            }

        private async void OnServiceAdded(object? sender, ServiceAnnouncementEventArgs e)
        {
            try
            {
                if (!_isDiscovering)
                {
                    return;
                }
                
                await ProcessServiceAnnouncement(e, ShellyDeviceFound);

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async void OnServiceChanged(object? sender, ServiceAnnouncementEventArgs e)
        {
            try
            {
                if (!_isDiscovering)
                {
                    return;
                }
                
                await ProcessServiceAnnouncement(e, ShellyDeviceChanged);

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private async Task ProcessServiceAnnouncement(ServiceAnnouncementEventArgs e, EventHandler<DiscoveredDevice>? handler)
        {
            if (handler is null) return;

            // Get cancellation token at start to ensure consistency
            var cts = _discoveryCts;
            if (cts == null || cts.IsCancellationRequested || _disposed)
            {
                return;
            }

            try
            {

                foreach (var addr in e.Announcement.Addresses)
                {
                    // Check cancellation before processing each address
                    if (cts.IsCancellationRequested || _disposed)
                    {
                        return;
                    }

                    try
                    {
                        // Skip IPv6 link-local addresses (fe80::) - not reachable via HTTP
                        string addrStr = addr.ToString();
                        if (addrStr.StartsWith("fe80", StringComparison.OrdinalIgnoreCase) ||
                            addrStr.Contains('%'))
                        {
                            continue;
                        }

                        // Use the announced IP directly - Android cannot resolve .local hostnames via HTTP
                        string ipAddress = BuildDeviceAddress(addr, e.Announcement.Port);


                        if (!DataPoolDevices.IsLocalNetworkAvailable())
                        {
                            continue;
                        }

                        using var checkCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(DeviceCheckTimeoutMs));
                        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(checkCts.Token, cts.Token);

                        var shellyInfo = await IsShellyDevice(ipAddress, linkedCts.Token);

                        
                        if (shellyInfo is null)
                        {
                            continue;
                        }

                        string? ssid = WifiHelper.GetCurrentSSID();

                        // Skip duplicate: same device discovered via both _http._tcp and _shelly._tcp
                        if (handler == ShellyDeviceFound && !_discoveredMacs.Add(shellyInfo.Mac))
                        {
                            break;
                        }

                        handler.Invoke(this, new DiscoveredDevice(
                            networkName: e.Announcement.Hostname,
                            networkAddress: ipAddress,
                            macAddress: shellyInfo.Mac,
                            sourceType: DeviceSourceType.Shelly,
                            deviceName: shellyInfo.Name,
                            deviceType: shellyInfo.Type,
                            generation: shellyInfo.Gen,
                            numOutputs: shellyInfo.NumOutputs,
                            wifiSSID: ssid));
                        
                        // ? NEW: Discover BT sensors connected via this Shelly device (Gen2+ only)
                        if (shellyInfo.Gen >= 2)
                        {
                            
                            if (ShellyBluetoothDeviceFound is null)
                            {
                            }
                            
                            try
                            {
                                var btSensors = await GetBluetoothSensorsAsync(ipAddress, shellyInfo.Mac, ssid, linkedCts.Token);
                                
                                                foreach (var btSensor in btSensors)
                                                {
                                                    ShellyBluetoothDeviceFound?.Invoke(this, btSensor);
                                                }
                                            }
                                            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                        }
                                        else
                                        {
                                        }

                                        // Break after successful identification to prevent redundant processing for same device (e.g. IPv4 and IPv6)
                                        break;
                                    }
                                    catch (System.OperationCanceledException)
                                    {
                                    }
                                    catch (HttpRequestException)
                                    {
                                    }
                                    catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
                                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private void OnServiceRemoved(object? sender, ServiceAnnouncementEventArgs e)
        {
            try
            {
                foreach (var addr in e.Announcement.Addresses)
                {
                    ServiceRemoved?.Invoke(this, addr.ToString());
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        private static string BuildDeviceAddress(System.Net.IPAddress address, ushort port)
        {
            string host = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                ? $"[{address}]"
                : address.ToString();

            return port is 0 or 80 ? $"http://{host}/" : $"http://{host}:{port}/";
        }

        internal async Task<ShellyDeviceInfo?> IsShellyDevice(string ipAddress, CancellationToken token = default)
        {
            // ? FIX: Simple retry logic for reliability
            int maxRetries = 3;
            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    if (attempt > 1 && !token.IsCancellationRequested)
                    {
                        // Small delay before retry
                        await Task.Delay(500, token);
                    }

                    // Try Gen2+ devices first
                    try
                    {
                        using var response = await _httpClient.GetAsync(new Uri(ipAddress + "rpc/Shelly.GetDeviceInfo"), token);
                    if (response.IsSuccessStatusCode)
                    {
                        var json = await response.Content.ReadAsStringAsync(token);
                        
                        // ? DEBUG: Log raw JSON to inspect values
                        
                        var deviceInfo = JsonSerializer.Deserialize<ShellyGen2DeviceInfo>(json, _jsonOptions);

                        if (deviceInfo?.id is not null)
                        {
                            
                            // ? FIX: Use friendly name if default name is technical (e.g. "shellyplus1-...")
                            string rawName = deviceInfo.name ?? deviceInfo.id;
                            string modelCode = deviceInfo.model ?? "Unknown";
                            string fullTypeStr = modelCode + (string.IsNullOrEmpty(deviceInfo.app) ? "" : " " + deviceInfo.app);
                            
                            // Pass modelCode (clean) for friendly name lookup
                            string friendlyName = GetFriendlyName(rawName, modelCode, 2);
                            
                            // If returned name equals modelCode (lookup failed), try to append App info for better Context
                            if (friendlyName == modelCode && !string.IsNullOrEmpty(deviceInfo.app))
                            {
                                friendlyName = fullTypeStr;
                            }

                            return new ShellyDeviceInfo
                            {
                                Mac = deviceInfo.id,
                                Name = friendlyName,
                                // ? FIX: Include app name in Type to assist classification (e.g. "SNHF-001P16EU PlusFlood")
                                Type = fullTypeStr,
                                Gen = 2,
                                NumOutputs = GetModelInfo(modelCode)?.NumOutputs ?? GetModelInfo(fullTypeStr)?.NumOutputs ?? (deviceInfo.profile?.StartsWith("switch:") == true ? 1 : 0)
                            };
                        }

                    }
                }
                catch (Exception exGen2) { Android.Util.Log.Debug("Launcher21.Discovery", $"Gen2 {ipAddress}: {exGen2.GetType().Name} {exGen2.Message}"); /* Try Gen1 fallback */ }

                // Try Gen1 devices
                try
                {
                    using var response = await _httpClient.GetAsync(new Uri(ipAddress + "shelly"), token);
                    if (response.IsSuccessStatusCode)
                    {
                        var json = await response.Content.ReadAsStringAsync(token);
                        var deviceInfo = JsonSerializer.Deserialize<ShellyGen1DeviceInfo>(json, _jsonOptions);

                        if (deviceInfo?.type is not null)
                        {
                            
                            string rawName = deviceInfo.name ?? deviceInfo.type;
                            string friendlyName = GetFriendlyName(rawName, deviceInfo.type, 1);

                            return new ShellyDeviceInfo
                            {
                                Mac = !string.IsNullOrEmpty(deviceInfo.mac) ? deviceInfo.mac : "IP_" + ipAddress,
                                Name = friendlyName,
                                Type = deviceInfo.type,
                                Gen = 1,
                                NumOutputs = deviceInfo.num_outputs ?? GetModelInfo(deviceInfo.type)?.NumOutputs ?? 1
                            };
                        }

                    }
                    else
                    {
                    }
                }
                catch { /* Not a Shelly */ }

                    return null;
                }
                catch (TaskCanceledException)
                {
                    // Don't retry if cancelled
                    if (token.IsCancellationRequested) return null;
                    // Otherwise it's a timeout, try next attempt
                }
                catch (HttpRequestException)
                {
                }
                catch (ObjectDisposedException)
                {
                    return null;
                }
                catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            } // End retry loop

            return null;
        }

        public static string GetFriendlyName(string currentName, string type, int _gen)
        {
            if (string.IsNullOrWhiteSpace(currentName)) return GetShellyModel(type); // ? FIX: Use lookup if name is empty

            // ? FIX: Enhanced technical name detection
            // Check if name is "technical" - either:
            // 1. Classic: "shelly1-123456", "shellyplus1-...", "shellyflood-..."
            // 2. Model code: "S4SW-001X16EU", "SNSW-004PM", "SPSW-001PE16EU"
            // 3. Model code with app: "S4SW-001X16EU S1G4"
            
            bool isTechnical = false;
            
            // Check for classic shelly names
            if (currentName.StartsWith("shelly", StringComparison.OrdinalIgnoreCase) 
                && currentName.Any(char.IsDigit))
            {
                isTechnical = true;
            }
            // Check if it starts with known model code prefixes
            else if (currentName.StartsWith("SHSW-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHPLG-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHEM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHHT-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHDW-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHWT-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHSM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHMOS-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHUNI-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHTRV-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("STRV-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHRGBW", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHBDUO-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHPM", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHDM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHVIN-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHCB-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHBLB-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHIX3-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHBTN-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHGS-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SNSW-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SNSN-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SNPL-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SNPM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SNDC-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SNDM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SPSW-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SPEM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SPSH-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SPDM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SPCC-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SPDC-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SNGW-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SAWD-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S3SW-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S3PL-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S3EM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S3PM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S3SN-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S3DM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S3GW-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S3SH-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S4PM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S4SW-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S4EM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S4SN-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S4PL-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("S4DM-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SBDW-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SFFL-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SDST-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SHTH-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SBMS-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SPPL-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SBBT-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SBTH-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("SBTR-", StringComparison.OrdinalIgnoreCase) ||
                     currentName.StartsWith("BLU-", StringComparison.OrdinalIgnoreCase))
            {
                isTechnical = true;
            }

            if (!isTechnical) return currentName;

            return GetShellyModel(type); // ? FIX: Use lookup if name is technical
        }

        internal static ShellyModelInfo? GetModelInfo(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;

            // 1. Exact match
            if (_shellyModels.TryGetValue(code, out var info)) return info;

            // 2. StartsWith match (longest match wins) - Handle suffixes like "S4SW-001X16EU S1G4ZB"
            var bestMatch = _shellyModels.Keys
                .Where(k => code.StartsWith(k, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(k => k.Length)
                .FirstOrDefault();

            if (bestMatch != null) return _shellyModels[bestMatch];

            // 3. Fallback: Detect category from Gen2 app name (e.g., "SNSN-XXXX PlusUni")
            if (code.Contains(' '))
            {
                string app = code.Split(' ', 2)[1];
                string appLower = app.ToLowerInvariant();
                if (appLower.Contains("uni"))
                    return new ShellyModelInfo("Shelly Uni", DeviceType.Universal, numOutputs: 2);
                if (appLower.Contains("i4") || appLower.Contains("input"))
                    return new ShellyModelInfo("Shelly i4", DeviceType.InputDigital, numOutputs: 4);
                if (appLower.Contains("motion"))
                    return new ShellyModelInfo("Shelly Motion", DeviceType.MotionSensor);
                if (appLower.Contains("flood"))
                    return new ShellyModelInfo("Shelly Flood", DeviceType.FloodSensor);
                if (appLower.Contains("smoke"))
                    return new ShellyModelInfo("Shelly Smoke", DeviceType.SmokeSensor);
                if (appLower.Contains("dimmer") || appLower.Contains("rgbw"))
                    return new ShellyModelInfo("Shelly Dimmer", DeviceType.Dimmer);
                if (appLower.Contains("ht") || appLower.Contains("temperature"))
                    return new ShellyModelInfo("Shelly H&T", DeviceType.TemperatureSensor);
                if (appLower.Contains("door") || appLower.Contains("window") || appLower.Contains("dw"))
                    return new ShellyModelInfo("Shelly Door/Window", DeviceType.DoorWindowSensor);
                if (appLower.Contains("plug"))
                    return new ShellyModelInfo("Shelly Plug", DeviceType.Plug, hasPowerMeter: true);
                if (appLower.Contains("gateway") || appLower.Contains("gw"))
                    return new ShellyModelInfo("Shelly BLU Gateway", DeviceType.Gateway, numOutputs: 0);
            }

            return null;
        }

        public static string GetShellyModel(string code)
        {
            var info = GetModelInfo(code);
            return info?.FriendlyName ?? (string.IsNullOrWhiteSpace(code) ? "Shelly" : code);
        }

        /// <summary>
        /// ? UNIFIED: Get DeviceType for a Shelly model code
        /// </summary>
        public static DeviceType GetDeviceType(string code)
        {
            return GetModelInfo(code)?.Category ?? DeviceType.Unknown;
        }

        public static bool HasPowerMeter(string code)
        {
            return GetModelInfo(code)?.HasPowerMeter ?? false;
        }

        public static int GetNumOutputs(string code)
        {
            return GetModelInfo(code)?.NumOutputs ?? 1;
        }

        /// <summary>
        /// Discovers BT sensors connected via a Shelly gateway device
        /// </summary>
        /// <param name="ipAddress">Base URL of the Shelly device (e.g., "http://192.168.1.100/")</param>
        /// <param name="gatewayMac">MAC address of the gateway device for ConnectedViaDeviceId</param>
        /// <param name="token">Cancellation token</param>
        /// <returns>List of discovered BT sensor devices</returns>
        internal async Task<List<DiscoveredDevice>> GetBluetoothSensorsAsync(
            string ipAddress, 
            string gatewayMac, 
            string? wifiSSID,
            CancellationToken token = default)
        {
            var result = new List<DiscoveredDevice>();




            try
            {
                // Use Shelly.GetComponents API directly - this is the most reliable method
                // as it contains all bthomedevice:* components with their config and status
                var btDevices = await GetBluetoothSensorsFromComponentsAsync(ipAddress, gatewayMac, wifiSSID, token);
                
                if (btDevices.Count > 0)
                {
                    return btDevices;
                }

                // Older gateways (e.g. SNGW-BT01) have no bthomedevice components -
                // their BLU devices are only listed via BLE.CloudRelay.ListInfos
                foreach (var relay in await DevicesShellyBTParser.GetCloudRelayDevicesAsync(_httpClient, ipAddress, token))
                {
                    // Devices without current data (e.g. after a firmware update, or sleeping) are still added -
                    // the model is completed later from Shelly Cloud or the next BTHome packet
                    var (modelCode, _) = DevicesShellyBTParser.InferModel(relay);

                    string friendlyName = !string.IsNullOrEmpty(relay.Name)
                        ? relay.Name
                        : $"{GetShellyModel(modelCode)} {relay.Mac[^4..]}";

                    result.Add(new DiscoveredDevice(
                        networkName: relay.Mac,
                        networkAddress: ipAddress,
                        macAddress: relay.Mac,
                        sourceType: DeviceSourceType.ShellyBluetooth,
                        deviceName: friendlyName,
                        deviceType: modelCode,
                        generation: 0,
                        numOutputs: 0,
                        wifiSSID: wifiSSID,
                        connectedViaDeviceId: gatewayMac));
                }

                return result;
            }
            catch (HttpRequestException)
            {
                // 404 = Device doesn't support BTHome, which is fine
            }
            catch (TaskCanceledException)
            {
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

            return result;
        }

        /// <summary>
        /// Alternative method to get BT sensors from Shelly.GetComponents API
        /// Extracts bthomedevice:* components which represent complete BT devices
        /// </summary>
        private async Task<List<DiscoveredDevice>> GetBluetoothSensorsFromComponentsAsync(
            string ipAddress,
            string gatewayMac,
            string? wifiSSID,
            CancellationToken token = default)
        {
            var result = new List<DiscoveredDevice>();
            
            try
            {
                // Track unique BTHome device addresses to avoid duplicates
                var seenAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Shelly.GetComponents is paginated - fetch all pages, otherwise
                // bthomedevice:* entries beyond the first page are missed
                int offset = 0;
                int total = int.MaxValue;
                while (offset < total)
                {
                using var response = await _httpClient.GetAsync(new Uri($"{ipAddress}rpc/Shelly.GetComponents?offset={offset}"), token);

                if (!response.IsSuccessStatusCode)
                {
                    break;
                }

                var json = await response.Content.ReadAsStringAsync(token);

                using var doc = System.Text.Json.JsonDocument.Parse(json);

                if (doc.RootElement.TryGetProperty("total", out var totalProp) && totalProp.TryGetInt32(out int t))
                {
                    total = t;
                }

                if (!doc.RootElement.TryGetProperty("components", out var componentsArray))
                {
                    break;
                }

                int componentsInPage = componentsArray.GetArrayLength();
                if (componentsInPage == 0)
                {
                    break;
                }
                offset += componentsInPage;

                foreach (var comp in componentsArray.EnumerateArray())
                {
                    if (!comp.TryGetProperty("key", out var keyProp))
                        continue;
                        
                    string key = keyProp.GetString() ?? "";
                    
                    // Only look for bthomedevice:* (the actual BT device entries)
                    // bthomesensor:* are individual sensor values, not the devices themselves
                    if (!key.StartsWith("bthomedevice:", StringComparison.OrdinalIgnoreCase))
                        continue;
                    
                    
                    // Get config.addr for MAC address
                    if (!comp.TryGetProperty("config", out var configProp))
                    {
                        continue;
                    }
                    
                    if (!configProp.TryGetProperty("addr", out var addrProp))
                    {
                        continue;
                    }
                    
                    string? btAddress = addrProp.GetString();
                    if (string.IsNullOrEmpty(btAddress))
                        continue;
                    
                    // Skip if we've already seen this BT device
                    if (seenAddresses.Contains(btAddress))
                        continue;
                    
                    seenAddresses.Add(btAddress);
                    
                    // Normalize MAC address (remove colons, uppercase)
                    string btMac = btAddress.Replace(":", "").ToUpperInvariant();
                    
                    // Get device name from config (may be null)
                    string? btName = null;
                    if (configProp.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        btName = nameProp.GetString();
                    }
                    
                    // Get model_id from attrs to determine device type
                    string modelCode = "Unknown";
                    DeviceType deviceType = DeviceType.GenericSensor;
                    
                    if (comp.TryGetProperty("attrs", out var attrsProp) &&
                        attrsProp.TryGetProperty("model_id", out var modelIdProp) &&
                        modelIdProp.TryGetInt32(out int modelId))
                    {
                        // Map Shelly BLU model_id to model codes
                        // Based on Shelly documentation and observed values:
                        // 1 = SBBT-002 (Button)
                        // 2 = SBDW-002 (Door/Window)
                        // 3 = SBHT-003C (H&T) or SBTH-002
                        // 5 = SBMS-002 (Motion)
                        (modelCode, deviceType) = DevicesShellyBTParser.MapModelId(modelId);
                        
                    }
                    
                    // Use friendly name lookup
                    string friendlyName = btName ?? GetShellyModel(modelCode);
                    if (modelCode != "Unknown" && string.IsNullOrEmpty(btName))
                    {
                        friendlyName = GetShellyModel(modelCode);
                        deviceType = GetDeviceType(modelCode);
                    }
                    
                    
                    var discoveredDevice = new DiscoveredDevice(
                        networkName: btAddress,
                        networkAddress: ipAddress,
                        macAddress: btMac,
                        sourceType: DeviceSourceType.ShellyBluetooth,
                        deviceName: friendlyName,
                        deviceType: modelCode,
                        generation: 0,
                        numOutputs: 0,
                        wifiSSID: wifiSSID,
                        connectedViaDeviceId: gatewayMac
                    );
                    
                    result.Add(discoveredDevice);
                }
                }

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            
            return result;
        }

        public void Dispose()
        {
            if (_disposed) return;

            try
            {
                
                // Mark as disposed first to prevent race conditions
                _disposed = true;
                
                // Stop discovery if running
                if (_isDiscovering)
                {
                    StopDiscovery();
                }

                // Dispose cancellation token
                _discoveryCts?.Cancel();
                _discoveryCts?.Dispose();
                _discoveryCts = null;

                // Unsubscribe from events
                if (_httpBrowser != null)
                {
                    _httpBrowser.ServiceAdded -= OnServiceAdded;
                    _httpBrowser.ServiceChanged -= OnServiceChanged;
                    _httpBrowser.ServiceRemoved -= OnServiceRemoved;
                    _httpBrowser = null;
                }

                if (_shellyBrowser != null)
                {
                    _shellyBrowser.ServiceAdded -= OnServiceAdded;
                    _shellyBrowser.ServiceChanged -= OnServiceChanged;
                    _shellyBrowser.ServiceRemoved -= OnServiceRemoved;
                    _shellyBrowser = null;
                }
                
                // Clear instance to allow recreation
                lock (_instanceLock)
                {
                    _instance = null;
                }

                
                GC.SuppressFinalize(this);

            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Internal helper classes for JSON deserialization
        internal sealed class ShellyDeviceInfo
        {
            public string Mac { get; set; } = string.Empty;
            public string Name { get; set; } = string.Empty;
            public string Type { get; set; } = string.Empty;
            public int Gen { get; set; }
            public int NumOutputs { get; set; }
        }

        private sealed class ShellyGen2DeviceInfo
        {
            public string? id { get; set; }
            public string? mac { get; set; }
            public string? model { get; set; }
            public int? gen { get; set; }
            public string? fw_id { get; set; }
            public string? ver { get; set; }
            public string? app { get; set; }
            public string? name { get; set; }
            public string? profile { get; set; }
        }

        private sealed class ShellyGen1DeviceInfo
        {
            public string? type { get; set; }
            public string? mac { get; set; }
            public string? name { get; set; }
            public int? num_outputs { get; set; }
        }

        // BTHome JSON deserialization classes for BT sensor discovery
        private sealed class BTHomeDevicesResponse
        {
            public List<BTHomeDevice>? devices { get; set; }
        }

        private sealed class BTHomeDevice
        {
            public string? address { get; set; }  // BT MAC address like "A4:C1:38:12:34:56"
            public bool paired { get; set; }
            public long? last_seen { get; set; }
            public string? name { get; set; }     // User-defined name (if set)
            public string? model { get; set; }    // Model code like "SBDW-002", "SBTH-002"
            public Dictionary<string, object>? objects { get; set; }  // Sensor values
        }
    }
}
