using System.Net;
using System.Text.Json;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Epg.Utils;
using Fluxy.Core.PlayerApi.ReadModels;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.IntegrationTests.Infrastructure;

namespace Fluxy.IntegrationTests.PlayerApi
{
    /// <summary>
    /// Player API catalogue content over the real pipeline and migrations: effective bouquets,
    /// active/running filters, dedup, category derivation, pagination/order, VOD/series metadata,
    /// the new series country column, and the no-leak boundary.
    /// </summary>
    public sealed class PlayerApiContentTests : PlayerApiIntegrationTestBase
    {
        public PlayerApiContentTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task PlanBouquetsWinOverStoredAndPlanlessUsesItsOwnBouquets()
        {
            var ct = TestContext.Current.CancellationToken;
            var categoryId = await CreateCategoryAsync(ContentType.VideoStream, "Video category");

            var planBouquet = await CreateBouquetAsync("Plan package");
            var storedBouquet = await CreateBouquetAsync("Stored package");
            var otherBouquet = await CreateBouquetAsync("Other package");

            var planVideo = await CreateVideoStreamAsync(categoryId, "Plan Video");
            var storedVideo = await CreateVideoStreamAsync(categoryId, "Stored Video");
            var otherVideo = await CreateVideoStreamAsync(categoryId, "Other Video");

            await SetBouquetContentAsync(planBouquet, ContentType.VideoStream, planVideo);
            await SetBouquetContentAsync(storedBouquet, ContentType.VideoStream, storedVideo);
            await SetBouquetContentAsync(otherBouquet, ContentType.VideoStream, otherVideo);

            var plan = await CreatePlanAsync("Plan " + NewPlaylistId()[..8], [planBouquet]);
            var planPlaylist = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(
                planPlaylist,
                [storedBouquet],
                tariffPlanId: plan);

            var planlessPlaylist = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(planlessPlaylist, [storedBouquet]);

            using var planResponse = await SendPlayerAsync(
                $"/player_api/{planPlaylist}/video_streams",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, planResponse.StatusCode);
            using var planDocument = await ReadPlayerJsonAsync(planResponse, ct);
            Assert.Equal(
                ["Plan Video"],
                ItemNames(planDocument.RootElement));

            using var planlessResponse = await SendPlayerAsync(
                $"/player_api/{planlessPlaylist}/video_streams",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, planlessResponse.StatusCode);
            using var planlessDocument = await ReadPlayerJsonAsync(planlessResponse, ct);
            Assert.Equal(
                ["Stored Video"],
                ItemNames(planlessDocument.RootElement));
        }

