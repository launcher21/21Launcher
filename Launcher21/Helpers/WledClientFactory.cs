using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Kevsoft.WLED;

namespace Launcher21.Helpers
{
    internal static class WledClientFactory
    {
        public static WLedClient Create(string baseAddress)
        {
            var httpClient = new HttpClient(new WledCompatibilityHandler())
            {
                BaseAddress = new Uri(baseAddress)
            };

            return new WLedClient(httpClient);
        }

        private sealed class WledCompatibilityHandler : HttpClientHandler
        {
            private static readonly Regex NumericBooleanLedInfo = new(
                "(\"(?:wv|cct|rgbw)\"\\s*:\\s*)(0|1)(\\s*[,}])",
                RegexOptions.Compiled | RegexOptions.CultureInvariant);

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

                if (response.Content is null)
                {
                    return response;
                }

                string content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (content.Contains("\"wv\"", StringComparison.Ordinal) ||
                    content.Contains("\"cct\"", StringComparison.Ordinal) ||
                    content.Contains("\"rgbw\"", StringComparison.Ordinal))
                {
                    content = NumericBooleanLedInfo.Replace(content, match =>
                        $"{match.Groups[1].Value}{(match.Groups[2].Value == "1" ? "true" : "false")}{match.Groups[3].Value}");
                    response.Content = new StringContent(content, Encoding.UTF8, "application/json");
                }

                return response;
            }
        }
    }
}
