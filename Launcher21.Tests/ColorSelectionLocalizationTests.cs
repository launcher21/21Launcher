using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Launcher21.Tests;

public class ColorSelectionLocalizationTests
{
    private static readonly string DirectoryPath = Path.Combine(AppContext.BaseDirectory, "Localization");
    private static readonly string Picker = File.ReadAllText(Path.Combine(DirectoryPath, "AppLayout.SettingValues.txt"));
    private static readonly Regex LocalizedItem = new(
        @"new SimpleSelectionBoxItem\((?<id>\d+), Android\.App\.Application\.Context\.GetString\(Resource\.String\.(?<resource>PickerColor\w+)\), ""(?<key>[^""]+)""");

    public static IEnumerable<object[]> ColorIdsAndLanguages()
    {
        foreach (var (palette, count) in new[] { ("Background", 162), ("Accent", 34), ("LED", 30) })
        {
            foreach (int id in Enumerable.Range(1, count))
            {
                foreach (string language in new[] { "en", "de", "nl", "fr" })
                    yield return [palette, id, language];
            }
        }
    }

    [Theory]
    [MemberData(nameof(ColorIdsAndLanguages))]
    public void EveryExistingColorIdHasAnExplicitLocalizedName(string palette, int id, string language)
    {
        var item = Assert.Single(LocalizedItem.Matches(GetMethod($"Get{palette}ColorSelectionBoxList")),
            match => int.Parse(match.Groups["id"].Value) == id);
        string resource = item.Groups["resource"].Value;
        Assert.Equal(item.Groups["key"].Value, resource["PickerColor".Length..].ToLowerInvariant());
        var resources = ReadResources(language);
        Assert.True(resources.TryGetValue(resource, out string? title), $"Missing {language} name for {palette} ID {id}");
        Assert.False(string.IsNullOrWhiteSpace(title));
    }

    [Theory]
    [InlineData("Background", 162, "1AFC0BC4F7F3E405C69ED6E5ECD2841EE6011F4FA1A42EDB6C4FF6F039FED6D2")]
    [InlineData("Accent", 34, "02A6E930CB07BD2468567CC2354CF9E000B2AF38205AD81F38A8FCBC4368EBF2")]
    [InlineData("LED", 30, "9986CEDF9E944DFC1F4290B73E58509E101525CDA23B9DA8CE9A67077846D669")]
    public void OnlyDisplayNamesChangeNotIdsKeysColorsOrderOrSelection(string palette, int count, string expectedFingerprint)
    {
        string method = GetMethod($"Get{palette}ColorSelectionBoxList");
        var items = LocalizedItem.Matches(method);
        Assert.Equal(Enumerable.Range(1, count), items.Select(match => int.Parse(match.Groups["id"].Value)));
        Assert.Equal(count, Regex.Matches(method, @"new SimpleSelectionBoxItem\(").Count);

        // Pre-localization method snapshots, with only the display-name argument masked.
        string normalized = Regex.Replace(method,
            @"(new SimpleSelectionBoxItem\(\d+, )Android\.App\.Application\.Context\.GetString\(Resource\.String\.PickerColor\w+\)",
            "$1<TITLE>");
        Assert.Equal(expectedFingerprint, Fingerprint(normalized));
    }

    [Fact]
    public void ManufacturerEffectNamesKeysAndPreviewUrlsRemainUnchanged()
    {
        Assert.Equal("DE66297E617D2BBEEC31E74B9AE2E8428AD4F2479500257F9741BA5E4954D03D",
            Fingerprint(GetMethod("GetWLEDEffectSelectionBoxList")));
    }

