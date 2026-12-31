using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.IntegrationTests.Infrastructure.Fakes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Respawn;
using Respawn.Graph;
using StackExchange.Redis;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace Fluxy.IntegrationTests.Infrastructure
{
    /// <summary>
    /// One pair of containers and one host for the whole integration collection, reset between
    /// tests. xUnit runs the tests of a collection sequentially, so the shared database is never
    /// observed from two tests at once.
    /// </summary>
    public sealed class FluxyFixture : IAsyncLifetime
    {
        private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.6")
            .WithDatabase("fluxy_tests")
            .WithUsername("fluxy")
            .WithPassword("fluxy-tests-password")
            .Build();

        private readonly RedisContainer _redis = new RedisBuilder("redis:8.6").Build();

        private Respawner _respawner = null!;
        private IConnectionMultiplexer _redisConnection = null!;
        private string _backupDirectory = null!;

        public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

        public RecordingEmailSender Email { get; } = new();

        public FakeRecaptchaValidator Recaptcha { get; } = new();

        public FakeGeoIpResolver GeoIp { get; } = new();

        /// <summary>The tool the backup endpoint calls - a fake, never Docker.</summary>
        public FakeDatabaseBackupTool BackupTool { get; } = new();

        /// <summary>The directory the backup endpoint writes into, fresh for the run.</summary>
        public string BackupDirectory => _backupDirectory;

        public FluxyApiFactory Factory { get; private set; } = null!;

        public string PostgresConnectionString => _postgres.GetConnectionString();

        public string RedisConnectionString => _redis.GetConnectionString();

        public async ValueTask InitializeAsync()
        {
            await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());

            _backupDirectory = Path.Combine(
                Path.GetTempPath(),
                "fluxy-backups-tests-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(_backupDirectory);

            Factory = new FluxyApiFactory(
                PostgresConnectionString,
                RedisConnectionString,
                Email,
                Recaptcha,
                GeoIp,
                Clock,
                backupTool: BackupTool,
                backupDirectory: BackupDirectory);

            // Creating a client is what starts the host. The program's own seeder may or may not
            // have run by the time the factory returns, so the schema is checked explicitly below.
            using (Factory.CreateClient())
            {
            }

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider
                    .GetRequiredService<IDatabaseInitializer>()
                    .MigrateAsync();

                await TestDataSeeder.EnsureBaseGroupsAsync(scope.ServiceProvider);
            }

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                await TestDataSeeder.EnsureMainServerAsync(scope.ServiceProvider);
            }

            await using (var connection = new NpgsqlConnection(PostgresConnectionString))
            {
                await connection.OpenAsync();

                _respawner = await Respawner.CreateAsync(
                    connection,
                    new RespawnerOptions
                    {
                        DbAdapter = DbAdapter.Postgres,
                        TablesToIgnore = [new Table("public", "__EFMigrationsHistory")]
                    });
            }

            _redisConnection = await ConnectionMultiplexer.ConnectAsync(RedisOptions());
        }

        public async Task ResetAsync()
        {
            Email.Clear();
            GeoIp.Clear();
            Recaptcha.Outcome = Fluxy.Core.Security.Enums.RecaptchaValidationOutcome.Passed;
            Factory.StatsProbe.Reset();
            Factory.EpgFetcher.Reset();
            Factory.FirewallBlocker.Reset();
            Factory.StreamRunner.Reset();

            // Stop every supervised runtime retained from the previous test before the shared
            // database is truncated, so no background retry loop outlives its test.
            await Factory.Services.GetRequiredService<StreamProcessSupervisor>()
                .StopAsync(CancellationToken.None);

            // Archive recorder loops own independent children and reads the same generated output;
            // stop them as well before the stores are reset.
            await Factory.Services.GetRequiredService<Fluxy.Application.Archive.Services.ArchiveRecorderSupervisor>()
                .StopAllAsync(CancellationToken.None);

            // Every test starts at wall clock. Access tokens are minted from the injected fake
            // TimeProvider, while JwtBearer validates their lifetime against real time with
            // AuthenticationOptions.ClockSkew (30 seconds). Leaving this clock ahead after a
            // test that advanced it makes a later freshly minted token carry an nbf in the
            // real future, so JwtBearer rejects it as not yet valid and unrelated sign-ins
            // cascade into 401s. Adjust instead of advance: FakeTimeProvider.SetUtcNow refuses
            // to move backward, while AdjustTime sets the instant without firing timers.
            Clock.AdjustTime(DateTimeOffset.UtcNow);

            await using (var connection = new NpgsqlConnection(PostgresConnectionString))
            {
                await connection.OpenAsync();
                await _respawner.ResetAsync(connection);
            }
            await _redisConnection.GetDatabase().ExecuteAsync("FLUSHDB");

            await using var scope = Factory.Services.CreateAsyncScope();
            await TestDataSeeder.EnsureBaseGroupsAsync(scope.ServiceProvider);
            await TestDataSeeder.EnsureMainServerAsync(scope.ServiceProvider);

            // The settings rows are not re-seeded - the snapshot provider answers the defaults
            // when they are absent, which is the contract - but the cached reading survives the
            // truncation, so it is reloaded here. Without this, a test that switched trials off
            // would leave every later test in the run reading the old snapshot for one window.
            await scope.ServiceProvider
                .GetRequiredService<Fluxy.Core.Settings.Interfaces.ISettingsSnapshotProvider>()
                .ReloadAsync();

            // The archives are files, not rows: the truncation above does not touch them, so the
            // directory is emptied here for the same reason. The tool's counters are reset with it.
            ResetBackups();

            // Generated stream/transcode artifacts live on disk too; clear them between tests.
            ResetStreaming();
        }

        /// <summary>Empties the streaming output root created by the host.</summary>
        private void ResetStreaming()
        {
            var root = Factory.StreamingOutputDirectory;

            if (!Directory.Exists(root))
            {
                Directory.CreateDirectory(root);
                return;
            }

            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            foreach (var file in Directory.EnumerateFiles(root))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        /// <summary>Empties the backup directory and the fake tool's state.</summary>
        private void ResetBackups()
        {
            BackupTool.Reset();

            if (Directory.Exists(_backupDirectory))
            {
                foreach (var path in Directory.EnumerateFiles(_backupDirectory))
                {
                    File.Delete(path);
                }
            }
        }

        public HttpClient CreateClient()
            => Factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true
            });

        private ConfigurationOptions RedisOptions()
        {
            var options = ConfigurationOptions.Parse(RedisConnectionString);
            options.AllowAdmin = true;
            options.AbortOnConnectFail = false;

            return options;
        }

        /// <summary>
        /// Opens a connection to the test database for fixtures that are cheaper to plant with SQL
        /// than through the API.
        /// </summary>
        public async Task<NpgsqlConnection> OpenConnectionAsync()
        {
            var connection = new NpgsqlConnection(PostgresConnectionString);
            await connection.OpenAsync();

            return connection;
        }

        public async ValueTask DisposeAsync()
        {
            if (_redisConnection is not null)
            {
                await _redisConnection.DisposeAsync();
            }

            await Factory.DisposeAsync();
            await _redis.DisposeAsync();
            await _postgres.DisposeAsync();

            if (!string.IsNullOrEmpty(_backupDirectory) && Directory.Exists(_backupDirectory))
            {
                Directory.Delete(_backupDirectory, recursive: true);
            }

            if (!string.IsNullOrEmpty(Factory.StreamingOutputDirectory)
                && Directory.Exists(Factory.StreamingOutputDirectory))
            {
                Directory.Delete(Factory.StreamingOutputDirectory, recursive: true);
            }
        }
    }
}
