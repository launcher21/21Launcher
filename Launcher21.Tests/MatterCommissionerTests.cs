using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterCommissionerTests
    {
        private sealed class FakeCommissionee : IDisposable
        {
            public readonly MatterUdpTransport Transport = new();
            private readonly MatterChannel _channel;
            private readonly ECDsa _nodeKey = MatterKeys.CreateKey();
            public readonly List<(uint Cluster, uint Command)> Calls = new();
            public byte[]? ReceivedRoot;
            public byte[]? ReceivedNoc;
            public byte[]? ReceivedIpk;
            public ulong ReceivedAdminSubject;
            public bool BreakNonce;
            public byte AddNocStatus;

            public FakeCommissionee(int controllerPort)
            {
                _channel = new MatterChannel(Transport, new IPEndPoint(IPAddress.Loopback, controllerPort));
                _channel.UnsolicitedMessage += (ex, msg) => _ = HandleAsync(ex, msg);
                Transport.Start();
            }

            public byte[] NodePublicKey => MatterKeys.ExportPublicKey(_nodeKey);

            private static byte[] DataResponse(uint cluster, uint command, Action<TlvWriter> fields)
            {
                var w = new TlvWriter().StartStructure(TlvTag.Anonymous).StartArray(1).StartStructure(TlvTag.Anonymous)
                    .StartStructure(0).StartList(0).PutUnsigned(0, 0).PutUnsigned(1, cluster).PutUnsigned(2, command).EndContainer()
                    .StartStructure(1);
                fields(w);
                return w.EndContainer().EndContainer().EndContainer().EndContainer().EndContainer().ToArray();
            }

            private static byte[] StatusResponse(uint cluster, uint command) =>
                new TlvWriter().StartStructure(TlvTag.Anonymous).StartArray(1).StartStructure(TlvTag.Anonymous)
                    .StartStructure(1).StartList(0).PutUnsigned(0, 0).PutUnsigned(1, cluster).PutUnsigned(2, command).EndContainer()
                    .StartStructure(1).PutUnsigned(0, 0).EndContainer().EndContainer()
                    .EndContainer().EndContainer().EndContainer().ToArray();

            private async Task HandleAsync(MatterExchange ex, MatterReceivedMessage message)
            {
                if (message.Protocol.Opcode != InteractionModelOpcode.InvokeRequest)
                    return;

                var cmd = TlvNode.Parse(message.Payload).Get(2).Children[0];
                uint cluster = (uint)cmd.Get(0).Get(1).UnsignedValue;
                uint command = (uint)cmd.Get(0).Get(2).UnsignedValue;
                var fields = cmd.Find(1);
                Calls.Add((cluster, command));

                byte[] response;
                if (cluster == 0x30 && command == 0)
                {
                    response = DataResponse(cluster, 1, w => w.PutUnsigned(0, 0).PutString(1, ""));
                }
                else if (cluster == 0x3E && command == 4)
                {
                    var nonce = fields!.Get(0).BytesValue;
                    if (BreakNonce) nonce = new byte[32];
                    var csr = new CertificateRequest("CN=node", _nodeKey, HashAlgorithmName.SHA256).CreateSigningRequest();
                    var elements = new TlvWriter().StartStructure(TlvTag.Anonymous).PutBytes(1, csr).PutBytes(2, nonce).EndContainer().ToArray();
                    response = DataResponse(cluster, 5, w => w.PutBytes(0, elements).PutBytes(1, new byte[64]));
                }
                else if (cluster == 0x3E && command == 0x0B)
                {
                    ReceivedRoot = fields!.Get(0).BytesValue;
                    response = StatusResponse(cluster, command);
                }
                else if (cluster == 0x3E && command == 6)
                {
                    ReceivedNoc = fields!.Get(0).BytesValue;
                    ReceivedIpk = fields.Get(2).BytesValue;
                    ReceivedAdminSubject = fields.Get(3).UnsignedValue;
                    byte status = AddNocStatus;
                    response = DataResponse(cluster, 8, w => w.PutUnsigned(0, status).PutUnsigned(1, 3));
                }
                else
                {
                    return;
                }
                await ex.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.InvokeResponse, response);
            }

            public void Dispose()
            {
                _channel.Dispose();
                Transport.Dispose();
                _nodeKey.Dispose();
            }
        }

        private static (MatterUdpTransport controller, FakeCommissionee node, MatterInteractionClient client, MatterChannel channel) Setup()
        {
            var controller = new MatterUdpTransport();
            var node = new FakeCommissionee(controller.LocalPort);
            controller.Start();
            var channel = new MatterChannel(controller, new IPEndPoint(IPAddress.Loopback, node.Transport.LocalPort));
            return (controller, node, new MatterInteractionClient(channel), channel);
        }

        [Fact]
        public async Task Provision_RunsAllSteps_AndIssuesNocForDeviceKey()
        {
            using var fabric = MatterFabric.Create(0x10);
            var (controller, node, client, channel) = Setup();
            using (controller) using (node) using (channel)
            {
                byte index = await MatterCommissioner.ProvisionAsync(client, fabric, 0x2A);

                Assert.Equal(3, index);
                Assert.Equal(new (uint, uint)[] { (0x30, 0), (0x3E, 4), (0x3E, 0x0B), (0x3E, 6) }, node.Calls);
                Assert.Equal(fabric.RootCertificate, node.ReceivedRoot);
                Assert.Equal(fabric.IpkEpochKey, node.ReceivedIpk);
                Assert.Equal(MatterFabric.AdminSubject, node.ReceivedAdminSubject);

                var noc = MatterCertificate.Decode(node.ReceivedNoc!);
                Assert.Equal(0x2AUL, noc.NodeId);
                Assert.Equal(node.NodePublicKey, noc.PublicKey);
                Assert.True(noc.Verify(fabric.RootPublicKey));
            }
        }

        [Fact]
        public async Task Provision_WrongCsrNonce_IsRejected_BeforeNocIsIssued()
        {
            using var fabric = MatterFabric.Create(0x10);
            var (controller, node, client, channel) = Setup();
            using (controller) using (node) using (channel)
            {
                node.BreakNonce = true;
                var error = await Assert.ThrowsAsync<MatterCommissioningException>(() => MatterCommissioner.ProvisionAsync(client, fabric, 0x2A));
                Assert.Equal("CSR nonce does not match.", error.Message);
                Assert.Null(node.ReceivedNoc);
            }
        }

        [Fact]
        public async Task Provision_AddNocError_Throws()
        {
            using var fabric = MatterFabric.Create(0x10);
            var (controller, node, client, channel) = Setup();
            using (controller) using (node) using (channel)
            {
                node.AddNocStatus = 9;
                var error = await Assert.ThrowsAsync<MatterCommissioningException>(() => MatterCommissioner.ProvisionAsync(client, fabric, 0x2A));
                Assert.Equal("AddNOC rejected (status code 9).", error.Message);
            }
        }
    }
}
