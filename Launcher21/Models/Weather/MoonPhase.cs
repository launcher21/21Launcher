namespace Launcher21
{
    /// <summary>
    /// Moon phase calculation based on the simplified lunar theory by Jean Meeus
    /// (Astronomical Algorithms, ch. 47/48). Accuracy is within a few minutes for phase times.
    /// </summary>
    public class MoonPhase
    {
        public const double SynodicMonth = 29.530588853;

        public enum Phase
        {
            NewMoon = 0,
            FirstQuarter = 1,
            FullMoon = 2,
            LastQuarter = 3
        }

        private static readonly DateTime J2000 = new(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        private static bool _isSouthernHemisphere;

        private static double ToJulianDay(DateTime time)
        {
            var utc = time.Kind == DateTimeKind.Utc ? time : time.ToUniversalTime();
            return 2451545.0 + (utc - J2000).TotalDays;
        }

        private static double Rad(double deg) => deg * Math.PI / 180.0;

        private static double Normalize360(double deg)
        {
            deg %= 360.0;
            return deg < 0 ? deg + 360.0 : deg;
        }

        /// <summary>
        /// Phase angle i in degrees (0 = full moon, 180 = new moon).
        /// </summary>
        private static double GetPhaseAngle(DateTime time)
        {
            double t = (ToJulianDay(time) - 2451545.0) / 36525.0;

            double d = Normalize360(297.8501921 + 445267.1114034 * t);  // mean elongation
            double m = Normalize360(357.5291092 + 35999.0502909 * t);   // sun mean anomaly
            double mm = Normalize360(134.9633964 + 477198.8675055 * t); // moon mean anomaly

            return 180.0 - d
                - 6.289 * Math.Sin(Rad(mm))
                + 2.100 * Math.Sin(Rad(m))
                - 1.274 * Math.Sin(Rad(2 * d - mm))
                - 0.658 * Math.Sin(Rad(2 * d))
                - 0.214 * Math.Sin(Rad(2 * mm))
                - 0.110 * Math.Sin(Rad(d));
        }

        /// <summary>
        /// True elongation of the moon from the sun in degrees (0 = new, 90 = first quarter, 180 = full, 270 = last quarter).
        /// </summary>
        public static double GetElongation(DateTime time) => Normalize360(180.0 - GetPhaseAngle(time));

        /// <summary>
        /// Moon age in days since the last new moon (0 .. 29.53).
        /// </summary>
        public static double GetMoonAge(DateTime time) => GetElongation(time) / 360.0 * SynodicMonth;

        /// <summary>
        /// Illuminated fraction of the moon disc (0 .. 1).
        /// </summary>
        public static double GetIllumination(DateTime time) => (1.0 + Math.Cos(Rad(GetPhaseAngle(time)))) / 2.0;

        public static bool IsWaxing(DateTime time) => GetElongation(time) < 180.0;

        /// <summary>
        /// Finds the next occurrence of the given phase at or after <paramref name="from"/> (returned in the kind of <paramref name="from"/>).
        /// </summary>
        public static DateTime GetNextPhase(DateTime from, Phase phase)
        {
            double target = (int)phase * 90.0;
            double Diff(DateTime t)
            {
                double d = Normalize360(GetElongation(t) - target);
                return d > 180.0 ? d - 360.0 : d;
            }

            var step = TimeSpan.FromHours(6);
            var t0 = from;
            double d0 = Diff(t0);
            if (Math.Abs(d0) < 1e-9)
                return t0;

            for (int i = 0; i < 130; i++)
            {
                var t1 = t0 + step;
                double d1 = Diff(t1);
                if (d0 < 0 && d1 >= 0)
                {
                    // Bisection down to about one minute
                    var lo = t0;
                    var hi = t1;
                    while ((hi - lo).TotalMinutes > 1)
                    {
                        var mid = lo + TimeSpan.FromTicks((hi - lo).Ticks / 2);
                        if (Diff(mid) < 0) lo = mid; else hi = mid;
                    }
                    return hi;
                }
                t0 = t1;
                d0 = d1;
            }

            return from;
        }

        /// <summary>
        /// Returns the phase that occurs on the local calendar day of <paramref name="day"/>, if any.
        /// </summary>
        public static Phase? GetPhaseOnDay(DateTime day)
        {
            var start = day.Date;
            foreach (Phase p in Enum.GetValues<Phase>())
            {
                if (GetNextPhase(start, p).Date == start)
                    return p;
            }
            return null;
        }

        public static void SetMoonImage(ImageView viewToSet, DateTime dateToSet)
        {
            try
            {
                int index = (int)Math.Round(GetMoonAge(dateToSet) / SynodicMonth * 29.0, MidpointRounding.AwayFromZero);
                if (index > 28) index = 0;

                int resId = index switch
                {
                    1 => Resource.Drawable.Moon01,
                    2 => Resource.Drawable.Moon02,
                    3 => Resource.Drawable.Moon03,
                    4 => Resource.Drawable.Moon04,
                    5 => Resource.Drawable.Moon05,
                    6 => Resource.Drawable.Moon06,
                    7 => Resource.Drawable.Moon07,
                    8 => Resource.Drawable.Moon08,
                    9 => Resource.Drawable.Moon09,
                    10 => Resource.Drawable.Moon10,
                    11 => Resource.Drawable.Moon11,
                    12 => Resource.Drawable.Moon12,
                    13 => Resource.Drawable.Moon13,
                    14 => Resource.Drawable.Moon14,
                    15 => Resource.Drawable.Moon15,
                    16 => Resource.Drawable.Moon16,
                    17 => Resource.Drawable.Moon17,
                    18 => Resource.Drawable.Moon18,
                    19 => Resource.Drawable.Moon19,
                    20 => Resource.Drawable.Moon20,
                    21 => Resource.Drawable.Moon21,
                    22 => Resource.Drawable.Moon22,
                    23 => Resource.Drawable.Moon23,
                    24 => Resource.Drawable.Moon24,
                    25 => Resource.Drawable.Moon25,
                    26 => Resource.Drawable.Moon26,
                    27 => Resource.Drawable.Moon27,
                    28 => Resource.Drawable.Moon28,
                    _ => Resource.Drawable.Moon00
                };
                viewToSet.SetImageResource(resId);

                // Images show the northern hemisphere view; mirror for the southern hemisphere
                if (DataPoolWeather.LastLatitude is { } latitude)
                    _isSouthernHemisphere = latitude < 0;
                bool waxing = index < 14;
                viewToSet.ScaleX = _isSouthernHemisphere ? -1f : 1f;
                viewToSet.Rotation = (waxing ? 15 : -15) * (_isSouthernHemisphere ? -1 : 1);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }
}
