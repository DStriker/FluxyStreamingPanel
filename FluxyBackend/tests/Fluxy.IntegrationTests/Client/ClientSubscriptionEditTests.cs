using System.Net;
using System.Text;
using System.Text.Json;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Fluxy.IntegrationTests.Client
{
    /// <summary>
    /// The client subscription edit surface: five-field allowlist, plan/service capability,
    /// ownership-before-validation, allowlist keep/clear/replace, duplicate conflicts, CSRF, role
    /// gates, no-store and no audit rows.
    /// </summary>
    public sealed class ClientSubscriptionEditTests : IntegrationTestBase
    {
        private static readonly string[] ForbiddenPatchFields =
        [
            "tariffPlanId",
            "clearTariffPlan",
            "tariffPlan",
            "plan",
            "expireAt",
            "maxConnections",
            "clearMaxConnections",
            "outputFormats",
            "bouquetIds",
            "isRestreamer",
            "isStbLock",
            "isCountryLock",
            "isTrial",
            "resellerId",
            "ownerId",
            "ownerUsername",
            "status",
            "createdAt",
            "updatedAt",
            "playToken",
            "derived",
            "credits"
        ];

        private static readonly string[] ForbiddenResponseKeys =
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
            "isStbLock",
            "bouquetIds",
            "derived",
            "playToken",
            "createdAt",
            "updatedAt",
            "credits"
        ];

        private int _planCount;

        public ClientSubscriptionEditTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task OwnSupportedIdentifiersAreReplacedAndSameValueIsANoOp()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-edit");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-edit");
            var plan = await CreatePlanAsync("All services");

            var originalPlaylist = Playlist("a");
            var id = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: plan,
                playlistId: originalPlaylist,
                magMac: "AA:BB:CC:DD:EE:01",
                enigma2Mac: "11:22:33:44:55:01",
                ipWhitelist: ["10.0.0.0/24"]);

            await SignInAsync(UserRole.Client, "viewer-edit", "Password1");

            var detail = await ReadSubscriptionAsync(id);
            var editing = detail.GetProperty("identifierEditing");
            Assert.True(editing.GetProperty("playlist").GetProperty("editable").GetBoolean());
            Assert.Equal("editable", editing.GetProperty("playlist").GetProperty("reason").GetString());
            Assert.True(editing.GetProperty("mag").GetProperty("editable").GetBoolean());
            Assert.True(editing.GetProperty("enigma2").GetProperty("editable").GetBoolean());

            await using var connection = await Fixture.OpenConnectionAsync();
            var auditBefore = await CountUserLogsAsync(connection);
            var beforeStamp = await ReadStampsAsync(connection, id);

            Fixture.Clock.Advance(TimeSpan.FromSeconds(5));
            var newPlaylist = Playlist("b");

            using (var replaced = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { playlistId = newPlaylist },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(replaced, HttpStatusCode.OK, "subscription_updated");
                Assert.True(replaced.Headers.CacheControl?.NoStore);

                using var body = await ReadJsonAsync(replaced);
                AssertMessageEnvelopeOnly(body.RootElement);
            }

            var afterPlaylist = await ReadSubscriptionAsync(id);
            Assert.Equal(newPlaylist, afterPlaylist.GetProperty("playlistId").GetString());
            var afterPlaylistStamp = await ReadStampsAsync(connection, id);
            Assert.Equal(beforeStamp.CreatedAt, afterPlaylistStamp.CreatedAt);
            Assert.True(afterPlaylistStamp.UpdatedAt > beforeStamp.UpdatedAt);

            Fixture.Clock.Advance(TimeSpan.FromSeconds(5));
            using (var magReplaced = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { magMac = "aa-bb-cc-dd-ee-02" },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(magReplaced, HttpStatusCode.OK, "subscription_updated");
                Assert.True(magReplaced.Headers.CacheControl?.NoStore);
            }

            var afterMag = await ReadSubscriptionAsync(id);
            Assert.Equal("AA:BB:CC:DD:EE:02", afterMag.GetProperty("magMac").GetString());

            Fixture.Clock.Advance(TimeSpan.FromSeconds(5));
            using (var enigmaReplaced = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { enigma2Mac = "11-22-33-44-55-02" },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(enigmaReplaced, HttpStatusCode.OK, "subscription_updated");
            }

            var afterEnigma = await ReadSubscriptionAsync(id);
            Assert.Equal("11:22:33:44:55:02", afterEnigma.GetProperty("enigma2Mac").GetString());

            var stampBeforeNoOp = await ReadStampsAsync(connection, id);
            Fixture.Clock.Advance(TimeSpan.FromSeconds(5));

            using (var same = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { playlistId = newPlaylist },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(same, HttpStatusCode.OK, "subscription_updated");
                Assert.True(same.Headers.CacheControl?.NoStore);
            }

            var stampAfterNoOp = await ReadStampsAsync(connection, id);
            Assert.Equal(stampBeforeNoOp.UpdatedAt, stampAfterNoOp.UpdatedAt);
            Assert.Equal(auditBefore, await CountUserLogsAsync(connection));
        }

        [Fact]
        public async Task AllowlistsKeepClearReplaceOnPlanLessRowsAndRejectInvalidValuesWithoutPartialWrite()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-allowlist");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-allowlist");
            var id = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                ipWhitelist: ["10.0.0.0/24"],
                userAgentWhitelist: ["Agent/1"]);

            await SignInAsync(UserRole.Client, "viewer-allowlist", "Password1");

            var detail = await ReadSubscriptionAsync(id);
            var playlist = detail.GetProperty("identifierEditing").GetProperty("playlist");
            Assert.False(playlist.GetProperty("editable").GetBoolean());
            Assert.Equal("plan_missing", playlist.GetProperty("reason").GetString());

            // Null keeps, non-empty replaces with normalization and de-duplication.
            using (var replaced = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new
                {
                    ipWhitelist = new[] { " 10.0.0.0/24 ", "203.0.113.5", "203.0.113.5" }
                },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(replaced, HttpStatusCode.OK, "subscription_updated");
                Assert.True(replaced.Headers.CacheControl?.NoStore);
            }

            var afterIp = await ReadSubscriptionAsync(id);
            Assert.Equal(
                new[] { "10.0.0.0/24", "203.0.113.5" },
                Strings(afterIp.GetProperty("ipWhitelist")));
            Assert.Equal(new[] { "Agent/1" }, Strings(afterIp.GetProperty("userAgentWhitelist")));

            // Empty array clears only the named allowlist; the other stays.
            using (var clearedAgent = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { userAgentWhitelist = Array.Empty<string>() },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(clearedAgent, HttpStatusCode.OK, "subscription_updated");
            }

            var afterClearAgent = await ReadSubscriptionAsync(id);
            Assert.Empty(Strings(afterClearAgent.GetProperty("userAgentWhitelist")));
            Assert.Equal(
                new[] { "10.0.0.0/24", "203.0.113.5" },
                Strings(afterClearAgent.GetProperty("ipWhitelist")));

            using (var replacedAgent = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { userAgentWhitelist = new[] { " Agent/2 " } },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(replacedAgent, HttpStatusCode.OK, "subscription_updated");
            }

            // Invalid IP is a field error and the valid UA in the same body is not written.
            using (var invalid = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new
                {
                    ipWhitelist = new[] { "not-an-ip" },
                    userAgentWhitelist = new[] { "ShouldNotLand" }
                },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(invalid, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(invalid, "ipWhitelist");
            }

            var afterInvalid = await ReadSubscriptionAsync(id);
            Assert.Equal(
                new[] { "10.0.0.0/24", "203.0.113.5" },
                Strings(afterInvalid.GetProperty("ipWhitelist")));
            Assert.Equal(new[] { "Agent/2" }, Strings(afterInvalid.GetProperty("userAgentWhitelist")));

            // Limits and an over-long UA are refused under their own fields.
            using (var tooManyIps = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new
                {
                    ipWhitelist = Enumerable.Range(1, 21)
                        .Select(index => $"203.0.113.{index}")
                        .ToArray()
                },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(tooManyIps, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(tooManyIps, "ipWhitelist");
            }

            using (var tooManyAgents = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new
                {
                    userAgentWhitelist = Enumerable.Range(1, 21)
                        .Select(index => $"Agent/{index}")
                        .ToArray()
                },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(tooManyAgents, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(tooManyAgents, "userAgentWhitelist");
            }

            using (var longAgent = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { userAgentWhitelist = new[] { new string('a', 201) } },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(longAgent, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(longAgent, "userAgentWhitelist");
            }

            // Clearing the IP allowlist and null/absent keeps.
            using (var clearedIp = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { ipWhitelist = Array.Empty<string>() },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(clearedIp, HttpStatusCode.OK, "subscription_updated");
            }

            var afterClearIp = await ReadSubscriptionAsync(id);
            Assert.Empty(Strings(afterClearIp.GetProperty("ipWhitelist")));
            Assert.Equal(new[] { "Agent/2" }, Strings(afterClearIp.GetProperty("userAgentWhitelist")));

            using (var nullKeeps = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { ipWhitelist = (string[]?)null, userAgentWhitelist = (string[]?)null },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(nullKeeps, HttpStatusCode.OK, "subscription_updated");
            }

            var afterNull = await ReadSubscriptionAsync(id);
            Assert.Empty(Strings(afterNull.GetProperty("ipWhitelist")));
            Assert.Equal(new[] { "Agent/2" }, Strings(afterNull.GetProperty("userAgentWhitelist")));
        }

        [Fact]
        public async Task CapabilityMatrixRefusesPlanLessUnsupportedAbsentAndBlankIdentifiers()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-capability");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-capability");

            var allPlan = await CreatePlanAsync("All services");
            var playlistOnlyPlan = await CreatePlanAsync(
                "Playlist only",
                supportsM3u: true,
                supportsMag: false,
                supportsEnigma2: false);

            var planLess = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                playlistId: Playlist("1"),
                magMac: "AA:BB:CC:DD:EE:11");
            var editable = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: Playlist("2"),
                magMac: "AA:BB:CC:DD:EE:12");
            var unsupported = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: playlistOnlyPlan,
                playlistId: Playlist("3"),
                magMac: "AA:BB:CC:DD:EE:13");
            var absentService = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: Playlist("4"));

            await SignInAsync(UserRole.Client, "viewer-capability", "Password1");

            var planLessDetail = await ReadSubscriptionAsync(planLess);
            var planLessEditing = planLessDetail.GetProperty("identifierEditing");
            Assert.Equal("plan_missing", planLessEditing.GetProperty("playlist").GetProperty("reason").GetString());
            Assert.Equal("plan_missing", planLessEditing.GetProperty("mag").GetProperty("reason").GetString());
            Assert.Equal("service_absent", planLessEditing.GetProperty("enigma2").GetProperty("reason").GetString());

            var unsupportedDetail = await ReadSubscriptionAsync(unsupported);
            var unsupportedEditing = unsupportedDetail.GetProperty("identifierEditing");
            Assert.True(unsupportedEditing.GetProperty("playlist").GetProperty("editable").GetBoolean());
            Assert.False(unsupportedEditing.GetProperty("mag").GetProperty("editable").GetBoolean());
            Assert.Equal("plan_not_supported", unsupportedEditing.GetProperty("mag").GetProperty("reason").GetString());
            Assert.Equal("service_absent", unsupportedEditing.GetProperty("enigma2").GetProperty("reason").GetString());

            var absentDetail = await ReadSubscriptionAsync(absentService);
            var absentEditing = absentDetail.GetProperty("identifierEditing");
            Assert.False(absentEditing.GetProperty("mag").GetProperty("editable").GetBoolean());
            Assert.Equal("service_absent", absentEditing.GetProperty("mag").GetProperty("reason").GetString());

            // Plan-less identifier replacement is refused even though the service exists.
            using (var planLessEdit = await PatchJsonAsync(
                $"/client/subscriptions/{planLess}",
                new { playlistId = Playlist("5") },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(planLessEdit, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(planLessEdit, "playlistId");
            }

            // Plan unsupported for MAG is refused although MAG is present.
            using (var unsupportedEdit = await PatchJsonAsync(
                $"/client/subscriptions/{unsupported}",
                new { magMac = "AA:BB:CC:DD:EE:25" },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(unsupportedEdit, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(unsupportedEdit, "magMac");
            }

            // Service absent cannot be added.
            using (var absentEdit = await PatchJsonAsync(
                $"/client/subscriptions/{absentService}",
                new { magMac = "AA:BB:CC:DD:EE:26" },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(absentEdit, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(absentEdit, "magMac");
            }

            // Editable identifiers cannot be cleared with empty or blank values.
            foreach (var blank in new[] { string.Empty, "   " })
            {
                using var cleared = await PatchJsonAsync(
                    $"/client/subscriptions/{editable}",
                    new { playlistId = blank },
                    await GetCsrfTokenAsync());
                await AssertCodeAsync(cleared, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(cleared, "playlistId");
            }

            var afterRefusals = await ReadSubscriptionAsync(editable);
            Assert.Equal(Playlist("2"), afterRefusals.GetProperty("playlistId").GetString());
            Assert.Equal("AA:BB:CC:DD:EE:12", afterRefusals.GetProperty("magMac").GetString());

            // Allowlists remain editable on the plan-less row.
            using (var allowlist = await PatchJsonAsync(
                $"/client/subscriptions/{planLess}",
                new { ipWhitelist = new[] { "203.0.113.10" } },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(allowlist, HttpStatusCode.OK, "subscription_updated");
            }
        }

        [Fact]
        public async Task ExpiredAndTrialRowsRemainEditableAndABlockedOwnerCannotSignIn()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-status");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-status");
            var allPlan = await CreatePlanAsync("All services");
            var trialPlan = await CreatePlanAsync("Trial plan", isTrial: true);

            var expired = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: Playlist("6"),
                expireAt: DateTimeOffset.UtcNow.AddDays(-2));
            var trial = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: trialPlan,
                playlistId: Playlist("7"),
                magMac: "AA:BB:CC:DD:EE:31");

            await SignInAsync(UserRole.Client, "viewer-status", "Password1");

            var expiredDetail = await ReadSubscriptionAsync(expired);
            Assert.Equal("expired", expiredDetail.GetProperty("status").GetString());

            var trialDetail = await ReadSubscriptionAsync(trial);
            Assert.Equal("trial", trialDetail.GetProperty("status").GetString());

            using (var expiredEdit = await PatchJsonAsync(
                $"/client/subscriptions/{expired}",
                new { playlistId = Playlist("8") },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(expiredEdit, HttpStatusCode.OK, "subscription_updated");
            }

            using (var trialEdit = await PatchJsonAsync(
                $"/client/subscriptions/{trial}",
                new { magMac = "AA:BB:CC:DD:EE:32", ipWhitelist = new[] { "198.51.100.7" } },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(trialEdit, HttpStatusCode.OK, "subscription_updated");
            }

            _ = await CreateUserAsync(
                UserRole.Client,
                "blocked-owner",
                status: UserStatus.Blocked);

            using var blockedClient = Fixture.CreateClient();
            var csrf = await GetCsrfTokenAsync(blockedClient);
            using var login = await PostJsonAsync(
                "/auth/client-login",
                new { username = "blocked-owner", password = "Password1" },
                csrf,
                blockedClient);
            Assert.NotEqual(HttpStatusCode.OK, login.StatusCode);
        }

        [Fact]
        public async Task CaseVariantsExactDuplicatesAndMixedCaseForbiddenKeysAreRefusedWithoutWritingOr500()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-case-keys");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-case-keys");
            var allPlan = await CreatePlanAsync("All services");
            var originalPlaylist = Playlist("r");
            var id = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: originalPlaylist,
                magMac: "AA:BB:CC:DD:EE:51",
                enigma2Mac: "11:22:33:44:55:51",
                ipWhitelist: ["10.0.0.0/24"],
                userAgentWhitelist: ["Agent/1"]);

            await SignInAsync(UserRole.Client, "viewer-case-keys", "Password1");

            await using var connection = await Fixture.OpenConnectionAsync();
            var stampBefore = await ReadStampsAsync(connection, id);
            var auditBefore = await CountUserLogsAsync(connection);
            var csrf = await GetCsrfTokenAsync();

            async Task AssertRejectedAsync(HttpResponseMessage response, string label, params string[] expectedKeys)
            {
                using (response)
                {
                    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                    await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");
                    await AssertErrorKeysAsync(response, expectedKeys);
                }

                var unchanged = await ReadSubscriptionAsync(id);
                Assert.Equal(originalPlaylist, unchanged.GetProperty("playlistId").GetString());
                Assert.Equal("AA:BB:CC:DD:EE:51", unchanged.GetProperty("magMac").GetString());
                Assert.Equal("11:22:33:44:55:51", unchanged.GetProperty("enigma2Mac").GetString());
                Assert.Equal(new[] { "10.0.0.0/24" }, Strings(unchanged.GetProperty("ipWhitelist")));
                Assert.Equal(new[] { "Agent/1" }, Strings(unchanged.GetProperty("userAgentWhitelist")));
                Assert.Null(unchanged.GetProperty("preferredServerId").GetString());
                Assert.Null(unchanged.GetProperty("preferredServerName").GetString());
                Assert.False(unchanged.GetProperty("isIspLock").GetBoolean());
                Assert.Equal(stampBefore.CreatedAt, (await ReadStampsAsync(connection, id)).CreatedAt);
                Assert.Equal(stampBefore.UpdatedAt, (await ReadStampsAsync(connection, id)).UpdatedAt);

                _ = label;
            }

            // Exact eight-field allowlist is case-sensitive: PascalCase and uppercase variants of
            // every allowed property are refused under the canonical camelCase key.
            var variants = new (string Name, string JsonValue, string Canonical)[]
            {
                ("PlaylistId", $"\"{Playlist("s")}\"", "playlistId"),
                ("PLAYLISTID", $"\"{Playlist("t")}\"", "playlistId"),
                ("MagMac", "\"AA:BB:CC:DD:EE:52\"", "magMac"),
                ("MAGMAC", "\"AA:BB:CC:DD:EE:53\"", "magMac"),
                ("Enigma2Mac", "\"11:22:33:44:55:52\"", "enigma2Mac"),
                ("ENIGMA2MAC", "\"11:22:33:44:55:53\"", "enigma2Mac"),
                ("IpWhitelist", "[\"203.0.113.7\"]", "ipWhitelist"),
                ("IPWHITELIST", "[\"203.0.113.8\"]", "ipWhitelist"),
                ("UserAgentWhitelist", "[\"Agent/2\"]", "userAgentWhitelist"),
                ("USERAGENTWHITELIST", "[\"Agent/3\"]", "userAgentWhitelist"),
                ("PreferredServerId", $"\"{Guid.NewGuid()}\"", "preferredServerId"),
                ("PREFERREDSERVERID", $"\"{Guid.NewGuid()}\"", "preferredServerId"),
                ("ClearPreferredServer", "true", "clearPreferredServer"),
                ("CLEARPREFERREDSERVER", "false", "clearPreferredServer"),
                ("IsIspLock", "true", "isIspLock"),
                ("ISISPLOCK", "false", "isIspLock")
            };

            foreach (var variant in variants)
            {
                var raw = "{" + $"\"{variant.Name}\":{variant.JsonValue}" + "}";
                var response = await PatchRawJsonAsync(
                    $"/client/subscriptions/{id}",
                    raw,
                    csrf);
                await AssertRejectedAsync(response, variant.Name, variant.Canonical);
            }

            // Exact allowed plus a case variant in one body is refused, not silently resolved.
            var mixedAllowed = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new Dictionary<string, object?>
                {
                    ["playlistId"] = Playlist("u"),
                    ["PlaylistId"] = Playlist("v")
                },
                csrf);
            await AssertRejectedAsync(mixedAllowed, "mixed allowed", "playlistId");

            // An exact duplicate JSON property is refused rather than taking either value.
            var duplicateAllowed = await PatchRawJsonAsync(
                $"/client/subscriptions/{id}",
                $"{{\"playlistId\":\"{Playlist("w")}\",\"playlistId\":\"{Playlist("x")}\"}}",
                csrf);
            await AssertRejectedAsync(duplicateAllowed, "exact duplicate", "playlistId");

            var duplicateIspLock = await PatchRawJsonAsync(
                $"/client/subscriptions/{id}",
                "{\"isIspLock\":true,\"isIspLock\":false}",
                csrf);
            await AssertRejectedAsync(duplicateIspLock, "exact duplicate bool", "isIspLock");

            var mixedIspLock = await PatchRawJsonAsync(
                $"/client/subscriptions/{id}",
                "{\"isIspLock\":true,\"IsIspLock\":false}",
                csrf);
            await AssertRejectedAsync(mixedIspLock, "mixed bool variant", "isIspLock");

            // PascalCase/unknown/null forbidden fields are reported under canonical camelCase.
            var pascalUnknown = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new Dictionary<string, object?>
                {
                    ["TariffPlanId"] = null,
                    ["OwnerId"] = null,
                    ["UnknownField"] = null
                },
                csrf);
            await AssertRejectedAsync(
                pascalUnknown,
                "pascal forbidden",
                "ownerId",
                "tariffPlanId",
                "unknownField");

            // Mixed-case forbidden and unknown duplicates collapse to one canonical key each:
            // no duplicate-key exception and no 500.
            var mixedForbidden = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new Dictionary<string, object?>
                {
                    ["tariffPlanId"] = null,
                    ["TariffPlanId"] = null,
                    ["foo"] = 1,
                    ["Foo"] = 2
                },
                csrf);
            await AssertRejectedAsync(
                mixedForbidden,
                "mixed forbidden",
                "foo",
                "tariffPlanId");

            Assert.Equal(auditBefore, await CountUserLogsAsync(connection));

            // The valid exact five-field body still parses and writes.
            Fixture.Clock.Advance(TimeSpan.FromSeconds(5));
            var validPlaylist = Playlist("8");

            using (var valid = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new Dictionary<string, object?>
                {
                    ["playlistId"] = validPlaylist,
                    ["magMac"] = "aa-bb-cc-dd-ee-54",
                    ["enigma2Mac"] = "11-22-33-44-55-54",
                    ["ipWhitelist"] = new[] { "203.0.113.9" },
                    ["userAgentWhitelist"] = new[] { "Agent/4" }
                },
                csrf))
            {
                await AssertCodeAsync(valid, HttpStatusCode.OK, "subscription_updated");
                Assert.True(valid.Headers.CacheControl?.NoStore);
            }

            var updated = await ReadSubscriptionAsync(id);
            Assert.Equal(validPlaylist, updated.GetProperty("playlistId").GetString());
            Assert.Equal("AA:BB:CC:DD:EE:54", updated.GetProperty("magMac").GetString());
            Assert.Equal("11:22:33:44:55:54", updated.GetProperty("enigma2Mac").GetString());
            Assert.Equal(new[] { "203.0.113.9" }, Strings(updated.GetProperty("ipWhitelist")));
            Assert.Equal(new[] { "Agent/4" }, Strings(updated.GetProperty("userAgentWhitelist")));
            Assert.True((await ReadStampsAsync(connection, id)).UpdatedAt > stampBefore.UpdatedAt);
        }

        [Fact]
        public async Task PreferredServerAndProviderLockPersistOnOwnRowsAndKeepListAndDashboardUnchanged()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-server-lock");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-server-lock");
            var allPlan = await CreatePlanAsync("All services server lock");
            var serverA = await CreateServerAsync("Alpha preferred");
            var serverB = await CreateServerAsync("Beta preferred");
            var originalPlaylist = Playlist("7");
            var id = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: originalPlaylist,
                magMac: "AA:BB:CC:DD:EE:61",
                enigma2Mac: "11:22:33:44:55:61",
                preferredServerId: serverB,
                isIspLock: true);
            var planLess = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: null,
                playlistId: Playlist("6"),
                magMac: "AA:BB:CC:DD:EE:62");

            await SignInAsync(UserRole.Client, "viewer-server-lock", "Password1");

            var initial = await ReadSubscriptionAsync(id);
            Assert.Equal(serverB.ToString(), initial.GetProperty("preferredServerId").GetString());
            Assert.Equal("Beta preferred", initial.GetProperty("preferredServerName").GetString());
            Assert.True(initial.GetProperty("isIspLock").GetBoolean());
            AssertNoForbiddenKeys(initial);

            async Task AssertListAndDashboardOmitNewFieldsAsync()
            {
                using (var list = await Client.GetAsync(
                    "/client/subscriptions",
                    TestContext.Current.CancellationToken))
                {
                    Assert.Equal(HttpStatusCode.OK, list.StatusCode);
                    using var body = await ReadJsonAsync(list);
                    var root = body.RootElement;
                    var raw = root.GetRawText();
                    Assert.DoesNotContain("\"preferredServerId\"", raw, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"preferredServerName\"", raw, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"isIspLock\"", raw, StringComparison.Ordinal);
                    AssertNoForbiddenKeys(root);

                    foreach (var row in root.GetProperty("items").EnumerateArray())
                    {
                        Assert.Equal(
                            new[]
                            {
                                "activeConnectionCount",
                                "enigma2Mac",
                                "expireAt",
                                "hasPlan",
                                "id",
                                "magMac",
                                "maxConnections",
                                "outputFormats",
                                "playlistId",
                                "status",
                                "supportsEnigma2",
                                "supportsMag",
                                "supportsPlaylist",
                                "tariffPlanName"
                            },
                            row.EnumerateObject()
                                .Select(property => property.Name)
                                .OrderBy(name => name, StringComparer.Ordinal)
                                .ToArray());
                    }
                }

                using (var dashboard = await Client.GetAsync(
                    "/client/dashboard",
                    TestContext.Current.CancellationToken))
                {
                    Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
                    using var body = await ReadJsonAsync(dashboard);
                    var raw = body.RootElement.GetRawText();
                    Assert.DoesNotContain("\"preferredServerId\"", raw, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"preferredServerName\"", raw, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"isIspLock\"", raw, StringComparison.Ordinal);
                }
            }

            await AssertListAndDashboardOmitNewFieldsAsync();

            await using var connection = await Fixture.OpenConnectionAsync();
            var auditBefore = await CountUserLogsAsync(connection);
            var stampBefore = await ReadStampsAsync(connection, id);

            // One small step inside the access token's clock skew: the fixture clock is shared by
            // the whole integration collection, so the suite keeps its total advance bounded.
            Fixture.Clock.Advance(TimeSpan.FromSeconds(1));

            using (var changed = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { preferredServerId = serverA, isIspLock = false },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(changed, HttpStatusCode.OK, "subscription_updated");
                Assert.True(changed.Headers.CacheControl?.NoStore);
            }

            var afterChange = await ReadSubscriptionAsync(id);
            Assert.Equal(serverA.ToString(), afterChange.GetProperty("preferredServerId").GetString());
            Assert.Equal("Alpha preferred", afterChange.GetProperty("preferredServerName").GetString());
            Assert.False(afterChange.GetProperty("isIspLock").GetBoolean());
            var afterChangeStamp = await ReadStampsAsync(connection, id);
            Assert.Equal(stampBefore.CreatedAt, afterChangeStamp.CreatedAt);
            Assert.True(afterChangeStamp.UpdatedAt > stampBefore.UpdatedAt);
            Assert.Equal(auditBefore, await CountUserLogsAsync(connection));
            await AssertListAndDashboardOmitNewFieldsAsync();

            // Sending the same values is a 200 no-op and moves neither updated_at nor audit.
            using (var noOp = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { preferredServerId = serverA, isIspLock = false },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(noOp, HttpStatusCode.OK, "subscription_updated");
            }

            Assert.Equal(afterChangeStamp.UpdatedAt, (await ReadStampsAsync(connection, id)).UpdatedAt);
            Assert.Equal(auditBefore, await CountUserLogsAsync(connection));

            // Explicit null/absent keeps the preferred server; clearPreferredServer alone clears it.
            using (var nullKeeps = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new Dictionary<string, object?>
                {
                    ["preferredServerId"] = null,
                    ["clearPreferredServer"] = false
                },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(nullKeeps, HttpStatusCode.OK, "subscription_updated");
            }

            Assert.Equal(afterChangeStamp.UpdatedAt, (await ReadStampsAsync(connection, id)).UpdatedAt);

            using (var cleared = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                new { clearPreferredServer = true },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(cleared, HttpStatusCode.OK, "subscription_updated");
            }

            var afterClear = await ReadSubscriptionAsync(id);
            Assert.Null(afterClear.GetProperty("preferredServerId").GetString());
            Assert.Null(afterClear.GetProperty("preferredServerName").GetString());
            Assert.False(afterClear.GetProperty("isIspLock").GetBoolean());

            // A plan-less row may still choose a preferred server and toggle the provider lock:
            // the admin form never disables the provider lock by plan, and no plan rule exists.
            using (var planLessChange = await PatchJsonAsync(
                $"/client/subscriptions/{planLess}",
                new { preferredServerId = serverB, isIspLock = true },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(planLessChange, HttpStatusCode.OK, "subscription_updated");
            }

            var planLessDetail = await ReadSubscriptionAsync(planLess);
            Assert.Equal(serverB.ToString(), planLessDetail.GetProperty("preferredServerId").GetString());
            Assert.Equal("Beta preferred", planLessDetail.GetProperty("preferredServerName").GetString());
            Assert.True(planLessDetail.GetProperty("isIspLock").GetBoolean());
            AssertNoForbiddenKeys(planLessDetail);
            Assert.Equal(auditBefore, await CountUserLogsAsync(connection));
            await AssertListAndDashboardOmitNewFieldsAsync();
        }

        [Fact]
        public async Task PreferredServerAndProviderLockRefuseInvalidMissingContradictoryAndWrongTypedValuesWithoutWrite()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-srv-invalid");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-srv-invalid");
            var allPlan = await CreatePlanAsync("All services server invalid");
            var serverA = await CreateServerAsync("Alpha validation");
            var originalPlaylist = Playlist("5");
            var id = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: originalPlaylist,
                preferredServerId: serverA,
                isIspLock: false);

            await SignInAsync(UserRole.Client, "viewer-srv-invalid", "Password1");

            await using var connection = await Fixture.OpenConnectionAsync();
            var auditBefore = await CountUserLogsAsync(connection);
            var stampBefore = await ReadStampsAsync(connection, id);
            var csrf = await GetCsrfTokenAsync();

            async Task AssertInvalidAsync(object body, params string[] expectedKeys)
            {
                using var response = await PatchJsonAsync(
                    $"/client/subscriptions/{id}",
                    body,
                    csrf);
                await AssertCodeAsync(response, HttpStatusCode.BadRequest, "validation_failed");
                await AssertErrorKeysAsync(response, expectedKeys);

                var unchanged = await ReadSubscriptionAsync(id);
                Assert.Equal(originalPlaylist, unchanged.GetProperty("playlistId").GetString());
                Assert.Equal(serverA.ToString(), unchanged.GetProperty("preferredServerId").GetString());
                Assert.Equal("Alpha validation", unchanged.GetProperty("preferredServerName").GetString());
                Assert.False(unchanged.GetProperty("isIspLock").GetBoolean());
                Assert.Equal(stampBefore.UpdatedAt, (await ReadStampsAsync(connection, id)).UpdatedAt);
                Assert.Equal(auditBefore, await CountUserLogsAsync(connection));
            }

            // A valid uuid that names no server.
            await AssertInvalidAsync(new { preferredServerId = Guid.NewGuid() }, "preferredServerId");

            // Malformed uuid text and a wrong JSON type.
            await AssertInvalidAsync(new { preferredServerId = "not-a-uuid" }, "preferredServerId");
            await AssertInvalidAsync(new { preferredServerId = 123 }, "preferredServerId");

            // Setting and clearing in one body is contradictory, even when the id names a server.
            await AssertInvalidAsync(
                new { preferredServerId = serverA, clearPreferredServer = true },
                "clearPreferredServer");
            await AssertInvalidAsync(
                new { preferredServerId = Guid.NewGuid(), clearPreferredServer = true },
                "clearPreferredServer");

            // clearPreferredServer accepts only true/false (or JSON null as keep), not strings.
            await AssertInvalidAsync(new { clearPreferredServer = "yes" }, "clearPreferredServer");

            // The provider lock is strict boolean: strings, numbers and null are refused.
            await AssertInvalidAsync(new { isIspLock = "true" }, "isIspLock");
            await AssertInvalidAsync(new { isIspLock = 1 }, "isIspLock");
            await AssertInvalidAsync(
                new Dictionary<string, object?> { ["isIspLock"] = null },
                "isIspLock");

            // No partial write when another valid field travels beside a refused preferred server.
            await AssertInvalidAsync(
                new { playlistId = Playlist("8"), preferredServerId = Guid.NewGuid() },
                "preferredServerId");
        }

        [Fact]
        public async Task ForeignAndMissingRowsAnswerNotFoundBeforeBodyRulesAndCsrfIsFirst()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-owner-order");
            var other = await CreateUserAsync(UserRole.Client, "other-owner-order");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-owner-order");
            var allPlan = await CreatePlanAsync("All services");

            var own = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: Playlist("9"));
            var foreign = await ArrangeSubscriptionAsync(
                other,
                issuer,
                tariffPlanId: allPlan,
                playlistId: Playlist("a"));

            await SignInAsync(UserRole.Client, "viewer-owner-order", "Password1");

            // CSRF is checked before ownership and before any field rule.
            using (var noCsrfOwn = await PatchJsonAsync(
                $"/client/subscriptions/{own}",
                new { playlistId = Playlist("b") },
                csrfToken: null))
            {
                await AssertCodeAsync(noCsrfOwn, HttpStatusCode.BadRequest, "csrf_invalid");
            }

            using (var badCsrfForeign = await PatchJsonAsync(
                $"/client/subscriptions/{foreign}",
                new { playlistId = Playlist("b") },
                csrfToken: "not-a-token"))
            {
                await AssertCodeAsync(badCsrfForeign, HttpStatusCode.BadRequest, "csrf_invalid");
            }

            // Foreign and missing rows are the same 404 even with malformed/forbidden fields.
            string foreignBody;
            using (var foreignResponse = await PatchJsonAsync(
                $"/client/subscriptions/{foreign}",
                new
                {
                    playlistId = "not-32-hex",
                    ipWhitelist = new[] { "not-an-ip" },
                    tariffPlanId = "forbidden",
                    ownerId = "forbidden",
                    plan = "forbidden"
                },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(foreignResponse, HttpStatusCode.NotFound, "subscription_not_found");
                foreignBody = await foreignResponse.Content.ReadAsStringAsync(
                    TestContext.Current.CancellationToken);
            }

            var missing = Guid.NewGuid();
            string missingBody;
            using (var missingResponse = await PatchJsonAsync(
                $"/client/subscriptions/{missing}",
                new
                {
                    playlistId = "not-32-hex",
                    ipWhitelist = new[] { "not-an-ip" },
                    tariffPlanId = "forbidden",
                    ownerId = "forbidden",
                    plan = "forbidden"
                },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(missingResponse, HttpStatusCode.NotFound, "subscription_not_found");
                missingBody = await missingResponse.Content.ReadAsStringAsync(
                    TestContext.Current.CancellationToken);
            }

            Assert.Equal(missingBody, foreignBody);

            // No write reached the own row after the CSRF refusals.
            var after = await ReadSubscriptionAsync(own);
            Assert.Equal(Playlist("9"), after.GetProperty("playlistId").GetString());
        }

        [Fact]
        public async Task EveryForbiddenFieldIsRefusedByCamelCaseNameWithoutPartialWrite()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-forbidden");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-forbidden");
            var allPlan = await CreatePlanAsync("All services");
            var originalPlaylist = Playlist("c");

            var id = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: originalPlaylist,
                ipWhitelist: ["10.0.0.0/24"]);

            await SignInAsync(UserRole.Client, "viewer-forbidden", "Password1");

            var body = new Dictionary<string, object?>
            {
                ["playlistId"] = Playlist("d"),
                ["ipWhitelist"] = new[] { "203.0.113.99" }
            };

            foreach (var field in ForbiddenPatchFields)
            {
                body[field] = "sentinel";
            }

            body["customUnknownField"] = "sentinel";

            using (var refused = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                body,
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(refused, HttpStatusCode.BadRequest, "validation_failed");

                using var payload = await ReadJsonAsync(refused);
                var errors = payload.RootElement.GetProperty("errors");
                var expected = ForbiddenPatchFields.Append("customUnknownField").ToArray();
                var actual = errors.EnumerateObject().Select(property => property.Name).ToArray();

                Assert.Equal(
                    expected.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                    actual.OrderBy(name => name, StringComparer.Ordinal).ToArray());
            }

            var after = await ReadSubscriptionAsync(id);
            Assert.Equal(originalPlaylist, after.GetProperty("playlistId").GetString());
            Assert.Equal(new[] { "10.0.0.0/24" }, Strings(after.GetProperty("ipWhitelist")));
            AssertNoForbiddenKeys(after);
        }

        [Fact]
        public async Task DuplicatePlaylistAndMacsReturnConflictKeyedByFieldWithoutOverwriting()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-duplicate");
            var other = await CreateUserAsync(UserRole.Client, "other-duplicate");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-duplicate");
            var allPlan = await CreatePlanAsync("All services");

            var own = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: Playlist("e"),
                magMac: "AA:BB:CC:DD:EE:41",
                enigma2Mac: "11:22:33:44:55:41");
            var ownOther = await ArrangeSubscriptionAsync(
                viewer,
                issuer,
                tariffPlanId: allPlan,
                playlistId: Playlist("f"),
                magMac: "AA:BB:CC:DD:EE:42",
                enigma2Mac: "11:22:33:44:55:42");
            var foreign = await ArrangeSubscriptionAsync(
                other,
                issuer,
                tariffPlanId: allPlan,
                playlistId: Playlist("1"),
                magMac: "AA:BB:CC:DD:EE:43",
                enigma2Mac: "11:22:33:44:55:43");

            await SignInAsync(UserRole.Client, "viewer-duplicate", "Password1");

            await AssertConflictAsync(
                own,
                new { playlistId = Playlist("f") },
                "playlistId",
                "playlistId",
                Playlist("e"));
            await AssertConflictAsync(
                own,
                new { playlistId = Playlist("1") },
                "playlistId",
                "playlistId",
                Playlist("e"));
            await AssertConflictAsync(
                own,
                new { magMac = "AA:BB:CC:DD:EE:42" },
                "magMac",
                "magMac",
                "AA:BB:CC:DD:EE:41");
            await AssertConflictAsync(
                own,
                new { magMac = "aa-bb-cc-dd-ee-43" },
                "magMac",
                "magMac",
                "AA:BB:CC:DD:EE:41");
            await AssertConflictAsync(
                own,
                new { enigma2Mac = "11:22:33:44:55:42" },
                "enigma2Mac",
                "enigma2Mac",
                "11:22:33:44:55:41");
            await AssertConflictAsync(
                own,
                new { enigma2Mac = "11-22-33-44-55-43" },
                "enigma2Mac",
                "enigma2Mac",
                "11:22:33:44:55:41");

            // Own unchanged other row is untouched too.
            var otherRow = await ReadSubscriptionAsync(ownOther);
            Assert.Equal(Playlist("f"), otherRow.GetProperty("playlistId").GetString());
            Assert.Equal("AA:BB:CC:DD:EE:42", otherRow.GetProperty("magMac").GetString());
            Assert.Equal("11:22:33:44:55:42", otherRow.GetProperty("enigma2Mac").GetString());

            // Own same value is a 200 no-op, and the row is still the same.
            using (var same = await PatchJsonAsync(
                $"/client/subscriptions/{own}",
                new { playlistId = Playlist("e") },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(same, HttpStatusCode.OK, "subscription_updated");
            }

            Assert.Equal(Playlist("e"), (await ReadSubscriptionAsync(own)).GetProperty("playlistId").GetString());
        }

        [Fact]
        public async Task RoleGatesRemainAnonymous401AndResellerAdmin403()
        {
            var viewer = await CreateUserAsync(UserRole.Client, "viewer-gate");
            var issuer = await CreateUserAsync(UserRole.Reseller, "issuer-gate");
            var allPlan = await CreatePlanAsync("All services");
            var id = await ArrangeSubscriptionAsync(viewer, issuer, tariffPlanId: allPlan, playlistId: Playlist("2"));

            using (var anonymous = Fixture.CreateClient())
            {
                using var response = await PatchJsonAsync(
                    $"/client/subscriptions/{id}",
                    new { playlistId = Playlist("3") },
                    csrfToken: null,
                    client: anonymous);
                await AssertCodeAsync(response, HttpStatusCode.Unauthorized, "auth_required");
            }

            using (var resellerClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Reseller, "seller-gate");
                await SignInAsync(UserRole.Reseller, "seller-gate", "Password1", resellerClient);

                using var response = await PatchJsonAsync(
                    $"/client/subscriptions/{id}",
                    new { playlistId = Playlist("3") },
                    client: resellerClient);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }

            using (var adminClient = Fixture.CreateClient())
            {
                await CreateUserAsync(UserRole.Admin, "admin-gate");
                await SignInAsync(UserRole.Admin, "admin-gate", "Password1", adminClient);

                using var response = await PatchJsonAsync(
                    $"/client/subscriptions/{id}",
                    new { playlistId = Playlist("3") },
                    client: adminClient);
                await AssertCodeAsync(response, HttpStatusCode.Forbidden, "auth_role_changed");
            }
        }

        private async Task AssertConflictAsync(
            Guid id,
            object body,
            string errorKey,
            string detailField,
            string expectedValue)
        {
            using var response = await PatchJsonAsync(
                $"/client/subscriptions/{id}",
                body,
                await GetCsrfTokenAsync());

            await AssertCodeAsync(response, HttpStatusCode.Conflict, "subscription_already_exists");

            using (var payload = await ReadJsonAsync(response))
            {
                Assert.True(payload.RootElement.GetProperty("errors").TryGetProperty(errorKey, out _));
                AssertNoForbiddenKeys(payload.RootElement);
            }

            var detail = await ReadSubscriptionAsync(id);
            Assert.Equal(expectedValue, detail.GetProperty(detailField).GetString());
        }

        private async Task<JsonElement> ReadSubscriptionAsync(Guid id)
        {
            using var response = await Client.GetAsync(
                $"/client/subscriptions/{id}",
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);

            using var body = await ReadJsonAsync(response);
            return body.RootElement.Clone();
        }

        private async Task<Guid> CreatePlanAsync(
            string name,
            bool supportsM3u = true,
            bool supportsMag = true,
            bool supportsEnigma2 = true,
            bool isTrial = false)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateTariffPlanAsync(
                scope.ServiceProvider,
                $"{name} {++_planCount}",
                supportsM3u,
                supportsMag,
                supportsEnigma2,
                isTrial,
                TestContext.Current.CancellationToken);
        }

        private async Task<HttpResponseMessage> PatchRawJsonAsync(
            string path,
            string json,
            string csrfToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, path)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-CSRF-Token", csrfToken);

            return await Client.SendAsync(request, TestContext.Current.CancellationToken);
        }

        private async Task<Guid> ArrangeSubscriptionAsync(
            Guid ownerId,
            Guid issuerId,
            Guid? tariffPlanId = null,
            string? playlistId = null,
            string? magMac = null,
            string? enigma2Mac = null,
            DateTimeOffset? expireAt = null,
            IReadOnlyList<string>? ipWhitelist = null,
            IReadOnlyList<string>? userAgentWhitelist = null,
            Guid? preferredServerId = null,
            bool isIspLock = false)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateSubscriptionAsync(
                scope.ServiceProvider,
                ownerId,
                issuerId,
                TestContext.Current.CancellationToken,
                magMac: magMac,
                preferredServerId: preferredServerId,
                expireAt: expireAt,
                enigma2Mac: enigma2Mac,
                ipWhitelist: ipWhitelist,
                userAgentWhitelist: userAgentWhitelist,
                isIspLock: isIspLock,
                tariffPlanId: tariffPlanId,
                playlistId: playlistId);
        }

        private async Task<Guid> CreateServerAsync(string name)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateServerAsync(
                scope.ServiceProvider,
                name,
                cancellationToken: TestContext.Current.CancellationToken);
        }

        private static async Task<(DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)> ReadStampsAsync(
            NpgsqlConnection connection,
            Guid id)
        {
            await using var command = new NpgsqlCommand(
                "select created_at, updated_at from subscriptions where id = @id",
                connection);
            command.Parameters.AddWithValue("id", id);

            await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));

            return (
                reader.GetFieldValue<DateTimeOffset>(0),
                reader.GetFieldValue<DateTimeOffset>(1));
        }

        private static async Task<int> CountUserLogsAsync(NpgsqlConnection connection)
        {
            await using var command = new NpgsqlCommand(
                "select count(*) from user_logs",
                connection);

            return Convert.ToInt32(
                await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
        }

        private static void AssertMessageEnvelopeOnly(JsonElement element)
        {
            var keys = element.EnumerateObject().Select(property => property.Name).ToArray();

            Assert.Equal(["code", "message"], keys);
        }

        private static void AssertNoForbiddenKeys(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        Assert.DoesNotContain(property.Name, ForbiddenResponseKeys, StringComparer.Ordinal);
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

        private static async Task AssertErrorKeysAsync(HttpResponseMessage response, params string[] expected)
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

        private static string Playlist(string suffix)
            => "0123456789abcdef0123456789abcde" + suffix;

        private static string[] Strings(JsonElement array)
            => array.EnumerateArray().Select(item => item.GetString()!).ToArray();
    }
}
