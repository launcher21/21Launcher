using System.Globalization;
using System.Text.Json;
using Launcher21.Models.Devices;

namespace Launcher21.Tests
{
    public class ConsumptionDataTests
    {
        private static readonly DateTime Today = new(2025, 3, 15);
        private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

        private static EnergySourceConfig Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return EnergySourceConfig.Parse(doc.RootElement);
        }

        private static long Ms(DateTime day, int hour = 0) =>
            new DateTimeOffset(day.Date.AddHours(hour), TimeSpan.Zero).ToUnixTimeMilliseconds();

        private static Dictionary<string, IReadOnlyDictionary<long, double>> Stats(params (string Id, long Start, double Change)[] rows) =>
            rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => (IReadOnlyDictionary<long, double>)g.ToDictionary(r => r.Start, r => r.Change));

        private static ConsumptionData Build(EnergySourceConfig config, Dictionary<string, IReadOnlyDictionary<long, double>> stats,
            Dictionary<string, string>? units = null, Dictionary<string, string>? autoCosts = null) =>
            ConsumptionData.Build(config, units ?? [], stats, autoCosts, "EUR", Today.AddHours(14), TimeZoneInfo.Utc);

        private static ConsumptionSeries Single(ConsumptionData data, ConsumptionMedium medium) =>
            Assert.Single(data.Series, s => s.Medium == medium);

        [Fact]
        public void Parse_ReadsGasWaterHeatAndCostStatistics()
        {
            var config = Parse("""
                {"energy_sources":[
                  {"type":"grid","stat_energy_from":"sensor.in","stat_cost":"sensor.in_cost","stat_energy_to":"sensor.out","stat_compensation":"sensor.out_comp"},
                  {"type":"gas","stat_energy_from":"sensor.gas","stat_cost":"sensor.gas_cost"},
                  {"type":"water","stat_energy_from":"sensor.water","stat_cost":null},
                  {"type":"heat","stat_energy_from":"sensor.heat"}
                ]}
                """);

            Assert.Equal(["sensor.gas"], config.Gas);
            Assert.Equal(["sensor.water"], config.Water);
            Assert.Equal(["sensor.heat"], config.Heat);
            Assert.Equal("sensor.in_cost", config.CostStats["sensor.in"]);
            Assert.Equal("sensor.gas_cost", config.CostStats["sensor.gas"]);
            Assert.False(config.CostStats.ContainsKey("sensor.water"));
            Assert.Equal("sensor.out_comp", config.CompensationStats["sensor.out"]);
            Assert.True(config.HasConsumption);
            Assert.DoesNotContain("sensor.gas", config.AllStatisticIds);
        }

        [Fact]
        public void Parse_LegacyGridFormat_ReadsCostStatistics()
        {
            var config = Parse("""
                {"energy_sources":[{"type":"grid",
                  "flow_from":[{"stat_energy_from":"sensor.t1","stat_cost":"sensor.t1_cost"},{"stat_energy_from":"sensor.t2"}],
                  "flow_to":[{"stat_energy_to":"sensor.out","stat_compensation":"sensor.out_comp"}]}]}
                """);

            Assert.Equal(["sensor.t1", "sensor.t2"], config.GridFrom);
            Assert.Equal("sensor.t1_cost", config.CostStats["sensor.t1"]);
            Assert.False(config.CostStats.ContainsKey("sensor.t2"));
            Assert.Equal("sensor.out_comp", config.CompensationStats["sensor.out"]);
        }

        [Fact]
        public void Parse_WaterOnly_HasConsumptionButNoElectricity()
        {
            var config = Parse("""{"energy_sources":[{"type":"water","stat_energy_from":"sensor.water"}]}""");

            Assert.False(config.HasElectricity);
            Assert.True(config.HasConsumption);
        }

        [Fact]
        public void Build_BucketsDailyRowsAndSumsTodaysHours()
        {
            var config = Parse("""{"energy_sources":[{"type":"gas","stat_energy_from":"sensor.gas"}]}""");
            var stats = Stats(
                ("sensor.gas", Ms(Today.AddDays(-30)), 1.5),
                ("sensor.gas", Ms(Today.AddDays(-1)), 2.25),
                ("sensor.gas", Ms(Today.AddDays(-31)), 99),
                ("sensor.gas", Ms(Today, 0), 0.5),
                ("sensor.gas", Ms(Today, 1), 0.25));

            var data = Build(config, stats, new() { ["sensor.gas"] = "m³" });
            var gas = Single(data, ConsumptionMedium.Gas);

            Assert.Equal(ConsumptionData.DayCount, gas.Days.Count);
            Assert.Equal(1.5, gas.Days[0]);
            Assert.Equal(2.25, gas.Yesterday);
            Assert.Equal(0.75, gas.Today);
            Assert.Null(gas.Days[15]);
            Assert.Equal("m³", gas.Unit);
            Assert.Equal(Today, data.Today);
            Assert.Equal(Today.AddDays(-30), data.DateOf(0));
            Assert.Equal(3.75, gas.PastSum(ConsumptionData.PastDays));
            Assert.Equal(2.25, gas.PastSum(7));
            Assert.Equal(ConsumptionData.HourCount, gas.Hours.Count);
            Assert.Equal(0.5, gas.Hours[0]);
            Assert.Equal(0.25, gas.Hours[1]);
            Assert.Null(gas.Hours[2]);
        }

        [Fact]
        public void Build_ElectricityHoursAreHomeConsumptionPerHour()
        {
            var config = Parse("""
                {"energy_sources":[
                  {"type":"grid","stat_energy_from":"sensor.in","stat_energy_to":"sensor.out"},
                  {"type":"solar","stat_energy_from":"sensor.pv"}]}
                """);
            var stats = Stats(
                ("sensor.in", Ms(Today, 7), 0.4),
                ("sensor.in", Ms(Today, 12), 0.1),
                ("sensor.pv", Ms(Today, 12), 2),
                ("sensor.out", Ms(Today, 12), 1.5),
                ("sensor.in", Ms(Today.AddDays(-1), 12), 9));

            var electricity = Single(Build(config, stats), ConsumptionMedium.Electricity);

            Assert.Equal(0.4, electricity.Hours[7]!.Value, 9);
            Assert.Equal(0.6, electricity.Hours[12]!.Value, 9);
            Assert.Equal(1.0, electricity.Today!.Value, 9);
        }

        [Fact]
        public void Build_ElectricityIsHomeConsumption()
        {
            var config = Parse("""
                {"energy_sources":[
                  {"type":"grid","stat_energy_from":"sensor.in","stat_energy_to":"sensor.out"},
                  {"type":"solar","stat_energy_from":"sensor.pv"}]}
                """);
            var day = Today.AddDays(-2);
            var stats = Stats(("sensor.in", Ms(day), 1), ("sensor.pv", Ms(day), 5), ("sensor.out", Ms(day), 2));

            var electricity = Single(Build(config, stats), ConsumptionMedium.Electricity);

            Assert.Equal("kWh", electricity.Unit);
            Assert.Equal(4, electricity.Days[ConsumptionData.PastDays - 2]!.Value, 9);
            Assert.Null(electricity.Today);
            Assert.False(electricity.HasCosts);
            Assert.False(electricity.HasCompensation);
        }

        [Fact]
        public void Build_MetersWithOtherUnitsAreIgnored()
        {
            var config = Parse("""
                {"energy_sources":[
                  {"type":"water","stat_energy_from":"sensor.w1"},
                  {"type":"water","stat_energy_from":"sensor.w2"},
                  {"type":"water","stat_energy_from":"sensor.w3"}]}
                """);
            var stats = Stats(("sensor.w1", Ms(Today), 0.1), ("sensor.w2", Ms(Today), 0.2), ("sensor.w3", Ms(Today), 300));

            var water = Single(Build(config, stats, new() { ["sensor.w1"] = "m³", ["sensor.w2"] = "m³", ["sensor.w3"] = "L" }),
                ConsumptionMedium.Water);

            Assert.Equal("m³", water.Unit);
            Assert.Equal(0.3, water.Today!.Value, 9);
        }

        [Fact]
        public void Build_UsesConfiguredAndAutomaticCostStatistics()
        {
            var config = Parse("""
                {"energy_sources":[
                  {"type":"grid","stat_energy_from":"sensor.in","stat_cost":"sensor.in_cost","stat_energy_to":"sensor.out"},
                  {"type":"gas","stat_energy_from":"sensor.gas"}]}
                """);
            var day = Today.AddDays(-1);
            var stats = Stats(
                ("sensor.in", Ms(day), 10), ("sensor.in_cost", Ms(day), 3.2), ("sensor.in_cost", Ms(Today.AddDays(-3)), 1),
                ("sensor.out", Ms(day), 1), ("sensor.out_comp", Ms(day), 0.08),
                ("sensor.gas", Ms(day), 4), ("sensor.gas_cost", Ms(day), 0.6));
            var autoCosts = new Dictionary<string, string> { ["sensor.out"] = "sensor.out_comp", ["sensor.gas"] = "sensor.gas_cost" };

            var data = Build(config, stats, new() { ["sensor.gas"] = "m³" }, autoCosts);
            var electricity = Single(data, ConsumptionMedium.Electricity);
            var gas = Single(data, ConsumptionMedium.Gas);

            Assert.Equal(3.2, electricity.Costs![ConsumptionData.PastDays - 1]);
            Assert.Equal(4.2, electricity.PastCost(7)!.Value, 9);
            Assert.Equal(3.2, electricity.PastCost(1)!.Value, 9);
            Assert.Equal(0.08, electricity.PastCompensation(ConsumptionData.PastDays)!.Value, 9);
            Assert.Equal(0.6, gas.PastCost(ConsumptionData.PastDays)!.Value, 9);
            Assert.Null(gas.Compensation);
        }

        [Fact]
        public void PastStatistics_IgnoreTodayAndMissingDays()
        {
            var days = new double?[ConsumptionData.DayCount];
            days[10] = 2;
            days[25] = 6;
            days[29] = 1;
            days[30] = 50;
            var series = new ConsumptionSeries(ConsumptionMedium.Water, "m³", days, null, null);

            Assert.Equal(9, series.PastSum(ConsumptionData.PastDays));
            Assert.Equal(3, series.PastAverage(ConsumptionData.PastDays));
            Assert.Equal((25, 6.0), series.PastMax(ConsumptionData.PastDays));
            Assert.Equal(7, series.PastSum(7));
            Assert.Null(series.PastCost(7));
            Assert.Null(new ConsumptionSeries(ConsumptionMedium.Gas, "m³", new double?[ConsumptionData.DayCount], null, null).PastSum(30));
        }

        [Theory]
        [InlineData(1.234, "m³", "1,23 m³")]
        [InlineData(12.34, "m³", "12,3 m³")]
        [InlineData(1234.4, "L", "1.234 L")]
        [InlineData(5, "", "5")]
        [InlineData(1.234, "kWh", "1,23 kWh")]
        [InlineData(0.25, "kWh", "250 Wh")]
        public void FormatValue_UsesHomeAssistantStyle(double value, string unit, string expected) =>
            Assert.Equal(expected, ConsumptionData.FormatValue(value, unit, German));

        [Theory]
        [InlineData(3.5, "EUR", "3,50 €")]
        [InlineData(1234.567, "CHF", "1.234,57 CHF")]
        [InlineData(0.1, null, "0,10")]
        public void FormatCost_UsesCurrencySymbol(double value, string? currency, string expected) =>
            Assert.Equal(expected, ConsumptionData.FormatCost(value, currency, German));

        [Fact]
        public void ContentEquals_ComparesValuesAndCosts()
        {
            var config = Parse("""{"energy_sources":[{"type":"gas","stat_energy_from":"sensor.gas","stat_cost":"sensor.gas_cost"}]}""");
            var units = new Dictionary<string, string> { ["sensor.gas"] = "m³" };

            var a = Build(config, Stats(("sensor.gas", Ms(Today), 1), ("sensor.gas_cost", Ms(Today), 0.2)), units);
            var b = Build(config, Stats(("sensor.gas", Ms(Today), 1), ("sensor.gas_cost", Ms(Today), 0.2)), units);
            var c = Build(config, Stats(("sensor.gas", Ms(Today), 1), ("sensor.gas_cost", Ms(Today), 0.3)), units);

            var d = Build(config, Stats(
                ("sensor.gas", Ms(Today, 2), 1), ("sensor.gas_cost", Ms(Today), 0.2)), units);

            Assert.True(a.ContentEquals(b));
            Assert.False(a.ContentEquals(c));
            Assert.False(a.ContentEquals(d));
            Assert.False(a.ContentEquals(null));
        }
    }
}
