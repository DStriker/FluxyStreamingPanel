using System.Net;
using System.Xml;
using System.Xml.Linq;
using Fluxy.Application.Epg.Services;
using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Epg.Utils;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.Core.Settings.Utils;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Infrastructure.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StackExchange.Redis;

namespace Fluxy.IntegrationTests.Epg
{
    /// <summary>
    /// The anonymous public guide endpoint over the real HTTP pipeline and the private
    /// composition root: the XMLTV contract, the identical 404 matrix, the 405/404 fences, the
    /// Redis cache hit/invalidation rules and the redisless degradation.
    /// </summary>
    public sealed class EpgGuideEndpointTests : IntegrationTestBase
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

        private const string NotFoundJson =
            "{\"code\":\"epg_not_found\",\"message\":\"There is no programme guide for this playlist.\"}";

        public EpgGuideEndpointTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AnActivePlaylistServesAValidEmptyXmltvGuideWithTheExpectedHeaders()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await SeedSubscriptionAsync(scope.ServiceProvider, playlistId, cancellationToken);
            }

            using var response = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/xml; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            Assert.False(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Null(response.Headers.ETag);

            var (raw, document) = await ReadGuideAsync(response);
            Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n", raw);
            Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE tv SYSTEM \"xmltv.dtd\">\n", raw);
            Assert.Equal("tv", document.Root!.Name.LocalName);
            Assert.Equal("Fluxy Streaming panel", document.Root.Attribute("generator-info-name")!.Value);
            Assert.Empty(document.Root.Elements());

            await using var redis = await ConnectRedisAsync();
            var key = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);
            Assert.StartsWith("fluxy:epg:v2:guide:", key, StringComparison.Ordinal);
            var database = redis.GetDatabase();

            Assert.True(await database.KeyExistsAsync(key));
            Assert.Equal(raw, (await database.StringGetAsync(key)).ToString());
            var ttl = await database.KeyTimeToLiveAsync(key);
            Assert.NotNull(ttl);
            Assert.True(ttl.Value > TimeSpan.Zero);
        }

        [Fact]
        public async Task ChangingTheServiceNameChangesGeneratorInfoAndCacheKeyImmediately()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var refreshedAt = Now;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                await SeedSubscriptionAsync(services, playlistId, cancellationToken);

                var sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    services,
                    "Generator source",
                    "https://epg-generator.test/guide.xml",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "Generator channel",
                    sourceId,
                    "ch",
                    cancellationToken: cancellationToken);
                await ReplaceProgrammesAsync(
                    services,
                    sourceId,
                    [Programme(sourceId, "ch", "Generator programme", refreshedAt, refreshedAt.AddHours(1))],
                    refreshedAt,
                    cancellationToken);
            }

            using var before = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
            var (beforeBody, beforeDocument) = await ReadGuideAsync(before);
            Assert.Equal(
                "Fluxy Streaming panel",
                beforeDocument.Root!.Attribute("generator-info-name")!.Value);
            Assert.Contains("Generator programme", beforeBody, StringComparison.Ordinal);

            var oldKey = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);

            await CreateAdminAndSignInAsync();
            const string renamed = "Renamed & <Panel> Кириллица";

            using (var patched = await PatchJsonAsync(
                "/admin/settings",
                SettingsBody(renamed),
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(patched, HttpStatusCode.OK, "settings_updated");
            }

            using var after = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, after.StatusCode);
            var (afterBody, afterDocument) = await ReadGuideAsync(after);
            Assert.Equal(
                renamed,
                afterDocument.Root!.Attribute("generator-info-name")!.Value);
            Assert.Contains("Renamed &amp; &lt;Panel&gt;", afterBody, StringComparison.Ordinal);
            Assert.Contains("Кириллица", afterBody, StringComparison.Ordinal);
            Assert.Contains("Generator programme", afterBody, StringComparison.Ordinal);

            var newKey = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);
            Assert.NotEqual(oldKey, newKey);

            await using (var redis = await ConnectRedisAsync())
            {
                var database = redis.GetDatabase();
                Assert.True(await database.KeyExistsAsync(oldKey));
                Assert.Equal(beforeBody, (await database.StringGetAsync(oldKey)).ToString());
                Assert.True(await database.KeyExistsAsync(newKey));
                Assert.Equal(afterBody, (await database.StringGetAsync(newKey)).ToString());
            }

            // An unrelated settings write with the same service name keeps the EPG key and guide.
            using (var unrelated = await PatchJsonAsync(
                "/admin/settings",
                SettingsBody(renamed, enableTrials: false),
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(unrelated, HttpStatusCode.OK, "settings_updated");
            }

            using var afterUnrelated = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, afterUnrelated.StatusCode);
            var (afterUnrelatedBody, _) = await ReadGuideAsync(afterUnrelated);
            Assert.Equal(afterBody, afterUnrelatedBody);
            Assert.Equal(newKey, await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken));
        }

        [Fact]
        public async Task TheGuideCoversEveryConfiguredVideoStreamAndOnlyExactSelectedMappings()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var sourceA = Guid.Empty;
            var sourceB = Guid.Empty;
            var firstRefresh = new DateTimeOffset(2026, 12, 25, 4, 0, 0, TimeSpan.Zero);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                await SeedSubscriptionAsync(services, playlistId, cancellationToken);

                sourceA = await TestDataSeeder.CreateEpgSourceAsync(
                    services,
                    "Guide A",
                    "https://epg-content-a.test/guide.xml",
                    cancellationToken: cancellationToken);
                sourceB = await TestDataSeeder.CreateEpgSourceAsync(
                    services,
                    "Guide B",
                    "https://epg-content-b.test/guide.xml",
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Alpha", sourceA, "ch-one", VideoStreamStatus.Running,
                    "https://logo.test/a.png", cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Alpha Duplicate", sourceA, "ch-one", VideoStreamStatus.Stopped,
                    "https://logo.test/z.png", cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Beta", sourceA, "ch-two", VideoStreamStatus.Stopped,
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Delta", sourceB, "ch-one", VideoStreamStatus.Running,
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Gamma", sourceA, "no-programmes", VideoStreamStatus.Running,
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Blank key", sourceA, "   ", cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "No source", epgSourceId: null, epgChannelKey: "lonely",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamAsync(services, "Unconfigured", cancellationToken);
                await TestDataSeeder.CreateAudioStreamAsync(services, "Audio only", cancellationToken);

                await ReplaceProgrammesAsync(
                    services,
                    sourceA,
                    [
                        Programme(sourceA, "ch-one", "A ch-one", firstRefresh, firstRefresh.AddHours(1)),
                        Programme(sourceA, "ch-two", "A ch-two", firstRefresh, firstRefresh.AddHours(1)),
                        Programme(sourceA, "not-selected", "A hidden", firstRefresh, firstRefresh.AddHours(1))
                    ],
                    firstRefresh,
                    cancellationToken);

                await ReplaceProgrammesAsync(
                    services,
                    sourceB,
                    [
                        Programme(sourceB, "ch-one", "B ch-one", firstRefresh.AddHours(2), firstRefresh.AddHours(3)),
                        Programme(sourceB, "ch-two", "B hidden two", firstRefresh.AddHours(2), firstRefresh.AddHours(3))
                    ],
                    firstRefresh.AddHours(1),
                    cancellationToken);
            }

            using var response = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var (_, document) = await ReadGuideAsync(response);

            var idAChOne = EpgChannelId.For(sourceA, "ch-one");
            var idBChOne = EpgChannelId.For(sourceB, "ch-one");
            var idAChTwo = EpgChannelId.For(sourceA, "ch-two");
            var idANoProgrammes = EpgChannelId.For(sourceA, "no-programmes");

            var channels = document.Root!.Elements("channel").ToList();
            Assert.All(channels, channel =>
            {
                Assert.Matches("^epg-[0-9a-f]{32}$", channel.Attribute("id")!.Value);
            });
            Assert.Equal(
                new[] { idAChOne, idBChOne, idAChTwo, idANoProgrammes }
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToArray(),
                channels.Select(channel => channel.Attribute("id")!.Value).ToArray());
            Assert.NotEqual(idAChOne, idBChOne);

            var chOneA = channels.Single(channel => channel.Attribute("id")!.Value == idAChOne);
            Assert.Equal(
                new[] { "Alpha", "Alpha Duplicate" },
                chOneA.Elements("display-name").Select(element => element.Value).ToArray());
            Assert.Equal("https://logo.test/a.png", Assert.Single(chOneA.Elements("icon")).Attribute("src")!.Value);

            var chOneB = channels.Single(channel => channel.Attribute("id")!.Value == idBChOne);
            Assert.Equal("Delta", Assert.Single(chOneB.Elements("display-name")).Value);
            Assert.Empty(chOneB.Elements("icon"));

            var chTwo = channels.Single(channel => channel.Attribute("id")!.Value == idAChTwo);
            Assert.Equal("Beta", Assert.Single(chTwo.Elements("display-name")).Value);
            Assert.Empty(chTwo.Elements("icon"));

            var noProgrammes = channels.Single(channel => channel.Attribute("id")!.Value == idANoProgrammes);
            Assert.Equal("Gamma", Assert.Single(noProgrammes.Elements("display-name")).Value);

            var programmes = document.Root!.Elements("programme").ToList();
            var expectedProgrammes = new[]
                {
                    (Title: "A ch-one", ChannelId: idAChOne, Start: firstRefresh),
                    (Title: "B ch-one", ChannelId: idBChOne, Start: firstRefresh.AddHours(2)),
                    (Title: "A ch-two", ChannelId: idAChTwo, Start: firstRefresh)
                }
                .OrderBy(item => item.ChannelId, StringComparer.Ordinal)
                .ThenBy(item => item.Start.UtcDateTime)
                .ToList();

            Assert.Equal(
                expectedProgrammes.Select(item => item.Title).ToArray(),
                programmes.Select(programme => programme.Element("title")!.Value).ToArray());
            Assert.DoesNotContain("A hidden", programmes.Select(p => p.Element("title")!.Value));
            Assert.DoesNotContain("B hidden two", programmes.Select(p => p.Element("title")!.Value));
            Assert.Equal(
                expectedProgrammes.Select(item => item.ChannelId).ToArray(),
                programmes.Select(p => p.Attribute("channel")!.Value).ToArray());
        }

        [Fact]
        public async Task MalformedUnknownExpiredAndBlockedPlaylistsShareOneIdenticalNotFoundBody()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var unknownPlaylist = NewPlaylistId();
            var expiredPlaylist = NewPlaylistId();
            var blockedOwnerPlaylist = NewPlaylistId();
            var blockedGroupPlaylist = NewPlaylistId();
            var past = DateTimeOffset.UtcNow.AddDays(-1);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;

                await SeedSubscriptionAsync(services, expiredPlaylist, cancellationToken, expireAt: past);

                var blockedOwner = await TestDataSeeder.CreateUserAsync(
                    services, "blockedowner-epg", "Password1", UserRole.Client,
                    status: UserStatus.Blocked, cancellationToken: cancellationToken);
                await TestDataSeeder.CreateSubscriptionAsync(
                    services, blockedOwner, blockedOwner, cancellationToken,
                    playlistId: blockedOwnerPlaylist);

                var blockedGroup = await TestDataSeeder.CreateGroupAsync(
                    services, "Blocked EPG group", UserRole.Client, UserStatus.Blocked, cancellationToken);
                var groupMember = await TestDataSeeder.CreateUserAsync(
                    services, "blockedmember-epg", "Password1", UserRole.Client,
                    groupId: blockedGroup, cancellationToken: cancellationToken);
                await TestDataSeeder.CreateSubscriptionAsync(
                    services, groupMember, groupMember, cancellationToken,
                    playlistId: blockedGroupPlaylist);
            }

            var identifiers = new[]
            {
                "abc",
                new string('a', 33),
                "0123456789ABCDEF0123456789ABCDEF",
                new string('g', 32),
                unknownPlaylist,
                expiredPlaylist,
                blockedOwnerPlaylist,
                blockedGroupPlaylist
            };

            var bodies = new List<string>();

            foreach (var playlist in identifiers)
            {
                using var response = await Client.GetAsync($"/epg/{playlist}", cancellationToken);

                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());

                var raw = await response.Content.ReadAsStringAsync(cancellationToken);
                Assert.Equal(NotFoundJson, raw);
                bodies.Add(raw);
            }

            Assert.All(bodies, body => Assert.Equal(NotFoundJson, body));
        }

        [Fact]
        public async Task TrialPlanFlavoursAreAllowedAndExpiryUsesTheInjectedClockBoundary()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var activePlaylist = NewPlaylistId();
            var storedTrialPlaylist = NewPlaylistId();
            var planTrialPlaylist = NewPlaylistId();
            var planNotTrialPlaylist = NewPlaylistId();
            var boundaryPlaylist = NewPlaylistId();

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;

                await SeedSubscriptionAsync(services, activePlaylist, cancellationToken);
                await SeedSubscriptionAsync(services, storedTrialPlaylist, cancellationToken, isTrial: true);

                var trialPlan = await TestDataSeeder.CreateTariffPlanAsync(
                    services, "EPG trial plan", isTrial: true, cancellationToken: cancellationToken);
                var plainPlan = await TestDataSeeder.CreateTariffPlanAsync(
                    services, "EPG plain plan", isTrial: false, cancellationToken: cancellationToken);

                await SeedSubscriptionAsync(
                    services, planTrialPlaylist, cancellationToken,
                    isTrial: false, tariffPlanId: trialPlan);
                await SeedSubscriptionAsync(
                    services, planNotTrialPlaylist, cancellationToken,
                    isTrial: true, tariffPlanId: plainPlan);
                await SeedSubscriptionAsync(
                    services, boundaryPlaylist, cancellationToken, expireAt: Now);
            }

            Fixture.Clock.AdjustTime(Now);

            foreach (var playlist in new[]
            {
                activePlaylist,
                storedTrialPlaylist,
                planTrialPlaylist,
                planNotTrialPlaylist
            })
            {
                using var response = await Client.GetAsync($"/epg/{playlist}", cancellationToken);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            using (var before = await Client.GetAsync(
                       $"/epg/{boundaryPlaylist}",
                       cancellationToken))
            {
                Assert.Equal(HttpStatusCode.NotFound, before.StatusCode);
            }

            Fixture.Clock.AdjustTime(Now.AddSeconds(-1));

            using (var allowed = await Client.GetAsync(
                       $"/epg/{boundaryPlaylist}",
                       cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            }
        }

        [Fact]
        public async Task OtherVerbsAnswerMethodNotAllowedAndUnknownRoutesAnswerNotFound()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();

            foreach (var method in new[]
            {
                HttpMethod.Post,
                HttpMethod.Put,
                HttpMethod.Patch,
                HttpMethod.Delete
            })
            {
                using var request = new HttpRequestMessage(method, $"/epg/{playlistId}");
                using var response = await Client.SendAsync(request, cancellationToken);

                Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
                Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());

                using var body = await ReadJsonAsync(response);
                Assert.Equal("method_not_allowed", CodeOf(body));
                Assert.Equal("The method is not allowed for this resource.", MessageOf(body));
            }

            foreach (var path in new[]
            {
                $"/epg/{playlistId}/extra",
                "/epg",
                "/epg/"
            })
            {
                using var response = await Client.GetAsync(path, cancellationToken);

                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());

                using var body = await ReadJsonAsync(response);
                Assert.Equal("not_found", CodeOf(body));
                Assert.Equal("The requested resource was not found.", MessageOf(body));
            }
        }

        [Fact]
        public async Task StreamMetadataWithXmlInvalidCharactersStillServesValidXmltv()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            Guid sourceId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                await SeedSubscriptionAsync(services, playlistId, cancellationToken);
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    services, "Control source", "https://epg-control.test/guide.xml",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "Bad\u0001Name",
                    sourceId,
                    "bad\u0002key",
                    VideoStreamStatus.Running,
                    "https://logo.test/a\u0003.png",
                    cancellationToken);
            }

            using var response = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/xml; charset=utf-8", response.Content.Headers.ContentType?.ToString());

            var (raw, document) = await ReadGuideAsync(response);
            var channel = Assert.Single(document.Root!.Elements("channel"));

            var expectedId = EpgChannelId.For(sourceId, "bad\u0002key");
            Assert.Equal(expectedId, channel.Attribute("id")!.Value);
            Assert.Matches("^epg-[0-9a-f]{32}$", channel.Attribute("id")!.Value);
            Assert.DoesNotContain("badkey", raw, StringComparison.Ordinal);
            Assert.Equal("BadName", Assert.Single(channel.Elements("display-name")).Value);
            Assert.Equal("https://logo.test/a.png", Assert.Single(channel.Elements("icon")).Attribute("src")!.Value);
            Assert.DoesNotContain('\u0001', raw);
            Assert.DoesNotContain('\u0002', raw);
            Assert.DoesNotContain('\u0003', raw);
        }

        [Fact]
        public async Task CachedGuideIsServedUntilItsKeyIsDeletedAfterADatabaseChange()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var sourceId = Guid.Empty;
            var refreshedAt = Now;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                await SeedSubscriptionAsync(services, playlistId, cancellationToken);
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    services, "Cache source", "https://epg-cache.test/guide.xml",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Cache channel", sourceId, "ch", cancellationToken: cancellationToken);
                await ReplaceProgrammesAsync(
                    services,
                    sourceId,
                    [Programme(sourceId, "ch", "Original title", refreshedAt, refreshedAt.AddHours(1))],
                    refreshedAt,
                    cancellationToken);
            }

            using var first = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            var firstBody = await first.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains("Original title", firstBody);

            var key = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);

            var rowId = Guid.Empty;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
                var rows = await repository.ListProgrammesAsync(
                    [new EpgGuideMapping { SourceId = sourceId, ChannelId = "ch" }],
                    cancellationToken);
                rowId = Assert.Single(rows).Id;
            }

            await ExecuteSqlAsync(
                "update epg_data set title = @title where id = @id",
                cancellationToken,
                ("@title", "Changed in database"),
                ("@id", rowId));

            using var cached = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, cached.StatusCode);
            var cachedBody = await cached.Content.ReadAsStringAsync(cancellationToken);
            Assert.Equal(firstBody, cachedBody);
            Assert.Contains("Original title", cachedBody);

            await using (var redis = await ConnectRedisAsync())
            {
                await redis.GetDatabase().KeyDeleteAsync(key);
            }

            using var rebuilt = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, rebuilt.StatusCode);
            var rebuiltBody = await rebuilt.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains("Changed in database", rebuiltBody);
            Assert.DoesNotContain("Original title", rebuiltBody);

            await using (var redis = await ConnectRedisAsync())
            {
                var database = redis.GetDatabase();
                Assert.Equal(rebuiltBody, (await database.StringGetAsync(key)).ToString());
                Assert.NotNull(await database.KeyTimeToLiveAsync(key));
            }
        }

        [Fact]
        public async Task ASuccessfulRefreshChangesTheFingerprintKeyAndTheServedGuideImmediately()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            Fixture.Clock.AdjustTime(new DateTimeOffset(2026, 12, 25, 4, 0, 0, TimeSpan.Zero));

            var playlistId = NewPlaylistId();
            var sourceId = Guid.Empty;
            const string url = "https://epg-endpoint-refresh.test/guide.xml";
            var oldRefresh = new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.Zero);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                await SeedSubscriptionAsync(services, playlistId, cancellationToken);
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    services, "Endpoint refresh source", url, cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Refresh channel", sourceId, "ch", cancellationToken: cancellationToken);
                await ReplaceProgrammesAsync(
                    services,
                    sourceId,
                    [Programme(sourceId, "ch", "Old before refresh", oldRefresh, oldRefresh.AddHours(1))],
                    oldRefresh,
                    cancellationToken);
            }

            using var before = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
            Assert.Contains("Old before refresh", await before.Content.ReadAsStringAsync(cancellationToken));

            var oldKey = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);

            var refreshedXml =
                "<tv><programme start=\"20261226000000\" stop=\"20261226010000\" channel=\"ch\">" +
                "<title>Refreshed title</title></programme></tv>";
            Fixture.Factory.EpgFetcher.SetOutcome(
                url,
                FakeEpgSourceFetcher.SucceededWith(refreshedXml));

            var service = Fixture.Factory.Services.GetRequiredService<EpgRefreshService>();
            var summary = await service.RefreshDueAsync(cancellationToken);
            Assert.Equal(1, summary.SourcesRefreshed);

            using var after = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, after.StatusCode);
            var afterBody = await after.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains("Refreshed title", afterBody);
            Assert.DoesNotContain("Old before refresh", afterBody);

            var newKey = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);
            Assert.NotEqual(oldKey, newKey);

            await using var redis = await ConnectRedisAsync();
            var database = redis.GetDatabase();
            Assert.True(await database.KeyExistsAsync(newKey));
            Assert.Equal(afterBody, (await database.StringGetAsync(newKey)).ToString());
        }

        [Fact]
        public async Task StreamMappingNameAndLogoChangesInvalidateTheCacheImmediately()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var sourceId = Guid.Empty;
            var streamId = Guid.Empty;
            var refreshedAt = Now;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                await SeedSubscriptionAsync(services, playlistId, cancellationToken);
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    services, "Edit source", "https://epg-edit.test/guide.xml",
                    cancellationToken: cancellationToken);
                streamId = await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Original name", sourceId, "ch-old",
                    logoUrl: "https://logo.test/a.png", cancellationToken: cancellationToken);
                await ReplaceProgrammesAsync(
                    services,
                    sourceId,
                    [Programme(sourceId, "ch-old", "Old channel programme", refreshedAt, refreshedAt.AddHours(1))],
                    refreshedAt,
                    cancellationToken);
            }

            using var first = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            var firstKey = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);
            var (_, firstDocument) = await ReadGuideAsync(first);
            Assert.Equal(
                EpgChannelId.For(sourceId, "ch-old"),
                Assert.Single(firstDocument.Root!.Elements("channel")).Attribute("id")!.Value);

            await ExecuteSqlAsync(
                "update video_streams set epg_channel_key = @channel_key where id = @id",
                cancellationToken,
                ("@channel_key", "ch-new"),
                ("@id", streamId));

            using var afterKey = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            var keyAfterKeyChange = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);
            Assert.NotEqual(firstKey, keyAfterKeyChange);
            var (_, keyDocument) = await ReadGuideAsync(afterKey);
            var keyChannel = Assert.Single(keyDocument.Root!.Elements("channel"));
            Assert.Equal(EpgChannelId.For(sourceId, "ch-new"), keyChannel.Attribute("id")!.Value);
            Assert.Empty(keyDocument.Root!.Elements("programme"));

            await ExecuteSqlAsync(
                "update video_streams set name = @name where id = @id",
                cancellationToken,
                ("@name", "Renamed stream"),
                ("@id", streamId));

            using var afterName = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            var keyAfterNameChange = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);
            Assert.NotEqual(keyAfterKeyChange, keyAfterNameChange);
            var (_, nameDocument) = await ReadGuideAsync(afterName);
            Assert.Equal(
                "Renamed stream",
                Assert.Single(Assert.Single(nameDocument.Root!.Elements("channel")).Elements("display-name")).Value);

            await ExecuteSqlAsync(
                "update video_streams set logo_url = @logo where id = @id",
                cancellationToken,
                ("@logo", "https://logo.test/b.png"),
                ("@id", streamId));

            using var afterLogo = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            var keyAfterLogoChange = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);
            Assert.NotEqual(keyAfterNameChange, keyAfterLogoChange);
            var (_, logoDocument) = await ReadGuideAsync(afterLogo);
            Assert.Equal(
                "https://logo.test/b.png",
                Assert.Single(Assert.Single(logoDocument.Root!.Elements("channel")).Elements("icon"))
                    .Attribute("src")!.Value);

            await using var redis = await ConnectRedisAsync();
            var database = redis.GetDatabase();
            Assert.True(await database.KeyExistsAsync(firstKey));
            Assert.True(await database.KeyExistsAsync(keyAfterKeyChange));
            Assert.True(await database.KeyExistsAsync(keyAfterNameChange));
            Assert.True(await database.KeyExistsAsync(keyAfterLogoChange));
        }

        [Fact]
        public async Task ApruneOnlyChangeIsVisibleOnlyAfterTheCacheKeyIsEvicted()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            Fixture.Clock.AdjustTime(new DateTimeOffset(2026, 12, 25, 4, 0, 0, TimeSpan.Zero));

            var playlistId = NewPlaylistId();
            var sourceId = Guid.Empty;
            var refreshAt = new DateTimeOffset(2026, 12, 25, 3, 30, 0, TimeSpan.Zero);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                await SeedSubscriptionAsync(services, playlistId, cancellationToken);
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    services,
                    "Prune cache source",
                    "https://epg-prune-cache.test/guide.xml",
                    daysKeep: 1,
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Prune channel", sourceId, "ch", cancellationToken: cancellationToken);
                await ReplaceProgrammesAsync(
                    services,
                    sourceId,
                    [
                        Programme(sourceId, "ch", "Stale programme",
                            new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero),
                            new DateTimeOffset(2026, 12, 20, 1, 0, 0, TimeSpan.Zero)),
                        Programme(sourceId, "ch", "Live programme",
                            new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero),
                            new DateTimeOffset(2026, 12, 26, 1, 0, 0, TimeSpan.Zero))
                    ],
                    refreshAt,
                    cancellationToken);
            }

            using var first = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            var firstBody = await first.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains("Stale programme", firstBody);

            var key = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);

            var service = Fixture.Factory.Services.GetRequiredService<EpgRefreshService>();
            var summary = await service.RefreshDueAsync(cancellationToken);

            Assert.Equal(0, summary.SourcesDue);
            Assert.Equal(1, summary.RowsPruned);
            Assert.Empty(Fixture.Factory.EpgFetcher.Calls);

            using var stillCached = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, stillCached.StatusCode);
            var stillCachedBody = await stillCached.Content.ReadAsStringAsync(cancellationToken);
            Assert.Equal(firstBody, stillCachedBody);
            Assert.Contains("Stale programme", stillCachedBody);

            await using (var redis = await ConnectRedisAsync())
            {
                await redis.GetDatabase().KeyDeleteAsync(key);
            }

            using var rebuilt = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, rebuilt.StatusCode);
            var rebuiltBody = await rebuilt.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains("Live programme", rebuiltBody);
            Assert.DoesNotContain("Stale programme", rebuiltBody);
        }

        [Fact]
        public async Task ARefusedPlaylistIsNeverServedTheCachedGuide()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var refreshedAt = Now;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                await SeedSubscriptionAsync(services, playlistId, cancellationToken);
                var sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    services, "Refusal cache source", "https://epg-refusal-cache.test/guide.xml",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Refusal channel", sourceId, "ch", cancellationToken: cancellationToken);
                await ReplaceProgrammesAsync(
                    services,
                    sourceId,
                    [Programme(sourceId, "ch", "Cached programme", refreshedAt, refreshedAt.AddHours(1))],
                    refreshedAt,
                    cancellationToken);
            }

            using var first = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            var key = await CurrentGuideKeyAsync(Fixture.Factory.Services, cancellationToken);

            await ExecuteSqlAsync(
                "update subscriptions set expire_at = @expire_at where playlist_id = @playlist_id",
                cancellationToken,
                ("@expire_at", DateTimeOffset.UtcNow.AddDays(-1)),
                ("@playlist_id", playlistId));

            using var refused = await Client.GetAsync($"/epg/{playlistId}", cancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.Equal(NotFoundJson, await refused.Content.ReadAsStringAsync(cancellationToken));

            await using var redis = await ConnectRedisAsync();
            var database = redis.GetDatabase();
            Assert.True(await database.KeyExistsAsync(key));
            Assert.Contains("Cached programme", (await database.StringGetAsync(key)).ToString());
        }

        [Fact]
        public async Task AFactoryWithoutRedisStillServesTheGuide()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var refreshedAt = Now;

            using var factory = new FluxyApiFactory(
                Fixture.PostgresConnectionString,
                redisConnectionString: string.Empty,
                Fixture.Email,
                Fixture.Recaptcha,
                Fixture.GeoIp,
                Fixture.Clock);

            using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true
            });

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                await SeedSubscriptionAsync(services, playlistId, cancellationToken);
                var sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    services, "Redisless source", "https://epg-redisless.test/guide.xml",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services, "Redisless channel", sourceId, "ch", cancellationToken: cancellationToken);
                await ReplaceProgrammesAsync(
                    services,
                    sourceId,
                    [Programme(sourceId, "ch", "Redisless programme", refreshedAt, refreshedAt.AddHours(1))],
                    refreshedAt,
                    cancellationToken);
            }

            using var response = await client.GetAsync($"/epg/{playlistId}", cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/xml; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            Assert.Contains("Redisless programme", await response.Content.ReadAsStringAsync(cancellationToken));
        }

        private static string NewPlaylistId() => Guid.NewGuid().ToString("N");

        private async Task<Guid> SeedSubscriptionAsync(
            IServiceProvider services,
            string playlistId,
            CancellationToken cancellationToken,
            DateTimeOffset? expireAt = null,
            bool isTrial = false,
            Guid? tariffPlanId = null)
        {
            var ownerId = await TestDataSeeder.CreateUserAsync(
                services,
                "owner-" + playlistId[..12],
                "Password1",
                UserRole.Client,
                cancellationToken: cancellationToken);

            return await TestDataSeeder.CreateSubscriptionAsync(
                services,
                ownerId,
                ownerId,
                cancellationToken,
                expireAt: expireAt,
                isTrial: isTrial,
                tariffPlanId: tariffPlanId,
                playlistId: playlistId);
        }

        private static async Task ReplaceProgrammesAsync(
            IServiceProvider services,
            Guid sourceId,
            IReadOnlyList<EpgData> programmes,
            DateTimeOffset refreshedAt,
            CancellationToken cancellationToken)
        {
            var repository = services.GetRequiredService<IEpgDataRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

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
            DateTimeOffset start,
            DateTimeOffset end)
            => new()
            {
                Id = Guid.NewGuid(),
                SourceId = sourceId,
                ChannelId = channelId,
                Title = title,
                Language = null,
                StartDate = start,
                EndDate = end,
                Description = null
            };

        private static async Task<(string Raw, XDocument Document)> ReadGuideAsync(
            HttpResponseMessage response)
        {
            var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null
            };

            using var reader = XmlReader.Create(new StringReader(raw), settings);

            return (raw, XDocument.Load(reader, LoadOptions.PreserveWhitespace));
        }

        private static async Task<string> CurrentGuideKeyAsync(
            IServiceProvider rootServices,
            CancellationToken cancellationToken)
        {
            await using var scope = rootServices.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
            var rows = await repository.ListGuideChannelsAsync(cancellationToken);
            var serviceName = rootServices
                .GetRequiredService<ISettingsSnapshotProvider>()
                .ApplicationSnapshot
                .ServiceName;

            return EpgGuideService.CacheKeyPrefix +
                EpgGuideFingerprint.Compute(rows, serviceName);
        }

        private static object SettingsBody(string serviceName, bool enableTrials = true)
            => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["serviceName"] = serviceName,
                ["defaultTimeZone"] = "Europe/Berlin",
                ["enigma2BouquetName"] = ApplicationSettingsDefaults.Enigma2BouquetName,
                ["recaptchaSiteKey"] = string.Empty,
                ["enableTrials"] = enableTrials,
                ["publicApiFloodLimit"] = 20,
                ["publicApiFloodWhitelist"] = Array.Empty<string>(),
                ["requireUserAgent"] = false,
                ["retentionUserLogs"] = 30,
                ["retentionCreditLogs"] = 30,
                ["retentionConnectionLogs"] = 30,
                ["retentionApiRequestFailures"] = 30,
                ["retentionStreamProblems"] = 30,
                ["retentionMagEvents"] = 30,
                ["backupEnabled"] = false,
                ["backupPeriod"] = "daily",
                ["backupRotationCount"] = 10,
                ["fallbackStreamDownUrl"] = string.Empty,
                ["fallbackUserBannedUrl"] = string.Empty,
                ["fallbackUserExpiredUrl"] = string.Empty,
                ["fallbackMaxConnectionsUrl"] = string.Empty
            };

        private async Task ExecuteSqlAsync(
            string sql,
            CancellationToken cancellationToken,
            params (string Name, object? Value)[] parameters)
        {
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(sql, connection);

            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        private async Task<IConnectionMultiplexer> ConnectRedisAsync()
        {
            var options = ConfigurationOptions.Parse(Fixture.RedisConnectionString);
            options.AllowAdmin = true;
            options.AbortOnConnectFail = false;

            return await ConnectionMultiplexer.ConnectAsync(options);
        }
    }
}
