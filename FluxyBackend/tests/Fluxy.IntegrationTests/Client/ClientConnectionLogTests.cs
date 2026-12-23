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
    /// The client connection log: the caller's own subscriptions only, the foreign-subscription
    /// empty page, the filters, live versus all, the safe allowlist, no-store and GET-only fences.
    /// </summary>
    public sealed class ClientConnectionLogTests : IntegrationTestBase
    {
        private static readonly string[] ForbiddenKeys =
        [
            "ownerId",
            "username",
            "broadcastPid",
            "streamId",
            "serverId",
            "resellerId",
            "subscriptionOwner",
            "subscriptionUsername"
        ];

        private static readonly DateTimeOffset Ten = new(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);

        public ClientConnectionLogTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task OwnRowsAreScopedByOwnerNotResellerAndOwnerQueryParametersAreIgnored()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsync(UserRole.Client, "viewer-logs", "Password1");

            using (var response = await Client.GetAsync(
                "/client/connection-logs?kind=video",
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

                // Default sort is startedAt descending: the finished 11:00 row first, then live 10:00.
                Assert.Equal(
                    Ten.AddHours(1).UtcDateTime,
                    rows[0].GetProperty("startedAt").GetDateTimeOffset().UtcDateTime,
                    TimeSpan.FromMilliseconds(1));
                Assert.Equal(
                    Ten.UtcDateTime,
                    rows[1].GetProperty("startedAt").GetDateTimeOffset().UtcDateTime,
                    TimeSpan.FromMilliseconds(1));

                foreach (var row in rows)
                {
                    AssertExactKeys(
                        row,
                        "id",
                        "subscriptionId",
                        "streamKind",
                        "streamTitle",
                        "serverName",
                        "ip",
                        "userAgent",
                        "countryCode",
                        "isp",
                        "startedAt",
                        "endedAt");
                    Assert.Equal(scenario.ViewerSubscriptionId.ToString(), row.GetProperty("subscriptionId").GetString());
                }

                Assert.Equal("News Video", rows[0].GetProperty("streamTitle").GetString());
                Assert.Equal("Edge One", rows[0].GetProperty("serverName").GetString());
                Assert.Equal("video", rows[0].GetProperty("streamKind").GetString());

                var raw = root.GetRawText();
                Assert.DoesNotContain(scenario.OtherSubscriptionId.ToString(), raw, StringComparison.Ordinal);
                Assert.DoesNotContain(scenario.OtherClientId.ToString(), raw, StringComparison.Ordinal);
                Assert.DoesNotContain("other-client", raw, StringComparison.Ordinal);
                Assert.DoesNotContain(scenario.IssuerId.ToString(), raw, StringComparison.Ordinal);
                AssertNoForbiddenKeys(root);
            }

            // Every admin/reseller-only filter is not a parameter and cannot widen or redirect.
            using (var ignored = await Client.GetAsync(
                "/client/connection-logs?kind=video" +
                "&ownerId=" + scenario.OtherClientId +
                "&userId=" + scenario.OtherClientId +
                "&resellerId=" + scenario.IssuerId +
                "&streamId=" + Guid.NewGuid() +
                "&serverId=" + Guid.NewGuid(),
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, ignored.StatusCode);
                using var body = await ReadJsonAsync(ignored);
                Assert.Equal(2, body.RootElement.GetProperty("total").GetInt32());
            }
        }

        [Fact]
        public async Task LiveAndAllStatesFiltersAndBoundsWorkAndAFileIsNeverOdd()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsync(UserRole.Client, "viewer-logs", "Password1");

            using (var audio = await Client.GetAsync(
                "/client/connection-logs?kind=audio&state=live",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, audio.StatusCode);
                using var body = await ReadJsonAsync(audio);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("audio", row.GetProperty("streamKind").GetString());
                Assert.Equal("Music Audio", row.GetProperty("streamTitle").GetString());
                Assert.Equal(JsonValueKind.Null, row.GetProperty("endedAt").ValueKind);
            }

            using (var videoLive = await Client.GetAsync(
                "/client/connection-logs?kind=video&state=live",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, videoLive.StatusCode);
                using var body = await ReadJsonAsync(videoLive);
                Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal(JsonValueKind.Null, row.GetProperty("endedAt").ValueKind);
                Assert.Equal("Curl/8.5", row.GetProperty("userAgent").GetString());
            }

            using (var ipFilter = await Client.GetAsync(
                "/client/connection-logs?kind=video&ip=203.0.113.11",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, ipFilter.StatusCode);
                using var body = await ReadJsonAsync(ipFilter);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.NotEqual(JsonValueKind.Null, row.GetProperty("endedAt").ValueKind);
            }

            using (var countryFilter = await Client.GetAsync(
                "/client/connection-logs?kind=video&country=fr",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, countryFilter.StatusCode);
                using var body = await ReadJsonAsync(countryFilter);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal("FR", row.GetProperty("countryCode").GetString());
            }

            using (var ispFilter = await Client.GetAsync(
                "/client/connection-logs?kind=video&isp=Provider%20A",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, ispFilter.StatusCode);
                using var body = await ReadJsonAsync(ispFilter);
                Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());
            }

            using (var agentFilter = await Client.GetAsync(
                "/client/connection-logs?kind=audio&userAgent=Curl/8.5",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, agentFilter.StatusCode);
                using var body = await ReadJsonAsync(agentFilter);
                Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());
            }

            using (var range = await Client.GetAsync(
                "/client/connection-logs?kind=video&startedFrom=2026-05-01T10:30:00Z" +
                "&startedTo=2026-05-01T11:30:00Z",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, range.StatusCode);
                using var body = await ReadJsonAsync(range);
                var row = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal(
                    Ten.AddHours(1).UtcDateTime,
                    row.GetProperty("startedAt").GetDateTimeOffset().UtcDateTime,
                    TimeSpan.FromMilliseconds(1));
            }

            using (var endedOrder = await Client.GetAsync(
                "/client/connection-logs?kind=video&sortBy=endedAt&sortOrder=desc",
                TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, endedOrder.StatusCode);
                using var body = await ReadJsonAsync(endedOrder);
                var rows = body.RootElement.GetProperty("items").EnumerateArray().ToList();
                Assert.Equal(2, rows.Count);
                Assert.NotEqual(JsonValueKind.Null, rows[0].GetProperty("endedAt").ValueKind);
                Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("endedAt").ValueKind);
            }

            using var bad = await Client.GetAsync(
                "/client/connection-logs?page=0&pageSize=1001&search=" + new string('x', 201) +
                "&kind=podcast&state=sometime&subscriptionId=nope&country=ZZZ&startedFrom=yesterday" +
                "&sortBy=name&sortOrder=side",
                TestContext.Current.CancellationToken);
            await AssertCodeAsync(bad, HttpStatusCode.BadRequest, "validation_failed");
            await AssertErrorKeysAsync(
                bad,
                "page",
                "pageSize",
                "search",
                "kind",
                "state",
                "subscriptionId",
                "country",
                "startedFrom",
                "sortBy",
                "sortOrder");
        }

        [Fact]
        public async Task AForeignOrMissingSubscriptionIdIsAnEmptyPageNotANotFound()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsync(UserRole.Client, "viewer-logs", "Password1");

            foreach (var id in new[] { scenario.OtherSubscriptionId, Guid.NewGuid() })
            {
                using var response = await Client.GetAsync(
                    $"/client/connection-logs?kind=video&subscriptionId={id}",
                    TestContext.Current.CancellationToken);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                using var body = await ReadJsonAsync(response);
                var root = body.RootElement;
                Assert.Equal(0, root.GetProperty("total").GetInt32());
                Assert.Empty(root.GetProperty("items").EnumerateArray());
                Assert.Equal(1, root.GetProperty("page").GetInt32());
            }

            using var own = await Client.GetAsync(
                $"/client/connection-logs?kind=video&subscriptionId={scenario.ViewerSubscriptionId}",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);

            using var ownBody = await ReadJsonAsync(own);
            Assert.Equal(2, ownBody.RootElement.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task TheRoleGateRefusesNonClientsAndAnonymousCallers()
        {
            using (var anonymous = Fixture.CreateClient())
            {
                using var response = await anonymous.GetAsync(
                    "/client/connection-logs",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Unauthorized, "auth_required");
            }

            using (var resellerClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Reseller, "seller-logs");
                await SignInAsync(UserRole.Reseller, "seller-logs", "Password1", resellerClient);

                using var response = await resellerClient.GetAsync(
                    "/client/connection-logs",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            using (var adminClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Admin, "operator-logs");
                await SignInAsync(UserRole.Admin, "operator-logs", "Password1", adminClient);

                using var response = await adminClient.GetAsync(
                    "/client/connection-logs",
                    TestContext.Current.CancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }
        }

        [Fact]
        public async Task EveryFenceAnswersMethodNotAllowedWithoutCsrfAndRemovesNothing()
        {
            var scenario = await SeedScenarioAsync();
            await SignInAsync(UserRole.Client, "viewer-logs", "Password1");

            await using var connection = await Fixture.OpenConnectionAsync();
            var before = await TestDataSeeder.CountConnectionLogsAsync(
                connection,
                TestContext.Current.CancellationToken);

            var cancellationToken = TestContext.Current.CancellationToken;
            var all = new[] { "GET", "POST", "PUT", "PATCH", "DELETE" };
            var writes = new[] { "POST", "PUT", "PATCH", "DELETE" };

            foreach (var verb in writes)
            {
                using var request = new HttpRequestMessage(
                    new HttpMethod(verb),
                    "/client/connection-logs");

                if (verb is "POST" or "PUT" or "PATCH")
                {
                    request.Content = new StringContent(
                        "{ this is not json",
                        Encoding.UTF8,
                        "application/json");
                }

                using var response = await Client.SendAsync(request, cancellationToken);
                await AssertCodeAsync(response, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
            }

            var connectionId = Guid.NewGuid();

            foreach (var suffix in new[]
            {
                connectionId.ToString(),
                $"{connectionId}/kill"
            })
            {
                foreach (var verb in all)
                {
                    using var request = new HttpRequestMessage(
                        new HttpMethod(verb),
                        $"/client/connection-logs/{suffix}");

                    if (verb is "POST" or "PUT" or "PATCH")
                    {
                        request.Content = new StringContent(
                            "{ this is not json",
                            Encoding.UTF8,
                            "application/json");
                    }

                    using var response = await Client.SendAsync(request, cancellationToken);
                    await AssertCodeAsync(
                        response,
                        HttpStatusCode.MethodNotAllowed,
                        "method_not_allowed");
                }
            }

            Assert.Equal(
                before,
                await TestDataSeeder.CountConnectionLogsAsync(connection, cancellationToken));
        }

        private async Task<Scenario> SeedScenarioAsync()
        {
            var cancellationToken = TestContext.Current.CancellationToken;

            var viewerId = await CreateUserAsync(UserRole.Client, "viewer-logs");
            var otherClientId = await CreateUserAsync(UserRole.Client, "other-client");
            var issuerId = await CreateUserAsync(UserRole.Reseller, "issuer-logs");

            Guid viewerSubscriptionId;
            Guid otherSubscriptionId;
            Guid videoStreamId;
            Guid audioStreamId;
            Guid serverId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;

                viewerSubscriptionId = await TestDataSeeder.CreateSubscriptionAsync(
                    services,
                    viewerId,
                    issuerId,
                    cancellationToken,
                    expireAt: DateTimeOffset.UtcNow.AddDays(10));
                otherSubscriptionId = await TestDataSeeder.CreateSubscriptionAsync(
                    services,
                    otherClientId,
                    issuerId,
                    cancellationToken,
                    expireAt: DateTimeOffset.UtcNow.AddDays(10));
                videoStreamId = await TestDataSeeder.CreateVideoStreamAsync(
                    services,
                    "News Video",
                    cancellationToken);
                audioStreamId = await TestDataSeeder.CreateAudioStreamAsync(
                    services,
                    "Music Audio",
                    cancellationToken);
                serverId = await TestDataSeeder.CreateServerAsync(
                    services,
                    "Edge One",
                    cancellationToken: cancellationToken);
            }

            await using var connection = await Fixture.OpenConnectionAsync();

            // Viewer's video live.
            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                viewerSubscriptionId,
                ConnectionStreamKind.VideoStream,
                videoStreamId,
                Ten,
                ip: "203.0.113.10",
                userAgent: "Curl/8.5",
                countryCode: "DE",
                isp: "Provider A",
                broadcastPid: 1234,
                serverId: serverId,
                cancellationToken: cancellationToken);

            // Viewer's video finished, on another address, country and provider.
            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                viewerSubscriptionId,
                ConnectionStreamKind.VideoStream,
                videoStreamId,
                Ten.AddHours(1),
                endedAt: Ten.AddHours(1).AddMinutes(30),
                ip: "203.0.113.11",
                userAgent: "Clerk/1.0",
                countryCode: "FR",
                isp: "Provider B",
                broadcastPid: 5678,
                serverId: serverId,
                cancellationToken: cancellationToken);

            // Viewer's audio live.
            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                viewerSubscriptionId,
                ConnectionStreamKind.AudioStream,
                audioStreamId,
                Ten.AddHours(2),
                ip: "203.0.113.12",
                userAgent: "Curl/8.5",
                countryCode: "DE",
                isp: "Provider A",
                broadcastPid: 9012,
                serverId: serverId,
                cancellationToken: cancellationToken);

            // Another client's live connection under the same reseller - never this caller's.
            await TestDataSeeder.PlantConnectionLogAsync(
                connection,
                otherSubscriptionId,
                ConnectionStreamKind.VideoStream,
                videoStreamId,
                Ten.AddHours(3),
                ip: "203.0.113.13",
                userAgent: "Other/1.0",
                countryCode: "NL",
                isp: "Provider C",
                broadcastPid: 3456,
                serverId: serverId,
                cancellationToken: cancellationToken);

            return new Scenario
            {
                ViewerId = viewerId,
                OtherClientId = otherClientId,
                IssuerId = issuerId,
                ViewerSubscriptionId = viewerSubscriptionId,
                OtherSubscriptionId = otherSubscriptionId
            };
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

        private sealed record Scenario
        {
            public required Guid ViewerId { get; init; }

            public required Guid OtherClientId { get; init; }

            public required Guid IssuerId { get; init; }

            public required Guid ViewerSubscriptionId { get; init; }

            public required Guid OtherSubscriptionId { get; init; }
        }
    }
}
