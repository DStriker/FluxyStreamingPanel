using System.Net;
using System.Net.Http.Json;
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
using Npgsql;

namespace Fluxy.IntegrationTests.Reseller
{
    /// <summary>
    /// The read-only reseller content surface: safe allowlists, source-free episode reads,
    /// members-only bouquet content, role-only access and GET-only fences.
    /// </summary>
    /// <remarks>
    /// Every seed plants a sentinel in every forbidden source-adjacent column, so a response
    /// that accidentally projects one of them is caught by both the exact key allowlist and a
    /// raw-JSON value scan.
    /// </remarks>
    public sealed class ResellerContentTests : IntegrationTestBase
    {
        private const string SourceSentinel = "https://secret.example/SENTINEL_SOURCE_TOKEN";
        private const string AudioSourceSentinel = "https://secret.example/SENTINEL_AUDIO_SOURCE";
        private const string VodSourceSentinel = "https://secret.example/SENTINEL_VOD_SOURCE";
        private const string VodSourceSentinelTwo = "https://secret.example/SENTINEL_VOD_SOURCE_TWO";
        private const string EpisodeSourceSentinel =
            "https://secret.example/SENTINEL_EPISODE_SOURCE_TOKEN";
        private const string EpisodeSourceSentinelTwo =
            "https://secret.example/SENTINEL_EPISODE_SOURCE_TWO";
        private const string SubtitleSentinel = "https://secret.example/SENTINEL_SUBTITLE";
        private const string EpisodeImageSentinel = "https://secret.example/SENTINEL_EPISODE_IMAGE";
        private const string ActiveSourceSentinel =
            "https://active.example/SENTINEL_ACTIVE_SOURCE";
        private const string EpgKeySentinel = "SENTINEL_EPG_KEY";

        private static readonly string[] ForbiddenKeys =
        [
            "activeSource",
            "sources",
            "files",
            "source",
            "restreamUserAgent",
            "restreamProxy",
            "restreamCookies",
            "restreamHeaders",
            "epgSourceId",
            "epgChannelKey",
            "subtitleUrl",
            "imageUrl",
            "available",
            "imdbId",
            "backdropUrl",
            "plot",
            "cast",
            "director",
            "genres",
            "countryCode",
            "transcodingProfileId",
            "transcodingServerId",
            "archiveServerId"
        ];

        public ResellerContentTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task TheRoleGateAdmitsOnlyAResellerAndEveryDeclaredReadIsNoStore()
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

            await CreateUserAsync(UserRole.Client, "client-reader");
            await SignInAsync(UserRole.Client, "client-reader", "Password1");
            foreach (var path in DeclaredGetPaths(scenario))
            {
                using var response = await GetAsync(path);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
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

                // The content controllers, the read-only surface and the existing reseller
                // routes all pass with the role alone. No permission is stacked.
                using var adminOnAdminRoute = await adminClient.GetAsync(
                    "/admin/video-streams",
                    TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, adminOnAdminRoute.StatusCode);
            }

            await CreateUserAsync(UserRole.Reseller, "seller-reader");
            await SignInAsync(UserRole.Reseller, "seller-reader", "Password1");

            foreach (var path in DeclaredGetPaths(scenario))
            {
                using var response = await GetAsync(path);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore, path);
            }

