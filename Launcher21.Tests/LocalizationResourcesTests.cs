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
