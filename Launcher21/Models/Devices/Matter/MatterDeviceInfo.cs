namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Per mDNS oder Persistenz bekannte Eckdaten eines Matter-Geräts.</summary>
    public sealed class MatterDeviceInfo
    {
        public ulong NodeId { get; set; }
        public ulong FabricId { get; set; }
        public ushort EndpointId { get; set; }
        public string IpAddress { get; set; } = string.Empty;
        public int Port { get; set; } = 5540;
        public ushort VendorId { get; set; }
        public ushort ProductId { get; set; }
        public ushort Discriminator { get; set; }
        public string? DeviceName { get; set; }
    }
}
