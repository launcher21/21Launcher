using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests
{
    public class MatterClustersTests
    {
        [Theory]
        [InlineData(0, 0)]
        [InlineData(100, 254)]
        [InlineData(50, 127)]
        [InlineData(200, 254)]
        public void PercentToLevel_MapsAndClamps(byte percent, byte expected) =>
            Assert.Equal(expected, MatterEndpoint.PercentToLevel(percent));

        [Theory]
        [InlineData(0, 0)]
        [InlineData(254, 100)]
        [InlineData(127, 50)]
        [InlineData(255, 100)]
        public void LevelToPercent_MapsAndClamps(byte level, byte expected) =>
            Assert.Equal(expected, MatterEndpoint.LevelToPercent(level));

        [Fact]
        public void Classify_Switch_Light_Cover_Sensor()
        {
            Assert.Equal(MatterDeviceKind.Switch, MatterEndpoint.ClassifyServerList(new uint[] { 0x1D, 0x06 }));
            Assert.Equal(MatterDeviceKind.Light, MatterEndpoint.ClassifyServerList(new uint[] { 0x06, 0x08 }));
            Assert.Equal(MatterDeviceKind.Light, MatterEndpoint.ClassifyServerList(new uint[] { 0x06, 0x300 }));
            Assert.Equal(MatterDeviceKind.Cover, MatterEndpoint.ClassifyServerList(new uint[] { 0x102 }));
            Assert.Equal(MatterDeviceKind.Sensor, MatterEndpoint.ClassifyServerList(new uint[] { 0x402 }));
            Assert.Equal(MatterDeviceKind.Unknown, MatterEndpoint.ClassifyServerList(new uint[] { 0x1D }));
        }
    }
}
