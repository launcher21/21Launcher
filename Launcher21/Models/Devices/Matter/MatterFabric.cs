using System.Security.Cryptography;

namespace Launcher21.Models.Devices.Matter
{
    /// <summary>Matter-Zertifikat im TLV-Format (RCAC/ICAC/NOC). Signatur: ECDSA-SHA256 (P1363, 64 Byte) über das TLV der Felder 1-10.</summary>
    public sealed class MatterCertificate
    {
        public static readonly DateTime MatterEpoch = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private const byte DnNodeId = 17;
        private const byte DnIcacId = 19;
        private const byte DnRcacId = 20;
        private const byte DnFabricId = 21;
        private const byte DnCaseAuthTag = 22;

        public byte[] SerialNumber { get; set; } = Array.Empty<byte>();
        public Dictionary<byte, ulong> Issuer { get; set; } = new();
        public Dictionary<byte, ulong> Subject { get; set; } = new();
        public uint NotBefore { get; set; }
        public uint NotAfter { get; set; }
        public byte[] PublicKey { get; set; } = Array.Empty<byte>();
        public bool IsCa { get; set; }
        public byte KeyUsage { get; set; }
        public byte[] SubjectKeyId { get; set; } = Array.Empty<byte>();
        public byte[] AuthorityKeyId { get; set; } = Array.Empty<byte>();
        public byte[] Signature { get; set; } = Array.Empty<byte>();

        public ulong? NodeId => Subject.TryGetValue(DnNodeId, out var v) ? v : null;
        public ulong? FabricId => Subject.TryGetValue(DnFabricId, out var v) ? v : null;
        public ulong? RcacId => Subject.TryGetValue(DnRcacId, out var v) ? v : null;
        public ulong? CaseAuthTag => Subject.TryGetValue(DnCaseAuthTag, out var v) ? v : null;

        public static uint ToMatterTime(DateTime utc) => (uint)(utc.ToUniversalTime() - MatterEpoch).TotalSeconds;

        public static Dictionary<byte, ulong> RcacSubject(ulong rcacId, ulong fabricId) =>
            new() { [DnRcacId] = rcacId, [DnFabricId] = fabricId };

        public static Dictionary<byte, ulong> NocSubject(ulong nodeId, ulong fabricId, uint? caseAuthTag = null)
        {
            var subject = new Dictionary<byte, ulong> { [DnNodeId] = nodeId, [DnFabricId] = fabricId };
            if (caseAuthTag is { } cat) subject[DnCaseAuthTag] = cat;
            return subject;
        }

        public static byte[] KeyId(byte[] publicKey) => SHA1.HashData(publicKey);

        /// <summary>Matter signiert das DER-kodierte X.509-TBSCertificate, nicht das TLV.</summary>
        public byte[] EncodeTbs() => EncodeDerTbs();

        private static byte[] Der(byte tag, params byte[][] parts)
        {
            int len = 0;
            foreach (var p in parts) len += p.Length;
            var header = new List<byte> { tag };
            if (len < 0x80) header.Add((byte)len);
            else if (len < 0x100) { header.Add(0x81); header.Add((byte)len); }
            else { header.Add(0x82); header.Add((byte)(len >> 8)); header.Add((byte)len); }
            var result = new byte[header.Count + len];
            header.CopyTo(result);
            int o = header.Count;
            foreach (var p in parts) { p.CopyTo(result, o); o += p.Length; }
            return result;
        }

        private static byte[] DerOid(string oid)
        {
            var arcs = oid.Split('.').Select(ulong.Parse).ToArray();
            var body = new List<byte> { (byte)(arcs[0] * 40 + arcs[1]) };
            foreach (var arc in arcs.Skip(2))
            {
                var tmp = new Stack<byte>();
                tmp.Push((byte)(arc & 0x7F));
                for (var v = arc >> 7; v > 0; v >>= 7) tmp.Push((byte)(0x80 | (v & 0x7F)));
                body.AddRange(tmp);
            }
            return Der(0x06, body.ToArray());
        }

