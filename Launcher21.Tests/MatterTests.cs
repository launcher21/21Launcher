using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterTlvTests
    {
        [Fact]
        public void Unsigned_Anonymous_Uint8_42()
        {
            var data = new TlvWriter().PutUnsigned(TlvTag.Anonymous, 42).ToArray();
            Assert.Equal(new byte[] { 0x04, 0x2A }, data);
        }

        [Fact]
        public void Signed_Anonymous_Minus17()
        {
            var data = new TlvWriter().PutSigned(TlvTag.Anonymous, -17).ToArray();
            Assert.Equal(new byte[] { 0x00, 0xEF }, data);
        }

        [Fact]
        public void Bool_True_Null_And_EmptyStruct()
        {
            Assert.Equal(new byte[] { 0x09 }, new TlvWriter().PutBool(TlvTag.Anonymous, true).ToArray());
            Assert.Equal(new byte[] { 0x14 }, new TlvWriter().PutNull(TlvTag.Anonymous).ToArray());
            Assert.Equal(new byte[] { 0x15, 0x18 }, new TlvWriter().StartStructure(TlvTag.Anonymous).EndContainer().ToArray());
        }

        [Fact]
        public void Utf8_Hello()
        {
            var data = new TlvWriter().PutString(TlvTag.Anonymous, "Hello!").ToArray();
            Assert.Equal(new byte[] { 0x0C, 0x06, 0x48, 0x65, 0x6C, 0x6C, 0x6F, 0x21 }, data);
        }

        [Fact]
        public void OctetString_And_ContextTag()
        {
            var data = new TlvWriter().PutBytes(TlvTag.Anonymous, new byte[] { 0, 1, 2, 3, 4 }).ToArray();
            Assert.Equal(new byte[] { 0x10, 0x05, 0, 1, 2, 3, 4 }, data);

            var tagged = new TlvWriter().PutUnsigned(TlvTag.Context(1), 42).ToArray();
            Assert.Equal(new byte[] { 0x24, 0x01, 0x2A }, tagged);
        }

        [Fact]
        public void Integer_Sizes_Are_Minimal()
        {
            Assert.Equal(new byte[] { 0x05, 0x00, 0x01 }, new TlvWriter().PutUnsigned(TlvTag.Anonymous, 256).ToArray());
            Assert.Equal(new byte[] { 0x01, 0x00, 0xFF }, new TlvWriter().PutSigned(TlvTag.Anonymous, -256).ToArray());
        }

        [Fact]
        public void Structure_RoundTrip_Via_Tree()
        {
            var data = new TlvWriter()
                .StartStructure(TlvTag.Anonymous)
                .PutUnsigned(0, 0x1234567890UL)
                .PutSigned(1, -70000)
                .PutBytes(2, new byte[] { 1, 2, 3 })
                .PutString(3, "Matter")
                .PutBool(4, true)
                .StartArray(5).PutUnsigned(TlvTag.Anonymous, 7).PutUnsigned(TlvTag.Anonymous, 8).EndContainer()
                .EndContainer()
                .ToArray();

            var root = TlvNode.Parse(data);
            Assert.Equal(TlvType.Structure, root.Type);
            Assert.Equal(0x1234567890UL, root.Get(0).UnsignedValue);
            Assert.Equal(-70000, root.Get(1).SignedValue);
            Assert.Equal(new byte[] { 1, 2, 3 }, root.Get(2).BytesValue);
            Assert.Equal("Matter", root.Get(3).StringValue);
            Assert.True(root.Get(4).BoolValue);
            Assert.Equal(2, root.Get(5).Children.Count);
            Assert.Null(root.Find(9));
        }

        [Fact]
        public void Truncated_Data_Throws()
        {
            var reader = new TlvReader(new byte[] { 0x05, 0x01 });
            Assert.Throws<InvalidDataException>(() => reader.Read());
        }
    }

    public class MatterMessageTests
    {
        [Fact]
        public void MessageHeader_RoundTrip()
        {
            var header = new MatterMessageHeader
            {
                SessionId = 0x1234,
                MessageCounter = 0xAABBCCDD,
                SourceNodeId = 0x0102030405060708,
                DestinationNodeId = 0x1111222233334444
            };
            var bytes = header.Encode();
            Assert.Equal(24, bytes.Length);

            var decoded = MatterMessageHeader.Decode(bytes, out int consumed);
            Assert.Equal(24, consumed);
            Assert.Equal(header.SessionId, decoded.SessionId);
            Assert.Equal(header.MessageCounter, decoded.MessageCounter);
            Assert.Equal(header.SourceNodeId, decoded.SourceNodeId);
            Assert.Equal(header.DestinationNodeId, decoded.DestinationNodeId);
        }

        [Fact]
        public void Unsecured_Message_RoundTrip_With_Ack()
        {
            var msg = new MatterUnsecuredMessage
            {
                Header = new MatterMessageHeader { MessageCounter = 7 },
                Protocol = new MatterProtocolHeader
                {
                    ExchangeFlags = MatterExchangeFlags.Initiator | MatterExchangeFlags.Reliability,
                    Opcode = SecureChannelOpcode.PbkdfParamRequest,
                    ExchangeId = 0xBEEF,
                    ProtocolId = MatterProtocolId.SecureChannel,
                    AckCounter = 99
                },
                Payload = new byte[] { 1, 2, 3 }
            };

            var decoded = MatterUnsecuredMessage.Decode(msg.Encode());
            Assert.Equal(7u, decoded.Header.MessageCounter);
            Assert.True(decoded.Protocol.IsInitiator);
            Assert.True(decoded.Protocol.NeedsAck);
            Assert.True(decoded.Protocol.IsAck);
            Assert.Equal(99u, decoded.Protocol.AckCounter);
            Assert.Equal(0xBEEF, decoded.Protocol.ExchangeId);
            Assert.Equal(new byte[] { 1, 2, 3 }, decoded.Payload);
        }
    }

    public class MatterSetupPayloadTests
    {
        [Fact]
        public void ManualCode_DefaultTestVector()
        {
            var p = MatterSetupPayload.ParseManualCode("34970112332");
            Assert.Equal(20202021u, p.Passcode);
            Assert.Equal(15, p.ShortDiscriminator);
        }

        [Fact]
        public void ManualCode_WithDashes_And_WrongCheckDigit()
        {
            Assert.Equal(20202021u, MatterSetupPayload.ParseManualCode("3497-011-2332").Passcode);
            Assert.False(MatterSetupPayload.TryParse("34970112333", out _));
        }

        [Fact]
        public void ManualCode_RoundTrip()
        {
            var p = new MatterSetupPayload { Passcode = 20202021, Discriminator = 15 };
            Assert.Equal("34970112332", p.ToManualCode());
        }

        [Fact]
        public void Qr_RoundTrip()
        {
            var p = new MatterSetupPayload
            {
                Passcode = 20202021,
                Discriminator = 3840,
                HasFullDiscriminator = true,
                VendorId = 0xFFF1,
                ProductId = 0x8001,
                RendezvousFlags = 4
            };
            var parsed = MatterSetupPayload.ParseQr(p.ToQrString());
            Assert.Equal(20202021u, parsed.Passcode);
            Assert.Equal(3840, parsed.Discriminator);
            Assert.Equal(0xFFF1, parsed.VendorId);
            Assert.Equal(0x8001, parsed.ProductId);
            Assert.Equal(4, parsed.RendezvousFlags);
        }

        [Fact]
        public void Qr_KnownReferenceVector()
        {
            var p = MatterSetupPayload.ParseQr("MT:Y.K9042C00KA0648G00");
            Assert.Equal(20202021u, p.Passcode);
            Assert.Equal(3840, p.Discriminator);
            Assert.Equal(0xFFF1, p.VendorId);
        }

        [Fact]
        public void Base38_RoundTrip()
        {
            var data = new byte[] { 10, 10, 10, 255, 0 };
            Assert.Equal(data, MatterSetupPayload.Base38Decode(MatterSetupPayload.Base38Encode(data)));
        }

        [Fact]
        public void InvalidInput_Rejected()
        {
            Assert.False(MatterSetupPayload.TryParse("MT:", out _));
            Assert.False(MatterSetupPayload.TryParse("123", out _));
        }
    }
}
