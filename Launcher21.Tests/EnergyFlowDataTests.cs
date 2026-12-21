using System.Globalization;
using System.Text.Json;
using Launcher21.Models.Devices;

namespace Launcher21.Tests
{
    public class EnergyFlowDataTests
    {
        private static EnergySourceConfig Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return EnergySourceConfig.Parse(doc.RootElement);
        }

        [Fact]
        public void Parse_UnifiedGridFormat_ReadsImportAndExport()
        {
            var config = Parse("""
                {"energy_sources":[
                  {"type":"grid","stat_energy_from":"sensor.import_a","stat_energy_to":"sensor.export_a","cost_adjustment_day":0},
                  {"type":"grid","stat_energy_from":"sensor.import_b","stat_energy_to":null}
                ],"device_consumption":[]}
                """);

            Assert.Equal(["sensor.import_a", "sensor.import_b"], config.GridFrom);
            Assert.Equal(["sensor.export_a"], config.GridTo);
            Assert.True(config.HasGridReturn);
            Assert.False(config.HasSolar);
            Assert.False(config.HasBattery);
        }

        [Fact]
        public void Parse_LegacyGridSolarAndBatteryTotals()
        {
            var config = Parse("""
                {"energy_sources":[
                  {"type":"grid","flow_from":[{"stat_energy_from":"sensor.t1"},{"stat_energy_from":"sensor.t2"}],"flow_to":[{"stat_energy_to":"sensor.out"}],"cost_adjustment_day":0},
                  {"type":"solar","stat_energy_from":"sensor.pv"},
                  {"type":"battery","stat_energy_from":"sensor.bat_out","stat_energy_to":"sensor.bat_in"},
                  {"type":"gas","stat_energy_from":"sensor.gas"}
                ]}
                """);

            Assert.Equal(["sensor.t1", "sensor.t2"], config.GridFrom);
            Assert.Equal(["sensor.out"], config.GridTo);
            Assert.Equal(["sensor.pv"], config.Solar);
            Assert.Equal(["sensor.bat_out"], config.BatteryOut);
            Assert.Equal(["sensor.bat_in"], config.BatteryIn);
            Assert.Equal(["sensor.bat_out"], config.BatteryOutTotals);
            Assert.False(config.HasBatteryDirections);
            Assert.DoesNotContain("sensor.gas", config.AllStatisticIds);
        }

        [Fact]
        public void Parse_BatteryPerDirection_KeepsMeasuredFlows()
        {
            var config = Parse("""
                {"energy_sources":[{"type":"battery",
                  "stat_energy_from_grid":"sensor.in_grid","stat_energy_from_solar":"sensor.in_solar",
                  "stat_energy_to_home":"sensor.out_home","stat_energy_to_grid":"sensor.out_grid"}]}
                """);

            Assert.Equal(["sensor.out_home", "sensor.out_grid"], config.BatteryOut);
            Assert.Equal(["sensor.in_grid", "sensor.in_solar"], config.BatteryIn);
            Assert.True(config.HasBatteryDirections);
            Assert.Equal(["sensor.in_grid"], config.GridToBatteryStats);
            Assert.Equal(["sensor.out_grid"], config.BatteryToGridStats);
            Assert.Empty(config.BatteryInTotals);
            Assert.False(config.HasGrid);
        }

        [Fact]
        public void Parse_HomeMeter()
        {
            var config = Parse("""{"energy_sources":[{"type":"grid","stat_energy_from":"sensor.a"},{"type":"home","stat_energy_to":"sensor.home"}]}""");

            Assert.Equal(["sensor.home"], config.Home);
            Assert.Contains("sensor.home", config.AllStatisticIds);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("""{"energy_sources":[]}""")]
        [InlineData("""{"energy_sources":[{"type":"water","stat_energy_from":"sensor.water"}]}""")]
        public void Parse_WithoutElectricitySources_IsEmpty(string json) =>
            Assert.True(Parse(json).IsEmpty);