        private static byte[] DerInteger(byte[] bigEndian)
        {
            int i = 0;
            while (i < bigEndian.Length - 1 && bigEndian[i] == 0) i++;
            var trimmed = bigEndian[i..];
            if (trimmed.Length == 0) trimmed = new byte[] { 0 };
            if ((trimmed[0] & 0x80) != 0) trimmed = new byte[] { 0 }.Concat(trimmed).ToArray();
            return Der(0x02, trimmed);
        }

        private static byte[] DerTime(uint matterSeconds)
        {
            if (matterSeconds == 0)
                return Der(0x18, System.Text.Encoding.ASCII.GetBytes("99991231235959Z"));
            var t = MatterEpoch.AddSeconds(matterSeconds);
            if (t.Year < 2050)
                return Der(0x17, System.Text.Encoding.ASCII.GetBytes(t.ToString("yyMMddHHmmss") + "Z"));
            return Der(0x18, System.Text.Encoding.ASCII.GetBytes(t.ToString("yyyyMMddHHmmss") + "Z"));
        }

        private static byte[] DerName(Dictionary<byte, ulong> dn)
        {
            var sets = new List<byte[]>();
            foreach (var (key, value) in dn.OrderBy(k => k.Key))
            {
                int suffix = key switch { DnNodeId => 1, DnIcacId => 3, DnRcacId => 4, DnFabricId => 5, DnCaseAuthTag => 6, _ => throw new InvalidDataException("Unbekanntes DN-Attribut.") };
                var oid = DerOid("1.3.6.1.4.1.37244.1." + suffix);
                var val = Der(0x0C, System.Text.Encoding.ASCII.GetBytes(key == DnCaseAuthTag ? value.ToString("X8") : value.ToString("X16")));
                sets.Add(Der(0x31, Der(0x30, oid, val)));
            }
            return Der(0x30, sets.ToArray());
        }

        private static byte[] DerExtension(string oid, bool critical, byte[] value) =>
            critical
                ? Der(0x30, DerOid(oid), Der(0x01, new byte[] { 0xFF }), Der(0x04, value))
                : Der(0x30, DerOid(oid), Der(0x04, value));

        private byte[] EncodeDerTbs()
        {
            var sigAlg = Der(0x30, DerOid("1.2.840.10045.4.3.2"));
            var spki = Der(0x30,
                Der(0x30, DerOid("1.2.840.10045.2.1"), DerOid("1.2.840.10045.3.1.7")),
                Der(0x03, new byte[] { 0 }.Concat(PublicKey).ToArray()));

            var basic = IsCa
                ? Der(0x30, Der(0x01, new byte[] { 0xFF }))
                : Der(0x30);

            byte reversed = 0;
            for (int b = 0; b < 8; b++)
                if ((KeyUsage & (1 << b)) != 0) reversed |= (byte)(0x80 >> b);
            int unused = 0;
            while (unused < 8 && (reversed & (1 << unused)) == 0) unused++;
            if (reversed == 0) unused = 0;
            var keyUsage = Der(0x03, new byte[] { (byte)unused, reversed });

            var exts = new List<byte[]>
            {
                DerExtension("2.5.29.19", true, basic),
                DerExtension("2.5.29.15", true, keyUsage)
            };
            if (!IsCa)
                exts.Add(DerExtension("2.5.29.37", true, Der(0x30, DerOid("1.3.6.1.5.5.7.3.2"), DerOid("1.3.6.1.5.5.7.3.1"))));
            exts.Add(DerExtension("2.5.29.14", false, Der(0x04, SubjectKeyId)));
            exts.Add(DerExtension("2.5.29.35", false, Der(0x30, Der(0x80, AuthorityKeyId))));

            return Der(0x30,
                Der(0xA0, Der(0x02, new byte[] { 2 })),
                DerInteger(SerialNumber),
                sigAlg,
                DerName(Issuer),
                Der(0x30, DerTime(NotBefore), DerTime(NotAfter)),
                DerName(Subject),
                spki,
                Der(0xA3, Der(0x30, exts.ToArray())));
        }

