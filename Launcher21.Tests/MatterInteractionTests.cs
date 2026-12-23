using System.Net;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterInteractionTests
    {
        private sealed class FakeNode : IDisposable
        {
            public readonly MatterUdpTransport Transport = new();
            private readonly MatterChannel _channel;
            public ushort? WrittenValue;

            public FakeNode(int controllerPort)
            {
                _channel = new MatterChannel(Transport, new IPEndPoint(IPAddress.Loopback, controllerPort));
                _channel.UnsolicitedMessage += (ex, msg) => _ = HandleAsync(ex, msg);
                Transport.Start();
            }

            private async Task HandleAsync(MatterExchange ex, MatterReceivedMessage message)
            {
                var root = TlvNode.Parse(message.Payload);
                switch (message.Protocol.Opcode)
                {
                    case InteractionModelOpcode.InvokeRequest:
                    {
                        var cmd = root.Get(2).Children[0];
                        uint command = (uint)cmd.Get(0).Get(2).UnsignedValue;
                        byte[] response;
                        if (command == 0x99)
                        {
                            response = new TlvWriter().StartStructure(TlvTag.Anonymous).StartArray(1).StartStructure(TlvTag.Anonymous)
                                .StartStructure(1).StartList(0).PutUnsigned(0, 1).PutUnsigned(1, 6).PutUnsigned(2, command).EndContainer()
                                .StartStructure(1).PutUnsigned(0, 0x81).EndContainer().EndContainer()
                                .EndContainer().EndContainer().EndContainer().ToArray();
                        }
                        else
                        {
                            response = new TlvWriter().StartStructure(TlvTag.Anonymous).StartArray(1).StartStructure(TlvTag.Anonymous)
                                .StartStructure(0).StartList(0).PutUnsigned(0, 1).PutUnsigned(1, 6).PutUnsigned(2, command + 1).EndContainer()
                                .StartStructure(1).PutUnsigned(0, 7).EndContainer().EndContainer()
                                .EndContainer().EndContainer().EndContainer().ToArray();
                        }
                        await ex.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.InvokeResponse, response);
                        break;
                    }
                    case InteractionModelOpcode.ReadRequest:
                    {
                        var response = new TlvWriter().StartStructure(TlvTag.Anonymous).StartArray(1).StartStructure(TlvTag.Anonymous)
                            .StartStructure(1).PutUnsigned(0, 1)
                            .StartList(1).PutUnsigned(2, 1).PutUnsigned(3, 6).PutUnsigned(4, 0).EndContainer()
                            .PutBool(2, true).EndContainer().EndContainer().EndContainer().EndContainer().ToArray();
                        await ex.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.ReportData, response);
                        break;
                    }
                    case InteractionModelOpcode.WriteRequest:
                    {
                        var item = root.Get(2).Children[0];
                        WrittenValue = (ushort)item.Get(2).UnsignedValue;
                        var response = new TlvWriter().StartStructure(TlvTag.Anonymous).StartArray(0).StartStructure(TlvTag.Anonymous)
                            .StartStructure(0).EndContainer().StartStructure(1).PutUnsigned(0, 0).EndContainer()
                            .EndContainer().EndContainer().EndContainer().ToArray();
                        await ex.SendAsync(MatterProtocolId.InteractionModel, InteractionModelOpcode.WriteResponse, response);
                        break;
                    }
                }
            }

            public void Dispose()
            {
                _channel.Dispose();
                Transport.Dispose();
            }
        }

        private static (MatterUdpTransport controller, FakeNode node, MatterChannel channel) Setup()
        {
            var controller = new MatterUdpTransport();
            var node = new FakeNode(controller.LocalPort);
            controller.Start();
            var channel = new MatterChannel(controller, new IPEndPoint(IPAddress.Loopback, node.Transport.LocalPort));
            return (controller, node, channel);
        }

        [Fact]
        public async Task Invoke_ReturnsCommandResponse()
        {
            var (controller, node, channel) = Setup();
            using (controller) using (node) using (channel)
            {
                var result = await new MatterInteractionClient(channel).InvokeCheckedAsync(1, 6, 0x10);
                Assert.Equal(0x11u, result.CommandId);
                Assert.Equal(7UL, result.Fields!.Get(0).UnsignedValue);
            }
        }

        [Fact]
        public async Task Invoke_StatusError_Throws()
        {
            var (controller, node, channel) = Setup();
            using (controller) using (node) using (channel)
            {
                var ex = await Assert.ThrowsAsync<MatterInteractionException>(() =>
                    new MatterInteractionClient(channel).InvokeCheckedAsync(1, 6, 0x99));
                Assert.Equal(0x81, ex.Status);
                Assert.Equal("Command 0x99 rejected (status 0x81).", ex.Message);
            }
        }

        [Fact]
        public async Task Read_ReturnsAttributeValue()
        {
            var (controller, node, channel) = Setup();
            using (controller) using (node) using (channel)
            {
                var data = await new MatterInteractionClient(channel).ReadAttributeAsync(1, 6, 0);
                Assert.True(data.BoolValue);
            }
        }

        [Fact]
        public async Task Write_SendsValue()
        {
            var (controller, node, channel) = Setup();
            using (controller) using (node) using (channel)
            {
                await new MatterInteractionClient(channel).WriteAttributeAsync(1, 8, 0x10, w => w.PutUnsigned(2, 300));
                Assert.Equal((ushort?)300, node.WrittenValue);
            }
        }
    }
}