        [Fact]
        public async Task VideoStreamsExposeStreamTypeAndEffectiveHlsCapability()
        {
            var ct = TestContext.Current.CancellationToken;
            var categoryId = await CreateCategoryAsync(ContentType.VideoStream, "Video category");
            var bouquet = await CreateBouquetAsync("Package");

            var permanent = await CreateVideoStreamAsync(categoryId, "Permanent", type: VideoStreamType.Permanent);
            var onDemand = await CreateVideoStreamAsync(categoryId, "OnDemand", type: VideoStreamType.OnDemand);
            var redirect = await CreateVideoStreamAsync(categoryId, "Redirect", type: VideoStreamType.Redirect);
            var onlineSeries = await CreateVideoStreamAsync(
                categoryId,
                "OnlineSeries",
                type: VideoStreamType.OnlineSeries);

            await SetBouquetContentAsync(
                bouquet,
                ContentType.VideoStream,
                permanent,
                onDemand,
                redirect,
                onlineSeries);

            var hlsPlaylist = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(
                hlsPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls);

            var expected = new Dictionary<string, (string StreamType, bool HlsCapable)>
            {
                ["Permanent"] = ("permanent", true),
                ["OnDemand"] = ("ondemand", false),
                ["Redirect"] = ("redirect", false),
                ["OnlineSeries"] = ("onlineseries", true)
            };

            async Task AssertItemsAsync(string path)
            {
                using var response = await SendPlayerAsync(path, cancellationToken: ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var document = await ReadPlayerJsonAsync(response, ct);
                var items = document.RootElement.GetProperty("items").EnumerateArray().ToList();
                Assert.Equal(4, items.Count);
                foreach (var item in items)
                {
                    var name = item.GetProperty("name").GetString()!;
                    var (streamType, hlsCapable) = expected[name];
                    Assert.Equal(streamType, item.GetProperty("stream_type").GetString());
                    Assert.Equal(hlsCapable, item.GetProperty("hls_capable").GetBoolean());
                }
            }

            await AssertItemsAsync($"/player_api/{hlsPlaylist}/video_streams");
            await AssertItemsAsync($"/player_api/{hlsPlaylist}/video_streams/{categoryId}");

            var tsOnlyPlaylist = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(
                tsOnlyPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs);

            using (var tsOnlyResponse = await SendPlayerAsync(
                $"/player_api/{tsOnlyPlaylist}/video_streams",
                cancellationToken: ct))
            {
                using var tsOnlyDocument = await ReadPlayerJsonAsync(tsOnlyResponse, ct);
                var permanentItem = tsOnlyDocument.RootElement.GetProperty("items")
                    .EnumerateArray()
                    .Single(item => item.GetProperty("name").GetString() == "Permanent");
                Assert.Equal("permanent", permanentItem.GetProperty("stream_type").GetString());
                Assert.False(permanentItem.GetProperty("hls_capable").GetBoolean());
            }

            // An attached plan supplies the effective formats: stored MpegTs-only and
            // plan-with-HLS is playable, while stored HLS and a plan without HLS is not.
            var planWithHls = await CreatePlanAsync(
                "Plan with HLS " + NewPlaylistId()[..8],
                [bouquet],
                outputHls: true);
            var planPlaylist = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(
                planPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                tariffPlanId: planWithHls);

            var planWithoutHls = await CreatePlanAsync(
                "Plan without HLS " + NewPlaylistId()[..8],
                [bouquet],
                outputHls: false);
            var storedHlsPlaylist = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(
                storedHlsPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                tariffPlanId: planWithoutHls);

            using (var planResponse = await SendPlayerAsync(
                $"/player_api/{planPlaylist}/video_streams",
                cancellationToken: ct))
            {
                using var planDocument = await ReadPlayerJsonAsync(planResponse, ct);
                var permanentItem = planDocument.RootElement.GetProperty("items")
                    .EnumerateArray()
                    .Single(item => item.GetProperty("name").GetString() == "Permanent");
                Assert.True(permanentItem.GetProperty("hls_capable").GetBoolean());
            }

            using (var storedResponse = await SendPlayerAsync(
                $"/player_api/{storedHlsPlaylist}/video_streams",
                cancellationToken: ct))
            {
                using var storedDocument = await ReadPlayerJsonAsync(storedResponse, ct);
                var permanentItem = storedDocument.RootElement.GetProperty("items")
                    .EnumerateArray()
                    .Single(item => item.GetProperty("name").GetString() == "Permanent");
                Assert.False(permanentItem.GetProperty("hls_capable").GetBoolean());
            }
        }

        [Fact]
        public async Task RunningActiveFiltersDeduplicateAndDeriveCategoriesFromVisibleContent()
        {
            var ct = TestContext.Current.CancellationToken;
            var videoCat1 = await CreateCategoryAsync(ContentType.VideoStream, "Video A", 1);
            var videoCat2 = await CreateCategoryAsync(ContentType.VideoStream, "Video B", 2);
            var videoEmptyCat = await CreateCategoryAsync(ContentType.VideoStream, "Video Empty", 3);
            var audioCat = await CreateCategoryAsync(ContentType.AudioStream, "Audio A", 1);
            var audioEmptyCat = await CreateCategoryAsync(ContentType.AudioStream, "Audio Empty", 2);
            var vodCat = await CreateCategoryAsync(ContentType.VideoOnDemand, "Vod A", 1);
            var vodEmptyCat = await CreateCategoryAsync(ContentType.VideoOnDemand, "Vod Empty", 2);
            var seriesCat = await CreateCategoryAsync(ContentType.Series, "Series A", 1);

            var packageOne = await CreateBouquetAsync("Package One");
            var packageTwo = await CreateBouquetAsync("Package Two");

            var epgSource = await CreateEpgSourceAsync("Player EPG source");
            var bravo = await CreateVideoStreamAsync(
                videoCat1,
                "Bravo",
                logoUrl: "https://logo.test/bravo.png",
                epgSourceId: epgSource,
                epgChannelKey: "bravo-key",
                archiveDays: 7);
            var alpha = await CreateVideoStreamAsync(videoCat2, "Alpha");
            var stopped = await CreateVideoStreamAsync(
                videoEmptyCat,
                "Stopped",
                status: VideoStreamStatus.Stopped);

            var audioRunning = await CreateAudioStreamAsync(audioCat, "Audio Running");
            var audioStopped = await CreateAudioStreamAsync(
                audioEmptyCat,
                "Audio Stopped",
                status: AudioStreamStatus.Stopped);

            var vodActive = await CreateVodAsync(vodCat, "Vod Active");
            var vodInactive = await CreateVodAsync(vodEmptyCat, "Vod Inactive", status: VodStatus.Inactive);

            var seriesActive = await CreateSeriesAsync(seriesCat, "Series Active");
            var seriesInactive = await CreateSeriesAsync(
                await CreateCategoryAsync(ContentType.Series, "Series Empty", 2),
                "Series Inactive",
                status: SeriesStatus.Inactive);

            await SetBouquetContentAsync(
                packageOne,
                ContentType.VideoStream,
                bravo,
                alpha,
                stopped);
            await SetBouquetContentAsync(packageTwo, ContentType.VideoStream, bravo);
            await SetBouquetContentAsync(
                packageOne,
                ContentType.AudioStream,
                audioRunning,
                audioStopped);
            await SetBouquetContentAsync(
                packageOne,
                ContentType.VideoOnDemand,
                vodActive,
                vodInactive);
            await SetBouquetContentAsync(
                packageOne,
                ContentType.Series,
                seriesActive,
                seriesInactive);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetActiveSourceAsync(
                    connection,
                    bravo,
                    "SENTINEL_ACTIVE_SOURCE",
                    ct);
            }

            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, [packageOne, packageTwo]);

