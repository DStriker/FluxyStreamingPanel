using System.Collections.Concurrent;
using Fluxy.Core.Streaming.Interfaces;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Process-wide registry of HLS sessions keyed by the connection row that opened them.
    /// </summary>
    public sealed class HlsSessionRegistry : IHlsSessionRegistry
    {
        private readonly ConcurrentDictionary<Guid, Session> _sessions = new();
        private readonly TimeProvider _time;

        /// <summary>
        /// Initializes a new instance of the <see cref="HlsSessionRegistry"/> class.
        /// </summary>
        public HlsSessionRegistry(TimeProvider time)
        {
            _time = time;
        }

        /// <inheritdoc />
        public void Register(
            Guid connectionId,
            Guid subscriptionId,
            Guid streamId,
            string? accessQuery,
            CancellationToken registryToken)
        {
            _sessions[connectionId] = new Session(
                subscriptionId,
                streamId,
                accessQuery,
                registryToken,
                _time.GetUtcNow().UtcTicks);
        }

        /// <inheritdoc />
        public bool TryValidateAndTouch(
            Guid connectionId,
            Guid subscriptionId,
            Guid streamId,
            out string? accessQuery)
        {
            accessQuery = null;

            if (!_sessions.TryGetValue(connectionId, out var session))
            {
                return false;
            }

            if (session.SubscriptionId != subscriptionId
                || session.StreamId != streamId
                || session.RegistryToken.IsCancellationRequested)
            {
                return false;
            }

            Volatile.Write(ref session.LastActivityTicks, _time.GetUtcNow().UtcTicks);
            accessQuery = session.AccessQuery;
            return true;
        }

        /// <inheritdoc />
        public void Remove(Guid connectionId)
            => _sessions.TryRemove(connectionId, out _);

        /// <inheritdoc />
        public IReadOnlyList<Guid> RemoveForStream(Guid streamId)
        {
            var removed = new List<Guid>();

            foreach (var pair in _sessions)
            {
                if (pair.Value.StreamId != streamId)
                {
                    continue;
                }

                if (_sessions.TryRemove(pair.Key, out _))
                {
                    removed.Add(pair.Key);
                }
            }

            return removed;
        }

        /// <inheritdoc />
        public int RemoveForSubscription(Guid subscriptionId)
            => RemoveWhere(session => session.SubscriptionId == subscriptionId);

        /// <inheritdoc />
        public IReadOnlyList<Guid> TakeExpired(DateTimeOffset now, TimeSpan idle)
        {
            var expired = new List<Guid>();
            var nowTicks = now.UtcTicks;
            var idleTicks = Math.Max(0, idle.Ticks);

            foreach (var pair in _sessions)
            {
                var session = pair.Value;
                var lastActivity = Volatile.Read(ref session.LastActivityTicks);

                if (!session.RegistryToken.IsCancellationRequested
                    && nowTicks - lastActivity < idleTicks)
                {
                    continue;
                }

                if (_sessions.TryRemove(pair.Key, out _))
                {
                    expired.Add(pair.Key);
                }
            }

            return expired;
        }

        private int RemoveWhere(Func<Session, bool> predicate)
        {
            var removed = 0;

            foreach (var pair in _sessions)
            {
                if (!predicate(pair.Value))
                {
                    continue;
                }

                if (_sessions.TryRemove(pair.Key, out _))
                {
                    removed++;
                }
            }

            return removed;
        }

        private sealed class Session
        {
            public Session(
                Guid subscriptionId,
                Guid streamId,
                string? accessQuery,
                CancellationToken registryToken,
                long lastActivityTicks)
            {
                SubscriptionId = subscriptionId;
                StreamId = streamId;
                AccessQuery = accessQuery;
                RegistryToken = registryToken;
                LastActivityTicks = lastActivityTicks;
            }

            public Guid SubscriptionId { get; }

            public Guid StreamId { get; }

            public string? AccessQuery { get; }

            public CancellationToken RegistryToken { get; }

            public long LastActivityTicks;
        }
    }
}
