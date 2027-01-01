using System.Net;
using System.Text.Json;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Portal.Utils;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;

namespace Fluxy.IntegrationTests.Portal
{
    /// <summary>
    /// STB device-id enforcement: strict match/mismatch/null/configured-not-auto-pinned, plan
    /// override vs stored flag, profiled re-check, and the admin-only API surface.
    /// </summary>
    public sealed class PortalStbIntegrationTests : PortalIntegrationTestBase
    {
        private const string Mac = "AA:BB:CC:DD:EE:31";
        private const string OtherMac = "AA:BB:CC:DD:EE:32";
        private const string PlainMac = "AA:BB:CC:DD:EE:33";
        private const string PlanMac = "AA:BB:CC:DD:EE:34";

        public PortalStbIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task StrictDeviceIdMatchBindsHashAndMismatchAnnulsPendingProfile()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Main");
            var category = await CreateCategoryAsync(ContentType.VideoStream, "News");
            var stream = await CreateVideoStreamAsync(category, "Alpha");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, stream);
            await SeedPortalSubscriptionAsync(
                Mac,
                NewPlaylistId(),
                [bouquet],
                isStbLock: true,
                stbDeviceId: "ABC123");

            // Missing presented id denies and annuls the pending token.
            var (tokenMissing, _) = await HandshakeAsync(Mac);
            using (var missing = await SendPortalAsync(
                "stb", "get_profile", Mac, tokenMissing, tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(missing, AccessDeniedText, ct);
            }

            Assert.Null(await ReadRedisHashFieldAsync(Mac, "hash"));

            // Wrong presented id denies and annuls the pending token.
            var (tokenWrong, _) = await HandshakeAsync(Mac);
            using (var wrong = await SendPortalAsync(
                "stb", "get_profile", Mac, tokenWrong, deviceId: "OTHER", tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(wrong, AccessDeniedText, ct);
            }

            Assert.Null(await ReadRedisHashFieldAsync(Mac, "hash"));

            // The serial fallback matches; the device hash is bound and the session is profiled.
            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, sn: "ABC123", tokenAsBearer: true);
            Assert.Equal("profiled", await ReadRedisHashFieldAsync(Mac, "state"));
            Assert.Equal(
                PortalTokens.HashDeviceIdentity("ABC123"),
                await ReadRedisHashFieldAsync(Mac, "stb"));

            using (var channels = await SendPortalAsync(
                "itv", "get_all_channels", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, channels.StatusCode);
            }

            // Admin changes the configured id: the profiled token is denied until it matches again.
            await ExecuteSqlAsync(
                "update subscriptions set stb_device_id = @stb where mag_mac = @mac",
                ct,
                ("@stb", "OTHER"),
                ("@mac", Mac));

            using (var changed = await SendPortalAsync(
                "itv", "get_all_channels", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(changed, AccessDeniedText, ct);
            }

            Assert.Equal("profiled", await ReadRedisHashFieldAsync(Mac, "state"));

            await ExecuteSqlAsync(
                "update subscriptions set stb_device_id = @stb where mag_mac = @mac",
                ct,
                ("@stb", "ABC123"),
                ("@mac", Mac));

            using (var restored = await SendPortalAsync(
                "itv", "get_all_channels", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
            }

            // A supplied mismatched device id is denied even when the bound hash still matches.
            using (var suppliedMismatch = await SendPortalAsync(
                "itv", "get_all_channels", Mac, token, deviceId: "OTHER", tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(suppliedMismatch, AccessDeniedText, ct);
            }

            await CreateAdminAndSignInAsync();
            var journal = await ReadApiRequestFailuresAsync(Remote, ct);
            Assert.DoesNotContain("ABC123", journal.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("OTHER", journal.GetRawText(), StringComparison.Ordinal);
            Assert.True(
                journal.GetProperty("items").EnumerateArray().Count(
                    item => item.GetProperty("reason").GetString() == "auth_failed") >= 1);
        }

        [Fact]
        public async Task StrictWithNullConfiguredIdDeniesAndNonStrictSkipsWithoutAutoPinning()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Main");
            var category = await CreateCategoryAsync(ContentType.VideoStream, "News");
            var stream = await CreateVideoStreamAsync(category, "Alpha");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, stream);

            await SeedPortalSubscriptionAsync(
                Mac,
                NewPlaylistId(),
                [bouquet],
                isStbLock: true,
                stbDeviceId: null);

            var (strictToken, _) = await HandshakeAsync(Mac);
            using (var strictNull = await SendPortalAsync(
                "stb", "get_profile", Mac, strictToken, deviceId: "ABC123", tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(strictNull, AccessDeniedText, ct);
            }

            Assert.Null(await ReadRedisHashFieldAsync(Mac, "hash"));

            // Non-strict skips the check and never writes the subscription column.
            await SeedPortalSubscriptionAsync(
                OtherMac,
                NewPlaylistId(),
                [bouquet],
                isStbLock: false,
                stbDeviceId: null);

            var (token, _) = await HandshakeAsync(OtherMac);
            await ProfileAsync(OtherMac, token, deviceId: "ANY-DEVICE", tokenAsBearer: true);

            using (var channels = await SendPortalAsync(
                "itv", "get_all_channels", OtherMac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, channels.StatusCode);
            }

            var configured = await ExecuteScalarAsync<string>(
                "select stb_device_id from subscriptions where mag_mac = @mac",
                ct,
                ("@mac", OtherMac));
            Assert.Null(configured);
        }

        [Fact]
        public async Task PlanStrictStbFlagOverridesStoredFlag()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("Main");
            var category = await CreateCategoryAsync(ContentType.VideoStream, "News");
            var stream = await CreateVideoStreamAsync(category, "Alpha");
            await SetBouquetContentAsync(bouquet, ContentType.VideoStream, stream);
            var plan = await CreatePlanAsync("Strict plan", [bouquet], strictStbDeviceId: true);

            await SeedPortalSubscriptionAsync(
                PlanMac,
                NewPlaylistId(),
                [bouquet],
                tariffPlanId: plan,
                isStbLock: false,
                stbDeviceId: "PLAN-1");

            var (missingToken, _) = await HandshakeAsync(PlanMac);
            using (var missing = await SendPortalAsync(
                "stb", "get_profile", PlanMac, missingToken, tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(missing, AccessDeniedText, ct);
            }

            var (token, _) = await HandshakeAsync(PlanMac);
            await ProfileAsync(PlanMac, token, deviceId: "PLAN-1", tokenAsBearer: true);
            Assert.Equal("profiled", await ReadRedisHashFieldAsync(PlanMac, "state"));
        }

        [Fact]
        public async Task AdminApiManagesStbDeviceIdAndClientSurfaceDoesNotExposeIt()
        {
            var ct = TestContext.Current.CancellationToken;
            var admin = await CreateAdminAndSignInAsync();
            var owner = await CreateUserAsync(UserRole.Client, "stb-owner", "Password1");
            var bouquet = await CreateBouquetAsync("Main");
            var playlistId = NewPlaylistId();

            using (var created = await PostJsonAsync(
                "/admin/subscriptions",
                new
                {
                    userId = owner.ToString(),
                    playlistId,
                    outputFormats = new[] { "mpegTs" },
                    bouquetIds = new[] { bouquet.ToString() },
                    stbDeviceId = "  ABC123  "
                },
                await GetCsrfTokenAsync()))
            {
                await AssertCodeAsync(created, HttpStatusCode.Created, "subscription_created");
                var subscriptionId = IdFromLocation(created);

                using (var detail = await Client.GetAsync($"/admin/subscriptions/{subscriptionId}", ct))
                {
                    Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
                    using var body = await ReadJsonAsync(detail);
                    Assert.Equal("ABC123", body.RootElement.GetProperty("stbDeviceId").GetString());
                }

                // Absent keeps, empty clears, non-blank replaces trimmed.
                using (var clear = await PatchJsonAsync(
                    $"/admin/subscriptions/{subscriptionId}",
                    new { stbDeviceId = "" },
                    await GetCsrfTokenAsync()))
                {
                    await AssertCodeAsync(clear, HttpStatusCode.OK, "subscription_updated");
                }

                using (var detail = await Client.GetAsync($"/admin/subscriptions/{subscriptionId}", ct))
                {
                    using var body = await ReadJsonAsync(detail);
                    Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("stbDeviceId").ValueKind);
                }

                using (var set = await PatchJsonAsync(
                    $"/admin/subscriptions/{subscriptionId}",
                    new { stbDeviceId = " XYZ " },
                    await GetCsrfTokenAsync()))
                {
                    await AssertCodeAsync(set, HttpStatusCode.OK, "subscription_updated");
                }

                using (var keep = await PatchJsonAsync(
                    $"/admin/subscriptions/{subscriptionId}",
                    new { isStbLock = true },
                    await GetCsrfTokenAsync()))
                {
                    await AssertCodeAsync(keep, HttpStatusCode.OK, "subscription_updated");
                }

                using (var detail = await Client.GetAsync($"/admin/subscriptions/{subscriptionId}", ct))
                {
                    using var body = await ReadJsonAsync(detail);
                    Assert.Equal("XYZ", body.RootElement.GetProperty("stbDeviceId").GetString());
                }

                using (var tooLong = await PatchJsonAsync(
                    $"/admin/subscriptions/{subscriptionId}",
                    new { stbDeviceId = new string('x', 129) },
                    await GetCsrfTokenAsync()))
                {
                    await AssertCodeAsync(tooLong, HttpStatusCode.BadRequest, "validation_failed");
                    using var body = await ReadJsonAsync(tooLong);
                    Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("stbDeviceId", out _));
                }

                // The client cabinet's own detail contract stays unchanged (no stbDeviceId field).
                using var client = Fixture.CreateClient();
                await SignInAsync(UserRole.Client, "stb-owner", "Password1", client);

                using var clientDetail = await client.GetAsync($"/client/subscriptions/{subscriptionId}", ct);
                Assert.Equal(HttpStatusCode.OK, clientDetail.StatusCode);
                var clientText = await clientDetail.Content.ReadAsStringAsync(ct);
                Assert.DoesNotContain("stbDeviceId", clientText, StringComparison.Ordinal);
            }

            Assert.NotEqual(Guid.Empty, admin);
        }
    }
}
