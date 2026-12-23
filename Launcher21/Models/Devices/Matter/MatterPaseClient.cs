using System.Net;
using System.Security.Cryptography;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Ergebnis eines erfolgreichen PASE-Handshakes: gesicherter Kanal auf demselben Transport.</summary>
    public sealed class MatterPaseSession : IDisposable
    {
        public required MatterChannel Channel { get; init; }
        public required MatterSessionKeys Keys { get; init; }
        public required ushort LocalSessionId { get; init; }
        public required ushort PeerSessionId { get; init; }

        public void Dispose() => Channel.Dispose();
    }

    public sealed class MatterPaseException : Exception
    {
        public MatterPaseException(string message) : base(message) { }
    }

    /// <summary>Controller-Seite (Initiator) des PASE-Handshakes über den unsicheren Kanal.</summary>
    public static class MatterPaseClient
    {
        private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

        public static async Task<MatterPaseSession> EstablishAsync(
            IMatterTransport transport, IPEndPoint remote, uint passcode,
            MatterMrpParameters? mrp = null, CancellationToken ct = default)
        {
            ushort localSessionId = (ushort)(BitConverter.ToUInt16(RandomNumberGenerator.GetBytes(2)) | 1);

            using var plain = new MatterChannel(transport, remote, null, mrp);
            var exchange = plain.CreateExchange();

            // 1. PBKDFParamRequest
            var request = new TlvWriter()
                .StartStructure(TlvTag.Anonymous)
                .PutBytes(1, RandomNumberGenerator.GetBytes(32))
                .PutUnsigned(2, localSessionId)
                .PutUnsigned(3, 0)
                .PutBool(4, false)
                .EndContainer()
                .ToArray();
            await exchange.SendAsync(MatterProtocolId.SecureChannel, SecureChannelOpcode.PbkdfParamRequest, request, true, ct).ConfigureAwait(false);

            // 2. PBKDFParamResponse
            var response = await ReceiveExpectedAsync(exchange, SecureChannelOpcode.PbkdfParamResponse, ct).ConfigureAwait(false);
            var responseTree = TlvNode.Parse(response.Payload);
            ushort peerSessionId = (ushort)responseTree.Get(3).UnsignedValue;
            var pbkdf = responseTree.Get(4);
            int iterations = checked((int)pbkdf.Get(1).UnsignedValue);
            byte[] salt = pbkdf.Get(2).BytesValue;
            if (iterations < 1000 || iterations > 100_000 || salt.Length < 16 || salt.Length > 32)
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.InvalidParameters));

            var (w0, w1) = MatterPase.DeriveW(passcode, salt, iterations);
            var context = MatterPase.ComputeContext(request, response.Payload);

            // 3. Pake1 -> Pake2
            var x = MatterPase.RandomScalar();
            var shareX = MatterPase.ProverShare(x, w0);
            var pake1 = new TlvWriter()
                .StartStructure(TlvTag.Anonymous)
                .PutBytes(1, shareX.Encode())
                .EndContainer()
                .ToArray();
            await exchange.SendAsync(MatterProtocolId.SecureChannel, SecureChannelOpcode.Pake1, pake1, true, ct).ConfigureAwait(false);

            var pake2 = await ReceiveExpectedAsync(exchange, SecureChannelOpcode.Pake2, ct).ConfigureAwait(false);
            var pake2Tree = TlvNode.Parse(pake2.Payload);
            P256Point shareY;
            try
            {
                shareY = P256Point.Decode(pake2Tree.Get(1).BytesValue);
            }
            catch (CryptographicException)
            {
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.InvalidPakePoint));
            }
            var confirmationB = pake2Tree.Get(2).BytesValue;

            var result = MatterPase.FinishProver(x, w0, w1, shareX, shareY, context);
            if (!CryptographicOperations.FixedTimeEquals(confirmationB, result.ConfirmationFromVerifier))
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.InvalidConfirmation));

            // 4. Pake3 -> StatusReport
            var pake3 = new TlvWriter()
                .StartStructure(TlvTag.Anonymous)
                .PutBytes(1, result.ConfirmationFromProver)
                .EndContainer()
                .ToArray();
            await exchange.SendAsync(MatterProtocolId.SecureChannel, SecureChannelOpcode.Pake3, pake3, true, ct).ConfigureAwait(false);

            var status = await ReceiveExpectedAsync(exchange, SecureChannelOpcode.StatusReport, ct).ConfigureAwait(false);
            if (!IsSuccess(status.Payload))
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.PaseRejected));

            exchange.Close();

            var codec = new MatterSecureCodec(result.Keys, isInitiator: true, peerSessionId) { LocalSessionId = localSessionId };
            var secureChannel = new MatterChannel(transport, remote, codec, mrp);
            return new MatterPaseSession
            {
                Channel = secureChannel,
                Keys = result.Keys,
                LocalSessionId = localSessionId,
                PeerSessionId = peerSessionId
            };
        }

        /// <summary>StatusReport: GeneralCode(u16) ProtocolId(u32) ProtocolCode(u16); Erfolg = alles 0.</summary>
        public static bool IsSuccess(byte[] payload) =>
            payload.Length >= 8 && payload.AsSpan(0, 8).IndexOfAnyExcept((byte)0) < 0;

        internal static async Task<MatterReceivedMessage> ReceiveExpectedAsync(MatterExchange exchange, byte opcode, CancellationToken ct)
        {
            MatterReceivedMessage message;
            try
            {
                message = await exchange.ReceiveAsync(StepTimeout, ct).ConfigureAwait(false);
            }
            catch (TimeoutException ex)
            {
                throw new TimeoutException(MatterSessionMessages.Format(MatterSessionMessage.Timeout, opcode, ex.Message), ex);
            }
            if (message.Protocol.ProtocolId == MatterProtocolId.SecureChannel && message.Protocol.Opcode == SecureChannelOpcode.StatusReport && opcode != SecureChannelOpcode.StatusReport)
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.HandshakeAborted));
            if (message.Protocol.ProtocolId != MatterProtocolId.SecureChannel || message.Protocol.Opcode != opcode)
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.UnexpectedMessage, message.Protocol.Opcode));
            return message;
        }
    }
}
