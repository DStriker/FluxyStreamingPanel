using System.Net;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Epg.Utils;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using StackExchange.Redis;

namespace Fluxy.IntegrationTests.Playlist
{
    /// <summary>
    /// Playlist content and caching over the real pipeline, migrations and Redis: bouquet/kind/
    /// junction traversal with plan-overrides-stored and content deduplication, active filters,
    /// EPG id parity, Enigma2 bouquet name from settings and SID/ESR/encoding, cache reuse with
    /// five-minute TTL, immediate fingerprint invalidation on content/config edits, host-separated
    /// keys, fail-open Redis, no negative caching and guard-before-cache.
    /// </summary>
    public sealed class PlaylistContentAndCacheTests : PlaylistIntegrationTestBase
    {
        public PlaylistContentAndCacheTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task OrderingUsesPlanBouquetsThenKindThenJunctionWithDedupAndActiveFilters()
        {
            var ct = TestContext.Current.CancellationToken;
            var videoCategory = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var audioCategory = await CreateCategoryAsync(ContentType.AudioStream, "Audio", 1);
            var vodCategory = await CreateCategoryAsync(ContentType.VideoOnDemand, "Vod", 1);
            var seriesCategory = await CreateCategoryAsync(ContentType.Series, "Series", 1);

            var first = await CreateBouquetWithOrderAsync("First bouquet", 1);
            var second = await CreateBouquetWithOrderAsync("Second bouquet", 2);
            var stored = await CreateBouquetWithOrderAsync("Stored bouquet", 3);

            var videoOne = await CreateVideoAsync(videoCategory, "V1");
            var videoTwo = await CreateVideoAsync(videoCategory, "V2");
            var videoThree = await CreateVideoAsync(videoCategory, "V3");
            var stopped = await CreateVideoAsync(videoCategory, "Stopped", status: VideoStreamStatus.Stopped);
            var storedVideo = await CreateVideoAsync(videoCategory, "Stored Video");

            var audio = await CreateAudioAsync(audioCategory, "Audio A");
            var vod = await CreateVodAsync(vodCategory, "Vod D");
            var hiddenVod = await CreateVodAsync(vodCategory, "Hidden Vod", status: VodStatus.Inactive);

            var series = await CreateSeriesAsync(seriesCategory, "Series S");
            var episodeOne = await CreateEpisodeAsync(series, 1, 1, null);
            var episodeTwo = await CreateEpisodeAsync(series, 1, 2, "Episode Two");
            var hiddenEpisode = await CreateEpisodeAsync(series, 1, 3, "Episode Hidden", status: EpisodeStatus.Inactive);

            await SetBouquetContentAsync(first, ContentType.VideoStream, videoTwo, videoOne, stopped);
            await SetBouquetContentAsync(second, ContentType.VideoStream, videoOne, videoThree);
            await SetBouquetContentAsync(first, ContentType.AudioStream, audio);
            await SetBouquetContentAsync(first, ContentType.VideoOnDemand, vod, hiddenVod);
            await SetBouquetContentAsync(first, ContentType.Series, series);
            await SetBouquetContentAsync(stored, ContentType.VideoStream, storedVideo);

            // The plan lists its bouquets in [second, first] order, but the effective traversal is
            // the bouquets' own SortOrder (first then second). The subscription's stored bouquet
            // is dormant behind the plan.
            var plan = await CreatePlanWithCapabilitiesAsync(
                "Ordering plan",
                [second, first],
                supportsM3u: true,
                supportsEnigma2: true,
                outputMpegTs: true,
                outputHls: false);
            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [stored],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                tariffPlanId: plan);

            using var response = await SendPlaylistAsync($"/playlist/{playlistId}", "198.51.100.60", cancellationToken: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync(ct);
            Assert.Equal(
                [
                    "V2",
                    "V1",
                    "Audio A",
                    "Vod D",
                    "Series S S01E01",
                    "Episode Two",
                    "V3"
                ],
                ExtInfNames(body));
            Assert.Contains($"\r\nhttp://localhost/live/{playlistId}/{videoTwo:D}/ts\r\n", body, StringComparison.Ordinal);
            Assert.Contains($"\r\nhttp://localhost/live/{playlistId}/{videoThree:D}/ts\r\n", body, StringComparison.Ordinal);
            Assert.Contains($"\r\nhttp://localhost/series/{playlistId}/{episodeOne:D}\r\n", body, StringComparison.Ordinal);
            Assert.Contains($"\r\nhttp://localhost/series/{playlistId}/{episodeTwo:D}\r\n", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Stopped", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Hidden Vod", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Episode Hidden", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Stored Video", body, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Enigma2BouquetNameComesFromSettingsAndRecordsUseSidEsrAndUrlEncoding()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var bouquet = await CreateBouquetAsync("Enigma bouquet");
            var storedSid = ":0:19:ABCD:0:0:0:0:0:0:";
            var videoId = await CreateVideoAsync(
                category,
                "Enigma Channel",
                enigma2Sid: storedSid);
            var plainVideoId = await CreateVideoAsync(category, "Plain Channel", enigma2Sid: null);
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId, plainVideoId);

            var plan = await CreatePlanWithCapabilitiesAsync(
                "Enigma plan",
                [bouquet],
                supportsM3u: true,
                supportsEnigma2: true,
                outputMpegTs: true,
                outputHls: false);
            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                tariffPlanId: plan);

