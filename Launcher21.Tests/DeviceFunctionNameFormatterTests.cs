using Launcher21.Models.Devices;

namespace Launcher21.Tests;

public class DeviceFunctionNameFormatterTests
{
    private static readonly IReadOnlyDictionary<string, int> Known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["siren"] = 1,
        ["motion detection"] = 2
    };

    [Fact]
    public void SameNameUsesCurrentResourceOnEveryCall()
    {
        string resource = "Siren";
        string? Resolve(int id) => id == 1 ? resource : null;

        Assert.Equal("Siren 2", DeviceFunctionNameFormatter.Localize("siren 2", Known, Resolve));
        resource = "Sirene";
        Assert.Equal("Sirene 2", DeviceFunctionNameFormatter.Localize("siren 2", Known, Resolve));
    }

    [Theory]
    [InlineData("MOTION_detection-2", "Motion detection 2")]
    [InlineData("  siren  ", "Siren")]
    [InlineData("Unknown_name 2", "Unknown_name 2")]
    [InlineData(" ", " ")]
    public void MatchesKnownNamesButPreservesUnknownInput(string input, string expected)
    {
        string? Resolve(int id) => id == 1 ? "Siren" : id == 2 ? "Motion detection" : null;
        Assert.Equal(expected, DeviceFunctionNameFormatter.Localize(input, Known, Resolve));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void MissingTranslationPreservesOriginalName(string? translation) =>
        Assert.Equal("SIREN-2", DeviceFunctionNameFormatter.Localize("SIREN-2", Known, _ => translation));
}
