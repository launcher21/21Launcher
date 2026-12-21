using System.Net;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterControllerTests
    {
        [Fact]
        public void AllocateNodeId_IsInValidRange()
        {
            for (int i = 0; i < 200; i++)
            {
                var id = MatterController.AllocateNodeId();
                Assert.InRange(id, 1UL, 0xFFFFFFEFFFFFFFFFUL);
            }
        }

        [Fact]
        public async Task GetEndpoint_ReusesSession_ForSameNodeAndAddress()
        {
            using var fabric = MatterFabric.Create(0x10);
            using var transport = new MatterUdpTransport();
            using var device = new MatterCaseClientTests.FakeDevice(fabric, 0x2A, transport.LocalPort);
            using var controller = new MatterController(fabric, transport);
            var address = new IPEndPoint(IPAddress.Loopback, device.Transport.LocalPort);

            await controller.GetEndpointAsync(0x2A, address, 1);
            await device.Done.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var endpoint = await controller.GetEndpointAsync(0x2A, address, 2);

            Assert.Equal(2, endpoint.EndpointId);
            Assert.Equal(1, device.Handshakes);
        }

        [Fact]
        public async Task Invalidate_ForcesNewHandshake()
        {
            using var fabric = MatterFabric.Create(0x10);
            using var transport = new MatterUdpTransport();
            using var device = new MatterCaseClientTests.FakeDevice(fabric, 0x2A, transport.LocalPort);
            using var controller = new MatterController(fabric, transport);
            var address = new IPEndPoint(IPAddress.Loopback, device.Transport.LocalPort);

            await controller.GetEndpointAsync(0x2A, address, 1);
            await controller.InvalidateAsync(0x2A);
            await controller.GetEndpointAsync(0x2A, address, 1);

            Assert.Equal(2, device.Handshakes);
        }
    }
}
