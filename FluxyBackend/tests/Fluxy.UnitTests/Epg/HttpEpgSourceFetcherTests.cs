using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Fluxy.Application.Epg.Services;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Options;
using Fluxy.Core.Epg.Outcomes;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The HTTP fetcher against a fake handler: public literal targets only, fake-clock timeout
    /// vs caller cancellation, response/archive caps, content-encoding refusal, userinfo
    /// stripping and the fixed request headers.
    /// </summary>
    public sealed class HttpEpgSourceFetcherTests
    {
        private const string Url = "http://93.184.216.34/guide.xml";

        private const string SampleXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><tv><programme start=\"20260101000000\" " +
            "stop=\"20260101010000\" channel=\"ch\"><title>Show</title></programme></tv>";

        [Fact]
        public async Task PublicLiteralPlainXmlIsFetchedWithFixedUserAgentAndNoCredentials()
        {
            var (fetcher, handler) = Build((_, _) => Task.FromResult(XmlResponse(SampleXml)));

            var outcome = await fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(outcome.Succeeded);
            Assert.Equal(SampleXml, outcome.Xml);

            var request = Assert.Single(handler.Requests);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("http://93.184.216.34/guide.xml", request.Uri?.ToString());
            Assert.Equal(HttpEpgSourceFetcher.UserAgent, request.UserAgent);
            Assert.False(request.HasAuthorization);
            Assert.False(request.HasCookie);
        }

        [Fact]
        public async Task UserInfoIsStrippedBeforeTheRequestIsBuilt()
        {
            var (fetcher, handler) = Build((_, _) => Task.FromResult(XmlResponse(SampleXml)));

            var outcome = await fetcher.FetchAsync(
                "http://user:secret@93.184.216.34/guide.xml",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Succeeded);

            var request = Assert.Single(handler.Requests);
            Assert.Equal("http://93.184.216.34/guide.xml", request.Uri?.ToString());
            Assert.Equal(string.Empty, request.Uri?.UserInfo);
            Assert.False(request.HasAuthorization);
            Assert.False(request.HasCookie);
        }

        [Fact]
        public async Task ContentEncodingHeaderDoesNotOverrideMagicByteDetection()
        {
            var response = XmlResponse(SampleXml);
            response.Content.Headers.ContentEncoding.Add("gzip");

            var (plainBody, _) = Build((_, _) => Task.FromResult(response));
            var plainOutcome = await plainBody.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(plainOutcome.Succeeded);
            Assert.Equal(SampleXml, plainOutcome.Xml);

            var compressed = GZip(Encoding.UTF8.GetBytes(SampleXml));
            var (gzipBody, _) = Build((_, _) => Task.FromResult(BytesResponse(compressed, "gzip")));
            var gzipOutcome = await gzipBody.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(gzipOutcome.Succeeded);
            Assert.Equal(SampleXml, gzipOutcome.Xml);
        }

        [Fact]
        public async Task GZipAndSingleXmlZipBodiesAreIngestedWithoutAHeader()
        {
            var gzipped = GZip(Encoding.UTF8.GetBytes(SampleXml));
            var (gzipFetcher, _) = Build((_, _) => Task.FromResult(BytesResponse(gzipped)));

            var gzipOutcome = await gzipFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.True(gzipOutcome.Succeeded);
            Assert.Equal(SampleXml, gzipOutcome.Xml);

            var zipped = Zip("guide.xml", Encoding.UTF8.GetBytes(SampleXml));
            var (zipFetcher, _) = Build((_, _) => Task.FromResult(BytesResponse(zipped)));

            var zipOutcome = await zipFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.True(zipOutcome.Succeeded);
            Assert.Equal(SampleXml, zipOutcome.Xml);
        }

        [Fact]
        public async Task AnUnsupportedContentEncodingIsRefused()
        {
            var response = XmlResponse(SampleXml);
            response.Content.Headers.ContentEncoding.Add("br");

            var (fetcher, _) = Build((_, _) => Task.FromResult(response));

            var outcome = await fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.False(outcome.Succeeded);
            Assert.Equal(EpgRefreshFailure.UnsupportedContentEncoding, outcome.Failure);
        }

        [Fact]
        public async Task InvalidAndBlockedTargetsNeverInvokeTheHandler()
        {
            var (fetcher, handler) = Build((_, _) => Task.FromResult(XmlResponse(SampleXml)));

            Assert.Equal(
                EpgRefreshFailure.InvalidUrl,
                (await fetcher.FetchAsync("not-a-url", TestContext.Current.CancellationToken)).Failure);
            Assert.Equal(
                EpgRefreshFailure.InvalidUrl,
                (await fetcher.FetchAsync("ftp://93.184.216.34/guide.xml", TestContext.Current.CancellationToken)).Failure);
            Assert.Equal(
                EpgRefreshFailure.BlockedTarget,
                (await fetcher.FetchAsync("http://127.0.0.1/guide.xml", TestContext.Current.CancellationToken)).Failure);
            Assert.Equal(
                EpgRefreshFailure.BlockedTarget,
                (await fetcher.FetchAsync("http://[::1]/guide.xml", TestContext.Current.CancellationToken)).Failure);
            Assert.Equal(
                EpgRefreshFailure.BlockedTarget,
                (await fetcher.FetchAsync("http://localhost/guide.xml", TestContext.Current.CancellationToken)).Failure);

            Assert.Equal(0, handler.Calls);
        }

        [Theory]
        [InlineData(HttpStatusCode.Found)]
        [InlineData(HttpStatusCode.NotFound)]
        [InlineData(HttpStatusCode.InternalServerError)]
        public async Task Non2xxIncludingRedirectIsAnHttpFailure(HttpStatusCode status)
        {
            var (fetcher, handler) = Build((_, _) =>
            {
                var response = new HttpResponseMessage(status);

                if (status == HttpStatusCode.Found)
                {
                    response.Headers.Location = new Uri("http://8.8.8.8/other.xml");
                }

                return Task.FromResult(response);
            });

            var outcome = await fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.False(outcome.Succeeded);
            Assert.Equal(EpgRefreshFailure.HttpFailure, outcome.Failure);
            Assert.Equal(1, handler.Calls);
        }

        [Fact]
        public async Task TheConfiguredTimeoutIsAFailureOutcomeNotCancellation()
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var options = new EpgOptions
            {
                RequestTimeoutSeconds = 5,
                MaxDownloadBytes = 64 * 1024,
                MaxDecompressedBytes = 64 * 1024
            };

            var (fetcher, _) = Build(
                async (_, cancellationToken) =>
                {
                    entered.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return new HttpResponseMessage(HttpStatusCode.OK);
                },
                options,
                clock);

            var pending = fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            clock.Advance(TimeSpan.FromSeconds(5));

            var outcome = await pending;

            Assert.False(outcome.Succeeded);
            Assert.Equal(EpgRefreshFailure.Timeout, outcome.Failure);
        }

        [Fact]
        public async Task CallerCancellationPropagates()
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cts = new CancellationTokenSource();
            var (fetcher, _) = Build(async (_, cancellationToken) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });

            var pending = fetcher.FetchAsync(Url, cts.Token);

            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        }

        [Fact]
        public async Task AnEmptyBodyIsEmptyPayload()
        {
            var (fetcher, _) = Build((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([])
            }));

            var outcome = await fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.Equal(EpgRefreshFailure.EmptyPayload, outcome.Failure);
        }

        [Fact]
        public async Task CompressedDownloadCapIsEnforcedByContentLengthAndByTheStreamingRead()
        {
            var payload = GZip(IncompressibleXml());
            var options = new EpgOptions
            {
                MaxDownloadBytes = 64,
                MaxDecompressedBytes = 2048,
                RequestTimeoutSeconds = 5
            };

            Assert.True(payload.Length > options.MaxDownloadBytes);

            var (lengthFetcher, _) = Build(
                (_, _) => Task.FromResult(BytesResponse(payload)),
                options);

            var lengthOutcome = await lengthFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.Equal(EpgRefreshFailure.DownloadTooLarge, lengthOutcome.Failure);

            var (streamFetcher, _) = Build(
                (_, _) => Task.FromResult(StreamResponse(payload)),
                options);

            var streamOutcome = await streamFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.Equal(EpgRefreshFailure.DownloadTooLarge, streamOutcome.Failure);
        }

        [Fact]
        public async Task PlainXmlBetweenTheDownloadAndDecodedCapsIsAcceptedByLengthAndStreaming()
        {
            var payload = PlainXmlBytes(256);
            var options = new EpgOptions
            {
                MaxDownloadBytes = 64,
                MaxDecompressedBytes = 512,
                RequestTimeoutSeconds = 5
            };

            var (lengthFetcher, _) = Build(
                (_, _) => Task.FromResult(BytesResponse(payload)),
                options);
            var lengthOutcome = await lengthFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(lengthOutcome.Succeeded);
            Assert.Equal(256, lengthOutcome.Xml!.Length);
            Assert.Equal("<tv>", lengthOutcome.Xml[..4]);
            Assert.Equal("</tv>", lengthOutcome.Xml[^5..]);

            var (streamFetcher, _) = Build(
                (_, _) => Task.FromResult(StreamResponse(payload)),
                options);
            var streamOutcome = await streamFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(streamOutcome.Succeeded);
            Assert.Equal(256, streamOutcome.Xml!.Length);
        }

        [Fact]
        public async Task PlainXmlWithATvTeamSizedContentLengthIsNotRejectedByTheEarlyGuardAtRealDefaults()
        {
            const long tvTeamContentLength = 355_795_849;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new NonSeekableStream(Encoding.UTF8.GetBytes(SampleXml)))
            };
            response.Content.Headers.ContentLength = tvTeamContentLength;

            var (fetcher, _) = Build((_, _) => Task.FromResult(response), new EpgOptions());
            var outcome = await fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(outcome.Succeeded);
            Assert.Equal(SampleXml, outcome.Xml);
        }

        [Fact]
        public async Task PlainXmlOverTwentyFiveMebibytesIsAcceptedAtRealDefaults()
        {
            const int size = 26 * 1024 * 1024;
            var payload = PlainXmlBytes(size);

            var (fetcher, _) = Build(
                (_, _) => Task.FromResult(BytesResponse(payload)),
                new EpgOptions());

            var outcome = await fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(outcome.Succeeded);
            Assert.NotNull(outcome.Xml);
            Assert.Equal(size, outcome.Xml!.Length);
            Assert.Equal("<tv>", outcome.Xml[..4]);
            Assert.Equal("</tv>", outcome.Xml[^5..]);
        }

        [Fact]
        public async Task PlainXmlOverTheDecodedCapIsDownloadTooLargeForLengthAndStreaming()
        {
            var options = new EpgOptions
            {
                MaxDownloadBytes = 16,
                MaxDecompressedBytes = 32,
                RequestTimeoutSeconds = 5
            };
            var payload = PlainXmlBytes(64);

            var (lengthFetcher, _) = Build(
                (_, _) => Task.FromResult(BytesResponse(payload)),
                options);
            Assert.Equal(
                EpgRefreshFailure.DownloadTooLarge,
                (await lengthFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);

            var (streamFetcher, _) = Build(
                (_, _) => Task.FromResult(StreamResponse(payload)),
                options);
            Assert.Equal(
                EpgRefreshFailure.DownloadTooLarge,
                (await streamFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);
        }

        [Fact]
        public async Task PlainXmlWireCapAllowsExactEqualityAndRejectsOneByteOver()
        {
            var options = new EpgOptions
            {
                MaxDownloadBytes = 16,
                MaxDecompressedBytes = 32,
                RequestTimeoutSeconds = 5
            };
            var exact = PlainXmlBytes(32);
            var over = PlainXmlBytes(33);

            var (exactLengthFetcher, _) = Build(
                (_, _) => Task.FromResult(BytesResponse(exact)),
                options);
            Assert.True((await exactLengthFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Succeeded);

            var (exactStreamFetcher, _) = Build(
                (_, _) => Task.FromResult(StreamResponse(exact)),
                options);
            Assert.True((await exactStreamFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Succeeded);

            var (overLengthFetcher, _) = Build(
                (_, _) => Task.FromResult(BytesResponse(over)),
                options);
            Assert.Equal(
                EpgRefreshFailure.DownloadTooLarge,
                (await overLengthFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);

            var (overStreamFetcher, _) = Build(
                (_, _) => Task.FromResult(StreamResponse(over)),
                options);
            Assert.Equal(
                EpgRefreshFailure.DownloadTooLarge,
                (await overStreamFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);
        }

        [Fact]
        public async Task GZipAndZipWireBytesOverTheDownloadCapAreDownloadTooLargeEvenWhenDecodedFits()
        {
            var xml = IncompressibleXml();
            var gzip = GZip(xml);
            var zip = Zip("guide.xml", xml);
            var options = new EpgOptions
            {
                MaxDownloadBytes = 64,
                MaxDecompressedBytes = 2048,
                RequestTimeoutSeconds = 5
            };

            Assert.True(xml.Length <= options.MaxDecompressedBytes);
            Assert.True(gzip.Length > options.MaxDownloadBytes);
            Assert.True(zip.Length > options.MaxDownloadBytes);

            foreach (var payload in new[] { gzip, zip })
            {
                var (lengthFetcher, _) = Build(
                    (_, _) => Task.FromResult(BytesResponse(payload)),
                    options);
                Assert.Equal(
                    EpgRefreshFailure.DownloadTooLarge,
                    (await lengthFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);

                var (streamFetcher, _) = Build(
                    (_, _) => Task.FromResult(StreamResponse(payload)),
                    options);
                Assert.Equal(
                    EpgRefreshFailure.DownloadTooLarge,
                    (await streamFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);
            }
        }

        [Fact]
        public async Task KnownCompressedContentLengthOverTheCapIsRejectedAfterOnlyTheMagicPrefix()
        {
            var gzip = GZip(IncompressibleXml());
            var stream = new NonSeekableStream(gzip);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(stream)
            };
            response.Content.Headers.ContentLength = gzip.Length;

            var options = new EpgOptions
            {
                MaxDownloadBytes = 64,
                MaxDecompressedBytes = 4096,
                RequestTimeoutSeconds = 5
            };
            Assert.True(gzip.Length > options.MaxDownloadBytes);
            Assert.True(gzip.Length <= options.MaxDecompressedBytes);

            var (fetcher, _) = Build((_, _) => Task.FromResult(response), options);
            var outcome = await fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.Equal(EpgRefreshFailure.DownloadTooLarge, outcome.Failure);
            Assert.Equal(4L, stream.BytesRead);
        }

        [Fact]
        public async Task CompressedWireCapAllowsExactEqualityAndRejectsOneByteOver()
        {
            var xml = Encoding.UTF8.GetBytes(SampleXml);

            foreach (var payload in new[] { GZip(xml), Zip("guide.xml", xml) })
            {
                var exactOptions = new EpgOptions
                {
                    MaxDownloadBytes = payload.Length,
                    MaxDecompressedBytes = 64 * 1024,
                    RequestTimeoutSeconds = 5
                };
                var (exactFetcher, _) = Build(
                    (_, _) => Task.FromResult(BytesResponse(payload)),
                    exactOptions);
                var exactOutcome = await exactFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

                Assert.True(exactOutcome.Succeeded);
                Assert.Equal(SampleXml, exactOutcome.Xml);

                var overOptions = new EpgOptions
                {
                    MaxDownloadBytes = payload.Length - 1,
                    MaxDecompressedBytes = 64 * 1024,
                    RequestTimeoutSeconds = 5
                };
                var (overFetcher, _) = Build(
                    (_, _) => Task.FromResult(BytesResponse(payload)),
                    overOptions);

                Assert.Equal(
                    EpgRefreshFailure.DownloadTooLarge,
                    (await overFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);
            }
        }

        [Fact]
        public async Task ContentEncodingAndContentTypeHeadersDoNotSelectTheCompressedWireCap()
        {
            var payload = PlainXmlBytes(64);
            var response = BytesResponse(payload, "gzip");
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/gzip");
            var options = new EpgOptions
            {
                MaxDownloadBytes = 16,
                MaxDecompressedBytes = 128,
                RequestTimeoutSeconds = 5
            };

            var (fetcher, _) = Build((_, _) => Task.FromResult(response), options);
            var outcome = await fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(outcome.Succeeded);
            Assert.Equal(64, outcome.Xml!.Length);
        }

        [Fact]
        public async Task SplitAndShortPrefixesClassifyCorrectlyWithoutCrashing()
        {
            var gzipped = GZip(Encoding.UTF8.GetBytes(SampleXml));
            var (gzipFetcher, _) = Build(
                (_, _) => Task.FromResult(StreamResponse(gzipped, maxReadSize: 1)));
            var gzipOutcome = await gzipFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.True(gzipOutcome.Succeeded);
            Assert.Equal(SampleXml, gzipOutcome.Xml);

            var zipped = Zip("guide.xml", Encoding.UTF8.GetBytes(SampleXml));
            var (zipFetcher, _) = Build(
                (_, _) => Task.FromResult(StreamResponse(zipped, maxReadSize: 1)));
            var zipOutcome = await zipFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.True(zipOutcome.Succeeded);
            Assert.Equal(SampleXml, zipOutcome.Xml);

            var (plainFetcher, _) = Build(
                (_, _) => Task.FromResult(
                    StreamResponse(Encoding.UTF8.GetBytes(SampleXml), maxReadSize: 1)));
            var plainOutcome = await plainFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.True(plainOutcome.Succeeded);
            Assert.Equal(SampleXml, plainOutcome.Xml);

            var (twoByteGzipFetcher, _) = Build(
                (_, _) => Task.FromResult(StreamResponse([0x1F, 0x8B], maxReadSize: 1)));
            Assert.Equal(
                EpgRefreshFailure.InvalidArchive,
                (await twoByteGzipFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);

            var (oneByteFetcher, _) = Build(
                (_, _) => Task.FromResult(StreamResponse([(byte)'<'], maxReadSize: 1)));
            var oneByteOutcome = await oneByteFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.True(oneByteOutcome.Succeeded);
            Assert.Equal("<", oneByteOutcome.Xml);
        }

        [Fact]
        public async Task DecompressedCapIsEnforcedForGzipAndZip()
        {
            var options = new EpgOptions
            {
                MaxDownloadBytes = 64 * 1024,
                MaxDecompressedBytes = 64,
                RequestTimeoutSeconds = 5
            };

            var payload = Encoding.UTF8.GetBytes(new string('a', 4096));

            var (gzipFetcher, _) = Build(
                (_, _) => Task.FromResult(BytesResponse(GZip(payload))),
                options);
            Assert.Equal(
                EpgRefreshFailure.DecompressedTooLarge,
                (await gzipFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);

            var (zipFetcher, _) = Build(
                (_, _) => Task.FromResult(BytesResponse(Zip("guide.xml", payload))),
                options);
            Assert.Equal(
                EpgRefreshFailure.DecompressedTooLarge,
                (await zipFetcher.FetchAsync(Url, TestContext.Current.CancellationToken)).Failure);
        }

        [Fact]
        public async Task CorruptArchivesAndInvalidEncodingFailWithTheirOwnCategories()
        {
            var (corruptGzip, _) = Build((_, _) => Task.FromResult(BytesResponse([0x1F, 0x8B, 0x08, 0x00, 0xFF, 0x00])));

            var gzipOutcome = await corruptGzip.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.Equal(EpgRefreshFailure.InvalidArchive, gzipOutcome.Failure);

            var (badEncoding, _) = Build((_, _) => Task.FromResult(XmlResponse(
                "<?xml version=\"1.0\" encoding=\"x-unsupported-encoding\"?><tv/>")));

            var encodingOutcome = await badEncoding.FetchAsync(Url, TestContext.Current.CancellationToken);
            Assert.Equal(EpgRefreshFailure.InvalidXml, encodingOutcome.Failure);
        }

        [Fact]
        public async Task DeclaredWindows1251PlainAndGZipSourcesAreFetchedAndDecoded()
        {
            var encoding = CodePagesEncodingProvider.Instance.GetEncoding("windows-1251")
                ?? throw new InvalidOperationException("windows-1251 unavailable.");
            var xml = "<?xml version=\"1.0\" encoding=\"windows-1251\"?><tv><programme " +
                "start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
                "<title>Привет</title></programme></tv>";
            var bytes = encoding.GetBytes(xml);

            var (plainFetcher, _) = Build((_, _) => Task.FromResult(BytesResponse(bytes)));
            var plainOutcome = await plainFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(plainOutcome.Succeeded);
            Assert.Equal(xml, plainOutcome.Xml);

            var (gzipFetcher, _) = Build((_, _) => Task.FromResult(BytesResponse(GZip(bytes))));
            var gzipOutcome = await gzipFetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.True(gzipOutcome.Succeeded);
            Assert.Equal(xml, gzipOutcome.Xml);
        }

        [Fact]
        public async Task AnUnexpectedHandlerExceptionIsItsOwnCategoryAndNotAnEscape()
        {
            var (fetcher, _) = Build((_, _) => throw new InvalidOperationException("boom"));

            var outcome = await fetcher.FetchAsync(Url, TestContext.Current.CancellationToken);

            Assert.False(outcome.Succeeded);
            Assert.Equal(EpgRefreshFailure.Unexpected, outcome.Failure);
        }

        private static (HttpEpgSourceFetcher Fetcher, FakeHandler Handler) Build(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder,
            EpgOptions? options = null,
            TimeProvider? time = null)
        {
            var handler = new FakeHandler(responder);
            var factory = new FakeClientFactory(handler);
            var fetcher = new HttpEpgSourceFetcher(
                factory,
                Options.Create(options ?? new EpgOptions
                {
                    RequestTimeoutSeconds = 5,
                    MaxDownloadBytes = 64 * 1024,
                    MaxDecompressedBytes = 64 * 1024
                }),
                time ?? new FakeTimeProvider(DateTimeOffset.UtcNow));

            return (fetcher, handler);
        }

        private static HttpResponseMessage XmlResponse(string xml)
            => new(HttpStatusCode.OK)
            {
                Content = new StringContent(xml, Encoding.UTF8, "application/xml")
            };

        private static HttpResponseMessage BytesResponse(byte[] bytes, string? contentEncoding = null)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(bytes)
            };

            if (contentEncoding is not null)
            {
                response.Content.Headers.ContentEncoding.Add(contentEncoding);
            }

            return response;
        }

        private static HttpResponseMessage StreamResponse(byte[] bytes, int maxReadSize = int.MaxValue)
            => new(HttpStatusCode.OK)
            {
                Content = new StreamContent(new NonSeekableStream(bytes, maxReadSize))
            };

        private static byte[] PlainXmlBytes(int length)
        {
            var bytes = new byte[length];
            Array.Fill(bytes, (byte)' ');

            var open = Encoding.UTF8.GetBytes("<tv>");
            var close = Encoding.UTF8.GetBytes("</tv>");

            open.CopyTo(bytes, 0);
            close.CopyTo(bytes, length - close.Length);

            return bytes;
        }

        private static byte[] IncompressibleXml()
        {
            var noise = new byte[600];
            new Random(12345).NextBytes(noise);

            return Encoding.UTF8.GetBytes($"<tv>{Convert.ToBase64String(noise)}</tv>");
        }

        private static byte[] GZip(byte[] payload)
        {
            using var output = new MemoryStream();

            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                gzip.Write(payload);
            }

            return output.ToArray();
        }

        private static byte[] Zip(string name, byte[] content)
        {
            using var output = new MemoryStream();

            using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = archive.CreateEntry(name);

                using var stream = entry.Open();
                stream.Write(content);
            }

            return output.ToArray();
        }

        private sealed record RequestSnapshot(
            Uri? Uri,
            HttpMethod Method,
            string? UserAgent,
            bool HasAuthorization,
            bool HasCookie);

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

            public FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
            {
                _responder = responder;
            }

            public List<RequestSnapshot> Requests { get; } = [];

            public int Calls => Requests.Count;

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var userAgent = request.Headers.TryGetValues("User-Agent", out var values)
                    ? string.Join(" ", values)
                    : null;

                Requests.Add(new RequestSnapshot(
                    request.RequestUri,
                    request.Method,
                    userAgent,
                    request.Headers.Authorization is not null,
                    request.Headers.Contains("Cookie")));

                return _responder(request, cancellationToken);
            }
        }

        private sealed class FakeClientFactory : IHttpClientFactory
        {
            private readonly HttpMessageHandler _handler;

            public FakeClientFactory(HttpMessageHandler handler)
            {
                _handler = handler;
            }

            public HttpClient CreateClient(string name)
                => new(_handler, disposeHandler: false)
                {
                    Timeout = Timeout.InfiniteTimeSpan
                };
        }

        private sealed class NonSeekableStream : Stream
        {
            private readonly byte[] _bytes;
            private readonly int _maxReadSize;
            private int _position;

            public NonSeekableStream(byte[] bytes, int maxReadSize = int.MaxValue)
            {
                _bytes = bytes;
                _maxReadSize = maxReadSize;
            }

            public long BytesRead { get; private set; }

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var remaining = _bytes.Length - _position;

                if (remaining <= 0)
                {
                    return 0;
                }

                var take = Math.Min(Math.Min(count, remaining), _maxReadSize);
                Array.Copy(_bytes, _position, buffer, offset, take);
                _position += take;
                BytesRead += take;

                return take;
            }

            public override Task<int> ReadAsync(
                byte[] buffer,
                int offset,
                int count,
                CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();

                return Task.FromResult(Read(buffer, offset, count));
            }

            public override ValueTask<int> ReadAsync(
                Memory<byte> buffer,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var take = Math.Min(
                    Math.Min(buffer.Length, _bytes.Length - _position),
                    _maxReadSize);

                if (take <= 0)
                {
                    return ValueTask.FromResult(0);
                }

                _bytes.AsSpan(_position, take).CopyTo(buffer.Span);
                _position += take;
                BytesRead += take;

                return ValueTask.FromResult(take);
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