            using (var before = await SendPlaylistAsync(
                       $"/playlist/{playlistId}/enigma2_oe16/ts",
                       "198.51.100.61",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, before.StatusCode);
                Assert.StartsWith("#NAME Fluxy IPTV\r\n", await before.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
            }

            Assert.Single(await PlaylistCacheKeysAsync());

            await PatchEnigma2BouquetNameAsync("My Bouquet");

            var encodedVideoUrl = $"http%3A//localhost/live/{playlistId}/{videoId:D}/ts";
            var encodedPlainUrl = $"http%3A//localhost/live/{playlistId}/{plainVideoId:D}/ts";

            using (var oe16 = await SendPlaylistAsync(
                       $"/playlist/{playlistId}/enigma2_oe16/ts",
                       "198.51.100.61",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, oe16.StatusCode);
                var body = await oe16.Content.ReadAsStringAsync(ct);
                Assert.StartsWith("#NAME My Bouquet\r\n", body, StringComparison.Ordinal);
                Assert.Contains(
                    "#SERVICE 4097" + storedSid + encodedVideoUrl + "\r\n#DESCRIPTION Enigma Channel\r\n",
                    body,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "#SERVICE 4097:0:1:0:0:0:0:0:0:0:" + encodedPlainUrl + "\r\n#DESCRIPTION Plain Channel\r\n",
                    body,
                    StringComparison.Ordinal);
            }

            // The configuration change produced a new fingerprint key.
            Assert.Equal(2, (await PlaylistCacheKeysAsync()).Length);

            using (var dreambox = await SendPlaylistAsync(
                       $"/playlist/{playlistId}/dreambox_oe20/ts",
                       "198.51.100.61",
                       cancellationToken: ct))
            {
                var body = await dreambox.Content.ReadAsStringAsync(ct);
                Assert.Contains(
                    "#SERVICE 1" + storedSid + encodedVideoUrl + "\r\n#DESCRIPTION Enigma Channel\r\n",
                    body,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "#SERVICE 1:0:1:0:0:0:0:0:0:0:" + encodedPlainUrl + "\r\n#DESCRIPTION Plain Channel\r\n",
                    body,
                    StringComparison.Ordinal);
            }

            using (var gigablue = await SendPlaylistAsync(
                       $"/playlist/{playlistId}/gigablue/ts",
                       "198.51.100.61",
                       cancellationToken: ct))
            {
                var body = await gigablue.Content.ReadAsStringAsync(ct);
                Assert.Contains(
                    "#SERVICE 4097:0:1:0:0:0:0:0:0:0:" + encodedVideoUrl + "\r\n#DESCRIPTION Enigma Channel\r\n",
                    body,
                    StringComparison.Ordinal);
            }
        }

