using System.Xml.Linq;

namespace Launcher21.Tests;

public class NewsTextFormatterTests
{
    [Theory]
    [InlineData("❌ Milan-Inter setbacks, R Fernández clause and Conceicao 👋? Today&#39;s news 🔥", "❌ Milan-Inter setbacks, R Fernández clause and Conceicao 👋? Today's news 🔥")]
    [InlineData("Today&amp;#39;s news", "Today's news")]
    [InlineData("Today&#x27;s &amp; tomorrow&#39;s news", "Today's & tomorrow's news")]
    [InlineData("A &quot;title&quot; &amp; more", "A \"title\" & more")]
    [InlineData("Score 1 < 2 > 0", "Score 1 < 2 > 0")]
    [InlineData("A &lt;tag&gt; title", "A <tag> title")]
    public void DecodesNewsTitlesWithoutRemovingText(string title, string expected)
    {
        Assert.Equal(expected, NewsTextFormatter.FormatTitle(title));
    }

    [Fact]
    public void AtomSummaryFromVergeDisplaysEllipsis()
    {
        var entry = XElement.Parse("""
            <entry xmlns="http://www.w3.org/2005/Atom">
              <summary type="html"><![CDATA[The lawsuit says Roblox's advertised safety protections, like chat filters and COPPA compliance, [&#8230;]]]></summary>
            </entry>
            """);
        string summary = entry.Element(XName.Get("summary", "http://www.w3.org/2005/Atom"))!.Value;

        Assert.Equal("The lawsuit says Roblox's advertised safety protections, like chat filters and COPPA compliance, […]", NewsTextFormatter.FormatContent(summary));
    }

    [Theory]
    [InlineData("A [&#8230;]", "A […]")]
    [InlineData("A [&#x2026;]", "A […]")]
    [InlineData("A [&hellip;]", "A […]")]
    [InlineData("A [&amp;#8230;]", "A […]")]
    [InlineData("A [&amp;#x2026;]", "A […]")]
    [InlineData("A [&amp;hellip;]", "A […]")]
    [InlineData("A &copy; &#x1F600;", "A © 😀")]
    [InlineData("<p>First<br />second &amp; third</p><script>hidden</script>", "First\nsecond & third")]
    [InlineData("A &lt; B &amp; C &gt; D", "A < B & C > D")]
    [InlineData("A &lt;tag&gt; remains text", "A <tag> remains text")]
    [InlineData("<img src=\"https://chip.de/image.jpg\"> News", "News")]
    public void FormatsFeedContent(string input, string expected)
    {
        Assert.Equal(expected, NewsTextFormatter.FormatContent(input));
    }

    [Fact]
    public void DecodesBeforeCheckingContentLength()
    {
        string input = string.Concat(Enumerable.Repeat("&#8230;", 500));

        Assert.Equal(new string('…', 500), NewsTextFormatter.FormatContent(input));
    }

    [Fact]
    public void TruncatesLongContentAtWordBoundary()
    {
        string input = new string('a', 490) + " " + new string('b', 20);

        Assert.Equal(new string('a', 490) + "...", NewsTextFormatter.FormatContent(input));
    }

    [Fact]
    public void DoesNotSplitSupplementaryCharacterWhenTruncating()
    {
        string input = new string('a', 499) + "😀b";

        Assert.Equal(new string('a', 499) + "...", NewsTextFormatter.FormatContent(input));
    }
}
