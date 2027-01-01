using Fluxy.Application.Playlists.Services;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Models;
using Fluxy.Core.Playlists.Outcomes;
using Fluxy.Core.Playlists.Rows;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.UnitTests.PlayerApi;
using Fluxy.UnitTests.PublicAccess;
using Fluxy.UnitTests.Settings;

namespace Fluxy.UnitTests.Playlists
{
    /// <summary>
    /// The playlist service flow: default m3u/ts and case-insensitive canonicalization, unknown
    /// slug/stream-type and capability refusals before any cache or repository read, defensive
    /// missing-subscription refusal, cache TTL/key/body reuse, immediate fingerprint invalidation
    /// on content changes and host-separated cache entries.
    /// </summary>
    public sealed class PlaylistServiceTests
    {
        private const string PlaylistId = "0123456789abcdef0123456789abcdef";
        private const string BaseUrl = "https://media.example:8443";

        private static readonly Guid SubscriptionId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        private static readonly Guid BouquetId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        private static readonly Guid VideoId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task DefaultRequestRendersM3uTsWithHeadersAndCachesForFiveMinutes()
        {
            var detail = Planless(SubscriptionOutputFormat.MpegTs, [BouquetId]);
            var (service, subscriptions, playlist, cache) = Build(detail);
            playlist.Videos = [VideoRow(BouquetId, VideoId, "Channel One")];

            var outcome = await service.GetPlaylistAsync(Request(), TestContext.Current.CancellationToken);

            Assert.True(outcome.Found);
            Assert.Null(outcome.FailureReason);
            Assert.Equal("audio/x-mpegurl; charset=utf-8", outcome.ContentType);
            Assert.Equal($"Fluxy-Streaming-panel-{PlaylistId}-m3u-ts.m3u", outcome.FileName);
            Assert.Equal(outcome.FileName, outcome.AsciiFileName);
            Assert.Equal(
                "#EXTM3U\r\n" +
                "#EXTINF:-1 tvg-id=\"\" tvg-name=\"Channel One\" tvg-logo=\"\" group-title=\"Video\"," +
                "Channel One\r\n" +
                $"https://media.example:8443/live/{PlaylistId}/{VideoId:D}/ts\r\n",
                outcome.Body);
            Assert.Equal(PlaylistId, subscriptions.LookedUpPlaylistId);
            Assert.Equal([BouquetId], playlist.BouquetCalls[0]);
            var cached = Assert.Single(cache.Requests);
            Assert.StartsWith("fluxy:playlist:v1:", cached.Key, StringComparison.Ordinal);
            Assert.Equal(TimeSpan.FromSeconds(300), cached.Ttl);
            Assert.Equal(1, cache.Builds);
        }

