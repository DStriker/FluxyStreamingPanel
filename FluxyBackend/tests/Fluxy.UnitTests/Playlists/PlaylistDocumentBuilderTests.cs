using Fluxy.Application.Playlists.Utils;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Epg.Utils;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Models;
using Fluxy.Core.Playlists.Rows;
using Fluxy.Core.Playlists.Utils;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.UnitTests.PlayerApi;

namespace Fluxy.UnitTests.Playlists
{
    /// <summary>
    /// The playlist document builder: plan and plan-less capability matrices, bouquet/kind/
    /// junction traversal and content-id deduplication, display metadata and episode fallbacks,
    /// the D22 effective stream-type fallback table, relative link paths and empty content.
    /// </summary>
    public sealed class PlaylistDocumentBuilderTests
    {
        private const string PlaylistId = "0123456789abcdef0123456789abcdef";
        private const string Enigma2Bouquet = "Fluxy IPTV";

        private static readonly Guid SubscriptionId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        private static readonly Guid BouquetA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        private static readonly Guid BouquetB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

        [Theory]
        [InlineData(true, false, SubscriptionOutputFormat.MpegTs, "m3u", PlaylistStreamType.Ts, true)]
        [InlineData(true, false, SubscriptionOutputFormat.MpegTs, "m3u", PlaylistStreamType.Hls, false)]
        [InlineData(true, false, SubscriptionOutputFormat.MpegTs, "enigma2_oe16", PlaylistStreamType.Ts, false)]
        [InlineData(false, true, SubscriptionOutputFormat.Hls, "enigma2_oe16", PlaylistStreamType.Hls, true)]
        [InlineData(false, true, SubscriptionOutputFormat.Hls, "m3u_short", PlaylistStreamType.Hls, false)]
        [InlineData(true, true, SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls, "m3u", PlaylistStreamType.Hls, true)]
        [InlineData(true, true, SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls, "zorro", PlaylistStreamType.Ts, true)]
        [InlineData(false, false, SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls, "m3u", PlaylistStreamType.Ts, false)]
        [InlineData(false, false, SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls, "enigma2_oe16", PlaylistStreamType.Hls, false)]
        public void PlanCapabilityMatrixGatesFamilyAndStreamType(
            bool supportsM3u,
            bool supportsEnigma2,
            SubscriptionOutputFormat formats,
            string slug,
            PlaylistStreamType streamType,
            bool allowed)
        {
            var detail = PlanSubscription(supportsM3u, supportsEnigma2, formats, [BouquetA]);

            var document = Build(detail, slug, streamType);

            Assert.Equal(allowed, document is not null);
        }

        [Fact]
        public void PlanlessUsesPlaylistIdForM3uEnigma2MacForEnigma2AndStoredOutputFormats()
        {
            Assert.NotNull(Build(
                Planless(PlaylistId, enigma2Mac: null, SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls),
                "m3u",
                PlaylistStreamType.Hls));
            Assert.Null(Build(
                Planless(PlaylistId, enigma2Mac: null, SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls),
                "enigma2_oe16",
                PlaylistStreamType.Ts));
            Assert.NotNull(Build(
                Planless(PlaylistId, enigma2Mac: "00:11:22:33:44:55", SubscriptionOutputFormat.MpegTs),
                "enigma2_oe16",
                PlaylistStreamType.Ts));
            Assert.NotNull(Build(
                Planless(PlaylistId, enigma2Mac: "00:11:22:33:44:55", SubscriptionOutputFormat.MpegTs),
                "m3u",
                PlaylistStreamType.Ts));
            Assert.Null(Build(
                Planless(PlaylistId, enigma2Mac: "00:11:22:33:44:55", SubscriptionOutputFormat.MpegTs),
                "enigma2_oe16",
                PlaylistStreamType.Hls));
            Assert.Null(Build(
                Planless(PlaylistId, enigma2Mac: "00:11:22:33:44:55", SubscriptionOutputFormat.None),
                "m3u",
                PlaylistStreamType.Ts));
        }

