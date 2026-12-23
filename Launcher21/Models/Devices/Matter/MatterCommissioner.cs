using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Launcher21.Models.Devices.Matter
{
    public sealed class MatterCommissioningException : Exception
    {
        public MatterCommissioningException(string message, Exception? inner = null) : base(message, inner) { }
    }

    public sealed class MatterWifiAuthException : Exception
    {
        public MatterWifiAuthException(string message) : base(message) { }
    }

    public sealed record MatterCommissioningResult(ulong NodeId, ulong FabricId, byte FabricIndex, IPEndPoint OperationalEndpoint);

    public sealed record MatterWifiCredentials(string Ssid, string Password);
    /// <summary>
    /// Commissioning eines Geräts in die eigene Fabric: PASE, ArmFailSafe, CSR, Root-Zertifikat, AddNOC, CASE, CommissioningComplete.
    /// Device Attestation (DAC/PAI-Prüfung) wird bewusst nicht geprüft; die Attestierungsdaten werden ignoriert.
    /// </summary>
    public static class MatterCommissioner
    {
        public const uint GeneralCommissioningCluster = 0x30;
        public const uint OperationalCredentialsCluster = 0x3E;
        private const ushort FailSafeSeconds = 120;
        private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

        private static async Task<T> Step<T>(string name, Func<Task<T>> action)
        {
            try
            {
                return await action().ConfigureAwait(false);
            }
            catch (TimeoutException ex)
            {
                throw new TimeoutException($"{name}: {ex.Message}", ex);
            }
        }

        /// <summary>Ermittelt nach AddNOC die operative Adresse (mDNS _matter._tcp) des Nodes.</summary>
        public delegate Task<IPEndPoint?> OperationalResolver(ulong compressedFabricId, ulong nodeId, CancellationToken ct);

        public const uint NetworkCommissioningCluster = 0x31;

        public static Task<MatterCommissioningResult> CommissionAsync(
            MatterUdpTransport transport, IPEndPoint remote, uint passcode, MatterFabric fabric, ulong nodeId,
            OperationalResolver resolver, MatterMrpParameters? mrp = null, CancellationToken ct = default) =>
            CommissionCoreAsync(transport, remote, transport, passcode, fabric, nodeId, resolver, mrp, null, ct);

        /// <summary>Provisioning (PASE) über einen beliebigen Transport (z. B. BLE) inkl. WLAN-Konfiguration; operativ über UDP.</summary>
        public static Task<MatterCommissioningResult> CommissionWithWifiAsync(
            IMatterTransport provisioningTransport, IPEndPoint provisioningRemote, MatterUdpTransport operationalTransport,
            uint passcode, MatterFabric fabric, ulong nodeId, MatterWifiCredentials wifi,
            OperationalResolver resolver, MatterMrpParameters? mrp = null, CancellationToken ct = default) =>
            CommissionCoreAsync(provisioningTransport, provisioningRemote, operationalTransport, passcode, fabric, nodeId, resolver, mrp, wifi, ct);

        private static async Task<MatterCommissioningResult> CommissionCoreAsync(
            IMatterTransport paseTransport, IPEndPoint remote, MatterUdpTransport transport, uint passcode, MatterFabric fabric, ulong nodeId,
            OperationalResolver resolver, MatterMrpParameters? mrp, MatterWifiCredentials? wifi, CancellationToken ct)
        {
            byte fabricIndex;
            using (var pase = await MatterPaseClient.EstablishAsync(paseTransport, remote, passcode, mrp, ct).ConfigureAwait(false))
            {
                var client = new MatterInteractionClient(pase.Channel);
                try
                {
                    fabricIndex = await ProvisionAsync(client, fabric, nodeId, ct).ConfigureAwait(false);
                    if (wifi != null)
                        await ConfigureWifiAsync(client, wifi, ct).ConfigureAwait(false);
                }
                catch
                {
                    await TryDisarmAsync(client).ConfigureAwait(false);
                    throw;
                }
            }

            var endpoint = await resolver(fabric.CompressedFabricId, nodeId, ct).ConfigureAwait(false)
                ?? throw new MatterCommissioningException(MatterCommissioningMessages.Format(MatterCommissioningMessage.DeviceNotFound));

            using var session = await MatterCaseClient.EstablishAsync(transport, endpoint, fabric, nodeId, mrp, ct).ConfigureAwait(false);
            var operational = new MatterInteractionClient(session.Channel);
            var complete = await operational.InvokeCheckedAsync(0, GeneralCommissioningCluster, 4, null, ct).ConfigureAwait(false);
            CheckErrorCode(complete.Fields, "CommissioningComplete");

            try
            {
                await operational.InvokeCheckedAsync(0, OperationalCredentialsCluster, 9,
                    w => w.StartStructure(1).PutString(0, "Launcher21").EndContainer(), ct).ConfigureAwait(false);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
            }

            return new MatterCommissioningResult(nodeId, fabric.FabricId, fabricIndex, endpoint);
        }

        /// <summary>Alle Schritte über die PASE-Session, bis das Gerät sein NOC erhalten hat. Gibt den FabricIndex zurück.</summary>
        public static async Task<byte> ProvisionAsync(MatterInteractionClient client, MatterFabric fabric, ulong nodeId, CancellationToken ct = default)
        {
            var arm = await Step("ArmFailSafe", () => client.InvokeCheckedAsync(0, GeneralCommissioningCluster, 0,
                w => w.StartStructure(1).PutUnsigned(0, FailSafeSeconds).PutUnsigned(1, 1).EndContainer(), ct, StepTimeout)).ConfigureAwait(false);
            CheckErrorCode(arm.Fields, "ArmFailSafe");

            var nonce = RandomNumberGenerator.GetBytes(32);
            var csrResponse = await Step("CSRRequest", () => client.InvokeCheckedAsync(0, OperationalCredentialsCluster, 4,
                w => w.StartStructure(1).PutBytes(0, nonce).EndContainer(), ct, StepTimeout)).ConfigureAwait(false);
            var nodePublicKey = ParseCsrResponse(csrResponse.Fields, nonce);

            await Step("AddTrustedRootCertificate", () => client.InvokeCheckedAsync(0, OperationalCredentialsCluster, 0x0B,
                w => w.StartStructure(1).PutBytes(0, fabric.RootCertificate).EndContainer(), ct, StepTimeout)).ConfigureAwait(false);

            var noc = fabric.IssueNoc(nodeId, nodePublicKey);
            var addNoc = await Step("AddNOC", () => client.InvokeCheckedAsync(0, OperationalCredentialsCluster, 6,
                w => w.StartStructure(1)
                    .PutBytes(0, noc)
                    .PutBytes(2, fabric.IpkEpochKey)
                    .PutUnsigned(3, MatterFabric.AdminSubject)
                    .PutUnsigned(4, fabric.VendorId)
                    .EndContainer(), ct, StepTimeout)).ConfigureAwait(false);

            var fields = addNoc.Fields ?? throw new MatterCommissioningException(MatterCommissioningMessages.Format(MatterCommissioningMessage.AddNocEmpty));
            byte status = (byte)(fields.GetUInt(0, 0xFF));
            if (status != 0)
                throw new MatterCommissioningException(MatterCommissioningMessages.Format(MatterCommissioningMessage.AddNocRejected, status));
            return (byte)(fields.GetUInt(1, 0));
        }

        /// <summary>Liest aus der CSRResponse den öffentlichen Schlüssel des Geräts (65 Byte) und prüft Nonce und CSR-Signatur.</summary>
        public static byte[] ParseCsrResponse(TlvNode? fields, byte[] expectedNonce)
        {
            if (fields == null)
                throw new MatterCommissioningException(MatterCommissioningMessages.Format(MatterCommissioningMessage.CsrEmpty));

            var elements = TlvNode.Parse(fields.Get(0).BytesValue);
            var csr = elements.Get(1).BytesValue;
            var echoedNonce = elements.Get(2).BytesValue;
            if (!CryptographicOperations.FixedTimeEquals(echoedNonce, expectedNonce))
                throw new MatterCommissioningException(MatterCommissioningMessages.Format(MatterCommissioningMessage.CsrNonceMismatch));

            try
            {
                var request = CertificateRequest.LoadSigningRequest(csr, HashAlgorithmName.SHA256, CertificateRequestLoadOptions.Default);
                var key = request.PublicKey.EncodedKeyValue.RawData;
                if (key.Length != 65 || key[0] != 0x04)
                    throw new MatterCommissioningException(MatterCommissioningMessages.Format(MatterCommissioningMessage.CsrInvalidKey));
                return key;
            }
            catch (CryptographicException ex)
            {
                throw new MatterCommissioningException(MatterCommissioningMessages.Format(MatterCommissioningMessage.CsrInvalid), ex);
            }
        }

        private static async Task ConfigureWifiAsync(MatterInteractionClient client, MatterWifiCredentials wifi, CancellationToken ct)
        {
            var ssid = System.Text.Encoding.UTF8.GetBytes(wifi.Ssid);
            var key = System.Text.Encoding.UTF8.GetBytes(wifi.Password);

            var add = await Step("AddOrUpdateWiFiNetwork", () => client.InvokeCheckedAsync(0, NetworkCommissioningCluster, 2,
                w => w.StartStructure(1).PutBytes(0, ssid).PutBytes(1, key).EndContainer(), ct, StepTimeout)).ConfigureAwait(false);
            CheckErrorCode(add.Fields, "AddOrUpdateWiFiNetwork");

            try
            {
                var connect = await client.InvokeCheckedAsync(0, NetworkCommissioningCluster, 6,
                    w => w.StartStructure(1).PutBytes(0, ssid).EndContainer(), ct, StepTimeout).ConfigureAwait(false);
                if (connect.Fields?.Find(0)?.UnsignedValue == 7)
                    throw new MatterWifiAuthException(MatterCommissioningMessages.Format(MatterCommissioningMessage.WifiRejected));
                CheckErrorCode(connect.Fields, "ConnectNetwork");
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException && !ct.IsCancellationRequested)
            {
                // Gerät wechselt ins WLAN und trennt dabei die BLE-Verbindung, bevor es antwortet
            }
        }

        private static void CheckErrorCode(TlvNode? fields, string step)
        {
            byte code = (byte)(fields?.Find(0)?.UnsignedValue ?? 0);
            if (code != 0)
                throw new MatterCommissioningException(MatterCommissioningMessages.Format(MatterCommissioningMessage.StepFailed, step, code));
        }

        private static async Task TryDisarmAsync(MatterInteractionClient client)
        {
            try
            {
                await client.InvokeAsync(0, GeneralCommissioningCluster, 0,
                    w => w.StartStructure(1).PutUnsigned(0, 0).PutUnsigned(1, 0).EndContainer()).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }
    }
}
