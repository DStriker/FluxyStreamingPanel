using System.Text.Json;
using Fluxy.Application.PlayerApi.Services;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Epg.Utils;
using Fluxy.Core.PlayerApi.Rows;
using Fluxy.Core.Servers.Enums;
using Fluxy.Core.Servers.Models;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Utils;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.UnitTests.PublicAccess;
using Fluxy.UnitTests.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>
    /// Player API service composition: base-info mapping and fallbacks, status/output formats,
    /// page/JSON mapping, malformed category misses, info metadata and country, EPG windows and
    /// cache TTL/null behaviour.
    /// </summary>
    public sealed class PlayerApiServiceTests
    {
        private const string PlaylistId = "0123456789abcdef0123456789abcdef";
        private static readonly Guid SubscriptionId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task BaseInfoMapsSettingsServerAndStoredSubscriptionValues()
        {
            var subscriptions = new FakeSubscriptionRepository
            {
                Row = AccessRow(),
                Detail = Detail(
                    status: SubscriptionStatus.Active,
                    expireAt: Now.AddDays(2),
                    maxConnections: 2,
                    isTrial: false,
                    formats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls)
            };
            var servers = new FakeServerRepository { Server = MainRow(hostname: "host.example", ip: "10.0.0.9", port: 6000) };
            var player = new FakePlayerApiRepository { ActiveConnections = 3 };
            var (service, _, cache) = Build(
                subscriptions,
                servers,
                player,
                settings: Settings("My Panel", "Europe/Berlin"));

            var json = await service.GetBaseInfoJsonAsync(PlaylistId, TestContext.Current.CancellationToken);

            Assert.NotNull(json);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var server = root.GetProperty("server");
            Assert.Equal("My Panel", server.GetProperty("name").GetString());
            Assert.Equal("host.example", server.GetProperty("host").GetString());
            Assert.Equal(6000, server.GetProperty("port").GetInt32());
            Assert.Equal("Europe/Berlin", server.GetProperty("timezone").GetString());

            var subscription = root.GetProperty("subscription");
            Assert.Equal(PlaylistId, subscription.GetProperty("playlist_id").GetString());
            Assert.Equal("active", subscription.GetProperty("status").GetString());
            Assert.Equal(2, subscription.GetProperty("max_connections").GetInt32());
            Assert.False(subscription.GetProperty("is_trial").GetBoolean());
            Assert.Equal(3, subscription.GetProperty("active_connections").GetInt32());
            Assert.Equal(
                ["ts", "hls"],
                subscription.GetProperty("allowed_output_formats")
                    .EnumerateArray()
                    .Select(item => item.GetString())
                    .ToArray());
            var request = Assert.Single(cache.Requests);
            Assert.StartsWith("fluxy:player:v1:", request.Key, StringComparison.Ordinal);
            Assert.Equal(TimeSpan.FromSeconds(60), request.Ttl);
        }

        [Fact]
        public async Task BaseInfoUsesPlanDerivedValuesWhenAttached()
        {
            var subscriptions = new FakeSubscriptionRepository
            {
                Row = AccessRow(),
                Detail = Detail(
                    status: SubscriptionStatus.Trial,
                    tariffPlanName: "Standard",
                    maxConnections: 1,
                    isTrial: false,
                    formats: SubscriptionOutputFormat.MpegTs,
                    derived: new SubscriptionDerivedValues
                    {
                        MaxConnections = 5,
                        IsRestreamer = false,
                        OutputFormats = SubscriptionOutputFormat.Hls,
                        IsStbLock = false,
                        IsCountryLock = false,
                        IsTrial = true,
                        SupportsPlaylist = true,
                        SupportsMag = true,
                        SupportsEnigma2 = true,
                        BouquetIds = []
                    })
            };
            var (service, _, _) = Build(subscriptions, new FakeServerRepository { Server = MainRow() });

            using var document = JsonDocument.Parse(
                await service.GetBaseInfoJsonAsync(PlaylistId, TestContext.Current.CancellationToken) ?? "null");

            var subscription = document.RootElement.GetProperty("subscription");
            Assert.Equal("Standard", subscription.GetProperty("tariff_plan").GetString());
            Assert.Equal("trial", subscription.GetProperty("status").GetString());
            Assert.Equal(5, subscription.GetProperty("max_connections").GetInt32());
            Assert.True(subscription.GetProperty("is_trial").GetBoolean());
            Assert.Equal(
                ["hls"],
                subscription.GetProperty("allowed_output_formats")
                    .EnumerateArray()
                    .Select(item => item.GetString())
                    .ToArray());
        }

        [Theory]
        [InlineData(SubscriptionStatus.Expired, "expired")]
        [InlineData(SubscriptionStatus.Blocked, "blocked")]
        [InlineData(SubscriptionStatus.Active, "active")]
        public async Task BaseInfoSerializesStatusWireName(SubscriptionStatus status, string wireName)
        {
            var subscriptions = new FakeSubscriptionRepository
            {
                Row = AccessRow(),
                Detail = Detail(status: status)
            };
            var (service, _, _) = Build(subscriptions, new FakeServerRepository { Server = MainRow() });

            using var document = JsonDocument.Parse(
                await service.GetBaseInfoJsonAsync(PlaylistId, TestContext.Current.CancellationToken) ?? "null");

            Assert.Equal(wireName, document.RootElement.GetProperty("subscription").GetProperty("status").GetString());
        }

        [Fact]
        public async Task BaseInfoServerFallsBackToIpThenBuiltInDefaults()
        {
            var subscriptions = new FakeSubscriptionRepository { Row = AccessRow(), Detail = Detail() };
            var (service, _, _) = Build(
                subscriptions,
                new FakeServerRepository { Server = MainRow(hostname: null, ip: "10.0.0.9", port: 6001) });

            using var fromIp = JsonDocument.Parse(
                await service.GetBaseInfoJsonAsync(PlaylistId, TestContext.Current.CancellationToken) ?? "null");
            Assert.Equal("10.0.0.9", fromIp.RootElement.GetProperty("server").GetProperty("host").GetString());
            Assert.Equal(6001, fromIp.RootElement.GetProperty("server").GetProperty("port").GetInt32());

            var (missingService, _, _) = Build(subscriptions, new FakeServerRepository { Server = null });
            using var fallback = JsonDocument.Parse(
                await missingService.GetBaseInfoJsonAsync(PlaylistId, TestContext.Current.CancellationToken) ?? "null");
            Assert.Equal("127.0.0.1", fallback.RootElement.GetProperty("server").GetProperty("host").GetString());
            Assert.Equal(5159, fallback.RootElement.GetProperty("server").GetProperty("port").GetInt32());
        }

        [Fact]
        public async Task UnknownPlaylistReturnsNullAndIsNotCached()
        {
            var subscriptions = new FakeSubscriptionRepository { Row = null };
            var (service, _, cache) = Build(subscriptions, new FakeServerRepository());

            var json = await service.GetBaseInfoJsonAsync(PlaylistId, TestContext.Current.CancellationToken);

            Assert.Null(json);
            Assert.Equal(1, cache.Builds);
            Assert.DoesNotContain(cache.Requests, request => cache.Contains(request.Key));
        }

        [Fact]
        public async Task VideoStreamsPageMapsEpgArchiveAndNormalizedPaging()
        {
            var sourceId = Guid.NewGuid();
            var categoryId = Guid.NewGuid();
            var createdAt = Now.AddDays(-1);
            var player = new FakePlayerApiRepository
            {
                VideoStreams = new PlayerApiPageRow<PlayerApiVideoStreamRow>
                {
                    Total = 1,
                    Items =
                    [
                        new PlayerApiVideoStreamRow
                        {
                            Id = Guid.NewGuid(),
                            Name = "News",
                            LogoUrl = "http://example.test/logo.png",
                            CategoryId = categoryId,
                            EpgSourceId = sourceId,
                            EpgChannelKey = "news-key",
                            ArchiveDays = 7,
                            CreatedAt = createdAt,
                            Type = VideoStreamType.Permanent
                        }
                    ]
                }
            };
            var resolver = new FakeEpgChannelIdResolver();
            var (service, _, cache) = Build(
                new FakeSubscriptionRepository(),
                new FakeServerRepository(),
                player,
                resolver: resolver);

            using var document = JsonDocument.Parse(
                await service.GetVideoStreamsJsonAsync(
                    PlaylistId,
                    page: "0",
                    limit: "999",
                    TestContext.Current.CancellationToken));

            var root = document.RootElement;
            Assert.Equal(1, root.GetProperty("page").GetInt32());
            Assert.Equal(200, root.GetProperty("limit").GetInt32());
            Assert.Equal(1, root.GetProperty("total").GetInt32());

            var item = root.GetProperty("items")[0];
            Assert.Equal("News", item.GetProperty("name").GetString());
            Assert.Equal("http://example.test/logo.png", item.GetProperty("logo").GetString());
            Assert.Equal(EpgChannelId.For(sourceId, "news-key"), item.GetProperty("epg_channel_id").GetString());
            Assert.True(item.GetProperty("has_archive").GetBoolean());
            Assert.Equal(7, item.GetProperty("archive_days").GetInt32());
            Assert.Equal("2026-12-29T12:00:00+00:00", item.GetProperty("created_at").GetString());
            Assert.Equal("permanent", item.GetProperty("stream_type").GetString());
            Assert.True(item.GetProperty("hls_capable").GetBoolean());
            Assert.Equal(1, resolver.Calls);
            Assert.Equal(1, player.OutputFormatCalls);
            Assert.Equal(TimeSpan.FromSeconds(300), cache.Requests.Single().Ttl);
        }

        [Theory]
        [InlineData(VideoStreamType.OnDemand, "ondemand", SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls, false)]
        [InlineData(VideoStreamType.Redirect, "redirect", SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls, false)]
        [InlineData(VideoStreamType.OnlineSeries, "onlineseries", SubscriptionOutputFormat.Hls, true)]
        [InlineData(VideoStreamType.VodPlaylist, "vodplaylist", SubscriptionOutputFormat.Hls, true)]
        [InlineData(VideoStreamType.FilePlaylist, "fileplaylist", SubscriptionOutputFormat.Hls, true)]
        [InlineData(VideoStreamType.Permanent, "permanent", SubscriptionOutputFormat.MpegTs, false)]
        [InlineData(VideoStreamType.Permanent, "permanent", SubscriptionOutputFormat.None, false)]
        public async Task VideoStreamsMapStreamTypeAndHlsCapabilityFromKindAndEffectiveFormats(
            VideoStreamType type,
            string wireName,
            SubscriptionOutputFormat formats,
            bool expectedCapable)
        {
            var player = new FakePlayerApiRepository
            {
                OutputFormats = formats,
                VideoStreams = new PlayerApiPageRow<PlayerApiVideoStreamRow>
                {
                    Total = 1,
                    Items =
                    [
                        new PlayerApiVideoStreamRow
                        {
                            Id = Guid.NewGuid(),
                            Name = "Channel",
                            CategoryId = Guid.NewGuid(),
                            ArchiveDays = 0,
                            CreatedAt = Now,
                            Type = type
                        }
                    ]
                }
            };
            var (service, _, _) = Build(new FakeSubscriptionRepository(), new FakeServerRepository(), player);

            using var document = JsonDocument.Parse(
                await service.GetVideoStreamsJsonAsync(
                    PlaylistId,
                    null,
                    null,
                    TestContext.Current.CancellationToken));

            var item = document.RootElement.GetProperty("items")[0];
            Assert.Equal(wireName, item.GetProperty("stream_type").GetString());
            Assert.Equal(expectedCapable, item.GetProperty("hls_capable").GetBoolean());
            Assert.Equal(1, player.OutputFormatCalls);
        }

        [Fact]
        public async Task VideoStreamsByCategoryMapsStreamTypeAndReadsFormatsOnce()
        {
            var categoryId = Guid.NewGuid();
            var player = new FakePlayerApiRepository
            {
                OutputFormats = SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                VideoStreams = new PlayerApiPageRow<PlayerApiVideoStreamRow>
                {
                    Total = 1,
                    Items =
                    [
                        new PlayerApiVideoStreamRow
                        {
                            Id = Guid.NewGuid(),
                            Name = "Channel",
                            CategoryId = categoryId,
                            ArchiveDays = 0,
                            CreatedAt = Now,
                            Type = VideoStreamType.Permanent
                        }
                    ]
                }
            };
            var (service, _, _) = Build(new FakeSubscriptionRepository(), new FakeServerRepository(), player);

            using var document = JsonDocument.Parse(
                await service.GetVideoStreamsByCategoryJsonAsync(
                    PlaylistId,
                    categoryId.ToString(),
                    null,
                    null,
                    TestContext.Current.CancellationToken));

            var item = document.RootElement.GetProperty("items")[0];
            Assert.Equal("permanent", item.GetProperty("stream_type").GetString());
            Assert.True(item.GetProperty("hls_capable").GetBoolean());
            Assert.Equal(1, player.OutputFormatCalls);
        }

        [Fact]
        public async Task VideoStreamWithoutEpgSerializesNullChannelId()
        {
            var player = new FakePlayerApiRepository
            {
                VideoStreams = new PlayerApiPageRow<PlayerApiVideoStreamRow>
                {
                    Total = 1,
                    Items =
                    [
                        new PlayerApiVideoStreamRow
                        {
                            Id = Guid.NewGuid(),
                            Name = "News",
                            CategoryId = Guid.NewGuid(),
                            EpgSourceId = null,
                            EpgChannelKey = null,
                            ArchiveDays = 0,
                            CreatedAt = Now,
                            Type = VideoStreamType.Permanent
                        }
                    ]
                }
            };
            var resolver = new FakeEpgChannelIdResolver();
            var (service, _, _) = Build(
                new FakeSubscriptionRepository(),
                new FakeServerRepository(),
                player,
                resolver: resolver);

            using var document = JsonDocument.Parse(
                await service.GetVideoStreamsJsonAsync(PlaylistId, null, null, TestContext.Current.CancellationToken));

            var item = document.RootElement.GetProperty("items")[0];
            Assert.Equal(JsonValueKind.Null, item.GetProperty("epg_channel_id").ValueKind);
            Assert.False(item.GetProperty("has_archive").GetBoolean());
            Assert.Equal(0, resolver.Calls);
        }

        [Fact]
        public async Task MalformedCategoryAnswersEmptyPageWithoutRepositoryWork()
        {
            var player = new FakePlayerApiRepository();
            var (service, _, _) = Build(new FakeSubscriptionRepository(), new FakeServerRepository(), player);

            using var document = JsonDocument.Parse(
                await service.GetVideoStreamsByCategoryJsonAsync(
                    PlaylistId,
                    "not-a-uuid",
                    "2",
                    "10",
                    TestContext.Current.CancellationToken));

            var root = document.RootElement;
            Assert.Equal(0, root.GetProperty("total").GetInt32());
            Assert.Equal(0, root.GetProperty("items").GetArrayLength());
            Assert.Equal(2, root.GetProperty("page").GetInt32());
            Assert.Equal(10, root.GetProperty("limit").GetInt32());
            Assert.Equal(0, player.VideoCalls);
        }

        [Fact]
        public async Task CategoryAndAudioListsMapItemsAndContentTypes()
        {
            var id = Guid.NewGuid();
            var player = new FakePlayerApiRepository
            {
                Categories = new PlayerApiPageRow<PlayerApiCategoryRow>
                {
                    Total = 1,
                    Items = [new PlayerApiCategoryRow { Id = id, Name = "Sports" }]
                },
                AudioStreams = new PlayerApiPageRow<PlayerApiAudioStreamRow>
                {
                    Total = 1,
                    Items =
                    [
                        new PlayerApiAudioStreamRow
                        {
                            Id = id,
                            Name = "Radio",
                            LogoUrl = "logo",
                            CategoryId = id,
                            CreatedAt = Now
                        }
                    ]
                }
            };
            var (service, _, _) = Build(new FakeSubscriptionRepository(), new FakeServerRepository(), player);

            using var categories = JsonDocument.Parse(
                await service.GetVideoCategoriesJsonAsync(PlaylistId, null, null, TestContext.Current.CancellationToken));
            Assert.Equal(ContentType.VideoStream, player.LastCategoryType);
            Assert.Equal("Sports", categories.RootElement.GetProperty("items")[0].GetProperty("name").GetString());

            using var audio = JsonDocument.Parse(
                await service.GetAudioStreamsJsonAsync(PlaylistId, null, null, TestContext.Current.CancellationToken));
            var item = audio.RootElement.GetProperty("items")[0];
            Assert.Equal("Radio", item.GetProperty("name").GetString());
            Assert.Equal("logo", item.GetProperty("logo").GetString());
            Assert.Equal("2026-12-30T12:00:00+00:00", item.GetProperty("created_at").GetString());
        }

        [Fact]
        public async Task VodInfoMapsMetadataAndCountryAndMissesAreNotCached()
        {
            var id = Guid.NewGuid();
            var player = new FakePlayerApiRepository
            {
                VodInfo = new PlayerApiVodInfoRow
                {
                    Id = id,
                    Name = "Film",
                    CategoryId = id,
                    Genres = ["Drama"],
                    PosterUrl = "poster",
                    Rating = 7.5m,
                    ImdbId = "tt123",
                    BackdropUrl = "backdrop",
                    Plot = "Plot",
                    Cast = ["Actor"],
                    Director = "Director",
                    ReleaseDate = new DateOnly(2020, 1, 31),
                    CountryCode = "US",
                    CreatedAt = Now
                }
            };
            var (service, _, cache) = Build(new FakeSubscriptionRepository(), new FakeServerRepository(), player);

            using var document = JsonDocument.Parse(
                await service.GetVodInfoJsonAsync(PlaylistId, id.ToString(), TestContext.Current.CancellationToken) ?? "null");
            var root = document.RootElement;
            Assert.Equal("Film", root.GetProperty("name").GetString());
            Assert.Equal("poster", root.GetProperty("cover_image_url").GetString());
            Assert.Equal(7.5m, root.GetProperty("rating").GetDecimal());
            Assert.Equal("tt123", root.GetProperty("imdb_id").GetString());
            Assert.Equal("Plot", root.GetProperty("description").GetString());
            Assert.Equal("Director", root.GetProperty("director").GetString());
            Assert.Equal("2020-01-31", root.GetProperty("release_date").GetString());
            Assert.Equal("US", root.GetProperty("country").GetString());

            var missId = Guid.NewGuid().ToString();
            player.VodInfo = null;
            var missing = await service.GetVodInfoJsonAsync(
                PlaylistId,
                missId,
                TestContext.Current.CancellationToken);
            Assert.Null(missing);
            Assert.False(cache.Contains(Fluxy.Application.PlayerApi.Utils.PlayerApiCacheKey.Build(
                "vod_info",
                PlaylistId,
                missId)));

            var malformed = await service.GetVodInfoJsonAsync(
                PlaylistId,
                "not-a-uuid",
                TestContext.Current.CancellationToken);
            Assert.Null(malformed);
        }

        [Fact]
        public async Task SeriesInfoMapsCountryAndActiveEpisodesSortedByRepository()
        {
            var id = Guid.NewGuid();
            var episodeId1 = Guid.NewGuid();
            var episodeId2 = Guid.NewGuid();
            var player = new FakePlayerApiRepository
            {
                SeriesInfo = new PlayerApiSeriesInfoRow
                {
                    Id = id,
                    Name = "Show",
                    CategoryId = id,
                    Genres = ["Drama"],
                    PosterUrl = "poster",
                    Rating = 8.1m,
                    ImdbId = "tt456",
                    BackdropUrl = "backdrop",
                    Plot = "Plot",
                    Cast = ["Actor"],
                    Director = "Director",
                    ReleaseDate = new DateOnly(2020, 1, 31),
                    CountryCode = "US",
                    CreatedAt = Now
                },
                Episodes =
                [
                    new PlayerApiEpisodeRow
                    {
                        Id = episodeId1,
                        SeasonNumber = 1,
                        EpisodeNumber = 2,
                        Name = "Second",
                        ImdbId = "tt789",
                        ImageUrl = "image1",
                        Plot = "Plot1",
                        ReleaseDate = new DateOnly(2020, 2, 2),
                        Rating = 8.0m
                    },
                    new PlayerApiEpisodeRow
                    {
                        Id = episodeId2,
                        SeasonNumber = 2,
                        EpisodeNumber = 1,
                        Name = null,
                        Plot = null
                    }
                ]
            };

            var (service, _, _) = Build(new FakeSubscriptionRepository(), new FakeServerRepository(), player);

            using var document = JsonDocument.Parse(
                await service.GetSeriesInfoJsonAsync(PlaylistId, id.ToString(), TestContext.Current.CancellationToken) ?? "null");
            var root = document.RootElement;
            Assert.Equal("US", root.GetProperty("country").GetString());
            Assert.Equal("poster", root.GetProperty("cover_image_url").GetString());

            var episodes = root.GetProperty("episodes").EnumerateArray().ToArray();
            Assert.Equal(2, episodes.Length);
            Assert.Equal(episodeId1.ToString(), episodes[0].GetProperty("id").GetString());
            Assert.Equal(1, episodes[0].GetProperty("season").GetInt32());
            Assert.Equal(2, episodes[0].GetProperty("episode").GetInt32());
            Assert.Equal("tt789", episodes[0].GetProperty("imdb_id").GetString());
            Assert.Equal("Plot1", episodes[0].GetProperty("description").GetString());
            Assert.Equal(2, episodes[1].GetProperty("season").GetInt32());
        }

        [Fact]
        public async Task FullEpgMapsResolvedChannelIdAndArchiveFlag()
        {
            var sourceId = Guid.NewGuid();
            var programmeId = Guid.NewGuid();
            var player = new FakePlayerApiRepository
            {
                EpgTarget = new PlayerApiEpgTargetRow
                {
                    Id = Guid.NewGuid(),
                    EpgSourceId = sourceId,
                    EpgChannelKey = "raw-key",
                    ArchiveDays = 3
                },
                Programmes =
                [
                    ProgramRow(programmeId, "raw-key", Now, Now.AddHours(1), title: "Programme")
                ]
            };
            var resolver = new FakeEpgChannelIdResolver();
            var (service, _, cache) = Build(
                new FakeSubscriptionRepository(),
                new FakeServerRepository(),
                player,
                resolver: resolver);

            using var document = JsonDocument.Parse(
                await service.GetEpgJsonAsync(
                    PlaylistId,
                    Guid.NewGuid().ToString(),
                    TestContext.Current.CancellationToken) ?? "null");

            var item = Assert.Single(document.RootElement.EnumerateArray());
            Assert.Equal(programmeId.ToString(), item.GetProperty("id").GetString());
            Assert.Equal("raw-key", item.GetProperty("channel_id").GetString());
            Assert.Equal(EpgChannelId.For(sourceId, "raw-key"), item.GetProperty("epg_channel_id").GetString());
            Assert.Equal("Programme", item.GetProperty("title").GetString());
            Assert.True(item.GetProperty("channel_has_archive").GetBoolean());
            Assert.Equal(TimeSpan.FromSeconds(60), cache.Requests.Single().Ttl);
        }

        [Fact]
        public async Task ShortEpgSelectsWindowAroundInjectedClock()
        {
            var now = Now;
            var sourceId = Guid.NewGuid();
            var streamId = Guid.NewGuid();
            var previous = ProgramRow(Guid.NewGuid(), "key", now.AddHours(-1), now.AddMinutes(-1));
            var current = ProgramRow(Guid.NewGuid(), "key", now.AddMinutes(-10), now.AddMinutes(20));
            var next1 = ProgramRow(Guid.NewGuid(), "key", now.AddMinutes(21), now.AddMinutes(40));
            var next2 = ProgramRow(Guid.NewGuid(), "key", now.AddMinutes(41), now.AddMinutes(60));
            var next3 = ProgramRow(Guid.NewGuid(), "key", now.AddMinutes(61), now.AddMinutes(80));
            var player = new FakePlayerApiRepository
            {
                EpgTarget = new PlayerApiEpgTargetRow
                {
                    Id = streamId,
                    EpgSourceId = sourceId,
                    EpgChannelKey = "key",
                    ArchiveDays = 0
                },
                Programmes = [next3, current, previous, next1, next2]
            };
            var (service, _, _) = Build(
                new FakeSubscriptionRepository(),
                new FakeServerRepository(),
                player,
                time: new FakeTimeProvider(now));

            using var document = JsonDocument.Parse(
                await service.GetShortEpgJsonAsync(
                    PlaylistId,
                    streamId.ToString(),
                    TestContext.Current.CancellationToken) ?? "null");

            var titles = document.RootElement.EnumerateArray()
                .Select(item => item.GetProperty("title").GetString())
                .ToArray();
            Assert.Equal([previous.Title, current.Title, next1.Title, next2.Title], titles);
            Assert.All(
                document.RootElement.EnumerateArray(),
                item => Assert.False(item.GetProperty("channel_has_archive").GetBoolean()));
        }

        [Fact]
        public async Task EpgReturnsEmptyArrayWhenMappingOrRowsAreAbsent()
        {
            var streamId = Guid.NewGuid();
            var player = new FakePlayerApiRepository
            {
                EpgTarget = new PlayerApiEpgTargetRow
                {
                    Id = streamId,
                    EpgSourceId = null,
                    EpgChannelKey = null,
                    ArchiveDays = 0
                }
            };
            var (service, _, cache) = Build(new FakeSubscriptionRepository(), new FakeServerRepository(), player);

            var noMapping = await service.GetEpgJsonAsync(
                PlaylistId,
                streamId.ToString(),
                TestContext.Current.CancellationToken);
            Assert.Equal("[]", noMapping);
            Assert.Equal(0, player.ProgrammeCalls);
            Assert.True(cache.Contains(Fluxy.Application.PlayerApi.Utils.PlayerApiCacheKey.Build(
                "epg",
                PlaylistId,
                streamId.ToString())));
        }

        [Fact]
        public async Task EpgReturnsNullAndIsNotCachedWhenStreamUnavailable()
        {
            var player = new FakePlayerApiRepository { EpgTarget = null };
            var (service, _, cache) = Build(new FakeSubscriptionRepository(), new FakeServerRepository(), player);

            var json = await service.GetEpgJsonAsync(
                PlaylistId,
                Guid.NewGuid().ToString(),
                TestContext.Current.CancellationToken);

            Assert.Null(json);
            Assert.Equal(1, cache.Builds);
            Assert.DoesNotContain(cache.Requests, request => cache.Contains(request.Key));
        }

        [Fact]
        public async Task CacheReusesBuiltResponse()
        {
            var subscriptions = new FakeSubscriptionRepository { Row = AccessRow(), Detail = Detail() };
            var player = new FakePlayerApiRepository { ActiveConnections = 1 };
            var (service, _, cache) = Build(subscriptions, new FakeServerRepository(), player);

            var first = await service.GetBaseInfoJsonAsync(PlaylistId, TestContext.Current.CancellationToken);
            var second = await service.GetBaseInfoJsonAsync(PlaylistId, TestContext.Current.CancellationToken);

            Assert.Equal(first, second);
            Assert.Equal(1, cache.Builds);
        }

        private static (PlayerApiService Service, FakePlayerApiRepository Player, FakePlayerApiCache Cache) Build(
            FakeSubscriptionRepository subscriptions,
            FakeServerRepository servers,
            FakePlayerApiRepository? player = null,
            FakeSettingsSnapshotProvider? settings = null,
            FakeEpgChannelIdResolver? resolver = null,
            TimeProvider? time = null)
        {
            player ??= new FakePlayerApiRepository();
            var cache = new FakePlayerApiCache();

            var service = new PlayerApiService(
                subscriptions,
                servers,
                player,
                cache,
                settings ?? new FakeSettingsSnapshotProvider(),
                resolver ?? new FakeEpgChannelIdResolver(),
                time ?? new FakeTimeProvider(Now));

            return (service, player, cache);
        }

        private static FakeSettingsSnapshotProvider Settings(string serviceName, string timeZone)
            => new(FakeSettingsSnapshotProvider.DefaultApplication() with
            {
                ServiceName = serviceName,
                DefaultTimeZone = timeZone
            });

        private static SubscriptionPublicAccessRow AccessRow() => new()
        {
            Id = SubscriptionId,
            ExpireAt = Now.AddDays(2),
            OwnerBlocked = false,
            EffectiveTrial = false,
            IpWhitelist = [],
            UserAgentWhitelist = [],
            IsIspLock = false,
            IsCountryLock = false,
            IsStbLock = false,
            HasPlan = false
        };

        private static SubscriptionDetail Detail(
            SubscriptionStatus status = SubscriptionStatus.Active,
            DateTimeOffset? expireAt = null,
            string? tariffPlanName = null,
            int? maxConnections = null,
            bool isTrial = false,
            SubscriptionOutputFormat formats = SubscriptionOutputFormat.MpegTs,
            SubscriptionDerivedValues? derived = null) => new()
        {
            Id = SubscriptionId,
            UserId = Guid.NewGuid(),
            Username = "owner",
            PlaylistId = PlaylistId,
            ExpireAt = expireAt ?? Now.AddDays(2),
            TariffPlanName = tariffPlanName,
            Status = status,
            MaxConnections = maxConnections,
            IsRestreamer = false,
            IpWhitelist = [],
            UserAgentWhitelist = [],
            IsIspLock = false,
            IsCountryLock = false,
            IsTrial = isTrial,
            OutputFormats = formats,
            IsStbLock = false,
            BouquetIds = [],
            CreatedAt = Now,
            Derived = derived
        };

        private static Server MainRow(
            string? hostname = "hostname",
            string ip = "10.0.0.1",
            int port = 5159) => new()
        {
            Id = Fluxy.Core.Servers.Utils.MainServer.Id,
            Name = "Main server",
            Ip = ip,
            Port = port,
            ClientCount = 0,
            OsName = "Linux",
            NetworkInterface = "eth0",
            Latency = 0,
            Status = ServerStatus.Active,
            GuaranteedSpeedKbps = 0,
            TimeshiftOnly = false,
            Hostname = hostname,
            CountryCodes = [],
            IsMain = true,
            CreatedAt = Now
        };

        private static PlayerApiProgrammeRow ProgramRow(
            Guid id,
            string channelId,
            DateTimeOffset start,
            DateTimeOffset end,
            string? title = null) => new()
        {
            Id = id,
            ChannelId = channelId,
            Title = title ?? "Title-" + id.ToString("N")[..6],
            Language = null,
            StartDate = start,
            EndDate = end,
            Description = null
        };
    }
}
