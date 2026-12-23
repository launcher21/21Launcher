using System.Xml.Linq;

namespace Launcher21.Tests;

public class WeatherWmoDescriptionsTests
{
    [Fact]
    public void SupportedCodesMatchEnglishAndGermanDescriptions()
    {
        int[] codes = [0, 1, 2, 3, 45, 48, 51, 53, 55, 56, 57, 61, 63, 65, 66, 67, 71, 73, 75, 77, 80, 81, 82, 85, 86, 95, 96, 99];
        string[] english = ["Clear sky", "Mainly clear", "Partly cloudy", "Overcast", "Fog", "Depositing rime fog", "Light drizzle", "Moderate drizzle", "Heavy drizzle", "Light freezing drizzle", "Heavy freezing drizzle", "Light rain", "Moderate rain", "Heavy rain", "Light freezing rain", "Heavy freezing rain", "Light snowfall", "Moderate snowfall", "Heavy snowfall", "Snow grains", "Light rain showers", "Moderate rain showers", "Heavy rain showers", "Light snow showers", "Heavy snow showers", "Thunderstorm", "Thunderstorm with light hail", "Thunderstorm with heavy hail"];
        string[] german = ["Klarer Himmel", "Überwiegend klar", "Teilweise bewölkt", "Bedeckt", "Nebel", "Reifnebel", "Leichter Nieselregen", "Mäßiger Nieselregen", "Starker Nieselregen", "Leichter gefrierender Nieselregen", "Starker gefrierender Nieselregen", "Leichter Regen", "Mäßiger Regen", "Starker Regen", "Leichter gefrierender Regen", "Starker gefrierender Regen", "Leichter Schneefall", "Mäßiger Schneefall", "Starker Schneefall", "Schneekörner", "Leichte Regenschauer", "Mäßige Regenschauer", "Starke Regenschauer", "Leichte Schneeschauer", "Starke Schneeschauer", "Gewitter", "Gewitter mit leichtem Hagel", "Gewitter mit starkem Hagel"];
        var englishResources = Load("en");
        var germanResources = Load("de");

        Assert.Equal(codes.Length, englishResources.Length);
        Assert.Equal(codes.Length, germanResources.Length);
        for (int i = 0; i < codes.Length; i++)
        {
            int index = WeatherWmoDescriptions.GetIndex(codes[i]);
            Assert.InRange(index, 0, codes.Length - 1);
            Assert.Equal(english[i], englishResources[index]);
            Assert.Equal(german[i], germanResources[index]);
        }
        Assert.Equal(-1, WeatherWmoDescriptions.GetIndex(-1));
        Assert.Equal(-1, WeatherWmoDescriptions.GetIndex(100));
    }

    private static string[] Load(string language) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", $"weather-{language}.xml"))
            .Root!.Element("string-array")!.Elements("item").Select(item => item.Value).ToArray();
}