        [Fact]
        public void TraversesBouquetOrderThenKindOrderAndDeduplicatesContentIdsPreservingFirst()
        {
            var videoX = Guid.Parse("10000000-0000-0000-0000-000000000001");
            var videoY = Guid.Parse("10000000-0000-0000-0000-000000000002");
            var audioId = Guid.Parse("20000000-0000-0000-0000-000000000001");
            var vodId = Guid.Parse("30000000-0000-0000-0000-000000000001");
            var seriesOne = Guid.Parse("40000000-0000-0000-0000-000000000001");
            var seriesTwo = Guid.Parse("40000000-0000-0000-0000-000000000002");
            var episodeOne = Guid.Parse("50000000-0000-0000-0000-000000000001");
            var episodeTwo = Guid.Parse("50000000-0000-0000-0000-000000000002");
            var episodeThree = Guid.Parse("50000000-0000-0000-0000-000000000003");

            var detail = PlanSubscription(
                supportsM3u: true,
                supportsEnigma2: true,
                SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                [BouquetB, BouquetA]);

            var document = Build(
                detail,
                "m3u",
                PlaylistStreamType.Ts,
                videos:
                [
                    VideoRow(BouquetB, videoX, "BX"),
                    VideoRow(BouquetA, videoX, "AX"),
                    VideoRow(BouquetA, videoY, "AY")
                ],
                audios: [AudioRow(BouquetA, audioId, "AA1")],
                vods: [VodRow(BouquetA, vodId, "AV1")],
                series:
                [
                    SeriesRow(BouquetB, seriesOne, "Series One"),
                    SeriesRow(BouquetA, seriesOne, "Series One Duplicate"),
                    SeriesRow(BouquetA, seriesTwo, "Series Two")
                ],
                episodes:
                [
                    EpisodeRow(seriesOne, episodeOne, 1, 1, null),
                    EpisodeRow(seriesOne, episodeTwo, 1, 2, null),
                    EpisodeRow(seriesTwo, episodeThree, 1, 1, null)
                ]);

            Assert.NotNull(document);
            Assert.Equal(
                [
                    "BX",
                    "Series One S01E01",
                    "Series One S01E02",
                    "AY",
                    "AA1",
                    "AV1",
                    "Series Two S01E01"
                ],
                document!.Entries.Select(entry => entry.Name).ToArray());
            Assert.Equal(
                [
                    PlaylistEntryKind.VideoStream,
                    PlaylistEntryKind.Episode,
                    PlaylistEntryKind.Episode,
                    PlaylistEntryKind.VideoStream,
                    PlaylistEntryKind.AudioStream,
                    PlaylistEntryKind.Vod,
                    PlaylistEntryKind.Episode
                ],
                document.Entries.Select(entry => entry.Kind).ToArray());
            Assert.Equal(
                [videoX, episodeOne, episodeTwo, videoY, audioId, vodId, episodeThree],
                document.Entries.Select(entry => entry.ContentId).ToArray());
        }

