using System.Net;
using System.Text;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.PublicAccess
{
    /// <summary>
    /// The shared public-API guard over the real HTTP pipeline: neutral 404 refusals recorded in
    /// the failure journal, trusted forwarded-IP handling, throttle window and automatic ban
    /// lifecycle, host-firewall synchronization, subscription pins and the redisless policy.
    /// </summary>
    public sealed class PublicApiGuardIntegrationTests : PublicApiIntegrationTestBase
    {
        public PublicApiGuardIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AnUnknownEpgPlaylistIsNeutralAndVisibleInTheFailureJournal()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            await CreateAdminAndSignInAsync();

            using var response = await SendPublicAsync($"/epg/{playlistId}", "203.0.113.50", cancellationToken: ct);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(EpgNotFoundBody, await response.Content.ReadAsStringAsync(ct));
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);

            var failures = await ReadApiRequestFailuresAsync("203.0.113.50", ct);
            Assert.Equal(1, failures.GetProperty("total").GetInt32());
            var item = failures.GetProperty("items")[0];
            Assert.Equal("unknown_id", item.GetProperty("reason").GetString());
            Assert.Equal(playlistId, item.GetProperty("subscriptionData").GetString());
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("description").GetString()));
        }

        [Fact]
        public async Task AValidEpgRequestStillServesXmlAndWritesNoFailureRow()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await SeedSubscriptionAsync(scope.ServiceProvider, playlistId, ct);
            }

            await CreateAdminAndSignInAsync();

            using var response = await SendPublicAsync(
                $"/epg/{playlistId}",
                "203.0.113.51",
                userAgent: "Mozilla/5.0",
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/xml; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            Assert.False(response.Headers.CacheControl?.NoStore ?? false);
            var body = await response.Content.ReadAsStringAsync(ct);
            Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>", body, StringComparison.Ordinal);
            Assert.Contains("<tv", body, StringComparison.Ordinal);

            var failures = await ReadApiRequestFailuresAsync("203.0.113.51", ct);
            Assert.Equal(0, failures.GetProperty("total").GetInt32());
        }

        [Fact]
        public async Task AnUntrustedForwardedAddressIsIgnoredForBlacklistDecisions()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await SeedSubscriptionAsync(scope.ServiceProvider, playlistId, ct);
                await AddBlacklistEntryAsync(scope.ServiceProvider, BlacklistType.Ip, "198.51.100.7", cancellationToken: ct);
            }

            await CreateAdminAndSignInAsync();

            using var ignored = await SendPublicAsync(
                $"/epg/{playlistId}",
                "203.0.113.52",
                forwardedFor: "198.51.100.7",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, ignored.StatusCode);

            using var blocked = await SendPublicAsync(
                $"/epg/{playlistId}",
                "198.51.100.7",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
            Assert.Equal(EpgNotFoundBody, await blocked.Content.ReadAsStringAsync(ct));

            var failures = await ReadApiRequestFailuresAsync("198.51.100.7", ct);
            Assert.Equal(1, failures.GetProperty("total").GetInt32());
            Assert.Equal("blacklisted", failures.GetProperty("items")[0].GetProperty("reason").GetString());
        }

        [Fact]
        public async Task ATrustedProxyForwardedAddressIsUsedForBlacklistDecisions()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await SeedSubscriptionAsync(scope.ServiceProvider, playlistId, ct);
                await AddBlacklistEntryAsync(scope.ServiceProvider, BlacklistType.Ip, "198.51.100.8", cancellationToken: ct);
                await AddBlacklistEntryAsync(scope.ServiceProvider, BlacklistType.Ip, "192.0.2.1", cancellationToken: ct);
            }

            using var factory = await CreateFactoryAsync(new Dictionary<string, string?>
            {
                ["PublicApi:TrustedProxies:0"] = "10.0.0.0/8"
            });
            using var client = CreateFactoryClient(factory);

            using var request = new HttpRequestMessage(HttpMethod.Get, $"/epg/{playlistId}");
            request.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, "10.0.0.5");
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.8, 10.0.0.5");

            using var response = await client.SendAsync(request, ct);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(EpgNotFoundBody, await response.Content.ReadAsStringAsync(ct));

            // A spoofed left-most address is ignored: the walk goes right to left, skipping the
            // trusted proxy and resolving the untrusted 198.51.100.8 even when 192.0.2.1 is
            // blacklisted too.
            using var spoofed = new HttpRequestMessage(HttpMethod.Get, $"/epg/{playlistId}");
            spoofed.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, "10.0.0.5");
            spoofed.Headers.TryAddWithoutValidation(
                "X-Forwarded-For",
                "192.0.2.1, 198.51.100.8, 10.0.0.5");

            using var spoofedResponse = await client.SendAsync(spoofed, ct);
            Assert.Equal(HttpStatusCode.NotFound, spoofedResponse.StatusCode);

            var trustedCount = await ExecuteScalarAsync<long>(
                "select count(*) from api_request_failures where ip = @ip and reason = @reason",
                ct,
                ("@ip", "198.51.100.8"),
                ("@reason", (short)Fluxy.Core.Requests.Enums.ApiRequestFailureReason.Blacklisted));
            Assert.Equal(2, trustedCount);

            var spoofedCount = await ExecuteScalarAsync<long>(
                "select count(*) from api_request_failures where ip = @ip and reason = @reason",
                ct,
                ("@ip", "192.0.2.1"),
                ("@reason", (short)Fluxy.Core.Requests.Enums.ApiRequestFailureReason.Blacklisted));
            Assert.Equal(0, spoofedCount);
        }

        [Fact]
        public async Task ExpiredBlockedAndFlagRestrictedEpgRequestsAreNeutralAndRecorded()
        {
            var ct = TestContext.Current.CancellationToken;
            var expiredPlaylist = NewPlaylistId();
            var blockedPlaylist = NewPlaylistId();
            var restrictedPlaylist = NewPlaylistId();

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await SeedSubscriptionAsync(
                    scope.ServiceProvider,
                    expiredPlaylist,
                    ct,
                    expireAt: Fixture.Clock.GetUtcNow().AddDays(-1));
                await SeedSubscriptionAsync(scope.ServiceProvider, blockedPlaylist, ct);
                await SeedSubscriptionAsync(
                    scope.ServiceProvider,
                    restrictedPlaylist,
                    ct,
                    userAgentWhitelist: ["AllowedBot/1.0"]);
            }

            await ExecuteSqlAsync(
                "update users set status = 2 where id = (select user_id from subscriptions where playlist_id = @playlist)",
                ct,
                ("@playlist", blockedPlaylist));

            await CreateAdminAndSignInAsync();

            using var expired = await SendPublicAsync($"/epg/{expiredPlaylist}", "203.0.113.53", cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
            Assert.Equal(EpgNotFoundBody, await expired.Content.ReadAsStringAsync(ct));

            using var blocked = await SendPublicAsync($"/epg/{blockedPlaylist}", "203.0.113.53", cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);

            using var restricted = await SendPublicAsync(
                $"/epg/{restrictedPlaylist}",
                "203.0.113.53",
                userAgent: "OtherBot/1.0",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, restricted.StatusCode);
            Assert.Equal(EpgNotFoundBody, await restricted.Content.ReadAsStringAsync(ct));

            using var allowed = await SendPublicAsync(
                $"/epg/{restrictedPlaylist}",
                "203.0.113.53",
                userAgent: "allowedbot/1.0",
                cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

            var failures = await ReadApiRequestFailuresAsync("203.0.113.53", ct);
            Assert.Equal(3, failures.GetProperty("total").GetInt32());
            var reasons = failures.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("reason").GetString())
                .OrderBy(reason => reason, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(
                ["subscription_expired", "user_agent_restricted", "user_blocked"],
                reasons);
        }

        [Fact]
        public async Task ExceedingTheFloodLimitCreatesATemporaryBanFirewallRuleAndAdminVisibility()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.60";
            var unknown = NewPlaylistId();

            await SetPublicApiSettingsAsync(floodLimit: 3);

            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var response = await SendPublicAsync($"/epg/{unknown}", remote, cancellationToken: ct);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            }

            var now = Fixture.Clock.GetUtcNow();
            using var triggering = await SendPublicAsync($"/epg/{unknown}", remote, cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, triggering.StatusCode);
            Assert.Equal(EpgNotFoundBody, await triggering.Content.ReadAsStringAsync(ct));

            var failures = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Equal(4, failures.GetProperty("total").GetInt32());
            var failureItems = failures.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(
                3,
                failureItems.Count(item => item.GetProperty("reason").GetString() == "unknown_id"));
            Assert.Equal(
                1,
                failureItems.Count(item => item.GetProperty("reason").GetString() == "rate_limited"));

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var entries = await ListBlacklistEntriesAsync(scope.ServiceProvider, BlacklistType.Ip, ct);
                var ban = Assert.Single(entries, entry => entry.Value == remote);
                Assert.True(ban.IsAuto);
                Assert.InRange(
                    ban.ExpiresAt!.Value,
                    now.AddHours(24).AddMilliseconds(-1),
                    now.AddHours(24).AddMilliseconds(1));
            }

            Assert.Contains(remote, Fixture.Factory.FirewallBlocker.Managed);

            using var listed = await Client.GetAsync("/admin/blacklist-entries?type=ip", ct);
            Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
            using var listedBody = await ReadJsonAsync(listed);
            var row = Assert.Single(
                listedBody.RootElement.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("value").GetString() == remote);
            Assert.True(row.GetProperty("isAuto").GetBoolean());
            Assert.NotEqual(System.Text.Json.JsonValueKind.Null, row.GetProperty("expiresAt").ValueKind);
            var id = row.GetProperty("id").GetString()!;

            Fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            using var blocked = await SendPublicAsync($"/epg/{unknown}", remote, cancellationToken: ct);
            Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
            var blockedFailures = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Equal(5, blockedFailures.GetProperty("total").GetInt32());
            Assert.Equal(
                1,
                blockedFailures.GetProperty("items").EnumerateArray()
                    .Count(item => item.GetProperty("reason").GetString() == "blacklisted"));

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var entry = (await ListBlacklistEntriesAsync(scope.ServiceProvider, BlacklistType.Ip, ct))
                    .Single(item => item.Value == remote);
                Assert.Equal(1, entry.BlockedAttempts);
            }

            var csrf = await GetCsrfTokenAsync();
            using var deleted = await DeleteAsync($"/admin/blacklist-entries/{id}", csrf);
            await AssertCodeAsync(deleted, HttpStatusCode.OK, "blacklist_entry_deleted");

            Assert.DoesNotContain(remote, Fixture.Factory.FirewallBlocker.Managed);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var entries = await ListBlacklistEntriesAsync(scope.ServiceProvider, BlacklistType.Ip, ct);
                Assert.DoesNotContain(entries, entry => entry.Value == remote);
            }
        }

        [Fact]
        public async Task ValidRequestsCountOnlyOnceAnInvalidRequestOpenedTheWindowAndExpiryUnblocks()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.65";
            var playlistId = NewPlaylistId();
            var unknown = NewPlaylistId();

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await SeedSubscriptionAsync(scope.ServiceProvider, playlistId, ct);
            }

            await SetPublicApiSettingsAsync(floodLimit: 1);

            // No window is open, so two valid requests pass without counting.
            using (var first = await SendPublicAsync($"/epg/{playlistId}", remote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            using (var second = await SendPublicAsync($"/epg/{playlistId}", remote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            }

            // An invalid request opens the window (count 1).
            using (var invalid = await SendPublicAsync($"/epg/{unknown}", remote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, invalid.StatusCode);
            }

            // The next valid request counts while the window is active and exceeds limit 1.
            using (var limited = await SendPublicAsync($"/epg/{playlistId}", remote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, limited.StatusCode);
                Assert.Equal(EpgNotFoundBody, await limited.Content.ReadAsStringAsync(ct));
            }

            Assert.Contains(remote, Fixture.Factory.FirewallBlocker.Managed);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var entries = await ListBlacklistEntriesAsync(scope.ServiceProvider, BlacklistType.Ip, ct);
                var ban = Assert.Single(entries, entry => entry.Value == remote);
                Assert.True(ban.IsAuto);
            }

            // Advancing past 24h makes the lazy guard cleanup remove the expired row and host rule.
            Fixture.Clock.Advance(TimeSpan.FromHours(24).Add(TimeSpan.FromMinutes(1)));

            using var unblocked = await SendPublicAsync($"/epg/{playlistId}", remote, cancellationToken: ct);
            Assert.Equal(HttpStatusCode.OK, unblocked.StatusCode);
            Assert.DoesNotContain(remote, Fixture.Factory.FirewallBlocker.Managed);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var entries = await ListBlacklistEntriesAsync(scope.ServiceProvider, BlacklistType.Ip, ct);
                Assert.DoesNotContain(entries, entry => entry.Value == remote);
            }
        }

        [Fact]
        public async Task FlagDenialDoesNotOpenAWindowAndBlacklistedRequestsNeverTouchThrottling()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.66";
            const string blacklistedIp = "203.0.113.67";
            var playlistId = NewPlaylistId();

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await SeedSubscriptionAsync(
                    scope.ServiceProvider,
                    playlistId,
                    ct,
                    userAgentWhitelist: ["AllowedBot/1.0"]);
                await AddBlacklistEntryAsync(scope.ServiceProvider, BlacklistType.Ip, blacklistedIp, cancellationToken: ct);
            }

            await SetPublicApiSettingsAsync(floodLimit: 1);

            using (var denied = await SendPublicAsync(
                $"/epg/{playlistId}",
                remote,
                userAgent: "OtherBot/1.0",
                cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
            }

            // If the flag denial had opened the window, this valid request would have counted and
            // exceeded limit 1.
            using (var allowed = await SendPublicAsync(
                $"/epg/{playlistId}",
                remote,
                userAgent: "allowedbot/1.0",
                cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            }

            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var blocked = await SendPublicAsync(
                    $"/epg/{playlistId}",
                    blacklistedIp,
                    userAgent: "allowedbot/1.0",
                    cancellationToken: ct);
                Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
            }

            var failures = await ReadApiRequestFailuresAsync(blacklistedIp, ct);
            Assert.Equal(2, failures.GetProperty("total").GetInt32());
            Assert.All(
                failures.GetProperty("items").EnumerateArray(),
                item => Assert.Equal("blacklisted", item.GetProperty("reason").GetString()));

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var entries = await ListBlacklistEntriesAsync(scope.ServiceProvider, BlacklistType.Ip, ct);
                Assert.DoesNotContain(entries, entry => entry.Value == blacklistedIp && entry.IsAuto);
                Assert.Equal(2, entries.Single(entry => entry.Value == blacklistedIp).BlockedAttempts);
            }
        }

        [Fact]
        public async Task CountryAndProviderPinsAreSetOnTheFirstValidRequestClearedWhenDisabledAndRePinned()
        {
            var ct = TestContext.Current.CancellationToken;
            const string remote = "203.0.113.68";
            var playlistId = NewPlaylistId();
            var unknownGeoPlaylist = NewPlaylistId();
            Guid subscriptionId;
            Guid unknownGeoSubscriptionId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                subscriptionId = await SeedSubscriptionAsync(
                    scope.ServiceProvider,
                    playlistId,
                    ct,
                    isCountryLock: true,
                    isIspLock: true);
                unknownGeoSubscriptionId = await SeedSubscriptionAsync(
                    scope.ServiceProvider,
                    unknownGeoPlaylist,
                    ct,
                    isCountryLock: true,
                    isIspLock: true);
            }

            await CreateAdminAndSignInAsync();
            Fixture.GeoIp.Set(remote, "DE", 123, "Provider A");

            using (var first = await SendPublicAsync($"/epg/{playlistId}", remote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            var pins = await ReadPinsAsync(subscriptionId, ct);
            Assert.Equal(("DE", "Provider A"), pins);

            Fixture.GeoIp.Set(remote, "US", 123, "Provider A");
            using (var mismatch = await SendPublicAsync($"/epg/{playlistId}", remote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, mismatch.StatusCode);
            }

            var failures = await ReadApiRequestFailuresAsync(remote, ct);
            Assert.Equal("country_restricted", failures.GetProperty("items")[0].GetProperty("reason").GetString());

            // Disabling both flags skips the checks and lazily clears both pins.
            await ExecuteSqlAsync(
                "update subscriptions set is_country_lock = false, is_isp_lock = false where id = @id",
                ct,
                ("@id", subscriptionId));
            Fixture.GeoIp.Set(remote, "US", 123, "Provider B");

            using (var disabled = await SendPublicAsync($"/epg/{playlistId}", remote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
            }

            Assert.Equal((null, (string?)null), await ReadPinsAsync(subscriptionId, ct));

            // Re-enabling the country lock pins again on the next valid request.
            await ExecuteSqlAsync(
                "update subscriptions set is_country_lock = true where id = @id",
                ct,
                ("@id", subscriptionId));
            Fixture.GeoIp.Set(remote, "FR", 123, "Provider B");

            using (var repinned = await SendPublicAsync($"/epg/{playlistId}", remote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, repinned.StatusCode);
            }

            Assert.Equal(("FR", (string?)null), await ReadPinsAsync(subscriptionId, ct));

            Fixture.GeoIp.Set(remote, "DE", 123, "Provider B");
            using (var reMismatch = await SendPublicAsync($"/epg/{playlistId}", remote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, reMismatch.StatusCode);
            }

            // GeoIP unavailable never pins and never denies a locked subscription.
            const string otherRemote = "203.0.113.69";
            using (var geoMissing = await SendPublicAsync($"/epg/{unknownGeoPlaylist}", otherRemote, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, geoMissing.StatusCode);
            }

            Assert.Equal(((string?)null, (string?)null), await ReadPinsAsync(unknownGeoSubscriptionId, ct));
        }

        [Fact]
        public async Task AdminIpWritesSynchronizeTheFirewallAndAFailedRemovalIsRetriedByReconciliation()
        {
            var ct = TestContext.Current.CancellationToken;
            await CreateAdminAndSignInAsync();

            var csrf = await GetCsrfTokenAsync();
            using var created = await PostJsonAsync(
                "/admin/blacklist-entries",
                new { type = "ip", value = "198.51.100.20" },
                csrf);
            await AssertCodeAsync(created, HttpStatusCode.Created, "blacklist_entry_created");
            var id = IdFromLocation(created);
            Assert.Contains("198.51.100.20", Fixture.Factory.FirewallBlocker.Managed);

            csrf = await GetCsrfTokenAsync();
            using var updated = await PatchJsonAsync(
                $"/admin/blacklist-entries/{id}",
                new { value = "198.51.100.21" },
                csrf);
            await AssertCodeAsync(updated, HttpStatusCode.OK, "blacklist_entry_updated");
            Assert.DoesNotContain("198.51.100.20", Fixture.Factory.FirewallBlocker.Managed);
            Assert.Contains("198.51.100.21", Fixture.Factory.FirewallBlocker.Managed);

            Fixture.Factory.FirewallBlocker.FailRemoves = true;
            csrf = await GetCsrfTokenAsync();
            using var deleted = await DeleteAsync($"/admin/blacklist-entries/{id}", csrf);
            await AssertCodeAsync(deleted, HttpStatusCode.OK, "blacklist_entry_deleted");

            // The DB row is gone while the stale host rule survived the failed removal.
            Assert.Contains("198.51.100.21", Fixture.Factory.FirewallBlocker.Managed);

            Fixture.Factory.FirewallBlocker.FailRemoves = false;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider
                    .GetRequiredService<IPublicApiFirewallService>()
                    .ReconcileAsync(ct);
            }

            Assert.DoesNotContain("198.51.100.21", Fixture.Factory.FirewallBlocker.Managed);

            // Clearing the IP list removes every host rule.
            foreach (var value in new[] { "198.51.100.30", "198.51.100.31" })
            {
                csrf = await GetCsrfTokenAsync();
                using var createdAgain = await PostJsonAsync(
                    "/admin/blacklist-entries",
                    new { type = "ip", value },
                    csrf);
                await AssertCodeAsync(createdAgain, HttpStatusCode.Created, "blacklist_entry_created");
            }

            Assert.Contains("198.51.100.30", Fixture.Factory.FirewallBlocker.Managed);
            csrf = await GetCsrfTokenAsync();
            using var cleared = await DeleteAsync("/admin/blacklist-entries?type=ip", csrf);
            await AssertCodeAsync(cleared, HttpStatusCode.OK, "blacklist_entries_cleared");
            Assert.DoesNotContain("198.51.100.30", Fixture.Factory.FirewallBlocker.Managed);
            Assert.DoesNotContain("198.51.100.31", Fixture.Factory.FirewallBlocker.Managed);
        }

        [Fact]
        public async Task ARedislessHostServesValidGuideRequestsAndFailsClosedOnInvalidOnes()
        {
            var ct = TestContext.Current.CancellationToken;
            var playlistId = NewPlaylistId();
            var unknown = NewPlaylistId();

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await SeedSubscriptionAsync(scope.ServiceProvider, playlistId, ct);
            }

            using var factory = await CreateFactoryAsync(redisConnectionString: string.Empty);
            using var client = CreateFactoryClient(factory);

            using var validRequest = new HttpRequestMessage(HttpMethod.Get, $"/epg/{playlistId}");
            validRequest.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, "203.0.113.70");
            using var valid = await client.SendAsync(validRequest, ct);
            Assert.Equal(HttpStatusCode.OK, valid.StatusCode);

            using var invalidRequest = new HttpRequestMessage(HttpMethod.Get, $"/epg/{unknown}");
            invalidRequest.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, "203.0.113.71");
            using var invalid = await client.SendAsync(invalidRequest, ct);
            Assert.Equal(HttpStatusCode.NotFound, invalid.StatusCode);
            Assert.Equal(EpgNotFoundBody, await invalid.Content.ReadAsStringAsync(ct));

            var recorded = await ExecuteScalarAsync<long>(
                "select count(*) from api_request_failures where ip = @ip and reason = @reason",
                ct,
                ("@ip", "203.0.113.71"),
                ("@reason", (short)Fluxy.Core.Requests.Enums.ApiRequestFailureReason.RateLimited));
            Assert.Equal(1, recorded);
        }
    }
}
