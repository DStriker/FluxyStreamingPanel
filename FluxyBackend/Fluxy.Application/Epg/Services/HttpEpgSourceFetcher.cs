using System.Net;
using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Options;
using Fluxy.Core.Epg.Outcomes;
using Microsoft.Extensions.Options;

namespace Fluxy.Application.Epg.Services
{
    /// <summary>
    /// Fetches one guide source over HTTP, enforces the target policy, timeout and format-aware
    /// byte caps, and returns the decoded XML text or a failure category.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The fetch is deliberately incurious: it follows no redirect, sends no cookie and no
    /// credential (userinfo in the configured address is stripped before the request is built),
    /// and uses one fixed user agent. The format of the payload is decided by magic bytes through
    /// <see cref="EpgSourcePayloadClassifier"/>, not by the response headers.
    /// </para>
    /// <para>
    /// The wire caps are format-aware: a gzip or zip download is bounded by
    /// <see cref="EpgOptions.MaxDownloadBytes"/> (compressed wire bytes), while a plain XML
    /// document is bounded by <see cref="EpgOptions.MaxDecompressedBytes"/> (the same value as
    /// its decoded payload cap). A known <c>Content-Length</c> larger than both caps is refused
    /// before the body is opened; once the leading magic prefix chooses the format, a known
    /// length above that format's cap is refused before the rest is downloaded, while streaming
    /// enforces the selected cap byte by byte. Exact equality is allowed.
    /// </para>
    /// <para>
    /// A caller cancellation propagates as <see cref="OperationCanceledException"/>, while the
    /// configured per-request timeout is an <see cref="EpgRefreshFailure.Timeout"/> outcome. The
    /// timeout uses the injected <see cref="TimeProvider"/>, so a unit test advances a fake clock
    /// rather than waiting. No raw content, URL or credential is logged here; the refresh
    /// service logs the source identifier and name only.
    /// </para>
    /// </remarks>
    public sealed class HttpEpgSourceFetcher : IEpgSourceFetcher
    {
        /// <summary>The fixed user agent every guide request carries.</summary>
        public const string UserAgent = "FluxyEpgFetcher/1.0";

        private const int BufferSize = 81_920;

        private readonly IHttpClientFactory _clients;
        private readonly IOptions<EpgOptions> _options;
        private readonly TimeProvider _time;

        /// <summary>
        /// Initializes a new instance of the <see cref="HttpEpgSourceFetcher"/> class.
        /// </summary>
        /// <param name="clients">Factory of the named HTTP client.</param>
        /// <param name="options">Caps and the per-request timeout.</param>
        /// <param name="time">Clock the timeout token source is scheduled against.</param>
        public HttpEpgSourceFetcher(
            IHttpClientFactory clients,
            IOptions<EpgOptions> options,
            TimeProvider time)
        {
            _clients = clients;
            _options = options;
            _time = time;
        }

        /// <inheritdoc />
        public async Task<EpgSourceFetchOutcome> FetchAsync(
            string sourceUrl,
            CancellationToken cancellationToken = default)
        {
            var options = _options.Value;

            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(options.RequestTimeoutSeconds),
                _time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeout.Token);
            var token = linked.Token;

            try
            {
                token.ThrowIfCancellationRequested();

                var targetFailure = await EpgSourceTargetPolicy.ValidateAsync(sourceUrl, token);

                if (targetFailure is { } targetRefusal)
                {
                    return Failed(targetRefusal);
                }

                if (!EpgSourceTargetPolicy.TryParseHttpUri(sourceUrl, out var parsed))
                {
                    return Failed(EpgRefreshFailure.InvalidUrl);
                }

                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    EpgSourceTargetPolicy.StripUserInfo(parsed));

                // One fixed user agent and nothing else: no Authorization header, no cookie.
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);

