using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Launcher21;

/// <summary>
/// Relax videos are not part of the app package. The website publishes the list of available videos;
/// each one is downloaded on first use, verified against its checksum and kept on the device.
/// </summary>
public sealed partial class RelaxVideoStore(string directory, HttpClient http)
{
    public const string BaseUrl = "https://21launcher.de/videos/";
    public const string ListFile = "videos.json";

    public sealed record Video(string Name, long Size, string Sha256, string? Icon = null,
        Dictionary<string, string>? Titles = null)
    {
        public string Title(string language)
        {
            if (Titles is not null && (Titles.TryGetValue(language, out var title) || Titles.TryGetValue("en", out title)))
                return title;

            var words = (Name.StartsWith("video_", StringComparison.OrdinalIgnoreCase) ? Name[6..] : Name)
                .Split(['_', '-'], StringSplitOptions.RemoveEmptyEntries);
            return string.Join(' ', words.Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private IReadOnlyList<Video>? _videos;

    private string ListPath => Path.Combine(directory, ListFile);

    /// <summary>The last list received from the website, or null if none was received yet.</summary>
    public IReadOnlyList<Video>? Videos
    {
        get
        {
            if (_videos is null && File.Exists(ListPath))
            {
                try { _videos = Parse(File.ReadAllText(ListPath)); }
                catch (JsonException) { File.Delete(ListPath); }
            }
            return _videos;
        }
    }

    public DateTime ListTimeUtc => File.Exists(ListPath) ? File.GetLastWriteTimeUtc(ListPath) : DateTime.MinValue;

    public Video? Find(string name) => Videos?.FirstOrDefault(video => video.Name == name);

    public string GetPath(string name) => Path.Combine(directory, name + ".mp4");

    public bool IsAvailable(string name) =>
        Find(name) is { } video &&
        new FileInfo(GetPath(name)) is { Exists: true } file && file.Length == video.Size;

    // Names come from the server and become file names, so only plain names are accepted
    public static IReadOnlyList<Video> Parse(string json) =>
        (JsonSerializer.Deserialize<List<Video>>(json, JsonOptions) ?? [])
            .Where(video => video is { Name: not null, Sha256: not null, Size: > 0 } && ValidName().IsMatch(video.Name))
            .DistinctBy(video => video.Name)
            .ToList();

    /// <summary>Fetches the current list and removes downloads of videos that are no longer offered.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var json = await http.GetStringAsync(BaseUrl + ListFile, cancellationToken).ConfigureAwait(false);
        var videos = Parse(json);

        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(ListPath, json, cancellationToken).ConfigureAwait(false);
        _videos = videos;

        var offered = videos.Select(video => GetPath(video.Name)).ToHashSet();
        foreach (var file in Directory.GetFiles(directory, "*.mp4").Where(file => !offered.Contains(file)))
        {
            File.Delete(file);
        }
    }

    public async Task DownloadAsync(string name, CancellationToken cancellationToken)
    {
        var video = Find(name) ?? throw new InvalidOperationException($"Unknown video {name}");
        Directory.CreateDirectory(directory);
        string target = GetPath(name);
        // Unique name: a cancelled download may still be running while the next one starts
        string temp = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var response = await http.GetAsync(BaseUrl + name + ".mp4",
                       HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                using var output = File.Create(temp);
                await response.Content.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }

            using (var input = File.OpenRead(temp))
            {
                var hash = await SHA256.HashDataAsync(input, cancellationToken).ConfigureAwait(false);
                if (!Convert.ToHexString(hash).Equals(video.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Checksum mismatch for {name}");
            }

            File.Move(temp, target, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex ValidName();
}
