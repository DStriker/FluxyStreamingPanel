using System.Globalization;
using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Interfaces;
using Fluxy.Core.Portal.Outcomes;
using Fluxy.Core.Portal.Utils;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Fluxy.DataAccess.Infrastructure.Redis
{
    /// <summary>
    /// Redis implementation of the Stalker portal per-MAC session state machine.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One Redis hash per canonical MAC under <c>fluxy:portal:session:&lt;mac&gt;</c> holds only
    /// the SHA-256 hex digest of the token (<c>hash</c>), the session state
    /// (<c>pending</c>|<c>profiled</c>), the SHA-256 hex digest of the bound STB device identity
    /// (<c>stb</c>, empty when unbound) and the subscription identifier the session is bound to
    /// (<c>sub</c>). The plaintext token is never stored or logged.
    /// </para>
    /// <para>
    /// Every state-changing operation compares the presented digest constant-time in C# and then
    /// re-checks it atomically inside one Lua script, so a rotation that raced the check can never
    /// let a stale token act on (or delete) the newer session. Delete-if-current also requires the
    /// stored state to still be <c>pending</c> so a concurrent activation is never annulled, and
    /// TTL refresh is a separate operation invoked only after successful policy/action checks.
    /// </para>
    /// </remarks>
    internal sealed class RedisPortalSessionStore : IPortalSessionStore
    {
        /// <summary>Prefix of every portal session key this store owns.</summary>
        internal const string KeyPrefix = "fluxy:portal:session:";

        private const string RotateScript = """
            redis.call('HSET', KEYS[1], 'hash', ARGV[1], 'state', 'pending', 'stb', '', 'sub', ARGV[3])
            redis.call('PEXPIRE', KEYS[1], ARGV[2])
            return 1
            """;

        private const string UseScript = """
            local stored = redis.call('HGET', KEYS[1], 'hash')
            if not stored then
                return {'missing', '', ''}
            end
            if stored ~= ARGV[1] then
                return {'invalid', '', ''}
            end
            local state = redis.call('HGET', KEYS[1], 'state')
            local sub = redis.call('HGET', KEYS[1], 'sub') or ''
            if state == 'pending' then
                if ARGV[2] == 'get_profile' then
                    return {'pending_profile', '', sub}
                end
                redis.call('DEL', KEYS[1])
                return {'annulled', '', ''}
            elseif state == 'profiled' then
                local stb = redis.call('HGET', KEYS[1], 'stb')
                if not stb then
                    stb = ''
                end
                return {'profiled', stb, sub}
            else
                return {'invalid', '', ''}
            end
            """;

        private const string ActivateScript = """
            local stored = redis.call('HGET', KEYS[1], 'hash')
            if not stored then
                return {'missing', '', ''}
            end
            if stored ~= ARGV[1] then
                return {'invalid', '', ''}
            end
            local state = redis.call('HGET', KEYS[1], 'state')
            local sub = redis.call('HGET', KEYS[1], 'sub') or ''
            if state == 'pending' then
                redis.call('HSET', KEYS[1], 'state', 'profiled', 'stb', ARGV[2])
                redis.call('PEXPIRE', KEYS[1], ARGV[3])
                return {'activated', ARGV[2], sub}
            elseif state == 'profiled' then
                redis.call('PEXPIRE', KEYS[1], ARGV[3])
                local stb = redis.call('HGET', KEYS[1], 'stb')
                if not stb then
                    stb = ''
                end
                return {'profiled', stb, sub}
            else
                return {'invalid', '', ''}
            end
            """;

        private const string DeleteIfCurrentScript = """
            local stored = redis.call('HGET', KEYS[1], 'hash')
            local state = redis.call('HGET', KEYS[1], 'state')
            if stored and stored == ARGV[1] and state == 'pending' then
                redis.call('DEL', KEYS[1])
            end
            return 0
            """;

        private const string RefreshScript = """
            local stored = redis.call('HGET', KEYS[1], 'hash')
            if not stored or stored ~= ARGV[1] then
                return 0
            end
            local state = redis.call('HGET', KEYS[1], 'state')
            if state ~= 'profiled' then
                return 0
            end
            redis.call('PEXPIRE', KEYS[1], ARGV[2])
            return 1
            """;

        private readonly RedisConnection _redis;
        private readonly ILogger<RedisPortalSessionStore> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="RedisPortalSessionStore"/> class.
        /// </summary>
        /// <param name="redis">Shared Redis connection; may be unconfigured.</param>
        /// <param name="logger">Logger infrastructure failures are reported to.</param>
        public RedisPortalSessionStore(
            RedisConnection redis,
            ILogger<RedisPortalSessionStore> logger)
        {
            _redis = redis;
            _logger = logger;
        }

        /// <summary>Builds the Redis key of one canonical MAC.</summary>
        /// <param name="mac">Canonical upper-case MAC.</param>
        internal static string KeyOf(string mac) => KeyPrefix + mac;

        /// <inheritdoc />
        public Task RotateAsync(
            string mac,
            string tokenHash,
            Guid subscriptionId,
            TimeSpan ttl,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_redis.TryGetDatabase(out var database))
            {
                _logger.LogWarning(
                    "The portal session store is unavailable; the handshake still returns a token " +
                    "without storing its session.");
                return Task.CompletedTask;
            }

            try
            {
                database.ScriptEvaluate(
                    RotateScript,
                    [KeyOf(mac)],
                    [tokenHash, MillisecondsOf(ttl), subscriptionId.ToString("D")]);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "The portal session rotation could not be stored in redis; the handshake still " +
                    "returns a token without storing its session.");
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public async Task<PortalSessionInspection> InspectAsync(
            string mac,
            string tokenHash,
            string action,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_redis.TryGetDatabase(out var database))
            {
                return new PortalSessionInspection(PortalSessionState.Unavailable, null);
            }

            try
            {
                var fields = await database.HashGetAsync(
                    KeyOf(mac),
                    ["hash", "state", "stb", "sub"]);

                var storedHash = TextOf(fields[0]);

                if (string.IsNullOrEmpty(storedHash))
                {
                    return new PortalSessionInspection(PortalSessionState.Missing, null);
                }

                if (!PortalTokens.HashEquals(storedHash, tokenHash))
                {
                    return new PortalSessionInspection(PortalSessionState.InvalidHash, null);
                }

                var state = TextOf(fields[1]);
                var bound = TextOf(fields[2]);
                var subscriptionId = ParseSubscriptionId(fields[3]);

                if (state == "pending")
                {
                    var pendingState = string.Equals(action, "get_profile", StringComparison.Ordinal)
                        ? PortalSessionState.PendingForProfile
                        : PortalSessionState.PendingWrongAction;

                    return new PortalSessionInspection(pendingState, null, subscriptionId);
                }

                if (state == "profiled")
                {
                    return new PortalSessionInspection(
                        PortalSessionState.Profiled,
                        string.IsNullOrEmpty(bound) ? null : bound,
                        subscriptionId);
                }

                return new PortalSessionInspection(PortalSessionState.Missing, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "The portal session could not be inspected in redis; treating the store as " +
                    "unavailable.");
                return new PortalSessionInspection(PortalSessionState.Unavailable, null);
            }
        }

        /// <inheritdoc />
        public async Task<PortalSessionResult> UseAsync(
            string mac,
            string tokenHash,
            string action,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_redis.TryGetDatabase(out var database))
            {
                return Unavailable();
            }

            try
            {
                var key = KeyOf(mac);
                var stale = await PrecheckAsync(database, key, tokenHash);

                if (stale is not null)
                {
                    return new PortalSessionResult(stale.Value, null);
                }

                var raw = database.ScriptEvaluate(
                    UseScript,
                    [key],
                    [tokenHash, action]);

                return ParseResult(raw);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "The portal session could not be used in redis; failing closed.");
                return Unavailable();
            }
        }

        /// <inheritdoc />
        public async Task<PortalSessionResult> ActivateProfileAsync(
            string mac,
            string tokenHash,
            string? deviceHash,
            TimeSpan ttl,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_redis.TryGetDatabase(out var database))
            {
                return Unavailable();
            }

            try
            {
                var key = KeyOf(mac);
                var stale = await PrecheckAsync(database, key, tokenHash);

                if (stale is not null)
                {
                    return new PortalSessionResult(stale.Value, null);
                }

                var raw = database.ScriptEvaluate(
                    ActivateScript,
                    [key],
                    [tokenHash, deviceHash ?? string.Empty, MillisecondsOf(ttl)]);

                return ParseResult(raw);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "The portal profile activation could not be stored in redis; failing closed.");
                return Unavailable();
            }
        }

        /// <inheritdoc />
        public async Task DeleteIfCurrentAsync(
            string mac,
            string tokenHash,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_redis.TryGetDatabase(out var database))
            {
                return;
            }

            try
            {
                var key = KeyOf(mac);
                var stale = await PrecheckAsync(database, key, tokenHash);

                if (stale is not null)
                {
                    return;
                }

                database.ScriptEvaluate(
                    DeleteIfCurrentScript,
                    [key],
                    [tokenHash]);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "The portal session annulment could not be stored in redis; the session key " +
                    "will expire on its own.");
            }
        }

        /// <inheritdoc />
        public async Task<bool> RefreshAsync(
            string mac,
            string tokenHash,
            TimeSpan ttl,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_redis.TryGetDatabase(out var database))
            {
                return false;
            }

            try
            {
                var key = KeyOf(mac);
                var stale = await PrecheckAsync(database, key, tokenHash);

                if (stale is not null)
                {
                    return false;
                }

                var raw = database.ScriptEvaluate(
                    RefreshScript,
                    [key],
                    [tokenHash, MillisecondsOf(ttl)]);

                return (int)raw == 1;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "The portal session TTL could not be refreshed in redis; the session keeps its " +
                    "previous expiry.");
                return false;
            }
        }

        /// <summary>
        /// Reads the stored hash and compares it constant-time before a script call. Returns a
        /// terminal state (missing or invalid) when the presented token cannot act at all, or null
        /// when the atomic script should run.
        /// </summary>
        private async Task<PortalSessionState?> PrecheckAsync(
            IDatabase database,
            string key,
            string tokenHash)
        {
            var stored = TextOf(await database.HashGetAsync(key, "hash"));

            if (string.IsNullOrEmpty(stored))
            {
                return PortalSessionState.Missing;
            }

            return PortalTokens.HashEquals(stored, tokenHash)
                ? null
                : PortalSessionState.InvalidHash;
        }

        private static PortalSessionResult ParseResult(RedisResult raw)
        {
            var values = (RedisResult[]?)raw;

            if (values is null || values.Length < 2)
            {
                return Unavailable();
            }

            var state = TextOf(values[0]);
            var bound = TextOf(values[1]);
            var subscriptionId = values.Length >= 3 ? ParseSubscriptionId(values[2]) : null;

            var parsed = state switch
            {
                "missing" => PortalSessionState.Missing,
                "invalid" => PortalSessionState.InvalidHash,
                "pending_profile" => PortalSessionState.PendingForProfile,
                "annulled" => PortalSessionState.Annulled,
                "profiled" => PortalSessionState.Profiled,
                "activated" => PortalSessionState.Activated,
                _ => PortalSessionState.Unavailable
            };

            return new PortalSessionResult(
                parsed,
                string.IsNullOrEmpty(bound) ? null : bound,
                subscriptionId);
        }

        private static PortalSessionResult Unavailable()
            => new(PortalSessionState.Unavailable, null);

        private static string? TextOf(RedisResult value)
            => value.IsNull ? null : value.ToString();

        private static string? TextOf(RedisValue value)
            => value.IsNullOrEmpty ? null : value.ToString();

        private static Guid? ParseSubscriptionId(RedisResult value)
        {
            var text = TextOf(value);
            return Guid.TryParse(text, out var parsed) ? parsed : null;
        }

        private static Guid? ParseSubscriptionId(RedisValue value)
        {
            var text = TextOf(value);
            return Guid.TryParse(text, out var parsed) ? parsed : null;
        }

        private static string MillisecondsOf(TimeSpan ttl)
            => Math.Max(1L, (long)ttl.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
    }
}
