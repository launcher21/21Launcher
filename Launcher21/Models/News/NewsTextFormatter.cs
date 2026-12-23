using System.Net;
using System.Text.RegularExpressions;

namespace Launcher21;

internal static partial class NewsTextFormatter
{
    [GeneratedRegex(@"\s+", RegexOptions.NonBacktracking)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"<head.*?</head>|<script.*?</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HiddenContent();

    [GeneratedRegex(@"<br\s*/?>|<p\s+[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreaks();

    [GeneratedRegex(@"<[^>]*>", RegexOptions.NonBacktracking)]
    private static partial Regex Tags();

    [GeneratedRegex(@"&(?:#(?:[0-9]+|[xX][0-9a-fA-F]+)|hellip);", RegexOptions.IgnoreCase)]
    private static partial Regex EncodedEntity();

    internal static string FormatTitle(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : DecodeEntities(text);

    internal static string FormatContent(string? text)
    {
        const int maxContentLength = 500;
        text = Format(text);
        if (text.Length <= maxContentLength)
            return text;

        int cutoff = text.LastIndexOf(' ', maxContentLength);
        if (cutoff <= 0)
        {
            cutoff = maxContentLength;
            if (char.IsHighSurrogate(text[cutoff - 1]) && char.IsLowSurrogate(text[cutoff]))
                cutoff--;
        }
        return string.Concat(text.AsSpan(0, cutoff), "...");
    }

    private static string Format(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        text = Whitespace().Replace(text, " ");
        text = HiddenContent().Replace(text, string.Empty);
        text = LineBreaks().Replace(text, "\n");
        text = Tags().Replace(text, string.Empty);
        return DecodeEntities(text).Replace('\u00a0', ' ').Trim();
    }

    private static string DecodeEntities(string text)
    {
        text = WebUtility.HtmlDecode(text);
        return EncodedEntity().Replace(text, match => WebUtility.HtmlDecode(match.Value));
    }
}
