using System.Security.Cryptography;

namespace Launcher21.Models.Devices.Matter
{
    public sealed class MatterInteractionException : Exception
    {
        public byte Status { get; }
        public byte? ClusterStatus { get; }

        public MatterInteractionException(string message, byte status, byte? clusterStatus = null) : base(message)
        {
            Status = status;
            ClusterStatus = clusterStatus;
        }
    }

    public sealed record MatterAttributeReport(ushort Endpoint, uint Cluster, uint Attribute, TlvNode? Data, byte Status);

    public sealed record MatterInvokeResult(uint? CommandId, TlvNode? Fields, byte Status, byte? ClusterStatus);

    /// <summary>Interaction-Model-Client (Read, Write, Invoke) über einen beliebigen Kanal (PASE oder CASE).</summary>
    public sealed class MatterInteractionClient
    {
        private const byte InteractionModelRevision = 1;
        private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(10);

        private readonly MatterChannel _channel;

        public MatterInteractionClient(MatterChannel channel)
        {
            _channel = channel;
            _channel.UnsolicitedMessage += OnUnsolicited;
        }

        /// <summary>Vom Gerät gesendete Reports einer Subscription (SubscriptionId, Attribut-Reports; leer = Keep-alive).</summary>
        public event Action<uint?, List<MatterAttributeReport>>? SubscriptionReport;

        /// <summary>
        /// Richtet eine Subscription ein. Die Priming-Reports werden über <paramref name="onReports"/> geliefert,
        /// spätere Reports über <see cref="SubscriptionReport"/>.
        /// </summary>
        public async Task<(uint SubscriptionId, ushort MaxInterval)> SubscribeAsync(
            IReadOnlyList<(ushort? Endpoint, uint? Cluster, uint? Attribute)> paths, ushort minIntervalFloor, ushort maxIntervalCeiling,
            Action<List<MatterAttributeReport>> onReports, CancellationToken ct = default)
        {
            var w = new TlvWriter().StartStructure(TlvTag.Anonymous)
                .PutBool(0, false)
                .PutUnsigned(1, minIntervalFloor)
                .PutUnsigned(2, maxIntervalCeiling)
                .StartArray(3);
            foreach (var (endpoint, cluster, attribute) in paths)
            {
                w.StartList(TlvTag.Anonymous);
                if (endpoint.HasValue) w.PutUnsigned(2, endpoint.Value);
                if (cluster.HasValue) w.PutUnsigned(3, cluster.Value);
                if (attribute.HasValue) w.PutUnsigned(4, attribute.Value);
                w.EndContainer();
            }
            w.EndContainer()
                .PutBool(7, true)
                .PutUnsigned(0xFF, InteractionModelRevision)
                .EndContainer();

            var exchange = _channel.CreateExchange();
            try
            {
                await exchange.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.SubscribeRequest, w.ToArray(), true, ct).ConfigureAwait(false);
                while (true)
                {
                    var message = await exchange.ReceiveAsync(ResponseTimeout, ct).ConfigureAwait(false);
                    if (message.Protocol.ProtocolId != MatterProtocolId.InteractionModel)
                        continue;
                    var root = TlvNode.Parse(message.Payload);
                    switch (message.Protocol.Opcode)
                    {
                        case InteractionModelOpcode.ReportData:
                            onReports(ParseReports(root));
                            await SendStatusResponseAsync(exchange, 0, ct).ConfigureAwait(false);
                            break;
                        case InteractionModelOpcode.SubscribeResponse:
                            return ((uint)root.Get(0).UnsignedValue, (ushort)(root.GetUInt(2, maxIntervalCeiling)));
                        case InteractionModelOpcode.StatusResponse:
                            byte status = (byte)(root.GetUInt(0, 0xFF));
                            throw new MatterInteractionException(MatterInteractionMessages.Format(MatterInteractionMessage.SubscriptionRejected, status), status);
                        default:
                            throw new MatterInteractionException(MatterInteractionMessages.Format(MatterInteractionMessage.UnexpectedResponse, message.Protocol.Opcode), 0xFF);
                    }
                }
            }
            finally
            {
                exchange.Close();
            }
        }