    [Fact]
    public void AllCatalogsContainExactlyTheResourcesUsedByAllThreePickers()
    {
        string[] used = new[] { "Background", "Accent", "LED" }
            .SelectMany(palette => LocalizedItem.Matches(GetMethod($"Get{palette}ColorSelectionBoxList")))
            .Select(match => match.Groups["resource"].Value).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(203, used.Length);
        foreach (string language in new[] { "en", "de", "nl", "fr" })
            Assert.Equal(used, ReadResources(language).Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("en", "88FBB371F7903AE1BD8F1E689CCD88B0614ED6C35A8744DE5B5842660ED190DA")]
    [InlineData("de", "F308BD48F2DC00C2AD78C38AB45CFDB3F170EC1CEA8732363DB1B5804BB9A41E")]
    [InlineData("nl", "F50CE92F1141BEC486795406FDB6CA98D9F039DA242B66AD959D906BBB9E29FA")]
    public void CatalogsPreserveEveryExplicitDisplayName(string language, string expectedFingerprint)
    {
        string catalog = string.Join("\n", ReadResources(language).OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={pair.Value}"));
        Assert.Equal(expectedFingerprint, Fingerprint(catalog));
    }

    [Theory]
    [InlineData("en", "PickerColorWhite", "White")]
    [InlineData("de", "PickerColorWhite", "Weiß")]
    [InlineData("en", "PickerColorFrenchLightGray", "French Light Gray")]
    [InlineData("de", "PickerColorFrenchLightGray", "Helles Französischgrau")]
    [InlineData("en", "PickerColorSunbleachedSand", "Sunbleached Sand")]
    [InlineData("de", "PickerColorSunbleachedSand", "Sonnengebleichter Sand")]
    [InlineData("en", "PickerColorNonPhotoBlue", "Non Photo Blue")]
    [InlineData("de", "PickerColorNonPhotoBlue", "Reproblau")]
    [InlineData("en", "PickerColorMidnightBlue", "Midnight Blue")]
    [InlineData("de", "PickerColorMidnightBlue", "Mitternachtsblau")]
    [InlineData("en", "PickerColorEveningSky", "Evening Sky")]
    [InlineData("de", "PickerColorEveningSky", "Abendhimmel")]
    [InlineData("en", "PickerColorFuchsia", "Fuchsia")]
    [InlineData("de", "PickerColorFuchsia", "Fuchsie")]
    [InlineData("en", "PickerColorRustflare", "Rustflare")]
    [InlineData("de", "PickerColorRustflare", "Rostglut")]
    [InlineData("en", "PickerColorCoolWhite", "Cool White")]
    [InlineData("de", "PickerColorCoolWhite", "Kaltweiß")]
    [InlineData("en", "PickerColorDaylightWhite", "Daylight White")]
    [InlineData("de", "PickerColorDaylightWhite", "Tageslichtweiß")]
    [InlineData("en", "PickerColorNeutralWhite", "Neutral White")]
    [InlineData("de", "PickerColorNeutralWhite", "Neutralweiß")]
    [InlineData("en", "PickerColorWarmWhite", "Warm White")]
    [InlineData("de", "PickerColorWarmWhite", "Warmweiß")]
    [InlineData("en", "PickerColorSoftWhite", "Soft White")]
    [InlineData("de", "PickerColorSoftWhite", "Sanftweiß")]
    [InlineData("en", "PickerColorUltraWarmWhite", "Ultra Warm White")]
    [InlineData("de", "PickerColorUltraWarmWhite", "Extrawarmweiß")]
    [InlineData("en", "PickerColorDeepPink", "Deep Pink")]
    [InlineData("de", "PickerColorDeepPink", "Kräftiges Rosa")]
    [InlineData("nl", "PickerColorWhite", "Wit")]
    [InlineData("nl", "PickerColorFrenchLightGray", "Licht Frans grijs")]
    [InlineData("nl", "PickerColorSunbleachedSand", "Door de zon gebleekt zand")]
    [InlineData("nl", "PickerColorNonPhotoBlue", "Reproblauw")]
    [InlineData("nl", "PickerColorMidnightBlue", "Middernachtblauw")]
    [InlineData("nl", "PickerColorEveningSky", "Avondhemel")]
    [InlineData("nl", "PickerColorFuchsia", "Fuchsia")]
    [InlineData("nl", "PickerColorRustflare", "Roestgloed")]
    [InlineData("nl", "PickerColorCoolWhite", "Koelwit")]
    [InlineData("nl", "PickerColorDaylightWhite", "Daglichtwit")]
    [InlineData("nl", "PickerColorNeutralWhite", "Neutraalwit")]
    [InlineData("nl", "PickerColorWarmWhite", "Warmwit")]
    [InlineData("nl", "PickerColorSoftWhite", "Zachtwit")]
    [InlineData("nl", "PickerColorUltraWarmWhite", "Extrawarmwit")]
    [InlineData("nl", "PickerColorDeepPink", "Dieproze")]
    [InlineData("nl", "PickerColorNyanza", "Nyanza")]
    [InlineData("nl", "PickerColorPantoneRed", "Pantone-rood")]
    [InlineData("fr", "PickerColorWhite", "Blanc")]
    [InlineData("fr", "PickerColorMidnightBlue", "Bleu nuit")]
    [InlineData("fr", "PickerColorWarmWhite", "Blanc chaud")]
    [InlineData("fr", "PickerColorPantoneRed", "Rouge Pantone")]
    public void ColorNamesUseTheSelectedLanguage(string language, string resource, string expected)
    {
        Assert.Equal(expected, ReadResources(language)[resource]);
    }

    private static string GetMethod(string name)
    {
        var match = Regex.Match(Picker, $@"(?s)public List<SimpleSelectionBoxItem> {name}.*?(?=        public |\z)");
        Assert.True(match.Success, $"Missing picker method {name}");
        return match.Value;
    }

    private static Dictionary<string, string> ReadResources(string language) =>
        XDocument.Load(Path.Combine(DirectoryPath, $"colors-{language}.xml")).Root!.Elements("string")
            .ToDictionary(element => (string)element.Attribute("name")!, element => element.Value);

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.Replace("\r\n", "\n"))));
}
