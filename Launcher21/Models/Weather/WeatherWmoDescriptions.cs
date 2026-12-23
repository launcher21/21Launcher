namespace Launcher21;

internal static class WeatherWmoDescriptions
{
    private static readonly int[] Codes =
    [
        0, 1, 2, 3, 45, 48, 51, 53, 55, 56, 57, 61, 63, 65,
        66, 67, 71, 73, 75, 77, 80, 81, 82, 85, 86, 95, 96, 99
    ];

    internal static int GetIndex(int code) => Array.IndexOf(Codes, code);
}
