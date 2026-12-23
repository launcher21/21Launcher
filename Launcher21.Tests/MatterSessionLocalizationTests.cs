using System.Globalization;
using System.Xml.Linq;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests;

public class MatterSessionLocalizationTests
{
    [Theory]
    [InlineData(MatterSessionMessage.InvalidParameters, "MatterSessionInvalidParameters")]
    [InlineData(MatterSessionMessage.InvalidPakePoint, "MatterSessionInvalidPakePoint")]
    [InlineData(MatterSessionMessage.InvalidConfirmation, "MatterSessionInvalidConfirmation")]
    [InlineData(MatterSessionMessage.PaseRejected, "MatterSessionPaseRejected")]
    [InlineData(MatterSessionMessage.Timeout, "MatterSessionTimeout")]
    [InlineData(MatterSessionMessage.HandshakeAborted, "MatterSessionHandshakeAborted")]
    [InlineData(MatterSessionMessage.UnexpectedMessage, "MatterSessionUnexpectedMessage")]
    [InlineData(MatterSessionMessage.InvalidSigmaKey, "MatterSessionInvalidSigmaKey")]
    [InlineData(MatterSessionMessage.SigmaDecryptFailed, "MatterSessionSigmaDecryptFailed")]
    [InlineData(MatterSessionMessage.CertificateMismatch, "MatterSessionCertificateMismatch")]
    [InlineData(MatterSessionMessage.InvalidSignature, "MatterSessionInvalidSignature")]
    [InlineData(MatterSessionMessage.CaseRejected, "MatterSessionCaseRejected")]
    public void EnglishResourcesMatchRuntimeFallback(int message, string key)
    {
        var expected = string.Format(CultureInfo.InvariantCulture, Resource("en", key), 0x31, "No response");
        Assert.Equal(expected, MatterSessionMessages.Format((MatterSessionMessage)message, 0x31, "No response"));
    }

    [Theory]
    [InlineData("en", "Secure session (waiting for opcode 0x31): No response")]
    [InlineData("de", "Sichere Sitzung (warte auf Opcode 0x31): No response")]
    public void TimeoutIncludesOpcodeAndOriginalDetails(string language, string expected) =>
        Assert.Equal(expected, string.Format(Resource(language, "MatterSessionTimeout"), 0x31, "No response"));

    private static string Resource(string language, string key) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", $"{language}.xml"))
            .Root!.Elements("string").Single(element => (string?)element.Attribute("name") == key).Value;
}
