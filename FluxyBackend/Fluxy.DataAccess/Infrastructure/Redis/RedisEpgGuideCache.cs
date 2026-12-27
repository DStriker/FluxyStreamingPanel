using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Fluxy.DataAccess.Infrastructure.Redis
{
    /// <summary>
    /// Keeps built public guide documents in redis under their fingerprint key.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The cache is not a dependency.</b> An installation with no redis connection string, or
    /// one whose redis is unreachable or erroring, builds the document directly: the store
    /// answers "I could not help" and the caller proceeds as if it had missed. A guide endpoint
    /// that stopped answering because its cache did would be a self-inflicted outage, and this is
    /// the direction the other redis stores here fail in too.
    /// </para>
    /// <para>
    /// <b>Two misses must not build twice.</b> The gate is a single semaphore for this singleton:
    /// the first caller that misses takes it, re-reads the key and builds; a second caller that
    /// arrived in the meantime waits, then finds what the first one stored. The gate is per
    /// process, which is the right scope for a cache with a bounded TTL - the alternative is a
    /// redis lock whose failure modes are worse than two builds.
    /// </para>
    /// <para>
    /// <b>Builder exceptions propagate.</b> They are database failures, not cache failures, and
    /// swallowing them would turn a broken read into an empty guide. The gate is released in a
    /// <c>finally</c> either way, so one failed build does not wedge the process.
    /// </para>
    /// </remarks>
    internal sealed class RedisEpgGuideCache : IEpgGuideCache
    {
        private readonly RedisConnection _redis;
        private readonly IOptions<EpgOptions> _options;
        private readonly ILogger<RedisEpgGuideCache> _logger;
        private readonly SemaphoreSlim _gate = new(1, 1);

        /// <summary>
        /// Initializes a new instance of the <see cref="RedisEpgGuideCache"/> class.
        /// </summary>
        /// <param name="redis">
        /// Shared redis connection. It may be unconfigured, in which case every call builds
        /// directly.
        /// </param>
        /// <param name="options">Guide cache TTL, read from <c>Epg:GuideCacheTtlSeconds</c>.</param>
        /// <param name="logger">Logger cache failures are reported to.</param>
        public RedisEpgGuideCache(
            RedisConnection redis,
            IOptions<EpgOptions> options,
            ILogger<RedisEpgGuideCache> logger)
        {
            _redis = redis;
            _options = options;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<string> GetOrAddAsync(
            string key,
            Func<CancellationToken, Task<string>> build,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_redis.TryGetDatabase(out var database))
            {
                // No cache configured or no connection: the answer is still the real one, built
                // now. Nothing is logged here because RedisConnection already said why once.
                return await build(cancellationToken);
            }

            if (await TryReadAsync(database, key, cancellationToken) is { } cached)
            {
                return cached;
            }

            await _gate.WaitAsync(cancellationToken);

            try
            {
                // Re-read inside the gate: another request may have built while this one waited,
                // and building again would be the stampede the gate exists to prevent.
                if (await TryReadAsync(database, key, cancellationToken) is { } fresh)
                {
                    return fresh;
                }

                var value = await build(cancellationToken);

                await TryWriteAsync(database, key, value, cancellationToken);

                return value;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>Reads the stored document, or null when there is none or the cache failed.</summary>
        private async Task<string?> TryReadAsync(
            IDatabase database,
            string key,
            CancellationToken cancellationToken)
        {
            try
            {
                var value = await database.StringGetAsync(key);

                return value.IsNullOrEmpty ? null : value.ToString();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The caller gave up: that is the request ending, not the cache failing, and it
                // keeps the cancellation contract of the surrounding call.
                throw;
            }
            catch (Exception exception)
            {
                // An unreachable store is the same answer as a miss here: build the document and
                // try to store it again below.
                _logger.LogWarning(
                    exception,
                    "The EPG guide could not be read from redis, so it is rebuilt.");
            }

            return null;
        }

        /// <summary>Stores the document, treating a failed write as a cache miss that never was.</summary>
        private async Task TryWriteAsync(
            IDatabase database,
            string key,
            string value,
            CancellationToken cancellationToken)
        {
            try
            {
                var ttl = TimeSpan.FromSeconds(_options.Value.GuideCacheTtlSeconds);

                await database.StringSetAsync(key, value, ttl);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // A failed write is a cache miss that never was: the next request builds again,
                // and this caller still gets the value it just built.
                _logger.LogWarning(
                    exception,
                    "The EPG guide could not be stored in redis, so the next request will build " +
                    "it again.");
            }
        }
    }
}