            using var videos = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, videos.StatusCode);
            Assert.True(videos.Headers.CacheControl?.NoStore ?? false);
            var videoRaw = await videos.Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain(Sentinel, videoRaw, StringComparison.Ordinal);
            using var videoDocument = JsonDocument.Parse(videoRaw);
            var videoRoot = videoDocument.RootElement;
            Assert.Equal(1, videoRoot.GetProperty("page").GetInt32());
            Assert.Equal(50, videoRoot.GetProperty("limit").GetInt32());
            Assert.Equal(2, videoRoot.GetProperty("total").GetInt32());
            Assert.Equal(["Alpha", "Bravo"], ItemNames(videoRoot));

            var bravoItem = videoRoot.GetProperty("items").EnumerateArray()
                .Single(item => item.GetProperty("name").GetString() == "Bravo");
            Assert.Equal(bravoItem.GetProperty("id").GetString(), bravo.ToString());
            Assert.Equal("https://logo.test/bravo.png", bravoItem.GetProperty("logo").GetString());
            Assert.Equal(EpgChannelId.For(epgSource, "bravo-key"), bravoItem.GetProperty("epg_channel_id").GetString());
            Assert.Equal(videoCat1.ToString(), bravoItem.GetProperty("category_id").GetString());
            Assert.True(bravoItem.GetProperty("has_archive").GetBoolean());
            Assert.Equal(7, bravoItem.GetProperty("archive_days").GetInt32());
            Assert.Equal("permanent", bravoItem.GetProperty("stream_type").GetString());
            Assert.False(bravoItem.GetProperty("hls_capable").GetBoolean());
            Assert.EndsWith(
                "+00:00",
                bravoItem.GetProperty("created_at").GetString()!,
                StringComparison.Ordinal);

