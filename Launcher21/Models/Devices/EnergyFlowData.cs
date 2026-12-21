using System.Text.Json;

namespace Launcher21.Models.Devices
{
    /// <summary>
    /// Statistic ids of an energy dashboard configuration (Home Assistant "energy/get_prefs").
    /// Supports the unified grid format (stat_energy_from/to per grid) and the legacy flow_from/flow_to lists;
    /// batteries either as totals or per direction (as soon as one direction statistic is set, like HA).
    /// </summary>
    public sealed class EnergySourceConfig
    {
        public List<string> GridFrom { get; } = [];
        public List<string> GridTo { get; } = [];
        public List<string> Solar { get; } = [];
        /// <summary>Optional home consumption meter (source type "home").</summary>
        public List<string> Home { get; } = [];
        /// <summary>All statistics of energy leaving the batteries (totals and directions).</summary>
        public List<string> BatteryOut { get; } = [];
        /// <summary>All statistics of energy going into the batteries (totals and directions).</summary>
        public List<string> BatteryIn { get; } = [];
        public List<string> BatteryOutTotals { get; } = [];
        public List<string> BatteryInTotals { get; } = [];
        public List<string> GridToBatteryStats { get; } = [];
        public List<string> SolarToBatteryStats { get; } = [];
        public List<string> BatteryToHomeStats { get; } = [];
        public List<string> BatteryToGridStats { get; } = [];
        public List<string> Gas { get; } = [];
        public List<string> Water { get; } = [];
        /// <summary>District heating meters (source type "heat").</summary>
        public List<string> Heat { get; } = [];
        /// <summary>Configured cost statistic per consumption meter (grid import, gas, water, heat).</summary>
        public Dictionary<string, string> CostStats { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Configured compensation statistic per grid export meter.</summary>
        public Dictionary<string, string> CompensationStats { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool HasGrid => GridFrom.Count > 0 || GridTo.Count > 0;
        public bool HasGridReturn => GridTo.Count > 0;
        public bool HasSolar => Solar.Count > 0;
        public bool HasBattery => BatteryOut.Count > 0 || BatteryIn.Count > 0;
        /// <summary>At least one battery is configured with direction statistics (measured flows).</summary>
        public bool HasBatteryDirections { get; private set; }
        public bool IsEmpty => !HasGrid && !HasSolar && !HasBattery;
        /// <summary>Electricity consumption can be determined (grid/solar/battery balance or a home meter).</summary>
        public bool HasElectricity => !IsEmpty || Home.Count > 0;
        public bool HasConsumption => HasElectricity || Gas.Count > 0 || Water.Count > 0 || Heat.Count > 0;

        public IEnumerable<string> AllStatisticIds =>
            GridFrom.Concat(GridTo).Concat(Solar).Concat(Home).Concat(BatteryOut).Concat(BatteryIn).Distinct(StringComparer.OrdinalIgnoreCase);

        /// <summary>Parses the result object of "energy/get_prefs".</summary>
        public static EnergySourceConfig Parse(JsonElement prefs)
        {
            var config = new EnergySourceConfig();
            if (prefs.ValueKind != JsonValueKind.Object
                || !prefs.TryGetProperty("energy_sources", out var sources) || sources.ValueKind != JsonValueKind.Array)
                return config;

            foreach (var source in sources.EnumerateArray())
            {
                if (source.ValueKind != JsonValueKind.Object) continue;
                switch (Str(source, "type"))
                {
                    case "grid":
                        AddMeter(config.GridFrom, config.CostStats, source, "stat_energy_from", "stat_cost");
                        AddMeter(config.GridTo, config.CompensationStats, source, "stat_energy_to", "stat_compensation");
                        // Legacy format
                        foreach (var f in Items(source, "flow_from")) AddMeter(config.GridFrom, config.CostStats, f, "stat_energy_from", "stat_cost");
                        foreach (var t in Items(source, "flow_to")) AddMeter(config.GridTo, config.CompensationStats, t, "stat_energy_to", "stat_compensation");
                        break;
                    case "gas":
                        AddMeter(config.Gas, config.CostStats, source, "stat_energy_from", "stat_cost");
                        break;
                    case "water":
                        AddMeter(config.Water, config.CostStats, source, "stat_energy_from", "stat_cost");
                        break;
                    case "heat":
                        AddMeter(config.Heat, config.CostStats, source, "stat_energy_from", "stat_cost");
                        break;
                    case "solar":
                        Add(config.Solar, Str(source, "stat_energy_from"));
                        break;
                    case "home":
                        Add(config.Home, Str(source, "stat_energy_to"));
                        break;
                    case "battery":
                        string? fromGrid = Str(source, "stat_energy_from_grid"), fromSolar = Str(source, "stat_energy_from_solar");
                        string? toHome = Str(source, "stat_energy_to_home"), toGrid = Str(source, "stat_energy_to_grid");
                        if ((fromGrid ?? fromSolar ?? toHome ?? toGrid) is not null)
                        {
                            config.HasBatteryDirections = true;
                            Add(config.GridToBatteryStats, fromGrid);
                            Add(config.SolarToBatteryStats, fromSolar);
                            Add(config.BatteryToHomeStats, toHome);
                            Add(config.BatteryToGridStats, toGrid);
                            Add(config.BatteryIn, fromGrid); Add(config.BatteryIn, fromSolar);
                            Add(config.BatteryOut, toHome); Add(config.BatteryOut, toGrid);
                        }
                        else
                        {
                            string? outTotal = Str(source, "stat_energy_from"), inTotal = Str(source, "stat_energy_to");
                            Add(config.BatteryOutTotals, outTotal); Add(config.BatteryOut, outTotal);
                            Add(config.BatteryInTotals, inTotal); Add(config.BatteryIn, inTotal);
                        }
                        break;
                }
            }
            return config;
        }

        private static string? Str(JsonElement el, string name) =>
            el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

        private static IEnumerable<JsonElement> Items(JsonElement el, string name) =>
            el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object)
                : [];

        private static void Add(List<string> list, string? id)
        {
            if (id is not null && !list.Contains(id, StringComparer.OrdinalIgnoreCase)) list.Add(id);
        }

        private static void AddMeter(List<string> list, Dictionary<string, string> costs, JsonElement source, string meterKey, string costKey)
        {
            if (Str(source, meterKey) is not { } meter) return;
            Add(list, meter);
            if (Str(source, costKey) is { } cost) costs.TryAdd(meter, cost);
        }
    }

