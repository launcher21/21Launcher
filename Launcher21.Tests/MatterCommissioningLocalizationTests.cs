using System.Globalization;
using System.Xml.Linq;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests;

public class MatterCommissioningLocalizationTests
{
    [Theory]
    [InlineData(MatterCommissioningMessage.DeviceNotFound, "MatterErrorDeviceNotFoundOperational")]
    [InlineData(MatterCommissioningMessage.AddNocEmpty, "MatterCommissionAddNocEmpty")]
    [InlineData(MatterCommissioningMessage.AddNocRejected, "MatterCommissionAddNocRejected")]
    [InlineData(MatterCommissioningMessage.CsrEmpty, "MatterCommissionCsrEmpty")]
    [InlineData(MatterCommissioningMessage.CsrNonceMismatch, "MatterCommissionCsrNonceMismatch")]
    [InlineData(MatterCommissioningMessage.CsrInvalidKey, "MatterCommissionCsrInvalidKey")]
    [InlineData(MatterCommissioningMessage.CsrInvalid, "MatterCommissionCsrInvalid")]
    [InlineData(MatterCommissioningMessage.WifiRejected, "MatterCommissionWifiRejected")]
    [InlineData(MatterCommissioningMessage.StepFailed, "MatterCommissionStepFailed")]
    public void EnglishResourcesMatchRuntimeFallback(int message, string key)
    {
        var expected = string.Format(CultureInfo.InvariantCulture, Resource("en", key), "AddNOC", 9);
        Assert.Equal(expected, MatterCommissioningMessages.Format((MatterCommissioningMessage)message, "AddNOC", 9));
    }

    [Theory]
    [InlineData("en", "AddNOC rejected (status code 9).", "ConnectNetwork failed (error code 7).")]
    [InlineData("de", "AddNOC abgelehnt (StatusCode 9).", "ConnectNetwork fehlgeschlagen (ErrorCode 7).")]
    public void ErrorDetailsRemainAvailable(string language, string expectedNoc, string expectedStep)
    {
        Assert.Equal(expectedNoc, string.Format(Resource(language, "MatterCommissionAddNocRejected"), 9));
        Assert.Equal(expectedStep, string.Format(Resource(language, "MatterCommissionStepFailed"), "ConnectNetwork", 7));
    }

    private static string Resource(string language, string key) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", $"{language}.xml"))
            .Root!.Elements("string").Single(element => (string?)element.Attribute("name") == key).Value;
}
