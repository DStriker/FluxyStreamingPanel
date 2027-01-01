using System.Net;
using System.Text;
using System.Text.Json;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Portal.Interfaces;
using Fluxy.Core.PublicAccess.Options;
using Fluxy.Core.Settings.Utils;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.PlayerApi;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Portal
{
    /// <summary>
    /// Shared helpers for the portal integration suites: seeding portal subscriptions, sending
    /// /portal requests with query/cookie/Bearer credentials, reading the <c>js</c> envelope and
    /// admin MAG settings/events.
    /// </summary>
    public abstract class PortalIntegrationTestBase : PlayerApiIntegrationTestBase
    {
        protected const string Remote = "203.0.113.5";
        protected const string DefaultUserAgent = "Mozilla/5.0 (MAG254)";
        protected const string AuthFailedText = "Authorization failed.";
        protected const string AccessDeniedText = "Access denied.";

        protected const string PortalNotFoundBody =
            "{\"code\":\"portal_not_found\",\"message\":\"The requested portal resource was not found.\"}";

        protected PortalIntegrationTestBase(FluxyFixture fixture)
            : base(fixture)
        {
        }

        protected async Task<Guid> SeedPortalSubscriptionAsync(
            string mac,
            string playlistId,
            IReadOnlyList<Guid> bouquetIds,
            DateTimeOffset? expireAt = null,
            bool isTrial = false,
            Guid? tariffPlanId = null,
            bool isStbLock = false,
            string? stbDeviceId = null,
            IReadOnlyList<string>? ipWhitelist = null,
            IReadOnlyList<string>? userAgentWhitelist = null,
            bool isCountryLock = false,
            bool isIspLock = false,
            string? ownerName = null)
        {
            var ct = TestContext.Current.CancellationToken;
            var id = await SeedSubscriptionWithBouquetsAsync(
                playlistId,
                bouquetIds,
                expireAt: expireAt,
                isTrial: isTrial,
                tariffPlanId: tariffPlanId,
                ipWhitelist: ipWhitelist,
                userAgentWhitelist: userAgentWhitelist,
                isCountryLock: isCountryLock,
                isIspLock: isIspLock,
                isStbLock: isStbLock);

            if (ownerName is not null)
            {
                // Owner naming is only used for failure-row attribution; no dedicated column.
            }

            await ExecuteSqlAsync(
                "update subscriptions set mag_mac = @mac, stb_device_id = @stb where id = @id",
                ct,
                ("@mac", mac),
                ("@stb", stbDeviceId),
                ("@id", id));

            return id;
        }

        protected async Task<HttpResponseMessage> SendPortalAsync(
            string type,
            string action,
            string? mac = null,
            string? token = null,
            string? extraQuery = null,
            bool macAsCookie = false,
            bool tokenAsCookie = false,
            bool tokenAsBearer = false,
            string? deviceId = null,
            string? sn = null,
            string remote = Remote,
            string? userAgent = DefaultUserAgent,
            string? host = null,
            HttpClient? client = null,
            CancellationToken cancellationToken = default)
        {
            var query = new List<string>
            {
                "type=" + Uri.EscapeDataString(type),
                "action=" + Uri.EscapeDataString(action)
            };

            if (mac is not null && !macAsCookie)
            {
                query.Add("mac=" + Uri.EscapeDataString(mac));
            }

            if (deviceId is not null)
            {
                query.Add("device_id=" + Uri.EscapeDataString(deviceId));
            }

            if (sn is not null)
            {
                query.Add("sn=" + Uri.EscapeDataString(sn));
            }

            if (!string.IsNullOrEmpty(extraQuery))
            {
                query.Add(extraQuery);
            }

            var path = "/portal?" + string.Join('&', query);
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.TryAddWithoutValidation(
                TestRemoteAddressStartupFilter.HeaderName,
                remote);

            if (userAgent is not null)
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            }

            if (host is not null)
            {
                request.Headers.Host = host;
            }

            var cookies = new List<string>();

            if (mac is not null && macAsCookie)
            {
                cookies.Add("mac=" + Uri.EscapeDataString(mac));
            }

            if (token is not null && tokenAsCookie)
            {
                cookies.Add("token=" + token);
            }

            if (cookies.Count > 0)
            {
                request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookies));
            }

            if (token is not null && tokenAsBearer)
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            }

            return await (client ?? Client).SendAsync(request, cancellationToken);
        }

        protected async Task<(string Token, string Random)> HandshakeAsync(
            string mac,
            bool macAsCookie = false,
            string remote = Remote,
            string? userAgent = DefaultUserAgent,
            HttpClient? client = null)
        {
            var ct = TestContext.Current.CancellationToken;
            using var response = await SendPortalAsync(
                "stb",
                "handshake",
                mac,
                macAsCookie: macAsCookie,
                remote: remote,
                userAgent: userAgent,
                client: client,
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

            using var document = await ReadJsonAsync(response);
            var js = document.RootElement.GetProperty("js");
            var token = js.GetProperty("token").GetString()!;
            var random = js.GetProperty("random").GetString()!;

            Assert.True(token.Length >= 64);
            Assert.Matches("^[0-9a-f]{64}$", token);
            Assert.Matches("^[0-9a-f]{32}$", random);
            Assert.Equal(0, js.GetProperty("not_valid").GetInt32());

            return (token, random);
        }

        protected async Task<string> ProfileAsync(
            string mac,
            string token,
            string? deviceId = null,
            string? sn = null,
            bool tokenAsBearer = false,
            bool tokenAsCookie = false,
            bool macAsCookie = false,
            string? removeToken = null,
            string? providedToken = null,
            string remote = Remote,
            string? userAgent = DefaultUserAgent,
            HttpClient? client = null)
        {
            var ct = TestContext.Current.CancellationToken;
            using var response = await SendPortalAsync(
                "stb",
                "get_profile",
                mac,
                providedToken ?? token,
                macAsCookie: macAsCookie,
                tokenAsCookie: tokenAsCookie,
                tokenAsBearer: tokenAsBearer,
                deviceId: deviceId,
                sn: sn,
                remote: remote,
                userAgent: userAgent,
                client: client,
                cancellationToken: ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

            using var document = await ReadJsonAsync(response);
            var js = document.RootElement.GetProperty("js");

            return js.GetRawText();
        }

        protected async Task<JsonElement> PortalJsAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken = default)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(text);
            Assert.True(document.RootElement.TryGetProperty("js", out var js), text);
            return js.Clone();
        }

        protected async Task AssertPortalTextAsync(
            HttpResponseMessage response,
            string expectedBody,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoStore ?? false);
            Assert.Equal(expectedBody, await response.Content.ReadAsStringAsync(cancellationToken));
        }

        protected async Task SetMagSettingsAsync(params (string Key, object? Value)[] overrides)
        {
            await CreateAdminAndSignInAsync();

            var body = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["showAllCategories"] = true,
                ["strictSecurity"] = true,
                ["showChannelLogos"] = true,
                ["showPreviewLogos"] = true,
                ["defaultContainer"] = "mpeg-ts",
                ["defaultTheme"] = "default",
                ["recordingMaxLengthMinutes"] = 180,
                ["maxLocalRecordings"] = 10,
                ["playbackLimit"] = 3,
                ["allowedStbTypes"] = StbTypeCatalog.All,
                ["allowedRecordingStbTypes"] = new[] { "MAG255", "MAG256", "MAG257" }
            };

            foreach (var (key, value) in overrides)
            {
                body[key] = value;
            }

            using var response = await PatchJsonAsync(
                "/admin/mag-settings",
                body,
                await GetCsrfTokenAsync());

            await AssertCodeAsync(response, HttpStatusCode.OK, "mag_settings_updated");
        }

        protected async Task<Guid> SendMagEventAsync(
            Guid subscriptionId,
            string eventName,
            string? message = null,
            bool? needConfirm = null,
            bool? rebootAfterOk = null)
        {
            var body = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["subscriptionId"] = subscriptionId.ToString(),
                ["event"] = eventName
            };

            if (message is not null)
            {
                body["message"] = message;
            }

            if (needConfirm is not null)
            {
                body["needConfirm"] = needConfirm;
            }

            if (rebootAfterOk is not null)
            {
                body["rebootAfterOk"] = rebootAfterOk;
            }

            using var response = await PostJsonAsync(
                "/admin/mag-events",
                body,
                await GetCsrfTokenAsync());

            await AssertCodeAsync(response, HttpStatusCode.Created, "mag_event_sent");

            return Guid.Parse(IdFromLocation(response));
        }

        protected async Task<string?> ReadPlayTokenAsync(Guid subscriptionId)
        {
            var ct = TestContext.Current.CancellationToken;
            return await ExecuteScalarAsync<string>(
                "select play_token from subscriptions where id = @id",
                ct,
                ("@id", subscriptionId));
        }

        protected async Task<string?> ReadRedisHashFieldAsync(string mac, string field)
        {
            using var redis = await ConnectRedisAsync();
            var value = await redis.GetDatabase().HashGetAsync(
                "fluxy:portal:session:" + mac,
                field);

            return value.IsNullOrEmpty ? null : value.ToString();
        }

        protected static string GuidOf(JsonElement element, string property)
            => element.GetProperty(property).GetString()!;
    }
}