    /// <summary>Measured battery flows of one period (batteries configured with direction statistics).</summary>
    public readonly record struct MeasuredBatteryFlows(double GridToBattery, double SolarToBattery, double BatteryToHome, double BatteryToGrid);

    /// <summary>Split of one period into flows (Home Assistant computeConsumptionSingle).</summary>
    public readonly record struct EnergyFlowSplit(double GridToBattery, double BatteryToGrid, double SolarToBattery, double SolarToGrid,
        double UsedSolar, double UsedGrid, double UsedBattery, double UsedTotal);

    /// <summary>
    /// Energy distribution of a period (all values in kWh), computed exactly like the Home Assistant energy
    /// distribution card: the flows are split per hour and then summed up.
    /// Null node values mean the source is not configured.
    /// </summary>
    public sealed record EnergyFlowData
    {
        /// <summary>Common display unit of all values (like HA: the unit of the largest value).</summary>
        public string Unit { get; init; } = "kWh";

        public double GridImport { get; init; }
        public double? GridExport { get; init; }
        public double? Solar { get; init; }
        public double? BatteryIn { get; init; }
        public double? BatteryOut { get; init; }
        /// <summary>Non-fossil part of the grid import (null = no CO2 data).</summary>
        public double? LowCarbon { get; init; }