        [Fact]
        public async Task CaseInsensitiveSlugsResolveCanonicalSlugAndStreamTypeInBodyAndFilename()
        {
            var detail = Planless(SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls, [BouquetId]);
            var (service, _, playlist, _) = Build(detail);
            playlist.Videos = [VideoRow(BouquetId, VideoId, "Channel One")];

            var outcome = await service.GetPlaylistAsync(
                Request(playlistType: "M3U", streamType: "HLS"),
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Found);
            Assert.Equal($"Fluxy-Streaming-panel-{PlaylistId}-m3u-hls.m3u", outcome.FileName);
            Assert.Contains($"/live/{PlaylistId}/{VideoId:D}/hls", outcome.Body, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("bogus", null)]
        [InlineData(null, "dash")]
        [InlineData("m3u", "mpegts")]
        public async Task UnknownSlugOrStreamTypeRefusesAsUnknownIdWithoutCacheOrRepositoryReads(
            string? playlistType,
            string? streamType)
        {
            var detail = Planless(SubscriptionOutputFormat.MpegTs, [BouquetId]);
            var (service, _, playlist, cache) = Build(detail);

            var outcome = await service.GetPlaylistAsync(
                Request(playlistType: playlistType, streamType: streamType),
                TestContext.Current.CancellationToken);

            Assert.False(outcome.Found);
            Assert.Equal(ApiRequestFailureReason.UnknownId, outcome.FailureReason);
            Assert.Empty(cache.Requests);
            Assert.Empty(playlist.BouquetCalls);
        }

        [Fact]
        public async Task PlanCapabilityRefusalsRecordAuthFailedWithoutCacheOrRepositoryReads()
        {
            var cases = new (SubscriptionDetail Detail, string Slug, PlaylistStreamType StreamType)[]
            {
                (Plan(supportsM3u: true, supportsEnigma2: false, SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls), "enigma2_oe16", PlaylistStreamType.Ts),
                (Plan(supportsM3u: true, supportsEnigma2: false, SubscriptionOutputFormat.MpegTs), "m3u", PlaylistStreamType.Hls),
                (Plan(supportsM3u: false, supportsEnigma2: false, SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls), "m3u", PlaylistStreamType.Ts),
                (Plan(supportsM3u: false, supportsEnigma2: false, SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls), "enigma2_oe16", PlaylistStreamType.Hls),
                (PlanlessWithoutEnigma2(SubscriptionOutputFormat.MpegTs), "enigma2_oe16", PlaylistStreamType.Ts)
            };

            foreach (var row in cases)
            {
                var (service, _, playlist, cache) = Build(row.Detail);

                var outcome = await service.GetPlaylistAsync(
                    Request(playlistType: row.Slug, streamType: row.StreamType == PlaylistStreamType.Ts ? "ts" : "hls"),
                    TestContext.Current.CancellationToken);

                Assert.False(outcome.Found);
                Assert.Equal(ApiRequestFailureReason.AuthFailed, outcome.FailureReason);
                Assert.Empty(cache.Requests);
                Assert.Empty(playlist.BouquetCalls);
            }
        }

        [Fact]
        public async Task MissingSubscriptionOrDetailRefusesDefensivelyAsUnknownId()
        {
            var (service, subscriptions, playlist, cache) = Build(Planless(SubscriptionOutputFormat.MpegTs, [BouquetId]));
            subscriptions.Row = null;

            var missingRow = await service.GetPlaylistAsync(Request(), TestContext.Current.CancellationToken);
            Assert.False(missingRow.Found);
            Assert.Equal(ApiRequestFailureReason.UnknownId, missingRow.FailureReason);

            subscriptions.Row = AccessRow();
            subscriptions.Detail = null;

            var missingDetail = await service.GetPlaylistAsync(Request(), TestContext.Current.CancellationToken);
            Assert.False(missingDetail.Found);
            Assert.Equal(ApiRequestFailureReason.UnknownId, missingDetail.FailureReason);

            Assert.Empty(cache.Requests);
            Assert.Empty(playlist.BouquetCalls);
        }

        [Fact]
        public async Task CacheHitReturnsCachedBodyAndContentChangesMoveTheKeyImmediately()
        {
            var detail = Planless(SubscriptionOutputFormat.MpegTs, [BouquetId]);
            var (service, _, playlist, cache) = Build(detail);
            playlist.Videos = [VideoRow(BouquetId, VideoId, "Channel One")];

            var first = await service.GetPlaylistAsync(Request(), TestContext.Current.CancellationToken);
            var second = await service.GetPlaylistAsync(Request(), TestContext.Current.CancellationToken);

            Assert.Equal(first.Body, second.Body);
            Assert.Equal(1, cache.Builds);
            Assert.Equal(2, cache.Requests.Count);
            Assert.Equal(cache.Requests[0].Key, cache.Requests[1].Key);
            Assert.Equal(8, playlist.BouquetCalls.Count);

            playlist.Videos = [VideoRow(BouquetId, VideoId, "Renamed")];

            var third = await service.GetPlaylistAsync(Request(), TestContext.Current.CancellationToken);

            Assert.Contains("Renamed", third.Body, StringComparison.Ordinal);
            Assert.NotEqual(cache.Requests[0].Key, cache.Requests[2].Key);
            Assert.Equal(2, cache.Builds);
        }

        [Fact]
        public async Task ServiceNameDrivesTheFilenameWithoutChangingBodyCacheKeyOrFingerprint()
        {
            var detail = Planless(SubscriptionOutputFormat.MpegTs, [BouquetId]);
            var subscriptions = new FakeSubscriptionRepository { Row = AccessRow(), Detail = detail };
            var playlist = new FakePlaylistRepository();
            var cache = new FakePlaylistCache();
            var settings = new FakeSettingsSnapshotProvider();
            playlist.Videos = [VideoRow(BouquetId, VideoId, "Channel One")];
            var service = new PlaylistService(
                subscriptions,
                playlist,
                cache,
                settings,
                new FakeEpgChannelIdResolver());

            var baseline = await service.GetPlaylistAsync(Request(), TestContext.Current.CancellationToken);
            settings.ApplicationSnapshot = settings.ApplicationSnapshot with
            {
                ServiceName = "Custom \"Panel\" / unsafe"
            };
            var renamed = await service.GetPlaylistAsync(Request(), TestContext.Current.CancellationToken);
            settings.ApplicationSnapshot = settings.ApplicationSnapshot with { ServiceName = "Мой Сервис" };
            var cyrillic = await service.GetPlaylistAsync(Request(), TestContext.Current.CancellationToken);

            Assert.Equal($"Fluxy-Streaming-panel-{PlaylistId}-m3u-ts.m3u", baseline.FileName);
            Assert.Equal($"Custom-Panel-unsafe-{PlaylistId}-m3u-ts.m3u", renamed.FileName);
            Assert.Equal(renamed.FileName, renamed.AsciiFileName);
            Assert.Equal($"Мой-Сервис-{PlaylistId}-m3u-ts.m3u", cyrillic.FileName);
            Assert.Equal($"fluxy-{PlaylistId}-m3u-ts.m3u", cyrillic.AsciiFileName);
            Assert.Equal(baseline.Body, renamed.Body);
            Assert.Equal(baseline.Body, cyrillic.Body);
            Assert.Equal(1, cache.Builds);
            Assert.All(cache.Requests, cached => Assert.Equal(cache.Requests[0].Key, cached.Key));
        }

        [Fact]
        public async Task HostAndSchemeSeparateCacheEntriesAndEachBodyCarriesItsOwnBaseUrl()
        {
            var detail = Planless(SubscriptionOutputFormat.MpegTs, [BouquetId]);
            var (service, _, playlist, cache) = Build(detail);
            playlist.Videos = [VideoRow(BouquetId, VideoId, "Channel One")];

            var https = await service.GetPlaylistAsync(
                Request(baseUrl: "https://media.example:8443"),
                TestContext.Current.CancellationToken);
            var http = await service.GetPlaylistAsync(
                Request(baseUrl: "http://media.example:5159"),
                TestContext.Current.CancellationToken);

            Assert.NotEqual(cache.Requests[0].Key, cache.Requests[1].Key);
            Assert.Contains("https://media.example:8443/live/", https.Body, StringComparison.Ordinal);
            Assert.Contains("http://media.example:5159/live/", http.Body, StringComparison.Ordinal);
            Assert.DoesNotContain("http://media.example:5159/live/", https.Body, StringComparison.Ordinal);
        }

        private static (
            PlaylistService Service,
            FakeSubscriptionRepository Subscriptions,
            FakePlaylistRepository Playlist,
            FakePlaylistCache Cache) Build(SubscriptionDetail? detail)
        {
            var subscriptions = new FakeSubscriptionRepository
            {
                Row = detail is null ? null : AccessRow(),
                Detail = detail
            };
            var playlist = new FakePlaylistRepository();
            var cache = new FakePlaylistCache();
            var settings = new FakeSettingsSnapshotProvider();
            var service = new PlaylistService(
                subscriptions,
                playlist,
                cache,
                settings,
                new FakeEpgChannelIdResolver());

            return (service, subscriptions, playlist, cache);
        }

        private static PlaylistRequest Request(
            string? playlistType = null,
            string? streamType = null,
            string baseUrl = BaseUrl) => new()
            {
                PlaylistId = PlaylistId,
                PlaylistType = playlistType,
                StreamType = streamType,
                BaseUrl = baseUrl
            };

        private static SubscriptionPublicAccessRow AccessRow() => new()
        {
            Id = SubscriptionId,
            OwnerBlocked = false,
            EffectiveTrial = false,
            IpWhitelist = [],
            UserAgentWhitelist = [],
            IsIspLock = false,
            IsCountryLock = false,
            IsStbLock = false,
            HasPlan = false
        };

        private static SubscriptionDetail Plan(
            bool supportsM3u,
            bool supportsEnigma2,
            SubscriptionOutputFormat formats) => new()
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
                    BouquetIds = [BouquetId]
                }
            };

        private static SubscriptionDetail Planless(
            SubscriptionOutputFormat formats,
            IReadOnlyList<Guid> bouquetIds) => new()
            {
                Id = SubscriptionId,
                UserId = Guid.NewGuid(),
                Username = "owner",
                PlaylistId = PlaylistId,
                Enigma2Mac = "00:11:22:33:44:55",
                Status = SubscriptionStatus.Active,
                IsRestreamer = false,
                IpWhitelist = [],
                UserAgentWhitelist = [],
                IsIspLock = false,
                IsCountryLock = false,
                IsTrial = false,
                OutputFormats = formats,
                IsStbLock = false,
                BouquetIds = bouquetIds,
                CreatedAt = Now,
                Derived = null
            };

        private static SubscriptionDetail PlanlessWithoutEnigma2(SubscriptionOutputFormat formats)
            => Planless(formats, [BouquetId]) with { Enigma2Mac = null };

        private static PlaylistVideoStreamRow VideoRow(Guid bouquetId, Guid id, string name) => new()
        {
            BouquetId = bouquetId,
            Id = id,
            Name = name,
            CategoryName = "Video",
            Type = VideoStreamType.Permanent,
            FirstSource = "https://src.test/stream"
        };
    }
}
