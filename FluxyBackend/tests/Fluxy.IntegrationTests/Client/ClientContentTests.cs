using System.Net;
using System.Text;
using System.Text.Json;
using Fluxy.Core.Content.Commands;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Content.Repositories;
using Fluxy.Core.Epg.Commands;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Series.Commands;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Vod.Commands;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Repositories;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Client
{
    /// <summary>
    /// The client content catalogue: the four active predicates, the safe allowlists, the
    /// source-free search, the active-only bouquet counts, the inactive-series refusal and the
    /// GET-only fences.
    /// </summary>
    public sealed class ClientContentTests : IntegrationTestBase
    {
        private const string SourceSentinel = "https://secret.example/SENTINEL_SOURCE_TOKEN";
        private const string AudioSourceSentinel = "https://secret.example/SENTINEL_AUDIO_SOURCE";
        private const string VodSourceSentinel = "https://secret.example/SENTINEL_VOD_SOURCE";
        private const string EpisodeSourceSentinel =
            "https://secret.example/SENTINEL_EPISODE_SOURCE_TOKEN";
        private const string SubtitleSentinel = "https://secret.example/SENTINEL_SUBTITLE";
        private const string EpisodeImageSentinel = "https://secret.example/SENTINEL_EPISODE_IMAGE";
        private const string ActiveSourceSentinel =
            "https://active.example/SENTINEL_ACTIVE_SOURCE";
        private const string EpgKeySentinel = "SENTINEL_EPG_KEY";

        private static readonly string[] ForbiddenKeys =
        [
            "status",
            "type",
            "hasEpg",
            "activeSource",
            "sources",
            "source",
            "files",
            "restreamUserAgent",
            "restreamProxy",
            "restreamCookies",
            "restreamHeaders",
            "epgSourceId",
            "epgChannelKey",
            "subtitleUrl",
            "playUrl",
            "playbackUrl",
            "imageUrl",
            "available",
            "imdbId",
            "backdropUrl",
            "plot",
            "cast",
            "director",
            "genres",
            "countryCode",
            "releaseDate",
            "rating",
            "seasonsCount",
            "episodesCount",
            "transcodingProfileId",
            "transcodingServerId",
            "archiveServerId",
            "bouquetIds"
        ];

        public ClientContentTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task TheRoleGateAdmitsOnlyAClientAndEveryDeclaredReadIsNoStore()
        {
            var scenario = await SeedScenarioAsync();

            using (var anonymous = Fixture.CreateClient())
            {
                foreach (var path in DeclaredGetPaths(scenario))
                {
                    using var response = await anonymous.GetAsync(
                        path,
                        TestContext.Current.CancellationToken);
                    await AssertCodeAsync(response, HttpStatusCode.Unauthorized, "auth_required");
                }
            }

            using (var resellerClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Reseller, "seller-reader");
                await SignInAsync(UserRole.Reseller, "seller-reader", "Password1", resellerClient);

                foreach (var path in DeclaredGetPaths(scenario))
                {
                    using var response = await resellerClient.GetAsync(
                        path,
                        TestContext.Current.CancellationToken);
                    await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
                }
            }

            using (var adminClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Admin, "admin-reader");
                await SignInAsync(UserRole.Admin, "admin-reader", "Password1", adminClient);

                foreach (var path in DeclaredGetPaths(scenario))
                {
                    using var response = await adminClient.GetAsync(
                        path,
                        TestContext.Current.CancellationToken);
                    await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
                }
            }

            await CreateUserAsync(UserRole.Client, "client-reader");
            await SignInAsync(UserRole.Client, "client-reader", "Password1");

            foreach (var path in DeclaredGetPaths(scenario))
            {
                using var response = await Client.GetAsync(
                    path,
                    TestContext.Current.CancellationToken);
                Assert.True(response.StatusCode == HttpStatusCode.OK, path);
                Assert.True(response.Headers.CacheControl?.NoStore, path);
            }
        }

        [Fact]
        public async Task ActivePredicatesExcludeInactiveRowsFromListsSearchesAndTotals()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsyncForContentAsync();

            using (var video = await Client.GetAsync(
                "/client/video-streams?pageSize=100",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, video.StatusCode);
                using var body = await ReadJsonAsync(video);
                var root = body.RootElement;
                Assert.Equal(2, root.GetProperty("total").GetInt32());
                var names = root.GetProperty("items").EnumerateArray()
                    .Select(item => item.GetProperty("name").GetString())
                    .ToArray();
                Assert.Contains("Alpha Video", names);
                Assert.Contains("Charlie Video", names);
                Assert.DoesNotContain("Bravo Video", names);
            }

            using (var inactiveSearch = await Client.GetAsync(
                "/client/video-streams?search=Bravo",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, inactiveSearch.StatusCode);
                using var body = await ReadJsonAsync(inactiveSearch);
                Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
                Assert.Empty(body.RootElement.GetProperty("items").EnumerateArray());
            }

            using (var audio = await Client.GetAsync(
                "/client/audio-streams",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
                using var body = await ReadJsonAsync(audio);
                Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("Alpha Audio", row.GetProperty("name").GetString());
            }

            using (var audioInactive = await Client.GetAsync(
                "/client/audio-streams?search=Bravo",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, audioInactive.StatusCode);
                using var body = await ReadJsonAsync(audioInactive);
                Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
            }

            using (var vod = await Client.GetAsync(
                "/client/video-on-demand",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, vod.StatusCode);
                using var body = await ReadJsonAsync(vod);
                Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("Alpha Vod", row.GetProperty("name").GetString());
            }

            using (var vodInactive = await Client.GetAsync(
                "/client/video-on-demand?search=Bravo",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, vodInactive.StatusCode);
                using var body = await ReadJsonAsync(vodInactive);
                Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
            }

            using (var series = await Client.GetAsync(
                "/client/series",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, series.StatusCode);
                using var body = await ReadJsonAsync(series);
                Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("Alpha Series", row.GetProperty("name").GetString());
            }

            using (var seriesInactive = await Client.GetAsync(
                "/client/series?search=Bravo",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, seriesInactive.StatusCode);
                using var body = await ReadJsonAsync(seriesInactive);
                Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
            }

            using (var episodes = await Client.GetAsync(
                $"/client/series/{scenario.ActiveSeriesId}/episodes",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, episodes.StatusCode);
                using var body = await ReadJsonAsync(episodes);
                var root = body.RootElement;
                Assert.Equal(1, root.GetProperty("total").GetInt32());
                var row = Assert.Single(root.GetProperty("items").EnumerateArray());
                Assert.Equal("Pilot Episode", row.GetProperty("name").GetString());
            }

            using (var inactiveEpisodeSearch = await Client.GetAsync(
                $"/client/series/{scenario.ActiveSeriesId}/episodes?search=Hidden",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, inactiveEpisodeSearch.StatusCode);
                using var body = await ReadJsonAsync(inactiveEpisodeSearch);
                Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
            }

            // A source sentinel cannot be probed through any list search.
            foreach (var path in new[]
            {
                "/client/video-streams?search=SENTINEL_SOURCE",
                "/client/audio-streams?search=SENTINEL_AUDIO_SOURCE",
                "/client/video-on-demand?search=SENTINEL_VOD_SOURCE",
                "/client/series?search=SENTINEL",
                $"/client/series/{scenario.ActiveSeriesId}/episodes?search=SENTINEL_EPISODE_SOURCE"
            })
            {
                using var probe = await Client.GetAsync(path, TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, probe.StatusCode);
                using var body = await ReadJsonAsync(probe);
                Assert.True(
                    body.RootElement.GetProperty("total").GetInt32() == 0,
                    path);
                Assert.Empty(body.RootElement.GetProperty("items").EnumerateArray());
            }

            // Filters not offered by this surface are ignored rather than obeyed.
            using var ignored = await Client.GetAsync(
                "/client/video-streams?status=stopped&type=redirect&categoryId=" + Guid.NewGuid(),
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, ignored.StatusCode);
            using var ignoredBody = await ReadJsonAsync(ignored);
            Assert.Equal(2, ignoredBody.RootElement.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task EveryAnswerUsesTheExactAllowlistAndNeverLeaksSeededSentinels()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsyncForContentAsync();

            using (var video = await Client.GetAsync(
                "/client/video-streams?pageSize=100",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, video.StatusCode);
                var raw = await ReadRawAsync(video);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var row = root.GetProperty("items").EnumerateArray()
                    .Single(item => item.GetProperty("name").GetString() == "Alpha Video");
                AssertExactKeys(row, "id", "name", "logoUrl", "categoryName");
                Assert.Equal("https://cdn.example/video-logo.png", row.GetProperty("logoUrl").GetString());
                Assert.Equal("Video Cat", row.GetProperty("categoryName").GetString());
            }

            using (var audio = await Client.GetAsync(
                "/client/audio-streams",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
                var raw = await ReadRawAsync(audio);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var row = Assert.Single(root.GetProperty("items").EnumerateArray());
                AssertExactKeys(row, "id", "name", "logoUrl", "categoryName");
                Assert.Equal("Audio Cat", row.GetProperty("categoryName").GetString());
            }

            using (var vod = await Client.GetAsync(
                "/client/video-on-demand",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, vod.StatusCode);
                var raw = await ReadRawAsync(vod);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var row = Assert.Single(root.GetProperty("items").EnumerateArray());
                AssertExactKeys(row, "id", "name", "posterUrl", "categoryName");
                Assert.Equal("https://cdn.example/vod-poster.jpg", row.GetProperty("posterUrl").GetString());
                Assert.Equal("Vod Cat", row.GetProperty("categoryName").GetString());
            }

            using (var series = await Client.GetAsync(
                "/client/series",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, series.StatusCode);
                var raw = await ReadRawAsync(series);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var row = Assert.Single(root.GetProperty("items").EnumerateArray());
                AssertExactKeys(row, "id", "name", "posterUrl", "categoryName");
                Assert.Equal("Series Cat", row.GetProperty("categoryName").GetString());
            }

            using (var detail = await Client.GetAsync(
                $"/client/series/{scenario.ActiveSeriesId}",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                var raw = await ReadRawAsync(detail);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                AssertExactKeys(body.RootElement, "id", "name", "posterUrl", "categoryName");
                Assert.Equal(scenario.ActiveSeriesId.ToString(), body.RootElement.GetProperty("id").GetString());
            }

            using (var episodes = await Client.GetAsync(
                $"/client/series/{scenario.ActiveSeriesId}/episodes",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, episodes.StatusCode);
                var raw = await ReadRawAsync(episodes);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var row = Assert.Single(root.GetProperty("items").EnumerateArray());
                AssertExactKeys(row, "id", "seasonNumber", "episodeNumber", "name");
                Assert.Equal("Pilot Episode", row.GetProperty("name").GetString());
            }

            using (var bouquets = await Client.GetAsync(
                "/client/bouquets",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, bouquets.StatusCode);
                var raw = await ReadRawAsync(bouquets);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items");

                var row = Assert.Single(root.GetProperty("items").EnumerateArray());
                AssertExactKeys(
                    row,
                    "id",
                    "name",
                    "videoStreamCount",
                    "audioStreamCount",
                    "videoOnDemandCount",
                    "seriesCount");

                // The bouquet holds two members of each kind, one inactive; only active count.
                Assert.Equal(1, row.GetProperty("videoStreamCount").GetInt32());
                Assert.Equal(1, row.GetProperty("audioStreamCount").GetInt32());
                Assert.Equal(1, row.GetProperty("videoOnDemandCount").GetInt32());
                Assert.Equal(1, row.GetProperty("seriesCount").GetInt32());
            }
        }

        [Fact]
        public async Task InactiveSeriesAndInactiveParentEpisodesAnswerTheSameNotFound()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsyncForContentAsync();
            var missing = Guid.NewGuid();

            string missingDetail;
            using (var response = await Client.GetAsync(
                $"/client/series/{missing}",
                TestContext.Current.CancellationToken))
            {
                await AssertCodeAsync(response, HttpStatusCode.NotFound, "series_not_found");
                missingDetail = await response.Content.ReadAsStringAsync(
                    TestContext.Current.CancellationToken);
            }

            string inactiveDetail;
            using (var response = await Client.GetAsync(
                $"/client/series/{scenario.InactiveSeriesId}",
                TestContext.Current.CancellationToken))
            {
                await AssertCodeAsync(response, HttpStatusCode.NotFound, "series_not_found");
                inactiveDetail = await response.Content.ReadAsStringAsync(
                    TestContext.Current.CancellationToken);
            }

            Assert.Equal(missingDetail, inactiveDetail);

            // The parent check wins over a broken query on the episodes path.
            using (var inactiveEpisodes = await Client.GetAsync(
                $"/client/series/{scenario.InactiveSeriesId}/episodes?page=0&sortBy=wat",
                TestContext.Current.CancellationToken))
            {
                await AssertCodeAsync(inactiveEpisodes, HttpStatusCode.NotFound, "series_not_found");
            }

            using (var missingEpisodes = await Client.GetAsync(
                $"/client/series/{missing}/episodes?page=0&sortBy=wat",
                TestContext.Current.CancellationToken))
            {
                await AssertCodeAsync(missingEpisodes, HttpStatusCode.NotFound, "series_not_found");
            }
        }

        [Fact]
        public async Task ListsSortAndRefuseBrokenValuesUnderCamelCaseFields()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsyncForContentAsync();

            using (var sorted = await Client.GetAsync(
                "/client/video-streams?sortBy=name&sortOrder=desc&page=1&pageSize=1",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, sorted.StatusCode);
                using var body = await ReadJsonAsync(sorted);
                var root = body.RootElement;
                Assert.Equal(2, root.GetProperty("total").GetInt32());
                Assert.Equal("Charlie Video", root.GetProperty("items")[0].GetProperty("name").GetString());
            }

            foreach (var (path, expected) in new (string Path, string[] Keys)[]
            {
                (
                    "/client/video-streams?page=0&pageSize=1001&search=" + new string('x', 201) +
                    "&sortBy=status&sortOrder=side",
                    ["page", "pageSize", "search", "sortBy", "sortOrder"]),
                (
                    "/client/audio-streams?sortBy=type&sortOrder=side",
                    ["sortBy", "sortOrder"]),
                (
                    "/client/video-on-demand?sortBy=rating&sortOrder=side",
                    ["sortBy", "sortOrder"]),
                (
                    "/client/series?sortBy=seasons&sortOrder=side",
                    ["sortBy", "sortOrder"]),
                (
                    $"/client/series/{scenario.ActiveSeriesId}/episodes?page=0&pageSize=1001&search=" +
                    new string('x', 201) + "&sortBy=releaseDate&sortOrder=side",
                    ["page", "pageSize", "search", "sortBy", "sortOrder"])
            })
            {
                using var response = await Client.GetAsync(path, TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(response, expected);
            }

            // The offered episode sort columns are accepted.
            using var episodes = await Client.GetAsync(
                $"/client/series/{scenario.ActiveSeriesId}/episodes?sortBy=episode&sortOrder=desc",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, episodes.StatusCode);
        }

        [Fact]
        public async Task EveryFenceAnswersMethodNotAllowedWithoutCsrfAndMutatesNothing()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsyncForContentAsync();

            await using var connection = await Fixture.OpenConnectionAsync();
            var cancellationToken = TestContext.Current.CancellationToken;
            var countsBefore = await ReadTableCountsAsync(connection, cancellationToken);
            var activeSourceBefore = await TestDataSeeder.ReadActiveSourceAsync(
                connection,
                scenario.ActiveVideoId,
                cancellationToken);

            foreach (var (method, path) in FenceCases(scenario))
            {
                using var request = new HttpRequestMessage(method, path);

                if (method == HttpMethod.Post || method == HttpMethod.Put || method == HttpMethod.Patch)
                {
                    request.Content = new StringContent(
                        "{ this is not json",
                        Encoding.UTF8,
                        "application/json");
                }

                using var response = await Client.SendAsync(request, cancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
            }

            var countsAfter = await ReadTableCountsAsync(connection, cancellationToken);
            Assert.Equal(countsBefore, countsAfter);

            var activeSourceAfter = await TestDataSeeder.ReadActiveSourceAsync(
                connection,
                scenario.ActiveVideoId,
                cancellationToken);
            Assert.Equal(activeSourceBefore, activeSourceAfter);
        }

        [Fact]
        public async Task UnknownAndUnsupportedPathsStayNotFoundOrFenced()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsyncForContentAsync();

            foreach (var path in new[]
            {
                "/client/content-categories",
                "/client/video-streams/not-a-guid",
                $"/client/video-streams/{scenario.ActiveVideoId}/unknown",
                $"/client/series/{scenario.ActiveSeriesId}/unknown",
                $"/client/series/{scenario.ActiveSeriesId}/episodes/{scenario.ActiveEpisodeId}/unknown",
                $"/client/bouquets/{scenario.BouquetId}/unknown"
            })
            {
                using var response = await Client.GetAsync(path, TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.NotFound, "not_found");
            }

            // The bouquet content child and every per-content detail read are fenced.
            foreach (var path in new[]
            {
                $"/client/bouquets/{scenario.BouquetId}/content",
                $"/client/video-streams/{scenario.ActiveVideoId}",
                $"/client/audio-streams/{scenario.ActiveAudioId}",
                $"/client/video-on-demand/{scenario.ActiveVodId}"
            })
            {
                using var response = await Client.GetAsync(path, TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
            }
        }

        private async Task SignInAsyncForContentAsync()
        {
            await CreateUserAsync(UserRole.Client, "viewer-content");
            await SignInAsync(UserRole.Client, "viewer-content", "Password1");
        }

        private static string[] DeclaredGetPaths(Scenario scenario) =>
        [
            "/client/video-streams",
            "/client/audio-streams",
            "/client/video-on-demand",
            "/client/series",
            $"/client/series/{scenario.ActiveSeriesId}",
            $"/client/series/{scenario.ActiveSeriesId}/episodes",
            "/client/bouquets"
        ];

        private static IEnumerable<(HttpMethod Method, string Path)> FenceCases(Scenario scenario)
        {
            string[] all = ["GET", "POST", "PUT", "PATCH", "DELETE"];
            string[] writes = ["POST", "PUT", "PATCH", "DELETE"];

            static HttpMethod Method(string name) => new(name);

            var video = "/client/video-streams";
            foreach (var verb in writes)
            {
                yield return (Method(verb), video);
            }

            foreach (var suffix in new[]
            {
                "bulk",
                "import",
                scenario.ActiveVideoId.ToString(),
                $"{scenario.ActiveVideoId}/start",
                $"{scenario.ActiveVideoId}/stop",
                $"{scenario.ActiveVideoId}/restart"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{video}/{suffix}");
                }
            }

            var audio = "/client/audio-streams";
            foreach (var verb in writes)
            {
                yield return (Method(verb), audio);
            }

            foreach (var suffix in new[]
            {
                "bulk",
                "import",
                scenario.ActiveAudioId.ToString(),
                $"{scenario.ActiveAudioId}/start",
                $"{scenario.ActiveAudioId}/stop",
                $"{scenario.ActiveAudioId}/restart"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{audio}/{suffix}");
                }
            }

            var vod = "/client/video-on-demand";
            foreach (var verb in writes)
            {
                yield return (Method(verb), vod);
            }

            foreach (var suffix in new[]
            {
                "bulk",
                "import",
                "transcode-formats",
                scenario.ActiveVodId.ToString(),
                $"{scenario.ActiveVodId}/play",
                $"{scenario.ActiveVodId}/transcodes"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{vod}/{suffix}");
                }
            }

            var series = "/client/series";
            foreach (var verb in writes)
            {
                yield return (Method(verb), series);
                yield return (Method(verb), $"{series}/{scenario.ActiveSeriesId}");
            }

            foreach (var suffix in new[]
            {
                "bulk",
                "transcode-formats",
                $"{scenario.ActiveSeriesId}/seasons"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{series}/{suffix}");
                }
            }

            var episodes = $"/client/series/{scenario.ActiveSeriesId}/episodes";
            foreach (var verb in writes)
            {
                yield return (Method(verb), episodes);
            }

            foreach (var suffix in new[]
            {
                "bulk",
                scenario.ActiveEpisodeId.ToString(),
                $"{scenario.ActiveEpisodeId}/transcodes"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{episodes}/{suffix}");
                }
            }

            var bouquets = "/client/bouquets";
            foreach (var verb in writes)
            {
                yield return (Method(verb), bouquets);
            }

            foreach (var verb in all)
            {
                yield return (Method(verb), $"{bouquets}/order");
                yield return (Method(verb), $"{bouquets}/{scenario.BouquetId}");
                yield return (Method(verb), $"{bouquets}/{scenario.BouquetId}/content");
            }
        }

        private async Task<Scenario> SeedScenarioAsync()
        {
            var cancellationToken = TestContext.Current.CancellationToken;

            Guid videoCategoryId;
            Guid audioCategoryId;
            Guid vodCategoryId;
            Guid seriesCategoryId;
            Guid epgSourceId;
            Guid serverId;
            Guid profileId;
            Guid activeVideoId;
            Guid inactiveVideoId;
            Guid activeVideoTwoId;
            Guid activeAudioId;
            Guid inactiveAudioId;
            Guid activeVodId;
            Guid inactiveVodId;
            Guid activeSeriesId;
            Guid inactiveSeriesId;
            Guid activeEpisodeId;
            Guid inactiveEpisodeId;
            Guid activeEpisodeOfInactiveParentId;
            Guid bouquetId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                var categories = services.GetRequiredService<IContentCategoryRepository>();
                var epgSources = services.GetRequiredService<IEpgSourceRepository>();
                var streams = services.GetRequiredService<IVideoStreamRepository>();
                var audioStreams = services.GetRequiredService<IAudioStreamRepository>();
                var videos = services.GetRequiredService<IVodRepository>();
                var seriesRepository = services.GetRequiredService<ISeriesRepository>();
                var episodes = services.GetRequiredService<IEpisodeRepository>();
                var bouquets = services.GetRequiredService<IBouquetRepository>();
                var unitOfWork = services.GetRequiredService<IUnitOfWork>();

                videoCategoryId = await categories.AddAsync(
                    new NewContentCategory { Name = "Video Cat", Type = ContentType.VideoStream },
                    1,
                    cancellationToken);
                audioCategoryId = await categories.AddAsync(
                    new NewContentCategory { Name = "Audio Cat", Type = ContentType.AudioStream },
                    1,
                    cancellationToken);
                vodCategoryId = await categories.AddAsync(
                    new NewContentCategory { Name = "Vod Cat", Type = ContentType.VideoOnDemand },
                    1,
                    cancellationToken);
                seriesCategoryId = await categories.AddAsync(
                    new NewContentCategory { Name = "Series Cat", Type = ContentType.Series },
                    1,
                    cancellationToken);

                serverId = await TestDataSeeder.CreateServerAsync(
                    services,
                    "SENTINEL_SERVER",
                    cancellationToken: cancellationToken);
                profileId = await TestDataSeeder.CreateTranscodingProfileAsync(
                    services,
                    "SENTINEL_TRANSCODE",
                    cancellationToken);
                epgSourceId = await epgSources.AddAsync(
                    new EpgSourceWrite
                    {
                        Name = "Guide",
                        Url = "https://guide.example/xmltv.xml",
                        DaysKeep = 7
                    },
                    cancellationToken);

                activeVideoId = await streams.AddAsync(
                    new VideoStreamWrite
                    {
                        Name = "Alpha Video",
                        Type = VideoStreamType.Permanent,
                        Status = VideoStreamStatus.Running,
                        CategoryId = videoCategoryId,
                        LogoUrl = "https://cdn.example/video-logo.png",
                        DelayMinutes = 0,
                        ArchiveDays = 0,
                        VodItems = [],
                        Sources = [SourceSentinel],
                        Files = ["/SENTINEL_FILE_PATH"],
                        RestreamUserAgent = "SENTINEL_USER_AGENT",
                        RestreamProxy = "http://user:SENTINEL_PROXY@proxy.example:8080",
                        RestreamCookies = "SENTINEL_COOKIE",
                        RestreamHeaders = "X-Secret: SENTINEL_HEADER",
                        EpgSourceId = epgSourceId,
                        EpgChannelKey = EpgKeySentinel,
                        ArchiveServerId = serverId,
                        TranscodingServerId = serverId,
                        TranscodingProfileId = profileId
                    },
                    cancellationToken);

                inactiveVideoId = await streams.AddAsync(
                    new VideoStreamWrite
                    {
                        Name = "Bravo Video",
                        Type = VideoStreamType.Redirect,
                        Status = VideoStreamStatus.Stopped,
                        CategoryId = videoCategoryId,
                        DelayMinutes = 0,
                        ArchiveDays = 0,
                        VodItems = [],
                        Sources = [SourceSentinel],
                        Files = [],
                        EpgSourceId = epgSourceId
                    },
                    cancellationToken);

                activeVideoTwoId = await streams.AddAsync(
                    new VideoStreamWrite
                    {
                        Name = "Charlie Video",
                        Type = VideoStreamType.Permanent,
                        Status = VideoStreamStatus.Running,
                        CategoryId = videoCategoryId,
                        DelayMinutes = 0,
                        ArchiveDays = 0,
                        VodItems = [],
                        Sources = [],
                        Files = [],
                        EpgChannelKey = EpgKeySentinel
                    },
                    cancellationToken);

                activeAudioId = await audioStreams.AddAsync(
                    new AudioStreamWrite
                    {
                        Name = "Alpha Audio",
                        Type = AudioStreamType.OnDemand,
                        Status = AudioStreamStatus.Running,
                        CategoryId = audioCategoryId,
                        LogoUrl = "https://cdn.example/audio-logo.png",
                        Sources = [AudioSourceSentinel],
                        RestreamUserAgent = "SENTINEL_USER_AGENT",
                        RestreamProxy = "http://user:SENTINEL_PROXY@proxy.example:8080",
                        RestreamCookies = "SENTINEL_COOKIE",
                        RestreamHeaders = "X-Secret: SENTINEL_AUDIO_HEADER",
                        TranscodingProfileId = profileId
                    },
                    cancellationToken);

                inactiveAudioId = await audioStreams.AddAsync(
                    new AudioStreamWrite
                    {
                        Name = "Bravo Audio",
                        Type = AudioStreamType.Redirect,
                        Status = AudioStreamStatus.Stopped,
                        CategoryId = audioCategoryId,
                        Sources = [AudioSourceSentinel]
                    },
                    cancellationToken);

                activeVodId = await videos.AddAsync(
                    new VodItemWrite
                    {
                        Name = "Alpha Vod",
                        Status = VodStatus.Active,
                        Type = VodType.Relay,
                        CategoryId = vodCategoryId,
                        Source = VodSourceSentinel,
                        SubtitleUrl = SubtitleSentinel,
                        ImdbId = "ttSENTINEL_VOD",
                        PosterUrl = "https://cdn.example/vod-poster.jpg",
                        BackdropUrl = "https://secret.example/SENTINEL_BACKDROP",
                        Plot = "SENTINEL_PLOT",
                        Cast = ["SENTINEL_CAST"],
                        Director = "SENTINEL_DIRECTOR",
                        Genres = ["SENTINEL_GENRE"],
                        ReleaseDate = new DateOnly(2024, 1, 2),
                        Rating = 7.5m,
                        CountryCode = "US",
                        TranscodingProfileId = profileId
                    },
                    cancellationToken);

                inactiveVodId = await videos.AddAsync(
                    new VodItemWrite
                    {
                        Name = "Bravo Vod",
                        Status = VodStatus.Inactive,
                        Type = VodType.Redirect,
                        CategoryId = vodCategoryId,
                        Source = VodSourceSentinel,
                        Cast = [],
                        Genres = []
                    },
                    cancellationToken);

                activeSeriesId = await seriesRepository.AddAsync(
                    new SeriesWrite
                    {
                        Name = "Alpha Series",
                        Status = SeriesStatus.Active,
                        CategoryId = seriesCategoryId,
                        ImdbId = "ttSENTINEL_SERIES",
                        PosterUrl = "https://cdn.example/series-poster.jpg",
                        BackdropUrl = "https://secret.example/SENTINEL_SERIES_BACKDROP",
                        Plot = "SENTINEL_SERIES_PLOT",
                        Cast = ["SENTINEL_SERIES_CAST"],
                        Director = "SENTINEL_SERIES_DIRECTOR",
                        Genres = ["SENTINEL_SERIES_GENRE"],
                        ReleaseDate = new DateOnly(2024, 3, 4),
                        Rating = 8.5m,
                        TranscodingProfileId = profileId
                    },
                    cancellationToken);

                inactiveSeriesId = await seriesRepository.AddAsync(
                    new SeriesWrite
                    {
                        Name = "Bravo Series",
                        Status = SeriesStatus.Inactive,
                        CategoryId = seriesCategoryId,
                        Cast = [],
                        Genres = []
                    },
                    cancellationToken);

                activeEpisodeId = await episodes.AddAsync(
                    new EpisodeWrite
                    {
                        SeriesId = activeSeriesId,
                        SeasonNumber = 1,
                        EpisodeNumber = 1,
                        Name = "Pilot Episode",
                        Source = EpisodeSourceSentinel,
                        Status = EpisodeStatus.Active,
                        Type = EpisodeType.Relay,
                        ImdbId = "ttSENTINEL_EPISODE",
                        ImageUrl = EpisodeImageSentinel,
                        Plot = "SENTINEL_EPISODE_PLOT",
                        ReleaseDate = new DateOnly(2024, 3, 5),
                        Rating = 6.5m
                    },
                    cancellationToken);

                inactiveEpisodeId = await episodes.AddAsync(
                    new EpisodeWrite
                    {
                        SeriesId = activeSeriesId,
                        SeasonNumber = 2,
                        EpisodeNumber = 1,
                        Name = "Hidden Episode",
                        Source = EpisodeSourceSentinel,
                        Status = EpisodeStatus.Inactive,
                        Type = EpisodeType.Redirect,
                        ImageUrl = EpisodeImageSentinel
                    },
                    cancellationToken);

                activeEpisodeOfInactiveParentId = await episodes.AddAsync(
                    new EpisodeWrite
                    {
                        SeriesId = inactiveSeriesId,
                        SeasonNumber = 1,
                        EpisodeNumber = 1,
                        Name = "Orphan Episode",
                        Source = EpisodeSourceSentinel,
                        Status = EpisodeStatus.Active,
                        Type = EpisodeType.Relay
                    },
                    cancellationToken);

                bouquetId = await bouquets.AddAsync(
                    new NewBouquet { Name = "Package Active" },
                    1,
                    cancellationToken);

                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var bouquets = scope.ServiceProvider.GetRequiredService<IBouquetRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

                await bouquets.SetContentAsync(
                    bouquetId,
                    ContentType.VideoStream,
                    [activeVideoId, inactiveVideoId],
                    cancellationToken);
                await bouquets.SetContentAsync(
                    bouquetId,
                    ContentType.AudioStream,
                    [activeAudioId, inactiveAudioId],
                    cancellationToken);
                await bouquets.SetContentAsync(
                    bouquetId,
                    ContentType.VideoOnDemand,
                    [activeVodId, inactiveVodId],
                    cancellationToken);
                await bouquets.SetContentAsync(
                    bouquetId,
                    ContentType.Series,
                    [activeSeriesId, inactiveSeriesId],
                    cancellationToken);

                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetActiveSourceAsync(
                    connection,
                    activeVideoId,
                    ActiveSourceSentinel,
                    cancellationToken);
            }

            return new Scenario
            {
                ActiveVideoId = activeVideoId,
                InactiveVideoId = inactiveVideoId,
                ActiveVideoTwoId = activeVideoTwoId,
                ActiveAudioId = activeAudioId,
                InactiveAudioId = inactiveAudioId,
                ActiveVodId = activeVodId,
                InactiveVodId = inactiveVodId,
                ActiveSeriesId = activeSeriesId,
                InactiveSeriesId = inactiveSeriesId,
                ActiveEpisodeId = activeEpisodeId,
                InactiveEpisodeId = inactiveEpisodeId,
                ActiveEpisodeOfInactiveParentId = activeEpisodeOfInactiveParentId,
                BouquetId = bouquetId
            };
        }

        private static async Task<Dictionary<string, long>> ReadTableCountsAsync(
            Npgsql.NpgsqlConnection connection,
            CancellationToken cancellationToken)
        {
            var tables = new[]
            {
                "video_streams",
                "video_stream_sources",
                "audio_streams",
                "audio_stream_sources",
                "vod_items",
                "series",
                "series_episodes",
                "bouquets",
                "bouquet_video_streams",
                "bouquet_audio_streams",
                "bouquet_vod_items",
                "bouquet_series"
            };

            var counts = new Dictionary<string, long>(StringComparer.Ordinal);

            foreach (var table in tables)
            {
                await using var command = new Npgsql.NpgsqlCommand(
                    $"select count(*) from {table}",
                    connection);

                counts[table] = Convert.ToInt64(
                    await command.ExecuteScalarAsync(cancellationToken));
            }

            return counts;
        }

        private static async Task<string> ReadRawAsync(HttpResponseMessage response)
        {
            var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.DoesNotContain("SENTINEL", raw, StringComparison.OrdinalIgnoreCase);
            return raw;
        }

        private static void AssertNoForbiddenValues(string raw, Scenario scenario)
        {
            Assert.DoesNotContain("SENTINEL", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(EpgKeySentinel, raw, StringComparison.OrdinalIgnoreCase);

            using var document = JsonDocument.Parse(raw);
            AssertNoForbiddenKeys(document.RootElement);
        }

        private static void AssertNoForbiddenKeys(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        Assert.DoesNotContain(property.Name, ForbiddenKeys, StringComparer.Ordinal);
                        AssertNoForbiddenKeys(property.Value);
                    }

                    break;

                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                    {
                        AssertNoForbiddenKeys(item);
                    }

                    break;
            }
        }

        private static async Task AssertErrorKeysAsync(
            HttpResponseMessage response,
            params string[] expected)
        {
            using var body = await response.Content.ReadAsStreamAsync();
            using var document = await JsonDocument.ParseAsync(
                body,
                cancellationToken: TestContext.Current.CancellationToken);

            var keys = document.RootElement.GetProperty("errors").EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                expected.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                keys);
        }

        private static void AssertExactKeys(JsonElement element, params string[] expected)
        {
            Assert.Equal(JsonValueKind.Object, element.ValueKind);

            var actual = element.EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                expected.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                actual);
        }

        private sealed record Scenario
        {
            public required Guid ActiveVideoId { get; init; }

            public required Guid InactiveVideoId { get; init; }

            public required Guid ActiveVideoTwoId { get; init; }

            public required Guid ActiveAudioId { get; init; }

            public required Guid InactiveAudioId { get; init; }

            public required Guid ActiveVodId { get; init; }

            public required Guid InactiveVodId { get; init; }

            public required Guid ActiveSeriesId { get; init; }

            public required Guid InactiveSeriesId { get; init; }

            public required Guid ActiveEpisodeId { get; init; }

            public required Guid InactiveEpisodeId { get; init; }

            public required Guid ActiveEpisodeOfInactiveParentId { get; init; }

            public required Guid BouquetId { get; init; }
        }
    }
}