        public bool HasGrid { get; init; }

        public double GridToHome { get; init; }
        public double GridToBattery { get; init; }
        public double SolarToHome { get; init; }
        public double SolarToGrid { get; init; }
        public double SolarToBattery { get; init; }
        public double BatteryToHome { get; init; }
        public double BatteryToGrid { get; init; }
        public double Home { get; init; }

        /// <summary>Non-fossil part of the grid energy used in the home.</summary>
        public double GridToHomeLowCarbon { get; init; }

        public bool HasSolar => Solar is not null;
        public bool HasBattery => BatteryIn is not null || BatteryOut is not null;
        public bool HasLowCarbon => LowCarbon is not null;

        /// <summary>
        /// Distribution from the hourly statistics (statistic id → hour start in ms → change in kWh) and the fossil
        /// grid energy of the same hours (null = no CO2 data).
        /// </summary>
        public static EnergyFlowData FromHourly(EnergySourceConfig config,
            IReadOnlyDictionary<string, IReadOnlyDictionary<long, double>> hourly, double? fossilEnergy)
        {
            var timestamps = new SortedSet<long>();
            Dictionary<long, double>? Sum(List<string> ids)
            {
                if (ids.Count == 0) return null;
                var series = new Dictionary<long, double>();
                foreach (var id in ids)
                {
                    if (!hourly.TryGetValue(id, out var rows)) continue;
                    foreach (var (start, change) in rows)
                    {
                        if (!double.IsFinite(change)) continue;
                        series[start] = series.GetValueOrDefault(start) + change;
                        timestamps.Add(start);
                    }
                }
                return series;
            }

            var fromGrid = Sum(config.GridFrom);
            var toGrid = Sum(config.GridTo);
            var solar = Sum(config.Solar);
            var home = Sum(config.Home);
            var toBattery = Sum(config.BatteryIn);
            var fromBattery = Sum(config.BatteryOut);
            bool measured = config.HasBatteryDirections;
            var toBatteryInfer = measured ? Sum(config.BatteryInTotals) : toBattery;
            var fromBatteryInfer = measured ? Sum(config.BatteryOutTotals) : fromBattery;
            var gridToBattery = measured ? Sum(config.GridToBatteryStats) : null;
            var solarToBattery = measured ? Sum(config.SolarToBatteryStats) : null;
            var batteryToHome = measured ? Sum(config.BatteryToHomeStats) : null;
            var batteryToGrid = measured ? Sum(config.BatteryToGridStats) : null;

            static double? At(Dictionary<long, double>? series, long t) => series is null ? null : series.GetValueOrDefault(t);
            static double Total(Dictionary<long, double>? series) => series?.Values.Sum() ?? 0;

            double usedTotal = 0, usedGrid = 0, usedSolar = 0, usedBattery = 0;
            double sumGridToBattery = 0, sumBatteryToGrid = 0, sumSolarToBattery = 0, sumSolarToGrid = 0;
            foreach (long t in timestamps)
            {
                var split = Split(At(fromGrid, t), At(toGrid, t), At(solar, t), At(toBatteryInfer, t), At(fromBatteryInfer, t),
                    measured
                        ? new MeasuredBatteryFlows(At(gridToBattery, t) ?? 0, At(solarToBattery, t) ?? 0, At(batteryToHome, t) ?? 0, At(batteryToGrid, t) ?? 0)
                        : null);
                usedTotal += home is not null && home.TryGetValue(t, out double h) ? Math.Max(h, 0) : split.UsedTotal;
                usedGrid += split.UsedGrid;
                usedSolar += split.UsedSolar;
                usedBattery += split.UsedBattery;
                sumGridToBattery += split.GridToBattery;
                sumBatteryToGrid += split.BatteryToGrid;
                sumSolarToBattery += split.SolarToBattery;
                sumSolarToGrid += split.SolarToGrid;
            }

            bool hasGrid = config.HasGrid, hasSolar = config.HasSolar, hasBattery = config.HasBattery;
            double totalFromGrid = Total(fromGrid);
            double gridConsumption = hasGrid ? Math.Max(usedGrid, 0) : 0;

            double? lowCarbon = null;
            double gridToHomeLowCarbon = 0;
            if (hasGrid && fossilEnergy is { } fossil && double.IsFinite(fossil))
            {
                lowCarbon = totalFromGrid - fossil;
                // Only the part of the fossil energy that was used in the home and not stored in the battery
                double highCarbonConsumption = gridConsumption == totalFromGrid ? fossil
                    : totalFromGrid != 0 ? fossil * (gridConsumption / totalFromGrid) : 0;
                gridToHomeLowCarbon = Math.Clamp(gridConsumption - highCarbonConsumption, 0, gridConsumption);
            }

            var data = new EnergyFlowData
            {
                HasGrid = hasGrid,
                GridImport = totalFromGrid,
                GridExport = config.HasGridReturn ? Total(toGrid) : null,
                Solar = hasSolar ? Total(solar) : null,
                BatteryIn = hasBattery ? Total(toBattery) : null,
                BatteryOut = hasBattery ? Total(fromBattery) : null,
                LowCarbon = lowCarbon,
                GridToHome = gridConsumption,
                GridToBattery = hasBattery && hasGrid ? sumGridToBattery : 0,
                BatteryToGrid = hasBattery && hasGrid ? sumBatteryToGrid : 0,
                SolarToHome = hasSolar ? usedSolar : 0,
                SolarToGrid = hasSolar && hasGrid ? sumSolarToGrid : 0,
                SolarToBattery = hasSolar && hasBattery ? sumSolarToBattery : 0,
                BatteryToHome = hasBattery ? Math.Max(usedBattery, 0) : 0,
                Home = Math.Max(0, usedTotal),
                GridToHomeLowCarbon = gridToHomeLowCarbon
            };
            double max = new[] { data.LowCarbon ?? 0, data.Solar ?? 0, data.GridExport ?? 0, data.GridImport, data.Home, data.BatteryIn ?? 0, data.BatteryOut ?? 0 }.Max();
            return data with { Unit = UnitFor(max) };
        }

