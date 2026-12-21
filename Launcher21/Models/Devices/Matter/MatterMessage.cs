using System.Buffers.Binary;

namespace Launcher21.Models.Devices.Matter
{
    public static class MatterProtocolId
    {
        public const ushort SecureChannel = 0x0000;
        public const ushort InteractionModel = 0x0001;
    }

    public static class SecureChannelOpcode
    {
        public const byte MrpStandaloneAck = 0x10;
        public const byte PbkdfParamRequest = 0x20;
        public const byte PbkdfParamResponse = 0x21;
        public const byte Pake1 = 0x22;
        public const byte Pake2 = 0x23;
        public const byte Pake3 = 0x24;
        public const byte Sigma1 = 0x30;
        public const byte Sigma2 = 0x31;
        public const byte Sigma3 = 0x32;
        public const byte Sigma2Resume = 0x33;
        public const byte StatusReport = 0x40;
    }

    public static class InteractionModelOpcode
    {
        public const byte StatusResponse = 0x01;
        public const byte ReadRequest = 0x02;
        public const byte SubscribeRequest = 0x03;
        public const byte SubscribeResponse = 0x04;
        public const byte ReportData = 0x05;
        public const byte WriteRequest = 0x06;
        public const byte WriteResponse = 0x07;
        public const byte InvokeRequest = 0x08;
        public const byte InvokeResponse = 0x09;
        public const byte TimedRequest = 0x0A;
    }

    [Flags]
    public enum MatterExchangeFlags : byte
    {
        None = 0,
        Initiator = 0x01,
        Acknowledgement = 0x02,
        Reliability = 0x04,
        SecuredExtensions = 0x08,
        Vendor = 0x10
    }

    public sealed class MatterMessageHeader
    {
        public const int MinLength = 8;

        public byte Version { get; set; }
        public ushort SessionId { get; set; }
        public byte SecurityFlags { get; set; }
        public uint MessageCounter { get; set; }
        public ulong? SourceNodeId { get; set; }
        public ulong? DestinationNodeId { get; set; }
        public ushort? DestinationGroupId { get; set; }

        public bool IsUnsecured => SessionId == 0;

        public int EncodedLength =>
            MinLength + (SourceNodeId.HasValue ? 8 : 0) + (DestinationNodeId.HasValue ? 8 : 0) + (DestinationGroupId.HasValue ? 2 : 0);

