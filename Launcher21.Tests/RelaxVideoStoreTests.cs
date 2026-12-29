using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Launcher21.Tests;

public sealed class RelaxVideoStoreTests : IDisposable
{
    private static readonly byte[] Content = [1, 2, 3, 4, 5];

    private readonly string _directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    private static string List(params string[] names) => "[" + string.Join(',', names.Select(name =>
        $$"""{"name":"{{name}}","size":{{Content.Length}},"sha256":"{{Convert.ToHexStringLower(SHA256.HashData(Content))}}"}""")) + "]";

    private RelaxVideoStore Store(Func<string, HttpResponseMessage> respond) =>
        new(_directory, new HttpClient(new FakeHandler(request => respond(request.RequestUri!.ToString()))));

    private static HttpResponseMessage Ok(byte[] content) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };

    private static HttpResponseMessage Serve(string url, byte[] video, params string[] names) =>
        Ok(url.EndsWith("videos.json", StringComparison.Ordinal) ? Encoding.UTF8.GetBytes(List(names)) : video);

    [Fact]
    public void Parse_ReadsTitlesAndRejectsUnsafeNames()
    {
        var videos = RelaxVideoStore.Parse("""
            [
              {"name":"video_beach","size":5,"sha256":"ab","titles":{"en":"Beach","de":"Strand"}},
              {"name":"camp-fire_2","size":5,"sha256":"ab","icon":"video_fireplace"},
              {"name":"../evil","size":5,"sha256":"ab"},
              {"name":"video_empty","size":0,"sha256":"ab"},
              {"name":"video_beach","size":6,"sha256":"cd"}
            ]
            """);

        Assert.Equal(["video_beach", "camp-fire_2"], videos.Select(video => video.Name));
        Assert.Equal("Strand", videos[0].Title("de"));
        Assert.Equal("Beach", videos[0].Title("it"));
        Assert.Equal("Camp Fire 2", videos[1].Title("de"));
        Assert.Equal("video_fireplace", videos[1].Icon);
    }

    [Fact]
    public async Task Refresh_CachesTheListAndDeletesRemovedVideos()
    {
        var token = TestContext.Current.CancellationToken;
        string[] offered = ["video_a", "video_b"];
        var store = Store(url => Serve(url, Content, offered));
        Assert.Null(store.Videos);

        await store.RefreshAsync(token);
        await store.DownloadAsync("video_a", token);
        await store.DownloadAsync("video_b", token);
        offered = ["video_b", "video_c"];
        await store.RefreshAsync(token);

        Assert.False(File.Exists(store.GetPath("video_a")));
        Assert.True(store.IsAvailable("video_b"));
        Assert.False(store.IsAvailable("video_c"));
        // A new instance (app restart) reads the cached list without a connection
        var offline = Store(_ => throw new HttpRequestException());
        Assert.Equal(["video_b", "video_c"], offline.Videos!.Select(video => video.Name));
        Assert.True(offline.IsAvailable("video_b"));
    }

    [Fact]
    public async Task Download_StoresTheVerifiedVideo()
    {
        var token = TestContext.Current.CancellationToken;
        var requests = new List<string>();
        var store = Store(url =>
        {
            requests.Add(url);
            return Serve(url, Content, "video_a");
        });
        await store.RefreshAsync(token);
        Assert.False(store.IsAvailable("video_a"));

        await store.DownloadAsync("video_a", token);

        Assert.True(store.IsAvailable("video_a"));
        Assert.Equal(["https://21launcher.de/videos/videos.json", "https://21launcher.de/videos/video_a.mp4"], requests);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, typeof(InvalidDataException))]
    [InlineData(HttpStatusCode.NotFound, typeof(HttpRequestException))]
    public async Task Download_LeavesNothingBehindOnFailure(HttpStatusCode status, Type expected)
    {
        var token = TestContext.Current.CancellationToken;
        var store = Store(url => url.EndsWith("videos.json", StringComparison.Ordinal)
            ? Serve(url, Content, "video_a")
            : new(status) { Content = new ByteArrayContent([9, 9]) });
        await store.RefreshAsync(token);

        await Assert.ThrowsAsync(expected, () => store.DownloadAsync("video_a", token));

        Assert.False(store.IsAvailable("video_a"));
        Assert.Equal([RelaxVideoStore.ListFile], Directory.GetFiles(_directory).Select(Path.GetFileName));
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
