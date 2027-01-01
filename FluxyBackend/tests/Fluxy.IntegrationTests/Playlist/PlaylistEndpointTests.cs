using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Epg.Utils;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Utils;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Vod.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Playlist
{
    /// <summary>
    /// The public playlist endpoint over the real pipeline and containers: default m3u/ts with
    /// headers, ordering and no leaks; all fourteen slugs for plan and plan-less capabilities;
    /// case-insensitive slugs; neutral endpoint and guard refusals with failure recording; the
    /// request host/forwarded-header authority rules; and no source/restream/secret leaks.
    /// </summary>
    public sealed class PlaylistEndpointTests : PlaylistIntegrationTestBase
    {
        public PlaylistEndpointTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task DefaultRequestServesM3uTsWithHeadersOrderingMetadataAndNoLeak()
        {
            var ct = TestContext.Current.CancellationToken;
            var videoCategory = await CreateCategoryAsync(ContentType.VideoStream, "News", 1);
            var audioCategory = await CreateCategoryAsync(ContentType.AudioStream, "Radio", 1);
            var vodCategory = await CreateCategoryAsync(ContentType.VideoOnDemand, "Movies", 1);
            var seriesCategory = await CreateCategoryAsync(ContentType.Series, "Series", 1);
            var bouquet = await CreateBouquetAsync("Main bouquet");
            var epgSource = await CreateEpgSourceAsync("Playlist EPG source");

            var alphaVideo = await CreateVideoAsync(
                videoCategory,
                "Alpha Video",
                logoUrl: "https://logo.test/alpha.png",
                epgSourceId: epgSource,
                epgChannelKey: "alpha-key");
            var betaVideo = await CreateVideoAsync(videoCategory, "Beta Video");
            var stoppedVideo = await CreateVideoAsync(
                videoCategory,
                "Stopped Video",
                status: VideoStreamStatus.Stopped);

            var alphaAudio = await CreateAudioAsync(audioCategory, "Alpha Audio", logoUrl: "https://logo.test/audio.png");
            var stoppedAudio = await CreateAudioAsync(
                audioCategory,
                "Stopped Audio",
                status: AudioStreamStatus.Stopped);

            var film = await CreateVodAsync(vodCategory, "Film One", posterUrl: "https://poster.test/film.jpg");
            var hiddenFilm = await CreateVodAsync(vodCategory, "Hidden Film", status: VodStatus.Inactive);

            var show = await CreateSeriesAsync(seriesCategory, "Show One", posterUrl: "https://poster.test/show.jpg");
            var hiddenShow = await CreateSeriesAsync(seriesCategory, "Hidden Show", status: SeriesStatus.Inactive);
            var episodeOne = await CreateEpisodeAsync(show, 1, 1, null);
            var episodeTwo = await CreateEpisodeAsync(show, 1, 2, "Custom Episode");
            var hiddenEpisode = await CreateEpisodeAsync(show, 1, 3, "Hidden Episode", status: EpisodeStatus.Inactive);

            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, betaVideo, alphaVideo, stoppedVideo);
            await SetBouquetContentAsync(bouquet, ContentType.AudioStream, alphaAudio, stoppedAudio);
            await SetBouquetContentAsync(bouquet, ContentType.VideoOnDemand, film, hiddenFilm);
            await SetBouquetContentAsync(bouquet, ContentType.Series, show, hiddenShow);

            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:55");

            using var response = await SendPlaylistAsync(
                $"/playlist/{playlistId}",
                "198.51.100.21",
                host: "media.example:8443",
                scheme: "https",
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("audio/x-mpegurl; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            Assert.Equal(
                DefaultDisposition(playlistId, "m3u", "ts", ".m3u"),
                SingleHeader(response, "Content-Disposition"));
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);

            var body = await response.Content.ReadAsStringAsync(ct);
            Assert.StartsWith("#EXTM3U\r\n", body, StringComparison.Ordinal);
            Assert.DoesNotContain("SENTINEL", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Stopped Video", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Stopped Audio", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Hidden Film", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Hidden Show", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Hidden Episode", body, StringComparison.Ordinal);

            Assert.Equal(
                ["Beta Video", "Alpha Video", "Alpha Audio", "Film One", "Show One S01E01", "Custom Episode"],
                ExtInfNames(body));
            Assert.Contains(
                $"\r\nhttps://media.example:8443/live/{playlistId}/{betaVideo:D}/ts\r\n",
                body,
                StringComparison.Ordinal);
            Assert.Contains(
                $"\r\nhttps://media.example:8443/live/{playlistId}/{alphaVideo:D}/ts\r\n",
                body,
                StringComparison.Ordinal);
            Assert.Contains(
                $"\r\nhttps://media.example:8443/audio/{playlistId}/{alphaAudio:D}/ts\r\n",
                body,
                StringComparison.Ordinal);
            Assert.Contains(
                $"\r\nhttps://media.example:8443/vod/{playlistId}/{film:D}\r\n",
                body,
                StringComparison.Ordinal);
            Assert.Contains(
                $"\r\nhttps://media.example:8443/series/{playlistId}/{episodeOne:D}\r\n",
                body,
                StringComparison.Ordinal);
            Assert.Contains(
                $"\r\nhttps://media.example:8443/series/{playlistId}/{episodeTwo:D}\r\n",
                body,
                StringComparison.Ordinal);

            var expectedChannelId = EpgChannelId.For(epgSource, "alpha-key");
            Assert.Contains($"tvg-id=\"{expectedChannelId}\" tvg-name=\"Alpha Video\"", body, StringComparison.Ordinal);
            Assert.Contains("tvg-id=\"\" tvg-name=\"Beta Video\"", body, StringComparison.Ordinal);
            Assert.Contains("tvg-logo=\"https://logo.test/alpha.png\" group-title=\"News\"", body, StringComparison.Ordinal);
            Assert.Contains("tvg-logo=\"https://poster.test/film.jpg\" group-title=\"Movies\"", body, StringComparison.Ordinal);
            Assert.Contains("tvg-logo=\"https://poster.test/show.jpg\" group-title=\"Series\",Show One S01E01", body, StringComparison.Ordinal);

            // EPG parity: the M3U tvg-id is the channel id the public guide emits.
            using var guide = await SendPlaylistAsync(
                $"/epg/{playlistId}",
                "198.51.100.21",
                host: "media.example:8443",
                scheme: "https",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, guide.StatusCode);
            var guideDocument = LoadGuide(await guide.Content.ReadAsStringAsync(ct));
            Assert.Contains(
                guideDocument.Root!.Elements("channel"),
                channel => channel.Attribute("id")!.Value == expectedChannelId);
        }

        [Fact]
        public async Task AllFourteenSlugsServePlanAndPlanlessCapabilitiesWithExactHeadersAndCaseInsensitiveLookup()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var bouquet = await CreateBouquetAsync("Capability bouquet");
            var videoId = await CreateVideoAsync(category, "Channel One");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);

            var plan = await CreatePlanWithCapabilitiesAsync(
                "Both plan",
                [bouquet],
                supportsM3u: true,
                supportsEnigma2: true,
                supportsMag: true,
                outputMpegTs: true,
                outputHls: true);
            var planPlaylist = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                planPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                tariffPlanId: plan);

            foreach (var descriptor in PlaylistFormatCatalog.All)
            {
                using var response = await SendPlaylistAsync(
                    $"/playlist/{planPlaylist}/{descriptor.Slug}/ts",
                    "198.51.100.30",
                    cancellationToken: ct);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(descriptor.MediaType, response.Content.Headers.ContentType?.ToString());
                Assert.Equal(
                    DefaultDisposition(planPlaylist, descriptor.Slug, "ts", descriptor.Extension),
                    SingleHeader(response, "Content-Disposition"));
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
                Assert.NotEmpty(await response.Content.ReadAsStringAsync(ct));
            }

            using (var upper = await SendPlaylistAsync(
                       $"/playlist/{planPlaylist}/M3U/HLS",
                       "198.51.100.30",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, upper.StatusCode);
                Assert.Equal("audio/x-mpegurl; charset=utf-8", upper.Content.Headers.ContentType?.ToString());
                Assert.Equal(
                    DefaultDisposition(planPlaylist, "m3u", "hls", ".m3u"),
                    SingleHeader(upper, "Content-Disposition"));
                Assert.Contains(
                    $"/live/{planPlaylist}/{videoId:D}/hls",
                    await upper.Content.ReadAsStringAsync(ct),
                    StringComparison.Ordinal);
            }

            // Plan-less with a playlist id and an Enigma2 MAC: both families and both stream types.
            var planlessPlaylist = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                planlessPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
                enigma2Mac: "00:11:22:33:44:55");

            foreach (var slug in new[] { "m3u", "enigma2_oe16" })
            {
                foreach (var stream in new[] { "ts", "hls" })
                {
                    using var response = await SendPlaylistAsync(
                        $"/playlist/{planlessPlaylist}/{slug}/{stream}",
                        "198.51.100.31",
                        cancellationToken: ct);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                }
            }

            // Plan-less without an Enigma2 MAC: M3U is served, Enigma2 is refused as auth_failed.
            var m3uOnlyPlaylist = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                m3uOnlyPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs);

            using (var m3u = await SendPlaylistAsync(
                       $"/playlist/{m3uOnlyPlaylist}/m3u/ts",
                       "198.51.100.32",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, m3u.StatusCode);
            }

            using (var enigma = await SendPlaylistAsync(
                       $"/playlist/{m3uOnlyPlaylist}/enigma2_oe16/ts",
                       "198.51.100.33",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, enigma.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await enigma.Content.ReadAsStringAsync(ct));
                Assert.True(enigma.Headers.CacheControl?.NoStore ?? false);
            }

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync("198.51.100.33", ct);
            Assert.Equal(1, journal.GetProperty("total").GetInt32());
            var item = journal.GetProperty("items")[0];
            Assert.Equal("auth_failed", item.GetProperty("reason").GetString());
            Assert.Equal(m3uOnlyPlaylist, item.GetProperty("subscriptionData").GetString());
        }

        [Fact]
        public async Task ServiceNameDrivesContentDispositionFilenameWhileBodyAndCacheStayUnchanged()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var bouquet = await CreateBouquetAsync("Filename bouquet");
            var videoId = await CreateVideoAsync(category, "Channel One");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:55");

            string defaultBody;
            using (var first = await SendPlaylistAsync(
                       $"/playlist/{playlistId}",
                       "198.51.100.35",
                       host: "media.example:8443",
                       scheme: "https",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
                Assert.Equal(
                    DefaultDisposition(playlistId, "m3u", "ts", ".m3u"),
                    SingleHeader(first, "Content-Disposition"));
                defaultBody = await first.Content.ReadAsStringAsync(ct);
                Assert.Single(await PlaylistCacheKeysAsync());
            }

            await CreateAdminAndSignInAsync();
            await PatchServiceNameAsync("Мой Сервис", createAdmin: false);

            using (var cyrillic = await SendPlaylistAsync(
                       $"/playlist/{playlistId}",
                       "198.51.100.35",
                       host: "media.example:8443",
                       scheme: "https",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, cyrillic.StatusCode);
                Assert.Equal(
                    "attachment; filename=\"fluxy-" + playlistId + "-m3u-ts.m3u\"; " +
                    "filename*=UTF-8''%D0%9C%D0%BE%D0%B9-%D0%A1%D0%B5%D1%80%D0%B2%D0%B8%D1%81-" +
                    playlistId + "-m3u-ts.m3u",
                    SingleHeader(cyrillic, "Content-Disposition"));
                Assert.Equal(defaultBody, await cyrillic.Content.ReadAsStringAsync(ct));
                Assert.Single(await PlaylistCacheKeysAsync());
            }

            await PatchServiceNameAsync("Custom \"Panel\"/evil\r\nX: y", createAdmin: false);

            using (var unsafeName = await SendPlaylistAsync(
                       $"/playlist/{playlistId}",
                       "198.51.100.35",
                       host: "media.example:8443",
                       scheme: "https",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, unsafeName.StatusCode);
                var name = $"Custom-Panel-evil-X-y-{playlistId}-m3u-ts.m3u";
                Assert.Equal(
                    $"attachment; filename=\"{name}\"; filename*=UTF-8''{name}",
                    SingleHeader(unsafeName, "Content-Disposition"));
                Assert.Equal(defaultBody, await unsafeName.Content.ReadAsStringAsync(ct));
                Assert.Single(await PlaylistCacheKeysAsync());
            }
        }

        [Fact]
        public async Task UnknownSlugStreamTypeCapabilityAndMagOnlyRefusalsAreNeutralRecordedAndNeverCached()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var bouquet = await CreateBouquetAsync("Refusal bouquet");
            var videoId = await CreateVideoAsync(category, "Channel One");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);

            var m3uTsPlan = await CreatePlanWithCapabilitiesAsync(
                "M3U TS plan",
                [bouquet],
                supportsM3u: true,
                supportsEnigma2: false,
                supportsMag: true,
                outputMpegTs: true,
                outputHls: false);
            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                tariffPlanId: m3uTsPlan);

            var magOnlyPlan = await CreatePlanWithCapabilitiesAsync(
                "MAG only plan",
                [bouquet],
                supportsM3u: false,
                supportsEnigma2: false,
                supportsMag: true,
                outputMpegTs: true,
                outputHls: true);
            var magOnlyPlaylist = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                magOnlyPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                tariffPlanId: magOnlyPlan);

            var cases = new[]
            {
                (Path: $"/playlist/{playlistId}/bogus/ts", Ip: "203.0.113.71", Reason: "unknown_id", Data: playlistId),
                (Path: $"/playlist/{playlistId}/m3u/dash", Ip: "203.0.113.72", Reason: "unknown_id", Data: playlistId),
                (Path: $"/playlist/{playlistId}/enigma2_oe16/ts", Ip: "203.0.113.73", Reason: "auth_failed", Data: playlistId),
                (Path: $"/playlist/{playlistId}/m3u/hls", Ip: "203.0.113.74", Reason: "auth_failed", Data: playlistId),
                (Path: $"/playlist/{magOnlyPlaylist}/m3u/ts", Ip: "203.0.113.75", Reason: "auth_failed", Data: magOnlyPlaylist),
                (Path: $"/playlist/{magOnlyPlaylist}/enigma2_oe16/ts", Ip: "203.0.113.76", Reason: "auth_failed", Data: magOnlyPlaylist)
            };

            foreach (var row in cases)
            {
                using var response = await SendPlaylistAsync(
                    row.Path,
                    row.Ip,
                    cancellationToken: ct);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await response.Content.ReadAsStringAsync(ct));
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Empty(await PlaylistCacheKeysAsync());

            await CreateAdminAndSignInAsync();
            foreach (var row in cases)
            {
                var journal = await ReadApiRequestFailuresAsync(row.Ip, ct);
                Assert.Equal(1, journal.GetProperty("total").GetInt32());
                var item = journal.GetProperty("items")[0];
                Assert.Equal(row.Reason, item.GetProperty("reason").GetString());
                Assert.Equal(row.Data, item.GetProperty("subscriptionData").GetString());
            }

            // Only GET is declared: other verbs reach the shared status-page method envelope.
            using var post = new HttpRequestMessage(HttpMethod.Post, $"/playlist/{playlistId}")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
            post.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, "203.0.113.77");
            using var methodResponse = await Client.SendAsync(post, ct);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, methodResponse.StatusCode);
            using var methodDocument = JsonDocument.Parse(await methodResponse.Content.ReadAsStringAsync(ct));
            Assert.Equal("method_not_allowed", methodDocument.RootElement.GetProperty("code").GetString());
        }

        [Fact]
        public async Task GuardRefusalsStayNeutralAndGuardRunsBeforeCache()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var bouquet = await CreateBouquetAsync("Guard bouquet");
            var videoId = await CreateVideoAsync(category, "Channel One");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);

            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:55");

            using (var ok = await SendPlaylistAsync($"/playlist/{playlistId}", "203.0.113.80", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
                Assert.Single(await PlaylistCacheKeysAsync());
            }

            // Unknown id: guard refuses with the same neutral playlist code and records unknown_id.
            using (var unknown = await SendPlaylistAsync(
                       $"/playlist/{NewPlaylistId()}",
                       "203.0.113.81",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await unknown.Content.ReadAsStringAsync(ct));
                Assert.True(unknown.Headers.CacheControl?.NoStore ?? false);
            }

            // Blacklisted IP.
            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await AddBlacklistEntryAsync(
                    scope.ServiceProvider,
                    Fluxy.Core.Blacklists.Enums.BlacklistType.Ip,
                    "203.0.113.82",
                    cancellationToken: ct);
            }

            using (var blacklisted = await SendPlaylistAsync($"/playlist/{playlistId}", "203.0.113.82", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, blacklisted.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await blacklisted.Content.ReadAsStringAsync(ct));
            }

            // IP-whitelisted subscription requested from another address.
            var restrictedPlaylist = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                restrictedPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:56",
                ipWhitelist: ["203.0.113.99"]);

            using (var restricted = await SendPlaylistAsync(
                       $"/playlist/{restrictedPlaylist}",
                       "203.0.113.83",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, restricted.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await restricted.Content.ReadAsStringAsync(ct));
            }

            // Expired subscription: guard refuses before the cache, so the cached body is not served.
            var keysBeforeExpiry = await PlaylistCacheKeysAsync();
            await ExecuteSqlAsync(
                "update subscriptions set expire_at = @expire where playlist_id = @playlist_id",
                ct,
                ("@expire", Fixture.Clock.GetUtcNow().AddDays(-1)),
                ("@playlist_id", playlistId));

            using (var expired = await SendPlaylistAsync($"/playlist/{playlistId}", "203.0.113.84", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await expired.Content.ReadAsStringAsync(ct));
                Assert.True(expired.Headers.CacheControl?.NoStore ?? false);
            }

            Assert.Equal(keysBeforeExpiry, await PlaylistCacheKeysAsync());

            // Blocked owner.
            var blockedPlaylist = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                blockedPlaylist,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:57");
            await ExecuteSqlAsync(
                "update users set status = 2 where id = (select user_id from subscriptions where playlist_id = @playlist)",
                ct,
                ("@playlist", blockedPlaylist));

            using (var blocked = await SendPlaylistAsync($"/playlist/{blockedPlaylist}", "203.0.113.85", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await blocked.Content.ReadAsStringAsync(ct));
            }

            await CreateAdminAndSignInAsync();
            var unknownJournal = await ReadApiRequestFailuresAsync("203.0.113.81", ct);
            Assert.Equal("unknown_id", unknownJournal.GetProperty("items")[0].GetProperty("reason").GetString());
            var expiredJournal = await ReadApiRequestFailuresAsync("203.0.113.84", ct);
            Assert.Equal("subscription_expired", expiredJournal.GetProperty("items")[0].GetProperty("reason").GetString());
            var blockedJournal = await ReadApiRequestFailuresAsync("203.0.113.85", ct);
            Assert.Equal("user_blocked", blockedJournal.GetProperty("items")[0].GetProperty("reason").GetString());
        }

        [Fact]
        public async Task RequireUserAgentRefusalStaysNeutralAndIsRecorded()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var bouquet = await CreateBouquetAsync("Settings guard bouquet");
            var videoId = await CreateVideoAsync(category, "Channel One");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);

            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:55");

            await SetPublicApiSettingsAsync(floodLimit: 0, requireUserAgent: true);

            using (var missingAgent = await SendPlaylistAsync(
                       $"/playlist/{playlistId}",
                       "203.0.113.90",
                       userAgent: null,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, missingAgent.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await missingAgent.Content.ReadAsStringAsync(ct));
                Assert.True(missingAgent.Headers.CacheControl?.NoStore ?? false);
            }

            using (var withAgent = await SendPlaylistAsync(
                       $"/playlist/{playlistId}",
                       "203.0.113.90",
                       userAgent: "Mozilla/5.0 (Playlist)",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, withAgent.StatusCode);
            }

            var missingAgentJournal = await ReadApiRequestFailuresAsync("203.0.113.90", ct);
            Assert.Equal("user_agent_required", missingAgentJournal.GetProperty("items")[0].GetProperty("reason").GetString());
        }

        [Fact]
        public async Task FloodThrottleRefusalStaysNeutralAndRecordsRateLimited()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var bouquet = await CreateBouquetAsync("Throttle guard bouquet");
            var videoId = await CreateVideoAsync(category, "Channel One");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);

            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:55");

            await SetPublicApiSettingsAsync(floodLimit: 1, whitelist: []);

            const string throttledIp = "203.0.113.91";
            using (var first = await SendPlaylistAsync($"/playlist/{NewPlaylistId()}", throttledIp, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
            }

            using (var second = await SendPlaylistAsync($"/playlist/{NewPlaylistId()}", throttledIp, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
                Assert.Equal(PlaylistNotFoundBody, await second.Content.ReadAsStringAsync(ct));
            }

            var throttleJournal = await ReadApiRequestFailuresAsync(throttledIp, ct);
            Assert.Contains(
                throttleJournal.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("reason").GetString() == "rate_limited");
        }

        [Fact]
        public async Task AuthorityUsesRequestHostIgnoresUntrustedForwardedHeadersAndTrustsConfiguredProxy()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var bouquet = await CreateBouquetAsync("Authority bouquet");
            var videoId = await CreateVideoAsync(category, "Channel One");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);

            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                enigma2Mac: "00:11:22:33:44:55");

            // Untrusted peer: forwarded headers are ignored in favour of the request host/scheme.
            using (var direct = await SendPlaylistAsync(
                       $"/playlist/{playlistId}",
                       "198.51.100.40",
                       host: "request.example:8443",
                       scheme: "https",
                       forwardedHost: "spoofed.example",
                       forwardedProto: "http",
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
                var body = await direct.Content.ReadAsStringAsync(ct);
                Assert.Contains($"https://request.example:8443/live/{playlistId}/{videoId:D}/ts", body, StringComparison.Ordinal);
                Assert.DoesNotContain("spoofed.example", body, StringComparison.Ordinal);
            }

            Assert.Single(await PlaylistCacheKeysAsync());

            // Configured trusted proxy peer: forwarded host/proto win and the cache key differs.
            using var factory = await CreateFactoryAsync(
                extraSettings: new Dictionary<string, string?>
                {
                    ["PublicApi:TrustedProxies:0"] = "203.0.113.5"
                });
            using var trustedClient = CreateFactoryClient(factory);

            using (var trusted = await SendPlaylistAsync(
                       $"/playlist/{playlistId}",
                       "203.0.113.5",
                       host: "internal.example:5159",
                       scheme: "http",
                       forwardedHost: "media.example:8443",
                       forwardedProto: "https",
                       client: trustedClient,
                       cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, trusted.StatusCode);
                var body = await trusted.Content.ReadAsStringAsync(ct);
                Assert.Contains($"https://media.example:8443/live/{playlistId}/{videoId:D}/ts", body, StringComparison.Ordinal);
                Assert.DoesNotContain("internal.example", body, StringComparison.Ordinal);
            }

            Assert.Equal(2, (await PlaylistCacheKeysAsync()).Length);
        }

        [Fact]
        public async Task NoFormatLeaksSourceRestreamOrSecretFields()
        {
            var ct = TestContext.Current.CancellationToken;
            var category = await CreateCategoryAsync(ContentType.VideoStream, "Video", 1);
            var audioCategory = await CreateCategoryAsync(ContentType.AudioStream, "Audio", 1);
            var bouquet = await CreateBouquetAsync("Leak bouquet");
            var videoId = await CreateVideoAsync(
                category,
                "Channel One",
                sources: ["http://" + SourceSentinel + ".test/index.m3u8"],
                enigma2Sid: ":0:19:1234:0:0:0:0:0:0:");
            var audioId = await CreateAudioAsync(audioCategory, "Audio One");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, videoId);
            await SetBouquetContentAsync(bouquet, ContentType.AudioStream, audioId);
            await SetActiveSourceSentinelAsync(videoId);

            var plan = await CreatePlanWithCapabilitiesAsync(
                "Leak plan",
                [bouquet],
                supportsM3u: true,
                supportsEnigma2: true,
                outputMpegTs: true,
                outputHls: true);
            var playlistId = NewPlaylistId();
            await SeedPlaylistSubscriptionAsync(
                playlistId,
                [bouquet],
                outputFormats: SubscriptionOutputFormat.MpegTs,
                tariffPlanId: plan);

            // Only the Enigma2 OE 1.6 and Dreambox bodies carry the stored service reference;
            // GigaBlue uses its fixed service reference and M3U-family bodies (including Octagon)
            // must never emit it.
            var storedSidFormats = new HashSet<string>(StringComparer.Ordinal)
            {
                "enigma2_oe16",
                "dreambox_oe20"
            };

            foreach (var descriptor in PlaylistFormatCatalog.All)
            {
                foreach (var stream in new[] { "ts", "hls" })
                {
                    using var response = await SendPlaylistAsync(
                        $"/playlist/{playlistId}/{descriptor.Slug}/{stream}",
                        "198.51.100.50",
                        cancellationToken: ct);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    var body = await response.Content.ReadAsStringAsync(ct);

                    foreach (var forbidden in new[]
                    {
                        SourceSentinel,
                        RestreamSentinel,
                        ActiveSourceSentinel,
                        "recaptcha_secret_key",
                        "SENTINEL_PROXY",
                        "SENTINEL_COOKIES",
                        "SENTINEL_HEADERS"
                    })
                    {
                        Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
                    }

                    if (storedSidFormats.Contains(descriptor.Slug))
                    {
                        Assert.Contains(":0:19:1234:0:0:0:0:0:0:", body, StringComparison.Ordinal);
                    }
                    else
                    {
                        Assert.DoesNotContain(Enigma2SidSentinel, body, StringComparison.Ordinal);
                    }
                }
            }
        }

        private static string SingleHeader(HttpResponseMessage response, string name)
        {
            if (response.Headers.TryGetValues(name, out var responseValues))
            {
                return responseValues.Single();
            }

            if (response.Content.Headers.TryGetValues(name, out var contentValues))
            {
                return contentValues.Single();
            }

            throw new InvalidOperationException($"The response carried no '{name}' header.");
        }

        private static string[] ExtInfNames(string body)
            => body.Split("\r\n", StringSplitOptions.None)
                .Where(line => line.StartsWith("#EXTINF:", StringComparison.Ordinal))
                .Select(line => line[(line.IndexOf(',', StringComparison.Ordinal) + 1)..])
                .ToArray();

        private static string DefaultDisposition(
            string playlistId,
            string slug,
            string streamType,
            string extension,
            string serviceSegment = "Fluxy-Streaming-panel")
        {
            var name = $"{serviceSegment}-{playlistId}-{slug}-{streamType}{extension}";

            return $"attachment; filename=\"{name}\"; filename*=UTF-8''{name}";
        }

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
