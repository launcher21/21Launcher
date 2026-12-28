using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Launcher21.Tests;

public class LightEffectLocalizationTests
{
    private static readonly string DirectoryPath = Path.Combine(AppContext.BaseDirectory, "Localization");

    [Fact]
    public void EveryCustomEffectUsesItsLocalizedNameInThePicker()
    {
        string engine = File.ReadAllText(Path.Combine(DirectoryPath, "LightEffectEngine.txt"));
        string picker = File.ReadAllText(Path.Combine(DirectoryPath, "AppLayout.SettingValues.txt"));
        var enumMatch = Regex.Match(engine, @"public enum LightCustomEffect\s*\{(?<body>[^}]*)\}");
        Assert.True(enumMatch.Success);
        var effects = Regex.Matches(enumMatch.Groups["body"].Value, @"(\w+)\s*=\s*-\d+")
            .Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal).ToArray();
        var mapping = Regex.Matches(engine, @"LightCustomEffect\.(\w+)\s*=>\s*Resource\.String\.(EffectName\w+)")
            .Select(match => (Effect: match.Groups[1].Value, Resource: match.Groups[2].Value)).ToArray();
        var pickerEffects = Regex.Matches(picker, @"\(int\)LightCustomEffect\.(\w+),\s*LightEffectEngine\.GetEffectName\(LightCustomEffect\.(\w+)\)")
            .Select(match => (Id: match.Groups[1].Value, Name: match.Groups[2].Value)).ToArray();

        Assert.NotEmpty(effects);
        Assert.Equal(effects, mapping.Select(pair => pair.Effect).Order(StringComparer.Ordinal));
        Assert.Equal(effects, pickerEffects.Select(pair => pair.Id).Order(StringComparer.Ordinal));
        Assert.All(pickerEffects, pair => Assert.Equal(pair.Id, pair.Name));
        foreach (string language in new[] { "en", "de", "nl" })
        {
            var resources = XDocument.Load(Path.Combine(DirectoryPath, $"{language}.xml"))
                .Root!.Elements("string").ToDictionary(element => (string)element.Attribute("name")!, element => element.Value);
            Assert.All(mapping, pair => Assert.False(string.IsNullOrWhiteSpace(resources[pair.Resource])));
            Assert.False(string.IsNullOrWhiteSpace(resources["EffectNameNone"]));
        }
    }

    [Theory]
    [InlineData("en", "EffectNameRainbowCycle", "Rainbow Cycle")]
    [InlineData("de", "EffectNameRainbowCycle", "Regenbogenzyklus")]
    [InlineData("nl", "EffectNameRainbowCycle", "Regenboogcyclus")]
    [InlineData("en", "EffectNameFireflies", "Fireflies")]
    [InlineData("de", "EffectNameFireflies", "Glühwürmchen")]
    [InlineData("nl", "EffectNameFireflies", "Vuurvliegjes")]
    public void EffectNamesUseTheSelectedLanguage(string language, string key, string expected)
    {
        var document = XDocument.Load(Path.Combine(DirectoryPath, $"{language}.xml"));
        Assert.Equal(expected, document.Root!.Elements("string")
            .Single(element => (string?)element.Attribute("name") == key).Value);
    }
}