            using var categoryVideos = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams/{videoCat2}",
                cancellationToken: ct);
            using var categoryVideosDocument = await ReadPlayerJsonAsync(categoryVideos, ct);
            Assert.Equal(["Alpha"], ItemNames(categoryVideosDocument.RootElement));

            using var unknownCategory = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams/{Guid.NewGuid()}",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, unknownCategory.StatusCode);
            using var unknownCategoryDocument = await ReadPlayerJsonAsync(unknownCategory, ct);
            Assert.Equal(0, unknownCategoryDocument.RootElement.GetProperty("total").GetInt32());
            Assert.Equal(0, unknownCategoryDocument.RootElement.GetProperty("items").GetArrayLength());

            using var videoCategories = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_categories",
                cancellationToken: ct);
            using var videoCategoriesDocument = await ReadPlayerJsonAsync(videoCategories, ct);
            Assert.Equal(
                ["Video A", "Video B"],
                ItemNames(videoCategoriesDocument.RootElement));

            using var audio = await SendPlayerAsync(
                $"/player_api/{playlistId}/audio_streams",
                cancellationToken: ct);
            using var audioDocument = await ReadPlayerJsonAsync(audio, ct);
            Assert.Equal(["Audio Running"], ItemNames(audioDocument.RootElement));

            using var audioCategories = await SendPlayerAsync(
                $"/player_api/{playlistId}/audio_categories",
                cancellationToken: ct);
            using var audioCategoriesDocument = await ReadPlayerJsonAsync(audioCategories, ct);
            Assert.Equal(["Audio A"], ItemNames(audioCategoriesDocument.RootElement));

            using var audioByCategory = await SendPlayerAsync(
                $"/player_api/{playlistId}/audio_streams/{audioCat}",
                cancellationToken: ct);
            using var audioByCategoryDocument = await ReadPlayerJsonAsync(audioByCategory, ct);
            Assert.Equal(["Audio Running"], ItemNames(audioByCategoryDocument.RootElement));

            using var audioEmptyCategory = await SendPlayerAsync(
                $"/player_api/{playlistId}/audio_streams/{audioEmptyCat}",
                cancellationToken: ct);
            using var audioEmptyDocument = await ReadPlayerJsonAsync(audioEmptyCategory, ct);
            Assert.Equal(0, audioEmptyDocument.RootElement.GetProperty("total").GetInt32());

            using var vods = await SendPlayerAsync(
                $"/player_api/{playlistId}/vods",
                cancellationToken: ct);
            using var vodsDocument = await ReadPlayerJsonAsync(vods, ct);
            Assert.Equal(["Vod Active"], ItemNames(vodsDocument.RootElement));

            using var vodCategories = await SendPlayerAsync(
                $"/player_api/{playlistId}/vod_categories",
                cancellationToken: ct);
            using var vodCategoriesDocument = await ReadPlayerJsonAsync(vodCategories, ct);
            Assert.Equal(["Vod A"], ItemNames(vodCategoriesDocument.RootElement));

            using var vodsByCategory = await SendPlayerAsync(
                $"/player_api/{playlistId}/vods/{vodCat}",
                cancellationToken: ct);
            using var vodsByCategoryDocument = await ReadPlayerJsonAsync(vodsByCategory, ct);
            Assert.Equal(["Vod Active"], ItemNames(vodsByCategoryDocument.RootElement));

            using var series = await SendPlayerAsync(
                $"/player_api/{playlistId}/series",
                cancellationToken: ct);
            using var seriesDocument = await ReadPlayerJsonAsync(series, ct);
            Assert.Equal(["Series Active"], ItemNames(seriesDocument.RootElement));

            using var seriesCategories = await SendPlayerAsync(
                $"/player_api/{playlistId}/series_categories",
                cancellationToken: ct);
            using var seriesCategoriesDocument = await ReadPlayerJsonAsync(seriesCategories, ct);
            Assert.Equal(["Series A"], ItemNames(seriesCategoriesDocument.RootElement));

            using var seriesByCategory = await SendPlayerAsync(
                $"/player_api/{playlistId}/series/{seriesCat}",
                cancellationToken: ct);
            using var seriesByCategoryDocument = await ReadPlayerJsonAsync(seriesByCategory, ct);
            Assert.Equal(["Series Active"], ItemNames(seriesByCategoryDocument.RootElement));

            using var emptyVodCategory = await SendPlayerAsync(
                $"/player_api/{playlistId}/vods/{vodEmptyCat}",
                cancellationToken: ct);
            using var emptyVodDocument = await ReadPlayerJsonAsync(emptyVodCategory, ct);
            Assert.Equal(0, emptyVodDocument.RootElement.GetProperty("total").GetInt32());
            Assert.Equal(JsonValueKind.Array, emptyVodDocument.RootElement.GetProperty("items").ValueKind);
            Assert.DoesNotContain("Vod Inactive", emptyVodDocument.RootElement.GetRawText(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task PaginationNormalizesClampsOrdersAndHandlesTiesDeterministically()
        {
            var ct = TestContext.Current.CancellationToken;
            var categoryOne = await CreateCategoryAsync(ContentType.VideoStream, "Category One");
            var categoryTwo = await CreateCategoryAsync(ContentType.VideoStream, "Category Two");

            var alpha = await CreateVideoStreamAsync(categoryOne, "Alpha");
            var bravo = await CreateVideoStreamAsync(categoryOne, "Bravo");
            var sameOne = await CreateVideoStreamAsync(categoryOne, "Same");
            var sameTwo = await CreateVideoStreamAsync(categoryTwo, "Same");
            var package = await CreateBouquetAsync("Paging package");
            await SetBouquetContentAsync(
                package,
                ContentType.VideoStream,
                alpha,
                bravo,
                sameOne,
                sameTwo);

            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, [package]);

            using var clamped = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams?page=0&limit=999",
                cancellationToken: ct);
            using var clampedDocument = await ReadPlayerJsonAsync(clamped, ct);
            Assert.Equal(1, clampedDocument.RootElement.GetProperty("page").GetInt32());
            Assert.Equal(200, clampedDocument.RootElement.GetProperty("limit").GetInt32());
            Assert.Equal(4, clampedDocument.RootElement.GetProperty("total").GetInt32());
            Assert.Equal(["Alpha", "Bravo", "Same", "Same"], ItemNames(clampedDocument.RootElement));

            using var unparsable = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams?page=abc&limit=xyz",
                cancellationToken: ct);
            using var unparsableDocument = await ReadPlayerJsonAsync(unparsable, ct);
            Assert.Equal(1, unparsableDocument.RootElement.GetProperty("page").GetInt32());
            Assert.Equal(50, unparsableDocument.RootElement.GetProperty("limit").GetInt32());

            using var negative = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams?page=-2&limit=0",
                cancellationToken: ct);
            using var negativeDocument = await ReadPlayerJsonAsync(negative, ct);
            Assert.Equal(1, negativeDocument.RootElement.GetProperty("page").GetInt32());
            Assert.Equal(50, negativeDocument.RootElement.GetProperty("limit").GetInt32());

            using var pageTwo = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams?page=2&limit=2",
                cancellationToken: ct);
            using var pageTwoDocument = await ReadPlayerJsonAsync(pageTwo, ct);
            var pageTwoRoot = pageTwoDocument.RootElement;
            Assert.Equal(2, pageTwoRoot.GetProperty("page").GetInt32());
            Assert.Equal(2, pageTwoRoot.GetProperty("limit").GetInt32());
            Assert.Equal(4, pageTwoRoot.GetProperty("total").GetInt32());
            var tiedIds = pageTwoRoot.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("id").GetString())
                .ToArray();
            Assert.Equal(2, tiedIds.Length);
            Assert.Equal(
                new[] { sameOne.ToString(), sameTwo.ToString() }.Order().ToArray(),
                tiedIds.Order().ToArray());

            using var pageTwoAgain = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams?page=2&limit=2",
                cancellationToken: ct);
            using var pageTwoAgainDocument = await ReadPlayerJsonAsync(pageTwoAgain, ct);
            Assert.Equal(
                tiedIds,
                pageTwoAgainDocument.RootElement.GetProperty("items").EnumerateArray()
                    .Select(item => item.GetProperty("id").GetString())
                    .ToArray());

            using var pastEnd = await SendPlayerAsync(
                $"/player_api/{playlistId}/video_streams?page=5&limit=2",
                cancellationToken: ct);
            using var pastEndDocument = await ReadPlayerJsonAsync(pastEnd, ct);
            Assert.Equal(0, pastEndDocument.RootElement.GetProperty("items").GetArrayLength());
            Assert.Equal(4, pastEndDocument.RootElement.GetProperty("total").GetInt32());
            Assert.Equal(5, pastEndDocument.RootElement.GetProperty("page").GetInt32());

            using var malformedCategory = await SendPlayerAsync(
                $"/player_api/{playlistId}/vods/not-a-uuid?page=3&limit=10",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, malformedCategory.StatusCode);
            using var malformedDocument = await ReadPlayerJsonAsync(malformedCategory, ct);
            Assert.Equal(3, malformedDocument.RootElement.GetProperty("page").GetInt32());
            Assert.Equal(10, malformedDocument.RootElement.GetProperty("limit").GetInt32());
            Assert.Equal(0, malformedDocument.RootElement.GetProperty("total").GetInt32());
            Assert.Equal(0, malformedDocument.RootElement.GetProperty("items").GetArrayLength());
        }

        [Fact]
        public async Task VodInfoAndSeriesInfoMapMetadataCountryEpisodesAndRefuseInactiveRows()
        {
            var ct = TestContext.Current.CancellationToken;
            var vodCategory = await CreateCategoryAsync(ContentType.VideoOnDemand, "Vod Metadata");
            var seriesCategory = await CreateCategoryAsync(ContentType.Series, "Series Metadata");
            var package = await CreateBouquetAsync("Metadata package");

            var vodId = await CreateVodAsync(
                vodCategory,
                "Rich Film",
                countryCode: "US",
                imdbId: "tt123",
                posterUrl: "https://poster.test/film.jpg",
                backdropUrl: "https://backdrop.test/film.jpg",
                plot: "Film plot",
                cast: ["Actor One", "Actor Two"],
                director: "Director One",
                genres: ["Drama", "Sci-Fi"],
                releaseDate: new DateOnly(2020, 1, 31),
                rating: 7.5m);
            var minimalVodId = await CreateVodAsync(vodCategory, "Minimal Film");
            var inactiveVodId = await CreateVodAsync(vodCategory, "Hidden Film", status: VodStatus.Inactive);

            var seriesId = await CreateSeriesAsync(
                seriesCategory,
                "Rich Series",
                countryCode: "US",
                imdbId: "tt456",
                posterUrl: "https://poster.test/series.jpg",
                backdropUrl: "https://backdrop.test/series.jpg",
                plot: "Series plot",
                cast: ["Actor One"],
                director: "Director One",
                genres: ["Drama"],
                releaseDate: new DateOnly(2020, 1, 31),
                rating: 8.1m);
            var noCountrySeriesId = await CreateSeriesAsync(seriesCategory, "No Country Series");
            var inactiveSeriesId = await CreateSeriesAsync(
                seriesCategory,
                "Hidden Series",
                status: SeriesStatus.Inactive);

            var s1e1 = await CreateEpisodeAsync(
                seriesId,
                1,
                1,
                "Season 1 Episode 1",
                imdbId: "ttep1",
                imageUrl: "https://image.test/1.jpg",
                plot: "Episode one plot",
                releaseDate: new DateOnly(2020, 2, 1),
                rating: 8.0m);
            var s2e1 = await CreateEpisodeAsync(seriesId, 2, 1, "Season 2 Episode 1");
            var s1e2 = await CreateEpisodeAsync(seriesId, 1, 2, "Season 1 Episode 2");
            var s1e3Inactive = await CreateEpisodeAsync(
                seriesId,
                1,
                3,
                "Hidden Episode",
                status: EpisodeStatus.Inactive);

            await SetBouquetContentAsync(
                package,
                ContentType.VideoOnDemand,
                vodId,
                minimalVodId,
                inactiveVodId);
            await SetBouquetContentAsync(
                package,
                ContentType.Series,
                seriesId,
                noCountrySeriesId,
                inactiveSeriesId);

            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, [package]);

            using var richVod = await SendPlayerAsync(
                $"/player_api/{playlistId}/vod_info/{vodId}",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, richVod.StatusCode);
            Assert.True(richVod.Headers.CacheControl?.NoStore ?? false);
            var richVodRaw = await richVod.Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain(Sentinel, richVodRaw, StringComparison.Ordinal);
            using var richVodDocument = JsonDocument.Parse(richVodRaw);
            var richVodRoot = richVodDocument.RootElement;
            Assert.Equal(vodId.ToString(), richVodRoot.GetProperty("id").GetString());
            Assert.Equal("Rich Film", richVodRoot.GetProperty("name").GetString());
            Assert.Equal(vodCategory.ToString(), richVodRoot.GetProperty("category_id").GetString());
            Assert.Equal(
                ["Drama", "Sci-Fi"],
                richVodRoot.GetProperty("genres").EnumerateArray().Select(item => item.GetString()).ToArray());
            Assert.Equal("https://poster.test/film.jpg", richVodRoot.GetProperty("cover_image_url").GetString());
            Assert.Equal(7.5m, richVodRoot.GetProperty("rating").GetDecimal());
            Assert.Equal("tt123", richVodRoot.GetProperty("imdb_id").GetString());
            Assert.Equal("https://backdrop.test/film.jpg", richVodRoot.GetProperty("backdrop_url").GetString());
            Assert.Equal("Film plot", richVodRoot.GetProperty("description").GetString());
            Assert.Equal(["Actor One", "Actor Two"], richVodRoot.GetProperty("cast").EnumerateArray().Select(i => i.GetString()).ToArray());
            Assert.Equal("Director One", richVodRoot.GetProperty("director").GetString());
            Assert.Equal("2020-01-31", richVodRoot.GetProperty("release_date").GetString());
            Assert.Equal("US", richVodRoot.GetProperty("country").GetString());
            Assert.EndsWith("+00:00", richVodRoot.GetProperty("created_at").GetString()!, StringComparison.Ordinal);

            using var minimalVod = await SendPlayerAsync(
                $"/player_api/{playlistId}/vod_info/{minimalVodId}",
                cancellationToken: ct);
            using var minimalDocument = await ReadPlayerJsonAsync(minimalVod, ct);
            Assert.Equal(JsonValueKind.Null, minimalDocument.RootElement.GetProperty("imdb_id").ValueKind);
            Assert.Equal(JsonValueKind.Null, minimalDocument.RootElement.GetProperty("country").ValueKind);
            Assert.Equal(JsonValueKind.Null, minimalDocument.RootElement.GetProperty("rating").ValueKind);

            using var richSeries = await SendPlayerAsync(
                $"/player_api/{playlistId}/series_info/{seriesId}",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, richSeries.StatusCode);
            var richSeriesRaw = await richSeries.Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain(Sentinel, richSeriesRaw, StringComparison.Ordinal);
            using var richSeriesDocument = JsonDocument.Parse(richSeriesRaw);
            var richSeriesRoot = richSeriesDocument.RootElement;
            Assert.Equal("US", richSeriesRoot.GetProperty("country").GetString());
            Assert.Equal("tt456", richSeriesRoot.GetProperty("imdb_id").GetString());
            Assert.Equal("https://poster.test/series.jpg", richSeriesRoot.GetProperty("cover_image_url").GetString());
            Assert.Equal(8.1m, richSeriesRoot.GetProperty("rating").GetDecimal());

            var episodes = richSeriesRoot.GetProperty("episodes").EnumerateArray().ToArray();
            Assert.Equal(3, episodes.Length);
            Assert.Equal([s1e1.ToString(), s1e2.ToString(), s2e1.ToString()], episodes.Select(e => e.GetProperty("id").GetString()).ToArray());
            Assert.Equal([1, 1, 2], episodes.Select(e => e.GetProperty("season").GetInt32()).ToArray());
            Assert.Equal([1, 2, 1], episodes.Select(e => e.GetProperty("episode").GetInt32()).ToArray());
            Assert.Equal("Season 1 Episode 1", episodes[0].GetProperty("name").GetString());
            Assert.Equal("ttep1", episodes[0].GetProperty("imdb_id").GetString());
            Assert.Equal("https://image.test/1.jpg", episodes[0].GetProperty("image_url").GetString());
            Assert.Equal("Episode one plot", episodes[0].GetProperty("description").GetString());
            Assert.Equal("2020-02-01", episodes[0].GetProperty("release_date").GetString());
            Assert.Equal(8.0m, episodes[0].GetProperty("rating").GetDecimal());
            Assert.DoesNotContain(
                s1e3Inactive.ToString(),
                richSeriesRaw,
                StringComparison.OrdinalIgnoreCase);

            using var noCountrySeries = await SendPlayerAsync(
                $"/player_api/{playlistId}/series_info/{noCountrySeriesId}",
                cancellationToken: ct);
            using var noCountryDocument = await ReadPlayerJsonAsync(noCountrySeries, ct);
            Assert.Equal(JsonValueKind.Null, noCountryDocument.RootElement.GetProperty("country").ValueKind);
            Assert.Equal(0, noCountryDocument.RootElement.GetProperty("episodes").GetArrayLength());

            const string remote = "203.0.113.50";
            using (var inactiveVod = await SendPlayerAsync(
                       $"/player_api/{playlistId}/vod_info/{inactiveVodId}",
                       remoteAddress: remote,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, inactiveVod.StatusCode);
                Assert.Equal(PlayerApiNotFoundBody, await inactiveVod.Content.ReadAsStringAsync(ct));
            }

            using (var inactiveSeries = await SendPlayerAsync(
                       $"/player_api/{playlistId}/series_info/{inactiveSeriesId}",
                       remoteAddress: remote,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, inactiveSeries.StatusCode);
                Assert.Equal(PlayerApiNotFoundBody, await inactiveSeries.Content.ReadAsStringAsync(ct));
            }

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Equal(2, journal.GetProperty("total").GetInt32());
            Assert.All(
                journal.GetProperty("items").EnumerateArray(),
                item =>
                {
                    Assert.Equal("unknown_id", item.GetProperty("reason").GetString());
                    Assert.Equal(playlistId, item.GetProperty("subscriptionData").GetString());
                });
        }

        [Fact]
        public async Task NoCatalogResponseLeaksAdminSourceOrSecretFields()
        {
            var ct = TestContext.Current.CancellationToken;
            var videoCat = await CreateCategoryAsync(ContentType.VideoStream, "NoLeak Video");
            var audioCat = await CreateCategoryAsync(ContentType.AudioStream, "NoLeak Audio");
            var vodCat = await CreateCategoryAsync(ContentType.VideoOnDemand, "NoLeak Vod");
            var seriesCat = await CreateCategoryAsync(ContentType.Series, "NoLeak Series");
            var package = await CreateBouquetAsync("NoLeak package");

            var epgSource = await CreateEpgSourceAsync("NoLeak source");
            var videoId = await CreateVideoStreamAsync(
                videoCat,
                "NoLeak stream",
                logoUrl: "https://logo.test/noleak.png",
                epgSourceId: epgSource,
                epgChannelKey: "noleak-key",
                archiveDays: 2);
            var audioId = await CreateAudioStreamAsync(audioCat, "NoLeak audio");
            var vodId = await CreateVodAsync(vodCat, "NoLeak film");
            var seriesId = await CreateSeriesAsync(seriesCat, "NoLeak series");
            await CreateEpisodeAsync(seriesId, 1, 1, "NoLeak episode");

            await SetBouquetContentAsync(package, ContentType.VideoStream, videoId);
            await SetBouquetContentAsync(package, ContentType.AudioStream, audioId);
            await SetBouquetContentAsync(package, ContentType.VideoOnDemand, vodId);
            await SetBouquetContentAsync(package, ContentType.Series, seriesId);

            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, [package]);

            var paths = new[]
            {
                $"/player_api/{playlistId}",
                $"/player_api/{playlistId}/video_streams",
                $"/player_api/{playlistId}/video_categories",
                $"/player_api/{playlistId}/audio_streams",
                $"/player_api/{playlistId}/audio_categories",
                $"/player_api/{playlistId}/vods",
                $"/player_api/{playlistId}/vod_categories",
                $"/player_api/{playlistId}/vod_info/{vodId}",
                $"/player_api/{playlistId}/series",
                $"/player_api/{playlistId}/series_categories",
                $"/player_api/{playlistId}/series_info/{seriesId}"
            };

            var forbidden = new HashSet<string>(StringComparer.Ordinal)
            {
                "source",
                "sources",
                "files",
                "active_source",
                "restream_user_agent",
                "restream_proxy",
                "restream_cookies",
                "restream_headers",
                "transcoding_profile_id",
                "transcoding_server_id",
                "archive_server_id",
                "enigma2_sid",
                "delay_minutes",
                "subtitle_url",
                "owner_id",
                "user_id",
                "reseller_id",
                "recaptcha_secret_key"
            };

            foreach (var path in paths)
            {
                using var response = await SendPlayerAsync(path, cancellationToken: ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var raw = await response.Content.ReadAsStringAsync(ct);
                Assert.DoesNotContain(Sentinel, raw, StringComparison.Ordinal);

                using var document = JsonDocument.Parse(raw);
                AssertNoKeys(document.RootElement, forbidden);
            }
        }

        private static string[] ItemNames(JsonElement page)
            => page.GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("name").GetString() ?? string.Empty)
                .ToArray();

        private static void AssertNoKeys(JsonElement element, HashSet<string> forbidden)
        {
            if (element.ValueKind is JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    Assert.DoesNotContain(property.Name, forbidden);
                    AssertNoKeys(property.Value, forbidden);
                }
            }
            else if (element.ValueKind is JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    AssertNoKeys(item, forbidden);
                }
            }
        }
    }
}