        /// <summary>
        /// Splits the energy of one period into flows (Home Assistant computeConsumptionSingle). Pass null for meters
        /// that are not configured. With <paramref name="measured"/>, <paramref name="toBattery"/>/<paramref name="fromBattery"/>
        /// only contain the batteries configured with totals; only the rest is estimated.
        /// </summary>
        public static EnergyFlowSplit Split(double? fromGrid, double? toGrid, double? solar, double? toBattery, double? fromBattery,
            MeasuredBatteryFlows? measured = null)
        {
            if (measured is not { } m) return Infer(fromGrid, toGrid, solar, toBattery, fromBattery, null);

            double gridToBattery = Pos(m.GridToBattery), solarToBattery = Pos(m.SolarToBattery);
            double batteryToHome = Pos(m.BatteryToHome), batteryToGrid = Pos(m.BatteryToGrid);
            double fg = Pos(fromGrid), tg = Pos(toGrid), s = Pos(solar);
            // A flow without a configured meter never passed one, so it stays out of the home load
            static double Metered(double? meter, double flow) => meter is null ? 0 : flow;
            double tb = Pos(toBattery) + Metered(fromGrid, gridToBattery) + Metered(solar, solarToBattery);
            double fb = Pos(fromBattery) + batteryToHome + Metered(toGrid, batteryToGrid);
            double usedTotal = fg + s + fb - tg - tb;

            var inferred = Infer(Math.Max(fg - gridToBattery, 0), Math.Max(tg - batteryToGrid, 0), Math.Max(s - solarToBattery, 0),
                toBattery, fromBattery, Math.Max(usedTotal - batteryToHome, 0));
            return inferred with
            {
                GridToBattery = inferred.GridToBattery + gridToBattery,
                SolarToBattery = inferred.SolarToBattery + solarToBattery,
                BatteryToGrid = inferred.BatteryToGrid + batteryToGrid,
                UsedBattery = inferred.UsedBattery + batteryToHome,
                UsedTotal = usedTotal
            };
        }