        public byte[] Encode()
        {
            if (DestinationNodeId.HasValue && DestinationGroupId.HasValue)
                throw new InvalidOperationException("Ziel-Node und Ziel-Gruppe schließen sich aus.");

            var buffer = new byte[EncodedLength];
            byte flags = (byte)((Version & 0x0F) << 4);
            if (SourceNodeId.HasValue) flags |= 0x04;
            if (DestinationNodeId.HasValue) flags |= 0x01;
            else if (DestinationGroupId.HasValue) flags |= 0x02;

            buffer[0] = flags;
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(1), SessionId);
            buffer[3] = SecurityFlags;
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), MessageCounter);

            int offset = MinLength;
            if (SourceNodeId.HasValue)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(offset), SourceNodeId.Value);
                offset += 8;
            }
            if (DestinationNodeId.HasValue)
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(offset), DestinationNodeId.Value);
            else if (DestinationGroupId.HasValue)
                BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), DestinationGroupId.Value);

            return buffer;
        }

        public static MatterMessageHeader Decode(ReadOnlySpan<byte> data, out int consumed)
        {
            if (data.Length < MinLength)
                throw new InvalidDataException("Matter-Nachricht zu kurz.");

            byte flags = data[0];
            var header = new MatterMessageHeader
            {
                Version = (byte)(flags >> 4),
                SessionId = BinaryPrimitives.ReadUInt16LittleEndian(data[1..]),
                SecurityFlags = data[3],
                MessageCounter = BinaryPrimitives.ReadUInt32LittleEndian(data[4..])
            };

            int offset = MinLength;
            if ((flags & 0x04) != 0)
            {
                Require(data, offset, 8);
                header.SourceNodeId = BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]);
                offset += 8;
            }

            switch (flags & 0x03)
            {
                case 1:
                    Require(data, offset, 8);
                    header.DestinationNodeId = BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]);
                    offset += 8;
                    break;
                case 2:
                    Require(data, offset, 2);
                    header.DestinationGroupId = BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
                    offset += 2;
                    break;
                case 3:
                    throw new InvalidDataException("Ungültiges DSIZ im Matter-Header.");
            }

            consumed = offset;
            return header;
        }

        private static void Require(ReadOnlySpan<byte> data, int offset, int count)
        {
            if (offset + count > data.Length)
                throw new InvalidDataException("Matter-Header abgeschnitten.");
        }
    }

    public sealed class MatterProtocolHeader
    {
        public MatterExchangeFlags ExchangeFlags { get; set; }
        public byte Opcode { get; set; }
        public ushort ExchangeId { get; set; }
        public ushort? VendorId { get; set; }
        public ushort ProtocolId { get; set; }
        public uint? AckCounter { get; set; }

        public bool IsInitiator => (ExchangeFlags & MatterExchangeFlags.Initiator) != 0;
        public bool IsAck => (ExchangeFlags & MatterExchangeFlags.Acknowledgement) != 0;
        public bool NeedsAck => (ExchangeFlags & MatterExchangeFlags.Reliability) != 0;

        public byte[] Encode()
        {
            var flags = ExchangeFlags & ~(MatterExchangeFlags.Acknowledgement | MatterExchangeFlags.Vendor);
            if (AckCounter.HasValue) flags |= MatterExchangeFlags.Acknowledgement;
            if (VendorId.HasValue) flags |= MatterExchangeFlags.Vendor;

            int length = 6 + (VendorId.HasValue ? 2 : 0) + (AckCounter.HasValue ? 4 : 0);
            var buffer = new byte[length];
            buffer[0] = (byte)flags;
            buffer[1] = Opcode;
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(2), ExchangeId);

            int offset = 4;
            if (VendorId.HasValue)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), VendorId.Value);
                offset += 2;
            }
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), ProtocolId);
            offset += 2;
            if (AckCounter.HasValue)
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset), AckCounter.Value);

            return buffer;
        }

        public static MatterProtocolHeader Decode(ReadOnlySpan<byte> data, out int consumed)
        {
            if (data.Length < 6)
                throw new InvalidDataException("Matter-Protokoll-Header zu kurz.");

            var header = new MatterProtocolHeader
            {
                ExchangeFlags = (MatterExchangeFlags)data[0],
                Opcode = data[1],
                ExchangeId = BinaryPrimitives.ReadUInt16LittleEndian(data[2..])
            };

            int offset = 4;
            if ((header.ExchangeFlags & MatterExchangeFlags.Vendor) != 0)
            {
                if (data.Length < offset + 4)
                    throw new InvalidDataException("Matter-Protokoll-Header abgeschnitten.");
                header.VendorId = BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
                offset += 2;
            }

            header.ProtocolId = BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
            offset += 2;

            if ((header.ExchangeFlags & MatterExchangeFlags.Acknowledgement) != 0)
            {
                if (data.Length < offset + 4)
                    throw new InvalidDataException("Matter-Protokoll-Header abgeschnitten.");
                header.AckCounter = BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
                offset += 4;
            }

            consumed = offset;
            return header;
        }
    }

    /// <summary>Vollständige, unverschlüsselte Nachricht (Session 0). Für gesicherte Sessions werden Header und Payload getrennt behandelt.</summary>
    public sealed class MatterUnsecuredMessage
    {
        public MatterMessageHeader Header { get; set; } = new();
        public MatterProtocolHeader Protocol { get; set; } = new();
        public byte[] Payload { get; set; } = Array.Empty<byte>();

        public byte[] Encode()
        {
            var h = Header.Encode();
            var p = Protocol.Encode();
            var result = new byte[h.Length + p.Length + Payload.Length];
            h.CopyTo(result, 0);
            p.CopyTo(result, h.Length);
            Payload.CopyTo(result, h.Length + p.Length);
            return result;
        }

        public static MatterUnsecuredMessage Decode(ReadOnlySpan<byte> data)
        {
            var header = MatterMessageHeader.Decode(data, out int hl);
            if (!header.IsUnsecured)
                throw new InvalidDataException("Nachricht ist nicht unsecured.");
            var protocol = MatterProtocolHeader.Decode(data[hl..], out int pl);
            return new MatterUnsecuredMessage
            {
                Header = header,
                Protocol = protocol,
                Payload = data[(hl + pl)..].ToArray()
            };
        }
    }
}