                var client = _clients.CreateClient(nameof(HttpEpgSourceFetcher));
                using var response = await client.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    token);

                // Any non-2xx, including a redirect the handler did not follow, is a failure.
                if (!response.IsSuccessStatusCode)
                {
                    return Failed(EpgRefreshFailure.HttpFailure);
                }

                foreach (var encoding in response.Content.Headers.ContentEncoding)
                {
                    if (!IsAcceptedContentEncoding(encoding))
                    {
                        return Failed(EpgRefreshFailure.UnsupportedContentEncoding);
                    }
                }

                var maxDownload = options.MaxDownloadBytes;
                var maxDecompressed = options.MaxDecompressedBytes;
                var contentLength = response.Content.Headers.ContentLength;
                var absoluteLimit = Math.Max(maxDownload, maxDecompressed);

                // Absolute early guard only: until the format is known either cap may apply, so a
                // plain document between MaxDownloadBytes and MaxDecompressedBytes must not fail
                // here.
                if (contentLength is { } length && length > absoluteLimit)
                {
                    return Failed(EpgRefreshFailure.DownloadTooLarge);
                }

                await using var stream = await response.Content.ReadAsStreamAsync(token);
                var downloaded = await ReadDownloadedAsync(
                    stream,
                    contentLength,
                    maxDownload,
                    maxDecompressed,
                    token);

                if (downloaded.Failure is { } downloadFailure)
                {
                    return Failed(downloadFailure);
                }

                return await EpgSourceArchiveReader.ReadAsync(
                    downloaded.Bytes!,
                    options.MaxDecompressedBytes,
                    token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The caller gave up: that is the request ending, not a source failure.
                throw;
            }
            catch (OperationCanceledException)
            {
                // The configured timeout elapsed and was the token that fired.
                return Failed(EpgRefreshFailure.Timeout);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException)
            {
                return Failed(EpgRefreshFailure.NetworkFailure);
            }
            catch (Exception)
            {
                return Failed(EpgRefreshFailure.Unexpected);
            }
        }

        private static EpgSourceFetchOutcome Failed(EpgRefreshFailure failure)
            => new() { Succeeded = false, Failure = failure };

        private static bool IsAcceptedContentEncoding(string value)
        {
            var trimmed = value.Trim();

            return trimmed.Length == 0
                || trimmed.Equals("identity", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("gzip", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("x-gzip", StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<(byte[]? Bytes, EpgRefreshFailure? Failure)> ReadDownloadedAsync(
            Stream stream,
            long? contentLength,
            long maxDownloadBytes,
            long maxDecompressedBytes,
            CancellationToken cancellationToken)
        {
            // Read a short leading prefix first so the format (and therefore the applicable wire
            // cap) is chosen from magic bytes before the rest of the body is streamed.
            var prefix = new byte[EpgSourcePayloadClassifier.PrefixLength];
            var prefixLength = 0;

            while (prefixLength < prefix.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var read = await stream.ReadAsync(
                    prefix.AsMemory(prefixLength, prefix.Length - prefixLength),
                    cancellationToken);

                if (read == 0)
                {
                    break;
                }

                prefixLength += read;
            }

            if (prefixLength == 0)
            {
                return (null, EpgRefreshFailure.EmptyPayload);
            }

            var format = EpgSourcePayloadClassifier.Classify(prefix.AsSpan(0, prefixLength));
            var wireLimit = format == EpgSourcePayloadFormat.PlainXml
                ? maxDecompressedBytes
                : maxDownloadBytes;
            long total = prefixLength;

            if (total > wireLimit
                || (contentLength is { } knownLength && knownLength > wireLimit))
            {
                return (null, EpgRefreshFailure.DownloadTooLarge);
            }

            using var output = new MemoryStream();
            output.Write(prefix, 0, prefixLength);
            var buffer = new byte[BufferSize];

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var read = await stream.ReadAsync(buffer, cancellationToken);

                if (read == 0)
                {
                    break;
                }

                total += read;

                if (total > wireLimit)
                {
                    return (null, EpgRefreshFailure.DownloadTooLarge);
                }

                output.Write(buffer, 0, read);
            }

            return (output.ToArray(), null);
        }
    }
}