        // Priority: excess grid → battery, solar → battery, solar → grid, battery → grid, grid → battery,
        // then solar, battery and grid → home
        private static EnergyFlowSplit Infer(double? fromGridIn, double? toGridIn, double? solarIn, double? toBatteryIn,
            double? fromBatteryIn, double? usedTotalIn)
        {
            double toGrid = Pos(toGridIn), toBattery = Pos(toBatteryIn), solar = Pos(solarIn);
            double fromGrid = Pos(fromGridIn), fromBattery = Pos(fromBatteryIn);
            double usedTotal = usedTotalIn ?? fromGrid + solar + fromBattery - toGrid - toBattery;
            double remaining = Math.Max(usedTotal, 0);

            // More grid import than consumption: the excess must have charged the battery
            double gridToBattery = Math.Max(0, Math.Min(toBattery, fromGrid - remaining));
            toBattery -= gridToBattery;
            fromGrid -= gridToBattery;

            double solarToBattery = Math.Min(solar, toBattery);
            toBattery -= solarToBattery;
            solar -= solarToBattery;

            double solarToGrid = Math.Min(solar, toGrid);
            toGrid -= solarToGrid;
            solar -= solarToGrid;

            double batteryToGrid = Math.Min(fromBattery, toGrid);
            fromBattery -= batteryToGrid;

            double gridToBattery2 = Math.Min(fromGrid, toBattery);
            gridToBattery += gridToBattery2;
            fromGrid -= gridToBattery2;

            double usedSolar = Math.Min(remaining, solar);
            remaining -= usedSolar;
            double usedBattery = Math.Min(fromBattery, remaining);
            remaining -= usedBattery;
            double usedGrid = Math.Min(remaining, fromGrid);

            return new EnergyFlowSplit(gridToBattery, batteryToGrid, solarToBattery, solarToGrid, usedSolar, usedGrid, usedBattery, usedTotal);
        }

        private static double Pos(double? v) => v is { } x && double.IsFinite(x) ? Math.Max(x, 0) : 0;

        private static readonly string[] Units = ["Wh", "kWh", "MWh", "GWh", "TWh"];

        /// <summary>Unit HA picks for a value: Wh below 1 kWh, MWh from 1000 kWh, ...</summary>
        public static string UnitFor(double kWh)
        {
            int index = 1;
            double value = double.IsFinite(kWh) ? kWh : 0;
            while (Math.Abs(value) < 1 && index > 0) { value *= 1000; index--; }
            while (Math.Abs(value) >= 1000 && index < Units.Length - 1) { value /= 1000; index++; }
            return Units[index];
        }

        /// <summary>
        /// Energy text like Home Assistant (formatConsumptionShort): in <paramref name="unit"/> or the fitting unit,
        /// two decimals below 10, one below 100, none above.
        /// </summary>
        public static string Format(double kWh, string? unit = null, IFormatProvider? culture = null)
        {
            culture ??= System.Globalization.CultureInfo.CurrentCulture;
            if (!double.IsFinite(kWh)) return "–";
            unit ??= UnitFor(kWh);
            int index = Array.IndexOf(Units, unit);
            if (index < 0) { index = 1; unit = Units[1]; }
            double value = kWh * Math.Pow(1000, 1 - index);
            double abs = Math.Abs(value);
            string format = abs < 10 ? "#,##0.##" : abs < 100 ? "#,##0.#" : "#,##0";
            return value.ToString(format, culture) + " " + unit;
        }
    }
}
