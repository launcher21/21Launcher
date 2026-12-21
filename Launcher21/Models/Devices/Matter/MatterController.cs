using System.Net;
using System.Security.Cryptography;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>
    /// Zentraler Matter-Controller: hält Fabric und UDP-Transport, commissioniert Geräte und verwaltet CASE-Sessions pro Node.
    /// Sessions werden wiederverwendet und bei Fehlern neu aufgebaut.
    /// </summary>
    public sealed class MatterController : IDisposable
    {
        private sealed class SessionEntry
        {
            public required MatterCaseSession Session { get; init; }
            public required IPEndPoint Endpoint { get; init; }
            public required MatterInteractionClient Client { get; init; }
        }

        private readonly MatterUdpTransport _transport;
        private readonly bool _ownsTransport;
        private readonly Dictionary<ulong, SessionEntry> _sessions = new();
        private readonly SemaphoreSlim _sessionLock = new(1, 1);
        private bool _disposed;

        public MatterController(MatterFabric fabric, MatterUdpTransport? transport = null)
        {
            Fabric = fabric;
            _ownsTransport = transport == null;
            _transport = transport ?? new MatterUdpTransport();
            _transport.Start();
        }

        public MatterFabric Fabric { get; }

        /// <summary>Zufällige, gültige Operational Node ID (1 .. 0xFFFFFFEFFFFFFFFF).</summary>
        public static ulong AllocateNodeId()
        {
            ulong value;
            do
            {
                value = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
            }
            while (value == 0 || value > 0xFFFFFFEFFFFFFFFF);
            return value;
        }

        public Task<MatterCommissioningResult> CommissionAsync(
            MatterSetupPayload payload, IPEndPoint commissionableEndpoint, ulong nodeId,
            MatterCommissioner.OperationalResolver resolver, MatterMrpParameters? mrp = null, CancellationToken ct = default) =>
            MatterCommissioner.CommissionAsync(_transport, commissionableEndpoint, payload.Passcode, Fabric, nodeId, resolver, mrp, ct);

        /// <summary>Commissioning über BLE (BTP): PASE, Zertifikate, WLAN-Zugangsdaten; danach operativ per mDNS/CASE über UDP.</summary>
        public Task<MatterCommissioningResult> CommissionOverBleAsync(
            MatterSetupPayload payload, IMatterTransport bleTransport, IPEndPoint bleEndpoint, ulong nodeId, MatterWifiCredentials wifi,
            MatterCommissioner.OperationalResolver resolver, CancellationToken ct = default) =>
            MatterCommissioner.CommissionWithWifiAsync(bleTransport, bleEndpoint, _transport, payload.Passcode, Fabric, nodeId, wifi, resolver, null, ct);

        /// <summary>Liefert den Endpoint eines Nodes über eine bestehende oder neu aufgebaute CASE-Session.</summary>
        public async Task<MatterEndpoint> GetEndpointAsync(ulong nodeId, IPEndPoint address, ushort endpointId, MatterMrpParameters? mrp = null, CancellationToken ct = default)
        {
            var entry = await GetOrCreateAsync(nodeId, address, mrp, ct).ConfigureAwait(false);
            return new MatterEndpoint(entry.Client, endpointId);
        }

        /// <summary>Führt eine Aktion aus; bei einem Timeout wird die Session verworfen und einmal neu aufgebaut.</summary>
        public async Task<T> ExecuteAsync<T>(ulong nodeId, IPEndPoint address, ushort endpointId, Func<MatterEndpoint, Task<T>> action, MatterMrpParameters? mrp = null, CancellationToken ct = default)
        {
            for (int attempt = 0; ; attempt++)
            {
                var endpoint = await GetEndpointAsync(nodeId, address, endpointId, mrp, ct).ConfigureAwait(false);
                try
                {
                    return await action(endpoint).ConfigureAwait(false);
                }
                catch (Exception ex) when (attempt == 0 && ex is TimeoutException or ObjectDisposedException)
                {
                    await InvalidateAsync(nodeId).ConfigureAwait(false);
                }
            }
        }

        /// <summary>Interaction-Client der (ggf. neu aufgebauten) CASE-Session eines Nodes, z. B. für Subscriptions.</summary>
        public async Task<MatterInteractionClient> GetClientAsync(ulong nodeId, IPEndPoint address, MatterMrpParameters? mrp = null, CancellationToken ct = default) =>
            (await GetOrCreateAsync(nodeId, address, mrp, ct).ConfigureAwait(false)).Client;

        /// <summary>True, solange <paramref name="client"/> zur aktuellen Session des Nodes gehört.</summary>
        public bool IsCurrentClient(ulong nodeId, MatterInteractionClient client)
        {
            lock (_sessions)
                return _sessions.TryGetValue(nodeId, out var e) && ReferenceEquals(e.Client, client);
        }

        public async Task InvalidateAsync(ulong nodeId)
        {
            await _sessionLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_sessions.Remove(nodeId, out var entry))
                    entry.Session.Dispose();
            }
            finally
            {
                _sessionLock.Release();
            }
        }

        private async Task<SessionEntry> GetOrCreateAsync(ulong nodeId, IPEndPoint address, MatterMrpParameters? mrp, CancellationToken ct)
        {
            await _sessionLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (_sessions.TryGetValue(nodeId, out var existing))
                {
                    if (existing.Endpoint.Equals(address))
                        return existing;
                    existing.Session.Dispose();
                    _sessions.Remove(nodeId);
                }

                var session = await MatterCaseClient.EstablishAsync(_transport, address, Fabric, nodeId, mrp, ct).ConfigureAwait(false);
                var entry = new SessionEntry
                {
                    Session = session,
                    Endpoint = address,
                    Client = new MatterInteractionClient(session.Channel)
                };
                _sessions[nodeId] = entry;
                return entry;
            }
            finally
            {
                _sessionLock.Release();
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            foreach (var entry in _sessions.Values)
                entry.Session.Dispose();
            _sessions.Clear();

            if (_ownsTransport)
                _transport.Dispose();
        }
    }
}
