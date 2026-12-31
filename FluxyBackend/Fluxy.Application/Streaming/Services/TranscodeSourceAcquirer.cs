using System.Net;
using Fluxy.Application.Streaming.Utils;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streaming.Utils;
using Fluxy.Core.Vod.Utils;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Acquires one transcode input: manual bounded HTTP/HTTPS download to the run temp
    /// directory, or an existing local file resolved against the content root.
    /// </summary>
    public sealed class TranscodeSourceAcquirer : ITranscodeSourceAcquirer
    {
        private const string HttpClientName = "TranscodeSource";
        private const int MaxRedirects = 3;
        private static readonly TimeSpan HeadersTimeout = TimeSpan.FromSeconds(10);

        private readonly IHttpClientFactory _httpFactory;
        private readonly IHostEnvironment _environment;
        private readonly TimeProvider _time;
        private readonly ILogger<TranscodeSourceAcquirer> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="TranscodeSourceAcquirer"/> class.
        /// </summary>
        public TranscodeSourceAcquirer(
            IHttpClientFactory httpFactory,
            IHostEnvironment environment,
            TimeProvider time,
            ILogger<TranscodeSourceAcquirer> logger)
        {
            _httpFactory = httpFactory;
            _environment = environment;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<TranscodeSourceAcquisition> AcquireAsync(
            string source,
            string tempDirectory,
            CancellationToken cancellationToken = default)
        {
            if (StreamSourceRules.TryNormalizeHttpUrl(source, out var url))
            {
                return await DownloadAsync(url, tempDirectory, cancellationToken);
            }

            if (string.IsNullOrWhiteSpace(source)
                || !StreamSourceRules.IsSafeText(source)
                || source.Trim().Contains("://", StringComparison.Ordinal))
            {
                return TranscodeSourceAcquisition.Failed(TranscodeJobErrorCodes.SourceUnavailable);
            }

            if (!StreamSourceRules.TryResolveLocalPath(
                source,
                _environment.ContentRootPath,
                out var path)
                || !StreamSourceRules.IsReadableFile(path))
            {
                return TranscodeSourceAcquisition.Failed(TranscodeJobErrorCodes.SourceUnavailable);
            }

            return TranscodeSourceAcquisition.Ok(path);
        }

        private async Task<TranscodeSourceAcquisition> DownloadAsync(
            string url,
            string tempDirectory,
            CancellationToken cancellationToken)
        {
            var client = _httpFactory.CreateClient(HttpClientName);
            var current = new Uri(url, UriKind.Absolute);
            var hops = 0;
            var target = Path.Combine(tempDirectory, "source.bin");

            try
            {
                Directory.CreateDirectory(tempDirectory);

                while (true)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, current);
                    var response = await SendWithHeadersTimeoutAsync(client, request, cancellationToken);

                    if (response is null)
                    {
                        return TranscodeSourceAcquisition.Failed(TranscodeJobErrorCodes.SourceUnavailable);
                    }

                    using (response)
                    {
                        var status = (int)response.StatusCode;

                        if (status is 301 or 302 or 303 or 307 or 308)
                        {
                            var location = response.Headers.Location;

                            if (location is null || hops >= MaxRedirects)
                            {
                                return TranscodeSourceAcquisition.Failed(
                                    TranscodeJobErrorCodes.SourceUnavailable);
                            }

                            var next = location.IsAbsoluteUri
                                ? location
                                : new Uri(current, location);

                            if ((next.Scheme != Uri.UriSchemeHttp && next.Scheme != Uri.UriSchemeHttps)
                                || next.OriginalString.IndexOfAny(['\r', '\n', '\0']) >= 0)
                            {
                                return TranscodeSourceAcquisition.Failed(
                                    TranscodeJobErrorCodes.SourceUnavailable);
                            }

                            hops++;
                            current = next;
                            continue;
                        }

                        if (status != 200)
                        {
                            return TranscodeSourceAcquisition.Failed(TranscodeJobErrorCodes.SourceUnavailable);
                        }

                        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
                        await using var file = new FileStream(
                            target,
                            FileMode.Create,
                            FileAccess.Write,
                            FileShare.None,
                            RelayLimits.CopyBufferSize,
                            FileOptions.Asynchronous | FileOptions.SequentialScan);

                        var buffer = new byte[RelayLimits.CopyBufferSize];
                        int read;

                        while ((read = await content.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
                        {
                            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        }

                        await file.FlushAsync(cancellationToken);
                        return TranscodeSourceAcquisition.Ok(target);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                DeleteTempFile(target);
                throw;
            }
            catch (Exception exception)
            {
                DeleteTempFile(target);
                _logger.LogDebug(
                    "Acquiring a transcode source failed ({ErrorType}).",
                    exception.GetType().Name);
                return TranscodeSourceAcquisition.Failed(TranscodeJobErrorCodes.SourceUnavailable);
            }
        }

        private async Task<HttpResponseMessage?> SendWithHeadersTimeoutAsync(
            HttpClient client,
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var timer = _time.CreateTimer(
                _ =>
                {
                    try
                    {
                        linked.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                },
                null,
                HeadersTimeout,
                Timeout.InfiniteTimeSpan);

            try
            {
                return await client.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    linked.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogDebug(
                    "A transcode source download failed before headers ({ErrorType}).",
                    exception.GetType().Name);
                return null;
            }
        }

        private static void DeleteTempFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