        public byte[] Encode()
        {
            var w = new TlvWriter().StartStructure(TlvTag.Anonymous);
            w.PutBytes(1, SerialNumber);
            w.PutUnsigned(2, 1);
            WriteDn(w, 3, Issuer);
            w.PutUnsigned(4, NotBefore);
            w.PutUnsigned(5, NotAfter);
            WriteDn(w, 6, Subject);
            w.PutUnsigned(7, 1);
            w.PutUnsigned(8, 1);
            w.PutBytes(9, PublicKey);

            w.StartList(10);
            w.StartStructure(1).PutBool(1, IsCa).EndContainer();
            w.PutUnsigned(2, KeyUsage);
            if (!IsCa)
                w.StartArray(3).PutUnsigned(TlvTag.Anonymous, 2).PutUnsigned(TlvTag.Anonymous, 1).EndContainer();
            w.PutBytes(4, SubjectKeyId);
            w.PutBytes(5, AuthorityKeyId);
            w.EndContainer();

            w.PutBytes(11, Signature);
            return w.EndContainer().ToArray();
        }

        private static void WriteDn(TlvWriter w, byte tag, Dictionary<byte, ulong> dn)
        {
            w.StartList(tag);
            foreach (var (key, value) in dn.OrderBy(k => k.Key))
                w.PutUnsigned(key, value);
            w.EndContainer();
        }

        public static MatterCertificate Decode(byte[] data)
        {
            var root = TlvNode.Parse(data);
            var cert = new MatterCertificate
            {
                SerialNumber = root.Get(1).BytesValue,
                Issuer = ReadDn(root.Get(3)),
                NotBefore = (uint)root.Get(4).UnsignedValue,
                NotAfter = (uint)root.Get(5).UnsignedValue,
                Subject = ReadDn(root.Get(6)),
                PublicKey = root.Get(9).BytesValue,
                Signature = root.Get(11).BytesValue
            };

            if (root.Get(2).UnsignedValue != 1 || root.Get(7).UnsignedValue != 1 || root.Get(8).UnsignedValue != 1)
                throw new InvalidDataException("Nicht unterstützter Zertifikatsalgorithmus.");

            var ext = root.Get(10);
            cert.IsCa = ext.Find(1)?.Find(1)?.BoolValue ?? false;
            cert.KeyUsage = (byte)(ext.GetUInt(2, 0));
            cert.SubjectKeyId = ext.Find(4)?.BytesValue ?? Array.Empty<byte>();
            cert.AuthorityKeyId = ext.Find(5)?.BytesValue ?? Array.Empty<byte>();
            return cert;
        }

        private static Dictionary<byte, ulong> ReadDn(TlvNode list)
        {
            var result = new Dictionary<byte, ulong>();
            foreach (var child in list.Children)
                if (child.Type == TlvType.UnsignedInt)
                    result[(byte)child.Tag.Value] = child.UnsignedValue;
            return result;
        }

        public void Sign(ECDsa issuerKey) =>
            Signature = issuerKey.SignData(EncodeTbs(), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        public bool Verify(byte[] issuerPublicKey)
        {
            if (Signature.Length != 64)
                return false;
            using var ecdsa = MatterKeys.ImportPublicKey(issuerPublicKey);
            return ecdsa.VerifyData(EncodeTbs(), Signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
    }

    public static class MatterKeys
    {
        public static ECDsa CreateKey() => ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public static byte[] ExportPublicKey(ECDsa key)
        {
            var p = key.ExportParameters(false);
            var result = new byte[65];
            result[0] = 0x04;
            p.Q.X!.CopyTo(result, 1 + 32 - p.Q.X.Length);
            p.Q.Y!.CopyTo(result, 33 + 32 - p.Q.Y.Length);
            return result;
        }

        public static ECDsa ImportPublicKey(byte[] uncompressed)
        {
            if (uncompressed.Length != 65 || uncompressed[0] != 0x04)
                throw new CryptographicException("Ungültiger öffentlicher Schlüssel.");
            return ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = uncompressed[1..33], Y = uncompressed[33..65] }
            });
        }
    }

