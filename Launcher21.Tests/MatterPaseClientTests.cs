using System.Net;
using System.Security.Cryptography;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    /// <summary>Simuliert ein Matter-Gerät (Verifier) per Loopback, um den Controller-Handshake Ende-zu-Ende zu testen.</summary>
    public class MatterPaseClientTests
    {
        private sealed class FakeDevice : IDisposable
        {
            public readonly MatterUdpTransport Transport = new();
            private readonly MatterChannel _channel;
            private readonly uint _passcode;
            public MatterSessionKeys? Keys;
            public readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public FakeDevice(uint passcode, int controllerPort)
            {
                _passcode = passcode;
                _channel = new MatterChannel(Transport, new IPEndPoint(IPAddress.Loopback, controllerPort));
                _channel.UnsolicitedMessage += (ex, msg) => _ = RunAsync(ex, msg);
                Transport.Start();
            }

            private async Task RunAsync(MatterExchange ex, MatterReceivedMessage request)
            {
                try
                {
                    await ex.ReceiveAsync(TimeSpan.FromSeconds(5));
                    var salt = RandomNumberGenerator.GetBytes(16);
                    const int iterations = 1000;
                    var reqTree = TlvNode.Parse(request.Payload);
                    ushort initiatorSession = (ushort)reqTree.Get(2).UnsignedValue;

                    var response = new TlvWriter().StartStructure(TlvTag.Anonymous)
                        .PutBytes(1, reqTree.Get(1).BytesValue)
                        .PutBytes(2, RandomNumberGenerator.GetBytes(32))
                        .PutUnsigned(3, 0x4321)
                        .StartStructure(4).PutUnsigned(1, iterations).PutBytes(2, salt).EndContainer()
                        .EndContainer().ToArray();
                    await ex.SendAsync(MatterProtocolId.SecureChannel, SecureChannelOpcode.PbkdfParamResponse, response);

                    var (w0, w1) = MatterPase.DeriveW(_passcode, salt, iterations);
                    var l = MatterPase.ComputeL(w1);
                    var context = MatterPase.ComputeContext(request.Payload, response);

                    var pake1 = await ex.ReceiveAsync(TimeSpan.FromSeconds(5));
                    var shareX = P256Point.Decode(TlvNode.Parse(pake1.Payload).Get(1).BytesValue);
                    var y = MatterPase.RandomScalar();
                    var shareY = MatterPase.VerifierShare(y, w0);
                    var result = MatterPase.FinishVerifier(y, w0, l, shareX, shareY, context);

                    var pake2 = new TlvWriter().StartStructure(TlvTag.Anonymous)
                        .PutBytes(1, shareY.Encode()).PutBytes(2, result.ConfirmationFromVerifier).EndContainer().ToArray();
                    await ex.SendAsync(MatterProtocolId.SecureChannel, SecureChannelOpcode.Pake2, pake2);

                    var pake3 = await ex.ReceiveAsync(TimeSpan.FromSeconds(5));
                    var cA = TlvNode.Parse(pake3.Payload).Get(1).BytesValue;
                    if (!CryptographicOperations.FixedTimeEquals(cA, result.ConfirmationFromProver))
                        throw new InvalidOperationException("cA falsch");

                    Keys = result.Keys;
                    await ex.SendAsync(MatterProtocolId.SecureChannel, SecureChannelOpcode.StatusReport, new byte[8]);
                    Done.TrySetResult();
                }
                catch (Exception e)
                {
                    Done.TrySetException(e);
                }
            }

            public void Dispose()
            {
                _channel.Dispose();
                Transport.Dispose();
            }
        }

        [Fact]
        public async Task Handshake_WithCorrectPasscode_Succeeds()
        {
            using var controller = new MatterUdpTransport();
            using var device = new FakeDevice(20202021, controller.LocalPort);
            controller.Start();

            var establish = MatterPaseClient.EstablishAsync(controller, new IPEndPoint(IPAddress.Loopback, device.Transport.LocalPort), 20202021);
            var first = await Task.WhenAny(establish, device.Done.Task);
            if (first == device.Done.Task)
                await device.Done.Task;
            using var session = await establish;
            await device.Done.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(0x4321, session.PeerSessionId);
            Assert.Equal(device.Keys!.I2RKey, session.Keys.I2RKey);
            Assert.Equal(device.Keys.R2IKey, session.Keys.R2IKey);
        }

        [Fact]
        public async Task Handshake_WithWrongPasscode_Fails()
        {
            using var controller = new MatterUdpTransport();
            using var device = new FakeDevice(20202021, controller.LocalPort);
            controller.Start();

            var error = await Assert.ThrowsAsync<MatterPaseException>(() =>
                MatterPaseClient.EstablishAsync(controller, new IPEndPoint(IPAddress.Loopback, device.Transport.LocalPort), 12345678));
            Assert.Equal("Invalid device confirmation (incorrect setup code?).", error.Message);
        }
    }
}
