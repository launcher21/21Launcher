using System.Globalization;

namespace Launcher21;

internal static class NavigationTimeFormatter
{
    internal static string Format(int? unixSeconds, string? providerText, CultureInfo culture, TimeZoneInfo timeZone)
    {
        if (unixSeconds is > 0)
        {
            var time = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(unixSeconds.Value), timeZone);
            return time.ToString("t", culture);
        }

        if (string.IsNullOrWhiteSpace(providerText))
            return string.Empty;

        if (DateTime.TryParse(providerText, culture, DateTimeStyles.NoCurrentDateDefault, out var parsed)
            || DateTime.TryParse(providerText, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out parsed))
            return parsed.ToString("t", culture);

        return providerText;
    }
}
