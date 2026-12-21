using System.Globalization;

namespace Launcher21.Models.Devices
{
    public enum ConsumptionMedium { Electricity, Gas, Water, Heat }

    /// <summary>
    /// Daily consumption of one medium: <see cref="ConsumptionData.DayCount"/> values, oldest first, the last one is
    /// today (null = no statistics for that day), plus today's consumption per hour of the day.
    /// Costs/compensation are null when no cost statistic exists.
    /// </summary>
    public sealed class ConsumptionSeries(ConsumptionMedium medium, string unit, double?[] days, double?[]? costs, double?[]? compensation,
        double?[]? hours = null)
    {
        public ConsumptionMedium Medium { get; } = medium;
        public string Unit { get; } = unit;
        public IReadOnlyList<double?> Days { get; } = days;
        /// <summary>Today per hour of the day (index = hour, null = not yet recorded).</summary>
        public IReadOnlyList<double?> Hours { get; } = hours ?? new double?[ConsumptionData.HourCount];
        public IReadOnlyList<double?>? Costs { get; } = costs;
        /// <summary>Grid export compensation (electricity only).</summary>
        public IReadOnlyList<double?>? Compensation { get; } = compensation;

        public double? Today => Days[^1];
        public double? Yesterday => Days[^2];
        public bool HasCosts => Costs is not null;
        public bool HasCompensation => Compensation is not null;

        /// <summary>Sum of the <paramref name="count"/> days before today (null when none of them has data).</summary>
        public double? PastSum(int count) => SumBeforeToday(Days, count);
        public double? PastCost(int count) => Costs is null ? null : SumBeforeToday(Costs, count);
        public double? PastCompensation(int count) => Compensation is null ? null : SumBeforeToday(Compensation, count);

        /// <summary>Average per day over the days before today that have data.</summary>
        public double? PastAverage(int count)
        {
            var values = PastValues(Days, count).Where(v => v is not null).Select(v => v!.Value).ToList();
            return values.Count == 0 ? null : values.Average();
        }

        /// <summary>Day with the highest consumption before today (index into <see cref="Days"/>).</summary>
        public (int Index, double Value)? PastMax(int count)
        {
            (int, double)? best = null;
            for (int i = Math.Max(0, Days.Count - 1 - count); i < Days.Count - 1; i++)
                if (Days[i] is { } v && (best is null || v > best.Value.Item2)) best = (i, v);
            return best;
        }

        private static IEnumerable<double?> PastValues(IReadOnlyList<double?> values, int count) =>
            values.Take(values.Count - 1).Skip(Math.Max(0, values.Count - 1 - count));

        private static double? SumBeforeToday(IReadOnlyList<double?> values, int count)
        {
            double? sum = null;
            foreach (var v in PastValues(values, count))
                if (v is { } x) sum = (sum ?? 0) + x;
            return sum;
        }

        internal bool SameAs(ConsumptionSeries other) =>
            Medium == other.Medium && Unit == other.Unit && Days.SequenceEqual(other.Days) && Hours.SequenceEqual(other.Hours)
            && SameList(Costs, other.Costs) && SameList(Compensation, other.Compensation);

        private static bool SameList(IReadOnlyList<double?>? a, IReadOnlyList<double?>? b) =>
            a is null ? b is null : b is not null && a.SequenceEqual(b);
    }

    /// <summary>
    /// Consumption of the last <see cref="PastDays"/> days and today per medium (electricity, gas, water, heat) from the
    /// Home Assistant energy dashboard statistics. Electricity is the home consumption like on the HA energy dashboard:
    /// the home meter if configured, otherwise grid import + solar + battery discharge - export - battery charge.
    /// </summary>
    public sealed class ConsumptionData
    {
        public const int PastDays = 30;
        public const int DayCount = PastDays + 1;
        public const int HourCount = 24;

        public DateTime Today { get; }
        /// <summary>ISO currency code of Home Assistant (e.g. "EUR").</summary>
        public string? Currency { get; }
        public IReadOnlyList<ConsumptionSeries> Series { get; }

        private ConsumptionData(DateTime today, string? currency, IReadOnlyList<ConsumptionSeries> series)
        {
            Today = today;
            Currency = currency;
            Series = series;
        }

        /// <summary>Date of the value at <paramref name="index"/> of <see cref="ConsumptionSeries.Days"/>.</summary>
        public DateTime DateOf(int index) => Today.AddDays(index - PastDays);

        public bool ContentEquals(ConsumptionData? other) =>
            other is not null && Today == other.Today && Currency == other.Currency && Series.Count == other.Series.Count
            && Series.Zip(other.Series).All(p => p.First.SameAs(p.Second));

