using System.Net;
using System.Text;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Servers.Utils;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Playlist;

namespace Fluxy.IntegrationTests.Streaming
{
    /// <summary>
    /// Live/audio relay, failover, ActiveSource, stream problems, connection lifecycle and
    /// VOD/series relay with Range over the real HTTP pipeline and a loopback upstream server.
    /// </summary>
    public sealed class StreamRelayRelayIntegrationTests : StreamingIntegrationTestBase
    {
        public StreamRelayRelayIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task LiveFailoverSelectsSecondSourceUpdatesActiveSourceAndRowPrecedesBytes()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            var firstSource = server.Url("/one");
            var secondSource = server.Url("/two");

            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "News",
                VideoStreamType.OnDemand,
                [firstSource, secondSource]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs);

            var observedWhileLive = new TaskCompletionSource<IReadOnlyList<ConnectionRow>>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            server.Handler = async (request, token) =>
            {
                if (request.Path == "/one")
                {
                    return new UpstreamResponse(500, Encoding.ASCII.GetBytes("bad"));
                }

                observedWhileLive.TrySetResult(
                    await ReadConnectionRowsAsync(subscriptionId, token));

                return new UpstreamResponse(
                    200,
                    Encoding.ASCII.GetBytes("second-source-bytes"),
                    ContentType: "video/mp2t",
                    AdditionalHeaders: new Dictionary<string, string>
                    {
                        ["Set-Cookie"] = "upstream=secret",
                        ["Content-Disposition"] = "attachment; filename=secret.ts"
                    });
            };

            using var response = await SendStreamAsync(
                $"/live/{playlist}/{videoId}/ts",
                headers: new Dictionary<string, string>
                {
                    ["Cookie"] = "client=secret",
                    ["Authorization"] = "Bearer client-secret",
                    ["X-Client"] = "value"
                },
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("second-source-bytes", await ReadBodyAsync(response, ct));
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Equal("video/mp2t", response.Content.Headers.ContentType?.ToString());
            Assert.False(response.Headers.TryGetValues("Set-Cookie", out _));
            Assert.False(response.Headers.TryGetValues("Content-Disposition", out _));
            Assert.Null(response.Content.Headers.ContentDisposition);

            var requests = server.Requests;
            Assert.Equal(2, requests.Count);
            Assert.Equal("/one", requests[0].Path);
            Assert.Equal("/two", requests[1].Path);
            Assert.All(requests, request =>
            {
                Assert.Equal("FluxyRelay/1.0", request.Header("User-Agent"));
                Assert.Null(request.Header("Cookie"));
                Assert.Null(request.Header("Authorization"));
                Assert.Null(request.Header("X-Client"));
            });

            var liveRows = await observedWhileLive.Task;
            var liveRow = Assert.Single(liveRows);
            Assert.Null(liveRow.EndedAt);
            Assert.Equal(MainServer.Id, liveRow.ServerId);
            Assert.Equal(RemoteAddress, liveRow.Ip);
            Assert.Equal("Mozilla/5.0 (Player)", liveRow.UserAgent);

            var completed = await ReadConnectionRowsAsync(subscriptionId, ct);
            var completedRow = Assert.Single(completed);
            Assert.NotNull(completedRow.EndedAt);

            var activeSource = await ExecuteScalarAsync<string>(
                "select active_source from video_streams where id = @id",
                ct,
                ("@id", videoId));
            Assert.Equal(secondSource, activeSource);
            Assert.Equal(0, await CountStreamProblemsAsync(videoId));

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(0, journal.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task VideoExhaustionWritesAStreamProblemWhileAudioAndVodDoNot()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            server.Handler = (_, _) => Task.FromResult(new UpstreamResponse(502));

            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "News",
                VideoStreamType.OnDemand,
                [server.Url("/one"), server.Url("/two")]);
            var audioId = await CreateStreamingAudioAsync(
                "Radio",
                AudioStreamType.OnDemand,
                [server.Url("/audio")]);
            var vodId = await CreateStreamingVodAsync(
                "Movie",
                VodType.Relay,
                server.Url("/vod"));
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            await SetBouquetContentAsync(bouquet, ContentType.AudioStream, audioId);
            await SetBouquetContentAsync(bouquet, ContentType.VideoOnDemand, vodId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            using (var video = await SendStreamAsync($"/live/{playlist}/{videoId}/ts", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, video.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(video, ct));
                Assert.True(video.Headers.CacheControl?.NoStore ?? false);
            }

            // The video problem write is best-effort and is committed before the refusal is
            // answered; audio and VOD use no stream-problem journal at all.
            Assert.Equal(1, await CountStreamProblemsAsync(videoId));
            var message = await ExecuteScalarAsync<string>(
                "select error_message from stream_problems where stream_id = @id",
                ct,
                ("@id", videoId));
            Assert.Equal("No on-demand source answered.", message);

            using (var audio = await SendStreamAsync($"/audio/{playlist}/{audioId}/ts", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, audio.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(audio, ct));
            }

            using (var vod = await SendStreamAsync($"/vod/{playlist}/{vodId}", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, vod.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(vod, ct));
            }

            Assert.Equal(1, await CountAllStreamProblemsAsync());

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Equal(3, rows.Count);
            Assert.All(rows, row => Assert.NotNull(row.EndedAt));

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(3, journal.GetProperty("total").GetInt32());
            Assert.All(
                journal.GetProperty("items").EnumerateArray(),
                item =>
                {
                    Assert.Equal("stream_unavailable", item.GetProperty("reason").GetString());
                    Assert.Equal(playlist, item.GetProperty("subscriptionData").GetString());
                    Assert.DoesNotContain(server.BaseUrl, item.GetRawText(), StringComparison.OrdinalIgnoreCase);
                });
        }

        [Fact]
        public async Task ClientAbortEndsTheLiveConnectionRow()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            server.Handler = (_, _) => Task.FromResult(new UpstreamResponse(
                200,
                ContentType: "video/mp2t",
                WriteBody: async (stream, token) =>
                {
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("first-bytes"), token);
                    await stream.FlushAsync(token);
                    started.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }));

            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "Slow",
                VideoStreamType.OnDemand,
                [server.Url("/slow")]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            using var requestCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var response = await SendStreamAsync(
                $"/live/{playlist}/{videoId}/ts",
                cancellationToken: requestCts.Token);

