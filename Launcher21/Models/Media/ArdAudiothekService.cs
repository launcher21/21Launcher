using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launcher21;

/// <summary>
/// Service for fetching radio livestreams from the ARD Audiothek GraphQL API.
/// Only active when Germany (DE) is selected as country.
/// </summary>
internal static class ArdAudiothekService
{
    private const string GraphQlUrl = "https://api.ardaudiothek.de/graphql";
    private const int ArdStationIdBase = 20000;
    private const int ImageWidth = 256;
    private const int HttpTimeoutSeconds = 15;

    private static readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(HttpTimeoutSeconds)
    };

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private const string LivestreamsQuery = """
        {"query":"{ permanentLivestreams { nodes { title coreId audios { url title } publicationService { title organizationName } image { url } } } }"}
        """;

    /// <summary>
    /// Fetches all ARD radio livestreams including regional variants and converts them to MediaStation objects.
    /// Label = service title (e.g. "WDR 2"), Description = livestream title (e.g. "WDR 2 Rheinland").
    /// </summary>
    public static async Task<List<MediaStation>> FetchStations()
    {
        try
        {
            using var content = new StringContent(LivestreamsQuery, System.Text.Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync(GraphQlUrl, content);
            response.EnsureSuccessStatusCode();

            string json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<ArdGraphQlResponse>(json, _jsonOptions);

            var nodes = result?.Data?.PermanentLivestreams?.Nodes;
            if (nodes is null || nodes.Count == 0)
                return [];

            var stations = new List<MediaStation>();
            var addedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var addedStreamUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var node in nodes)
            {
                string name = node.Title?.Trim() ?? "";
                if (string.IsNullOrEmpty(name))
                    continue;

                // Prefer MP3 stream over HLS
                string streamUrl = node.Audios?
                    .FirstOrDefault(a => a.Url?.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) == true)?.Url
                    ?? node.Audios?.FirstOrDefault()?.Url ?? "";

                if (string.IsNullOrEmpty(streamUrl))
                    continue;

                // Deduplicate by livestream title and stream URL
                if (!addedNames.Add(name))
                    continue;
                if (!addedStreamUrls.Add(streamUrl))
                    continue;

                // Build image URL with fixed width
                string imageUrl = node.Image?.Url?.Replace("{width}", ImageWidth.ToString()) ?? "";

                string serviceTitle = node.PublicationService?.Title?.Trim() ?? name;
                int id = GenerateStationId(node.CoreId);

                // Remove "Livestream" from title (e.g. "NDR 2 Livestream" -> "NDR 2", "Livestream MDR SPUTNIK ROCK" -> "MDR SPUTNIK ROCK")
                string cleanName = name.Replace("Livestream", "", StringComparison.OrdinalIgnoreCase).Trim();
                if (string.IsNullOrEmpty(cleanName))
                    cleanName = name;

                // Remove service title prefix from livestream title for cleaner description
                // e.g. "WDR 2 Rheinland" with serviceTitle "WDR 2" -> "Rheinland"
                string description = cleanName;
                if (cleanName.StartsWith(serviceTitle, StringComparison.OrdinalIgnoreCase) && cleanName.Length > serviceTitle.Length)
                {
                    description = cleanName[serviceTitle.Length..].TrimStart(' ', '-', '/').Trim();
                }
                else if (string.Equals(cleanName, serviceTitle, StringComparison.OrdinalIgnoreCase))
                {
                    description = "";
                }

                // Remove surrounding parentheses (e.g. "(Kiel)" -> "Kiel")
                if (description.StartsWith('(') && description.EndsWith(')'))
                {
                    description = description[1..^1].Trim();
                }

                stations.Add(new MediaStation(
                    id,
                    serviceTitle,
                    description,
                    "radio",
                    "",
                    imageUrl,
                    streamUrl,
                    streamUrl,
                    DateTime.Now.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture),
                    0,
                    0,
                    false,
                    false,
                    0,
                    0,
                    true,
                    0,
                    0,
                    false
                ));
            }

            return stations;
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static int GenerateStationId(string? coreId)
    {
        if (string.IsNullOrEmpty(coreId)) return ArdStationIdBase;
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in coreId)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return ArdStationIdBase + (int)(hash % 1_000_000);
        }
    }
}

#region ARD Audiothek GraphQL DTOs

internal sealed class ArdGraphQlResponse
{
    [JsonPropertyName("data")]
    public ArdGraphQlData? Data { get; set; }
}

internal sealed class ArdGraphQlData
{
    [JsonPropertyName("permanentLivestreams")]
    public ArdLivestreamsConnection? PermanentLivestreams { get; set; }
}

internal sealed class ArdLivestreamsConnection
{
    [JsonPropertyName("nodes")]
    public List<ArdLivestreamNode>? Nodes { get; set; }
}

internal sealed class ArdLivestreamNode
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("coreId")]
    public string? CoreId { get; set; }

    [JsonPropertyName("audios")]
    public List<ArdAudio>? Audios { get; set; }

    [JsonPropertyName("publicationService")]
    public ArdPublicationService? PublicationService { get; set; }

    [JsonPropertyName("image")]
    public ArdImage? Image { get; set; }
}

internal sealed class ArdAudio
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }
}

internal sealed class ArdPublicationService
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("organizationName")]
    public string? OrganizationName { get; set; }
}

internal sealed class ArdImage
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }
}

#endregion
