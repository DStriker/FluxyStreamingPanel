using System.Net;
using System.Text;
using System.Text.Json;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Streaming
{
    public sealed class GeneratedStreamServingIntegrationTests : StreamingIntegrationTestBase
    {
        public GeneratedStreamServingIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        private sealed record ReadyStream(
            Guid StreamId,
            string Playlist,
            Guid SubscriptionId,
            int Pid,
            string? TempFile);

        private async Task<ReadyStream> CreateReadyGeneratedAsync(
            VideoStreamType type,
            bool withPlayToken = false,
            SubscriptionOutputFormat formats =
                SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls)
        {
            EnableFakeFfmpeg();
            var bouquet = await CreateBouquetAsync("Gen B");
            var sources = new List<string>();
            var files = new List<string>();
            var vodItems = new List<Guid>();
            Guid? seriesId = null;
            string? tempFile = null;

            switch (type)
            {
                case VideoStreamType.Permanent:
                    sources.Add("https://cdn.example/live.ts");
                    break;

                case VideoStreamType.OnlineSeries:
                    seriesId = await CreateStreamingSeriesAsync("Online " + Guid.NewGuid().ToString("N")[..6]);
                    await CreateStreamingEpisodeAsync(
                        seriesId.Value,
                        1,
                        1,
                        "Episode",
                        EpisodeType.Relay,
                        "https://cdn.example/episode.mp4");
                    break;

                case VideoStreamType.VodPlaylist:
                    vodItems.Add(await CreateStreamingVodAsync(
                        "Vod " + Guid.NewGuid().ToString("N")[..6],
                        VodType.Relay,
                        "https://cdn.example/vod.mp4"));
                    break;

                case VideoStreamType.FilePlaylist:
                    tempFile = Path.Combine(Path.GetTempPath(), "fluxy-file-" + Guid.NewGuid().ToString("N") + ".mp4");
                    File.WriteAllBytes(tempFile, [1, 2, 3, 4]);
                    files.Add(tempFile);
                    break;
            }

            var streamId = await CreateStreamingVideoAsync(
                "Generated " + type + " " + Guid.NewGuid().ToString("N")[..6],
                type,
                sources,
                VideoStreamStatus.Stopped,
                files: files,
                vodItems: vodItems,
                seriesId: seriesId);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, streamId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                outputFormats: formats,
                playToken: withPlayToken ? "tok123" : null);

            await CreateAdminAndSignInAsync();
            using (var started = await PostAdminJsonAsync($"/admin/video-streams/{streamId}/start", new { }))
            {
                await AssertCodeAsync(started, HttpStatusCode.OK, "video_stream_started");
            }

            var row = (await ReadStreamAsync(streamId))!;
            Assert.Equal(VideoStreamStatus.Running, row.Status);
            Assert.NotNull(row.ProcessPid);

            WriteFakeHlsPackage(
                streamId,
                Encoding.UTF8.GetBytes("AAA"),
                Encoding.UTF8.GetBytes("BBB"));

            return new ReadyStream(streamId, playlist, subscriptionId, row.ProcessPid!.Value, tempFile);
        }

        [Theory]
        [InlineData(VideoStreamType.Permanent)]
        [InlineData(VideoStreamType.OnlineSeries)]
        [InlineData(VideoStreamType.VodPlaylist)]
        [InlineData(VideoStreamType.FilePlaylist)]
        public async Task AllGeneratedTypesServeLiveTsFromFakeSegmentsWithBroadcastPidAndEndOnProcessExit(
            VideoStreamType type)
        {
            var ct = TestContext.Current.CancellationToken;
            var ready = await CreateReadyGeneratedAsync(type);

            try
            {
                using var response = await SendStreamAsync(
                    $"/live/{ready.Playlist}/{ready.StreamId}/ts",
                    range: "bytes=0-1",
                    cancellationToken: ct);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("video/mp2t", response.Content.Headers.ContentType?.MediaType);
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
                Assert.Null(response.Content.Headers.ContentLength);
                Assert.False(response.Headers.Contains("Accept-Ranges"));

                var rows = await ReadConnectionRowsAsync(ready.SubscriptionId, ct);
                var row = Assert.Single(rows);
                Assert.Equal(ready.StreamId, row.StreamId);
                Assert.Equal(ready.Pid, row.BroadcastPid);
                Assert.Null(row.EndedAt);

                var body = await response.Content.ReadAsStreamAsync(ct);
                var buffer = new byte[3];
                var filled = 0;

                while (filled < 3)
                {
                    var read = await body.ReadAsync(buffer.AsMemory(filled, 3 - filled), ct);
                    Assert.True(read > 0);
                    filled += read;
                }

                Assert.Equal("BBB", Encoding.UTF8.GetString(buffer));

                var handle = Fixture.Factory.StreamRunner.Handles[^1];
                handle.SignalExit(1);

                await WaitUntilAsync(async () =>
                    (await ReadConnectionRowsAsync(ready.SubscriptionId, ct))[0].EndedAt is not null);

                await body.CopyToAsync(Stream.Null, ct).WaitAsync(TimeSpan.FromSeconds(5), ct);
                var ended = Assert.Single(await ReadConnectionRowsAsync(ready.SubscriptionId, ct));
                Assert.NotNull(ended.EndedAt);
            }
            finally
            {
                if (ready.TempFile is not null && File.Exists(ready.TempFile))
                {
                    File.Delete(ready.TempFile);
                }
            }
        }

        [Fact]
        public async Task HlsEntryRedirectsToSessionAndPlaylistAndSegmentsReuseOneConnection()
        {
            var ct = TestContext.Current.CancellationToken;
            var ready = await CreateReadyGeneratedAsync(VideoStreamType.Permanent, withPlayToken: true);

            using var entry = await SendStreamAsync(
                $"/live/{ready.Playlist}/{ready.StreamId}/hls?play_token=tok123&session=",
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.Found, entry.StatusCode);
            Assert.True(entry.Headers.CacheControl?.NoStore ?? false);
            var location = entry.Headers.Location!.ToString();
            var sessionRow = Assert.Single(await ReadConnectionRowsAsync(ready.SubscriptionId, ct));
            Assert.Null(sessionRow.EndedAt);
            Assert.Equal(ready.Pid, sessionRow.BroadcastPid);
            Assert.Equal(
                $"/live/{ready.Playlist}/{ready.StreamId}/hls?play_token=tok123&session={sessionRow.Id:D}",
                location);

            using (var playlistResponse = await SendStreamAsync(location, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, playlistResponse.StatusCode);
                Assert.Equal(
                    "application/vnd.apple.mpegurl",
                    playlistResponse.Content.Headers.ContentType?.MediaType);
                Assert.NotNull(playlistResponse.Content.Headers.ContentLength);
                Assert.True(playlistResponse.Headers.CacheControl?.NoStore ?? false);
                var playlist = await ReadBodyAsync(playlistResponse, ct);
                Assert.Contains("#EXTM3U", playlist);
                Assert.Contains($"seg_000001.ts?session={sessionRow.Id:D}&play_token=tok123", playlist);
                Assert.Contains($"seg_000002.ts?session={sessionRow.Id:D}&play_token=tok123", playlist);
                Assert.DoesNotContain("cdn.example", playlist);
            }

            Assert.Single(await ReadConnectionRowsAsync(ready.SubscriptionId, ct));

            using (var segmentResponse = await SendStreamAsync(
                       $"/live/{ready.Playlist}/{ready.StreamId}/hls/seg_000001.ts?session={sessionRow.Id:D}&play_token=tok123",
                       range: "bytes=0-0",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, segmentResponse.StatusCode);
                Assert.Equal("video/mp2t", segmentResponse.Content.Headers.ContentType?.MediaType);
                Assert.Equal(3, segmentResponse.Content.Headers.ContentLength);
                Assert.True(segmentResponse.Headers.CacheControl?.NoStore ?? false);
                Assert.False(segmentResponse.Headers.Contains("Accept-Ranges"));
                Assert.Equal("AAA", await ReadBodyAsync(segmentResponse, ct));
            }

            Assert.Single(await ReadConnectionRowsAsync(ready.SubscriptionId, ct));

            using (var missingSegment = await SendStreamAsync(
                       $"/live/{ready.Playlist}/{ready.StreamId}/hls/seg_000099.ts?session={sessionRow.Id:D}&play_token=tok123",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, missingSegment.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(missingSegment, ct));
                Assert.True(missingSegment.Headers.CacheControl?.NoStore ?? false);
            }

            using (var badSession = await SendStreamAsync(
                       $"/live/{ready.Playlist}/{ready.StreamId}/hls?session={Guid.NewGuid():D}&play_token=tok123",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, badSession.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(badSession, ct));
                Assert.True(badSession.Headers.CacheControl?.NoStore ?? false);
            }

            using (var traversal = await SendStreamAsync(
                       $"/live/{ready.Playlist}/{ready.StreamId}/hls/seg_000001.ts%2F..%2F..%2Findex.m3u8?session={sessionRow.Id:D}&play_token=tok123",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, traversal.StatusCode);
            }

            var foreignBouquet = await CreateBouquetAsync("Foreign B");
            await SetBouquetContentAsync(foreignBouquet, ContentType.VideoStream, ready.StreamId);
            var foreignPlaylist = NewPlaylistId();
            await SeedStreamingSubscriptionAsync(foreignPlaylist, [foreignBouquet], playToken: "tok123");
            using (var foreign = await SendStreamAsync(
                       $"/live/{foreignPlaylist}/{ready.StreamId}/hls?session={sessionRow.Id:D}&play_token=tok123",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(foreign, ct));
            }

            Assert.Single(await ReadConnectionRowsAsync(ready.SubscriptionId, ct));

            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(0, journal.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task IdleSweeperEndsHlsSessionAndLateRequestsAreRefusedNeutrally()
        {
            var ct = TestContext.Current.CancellationToken;
            var ready = await CreateReadyGeneratedAsync(VideoStreamType.Permanent);

            using var entry = await SendStreamAsync(
                $"/live/{ready.Playlist}/{ready.StreamId}/hls",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.Found, entry.StatusCode);
            var location = entry.Headers.Location!.ToString();
            var row = Assert.Single(await ReadConnectionRowsAsync(ready.SubscriptionId, ct));
            Assert.Null(row.EndedAt);

            Fixture.Clock.Advance(TimeSpan.FromSeconds(31));
            var sweeper = Fixture.Factory.Services.GetRequiredService<HlsSessionSweeper>();
            await sweeper.SweepAsync(ct);
            await WaitUntilAsync(async () =>
                (await ReadConnectionRowsAsync(ready.SubscriptionId, ct))[0].EndedAt is not null);

            var ended = Assert.Single(await ReadConnectionRowsAsync(ready.SubscriptionId, ct));
            Assert.NotNull(ended.EndedAt);

            using (var late = await SendStreamAsync(location, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, late.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(late, ct));
                Assert.True(late.Headers.CacheControl?.NoStore ?? false);
            }
        }

        [Fact]
        public async Task ResetAllCancelsGeneratedHlsSessionAndEndsItsRowOnce()
        {
            var ct = TestContext.Current.CancellationToken;
            var ready = await CreateReadyGeneratedAsync(VideoStreamType.Permanent);

            using var entry = await SendStreamAsync(
                $"/live/{ready.Playlist}/{ready.StreamId}/hls",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.Found, entry.StatusCode);
            var location = entry.Headers.Location!.ToString();
            var row = Assert.Single(await ReadConnectionRowsAsync(ready.SubscriptionId, ct));
            Assert.Null(row.EndedAt);

            var csrf = await GetCsrfTokenAsync();
            using (var reset = await PostJsonAsync(
                       $"/admin/subscriptions/{ready.SubscriptionId}/reset-connections",
                       new { },
                       csrf))
            {
                Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
                using var body = await ReadJsonAsync(reset);
                Assert.Equal(1, body.RootElement.GetProperty("resetCount").GetInt32());
            }

            var ended = Assert.Single(await ReadConnectionRowsAsync(ready.SubscriptionId, ct));
            Assert.NotNull(ended.EndedAt);

            using (var late = await SendStreamAsync(location, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, late.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(late, ct));
            }
        }

        [Theory]
        [InlineData(VideoStreamType.Permanent)]
        [InlineData(VideoStreamType.OnlineSeries)]
        [InlineData(VideoStreamType.VodPlaylist)]
        [InlineData(VideoStreamType.FilePlaylist)]
        public async Task GeneratedKindsRespectThePlanOutputGateAndUnknownStreamTypeBeforeConnection(
            VideoStreamType type)
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Gate B");
            var streamId = await CreateStreamingVideoAsync(
                "Gate " + type,
                type,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Running);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, streamId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs);

            using (var forbidden = await SendStreamAsync(
                       $"/live/{playlist}/{streamId}/hls",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(forbidden, ct));
                Assert.True(forbidden.Headers.CacheControl?.NoStore ?? false);
            }

            using (var unknown = await SendStreamAsync(
                       $"/live/{playlist}/{streamId}/mp4",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(unknown, ct));
            }

            Assert.Empty(await ReadConnectionRowsAsync(subscriptionId, ct));

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(2, journal.GetProperty("total").GetInt32());
            Assert.All(
                journal.GetProperty("items").EnumerateArray(),
                item => Assert.Equal("auth_failed", item.GetProperty("reason").GetString()));
        }

        [Theory]
        [InlineData(VideoStreamType.Permanent)]
        [InlineData(VideoStreamType.OnlineSeries)]
        [InlineData(VideoStreamType.VodPlaylist)]
        [InlineData(VideoStreamType.FilePlaylist)]
        public async Task StoppedAndHiddenGeneratedStreamsStayUnknownIdWithNoRow(VideoStreamType type)
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Visibility B");
            var stopped = await CreateStreamingVideoAsync(
                "Stopped " + type,
                type,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            var hidden = await CreateStreamingVideoAsync(
                "Hidden " + type,
                type,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Running);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, stopped);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            foreach (var target in new[] { stopped, hidden })
            {
                using var response = await SendStreamAsync(
                    $"/live/{playlist}/{target}/ts",
                    cancellationToken: ct);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(response, ct));
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Empty(await ReadConnectionRowsAsync(subscriptionId, ct));

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(2, journal.GetProperty("total").GetInt32());
            Assert.All(
                journal.GetProperty("items").EnumerateArray(),
                item => Assert.Equal("unknown_id", item.GetProperty("reason").GetString()));
        }
    }
}
