using System.Net;
using System.Net.Sockets;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Transport für Matter-Nachrichten (UDP oder BLE/BTP). Eine Datagram entspricht genau einer Matter-Nachricht.</summary>
    public interface IMatterTransport
    {
        event Action<IPEndPoint, byte[]>? DatagramReceived;

        /// <summary>Transport garantiert Zustellung (z. B. BLE); MRP-Retransmits werden dann nicht verwendet.</summary>
        bool IsReliable { get; }

        ValueTask SendAsync(IPEndPoint remote, ReadOnlyMemory<byte> data, CancellationToken ct = default);
    }

    /// <summary>UDP-Socket für Matter (IPv6 Dual-Mode, Fallback auf IPv4). Maximale Matter-Nachrichtengröße über UDP ist 1280 Byte.</summary>
    public sealed class MatterUdpTransport : IMatterTransport, IDisposable
    {
        public bool IsReliable => false;

        public const int DefaultPort = 5540;
        private const int ReceiveBufferSize = 2048;

        private readonly Socket _socket;
        private readonly CancellationTokenSource _cts = new();
        private Task? _receiveLoop;
        private bool _disposed;

        public event Action<IPEndPoint, byte[]>? DatagramReceived;

        public MatterUdpTransport(int localPort = 0)
        {
            Socket? socket = null;
            if (Socket.OSSupportsIPv6)
            {
                try
                {
                    socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp) { DualMode = true };
                    socket.Bind(new IPEndPoint(IPAddress.IPv6Any, localPort));
                }
                catch (SocketException)
                {
                    socket?.Dispose();
                    socket = null;
                }
            }

            if (socket == null)
            {
                socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Bind(new IPEndPoint(IPAddress.Any, localPort));
            }

            _socket = socket;
        }

        public int LocalPort => ((IPEndPoint)_socket.LocalEndPoint!).Port;

        public void Start()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _receiveLoop ??= Task.Run(ReceiveLoopAsync);
        }

        public async ValueTask SendAsync(IPEndPoint remote, ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var target = remote;
            if (_socket.AddressFamily == AddressFamily.InterNetworkV6 && remote.AddressFamily == AddressFamily.InterNetwork)
                target = new IPEndPoint(remote.Address.MapToIPv6(), remote.Port);
            else if (_socket.AddressFamily == AddressFamily.InterNetwork && remote.AddressFamily == AddressFamily.InterNetworkV6)
                throw new SocketException((int)SocketError.AddressFamilyNotSupported);

            await _socket.SendToAsync(data, SocketFlags.None, target, ct).ConfigureAwait(false);
        }

        private async Task ReceiveLoopAsync()
        {
            var buffer = new byte[ReceiveBufferSize];
            EndPoint any = _socket.AddressFamily == AddressFamily.InterNetworkV6
                ? new IPEndPoint(IPAddress.IPv6Any, 0)
                : new IPEndPoint(IPAddress.Any, 0);

            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var result = await _socket.ReceiveFromAsync(buffer, SocketFlags.None, any, _cts.Token).ConfigureAwait(false);
                    if (result.ReceivedBytes <= 0)
                        continue;

                    var remote = (IPEndPoint)result.RemoteEndPoint;
                    if (remote.Address.IsIPv4MappedToIPv6)
                        remote = new IPEndPoint(remote.Address.MapToIPv4(), remote.Port);

                    var data = buffer.AsSpan(0, result.ReceivedBytes).ToArray();
                    try
                    {
                        DatagramReceived?.Invoke(remote, data);
                    }
                    catch (Exception)
                    {
                        // Fehler eines Handlers darf die Empfangsschleife nicht beenden
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    // z. B. ICMP "Port unreachable" - weiter empfangen
                    if (_cts.IsCancellationRequested) break;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _cts.Cancel();
            try { _socket.Dispose(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            _cts.Dispose();
        }
    }
}
