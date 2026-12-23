using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Launcher21.Tests;

public class DeviceTypeLocalizationTests
{
    private static readonly string DirectoryPath = Path.Combine(AppContext.BaseDirectory, "Localization");

    [Fact]
    public void EveryKnownDeviceTypeHasAResourceInBothLanguages()
    {
        string models = File.ReadAllText(Path.Combine(DirectoryPath, "DevicesModels.txt"));
        string mapping = File.ReadAllText(Path.Combine(DirectoryPath, "DeviceTypeNames.txt"));
        var enumMatch = Regex.Match(models, @"public enum DeviceType\s*\{(?<body>[^}]*)\}");
        Assert.True(enumMatch.Success);
        string body = Regex.Replace(enumMatch.Groups["body"].Value, @"//[^\r\n]*", "");
        var types = body.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(type => type != "Unknown").Order(StringComparer.Ordinal).ToArray();
        var pairs = Regex.Matches(mapping, @"DeviceType\.(\w+)\s*=>\s*Resource\.String\.(\w+)")
            .Select(match => (Type: match.Groups[1].Value, Resource: match.Groups[2].Value)).ToArray();

        Assert.Equal(types, pairs.Select(pair => pair.Type).Order(StringComparer.Ordinal));
        foreach (string language in new[] { "en", "de" })
        {
            var names = XDocument.Load(Path.Combine(DirectoryPath, $"{language}.xml"))
                .Root!.Elements("string").Select(element => (string)element.Attribute("name")!).ToHashSet();
            Assert.All(pairs, pair => Assert.Contains(pair.Resource, names));
        }
        Assert.Contains("_ => Resource.String.DeviceTypeUnknown", mapping);
    }

    [Theory]
    [InlineData("en", "DeviceTypeTemperatureSensor", "Temperature sensor")]
    [InlineData("de", "DeviceTypeTemperatureSensor", "Temperatursensor")]
    [InlineData("en", "MatterTypeCover", "Blind/shutter")]
    [InlineData("de", "MatterTypeCover", "Rollladen/Jalousie")]
    [InlineData("en", "DeviceTypeUnknown", "Unknown")]
    [InlineData("de", "DeviceTypeUnknown", "Unbekannt")]
    public void RepresentativeDeviceTypeNamesAreTranslated(string language, string key, string expected)
    {
        var document = XDocument.Load(Path.Combine(DirectoryPath, $"{language}.xml"));
        Assert.Equal(expected, document.Root!.Elements("string")
            .Single(element => (string?)element.Attribute("name") == key).Value);
    }
}