        private const long H1 = 1_700_000_000_000, H2 = H1 + 3_600_000;

        private static Dictionary<string, IReadOnlyDictionary<long, double>> Hourly(params (string Id, long Start, double Change)[] rows) =>
            rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => (IReadOnlyDictionary<long, double>)g.ToDictionary(r => r.Start, r => r.Change));

        [Fact]
        public void FromHourly_GridOnly_LowCarbonIsImportMinusFossil()
        {
            // Example of the HA card: 36.9 Wh from the grid, 25.3 Wh of it CO2-neutral
            var config = Parse("""{"energy_sources":[{"type":"grid","stat_energy_from":"sensor.a"}]}""");

            var d = EnergyFlowData.FromHourly(config, Hourly(("sensor.a", H1, 0.02), ("sensor.a", H2, 0.0169)), 0.0116);

            Assert.Equal(0.0369, d.Home, 9);
            Assert.Equal(0.0369, d.GridToHome, 9);
            Assert.Equal(0.0253, d.LowCarbon!.Value, 9);
            Assert.Equal(0.0253, d.GridToHomeLowCarbon, 9);
            Assert.Equal("Wh", d.Unit);
            Assert.False(d.HasSolar);
            Assert.False(d.HasBattery);
        }

        [Fact]
        public void FromHourly_SplitsEachHourBeforeSumming()
        {
            // Hour 1: grid charges the battery, hour 2: solar covers the home.
            // A split of the daily sums would wrongly show solar → battery and grid → home.
            var config = Parse("""
                {"energy_sources":[
                  {"type":"grid","stat_energy_from":"sensor.in","stat_energy_to":"sensor.out"},
                  {"type":"solar","stat_energy_from":"sensor.pv"},
                  {"type":"battery","stat_energy_from":"sensor.bat_out","stat_energy_to":"sensor.bat_in"}]}
                """);
            var hourly = Hourly(("sensor.in", H1, 2), ("sensor.bat_in", H1, 2), ("sensor.pv", H2, 2));

            var d = EnergyFlowData.FromHourly(config, hourly, null);

            Assert.Equal(2, d.GridToBattery, 9);
            Assert.Equal(0, d.SolarToBattery, 9);
            Assert.Equal(2, d.SolarToHome, 9);
            Assert.Equal(0, d.GridToHome, 9);
            Assert.Equal(2, d.Home, 9);
            Assert.Equal(2, d.BatteryIn!.Value, 9);
            Assert.Equal(0, d.GridExport!.Value, 9);
            Assert.Null(d.LowCarbon);
        }

        [Fact]
        public void FromHourly_HomeMeterReplacesComputedConsumption()
        {
            var config = Parse("""{"energy_sources":[{"type":"grid","stat_energy_from":"sensor.a"},{"type":"home","stat_energy_to":"sensor.home"}]}""");

            var d = EnergyFlowData.FromHourly(config, Hourly(("sensor.a", H1, 3), ("sensor.home", H1, 4), ("sensor.a", H2, 1)), null);

            Assert.Equal(5, d.Home, 9);
            Assert.Equal(4, d.GridToHome, 9);
        }

        [Fact]
        public void FromHourly_BatteryChargeReducesHighCarbonShareOfHome()
        {
            var config = Parse("""
                {"energy_sources":[{"type":"grid","stat_energy_from":"sensor.in"},
                  {"type":"battery","stat_energy_from":"sensor.bat_out","stat_energy_to":"sensor.bat_in"}]}
                """);

            var d = EnergyFlowData.FromHourly(config, Hourly(("sensor.in", H1, 4), ("sensor.bat_in", H1, 2)), 2);

            Assert.Equal(2, d.GridToBattery, 9);
            Assert.Equal(2, d.GridToHome, 9);
            Assert.Equal(2, d.LowCarbon!.Value, 9);
            Assert.Equal(1, d.GridToHomeLowCarbon, 9);
        }

        [Fact]
        public void FromHourly_MissingStatisticsCountAsZero()
        {
            var config = Parse("""{"energy_sources":[{"type":"solar","stat_energy_from":"sensor.pv"}]}""");

            var d = EnergyFlowData.FromHourly(config, new Dictionary<string, IReadOnlyDictionary<long, double>>(), 0.3);

            Assert.False(d.HasGrid);
            Assert.Equal(0.0, d.Solar!.Value);
            Assert.Null(d.GridExport);
            Assert.Null(d.LowCarbon);
            Assert.Equal(0, d.Home);
        }

        [Fact]
        public void Split_ChargesBatteryFromSolarBeforeExport()
        {
            var s = EnergyFlowData.Split(fromGrid: 0, toGrid: 5, solar: 10, toBattery: 3, fromBattery: 0);

            Assert.Equal(3, s.SolarToBattery, 9);
            Assert.Equal(5, s.SolarToGrid, 9);
            Assert.Equal(2, s.UsedSolar, 9);
            Assert.Equal(2, s.UsedTotal, 9);
            Assert.Equal(0, s.GridToBattery, 9);
        }

        [Fact]
        public void Split_ExportFromBatteryWhenSolarIsInsufficient()
        {
            var s = EnergyFlowData.Split(fromGrid: 4, toGrid: 2, solar: 1, toBattery: 3, fromBattery: 2);

            // Consumption 2: the grid import beyond it charges the battery first
            Assert.Equal(2, s.UsedTotal, 9);
            Assert.Equal(2, s.GridToBattery, 9);
            Assert.Equal(1, s.SolarToBattery, 9);
            Assert.Equal(0, s.SolarToGrid, 9);
            Assert.Equal(2, s.BatteryToGrid, 9);
            Assert.Equal(0, s.UsedBattery, 9);
            Assert.Equal(2, s.UsedGrid, 9);
        }

        [Fact]
        public void Split_MeasuredBatteryFlowsAreKept()
        {
            var s = EnergyFlowData.Split(fromGrid: 3, toGrid: 0, solar: 2, toBattery: null, fromBattery: null,
                new MeasuredBatteryFlows(GridToBattery: 1, SolarToBattery: 2, BatteryToHome: 0.5, BatteryToGrid: 0));

            Assert.Equal(1, s.GridToBattery, 9);
            Assert.Equal(2, s.SolarToBattery, 9);
            Assert.Equal(0.5, s.UsedBattery, 9);
            Assert.Equal(2, s.UsedGrid, 9);
            Assert.Equal(0, s.UsedSolar, 9);
            Assert.Equal(2.5, s.UsedTotal, 9);
        }

        [Fact]
        public void Split_IgnoresNegativeAndInvalidValues()
        {
            var s = EnergyFlowData.Split(-1, double.NaN, -5, null, null);

            Assert.Equal(0, s.UsedTotal);
            Assert.Equal(0, s.UsedGrid);
        }

        [Theory]
        [InlineData(0.0369, null, "36,9 Wh")]
        [InlineData(0.25, null, "250 Wh")]
        [InlineData(0, null, "0 Wh")]
        [InlineData(1.234, null, "1,23 kWh")]
        [InlineData(12.345, null, "12,3 kWh")]
        [InlineData(123.4, null, "123 kWh")]
        [InlineData(1500, null, "1,5 MWh")]
        [InlineData(0.0369, "kWh", "0,04 kWh")]
        [InlineData(1234, "kWh", "1.234 kWh")]
        public void Format_UsesHomeAssistantStyle(double kWh, string? unit, string expected) =>
            Assert.Equal(expected, EnergyFlowData.Format(kWh, unit, CultureInfo.GetCultureInfo("de-DE")));

        [Theory]
        [InlineData(0.5, "Wh")]
        [InlineData(1, "kWh")]
        [InlineData(999.9, "kWh")]
        [InlineData(1000, "MWh")]
        public void UnitFor_PicksUnitOfValue(double kWh, string expected) =>
            Assert.Equal(expected, EnergyFlowData.UnitFor(kWh));
    }
}
