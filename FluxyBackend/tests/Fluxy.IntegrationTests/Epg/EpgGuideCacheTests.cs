using Fluxy.Core.Epg.Interfaces;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Fluxy.IntegrationTests.Epg
{
    /// <summary>
    /// The Redis guide cache against the real container: key/TTL, cache hit, single-flight
    /// build, builder exception and gate release, redisless and unreachable fail-open, read and
    /// write error fail-open, and caller cancellation.
    /// </summary>
    public sealed class EpgGuideCacheTests : IntegrationTestBase
    {
        public EpgGuideCacheTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task TheCacheStoresTheValueWithTheDefaultTtlAndServesItWithoutRebuilding()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var cache = Fixture.Factory.Services.GetRequiredService<IEpgGuideCache>();
            const string key = "fluxy:epg:v1:guide:test-hit";
            var builds = 0;

            var first = await cache.GetOrAddAsync(
                key,
                _ =>
                {
                    builds++;
                    return Task.FromResult("value-one");
                },
                cancellationToken);

            Assert.Equal("value-one", first);
            Assert.Equal(1, builds);

            await using var redis = await ConnectRedisAsync();
            var database = redis.GetDatabase();

            Assert.Equal("value-one", (await database.StringGetAsync(key)).ToString());

            var ttl = await database.KeyTimeToLiveAsync(key);
            Assert.NotNull(ttl);
            Assert.InRange(ttl.Value, TimeSpan.FromMinutes(55), TimeSpan.FromHours(1));

            var second = await cache.GetOrAddAsync(
                key,
                _ =>
                {
                    builds++;
                    return Task.FromResult("value-two");
                },
                cancellationToken);

            Assert.Equal("value-one", second);
            Assert.Equal(1, builds);
        }

        [Fact]
        public async Task TheTtlComesFromTheConfiguredGuideCacheSeconds()
        {
            var cancellationToken = TestContext.Current.CancellationToken;

            using var factory = new FluxyApiFactory(
                Fixture.PostgresConnectionString,
                Fixture.RedisConnectionString,
                Fixture.Email,
                Fixture.Recaptcha,
                Fixture.GeoIp,
                Fixture.Clock,
                extraSettings: new Dictionary<string, string?>
                {
                    ["Epg:GuideCacheTtlSeconds"] = "120"
                });

            using var client = factory.CreateClient();
            var cache = factory.Services.GetRequiredService<IEpgGuideCache>();
            const string key = "fluxy:epg:v1:guide:test-configured-ttl";

            var value = await cache.GetOrAddAsync(
                key,
                _ => Task.FromResult("configured-ttl-value"),
                cancellationToken);

            Assert.Equal("configured-ttl-value", value);

            await using var redis = await ConnectRedisAsync();
            var ttl = await redis.GetDatabase().KeyTimeToLiveAsync(key);

            Assert.NotNull(ttl);
            Assert.InRange(ttl.Value, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120));
        }

        [Fact]
        public async Task ConcurrentMissesBuildOnceAndBothReceiveTheValue()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var cache = Fixture.Factory.Services.GetRequiredService<IEpgGuideCache>();
            const string key = "fluxy:epg:v1:guide:test-single-flight";
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var builds = 0;

            async Task<string> Build(CancellationToken token)
            {
                var call = Interlocked.Increment(ref builds);

                if (call == 1)
                {
                    started.TrySetResult();
                    await release.Task.WaitAsync(token);
                }

                return "single-flight";
            }

            var first = cache.GetOrAddAsync(key, Build, cancellationToken);

            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

                var second = cache.GetOrAddAsync(key, Build, cancellationToken);

                await Task.Delay(100, cancellationToken);

                Assert.Equal(1, Volatile.Read(ref builds));

                release.TrySetResult();

                var values = await Task.WhenAll(first, second);

                Assert.Equal(new[] { "single-flight", "single-flight" }, values);
                Assert.Equal(1, Volatile.Read(ref builds));
            }
            finally
            {
                release.TrySetResult();
            }

            await using var redis = await ConnectRedisAsync();
            Assert.Equal("single-flight", (await redis.GetDatabase().StringGetAsync(key)).ToString());
        }

        [Fact]
        public async Task ABuilderExceptionPropagatesAndReleasesTheGate()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var cache = Fixture.Factory.Services.GetRequiredService<IEpgGuideCache>();
            const string key = "fluxy:epg:v1:guide:test-builder-throws";
            var builds = 0;

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                cache.GetOrAddAsync(
                    key,
                    _ =>
                    {
                        builds++;
                        throw new InvalidOperationException("builder failed");
                    },
                    cancellationToken));

            Assert.Equal("builder failed", failure.Message);
            Assert.Equal(1, builds);

            await using (var redis = await ConnectRedisAsync())
            {
                Assert.True((await redis.GetDatabase().StringGetAsync(key)).IsNullOrEmpty);
            }

            var recovered = await cache.GetOrAddAsync(
                key,
                _ =>
                {
                    builds++;
                    return Task.FromResult("recovered");
                },
                cancellationToken);

            Assert.Equal("recovered", recovered);
            Assert.Equal(2, builds);

            await using var verify = await ConnectRedisAsync();
            Assert.Equal("recovered", (await verify.GetDatabase().StringGetAsync(key)).ToString());
        }

        [Fact]
        public async Task RedislessFactoryBuildsDirectlyOnEveryCall()
        {
            var cancellationToken = TestContext.Current.CancellationToken;

            using var factory = new FluxyApiFactory(
                Fixture.PostgresConnectionString,
                redisConnectionString: string.Empty,
                Fixture.Email,
                Fixture.Recaptcha,
                Fixture.GeoIp,
                Fixture.Clock);

            using var client = factory.CreateClient();
            var cache = factory.Services.GetRequiredService<IEpgGuideCache>();
            const string key = "fluxy:epg:v1:guide:test-redisless";
            var builds = 0;

            Task<string> Build(CancellationToken _)
            {
                builds++;
                return Task.FromResult($"built-{builds}");
            }

            var first = await cache.GetOrAddAsync(key, Build, cancellationToken);
            var second = await cache.GetOrAddAsync(key, Build, cancellationToken);

            Assert.Equal("built-1", first);
            Assert.Equal("built-2", second);
            Assert.Equal(2, builds);
        }

        [Fact]
        public async Task AnUnreachableRedisBuildsDirectly()
        {
            var cancellationToken = TestContext.Current.CancellationToken;

            using var factory = new FluxyApiFactory(
                Fixture.PostgresConnectionString,
                redisConnectionString: "127.0.0.1:1,connectTimeout=100,connectRetry=0,abortConnect=false",
                Fixture.Email,
                Fixture.Recaptcha,
                Fixture.GeoIp,
                Fixture.Clock);

            using var client = factory.CreateClient();
            var cache = factory.Services.GetRequiredService<IEpgGuideCache>();
            var builds = 0;

            var value = await cache.GetOrAddAsync(
                "fluxy:epg:v1:guide:test-unreachable",
                _ =>
                {
                    builds++;
                    return Task.FromResult("unreachable-built");
                },
                cancellationToken);

            Assert.Equal("unreachable-built", value);
            Assert.Equal(1, builds);
        }

        [Fact]
        public async Task ReadAndWriteErrorsFailOpenWithTheBuiltValue()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var cache = Fixture.Factory.Services.GetRequiredService<IEpgGuideCache>();

            await using var redis = await ConnectRedisAsync();
            var database = redis.GetDatabase();

            // A list under the key makes GET throw WRONGTYPE; the cache treats that as a miss,
            // builds, and overwrites the key with the string.
            const string readKey = "fluxy:epg:v1:guide:test-read-error";
            await database.ListRightPushAsync(readKey, "not-a-string");

            var readValue = await cache.GetOrAddAsync(
                readKey,
                _ => Task.FromResult("read-recovered"),
                cancellationToken);

            Assert.Equal("read-recovered", readValue);
            Assert.Equal("read-recovered", (await database.StringGetAsync(readKey)).ToString());

            // Capping memory below the current usage with the noeviction policy makes the write
            // fail with OOM; the caller still receives the value it just built. The cap is
            // restored in the finally block.
            const string writeKey = "fluxy:epg:v1:guide:test-write-error";
            var previousPolicy = (await database.ExecuteAsync("CONFIG", "GET", "maxmemory-policy"))[1].ToString();
            var previousMaxMemory = (await database.ExecuteAsync("CONFIG", "GET", "maxmemory"))[1].ToString();

            try
            {
                await database.ExecuteAsync("CONFIG", "SET", "maxmemory-policy", "noeviction");
                await database.ExecuteAsync("CONFIG", "SET", "maxmemory", "1");

                var writeValue = await cache.GetOrAddAsync(
                    writeKey,
                    _ => Task.FromResult("write-recovered"),
                    cancellationToken);

                Assert.Equal("write-recovered", writeValue);
            }
            finally
            {
                await database.ExecuteAsync("CONFIG", "SET", "maxmemory", previousMaxMemory);
                await database.ExecuteAsync("CONFIG", "SET", "maxmemory-policy", previousPolicy);
            }

            Assert.True((await database.StringGetAsync(writeKey)).IsNullOrEmpty);
        }

        [Fact]
        public async Task CallerCancellationPropagatesAndSkipsTheBuilder()
        {
            var cache = Fixture.Factory.Services.GetRequiredService<IEpgGuideCache>();
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.Current.CancellationToken);
            cancellation.Cancel();
            var builds = 0;

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                cache.GetOrAddAsync(
                    "fluxy:epg:v1:guide:test-cancellation",
                    _ =>
                    {
                        builds++;
                        return Task.FromResult("cancelled");
                    },
                    cancellation.Token));

            Assert.Equal(0, builds);
        }

        private async Task<IConnectionMultiplexer> ConnectRedisAsync()
        {
            var options = ConfigurationOptions.Parse(Fixture.RedisConnectionString);
            options.AllowAdmin = true;
            options.AbortOnConnectFail = false;

            return await ConnectionMultiplexer.ConnectAsync(options);
        }
    }
}
