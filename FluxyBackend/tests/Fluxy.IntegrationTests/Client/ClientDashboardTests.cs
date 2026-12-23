using System.Net;
using System.Text.Json;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Client
{
    /// <summary>
    /// The client dashboard: usable versus total counters, nearest expiry, own live connections
    /// across both media, the two capped preview lists, the two-client IDOR fence, the role
    /// gates and the no-store marker.
    /// </summary>
    public sealed class ClientDashboardTests : IntegrationTestBase
    {
        public ClientDashboardTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task UsableCountsActiveAndTrialWhileTotalCountsAllOwnRows()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer");
            await SignInAsync(UserRole.Client, "viewer", "Password1");

            var soon = Future(5);
            var expired = await ArrangeSubscriptionAsync(viewer, issuer, expireAt: Past(2));
            var soonId = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                expireAt: soon,
                maxConnections: 4,
                magMac: "AA:BB:CC:DD:EE:01",
                enigma2Mac: "11:22:33:44:55:01");
            var trialId = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                expireAt: Future(10),
                isTrial: true);
            _ = await ArrangeSubscriptionAsync(viewer, issuer, expireAt: Future(20));
            var foreverId = await ArrangeSubscriptionAsync(viewer, issuer);

            using var response = await Client.GetAsync(
                "/client/dashboard",
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            AssertExactKeys(
                root,
                "generatedAt",
                "usableSubscriptions",
                "activeConnections",
                "totalSubscriptions",
                "nearestExpiryAt",
                "subscriptions",
                "recentConnections");

            Assert.Equal(4, root.GetProperty("usableSubscriptions").GetInt32());
            Assert.Equal(5, root.GetProperty("totalSubscriptions").GetInt32());
            Assert.Equal(0, root.GetProperty("activeConnections").GetInt32());
            Assert.Equal(
                soon.UtcDateTime,
                root.GetProperty("nearestExpiryAt").GetDateTimeOffset().UtcDateTime,
                TimeSpan.FromMilliseconds(1));

            var rows = root.GetProperty("subscriptions").EnumerateArray().ToList();
            Assert.Equal(4, rows.Count);

            // Soonest expiry first, never-expiring last, trial included beside active.
            Assert.Equal(soonId, Guid.Parse(rows[0].GetProperty("id").GetString()!));
            Assert.Equal(trialId, Guid.Parse(rows[1].GetProperty("id").GetString()!));
            Assert.Equal(foreverId, Guid.Parse(rows[3].GetProperty("id").GetString()!));
            Assert.Equal(JsonValueKind.Null, rows[3].GetProperty("expireAt").ValueKind);

            Assert.Equal("active", rows[0].GetProperty("status").GetString());
            Assert.Equal("trial", rows[1].GetProperty("status").GetString());
            Assert.Equal(4, rows[0].GetProperty("maxConnections").GetInt32());

            // Only the services actually present on the row are named.
            Assert.Equal(
                new[] { "playlist", "mag", "enigma2" },
                rows[0].GetProperty("services").EnumerateArray()
                    .Select(item => item.GetString())
                    .ToArray());
            Assert.Equal(
                new[] { "playlist" },
                rows[1].GetProperty("services").EnumerateArray()
                    .Select(item => item.GetString())
                    .ToArray());

            Assert.DoesNotContain(
                rows,
                row => row.GetProperty("id").GetString() == expired.ToString());

            foreach (var row in rows)
            {
                AssertExactKeys(
                    row,
                    "id",
                    "tariffPlanName",
                    "expireAt",
                    "status",
                    "activeConnectionCount",
                    "maxConnections",
                    "services");
            }
        }

        [Fact]
        public async Task OwnLiveConnectionsCountAcrossBothMediaAndRecentPreviewTakesNewestFive()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer");
            await SignInAsync(UserRole.Client, "viewer", "Password1");

            var own = await ArrangeSubscriptionAsync(viewer, issuer, expireAt: Future(30));
            var other = await CreateUserAsync(UserRole.Client, "other");
            var foreign = await ArrangeSubscriptionAsync(other, issuer, expireAt: Future(30));

            Guid videoStream;
            Guid audioStream;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                videoStream = await TestDataSeeder.CreateVideoStreamAsync(
                    scope.ServiceProvider,
                    "Video One",
                    TestContext.Current.CancellationToken);
                audioStream = await TestDataSeeder.CreateAudioStreamAsync(
                    scope.ServiceProvider,
                    "Audio One",
                    TestContext.Current.CancellationToken);
            }

            await using var connection = await Fixture.OpenConnectionAsync();
            var cancellationToken = TestContext.Current.CancellationToken;

            // Own: 5 live across both media and 2 finished ones. Other client: 1 live that must
            // never appear in this account's figures or preview.
            await PlantAsync(connection, own, ConnectionStreamKind.VideoStream, videoStream, Hour(1), null);
            await PlantAsync(connection, own, ConnectionStreamKind.AudioStream, audioStream, Hour(2), null);
            await PlantAsync(connection, own, ConnectionStreamKind.VideoStream, videoStream, Hour(3), Hour(3).AddMinutes(30));
            await PlantAsync(connection, own, ConnectionStreamKind.AudioStream, audioStream, Hour(4), null);
            await PlantAsync(connection, own, ConnectionStreamKind.AudioStream, audioStream, Hour(5), Hour(5).AddMinutes(30));
            await PlantAsync(connection, own, ConnectionStreamKind.VideoStream, videoStream, Hour(6), null);
            await PlantAsync(connection, own, ConnectionStreamKind.AudioStream, audioStream, Hour(7), null);
            await PlantAsync(connection, foreign, ConnectionStreamKind.VideoStream, videoStream, Hour(8), null);

            using var response = await Client.GetAsync("/client/dashboard", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.Equal(5, root.GetProperty("activeConnections").GetInt32());

            var recent = root.GetProperty("recentConnections").EnumerateArray().ToList();
            Assert.Equal(5, recent.Count);

            // Newest start first: hours 7, 6, 5, 4, 3 - the other client's hour 8 is never here.
            Assert.Equal(
                new[] { 7, 6, 5, 4, 3 }.Select(hour => Hour(hour).UtcDateTime).ToArray(),
                recent
                    .Select(row => row.GetProperty("startedAt").GetDateTimeOffset().UtcDateTime)
                    .ToArray());

            Assert.Equal(
                new[] { "audio", "video", "audio", "audio", "video" },
                recent.Select(row => row.GetProperty("streamKind").GetString()).ToArray());
            Assert.Equal("Audio One", recent[0].GetProperty("streamTitle").GetString());
            Assert.Equal("Video One", recent[1].GetProperty("streamTitle").GetString());
            Assert.NotEqual(
                JsonValueKind.Null,
                recent[2].GetProperty("endedAt").ValueKind);

            foreach (var row in recent)
            {
                AssertExactKeys(
                    row,
                    "id",
                    "subscriptionId",
                    "streamKind",
                    "streamTitle",
                    "startedAt",
                    "endedAt");
                Assert.Equal(own.ToString(), row.GetProperty("subscriptionId").GetString());
            }
        }

        [Fact]
        public async Task TheExpiryPreviewIsCappedAtEightAndPutsNeverExpiringLast()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer");
            await SignInAsync(UserRole.Client, "viewer", "Password1");

            var expiring = new List<(Guid Id, DateTimeOffset At)>();

            for (var day = 7; day >= 1; day--)
            {
                var at = Future(day);
                var id = await ArrangeSubscriptionAsync(viewer, issuer, expireAt: at);
                expiring.Add((id, at));
            }

            _ = await ArrangeSubscriptionAsync(viewer, issuer);
            _ = await ArrangeSubscriptionAsync(viewer, issuer);

            using var response = await Client.GetAsync(
                "/client/dashboard",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.Equal(9, root.GetProperty("usableSubscriptions").GetInt32());
            Assert.Equal(9, root.GetProperty("totalSubscriptions").GetInt32());
            Assert.Equal(
                expiring.Min(entry => entry.At).UtcDateTime,
                root.GetProperty("nearestExpiryAt").GetDateTimeOffset().UtcDateTime,
                TimeSpan.FromMilliseconds(1));

            var rows = root.GetProperty("subscriptions").EnumerateArray().ToList();
            Assert.Equal(8, rows.Count);

            // The seven expiring rows are first, soonest first; the eighth is a never-expiring row.
            Assert.Equal(
                expiring.OrderBy(entry => entry.At).Select(entry => entry.Id),
                rows.Take(7).Select(row => Guid.Parse(row.GetProperty("id").GetString()!)).ToArray());

            Assert.Equal(JsonValueKind.Null, rows[7].GetProperty("expireAt").ValueKind);
        }

        [Fact]
        public async Task TwoClientsNeverSeeEachOthersSubscriptionsConnectionsOrFigures()
        {
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer");
            var alpha = await CreateUserAsync(UserRole.Client, "alpha-client");
            var beta = await CreateUserAsync(UserRole.Client, "beta-client");

            using var betaClient = Fixture.CreateClient();
            await SignInAsync(UserRole.Client, "alpha-client", "Password1");
            await SignInAsync(UserRole.Client, "beta-client", "Password1", betaClient);

            var alphaSub = await ArrangeSubscriptionAsync(alpha, issuer, expireAt: Future(10));
            var betaSub = await ArrangeSubscriptionAsync(beta, issuer, expireAt: Future(10));

            await using var connection = await Fixture.OpenConnectionAsync();
            var cancellationToken = TestContext.Current.CancellationToken;

            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                alphaSub,
                ConnectionStreamKind.VideoStream,
                Guid.NewGuid(),
                Hour(1),
                cancellationToken: cancellationToken);
            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                betaSub,
                ConnectionStreamKind.AudioStream,
                Guid.NewGuid(),
                Hour(2),
                cancellationToken: cancellationToken);

            using (var alphaResponse = await Client.GetAsync("/client/dashboard", cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, alphaResponse.StatusCode);

                using var body = await ReadJsonAsync(alphaResponse);
                var root = body.RootElement;

                Assert.Equal(1, root.GetProperty("totalSubscriptions").GetInt32());
                Assert.Equal(1, root.GetProperty("usableSubscriptions").GetInt32());
                Assert.Equal(1, root.GetProperty("activeConnections").GetInt32());

                var raw = root.GetRawText();
                Assert.DoesNotContain(betaSub.ToString(), raw, StringComparison.Ordinal);
                Assert.DoesNotContain("beta", raw, StringComparison.Ordinal);
            }

            using var betaResponse = await betaClient.GetAsync("/client/dashboard", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, betaResponse.StatusCode);

            using var betaBody = await ReadJsonAsync(betaResponse);
            var betaRoot = betaBody.RootElement;

            Assert.Equal(1, betaRoot.GetProperty("totalSubscriptions").GetInt32());
            Assert.Equal(1, betaRoot.GetProperty("usableSubscriptions").GetInt32());
            Assert.Equal(1, betaRoot.GetProperty("activeConnections").GetInt32());

            var betaRaw = betaRoot.GetRawText();
            Assert.DoesNotContain(alphaSub.ToString(), betaRaw, StringComparison.Ordinal);
            Assert.DoesNotContain("alpha", betaRaw, StringComparison.Ordinal);
        }

        [Fact]
        public async Task TheRoleGateAdmitsOnlyAClientAndTheReadIsNoStore()
        {
            using (var anonymous = Fixture.CreateClient())
            {
                using var response = await anonymous.GetAsync(
                    "/client/dashboard",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Unauthorized, "auth_required");
            }

            using (var resellerClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Reseller, "seller");
                await SignInAsync(UserRole.Reseller, "seller", "Password1", resellerClient);

                using var response = await resellerClient.GetAsync(
                    "/client/dashboard",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            using (var adminClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Admin, "operator");
                await SignInAsync(UserRole.Admin, "operator", "Password1", adminClient);

                using var response = await adminClient.GetAsync(
                    "/client/dashboard",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            await CreateAndSignInClientAsync("viewer");

            using var ok = await Client.GetAsync(
                "/client/dashboard",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.True(ok.Headers.CacheControl?.NoStore);

            using var body = await ReadJsonAsync(ok);
            var root = body.RootElement;

            AssertExactKeys(
                root,
                "generatedAt",
                "usableSubscriptions",
                "activeConnections",
                "totalSubscriptions",
                "nearestExpiryAt",
                "subscriptions",
                "recentConnections");
            Assert.Equal(JsonValueKind.Array, root.GetProperty("subscriptions").ValueKind);
            Assert.Equal(JsonValueKind.Array, root.GetProperty("recentConnections").ValueKind);
            Assert.Equal(0, root.GetProperty("subscriptions").GetArrayLength());
            Assert.Equal(0, root.GetProperty("recentConnections").GetArrayLength());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("nearestExpiryAt").ValueKind);
        }

        private async Task<Guid> CreateAndSignInClientAsync(string username)
        {
            var id = await CreateUserAsync(UserRole.Client, username);
            await SignInAsync(UserRole.Client, username, "Password1");

            return id;
        }

        private async Task<Guid> ArrangeSubscriptionAsync(
            Guid ownerId,
            Guid issuerId,
            DateTimeOffset? expireAt = null,
            bool isTrial = false,
            int? maxConnections = null,
            string? magMac = null,
            string? enigma2Mac = null)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateSubscriptionAsync(
                scope.ServiceProvider,
                ownerId,
                issuerId,
                TestContext.Current.CancellationToken,
                magMac: magMac,
                expireAt: expireAt,
                isTrial: isTrial,
                maxConnections: maxConnections,
                enigma2Mac: enigma2Mac);
        }

        private static Task PlantAsync(
            Npgsql.NpgsqlConnection connection,
            Guid subscriptionId,
            ConnectionStreamKind kind,
            Guid streamId,
            DateTimeOffset startedAt,
            DateTimeOffset? endedAt)
            => TestDataSeeder.PlantConnectionLogAsync(
                connection,
                subscriptionId,
                kind,
                streamId,
                startedAt,
                endedAt,
                cancellationToken: TestContext.Current.CancellationToken);

        private static DateTimeOffset Hour(int hour)
            => new(2026, 5, 1, hour, 0, 0, TimeSpan.Zero);

        private static DateTimeOffset Future(int days) => DateTimeOffset.UtcNow.AddDays(days);

        private static DateTimeOffset Past(int days) => DateTimeOffset.UtcNow.AddDays(-days);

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
    }
}
