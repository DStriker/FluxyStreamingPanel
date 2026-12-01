using System.Net;
using System.Text.Json;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Reseller
{
    /// <summary>
    /// The reseller dashboard endpoint: its role gate, its wire shape, the two counters it draws
    /// from the live connection tail, the computed-state filter behind the expiry list, the
    /// activity preview and the balance it echoes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The subject is the token's account and nothing else.</b> Every test signs in as a
    /// reseller through <c>/auth/reseller-login</c> and reads <c>GET /reseller/dashboard</c>; no
    /// test passes an identifier, because the endpoint has no identifier to pass.
    /// </para>
    /// <para>
    /// Rows are planted through the Core repositories, like every other suite here, and the
    /// connection log through the documented SQL fixture - the same split the admin dashboard
    /// tests use. The screens the endpoint feeds say nothing about what a subscription owes, so
    /// the tests plant only the columns the assertions read.
    /// </para>
    /// </remarks>
    public sealed class ResellerDashboardTests : IntegrationTestBase
    {
        public ResellerDashboardTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AResellerReadsTheWholeScreenWithNoStoreAndBothListsAsArrays()
        {
            await CreateAndSignInResellerAsync(credits: 25);

            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.True(root.TryGetProperty("generatedAt", out var generatedAt));
            Assert.NotEqual(default, generatedAt.GetDateTimeOffset());

            Assert.Equal(25, root.GetProperty("credits").GetInt32());
            Assert.Equal(0, root.GetProperty("activeConnections").GetInt32());
            Assert.Equal(0, root.GetProperty("usersWithActiveConnections").GetInt32());
            Assert.Equal(0, root.GetProperty("activeSubscriptions").GetInt32());

            // Both lists are arrays, never null: the client draws each one unconditionally. The
            // subscriptions list is empty because this reseller issues none; the activity list
            // carries the sign-in that opened the session, because the audit log records every
            // attempt - including a successful one.
            var subscriptions = root.GetProperty("subscriptions");
            Assert.Equal(JsonValueKind.Array, subscriptions.ValueKind);
            Assert.Equal(0, subscriptions.GetArrayLength());

            var activity = root.GetProperty("activity");
            Assert.Equal(JsonValueKind.Array, activity.ValueKind);
            Assert.Single(activity.EnumerateArray());
            Assert.Equal("login", activity[0].GetProperty("recordType").GetString());
        }

        [Fact]
        public async Task ASignedInClientIsRefusedByTheRoleGate()
        {
            await CreateUserAsync(UserRole.Client, "visitor");
            await SignInAsync(UserRole.Client, "visitor", "Password1");

            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);

            // The class-level Reseller policy refuses a client session before an action runs, and
            // the answer names the role change rather than a permission the caller never lacked.
            await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
        }

        [Fact]
        public async Task AnAdminIsRefusedByTheResellerRole()
        {
            await CreateUserAsync(UserRole.Admin, "operator");
            await SignInAsync(UserRole.Admin, "operator", "Password1");

            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);

            await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
        }

        [Fact]
        public async Task AnAnonymousCallerIsSentToSignIn()
        {
            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);

            await AssertCodeAsync(response, HttpStatusCode.Unauthorized, "auth_required");
        }

        [Fact]
        public async Task OneResellerNeverSeesAnothersSubscriptionsOrFigures()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer");

            // Beta is signed in on its own client, so both sessions exist at the same time and the
            // two dashboards answer from the same database.
            using var betaClient = Fixture.CreateClient();
            var beta = await CreateResellerAsync("reseller-beta", credits: 99);
            await SignInAsync(UserRole.Reseller, "reseller-beta", "Password1", betaClient);

            var betaFirst = await ArrangeSubscriptionAsync(viewer, beta);
            var betaSecond = await ArrangeSubscriptionAsync(viewer, beta);

            var alpha = await CreateAndSignInResellerAsync("reseller-alpha", credits: 12);
            var alphaFirst = await ArrangeSubscriptionAsync(viewer, alpha);
            var alphaSecond = await ArrangeSubscriptionAsync(viewer, alpha);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await PlantLiveAsync(connection, betaFirst, StartedAt(1));
                await PlantLiveAsync(connection, betaSecond, StartedAt(2));
                await PlantLiveAsync(connection, betaSecond, StartedAt(3));
                await PlantLiveAsync(connection, alphaFirst, StartedAt(4));
            }

            using (var betaResponse = await betaClient.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, betaResponse.StatusCode);

                using var betaBody = await ReadJsonAsync(betaResponse);
                var betaRoot = betaBody.RootElement;

                Assert.Equal(99, betaRoot.GetProperty("credits").GetInt32());
                Assert.Equal(3, betaRoot.GetProperty("activeConnections").GetInt32());
                Assert.Equal(2, betaRoot.GetProperty("activeSubscriptions").GetInt32());

                var betaIds = betaRoot.GetProperty("subscriptions").EnumerateArray()
                    .Select(row => row.GetProperty("id").GetString())
                    .ToArray();

                Assert.Equal(2, betaIds.Length);
                Assert.DoesNotContain(alphaFirst.ToString(), betaIds);
                Assert.DoesNotContain(alphaSecond.ToString(), betaIds);
            }

            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            // Beta holds three live connections over two subscriptions and 99 credits; none of
            // those numbers may reach alpha's answer.
            Assert.Equal(12, root.GetProperty("credits").GetInt32());
            Assert.Equal(1, root.GetProperty("activeConnections").GetInt32());
            Assert.Equal(1, root.GetProperty("usersWithActiveConnections").GetInt32());
            Assert.Equal(2, root.GetProperty("activeSubscriptions").GetInt32());

            var alphaIds = root.GetProperty("subscriptions").EnumerateArray()
                .Select(row => row.GetProperty("id").GetString())
                .ToArray();

            Assert.Equal(
                new[] { alphaFirst.ToString(), alphaSecond.ToString() }.OrderBy(id => id),
                alphaIds.OrderBy(id => id));
            Assert.DoesNotContain(betaFirst.ToString(), alphaIds);
            Assert.DoesNotContain(betaSecond.ToString(), alphaIds);

            Assert.All(
                root.GetProperty("subscriptions").EnumerateArray(),
                row => Assert.Equal("viewer", row.GetProperty("ownerUsername").GetString()));
        }

        [Fact]
        public async Task LiveConnectionsCountBySubscriptionAndByOwnerAndSkipFinishedOnes()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer");
            var reseller = await CreateAndSignInResellerAsync();

            var own = await ArrangeSubscriptionAsync(viewer, reseller, maxConnections: 5);
            var otherReseller = await CreateResellerAsync("someone-else");
            var foreign = await ArrangeSubscriptionAsync(viewer, otherReseller);

            await using var connection = await Fixture.OpenConnectionAsync();

            // Two live connections under one subscription: two connections, one account.
            await PlantLiveAsync(connection, own, StartedAt(1));
            await PlantLiveAsync(connection, own, StartedAt(2));

            // A finished connection must not count.
            await PlantLiveAsync(connection, own, StartedAt(3), EndedAt(3));

            // A live connection under another reseller's subscription must not count either.
            await PlantLiveAsync(connection, foreign, StartedAt(4));

            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.Equal(2, root.GetProperty("activeConnections").GetInt32());
            Assert.Equal(1, root.GetProperty("usersWithActiveConnections").GetInt32());

            var row = root.GetProperty("subscriptions").EnumerateArray()
                .Single(entry => entry.GetProperty("id").GetString() == own.ToString());

            Assert.Equal(2, row.GetProperty("activeConnectionCount").GetInt32());
            Assert.Equal(5, row.GetProperty("maxConnections").GetInt32());
        }

        [Fact]
        public async Task ASubscriptionWithNoConnectionsCountsNowhereLiveButStaysInTheExpiryList()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer");
            var reseller = await CreateAndSignInResellerAsync();

            var quiet = await ArrangeSubscriptionAsync(viewer, reseller, expireAt: Future(10));

            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.Equal(0, root.GetProperty("activeConnections").GetInt32());
            Assert.Equal(0, root.GetProperty("usersWithActiveConnections").GetInt32());

            Assert.Equal(1, root.GetProperty("activeSubscriptions").GetInt32());

            var row = root.GetProperty("subscriptions").EnumerateArray().Single();
            Assert.Equal(quiet, Guid.Parse(row.GetProperty("id").GetString()!));
            Assert.Equal(0, row.GetProperty("activeConnectionCount").GetInt32());
            Assert.Equal("active", row.GetProperty("status").GetString());
        }

        [Fact]
        public async Task ActiveSubscriptionsExcludeExpiredTrialAndBlockedAndKeepTheNeverExpiringOne()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer");
            var blocked = await CreateUserAsync(
                UserRole.Client,
                "blocked-owner",
                status: UserStatus.Blocked);
            var reseller = await CreateAndSignInResellerAsync();

            await ArrangeSubscriptionAsync(viewer, reseller, expireAt: Past(1));
            await ArrangeSubscriptionAsync(viewer, reseller, expireAt: Future(10), isTrial: true);
            await ArrangeSubscriptionAsync(blocked, reseller, expireAt: Future(10));

            var forever = await ArrangeSubscriptionAsync(viewer, reseller);

            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var root = body.RootElement;

            Assert.Equal(1, root.GetProperty("activeSubscriptions").GetInt32());

            var row = root.GetProperty("subscriptions").EnumerateArray().Single();
            Assert.Equal(forever, Guid.Parse(row.GetProperty("id").GetString()!));
            Assert.Equal(JsonValueKind.Null, row.GetProperty("expireAt").ValueKind);
        }

        [Fact]
        public async Task TheExpiryListRunsSoonestFirstAndPutsNeverExpiringLast()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer");
            var reseller = await CreateAndSignInResellerAsync();

            var soonAt = Future(10);
            var middleAt = Future(20);
            var farAt = Future(30);

            var far = await ArrangeSubscriptionAsync(viewer, reseller, expireAt: farAt);
            var forever = await ArrangeSubscriptionAsync(viewer, reseller);
            var soon = await ArrangeSubscriptionAsync(viewer, reseller, expireAt: soonAt);
            var middle = await ArrangeSubscriptionAsync(viewer, reseller, expireAt: middleAt);

            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var rows = body.RootElement.GetProperty("subscriptions").EnumerateArray().ToList();

            Assert.Equal(
                new[] { soon, middle, far, forever },
                rows.Select(row => Guid.Parse(row.GetProperty("id").GetString()!)).ToArray());

            // Every named expiry is an ISO 8601 instant that lands on the instant planted - to the
            // microsecond the column stores, hence the tolerance - and the one row without an
            // expiry answers null.
            Assert.Equal(
                soonAt.UtcDateTime,
                rows[0].GetProperty("expireAt").GetDateTimeOffset().UtcDateTime,
                TimeSpan.FromMilliseconds(1));
            Assert.Equal(
                middleAt.UtcDateTime,
                rows[1].GetProperty("expireAt").GetDateTimeOffset().UtcDateTime,
                TimeSpan.FromMilliseconds(1));
            Assert.Equal(
                farAt.UtcDateTime,
                rows[2].GetProperty("expireAt").GetDateTimeOffset().UtcDateTime,
                TimeSpan.FromMilliseconds(1));
            Assert.Equal(JsonValueKind.Null, rows[3].GetProperty("expireAt").ValueKind);
        }

        [Fact]
        public async Task TheActivityListIsTheSubjectsOwnNewestEightWithEveryFieldPresent()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer");
            var reseller = await CreateAndSignInResellerAsync();

            await using var connection = await Fixture.OpenConnectionAsync();

            // Ten entries about the reseller, one per hour, and one about somebody else that is
            // newer than all of them - so a list that did not filter by subject would lead with it.
            for (var hour = 0; hour < 10; hour++)
            {
                await TestDataSeeder.PlantUserLogAsync(
                    connection,
                    reseller,
                    UserLogRecordType.Login,
                    isSuccess: hour % 2 == 0,
                    description: $"Sign-in attempt number {hour}.",
                    createdAt: StartedAt(hour),
                    cancellationToken: TestContext.Current.CancellationToken);
            }

            var intruder = await TestDataSeeder.PlantUserLogAsync(
                connection,
                viewer,
                UserLogRecordType.Login,
                isSuccess: true,
                description: "Somebody else signed in.",
                createdAt: StartedAt(11),
                cancellationToken: TestContext.Current.CancellationToken);

            using var response = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await ReadJsonAsync(response);
            var activity = body.RootElement.GetProperty("activity").EnumerateArray().ToList();

            // Eight is the limit the Core helper states, whatever the log holds.
            Assert.Equal(8, activity.Count);

            Assert.DoesNotContain(
                activity,
                entry => entry.GetProperty("id").GetString() == intruder.ToString());

            Assert.All(
                activity,
                entry =>
                {
                    Assert.True(Guid.TryParse(entry.GetProperty("id").GetString(), out _));
                    Assert.Equal("login", entry.GetProperty("recordType").GetString());
                    Assert.True(entry.GetProperty("isSuccess").ValueKind
                        is JsonValueKind.True or JsonValueKind.False);
                    Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("description").GetString()));
                    Assert.NotEqual(default, entry.GetProperty("createdAt").GetDateTimeOffset());
                });

            // The sign-in that opened this session is the newest entry; the planted ones follow
            // newest first and the limit cuts the oldest two away.
            var stamps = activity
                .Select(entry => entry.GetProperty("createdAt").GetDateTimeOffset())
                .ToArray();

            Assert.True(
                stamps.Zip(stamps.Skip(1)).All(pair => pair.First >= pair.Second),
                string.Join(" | ", stamps.Select(stamp => stamp.ToString("O"))));

            Assert.DoesNotContain(
                activity,
                entry => entry.GetProperty("description").GetString() == "Sign-in attempt number 0.");
            Assert.DoesNotContain(
                activity,
                entry => entry.GetProperty("description").GetString() == "Sign-in attempt number 1.");
        }

        [Fact]
        public async Task CreditsMatchTheProfileOfTheSameAccount()
        {
            await CreateAndSignInResellerAsync(credits: 42);

            using var profile = await Client.GetAsync(
                "/auth/profile",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, profile.StatusCode);

            using var profileBody = await ReadJsonAsync(profile);

            using var dashboard = await Client.GetAsync(
                "/reseller/dashboard",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);

            using var dashboardBody = await ReadJsonAsync(dashboard);

            Assert.Equal(
                profileBody.RootElement.GetProperty("credits").GetInt32(),
                dashboardBody.RootElement.GetProperty("credits").GetInt32());
        }

        private async Task<Guid> CreateAndSignInResellerAsync(
            string username = "reseller",
            int credits = 0)
        {
            var id = await CreateResellerAsync(username, credits);
            await SignInAsync(UserRole.Reseller, username, "Password1");

            return id;
        }

        private async Task<Guid> CreateResellerAsync(string username, int credits = 0)
            => await CreateUserAsync(UserRole.Reseller, username, credits: credits);

        private async Task<Guid> ArrangeSubscriptionAsync(
            Guid ownerId,
            Guid resellerId,
            DateTimeOffset? expireAt = null,
            bool isTrial = false,
            int? maxConnections = null)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateSubscriptionAsync(
                scope.ServiceProvider,
                ownerId,
                resellerId,
                TestContext.Current.CancellationToken,
                expireAt: expireAt,
                isTrial: isTrial,
                maxConnections: maxConnections);
        }

        private Task<Guid> PlantLiveAsync(
            Npgsql.NpgsqlConnection connection,
            Guid subscriptionId,
            DateTimeOffset startedAt,
            DateTimeOffset? endedAt = null)
            => TestDataSeeder.PlantConnectionLogAsync(
                connection,
                subscriptionId,
                ConnectionStreamKind.VideoStream,
                Guid.NewGuid(),
                startedAt,
                endedAt,
                cancellationToken: TestContext.Current.CancellationToken);

        private static DateTimeOffset StartedAt(int hour)
            => new(2026, 5, 1, hour, 0, 0, TimeSpan.Zero);

        private static DateTimeOffset EndedAt(int hour) => StartedAt(hour).AddMinutes(30);

        private static DateTimeOffset Future(int days) => DateTimeOffset.UtcNow.AddDays(days);

        private static DateTimeOffset Past(int days) => DateTimeOffset.UtcNow.AddDays(-days);
    }
}
