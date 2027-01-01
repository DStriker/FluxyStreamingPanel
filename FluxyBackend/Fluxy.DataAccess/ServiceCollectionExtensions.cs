using Fluxy.Core.Archive.Repositories;
using Fluxy.Core.Authentication.Interfaces;
using Fluxy.Core.Authentication.Repositories;
using Fluxy.Core.Backups.Options;
using Fluxy.Core.Blacklists.Repositories;
using Fluxy.Core.Content.Repositories;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Playlists.Interfaces;
using Fluxy.Core.PlayerApi.Interfaces;
using Fluxy.Core.PlayerApi.Repositories;
using Fluxy.Core.Portal.Interfaces;
using Fluxy.Core.Portal.Repositories;
using Fluxy.Core.Playlists.Repositories;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.Requests.Repositories;
using Fluxy.Core.Security.Interfaces;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Servers.Interfaces;
using Fluxy.Core.Servers.Repositories;
using Fluxy.Core.Settings.Repositories;
using Fluxy.Core.Streaming.Repositories;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Tickets.Repositories;
using Fluxy.Core.Transcoding.Repositories;
using Fluxy.Core.Users.Repositories;
using Fluxy.Core.Vod.Repositories;
using Fluxy.DataAccess.Context;
using Fluxy.DataAccess.Infrastructure;
using Fluxy.DataAccess.Infrastructure.Backups;
using Fluxy.DataAccess.Infrastructure.Firewall;
using Fluxy.DataAccess.Infrastructure.GeoIp;
using Fluxy.DataAccess.Infrastructure.Redis;
using Fluxy.DataAccess.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Fluxy.DataAccess
{
    /// <summary>
    /// Registration helpers for the data access layer.
    /// Keeping them here means the API layer does not have to reference Npgsql,
    /// EF Core or StackExchange.Redis directly.
    /// </summary>
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Name of the connection string the data access layer reads.
        /// It resolves to the configuration key <c>ConnectionStrings:Postgres</c>.
        /// </summary>
        public const string PostgresConnectionName = "Postgres";

        /// <summary>
        /// Name of the connection string the redis registration reads.
        /// It resolves to the configuration key <c>ConnectionStrings:Redis</c>.
        /// </summary>
        public const string RedisConnectionName = "Redis";

        /// <summary>
        /// Configuration switch that decides whether a redis outage is fatal.
        /// </summary>
        /// <remarks>
        /// Redis holds the attempt counters and the identifiers of revoked sessions, and both
        /// consumers already degrade on their own when it is unreachable, so a missing server is
        /// a degraded installation rather than a broken one. The default therefore lets the
        /// application start. Setting the value to <c>true</c> turns a missing connection string
        /// into a startup error, which is only sensible when several instances have to agree on
        /// the counters.
        /// </remarks>
        public const string RedisRequiredConfigurationKey = "Redis:Required";

        /// <summary>
        /// Registers <see cref="FluxyDbContext"/> with the PostgreSQL provider.
        /// </summary>
        /// <param name="services">Service collection to register the context in.</param>
        /// <param name="configuration">
        /// Configuration that provides <c>ConnectionStrings:Postgres</c>. In this solution it
        /// comes from the compose <c>.env</c> file, which is loaded by the API at startup.
        /// </param>
        /// <returns>The same <paramref name="services"/> instance, for chaining.</returns>
        /// <exception cref="InvalidOperationException">
        /// The connection string is missing or empty. Failing here surfaces a broken
        /// configuration at startup instead of on the first query.
        /// </exception>
        public static IServiceCollection AddDataAccess(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            var connectionString = configuration.GetConnectionString(PostgresConnectionName);

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Connection string 'ConnectionStrings:{PostgresConnectionName}' is not configured. " +
                    "Provide it with user-secrets " +
                    "(\"dotnet user-secrets --project Fluxy.API set ConnectionStrings:Postgres \\\"Host=...\\\"\"), " +
                    "with an environment variable, or through the compose .env file, which has to contain " +
                    "POSTGRES_DB, POSTGRES_USER and POSTGRES_PASSWORD (see scripts\\init-secrets.ps1).");
            }

            services.AddDbContext<FluxyDbContext>(options => options.UseNpgsql(connectionString));

            // The repositories and the unit of work are scoped with the context they wrap: a
            // DbContext is not safe to share between requests, and the tracker that carries a
            // staged write from one repository call to the next belongs to one request only.
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
            services.AddScoped<IPendingChangeRepository, PendingChangeRepository>();
            services.AddScoped<ILoginGuardRepository, LoginGuardRepository>();
            services.AddScoped<IUserGroupRepository, UserGroupRepository>();
            services.AddScoped<IContentCategoryRepository, ContentCategoryRepository>();
            services.AddScoped<IVideoStreamRepository, VideoStreamRepository>();
            services.AddScoped<IAudioStreamRepository, AudioStreamRepository>();
            services.AddScoped<IVodRepository, VodRepository>();
            services.AddScoped<ISeriesRepository, SeriesRepository>();
            services.AddScoped<IEpisodeRepository, EpisodeRepository>();
            services.AddScoped<IEpgSourceRepository, EpgSourceRepository>();
            services.AddScoped<IEpgDataRepository, EpgDataRepository>();
            services.AddScoped<IBouquetRepository, BouquetRepository>();
            services.AddScoped<ITariffPlanRepository, TariffPlanRepository>();
            services.AddScoped<ISubscriptionRepository, SubscriptionRepository>();
            services.AddScoped<IConnectionLogRepository, ConnectionLogRepository>();
            services.AddScoped<ICreditLogRepository, CreditLogRepository>();
            services.AddScoped<IUserLogRepository, UserLogRepository>();
            services.AddScoped<IApiRequestFailureRepository, ApiRequestFailureRepository>();
            services.AddScoped<IStreamProblemRepository, StreamProblemRepository>();
            services.AddScoped<IMagEventRepository, MagEventRepository>();
            services.AddScoped<IBlacklistEntryRepository, BlacklistEntryRepository>();
            services.AddScoped<ITicketRepository, TicketRepository>();
            services.AddScoped<ITranscodingProfileRepository, TranscodingProfileRepository>();
            services.AddScoped<IServerRepository, ServerRepository>();
            services.AddScoped<IPlayerApiRepository, PlayerApiRepository>();
            services.AddScoped<IPlaylistRepository, PlaylistRepository>();
            services.AddScoped<IStreamingRepository, StreamingRepository>();
            services.AddScoped<IArchiveRecordingRepository, ArchiveRecordingRepository>();
            services.AddScoped<IApplicationSettingsRepository, ApplicationSettingsRepository>();
            services.AddScoped<IMagSettingsRepository, MagSettingsRepository>();
            services.AddScoped<IPortalContentRepository, PortalContentRepository>();
            services.AddScoped<IPortalFavoritesRepository, PortalFavoritesRepository>();
            services.AddScoped<IPortalDeviceSettingsRepository, PortalDeviceSettingsRepository>();

            // The mass source replacement reads and stages rows of four aggregates owned by
            // other repositories. It is a repository of its own rather than extra methods on
            // those four: the operation is one intent across all of them, and a caller that
            // asked any single owner for the other three would be reaching across an aggregate.
            services.AddScoped<ISourceReplacementRepository, SourceReplacementRepository>();
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddScoped<IDatabaseInitializer, DatabaseInitializer>();

            // The one thing in this layer that reaches outside the database: the dump and restore
            // tools, run inside the PostgreSQL container. Registered as a singleton because it
            // holds no state but a parsed user and database name, and because the service that
            // calls it is a singleton too. The options instance is registered by the composition
            // root, which is what resolves the directory against the content root.
            services.AddSingleton<IDatabaseBackupTool>(provider => new PostgresBackupTool(
                connectionString,
                provider.GetRequiredService<BackupsOptions>(),
                provider.GetRequiredService<ILogger<PostgresBackupTool>>()));

            return services;
        }

        /// <summary>
        /// Registers the shared redis connection and the stores that use it.
        /// </summary>
        /// <param name="services">Service collection to register the redis infrastructure in.</param>
        /// <param name="configuration">
        /// Configuration that provides <c>ConnectionStrings:Redis</c>. In this solution it is
        /// composed from the <c>REDIS_USER</c> and <c>REDIS_PASSWORD</c> secrets of the
        /// compose <c>.env</c> file.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The connection string is missing and <c>Redis:Required</c> is set to <c>true</c>.
        /// </exception>
        /// <remarks>
        /// The connection string is validated and parsed at startup, but the socket itself is
        /// not required to be open: <c>AbortOnConnectFail</c> is forced off, so a redis that is
        /// still starting, or not running at all, does not prevent the host from starting and
        /// does not throw from the constructor. The shared connection wrapper is registered in
        /// both configurations, so the stores resolve even when there is no connection string
        /// and degrade to process memory or fail-open instead of failing dependency injection.
        /// Consumers check availability through that wrapper, which keeps a registration request
        /// serving when redis is down.
        /// </remarks>
        public static IServiceCollection AddRedis(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            var connectionString = configuration.GetConnectionString(RedisConnectionName);

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                if (IsRequired(configuration))
                {
                    throw new InvalidOperationException(
                        $"Connection string 'ConnectionStrings:{RedisConnectionName}' is not " +
                        $"configured while '{RedisRequiredConfigurationKey}' is true. Provide it " +
                        "with user-secrets, with an environment variable, or through the compose " +
                        ".env file, which has to contain REDIS_USER and REDIS_PASSWORD (see " +
                        "scripts\\init-secrets.ps1).");
                }
            }
            else
            {
                ConfigurationOptions options;

                try
                {
                    options = ConfigurationOptions.Parse(connectionString);
                }
                catch (ArgumentException exception)
                {
                    throw new InvalidOperationException(
                        $"Connection string 'ConnectionStrings:{RedisConnectionName}' is malformed and " +
                        "could not be parsed by StackExchange.Redis.",
                        exception);
                }

                // A malformed value is always a configuration mistake worth stopping for, even
                // when redis is not required: a string that parses into nonsense would
                // otherwise fail later, per request, far from the setting that caused it.
                options.AbortOnConnectFail = false;

                services.AddSingleton<IConnectionMultiplexer>(
                    _ => ConnectionMultiplexer.Connect(options));
            }

            services.AddSingleton<RedisConnection>(provider => new RedisConnection(
                provider.GetService<IConnectionMultiplexer>(),
                provider.GetRequiredService<ILogger<RedisConnection>>()));

            services.AddSingleton<IAttemptThrottle, RedisAttemptThrottle>();
            services.AddSingleton<ITokenRevocationStore, RedisTokenRevocationStore>();

            // The dashboard's short-lived snapshot cache, beside the other two stores. Singleton
            // because the single-flight gate and the key it guards must be one instance for every
            // request - a scoped cache would be a cache per request and would never hit.
            services.AddSingleton<IServerStatsCache, RedisServerStatsCache>();

            // The public guide cache follows the same single-flight pattern: singleton because
            // the gate and the TTL belong to every request, not to one scope, and registered here
            // beside the other redis stores.
            services.AddSingleton<IEpgGuideCache, RedisEpgGuideCache>();

            // The public-API sliding 60-second window store: singleton for the same reason as the
            // other stores, because the connection and its keys describe every request.
            services.AddSingleton<IPublicApiWindowStore, RedisPublicApiWindowStore>();

            // The Player API response cache follows the guide cache's fail-open single-flight
            // pattern: singleton because the gate and the Redis connection belong to every request.
            services.AddSingleton<IPlayerApiCache, RedisPlayerApiCache>();

            // The playlist response cache follows the same fail-open single-flight pattern:
            // singleton because the gate and the Redis connection belong to every request.
            services.AddSingleton<IPlaylistCache, RedisPlaylistCache>();

            // The Stalker portal per-MAC session store: singleton beside the other Redis stores
            // because one connection and one key space describe every request.
            services.AddSingleton<IPortalSessionStore, RedisPortalSessionStore>();

            return services;
        }

        /// <summary>
        /// Registers the OS host-firewall adapter for the public-API IP blacklist.
        /// </summary>
        /// <param name="services">Service collection to register the adapter in.</param>
        /// <remarks>
        /// There is no production no-op: Linux uses iptables/ip6tables and Windows uses
        /// PowerShell firewall cmdlets. Tests replace <see cref="IFirewallBlocker"/> with an
        /// in-memory recording fake; a deployment without host privileges still keeps database
        /// blocking and reports the firewall failure as observable.
        /// </remarks>
        public static IServiceCollection AddFirewall(this IServiceCollection services)
        {
            if (OperatingSystem.IsWindows())
            {
                services.AddSingleton<IFirewallBlocker, WindowsFirewallBlocker>();
            }
            else
            {
                services.AddSingleton<IFirewallBlocker, LinuxFirewallBlocker>();
            }

            return services;
        }

        /// <summary>
        /// Registers the reader of the local MaxMind databases.
        /// </summary>
        /// <param name="services">Service collection to register the resolver in.</param>
        /// <param name="configuration">
        /// Configuration that provides the <c>GeoIp</c> section with the paths of the city and
        /// the ASN database.
        /// </param>
        /// <returns>The same <paramref name="services"/> instance, for chaining.</returns>
        /// <remarks>
        /// The databases are opened on first use rather than at startup, so an installation
        /// without the files still starts: the resolver answers "unknown" for every address and
        /// the guard refuses the accounts that asked to be protected. Nothing here throws for a
        /// missing file, because a host without the files is a configuration it is allowed to
        /// have.
        /// </remarks>
        public static IServiceCollection AddGeoIp(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            services.Configure<GeoIpOptions>(configuration.GetSection(GeoIpOptions.SectionName));

            // The readers are opened once and shared between requests. They are safe to share,
            // and holding them in a scope would reopen the files per request.
            services.AddSingleton<IGeoIpResolver, MaxMindGeoIpResolver>();

            return services;
        }

        /// <summary>
        /// Whether redis has been declared mandatory. Read by hand rather than through
        /// <c>GetValue&lt;bool&gt;</c> so the data access layer keeps its single configuration
        /// dependency instead of gaining the binder package for one flag.
        /// </summary>
        private static bool IsRequired(IConfiguration configuration)
            => bool.TryParse(configuration[RedisRequiredConfigurationKey], out var required)
                && required;
    }
}