            foreach (var adminPath in new[]
            {
                "/admin/video-streams",
                "/admin/audio-streams",
                "/admin/video-on-demand",
                "/admin/series",
                "/admin/bouquets",
                "/admin/content-categories?type=videoStream",
                $"/admin/series/{scenario.SeriesId}/episodes"
            })
            {
                using var response = await GetAsync(adminPath);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }
        }

        [Fact]
        public async Task EveryAnswerUsesTheExactAllowlistAndNeverLeaksSeededSentinels()
        {
            var scenario = await SeedScenarioAsync();
            await CreateUserAsync(UserRole.Reseller, "seller-content");
            await SignInAsync(UserRole.Reseller, "seller-content", "Password1");

            using (var streams = await GetAsync("/reseller/video-streams?pageSize=100"))
            {
                Assert.Equal(HttpStatusCode.OK, streams.StatusCode);
                var raw = await ReadRawAsync(streams);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var items = root.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(4, items.Length);
                foreach (var item in items)
                {
                    AssertExactKeys(
                        item,
                        "id",
                        "name",
                        "status",
                        "type",
                        "categoryId",
                        "categoryName",
                        "logoUrl",
                        "hasEpg");
                }

                var byName = items.ToDictionary(item => item.GetProperty("name").GetString()!);
                Assert.True(byName["Alpha Stream"].GetProperty("hasEpg").GetBoolean());
                Assert.False(byName["Bravo Stream"].GetProperty("hasEpg").GetBoolean());
                Assert.False(byName["Charlie Stream"].GetProperty("hasEpg").GetBoolean());
                Assert.False(byName["Delta Stream"].GetProperty("hasEpg").GetBoolean());

                var alpha = byName["Alpha Stream"];
                Assert.Equal("Running", alpha.GetProperty("status").GetString());
                Assert.Equal("Permanent", alpha.GetProperty("type").GetString());
                Assert.Equal("Video Cat", alpha.GetProperty("categoryName").GetString());
                Assert.Equal("https://cdn.example/logo.png", alpha.GetProperty("logoUrl").GetString());
            }

            using (var audio = await GetAsync("/reseller/audio-streams"))
            {
                Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
                var raw = await ReadRawAsync(audio);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var item = Assert.Single(root.GetProperty("items").EnumerateArray());
                AssertExactKeys(
                    item,
                    "id",
                    "name",
                    "status",
                    "type",
                    "categoryId",
                    "categoryName",
                    "logoUrl");
                Assert.Equal("Audio One", item.GetProperty("name").GetString());
                Assert.False(item.TryGetProperty("hasEpg", out _));
            }

            using (var vod = await GetAsync("/reseller/video-on-demand?pageSize=100"))
            {
                Assert.Equal(HttpStatusCode.OK, vod.StatusCode);
                var raw = await ReadRawAsync(vod);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var row = root.GetProperty("items").EnumerateArray()
                    .Single(item => item.GetProperty("name").GetString() == "Vod One");
                AssertExactKeys(
                    row,
                    "id",
                    "name",
                    "status",
                    "type",
                    "categoryId",
                    "categoryName",
                    "posterUrl",
                    "releaseDate",
                    "rating");
                Assert.Equal("2024-01-02", row.GetProperty("releaseDate").GetString());
                Assert.Equal(7.5m, row.GetProperty("rating").GetDecimal());
            }

            using (var series = await GetAsync("/reseller/series"))
            {
                Assert.Equal(HttpStatusCode.OK, series.StatusCode);
                var raw = await ReadRawAsync(series);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var row = Assert.Single(root.GetProperty("items").EnumerateArray());
                AssertExactKeys(
                    row,
                    "id",
                    "name",
                    "status",
                    "categoryId",
                    "categoryName",
                    "posterUrl",
                    "seasonsCount",
                    "episodesCount",
                    "releaseDate",
                    "rating");
                Assert.Equal(2, row.GetProperty("seasonsCount").GetInt32());
                Assert.Equal(2, row.GetProperty("episodesCount").GetInt32());
            }

            using (var detail = await GetAsync($"/reseller/series/{scenario.SeriesId}"))
            {
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                var raw = await ReadRawAsync(detail);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var row = body.RootElement;
                AssertExactKeys(
                    row,
                    "id",
                    "name",
                    "status",
                    "categoryId",
                    "categoryName",
                    "posterUrl",
                    "seasonsCount",
                    "episodesCount",
                    "releaseDate",
                    "rating");
                Assert.Equal(scenario.SeriesId.ToString(), row.GetProperty("id").GetString());
                Assert.Equal("Shadow Series", row.GetProperty("name").GetString());
                Assert.Equal(2, row.GetProperty("seasonsCount").GetInt32());
                Assert.Equal(2, row.GetProperty("episodesCount").GetInt32());
            }

            using (var episodes = await GetAsync($"/reseller/series/{scenario.SeriesId}/episodes"))
            {
                Assert.Equal(HttpStatusCode.OK, episodes.StatusCode);
                var raw = await ReadRawAsync(episodes);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items", "total", "page", "pageSize");

                var rows = root.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(2, rows.Length);
                foreach (var row in rows)
                {
                    AssertExactKeys(
                        row,
                        "id",
                        "seriesId",
                        "seasonNumber",
                        "episodeNumber",
                        "name",
                        "status",
                        "type",
                        "releaseDate",
                        "rating");
                    Assert.Equal(scenario.SeriesId.ToString(), row.GetProperty("seriesId").GetString());
                }
            }

            using (var bouquets = await GetAsync("/reseller/bouquets"))
            {
                Assert.Equal(HttpStatusCode.OK, bouquets.StatusCode);
                var raw = await ReadRawAsync(bouquets);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items");

                var rows = root.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(2, rows.Length);
                Assert.Equal("Package First", rows[0].GetProperty("name").GetString());
                Assert.Equal("Package Main", rows[1].GetProperty("name").GetString());

                var main = rows[1];
                AssertExactKeys(
                    main,
                    "id",
                    "name",
                    "sortOrder",
                    "videoStreamCount",
                    "audioStreamCount",
                    "videoOnDemandCount",
                    "seriesCount");
                Assert.Equal(1, main.GetProperty("videoStreamCount").GetInt32());
                Assert.Equal(1, main.GetProperty("audioStreamCount").GetInt32());
                Assert.Equal(1, main.GetProperty("videoOnDemandCount").GetInt32());
                Assert.Equal(1, main.GetProperty("seriesCount").GetInt32());
            }

            using (var content = await GetAsync(
                $"/reseller/bouquets/{scenario.BouquetMainId}/content?contentType=videoStream"))
            {
                Assert.Equal(HttpStatusCode.OK, content.StatusCode);
                var raw = await ReadRawAsync(content);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "members");
                Assert.False(root.TryGetProperty("available", out _));

                var member = Assert.Single(root.GetProperty("members").EnumerateArray());
                AssertExactKeys(member, "id", "name", "categoryId", "categoryName");
                Assert.Equal(scenario.VideoFullId.ToString(), member.GetProperty("id").GetString());
                Assert.Equal("Alpha Stream", member.GetProperty("name").GetString());
                Assert.Equal("Video Cat", member.GetProperty("categoryName").GetString());
            }

            using (var categories = await GetAsync("/reseller/content-categories?type=VideoStream"))
            {
                Assert.Equal(HttpStatusCode.OK, categories.StatusCode);
                var raw = await ReadRawAsync(categories);
                AssertNoForbiddenValues(raw, scenario);

                using var body = JsonDocument.Parse(raw);
                var root = body.RootElement;
                AssertExactKeys(root, "items");
                Assert.False(root.TryGetProperty("total", out _));

                var rows = root.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(2, rows.Length);
                Assert.Equal("Video Cat", rows[0].GetProperty("name").GetString());
                Assert.Equal("Video Cat Two", rows[1].GetProperty("name").GetString());
                foreach (var row in rows)
                {
                    AssertExactKeys(row, "id", "name", "contentType", "sortOrder");
                    Assert.Equal("VideoStream", row.GetProperty("contentType").GetString());
                }
            }
        }

        [Fact]
        public async Task ListsPageFilterSortAndRefuseBrokenValuesUnderCamelCaseFields()
        {
            var scenario = await SeedScenarioAsync();
            await CreateUserAsync(UserRole.Reseller, "seller-lists");
            await SignInAsync(UserRole.Reseller, "seller-lists", "Password1");

            using (var page = await GetAsync(
                "/reseller/video-streams?page=1&pageSize=2&sortBy=name&sortOrder=asc"))
            {
                Assert.Equal(HttpStatusCode.OK, page.StatusCode);
                using var body = await ReadJsonAsync(page);
                var root = body.RootElement;
                Assert.Equal(4, root.GetProperty("total").GetInt32());
                Assert.Equal(2, root.GetProperty("items").GetArrayLength());
                Assert.Equal(
                    new[] { "Alpha Stream", "Bravo Stream" },
                    root.GetProperty("items").EnumerateArray()
                        .Select(item => item.GetProperty("name").GetString())
                        .ToArray());
            }

            using (var pageTwo = await GetAsync(
                "/reseller/video-streams?page=2&pageSize=2&sortBy=name&sortOrder=asc"))
            {
                Assert.Equal(HttpStatusCode.OK, pageTwo.StatusCode);
                using var body = await ReadJsonAsync(pageTwo);
                Assert.Equal(
                    new[] { "Charlie Stream", "Delta Stream" },
                    body.RootElement.GetProperty("items").EnumerateArray()
                        .Select(item => item.GetProperty("name").GetString())
                        .ToArray());
            }

            using (var filtered = await GetAsync(
                $"/reseller/video-streams?categoryId={scenario.VideoCategoryId}" +
                "&status=stopped&type=redirect&search=bravo"))
            {
                Assert.Equal(HttpStatusCode.OK, filtered.StatusCode);
                using var body = await ReadJsonAsync(filtered);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("Bravo Stream", row.GetProperty("name").GetString());
            }

            using (var vodSorted = await GetAsync(
                "/reseller/video-on-demand?sortBy=rating&sortOrder=desc"))
            {
                Assert.Equal(HttpStatusCode.OK, vodSorted.StatusCode);
                using var body = await ReadJsonAsync(vodSorted);
                Assert.Equal(
                    new[] { "Vod Two", "Vod One" },
                    body.RootElement.GetProperty("items").EnumerateArray()
                        .Select(item => item.GetProperty("name").GetString())
                        .ToArray());
            }

            using (var seriesSorted = await GetAsync(
                "/reseller/series?sortBy=episodes&sortOrder=desc&search=shadow"))
            {
                Assert.Equal(HttpStatusCode.OK, seriesSorted.StatusCode);
                using var body = await ReadJsonAsync(seriesSorted);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("Shadow Series", row.GetProperty("name").GetString());
            }

            using (var badVideo = await GetAsync(
                "/reseller/video-streams?page=0&pageSize=1001&search=" + new string('x', 201)
                + "&categoryId=nope&status=live&type=magic&sortBy=wat&sortOrder=side"))
            {
                await AssertCodeAsync(badVideo, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(
                    badVideo,
                    "page",
                    "pageSize",
                    "search",
                    "categoryId",
                    "status",
                    "type",
                    "sortBy",
                    "sortOrder");
            }

            using (var badAudio = await GetAsync(
                "/reseller/audio-streams?page=0&pageSize=1001&search=" + new string('x', 201)
                + "&categoryId=nope&status=live&type=magic&sortBy=wat&sortOrder=side"))
            {
                await AssertCodeAsync(badAudio, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(
                    badAudio,
                    "page",
                    "pageSize",
                    "search",
                    "categoryId",
                    "status",
                    "type",
                    "sortBy",
                    "sortOrder");
            }

            using (var badVod = await GetAsync(
                "/reseller/video-on-demand?page=0&pageSize=1001&search=" + new string('x', 201)
                + "&categoryId=nope&status=live&type=magic&sortBy=wat&sortOrder=side"))
            {
                await AssertCodeAsync(badVod, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(
                    badVod,
                    "page",
                    "pageSize",
                    "search",
                    "categoryId",
                    "status",
                    "type",
                    "sortBy",
                    "sortOrder");
            }

            using (var badSeries = await GetAsync(
                "/reseller/series?page=0&pageSize=1001&search=" + new string('x', 201)
                + "&categoryId=nope&status=live&sortBy=wat&sortOrder=side"))
            {
                await AssertCodeAsync(badSeries, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(
                    badSeries,
                    "page",
                    "pageSize",
                    "search",
                    "categoryId",
                    "status",
                    "sortBy",
                    "sortOrder");
            }

            using (var badEpisodes = await GetAsync(
                $"/reseller/series/{scenario.SeriesId}/episodes?page=0&pageSize=1001&search="
                + new string('x', 201)
                + "&seasonNumber=0&status=live&type=magic&sortBy=wat&sortOrder=side"))
            {
                await AssertCodeAsync(badEpisodes, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(
                    badEpisodes,
                    "page",
                    "pageSize",
                    "search",
                    "seasonNumber",
                    "status",
                    "type",
                    "sortBy",
                    "sortOrder");
            }

            using (var missingType = await GetAsync("/reseller/content-categories"))
            {
                await AssertCodeAsync(missingType, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(missingType, "type");
            }

            using (var invalidType = await GetAsync("/reseller/content-categories?type=podcast"))
            {
                await AssertCodeAsync(invalidType, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(invalidType, "type");
            }

            using (var missingContentType = await GetAsync(
                $"/reseller/bouquets/{scenario.BouquetMainId}/content"))
            {
                await AssertCodeAsync(
                    missingContentType,
                    HttpStatusCode.BadRequest,
                    "validation_failed");
                await AssertErrorKeysAsync(missingContentType, "contentType");
            }

            using (var invalidContentType = await GetAsync(
                $"/reseller/bouquets/{scenario.BouquetMainId}/content?contentType=podcast"))
            {
                await AssertCodeAsync(
                    invalidContentType,
                    HttpStatusCode.BadRequest,
                    "validation_failed");
                await AssertErrorKeysAsync(invalidContentType, "contentType");
            }
        }

        [Fact]
        public async Task EpisodeSearchMatchesTheNameOnlyWhileTheAdminSearchStillMatchesTheSource()
        {
            var scenario = await SeedScenarioAsync();
            await CreateUserAsync(UserRole.Reseller, "seller-search");
            await SignInAsync(UserRole.Reseller, "seller-search", "Password1");

            using (var sourceProbe = await GetAsync(
                $"/reseller/series/{scenario.SeriesId}/episodes?search=SENTINEL_EPISODE_SOURCE"))
            {
                Assert.Equal(HttpStatusCode.OK, sourceProbe.StatusCode);
                var raw = await ReadRawAsync(sourceProbe);
                Assert.DoesNotContain("SENTINEL", raw, StringComparison.Ordinal);

                using var body = JsonDocument.Parse(raw);
                Assert.Equal(0, body.RootElement.GetProperty("total").GetInt32());
                Assert.Empty(body.RootElement.GetProperty("items").EnumerateArray());
            }

            using (var nameSearch = await GetAsync(
                $"/reseller/series/{scenario.SeriesId}/episodes?search=pilot"))
            {
                Assert.Equal(HttpStatusCode.OK, nameSearch.StatusCode);
                var raw = await ReadRawAsync(nameSearch);
                Assert.DoesNotContain("SENTINEL", raw, StringComparison.Ordinal);
                Assert.DoesNotContain(EpisodeImageSentinel, raw, StringComparison.Ordinal);

                using var body = JsonDocument.Parse(raw);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("Pilot Episode", row.GetProperty("name").GetString());
                Assert.False(row.TryGetProperty("source", out _));
                Assert.False(row.TryGetProperty("imageUrl", out _));
            }

            using var adminClient = Fixture.CreateClient();
            await CreateUserAsync(UserRole.Admin, "admin-search");
            await SignInAsync(UserRole.Admin, "admin-search", "Password1", adminClient);

            using (var adminSourceSearch = await adminClient.GetAsync(
                $"/admin/series/{scenario.SeriesId}/episodes?search=SENTINEL_EPISODE_SOURCE",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, adminSourceSearch.StatusCode);
                using var body = await ReadJsonAsync(adminSourceSearch);
                var rows = body.RootElement.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(2, rows.Length);
                Assert.Contains(
                    rows,
                    row => row.GetProperty("source").GetString() == EpisodeSourceSentinel);
            }

            using (var adminNameSearch = await adminClient.GetAsync(
                $"/admin/series/{scenario.SeriesId}/episodes?search=pilot",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, adminNameSearch.StatusCode);
                using var body = await ReadJsonAsync(adminNameSearch);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("Pilot Episode", row.GetProperty("name").GetString());
                Assert.Equal(EpisodeSourceSentinel, row.GetProperty("source").GetString());
            }
        }

        [Fact]
        public async Task MissingSeriesAndBouquetRefusalsHonourTheCheckOrder()
        {
            await CreateUserAsync(UserRole.Reseller, "seller-missing");
            await SignInAsync(UserRole.Reseller, "seller-missing", "Password1");

            var missingSeries = Guid.NewGuid();
            var missingBouquet = Guid.NewGuid();

            using (var detail = await GetAsync($"/reseller/series/{missingSeries}"))
            {
                await AssertCodeAsync(detail, HttpStatusCode.NotFound, "series_not_found");
            }

            // The series existence check wins over the broken query.
            using (var episodes = await GetAsync(
                $"/reseller/series/{missingSeries}/episodes?page=0&seasonNumber=0"))
            {
                await AssertCodeAsync(episodes, HttpStatusCode.NotFound, "series_not_found");
            }

            // The content-type check wins over the missing bouquet, and a missing type is
            // also refused by that field before the bouquet is read.
            using (var badType = await GetAsync(
                $"/reseller/bouquets/{missingBouquet}/content?contentType=podcast"))
            {
                await AssertCodeAsync(badType, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(badType, "contentType");
            }

            using (var noType = await GetAsync($"/reseller/bouquets/{missingBouquet}/content"))
            {
                await AssertCodeAsync(noType, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(noType, "contentType");
            }

            using (var missingContent = await GetAsync(
                $"/reseller/bouquets/{missingBouquet}/content?contentType=videoStream"))
            {
                await AssertCodeAsync(missingContent, HttpStatusCode.NotFound, "bouquet_not_found");
            }
        }

        [Fact]
        public async Task EveryFenceAnswersMethodNotAllowedWithoutCsrfAndMutatesNothing()
        {
            var scenario = await SeedScenarioAsync();
            await CreateUserAsync(UserRole.Reseller, "seller-fence");
            await SignInAsync(UserRole.Reseller, "seller-fence", "Password1");

            await using var connection = await Fixture.OpenConnectionAsync();
            var cancellationToken = TestContext.Current.CancellationToken;

            var episodeBefore = await TestDataSeeder.ReadEpisodeSourceAsync(
                connection,
                scenario.EpisodePilotId,
                cancellationToken);
            var activeSourceBefore = await TestDataSeeder.ReadActiveSourceAsync(
                connection,
                scenario.VideoFullId,
                cancellationToken);
            var countsBefore = await ReadTableCountsAsync(connection, cancellationToken);
            var snapshotsBefore = await ReadVisibleSnapshotsAsync(scenario);

            foreach (var (method, path) in FenceCases(scenario))
            {
                using var request = new HttpRequestMessage(method, path);

                // A deliberately malformed body: the fence must not bind or read it, and no
                // antiforgery token is sent.
                if (method == HttpMethod.Post
                    || method == HttpMethod.Put
                    || method == HttpMethod.Patch)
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
            Assert.Equal(countsBefore.Keys, countsAfter.Keys);
            foreach (var table in countsBefore.Keys)
            {
                Assert.Equal(countsBefore[table], countsAfter[table]);
            }

            var episodeAfter = await TestDataSeeder.ReadEpisodeSourceAsync(
                connection,
                scenario.EpisodePilotId,
                cancellationToken);
            Assert.Equal(episodeBefore, episodeAfter);

            var activeSourceAfter = await TestDataSeeder.ReadActiveSourceAsync(
                connection,
                scenario.VideoFullId,
                cancellationToken);
            Assert.Equal(activeSourceBefore, activeSourceAfter);

            var snapshotsAfter = await ReadVisibleSnapshotsAsync(scenario);
            Assert.Equal(snapshotsBefore.Keys, snapshotsAfter.Keys);
            foreach (var path in snapshotsBefore.Keys)
            {
                Assert.Equal(snapshotsBefore[path], snapshotsAfter[path]);
            }
        }

        [Fact]
        public async Task UnknownUnrelatedPathsStayNotFound()
        {
            await CreateUserAsync(UserRole.Reseller, "seller-unknown");
            await SignInAsync(UserRole.Reseller, "seller-unknown", "Password1");

            var id = Guid.NewGuid();
            foreach (var path in new[]
            {
                "/reseller/unknown-surface",
                "/reseller/video-streams/not-a-guid",
                $"/reseller/video-streams/{id}/unknown",
                $"/reseller/audio-streams/{id}/unknown",
                $"/reseller/video-on-demand/{id}/unknown",
                $"/reseller/series/{id}/unknown",
                $"/reseller/series/{id}/episodes/{Guid.NewGuid()}/unknown",
                "/reseller/bouquets/not-a-guid",
                $"/reseller/bouquets/{id}/unknown",
                $"/reseller/content-categories/{id}/unknown"
            })
            {
                using var response = await GetAsync(path);
                await AssertCodeAsync(response, HttpStatusCode.NotFound, "not_found");
            }
        }

        // ---- helpers -------------------------------------------------------

        private static string[] DeclaredGetPaths(Scenario scenario) =>
        [
            "/reseller/video-streams",
            "/reseller/audio-streams",
            "/reseller/video-on-demand",
            "/reseller/series",
            $"/reseller/series/{scenario.SeriesId}",
            $"/reseller/series/{scenario.SeriesId}/episodes",
            "/reseller/bouquets",
            $"/reseller/bouquets/{scenario.BouquetMainId}/content?contentType=videoStream",
            "/reseller/content-categories?type=videoStream"
        ];

        private static IEnumerable<(HttpMethod Method, string Path)> FenceCases(Scenario scenario)
        {
            string[] all = ["GET", "POST", "PUT", "PATCH", "DELETE"];
            string[] writes = ["POST", "PUT", "PATCH", "DELETE"];

            static HttpMethod Method(string name) => new(name);

            var video = $"/reseller/video-streams";
            foreach (var verb in writes)
            {
                yield return (Method(verb), video);
            }

            foreach (var suffix in new[]
            {
                "bulk",
                "import",
                scenario.VideoFullId.ToString(),
                $"{scenario.VideoFullId}/start",
                $"{scenario.VideoFullId}/stop",
                $"{scenario.VideoFullId}/restart"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{video}/{suffix}");
                }
            }

            var audio = "/reseller/audio-streams";
            foreach (var verb in writes)
            {
                yield return (Method(verb), audio);
            }

            foreach (var suffix in new[]
            {
                "bulk",
                "import",
                scenario.AudioId.ToString(),
                $"{scenario.AudioId}/start",
                $"{scenario.AudioId}/stop",
                $"{scenario.AudioId}/restart"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{audio}/{suffix}");
                }
            }

            var vod = "/reseller/video-on-demand";
            foreach (var verb in writes)
            {
                yield return (Method(verb), vod);
            }

            foreach (var suffix in new[]
            {
                "bulk",
                "import",
                "transcode-formats",
                scenario.VodOneId.ToString(),
                $"{scenario.VodOneId}/play",
                $"{scenario.VodOneId}/transcodes"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{vod}/{suffix}");
                }
            }

            var series = "/reseller/series";
            foreach (var verb in writes)
            {
                yield return (Method(verb), series);
                yield return (Method(verb), $"{series}/{scenario.SeriesId}");
            }

            foreach (var suffix in new[]
            {
                "bulk",
                "transcode-formats",
                $"{scenario.SeriesId}/seasons",
                $"{scenario.SeriesId}/episodes/bulk",
                $"{scenario.SeriesId}/episodes/{scenario.EpisodePilotId}",
                $"{scenario.SeriesId}/episodes/{scenario.EpisodePilotId}/transcodes"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{series}/{suffix}");
                }
            }

            var episodes = $"/reseller/series/{scenario.SeriesId}/episodes";
            foreach (var verb in writes)
            {
                yield return (Method(verb), episodes);
            }

            foreach (var suffix in new[]
            {
                "bulk",
                scenario.EpisodePilotId.ToString(),
                $"{scenario.EpisodePilotId}/transcodes"
            })
            {
                foreach (var verb in all)
                {
                    yield return (Method(verb), $"{episodes}/{suffix}");
                }
            }

            var bouquets = "/reseller/bouquets";
            foreach (var verb in writes)
            {
                yield return (Method(verb), bouquets);
            }

            foreach (var verb in all)
            {
                yield return (Method(verb), $"{bouquets}/order");
                yield return (Method(verb), $"{bouquets}/{scenario.BouquetMainId}");
            }

            foreach (var verb in writes)
            {
                yield return (Method(verb), $"{bouquets}/{scenario.BouquetMainId}/content");
            }

            var categories = "/reseller/content-categories";
            foreach (var verb in writes)
            {
                yield return (Method(verb), categories);
            }

            foreach (var verb in all)
            {
                yield return (Method(verb), $"{categories}/order");
                yield return (Method(verb), $"{categories}/{scenario.VideoCategoryId}");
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
            Guid videoFullId;
            Guid videoSourceOnlyId;
            Guid videoKeyOnlyId;
            Guid videoBlankKeyId;
            Guid audioId;
            Guid vodOneId;
            Guid vodTwoId;
            Guid seriesId;
            Guid episodePilotId;
            Guid episodeFinaleId;
            Guid bouquetFirstId;
            Guid bouquetMainId;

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
                _ = await categories.AddAsync(
                    new NewContentCategory { Name = "Video Cat Two", Type = ContentType.VideoStream },
                    2,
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

                epgSourceId = await epgSources.AddAsync(
                    new EpgSourceWrite
                    {
                        Name = "Guide",
                        Url = "https://guide.example/xmltv.xml",
                        DaysKeep = 7
                    },
                    cancellationToken);

                videoFullId = await streams.AddAsync(
                    new VideoStreamWrite
                    {
                        Name = "Alpha Stream",
                        Type = VideoStreamType.Permanent,
                        Status = VideoStreamStatus.Running,
                        CategoryId = videoCategoryId,
                        LogoUrl = "https://cdn.example/logo.png",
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
                        EpgChannelKey = EpgKeySentinel
                    },
                    cancellationToken);

                videoSourceOnlyId = await streams.AddAsync(
                    new VideoStreamWrite
                    {
                        Name = "Bravo Stream",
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

                videoKeyOnlyId = await streams.AddAsync(
                    new VideoStreamWrite
                    {
                        Name = "Charlie Stream",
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

                videoBlankKeyId = await streams.AddAsync(
                    new VideoStreamWrite
                    {
                        Name = "Delta Stream",
                        Type = VideoStreamType.Permanent,
                        Status = VideoStreamStatus.Running,
                        CategoryId = videoCategoryId,
                        DelayMinutes = 0,
                        ArchiveDays = 0,
                        VodItems = [],
                        Sources = [],
                        Files = [],
                        EpgSourceId = epgSourceId,
                        EpgChannelKey = "   "
                    },
                    cancellationToken);

                audioId = await audioStreams.AddAsync(
                    new AudioStreamWrite
                    {
                        Name = "Audio One",
                        Type = AudioStreamType.OnDemand,
                        Status = AudioStreamStatus.Running,
                        CategoryId = audioCategoryId,
                        LogoUrl = "https://cdn.example/audio-logo.png",
                        Sources = [AudioSourceSentinel],
                        RestreamUserAgent = "SENTINEL_USER_AGENT",
                        RestreamProxy = "http://user:SENTINEL_PROXY@proxy.example:8080",
                        RestreamCookies = "SENTINEL_COOKIE",
                        RestreamHeaders = "X-Secret: SENTINEL_AUDIO_HEADER"
                    },
                    cancellationToken);

                vodOneId = await videos.AddAsync(
                    new VodItemWrite
                    {
                        Name = "Vod One",
                        Status = VodStatus.Active,
                        Type = VodType.Relay,
                        CategoryId = vodCategoryId,
                        Source = VodSourceSentinel,
                        SubtitleUrl = SubtitleSentinel,
                        ImdbId = "ttSENTINEL_VOD",
                        PosterUrl = "https://cdn.example/poster.jpg",
                        BackdropUrl = "https://secret.example/SENTINEL_BACKDROP",
                        Plot = "SENTINEL_PLOT",
                        Cast = ["SENTINEL_CAST"],
                        Director = "SENTINEL_DIRECTOR",
                        Genres = ["SENTINEL_GENRE"],
                        ReleaseDate = new DateOnly(2024, 1, 2),
                        Rating = 7.5m,
                        CountryCode = "US"
                    },
                    cancellationToken);

                vodTwoId = await videos.AddAsync(
                    new VodItemWrite
                    {
                        Name = "Vod Two",
                        Status = VodStatus.Active,
                        Type = VodType.Redirect,
                        CategoryId = vodCategoryId,
                        Source = VodSourceSentinelTwo,
                        PosterUrl = "https://cdn.example/poster-two.jpg",
                        ReleaseDate = new DateOnly(2025, 1, 2),
                        Rating = 9.0m,
                        Cast = [],
                        Genres = []
                    },
                    cancellationToken);

                seriesId = await seriesRepository.AddAsync(
                    new SeriesWrite
                    {
                        Name = "Shadow Series",
                        Status = SeriesStatus.Active,
                        CategoryId = seriesCategoryId,
                        ImdbId = "ttSENTINEL_SERIES",
                        PosterUrl = "https://cdn.example/series.jpg",
                        BackdropUrl = "https://secret.example/SENTINEL_SERIES_BACKDROP",
                        Plot = "SENTINEL_SERIES_PLOT",
                        Cast = ["SENTINEL_SERIES_CAST"],
                        Director = "SENTINEL_SERIES_DIRECTOR",
                        Genres = ["SENTINEL_SERIES_GENRE"],
                        ReleaseDate = new DateOnly(2024, 3, 4),
                        Rating = 8.5m
                    },
                    cancellationToken);

                episodePilotId = await episodes.AddAsync(
                    new EpisodeWrite
                    {
                        SeriesId = seriesId,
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

                episodeFinaleId = await episodes.AddAsync(
                    new EpisodeWrite
                    {
                        SeriesId = seriesId,
                        SeasonNumber = 2,
                        EpisodeNumber = 1,
                        Name = "Finale Episode",
                        Source = EpisodeSourceSentinelTwo,
                        Status = EpisodeStatus.Inactive,
                        Type = EpisodeType.Redirect,
                        ImageUrl = EpisodeImageSentinel,
                        ReleaseDate = new DateOnly(2025, 3, 5),
                        Rating = 8.0m
                    },
                    cancellationToken);

                bouquetFirstId = await bouquets.AddAsync(
                    new NewBouquet { Name = "Package First" },
                    1,
                    cancellationToken);
                bouquetMainId = await bouquets.AddAsync(
                    new NewBouquet { Name = "Package Main" },
                    2,
                    cancellationToken);

                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var bouquets = scope.ServiceProvider.GetRequiredService<IBouquetRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

                await bouquets.SetContentAsync(
                    bouquetMainId,
                    ContentType.VideoStream,
                    [videoFullId],
                    cancellationToken);
                await bouquets.SetContentAsync(
                    bouquetMainId,
                    ContentType.AudioStream,
                    [audioId],
                    cancellationToken);
                await bouquets.SetContentAsync(
                    bouquetMainId,
                    ContentType.VideoOnDemand,
                    [vodOneId],
                    cancellationToken);
                await bouquets.SetContentAsync(
                    bouquetMainId,
                    ContentType.Series,
                    [seriesId],
                    cancellationToken);

                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetActiveSourceAsync(
                    connection,
                    videoFullId,
                    ActiveSourceSentinel,
                    cancellationToken);
            }

            return new Scenario
            {
                VideoCategoryId = videoCategoryId,
                AudioCategoryId = audioCategoryId,
                VodCategoryId = vodCategoryId,
                SeriesCategoryId = seriesCategoryId,
                EpgSourceId = epgSourceId,
                VideoFullId = videoFullId,
                VideoSourceOnlyId = videoSourceOnlyId,
                VideoKeyOnlyId = videoKeyOnlyId,
                VideoBlankKeyId = videoBlankKeyId,
                AudioId = audioId,
                VodOneId = vodOneId,
                VodTwoId = vodTwoId,
                SeriesId = seriesId,
                EpisodePilotId = episodePilotId,
                EpisodeFinaleId = episodeFinaleId,
                BouquetFirstId = bouquetFirstId,
                BouquetMainId = bouquetMainId
            };
        }

        private async Task<Dictionary<string, string>> ReadVisibleSnapshotsAsync(Scenario scenario)
        {
            var paths = new[]
            {
                "/reseller/video-streams?pageSize=100",
                "/reseller/audio-streams?pageSize=100",
                "/reseller/video-on-demand?pageSize=100",
                "/reseller/series?pageSize=100",
                $"/reseller/series/{scenario.SeriesId}",
                $"/reseller/series/{scenario.SeriesId}/episodes?pageSize=100",
                "/reseller/bouquets",
                $"/reseller/bouquets/{scenario.BouquetMainId}/content?contentType=videoStream",
                "/reseller/content-categories?type=videoStream"
            };

            var snapshots = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var path in paths)
            {
                using var response = await GetAsync(path);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                snapshots[path] = await ReadRawAsync(response);
            }

            return snapshots;
        }

        private static async Task<Dictionary<string, long>> ReadTableCountsAsync(
            NpgsqlConnection connection,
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
                "bouquet_series",
                "content_categories"
            };

            var counts = new Dictionary<string, long>(StringComparer.Ordinal);

            foreach (var table in tables)
            {
                await using var command = new NpgsqlCommand(
                    $"select count(*) from {table}",
                    connection);
                counts[table] = Convert.ToInt64(
                    await command.ExecuteScalarAsync(cancellationToken));
            }

            return counts;
        }

        private async Task<HttpResponseMessage> GetAsync(string path)
            => await Client.GetAsync(path, TestContext.Current.CancellationToken);

        private static async Task<string> ReadRawAsync(HttpResponseMessage response)
            => await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        private static async Task AssertErrorKeysAsync(
            HttpResponseMessage response,
            params string[] expected)
        {
            using var body = await response.Content.ReadAsStreamAsync();
            using var document = await JsonDocument.ParseAsync(
                body,
                cancellationToken: TestContext.Current.CancellationToken);
            var errors = document.RootElement.GetProperty("errors");
            var keys = errors.EnumerateObject()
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

        private static void AssertNoForbiddenValues(string raw, Scenario scenario)
        {
            Assert.DoesNotContain("SENTINEL", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(EpgKeySentinel, raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(scenario.EpgSourceId.ToString(), raw, StringComparison.OrdinalIgnoreCase);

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
                        Assert.DoesNotContain(
                            property.Name,
                            ForbiddenKeys,
                            StringComparer.Ordinal);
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

        private sealed record Scenario
        {
            public required Guid VideoCategoryId { get; init; }
            public required Guid AudioCategoryId { get; init; }
            public required Guid VodCategoryId { get; init; }
            public required Guid SeriesCategoryId { get; init; }
            public required Guid EpgSourceId { get; init; }
            public required Guid VideoFullId { get; init; }
            public required Guid VideoSourceOnlyId { get; init; }
            public required Guid VideoKeyOnlyId { get; init; }
            public required Guid VideoBlankKeyId { get; init; }
            public required Guid AudioId { get; init; }
            public required Guid VodOneId { get; init; }
            public required Guid VodTwoId { get; init; }
            public required Guid SeriesId { get; init; }
            public required Guid EpisodePilotId { get; init; }
            public required Guid EpisodeFinaleId { get; init; }
            public required Guid BouquetFirstId { get; init; }
            public required Guid BouquetMainId { get; init; }
        }
    }
}
