using System.Net;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterTransportTests
    {
        [Fact]
        public void ParseOperationalInstance()
        {
            Assert.True(MatterMdnsParser.TryParseOperationalInstance("AABBCCDD11223344-0000000000000005", out var fabric, out var node));
            Assert.Equal(0xAABBCCDD11223344UL, fabric);
            Assert.Equal(5UL, node);
            Assert.False(MatterMdnsParser.TryParseOperationalInstance("xyz", out _, out _));
        }

        [Fact]
        public void ParseCommissionableTxt()
        {
            var info = MatterMdnsParser.ParseCommissionable("inst", "host.local", 5540,
                new[] { IPAddress.Parse("192.168.1.10") },
                new[] { "D=3840", "VP=4417+8194", "CM=1", "SII=800", "SAI=250" });

            Assert.Equal(3840, info.Discriminator);
            Assert.Equal(4417, info.VendorId);
            Assert.Equal(8194, info.ProductId);
            Assert.True(info.CommissioningMode);
            Assert.Equal(800, info.Mrp.IdleIntervalMs);
            Assert.Equal(250, info.Mrp.ActiveIntervalMs);
        }

        [Fact]
        public async Task ReliableMessageIsDeliveredAndAcknowledged()
        {
            using var a = new MatterUdpTransport();
            using var b = new MatterUdpTransport();
            using var channelA = new MatterChannel(a, new IPEndPoint(IPAddress.Loopback, b.LocalPort));
            using var channelB = new MatterChannel(b, new IPEndPoint(IPAddress.Loopback, a.LocalPort));
            a.Start();
            b.Start();

            var received = new TaskCompletionSource<MatterReceivedMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            channelB.UnsolicitedMessage += (ex, msg) =>
            {
                received.TrySetResult(msg);
                _ = ex.SendAsync(MatterProtocolId.InteractionModel, 0x02, new byte[] { 9 }, reliable: false);
            };

            var exchange = channelA.CreateExchange();
            await exchange.SendAsync(MatterProtocolId.InteractionModel, 0x01, new byte[] { 1, 2, 3 });

            var msgB = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(new byte[] { 1, 2, 3 }, msgB.Payload);

            var reply = await exchange.ReceiveAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(new byte[] { 9 }, reply.Payload);
        }

        [Fact]
        public async Task UnansweredReliableMessageTimesOut()
        {
            using var a = new MatterUdpTransport();
            using var silent = new MatterUdpTransport();
            var mrp = new MatterMrpParameters { IdleIntervalMs = 20, ActiveIntervalMs = 20, MaxTransmissions = 3 };
            using var channel = new MatterChannel(a, new IPEndPoint(IPAddress.Loopback, silent.LocalPort), null, mrp);
            a.Start();

            var exchange = channel.CreateExchange();
            await exchange.SendAsync(MatterProtocolId.InteractionModel, 0x01, new byte[] { 1 });
            var error = await Assert.ThrowsAsync<TimeoutException>(() => exchange.ReceiveAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("Matter device did not acknowledge the message (MRP).", error.Message);
        }

        [Fact]
        public async Task ReceiveWithoutResponseReportsTimeout()
        {
            using var transport = new MatterUdpTransport();
            using var channel = new MatterChannel(transport, new IPEndPoint(IPAddress.Loopback, 5540));
            var exchange = channel.CreateExchange();
            var error = await Assert.ThrowsAsync<TimeoutException>(() => exchange.ReceiveAsync(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken));
            Assert.Equal("No response from the Matter device.", error.Message);
        }
    }
}
