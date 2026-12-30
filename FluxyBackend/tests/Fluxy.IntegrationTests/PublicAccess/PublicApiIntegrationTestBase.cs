using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fluxy.Core.Blacklists.Commands;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.Blacklists.Models;
using Fluxy.Core.Blacklists.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Settings.Utils;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Fluxy.IntegrationTests.PublicAccess
{
    /// <summary>
    /// Shared helpers for the public-API guard and lifecycle integration suites: seeding a
    /// subscription, planting blacklist rows, setting the installation's public-API settings and
    /// sending a request with a declared socket peer / forwarded / user-agent header.
    /// </summary>
    public abstract class PublicApiIntegrationTestBase : IntegrationTestBase
    {
        protected const string EpgNotFoundBody =
            "{\"code\":\"epg_not_found\",\"message\":\"There is no programme guide for this playlist.\"}";

        protected PublicApiIntegrationTestBase(FluxyFixture fixture)
            : base(fixture)
        {
        }

        protected static string NewPlaylistId() => Guid.NewGuid().ToString("N");

        protected async Task<Guid> SeedSubscriptionAsync(
            IServiceProvider services,
            string playlistId,
            CancellationToken cancellationToken,
            DateTimeOffset? expireAt = null,
            bool isCountryLock = false,
            bool isIspLock = false,
            bool isStbLock = false,
            IReadOnlyList<string>? ipWhitelist = null,
            IReadOnlyList<string>? userAgentWhitelist = null,
            Guid? tariffPlanId = null,
            string? magMac = null,
            string? playToken = null)
        {
            var ownerId = await TestDataSeeder.CreateUserAsync(
                services,
                "owner-" + playlistId[..12],
                "Password1",
                UserRole.Client,
                cancellationToken: cancellationToken);

            var id = await TestDataSeeder.CreateSubscriptionAsync(
                services,
                ownerId,
                ownerId,
                cancellationToken,
                expireAt: expireAt,
                ipWhitelist: ipWhitelist,
                userAgentWhitelist: userAgentWhitelist,
                isIspLock: isIspLock,
                isCountryLock: isCountryLock,
                isStbLock: isStbLock,
                tariffPlanId: tariffPlanId,
                playlistId: playlistId,
                magMac: magMac);

            if (playToken is not null)
            {
                await ExecuteSqlAsync(
                    "update subscriptions set play_token = @token where id = @id",
                    cancellationToken,
                    ("@token", playToken),
                    ("@id", id));
            }

            return id;
        }

        protected async Task<Guid> AddBlacklistEntryAsync(
            IServiceProvider services,
            BlacklistType type,
            string value,
            DateTimeOffset? expiresAt = null,
            bool isAuto = false,
            CancellationToken cancellationToken = default)
        {
            var entries = services.GetRequiredService<IBlacklistEntryRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var id = await entries.AddAsync(
                type,
                new BlacklistEntryWrite
                {
                    Value = value,
                    Note = null,
                    ExpiresAt = expiresAt,
                    IsAuto = isAuto
                },
                cancellationToken);

            await unitOfWork.SaveChangesAsync(cancellationToken);

            return id;
        }

        protected async Task<IReadOnlyList<BlacklistEntry>> ListBlacklistEntriesAsync(
            IServiceProvider services,
            BlacklistType type,
            CancellationToken cancellationToken)
        {
            if (type is BlacklistType.Ip)
            {
                return await services
                    .GetRequiredService<IBlacklistEntryRepository>()
                    .ListIpEntriesAsync(cancellationToken);
            }

            var page = await services
                .GetRequiredService<IBlacklistEntryRepository>()
                .GetPageAsync(
                    type,
                    1,
                    1000,
                    search: null,
                    BlacklistSortField.CreatedAt,
                    BlacklistSortOrder.Descending,
                    cancellationToken);

            return page.Items.Select(item => new BlacklistEntry
            {
                Id = item.Id,
                Type = item.Type,
                Value = item.Value,
                BlockedAttempts = item.BlockedAttempts,
                Note = item.Note,
                ExpiresAt = item.ExpiresAt,
                IsAuto = item.IsAuto,
                CreatedAt = item.CreatedAt,
                UpdatedAt = item.CreatedAt
            }).ToList();
        }

        protected async Task<HttpResponseMessage> SendPublicAsync(
            string path,
            string remoteAddress,
            string? forwardedFor = null,
            string? userAgent = null,
            CancellationToken cancellationToken = default)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.TryAddWithoutValidation(
                TestRemoteAddressStartupFilter.HeaderName,
                remoteAddress);

            if (forwardedFor is not null)
            {
                request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
            }

            if (userAgent is not null)
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            }

            return await Client.SendAsync(request, cancellationToken);
        }

        protected async Task SetPublicApiSettingsAsync(
            int floodLimit,
            bool requireUserAgent = false,
            IReadOnlyList<string>? whitelist = null)
        {
            await CreateAdminAndSignInAsync();

            var body = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["serviceName"] = ApplicationSettingsDefaults.ServiceName,
                ["defaultTimeZone"] = ApplicationSettingsDefaults.DefaultTimeZone,
                ["enigma2BouquetName"] = ApplicationSettingsDefaults.Enigma2BouquetName,
                ["recaptchaSiteKey"] = string.Empty,
                ["enableTrials"] = ApplicationSettingsDefaults.EnableTrials,
                ["publicApiFloodLimit"] = floodLimit,
                ["publicApiFloodWhitelist"] = whitelist ?? [],
                ["requireUserAgent"] = requireUserAgent,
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

        protected async Task<JsonElement> ReadApiRequestFailuresAsync(
            string ip,
            CancellationToken cancellationToken)
        {
            using var response = await Client.GetAsync(
                $"/admin/api-request-failures?ip={Uri.EscapeDataString(ip)}&sortBy=createdAt&sortOrder=asc",
                cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadJsonAsync(response);

            return body.RootElement.Clone();
        }

        protected async Task ExecuteSqlAsync(
            string sql,
            CancellationToken cancellationToken,
            params (string Name, object? Value)[] parameters)
        {
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(sql, connection);

            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        protected async Task<T?> ExecuteScalarAsync<T>(
            string sql,
            CancellationToken cancellationToken,
            params (string Name, object? Value)[] parameters)
        {
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(sql, connection);

            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            var result = await command.ExecuteScalarAsync(cancellationToken);

            return result is null or DBNull ? default : (T)result;
        }

        protected async Task<(string? CountryPin, string? IspPin)> ReadPinsAsync(
            Guid subscriptionId,
            CancellationToken cancellationToken)
        {
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(
                "select pinned_country_code, pinned_isp from subscriptions where id = @id",
                connection);

            command.Parameters.AddWithValue("@id", subscriptionId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            Assert.True(await reader.ReadAsync(cancellationToken));

            return (
                reader.IsDBNull(0) ? null : reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetString(1));
        }

        protected async Task<FluxyApiFactory> CreateFactoryAsync(
            IReadOnlyDictionary<string, string?>? extraSettings = null,
            string? redisConnectionString = null)
            => new(
                Fixture.PostgresConnectionString,
                redisConnectionString ?? Fixture.RedisConnectionString,
                Fixture.Email,
                Fixture.Recaptcha,
                Fixture.GeoIp,
                Fixture.Clock,
                extraSettings: extraSettings);

        protected static HttpClient CreateFactoryClient(FluxyApiFactory factory)
            => factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true
            });

        protected static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonDocument.Parse(text);
        }
    }
}
