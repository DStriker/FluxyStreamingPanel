using System.Net;
using System.Text.Json;
using Fluxy.Application.Epg.Services;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Infrastructure.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Epg
{
    /// <summary>
    /// The manual reload endpoint through the real composition root and PostgreSQL, with the
    /// fake source fetcher declaring the feed bytes: forced all-source replacement while the
    /// scheduler is disabled, partial failure isolation, zero sources, CSRF, permissions and the
    /// shared sweep gate's 409 answer.
    /// </summary>
    public sealed class EpgReloadEndpointTests : IntegrationTestBase
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 25, 4, 0, 0, TimeSpan.Zero);

        private const string ReloadPath = "/admin/epg-sources/reload";

        public EpgReloadEndpointTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AReloadRefreshesEverySourceWhileDisabledReplacesSnapshotsAndPrunes()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await CreateAdminAndSignInAsync();
            Fixture.Clock.AdjustTime(Now);

            const string firstUrl = "https://epg-reload-first.test/guide.xml";
            const string secondUrl = "https://epg-reload-second.test/guide.xml";
            Guid firstId;
            Guid secondId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                firstId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Reload first",
                    firstUrl,
                    daysKeep: 2,
                    cancellationToken: cancellationToken);
                secondId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Reload second",
                    secondUrl,
                    daysKeep: 7,
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Reload first channel",
                    firstId,
                    "channel",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Reload second channel",
                    secondId,
                    "channel",
                    cancellationToken: cancellationToken);
            }

            // Both sources carry a fresh timestamp - they would not be due under the 03:00 daily
            // schedule - and an old snapshot the replacement must remove.
            var freshBeforeSweep = Now.AddMinutes(-30);

            await ReplaceAsync(
                firstId,
                [Programme(firstId, "channel", "Old first", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero))],
                freshBeforeSweep,
                cancellationToken);

            await ReplaceAsync(
                secondId,
                [Programme(secondId, "channel", "Old second", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero))],
                freshBeforeSweep,
                cancellationToken);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, firstId, "old-first-raw", cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, secondId, "old-second-raw", cancellationToken);
            }

            var firstXml =
                "<tv>" +
                "<programme start=\"20261220000000\" stop=\"20261220060000\" channel=\"channel\">" +
                "<title>Stale</title></programme>" +
                "<programme start=\"20261226000000\" stop=\"20261226020000\" channel=\"channel\">" +
                "<title>Fresh first</title></programme>" +
                "<programme start=\"20261226000000\" stop=\"20261226010000\" channel=\"channel\">" +
                "<title>   </title></programme>" +
                "<programme start=\"20261226000000\" stop=\"20261226020000\" channel=\"unused\">" +
                "<title>Ignored first</title></programme>" +
                "</tv>";
            var secondXml =
                "<tv>" +
                "<programme start=\"20261226000000\" stop=\"20261226020000\" channel=\"channel\">" +
                "<title>Fresh second</title></programme>" +
                "</tv>";

            Fixture.Factory.EpgFetcher.SetOutcome(firstUrl, FakeEpgSourceFetcher.SucceededWith(firstXml));
            Fixture.Factory.EpgFetcher.SetOutcome(secondUrl, FakeEpgSourceFetcher.SucceededWith(secondXml));

            var csrf = await GetCsrfTokenAsync();
            using var response = await PostReloadAsync(csrf);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.Equal("epg_reload_completed", root.GetProperty("code").GetString());
            Assert.Equal(
                "The programme guide refresh has finished.",
                root.GetProperty("message").GetString());
            Assert.Equal(2, root.GetProperty("sourcesConsidered").GetInt32());
            Assert.Equal(2, root.GetProperty("sourcesRefreshed").GetInt32());
            Assert.Equal(0, root.GetProperty("sourcesFailed").GetInt32());
            Assert.Equal(3, root.GetProperty("programmesStored").GetInt32());
            Assert.Equal(1, root.GetProperty("programmesSkipped").GetInt32());
            Assert.Equal(1, root.GetProperty("rowsPruned").GetInt32());
            Assert.True(root.TryGetProperty("failedSources", out var cleanFailedSources));
            Assert.Equal(JsonValueKind.Array, cleanFailedSources.ValueKind);
            Assert.Equal(0, cleanFailedSources.GetArrayLength());
            Assert.False(root.TryGetProperty("sourcesDue", out _));
            Assert.False(root.TryGetProperty("sources", out _));
            Assert.False(root.TryGetProperty("url", out _));
            Assert.False(root.TryGetProperty("rawData", out _));
            Assert.False(root.TryGetProperty("programmesIgnored", out _));

            Assert.Equal(2, Fixture.Factory.EpgFetcher.Calls.Count);
            Assert.Contains(firstUrl, Fixture.Factory.EpgFetcher.Calls);
            Assert.Contains(secondUrl, Fixture.Factory.EpgFetcher.Calls);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var firstColumns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    firstId,
                    cancellationToken);
                Assert.Null(firstColumns.RawData);
                Assert.Equal(Now, firstColumns.LastEpgUpdatedAt);
                Assert.Equal(
                    1,
                    await TestDataSeeder.CountEpgDataAsync(connection, firstId, cancellationToken));

                var secondColumns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    secondId,
                    cancellationToken);
                Assert.Null(secondColumns.RawData);
                Assert.Equal(Now, secondColumns.LastEpgUpdatedAt);
                Assert.Equal(
                    1,
                    await TestDataSeeder.CountEpgDataAsync(connection, secondId, cancellationToken));
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var firstRows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = firstId, ChannelId = "channel" }],
                cancellationToken);
            Assert.Equal("Fresh first", Assert.Single(firstRows).Title);
            Assert.Empty(await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = firstId, ChannelId = "unused" }],
                cancellationToken));

            var secondRows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = secondId, ChannelId = "channel" }],
                cancellationToken);
            Assert.Equal("Fresh second", Assert.Single(secondRows).Title);
        }

        [Fact]
        public async Task AReloadWithAFailedSourceAnswers200AndKeepsThatSourcesSnapshot()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await CreateAdminAndSignInAsync();
            Fixture.Clock.AdjustTime(Now);

            const string failedUrl = "https://epg-reload-failed.test/guide.xml";
            const string healthyUrl = "https://epg-reload-healthy.test/guide.xml";
            Guid failedId;
            Guid healthyId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                failedId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Reload failed",
                    failedUrl,
                    daysKeep: 1,
                    cancellationToken: cancellationToken);
                healthyId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Reload healthy",
                    healthyUrl,
                    daysKeep: 7,
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Reload failed channel",
                    failedId,
                    "channel",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Reload healthy channel",
                    healthyId,
                    "channel",
                    cancellationToken: cancellationToken);
            }

            var oldRefresh = new DateTimeOffset(2026, 12, 24, 3, 10, 0, TimeSpan.Zero);

            await ReplaceAsync(
                failedId,
                [
                    Programme(failedId, "channel", "Old stale", new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero)),
                    Programme(failedId, "channel", "Old live", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero)),
                    Programme(failedId, "unused", "Old unused", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero))
                ],
                oldRefresh,
                cancellationToken);

            Fixture.Factory.EpgFetcher.SetOutcome(
                failedUrl,
                FakeEpgSourceFetcher.FailedWith(EpgRefreshFailure.HttpFailure));

            var healthyXml =
                "<tv>" +
                "<programme start=\"20261215000000\" stop=\"20261215060000\" channel=\"channel\">" +
                "<title>Healthy stale</title></programme>" +
                "<programme start=\"20261226000000\" stop=\"20261226020000\" channel=\"channel\">" +
                "<title>Healthy fresh</title></programme>" +
                "</tv>";
            Fixture.Factory.EpgFetcher.SetOutcome(
                healthyUrl,
                FakeEpgSourceFetcher.SucceededWith(healthyXml));

            (string? RawData, DateTimeOffset? LastEpgUpdatedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt) before;

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, failedId, "failed-old-raw", cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, healthyId, "healthy-old-raw", cancellationToken);
                before = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    failedId,
                    cancellationToken);
            }

            var csrf = await GetCsrfTokenAsync();
            using var response = await PostReloadAsync(csrf);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.Equal("epg_reload_completed", root.GetProperty("code").GetString());
            Assert.Equal(2, root.GetProperty("sourcesConsidered").GetInt32());
            Assert.Equal(1, root.GetProperty("sourcesRefreshed").GetInt32());
            Assert.Equal(1, root.GetProperty("sourcesFailed").GetInt32());
            Assert.Equal(2, root.GetProperty("programmesStored").GetInt32());
            Assert.Equal(0, root.GetProperty("programmesSkipped").GetInt32());
            Assert.Equal(3, root.GetProperty("rowsPruned").GetInt32());
            Assert.False(root.TryGetProperty("programmesIgnored", out _));
            Assert.False(root.TryGetProperty("rawData", out _));

            var failedSources = root.GetProperty("failedSources");
            Assert.Equal(root.GetProperty("sourcesFailed").GetInt32(), failedSources.GetArrayLength());
            var failedEntry = Assert.Single(failedSources.EnumerateArray());
            Assert.Equal(
                new[] { "id", "name", "code" },
                failedEntry.EnumerateObject().Select(property => property.Name).ToArray());
            Assert.Equal(failedId.ToString(), failedEntry.GetProperty("id").GetString());
            Assert.Equal("Reload failed", failedEntry.GetProperty("name").GetString());
            Assert.Equal("epg_refresh_http_failure", failedEntry.GetProperty("code").GetString());
            var failedJson = failedEntry.GetRawText();
            Assert.DoesNotContain(failedUrl, failedJson);
            Assert.DoesNotContain("failed-old-raw", failedJson);
            Assert.DoesNotContain("Exception", failedJson);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var failedColumns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    failedId,
                    cancellationToken);
                Assert.Equal("failed-old-raw", before.RawData);
                Assert.Null(failedColumns.RawData);
                Assert.Equal(oldRefresh, failedColumns.LastEpgUpdatedAt);
                Assert.Equal(before.CreatedAt, failedColumns.CreatedAt);
                Assert.Equal(before.UpdatedAt, failedColumns.UpdatedAt);
                Assert.Equal(
                    1,
                    await TestDataSeeder.CountEpgDataAsync(connection, failedId, cancellationToken));

                var healthyColumns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    healthyId,
                    cancellationToken);
                Assert.Null(healthyColumns.RawData);
                Assert.Equal(Now, healthyColumns.LastEpgUpdatedAt);
                Assert.Equal(
                    1,
                    await TestDataSeeder.CountEpgDataAsync(connection, healthyId, cancellationToken));
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var failedRows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = failedId, ChannelId = "channel" }],
                cancellationToken);
            Assert.Equal("Old live", Assert.Single(failedRows).Title);
            Assert.Empty(await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = failedId, ChannelId = "unused" }],
                cancellationToken));

            var healthyRows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = healthyId, ChannelId = "channel" }],
                cancellationToken);
            Assert.Equal("Healthy fresh", Assert.Single(healthyRows).Title);
        }

        [Fact]
        public async Task AReloadWithNoSourcesAnswers200WithZeroCountsAndNeverFetches()
        {
            await CreateAdminAndSignInAsync();

            var csrf = await GetCsrfTokenAsync();
            using var response = await PostReloadAsync(csrf);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.Equal("epg_reload_completed", root.GetProperty("code").GetString());
            Assert.Equal(
                "The programme guide refresh has finished.",
                root.GetProperty("message").GetString());
            Assert.Equal(0, root.GetProperty("sourcesConsidered").GetInt32());
            Assert.Equal(0, root.GetProperty("sourcesRefreshed").GetInt32());
            Assert.Equal(0, root.GetProperty("sourcesFailed").GetInt32());
            Assert.Equal(0, root.GetProperty("programmesStored").GetInt32());
            Assert.Equal(0, root.GetProperty("programmesSkipped").GetInt32());
            Assert.Equal(0, root.GetProperty("rowsPruned").GetInt32());
            Assert.False(root.TryGetProperty("programmesIgnored", out _));
            Assert.True(root.TryGetProperty("failedSources", out var emptyFailedSources));
            Assert.Equal(JsonValueKind.Array, emptyFailedSources.ValueKind);
            Assert.Equal(0, emptyFailedSources.GetArrayLength());
            Assert.Empty(Fixture.Factory.EpgFetcher.Calls);
        }

        [Fact]
        public async Task AReloadRequiresCsrfBeforeAnySweepWork()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await CreateAdminAndSignInAsync();

            const string url = "https://epg-reload-csrf.test/guide.xml";
            Guid sourceId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Reload csrf",
                    url,
                    cancellationToken: cancellationToken);
            }

            Fixture.Factory.EpgFetcher.SetOutcome(url, FakeEpgSourceFetcher.SucceededWith("<tv />"));

            // A real antiforgery cookie exists before both refusals, so the second proves a
            // mismatched value and the first a missing one.
            _ = await GetCsrfTokenAsync();

            using var noToken = await PostReloadAsync();
            await AssertCodeAsync(noToken, HttpStatusCode.BadRequest, "csrf_invalid");

            using var badToken = await PostReloadAsync("not-a-token");
            await AssertCodeAsync(badToken, HttpStatusCode.BadRequest, "csrf_invalid");

            Assert.Empty(Fixture.Factory.EpgFetcher.Calls);

            await using var connection = await Fixture.OpenConnectionAsync();
            var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                connection,
                sourceId,
                cancellationToken);
            Assert.Null(columns.RawData);
            Assert.Null(columns.LastEpgUpdatedAt);
        }

        [Fact]
        public async Task AReloadRequiresAnAdminSessionAndTheEditPermission()
        {
            var cancellationToken = TestContext.Current.CancellationToken;

            const string url = "https://epg-reload-auth.test/guide.xml";
            Guid sourceId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Reload auth",
                    url,
                    cancellationToken: cancellationToken);
            }

            Fixture.Factory.EpgFetcher.SetOutcome(url, FakeEpgSourceFetcher.SucceededWith("<tv />"));

            using var anonymous = Fixture.CreateClient();
            using var anonymousResponse = await PostReloadAsync(client: anonymous);
            await AssertCodeAsync(anonymousResponse, HttpStatusCode.Unauthorized, "auth_required");

            var streamOperators = await CreateGroupAsync(
                "Stream operators",
                UserRole.Admin,
                UserStatus.Registered,
                UserPermission.ViewStreams,
                UserPermission.EditStreams);

            using var operatorClient = Fixture.CreateClient();
            await CreateUserAsync(UserRole.Admin, "reloadoperator", groupId: streamOperators);
            await SignInAsync(UserRole.Admin, "reloadoperator", "Password1", operatorClient);
            using var operatorResponse = await PostReloadAsync(
                await GetCsrfTokenAsync(operatorClient),
                operatorClient);
            await AssertCodeAsync(operatorResponse, HttpStatusCode.Forbidden, "permission_denied");

            var readers = await CreateGroupAsync(
                "Guide readers",
                UserRole.Admin,
                UserStatus.Registered,
                UserPermission.ViewEpgSources);

            using var readerClient = Fixture.CreateClient();
            await CreateUserAsync(UserRole.Admin, "reloadreader", groupId: readers);
            await SignInAsync(UserRole.Admin, "reloadreader", "Password1", readerClient);
            using var readerResponse = await PostReloadAsync(
                await GetCsrfTokenAsync(readerClient),
                readerClient);
            await AssertCodeAsync(readerResponse, HttpStatusCode.Forbidden, "permission_denied");

            Assert.Empty(Fixture.Factory.EpgFetcher.Calls);

            await using var connection = await Fixture.OpenConnectionAsync();
            var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                connection,
                sourceId,
                cancellationToken);
            Assert.Null(columns.RawData);
            Assert.Null(columns.LastEpgUpdatedAt);
        }

        [Fact]
        public async Task AReloadWithMultipleFailedSourcesListsThemInSourceOrderWithExactCodes()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await CreateAdminAndSignInAsync();
            Fixture.Clock.AdjustTime(Now);

            const string blockedUrl = "https://epg-reload-blocked.test/guide.xml";
            const string malformedUrl = "https://epg-reload-malformed.test/guide.xml";
            const string healthyUrl = "https://epg-reload-third.test/guide.xml";
            Guid blockedId;
            Guid malformedId;
            Guid healthyId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                // Names sort alphabetically, which is the source-list order the sweep iterates.
                blockedId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "A blocked source",
                    blockedUrl,
                    cancellationToken: cancellationToken);
                malformedId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "B malformed source",
                    malformedUrl,
                    cancellationToken: cancellationToken);
                healthyId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "C healthy source",
                    healthyUrl,
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "C healthy channel",
                    healthyId,
                    "channel",
                    cancellationToken: cancellationToken);
            }

            Fixture.Factory.EpgFetcher.SetOutcome(
                blockedUrl,
                FakeEpgSourceFetcher.FailedWith(EpgRefreshFailure.BlockedTarget));
            Fixture.Factory.EpgFetcher.SetOutcome(
                malformedUrl,
                FakeEpgSourceFetcher.SucceededWith(
                    "<tv><programme start=\"20261226000000\" stop=\"20261226020000\" " +
                    "channel=\"channel\"><title>Truncated</title>"));
            Fixture.Factory.EpgFetcher.SetOutcome(
                healthyUrl,
                FakeEpgSourceFetcher.SucceededWith(
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                    "<!DOCTYPE tv SYSTEM \"xmltv.dtd\">\n" +
                    "<tv><programme start=\"20261226000000\" stop=\"20261226020000\" " +
                    "channel=\"channel\"><title>Healthy</title></programme></tv>"));

            var csrf = await GetCsrfTokenAsync();
            using var response = await PostReloadAsync(csrf);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.Equal("epg_reload_completed", root.GetProperty("code").GetString());
            Assert.Equal(3, root.GetProperty("sourcesConsidered").GetInt32());
            Assert.Equal(1, root.GetProperty("sourcesRefreshed").GetInt32());
            Assert.Equal(2, root.GetProperty("sourcesFailed").GetInt32());
            Assert.Equal(1, root.GetProperty("programmesStored").GetInt32());
            Assert.False(root.TryGetProperty("programmesIgnored", out _));

            var failedSources = root.GetProperty("failedSources");
            Assert.Equal(root.GetProperty("sourcesFailed").GetInt32(), failedSources.GetArrayLength());
            Assert.Equal(
                new[]
                {
                    (blockedId.ToString(), "A blocked source", "epg_refresh_blocked_target"),
                    (malformedId.ToString(), "B malformed source", "epg_refresh_invalid_xml")
                },
                failedSources.EnumerateArray()
                    .Select(entry => (
                        entry.GetProperty("id").GetString()!,
                        entry.GetProperty("name").GetString()!,
                        entry.GetProperty("code").GetString()!))
                    .ToArray());
            Assert.All(
                failedSources.EnumerateArray(),
                entry => Assert.Equal(
                    new[] { "id", "name", "code" },
                    entry.EnumerateObject().Select(property => property.Name).ToArray()));

            var responseJson = root.GetRawText();
            Assert.DoesNotContain(blockedUrl, responseJson);
            Assert.DoesNotContain(malformedUrl, responseJson);
            Assert.DoesNotContain(healthyUrl, responseJson);
            Assert.DoesNotContain(healthyId.ToString(), failedSources.GetRawText());
            Assert.DoesNotContain("xmltv.dtd", responseJson);
            Assert.DoesNotContain("Exception", responseJson);
        }

        [Fact]
        public async Task AReloadWhileAnotherReloadHoldsTheGateAnswers409WithoutASecondFetch()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await CreateAdminAndSignInAsync();

            using var secondClient = Fixture.CreateClient();
            await CreateUserAsync(UserRole.Admin, "reloadsecond");
            await SignInAsync(UserRole.Admin, "reloadsecond", "Password1", secondClient);
            Fixture.Clock.AdjustTime(Now);

            const string url = "https://epg-reload-gate.test/guide.xml";
            Guid sourceId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Reload gate",
                    url,
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Reload gate channel",
                    sourceId,
                    "channel",
                    cancellationToken: cancellationToken);
            }

            Fixture.Factory.EpgFetcher.SetOutcome(url, FakeEpgSourceFetcher.SucceededWith(
                "<tv><programme start=\"20261226000000\" stop=\"20261226010000\" channel=\"channel\">" +
                "<title>Gate</title></programme></tv>"));

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Fixture.Factory.EpgFetcher.SetBeforeAnswer(async (_, token) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            });

            var csrf = await GetCsrfTokenAsync();
            var secondCsrf = await GetCsrfTokenAsync(secondClient);

            var firstTask = PostReloadAsync(csrf);

            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

                Assert.Single(Fixture.Factory.EpgFetcher.Calls);

                using var secondResponse = await PostReloadAsync(secondCsrf, secondClient)
                    .WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

                Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
                using var conflictBody = await ReadJsonAsync(secondResponse);
                Assert.Equal("epg_reload_in_progress", CodeOf(conflictBody));
                Assert.Equal(
                    "Another guide refresh is already running. Try again in a moment.",
                    MessageOf(conflictBody));
                Assert.False(conflictBody.RootElement.TryGetProperty("failedSources", out _));
                Assert.Single(Fixture.Factory.EpgFetcher.Calls);
            }
            finally
            {
                release.TrySetResult();
                await firstTask;
                Fixture.Factory.EpgFetcher.SetBeforeAnswer(null);
            }

            using var firstResponse = await firstTask;
            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);

            using var retryResponse = await PostReloadAsync(csrf);
            Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);

            Assert.Equal(2, Fixture.Factory.EpgFetcher.Calls.Count);

            await using var connection = await Fixture.OpenConnectionAsync();
            var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                connection,
                sourceId,
                cancellationToken);
            Assert.Equal(Now, columns.LastEpgUpdatedAt);
        }

        [Fact]
        public async Task AReloadWhileAScheduledSweepHoldsTheGateAnswers409()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await CreateAdminAndSignInAsync();
            Fixture.Clock.AdjustTime(Now);

            const string url = "https://epg-reload-scheduled-gate.test/guide.xml";
            Guid sourceId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Reload scheduled gate",
                    url,
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Reload scheduled gate channel",
                    sourceId,
                    "channel",
                    cancellationToken: cancellationToken);
            }

            Fixture.Factory.EpgFetcher.SetOutcome(url, FakeEpgSourceFetcher.SucceededWith(
                "<tv><programme start=\"20261226000000\" stop=\"20261226010000\" channel=\"channel\">" +
                "<title>Scheduled</title></programme></tv>"));

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Fixture.Factory.EpgFetcher.SetBeforeAnswer(async (_, token) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            });

            var service = Fixture.Factory.Services.GetRequiredService<EpgRefreshService>();
            var scheduledTask = service.RefreshDueAsync(cancellationToken);

            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

                var csrf = await GetCsrfTokenAsync();
                using var busyResponse = await PostReloadAsync(csrf);

                Assert.Equal(HttpStatusCode.Conflict, busyResponse.StatusCode);
                using var busyBody = await ReadJsonAsync(busyResponse);
                Assert.Equal("epg_reload_in_progress", CodeOf(busyBody));
                Assert.Single(Fixture.Factory.EpgFetcher.Calls);
            }
            finally
            {
                release.TrySetResult();
                await scheduledTask;
                Fixture.Factory.EpgFetcher.SetBeforeAnswer(null);
            }

            using var retryResponse = await PostReloadAsync(await GetCsrfTokenAsync());
            Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);

            Assert.Equal(2, Fixture.Factory.EpgFetcher.Calls.Count);

            await using var connection = await Fixture.OpenConnectionAsync();
            var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                connection,
                sourceId,
                cancellationToken);
            Assert.Equal(Now, columns.LastEpgUpdatedAt);
        }

        private async Task<HttpResponseMessage> PostReloadAsync(
            string? csrfToken = null,
            HttpClient? client = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, ReloadPath);

            if (!string.IsNullOrEmpty(csrfToken))
            {
                request.Headers.Add("X-CSRF-Token", csrfToken);
            }

            return await (client ?? Client).SendAsync(
                request,
                TestContext.Current.CancellationToken);
        }

        private async Task ReplaceAsync(
            Guid sourceId,
            IReadOnlyList<EpgData> programmes,
            DateTimeOffset refreshedAt,
            CancellationToken cancellationToken)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            await unitOfWork.ExecuteInTransactionAsync(
                async token =>
                {
                    await repository.ReplaceForSourceAsync(
                        sourceId,
                        programmes,
                        refreshedAt,
                        token);

                    await unitOfWork.SaveChangesAsync(token);
                    return true;
                },
                cancellationToken);
        }

        private static EpgData Programme(
            Guid sourceId,
            string channelId,
            string title,
            DateTimeOffset end)
            => new()
            {
                Id = Guid.NewGuid(),
                SourceId = sourceId,
                ChannelId = channelId,
                Title = title,
                StartDate = end.AddHours(-1),
                EndDate = end,
                Description = null,
                Language = null
            };
    }
}
