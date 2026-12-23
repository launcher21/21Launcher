using System.Globalization;
using System.Text.RegularExpressions;

namespace Launcher21;

internal static partial class RegionalNumericText
{
    [GeneratedRegex(@"^(?<number>[+-]?(?:\d+(?:\.\d+)?|\.\d+)(?:[eE][+-]?\d+)?)(?<unit>[^\d.,]*)$")]
    private static partial Regex NumericReading();

    internal static string FormatInvariant(string value, CultureInfo culture) =>
        value.Replace(".", culture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal);

    internal static string FormatSensorReading(string text, CultureInfo culture)
    {
        var match = NumericReading().Match(text);
        return match.Success ? FormatInvariant(match.Groups["number"].Value, culture) + match.Groups["unit"].Value : text;
    }
}