        [Fact]
        public void MapsMetadataEpgChannelIdAndEpisodeFallbacksAndNormalizesText()
        {
            var epgSource = Guid.Parse("77777777-7777-7777-7777-777777777777");
            var videoId = Guid.Parse("10000000-0000-0000-0000-000000000010");
            var plainVideoId = Guid.Parse("10000000-0000-0000-0000-000000000011");
            var audioId = Guid.Parse("20000000-0000-0000-0000-000000000010");
            var vodId = Guid.Parse("30000000-0000-0000-0000-000000000010");
            var seriesId = Guid.Parse("40000000-0000-0000-0000-000000000010");
            var fallbackEpisode = Guid.Parse("50000000-0000-0000-0000-000000000010");
            var namedEpisode = Guid.Parse("50000000-0000-0000-0000-000000000011");
            var resolver = new FakeEpgChannelIdResolver();

            var detail = PlanSubscription(
                supportsM3u: true,
                supportsEnigma2: true,
                SubscriptionOutputFormat.MpegTs,
                [BouquetA]);

            var document = Build(
                detail,
                "m3u",
                PlaylistStreamType.Ts,
                resolver: resolver,
                videos:
                [
                    VideoRow(
                        BouquetA,
                        videoId,
                        "  Channel\r\nOne  ",
                        category: " News\r\nDesk ",
                        logo: " https://logo.test/v.png ",
                        epgSourceId: epgSource,
                        epgChannelKey: "key one",
                        enigma2Sid: "  :0:19:1234:0:0:0:0:0:0:  "),
                    VideoRow(BouquetA, plainVideoId, "Plain")
                ],
                audios: [AudioRow(BouquetA, audioId, "Audio One")],
                vods: [VodRow(BouquetA, vodId, "Film One")],
                series: [SeriesRow(BouquetA, seriesId, "  Series\r\nOne ", posterUrl: "https://poster.test/s.jpg")],
                episodes:
                [
                    EpisodeRow(seriesId, fallbackEpisode, 2, 3, null, imageUrl: null),
                    EpisodeRow(seriesId, namedEpisode, 2, 4, " Custom\r\nEpisode ", imageUrl: "https://image.test/e.jpg")
                ]);

            Assert.NotNull(document);
            var entries = document!.Entries;
            Assert.Equal(6, entries.Count);

            var video = entries[0];
            Assert.Equal("Channel One", video.Name);
            Assert.Equal("News Desk", video.Category);
            Assert.Equal("https://logo.test/v.png", video.LogoUrl);
            Assert.Equal(EpgChannelId.For(epgSource, "key one"), video.EpgChannelId);
            Assert.Equal(":0:19:1234:0:0:0:0:0:0:", video.Enigma2Sid);
            Assert.Equal($"/live/{PlaylistId}/{videoId:D}/ts", video.RelativeLinkPath);
            Assert.Equal(PlaylistStreamType.Ts, video.StreamType);
            Assert.Equal(1, resolver.Calls);

            var plainVideo = entries[1];
            Assert.Null(plainVideo.EpgChannelId);
            Assert.Null(plainVideo.Enigma2Sid);
            Assert.Null(plainVideo.LogoUrl);

            var audio = entries[2];
            Assert.Equal("Audio One", audio.Name);
            Assert.Null(audio.EpgChannelId);
            Assert.Equal($"/audio/{PlaylistId}/{audioId:D}/ts", audio.RelativeLinkPath);

            var vod = entries[3];
            Assert.Equal("Film One", vod.Name);
            Assert.Equal($"/vod/{PlaylistId}/{vodId:D}", vod.RelativeLinkPath);
            Assert.Null(vod.StreamType);
            Assert.Null(vod.SeasonNumber);

            var fallback = entries[4];
            Assert.Equal("Series One S02E03", fallback.Name);
            Assert.Equal("Series", fallback.Category);
            Assert.Equal("https://poster.test/s.jpg", fallback.LogoUrl);
            Assert.Equal(2, fallback.SeasonNumber);
            Assert.Equal(3, fallback.EpisodeNumber);
            Assert.Equal($"/series/{PlaylistId}/{fallbackEpisode:D}", fallback.RelativeLinkPath);
            Assert.Null(fallback.StreamType);

            // The second episode entry is the next one; assert its own mapping separately.
            var named = Build(
                detail,
                "m3u",
                PlaylistStreamType.Ts,
                series: [SeriesRow(BouquetA, seriesId, "Series One", posterUrl: "https://poster.test/s.jpg")],
                episodes: [EpisodeRow(seriesId, namedEpisode, 2, 4, " Custom\r\nEpisode ", imageUrl: "https://image.test/e.jpg")]);
            var namedEntry = Assert.Single(named!.Entries);
            Assert.Equal("Custom Episode", namedEntry.Name);
            Assert.Equal("https://image.test/e.jpg", namedEntry.LogoUrl);
        }

