using System.Globalization;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Outcomes;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Fluxy.DataAccess.Infrastructure.Redis
{
    /// <summary>
    /// Keeps the public-API sliding sixty-second window in a Redis sorted set per client address.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One atomic Lua script purges members older than sixty seconds, determines whether a window
    /// is already active, adds the current request when the window is opened or already active,
    /// and deletes the key when the count exceeds the limit so a ban can be signalled. Doing all
    /// of it in one script is what keeps concurrent requests from straddling the purge/add
    /// boundary.
    /// </para>
    /// <para>
    /// An unreachable store is reported as <see cref="PublicApiWindowResult.Unavailable"/>;
    /// the throttle service applies the fail-closed policy. Redis failures never expose whether
    /// the identifier exists.
    /// </para>
    /// </remarks>
    internal sealed class RedisPublicApiWindowStore : IPublicApiWindowStore
    {
        /// <summary>Prefix of every window key this store owns.</summary>
        internal const string KeyPrefix = "fluxy:publicapi:window:";

        /// <summary>Window length in seconds.</summary>
        internal const int WindowSeconds = 60;

        private const string ObserveScript = """
            local key = KEYS[1]
            local now = tonumber(ARGV[1])
            local windowMs = tonumber(ARGV[2])
            local member = ARGV[3]
            local openWindow = tonumber(ARGV[4])
            local limit = tonumber(ARGV[5])

            redis.call('ZREMRANGEBYSCORE', key, '-inf', now - windowMs)
            local active = redis.call('ZCARD', key) > 0

            if openWindow == 1 or active then
                redis.call('ZADD', key, now, member)
                redis.call('PEXPIRE', key, windowMs * 2)
            end

            local count = redis.call('ZCARD', key)
            if count > limit then
                redis.call('DEL', key)
                return {1, count, active and 1 or 0}
            end

            return {0, count, active and 1 or 0}
            """;

        private readonly RedisConnection _redis;
        private readonly ILogger<RedisPublicApiWindowStore> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="RedisPublicApiWindowStore"/> class.
        /// </summary>
        /// <param name="redis">Shared redis connection, possibly unconfigured.</param>
        /// <param name="logger">Logger store failures are reported to.</param>
        public RedisPublicApiWindowStore(
            RedisConnection redis,
            ILogger<RedisPublicApiWindowStore> logger)
        {
            _redis = redis;
            _logger = logger;
        }

        /// <inheritdoc />
        public Task<PublicApiWindowResult> ObserveAsync(
            string clientAddress,
            bool openWindow,
            int limit,
            DateTimeOffset now,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_redis.TryGetDatabase(out var database))
            {
                return Task.FromResult(PublicApiWindowResult.Unavailable());
            }

            var key = KeyPrefix + clientAddress;
            var nowMilliseconds = now.ToUnixTimeMilliseconds();

            try
            {
                var raw = database.ScriptEvaluate(
                    ObserveScript,
                    [key],
                    [
                        nowMilliseconds.ToString(CultureInfo.InvariantCulture),
                        (WindowSeconds * 1000L).ToString(CultureInfo.InvariantCulture),
                        Guid.NewGuid().ToString("N"),
                        openWindow ? "1" : "0",
                        limit.ToString(CultureInfo.InvariantCulture)
                    ]);

                var values = (RedisResult[]?)raw;

                if (values is null || values.Length < 3)
                {
                    return Task.FromResult(PublicApiWindowResult.Unavailable());
                }

                return Task.FromResult(new PublicApiWindowResult
                {
                    Available = true,
                    Exceeded = (int)values[0] == 1,
                    Count = (int)values[1],
                    Active = (int)values[2] == 1
                });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "The public-API throttle window could not be updated in redis; the guard will " +
                    "fail closed for this request.");

                return Task.FromResult(PublicApiWindowResult.Unavailable());
            }
        }
    }
}
