using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.PlayerApi
{
    /// <summary>
    /// Player API access over the real HTTP pipeline: base info for active, plan-derived,
    /// expired, blocked and flag-denied subscriptions; neutral 404 on the other endpoints; the
    /// no-new-pin rule; unknown ids on every family; mutating-method fence; blacklist/throttle on
    /// base info; and endpoint-level failure recording.
    /// </summary>
    public sealed class PlayerApiAccessTests : PlayerApiIntegrationTestBase
    {
        public PlayerApiAccessTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task BaseInfoReturnsTheActiveContractWithNoStoreAndLiveConnections()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var now = Fixture.Clock.GetUtcNow();
            var expireRaw = now.AddDays(5);
            var expireAt = new DateTimeOffset(
                expireRaw.Ticks - (expireRaw.Ticks % 10),
                TimeSpan.Zero);
            var subscriptionId = await SeedSubscriptionWithBouquetsAsync(
                playlistId,
                bouquetIds: [],
                expireAt: expireAt,
                isTrial: false,
                maxConnections: 2,
                outputFormats: Fluxy.Core.Subscriptions.Enums.SubscriptionOutputFormat.MpegTs
                    | Fluxy.Core.Subscriptions.Enums.SubscriptionOutputFormat.Hls);

            await PlantConnectionLogAsync(
                subscriptionId,
                Guid.NewGuid(),
                Fixture.Clock.GetUtcNow().AddMinutes(-10));
            await PlantConnectionLogAsync(
                subscriptionId,
                Guid.NewGuid(),
                Fixture.Clock.GetUtcNow().AddHours(-2),
                endedAt: Fixture.Clock.GetUtcNow().AddHours(-1));

            using var response = await SendPlayerAsync($"/player_api/{playlistId}", cancellationToken: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);

            var raw = await response.Content.ReadAsStringAsync(ct);
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;

            Assert.False(root.TryGetProperty("code", out _));
            Assert.False(root.TryGetProperty("message", out _));

            var server = root.GetProperty("server");
            Assert.Equal("Fluxy Streaming panel", server.GetProperty("name").GetString());
            Assert.Equal("127.0.0.1", server.GetProperty("host").GetString());
            Assert.Equal(5159, server.GetProperty("port").GetInt32());
            Assert.Equal("Europe/Berlin", server.GetProperty("timezone").GetString());

            var subscription = root.GetProperty("subscription");
            Assert.Equal(playlistId, subscription.GetProperty("playlist_id").GetString());
            Assert.Equal(JsonValueKind.Null, subscription.GetProperty("tariff_plan").ValueKind);
            Assert.Equal("active", subscription.GetProperty("status").GetString());
            var expiration = subscription.GetProperty("expiration_date").GetString();
            Assert.NotNull(expiration);
            Assert.EndsWith("+00:00", expiration!, StringComparison.Ordinal);
            Assert.Equal(expireAt, DateTimeOffset.Parse(expiration!, System.Globalization.CultureInfo.InvariantCulture));
            Assert.False(subscription.GetProperty("is_trial").GetBoolean());
            Assert.Equal(2, subscription.GetProperty("max_connections").GetInt32());
            Assert.Equal(1, subscription.GetProperty("active_connections").GetInt32());
            Assert.Equal(
                ["ts", "hls"],
                subscription.GetProperty("allowed_output_formats")
                    .EnumerateArray()
                    .Select(item => item.GetString())
                    .ToArray());
        }

        [Fact]
        public async Task BaseInfoReflectsPlanDerivedValuesAndTrialStatus()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var bouquetId = await CreateBouquetAsync("Plan bouquet " + playlistId[..8]);
            var planId = await CreatePlanAsync(
                "Plan " + playlistId[..8],
                [bouquetId],
                isTrial: true,
                outputMpegTs: false,
                outputHls: true,
                maxConnections: 4);

            await SeedSubscriptionWithBouquetsAsync(
                playlistId,
                [bouquetId],
                expireAt: Fixture.Clock.GetUtcNow().AddDays(2),
                isTrial: false,
                maxConnections: 99,
                outputFormats: Fluxy.Core.Subscriptions.Enums.SubscriptionOutputFormat.MpegTs,
                tariffPlanId: planId);

            using var response = await SendPlayerAsync($"/player_api/{playlistId}", cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var document = await ReadPlayerJsonAsync(response, ct);
            var subscription = document.RootElement.GetProperty("subscription");
            Assert.Equal("Plan " + playlistId[..8], subscription.GetProperty("tariff_plan").GetString());
            Assert.Equal("trial", subscription.GetProperty("status").GetString());
            Assert.True(subscription.GetProperty("is_trial").GetBoolean());
            Assert.Equal(4, subscription.GetProperty("max_connections").GetInt32());
            Assert.Equal(
                ["hls"],
                subscription.GetProperty("allowed_output_formats")
                    .EnumerateArray()
                    .Select(item => item.GetString())
                    .ToArray());
        }

        [Fact]
        public async Task ExpiredAndBlockedSubscriptionsStillGetBaseInfoButOtherEndpointsRefuse()
        {
            var ct = TestContext.Current.CancellationToken;
            var expiredPlaylist = NewPlaylistId();
            var blockedPlaylist = NewPlaylistId();

            await SeedSubscriptionWithBouquetsAsync(
                expiredPlaylist,
                bouquetIds: [],
                expireAt: Fixture.Clock.GetUtcNow().AddDays(-1));
            await SeedSubscriptionWithBouquetsAsync(blockedPlaylist, bouquetIds: []);

            await ExecuteSqlAsync(
                "update users set status = @blocked where id = " +
                "(select user_id from subscriptions where playlist_id = @playlist)",
                ct,
                ("@blocked", (short)UserStatus.Blocked),
                ("@playlist", blockedPlaylist));

            foreach (var (playlistId, expectedStatus) in new[]
            {
                (expiredPlaylist, "expired"),
                (blockedPlaylist, "blocked")
            })
            {
                using var baseInfo = await SendPlayerAsync(
                    $"/player_api/{playlistId}",
                    remoteAddress: "203.0.113.20",
                    cancellationToken: ct);
                Assert.Equal(HttpStatusCode.OK, baseInfo.StatusCode);
                Assert.True(baseInfo.Headers.CacheControl?.NoStore ?? false);
                using var document = await ReadPlayerJsonAsync(baseInfo, ct);
                Assert.Equal(
                    expectedStatus,
                    document.RootElement.GetProperty("subscription").GetProperty("status").GetString());

                foreach (var suffix in NonBasePaths())
                {
                    using var refused = await SendPlayerAsync(
                        $"/player_api/{playlistId}{suffix}",
                        remoteAddress: "203.0.113.21",
                        cancellationToken: ct);
                    Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
                    Assert.Equal(
                        PlayerApiNotFoundBody,
                        await refused.Content.ReadAsStringAsync(ct));
                    Assert.True(refused.Headers.CacheControl?.NoStore ?? false);
                }
            }
        }

        [Fact]
        public async Task BaseInfoStillAppliesFlagDenialsAndExistingPins()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.30";

            var agentPlaylist = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(
                agentPlaylist,
                bouquetIds: [],
                expireAt: Fixture.Clock.GetUtcNow().AddDays(-1),
                userAgentWhitelist: ["AllowedBot/1.0"]);

            using var agentDenied = await SendPlayerAsync(
                $"/player_api/{agentPlaylist}",
                remoteAddress: remote,
                userAgent: "OtherBot/1.0",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, agentDenied.StatusCode);
            Assert.Equal(PlayerApiNotFoundBody, await agentDenied.Content.ReadAsStringAsync(ct));

            using var agentAllowed = await SendPlayerAsync(
                $"/player_api/{agentPlaylist}",
                remoteAddress: remote,
                userAgent: "allowedbot/1.0",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, agentAllowed.StatusCode);

            var pinnedPlaylist = NewPlaylistId();
            var pinnedId = await SeedSubscriptionWithBouquetsAsync(
                pinnedPlaylist,
                bouquetIds: [],
                expireAt: Fixture.Clock.GetUtcNow().AddDays(-1),
                isCountryLock: true);

            await ExecuteSqlAsync(
                "update subscriptions set pinned_country_code = @code where id = @id",
                ct,
                ("@code", "DE"),
                ("@id", pinnedId));
            Fixture.GeoIp.Set(remote, "US", 123, "Provider");

            using var pinDenied = await SendPlayerAsync(
                $"/player_api/{pinnedPlaylist}",
                remoteAddress: remote,
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, pinDenied.StatusCode);
            Assert.Equal(PlayerApiNotFoundBody, await pinDenied.Content.ReadAsStringAsync(ct));
        }

        [Fact]
        public async Task InactiveBaseInfoRequestNeverWritesANewPin()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.31";
            var playlistId = NewPlaylistId();
            var subscriptionId = await SeedSubscriptionWithBouquetsAsync(
                playlistId,
                bouquetIds: [],
                expireAt: Fixture.Clock.GetUtcNow().AddDays(-1),
                isCountryLock: true,
                isIspLock: true);
            Fixture.GeoIp.Set(remote, "DE", 123, "Provider A");

            using var response = await SendPlayerAsync(
                $"/player_api/{playlistId}",
                remoteAddress: remote,
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var pins = await ReadPinsAsync(subscriptionId, ct);
            Assert.Equal(((string?)null, (string?)null), pins);
        }

        [Fact]
        public async Task UnknownPlaylistIsNeutralOnEveryEndpointAndEveryFamily()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();

            var paths = new List<string>
            {
                $"/player_api/{playlistId}"
            };
            paths.AddRange(NonBasePaths().Select(suffix => $"/player_api/{playlistId}{suffix}"));

            await CreateAdminAndSignInAsync();
            var failures = new List<JsonElement>();

            for (var index = 0; index < paths.Count; index++)
            {
                var remote = $"203.0.113.{100 + index}";
                using var response = await SendPlayerAsync(
                    paths[index],
                    remoteAddress: remote,
                    cancellationToken: ct);

                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal(PlayerApiNotFoundBody, await response.Content.ReadAsStringAsync(ct));
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);

                var journal = await ReadApiRequestFailuresAsync(remote, ct);
                Assert.Equal(1, journal.GetProperty("total").GetInt32());
                failures.Add(journal.GetProperty("items")[0].Clone());
            }

            Assert.All(
                failures,
                item =>
                {
                    Assert.Equal("unknown_id", item.GetProperty("reason").GetString());
                    Assert.Equal(playlistId, item.GetProperty("subscriptionData").GetString());
                });
        }

        [Fact]
        public async Task MalformedPlaylistIdIsNeutralAndRecorded()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.40";
            await CreateAdminAndSignInAsync();

            using var response = await SendPlayerAsync(
                "/player_api/NOT-A-PLAYLIST",
                remoteAddress: remote,
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(PlayerApiNotFoundBody, await response.Content.ReadAsStringAsync(ct));

            var journal = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Equal(1, journal.GetProperty("total").GetInt32());
            Assert.Equal("unknown_id", journal.GetProperty("items")[0].GetProperty("reason").GetString());
        }

        [Fact]
        public async Task BlacklistedRequestIsRefusedOnBaseInfoAndRecorded()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.41";
            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, bouquetIds: []);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await AddBlacklistEntryAsync(
                    scope.ServiceProvider,
                    BlacklistType.Ip,
                    remote,
                    cancellationToken: ct);
            }

            await CreateAdminAndSignInAsync();
            using var response = await SendPlayerAsync(
                $"/player_api/{playlistId}",
                remoteAddress: remote,
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(PlayerApiNotFoundBody, await response.Content.ReadAsStringAsync(ct));

            var journal = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Equal("blacklisted", journal.GetProperty("items")[0].GetProperty("reason").GetString());
        }

        [Fact]
        public async Task ThrottleStillAppliesToBaseInfoWhileAWindowIsActive()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.42";
            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, bouquetIds: []);

            await SetPublicApiSettingsAsync(floodLimit: 1);

            using (var invalid = await SendPlayerAsync(
                $"/player_api/{NewPlaylistId()}",
                remoteAddress: remote,
                cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, invalid.StatusCode);
            }

            using var limited = await SendPlayerAsync(
                $"/player_api/{playlistId}",
                remoteAddress: remote,
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.NotFound, limited.StatusCode);
            Assert.Equal(PlayerApiNotFoundBody, await limited.Content.ReadAsStringAsync(ct));

            var journal = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Contains(
                journal.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("reason").GetString() == "rate_limited");
        }

        [Fact]
        public async Task MutatingMethodsDoNotWriteAndAreAnsweredWithMethodNotAllowed()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, bouquetIds: []);
            await CreateAdminAndSignInAsync();

            using var post = new HttpRequestMessage(HttpMethod.Post, $"/player_api/{playlistId}")
            {
                Content = JsonContent.Create(new { })
            };
            post.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, "203.0.113.43");
            using var postResponse = await Client.SendAsync(post, ct);
            await AssertCodeAsync(postResponse, HttpStatusCode.MethodNotAllowed, "method_not_allowed");

            using var delete = new HttpRequestMessage(HttpMethod.Delete, $"/player_api/{playlistId}/video_streams");
            delete.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, "203.0.113.43");
            using var deleteResponse = await Client.SendAsync(delete, ct);
            await AssertCodeAsync(deleteResponse, HttpStatusCode.MethodNotAllowed, "method_not_allowed");

            var subscriptions = await ExecuteScalarAsync<long>(
                "select count(*) from subscriptions where playlist_id = @playlist_id",
                ct,
                ("@playlist_id", playlistId));
            Assert.Equal(1, subscriptions);
        }

        [Fact]
        public async Task EndpointContentMissesRecordUnknownIdWithTheResolvedClientAddress()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.44";
            var playlistId = NewPlaylistId();
            await SeedSubscriptionWithBouquetsAsync(playlistId, bouquetIds: []);

            var missing = Guid.NewGuid().ToString();
            var paths = new[]
            {
                $"/player_api/{playlistId}/vod_info/{missing}",
                $"/player_api/{playlistId}/series_info/{missing}",
                $"/player_api/{playlistId}/epg/{missing}",
                $"/player_api/{playlistId}/short_epg/not-a-uuid"
            };

            foreach (var path in paths)
            {
                using var response = await SendPlayerAsync(
                    path,
                    remoteAddress: remote,
                    cancellationToken: ct);

                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal(PlayerApiNotFoundBody, await response.Content.ReadAsStringAsync(ct));
                Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            }

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Equal(paths.Length, journal.GetProperty("total").GetInt32());

            foreach (var item in journal.GetProperty("items").EnumerateArray())
            {
                Assert.Equal("unknown_id", item.GetProperty("reason").GetString());
                Assert.Equal(playlistId, item.GetProperty("subscriptionData").GetString());
                Assert.Equal(remote, item.GetProperty("ip").GetString());
                Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("description").GetString()));
            }
        }

        private static IEnumerable<string> NonBasePaths() =>
            new[]
            {
                "/video_streams",
                "/video_streams/{category}",
                "/video_categories",
                "/audio_streams",
                "/audio_streams/{category}",
                "/audio_categories",
                "/vods",
                "/vods/{category}",
                "/vod_categories",
                "/vod_info/{vod}",
                "/series",
                "/series/{category}",
                "/series_categories",
                "/series_info/{series}",
                "/epg/{stream}",
                "/short_epg/{stream}"
            }
            .Select(path => path
                .Replace("{category}", Guid.Empty.ToString(), StringComparison.Ordinal)
                .Replace("{vod}", Guid.Empty.ToString(), StringComparison.Ordinal)
                .Replace("{series}", Guid.Empty.ToString(), StringComparison.Ordinal)
                .Replace("{stream}", Guid.Empty.ToString(), StringComparison.Ordinal));
    }
}
