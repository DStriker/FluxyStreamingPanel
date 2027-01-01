using System.Net;
using Fluxy.Core.Content.Commands;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Content.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Settings.Utils;
using Fluxy.Core.Users.Utils;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.PlayerApi;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Fluxy.IntegrationTests.Playlist
{
    /// <summary>
    /// Shared helpers for the public playlist integration suites: seeding bouquets with explicit
    /// positions, content with sentinel sources/restream metadata, plan capabilities, plan-less
    /// capabilities, sending playlist requests with a chosen host/scheme/forwarded headers and
    /// inspecting the playlist Redis keys.
    /// </summary>
    public abstract class PlaylistIntegrationTestBase : PlayerApiIntegrationTestBase
    {
        protected const string PlaylistNotFoundBody =
            "{\"code\":\"playlist_not_found\",\"message\":\"There is no playlist for this request.\"}";

        protected const string SourceSentinel = "SENTINEL_SOURCE";
        protected const string RestreamSentinel = "SENTINEL_RESTREAM";
        protected const string ActiveSourceSentinel = "SENTINEL_ACTIVE_SOURCE";
        protected const string Enigma2SidSentinel = "SENTINEL_ENIGMA2";

        protected PlaylistIntegrationTestBase(FluxyFixture fixture)
            : base(fixture)
        {
        }

        protected async Task<Guid> CreateBouquetWithOrderAsync(string name, int sortOrder)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var bouquets = scope.ServiceProvider.GetRequiredService<IBouquetRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await bouquets.AddAsync(new NewBouquet { Name = name }, sortOrder, ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreatePlanWithCapabilitiesAsync(
            string name,
            IReadOnlyList<Guid> bouquetIds,
            bool supportsM3u = true,
            bool supportsEnigma2 = true,
            bool supportsMag = true,
            bool outputMpegTs = true,
            bool outputHls = true)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var plans = scope.ServiceProvider.GetRequiredService<ITariffPlanRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await plans.AddAsync(
                new NewTariffPlan
                {
                    Name = name,
                    IsTrial = false,
                    Cost = 0,
                    DurationValue = 1,
                    DurationUnit = TariffPlanDurationUnit.Months,
                    SupportsM3u = supportsM3u,
                    SupportsMag = supportsMag,
                    SupportsEnigma2 = supportsEnigma2,
                    OutputMpegTs = outputMpegTs,
                    OutputHls = outputHls,
                    StrictStbDeviceId = false,
                    AllowRestream = false,
                    MaxConnections = 2,
                    AllowMultipleCountries = true
                },
                [BaseUserGroups.Clients],
                bouquetIds,
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> SeedPlaylistSubscriptionAsync(
            string playlistId,
            IReadOnlyList<Guid> bouquetIds,
            SubscriptionOutputFormat outputFormats = SubscriptionOutputFormat.MpegTs,
            Guid? tariffPlanId = null,
            string? enigma2Mac = null,
            DateTimeOffset? expireAt = null,
            IReadOnlyList<string>? ipWhitelist = null,
            IReadOnlyList<string>? userAgentWhitelist = null)
        {
            var ct = TestContext.Current.CancellationToken;
            var id = await SeedSubscriptionWithBouquetsAsync(
                playlistId,
                bouquetIds,
                expireAt: expireAt,
                outputFormats: outputFormats,
                tariffPlanId: tariffPlanId,
                ipWhitelist: ipWhitelist,
                userAgentWhitelist: userAgentWhitelist);

            if (enigma2Mac is not null)
            {
                await ExecuteSqlAsync(
                    "update subscriptions set enigma2_mac = @mac where id = @id",
                    ct,
                    ("@mac", enigma2Mac),
                    ("@id", id));
            }

            return id;
        }

        protected async Task<Guid> CreateVideoAsync(
            Guid categoryId,
            string name,
            VideoStreamType type = VideoStreamType.Permanent,
            VideoStreamStatus status = VideoStreamStatus.Running,
            IReadOnlyList<string>? sources = null,
            string? logoUrl = null,
            Guid? epgSourceId = null,
            string? epgChannelKey = null,
            string? enigma2Sid = Enigma2SidSentinel)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await streams.AddAsync(
                new VideoStreamWrite
                {
                    Name = name,
                    Type = type,
                    Status = status,
                    CategoryId = categoryId,
                    LogoUrl = logoUrl,
                    Enigma2Sid = enigma2Sid,
                    DelayMinutes = 5,
                    ArchiveDays = 0,
                    EpgSourceId = epgSourceId,
                    EpgChannelKey = epgChannelKey,
                    RestreamUserAgent = RestreamSentinel + "_UA",
                    RestreamProxy = "http://" + RestreamSentinel + "_PROXY.test",
                    RestreamCookies = RestreamSentinel + "_COOKIES",
                    RestreamHeaders = RestreamSentinel + "_HEADERS",
                    VodItems = [],
                    Sources = sources ?? ["http://" + SourceSentinel + ".test/video"],
                    Files = []
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreateAudioAsync(
            Guid categoryId,
            string name,
            AudioStreamType type = AudioStreamType.OnDemand,
            AudioStreamStatus status = AudioStreamStatus.Running,
            IReadOnlyList<string>? sources = null,
            string? logoUrl = null,
            string? enigma2Sid = Enigma2SidSentinel)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IAudioStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await streams.AddAsync(
                new AudioStreamWrite
                {
                    Name = name,
                    Type = type,
                    Status = status,
                    CategoryId = categoryId,
                    LogoUrl = logoUrl,
                    Enigma2Sid = enigma2Sid,
                    RestreamUserAgent = RestreamSentinel + "_UA",
                    RestreamProxy = "http://" + RestreamSentinel + "_PROXY.test",
                    RestreamCookies = RestreamSentinel + "_COOKIES",
                    RestreamHeaders = RestreamSentinel + "_HEADERS",
                    Sources = sources ?? ["http://" + SourceSentinel + ".test/audio"]
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task SetActiveSourceSentinelAsync(Guid videoStreamId)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            await TestDataSeeder.SetActiveSourceAsync(connection, videoStreamId, ActiveSourceSentinel, ct);
        }

        protected async Task PatchEnigma2BouquetNameAsync(string enigma2BouquetName)
            => await PatchPlaylistSettingsAsync(
                ApplicationSettingsDefaults.ServiceName,
                enigma2BouquetName);

        protected async Task PatchServiceNameAsync(string serviceName, bool createAdmin = true)
            => await PatchPlaylistSettingsAsync(
                serviceName,
                ApplicationSettingsDefaults.Enigma2BouquetName,
                createAdmin);

        protected async Task PatchPlaylistSettingsAsync(
            string serviceName,
            string enigma2BouquetName,
            bool createAdmin = true)
        {
            if (createAdmin)
            {
                await CreateAdminAndSignInAsync();
            }

            var body = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["serviceName"] = serviceName,
                ["defaultTimeZone"] = ApplicationSettingsDefaults.DefaultTimeZone,
                ["enigma2BouquetName"] = enigma2BouquetName,
                ["recaptchaSiteKey"] = string.Empty,
                ["enableTrials"] = ApplicationSettingsDefaults.EnableTrials,
                ["publicApiFloodLimit"] = ApplicationSettingsDefaults.PublicApiFloodLimit,
                ["publicApiFloodWhitelist"] = Array.Empty<string>(),
                ["requireUserAgent"] = ApplicationSettingsDefaults.RequireUserAgent,
                ["retentionUserLogs"] = ApplicationSettingsDefaults.RetentionUserLogs,
                ["retentionCreditLogs"] = ApplicationSettingsDefaults.RetentionCreditLogs,
                ["retentionConnectionLogs"] = ApplicationSettingsDefaults.RetentionConnectionLogs,
                ["retentionApiRequestFailures"] = ApplicationSettingsDefaults.RetentionApiRequestFailures,
                ["retentionStreamProblems"] = ApplicationSettingsDefaults.RetentionStreamProblems,
                ["retentionMagEvents"] = ApplicationSettingsDefaults.RetentionMagEvents,
                ["backupEnabled"] = ApplicationSettingsDefaults.BackupEnabled,
                ["backupPeriod"] = "daily",
                ["backupRotationCount"] = ApplicationSettingsDefaults.BackupRotationCount,
                ["fallbackStreamDownUrl"] = ApplicationSettingsDefaults.FallbackStreamDownUrl,
                ["fallbackUserBannedUrl"] = ApplicationSettingsDefaults.FallbackUserBannedUrl,
                ["fallbackUserExpiredUrl"] = ApplicationSettingsDefaults.FallbackUserExpiredUrl,
                ["fallbackMaxConnectionsUrl"] = ApplicationSettingsDefaults.FallbackMaxConnectionsUrl
            };

            using var response = await PatchJsonAsync(
                "/admin/settings",
                body,
                await GetCsrfTokenAsync());

            await AssertCodeAsync(response, HttpStatusCode.OK, "settings_updated");
        }

        protected async Task<HttpResponseMessage> SendPlaylistAsync(
            string path,
            string remoteAddress,
            string? host = null,
            string scheme = "http",
            string? forwardedHost = null,
            string? forwardedProto = null,
            string? userAgent = "Mozilla/5.0 (Playlist)",
            HttpClient? client = null,
            CancellationToken cancellationToken = default)
        {
            var authority = host ?? "localhost";
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                new Uri($"{scheme}://{authority}{path}"));

            if (host is not null)
            {
                request.Headers.Host = host;
            }

            request.Headers.TryAddWithoutValidation(TestRemoteAddressStartupFilter.HeaderName, remoteAddress);

            if (forwardedHost is not null)
            {
                request.Headers.TryAddWithoutValidation("X-Forwarded-Host", forwardedHost);
            }

            if (forwardedProto is not null)
            {
                request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", forwardedProto);
            }

            if (userAgent is not null)
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            }

            return await (client ?? Client).SendAsync(request, cancellationToken);
        }

        protected async Task<string[]> PlaylistCacheKeysAsync()
        {
            await using var redis = await ConnectRedisAsync();
            var server = redis.GetServer(redis.GetEndPoints().First());
            var keys = server.Keys(pattern: "fluxy:playlist:v1:*").Select(key => key.ToString()).ToArray();

            return keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();
        }
    }
}
