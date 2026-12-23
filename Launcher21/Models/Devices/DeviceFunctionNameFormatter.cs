using System.Text.RegularExpressions;

namespace Launcher21.Models.Devices;

internal static partial class DeviceFunctionNameFormatter
{
    [GeneratedRegex(@"^(?<base>.*?)(?:\s+(?<num>\d+))?$")]
    private static partial Regex NumberSuffix();

    [GeneratedRegex(@"[\s_\-]+")]
    private static partial Regex Separators();

    internal static string Localize(string name, IReadOnlyDictionary<string, int> known, Func<int, string?> resolve)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        var match = NumberSuffix().Match(Separators().Replace(name.Trim(), " "));
        if (!known.TryGetValue(match.Groups["base"].Value, out int resource)) return name;
        string? text = resolve(resource);
        if (string.IsNullOrEmpty(text)) return name;
        return match.Groups["num"].Success ? $"{text} {match.Groups["num"].Value}" : text;
    }
}
