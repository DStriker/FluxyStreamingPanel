using Fluxy.Core.Playlists.Interfaces;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Fluxy.IntegrationTests.Playlist
{
    /// <summary>
    /// The playlist Redis cache against the real container: concurrent misses on one key build
    /// once, a write failure still returns the rendered body (fail-open), and a valid empty
    /// rendered body is stored and served as a cache hit rather than mistaken for a missing key.
    /// </summary>
    public sealed class PlaylistCacheTests : IntegrationTestBase
    {
        private static readonly TimeSpan PlaylistTtl = TimeSpan.FromMinutes(5);

        public PlaylistCacheTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task ConcurrentMissesBuildOnceAndBothReceiveTheRenderedBody()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var cache = Fixture.Factory.Services.GetRequiredService<IPlaylistCache>();
            const string key = "fluxy:playlist:v1:test-single-flight";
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

                return "single-flight-body";
            }

            var first = cache.GetOrAddAsync(key, PlaylistTtl, Build, cancellationToken);

            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

                var second = cache.GetOrAddAsync(key, PlaylistTtl, Build, cancellationToken);

                await Task.Delay(100, cancellationToken);

                Assert.Equal(1, Volatile.Read(ref builds));

                release.TrySetResult();

                var values = await Task.WhenAll(first, second);

                Assert.Equal(new[] { "single-flight-body", "single-flight-body" }, values);
                Assert.Equal(1, Volatile.Read(ref builds));
            }
            finally
            {
                release.TrySetResult();
            }

            await using var redis = await ConnectRedisAsync();
            Assert.Equal(
                "single-flight-body",
                (await redis.GetDatabase().StringGetAsync(key)).ToString());
        }

        [Fact]
        public async Task WriteFailureStillReturnsTheBuiltBody()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var cache = Fixture.Factory.Services.GetRequiredService<IPlaylistCache>();
            const string key = "fluxy:playlist:v1:test-write-error";

            await using var redis = await ConnectRedisAsync();
            var database = redis.GetDatabase();

            // Capping memory below the current usage with the noeviction policy makes the write
            // fail with OOM; the caller still receives the body it just rendered. The cap is
            // restored in the finally block.
            var previousPolicy = (await database.ExecuteAsync("CONFIG", "GET", "maxmemory-policy"))[1]
                .ToString();
            var previousMaxMemory = (await database.ExecuteAsync("CONFIG", "GET", "maxmemory"))[1]
                .ToString();

            try
            {
                await database.ExecuteAsync("CONFIG", "SET", "maxmemory-policy", "noeviction");
                await database.ExecuteAsync("CONFIG", "SET", "maxmemory", "1");

                var value = await cache.GetOrAddAsync(
                    key,
                    PlaylistTtl,
                    _ => Task.FromResult("write-recovered-body"),
                    cancellationToken);

                Assert.Equal("write-recovered-body", value);
            }
            finally
            {
                await database.ExecuteAsync("CONFIG", "SET", "maxmemory", previousMaxMemory);
                await database.ExecuteAsync("CONFIG", "SET", "maxmemory-policy", previousPolicy);
            }

            Assert.True((await database.StringGetAsync(key)).IsNull);
        }

        [Fact]
        public async Task AnEmptyRenderedBodyIsCachedAndServedWithoutRebuilding()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var cache = Fixture.Factory.Services.GetRequiredService<IPlaylistCache>();
            const string key = "fluxy:playlist:v1:test-empty-body";
            var builds = 0;

            var first = await cache.GetOrAddAsync(
                key,
                PlaylistTtl,
                _ =>
                {
                    builds++;
                    return Task.FromResult(string.Empty);
                },
                cancellationToken);

            var second = await cache.GetOrAddAsync(
                key,
                PlaylistTtl,
                _ =>
                {
                    builds++;
                    return Task.FromResult("should-not-be-built");
                },
                cancellationToken);

            Assert.Equal(string.Empty, first);
            Assert.Equal(string.Empty, second);
            Assert.Equal(1, builds);

            await using var redis = await ConnectRedisAsync();
            var stored = await redis.GetDatabase().StringGetAsync(key);

            Assert.False(stored.IsNull);
            Assert.Equal(string.Empty, stored.ToString());

            var ttl = await redis.GetDatabase().KeyTimeToLiveAsync(key);
            Assert.NotNull(ttl);
            Assert.InRange(ttl.Value, TimeSpan.FromSeconds(250), TimeSpan.FromSeconds(300));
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
