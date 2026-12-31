using System.Globalization;
using System.Text;

namespace Launcher21.Helpers;

/// <summary>
/// Switches the time patterns of a culture between 12 and 24 hours; dates, numbers and language stay unchanged.
/// </summary>
internal static class ClockFormat
{
    private static CultureInfo? _regionalCulture;

    /// <summary>
    /// Makes every culture-dependent time text of the app ("t", ToShortTimeString ...) follow the given clock format.
    /// Only the default culture is set: unlike CurrentCulture it applies to all threads, including timers and running tasks.
    /// </summary>
    public static void Apply(bool is24Hour)
    {
        _regionalCulture ??= CultureInfo.CurrentCulture;
        CultureInfo.DefaultThreadCurrentCulture = WithClock(_regionalCulture, is24Hour);
    }

    /// <summary>Returns the culture itself if its time patterns already match.</summary>
    public static CultureInfo WithClock(CultureInfo culture, bool is24Hour)
    {
        var format = culture.DateTimeFormat;
        string shortTime = ConvertPattern(format.ShortTimePattern, is24Hour);
        string longTime = ConvertPattern(format.LongTimePattern, is24Hour);
        if (shortTime == format.ShortTimePattern && longTime == format.LongTimePattern) return culture;

        var result = (CultureInfo)culture.Clone();
        result.DateTimeFormat.ShortTimePattern = shortTime;
        result.DateTimeFormat.LongTimePattern = longTime;
        if (!is24Hour && (string.IsNullOrWhiteSpace(format.AMDesignator) || string.IsNullOrWhiteSpace(format.PMDesignator)))
        {
            result.DateTimeFormat.AMDesignator = "AM";
            result.DateTimeFormat.PMDesignator = "PM";
        }
        return result;
    }

    private static string ConvertPattern(string pattern, bool is24Hour)
    {
        var result = new StringBuilder(pattern.Length + 3);
        bool changed = false;
        char quote = '\0';

        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                result.Append(c);
            }
            else if (c is '\'' or '"')
            {
                quote = c;
                result.Append(c);
            }
            else if (c == '\\' && i + 1 < pattern.Length)
            {
                result.Append(c).Append(pattern[++i]);
            }
            else if (c == (is24Hour ? 'h' : 'H'))
            {
                while (i + 1 < pattern.Length && pattern[i + 1] == c) i++;
                result.Append(is24Hour ? "HH" : "h");
                changed = true;
            }
            else if (c != 't')
            {
                result.Append(c);
            }
        }

        if (!changed) return pattern;
        return is24Hour ? result.ToString().Trim() : result.ToString().Trim() + " tt";
    }
}