        [Theory]
        [InlineData(PlaylistStreamType.Hls)]
        [InlineData(PlaylistStreamType.Ts)]
        public void LinksUseTheDocumentedD22EffectiveStreamTypeFallbacks(PlaylistStreamType requested)
        {
            var permanent = Guid.Parse("10000000-0000-0000-0000-000000000101");
            var onDemand = Guid.Parse("10000000-0000-0000-0000-000000000102");
            var onlineSeries = Guid.Parse("10000000-0000-0000-0000-000000000103");
            var vodPlaylist = Guid.Parse("10000000-0000-0000-0000-000000000104");
            var filePlaylist = Guid.Parse("10000000-0000-0000-0000-000000000105");
            var redirectHls = Guid.Parse("10000000-0000-0000-0000-000000000106");
            var redirectTs = Guid.Parse("10000000-0000-0000-0000-000000000107");
            var audioOnDemand = Guid.Parse("20000000-0000-0000-0000-000000000101");
            var audioRedirectHls = Guid.Parse("20000000-0000-0000-0000-000000000102");
            var audioRedirectTs = Guid.Parse("20000000-0000-0000-0000-000000000103");
            var vodId = Guid.Parse("30000000-0000-0000-0000-000000000101");
            var seriesId = Guid.Parse("40000000-0000-0000-0000-000000000101");
            var episodeId = Guid.Parse("50000000-0000-0000-0000-000000000101");

            var detail = PlanSubscription(
                supportsM3u: true,
                supportsEnigma2: true,
                SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                [BouquetA]);

            var document = Build(
                detail,
                "m3u",
                requested,
                videos:
                [
                    VideoRow(BouquetA, permanent, "Permanent", VideoStreamType.Permanent, "https://src.test/index.m3u8"),
                    VideoRow(BouquetA, onDemand, "OnDemand", VideoStreamType.OnDemand, "https://src.test/index.m3u8"),
                    VideoRow(BouquetA, onlineSeries, "OnlineSeries", VideoStreamType.OnlineSeries, "https://src.test/index.m3u8"),
                    VideoRow(BouquetA, vodPlaylist, "VodPlaylist", VideoStreamType.VodPlaylist, "https://src.test/index.m3u8"),
                    VideoRow(BouquetA, filePlaylist, "FilePlaylist", VideoStreamType.FilePlaylist, "https://src.test/index.m3u8"),
                    VideoRow(BouquetA, redirectHls, "Redirect Hls", VideoStreamType.Redirect, "HTTPS://src.test/index.M3U8?token=1"),
                    VideoRow(BouquetA, redirectTs, "Redirect Ts", VideoStreamType.Redirect, "https://src.test/index.ts")
                ],
                audios:
                [
                    AudioRow(BouquetA, audioOnDemand, "Audio OnDemand", AudioStreamType.OnDemand, "https://src.test/a.m3u8"),
                    AudioRow(BouquetA, audioRedirectHls, "Audio Redirect Hls", AudioStreamType.Redirect, "https://src.test/a.m3u8#frag"),
                    AudioRow(BouquetA, audioRedirectTs, "Audio Redirect Ts", AudioStreamType.Redirect, "https://src.test/a.ts")
                ],
                vods: [VodRow(BouquetA, vodId, "Film")],
                series: [SeriesRow(BouquetA, seriesId, "Series")],
                episodes: [EpisodeRow(seriesId, episodeId, 1, 1, "Episode")]);

            Assert.NotNull(document);
            var byName = document!.Entries.ToDictionary(entry => entry.Name, StringComparer.Ordinal);
            var requestedWire = PlaylistStreamTypes.WireName(requested);

            Assert.Equal(requested, byName["Permanent"].StreamType);
            Assert.Equal($"/live/{PlaylistId}/{permanent:D}/{requestedWire}", byName["Permanent"].RelativeLinkPath);

            foreach (var tsOnly in new[] { "OnDemand", "OnlineSeries", "VodPlaylist", "FilePlaylist" })
            {
                Assert.Equal(PlaylistStreamType.Ts, byName[tsOnly].StreamType);
                Assert.EndsWith("/ts", byName[tsOnly].RelativeLinkPath, StringComparison.Ordinal);
            }

            Assert.Equal(PlaylistStreamType.Hls, byName["Redirect Hls"].StreamType);
            Assert.Equal($"/live/{PlaylistId}/{redirectHls:D}/hls", byName["Redirect Hls"].RelativeLinkPath);
            Assert.Equal(PlaylistStreamType.Ts, byName["Redirect Ts"].StreamType);
            Assert.Equal($"/live/{PlaylistId}/{redirectTs:D}/ts", byName["Redirect Ts"].RelativeLinkPath);
            Assert.Equal(PlaylistStreamType.Ts, byName["Audio OnDemand"].StreamType);
            Assert.Equal(PlaylistStreamType.Hls, byName["Audio Redirect Hls"].StreamType);
            Assert.Equal($"/audio/{PlaylistId}/{audioRedirectHls:D}/hls", byName["Audio Redirect Hls"].RelativeLinkPath);
            Assert.Equal(PlaylistStreamType.Ts, byName["Audio Redirect Ts"].StreamType);

            Assert.Null(byName["Film"].StreamType);
            Assert.Equal($"/vod/{PlaylistId}/{vodId:D}", byName["Film"].RelativeLinkPath);
            Assert.Null(byName["Episode"].StreamType);
            Assert.Equal($"/series/{PlaylistId}/{episodeId:D}", byName["Episode"].RelativeLinkPath);
        }

        [Fact]
        public void EmptyContentStillProducesAnEmptyDocument()
        {
            var document = Build(
                PlanSubscription(
                    supportsM3u: true,
                    supportsEnigma2: false,
                    SubscriptionOutputFormat.MpegTs,
                    [BouquetA]),
                "m3u",
                PlaylistStreamType.Ts);

            Assert.NotNull(document);
            Assert.Empty(document!.Entries);
            Assert.Equal(PlaylistId, document.PlaylistId);
            Assert.Equal("m3u", document.Slug);
            Assert.Equal(PlaylistStreamType.Ts, document.RequestedStreamType);
            Assert.Equal(Enigma2Bouquet, document.Enigma2BouquetName);
        }