        [Fact]
        public async Task EpgTvgIdMatchesThePublicGuideChannelId()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "EPG Video", 1);
            var bouquet = await CreateBouquetAsync("EPG bouquet");
            var source = await CreateEpgSourceAsync("EPG playlist source");
            var videoId = await CreateVideoAsync(
                category,
                "Guide Channel",
                epgSourceId: source,
                epgChannelKey: "guide-key");
            var noEpgId = await CreateVideoAsync(category, "No Guide Channel");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId, noEpgId);

            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:55");

            using var playlist = await SendPlaylistAsync($"/playlist/{playlistId}", "198.51.100.62", cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, playlist.StatusCode);
            var body = await playlist.Content.ReadAsStringAsync(ct);
            var expectedChannelId = EpgChannelId.For(source, "guide-key");
            Assert.Contains($"tvg-id=\"{expectedChannelId}\" tvg-name=\"Guide Channel\"", body, StringComparison.Ordinal);
            Assert.Contains("tvg-id=\"\" tvg-name=\"No Guide Channel\"", body, StringComparison.Ordinal);

            using var guide = await SendPlaylistAsync($"/epg/{playlistId}", "198.51.100.62", cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, guide.StatusCode);
            var raw = await guide.Content.ReadAsStringAsync(ct);
            Assert.Contains($"<channel id=\"{expectedChannelId}\">", raw, StringComparison.Ordinal);
        }

        [Fact]
        public async Task CacheReuseFingerprintInvalidationHostSeparationFailOpenAndNoNegativeCache()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var bouquet = await CreateBouquetAsync("Cache bouquet");
            var videoId = await CreateVideoAsync(category, "Original Channel");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);

            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:55");

            using var first = await SendPlaylistAsync($"/playlist/{playlistId}", "198.51.100.63", cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            var firstBody = await first.Content.ReadAsStringAsync(ct);
            Assert.Contains("Original Channel", firstBody, StringComparison.Ordinal);

            var keys = await PlaylistCacheKeysAsync();
            var firstKey = Assert.Single(keys);
            await using (var redis = await ConnectRedisAsync())
            {
                var database = redis.GetDatabase();
                Assert.Equal(firstBody, (await database.StringGetAsync(firstKey)).ToString());
                var ttl = await database.KeyTimeToLiveAsync(firstKey);
                Assert.InRange(ttl!.Value, TimeSpan.FromSeconds(250), TimeSpan.FromSeconds(300));
            }

            using (var second = await SendPlaylistAsync($"/playlist/{playlistId}", "198.51.100.63", cancellationToken: ct))
            {
                Assert.Equal(firstBody, await second.Content.ReadAsStringAsync(ct));
            }

            Assert.Single(await PlaylistCacheKeysAsync());

            // A visible content edit moves the fingerprint/key immediately; the old key remains
            // until its TTL expires but is never served to the edited playlist.
            await ExecuteSqlAsync(
                "update video_streams set name = @name where id = @id",
                ct,
                ("@name", "Renamed Channel"),
                ("@id", videoId));

            using (var edited = await SendPlaylistAsync($"/playlist/{playlistId}", "198.51.100.63", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
                var editedBody = await edited.Content.ReadAsStringAsync(ct);
                Assert.Contains("Renamed Channel", editedBody, StringComparison.Ordinal);
                Assert.DoesNotContain("Original Channel", editedBody, StringComparison.Ordinal);
            }

            var keysAfterEdit = await PlaylistCacheKeysAsync();
            Assert.Equal(2, keysAfterEdit.Length);
            Assert.Contains(firstKey, keysAfterEdit);
            await using (var redis = await ConnectRedisAsync())
            {
                var database = redis.GetDatabase();
                Assert.Contains(
                    "Original Channel",
                    (await database.StringGetAsync(firstKey)).ToString(),
                    StringComparison.Ordinal);
            }

            // Different host: separate key and body carrying its own base URL.
            using (var otherHost = await SendPlaylistAsync(
                       $"/playlist/{playlistId}",
                       "198.51.100.63",
                       host: "other.example:8443",
                       scheme: "https",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, otherHost.StatusCode);
                var body = await otherHost.Content.ReadAsStringAsync(ct);
                Assert.Contains($"https://other.example:8443/live/{playlistId}/{videoId:D}/ts", body, StringComparison.Ordinal);
                Assert.DoesNotContain("http://localhost", body, StringComparison.Ordinal);
            }

            Assert.Equal(3, (await PlaylistCacheKeysAsync()).Length);

            // Refusals never write a cache entry.
            using (var refused = await SendPlaylistAsync(
                       $"/playlist/{playlistId}/bogus/ts",
                       "198.51.100.64",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await refused.Content.ReadAsStringAsync(ct));
            }

            Assert.Equal(3, (await PlaylistCacheKeysAsync()).Length);

            // Redis unavailable: fail-open, the body is still rendered and returned.
            using (var factory = await CreateFactoryAsync(redisConnectionString: string.Empty))
            using (var client = CreateFactoryClient(factory))
            using (var failOpen = await SendPlaylistAsync(
                       $"/playlist/{playlistId}",
                       "198.51.100.65",
                       client: client,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, failOpen.StatusCode);
                Assert.True(failOpen.Headers.CacheControl?.NoStore ?? false);
                Assert.Equal("audio/x-mpegurl; charset=utf-8", failOpen.Content.Headers.ContentType?.ToString());
                Assert.Contains("Renamed Channel", await failOpen.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
            }

            Assert.Equal(3, (await PlaylistCacheKeysAsync()).Length);

            // Guard runs before the cache: an expired subscription is refused even though keys exist.
            await ExecuteSqlAsync(
                "update subscriptions set expire_at = @expire where playlist_id = @playlist_id",
                ct,
                ("@expire", Fixture.Clock.GetUtcNow().AddDays(-1)),
                ("@playlist_id", playlistId));

            using (var expired = await SendPlaylistAsync($"/playlist/{playlistId}", "198.51.100.66", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await expired.Content.ReadAsStringAsync(ct));
                Assert.True(expired.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Equal(3, (await PlaylistCacheKeysAsync()).Length);
        }

        private static string[] ExtInfNames(string body)
            => body.Split("\r\n", StringSplitOptions.None)
                .Where(line => line.StartsWith("#EXTINF:", StringComparison.Ordinal))
                .Select(line => line[(line.IndexOf(',', StringComparison.Ordinal) + 1)..])
                .ToArray();
    }
}