            await started.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            var live = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Single(live);
            Assert.Null(live[0].EndedAt);

            var buffer = new byte[32];
            var body = await response.Content.ReadAsStreamAsync(ct);
            var read = await body.ReadAsync(buffer.AsMemory(), requestCts.Token);
            Assert.True(read > 0);

            requestCts.Cancel();
            response.Dispose();

            var deadline = DateTime.UtcNow.AddSeconds(10);
            ConnectionRow? ended = null;

            while (DateTime.UtcNow < deadline)
            {
                var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
                ended = rows.SingleOrDefault();

                if (ended?.EndedAt is not null)
                {
                    break;
                }

                await Task.Delay(50, ct);
            }

            Assert.NotNull(ended);
            Assert.NotNull(ended!.EndedAt);
        }

        [Fact]
        public async Task VodLocalFileServesFullRangeAndUnsatisfiableRangeWithEndedRows()
        {
            var ct = TestContext.Current.CancellationToken;
            var root = Path.Combine(
                Path.GetTempPath(),
                "fluxy-stream-vod-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var file = Path.Combine(root, "movie.mp4");
            await File.WriteAllBytesAsync(file, Encoding.ASCII.GetBytes("0123456789"), ct);

            try
            {
                var bouquet = await CreateBouquetAsync("B");
                var vodId = await CreateStreamingVodAsync("Movie", VodType.Relay, file);
                await SetBouquetContentAsync(bouquet, ContentType.VideoOnDemand, vodId);
                var playlist = NewPlaylistId();
                var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

                using (var full = await SendStreamAsync($"/vod/{playlist}/{vodId}", cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.OK, full.StatusCode);
                    Assert.Equal("0123456789", await ReadBodyAsync(full, ct));
                    Assert.Equal(10, full.Content.Headers.ContentLength);
                    Assert.Equal("video/mp4", full.Content.Headers.ContentType?.ToString());
                    Assert.True(full.Headers.TryGetValues("Accept-Ranges", out var accept) && accept.Contains("bytes"));
                    Assert.True(full.Headers.CacheControl?.NoStore ?? false);
                    Assert.Null(full.Content.Headers.ContentDisposition);
                }

                using (var partial = await SendStreamAsync(
                           $"/vod/{playlist}/{vodId}",
                           range: "bytes=2-5",
                           cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
                    Assert.Equal("2345", await ReadBodyAsync(partial, ct));
                    Assert.Equal("bytes 2-5/10", partial.Content.Headers.ContentRange?.ToString());
                    Assert.Equal(4, partial.Content.Headers.ContentLength);
                    Assert.True(partial.Headers.TryGetValues("Accept-Ranges", out var accept) && accept.Contains("bytes"));
                    Assert.True(partial.Headers.CacheControl?.NoStore ?? false);
                }

                using (var malformed = await SendStreamAsync(
                           $"/vod/{playlist}/{vodId}",
                           range: "bytes=0-1,3-4",
                           cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.OK, malformed.StatusCode);
                    Assert.Equal("0123456789", await ReadBodyAsync(malformed, ct));
                    Assert.Null(malformed.Content.Headers.ContentRange);
                }

                using (var unsatisfiable = await SendStreamAsync(
                           $"/vod/{playlist}/{vodId}",
                           range: "bytes=50-60",
                           cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, unsatisfiable.StatusCode);
                    Assert.Equal("bytes */10", unsatisfiable.Content.Headers.ContentRange?.ToString());
                    Assert.Equal(string.Empty, await ReadBodyAsync(unsatisfiable, ct));
                    Assert.True(unsatisfiable.Headers.CacheControl?.NoStore ?? false);
                }

                var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
                Assert.Equal(4, rows.Count);
                Assert.All(rows, row =>
                {
                    Assert.Equal(ConnectionStreamKind.Vod, row.StreamKind);
                    Assert.Equal(vodId, row.StreamId);
                    Assert.Equal(MainServer.Id, row.ServerId);
                    Assert.NotNull(row.EndedAt);
                });
                Assert.Equal(0, await CountAllStreamProblemsAsync());

                await CreateAdminAndSignInAsync();
                var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
                Assert.Equal(0, journal.GetProperty("total").GetInt32());
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task SeriesEpisodeRangeRelayAndRedirectWorkAndVisibilityIsActiveAndBouquetAware()
        {
            var ct = TestContext.Current.CancellationToken;
            var root = Path.Combine(
                Path.GetTempPath(),
                "fluxy-stream-episode-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var file = Path.Combine(root, "episode.mkv");
            await File.WriteAllBytesAsync(file, Encoding.ASCII.GetBytes("abcdefghij"), ct);

            try
            {
                var bouquet = await CreateBouquetAsync("B");
                var series = await CreateStreamingSeriesAsync("Show");
                var relayEpisode = await CreateStreamingEpisodeAsync(
                    series,
                    1,
                    1,
                    "Pilot",
                    EpisodeType.Relay,
                    file);
                var redirectEpisode = await CreateStreamingEpisodeAsync(
                    series,
                    1,
                    2,
                    null,
                    EpisodeType.Redirect,
                    "https://cdn.example/episode-stream.mp4");
                await SetBouquetContentAsync(bouquet, ContentType.Series, series);
                var playlist = NewPlaylistId();
                var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

                using (var partial = await SendStreamAsync(
                           $"/series/{playlist}/{relayEpisode}",
                           range: "bytes=1-3",
                           cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
                    Assert.Equal("bcd", await ReadBodyAsync(partial, ct));
                    Assert.Equal("bytes 1-3/10", partial.Content.Headers.ContentRange?.ToString());
                    Assert.Equal(3, partial.Content.Headers.ContentLength);
                    Assert.Equal("video/x-matroska", partial.Content.Headers.ContentType?.ToString());
                    Assert.True(partial.Headers.CacheControl?.NoStore ?? false);
                }

                using (var redirect = await SendStreamAsync(
                           $"/series/{playlist}/{redirectEpisode}",
                           range: "bytes=0-1",
                           cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.Found, redirect.StatusCode);
                    Assert.Equal(
                        "https://cdn.example/episode-stream.mp4",
                        redirect.Headers.Location?.ToString());
                    Assert.True(redirect.Headers.CacheControl?.NoStore ?? false);
                }

                var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
                var relayRow = Assert.Single(rows);
                Assert.Equal(ConnectionStreamKind.Series, relayRow.StreamKind);
                Assert.Equal(relayEpisode, relayRow.StreamId);
                Assert.NotNull(relayRow.EndedAt);

                var inactiveSeries = await CreateStreamingSeriesAsync("OldShow", SeriesStatus.Inactive);
                var underInactive = await CreateStreamingEpisodeAsync(
                    inactiveSeries,
                    1,
                    1,
                    "Gone",
                    EpisodeType.Relay,
                    file);
                var inactiveEpisode = await CreateStreamingEpisodeAsync(
                    series,
                    1,
                    3,
                    "Disabled",
                    EpisodeType.Relay,
                    file,
                    EpisodeStatus.Inactive);
                await SetBouquetContentAsync(bouquet, ContentType.Series, series, inactiveSeries);
                var otherBouquetSeries = await CreateStreamingSeriesAsync("OtherShow");
                var outsideEpisode = await CreateStreamingEpisodeAsync(
                    otherBouquetSeries,
                    1,
                    1,
                    "Hidden",
                    EpisodeType.Relay,
                    file);
                await SetBouquetContentAsync(bouquet, ContentType.Series, series, inactiveSeries);

                foreach (var id in new[] { underInactive, inactiveEpisode, outsideEpisode })
                {
                    using var refusal = await SendStreamAsync(
                        $"/series/{playlist}/{id}",
                        cancellationToken: ct);
                    Assert.Equal(HttpStatusCode.NotFound, refusal.StatusCode);
                    Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(refusal, ct));
                    Assert.True(refusal.Headers.CacheControl?.NoStore ?? false);
                }

                Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task VodHttpRangeForwardingNeverFabricates206AndPassesThroughValid416()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            var observedRanges = new List<string?>();

            server.Handler = (request, _) =>
            {
                lock (observedRanges)
                {
                    observedRanges.Add(request.Header("Range"));
                }

                return Task.FromResult(request.Path switch
                {
                    "/partial" => new UpstreamResponse(
                        206,
                        Encoding.ASCII.GetBytes("ABCD"),
                        ContentType: "video/mp4",
                        ContentRange: "bytes 0-3/10",
                        ContentLength: 4),
                    "/full" => new UpstreamResponse(
                        200,
                        Encoding.ASCII.GetBytes("0123456789"),
                        ContentType: "video/mp4"),
                    "/unsat" => new UpstreamResponse(
                        416,
                        ContentType: "text/plain",
                        ContentRange: "bytes */10",
                        ContentLength: 0),
                    "/bad206" => new UpstreamResponse(
                        206,
                        Encoding.ASCII.GetBytes("bad"),
                        ContentType: "video/mp4",
                        ContentLength: 3),
                    _ => new UpstreamResponse(404)
                });
            };

            var bouquet = await CreateBouquetAsync("B");
            var partialId = await CreateStreamingVodAsync("Partial", VodType.Relay, server.Url("/partial"));
            var fullId = await CreateStreamingVodAsync("Full", VodType.Relay, server.Url("/full"));
            var unsatId = await CreateStreamingVodAsync("Unsat", VodType.Relay, server.Url("/unsat"));
            var badId = await CreateStreamingVodAsync("Bad", VodType.Relay, server.Url("/bad206"));
            await SetBouquetContentAsync(
                bouquet,
                ContentType.VideoOnDemand,
                partialId,
                fullId,
                unsatId,
                badId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            using (var partial = await SendStreamAsync(
                       $"/vod/{playlist}/{partialId}",
                       range: "bytes=0-3",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
                Assert.Equal("ABCD", await ReadBodyAsync(partial, ct));
                Assert.Equal("bytes 0-3/10", partial.Content.Headers.ContentRange?.ToString());
                Assert.Equal(4, partial.Content.Headers.ContentLength);
                Assert.Equal("video/mp4", partial.Content.Headers.ContentType?.ToString());
                Assert.True(partial.Headers.TryGetValues("Accept-Ranges", out var accept) && accept.Contains("bytes"));
            }

            using (var full = await SendStreamAsync(
                       $"/vod/{playlist}/{fullId}",
                       range: "bytes=0-3",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, full.StatusCode);
                Assert.Equal("0123456789", await ReadBodyAsync(full, ct));
                Assert.Null(full.Content.Headers.ContentRange);
                Assert.Equal(10, full.Content.Headers.ContentLength);
            }

            using (var unsat = await SendStreamAsync(
                       $"/vod/{playlist}/{unsatId}",
                       range: "bytes=50-60",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, unsat.StatusCode);
                Assert.Equal("bytes */10", unsat.Content.Headers.ContentRange?.ToString());
                Assert.Equal(string.Empty, await ReadBodyAsync(unsat, ct));
            }

            using (var bad = await SendStreamAsync(
                       $"/vod/{playlist}/{badId}",
                       range: "bytes=0-2",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, bad.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(bad, ct));
                Assert.True(bad.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Equal("bytes=0-3", observedRanges[0]);
            Assert.Equal("bytes=0-3", observedRanges[1]);
            Assert.Equal("bytes=50-60", observedRanges[2]);
            Assert.Equal("bytes=0-2", observedRanges[3]);

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Equal(4, rows.Count);
            Assert.All(rows, row => Assert.NotNull(row.EndedAt));

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(1, journal.GetProperty("total").GetInt32());
            Assert.Equal("stream_unavailable", journal.GetProperty("items")[0].GetProperty("reason").GetString());
            Assert.DoesNotContain(server.BaseUrl, journal.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task VodMalformedRedirectAndInvalidUpstream416AreSourceFailures()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            server.Handler = (request, _) => Task.FromResult(request.Path switch
            {
                "/bad416" => new UpstreamResponse(
                    416,
                    ContentType: "text/plain",
                    ContentRange: "bytes 0-0/10",
                    ContentLength: 0),
                "/badredirect" => new UpstreamResponse(
                    302,
                    Location: "ftp://cdn.example/stream.mp4"),
                "/missingredirect" => new UpstreamResponse(302),
                _ => new UpstreamResponse(404)
            });

            var bouquet = await CreateBouquetAsync("B");
            var bad416Id = await CreateStreamingVodAsync("Bad416", VodType.Relay, server.Url("/bad416"));
            var badRedirectId = await CreateStreamingVodAsync(
                "BadRedirect",
                VodType.Relay,
                server.Url("/badredirect"));
            var missingRedirectId = await CreateStreamingVodAsync(
                "MissingRedirect",
                VodType.Relay,
                server.Url("/missingredirect"));
            await SetBouquetContentAsync(
                bouquet,
                ContentType.VideoOnDemand,
                bad416Id,
                badRedirectId,
                missingRedirectId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            using (var bad416 = await SendStreamAsync(
                       $"/vod/{playlist}/{bad416Id}",
                       range: "bytes=0-2",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, bad416.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(bad416, ct));
                Assert.True(bad416.Headers.CacheControl?.NoStore ?? false);
            }

            using (var badRedirect = await SendStreamAsync(
                       $"/vod/{playlist}/{badRedirectId}",
                       range: "bytes=0-1",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, badRedirect.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(badRedirect, ct));
                Assert.True(badRedirect.Headers.CacheControl?.NoStore ?? false);
            }

            using (var missingRedirect = await SendStreamAsync(
                       $"/vod/{playlist}/{missingRedirectId}",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, missingRedirect.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(missingRedirect, ct));
                Assert.True(missingRedirect.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Equal(
                ["/bad416", "/badredirect", "/missingredirect"],
                server.Requests.Select(request => request.Path).ToArray());
            Assert.Equal("bytes=0-2", server.Requests[0].Header("Range"));
            Assert.Equal("bytes=0-1", server.Requests[1].Header("Range"));
            Assert.Null(server.Requests[2].Header("Range"));

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Equal(3, rows.Count);
            Assert.All(rows, row =>
            {
                Assert.Equal(ConnectionStreamKind.Vod, row.StreamKind);
                Assert.NotNull(row.EndedAt);
            });
            Assert.Equal(0, await CountAllStreamProblemsAsync());

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(3, journal.GetProperty("total").GetInt32());
            Assert.All(
                journal.GetProperty("items").EnumerateArray(),
                item => Assert.Equal("stream_unavailable", item.GetProperty("reason").GetString()));
            Assert.DoesNotContain(server.BaseUrl, journal.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task VodRedirectAnswers302WithoutRowOrRangeHandling()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var vodId = await CreateStreamingVodAsync(
                "RedirectMovie",
                VodType.Redirect,
                "https://cdn.example/movie.mp4");
            await SetBouquetContentAsync(bouquet, ContentType.VideoOnDemand, vodId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            using var response = await SendStreamAsync(
                $"/vod/{playlist}/{vodId}",
                range: "bytes=0-1",
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Equal("https://cdn.example/movie.mp4", response.Headers.Location?.ToString());
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Equal(0, await CountConnectionRowsAsync(subscriptionId));
            Assert.Equal(0, await CountAllStreamProblemsAsync());
        }
    }
}

