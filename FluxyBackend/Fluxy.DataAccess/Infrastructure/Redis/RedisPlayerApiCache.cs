using Fluxy.Core.PlayerApi.Interfaces;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Fluxy.DataAccess.Infrastructure.Redis
{
    /// <summary>
    /// Keeps built Player API JSON responses in redis under their versioned key and TTL.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Fail-open.</b> A missing connection string, an unreachable redis or a failing read/write
    /// never fails a request: the response is built directly and returned. Read/write failures are
    /// logged as warnings and treated as misses; a builder exception is a database failure and
    /// propagates. A null builder result (content not found) is returned and never stored.
    /// </para>
    /// <para>
    /// <b>Single-flight.</b> One semaphore per process serializes a miss: the winner re-reads
    /// the key, builds and stores; a concurrent caller waits and finds what the winner stored.
    /// The gate is released even when the builder throws.
    /// </para>
    /// </remarks>
    internal sealed class RedisPlayerApiCache : IPlayerApiCache
    {
        private readonly RedisConnection _redis;
        private readonly ILogger<RedisPlayerApiCache> _logger;
        private readonly SemaphoreSlim _gate = new(1, 1);

        /// <summary>
        /// Initializes a new instance of the <see cref="RedisPlayerApiCache"/> class.
        /// </summary>
        /// <param name="redis">Shared redis connection; may be unconfigured.</param>
        /// <param name="logger">Logger cache failures are reported to.</param>
        public RedisPlayerApiCache(
            RedisConnection redis,
            ILogger<RedisPlayerApiCache> logger)
        {
            _redis = redis;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<string?> GetOrAddAsync(
            string key,
            TimeSpan ttl,
            Func<CancellationToken, Task<string?>> build,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_redis.TryGetDatabase(out var database))
            {
                return await build(cancellationToken);
            }

            if (await TryReadAsync(database, key, cancellationToken) is { } cached)
            {
                return cached;
            }

            await _gate.WaitAsync(cancellationToken);

            try
            {
                if (await TryReadAsync(database, key, cancellationToken) is { } fresh)
                {
                    return fresh;
                }

                var value = await build(cancellationToken);

                if (value is not null)
                {
                    await TryWriteAsync(database, key, value, ttl, cancellationToken);
                }

                return value;
            }
            finally
            {
                _gate.Release();
            }
        }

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
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "A Player API response could not be read from redis, so it is rebuilt.");
            }

            return null;
        }

        private async Task TryWriteAsync(
            IDatabase database,
            string key,
            string value,
            TimeSpan ttl,
            CancellationToken cancellationToken)
        {
            try
            {
                await database.StringSetAsync(key, value, ttl);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "A Player API response could not be stored in redis, so the next request will " +
                    "build it again.");
            }
        }
    }
}
