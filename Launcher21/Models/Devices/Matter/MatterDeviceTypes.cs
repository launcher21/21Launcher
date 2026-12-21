namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Zuordnung der Matter-Device-Type-ID (TXT-Key DT) zu einer lesbaren Bezeichnung.</summary>
    public static class MatterDeviceTypes
    {
        private static readonly Dictionary<uint, string> Names = new()
        {
            [0x000A] = "Türschloss",
            [0x000E] = "Bridge",
            [0x000F] = "Taster",
            [0x0015] = "Kontaktsensor",
            [0x0017] = "PV-Anlage",
            [0x0018] = "Batteriespeicher",
            [0x0073] = "Waschmaschine",
            [0x0075] = "Geschirrspüler",
            [0x007C] = "Trockner",
            [0x0078] = "Kochfeld",
            [0x0079] = "Mikrowelle",
            [0x007B] = "Backofen",
            [0x050C] = "Wallbox",
            [0x0022] = "Lautsprecher",
            [0x0028] = "Videoplayer",
            [0x002B] = "Ventilator",
            [0x0043] = "Wassermelder",
            [0x0076] = "Rauchmelder",
            [0x0100] = "Lampe",
            [0x0101] = "Lampe (dimmbar)",
            [0x010A] = "Steckdose",
            [0x010B] = "Steckdose (dimmbar)",
            [0x010C] = "Lampe (Farbtemperatur)",
            [0x010D] = "Lampe (Farbe)",
            [0x0103] = "Lichtschalter",
            [0x0104] = "Dimmer",
            [0x0107] = "Bewegungssensor",
            [0x0202] = "Rollladen/Jalousie",
            [0x0301] = "Thermostat",
            [0x0302] = "Temperatursensor",
            [0x0307] = "Feuchtesensor"
        };

        public static bool TryGetName(uint deviceType, out string name)
        {
            if (deviceType != 0 && Names.TryGetValue(deviceType, out var n))
            {
                name = n;
                return true;
            }
            name = string.Empty;
            return false;
        }
    }
}
