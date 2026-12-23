using System.Net;
using System.Security.Cryptography;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterCaseClientTests
    {
        internal sealed class FakeDevice : IDisposable
        {
            public readonly MatterUdpTransport Transport = new();
            private readonly MatterChannel _channel;
            private readonly MatterFabric _fabric;
            private readonly ulong _nodeId;
            private readonly ECDsa _nodeKey = MatterKeys.CreateKey();
            private readonly byte[] _noc;
            public MatterSessionKeys? Keys;
            public int Handshakes;
            public readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public FakeDevice(MatterFabric fabric, ulong nodeId, int controllerPort, MatterFabric? certFabric = null)
            {
                _fabric = fabric;
                _nodeId = nodeId;
                _noc = (certFabric ?? fabric).IssueNoc(nodeId, MatterKeys.ExportPublicKey(_nodeKey));
                _channel = new MatterChannel(Transport, new IPEndPoint(IPAddress.Loopback, controllerPort));
                _channel.UnsolicitedMessage += (ex, msg) => _ = RunAsync(ex, msg);
                Transport.Start();
            }

            private async Task RunAsync(MatterExchange ex, MatterReceivedMessage sigma1Message)
            {
                try
                {
                    Interlocked.Increment(ref Handshakes);
                    await ex.ReceiveAsync(TimeSpan.FromSeconds(5));
                    var sigma1 = sigma1Message.Payload;
                    var tree = TlvNode.Parse(sigma1);
                    var initiatorEphemeral = tree.Get(4).BytesValue;

                    var ipk = _fabric.OperationalIpk;
                    var expected = MatterCase.DestinationId(ipk, tree.Get(1).BytesValue, _fabric.RootPublicKey, _fabric.FabricId, _nodeId);
                    if (!CryptographicOperations.FixedTimeEquals(expected, tree.Get(3).BytesValue))
                        throw new InvalidOperationException("DestinationId falsch");

                    using var eph = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
                    var ephPub = MatterCase.EphemeralPublicKey(eph);
                    var secret = MatterCase.SharedSecret(eph, initiatorEphemeral);
                    var random = RandomNumberGenerator.GetBytes(32);

                    var s2k = MatterCase.Derive(secret, MatterCase.Concat(ipk, random, ephPub, MatterCase.Hash(sigma1)), "Sigma2", 16);
                    var signature = MatterCase.Sign(_nodeKey, MatterCase.Tbs(_noc, ephPub, initiatorEphemeral));
                    var inner = new TlvWriter().StartStructure(TlvTag.Anonymous).PutBytes(1, _noc).PutBytes(3, signature).EndContainer().ToArray();
                    var sigma2 = new TlvWriter().StartStructure(TlvTag.Anonymous)
                        .PutBytes(1, random).PutUnsigned(2, 0x7777).PutBytes(3, ephPub)
                        .PutBytes(4, MatterCase.CcmEncrypt(s2k, "NCASE_Sigma2N", inner)).EndContainer().ToArray();
                    await ex.SendAsync(MatterProtocolId.SecureChannel, SecureChannelOpcode.Sigma2, sigma2);

                    var sigma3Message = await ex.ReceiveAsync(TimeSpan.FromSeconds(5));
                    var s3k = MatterCase.Derive(secret, MatterCase.Concat(ipk, MatterCase.Hash(sigma1, sigma2)), "Sigma3", 16);
                    var plain3 = TlvNode.Parse(MatterCase.CcmDecrypt(s3k, "NCASE_Sigma3N", TlvNode.Parse(sigma3Message.Payload).Get(1).BytesValue));
                    var controllerNoc = plain3.Get(1).BytesValue;
                    var cert = MatterCertificate.Decode(controllerNoc);
                    if (!cert.Verify(_fabric.RootPublicKey))
                        throw new InvalidOperationException("Controller-NOC ungültig");
                    if (!MatterCase.VerifySignature(cert.PublicKey, MatterCase.Tbs(controllerNoc, initiatorEphemeral, ephPub), plain3.Get(3).BytesValue))
                        throw new InvalidOperationException("Controller-Signatur ungültig");

                    Keys = MatterCase.SessionKeys(secret, ipk, MatterCase.Hash(sigma1, sigma2, sigma3Message.Payload));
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
                _nodeKey.Dispose();
            }
        }

        [Fact]
        public async Task Case_WithSameFabric_Succeeds_AndSecureMessagesWork()
        {
            using var fabric = MatterFabric.Create(0x10);
            using var controller = new MatterUdpTransport();
            using var device = new FakeDevice(fabric, 0x2A, controller.LocalPort);
            controller.Start();

            var establish = MatterCaseClient.EstablishAsync(controller, new IPEndPoint(IPAddress.Loopback, device.Transport.LocalPort), fabric, 0x2A);
            var first = await Task.WhenAny(establish, device.Done.Task);
            if (first == device.Done.Task)
                await device.Done.Task;
            using var session = await establish;
            await device.Done.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(0x7777, session.PeerSessionId);
            Assert.Equal(device.Keys!.I2RKey, session.Keys.I2RKey);
            Assert.Equal(device.Keys.R2IKey, session.Keys.R2IKey);
        }

        [Fact]
        public async Task Case_WithForeignFabricCertificate_IsRejected()
        {
            using var fabric = MatterFabric.Create(0x10);
            using var foreign = MatterFabric.Create(0x10);
            using var controller = new MatterUdpTransport();
            using var device = new FakeDevice(fabric, 0x2A, controller.LocalPort, foreign);
            controller.Start();

            var error = await Assert.ThrowsAsync<MatterPaseException>(() =>
                MatterCaseClient.EstablishAsync(controller, new IPEndPoint(IPAddress.Loopback, device.Transport.LocalPort), fabric, 0x2A));
            Assert.Equal("Device certificate does not match the fabric.", error.Message);
        }
    }
}
