namespace Launcher21
{
    /// <summary>
    /// Solar position and event times based on the NOAA solar calculation formulas.
    /// Accuracy is about one minute for event times at moderate latitudes.
    /// </summary>
    public static class SunPosition
    {
        public const double AltitudeSunriseSunset = -0.833;
        public const double AltitudeCivilTwilight = -6.0;
        public const double AltitudeGoldenHour = 6.0;

        private static double Rad(double deg) => deg * Math.PI / 180.0;
        private static double Deg(double rad) => rad * 180.0 / Math.PI;

        private static (double DeclinationRad, double EqTimeMinutes) GetSolarParams(DateTime utc)
        {
            int daysInYear = DateTime.IsLeapYear(utc.Year) ? 366 : 365;
            double gamma = 2.0 * Math.PI / daysInYear * (utc.DayOfYear - 1 + (utc.TimeOfDay.TotalHours - 12.0) / 24.0);

            double eqTime = 229.18 * (0.000075
                + 0.001868 * Math.Cos(gamma) - 0.032077 * Math.Sin(gamma)
                - 0.014615 * Math.Cos(2 * gamma) - 0.040849 * Math.Sin(2 * gamma));

            double decl = 0.006918
                - 0.399912 * Math.Cos(gamma) + 0.070257 * Math.Sin(gamma)
                - 0.006758 * Math.Cos(2 * gamma) + 0.000907 * Math.Sin(2 * gamma)
                - 0.002697 * Math.Cos(3 * gamma) + 0.00148 * Math.Sin(3 * gamma);

            return (decl, eqTime);
        }

        private static DateTime UtcNoonOf(DateTime localDate) =>
            new(localDate.Year, localDate.Month, localDate.Day, 12, 0, 0, DateTimeKind.Utc);

        /// <summary>
        /// Current sun elevation above the horizon in degrees.
        /// </summary>
        public static double GetElevation(DateTime time, double latitude, double longitude)
        {
            var utc = time.Kind == DateTimeKind.Utc ? time : time.ToUniversalTime();
            var (decl, eqTime) = GetSolarParams(utc);

            double trueSolarMinutes = utc.TimeOfDay.TotalMinutes + eqTime + 4.0 * longitude;
            double hourAngle = Rad(trueSolarMinutes / 4.0 - 180.0);
            double lat = Rad(latitude);

            double cosZenith = Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(hourAngle);
            return 90.0 - Deg(Math.Acos(Math.Clamp(cosZenith, -1.0, 1.0)));
        }

        /// <summary>
        /// Local time of the solar noon (highest sun) on the given local day.
        /// </summary>
        public static DateTime GetSolarNoon(DateTime localDate, double longitude)
        {
            var noonUtc = UtcNoonOf(localDate);
            var (_, eqTime) = GetSolarParams(noonUtc);
            double minutes = 720.0 - 4.0 * longitude - eqTime;
            return noonUtc.Date.AddMinutes(minutes).ToLocalTime();
        }

        /// <summary>
        /// Maximum sun elevation on the given local day in degrees.
        /// </summary>
        public static double GetMaxElevation(DateTime localDate, double latitude, double longitude) =>
            GetElevation(GetSolarNoon(localDate, longitude), latitude, longitude);

        /// <summary>
        /// Local time when the sun crosses the given altitude on the given local day,
        /// or null if it does not happen (polar day/night).
        /// </summary>
        public static DateTime? GetEventTime(DateTime localDate, double latitude, double longitude, double altitude, bool rising)
        {
            var noonUtc = UtcNoonOf(localDate);
            var (decl, eqTime) = GetSolarParams(noonUtc);
            double lat = Rad(latitude);

            double cosH = (Math.Sin(Rad(altitude)) - Math.Sin(lat) * Math.Sin(decl)) / (Math.Cos(lat) * Math.Cos(decl));
            if (cosH < -1.0 || cosH > 1.0)
                return null;

            double h = Deg(Math.Acos(cosH));
            double minutes = 720.0 - 4.0 * (longitude + (rising ? h : -h)) - eqTime;
            return noonUtc.Date.AddMinutes(minutes).ToLocalTime();
        }

        /// <summary>
        /// Day length (sunrise to sunset) on the given local day, or null for polar day/night.
        /// </summary>
        public static TimeSpan? GetDayLength(DateTime localDate, double latitude, double longitude)
        {
            var rise = GetEventTime(localDate, latitude, longitude, AltitudeSunriseSunset, rising: true);
            var set = GetEventTime(localDate, latitude, longitude, AltitudeSunriseSunset, rising: false);
            return rise is { } r && set is { } s ? s - r : null;
        }
    }
}
