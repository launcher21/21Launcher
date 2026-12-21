using System.Security.Cryptography;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterSecureCodecTests
    {
        private static (MatterSecureCodec initiator, MatterSecureCodec responder) CreatePair()
        {
            var keys = new MatterSessionKeys { I2RKey = RandomNumberGenerator.GetBytes(16), R2IKey = RandomNumberGenerator.GetBytes(16) };
            // Initiator sendet an Responder-Session 0x1111, Responder sendet an Initiator-Session 0x2222.
            var i = new MatterSecureCodec(keys, true, 0x1111) { LocalSessionId = 0x2222 };
            var r = new MatterSecureCodec(keys, false, 0x2222) { LocalSessionId = 0x1111 };
            return (i, r);
        }

        [Fact]
        public void EncryptedMessage_RoundTrips()
        {
            var (i, r) = CreatePair();
            var protocol = new MatterProtocolHeader { ExchangeFlags = MatterExchangeFlags.Initiator | MatterExchangeFlags.Reliability, Opcode = 0x02, ExchangeId = 7, ProtocolId = MatterProtocolId.InteractionModel };

            var datagram = i.Encode(42, protocol, new byte[] { 1, 2, 3 });

            Assert.True(r.TryDecode(datagram, out var msg));
            Assert.Equal(42u, msg!.Header.MessageCounter);
            Assert.Equal(7, msg.Protocol.ExchangeId);
            Assert.Equal(new byte[] { 1, 2, 3 }, msg.Payload);
        }

        [Fact]
        public void TamperedMessage_IsRejected()
        {
            var (i, r) = CreatePair();
            var protocol = new MatterProtocolHeader { Opcode = 1, ExchangeId = 1, ProtocolId = 1 };
            var datagram = i.Encode(1, protocol, new byte[] { 5 });
            datagram[^1] ^= 0xFF;

            Assert.False(r.TryDecode(datagram, out _));
        }

        [Fact]
        public void WrongDirection_IsRejected()
        {
            var (i, _) = CreatePair();
            var protocol = new MatterProtocolHeader { Opcode = 1, ExchangeId = 1, ProtocolId = 1 };
            var datagram = i.Encode(1, protocol, new byte[] { 5 });

            // Eigene Nachricht darf mit den gleichen Schlüsseln nicht zurück entschlüsselt werden.
            Assert.False(i.TryDecode(datagram, out _));
        }
    }
}