    /// <summary>Eigene Fabric des Launchers: Root-CA, Controller-Zertifikat und abgeleitete Fabric-Werte.</summary>
    public sealed class MatterFabric : IDisposable
    {
        public const ulong DefaultControllerNodeId = 0x0000000000000001;
        /// <summary>
        /// CASE Authenticated Tag shared by all Launcher21 controllers of a fabric (identifier 0x4C21, version 1).
        /// Devices grant Administer to this tag, so every installation can use its own controller node ID.
        /// </summary>
        public const uint ControllerCaseAuthTag = 0x4C210001;
        /// <summary>ACL subject for <see cref="ControllerCaseAuthTag"/> (CAT subjects are 0xFFFFFFFD_xxxx_yyyy).</summary>
        public const ulong AdminSubject = 0xFFFFFFFD00000000UL | ControllerCaseAuthTag;

        private readonly ECDsa _rootKey;
        private long _serial;

        public ulong FabricId { get; }
        public ushort VendorId { get; set; } = 0xFFF1;
        public byte[] RootCertificate { get; private set; }
        public byte[] RootPublicKey { get; }
        public byte[] IpkEpochKey { get; }
        public ulong ControllerNodeId { get; private set; }
        public ECDsa ControllerKey { get; private set; }
        public byte[] ControllerNoc { get; private set; }

        private MatterFabric(ulong fabricId, ECDsa rootKey, byte[] rcac, byte[] ipkEpoch, ulong controllerNodeId, ECDsa controllerKey, byte[] controllerNoc, long serial)
        {
            FabricId = fabricId;
            _rootKey = rootKey;
            RootCertificate = rcac;
            RootPublicKey = MatterKeys.ExportPublicKey(rootKey);
            IpkEpochKey = ipkEpoch;
            ControllerNodeId = controllerNodeId;
            ControllerKey = controllerKey;
            ControllerNoc = controllerNoc;
            _serial = serial;
        }

        public static MatterFabric Create(ulong fabricId, ulong controllerNodeId = DefaultControllerNodeId)
        {
            var rootKey = MatterKeys.CreateKey();
            var rootPub = MatterKeys.ExportPublicKey(rootKey);
            var keyId = MatterCertificate.KeyId(rootPub);

            var rcac = new MatterCertificate
            {
                SerialNumber = new byte[] { 1 },
                Issuer = MatterCertificate.RcacSubject(1, fabricId),
                Subject = MatterCertificate.RcacSubject(1, fabricId),
                NotBefore = MatterCertificate.ToMatterTime(DateTime.UtcNow.AddDays(-1)),
                NotAfter = 0,
                PublicKey = rootPub,
                IsCa = true,
                KeyUsage = 0x60,
                SubjectKeyId = keyId,
                AuthorityKeyId = keyId
            };
            rcac.Sign(rootKey);

            var controllerKey = MatterKeys.CreateKey();
            var fabric = new MatterFabric(fabricId, rootKey, rcac.Encode(), RandomNumberGenerator.GetBytes(16), controllerNodeId, controllerKey, Array.Empty<byte>(), 1);
            fabric.ControllerNoc = fabric.IssueNoc(controllerNodeId, MatterKeys.ExportPublicKey(controllerKey), ControllerCaseAuthTag);
            return fabric;
        }

