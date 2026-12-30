using Fluxy.Core.Playlists.Interfaces;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Fluxy.DataAccess.Infrastructure.Redis
{
    /// <summary>
    /// Keeps rendered playlist bodies in redis under their fingerprint-keyed cache key and TTL.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Fail-open.</b> A missing connection string, an unreachable redis or a failing read/write
    /// never fails a request: the body is rendered directly and returned. Read/write failures are
    /// logged as warnings and treated as misses; a builder exception is a rendering failure and
    /// propagates. Only successful rendered bodies reach the store - a refusal never calls this
    /// cache at all - so nothing is ever negatively cached. A stored empty string is a valid
    /// rendered body (several catalog formats emit an empty document), so existence is judged by
    /// <see cref="RedisValue.IsNull"/> rather than by emptiness.
    /// </para>
    /// <para>
    /// <b>Single-flight.</b> One semaphore per process serializes a miss: the winner re-reads the
    /// key, renders and stores; a concurrent caller waits and finds what the winner stored. The
    /// gate is released even when the builder throws.
    /// </para>
    /// </remarks>
    internal sealed class RedisPlaylistCache : IPlaylistCache
    {
        private readonly RedisConnection _redis;
        private readonly ILogger<RedisPlaylistCache> _logger;
        private readonly SemaphoreSlim _gate = new(1, 1);

        /// <summary>
        /// Initializes a new instance of the <see cref="RedisPlaylistCache"/> class.
        /// </summary>
        /// <param name="redis">Shared redis connection; may be unconfigured.</param>
        /// <param name="logger">Logger cache failures are reported to.</param>
        public RedisPlaylistCache(
            RedisConnection redis,
            ILogger<RedisPlaylistCache> logger)
        {
            _redis = redis;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<string> GetOrAddAsync(
            string key,
            TimeSpan ttl,
            Func<CancellationToken, Task<string>> build,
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

                await TryWriteAsync(database, key, value, ttl, cancellationToken);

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

                // IsNull distinguishes a missing key (RedisValue.Null) from a stored empty
                // string: formats such as octagon/starlive_v3/gst legitimately render an empty
                // body, and treating that stored value as a miss would re-render on every hit.
                // (RedisValue.HasValue is false for an empty string too, so it cannot be used.)
                return value.IsNull ? null : value.ToString();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "A playlist could not be read from redis, so it is rendered again.");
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
                    "A playlist could not be stored in redis, so the next request will render it " +
                    "again.");
            }
        }
    }
}