        private static PlaylistDocument? Build(
            SubscriptionDetail detail,
            string slug,
            PlaylistStreamType streamType,
            IReadOnlyList<PlaylistVideoStreamRow>? videos = null,
            IReadOnlyList<PlaylistAudioStreamRow>? audios = null,
            IReadOnlyList<PlaylistVodRow>? vods = null,
            IReadOnlyList<PlaylistSeriesRow>? series = null,
            IReadOnlyList<PlaylistEpisodeRow>? episodes = null,
            FakeEpgChannelIdResolver? resolver = null)
        {
            Assert.True(PlaylistFormatCatalog.TryGet(slug, out var format));

            return PlaylistDocumentBuilder.Build(
                detail,
                format,
                streamType,
                Enigma2Bouquet,
                videos ?? [],
                audios ?? [],
                vods ?? [],
                series ?? [],
                episodes ?? [],
                resolver ?? new FakeEpgChannelIdResolver());
        }

        private static SubscriptionDetail PlanSubscription(
            bool supportsM3u,
            bool supportsEnigma2,
            SubscriptionOutputFormat formats,
            IReadOnlyList<Guid> bouquetIds) => new()
            {
                Id = SubscriptionId,
                UserId = Guid.NewGuid(),
                Username = "owner",
                PlaylistId = PlaylistId,
                TariffPlanId = Guid.NewGuid(),
                Status = SubscriptionStatus.Active,
                IsRestreamer = false,
                IpWhitelist = [],
                UserAgentWhitelist = [],
                IsIspLock = false,
                IsCountryLock = false,
                IsTrial = false,
                OutputFormats = SubscriptionOutputFormat.MpegTs,
                IsStbLock = false,
                BouquetIds = [],
                CreatedAt = Now,
                Derived = new SubscriptionDerivedValues
                {
                    MaxConnections = 2,
                    IsRestreamer = false,
                    OutputFormats = formats,
                    IsStbLock = false,
                    IsCountryLock = false,
                    IsTrial = false,
                    SupportsPlaylist = supportsM3u,
                    SupportsMag = true,
                    SupportsEnigma2 = supportsEnigma2,
                    BouquetIds = bouquetIds
                }
            };

        private static SubscriptionDetail Planless(
            string? playlistId,
            string? enigma2Mac,
            SubscriptionOutputFormat formats) => new()
            {
                Id = SubscriptionId,
                UserId = Guid.NewGuid(),
                Username = "owner",
                PlaylistId = playlistId,
                Enigma2Mac = enigma2Mac,
                Status = SubscriptionStatus.Active,
                IsRestreamer = false,
                IpWhitelist = [],
                UserAgentWhitelist = [],
                IsIspLock = false,
                IsCountryLock = false,
                IsTrial = false,
                OutputFormats = formats,
                IsStbLock = false,
                BouquetIds = [BouquetA],
                CreatedAt = Now,
                Derived = null
            };

        private static PlaylistVideoStreamRow VideoRow(
            Guid bouquetId,
            Guid id,
            string name,
            VideoStreamType type = VideoStreamType.Permanent,
            string? firstSource = null,
            string category = "Video",
            string? logo = null,
            Guid? epgSourceId = null,
            string? epgChannelKey = null,
            string? enigma2Sid = null) => new()
            {
                BouquetId = bouquetId,
                Id = id,
                Name = name,
                CategoryName = category,
                LogoUrl = logo,
                EpgSourceId = epgSourceId,
                EpgChannelKey = epgChannelKey,
                Enigma2Sid = enigma2Sid,
                Type = type,
                FirstSource = firstSource
            };

        private static PlaylistAudioStreamRow AudioRow(
            Guid bouquetId,
            Guid id,
            string name,
            AudioStreamType type = AudioStreamType.OnDemand,
            string? firstSource = null,
            string category = "Audio") => new()
            {
                BouquetId = bouquetId,
                Id = id,
                Name = name,
                CategoryName = category,
                Type = type,
                FirstSource = firstSource
            };

        private static PlaylistVodRow VodRow(Guid bouquetId, Guid id, string name, string category = "VOD") => new()
        {
            BouquetId = bouquetId,
            Id = id,
            Name = name,
            CategoryName = category
        };

        private static PlaylistSeriesRow SeriesRow(
            Guid bouquetId,
            Guid id,
            string name,
            string category = "Series",
            string? posterUrl = null) => new()
        {
            BouquetId = bouquetId,
            Id = id,
            Name = name,
            CategoryName = category,
            PosterUrl = posterUrl
        };

        private static PlaylistEpisodeRow EpisodeRow(
            Guid seriesId,
            Guid id,
            int season,
            int episode,
            string? name,
            string? imageUrl = null) => new()
        {
            SeriesId = seriesId,
            Id = id,
            SeasonNumber = season,
            EpisodeNumber = episode,
            Name = name,
            ImageUrl = imageUrl
        };
    }
}