        /// <summary>
        /// Gives this installation its own controller identity (new key, random node ID, NOC with <see cref="ControllerCaseAuthTag"/>)
        /// within the same fabric - used after importing a fabric from another installation, so both can control the devices in parallel.
        /// </summary>
        public void CreateNewControllerIdentity()
        {
            var key = MatterKeys.CreateKey();
            ulong nodeId;
            // Operational node IDs: 0x0000_0000_0000_0001 .. 0xFFFF_FFEF_FFFF_FFFF
            do { nodeId = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)) & 0x7FFFFFFFFFFFFFFFUL; } while (nodeId == 0);
            ControllerNoc = IssueNoc(nodeId, MatterKeys.ExportPublicKey(key), ControllerCaseAuthTag);
            var old = ControllerKey;
            ControllerKey = key;
            ControllerNodeId = nodeId;
            old.Dispose();
        }

        /// <summary>Stellt ein NOC für einen Node aus (Gerät beim Commissioning oder Controller selbst).</summary>
        public byte[] IssueNoc(ulong nodeId, byte[] nodePublicKey, uint? caseAuthTag = null)
        {
            var noc = new MatterCertificate
            {
                // Random serial: several installations issue certificates with the same root key
                SerialNumber = RandomSerial(),
                Issuer = MatterCertificate.RcacSubject(1, FabricId),
                Subject = MatterCertificate.NocSubject(nodeId, FabricId, caseAuthTag),
                NotBefore = MatterCertificate.ToMatterTime(DateTime.UtcNow.AddDays(-1)),
                NotAfter = 0,
                PublicKey = nodePublicKey,
                IsCa = false,
                KeyUsage = 0x01,
                SubjectKeyId = MatterCertificate.KeyId(nodePublicKey),
                AuthorityKeyId = MatterCertificate.KeyId(RootPublicKey)
            };
            noc.Sign(_rootKey);
            return noc.Encode();
        }

        private byte[] RandomSerial()
        {
            Interlocked.Increment(ref _serial);
            var serial = RandomNumberGenerator.GetBytes(8);
            serial[0] &= 0x7F;
            serial[0] |= 0x01;
            return serial;
        }

        /// <summary>Compressed Fabric ID = HKDF(RootPublicKey ohne 0x04, Salt = FabricId BE, "CompressedFabric", 8).</summary>
        public ulong CompressedFabricId => ComputeCompressedFabricId(RootPublicKey, FabricId);

        public static ulong ComputeCompressedFabricId(byte[] rootPublicKey, ulong fabricId)
        {
            var salt = new byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(salt, fabricId);
            var okm = HKDF.DeriveKey(HashAlgorithmName.SHA256, rootPublicKey.AsSpan(1).ToArray(), 8, salt, System.Text.Encoding.ASCII.GetBytes("CompressedFabric"));
            return System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(okm);
        }

        /// <summary>Operational IPK = HKDF(Epoch-Key, Salt = CompressedFabricId BE, "GroupKey v1.0", 16).</summary>
        public byte[] OperationalIpk
        {
            get
            {
                var salt = new byte[8];
                System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(salt, CompressedFabricId);
                return HKDF.DeriveKey(HashAlgorithmName.SHA256, IpkEpochKey, 16, salt, System.Text.Encoding.ASCII.GetBytes("GroupKey v1.0"));
            }
        }

        public byte[] Export()
        {
            var w = new TlvWriter().StartStructure(TlvTag.Anonymous)
                .PutUnsigned(1, FabricId)
                .PutUnsigned(2, ControllerNodeId)
                .PutBytes(3, _rootKey.ExportPkcs8PrivateKey())
                .PutBytes(4, RootCertificate)
                .PutBytes(5, ControllerKey.ExportPkcs8PrivateKey())
                .PutBytes(6, ControllerNoc)
                .PutBytes(7, IpkEpochKey)
                .PutUnsigned(8, (ulong)Interlocked.Read(ref _serial))
                .PutUnsigned(9, VendorId)
                .EndContainer();
            return w.ToArray();
        }

        public static MatterFabric Import(byte[] data)
        {
            var root = TlvNode.Parse(data);
            var rootKey = MatterKeys.CreateKey();
            rootKey.ImportPkcs8PrivateKey(root.Get(3).BytesValue, out _);
            var controllerKey = MatterKeys.CreateKey();
            controllerKey.ImportPkcs8PrivateKey(root.Get(5).BytesValue, out _);

            var fabric = new MatterFabric(root.Get(1).UnsignedValue, rootKey, root.Get(4).BytesValue, root.Get(7).BytesValue,
                root.Get(2).UnsignedValue, controllerKey, root.Get(6).BytesValue, (long)root.Get(8).UnsignedValue)
            {
                VendorId = (ushort)(root.GetUInt(9, 0xFFF1))
            };
            // Controller certificates of earlier versions have no CAT; devices commissioned now grant Administer only to the CAT
            if (MatterCertificate.Decode(fabric.ControllerNoc).CaseAuthTag != ControllerCaseAuthTag)
                fabric.ControllerNoc = fabric.IssueNoc(fabric.ControllerNodeId, MatterKeys.ExportPublicKey(controllerKey), ControllerCaseAuthTag);
            return fabric;
        }

        public void Dispose()
        {
            _rootKey.Dispose();
            ControllerKey.Dispose();
        }
    }
}
