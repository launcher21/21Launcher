using CodeHollow.FeedReader;
using CodeHollow.FeedReader.Feeds;

namespace Launcher21.Tests;

public class NewsImageExtractorTests
{
    [Fact]
    public void Rss20TagesschauStyleItemUsesImageInsteadOfArticleLink()
    {
        const string xml = """
            <rss version="2.0" xmlns:content="http://purl.org/rss/1.0/modules/content/">
              <channel><title>News</title><link>https://example.com</link><description>News</description>
                <item><title>Title</title><link>https://example.com/article.html</link><description>Summary</description>
                  <content:encoded><![CDATA[<p><a href="https://example.com/article.html"><img src="https://images.example.com/photo.jpg?width=1920&amp;quality=80" alt="News" /></a></p>]]></content:encoded>
                </item>
              </channel>
            </rss>
            """;
        var feed = FeedReader.ReadFromString(xml);
        var item = Assert.IsType<Rss20FeedItem>(Assert.Single(Assert.IsType<Rss20Feed>(feed.SpecificFeed).Items));

        Assert.Equal("https://images.example.com/photo.jpg?width=1920&quality=80",
            NewsImageExtractor.Select(item.Enclosure?.Url, item.Content, item.Description));
    }

    [Theory]
    [InlineData("<a href='https://example.com/article'>Article</a>", "")]
    [InlineData("<a href='https://example.com/article'><img src='https://example.com/image.jpg'></a>", "https://example.com/image.jpg")]
    [InlineData("<img alt='Photo' data-src='//example.com/image.jpg?x=1&amp;y=2'>", "https://example.com/image.jpg?x=1&y=2")]
    [InlineData("<media:thumbnail url='https://example.com/image.jpg'/>", "https://example.com/image.jpg")]
    [InlineData("<img src='https://example.com/logo.svg?v=1'><img src='https://example.com/photo.jpg'>", "https://example.com/photo.jpg")]
    [InlineData("<media:content url='https://example.com/video.m3u8?x=1'><img src='https://example.com/photo.jpg'>", "https://example.com/photo.jpg")]
    public void ExtractsOnlyUsableImageElements(string markup, string expected) =>
        Assert.Equal(expected, NewsImageExtractor.FindInMarkup(markup));

    [Fact]
    public void EmptyDescriptionFallsBackToContent() =>
        Assert.Equal("https://example.com/photo.jpg", NewsImageExtractor.FindInMarkup("No image", "<img src='https://example.com/photo.jpg'>"));

    [Theory]
    [InlineData("https://example.com/image.jpg", "https://example.com/image.jpg")]
    [InlineData("https://example.com/video.m3u8?token=x", "https://example.com/fallback.jpg")]
    [InlineData("", "https://example.com/fallback.jpg")]
    public void InvalidOrMissingEnclosureFallsBackToMarkup(string enclosure, string expected) =>
        Assert.Equal(expected, NewsImageExtractor.Select(enclosure, "<img src='https://example.com/fallback.jpg'>"));
}
