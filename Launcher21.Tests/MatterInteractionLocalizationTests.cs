using System.Globalization;
using System.Xml.Linq;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests;

public class MatterInteractionLocalizationTests
{
    [Theory]
    [InlineData(MatterInteractionMessage.SubscriptionRejected, "MatterInteractionSubscriptionRejected")]
    [InlineData(MatterInteractionMessage.UnexpectedResponse, "MatterInteractionUnexpectedResponse")]
    [InlineData(MatterInteractionMessage.TimedRequestRejected, "MatterInteractionTimedRequestRejected")]
    [InlineData(MatterInteractionMessage.EmptyInvokeResponse, "MatterInteractionEmptyInvokeResponse")]
    [InlineData(MatterInteractionMessage.CommandRejected, "MatterInteractionCommandRejected")]
    [InlineData(MatterInteractionMessage.EmptyReadResponse, "MatterInteractionEmptyReadResponse")]
    [InlineData(MatterInteractionMessage.AttributeUnreadable, "MatterInteractionAttributeUnreadable")]
    [InlineData(MatterInteractionMessage.AttributeWriteRejected, "MatterInteractionAttributeWriteRejected")]
    [InlineData(MatterInteractionMessage.DeviceStatus, "MatterInteractionDeviceStatus")]
    public void EnglishResourceMatchesRuntimeFallback(int message, string key)
    {
        var template = Resource("en", key);
        Assert.Equal(string.Format(CultureInfo.InvariantCulture, template, 0x99, 0x81),
            MatterInteractionMessages.Format((MatterInteractionMessage)message, 0x99, 0x81));
    }

    [Theory]
    [InlineData("en", "Command 0x99 rejected (status 0x81).")]
    [InlineData("de", "Befehl 0x99 abgelehnt (Status 0x81).")]
    public void RejectedCommandIncludesUnchangedCodes(string language, string expected) =>
        Assert.Equal(expected, string.Format(CultureInfo.InvariantCulture, Resource(language, "MatterInteractionCommandRejected"), 0x99, 0x81));

    [Theory]
    [InlineData("en", "Commissioning (PASE/certificates/CASE) with [::1]:5540")]
    [InlineData("de", "Commissioning (PASE/Zertifikate/CASE) mit [::1]:5540")]
    public void NetworkPhasePreservesAddress(string language, string expected) =>
        Assert.Equal(expected, string.Format(Resource(language, "MatterPhaseCommissioningNetwork"), "[::1]:5540"));

    private static string Resource(string language, string key) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", $"{language}.xml"))
            .Root!.Elements("string").Single(element => (string?)element.Attribute("name") == key).Value;
}
