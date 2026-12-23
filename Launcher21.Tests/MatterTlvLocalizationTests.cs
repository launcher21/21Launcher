using System.Globalization;
using System.Xml.Linq;
using Launcher21.Models.Devices.Matter;

namespace Launcher21.Tests;

public class MatterTlvLocalizationTests
{
    [Theory]
    [InlineData(MatterTlvMessage.NoOpenContainer, "MatterTlvNoOpenContainer")]
    [InlineData(MatterTlvMessage.UnsupportedTag, "MatterTlvUnsupportedTag")]
    [InlineData(MatterTlvMessage.WrongType, "MatterTlvWrongType")]
    [InlineData(MatterTlvMessage.UnknownElement, "MatterTlvUnknownElement")]
    [InlineData(MatterTlvMessage.UnclosedContainer, "MatterTlvUnclosedContainer")]
    [InlineData(MatterTlvMessage.TruncatedData, "MatterTlvTruncatedData")]
    [InlineData(MatterTlvMessage.EmptyData, "MatterTlvEmptyData")]
    [InlineData(MatterTlvMessage.MissingField, "MatterTlvMissingField")]
    public void EnglishResourceMatchesRuntimeFallback(int message, string key)
    {
        Assert.Equal(string.Format(CultureInfo.InvariantCulture, Resource("en", key), 25, 7),
            MatterTlvMessages.Format((MatterTlvMessage)message, 25, 7));
    }

    [Theory]
    [InlineData("en", "Unknown TLV element type 0x1F.", "TLV field 7 is missing.", "TLV element is Bool, expected UnsignedInt.")]
    [InlineData("de", "Unbekannter TLV-Elementtyp 0x1F.", "TLV-Feld 7 fehlt.", "TLV-Element ist Bool, erwartet UnsignedInt.")]
    public void TranslatedDetailsPreserveValues(string language, string unknown, string missing, string wrong)
    {
        Assert.Equal(unknown, string.Format(CultureInfo.InvariantCulture, Resource(language, "MatterTlvUnknownElement"), 0x1F));
        Assert.Equal(missing, string.Format(CultureInfo.InvariantCulture, Resource(language, "MatterTlvMissingField"), 7));
        Assert.Equal(wrong, string.Format(CultureInfo.InvariantCulture, Resource(language, "MatterTlvWrongType"), TlvType.Bool, TlvType.UnsignedInt));
    }

    [Fact]
    public void ReaderReportsActualInvalidInputs()
    {
        Assert.Equal("TLV data is empty.", Assert.Throws<InvalidDataException>(() => TlvNode.Parse([])).Message);
        Assert.Equal("TLV data is truncated.", Assert.Throws<InvalidDataException>(() => TlvNode.Parse([0x04])).Message);
        Assert.Equal("Unknown TLV element type 0x1F.", Assert.Throws<InvalidDataException>(() => TlvNode.Parse([0x1F])).Message);
        Assert.Equal("TLV container is not closed.", Assert.Throws<InvalidDataException>(() => TlvNode.Parse([0x15])).Message);
        Assert.Equal("TLV field 7 is missing.", Assert.Throws<InvalidDataException>(() => new TlvNode().Get(7)).Message);

        var reader = new TlvReader([0x08]);
        Assert.True(reader.Read());
        Assert.Equal("TLV element is Bool, expected UnsignedInt.", Assert.Throws<InvalidDataException>(() => reader.UnsignedValue).Message);

        var container = new TlvReader([0x15]);
        Assert.True(container.Read());
        Assert.Equal("TLV container is not closed.", Assert.Throws<InvalidDataException>(() => container.SkipContainer()).Message);
    }

    [Fact]
    public void WriterRetainsExceptionTypesAndDiagnostics()
    {
        var writer = new TlvWriter();
        Assert.Equal("No open TLV container.", Assert.Throws<InvalidOperationException>(() => writer.EndContainer()).Message);
        Assert.Equal("Tag type is not supported by the TLV writer.",
            Assert.Throws<NotSupportedException>(() => writer.PutNull(new TlvTag(TlvTagKind.Implicit, 1))).Message);
    }

    private static string Resource(string language, string key) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", $"{language}.xml"))
            .Root!.Elements("string").Single(element => (string?)element.Attribute("name") == key).Value;
}
