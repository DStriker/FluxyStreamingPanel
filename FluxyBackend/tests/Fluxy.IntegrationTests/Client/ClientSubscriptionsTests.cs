using System.Net;
using System.Text;
using System.Text.Json;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Client
{
    /// <summary>
    /// The client subscriptions surface: the caller's own rows only, foreign and missing detail
    /// answering the same 404, the exact allowlists, query refusals, no-store and GET-only fences.
    /// </summary>
    public sealed class ClientSubscriptionsTests : IntegrationTestBase
    {
        private static readonly string[] ForbiddenKeys =
        [
            "userId",
            "username",
            "ownerId",
            "ownerBlocked",
            "creatorUsername",
            "resellerId",
            "tariffPlanId",
            "tariffPlanCost",
            "tariffPlanDurationValue",
            "tariffPlanDurationUnit",
            "isTrial",
            "isRestreamer",
            "isCountryLock",
            "isIspLock",
            "isStbLock",
            "preferredServerId",
            "preferredServerName",
            "bouquetIds",
            "derived",
            "playToken",
            "createdAt",
            "updatedAt",
            "credits"
        ];

        private static readonly string[] ForbiddenDetailKeys =
            ForbiddenKeys
                .Where(key => key is not ("isIspLock" or "preferredServerId" or "preferredServerName"))
                .Append("outputFormats")
                .ToArray();

        public ClientSubscriptionsTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AnonymousIsRefusedAndResellerAndAdminAreRefusedByTheRoleGate()
        {
            using (var anonymous = Fixture.CreateClient())
            {
                using var list = await anonymous.GetAsync(
                    "/client/subscriptions",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(list, HttpStatusCode.Unauthorized, "auth_required");

                using var detail = await anonymous.GetAsync(
                    $"/client/subscriptions/{Guid.NewGuid()}",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(detail, HttpStatusCode.Unauthorized, "auth_required");
            }

            using (var resellerClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Reseller, "seller");
                await SignInAsync(UserRole.Reseller, "seller", "Password1", resellerClient);

                using var list = await resellerClient.GetAsync(
                    "/client/subscriptions",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(list, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            using (var adminClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Admin, "operator");
                await SignInAsync(UserRole.Admin, "operator", "Password1", adminClient);

                using var list = await adminClient.GetAsync(
                    "/client/subscriptions",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(list, HttpStatusCode.Forbidden, "auth_role_changed");
            }
        }

        [Fact]
        public async Task OwnRowsAreListedAndOwnerCreatorQueryParametersCannotWidenThem()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-client");
            var other = await CreateUserAsync(UserRole.Client, "other-client");
            var issuer = await CreateUserAsync(UserRole.Reseller, "sentinel-issuer");
            await SignInAsync(UserRole.Client, "viewer-client", "Password1");

            var mine = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                expireAt: Future(10),
                maxConnections: 3,
                magMac: "AA:BB:CC:DD:EE:10");
            var trial = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                expireAt: Future(20),
                isTrial: true);
            var foreign = await ArrangeSubscriptionAsync(other, issuer, expireAt: Future(5));

            using (var response = await Client.GetAsync(
                "/client/subscriptions?ownerId=" + other +
                "&creatorId=" + issuer +
                "&resellerId=" + issuer,
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(response);
                var root = body.RootElement;

                AssertExactKeys(root, "items", "total", "page", "pageSize");
                Assert.Equal(2, root.GetProperty("total").GetInt32());

                var rows = root.GetProperty("items").EnumerateArray().ToList();
                Assert.Equal(2, rows.Count);

                var ids = rows.Select(row => Guid.Parse(row.GetProperty("id").GetString()!)).ToArray();
                Assert.Contains(mine, ids);
                Assert.Contains(trial, ids);
                Assert.DoesNotContain(foreign, ids);

                foreach (var row in rows)
                {
                    AssertExactKeys(
                        row,
                        "id",
                        "tariffPlanName",
                        "expireAt",
                        "status",
                        "maxConnections",
                        "activeConnectionCount",
                        "playlistId",
                        "magMac",
                        "enigma2Mac",
                        "hasPlan",
                        "supportsPlaylist",
                        "supportsMag",
                        "supportsEnigma2",
                        "outputFormats");
                }

                var mineRow = rows.Single(row =>
                    Guid.Parse(row.GetProperty("id").GetString()!) == mine);

                Assert.Equal("active", mineRow.GetProperty("status").GetString());
                Assert.Equal(3, mineRow.GetProperty("maxConnections").GetInt32());
                Assert.Equal("AA:BB:CC:DD:EE:10", mineRow.GetProperty("magMac").GetString());
                Assert.Equal(0, mineRow.GetProperty("activeConnectionCount").GetInt32());

                var raw = root.GetRawText();
                Assert.DoesNotContain("viewer-client", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("sentinel-issuer", raw, StringComparison.Ordinal);
                Assert.DoesNotContain(viewer.ToString(), raw, StringComparison.Ordinal);
                Assert.DoesNotContain(issuer.ToString(), raw, StringComparison.Ordinal);
                AssertNoForbiddenKeys(root);
            }
        }

        [Fact]
        public async Task SearchStatusSortAndPagingAreServerSideAndRefuseBrokenValues()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-query");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-query");
            await SignInAsync(UserRole.Client, "viewer-query", "Password1");

            var activeSoon = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                expireAt: Future(2),
                magMac: "AA:BB:CC:DD:EE:21");
            var activeLater = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                expireAt: Future(12));
            var trial = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                expireAt: Future(5),
                isTrial: true);
            var expired = await ArrangeSubscriptionAsync(viewer, issuer, expireAt: Past(2));

            // Search matches the playlist id or either MAC; a hyphenated MAC is transliterated.
            using (var search = await Client.GetAsync(
                "/client/subscriptions?search=AA-BB-CC-DD-EE-21",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, search.StatusCode);
                using var body = await ReadJsonAsync(search);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal(activeSoon.ToString(), row.GetProperty("id").GetString());
            }

            using (var active = await Client.GetAsync(
                "/client/subscriptions?status=active&sortBy=expireAt&sortOrder=asc",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, active.StatusCode);
                using var body = await ReadJsonAsync(active);
                var root = body.RootElement;
                Assert.Equal(2, root.GetProperty("total").GetInt32());
                Assert.Equal(
                    new[] { activeSoon, activeLater },
                    root.GetProperty("items").EnumerateArray()
                        .Select(row => Guid.Parse(row.GetProperty("id").GetString()!))
                        .ToArray());
            }

            using (var trialOnly = await Client.GetAsync(
                "/client/subscriptions?status=trial",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, trialOnly.StatusCode);
                using var body = await ReadJsonAsync(trialOnly);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal(trial.ToString(), row.GetProperty("id").GetString());
                Assert.Equal("trial", row.GetProperty("status").GetString());
            }

            using (var expiredOnly = await Client.GetAsync(
                "/client/subscriptions?status=expired",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, expiredOnly.StatusCode);
                using var body = await ReadJsonAsync(expiredOnly);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal(expired.ToString(), row.GetProperty("id").GetString());
                Assert.Equal("expired", row.GetProperty("status").GetString());
            }

            using (var paged = await Client.GetAsync(
                "/client/subscriptions?page=1&pageSize=2&sortBy=expireAt&sortOrder=asc",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, paged.StatusCode);
                using var body = await ReadJsonAsync(paged);
                var root = body.RootElement;
                Assert.Equal(4, root.GetProperty("total").GetInt32());
                Assert.Equal(2, root.GetProperty("items").GetArrayLength());
                Assert.Equal(1, root.GetProperty("page").GetInt32());
                Assert.Equal(2, root.GetProperty("pageSize").GetInt32());
                Assert.Equal(
                    expired.ToString(),
                    root.GetProperty("items")[0].GetProperty("id").GetString());
                Assert.Equal(
                    activeSoon.ToString(),
                    root.GetProperty("items")[1].GetProperty("id").GetString());
            }

            using (var bad = await Client.GetAsync(
                "/client/subscriptions?page=0&pageSize=1001&search=" + new string('x', 201) +
                "&status=live&sortBy=name&sortOrder=side",
                TestContext.Current.CancellationToken))
            {
                await AssertCodeAsync(bad, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(
                    bad,
                    "page",
                    "pageSize",
                    "search",
                    "status",
                    "sortBy",
                    "sortOrder");
            }
        }

        [Fact]
        public async Task ForeignAndMissingDetailAnswerTheSameNotFoundAndTheAllowlistIsExact()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-detail");
            var other = await CreateUserAsync(UserRole.Client, "other-detail");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-detail");
            await SignInAsync(UserRole.Client, "viewer-detail", "Password1");

            var own = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                expireAt: Future(10),
                maxConnections: 5,
                magMac: "AA:BB:CC:DD:EE:31",
                enigma2Mac: "11:22:33:44:55:31",
                ipWhitelist: ["10.0.0.0/24"],
                userAgentWhitelist: ["SentinelAgent/1.0"]);
            var foreign = await ArrangeSubscriptionAsync(other, issuer, expireAt: Future(10));
            var missing = Guid.NewGuid();

            using (var detail = await Client.GetAsync(
                $"/client/subscriptions/{own}",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                Assert.True(detail.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(detail);
                var root = body.RootElement;

                AssertExactKeys(
                    root,
                    "id",
                    "tariffPlanName",
                    "expireAt",
                    "status",
                    "playlistId",
                    "magMac",
                    "enigma2Mac",
                    "ipWhitelist",
                    "userAgentWhitelist",
                    "preferredServerId",
                    "preferredServerName",
                    "isIspLock",
                    "identifierEditing");

                Assert.Equal(own.ToString(), root.GetProperty("id").GetString());
                Assert.Equal("active", root.GetProperty("status").GetString());
                Assert.Null(root.GetProperty("preferredServerId").GetString());
                Assert.Null(root.GetProperty("preferredServerName").GetString());
                Assert.False(root.GetProperty("isIspLock").GetBoolean());
                Assert.Equal("AA:BB:CC:DD:EE:31", root.GetProperty("magMac").GetString());
                Assert.Equal("11:22:33:44:55:31", root.GetProperty("enigma2Mac").GetString());
                Assert.Equal(
                    new[] { "10.0.0.0/24" },
                    root.GetProperty("ipWhitelist").EnumerateArray()
                        .Select(item => item.GetString())
                        .ToArray());
                Assert.Equal(
                    new[] { "SentinelAgent/1.0" },
                    root.GetProperty("userAgentWhitelist").EnumerateArray()
                        .Select(item => item.GetString())
                        .ToArray());

                var raw = root.GetRawText();
                Assert.DoesNotContain("viewer-detail", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("issuer-detail", raw, StringComparison.Ordinal);
                AssertNoForbiddenKeys(root, ForbiddenDetailKeys);
            }

            string foreignBody;
            using (var foreignResponse = await Client.GetAsync(
                $"/client/subscriptions/{foreign}",
                TestContext.Current.CancellationToken))
            {
                await AssertCodeAsync(foreignResponse, HttpStatusCode.NotFound, "subscription_not_found");
                foreignBody = await foreignResponse.Content.ReadAsStringAsync(
                    TestContext.Current.CancellationToken);
            }

            string missingBody;
            using (var missingResponse = await Client.GetAsync(
                $"/client/subscriptions/{missing}",
                TestContext.Current.CancellationToken))
            {
                await AssertCodeAsync(missingResponse, HttpStatusCode.NotFound, "subscription_not_found");
                missingBody = await missingResponse.Content.ReadAsStringAsync(
                    TestContext.Current.CancellationToken);
            }

            Assert.Equal(missingBody, foreignBody);
        }

        [Fact]
        public async Task EveryFenceAnswersMethodNotAllowedWithoutCsrfAndMutatesNothing()
        {
            // The one declared write is PATCH on an owned row; every other collection/per-row/
            // subresource method remains a bodyless, CSRF-free 405 fence.
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-fence");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-fence");
            await SignInAsync(UserRole.Client, "viewer-fence", "Password1");
            var own = await ArrangeSubscriptionAsync(viewer, issuer, expireAt: Future(10));

            await using var connection = await Fixture.OpenConnectionAsync();
            var before = await CountSubscriptionsAsync(connection);
            var cancellationToken = TestContext.Current.CancellationToken;

            var all = new[] { "GET", "POST", "PUT", "PATCH", "DELETE" };
            var writes = new[] { "POST", "PUT", "PATCH", "DELETE" };

            var cases = new List<(string Method, string Path)>();

            foreach (var verb in writes)
            {
                cases.Add((verb, "/client/subscriptions"));
            }

            foreach (var verb in new[] { "POST", "PUT", "DELETE" })
            {
                cases.Add((verb, $"/client/subscriptions/{own}"));
            }

            foreach (var suffix in new[]
            {
                "bulk",
                $"{own}/prolong"
            })
            {
                foreach (var verb in all)
                {
                    cases.Add((verb, $"/client/subscriptions/{suffix}"));
                }
            }

            // POST playlist-id is the one minted value; every other method on that address is
            // still a fence.
            foreach (var verb in new[] { "GET", "PUT", "PATCH", "DELETE" })
            {
                cases.Add((verb, "/client/subscriptions/playlist-id"));
            }

            foreach (var (method, path) in cases)
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);

                if (method is "POST" or "PUT" or "PATCH")
                {
                    request.Content = new StringContent(
                        "{ this is not json",
                        Encoding.UTF8,
                        "application/json");
                }

                using var response = await Client.SendAsync(request, cancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
            }

            Assert.Equal(before, await CountSubscriptionsAsync(connection));
        }

        private async Task<Guid> ArrangeSubscriptionAsync(
            Guid ownerId,
            Guid issuerId,
            DateTimeOffset? expireAt = null,
            bool isTrial = false,
            int? maxConnections = null,
            string? magMac = null,
            string? enigma2Mac = null,
            IReadOnlyList<string>? ipWhitelist = null,
            IReadOnlyList<string>? userAgentWhitelist = null)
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
                enigma2Mac: enigma2Mac,
                ipWhitelist: ipWhitelist,
                userAgentWhitelist: userAgentWhitelist);
        }

        private static async Task<int> CountSubscriptionsAsync(Npgsql.NpgsqlConnection connection)
        {
            await using var command = new Npgsql.NpgsqlCommand(
                "select count(*) from subscriptions",
                connection);

            return Convert.ToInt32(
                await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
        }

        private static DateTimeOffset Future(int days) => DateTimeOffset.UtcNow.AddDays(days);

        private static DateTimeOffset Past(int days) => DateTimeOffset.UtcNow.AddDays(-days);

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

        private static void AssertNoForbiddenKeys(
            JsonElement element,
            string[]? forbidden = null)
        {
            var keys = forbidden ?? ForbiddenKeys;

            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        Assert.DoesNotContain(property.Name, keys, StringComparer.Ordinal);
                        AssertNoForbiddenKeys(property.Value, keys);
                    }

                    break;

                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                    {
                        AssertNoForbiddenKeys(item, keys);
                    }

                    break;
            }
        }
    }
}
