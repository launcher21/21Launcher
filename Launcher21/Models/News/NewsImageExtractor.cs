using System.Net;
using System.Text.RegularExpressions;

namespace Launcher21;

internal static class NewsImageExtractor
{
    private static readonly Regex ImageTag = new(
        @"<(?:img|media:content|media:thumbnail|enclosure)\b[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline);

    private static readonly Regex ImageAttribute = new(
        "\\s(?:src|data-src|data-original|url)\\s*=\\s*[\"'](?<url>[^\"']+)[\"']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline);

    internal static string Select(string? enclosureUrl, params string?[] sources) =>
        IsUsable(enclosureUrl) ? Normalize(enclosureUrl!) : FindInMarkup(sources);

    internal static string FindInMarkup(params string?[] sources)
    {
        foreach (var source in sources)
        {
            if (string.IsNullOrWhiteSpace(source)) continue;
            foreach (Match tag in ImageTag.Matches(source))
            {
                foreach (Match attribute in ImageAttribute.Matches(tag.Value))
                {
                    string url = Normalize(attribute.Groups["url"].Value);
                    if (IsUsable(url)) return url;
                }
            }
        }
        return string.Empty;
    }

    internal static string Normalize(string url)
    {
        url = WebUtility.HtmlDecode(url.Trim());
        return url.StartsWith("//", StringComparison.Ordinal) ? "https:" + url : url;
    }

    internal static bool IsUsable(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(Normalize(url), UriKind.Absolute, out var uri))
            return false;

        return (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && !uri.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            && !uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
    }
}
