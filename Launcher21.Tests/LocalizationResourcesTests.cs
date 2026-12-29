using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Launcher21.Tests;

public class LocalizationResourcesTests
{
    private static Dictionary<string, XElement> Load(string language) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", $"{language}.xml"))
            .Root!.Elements("string")
            .ToDictionary(element => (string)element.Attribute("name")!, StringComparer.Ordinal);

    [Fact]
    public void FrenchTranslations_UseKnownKeysAndMatchingFormatting()
    {
        var english = Load("en");
        var french = Load("fr");
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), french.Keys.Order(StringComparer.Ordinal));
        const string pattern = @"%\d+\$[a-zA-Z]|%[a-zA-Z]|%%|\{\d+[^}]*\}|\\n|#\d+";
        foreach (var (key, translated) in french)
        {
            Assert.True(english.TryGetValue(key, out var source), $"Unknown French resource: {key}");
            Assert.False(string.IsNullOrWhiteSpace(translated.Value), $"Empty French resource: {key}");
            Assert.Equal(Regex.Matches(source!.Value, pattern).Select(match => match.Value).Order(StringComparer.Ordinal),
                Regex.Matches(translated.Value, pattern).Select(match => match.Value).Order(StringComparer.Ordinal));
            Assert.Equal(source.Attributes().OrderBy(attribute => attribute.Name.ToString()).Select(attribute => attribute.ToString()),
                translated.Attributes().OrderBy(attribute => attribute.Name.ToString()).Select(attribute => attribute.ToString()));
            Assert.Equal(source.Descendants().Select(element => element.Name.ToString()).Order(StringComparer.Ordinal),
                translated.Descendants().Select(element => element.Name.ToString()).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void DutchTranslations_UseKnownKeysAndMatchingPlaceholders()
    {
        var english = Load("en");
        var dutch = Load("nl");
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), dutch.Keys.Order(StringComparer.Ordinal));
        const string pattern = @"%\d+\$[a-zA-Z]|%[a-zA-Z]|%%|\{\d+[^}]*\}|\\n|#\d+";
        foreach (var (key, translated) in dutch)
        {
            Assert.True(english.TryGetValue(key, out var source), $"Unknown Dutch resource: {key}");
            Assert.False(string.IsNullOrWhiteSpace(translated.Value), $"Empty Dutch resource: {key}");
            var expected = Regex.Matches(source!.Value, pattern).Select(match => match.Value).Order(StringComparer.Ordinal);
            var actual = Regex.Matches(translated.Value, pattern).Select(match => match.Value).Order(StringComparer.Ordinal);
            Assert.True(expected.SequenceEqual(actual), $"Dutch placeholder mismatch: {key}");
            Assert.True(source.Attributes().OrderBy(attribute => attribute.Name.ToString()).Select(attribute => attribute.ToString())
                .SequenceEqual(translated.Attributes().OrderBy(attribute => attribute.Name.ToString()).Select(attribute => attribute.ToString())),
                $"Dutch attribute mismatch: {key}");
            Assert.True(source.Descendants().Select(element => element.Name.ToString()).Order(StringComparer.Ordinal)
                .SequenceEqual(translated.Descendants().Select(element => element.Name.ToString()).Order(StringComparer.Ordinal)),
                $"Dutch markup mismatch: {key}");
        }
    }

    [Fact]
    public void FrenchLegalTexts_FormatWithConditionalPrivacySections()
    {
        var french = Load("fr");
        string google = french["AboutDatenschutzGoogleServices"].Value;
        string donations = french["AboutDatenschutzDonationPlay"].Value + " " + french["AboutDatenschutzDonationPayPal"].Value;
        string privacy = string.Format(french["AboutDatenschutzText"].Value, "21Launcher", google, donations);
        string safety = french["SafetyNoticeText"].Value;
        string notice = string.Format(french["AboutImpressumText"].Value, "21Launcher", safety);

        Assert.Contains(safety, notice);
        Assert.Contains("Politique de confidentialité", privacy);
        Assert.Contains("21Launcher", privacy);
        Assert.Contains(google, privacy);
        Assert.Contains(donations, privacy);
        Assert.Contains("Mentions légales", notice);
        Assert.Contains("21Launcher", notice);
        Assert.Contains("https://policies.google.com/privacy", google);
        Assert.Contains("https://www.paypal.com/fr/legalhub/privacy-full", donations);
    }

    [Theory]
    [InlineData("MapStyleNight", "Nuit")]
    [InlineData("SensorWarningInvalidNumber", "Saisissez un nombre valide pour le seuil du capteur.")]
    [InlineData("MatterCommissionErrorInvalidCode", "Phase : {0}\\nCode non valide.")]
    [InlineData("DeviceLogStarted", "Journal démarré : source %1$s, %2$s, %3$s")]
    [InlineData("eventChristmasDay", "Noël")]
    [InlineData("VacuumDocked", "Sur la station")]
    public void FrenchResources_ResolveToFrench(string key, string expected) =>
        Assert.Equal(expected, Load("fr")[key].Value);

    [Fact]
    public void FrenchCalendarBirthdayAndAnniversaryKeywords_AreDistinct()
    {
        var french = Load("fr");
        Assert.NotEqual(french["eventBirthday"].Value, french["eventAnniversary"].Value);
    }

    [Fact]
    public void DutchLegalTexts_FormatWithConditionalPrivacySections()
    {
        var dutch = Load("nl");
        string google = dutch["AboutDatenschutzGoogleServices"].Value;
        string donations = dutch["AboutDatenschutzDonationPlay"].Value + " " + dutch["AboutDatenschutzDonationPayPal"].Value;
        string privacy = string.Format(dutch["AboutDatenschutzText"].Value, "21Launcher", google, donations);
        string safety = dutch["SafetyNoticeText"].Value;
        string notice = string.Format(dutch["AboutImpressumText"].Value, "21Launcher", safety);

        Assert.Contains(safety, notice);
        Assert.Contains("Privacyverklaring", privacy);
        Assert.Contains("21Launcher", privacy);
        Assert.Contains(google, privacy);
        Assert.Contains(donations, privacy);
        Assert.Contains("Colofon", notice);
        Assert.Contains("21Launcher", notice);
        Assert.Contains("https://policies.google.com/privacy", google);
        Assert.Contains("https://www.paypal.com/nl/legalhub/privacy-full", donations);
    }

    [Theory]
    [InlineData("Off")]
    [InlineData("Closed")]
    [InlineData("Dry")]
    [InlineData("Clear")]
    [InlineData("Quiet")]
    public void FrenchInactiveSensorLabels_AreRecognizedAfterLanguageChange(string key)
    {
        string value = Load("fr")[key].Value;
        Assert.True(BinarySensorState.TryGetKnownState(value, out bool active));
        Assert.False(active);
    }

    [Fact]
    public void DutchDeviceLogResources_AreComplete()
    {
        var english = Load("en");
        var dutch = Load("nl");
        var logKeys = english.Keys.Where(key => key.StartsWith("DeviceLog", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(logKeys);
        Assert.All(logKeys, key => Assert.True(dutch.ContainsKey(key), $"Missing Dutch resource: {key}"));
    }

    [Theory]
    [InlineData("Off")]
    [InlineData("Closed")]
    [InlineData("Dry")]
    [InlineData("Clear")]
    [InlineData("Quiet")]
    public void DutchInactiveSensorLabels_AreRecognizedAfterLanguageChange(string key)
    {
        string value = Load("nl")[key].Value;
        Assert.True(BinarySensorState.TryGetKnownState(value, out bool active));
        Assert.False(active);
    }

    [Fact]
    public void DutchCalendarEventKeywords_AreComplete()
    {
        var english = Load("en");
        var dutch = Load("nl");
        var keys = english.Keys.Where(key => key.StartsWith("event", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(keys);
        Assert.All(keys, key => Assert.True(dutch.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value.Value),
            $"Missing Dutch calendar keyword: {key}"));
    }

    [Theory]
    [InlineData("MatterPhase")]
    [InlineData("MatterCommission")]
    [InlineData("MatterSession")]
    [InlineData("MatterTlv")]
    [InlineData("MatterInteraction")]
    [InlineData("MatterDiagnostic")]
    [InlineData("MatterType")]
    public void DutchMatterResources_AreCompleteForTranslatedGroups(string prefix)
    {
        var english = Load("en");
        var dutch = Load("nl");
        var keys = english.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(keys);
        Assert.All(keys, key => Assert.True(dutch.ContainsKey(key), $"Missing Dutch resource: {key}"));
    }

    [Theory]
    [InlineData("MapStyleNight", "Nacht")]
    [InlineData("DeviceOverviewLoadError", "Fout bij het laden van het apparatenoverzicht")]
    [InlineData("HueCloudErrorAuthorizationRejected", "Autorisatie geweigerd: {0}")]
    [InlineData("SensorWarningInvalidNumber", "Voer een geldig getal in voor de sensorgrenswaarde.")]
    [InlineData("DeviceLogStarted", "Logboek gestart: bron %1$s, %2$s, %3$s")]
    [InlineData("DeviceLogMatterPoll", "Matter opvragen: hoofdwaarde=%1$s, %2$s")]
    [InlineData("DeviceLogGatewayNoDataCloud", "Gateway meldt geen gegevens: opvragen via de cloud")]
    [InlineData("SensorNameBatteryAndConnection", "Batterij/verbinding")]
    [InlineData("MatterCommissionErrorInvalidCode", "Fase: {0}\\nOngeldige code.")]
    [InlineData("MatterInteractionCommandRejected", "Opdracht 0x{0:X} geweigerd (status 0x{1:X2}).")]
    [InlineData("MatterTypeWaterLeakSensor", "Waterleksensor")]
    [InlineData("MatterBleDisconnected", "Bluetooth-verbinding verbroken.")]
    [InlineData("eventBirthday", "Verjaardag")]
    [InlineData("eventChristmasEve", "Kerstavond")]
    [InlineData("eventMothersDay", "Moederdag")]
    [InlineData("eventFirstAdvent", "Eerste advent")]
    [InlineData("On", "Aan")]
    [InlineData("Wet", "Nat")]
    [InlineData("Smoke", "Rook")]
    [InlineData("AlarmArmedAway", "Ingeschakeld: afwezig")]
    [InlineData("VacuumDocked", "In het laadstation")]
    [InlineData("Slideshow", "Diavoorstelling")]
    [InlineData("AlarmSnooze", "Sluimeren")]
    [InlineData("MatterStatusPairing", "Koppelen")]
    [InlineData("AboutTransitousName", "Transitous (routeplanning voor openbaar vervoer)")]
    [InlineData("AboutOpenMeteoLicense", "CC BY 4.0 (gegevens), API gratis voor niet-commercieel gebruik")]
    public void DutchResources_ResolveToDutch(string key, string expected) =>
        Assert.Equal(expected, Load("nl")[key].Value);

    [Fact]
    public void EnglishDefaultAndGerman_HaveSameKeysAndFormatting()
    {
        var english = Load("en");
        var german = Load("de");

        Assert.Equal(german.Keys.Order(StringComparer.Ordinal), english.Keys.Order(StringComparer.Ordinal));
        const string pattern = @"%\d+\$[a-zA-Z]|%[a-zA-Z]|%%|\{\d+[^}]*\}|\\n|#\d+";
        foreach (var (key, source) in german)
        {
            var translated = english[key];
            var expected = Regex.Matches(source.Value, pattern).Select(match => match.Value).Order(StringComparer.Ordinal);
            var actual = Regex.Matches(translated.Value, pattern).Select(match => match.Value).Order(StringComparer.Ordinal);
            Assert.True(expected.SequenceEqual(actual), $"Placeholder mismatch: {key}");
            Assert.True(source.Attributes().OrderBy(attribute => attribute.Name.ToString()).Select(attribute => attribute.ToString())
                .SequenceEqual(translated.Attributes().OrderBy(attribute => attribute.Name.ToString()).Select(attribute => attribute.ToString())),
                $"Attribute mismatch: {key}");
            Assert.True(source.Descendants().Select(element => element.Name.ToString()).Order(StringComparer.Ordinal)
                .SequenceEqual(translated.Descendants().Select(element => element.Name.ToString()).Order(StringComparer.Ordinal)),
                $"Markup mismatch: {key}");
        }
    }

    [Theory]
    [InlineData("WelcomeTitle", "Welcome!")]
    [InlineData("Open", "Open")]
    [InlineData("Closed", "Closed")]
    [InlineData("AlarmChannelDescription", "21Launcher alarms and timers")]
    [InlineData("DeviceOverviewLoadError", "Error loading device overview")]
    [InlineData("eventBirthday", "Birthday")]
    [InlineData("AboutTransitousName", "Transitous (public transit routing)")]
    [InlineData("AboutOpenMeteoLicense", "CC BY 4.0 (data), API free for non-commercial use")]
    [InlineData("HueCloudErrorBrowserTimeout", "No response from the browser (timed out)")]
    [InlineData("HueCloudErrorAuthorizationRejected", "Authorization rejected: {0}")]
    [InlineData("HueCloudErrorLinkBridge", "Link bridge: {0}: {1}")]
    [InlineData("MapStyleNight", "Night")]
    [InlineData("MapStyleDarkBlue", "Dark Blue")]
    [InlineData("MapStyleReduced", "Reduced")]
    [InlineData("RadioAllStations", "All stations")]
    [InlineData("RadioAutoPlaybackChannel", "Android Auto playback")]
    [InlineData("LayoutFavorites", "Favorites")]
    [InlineData("LayoutLoading", "Loading…")]
    [InlineData("HaBrowserLoginSuccess", "Sign-in successful. You can return to the app.")]
    [InlineData("HaBrowserLoginFailed", "Sign-in failed.")]
    [InlineData("DeviceLogStarted", "Log started: source %1$s, %2$s, %3$s")]
    [InlineData("DeviceLogStateUnknown", "state unknown")]
    [InlineData("DeviceLogValue", "value %1$s")]
    [InlineData("DeviceLogPoll", "Poll %1$s: %2$s, on=%3$s")]
    [InlineData("DeviceLogPollFailed", "Poll %1$s failed: %2$s %3$s")]
    [InlineData("DeviceLogGatewayNotFound", "Local: device not found on any gateway")]
    [InlineData("DeviceLogGatewayValues", "Local via gateway %1$s: %2$s")]
    [InlineData("DeviceLogNoResponse", "Local: no response (device asleep or unreachable)")]
    [InlineData("SensorNameConnection", "Connection")]
    [InlineData("SensorNameBatteryAndConnection", "Battery/Connection")]
    [InlineData("DeviceLogCloudValues", "Cloud (%1$s) reports: %2$s")]
    [InlineData("DeviceLogGatewayNoDataCloud", "Gateway reports no data: polling via cloud")]
    [InlineData("DeviceLogSwitchBotStatus", "SwitchBot poll: statusCode %1$s, state unchanged")]
    [InlineData("DeviceLogMatterPoll", "Matter poll: main value=%1$s, %2$s")]
    [InlineData("DeviceLogGatewayWebSocket", "Gateway WebSocket report: %1$s")]
    [InlineData("WeekDayMonShort", "Mon")]
    [InlineData("WeekDayTueShort", "Tue")]
    [InlineData("WeekDayWedShort", "Wed")]
    [InlineData("WeekDayThuShort", "Thu")]
    [InlineData("WeekDayFriShort", "Fri")]
    [InlineData("WeekDaySatShort", "Sat")]
    [InlineData("WeekDaySunShort", "Sun")]
    [InlineData("DeviceWifiSsid", "Wi-Fi: %1$s")]
    [InlineData("MatterBleDisconnected", "Bluetooth connection disconnected.")]
    [InlineData("MatterErrorMissingAddress", "Device address unavailable.")]
    [InlineData("MatterErrorNoResponse", "No response from the Matter device.")]
    [InlineData("MatterErrorNoAcknowledgement", "Matter device did not acknowledge the message (MRP).")]
    [InlineData("MatterErrorSendFailed", "Failed to send the Matter message.")]
    [InlineData("MatterPhaseCommissioningNetwork", "Commissioning (PASE/certificates/CASE) with {0}")]
    [InlineData("MatterInteractionCommandRejected", "Command 0x{0:X} rejected (status 0x{1:X2}).")]
    [InlineData("MatterInteractionEmptyReadResponse", "No response to read request.")]
    public void DefaultResources_ResolveToEnglish(string key, string expected) =>
        Assert.Equal(expected, Load("en")[key].Value);

    [Theory]
    [InlineData("MapStyleNight", "Nacht")]
    [InlineData("MapStyleDarkBlue", "Dunkelblau")]
    [InlineData("MapStyleReduced", "Reduziert")]
    [InlineData("MapStyleSatellite", "Satellit")]
    public void MapStyles_ResolveToGerman(string key, string expected) =>
        Assert.Equal(expected, Load("de")[key].Value);

    [Theory]
    [InlineData("RadioAllStations", "Alle Sender")]
    [InlineData("RadioAutoPlaybackChannel", "Android Auto Wiedergabe")]
    [InlineData("LayoutFavorites", "Favoriten")]
    [InlineData("LayoutLoading", "Wird geladen…")]
    [InlineData("AlarmChannelDescription", "21Launcher-Wecker und -Timer")]
    [InlineData("AlarmNoteTitle", "21Launcher-Wecker")]
    [InlineData("AlarmNoteDesc", "Zum Ausschalten tippen…")]
    [InlineData("DeviceOverviewLoadError", "Fehler beim Laden der Geräteübersicht")]
    [InlineData("navigation_drawer_open", "Navigationsmenü öffnen")]
    [InlineData("navigation_drawer_close", "Navigationsmenü schließen")]
    [InlineData("HaBrowserLoginSuccess", "Anmeldung erfolgreich. Du kannst zur App zurückkehren.")]
    [InlineData("HaBrowserLoginFailed", "Anmeldung fehlgeschlagen.")]
    [InlineData("DeviceLogStarted", "Log gestartet: Quelle %1$s, %2$s, %3$s")]
    [InlineData("DeviceLogStateUnknown", "Zustand unbekannt")]
    [InlineData("DeviceLogValue", "Wert %1$s")]
    [InlineData("SensorNameConnection", "Verbindung")]
    [InlineData("SensorNameBatteryAndConnection", "Batterie/Verbindung")]
    [InlineData("DeviceLogCloudValues", "Cloud (%1$s) liefert: %2$s")]
    [InlineData("DeviceLogGatewayNoDataCloud", "Gateway liefert nichts: Abfrage über Cloud")]
    [InlineData("DeviceLogSwitchBotStatus", "Abfrage SwitchBot: statusCode %1$s, Status unverändert")]
    [InlineData("DeviceLogMatterPoll", "Matter-Abfrage: Hauptwert=%1$s, %2$s")]
    [InlineData("DeviceLogGatewayWebSocket", "WebSocket-Meldung vom Gateway: %1$s")]
    [InlineData("WeekDayMonShort", "Mo")]
    [InlineData("WeekDayTueShort", "Di")]
    [InlineData("WeekDayWedShort", "Mi")]
    [InlineData("WeekDayThuShort", "Do")]
    [InlineData("WeekDayFriShort", "Fr")]
    [InlineData("WeekDaySatShort", "Sa")]
    [InlineData("WeekDaySunShort", "So")]
    [InlineData("DeviceWifiSsid", "WLAN: %1$s")]
    [InlineData("MatterBleDisconnected", "Bluetooth-Verbindung getrennt.")]
    [InlineData("MatterErrorMissingAddress", "Keine Geräteadresse verfügbar.")]
    [InlineData("MatterErrorNoResponse", "Keine Antwort des Matter-Geräts.")]
    [InlineData("MatterErrorNoAcknowledgement", "Matter-Gerät bestätigt die Nachricht nicht (MRP).")]
    [InlineData("MatterErrorSendFailed", "Senden der Matter-Nachricht fehlgeschlagen.")]
    [InlineData("MatterPhaseCommissioningNetwork", "Commissioning (PASE/Zertifikate/CASE) mit {0}")]
    [InlineData("MatterInteractionCommandRejected", "Befehl 0x{0:X} abgelehnt (Status 0x{1:X2}).")]
    [InlineData("MatterInteractionEmptyReadResponse", "Keine Antwort auf Leseanfrage.")]
    public void RadioNavigation_ResolvesToGerman(string key, string expected) =>
        Assert.Equal(expected, Load("de")[key].Value);

    [Theory]
    [InlineData("en", "HueCloudErrorAuthorizationRejected", "Authorization rejected: access_denied")]
    [InlineData("de", "HueCloudErrorAuthorizationRejected", "Autorisierung abgelehnt: access_denied")]
    [InlineData("en", "HueCloudErrorCreateUser", "Create user: access_denied")]
    [InlineData("de", "HueCloudErrorCreateUser", "Benutzer anlegen: access_denied")]
    public void HueCloudErrors_IncludeProviderDetails(string language, string key, string expected) =>
        Assert.Equal(expected, string.Format(Load(language)[key].Value, "access_denied"));

    [Theory]
    [InlineData("en", "Link bridge: HttpRequestException: connection failed")]
    [InlineData("de", "Bridge verknüpfen: HttpRequestException: connection failed")]
    public void HueCloudBridgeErrors_IncludeExceptionDetails(string language, string expected) =>
        Assert.Equal(expected, string.Format(Load(language)["HueCloudErrorLinkBridge"].Value, "HttpRequestException", "connection failed"));
}
