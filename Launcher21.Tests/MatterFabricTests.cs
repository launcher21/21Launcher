using System.Security.Cryptography;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterFabricTests
    {
        [Fact]
        public void RootCertificate_IsSelfSigned_AndDecodes()
        {
            using var fabric = MatterFabric.Create(0x1234);
            var rcac = MatterCertificate.Decode(fabric.RootCertificate);

            Assert.True(rcac.IsCa);
            Assert.Equal(0x1234UL, rcac.FabricId);
            Assert.True(rcac.Verify(fabric.RootPublicKey));
            Assert.Equal(fabric.RootCertificate, rcac.Encode());
        }

        [Fact]
        public void IssuedNoc_IsVerifiable_AndTamperingBreaksSignature()
        {
            using var fabric = MatterFabric.Create(0x1234);
            using var nodeKey = MatterKeys.CreateKey();
            var nocBytes = fabric.IssueNoc(0xABCD, MatterKeys.ExportPublicKey(nodeKey));

            var noc = MatterCertificate.Decode(nocBytes);
            Assert.Equal(0xABCDUL, noc.NodeId);
            Assert.Equal(0x1234UL, noc.FabricId);
            Assert.False(noc.IsCa);
            Assert.True(noc.Verify(fabric.RootPublicKey));

            noc.Subject[17] = 0xABCE;
            Assert.False(noc.Verify(fabric.RootPublicKey));
        }

        [Fact]
        public void ControllerNoc_IsValid()
        {
            using var fabric = MatterFabric.Create(7, 0x55);
            var noc = MatterCertificate.Decode(fabric.ControllerNoc);
            Assert.Equal(0x55UL, noc.NodeId);
            Assert.True(noc.Verify(fabric.RootPublicKey));
        }

        [Fact]
        public void ExportImport_PreservesFabric()
        {
            using var fabric = MatterFabric.Create(99);
            using var restored = MatterFabric.Import(fabric.Export());

            Assert.Equal(fabric.FabricId, restored.FabricId);
            Assert.Equal(fabric.RootPublicKey, restored.RootPublicKey);
            Assert.Equal(fabric.CompressedFabricId, restored.CompressedFabricId);
            Assert.Equal(fabric.OperationalIpk, restored.OperationalIpk);

            using var nodeKey = MatterKeys.CreateKey();
            var noc = MatterCertificate.Decode(restored.IssueNoc(5, MatterKeys.ExportPublicKey(nodeKey)));
            Assert.True(noc.Verify(fabric.RootPublicKey));
        }

        [Fact]
        public void CompressedFabricId_IsDeterministic_AndDependsOnFabricId()
        {
            using var fabric = MatterFabric.Create(1);
            Assert.Equal(MatterFabric.ComputeCompressedFabricId(fabric.RootPublicKey, 1), fabric.CompressedFabricId);
            Assert.NotEqual(fabric.CompressedFabricId, MatterFabric.ComputeCompressedFabricId(fabric.RootPublicKey, 2));
            Assert.Equal(16, fabric.OperationalIpk.Length);
        }
    }
}
