using System.Net;
using System.Net.Http.Headers;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Utils;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// The outbound source client of the relay engine: manual bounded redirects, per-source
    /// response-headers timeout, fixed outbound user agent, no client headers forwarded, and the
    /// local-file and content-type helpers.
    /// </summary>
    public sealed class StreamRelaySources
    {
        private readonly IHttpClientFactory _httpFactory;
        private readonly IHostEnvironment _environment;
        private readonly TimeProvider _time;
        private readonly ILogger<StreamRelaySources> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="StreamRelaySources"/> class.
        /// </summary>
        public StreamRelaySources(
            IHttpClientFactory httpFactory,
            IHostEnvironment environment,
            TimeProvider time,
            ILogger<StreamRelaySources> logger)
        {
            _httpFactory = httpFactory;
            _environment = environment;
            _time = time;
            _logger = logger;
        }

        /// <summary>
        /// Tries one configured source with the manual redirect policy. Returns the final
        /// non-redirect response and the selected-source result, or a null response when the
        /// source failed before headers answered. Session cancellation propagates.
        /// </summary>
        /// <param name="source">Configured absolute http/https source.</param>
        /// <param name="canonicalRange">Canonical single-range header for VOD/series, or null.</param>
        /// <param name="sessionToken">Token cancelled by client abort or reset.</param>
        public async Task<(HttpResponseMessage? Response, RelaySourceResult Result)> TryOpenAsync(
            string source,
            string? canonicalRange,
            CancellationToken sessionToken)
        {
            if (!IsAbsoluteHttp(source, out var current))
            {
                return (null, RelaySourceResult.Failed(source));
            }

            var client = _httpFactory.CreateClient(RelayLimits.HttpClientName);
            var hops = 0;

            while (true)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.TryAddWithoutValidation("User-Agent", RelayLimits.OutboundUserAgent);

                if (!string.IsNullOrEmpty(canonicalRange))
                {
                    request.Headers.TryAddWithoutValidation("Range", canonicalRange);
                }

                var response = await SendWithHeadersTimeoutAsync(client, request, sessionToken);

                if (response is null)
                {
                    return (null, RelaySourceResult.Failed(source));
                }

                if (!IsRedirectStatus(response.StatusCode))
                {
                    return (
                        response,
                        RelaySourceResult.Selected(source, (int)response.StatusCode));
                }

                var location = response.Headers.Location;
                response.Dispose();

                if (location is null || hops >= RelayLimits.MaxRedirectHops)
                {
                    return (null, RelaySourceResult.Failed(source));
                }

                if (!TryResolveRedirect(current, location, out var next))
                {
                    return (null, RelaySourceResult.Failed(source));
                }

                hops++;
                current = next;
            }
        }

        /// <summary>Whether a value is an absolute http/https URI without CR or LF.</summary>
        public static bool IsAbsoluteHttp(string? source, out Uri uri)
        {
            uri = null!;

            if (string.IsNullOrWhiteSpace(source)
                || source.IndexOfAny(['\r', '\n']) >= 0)
            {
                return false;
            }

            if (!Uri.TryCreate(source.Trim(), UriKind.Absolute, out var parsed))
            {
                return false;
            }

            if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            uri = parsed;
            return true;
        }

        /// <summary>Whether an upstream status is one of the five redirect statuses.</summary>
        public static bool IsRedirectStatus(HttpStatusCode status) => (int)status switch
        {
            301 or 302 or 303 or 307 or 308 => true,
            _ => false
        };

        /// <summary>Validates an upstream content type, falling back to octet-stream.</summary>
        public static string NormalizeContentType(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)
                && value.IndexOfAny(['\r', '\n']) < 0
                && MediaTypeHeaderValue.TryParse(value.Trim(), out var parsed)
                && !string.IsNullOrEmpty(parsed.MediaType)
                && parsed.MediaType.Contains('/'))
            {
                return parsed.ToString();
            }

            return RelayLimits.DefaultContentType;
        }

        /// <summary>
        /// Resolves an admin-configured local source path: an absolute path is used as-is and a
        /// relative one is rooted at the content root, exactly like the admin VOD preview.
        /// </summary>
        /// <param name="source">Configured source path.</param>
        /// <param name="path">Resolved existing file path when found.</param>
        /// <param name="length">File length in bytes when found.</param>
        public bool TryResolveLocalFile(string? source, out string path, out long length)
        {
            path = string.Empty;
            length = 0;

            if (string.IsNullOrWhiteSpace(source))
            {
                return false;
            }

            try
            {
                var trimmed = source.Trim();
                var candidate = Path.IsPathRooted(trimmed)
                    ? trimmed
                    : Path.Combine(_environment.ContentRootPath, trimmed);

                if (!File.Exists(candidate))
                {
                    return false;
                }

                path = candidate;
                length = new FileInfo(candidate).Length;
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException
                or IOException
                or UnauthorizedAccessException
                or NotSupportedException
                or PathTooLongException)
            {
                _logger.LogDebug(
                    "A configured local stream source could not be resolved as a file.");
                return false;
            }
        }

        private async Task<HttpResponseMessage?> SendWithHeadersTimeoutAsync(
            HttpClient client,
            HttpRequestMessage request,
            CancellationToken sessionToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
            using var timer = _time.CreateTimer(
                _ => linked.Cancel(),
                null,
                RelayLimits.SourceResponseTimeout,
                Timeout.InfiniteTimeSpan);

            try
            {
                return await client.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    linked.Token);
            }
            catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // Generic log without the source URL or upstream exception text.
                _logger.LogDebug(
                    "A configured stream source failed before response headers ({ErrorType}).",
                    exception.GetType().Name);
                return null;
            }
        }

        private static bool TryResolveRedirect(Uri current, Uri location, out Uri next)
        {
            next = location.IsAbsoluteUri ? location : new Uri(current, location);

            if (next.Scheme != Uri.UriSchemeHttp && next.Scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            if (next.OriginalString.IndexOfAny(['\r', '\n']) >= 0)
            {
                return false;
            }

            return true;
        }
    }
}
