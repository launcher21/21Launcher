using System.Net;
using System.Security.Cryptography;
using System.Threading.Channels;

namespace Launcher21.Models.Devices.Matter
{
    internal static class MatterChannelMessages
    {
#if ANDROID
        internal static string NoResponse => Android.App.Application.Context.GetString(Resource.String.MatterErrorNoResponse);
        internal static string NoAcknowledgement => Android.App.Application.Context.GetString(Resource.String.MatterErrorNoAcknowledgement);
        internal static string SendFailed => Android.App.Application.Context.GetString(Resource.String.MatterErrorSendFailed);
#else
        internal static string NoResponse => "No response from the Matter device.";
        internal static string NoAcknowledgement => "Matter device did not acknowledge the message (MRP).";
        internal static string SendFailed => "Failed to send the Matter message.";
#endif
    }

    /// <summary>Parameter des Message Reliability Protocol (MRP) eines Peers, normalerweise aus den mDNS-TXT-Feldern SII/SAI/SAT.</summary>
    public sealed class MatterMrpParameters
    {
        public int IdleIntervalMs { get; init; } = 500;
        public int ActiveIntervalMs { get; init; } = 300;
        public int ActiveThresholdMs { get; init; } = 4000;
        public int MaxTransmissions { get; init; } = 5;

        public static MatterMrpParameters Default { get; } = new();
    }

    public sealed record MatterReceivedMessage(MatterMessageHeader Header, MatterProtocolHeader Protocol, byte[] Payload);

    /// <summary>Verpackt Protokoll-Header und Payload in Datagramme und umgekehrt. Unsecured jetzt, PASE/CASE-Verschlüsselung später.</summary>
    public interface IMatterMessageCodec
    {
        byte[] Encode(uint messageCounter, MatterProtocolHeader protocol, byte[] payload);
        bool TryDecode(byte[] datagram, out MatterReceivedMessage? message);
    }