        private void OnUnsolicited(MatterExchange exchange, MatterReceivedMessage first)
        {
            if (first.Protocol.ProtocolId != MatterProtocolId.InteractionModel || first.Protocol.Opcode != InteractionModelOpcode.ReportData)
            {
                exchange.Close();
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var reports = new List<MatterAttributeReport>();
                    uint? subscriptionId = null;
                    while (true)
                    {
                        var message = await exchange.ReceiveAsync(ResponseTimeout).ConfigureAwait(false);
                        var root = TlvNode.Parse(message.Payload);
                        if (root.Find(0) is { } sub)
                            subscriptionId = (uint)sub.UnsignedValue;
                        reports.AddRange(ParseReports(root));
                        bool more = root.GetBool(3, false);
                        bool suppress = root.GetBool(4, false);
                        if (more || !suppress)
                            await SendStatusResponseAsync(exchange, 0, CancellationToken.None).ConfigureAwait(false);
                        if (!more)
                            break;
                    }
                    SubscriptionReport?.Invoke(subscriptionId, reports);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Matter] Unsolicited Report fehlgeschlagen: {ex.GetType().Name}: {ex.Message}");
                }
                finally
                {
                    exchange.Close();
                }
            });
        }

        public async Task<MatterInvokeResult> InvokeAsync(ushort endpoint, uint cluster, uint command, Action<TlvWriter>? writeFields = null, CancellationToken ct = default, TimeSpan? timeout = null, bool timed = false)
        {
            var w = new TlvWriter().StartStructure(TlvTag.Anonymous)
                .PutBool(0, false)
                .PutBool(1, timed)
                .StartArray(2)
                .StartStructure(TlvTag.Anonymous)
                .StartList(0).PutUnsigned(0, endpoint).PutUnsigned(1, cluster).PutUnsigned(2, command).EndContainer();

            if (writeFields != null)
                writeFields(w);
            else
                w.StartStructure(1).EndContainer();

            w.EndContainer().EndContainer().PutUnsigned(0xFF, InteractionModelRevision).EndContainer();

            var exchange = _channel.CreateExchange();
            try
            {
                if (timed)
                {
                    var timedPayload = new TlvWriter().StartStructure(TlvTag.Anonymous)
                        .PutUnsigned(0, 10000)
                        .PutUnsigned(0xFF, InteractionModelRevision)
                        .EndContainer().ToArray();
                    await exchange.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.TimedRequest, timedPayload, true, ct).ConfigureAwait(false);
                    var timedResponse = await ReceiveAsync(exchange, InteractionModelOpcode.StatusResponse, ct, timeout).ConfigureAwait(false);
                    byte timedStatus = (byte)(TlvNode.Parse(timedResponse.Payload).Find(0)?.UnsignedValue ?? 0xFF);
                    if (timedStatus != 0)
                        throw new MatterInteractionException(MatterInteractionMessages.Format(MatterInteractionMessage.TimedRequestRejected, timedStatus), timedStatus);
                }
                await exchange.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.InvokeRequest, w.ToArray(), true, ct).ConfigureAwait(false);
                var response = await ReceiveAsync(exchange, InteractionModelOpcode.InvokeResponse, ct, timeout).ConfigureAwait(false);
                return ParseInvokeResponse(response.Payload);
            }
            finally
            {
                exchange.Close();
            }
        }

        public static MatterInvokeResult ParseInvokeResponse(byte[] payload)
        {
            var root = TlvNode.Parse(payload);
            var item = root.Get(1).Children.FirstOrDefault()
                ?? throw new InvalidDataException(MatterInteractionMessages.Format(MatterInteractionMessage.EmptyInvokeResponse));

            var data = item.Find(0);
            if (data != null)
            {
                uint? command = data.Find(0)?.Find(2) is { } c ? (uint)c.UnsignedValue : null;
                return new MatterInvokeResult(command, data.Find(1), 0, null);
            }

            var statusIb = item.Get(1).Get(1);
            byte status = (byte)statusIb.Get(0).UnsignedValue;
            byte? clusterStatus = statusIb.Find(1) is { } cs ? (byte)cs.UnsignedValue : null;
            return new MatterInvokeResult(null, null, status, clusterStatus);
        }

        /// <summary>Wie InvokeAsync, wirft aber bei einem Status ungleich 0 eine MatterInteractionException.</summary>
        public async Task<MatterInvokeResult> InvokeCheckedAsync(ushort endpoint, uint cluster, uint command, Action<TlvWriter>? writeFields = null, CancellationToken ct = default, TimeSpan? timeout = null, bool timed = false)
        {
            var result = await InvokeAsync(endpoint, cluster, command, writeFields, ct, timeout, timed).ConfigureAwait(false);
            if (result.Status != 0)
                throw new MatterInteractionException(MatterInteractionMessages.Format(MatterInteractionMessage.CommandRejected, command, result.Status), result.Status, result.ClusterStatus);
            return result;
        }

        public async Task<List<MatterAttributeReport>> ReadAsync(ushort? endpoint, uint cluster, uint? attribute, CancellationToken ct = default)
        {
            var w = new TlvWriter().StartStructure(TlvTag.Anonymous)
                .StartArray(0)
                .StartList(TlvTag.Anonymous);
            if (endpoint.HasValue) w.PutUnsigned(2, endpoint.Value);
            w.PutUnsigned(3, cluster);
            if (attribute.HasValue) w.PutUnsigned(4, attribute.Value);
            w.EndContainer().EndContainer()
                .PutBool(3, true)
                .PutUnsigned(0xFF, InteractionModelRevision)
                .EndContainer();

            var reports = new List<MatterAttributeReport>();
            var exchange = _channel.CreateExchange();
            try
            {
                await exchange.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.ReadRequest, w.ToArray(), true, ct).ConfigureAwait(false);

                while (true)
                {
                    var message = await ReceiveAsync(exchange, InteractionModelOpcode.ReportData, ct).ConfigureAwait(false);
                    var root = TlvNode.Parse(message.Payload);
                    reports.AddRange(ParseReports(root));

                    bool more = root.GetBool(3, false);
                    bool suppress = root.GetBool(4, false);
                    if (more || !suppress)
                        await SendStatusResponseAsync(exchange, 0, ct).ConfigureAwait(false);
                    if (!more)
                        break;
                }
            }
            finally
            {
                exchange.Close();
            }
            return reports;
        }

        public async Task<TlvNode> ReadAttributeAsync(ushort endpoint, uint cluster, uint attribute, CancellationToken ct = default)
        {
            var reports = await ReadAsync(endpoint, cluster, attribute, ct).ConfigureAwait(false);
            var report = reports.FirstOrDefault() ?? throw new InvalidDataException(MatterInteractionMessages.Format(MatterInteractionMessage.EmptyReadResponse));
            if (report.Status != 0 || report.Data == null)
                throw new MatterInteractionException(MatterInteractionMessages.Format(MatterInteractionMessage.AttributeUnreadable, attribute, report.Status), report.Status);
            return report.Data;
        }

        public static List<MatterAttributeReport> ParseReports(TlvNode reportData)
        {
            var result = new List<MatterAttributeReport>();
            var reports = reportData.Find(1);
            if (reports == null)
                return result;

            foreach (var report in reports.Children)
            {
                var data = report.Find(1);
                if (data != null)
                {
                    var path = data.Get(1);
                    result.Add(new MatterAttributeReport(
                        (ushort)(path.GetUInt(2, 0)),
                        (uint)(path.GetUInt(3, 0)),
                        (uint)(path.GetUInt(4, 0)),
                        data.Find(2), 0));
                    continue;
                }

                var status = report.Find(0);
                if (status != null)
                {
                    var path = status.Get(0);
                    result.Add(new MatterAttributeReport(
                        (ushort)(path.GetUInt(2, 0)),
                        (uint)(path.GetUInt(3, 0)),
                        (uint)(path.GetUInt(4, 0)),
                        null, (byte)status.Get(1).Get(0).UnsignedValue));
                }
            }
            return result;
        }

        /// <summary>Schreibt ein Attribut; <paramref name="writeValue"/> muss ein Element mit Context-Tag 2 schreiben.</summary>
        public async Task WriteAttributeAsync(ushort endpoint, uint cluster, uint attribute, Action<TlvWriter> writeValue, CancellationToken ct = default)
        {
            var w = new TlvWriter().StartStructure(TlvTag.Anonymous)
                .PutBool(0, false)
                .StartArray(2)
                .StartStructure(TlvTag.Anonymous)
                .StartList(1).PutUnsigned(2, endpoint).PutUnsigned(3, cluster).PutUnsigned(4, attribute).EndContainer();
            writeValue(w);
            w.EndContainer().EndContainer()
                .PutUnsigned(0xFF, InteractionModelRevision)
                .EndContainer();

            var exchange = _channel.CreateExchange();
            try
            {
                await exchange.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.WriteRequest, w.ToArray(), true, ct).ConfigureAwait(false);
                var response = await ReceiveAsync(exchange, InteractionModelOpcode.WriteResponse, ct).ConfigureAwait(false);
                var root = TlvNode.Parse(response.Payload);
                foreach (var item in root.Get(0).Children)
                {
                    byte status = (byte)item.Get(1).Get(0).UnsignedValue;
                    if (status != 0)
                        throw new MatterInteractionException(MatterInteractionMessages.Format(MatterInteractionMessage.AttributeWriteRejected, attribute, status), status);
                }
            }
            finally
            {
                exchange.Close();
            }
        }

        private static Task SendStatusResponseAsync(MatterExchange exchange, byte status, CancellationToken ct)
        {
            var payload = new TlvWriter().StartStructure(TlvTag.Anonymous)
                .PutUnsigned(0, status)
                .PutUnsigned(0xFF, InteractionModelRevision)
                .EndContainer().ToArray();
            return exchange.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.StatusResponse, payload, true, ct);
        }

        private static async Task<MatterReceivedMessage> ReceiveAsync(MatterExchange exchange, byte expectedOpcode, CancellationToken ct, TimeSpan? timeout = null)
        {
            var message = await exchange.ReceiveAsync(timeout ?? ResponseTimeout, ct).ConfigureAwait(false);
            if (message.Protocol.ProtocolId == MatterProtocolId.InteractionModel && message.Protocol.Opcode == InteractionModelOpcode.StatusResponse && expectedOpcode != InteractionModelOpcode.StatusResponse)
            {
                byte status = (byte)(TlvNode.Parse(message.Payload).Find(0)?.UnsignedValue ?? 0xFF);
                throw new MatterInteractionException(MatterInteractionMessages.Format(MatterInteractionMessage.DeviceStatus, status), status);
            }
            if (message.Protocol.ProtocolId != MatterProtocolId.InteractionModel || message.Protocol.Opcode != expectedOpcode)
                throw new MatterInteractionException(MatterInteractionMessages.Format(MatterInteractionMessage.UnexpectedResponse, message.Protocol.Opcode), 0xFF);
            return message;
        }
    }
}
