using System.Net;
using System.Xml;
using System.Xml.Linq;
using Fluxy.Application.Epg.Services;
using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Epg.Utils;
using Fluxy.Core.PlayerApi.ReadModels;
using Fluxy.Core.PlayerApi.Utils;
using Fluxy.Core.Streams.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Fluxy.IntegrationTests.PlayerApi
{
    /// <summary>
    /// Player API EPG parity and windows, cache reuse/TTLs/fail-open, no negative caching and
    /// guard-before-cache behaviour over the real hosts and containers.
    /// </summary>
    public sealed class PlayerApiEpgAndCacheTests : PlayerApiIntegrationTestBase
    {
        public PlayerApiEpgAndCacheTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task FullEpgMatchesTheGuideChannelIdAndShortEpgReturnsTheWindow()
        {
            var ct = TestContext.Current.CancellationToken;
            var now = Fixture.Clock.GetUtcNow();
            var category = await CreateCategoryAsync(ContentType.VideoStream, "EPG Video");
            var package = await CreateBouquetAsync("EPG package");
            var source = await CreateEpgSourceAsync("EPG main source");
            var otherSource = await CreateEpgSourceAsync("EPG other source");
            var streamId = await CreateVideoStreamAsync(
                category,
                "EPG channel",
                logoUrl: "https://logo.test/epg.png",
                epgSourceId: source,
                epgChannelKey: "epg-key",
                archiveDays: 5);

            var previous = Programme(source, "epg-key", "Previous", now.AddHours(-2), now.AddHours(-1), "Prev desc", "en");
            var current = Programme(source, "epg-key", "Current", now.AddMinutes(-30), now.AddMinutes(30), description: "Current desc", language: "de");
            var nextOne = Programme(source, "epg-key", "Next One", now.AddMinutes(31), now.AddMinutes(60));
            var nextTwo = Programme(source, "epg-key", "Next Two", now.AddMinutes(61), now.AddMinutes(90));
            var nextThree = Programme(source, "epg-key", "Next Three", now.AddMinutes(91), now.AddMinutes(120));
            var other = Programme(otherSource, "epg-key", "Other Source", now.AddMinutes(-30), now.AddMinutes(30));
            var programmes = new[] { nextThree, current, previous, nextTwo, nextOne };

            await ReplaceProgrammesAsync(source, programmes, now);
            await ReplaceProgrammesAsync(otherSource, [other], now);
            await SetBouquetContentAsync(package, ContentType.VideoStream, streamId);

            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, [package]);

            using var full = await SendPlayerAsync(
                $"/player_api/{playlistId}/epg/{streamId}",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, full.StatusCode);
            Assert.Equal("application/json; charset=utf-8", full.Content.Headers.ContentType?.ToString());
            Assert.True(full.Headers.CacheControl?.NoStore ?? false);
            var fullRaw = await full.Content.ReadAsStringAsync(ct);
            using var fullDocument = System.Text.Json.JsonDocument.Parse(fullRaw);
            var fullItems = fullDocument.RootElement.EnumerateArray().ToArray();
            Assert.Equal(5, fullItems.Length);
            Assert.Equal(
                ["Previous", "Current", "Next One", "Next Two", "Next Three"],
                fullItems.Select(item => item.GetProperty("title").GetString()).ToArray());
            var expectedChannelId = EpgChannelId.For(source, "epg-key");
            Assert.All(
                fullItems,
                item =>
                {
                    Assert.Equal(expectedChannelId, item.GetProperty("epg_channel_id").GetString());
                    Assert.Equal("epg-key", item.GetProperty("channel_id").GetString());
                    Assert.True(item.GetProperty("channel_has_archive").GetBoolean());
                });

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
                var stored = await repository.ListProgrammesAsync(
                    [new EpgGuideMapping { SourceId = source, ChannelId = "epg-key" }],
                    ct);
                var previousId = stored.Single(row => row.Title == "Previous").Id;
                var currentId = stored.Single(row => row.Title == "Current").Id;
                Assert.Equal(previousId.ToString(), fullItems[0].GetProperty("id").GetString());
                Assert.Equal(currentId.ToString(), fullItems[1].GetProperty("id").GetString());
            }

            Assert.Equal("Prev desc", fullItems[0].GetProperty("description").GetString());
            Assert.Equal("en", fullItems[0].GetProperty("lang").GetString());
            var start = DateTimeOffset.Parse(
                fullItems[0].GetProperty("start_date").GetString()!,
                System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(
                Math.Abs((start - now.AddHours(-2)).TotalMilliseconds) < 0.01,
                $"Start {start:O} should match {now.AddHours(-2):O}.");
            Assert.Equal("de", fullItems[1].GetProperty("lang").GetString());
            Assert.DoesNotContain("Other Source", fullRaw, StringComparison.Ordinal);

            // Parity with the writer and the public /epg XML: the resolved channel id is identical.
            var channelRows = new[]
            {
                new EpgGuideChannelRow
                {
                    SourceId = source,
                    ChannelKey = "epg-key",
                    StreamName = "EPG channel",
                    LogoUrl = "https://logo.test/epg.png",
                    SourceLastEpgUpdatedAt = now
                }
            };
            var written = EpgXmlTvWriter.Write(
                channelRows,
                programmes,
                "Fluxy Streaming panel",
                new EpgChannelIdResolver());
            var writtenChannelId = XDocument.Parse(written, LoadOptions.PreserveWhitespace)
                .Root!.Elements("channel")
                .Single()
                .Attribute("id")!.Value;
            Assert.Equal(expectedChannelId, writtenChannelId);

            using var guide = await SendPlayerAsync($"/epg/{playlistId}", cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, guide.StatusCode);
            var guideDocument = LoadGuide(await guide.Content.ReadAsStringAsync(ct));
            var guideChannel = Assert.Single(
                guideDocument.Root!.Elements("channel"),
                channel => channel.Attribute("id")!.Value == expectedChannelId);
            Assert.NotNull(guideChannel);

            using var shortResponse = await SendPlayerAsync(
                $"/player_api/{playlistId}/short_epg/{streamId}",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, shortResponse.StatusCode);
            using var shortDocument = await ReadPlayerJsonAsync(shortResponse, ct);
            var shortItems = shortDocument.RootElement.EnumerateArray().ToArray();
            Assert.Equal(
                ["Previous", "Current", "Next One", "Next Two"],
                shortItems.Select(item => item.GetProperty("title").GetString()).ToArray());
            Assert.All(
                shortItems,
                item => Assert.Equal(expectedChannelId, item.GetProperty("epg_channel_id").GetString()));
        }

        [Fact]
        public async Task EmptyEpgReturnsAnEmptyArrayAndUnavailableStreamIsRecorded404()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.60";
            var category = await CreateCategoryAsync(ContentType.VideoStream, "EPG Empty Video");
            var package = await CreateBouquetAsync("EPG empty package");
            var source = await CreateEpgSourceAsync("EPG empty source");

            var noMapping = await CreateVideoStreamAsync(category, "No mapping");
            var configuredNoRows = await CreateVideoStreamAsync(
                category,
                "Configured no rows",
                epgSourceId: source,
                epgChannelKey: "empty-key");
            var stopped = await CreateVideoStreamAsync(
                category,
                "Stopped EPG",
                status: VideoStreamStatus.Stopped,
                epgSourceId: source,
                epgChannelKey: "stopped-key");
            var outside = await CreateVideoStreamAsync(category, "Outside EPG");

            await SetBouquetContentAsync(package, ContentType.VideoStream, noMapping, configuredNoRows, stopped);

            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, [package]);

            using (var noMappingResponse = await SendPlayerAsync(
                       $"/player_api/{playlistId}/epg/{noMapping}",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, noMappingResponse.StatusCode);
                Assert.Equal("[]", await noMappingResponse.Content.ReadAsStringAsync(ct));
            }

            using (var noRowsResponse = await SendPlayerAsync(
                       $"/player_api/{playlistId}/short_epg/{configuredNoRows}",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, noRowsResponse.StatusCode);
                Assert.Equal("[]", await noRowsResponse.Content.ReadAsStringAsync(ct));
            }

            var unavailable = new[]
            {
                $"/player_api/{playlistId}/epg/{stopped}",
                $"/player_api/{playlistId}/short_epg/{stopped}",
                $"/player_api/{playlistId}/epg/{outside}",
                $"/player_api/{playlistId}/epg/not-a-uuid"
            };

            foreach (var path in unavailable)
            {
                using var refused = await SendPlayerAsync(
                    path,
                    remoteAddress: remote,
                    cancellationToken: ct);
                Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
                Assert.Equal(PlayerApiNotFoundBody, await refused.Content.ReadAsStringAsync(ct));
                Assert.True(refused.Headers.CacheControl?.NoStore ?? false);
            }

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Equal(unavailable.Length, journal.GetProperty("total").GetInt32());
            Assert.All(
                journal.GetProperty("items").EnumerateArray(),
                item =>
                {
                    Assert.Equal("unknown_id", item.GetProperty("reason").GetString());
                    Assert.Equal(playlistId, item.GetProperty("subscriptionData").GetString());
                });
        }

        [Fact]
        public async Task SuccessfulResponsesAreCachedWithTtlClassesAndTheGuardRunsBeforeCache()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Cache Video");
            var package = await CreateBouquetAsync("Cache package");
            var source = await CreateEpgSourceAsync("Cache EPG source");
            var streamId = await CreateVideoStreamAsync(
                category,
                "Original stream",
                epgSourceId: source,
                epgChannelKey: "cache-key");
            await ReplaceProgrammesAsync(
                source,
                [Programme(source, "cache-key", "Cached programme", Fixture.Clock.GetUtcNow(), Fixture.Clock.GetUtcNow().AddHours(1))],
                Fixture.Clock.GetUtcNow());
            await SetBouquetContentAsync(package, ContentType.VideoStream, streamId);

            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, [package]);

            using var listResponse = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams",
                cancellationToken: ct);
            var listBody = await listResponse.Content.ReadAsStringAsync(ct);
            Assert.Contains("Original stream", listBody, StringComparison.Ordinal);

            using var epgResponse = await SendPlayerAsync(
                $"/player_api/{playlistId}/epg/{streamId}",
                cancellationToken: ct);
            var epgBody = await epgResponse.Content.ReadAsStringAsync(ct);
            Assert.Contains("Cached programme", epgBody, StringComparison.Ordinal);

            using var baseResponse = await SendPlayerAsync(
                $"/player_api/{playlistId}",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, baseResponse.StatusCode);

            var listKey = Fluxy.Application.PlayerApi.Utils.PlayerApiCacheKey.Build(
                "video_streams",
                playlistId,
                null,
                1,
                50);
            var epgKey = Fluxy.Application.PlayerApi.Utils.PlayerApiCacheKey.Build(
                "epg",
                playlistId,
                streamId.ToString());
            var baseKey = Fluxy.Application.PlayerApi.Utils.PlayerApiCacheKey.Build("base_info", playlistId);

            await using var redis = await ConnectRedisAsync();
            var database = redis.GetDatabase();
            Assert.Equal(listBody, (await database.StringGetAsync(listKey)).ToString());
            Assert.Equal(epgBody, (await database.StringGetAsync(epgKey)).ToString());
            Assert.True(await database.KeyExistsAsync(baseKey));

            var listTtl = await database.KeyTimeToLiveAsync(listKey);
            var epgTtl = await database.KeyTimeToLiveAsync(epgKey);
            var baseTtl = await database.KeyTimeToLiveAsync(baseKey);
            Assert.InRange(listTtl!.Value, TimeSpan.FromSeconds(250), TimeSpan.FromSeconds(300));
            Assert.InRange(epgTtl!.Value, TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(60));
            Assert.InRange(baseTtl!.Value, TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(60));

            // A database edit is not seen until the cached entry is gone (TTL-only invalidation).
            await ExecuteSqlAsync(
                "update video_streams set name = @name where id = @id",
                ct,
                ("@name", "Renamed stream"),
                ("@id", streamId));

            using var cachedAgain = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams",
                cancellationToken: ct);
            Assert.Contains("Original stream", await cachedAgain.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);

            await database.KeyDeleteAsync(listKey);

            using var rebuilt = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams",
                cancellationToken: ct);
            var rebuiltBody = await rebuilt.Content.ReadAsStringAsync(ct);
            Assert.Contains("Renamed stream", rebuiltBody, StringComparison.Ordinal);
            Assert.Equal(rebuiltBody, (await database.StringGetAsync(listKey)).ToString());

            // Guard runs before the cache: an expired subscription is refused even though the key exists.
            await ExecuteSqlAsync(
                "update subscriptions set expire_at = @expire where playlist_id = @playlist_id",
                ct,
                ("@expire", Fixture.Clock.GetUtcNow().AddDays(-1)),
                ("@playlist_id", playlistId));

            using var expired = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
            Assert.Equal(PlayerApiNotFoundBody, await expired.Content.ReadAsStringAsync(ct));
            Assert.True(await database.KeyExistsAsync(listKey));
        }

        [Fact]
        public async Task MissesAreNotNegativelyCachedAndRedislessHostsFailOpen()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Redisless Video");
            var package = await CreateBouquetAsync("Redisless package");
            var streamId = await CreateVideoStreamAsync(category, "Redisless stream");
            await SetBouquetContentAsync(package, ContentType.VideoStream, streamId);
            await SeedSubscriptionWithBouquetsAsync(playlistId, [package]);

            var missingVod = Guid.NewGuid().ToString();
            var missingSeries = Guid.NewGuid().ToString();
            var missingStream = Guid.NewGuid().ToString();
            const string remote = "203.0.113.61";

            using (var vodMiss = await SendPlayerAsync(
                       $"/player_api/{playlistId}/vod_info/{missingVod}",
                       remoteAddress: remote,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, vodMiss.StatusCode);
            }

            using (var seriesMiss = await SendPlayerAsync(
                       $"/player_api/{playlistId}/series_info/{missingSeries}",
                       remoteAddress: remote,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, seriesMiss.StatusCode);
            }

            using (var streamMiss = await SendPlayerAsync(
                       $"/player_api/{playlistId}/epg/{missingStream}",
                       remoteAddress: remote,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, streamMiss.StatusCode);
            }

            await using var redis = await ConnectRedisAsync();
            var database = redis.GetDatabase();
            Assert.False(await database.KeyExistsAsync(PlayerApiCacheKeyFor("vod_info", playlistId, missingVod)));
            Assert.False(await database.KeyExistsAsync(PlayerApiCacheKeyFor("series_info", playlistId, missingSeries)));
            Assert.False(await database.KeyExistsAsync(PlayerApiCacheKeyFor("epg", playlistId, missingStream)));

            using var factory = await CreateFactoryAsync(redisConnectionString: string.Empty);
            using var client = CreateFactoryClient(factory);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/player_api/{playlistId}/video_streams");
            request.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, "203.0.113.62");
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Player)");
            using var response = await client.SendAsync(request, ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            var body = await response.Content.ReadAsStringAsync(ct);
            using var document = System.Text.Json.JsonDocument.Parse(body);
            Assert.Equal(1, document.RootElement.GetProperty("total").GetInt32());
            Assert.Equal("Redisless stream", document.RootElement.GetProperty("items")[0].GetProperty("name").GetString());
        }

        private static string PlayerApiCacheKeyFor(string family, string playlistId, string pathId)
            => Fluxy.Application.PlayerApi.Utils.PlayerApiCacheKey.Build(family, playlistId, pathId);

        private static XDocument LoadGuide(string raw)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null
            };

            using var reader = XmlReader.Create(new StringReader(raw), settings);

            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
    }
}
