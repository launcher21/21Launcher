using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Launcher21.Models.Devices.Matter
{
    public sealed class MatterCaseSession : IDisposable
    {
        public required MatterChannel Channel { get; init; }
        public required MatterSessionKeys Keys { get; init; }
        public required ushort LocalSessionId { get; init; }
        public required ushort PeerSessionId { get; init; }
        public required ulong PeerNodeId { get; init; }

        public void Dispose() => Channel.Dispose();
    }

    /// <summary>Gemeinsame CASE-Primitive (Destination-ID, Schlüsselableitung, Sigma-Verschlüsselung, TBS-Daten).</summary>
    public static class MatterCase
    {
        public static byte[] DestinationId(byte[] ipk, byte[] initiatorRandom, byte[] rootPublicKey, ulong fabricId, ulong nodeId)
        {
            var message = new byte[32 + 65 + 8 + 8];
            initiatorRandom.CopyTo(message, 0);
            rootPublicKey.CopyTo(message, 32);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(message.AsSpan(97), fabricId);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(message.AsSpan(105), nodeId);
            return HMACSHA256.HashData(ipk, message);
        }

        public static byte[] Hash(params byte[][] parts)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var p in parts) sha.AppendData(p);
            return sha.GetHashAndReset();
        }

        public static byte[] Concat(params byte[][] parts)
        {
            var result = new byte[parts.Sum(p => p.Length)];
            int offset = 0;
            foreach (var p in parts)
            {
                p.CopyTo(result, offset);
                offset += p.Length;
            }
            return result;
        }

        public static byte[] Derive(byte[] secret, byte[] salt, string info, int length) =>
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, length, salt, Encoding.ASCII.GetBytes(info));

        public static byte[] SharedSecret(ECDiffieHellman local, byte[] peerPublicKey)
        {
            using var peer = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = peerPublicKey[1..33], Y = peerPublicKey[33..65] }
            });
            return local.DeriveRawSecretAgreement(peer.PublicKey);
        }

        public static byte[] EphemeralPublicKey(ECDiffieHellman key)
        {
            var q = key.ExportParameters(false).Q;
            var result = new byte[65];
            result[0] = 4;
            q.X!.CopyTo(result, 1 + 32 - q.X.Length);
            q.Y!.CopyTo(result, 33 + 32 - q.Y.Length);
            return result;
        }

        public static byte[] Tbs(byte[] noc, byte[] senderEphemeral, byte[] receiverEphemeral) =>
            new TlvWriter().StartStructure(TlvTag.Anonymous)
                .PutBytes(1, noc).PutBytes(3, senderEphemeral).PutBytes(4, receiverEphemeral)
                .EndContainer().ToArray();

        public static byte[] CcmEncrypt(byte[] key, string nonce, byte[] plain)
        {
            var result = new byte[plain.Length + 16];
            using var ccm = new AesCcm(key);
            ccm.Encrypt(Encoding.ASCII.GetBytes(nonce), plain, result.AsSpan(0, plain.Length), result.AsSpan(plain.Length, 16));
            return result;
        }

        public static byte[] CcmDecrypt(byte[] key, string nonce, byte[] cipherWithTag)
        {
            if (cipherWithTag.Length < 16)
                throw new CryptographicException("Sigma-Daten zu kurz.");
            int length = cipherWithTag.Length - 16;
            var plain = new byte[length];
            using var ccm = new AesCcm(key);
            ccm.Decrypt(Encoding.ASCII.GetBytes(nonce), cipherWithTag.AsSpan(0, length), cipherWithTag.AsSpan(length, 16), plain);
            return plain;
        }

        public static byte[] Sign(ECDsa key, byte[] data) =>
            key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        public static bool VerifySignature(byte[] publicKey, byte[] data, byte[] signature)
        {
            using var ecdsa = MatterKeys.ImportPublicKey(publicKey);
            return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }

        public static MatterSessionKeys SessionKeys(byte[] secret, byte[] ipk, byte[] transcriptHash)
        {
            var okm = Derive(secret, Concat(ipk, transcriptHash), "SessionKeys", 48);
            return new MatterSessionKeys
            {
                I2RKey = okm[..16],
                R2IKey = okm[16..32],
                AttestationChallenge = okm[32..48]
            };
        }
    }

    /// <summary>Controller-Seite (Initiator) von CASE zu einem bereits commissionierten Node der eigenen Fabric.</summary>
    public static class MatterCaseClient
    {
        private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(10);

        public static async Task<MatterCaseSession> EstablishAsync(
            MatterUdpTransport transport, IPEndPoint remote, MatterFabric fabric, ulong peerNodeId,
            MatterMrpParameters? mrp = null, CancellationToken ct = default)
        {
            ushort localSessionId = (ushort)(BitConverter.ToUInt16(RandomNumberGenerator.GetBytes(2)) | 1);
            var ipk = fabric.OperationalIpk;

            using var plain = new MatterChannel(transport, remote, null, mrp);
            var exchange = plain.CreateExchange();
            using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var ephemeralPublic = MatterCase.EphemeralPublicKey(ephemeral);

            var initiatorRandom = RandomNumberGenerator.GetBytes(32);
            var sigma1 = new TlvWriter().StartStructure(TlvTag.Anonymous)
                .PutBytes(1, initiatorRandom)
                .PutUnsigned(2, localSessionId)
                .PutBytes(3, MatterCase.DestinationId(ipk, initiatorRandom, fabric.RootPublicKey, fabric.FabricId, peerNodeId))
                .PutBytes(4, ephemeralPublic)
                .EndContainer().ToArray();
            await exchange.SendAsync(MatterProtocolId.SecureChannel, SecureChannelOpcode.Sigma1, sigma1, true, ct).ConfigureAwait(false);

            var sigma2Message = await MatterPaseClient.ReceiveExpectedAsync(exchange, SecureChannelOpcode.Sigma2, ct).ConfigureAwait(false);
            var sigma2 = sigma2Message.Payload;
            var tree = TlvNode.Parse(sigma2);
            var responderRandom = tree.Get(1).BytesValue;
            ushort peerSessionId = (ushort)tree.Get(2).UnsignedValue;
            var responderEphemeral = tree.Get(3).BytesValue;
            var encrypted2 = tree.Get(4).BytesValue;
            if (responderEphemeral.Length != 65 || responderEphemeral[0] != 4)
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.InvalidSigmaKey));

            byte[] secret;
            try { secret = MatterCase.SharedSecret(ephemeral, responderEphemeral); }
            catch (CryptographicException) { throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.InvalidSigmaKey)); }

            var sigma1Hash = MatterCase.Hash(sigma1);
            var s2k = MatterCase.Derive(secret, MatterCase.Concat(ipk, responderRandom, responderEphemeral, sigma1Hash), "Sigma2", 16);

            TlvNode inner;
            try { inner = TlvNode.Parse(MatterCase.CcmDecrypt(s2k, "NCASE_Sigma2N", encrypted2)); }
            catch (CryptographicException) { throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.SigmaDecryptFailed)); }

            var responderNoc = inner.Get(1).BytesValue;
            var responderSignature = inner.Get(3).BytesValue;
            var cert = MatterCertificate.Decode(responderNoc);
            if (!cert.Verify(fabric.RootPublicKey) || cert.NodeId != peerNodeId || cert.FabricId != fabric.FabricId)
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.CertificateMismatch));
            if (!MatterCase.VerifySignature(cert.PublicKey, MatterCase.Tbs(responderNoc, responderEphemeral, ephemeralPublic), responderSignature))
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.InvalidSignature));

            var s3k = MatterCase.Derive(secret, MatterCase.Concat(ipk, MatterCase.Hash(sigma1, sigma2)), "Sigma3", 16);            var signature = MatterCase.Sign(fabric.ControllerKey, MatterCase.Tbs(fabric.ControllerNoc, ephemeralPublic, responderEphemeral));
            var plain3 = new TlvWriter().StartStructure(TlvTag.Anonymous)
                .PutBytes(1, fabric.ControllerNoc).PutBytes(3, signature).EndContainer().ToArray();
            var sigma3 = new TlvWriter().StartStructure(TlvTag.Anonymous)
                .PutBytes(1, MatterCase.CcmEncrypt(s3k, "NCASE_Sigma3N", plain3)).EndContainer().ToArray();
            await exchange.SendAsync(MatterProtocolId.SecureChannel, SecureChannelOpcode.Sigma3, sigma3, true, ct).ConfigureAwait(false);

            var status = await MatterPaseClient.ReceiveExpectedAsync(exchange, SecureChannelOpcode.StatusReport, ct).ConfigureAwait(false);
            if (!MatterPaseClient.IsSuccess(status.Payload))
                throw new MatterPaseException(MatterSessionMessages.Format(MatterSessionMessage.CaseRejected));
            exchange.Close();

            var keys = MatterCase.SessionKeys(secret, ipk, MatterCase.Hash(sigma1, sigma2, sigma3));
            var codec = new MatterSecureCodec(keys, true, peerSessionId, fabric.ControllerNodeId, peerNodeId) { LocalSessionId = localSessionId };
            return new MatterCaseSession
            {
                Channel = new MatterChannel(transport, remote, codec, mrp),
                Keys = keys,
                LocalSessionId = localSessionId,
                PeerSessionId = peerSessionId,
                PeerNodeId = peerNodeId
            };
        }
    }
}
