using System.Net;
using System.Text;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Servers.Utils;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Playlist;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Streaming
{
    /// <summary>
    /// Public stream access, guard refusals, visibility, stream-type rules, deferred P3b kinds and
    /// redirect fast-path over the real HTTP pipeline.
    /// </summary>
    public sealed class StreamRelayAccessIntegrationTests : StreamingIntegrationTestBase
    {
        private const string PlayToken = "play-token-secret";
        private const string Mac = "AA:BB:CC:DD:EE:FF";

        public StreamRelayAccessIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task PlaylistIdHlsRequestFallsBackToTsRelaysRawBytesAndRecordsConnectionLifecycle()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            var source = server.Url("/source.ts");
            server.Handler = (_, _) => Task.FromResult(new UpstreamResponse(
                200,
                Encoding.ASCII.GetBytes("video-bytes"),
                ContentType: "video/mp2t"));

            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync("News", VideoStreamType.OnDemand, [source]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                playToken: PlayToken);

            Fixture.GeoIp.Set(RemoteAddress, "DE", 64500, "Example ISP");

            using var response = await SendStreamAsync(
                $"/live/{playlist}/{videoId}/hls",
                headers: new Dictionary<string, string>
                {
                    ["Cookie"] = "session=secret",
                    ["Authorization"] = "Bearer secret",
                    ["X-Custom"] = "client-value"
                },
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("video-bytes", await ReadBodyAsync(response, ct));
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Equal("video/mp2t", response.Content.Headers.ContentType?.ToString());
            Assert.Null(response.Content.Headers.ContentRange);
            Assert.False(response.Headers.TryGetValues("Accept-Ranges", out _));

            var upstream = Assert.Single(server.Requests);
            Assert.Equal("/source.ts", upstream.Path);
            Assert.Equal("FluxyRelay/1.0", upstream.Header("User-Agent"));
            Assert.Null(upstream.Header("Cookie"));
            Assert.Null(upstream.Header("Authorization"));
            Assert.Null(upstream.Header("X-Custom"));

            var row = Assert.Single(await ReadConnectionRowsAsync(subscriptionId, ct));
            Assert.Equal(ConnectionStreamKind.VideoStream, row.StreamKind);
            Assert.Equal(videoId, row.StreamId);
            Assert.Equal(MainServer.Id, row.ServerId);
            Assert.Equal(RemoteAddress, row.Ip);
            Assert.Equal("Mozilla/5.0 (Player)", row.UserAgent);
            Assert.Equal("DE", row.CountryCode);
            Assert.Equal("Example ISP", row.Isp);
            Assert.NotNull(row.EndedAt);
            Assert.True(row.EndedAt >= row.StartedAt);

            var activeSource = await ExecuteScalarAsync<string>(
                "select active_source from video_streams where id = @id",
                ct,
                ("@id", videoId));
            Assert.Equal(source, activeSource);

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(0, journal.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task MacPlusPlayTokenAccessWorksWrongAndMissingTokensAreNeutralAndNotLogged()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            var source = server.Url("/audio");
            server.Handler = (_, _) => Task.FromResult(new UpstreamResponse(
                200,
                Encoding.ASCII.GetBytes("audio-bytes"),
                ContentType: "audio/mpeg"));

            var bouquet = await CreateBouquetAsync("B");
            var audioId = await CreateStreamingAudioAsync("Radio", AudioStreamType.OnDemand, [source]);
            await SetBouquetContentAsync(bouquet, ContentType.AudioStream, audioId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                magMac: Mac,
                playToken: PlayToken);

            using (var wrong = await SendStreamAsync(
                       $"/audio/{Mac}/{audioId}/ts?play_token=old-token",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(wrong, ct));
                Assert.True(wrong.Headers.CacheControl?.NoStore ?? false);
            }

            using (var missing = await SendStreamAsync($"/audio/{Mac}/{audioId}/ts", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(missing, ct));
            }

            using (var malformed = await SendStreamAsync(
                       $"/audio/not-a-mac/{audioId}/ts?play_token={PlayToken}",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(malformed, ct));
            }

            using (var allowed = await SendStreamAsync(
                       $"/audio/{Mac}/{audioId}/ts?play_token={PlayToken}",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
                Assert.Equal("audio-bytes", await ReadBodyAsync(allowed, ct));
            }

            using (var playlistForm = await SendStreamAsync(
                       $"/audio/{playlist}/{audioId}/ts?play_token=bogus",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, playlistForm.StatusCode);
                Assert.Equal("audio-bytes", await ReadBodyAsync(playlistForm, ct));
            }

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Equal(2, rows.Count);
            Assert.All(rows, row =>
            {
                Assert.Equal(ConnectionStreamKind.AudioStream, row.StreamKind);
                Assert.Equal(audioId, row.StreamId);
                Assert.NotNull(row.EndedAt);
            });
            Assert.Equal(2, server.Requests.Count);

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(3, journal.GetProperty("total").GetInt32());
            var raw = journal.GetRawText();
            Assert.DoesNotContain("old-token", raw, StringComparison.Ordinal);
            Assert.DoesNotContain(PlayToken, raw, StringComparison.Ordinal);
            Assert.Equal(
                2,
                journal.GetProperty("items").EnumerateArray()
                    .Count(item => item.GetProperty("reason").GetString() == "auth_failed"));
            Assert.Equal(
                1,
                journal.GetProperty("items").EnumerateArray()
                    .Count(item => item.GetProperty("reason").GetString() == "unknown_id"));
            Assert.All(
                journal.GetProperty("items").EnumerateArray()
                    .Where(item => item.GetProperty("reason").GetString() == "auth_failed"),
                item => Assert.Equal(Mac, item.GetProperty("subscriptionData").GetString()));
            Assert.Equal(
                "not-a-mac",
                journal.GetProperty("items").EnumerateArray()
                    .Single(item => item.GetProperty("reason").GetString() == "unknown_id")
                    .GetProperty("subscriptionData").GetString());
        }

        [Fact]
        public async Task MacPlusPlayTokenAccessWorksForVodAndSeriesAndRefusesBadTokens()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var server = new FakeUpstreamServer();
            server.Handler = (request, _) => Task.FromResult(request.Path switch
            {
                "/vod" => new UpstreamResponse(
                    200,
                    Encoding.ASCII.GetBytes("vod-bytes"),
                    ContentType: "video/mp4"),
                "/episode" => new UpstreamResponse(
                    200,
                    Encoding.ASCII.GetBytes("episode-bytes"),
                    ContentType: "video/mp4"),
                _ => new UpstreamResponse(404)
            });

            var bouquet = await CreateBouquetAsync("B");
            var vodId = await CreateStreamingVodAsync("Movie", VodType.Relay, server.Url("/vod"));
            var seriesId = await CreateStreamingSeriesAsync("Show");
            var episodeId = await CreateStreamingEpisodeAsync(
                seriesId,
                1,
                1,
                "Pilot",
                EpisodeType.Relay,
                server.Url("/episode"));
            await SetBouquetContentAsync(bouquet, ContentType.VideoOnDemand, vodId);
            await SetBouquetContentAsync(bouquet, ContentType.Series, seriesId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                magMac: Mac,
                playToken: PlayToken);

            using (var wrong = await SendStreamAsync(
                       $"/vod/{Mac}/{vodId}?play_token=old-token",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(wrong, ct));
                Assert.True(wrong.Headers.CacheControl?.NoStore ?? false);
            }

            using (var missing = await SendStreamAsync(
                       $"/series/{Mac}/{episodeId}",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(missing, ct));
                Assert.True(missing.Headers.CacheControl?.NoStore ?? false);
            }

            using (var allowedVod = await SendStreamAsync(
                       $"/vod/{Mac}/{vodId}?play_token={PlayToken}",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, allowedVod.StatusCode);
                Assert.Equal("vod-bytes", await ReadBodyAsync(allowedVod, ct));
            }

            using (var allowedSeries = await SendStreamAsync(
                       $"/series/{Mac}/{episodeId}?play_token={PlayToken}",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, allowedSeries.StatusCode);
                Assert.Equal("episode-bytes", await ReadBodyAsync(allowedSeries, ct));
            }

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            Assert.Equal(2, rows.Count);
            var vodRow = rows.Single(row => row.StreamKind == ConnectionStreamKind.Vod);
            Assert.Equal(vodId, vodRow.StreamId);
            Assert.NotNull(vodRow.EndedAt);
            var seriesRow = rows.Single(row => row.StreamKind == ConnectionStreamKind.Series);
            Assert.Equal(episodeId, seriesRow.StreamId);
            Assert.NotNull(seriesRow.EndedAt);

            Assert.Equal(2, server.Requests.Count);
            Assert.Equal(["/vod", "/episode"], server.Requests.Select(request => request.Path).ToArray());

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(2, journal.GetProperty("total").GetInt32());
            Assert.All(
                journal.GetProperty("items").EnumerateArray(),
                item => Assert.Equal("auth_failed", item.GetProperty("reason").GetString()));
            var raw = journal.GetRawText();
            Assert.DoesNotContain("old-token", raw, StringComparison.Ordinal);
            Assert.DoesNotContain(PlayToken, raw, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ExpiredBlockedAndBlacklistedSubscriptionsStayNeutral404()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "News",
                VideoStreamType.OnDemand,
                ["https://cdn.example/live.ts"]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);

            const string expiredIp = "203.0.113.61";
            var expiredPlaylist = NewPlaylistId();
            await SeedStreamingSubscriptionAsync(
                expiredPlaylist,
                [bouquet],
                expireAt: Fixture.Clock.GetUtcNow().AddSeconds(-1));

            using (var expired = await SendStreamAsync(
                       $"/live/{expiredPlaylist}/{videoId}/ts",
                       remoteAddress: expiredIp,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(expired, ct));
                Assert.True(expired.Headers.CacheControl?.NoStore ?? false);
            }

            const string blockedIp = "203.0.113.62";
            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var blockedOwner = await TestDataSeeder.CreateUserAsync(
                    scope.ServiceProvider,
                    "blocked-owner",
                    "Password1",
                    UserRole.Client,
                    UserStatus.Blocked,
                    cancellationToken: ct);
                var blockedPlaylist = NewPlaylistId();
                await SeedStreamingSubscriptionAsync(
                    blockedPlaylist,
                    [bouquet],
                    ownerId: blockedOwner);

                using var blocked = await SendStreamAsync(
                    $"/live/{blockedPlaylist}/{videoId}/ts",
                    remoteAddress: blockedIp,
                    cancellationToken: ct);
                Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(blocked, ct));
            }

            const string blacklistedIp = "203.0.113.63";
            var blacklistedPlaylist = NewPlaylistId();
            await SeedStreamingSubscriptionAsync(blacklistedPlaylist, [bouquet]);
            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await AddBlacklistEntryAsync(
                    scope.ServiceProvider,
                    BlacklistType.Ip,
                    blacklistedIp,
                    cancellationToken: ct);
            }

            using (var blocked = await SendStreamAsync(
                       $"/live/{blacklistedPlaylist}/{videoId}/ts",
                       remoteAddress: blacklistedIp,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(blocked, ct));
                Assert.True(blocked.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Equal(0, await CountConnectionRowsAsync(
                await SubscriptionIdOfAsync(expiredPlaylist)));

            await CreateAdminAndSignInAsync();
            Assert.Equal(
                "subscription_expired",
                (await ReadApiRequestFailuresAsync(expiredIp, ct))
                    .GetProperty("items")[0].GetProperty("reason").GetString());
            Assert.Equal(
                "user_blocked",
                (await ReadApiRequestFailuresAsync(blockedIp, ct))
                    .GetProperty("items")[0].GetProperty("reason").GetString());
            Assert.Equal(
                "blacklisted",
                (await ReadApiRequestFailuresAsync(blacklistedIp, ct))
                    .GetProperty("items")[0].GetProperty("reason").GetString());
        }

        [Fact]
        public async Task RequireUserAgentRefusalStaysNeutral404()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "News",
                VideoStreamType.OnDemand,
                ["https://cdn.example/live.ts"]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            await SeedStreamingSubscriptionAsync(playlist, [bouquet]);
            await SetPublicApiSettingsAsync(floodLimit: 1000, requireUserAgent: true);

            using var response = await SendStreamAsync(
                $"/live/{playlist}/{videoId}/ts",
                userAgent: null,
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(response, ct));
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);

            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal("user_agent_required", journal.GetProperty("items")[0].GetProperty("reason").GetString());
        }

        [Fact]
        public async Task ThrottledStreamRequestStaysNeutral404()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.70";
            var bouquet = await CreateBouquetAsync("B");
            var audioId = await CreateStreamingAudioAsync(
                "Radio",
                AudioStreamType.OnDemand,
                ["https://cdn.example/audio"]);
            await SetBouquetContentAsync(bouquet, ContentType.AudioStream, audioId);
            var playlist = NewPlaylistId();
            await SeedStreamingSubscriptionAsync(playlist, [bouquet], magMac: Mac, playToken: PlayToken);
            await SetPublicApiSettingsAsync(floodLimit: 1);

            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var response = await SendStreamAsync(
                    $"/audio/{Mac}/{audioId}/ts?play_token=wrong",
                    remoteAddress: remote,
                    cancellationToken: ct);

                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(response, ct));
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
                Fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            }

            var journal = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Contains(
                journal.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("reason").GetString() == "rate_limited");
        }

        [Fact]
        public async Task UnknownInactiveNonBouquetAndPlanExcludedTargetsAreUnknownId()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var running = await CreateStreamingVideoAsync(
                "Running",
                VideoStreamType.OnDemand,
                ["https://cdn.example/live.ts"]);
            var stopped = await CreateStreamingVideoAsync(
                "Stopped",
                VideoStreamType.OnDemand,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Stopped);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, running, stopped);
            var playlist = NewPlaylistId();
            await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            const string remote = "203.0.113.71";
            using (var unknown = await SendStreamAsync(
                       $"/live/{playlist}/{Guid.NewGuid()}/ts",
                       remoteAddress: remote,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(unknown, ct));
            }

            using (var inactive = await SendStreamAsync(
                       $"/live/{playlist}/{stopped}/ts",
                       remoteAddress: remote,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, inactive.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(inactive, ct));
            }

            var planBouquet = await CreateBouquetAsync("PlanB");
            var storedOnly = await CreateStreamingVideoAsync(
                "StoredOnly",
                VideoStreamType.OnDemand,
                ["https://cdn.example/live.ts"]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, storedOnly);
            await SetBouquetContentAsync(planBouquet, ContentType.VideoStream, running);
            var planId = await CreatePlanAsync(
                "Plan " + Guid.NewGuid().ToString("N")[..8],
                [planBouquet],
                outputMpegTs: true,
                outputHls: true,
                maxConnections: 2);
            var planPlaylist = NewPlaylistId();
            await SeedStreamingSubscriptionAsync(
                planPlaylist,
                [bouquet],
                tariffPlanId: planId);

            using (var excluded = await SendStreamAsync(
                       $"/live/{planPlaylist}/{storedOnly}/ts",
                       remoteAddress: remote,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, excluded.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(excluded, ct));
            }

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Equal(3, journal.GetProperty("total").GetInt32());
            Assert.All(
                journal.GetProperty("items").EnumerateArray(),
                item => Assert.Equal("unknown_id", item.GetProperty("reason").GetString()));
        }

        [Theory]
        [InlineData(VideoStreamType.Permanent)]
        [InlineData(VideoStreamType.OnlineSeries)]
        [InlineData(VideoStreamType.VodPlaylist)]
        [InlineData(VideoStreamType.FilePlaylist)]
        public async Task GeneratedPermanentFamilyWithoutReadyOutputEndsRowAsStreamUnavailable(VideoStreamType type)
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "Generated " + type,
                type,
                ["https://cdn.example/live.ts"],
                VideoStreamStatus.Running);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            using (WithOutputReadyTimeout(0))
            {
                using var response = await SendStreamAsync(
                    $"/live/{playlist}/{videoId}/ts",
                    cancellationToken: ct);

                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(response, ct));
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            }

            var rows = await ReadConnectionRowsAsync(subscriptionId, ct);
            var row = Assert.Single(rows);
            Assert.Equal(ConnectionStreamKind.VideoStream, row.StreamKind);
            Assert.Equal(videoId, row.StreamId);
            Assert.NotNull(row.EndedAt);
            Assert.Equal(0, await CountStreamProblemsAsync(videoId));

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal("stream_unavailable", journal.GetProperty("items")[0].GetProperty("reason").GetString());
        }

        [Fact]
        public async Task UnknownAndForbiddenStreamTypesAreAuthFailedBeforeConnection()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "News",
                VideoStreamType.OnDemand,
                ["https://cdn.example/live.ts"]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs);

            using (var unknown = await SendStreamAsync(
                       $"/live/{playlist}/{videoId}/mp4",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(unknown, ct));
            }

            using (var forbidden = await SendStreamAsync(
                       $"/live/{playlist}/{videoId}/hls",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(forbidden, ct));
            }

            Assert.Equal(0, await CountConnectionRowsAsync(subscriptionId));

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal(2, journal.GetProperty("total").GetInt32());
            Assert.All(
                journal.GetProperty("items").EnumerateArray(),
                item => Assert.Equal("auth_failed", item.GetProperty("reason").GetString()));
        }

        [Fact]
        public async Task RedirectFastPathAnswers302WithoutRowSlotOrLimit()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var videoId = await CreateStreamingVideoAsync(
                "Redirect",
                VideoStreamType.Redirect,
                ["https://cdn.example/live/channel.m3u8"]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(
                playlist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                maxConnections: 1);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.PlantConnectionLogAsync(
                    connection,
                    subscriptionId,
                    ConnectionStreamKind.VideoStream,
                    Guid.NewGuid(),
                    Fixture.Clock.GetUtcNow().AddMinutes(-1),
                    cancellationToken: ct);
            }

            Assert.Equal(1, await CountConnectionRowsAsync(subscriptionId));

            using var response = await SendStreamAsync(
                $"/live/{playlist}/{videoId}/hls",
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            Assert.Equal("https://cdn.example/live/channel.m3u8", response.Headers.Location?.ToString());
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Equal(1, await CountConnectionRowsAsync(subscriptionId));
        }

        [Fact]
        public async Task InvalidRedirectSourceAndRedirectLimitEdgeAreStreamUnavailable()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("B");
            var invalid = await CreateStreamingVideoAsync(
                "InvalidRedirect",
                VideoStreamType.Redirect,
                ["/relative/source"]);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, invalid);
            var playlist = NewPlaylistId();
            var subscriptionId = await SeedStreamingSubscriptionAsync(playlist, [bouquet]);

            using (var response = await SendStreamAsync(
                       $"/live/{playlist}/{invalid}/ts",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal(StreamNotFoundBody, await ReadBodyAsync(response, ct));
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Equal(0, await CountConnectionRowsAsync(subscriptionId));

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(RemoteAddress, ct);
            Assert.Equal("stream_unavailable", journal.GetProperty("items")[0].GetProperty("reason").GetString());
        }

        private async Task<Guid> SubscriptionIdOfAsync(string playlistId)
        {
            var ct = TestContext.Current.CancellationToken;
            var id = await ExecuteScalarAsync<Guid>(
                "select id from subscriptions where playlist_id = @playlist_id",
                ct,
                ("@playlist_id", playlistId));

            return id;
        }
    }
}

