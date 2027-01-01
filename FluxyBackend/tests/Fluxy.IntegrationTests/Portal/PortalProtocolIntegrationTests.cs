using System.Net;
using System.Text.Json;
using Fluxy.Core.Portal.Utils;
using Fluxy.Core.Settings.Utils;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Portal
{
    /// <summary>
    /// Portal handshake, no-oracle rotation, Redis session state machine, profile payloads,
    /// MagSettings application, device settings and P0 guard integration over the real pipeline.
    /// </summary>
    public sealed class PortalProtocolIntegrationTests : PortalIntegrationTestBase
    {
        private const string Mac = "AA:BB:CC:DD:EE:01";
        private const string OtherMac = "AA:BB:CC:DD:EE:02";

        public PortalProtocolIntegrationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task HandshakeRotatesStoresOnlyHashAndInvalidMacIsNoOracle()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            var category = await CreateCategoryAsync(Fluxy.Core.Content.Enums.ContentType.VideoStream, "News");
            var stream = await CreateVideoStreamAsync(category, "News One");
            await SetBouquetContentAsync(bouquet, Fluxy.Core.Content.Enums.ContentType.VideoStream, stream);
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            var (token1, _) = await HandshakeAsync(Mac);
            var storedHash = await ReadRedisHashFieldAsync(Mac, "hash");
            var state = await ReadRedisHashFieldAsync(Mac, "state");
            var stb = await ReadRedisHashFieldAsync(Mac, "stb");

            Assert.Equal(PortalTokens.Hash(token1), storedHash);
            Assert.Equal("pending", state);
            Assert.True(string.IsNullOrEmpty(stb));

            using (var redis = await ConnectRedisAsync())
            {
                var raw = await redis.GetDatabase().HashGetAllAsync("fluxy:portal:session:" + Mac);
                Assert.DoesNotContain(raw, entry => entry.Value.ToString().Contains(token1, StringComparison.Ordinal));
            }

            // A second handshake (cookie MAC) rotates; the old token never touches the new session.
            var (token2, _) = await HandshakeAsync(Mac, macAsCookie: true);
            Assert.NotEqual(token1, token2);
            Assert.Equal(PortalTokens.Hash(token2), await ReadRedisHashFieldAsync(Mac, "hash"));

            using (var oldTokenResponse = await SendPortalAsync(
                "stb",
                "get_profile",
                Mac,
                token1,
                tokenAsBearer: true,
                cancellationToken: ct))
            {
                await AssertPortalTextAsync(oldTokenResponse, AuthFailedText, ct);
            }

            Assert.Equal(PortalTokens.Hash(token2), await ReadRedisHashFieldAsync(Mac, "hash"));

            using (var newTokenResponse = await SendPortalAsync(
                "stb",
                "get_profile",
                Mac,
                token2,
                tokenAsBearer: true,
                cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, newTokenResponse.StatusCode);
            }

            // Invalid / unknown MAC handshakes return the exact same shape, store nothing and
            // record one auth_failed row with the route MAC (never the token).
            var (badToken, _) = await HandshakeAsync("not-a-mac");
            Assert.Equal(64, badToken.Length);
            Assert.Equal(PortalTokens.Hash(token2), await ReadRedisHashFieldAsync(Mac, "hash"));
            Assert.Null(await ReadRedisHashFieldAsync("AA:BB:CC:DD:EE:99", "hash"));

            await CreateAdminAndSignInAsync();
            var malformedRows = await ReadApiRequestFailuresAsync(Remote, ct);
            Assert.Contains(
                malformedRows.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("reason").GetString() == "auth_failed"
                    && item.GetProperty("subscriptionData").GetString() == "not-a-mac");
            Assert.DoesNotContain(badToken, malformedRows.GetRawText(), StringComparison.Ordinal);

            using (var unknown = await SendPortalAsync(
                "stb",
                "handshake",
                "AA:BB:CC:DD:EE:99",
                cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
            }

            var unknownRows = await ReadApiRequestFailuresAsync(Remote, ct);
            Assert.Contains(
                unknownRows.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("reason").GetString() == "auth_failed"
                    && item.GetProperty("subscriptionData").GetString() == "AA:BB:CC:DD:EE:99");
        }

        [Fact]
        public async Task PendingTokenMisuseAnnulsAndPendingProfileBecomesProfiled()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            var category = await CreateCategoryAsync(Fluxy.Core.Content.Enums.ContentType.VideoStream, "News");
            var stream = await CreateVideoStreamAsync(category, "News One");
            await SetBouquetContentAsync(bouquet, Fluxy.Core.Content.Enums.ContentType.VideoStream, stream);
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            // A pending token used for anything other than get_profile is annulled.
            var (pending, _) = await HandshakeAsync(Mac);

            using (var misuse = await SendPortalAsync(
                "stb",
                "get_modules",
                Mac,
                pending,
                tokenAsBearer: true,
                cancellationToken: ct))
            {
                await AssertPortalTextAsync(misuse, AuthFailedText, ct);
            }

            Assert.Null(await ReadRedisHashFieldAsync(Mac, "hash"));

            // A fresh token's first get_profile activates it and returns the frozen profile fields.
            var (token, _) = await HandshakeAsync(Mac);
            var profileText = await ProfileAsync(Mac, token, tokenAsBearer: true);
            using var profile = JsonDocument.Parse(profileText);
            var root = profile.RootElement;

            Assert.Equal(1, root.GetProperty("id").GetInt32());
            Assert.Equal("MAG Device", root.GetProperty("name").GetString());
            Assert.Equal(Mac, root.GetProperty("mac").GetString());
            Assert.Equal(0, root.GetProperty("status").GetInt32());
            Assert.Equal(string.Empty, root.GetProperty("block_msg").GetString());
            Assert.Equal("1", root.GetProperty("hd").GetString());
            Assert.Equal("en_GB.utf8", root.GetProperty("locale").GetString());
            Assert.Equal("en_GB", root.GetProperty("default_locale").GetString());
            Assert.Equal("en", root.GetProperty("stb_lang").GetString());
            Assert.Equal(ApplicationSettingsDefaults.DefaultTimeZone, root.GetProperty("default_timezone").GetString());
            Assert.All(
                root.GetProperty("allowed_stb_types").EnumerateArray(),
                item => Assert.Equal(item.GetString(), item.GetString()!.ToLowerInvariant()));
            Assert.Equal(1, root.GetProperty("strict_stb_type_check").GetInt32());
            Assert.Equal(100, root.GetProperty("watchdog_timeout").GetInt32());
            Assert.Equal(3, root.GetProperty("playback_limit").GetInt32());
            Assert.Equal(180, root.GetProperty("recording_max_length").GetInt32());
            Assert.Equal(10, root.GetProperty("max_local_recordings").GetInt32());
            Assert.Equal(1, root.GetProperty("show_channel_logos").GetInt32());
            Assert.Equal(1, root.GetProperty("show_preview_logos").GetInt32());
            Assert.Equal(1, root.GetProperty("show_all_categories").GetInt32());
            Assert.Equal(1, root.GetProperty("strict_security").GetInt32());
            Assert.Equal("default", root.GetProperty("theme").GetString());
            Assert.Equal("mpeg-ts", root.GetProperty("default_container").GetString());
            Assert.Equal(0, root.GetProperty("storages").GetArrayLength());
            Assert.Equal(16, root.GetProperty("aspect").GetInt32());
            Assert.Equal(string.Empty, root.GetProperty("parent_password").GetString());
            Assert.Equal("fit", root.GetProperty("tv_channel_default_aspect").GetString());

            Assert.Equal("profiled", await ReadRedisHashFieldAsync(Mac, "state"));

            using (var modules = await SendPortalAsync(
                "stb",
                "get_modules",
                Mac,
                token,
                tokenAsBearer: true,
                cancellationToken: ct))
            {
                var js = await PortalJsAsync(modules, ct);
                Assert.Equal(["tv", "vclub", "sclub"], js.GetProperty("all_modules").EnumerateArray().Select(x => x.GetString()).ToArray());
                Assert.Equal(0, js.GetProperty("disabled_modules").GetArrayLength());
                Assert.Equal("default", js.GetProperty("template").GetString());
            }

            using (var info = await SendPortalAsync(
                "stb",
                "get_main_info",
                Mac,
                token,
                tokenAsBearer: true,
                cancellationToken: ct))
            {
                var js = await PortalJsAsync(info, ct);
                Assert.Equal(Mac, js.GetProperty("mac").GetString());
                Assert.Equal(0, js.GetProperty("status").GetInt32());
                Assert.Equal(string.Empty, js.GetProperty("phone").GetString());
            }

            using (var localization = await SendPortalAsync(
                "stb",
                "get_localization",
                Mac,
                token,
                tokenAsBearer: true,
                cancellationToken: ct))
            {
                var js = await PortalJsAsync(localization, ct);
                Assert.Equal(JsonValueKind.Object, js.ValueKind);
                Assert.Empty(js.EnumerateObject());
            }

            // Wrong/old token answers Authorization failed without removing the live session.
            using (var wrong = await SendPortalAsync(
                "stb",
                "get_modules",
                Mac,
                new string('0', 64),
                tokenAsBearer: true,
                cancellationToken: ct))
            {
                await AssertPortalTextAsync(wrong, AuthFailedText, ct);
            }

            Assert.Equal("profiled", await ReadRedisHashFieldAsync(Mac, "state"));

            // The profiled token can fetch the profile again.
            await ProfileAsync(Mac, token, tokenAsBearer: true);
        }

        [Fact]
        public async Task ExpiredProfileHasStatusOneAndContentActionsAreAccessDenied()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            var category = await CreateCategoryAsync(Fluxy.Core.Content.Enums.ContentType.VideoStream, "News");
            await SetBouquetContentAsync(bouquet, Fluxy.Core.Content.Enums.ContentType.VideoStream, await CreateVideoStreamAsync(category, "News One"));
            await SeedPortalSubscriptionAsync(
                Mac,
                NewPlaylistId(),
                [bouquet],
                expireAt: Fixture.Clock.GetUtcNow().AddDays(-1));

            var (token, _) = await HandshakeAsync(Mac);
            var profileText = await ProfileAsync(Mac, token, tokenAsBearer: true);
            using var profile = JsonDocument.Parse(profileText);
            Assert.Equal(1, profile.RootElement.GetProperty("status").GetInt32());
            Assert.Equal("Subscription expired.", profile.RootElement.GetProperty("block_msg").GetString());

            using (var channels = await SendPortalAsync(
                "itv",
                "get_all_channels",
                Mac,
                token,
                tokenAsBearer: true,
                cancellationToken: ct))
            {
                await AssertPortalTextAsync(channels, AccessDeniedText, ct);
            }
        }

        [Fact]
        public async Task DeviceSettingsPersistPerMacAndInvalidValuesReturnFalse()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);
            await SeedPortalSubscriptionAsync(OtherMac, NewPlaylistId(), [bouquet]);

            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            using (var volume = await SendPortalAsync(
                "stb", "set_volume", Mac, token, "vol=70", tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(volume, ct)).GetBoolean());
            }

            using (var badVolume = await SendPortalAsync(
                "stb", "set_volume", Mac, token, "vol=101", tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.False((await PortalJsAsync(badVolume, ct)).GetBoolean());
            }

            using (var locale = await SendPortalAsync(
                "stb", "set_locale", Mac, token, "locale=de_DE.utf8", tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(locale, ct)).GetBoolean());
            }

            using (var badLocale = await SendPortalAsync(
                "stb", "set_locale", Mac, token, "locale=" + new string('x', 40), tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.False((await PortalJsAsync(badLocale, ct)).GetBoolean());
            }

            using (var pin = await SendPortalAsync(
                "stb", "set_parent_password", Mac, token, "pass=1234&repeat_pass=1234", tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.True((await PortalJsAsync(pin, ct)).GetBoolean());
            }

            using (var badPin = await SendPortalAsync(
                "stb", "set_parent_password", Mac, token, "pass=1234&repeat_pass=9999", tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.False((await PortalJsAsync(badPin, ct)).GetBoolean());
            }

            using (var settings = await SendPortalAsync(
                "stb", "get_settings_profile", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(settings, ct);
                Assert.Equal(70, js.GetProperty("volume").GetInt32());
                Assert.Equal("de_DE.utf8", js.GetProperty("locale").GetString());
                Assert.Equal("1234", js.GetProperty("parent_password").GetString());
                Assert.Equal("mpeg-ts", js.GetProperty("default_container").GetString());
                Assert.Equal(3, js.GetProperty("playback_limit").GetInt32());
                Assert.Equal(JsonValueKind.Object, js.GetProperty("settings_profile").ValueKind);
            }

            var profileText = await ProfileAsync(Mac, token, tokenAsBearer: true);
            using var profile = JsonDocument.Parse(profileText);
            Assert.Equal("de_DE.utf8", profile.RootElement.GetProperty("locale").GetString());
            Assert.Equal("1234", profile.RootElement.GetProperty("parent_password").GetString());

            // Another MAC has defaults, not this device's settings.
            var (otherToken, _) = await HandshakeAsync(OtherMac);
            await ProfileAsync(OtherMac, otherToken, tokenAsBearer: true);

            using (var otherSettings = await SendPortalAsync(
                "stb", "get_settings_profile", OtherMac, otherToken, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(otherSettings, ct);
                Assert.Equal(0, js.GetProperty("volume").GetInt32());
                Assert.Equal("en_GB.utf8", js.GetProperty("locale").GetString());
                Assert.Equal(string.Empty, js.GetProperty("parent_password").GetString());
            }
        }

        [Fact]
        public async Task MagSettingsAreAppliedToProfileModulesAndLogos()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            var category = await CreateCategoryAsync(Fluxy.Core.Content.Enums.ContentType.VideoStream, "News");
            var stream = await CreateVideoStreamAsync(category, "News One", logoUrl: "http://logo.test/one.png");
            await SetBouquetContentAsync(bouquet, Fluxy.Core.Content.Enums.ContentType.VideoStream, stream);
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            await SetMagSettingsAsync(
                ("defaultTheme", "ocean blue"),
                ("defaultContainer", "hls"),
                ("allowedStbTypes", new[] { "MAG254", "MAG255" }),
                ("allowedRecordingStbTypes", new[] { "MAG255" }),
                ("recordingMaxLengthMinutes", 45),
                ("maxLocalRecordings", 4),
                ("playbackLimit", 5),
                ("showChannelLogos", false),
                ("showPreviewLogos", false),
                ("strictSecurity", false),
                ("showAllCategories", false));

            var (token, _) = await HandshakeAsync(Mac);
            var profileText = await ProfileAsync(Mac, token, tokenAsBearer: true);
            using var profile = JsonDocument.Parse(profileText);
            var root = profile.RootElement;

            Assert.Equal("ocean_blue", root.GetProperty("theme").GetString());
            Assert.Equal("hls", root.GetProperty("default_container").GetString());
            Assert.Equal(
                ["mag254", "mag255"],
                root.GetProperty("allowed_stb_types").EnumerateArray().Select(item => item.GetString()).ToArray());
            Assert.Equal(
                ["mag255"],
                root.GetProperty("allowed_recording_stb_types").EnumerateArray().Select(item => item.GetString()).ToArray());
            Assert.Equal(45, root.GetProperty("recording_max_length").GetInt32());
            Assert.Equal(4, root.GetProperty("max_local_recordings").GetInt32());
            Assert.Equal(5, root.GetProperty("playback_limit").GetInt32());
            Assert.Equal(0, root.GetProperty("show_channel_logos").GetInt32());
            Assert.Equal(0, root.GetProperty("show_preview_logos").GetInt32());
            Assert.Equal(0, root.GetProperty("strict_security").GetInt32());
            Assert.Equal(0, root.GetProperty("strict_stb_type_check").GetInt32());
            Assert.Equal(0, root.GetProperty("show_all_categories").GetInt32());

            using (var modules = await SendPortalAsync(
                "stb", "get_modules", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal("ocean_blue", (await PortalJsAsync(modules, ct)).GetProperty("template").GetString());
            }

            using (var channels = await SendPortalAsync(
                "itv", "get_all_channels", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                var js = await PortalJsAsync(channels, ct);
                var channel = js.GetProperty("data").EnumerateArray().Single();
                Assert.Equal(string.Empty, channel.GetProperty("logo").GetString());
            }
        }

        [Fact]
        public async Task P0GuardRefusalsAndSuspiciousWindowWorkForPortal()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            // Blacklist refusal stays the neutral portal_not_found envelope. The flood window is
            // configured once here with RequireUserAgent on; a request without a UA is refused by
            // the prepare list below while everything else supplies one.
            await SetPublicApiSettingsAsync(floodLimit: 100, requireUserAgent: true);
            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                await AddBlacklistEntryAsync(
                    scope.ServiceProvider,
                    Fluxy.Core.Blacklists.Enums.BlacklistType.Ip,
                    "198.51.100.9",
                    cancellationToken: ct);
            }

            using (var blacklisted = await SendPortalAsync(
                "stb", "handshake", Mac, remote: "198.51.100.9", cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, blacklisted.StatusCode);
                Assert.True(blacklisted.Headers.CacheControl?.NoStore ?? false);
                Assert.Equal(PortalNotFoundBody, await blacklisted.Content.ReadAsStringAsync(ct));
            }

            // A valid handshake does not open the suspicious window, a malformed one does.
            using (var redis = await ConnectRedisAsync())
            {
                var database = redis.GetDatabase();
                Assert.False(await database.KeyExistsAsync("fluxy:publicapi:window:203.0.113.11"));

                using (var valid = await SendPortalAsync(
                    "stb", "handshake", Mac, remote: "203.0.113.11", cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
                }

                Assert.False(await database.KeyExistsAsync("fluxy:publicapi:window:203.0.113.11"));

                using (var invalid = await SendPortalAsync(
                    "stb", "handshake", "not-a-mac", remote: "203.0.113.12", cancellationToken: ct))
                {
                    Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
                }

                Assert.True(await database.KeyExistsAsync("fluxy:publicapi:window:203.0.113.12"));
            }

            // Missing User-Agent refusal when the installation requires it.
            using (var noAgent = await SendPortalAsync(
                "stb", "handshake", Mac, remote: "203.0.113.13", userAgent: null, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, noAgent.StatusCode);
                Assert.Equal(PortalNotFoundBody, await noAgent.Content.ReadAsStringAsync(ct));
            }
        }

        [Fact]
        public async Task NonProfileWithoutTokenAndUnknownActionResponsesAreFixed()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            using (var missing = await SendPortalAsync(
                "stb", "get_profile", Mac, cancellationToken: ct))
            {
                await AssertPortalTextAsync(missing, AuthFailedText, ct);
            }

            using (var malformed = await SendPortalAsync(
                "stb", "get_profile", Mac, "short", tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(malformed, AuthFailedText, ct);
            }

            using (var wrongMac = await SendPortalAsync(
                "stb", "get_profile", "not-a-mac", cancellationToken: ct))
            {
                await AssertPortalTextAsync(wrongMac, AuthFailedText, ct);
            }

            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            using (var unknown = await SendPortalAsync(
                "stb", "does_not_exist", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
                Assert.True(unknown.Headers.CacheControl?.NoStore ?? false);
                Assert.Equal(PortalNotFoundBody, await unknown.Content.ReadAsStringAsync(ct));
            }

            await CreateAdminAndSignInAsync();
            var rows = await ReadApiRequestFailuresAsync(Remote, ct);
            Assert.DoesNotContain(token, rows.GetRawText(), StringComparison.Ordinal);
            Assert.Contains(
                rows.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("reason").GetString() == "unknown_id");
        }

        [Fact]
        public async Task WrongTypeGetProfileAnnulsPendingTokenAndNeutral404sForProfiled()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            var category = await CreateCategoryAsync(Fluxy.Core.Content.Enums.ContentType.VideoStream, "News");
            await SetBouquetContentAsync(bouquet, Fluxy.Core.Content.Enums.ContentType.VideoStream, await CreateVideoStreamAsync(category, "News One"));
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            // Wrong type + get_profile is not a profile action: a pending token is annulled.
            var (pending, _) = await HandshakeAsync(Mac);
            using (var wrongTypePending = await SendPortalAsync(
                "vod", "get_profile", Mac, pending, tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(wrongTypePending, AuthFailedText, ct);
            }

            Assert.Null(await ReadRedisHashFieldAsync(Mac, "hash"));

            // A profiled token gets the neutral 404 envelope for wrong/missing type profile calls
            // instead of entering the profile branch.
            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            using (var wrongType = await SendPortalAsync(
                "vod", "get_profile", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, wrongType.StatusCode);
                Assert.True(wrongType.Headers.CacheControl?.NoStore ?? false);
                Assert.Equal(PortalNotFoundBody, await wrongType.Content.ReadAsStringAsync(ct));
            }

            using (var missingType = await SendPortalAsync(
                string.Empty, "get_profile", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, missingType.StatusCode);
                Assert.Equal(PortalNotFoundBody, await missingType.Content.ReadAsStringAsync(ct));
            }

            await CreateAdminAndSignInAsync();
            var rows = await ReadApiRequestFailuresAsync(Remote, ct);
            Assert.True(
                rows.GetProperty("items").EnumerateArray().Count(
                    item => item.GetProperty("reason").GetString() == "unknown_id") >= 2);
        }

        [Fact]
        public async Task ProfiledDeniedOrUnknownRequestsDoNotRefreshTtl()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            var category = await CreateCategoryAsync(Fluxy.Core.Content.Enums.ContentType.VideoStream, "News");
            await SetBouquetContentAsync(bouquet, Fluxy.Core.Content.Enums.ContentType.VideoStream, await CreateVideoStreamAsync(category, "News One"));
            await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            var key = "fluxy:portal:session:" + Mac;
            using var redis = await ConnectRedisAsync();
            var database = redis.GetDatabase();

            await database.KeyExpireAsync(key, TimeSpan.FromSeconds(120));

            using (var unknown = await SendPortalAsync(
                "stb", "does_not_exist", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            }

            Assert.True(await database.KeyExistsAsync(key));
            Assert.True(await database.KeyTimeToLiveAsync(key) <= TimeSpan.FromSeconds(120));

            await ExecuteSqlAsync(
                "update subscriptions set expire_at = now() - interval '1 day' where mag_mac = @mac",
                ct,
                ("@mac", Mac));

            using (var expired = await SendPortalAsync(
                "itv", "get_all_channels", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(expired, AccessDeniedText, ct);
            }

            Assert.True(await database.KeyExistsAsync(key));
            Assert.True(await database.KeyTimeToLiveAsync(key) <= TimeSpan.FromSeconds(120));

            // A successful handled action refreshes the sliding TTL again.
            await ExecuteSqlAsync(
                "update subscriptions set expire_at = now() + interval '30 days' where mag_mac = @mac",
                ct,
                ("@mac", Mac));

            using (var modules = await SendPortalAsync(
                "stb", "get_modules", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                Assert.Equal(HttpStatusCode.OK, modules.StatusCode);
            }

            Assert.True(await database.KeyTimeToLiveAsync(key) > TimeSpan.FromMinutes(60));
        }

        [Fact]
        public async Task DeletedAndRecreatedSubscriptionWithSameMacCannotReuseOldToken()
        {
            var ct = TestContext.Current.CancellationToken;
            var bouquet = await CreateBouquetAsync("All");
            var category = await CreateCategoryAsync(Fluxy.Core.Content.Enums.ContentType.VideoStream, "News");
            await SetBouquetContentAsync(bouquet, Fluxy.Core.Content.Enums.ContentType.VideoStream, await CreateVideoStreamAsync(category, "News One"));
            var oldId = await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);

            var (token, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, token, tokenAsBearer: true);

            await ExecuteSqlAsync(
                "delete from subscriptions where id = @id",
                ct,
                ("@id", oldId));

            var newId = await SeedPortalSubscriptionAsync(Mac, NewPlaylistId(), [bouquet]);
            Assert.NotEqual(oldId, newId);

            // The old token was bound to the deleted subscription id, so it cannot authenticate
            // against the recreated same-MAC row.
            using (var oldProfile = await SendPortalAsync(
                "stb", "get_profile", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(oldProfile, AuthFailedText, ct);
            }

            using (var oldChannels = await SendPortalAsync(
                "itv", "get_all_channels", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(oldChannels, AuthFailedText, ct);
            }

            // A fresh handshake for the new subscription works and invalidates the old token.
            var (newToken, _) = await HandshakeAsync(Mac);
            await ProfileAsync(Mac, newToken, tokenAsBearer: true);

            using (var oldAgain = await SendPortalAsync(
                "stb", "get_modules", Mac, token, tokenAsBearer: true, cancellationToken: ct))
            {
                await AssertPortalTextAsync(oldAgain, AuthFailedText, ct);
            }
        }
    }
}
