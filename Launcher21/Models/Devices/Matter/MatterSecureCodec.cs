using System.Security.Cryptography;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Schlüsselmaterial einer gesicherten Unicast-Session (PASE oder CASE).</summary>
    public sealed class MatterSessionKeys
    {
        public required byte[] I2RKey { get; init; }
        public required byte[] R2IKey { get; init; }
        public byte[]? AttestationChallenge { get; init; }
    }

    /// <summary>
    /// Verschlüsselt und entschlüsselt Matter-Nachrichten mit AES-128-CCM (Tag 16 Byte, Nonce 13 Byte).
    /// Nonce = SecurityFlags | MessageCounter (LE) | SourceNodeId (LE); AAD = Message-Header.
    /// </summary>
    public sealed class MatterSecureCodec : IMatterMessageCodec
    {
        public const int TagLength = 16;
        public const int NonceLength = 13;

        private readonly ushort _peerSessionId;
        private readonly byte[] _encryptKey;
        private readonly byte[] _decryptKey;
        private readonly ulong _localNodeId;
        private readonly ulong _peerNodeId;

        /// <param name="isInitiator">true = lokale Seite ist Initiator (sendet mit I2R, empfängt mit R2I).</param>
        /// <param name="peerSessionId">Session-ID, die der Peer für uns vergeben hat (steht im Header gesendeter Nachrichten).</param>
        /// <param name="localNodeId">Eigene Node-ID für den Nonce (bei PASE 0).</param>
        /// <param name="peerNodeId">Node-ID des Peers für den Nonce (bei PASE 0).</param>
        public MatterSecureCodec(MatterSessionKeys keys, bool isInitiator, ushort peerSessionId, ulong localNodeId = 0, ulong peerNodeId = 0)
        {
            _encryptKey = isInitiator ? keys.I2RKey : keys.R2IKey;
            _decryptKey = isInitiator ? keys.R2IKey : keys.I2RKey;
            _peerSessionId = peerSessionId;
            _localNodeId = localNodeId;
            _peerNodeId = peerNodeId;
        }

        public ushort LocalSessionId { get; init; }

        public byte[] Encode(uint messageCounter, MatterProtocolHeader protocol, byte[] payload)
        {
            var header = new MatterMessageHeader { SessionId = _peerSessionId, SecurityFlags = 0, MessageCounter = messageCounter };
            var headerBytes = header.Encode();

            var plain = new byte[protocol.Encode().Length + payload.Length];
            var ph = protocol.Encode();
            ph.CopyTo(plain, 0);
            payload.CopyTo(plain, ph.Length);

            var result = new byte[headerBytes.Length + plain.Length + TagLength];
            headerBytes.CopyTo(result, 0);

            var nonce = BuildNonce(header.SecurityFlags, messageCounter, _localNodeId);
            using var ccm = new AesCcm(_encryptKey);
            ccm.Encrypt(nonce,
                plain,
                result.AsSpan(headerBytes.Length, plain.Length),
                result.AsSpan(headerBytes.Length + plain.Length, TagLength),
                headerBytes);
            return result;
        }

        public bool TryDecode(byte[] datagram, out MatterReceivedMessage? message)
        {
            message = null;
            try
            {
                var header = MatterMessageHeader.Decode(datagram, out int hl);
                if (header.IsUnsecured || header.SessionId != LocalSessionId)
                    return false;
                if (datagram.Length < hl + TagLength + 6)
                    return false;

                int cipherLength = datagram.Length - hl - TagLength;
                var plain = new byte[cipherLength];
                var nonce = BuildNonce(header.SecurityFlags, header.MessageCounter, header.SourceNodeId ?? _peerNodeId);

                using var ccm = new AesCcm(_decryptKey);
                ccm.Decrypt(nonce,
                    datagram.AsSpan(hl, cipherLength),
                    datagram.AsSpan(hl + cipherLength, TagLength),
                    plain,
                    datagram.AsSpan(0, hl));

                var protocol = MatterProtocolHeader.Decode(plain, out int pl);
                message = new MatterReceivedMessage(header, protocol, plain[pl..]);
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException or CryptographicException or ArgumentException)
            {
                return false;
            }
        }

        private static byte[] BuildNonce(byte securityFlags, uint counter, ulong nodeId)
        {
            var nonce = new byte[NonceLength];
            nonce[0] = securityFlags;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(nonce.AsSpan(1), counter);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(nonce.AsSpan(5), nodeId);
            return nonce;
        }
    }
}