        /// <param name="units">Display unit per gas/water/heat statistic (electricity is always kWh).</param>
        /// <param name="stats">Statistic id → period start (Unix ms) → change; daily rows for past days, hourly rows for today.</param>
        /// <param name="autoCosts">Cost statistics HA generates from a configured price (energy meter → cost sensor).</param>
        /// <param name="zone">Time zone that defines the days.</param>
        public static ConsumptionData Build(EnergySourceConfig config, IReadOnlyDictionary<string, string> units,
            IReadOnlyDictionary<string, IReadOnlyDictionary<long, double>> stats, IReadOnlyDictionary<string, string>? autoCosts,
            string? currency, DateTime today, TimeZoneInfo zone)
        {
            DateTime first = today.Date.AddDays(-PastDays);
            int IndexOf(long ms)
            {
                var date = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ms), zone).Date;
                int index = (date - first).Days;
                return index is >= 0 and < DayCount ? index : -1;
            }
            int HourOf(long ms)
            {
                var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ms), zone);
                return local.Date == today.Date ? local.Hour : -1;
            }

            double?[] Sum(IEnumerable<string> ids, Func<long, int> indexOf, int count)
            {
                var buckets = new double?[count];
                foreach (var id in ids)
                {
                    if (!stats.TryGetValue(id, out var rows)) continue;
                    foreach (var (start, change) in rows)
                    {
                        int i = indexOf(start);
                        if (i >= 0 && double.IsFinite(change)) buckets[i] = (buckets[i] ?? 0) + change;
                    }
                }
                return buckets;
            }
            double?[] SumDays(IEnumerable<string> ids) => Sum(ids, IndexOf, DayCount);

            double?[]? Costs(IEnumerable<string> meters, Dictionary<string, string> configured)
            {
                var ids = meters.Select(m => configured.GetValueOrDefault(m) ?? autoCosts?.GetValueOrDefault(m))
                    .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return ids.Count == 0 ? null : SumDays(ids);
            }

            var series = new List<ConsumptionSeries>();
            if (config.HasElectricity)
                series.Add(new(ConsumptionMedium.Electricity, "kWh", Electricity(config, stats, IndexOf, DayCount),
                    Costs(config.GridFrom, config.CostStats), Costs(config.GridTo, config.CompensationStats),
                    Electricity(config, stats, HourOf, HourCount)));

            foreach (var (medium, meters) in new[]
                     {
                         (ConsumptionMedium.Gas, config.Gas), (ConsumptionMedium.Water, config.Water), (ConsumptionMedium.Heat, config.Heat)
                     })
            {
                if (meters.Count == 0) continue;
                // Meters with different units cannot be added up: the unit of the first meter wins
                string unit = units.GetValueOrDefault(meters[0]) ?? string.Empty;
                var same = meters.Where(m => (units.GetValueOrDefault(m) ?? string.Empty) == unit).ToList();
                series.Add(new(medium, unit, SumDays(same), Costs(same, config.CostStats), null, Sum(same, HourOf, HourCount)));
            }
            return new ConsumptionData(today.Date, currency, series);
        }

        /// <summary>Home consumption per bucket (day or hour), split per period exactly like the energy distribution.</summary>
        private static double?[] Electricity(EnergySourceConfig config,
            IReadOnlyDictionary<string, IReadOnlyDictionary<long, double>> stats, Func<long, int> indexOf, int count)
        {
            var perBucket = new Dictionary<string, IReadOnlyDictionary<long, double>>?[count];
            foreach (var id in config.AllStatisticIds)
            {
                if (!stats.TryGetValue(id, out var rows)) continue;
                foreach (var (start, change) in rows)
                {
                    int i = indexOf(start);
                    if (i < 0) continue;
                    var bucket = perBucket[i] ??= new Dictionary<string, IReadOnlyDictionary<long, double>>(StringComparer.OrdinalIgnoreCase);
                    if (!bucket.TryGetValue(id, out var series)) bucket[id] = series = new Dictionary<long, double>();
                    ((Dictionary<long, double>)series)[start] = change;
                }
            }
            var values = new double?[count];
            for (int i = 0; i < count; i++)
                if (perBucket[i] is { } bucket)
                    values[i] = EnergyFlowData.FromHourly(config, bucket, null).Home;
            return values;
        }

        /// <summary>Value like Home Assistant: energy in the fitting unit (Wh/kWh/MWh), otherwise two decimals below 10, one below 100.</summary>
        public static string FormatValue(double value, string unit, IFormatProvider? culture = null)
        {
            if (unit == "kWh") return EnergyFlowData.Format(value, null, culture);
            if (!double.IsFinite(value)) return "–";
            culture ??= CultureInfo.CurrentCulture;
            double abs = Math.Abs(value);
            string format = abs < 10 ? "#,##0.##" : abs < 100 ? "#,##0.#" : "#,##0";
            string text = value.ToString(format, culture);
            return unit.Length == 0 ? text : text + " " + unit;
        }

        public static string FormatCost(double value, string? currency, IFormatProvider? culture = null)
        {
            culture ??= CultureInfo.CurrentCulture;
            string symbol = currency?.ToUpperInvariant() switch
            {
                "EUR" => "€",
                "USD" => "$",
                "GBP" => "£",
                "JPY" => "¥",
                null => string.Empty,
                _ => currency ?? string.Empty
            };
            string text = double.IsFinite(value) ? value.ToString("#,##0.00", culture) : "–";
            return symbol.Length == 0 ? text : text + " " + symbol;
        }
    }
}