    public sealed class MatterUnsecuredCodec : IMatterMessageCodec
    {
        private readonly ulong _ephemeralNodeId = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));

        public byte[] Encode(uint messageCounter, MatterProtocolHeader protocol, byte[] payload)
        {
            var message = new MatterUnsecuredMessage
            {
                Header = new MatterMessageHeader { MessageCounter = messageCounter, SourceNodeId = _ephemeralNodeId },
                Protocol = protocol,
                Payload = payload
            };
            return message.Encode();
        }

        public bool TryDecode(byte[] datagram, out MatterReceivedMessage? message)
        {
            message = null;
            try
            {
                var m = MatterUnsecuredMessage.Decode(datagram);
                message = new MatterReceivedMessage(m.Header, m.Protocol, m.Payload);
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }
    }

    public sealed class MatterExchange
    {
        private readonly MatterChannel _channel;
        internal readonly Channel<MatterReceivedMessage> Inbox = Channel.CreateUnbounded<MatterReceivedMessage>();
        internal uint? PendingAck;

        internal MatterExchange(MatterChannel channel, ushort exchangeId, bool isInitiator)
        {
            _channel = channel;
            ExchangeId = exchangeId;
            IsInitiator = isInitiator;
        }

        public ushort ExchangeId { get; }
        public bool IsInitiator { get; }

        public Task SendAsync(ushort protocolId, byte opcode, byte[] payload, bool reliable = true, CancellationToken ct = default) =>
            _channel.SendAsync(this, protocolId, opcode, payload, reliable, null, ct);

        /// <summary>Wartet auf die nächste Nachricht. Wirft TimeoutException, wenn nichts kommt oder MRP die Zustellung aufgegeben hat.</summary>
        public async Task<MatterReceivedMessage> ReceiveAsync(TimeSpan timeout, CancellationToken ct = default)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                return await Inbox.Reader.ReadAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException(MatterChannelMessages.NoResponse);
            }
            catch (ChannelClosedException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }

        public void Close() => _channel.CloseExchange(this);
    }

    /// <summary>Kommunikation mit genau einem Peer (Endpunkt) über eine Session: Exchanges, ACKs, Retransmit, Duplikaterkennung.</summary>
    public sealed class MatterChannel : IDisposable
    {
        private const int StandaloneAckDelayMs = 200;
        private const int DuplicateWindow = 64;
        private const double BackoffBase = 1.6;
        private const double Margin = 1.1;
        private const double Jitter = 0.25;

        private sealed class PendingSend
        {
            public required byte[] Datagram { get; init; }
            public required MatterExchange Exchange { get; init; }
            public CancellationTokenSource Cts { get; } = new();
            public volatile bool Acked;
        }

        private readonly IMatterTransport _transport;
        private readonly IPEndPoint _remote;
        private readonly IMatterMessageCodec _codec;
        private readonly MatterMrpParameters _mrp;
        private readonly Lock _lock = new();
        private readonly Dictionary<(ushort Id, bool LocalInitiator), MatterExchange> _exchanges = new();
        private readonly Dictionary<uint, PendingSend> _pending = new();
        private readonly Queue<uint> _recentOrder = new();
        private readonly HashSet<uint> _recent = new();
        private uint _messageCounter = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)) & 0x0FFFFFFF;
        private ushort _nextExchangeId = BitConverter.ToUInt16(RandomNumberGenerator.GetBytes(2));
        private long _lastReceiveTicks;
        private bool _disposed;

        public MatterChannel(IMatterTransport transport, IPEndPoint remote, IMatterMessageCodec? codec = null, MatterMrpParameters? mrp = null)        {
            _transport = transport;
            _remote = remote;
            _codec = codec ?? new MatterUnsecuredCodec();
            _mrp = mrp ?? MatterMrpParameters.Default;
            _transport.DatagramReceived += OnDatagram;
        }

        /// <summary>Wird bei Nachrichten des Peers ohne bekannten Exchange ausgelöst (z. B. Reports nach Subscribe).</summary>
        public event Action<MatterExchange, MatterReceivedMessage>? UnsolicitedMessage;

        public MatterExchange CreateExchange()
        {
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                ushort id;
                do { id = _nextExchangeId++; } while (_exchanges.ContainsKey((id, true)));
                var exchange = new MatterExchange(this, id, true);
                _exchanges[(id, true)] = exchange;
                return exchange;
            }
        }

        internal void CloseExchange(MatterExchange exchange)
        {
            lock (_lock)
            {
                _exchanges.Remove((exchange.ExchangeId, exchange.IsInitiator));
            }
            exchange.Inbox.Writer.TryComplete();
        }

        internal async Task SendAsync(MatterExchange exchange, ushort protocolId, byte opcode, byte[] payload, bool reliable, uint? explicitAck, CancellationToken ct)
        {
            reliable &= !_transport.IsReliable;
            byte[] datagram;
            uint counter;
            PendingSend? pending = null;

            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                counter = _messageCounter++;
                var flags = exchange.IsInitiator ? MatterExchangeFlags.Initiator : MatterExchangeFlags.None;
                if (reliable) flags |= MatterExchangeFlags.Reliability;

                uint? ack = explicitAck ?? exchange.PendingAck;
                if (explicitAck == null) exchange.PendingAck = null;

                var protocol = new MatterProtocolHeader
                {
                    ExchangeFlags = flags,
                    Opcode = opcode,
                    ExchangeId = exchange.ExchangeId,
                    ProtocolId = protocolId,
                    AckCounter = ack
                };

                datagram = _codec.Encode(counter, protocol, payload);

                if (reliable)
                {
                    pending = new PendingSend { Datagram = datagram, Exchange = exchange };
                    _pending[counter] = pending;
                }
            }

            await _transport.SendAsync(_remote, datagram, ct).ConfigureAwait(false);

            if (pending != null)
            {
                var toRetransmit = pending;
                _ = Task.Run(() => RetransmitAsync(counter, toRetransmit));
            }
        }

        private async Task RetransmitAsync(uint counter, PendingSend pending)
        {
            try
            {
                for (int sent = 1; sent <= _mrp.MaxTransmissions; sent++)
                {
                    await Task.Delay(ComputeInterval(sent), pending.Cts.Token).ConfigureAwait(false);
                    if (pending.Acked)
                        return;
                    if (sent == _mrp.MaxTransmissions)
                        break;
                    await _transport.SendAsync(_remote, pending.Datagram).ConfigureAwait(false);
                }

                lock (_lock)
                {
                    _pending.Remove(counter);
                }
                pending.Exchange.Inbox.Writer.TryComplete(new TimeoutException(MatterChannelMessages.NoAcknowledgement));
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception)
            {
                pending.Exchange.Inbox.Writer.TryComplete(new IOException(MatterChannelMessages.SendFailed));
            }
        }

        private TimeSpan ComputeInterval(int sentCount)
        {
            long sinceReceive = _lastReceiveTicks == 0 ? long.MaxValue : Environment.TickCount64 - _lastReceiveTicks;
            int baseMs = sinceReceive < _mrp.ActiveThresholdMs ? _mrp.ActiveIntervalMs : _mrp.IdleIntervalMs;
            double backoff = Math.Pow(BackoffBase, Math.Max(0, sentCount - 1));
            double jitter = 1.0 + Random.Shared.NextDouble() * Jitter;
            return TimeSpan.FromMilliseconds(baseMs * Margin * backoff * jitter);
        }

        private static bool SameEndpoint(IPEndPoint a, IPEndPoint b) =>
            a.Port == b.Port && a.Address.Equals(b.Address) ||
            a.Port == b.Port && a.Address.IsIPv4MappedToIPv6 && a.Address.MapToIPv4().Equals(b.Address) ||
            a.Port == b.Port && b.Address.IsIPv4MappedToIPv6 && b.Address.MapToIPv4().Equals(a.Address);

        private void OnDatagram(IPEndPoint remote, byte[] data)
        {
            // Gesicherte Sessions werden über Session-ID/Schlüssel zugeordnet; schlafende Geräte senden Reports
            // nach dem Aufwachen ggf. von einer anderen Adresse (IPv4/IPv6, andere Scope-ID).
            if (_disposed || (!SameEndpoint(remote, _remote) && _codec is MatterUnsecuredCodec))
                return;
            if (!_codec.TryDecode(data, out var message) || message == null)
                return;

            var protocol = message.Protocol;
            _lastReceiveTicks = Environment.TickCount64;

            MatterExchange? exchange = null;
            bool duplicate;
            bool unsolicited = false;

            lock (_lock)
            {
                if (protocol.AckCounter is uint ackCounter && _pending.Remove(ackCounter, out var acked))
                {
                    acked.Acked = true;
                    acked.Cts.Cancel();
                }

                bool standaloneAck = protocol.ProtocolId == MatterProtocolId.SecureChannel && protocol.Opcode == SecureChannelOpcode.MrpStandaloneAck;
                if (standaloneAck)
                    return;

                uint counter = message.Header.MessageCounter;
                duplicate = !_recent.Add(counter);
                if (!duplicate)
                {
                    _recentOrder.Enqueue(counter);
                    while (_recentOrder.Count > DuplicateWindow)
                        _recent.Remove(_recentOrder.Dequeue());
                }

                var key = (protocol.ExchangeId, !protocol.IsInitiator);
                if (!_exchanges.TryGetValue(key, out exchange))
                {
                    if (protocol.IsInitiator && !duplicate)
                    {
                        exchange = new MatterExchange(this, protocol.ExchangeId, false);
                        _exchanges[key] = exchange;
                        unsolicited = true;
                    }
                }
            }

            if (exchange == null)
                return;

            if (protocol.NeedsAck && !duplicate)
                exchange.PendingAck = message.Header.MessageCounter;

            if (protocol.NeedsAck)
                _ = Task.Run(() => AcknowledgeAsync(exchange, message.Header.MessageCounter, duplicate));

            if (duplicate)
                return;

            exchange.Inbox.Writer.TryWrite(message);
            if (unsolicited)
                UnsolicitedMessage?.Invoke(exchange, message);
        }

        private async Task AcknowledgeAsync(MatterExchange exchange, uint counter, bool immediate)
        {
            try
            {
                if (!immediate)
                {
                    await Task.Delay(StandaloneAckDelayMs).ConfigureAwait(false);
                    if (exchange.PendingAck != counter)
                        return;
                    exchange.PendingAck = null;
                }

                await SendAsync(exchange, MatterProtocolId.SecureChannel, SecureChannelOpcode.MrpStandaloneAck,
                    Array.Empty<byte>(), false, counter, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        public void Dispose()
        {
            List<MatterExchange> exchanges;
            List<PendingSend> pendings;
            lock (_lock)
            {
                if (_disposed)
                    return;
                _disposed = true;
                exchanges = _exchanges.Values.ToList();
                pendings = _pending.Values.ToList();
                _exchanges.Clear();
                _pending.Clear();
            }

            _transport.DatagramReceived -= OnDatagram;
            foreach (var p in pendings) p.Cts.Cancel();
            foreach (var e in exchanges) e.Inbox.Writer.TryComplete();
        }
    }
}
